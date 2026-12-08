using System;
using System.Collections.Generic;
using Ship.Model;
using SporeShipCreator;
using UnityEditor;
using UnityEngine;

namespace SporeShipCreator.EditorTools
{
    /// <summary>
    /// Editor-only bridge from the native ShipDocument generator to transient SceneView objects.
    /// Geometry is always produced and validated by ShipDocumentGenerator/DocumentGeometryAdapter;
    /// this controller only converts the authoritative RenderMeshData payload to Unity Mesh objects.
    /// </summary>
    public sealed class MM3ShipDocumentPreviewController : IDisposable
    {
        public sealed class SurfaceSource
        {
            public string DisplayName { get; private set; }
            public string PartIdText { get; private set; }
            public HalfEdgeMesh Topology { get; private set; }
            public AffineTransform3d WorldTransform { get; private set; }
            private readonly ExactAffineTransform3 exactWorldTransform;

            internal SurfaceSource(string displayName, string partIdText, HalfEdgeMesh topology, AffineTransform3d worldTransform)
            {
                DisplayName = displayName ?? string.Empty;
                PartIdText = partIdText ?? string.Empty;
                Topology = topology ?? throw new ArgumentNullException(nameof(topology));
                WorldTransform = worldTransform;
                exactWorldTransform = new ExactAffineTransform3(
                    ExactRational.FromDouble(worldTransform.M00), ExactRational.FromDouble(worldTransform.M01), ExactRational.FromDouble(worldTransform.M02),
                    ExactRational.FromDouble(worldTransform.M10), ExactRational.FromDouble(worldTransform.M11), ExactRational.FromDouble(worldTransform.M12),
                    ExactRational.FromDouble(worldTransform.M20), ExactRational.FromDouble(worldTransform.M21), ExactRational.FromDouble(worldTransform.M22),
                    new ExactVector3(ExactRational.FromDouble(worldTransform.Translation.X),
                        ExactRational.FromDouble(worldTransform.Translation.Y), ExactRational.FromDouble(worldTransform.Translation.Z)));
            }

            /// <summary>Converts exact part-local geometry to preview world coordinates; float conversion is display-only.</summary>
            public Vector3 ToPreviewWorldPoint(ExactVector3 localPoint)
            {
                ExactVector3 world = exactWorldTransform.TransformPoint(localPoint);
                return new Vector3(world.X.ToSingle(), world.Y.ToSingle(), world.Z.ToSingle());
            }

            public string[] GetFaceOptions()
            {
                string[] options = new string[Topology.FaceCount];
                for (int i = 0; i < options.Length; i++)
                {
                    HalfEdgeFaceData face = Topology.GetFace(i);
                    options[i] = "Face " + i + " · ID " + face.Id + " · " + face.Degree + " corners";
                }
                return options;
            }
        }

        private const HideFlags PreviewHideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;

        private readonly List<Mesh> ownedMeshes = new List<Mesh>();
        private readonly List<Material> ownedMaterials = new List<Material>();
        private readonly List<SurfaceSource> surfaceSources = new List<SurfaceSource>();
        private GameObject previewRoot;
        private ShipDocumentGenerationResult generation;
        private int renderedPartCount;
        private int vertexCount;
        private int edgeCount;
        private int faceCount;
        private int triangleIndexCount;

        public bool HasPreview => previewRoot != null;
        public GameObject PreviewRoot => previewRoot;
        public ShipDocumentGenerationResult Generation => generation;
        public IReadOnlyList<SurfaceSource> SurfaceSources => surfaceSources.AsReadOnly();
        public int RenderedPartCount => renderedPartCount;
        public int VertexCount => vertexCount;
        public int EdgeCount => edgeCount;
        public int FaceCount => faceCount;
        public int TriangleIndexCount => triangleIndexCount;

        public string Summary
        {
            get
            {
                if (generation == null || generation.Geometry == null) return "No generated ShipDocument preview.";
                string release = generation.Geometry.IsCertifiedForRelease ? "CERTIFIED" : "NOT FULLY CERTIFIED";
                string gate = generation.GeometryValidation != null && generation.GeometryValidation.Succeeded
                    ? "PASS" : "FAILED/UNKNOWN";
                return "ShipDocument " + generation.Document.Archetype + " · seed " + generation.Document.Seed +
                    " · parts " + generation.GeneratedPartCount + " · rendered geometry parts " + renderedPartCount +
                    "\nHalfEdge topology: " + vertexCount + " vertices · " + edgeCount + " edges · " + faceCount +
                    " faces · render indices " + triangleIndexCount +
                    "\nDocument geometry gate: " + gate + " · release certification: " + release;
            }
        }

