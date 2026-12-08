using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Owns runtime-created meshes attached after the initial assembly build.</summary>
    [DisallowMultipleComponent]
    public sealed class ShipRuntimeResourceOwner : MonoBehaviour
    {
        private List<Mesh> meshes = new List<Mesh>();
        private List<Material> materials = new List<Material>();
        public void Own(Mesh mesh) { if (mesh != null && !meshes.Contains(mesh)) meshes.Add(mesh); }
        public void Own(Material material) { if (material != null && !materials.Contains(material)) materials.Add(material); }
        private void OnDestroy()
        {
            if (meshes != null) { ShipAssemblyMeshBuilder.DestroyMeshes(meshes); meshes.Clear(); }
            if (materials != null)
            {
                for (int i = 0; i < materials.Count; i++)
                {
                    if (materials[i] == null) continue;
                    if (Application.isPlaying) Destroy(materials[i]);
                    else DestroyImmediate(materials[i]);
                }
                materials.Clear();
            }
        }
    }

}
