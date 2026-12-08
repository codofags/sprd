using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>End-to-end runtime v6 build: grammar -> hierarchy -> bake -> combine -> LOD.</summary>
    public sealed class ShipBuildPipeline
    {
        public ShipBuildResult Build(ShipGrammarResolution resolution, bool isPreview = false)
        {
            ShipBuildResult result = new ShipAssemblyMeshBuilder().Build(resolution, isPreview);
            try
            {
                if (!isPreview && resolution.Blueprint.DNA.AssemblyMode == ShipAssemblyMode.AerospaceStrict &&
                    result.MeshClearance != null && !result.MeshClearance.IsValid)
                    throw new InvalidOperationException("Ship build rejected because actual module meshes intersect: " +
                        result.MeshClearance.ToDetailedSummary());

                ShipRuntimeResourceOwner owner = result.GameObject.GetComponent<ShipRuntimeResourceOwner>();
                if (owner == null) owner = result.GameObject.AddComponent<ShipRuntimeResourceOwner>();
                new VertexDataBaker().BakeHierarchy(result.GameObject);
                ShipDecalAssembler.Build(result.GameObject, result.Blueprint);
                ShipCombinedMeshResult combined = new ShipMeshCombiner().Combine(result.GameObject,
                    "Ship_" + resolution.Blueprint.DNA.Family + "_Combined");
                owner.Own(combined.Mesh);
                // Bake contact shadows between separate modules after all opaque geometry has
                // been transformed into one ship-local mesh, but before LOD simplification.
                new CombinedShipAmbientOcclusionBaker().Bake(combined.Mesh);
                MeshRenderer[] sourceRenderers = new List<MeshRenderer>(combined.IncludedRenderers).ToArray();
                ShipLodBuildResult lod = new ShipLodBuilder().Build(combined, result.GameObject.transform);
                foreach (Mesh mesh in lod.GeneratedMeshes) owner.Own(mesh);

                for (int i = 0; i < sourceRenderers.Length; i++)
                    if (sourceRenderers[i] != null) sourceRenderers[i].enabled = false;

                ShipPrefabMetadata metadata = result.GameObject.GetComponent<ShipPrefabMetadata>();
                if (metadata == null) metadata = result.GameObject.AddComponent<ShipPrefabMetadata>();
                metadata.Set(ShipBlueprintSerializer.ToJson(result.Blueprint), ShipPrefabMetadata.CurrentPackageVersion);
                return result;
            }
            catch
            {
                result.Dispose();
                throw;
            }
        }
    }
}
