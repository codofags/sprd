using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Creates a body of revolution as native polygon topology around local +Z.</summary>
    public static class CadRevolveBuilder
    {
        /// <summary>
        /// Revolves a validated closed radial/Z contour directly into Half-Edge topology.
        /// Surface triangles are authored per angular/profile cell so every face is planar;
        /// partial revolutions receive planar start/end caps. A near-full turn is normalized
        /// to exactly 360 degrees so the seam is welded rather than stretched across a gap.
        /// </summary>
        public static HalfEdgeMesh BuildTopology(IList<Vector2> radialZPoints, int radialSegments = 24,
            float angleDegrees = 360f, IList<int> profileSegmentMaterialSlots = null,
            int startCapMaterialSlot = 0, int endCapMaterialSlot = 0)
        {
            if (radialZPoints == null || radialZPoints.Count < 3)
                throw new ArgumentException("Revolve requires at least three (radius, z) points.", nameof(radialZPoints));
            if (radialSegments < 4 || radialSegments > 96)
                throw new ArgumentOutOfRangeException(nameof(radialSegments), "Radial segments must be in [4, 96].");
            if (!IsFinite(angleDegrees) || angleDegrees < 15f || angleDegrees > 360f)
                throw new ArgumentOutOfRangeException(nameof(angleDegrees));
            ValidateMaterialSlot(startCapMaterialSlot, nameof(startCapMaterialSlot));
            ValidateMaterialSlot(endCapMaterialSlot, nameof(endCapMaterialSlot));

            List<Vector2> contour = new List<Vector2>(radialZPoints.Count);
            float maxRadius = 0f;
            for (int i = 0; i < radialZPoints.Count; i++)
            {
                Vector2 point = radialZPoints[i];
                if (!IsFinite(point.x) || !IsFinite(point.y) || point.x < 0f)
                    throw new ArgumentOutOfRangeException(nameof(radialZPoints), "Radius must be finite and non-negative; Z must be finite.");
                contour.Add(point);
                maxRadius = Mathf.Max(maxRadius, point.x);
            }
            if (maxRadius <= 0f)
                throw new ArgumentException("Revolve profile must contain a non-zero radial extent.", nameof(radialZPoints));

            Profile2D profile = Profile2D.Create("profile.revolve", ProfileKind.Custom, contour);
            int pointCount = profile.Count;
            if (profileSegmentMaterialSlots != null)
            {
                if (profileSegmentMaterialSlots.Count != pointCount)
                    throw new ArgumentException("Profile segment material slots must contain exactly one slot per contour edge.", nameof(profileSegmentMaterialSlots));
                for (int i = 0; i < profileSegmentMaterialSlots.Count; i++)
                    ValidateMaterialSlot(profileSegmentMaterialSlots[i], nameof(profileSegmentMaterialSlots));
            }

            const float fullCircleThresholdDegrees = 359.99f;
            bool fullCircle = angleDegrees >= fullCircleThresholdDegrees;
            float effectiveAngleDegrees = fullCircle ? 360f : angleDegrees;
            int segmentCount = radialSegments;
            int ringCount = fullCircle ? segmentCount : segmentCount + 1;
            float axisEpsilon = Mathf.Max(1e-12f, maxRadius * 1e-7f);

            List<KernelVector3> positions = new List<KernelVector3>(ringCount * pointCount);
            int[,] grid = new int[ringCount, pointCount];
            int[] axisVertex = new int[pointCount];
            for (int p = 0; p < pointCount; p++) axisVertex[p] = -1;

            float totalRadians = effectiveAngleDegrees * Mathf.Deg2Rad;
            for (int s = 0; s < ringCount; s++)
            {
                float angle = (s / (float)segmentCount) * totalRadians;
                float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                for (int p = 0; p < pointCount; p++)
                {
                    Vector2 rz = profile.Points[p];
                    if (rz.x <= axisEpsilon && axisVertex[p] >= 0)
                    {
                        grid[s, p] = axisVertex[p];
                        continue;
                    }
                    grid[s, p] = positions.Count;
                    float radius = rz.x <= axisEpsilon ? 0f : rz.x;
                    positions.Add(new KernelVector3(cos * radius, sin * radius, rz.y));
                    if (radius == 0f) axisVertex[p] = grid[s, p];
                }
            }

            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>(segmentCount * pointCount * 2 + 2);
            for (int s = 0; s < segmentCount; s++)
            {
                int nextS = fullCircle ? (s + 1) % ringCount : s + 1;
                float midAngle = (s + 0.5f) * totalRadians / segmentCount;
                Vector3 radial = new Vector3(Mathf.Cos(midAngle), Mathf.Sin(midAngle), 0f);
                for (int p = 0; p < pointCount; p++)
                {
                    int nextP = (p + 1) % pointCount;
                    Vector2 edge = profile.Points[nextP] - profile.Points[p];
                    if (edge.sqrMagnitude <= 1e-14f) continue;
                    Vector2 outward2D = profile.IsCounterClockwise
                        ? new Vector2(edge.y, -edge.x) : new Vector2(-edge.y, edge.x);
                    Vector3 desired = radial * outward2D.x + Vector3.forward * outward2D.y;
                    int a = grid[s, p], b = grid[nextS, p], c = grid[nextS, nextP], d = grid[s, nextP];
                    if (a == d && b == c) continue; // A contour edge lying on the rotation axis has no swept area.
                    int materialSlot = profileSegmentMaterialSlots == null ? 0 : profileSegmentMaterialSlots[p];
                    int panelId = p + 1;
                    AddTriangleFace(faces, positions, a, b, c, desired, materialSlot, panelId);
                    AddTriangleFace(faces, positions, a, c, d, desired, materialSlot, panelId);
                }
            }

            if (!fullCircle)
            {
                List<int> start = new List<int>(pointCount);
                List<int> end = new List<int>(pointCount);
                for (int p = 0; p < pointCount; p++)
                {
                    start.Add(grid[0, p]);
                    end.Add(grid[ringCount - 1, p]);
                }
                OrientFace(start, positions, Vector3.down);
                Vector3 endNormal = new Vector3(-Mathf.Sin(totalRadians), Mathf.Cos(totalRadians), 0f);
                OrientFace(end, positions, endNormal);
                faces.Add(new HalfEdgeFaceInput(start, startCapMaterialSlot, 0, 0));
                faces.Add(new HalfEdgeFaceInput(end, endCapMaterialSlot, 0, 0));
            }

            HalfEdgeMesh topology;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out topology, out report, out error))
                throw new InvalidOperationException("CAD revolve topology failed: " + error + (report == null ? string.Empty : " " + report.ToSummary()));
            report = HalfEdgeTopologyValidator.Validate(topology, true);
            if (!report.IsValid)
                throw new InvalidOperationException("CAD revolve is not a valid closed shell: " + report.ToSummary());
            for (int i = 0; i < topology.EdgeCount; i++)
                if (topology.GetEdge(i).IsBoundary)
                    throw new InvalidOperationException("CAD revolve topology contains a boundary edge.");
            return topology;
        }

        /// <summary>Creates an owned topology-first module part; the Unity Mesh cache is built only on demand.</summary>
        public static ModuleGeometryPart BuildPart(string partId, IList<Vector2> radialZPoints,
            int radialSegments = 24, float angleDegrees = 360f, IList<Material> materials = null,
            Matrix4x4? localTransform = null, IList<int> profileSegmentMaterialSlots = null,
            int startCapMaterialSlot = 0, int endCapMaterialSlot = 0)
        {
            HalfEdgeMesh topology = BuildTopology(radialZPoints, radialSegments, angleDegrees,
                profileSegmentMaterialSlots, startCapMaterialSlot, endCapMaterialSlot);
            ValidateMaterialMap(topology, materials);
            if (localTransform.HasValue)
                topology = UnityTopologyTransformAdapter.Transform(topology, localTransform.Value);
            TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(topology, true);
            if (!report.IsValid)
                throw new InvalidOperationException("Transformed revolve is invalid: " + report.ToSummary());
            return new ModuleGeometryPart(partId, topology, null, materials);
        }

        /// <summary>Compatibility renderer adapter. The authoring kernel remains native Half-Edge topology.</summary>
        private static void AddTriangleFace(List<HalfEdgeFaceInput> faces,
            IList<KernelVector3> positions, int a, int b, int c, Vector3 desired,
            int materialSlot, int panelId)
        {
            if (a == b || b == c || c == a) return;
            List<int> loop = new List<int>(3) { a, b, c };
            OrientFace(loop, positions, desired);
            faces.Add(new HalfEdgeFaceInput(loop, materialSlot, panelId, 1));
        }

        private static void OrientFace(List<int> loop, IList<KernelVector3> positions, Vector3 desired)
        {
            // Newell's method considers the complete polygon. Using only the first three
            // vertices fails for valid profiles whose first three cap points are collinear.
            double nx = 0.0, ny = 0.0, nz = 0.0;
            for (int i = 0; i < loop.Count; i++)
            {
                KernelVector3 a = positions[loop[i]];
                KernelVector3 b = positions[loop[(i + 1) % loop.Count]];
                nx += ((double)a.Y - b.Y) * ((double)a.Z + b.Z);
                ny += ((double)a.Z - b.Z) * ((double)a.X + b.X);
                nz += ((double)a.X - b.X) * ((double)a.Y + b.Y);
            }
            double dot = nx * desired.x + ny * desired.y + nz * desired.z;
            double magnitudeSquared = nx * nx + ny * ny + nz * nz;
            if (magnitudeSquared <= 1e-24 || double.IsNaN(dot) || double.IsInfinity(dot))
                throw new InvalidOperationException("Revolve cap polygon has a degenerate or non-finite normal.");
            if (dot < 0.0) loop.Reverse();
        }

        private static void ValidateMaterialSlot(int slot, string parameterName)
        {
            if (slot < 0) throw new ArgumentOutOfRangeException(parameterName, "Material slot must be non-negative.");
        }

        private static void ValidateMaterialMap(HalfEdgeMesh topology, IList<Material> materials)
        {
            int maximumSlot = 0;
            for (int i = 0; i < topology.FaceCount; i++)
                maximumSlot = Mathf.Max(maximumSlot, topology.GetFace(i).MaterialSlot);
            if ((materials == null || materials.Count == 0) && maximumSlot > 0)
                throw new ArgumentException("A material map is required when revolve faces reference slots above zero.", nameof(materials));
            if (materials != null && materials.Count > 0 && maximumSlot >= materials.Count)
                throw new ArgumentException("Revolve topology references material slot " + maximumSlot +
                    " but the supplied map contains " + materials.Count + " entries.", nameof(materials));
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
