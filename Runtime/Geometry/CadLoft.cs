using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum CadLoftInterpolation
    {
        Linear = 0,
        CatmullRom = 1
    }

    public sealed class CadLoftSection
    {
        public float PositionZ { get; private set; }
        public Profile2D Profile { get; private set; }

        public CadLoftSection(float positionZ, Profile2D profile)
        {
            if (float.IsNaN(positionZ) || float.IsInfinity(positionZ))
                throw new ArgumentOutOfRangeException(nameof(positionZ));
            PositionZ = positionZ;
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
        }
    }

    [Serializable]
    public sealed class CadLoftOptions
    {
        [Min(1)] public int subdivisionsPerSegment = 1;
        public bool closeEnds = true;
        public bool closeStartCap = true;
        public bool closeEndCap = true;
        [Min(0.000001f)] public float sectionEpsilon = MeshGeometryTolerance.Position;
        public CadLoftInterpolation interpolation = CadLoftInterpolation.Linear;
        [Range(0f, 1f)] public float splineTension = 0.5f;
        public bool allowProfileResampling = false;
        [Range(8, 128)] public int resampledPointCount = 24;
    }

    /// <summary>CAD loft with strict section order and optional contour morphing; render UVs are derived by the canonical topology baker.</summary>
    public static class CadLoft
    {
        /// <summary>
        /// Builds the authoring loft as native polygon topology. Exactly coplanar side walls remain
        /// quads; non-coplanar side quads are split into consistently wound triangle faces before
        /// topology validation. End caps remain n-gons. No Unity Mesh is used to repair topology.
        /// </summary>
        public static HalfEdgeMesh BuildTopology(IList<CadLoftSection> sections, CadLoftOptions options = null)
        {
            if (sections == null || sections.Count < 2)
                throw new ArgumentException("CAD loft requires at least two sections.", nameof(sections));
            options = options ?? new CadLoftOptions();
            if (options.subdivisionsPerSegment < 1 || options.subdivisionsPerSegment > 64)
                throw new ArgumentOutOfRangeException(nameof(options.subdivisionsPerSegment));
            if (options.sectionEpsilon <= 0f || !IsFinite(options.sectionEpsilon))
                throw new ArgumentOutOfRangeException(nameof(options.sectionEpsilon));
            if (!Enum.IsDefined(typeof(CadLoftInterpolation), options.interpolation))
                throw new ArgumentOutOfRangeException(nameof(options.interpolation));
            if (!IsFinite(options.splineTension) || options.splineTension < 0f || options.splineTension > 1f)
                throw new ArgumentOutOfRangeException(nameof(options.splineTension));
            if (options.allowProfileResampling && (options.resampledPointCount < 8 || options.resampledPointCount > 128))
                throw new ArgumentOutOfRangeException(nameof(options.resampledPointCount));

            IList<CadLoftSection> effective = PrepareSections(sections, options);
            ValidateSections(effective, options.sectionEpsilon);
            int pointCount = effective[0].Profile.Count;
            int samplesPerSegment = Mathf.Max(1, options.subdivisionsPerSegment);
            int ringCount = (effective.Count - 1) * samplesPerSegment + 1;
            List<KernelVector3> positions = new List<KernelVector3>(ringCount * pointCount);
            int[,] rings = new int[ringCount, pointCount];
            int ring = 0;
            for (int segment = 0; segment < effective.Count - 1; segment++)
            {
                CadLoftSection p0 = effective[Mathf.Max(0, segment - 1)];
                CadLoftSection a = effective[segment];
                CadLoftSection b = effective[segment + 1];
                CadLoftSection p3 = effective[Mathf.Min(effective.Count - 1, segment + 2)];
                int startStep = segment == 0 ? 0 : 1;
                for (int step = startStep; step <= samplesPerSegment; step++)
                {
                    float t = step / (float)samplesPerSegment;
                    float z = Mathf.Lerp(a.PositionZ, b.PositionZ, t);
                    for (int point = 0; point < pointCount; point++)
                    {
                        Vector2 xy = EvaluatePoint(p0.Profile.Points[point], a.Profile.Points[point],
                            b.Profile.Points[point], p3.Profile.Points[point], t, options);
                        rings[ring, point] = positions.Count;
                        positions.Add(new KernelVector3(xy.x, xy.y, z));
                    }
                    ring++;
                }
            }

            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>();
            bool ccw = effective[0].Profile.IsCounterClockwise;
            TopologyTolerancePolicy tolerancePolicy = TopologyTolerancePolicy.FromPositions(positions);
            for (int r = 0; r < ringCount - 1; r++)
            {
                for (int point = 0; point < pointCount; point++)
                {
                    int next = (point + 1) % pointCount;
                    int a = rings[r, point];
                    int b = ccw ? rings[r, next] : rings[r + 1, point];
                    int c = rings[r + 1, next];
                    int d = ccw ? rings[r + 1, point] : rings[r, next];
                    if (IsExactlyPlanarQuad(positions, a, b, c, d))
                        faces.Add(new HalfEdgeFaceInput(new List<int> { a, b, c, d }));
                    else
                        AddTriangulatedQuad(faces, positions, a, b, c, d, tolerancePolicy.MinimumFaceArea);
                }
            }

            if (options.closeEnds && options.closeStartCap)
            {
                List<int> cap = new List<int>(pointCount);
                for (int i = 0; i < pointCount; i++) cap.Add(rings[0, ccw ? pointCount - 1 - i : i]);
                faces.Add(new HalfEdgeFaceInput(cap));
            }
            if (options.closeEnds && options.closeEndCap)
            {
                List<int> cap = new List<int>(pointCount);
                for (int i = 0; i < pointCount; i++) cap.Add(rings[ringCount - 1, ccw ? i : pointCount - 1 - i]);
                faces.Add(new HalfEdgeFaceInput(cap));
            }

            HalfEdgeMesh topology;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out topology, out report, out error))
                throw new InvalidOperationException("CAD loft topology build failed: " + error +
                    (report == null ? string.Empty : " " + report.ToSummary()));
            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(topology,
                options.closeEnds && options.closeStartCap && options.closeEndCap);
            if (!validation.IsValid)
                throw new InvalidOperationException("CAD loft topology validation failed: " + validation.ToSummary());
            if (options.closeEnds && options.closeStartCap && options.closeEndCap)
            {
                for (int i = 0; i < topology.EdgeCount; i++)
                    if (topology.GetEdge(i).IsBoundary)
                        throw new InvalidOperationException("Closed CAD loft topology contains a boundary edge.");
            }
            return topology;
        }

        /// <summary>Creates an owned topology-first module part. Unity render data remains a lazy derived cache.</summary>
        public static ModuleGeometryPart BuildPart(string partId, IList<CadLoftSection> sections,
            CadLoftOptions options = null, IList<Material> materials = null)
        {
            HalfEdgeMesh topology = BuildTopology(sections, options);
            return new ModuleGeometryPart(partId, topology, null, materials);
        }

        private static bool IsExactlyPlanarQuad(IList<KernelVector3> positions, int a, int b, int c, int d)
        {
            KernelVector3 p0 = positions[a];
            KernelVector3 p1 = positions[b];
            KernelVector3 p2 = positions[c];
            KernelVector3 p3 = positions[d];
            KernelVector3 areaNormal = CalculateNewellNormal(p0, p1, p2, p3);
            float areaNormalLength = areaNormal.Magnitude;
            if (!IsFinite(areaNormalLength) || areaNormalLength <= 1e-20f) return false;

            // The quad is retained as one B-Rep face only when its stored binary32 coordinates
            // are exactly coplanar as dyadic rationals. A scale-relative float tolerance may be
            // useful for diagnostics, but it cannot certify a planar polygon for Exact Geometry.
            return ExactTriangleIntersection.Orient3D(
                ExactVector3.FromKernel(p0), ExactVector3.FromKernel(p1),
                ExactVector3.FromKernel(p2), ExactVector3.FromKernel(p3)) == 0;
        }

        private static void AddTriangulatedQuad(IList<HalfEdgeFaceInput> faces,
            IList<KernelVector3> positions, int a, int b, int c, int d, float minimumFaceArea)
        {
            KernelVector3 pa = positions[a];
            KernelVector3 pb = positions[b];
            KernelVector3 pc = positions[c];
            KernelVector3 pd = positions[d];
            KernelVector3 expected = CalculateNewellNormal(pa, pb, pc, pd).Normalized;

            float scoreAC;
            bool validAC = TryScoreDiagonal(pa, pb, pc, pd, true, expected, minimumFaceArea, out scoreAC);
            float scoreBD;
            bool validBD = TryScoreDiagonal(pa, pb, pc, pd, false, expected, minimumFaceArea, out scoreBD);
            if (!validAC && !validBD)
                throw new InvalidOperationException("CAD loft contains a folded or degenerate side quad; neither diagonal produces two consistently wound, non-degenerate triangles.");

            // Prefer the diagonal whose two triangles best agree with the quad orientation and
            // with each other. The length tie-break keeps the tessellation deterministic.
            float diagonalAC = (pc - pa).SqrMagnitude;
            float diagonalBD = (pd - pb).SqrMagnitude;
            bool useAC = validAC && (!validBD || scoreAC > scoreBD + 1e-6f ||
                (Mathf.Abs(scoreAC - scoreBD) <= 1e-6f && diagonalAC <= diagonalBD));
            if (useAC)
            {
                faces.Add(new HalfEdgeFaceInput(new List<int> { a, b, c }));
                faces.Add(new HalfEdgeFaceInput(new List<int> { a, c, d }));
            }
            else
            {
                faces.Add(new HalfEdgeFaceInput(new List<int> { a, b, d }));
                faces.Add(new HalfEdgeFaceInput(new List<int> { b, c, d }));
            }
        }

        private static bool TryScoreDiagonal(KernelVector3 a, KernelVector3 b, KernelVector3 c,
            KernelVector3 d, bool diagonalAC, KernelVector3 expectedNormal,
            float minimumFaceArea, out float score)
        {
            KernelVector3 first;
            KernelVector3 second;
            if (diagonalAC)
            {
                first = KernelVector3.Cross(b - a, c - a);
                second = KernelVector3.Cross(c - a, d - a);
            }
            else
            {
                first = KernelVector3.Cross(b - a, d - a);
                second = KernelVector3.Cross(c - b, d - b);
            }

            float firstLength = first.Magnitude;
            float secondLength = second.Magnitude;
            score = float.NegativeInfinity;
            if (!IsFinite(firstLength) || !IsFinite(secondLength) ||
                firstLength * 0.5f <= minimumFaceArea ||
                secondLength * 0.5f <= minimumFaceArea) return false;

            KernelVector3 firstNormal = first / firstLength;
            KernelVector3 secondNormal = second / secondLength;
            float firstAlignment = KernelVector3.Dot(firstNormal, expectedNormal);
            float secondAlignment = KernelVector3.Dot(secondNormal, expectedNormal);
            if (firstAlignment <= 1e-5f || secondAlignment <= 1e-5f) return false;
            float normalAgreement = KernelVector3.Dot(firstNormal, secondNormal);
            score = Mathf.Min(firstAlignment, secondAlignment) * 0.65f + normalAgreement * 0.35f;
            return IsFinite(score);
        }

        private static KernelVector3 CalculateNewellNormal(KernelVector3 a, KernelVector3 b,
            KernelVector3 c, KernelVector3 d)
        {
            KernelVector3 normal = KernelVector3.Zero;
            normal += new KernelVector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
            normal += new KernelVector3((b.Y - c.Y) * (b.Z + c.Z), (b.Z - c.Z) * (b.X + c.X), (b.X - c.X) * (b.Y + c.Y));
            normal += new KernelVector3((c.Y - d.Y) * (c.Z + d.Z), (c.Z - d.Z) * (c.X + d.X), (c.X - d.X) * (c.Y + d.Y));
            normal += new KernelVector3((d.Y - a.Y) * (d.Z + a.Z), (d.Z - a.Z) * (d.X + a.X), (d.X - a.X) * (d.Y + a.Y));
            return normal;
        }

        private static IList<CadLoftSection> PrepareSections(IList<CadLoftSection> source, CadLoftOptions options)
        {
            if (!options.allowProfileResampling) return source;
            for (int i = 0; i < source.Count; i++)
                if (source[i] == null || source[i].Profile == null)
                    throw new ArgumentException("Loft contains a null section.", nameof(source));

            bool targetCounterClockwise = source[0].Profile.IsCounterClockwise;
            List<CadLoftSection> result = new List<CadLoftSection>(source.Count);
            for (int i = 0; i < source.Count; i++)
            {
                Profile2D profile = source[i].Profile;
                if (profile.IsCounterClockwise != targetCounterClockwise)
                {
                    List<Vector2> reversed = new List<Vector2>(profile.Points);
                    reversed.Reverse();
                    profile = Profile2D.Create(profile.ProfileId, profile.Kind, reversed);
                }
                Profile2D resampled = ProfileResampler.Resample(profile, options.resampledPointCount, "profile.cad-loft-morph");
                result.Add(new CadLoftSection(source[i].PositionZ, resampled));
            }
            return result;
        }

        private static Vector2 EvaluatePoint(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3,
            float t, CadLoftOptions options)
        {
            if (options.interpolation == CadLoftInterpolation.Linear) return Vector2.Lerp(p1, p2, t);
            return EvaluateCatmullRom(p0, p1, p2, p3, t, options.splineTension);
        }

        private static Vector2 EvaluateCatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3,
            float t, float tension)
        {
            float tangentScale = 0.5f * (1f - tension);
            Vector2 m1 = (p2 - p0) * tangentScale;
            Vector2 m2 = (p3 - p1) * tangentScale;
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * p1 + (t3 - 2f * t2 + t) * m1 +
                (-2f * t3 + 3f * t2) * p2 + (t3 - t2) * m2;
        }

        private static void ValidateSections(IList<CadLoftSection> sections, float epsilon)
        {
            if (sections[0] == null || sections[0].Profile == null)
                throw new ArgumentException("Loft contains a null section.", nameof(sections));
            int pointCount = sections[0].Profile.Count;
            bool ccw = sections[0].Profile.IsCounterClockwise;
            ProfileKind kind = sections[0].Profile.Kind;
            string profileId = sections[0].Profile.ProfileId;
            for (int i = 0; i < sections.Count; i++)
            {
                if (sections[i] == null || sections[i].Profile == null)
                    throw new ArgumentException("Loft contains a null section.", nameof(sections));
                if (sections[i].Profile.Count != pointCount)
                    throw new ArgumentException("All loft sections must have the same point count.", nameof(sections));
                if (sections[i].Profile.IsCounterClockwise != ccw)
                    throw new ArgumentException("All loft sections must use the same winding direction.", nameof(sections));
                if (sections[i].Profile.Kind != kind || sections[i].Profile.ProfileId != profileId)
                    throw new ArgumentException("All loft sections must share a profile topology ID and kind; enable profile resampling to morph unlike contours.", nameof(sections));
                if (i > 0 && sections[i].PositionZ <= sections[i - 1].PositionZ + epsilon)
                    throw new ArgumentException("Loft section Z positions must be strictly increasing.", nameof(sections));
            }
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
