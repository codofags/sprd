using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Executes the validated AssemblyPlan and materializes its modules as a GameObject hierarchy.
    /// Each IShipModule.Build call is made exactly once per assembly node.
    /// Generated meshes are owned by ShipBuildResult; per-node paint material instances are owned
    /// by ShipRuntimeResourceOwner while shared/cache materials remain externally owned.
    /// </summary>
    public sealed class ShipAssemblyMeshBuilder
    {
        public ShipBuildResult Build(ShipGrammarResolution resolution, bool isPreview = false)
        {
            if (resolution == null) throw new ArgumentNullException(nameof(resolution));
            if (!resolution.IsValid)
                throw new InvalidOperationException("Cannot build an invalid grammar resolution. " + resolution.ToSummary());
            if (resolution.Blueprint == null || resolution.AssemblyPlan == null)
                throw new InvalidOperationException("Grammar resolution is missing Blueprint or AssemblyPlan.");

            bool strictClearance = resolution.Blueprint.DNA.AssemblyMode == ShipAssemblyMode.AerospaceStrict;
            AssemblyValidationResult validation = AssemblyValidator.Validate(resolution.AssemblyPlan,
                0.0001f, strictClearance);
            if (validation == null || !validation.IsValid)
                throw new InvalidOperationException("AssemblyPlan validation failed before mesh build: " +
                    (validation == null ? "no validation result" : validation.ToSummary()));

            ShipBuildContext context = new ShipBuildContext(resolution.Blueprint, isPreview,
                resolution.LayoutPlan, resolution.FittingPlan);
            List<Mesh> ownedMeshes = new List<Mesh>();
            List<MeshClearanceMeshSource> clearanceSources = new List<MeshClearanceMeshSource>();
            List<string> diagnostics = new List<string>();
            HashSet<string> builtNodeIds = new HashSet<string>(StringComparer.Ordinal);
            GameObject root = null;
            List<Material> ownedMaterials = new List<Material>();

            try
            {
                root = new GameObject("Ship_" + resolution.Blueprint.DNA.Family);
                ShipRuntimeResourceOwner resourceOwner = root.AddComponent<ShipRuntimeResourceOwner>();
                root.name = "Ship_" + resolution.Blueprint.DNA.Family + "_" + resolution.Blueprint.DNA.Seed;

                BuildNode(resolution.AssemblyPlan.Root, root.transform, resolution,
                    context, ownedMeshes, ownedMaterials, clearanceSources, diagnostics, builtNodeIds,
                    resourceOwner);

                if (builtNodeIds.Count != CountNodes(resolution.AssemblyPlan.Root))
                    throw new InvalidOperationException("Not every AssemblyPlan node was built exactly once.");

                ValidateGeneratedHierarchy(root, ownedMeshes.Count);
                diagnostics.Add("Final hierarchy validation passed: " + builtNodeIds.Count +
                    " assembly nodes and " + ownedMeshes.Count + " generated meshes.");

                MeshClearanceReport clearance = MeshClearanceValidator.Validate(resolution.AssemblyPlan, clearanceSources);
                diagnostics.Add("[MeshClearance] " + clearance.ToSummary());
                string collisionDiagnosticLevel = strictClearance ? "ERROR" : "ARTISTIC STACK & INTERSECT";
                for (int issueIndex = 0; issueIndex < clearance.Issues.Count; issueIndex++)
                    diagnostics.Add("[MeshClearance " + collisionDiagnosticLevel + "] " + clearance.Issues[issueIndex]);

                ShipBuildResult result = new ShipBuildResult(
                    resolution.Blueprint, resolution.AssemblyPlan, root, ownedMeshes, diagnostics, clearance);
                root = null;
                ownedMeshes = null;
                return result;
            }
            catch
            {
                if (root != null) DestroyObject(root);
                DestroyMeshes(ownedMeshes);
                if (root == null) DestroyMaterials(ownedMaterials);
                throw;
            }
        }

        private static void BuildNode(AssemblyNode node, Transform parent,
            ShipGrammarResolution resolution, ShipBuildContext context,
            List<Mesh> ownedMeshes, List<Material> ownedMaterials,
            List<MeshClearanceMeshSource> clearanceSources, List<string> diagnostics,
            HashSet<string> builtNodeIds, ShipRuntimeResourceOwner resourceOwner)
        {
            if (node == null) throw new InvalidOperationException("AssemblyPlan contains a null node.");
            if (!builtNodeIds.Add(node.NodeId))
                throw new InvalidOperationException("Duplicate AssemblyPlan node ID '" + node.NodeId + "'.");

            IShipModule module;
            if (!resolution.TryGetModule(node.NodeId, out module) || module == null)
                throw new InvalidOperationException("No IShipModule instance is mapped to AssemblyPlan node '" +
                    node.NodeId + "'.");

            if (!string.Equals(module.ModuleId, node.ModuleId, StringComparison.Ordinal) ||
                module.NodeType != node.NodeType)
                throw new InvalidOperationException("Module metadata does not match AssemblyPlan node '" + node.NodeId + "'.");

            ModuleValidationResult moduleValidation = module.Validate(context);
            if (moduleValidation == null || !moduleValidation.IsValid)
                throw new InvalidOperationException("Module '" + node.NodeId + "' failed build-time validation: " +
                    (moduleValidation == null ? "null validation result" : string.Join("; ", moduleValidation.Errors)));

            GameObject nodeObject = new GameObject(node.NodeId + "_" + node.ModuleId);
            Transform nodeTransform = nodeObject.transform;
            nodeTransform.SetParent(parent, false);
            nodeTransform.localPosition = node.LocalTransform.Position;
            nodeTransform.localRotation = node.LocalTransform.Rotation;
            nodeTransform.localScale = node.LocalTransform.Scale;

            // This is the only Build invocation for this node. Never rebuild to obtain bounds/materials.
            ModuleBuildResult build = ModuleGeometryBuilder.Build(module, context, node.NodeId);
            if (build == null)
                throw new InvalidOperationException("Module '" + node.NodeId + "' returned a null ModuleBuildResult.");
            // Put every post-Build operation under the ownership guard. Even a metadata mismatch
            // must release the ModuleBuildResult and its topology payloads.
            try
            {
                if (!string.Equals(build.ModuleId, module.ModuleId, StringComparison.Ordinal))
                    throw new InvalidOperationException("ModuleBuildResult.ModuleId mismatch for node '" + node.NodeId + "'.");

                // Topology-backed parts are baked at this boundary. Do not touch the lazy legacy
                // Mesh compatibility view here: that would create and immediately discard caches.
                IReadOnlyList<ModuleGeometryPart> geometryParts = build.GeometryParts;
                int topologyCount = geometryParts == null ? 0 : geometryParts.Count;
                int meshCount = build.MeshCount;
                int materialCount = build.Materials == null ? 0 : build.Materials.Count;
                if (meshCount == 0)
                    throw new InvalidOperationException("Module '" + node.NodeId + "' produced no meshes.");
                // Compatibility assignments remain one-per-output for legacy callers. Topology
                // parts may carry an authoritative slot map consumed by the multi-submesh baker.
                if (materialCount != meshCount)
                    throw new InvalidOperationException("Module '" + node.NodeId + "' produced " + meshCount +
                        " meshes but " + materialCount + " compatibility material assignments.");
                if (topologyCount > meshCount)
                    throw new InvalidOperationException("Module '" + node.NodeId + "' reports more topology parts than meshes.");

                for (int i = 0; i < meshCount; i++)
            {
                Mesh mesh;
                if (i < topologyCount)
                {
                    ModuleGeometryPart part = geometryParts[i];
                    if (part == null || part.Topology == null)
                        throw new InvalidOperationException("Module '" + node.NodeId + "' contains a null topology part at index " + i + ".");
                    RenderMeshData renderData;
                    string bakeError;
                    if (!part.TryGetRenderData(out renderData, out bakeError))
                        throw new InvalidOperationException("Topology render-data preparation failed for '" + part.PartId + "': " + bakeError);
                    part.ReleaseRenderMeshCache();
                    if (!UnityMeshDataWriter.TryCreateMesh(renderData, part.PartId, out mesh, out bakeError))
                        throw new InvalidOperationException("Central assembly bake failed for '" + part.PartId + "': " + bakeError);
                }
                else
                {
                    mesh = build.GetLegacyMesh(i - topologyCount);
                }

                if (mesh == null)
                    throw new InvalidOperationException("Module '" + node.NodeId + "' produced a null mesh at index " + i + ".");
                if (ownedMeshes.Contains(mesh))
                    throw new InvalidOperationException("A generated Mesh instance was returned more than once: '" + mesh.name + "'.");
                ownedMeshes.Add(mesh);

                if (mesh.vertexCount == 0 || mesh.subMeshCount == 0)
                    throw new InvalidOperationException("Module '" + node.NodeId + "' produced an empty mesh at index " + i + ".");
                EnsureNeutralVertexColors(mesh);

                Material[] slotMaterials;
                if (i < topologyCount && geometryParts[i].Materials != null && geometryParts[i].Materials.Count > 0)
                {
                    IReadOnlyList<Material> partMaterials = geometryParts[i].Materials;
                    if (partMaterials.Count != mesh.subMeshCount)
                        throw new InvalidOperationException("Topology part '" + geometryParts[i].PartId + "' has " +
                            partMaterials.Count + " material entries but its baked mesh has " + mesh.subMeshCount + " submeshes.");
                    slotMaterials = new Material[partMaterials.Count];
                    for (int slot = 0; slot < partMaterials.Count; slot++)
                    {
                        slotMaterials[slot] = partMaterials[slot];
                        if (slotMaterials[slot] == null && mesh.GetIndexCount(slot) > 0)
                            throw new InvalidOperationException("Topology part '" + geometryParts[i].PartId +
                                "' has no material for populated submesh " + slot + ".");
                    }
                }
                else
                {
                    Material fallback = i < materialCount ? build.Materials[i] : null;
                    if (fallback == null)
                        throw new InvalidOperationException("Module '" + node.NodeId + "' produced no valid material for part index " + i + ".");
                    if (mesh.subMeshCount != 1)
                        throw new InvalidOperationException("Legacy mesh '" + mesh.name + "' has " + mesh.subMeshCount +
                            " submeshes but only one compatibility material assignment.");
                    slotMaterials = new[] { fallback };
                }

                GameObject meshObject = new GameObject(string.IsNullOrEmpty(mesh.name) ? "Mesh_" + i : mesh.name);
                Transform meshTransform = meshObject.transform;
                meshTransform.SetParent(nodeTransform, false);
                MeshFilter filter = meshObject.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                MeshRenderer renderer = meshObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterials = slotMaterials;
                ShipBlueprintNode blueprintNode = resolution.Blueprint.FindNode(node.NodeId);
                if (blueprintNode != null && blueprintNode.PaintSpec != null && blueprintNode.PaintSpec.enabled &&
                    !IsProtectedPaintRole(mesh.name))
                    ApplyPartPaint(renderer, blueprintNode.PaintSpec, mesh.name, ownedMaterials, resourceOwner);
                // Clearance consumes the exact same baked snapshot that is rendered; no second geometry build.
                clearanceSources.Add(new MeshClearanceMeshSource(node.NodeId, mesh, meshTransform.localToWorldMatrix));
            }
            }
            finally
            {
                // ModuleBuildResult owns topology payloads and their temporary render caches.
                // Render meshes created/transferred above are now owned by ShipBuildResult.
                build.Dispose();
            }

            for (int i = 0; i < build.Diagnostics.Count; i++)
                diagnostics.Add("[" + node.NodeId + "] " + build.Diagnostics[i]);

            for (int i = 0; i < node.Children.Count; i++)
                BuildNode(node.Children[i], nodeTransform, resolution, context,
                    ownedMeshes, ownedMaterials, clearanceSources, diagnostics, builtNodeIds,
                    resourceOwner);
        }


        private static void EnsureNeutralVertexColors(Mesh mesh)
        {
            if (mesh == null || mesh.vertexCount == 0) return;
            Color32[] colors = mesh.colors32;
            if (colors != null && colors.Length == mesh.vertexCount) return;
            Color32 neutral = ShipVertexChannels.Neutral;
            colors = new Color32[mesh.vertexCount];
            for (int i = 0; i < colors.Length; i++) colors[i] = neutral;
            mesh.colors32 = colors;
        }

        private static bool IsProtectedPaintRole(string meshName)
        {
            if (string.IsNullOrEmpty(meshName)) return false;
            return meshName.IndexOf("Canopy", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static void ApplyPartPaint(MeshRenderer renderer, PartPaintSpec source, string meshName,
            List<Material> ownedMaterials, ShipRuntimeResourceOwner resourceOwner)
        {
            if (renderer == null || source == null || !source.enabled) return;
            PartPaintSpec paint = source.Clone();
            paint.Sanitize();
            Material[] sourceMaterials = renderer.sharedMaterials;
            Material[] paintedMaterials = new Material[sourceMaterials.Length];
            for (int i = 0; i < sourceMaterials.Length; i++)
            {
                Material sourceMaterial = sourceMaterials[i];
                if (sourceMaterial == null) continue;
                Material instance = new Material(sourceMaterial)
                {
                    name = sourceMaterial.name + " (Part Paint)"
                };
                Color roleBase = paint.baseColor;
                if (!string.IsNullOrEmpty(meshName))
                {
                    if (meshName.IndexOf("DarkMetal", StringComparison.OrdinalIgnoreCase) >= 0)
                        roleBase = Color.Lerp(paint.baseColor, Color.black, 0.62f);
                    else if (meshName.IndexOf("BareMetal", StringComparison.OrdinalIgnoreCase) >= 0)
                        roleBase = Color.Lerp(paint.baseColor, new Color(.55f, .60f, .66f, 1f), .48f);
                    else if (meshName.IndexOf("Structure", StringComparison.OrdinalIgnoreCase) >= 0)
                        roleBase = Color.Lerp(paint.baseColor, Color.black, .28f);
                }
                SetColorIfPresent(instance, "_BaseColor", roleBase);
                SetColorIfPresent(instance, "_Color", roleBase);
                SetColorIfPresent(instance, "_StructureColor", Color.Lerp(roleBase, paint.coatColor, paint.coatAmount));
                SetColorIfPresent(instance, "_PartCoatColor", paint.coatColor);
                SetColorIfPresent(instance, "_PartDetailColor", paint.detailColor);
                SetFloatIfPresent(instance, "_PartPattern", (float)paint.pattern);
                SetFloatIfPresent(instance, "_PartCoatAmount", paint.coatAmount > 0f ? paint.coatAmount : 0f);
                switch (paint.finish)
                {
                    case PartPaintFinish.Metallic:
                        SetFloatIfPresent(instance, "_Metallic", 0.88f);
                        SetFloatIfPresent(instance, "_Glossiness", 0.72f);
                        SetFloatIfPresent(instance, "_Smoothness", 0.72f); break;
                    case PartPaintFinish.Matte:
                        SetFloatIfPresent(instance, "_Metallic", 0.04f);
                        SetFloatIfPresent(instance, "_Glossiness", 0.22f);
                        SetFloatIfPresent(instance, "_Smoothness", 0.22f); break;
                    case PartPaintFinish.Chrome:
                        SetFloatIfPresent(instance, "_Metallic", 1f);
                        SetFloatIfPresent(instance, "_Glossiness", 0.96f);
                        SetFloatIfPresent(instance, "_Smoothness", 0.96f); break;
                    default:
                        SetFloatIfPresent(instance, "_Metallic", 0.72f);
                        SetFloatIfPresent(instance, "_Glossiness", 0.58f);
                        SetFloatIfPresent(instance, "_Smoothness", 0.58f); break;
                }
                paintedMaterials[i] = instance;
                ownedMaterials.Add(instance);
                if (resourceOwner != null) resourceOwner.Own(instance);
            }
            renderer.sharedMaterials = paintedMaterials;
        }

        private static void SetColorIfPresent(Material material, string property, Color value)
        { if (material != null && material.HasProperty(property)) material.SetColor(property, value); }

        private static void SetFloatIfPresent(Material material, string property, float value)
        { if (material != null && material.HasProperty(property)) material.SetFloat(property, value); }

        private static void DestroyMaterials(IList<Material> materials)
        {
            if (materials == null) return;
            for (int i = 0; i < materials.Count; i++)
            {
                if (materials[i] == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(materials[i]);
                else UnityEngine.Object.DestroyImmediate(materials[i]);
            }
        }

        private static void ValidateGeneratedHierarchy(GameObject root, int expectedMeshCount)
        {
            if (root == null) throw new InvalidOperationException("Generated ship root GameObject is missing.");
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
            MeshRenderer[] renderers = root.GetComponentsInChildren<MeshRenderer>(true);
            if (filters.Length != expectedMeshCount || renderers.Length != expectedMeshCount)
                throw new InvalidOperationException("Generated hierarchy component counts do not match owned Mesh count. " +
                    "Expected " + expectedMeshCount + ", MeshFilters " + filters.Length +
                    ", MeshRenderers " + renderers.Length + ".");

            for (int i = 0; i < filters.Length; i++)
            {
                if (filters[i] == null || filters[i].sharedMesh == null)
                    throw new InvalidOperationException("Generated hierarchy contains a MeshFilter without a Mesh.");
                MeshRenderer renderer = filters[i].GetComponent<MeshRenderer>();
                if (renderer == null || renderer.sharedMaterial == null)
                    throw new InvalidOperationException("Generated hierarchy contains a MeshFilter without a valid MeshRenderer material.");
            }
        }

        private static int CountNodes(AssemblyNode node)
        {
            if (node == null) return 0;
            int count = 1;
            for (int i = 0; i < node.Children.Count; i++) count += CountNodes(node.Children[i]);
            return count;
        }

        internal static void DestroyMeshes(IList<Mesh> meshes)
        {
            if (meshes == null) return;
            HashSet<Mesh> destroyed = new HashSet<Mesh>();
            for (int i = 0; i < meshes.Count; i++)
            {
                Mesh mesh = meshes[i];
                if (mesh == null || !destroyed.Add(mesh)) continue;
                DestroyObject(mesh);
            }
        }

        internal static void DestroyObject(UnityEngine.Object target)
        {
            if (target == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(target);
            else UnityEngine.Object.DestroyImmediate(target);
        }
    }

    /// <summary>Owns generated hierarchy, meshes and per-node paint material instances.</summary>
    public sealed class ShipBuildResult : IDisposable
    {
        private readonly List<Mesh> ownedMeshes;
        private readonly List<string> diagnostics;
        private bool disposed;

        public ShipBlueprintV6 Blueprint { get; private set; }
        public AssemblyPlan AssemblyPlan { get; private set; }
        public GameObject GameObject { get; private set; }
        public IReadOnlyList<string> Diagnostics { get { return diagnostics.AsReadOnly(); } }
        public MeshClearanceReport MeshClearance { get; private set; }
        public bool IsDisposed { get { return disposed; } }

        internal ShipBuildResult(ShipBlueprintV6 blueprint, AssemblyPlan assemblyPlan,
            GameObject gameObject, IList<Mesh> meshes, IList<string> diagnostics, MeshClearanceReport meshClearance)
        {
            Blueprint = blueprint ?? throw new ArgumentNullException(nameof(blueprint));
            AssemblyPlan = assemblyPlan ?? throw new ArgumentNullException(nameof(assemblyPlan));
            GameObject = gameObject != null ? gameObject : throw new ArgumentNullException(nameof(gameObject));
            ownedMeshes = meshes == null ? new List<Mesh>() : new List<Mesh>(meshes);
            this.diagnostics = diagnostics == null ? new List<string>() : new List<string>(diagnostics);
            MeshClearance = meshClearance;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            ShipAssemblyMeshBuilder.DestroyObject(GameObject);
            GameObject = null;
            ShipAssemblyMeshBuilder.DestroyMeshes(ownedMeshes);
            ownedMeshes.Clear();
        }
    }
}
