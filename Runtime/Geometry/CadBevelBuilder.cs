using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Builds bevelled prisms as native polygon topology. Unity Mesh is a bake-only output.</summary>
    public static class CadBevelBuilder
    {
        /// <summary>
        /// Creates a closed bevelled prism directly as Half-Edge polygons. Caps remain n-gons;
        /// each bevel and side band remains a quad. Material slots are authored on the faces,
        /// not reconstructed from a render Mesh.
        /// </summary>
        public static HalfEdgeMesh BuildBeveledPrismTopology(Profile2D profile,
            float depth, float bevelWidth, float bevelHeight,
            int capMaterialSlot = 0, int bevelMaterialSlot = 0, int sideMaterialSlot = 0)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!IsFinite(depth) || depth <= 0.001f)
                throw new ArgumentOutOfRangeException(nameof(depth), "Depth must be finite and greater than 0.001.");
            if (!IsFinite(bevelWidth) || bevelWidth <= 0f || !IsFinite(bevelHeight) || bevelHeight <= 0f)
                throw new ArgumentException("Bevel dimensions must be finite and positive.");
            ValidateMaterialSlot(capMaterialSlot, nameof(capMaterialSlot));
            ValidateMaterialSlot(bevelMaterialSlot, nameof(bevelMaterialSlot));
            ValidateMaterialSlot(sideMaterialSlot, nameof(sideMaterialSlot));

            Profile2D inset;
            string insetError;
            if (!ProfileOffsetter.TryInset(profile, bevelWidth, out inset, out insetError, 3f))
                throw new InvalidOperationException("Cannot build bevel: " + insetError);
            if (inset.Count != profile.Count)
                throw new InvalidOperationException("Bevel inset changed contour correspondence; topology-first bevel requires matching profile corners.");

            float halfDepth = depth * 0.5f;
            float actualBevelHeight = Mathf.Min(bevelHeight, halfDepth * 0.9f);
            if (!IsFinite(actualBevelHeight) || actualBevelHeight <= 0.000001f)
                throw new InvalidOperationException("Bevel height collapsed below the supported geometry tolerance.");

            List<KernelVector3> positions = new List<KernelVector3>(profile.Count * 4);
            int[] bottomInset = AddRing(positions, inset, -halfDepth);
            int[] bottomOuter = AddRing(positions, profile, -halfDepth + actualBevelHeight);
            int[] topOuter = AddRing(positions, profile, halfDepth - actualBevelHeight);
            int[] topInset = AddRing(positions, inset, halfDepth);
            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>(profile.Count * 3 + 2);

            List<int> bottomCap = new List<int>(bottomInset);
            List<int> topCap = new List<int>(topInset);
            if (profile.IsCounterClockwise) bottomCap.Reverse();
            else topCap.Reverse();
            faces.Add(new HalfEdgeFaceInput(bottomCap, capMaterialSlot, 0, 0));
            faces.Add(new HalfEdgeFaceInput(topCap, capMaterialSlot, 0, 0));
            AddRingFaces(faces, bottomInset, bottomOuter, profile.IsCounterClockwise,
                bevelMaterialSlot, 1);
            AddRingFaces(faces, bottomOuter, topOuter, profile.IsCounterClockwise,
                sideMaterialSlot, 2);
            AddRingFaces(faces, topOuter, topInset, profile.IsCounterClockwise,
                bevelMaterialSlot, 1);

            HalfEdgeMesh topology;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out topology, out report, out error))
                throw new InvalidOperationException("Bevelled prism topology failed: " + error + (report == null ? string.Empty : " " + report.ToSummary()));
            report = HalfEdgeTopologyValidator.Validate(topology, true);
            if (!report.IsValid)
                throw new InvalidOperationException("Bevelled prism is not a valid closed shell: " + report.ToSummary());
            for (int i = 0; i < topology.EdgeCount; i++)
                if (topology.GetEdge(i).IsBoundary)
                    throw new InvalidOperationException("Bevelled prism unexpectedly contains a boundary edge.");
            return topology;
        }

        /// <summary>Creates an owned topology-first module part. Unity render data remains a lazy derived cache.</summary>
        public static ModuleGeometryPart BuildBeveledPrismPart(string partId, Profile2D profile,
            float depth, float bevelWidth, float bevelHeight, IList<Material> materials = null,
            Matrix4x4? localTransform = null, int capMaterialSlot = 0,
            int bevelMaterialSlot = 0, int sideMaterialSlot = 0)
        {
            HalfEdgeMesh topology = BuildBeveledPrismTopology(profile, depth, bevelWidth, bevelHeight,
                capMaterialSlot, bevelMaterialSlot, sideMaterialSlot);
            ValidateMaterialMap(topology, materials);
            if (localTransform.HasValue)
                topology = UnityTopologyTransformAdapter.Transform(topology, localTransform.Value);
            TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(topology, true);
            if (!report.IsValid)
                throw new InvalidOperationException("Transformed bevelled prism is invalid: " + report.ToSummary());
            return new ModuleGeometryPart(partId, topology, null, materials);
        }

        /// <summary>Compatibility renderer adapter. The canonical geometry is still authored as topology.</summary>
        private static int[] AddRing(List<KernelVector3> positions, Profile2D profile, float z)
        {
            int[] indices = new int[profile.Count];
            for (int i = 0; i < profile.Count; i++)
            {
                Vector2 p = profile.Points[i];
                indices[i] = positions.Count;
                positions.Add(new KernelVector3(p.x, p.y, z));
            }
            return indices;
        }

        private static void AddRingFaces(List<HalfEdgeFaceInput> faces, int[] lower, int[] upper,
            bool ccw, int materialSlot, int smoothingGroup)
        {
            for (int i = 0; i < lower.Length; i++)
            {
                int next = (i + 1) % lower.Length;
                List<int> quad = ccw
                    ? new List<int> { lower[i], lower[next], upper[next], upper[i] }
                    : new List<int> { lower[i], upper[i], upper[next], lower[next] };
                faces.Add(new HalfEdgeFaceInput(quad, materialSlot, i + 1, smoothingGroup));
            }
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
                throw new ArgumentException("A material map is required when bevel faces reference slots above zero.", nameof(materials));
            if (materials != null && materials.Count > 0 && maximumSlot >= materials.Count)
                throw new ArgumentException("Bevel topology references material slot " + maximumSlot +
                    " but the supplied map contains " + materials.Count + " entries.", nameof(materials));
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