        public bool TryGenerate(string shipName, int seed, SkeletonArchetype archetype,
            string paletteId, out string error)
        {
            Clear();
            error = string.Empty;

            ShipDocumentGenerationResult result;
            try
            {
                result = ShipDocumentGenerator.Generate(shipName, seed, archetype, paletteId);
            }
            catch (Exception exception)
            {
                error = "ShipDocument generation threw " + exception.GetType().Name + ": " + exception.Message;
                return false;
            }

            if (result == null || !result.Succeeded)
            {
                error = result == null ? "ShipDocumentGenerator returned no result." : result.Message;
                return false;
            }
            if (result.Document == null || result.Geometry == null || !result.Geometry.Succeeded)
            {
                error = "Generated ShipDocument has no successful canonical DocumentGeometryAdapter result.";
                return false;
            }
            if (result.GeometryValidation == null || !result.GeometryValidation.Succeeded)
            {
                error = "Generated ShipDocument did not pass DocumentAssemblyGeometryValidator.";
                return false;
            }

            try
            {
                generation = result;
                previewRoot = new GameObject("MM3_11_ShipDocumentPreview_" + archetype + "_" + seed)
                {
                    hideFlags = PreviewHideFlags
                };

                for (int i = 0; i < result.Geometry.Hulls.Count; i++)
                {
                    EvaluatedHullGeometry hull = result.Geometry.Hulls[i];
                    if (hull == null) throw new InvalidOperationException("Geometry result contains a null hull entry at index " + i + ".");
                    AddPart(result.Document, hull.PartId, hull.RenderData, hull.WorldTransform,
                        new[] { ShipMaterialRole.PrimaryArmor }, hull.Sweep == null ? null : hull.Sweep.Topology);
                }

                for (int i = 0; i < result.Geometry.Modules.Count; i++)
                {
                    EvaluatedModuleGeometry module = result.Geometry.Modules[i];
                    if (module == null) throw new InvalidOperationException("Geometry result contains a null module entry at index " + i + ".");
                    AddPart(result.Document, module.PartId, module.RenderData, module.WorldTransform,
                        module.MaterialRoles, module.Topology);
                }

                if (renderedPartCount == 0)
                    throw new InvalidOperationException("DocumentGeometryAdapter produced no renderable hull or module surfaces.");

                return true;
            }
            catch (Exception exception)
            {
                Clear();
                error = "Native ShipDocument geometry exists, but Unity preview conversion failed: " +
                    exception.GetType().Name + ": " + exception.Message;
                return false;
            }
        }

        public void FrameSceneView()
        {
            if (previewRoot == null) return;
            Renderer[] renderers = previewRoot.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;

            Bounds bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++) bounds.Encapsulate(renderers[i].bounds);

            SceneView scene = SceneView.lastActiveSceneView;
            if (scene == null) return;
            scene.pivot = bounds.center;
            scene.size = Mathf.Max(2.0f, bounds.extents.magnitude * 2.8f);
            scene.rotation = Quaternion.Euler(22.0f, -34.0f, 0.0f);
            scene.orthographic = false;
            scene.Repaint();
        }

        public void SelectPreviewObject()
        {
            if (previewRoot != null) Selection.activeGameObject = previewRoot;
        }

        public void Clear()
        {
            if (previewRoot != null) DestroyObject(previewRoot);
            previewRoot = null;

            for (int i = 0; i < ownedMeshes.Count; i++)
                if (ownedMeshes[i] != null) DestroyObject(ownedMeshes[i]);
            ownedMeshes.Clear();

            for (int i = 0; i < ownedMaterials.Count; i++)
                if (ownedMaterials[i] != null) DestroyObject(ownedMaterials[i]);
            ownedMaterials.Clear();

            generation = null;
            surfaceSources.Clear();
            renderedPartCount = 0;
            vertexCount = 0;
            edgeCount = 0;
            faceCount = 0;
            triangleIndexCount = 0;
        }

        public void Dispose() => Clear();

        private void AddPart(ShipDocument document, PartId partId, RenderMeshData renderData,
            AffineTransform3d worldTransform, IReadOnlyList<ShipMaterialRole> materialRoles,
            HalfEdgeMesh topology)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (renderData == null) throw new InvalidOperationException("Part " + partId + " has no RenderMeshData.");
            if (topology == null) throw new InvalidOperationException("Part " + partId + " has no canonical HalfEdgeMesh topology.");
            if (!document.TryGetPart(partId, out Part sourcePart))
                throw new InvalidOperationException("Geometry part " + partId + " is not present in the source ShipDocument.");

            string partLabel = string.IsNullOrWhiteSpace(sourcePart.UserLabel)
                ? "Part_" + partId : sourcePart.UserLabel;
            string meshLabel = "MM3_11_" + partLabel;
            Mesh mesh = UnityMeshDataWriter.CreateMesh(renderData, meshLabel);
            ownedMeshes.Add(mesh);

            // Bake the complete affine transform into vertices. This preserves shear and avoids
            // negative Transform.localScale or lossy TRS decomposition in the preview object.
            AffineMeshTransformBaker.Bake(mesh, worldTransform, worldTransform.Determinant < 0.0d, meshLabel);

            Material[] materials = DocumentRenderMaterialFactory.CreateMaterials(sourcePart.Params,
                document.Palette, document.Seed, materialRoles, mesh.subMeshCount, meshLabel);
            for (int i = 0; i < materials.Length; i++)
                if (materials[i] != null) ownedMaterials.Add(materials[i]);

            if (materials.Length != mesh.subMeshCount)
                throw new InvalidOperationException("Material slot count does not match the generated Unity mesh submesh count for " + partId + ".");

            var partObject = new GameObject(partLabel) { hideFlags = PreviewHideFlags };
            partObject.transform.SetParent(previewRoot.transform, false);
            partObject.transform.localPosition = Vector3.zero;
            partObject.transform.localRotation = Quaternion.identity;
            partObject.transform.localScale = Vector3.one;

            MeshFilter filter = partObject.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            MeshRenderer renderer = partObject.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = materials;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;

            renderedPartCount++;
            vertexCount += topology.VertexCount;
            edgeCount += topology.EdgeCount;
            faceCount += topology.FaceCount;
            triangleIndexCount += renderData.IndexCount;
            surfaceSources.Add(new SurfaceSource(partLabel, partId.ToString(), topology, worldTransform));
        }

        private static void DestroyObject(UnityEngine.Object value)
        {
            if (value == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(value);
            else UnityEngine.Object.DestroyImmediate(value);
        }
    }
}
