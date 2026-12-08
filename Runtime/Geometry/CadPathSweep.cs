using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public sealed class CadSweepStation
    {
        public Vector3 Position { get; private set; }
        public Vector2 Scale { get; private set; }
        public float TwistDegrees { get; private set; }

        public CadSweepStation(Vector3 position, Vector2? scale = null, float twistDegrees = 0f)
        {
            if (!IsFinite(position.x) || !IsFinite(position.y) || !IsFinite(position.z))
                throw new ArgumentException("Sweep position contains NaN or Infinity.", nameof(position));
            Vector2 resolvedScale = scale ?? Vector2.one;
            if (resolvedScale.x <= 0f || resolvedScale.y <= 0f ||
                !IsFinite(resolvedScale.x) || !IsFinite(resolvedScale.y))
                throw new ArgumentOutOfRangeException(nameof(scale), "Sweep scale must be finite and positive.");
            if (!IsFinite(twistDegrees)) throw new ArgumentOutOfRangeException(nameof(twistDegrees));
            Position = position;
            Scale = resolvedScale;
            TwistDegrees = twistDegrees;
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    /// <summary>
    /// Extrudes a validated 2D contour along a 3D path using rotation-minimizing frames.
    /// Planar side patches remain quads; twisted patches are split into valid native triangles.
    /// </summary>
    public static class CadPathSweep
    {
        /// <summary>Authors sweep rings and polygon faces directly as Half-Edge topology.</summary>
        public static HalfEdgeMesh BuildTopology(Profile2D profile, IList<CadSweepStation> stations,
            Vector3 upHint, bool closeStartCap = true, bool closeEndCap = true)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (stations == null || stations.Count < 2)
                throw new ArgumentException("Sweep requires at least two stations.", nameof(stations));
            if (upHint.sqrMagnitude < 1e-12f) upHint = Vector3.up;
            int ringCount = stations.Count;
            Vector3[] tangents = new Vector3[ringCount];
            for (int i = 0; i < ringCount; i++)
            {
                Vector3 direction = i == 0 ? stations[1].Position - stations[0].Position :
                    i == ringCount - 1 ? stations[i].Position - stations[i - 1].Position :
                    stations[i + 1].Position - stations[i - 1].Position;
                if (LengthSquared(direction) <= 1e-16d)
                    throw new ArgumentException("Sweep path has a zero tangent at station " + i + ".");
                tangents[i] = SafeNormalize(direction, Vector3.forward);
            }
            Vector3[] rights = new Vector3[ringCount];
            Vector3[] ups = new Vector3[ringCount];
            Vector3 firstUp = Vector3.ProjectOnPlane(SafeNormalize(upHint, Vector3.up), tangents[0]);
            if (LengthSquared(firstUp) <= 1e-12d) firstUp = Vector3.ProjectOnPlane(Vector3.right, tangents[0]);
            if (LengthSquared(firstUp) <= 1e-12d) firstUp = Vector3.ProjectOnPlane(Vector3.forward, tangents[0]);
            firstUp = SafeNormalize(firstUp, Vector3.up);
            rights[0] = SafeNormalize(Vector3.Cross(firstUp, tangents[0]), Vector3.right);
            ups[0] = SafeNormalize(Vector3.Cross(tangents[0], rights[0]), firstUp);
            for (int i = 1; i < ringCount; i++)
            {
                float dot = Mathf.Clamp(Vector3.Dot(tangents[i - 1], tangents[i]), -1f, 1f);
                Quaternion delta = dot < -0.9999f ? Quaternion.AngleAxis(180f, ups[i - 1]) :
                    Quaternion.FromToRotation(tangents[i - 1], tangents[i]);
                Vector3 transported = delta * rights[i - 1];
                transported -= Vector3.Dot(transported, tangents[i]) * tangents[i];
                if (LengthSquared(transported) <= 1e-12d) transported = Vector3.Cross(ups[i - 1], tangents[i]);
                rights[i] = SafeNormalize(transported, rights[i - 1]);
                ups[i] = SafeNormalize(Vector3.Cross(tangents[i], rights[i]), ups[i - 1]);
            }
            int count = profile.Count;
            List<KernelVector3> positions = new List<KernelVector3>(ringCount * count);
            int[,] rings = new int[ringCount, count];
            for (int r = 0; r < ringCount; r++)
            {
                Quaternion twist = Quaternion.AngleAxis(stations[r].TwistDegrees, tangents[r]);
                Vector3 right = twist * rights[r], up = twist * ups[r];
                for (int j = 0; j < count; j++)
                {
                    Vector2 q = profile.Points[j];
                    Vector3 v = stations[r].Position + right * (q.x * stations[r].Scale.x) + up * (q.y * stations[r].Scale.y);
                    rings[r, j] = positions.Count;
                    positions.Add(new KernelVector3(v.x, v.y, v.z));
                }
            }
            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>();
            bool ccw = profile.IsCounterClockwise;
            TopologyTolerancePolicy tolerancePolicy = TopologyTolerancePolicy.FromPositions(positions);
            for (int r = 0; r < ringCount - 1; r++)
                for (int j = 0; j < count; j++)
                {
                    int n = (j + 1) % count;
                    int a = rings[r, j];
                    int b = ccw ? rings[r, n] : rings[r + 1, j];
                    int c = rings[r + 1, n];
                    int d = ccw ? rings[r + 1, j] : rings[r, n];
                    if (IsPlanarQuad(positions, a, b, c, d, tolerancePolicy.Planarity))
                        faces.Add(new HalfEdgeFaceInput(new List<int> { a, b, c, d }));
                    else
                        AddTriangulatedQuad(faces, positions, a, b, c, d, tolerancePolicy.MinimumFaceArea);
                }
            if (closeStartCap)
            {
                List<int> cap = new List<int>(count);
                for (int j = 0; j < count; j++) cap.Add(rings[0, ccw ? count - 1 - j : j]);
                faces.Add(new HalfEdgeFaceInput(cap));
            }
            if (closeEndCap)
            {
                List<int> cap = new List<int>(count);
                for (int j = 0; j < count; j++) cap.Add(rings[ringCount - 1, ccw ? j : count - 1 - j]);
                faces.Add(new HalfEdgeFaceInput(cap));
            }
            HalfEdgeMesh topology; TopologyValidationReport report; string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out topology, out report, out error))
                throw new InvalidOperationException("CAD sweep topology build failed: " + error +
                    (report == null ? string.Empty : " " + report.ToSummary()));
            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(topology,
                closeStartCap && closeEndCap);
            if (!validation.IsValid)
                throw new InvalidOperationException("CAD sweep topology validation failed: " + validation.ToSummary());
            if (closeStartCap && closeEndCap)
            {
                for (int i = 0; i < topology.EdgeCount; i++)
                    if (topology.GetEdge(i).IsBoundary)
                        throw new InvalidOperationException("Closed CAD sweep topology contains a boundary edge.");
            }
            return topology;
        }

        /// <summary>Creates an owned topology-first module part. Render meshes are baked only on demand.</summary>
        public static ModuleGeometryPart BuildPart(string partId, Profile2D profile,
            IList<CadSweepStation> stations, Vector3 upHint, bool closeStartCap = true,
            bool closeEndCap = true, IList<Material> materials = null)
        {
            HalfEdgeMesh topology = BuildTopology(profile, stations, upHint, closeStartCap, closeEndCap);
            return new ModuleGeometryPart(partId, topology, null, materials);
        }

        public static List<CadSweepStation> SampleCatmullRom(IList<Vector3> controlPoints, int samplesPerSegment,
            Func<float, Vector2> scaleOverT = null, Func<float, float> twistOverT = null)
        {
            if (controlPoints == null || controlPoints.Count < 2)
                throw new ArgumentException("At least two control points are required.", nameof(controlPoints));
            for (int i = 0; i < controlPoints.Count; i++)
                if (!IsFinite(controlPoints[i])) throw new ArgumentException("Control point " + i + " is not finite.");
            samplesPerSegment = Mathf.Clamp(samplesPerSegment, 1, 32);
            int segmentCount = controlPoints.Count - 1;
            List<CadSweepStation> result = new List<CadSweepStation>(segmentCount * samplesPerSegment + 1);
            for (int segment = 0; segment < segmentCount; segment++)
            {
                Vector3 p0 = controlPoints[Mathf.Max(0, segment - 1)];
                Vector3 p1 = controlPoints[segment];
                Vector3 p2 = controlPoints[segment + 1];
                Vector3 p3 = controlPoints[Mathf.Min(controlPoints.Count - 1, segment + 2)];
                int firstStep = segment == 0 ? 0 : 1;
                for (int step = firstStep; step <= samplesPerSegment; step++)
                {
                    float localT = step / (float)samplesPerSegment;
                    float globalT = (segment + localT) / segmentCount;
                    float t2 = localT * localT;
                    float t3 = t2 * localT;
                    Vector3 position = 0.5f * ((2f * p1) + (-p0 + p2) * localT +
                        (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                        (-p0 + 3f * p1 - 3f * p2 + p3) * t3);
                    Vector2 scale = scaleOverT == null ? Vector2.one : scaleOverT(globalT);
                    float twist = twistOverT == null ? 0f : twistOverT(globalT);
                    result.Add(new CadSweepStation(position, scale, twist));
                }
            }
            return result;
        }

        private static bool IsPlanarQuad(IList<KernelVector3> positions, int a, int b, int c, int d,
            float modelPlanarityTolerance)
        {
            KernelVector3 p0 = positions[a];
            KernelVector3 p1 = positions[b];
            KernelVector3 p2 = positions[c];
            KernelVector3 p3 = positions[d];
            KernelVector3 normal = CalculateNewellNormal(p0, p1, p2, p3);
            float normalLength = normal.Magnitude;
            if (!IsFinite(normalLength) || normalLength <= 1e-20f) return false;
            KernelVector3 unitNormal = normal / normalLength;
            float maxDeviation = Mathf.Max(
                Mathf.Abs(KernelVector3.Dot(p1 - p0, unitNormal)),
                Mathf.Abs(KernelVector3.Dot(p2 - p0, unitNormal)),
                Mathf.Abs(KernelVector3.Dot(p3 - p0, unitNormal)));
            float faceScale = Mathf.Max((p1 - p0).Magnitude, (p2 - p1).Magnitude,
                (p3 - p2).Magnitude, (p0 - p3).Magnitude);
            float allowedPlanarity = Mathf.Max(modelPlanarityTolerance, faceScale * 1e-5f);
            return maxDeviation <= allowedPlanarity;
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
                throw new InvalidOperationException("CAD sweep contains a folded or degenerate side quad; neither diagonal produces two consistently wound, non-degenerate triangles.");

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

        private static Vector3 SafeNormalize(Vector3 value, Vector3 fallback)
        {
            double lengthSquared = LengthSquared(value);
            if (double.IsNaN(lengthSquared) || double.IsInfinity(lengthSquared) || lengthSquared <= 1e-24d)
                return fallback;
            double inverseLength = 1d / Math.Sqrt(lengthSquared);
            return new Vector3((float)(value.x * inverseLength), (float)(value.y * inverseLength), (float)(value.z * inverseLength));
        }

        private static double LengthSquared(Vector3 value)
        {
            return (double)value.x * value.x + (double)value.y * value.y + (double)value.z * value.z;
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
