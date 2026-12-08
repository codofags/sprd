using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public sealed class ShipCombinedMeshResult
    {
        public Mesh Mesh { get; private set; }
        public IReadOnlyList<Material> Materials { get; private set; }
        public IReadOnlyList<MeshRenderer> IncludedRenderers { get; private set; }
        public ShipCombinedMeshResult(Mesh mesh, IList<Material> materials, IList<MeshRenderer> includedRenderers = null)
        {
            Mesh = mesh; Materials = new List<Material>(materials).AsReadOnly();
            IncludedRenderers = includedRenderers == null ? new List<MeshRenderer>().AsReadOnly() : new List<MeshRenderer>(includedRenderers).AsReadOnly();
        }
    }

    /// <summary>Combines hierarchy geometry into one mesh while retaining UV0-UV7, colors, normals, tangents and material submeshes.</summary>
    public sealed class ShipMeshCombiner
    {
        private sealed class Source
        {
            public Mesh Mesh; public Matrix4x4 Matrix; public Material[] Materials;
        }

        public ShipCombinedMeshResult Combine(GameObject root, string meshName = "Ship_Combined")
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
            List<Source> sources = new List<Source>();
            List<MeshRenderer> includedRenderers = new List<MeshRenderer>();
            SortedDictionary<int, Material> materialMap = new SortedDictionary<int, Material>();
            Dictionary<Material, int> materialIds = new Dictionary<Material, int>();
            List<Vector3> vertices = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector4> tangents = new List<Vector4>();
            List<Color32> colors = new List<Color32>();
            List<Vector4>[] uvs = new List<Vector4>[8];
            for (int c = 0; c < 8; c++) uvs[c] = new List<Vector4>();
            List<List<int>> trianglesByMaterial = new List<List<int>>();

            for (int f = 0; f < filters.Length; f++)
            {
                MeshFilter filter = filters[f];
                if (filter.sharedMesh == null) continue;
                Mesh mesh = filter.sharedMesh;
                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (renderer == null) throw new InvalidOperationException("MeshFilter has no MeshRenderer: " + filter.name);
                Material[] mats = renderer.sharedMaterials;
                if (mats.Length != mesh.subMeshCount)
                    throw new InvalidOperationException("Material/submesh count mismatch on " + filter.name + ".");
                if (!IsOpaqueBatchable(filter, renderer, mats)) continue;
                includedRenderers.Add(renderer);
                Source source = new Source { Mesh = mesh, Matrix = root.transform.worldToLocalMatrix * filter.transform.localToWorldMatrix, Materials = mats };
                sources.Add(source);

                Vector3[] sv = mesh.vertices; vertices.AddRange(TransformVertices(sv, source.Matrix));
                Matrix4x4 normalMatrix = source.Matrix.inverse.transpose;
                Vector3[] sn = mesh.normals;
                if (sn != null && sn.Length == sv.Length)
                    for (int i = 0; i < sn.Length; i++) normals.Add(normalMatrix.MultiplyVector(sn[i]).normalized);
                else for (int i = 0; i < sv.Length; i++) normals.Add(Vector3.up);
                Vector4[] st = mesh.tangents;
                if (st != null && st.Length == sv.Length)
                    for (int i = 0; i < st.Length; i++)
                    {
                        Vector3 d = source.Matrix.MultiplyVector(new Vector3(st[i].x, st[i].y, st[i].z)).normalized;
                        tangents.Add(new Vector4(d.x, d.y, d.z, st[i].w));
                    }
                else for (int i = 0; i < sv.Length; i++) tangents.Add(new Vector4(1, 0, 0, 1));
                Color32[] sc = mesh.colors32;
                if (sc != null && sc.Length == sv.Length)
                {
                    for (int i = 0; i < sc.Length; i++)
                    {
                        Color32 color = sc[i];
                        color.a = 255;
                        colors.Add(color);
                    }
                }
                else for (int i = 0; i < sv.Length; i++) colors.Add(ShipVertexChannels.Neutral);
                for (int c = 0; c < 8; c++)
                {
                    List<Vector4> channel = new List<Vector4>(); mesh.GetUVs(c, channel);
                    if (channel.Count == sv.Length) uvs[c].AddRange(channel);
                    else for (int i = 0; i < sv.Length; i++) uvs[c].Add(Vector4.zero);
                }
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    Material mat = mats[s];
                    if (mat == null) throw new InvalidOperationException("Null material assigned to submesh " + s + " on " + filter.name + ".");
                    if (mesh.GetTopology(s) != MeshTopology.Triangles)
                        throw new InvalidOperationException("Unsupported topology " + mesh.GetTopology(s) + " on submesh " + s + " of " + filter.name + "; ShipMeshCombiner requires triangle submeshes.");
                    int id;
                    if (!materialIds.TryGetValue(mat, out id))
                    {
                        id = materialIds.Count; materialIds.Add(mat, id);
                        materialMap.Add(id, mat); trianglesByMaterial.Add(new List<int>());
                    }
                    int[] tris = mesh.GetTriangles(s);
                    int offset = vertices.Count - sv.Length;
                    List<int> dst = trianglesByMaterial[id];
                    for (int t = 0; t < tris.Length; t++) dst.Add(offset + tris[t]);
                }
            }

            if (vertices.Count == 0) throw new InvalidOperationException("No renderable meshes found under root.");
            Mesh combined = new Mesh { name = meshName };
            if (vertices.Count > 65535) combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            combined.SetVertices(vertices); combined.SetNormals(normals); combined.SetTangents(tangents); combined.SetColors(colors);
            for (int c = 0; c < 8; c++) combined.SetUVs(c, uvs[c]);
            combined.subMeshCount = trianglesByMaterial.Count;
            for (int s = 0; s < trianglesByMaterial.Count; s++) combined.SetTriangles(trianglesByMaterial[s], s, false);
            combined.RecalculateBounds();
            List<Material> materials = new List<Material>();
            foreach (KeyValuePair<int, Material> pair in materialMap) materials.Add(pair.Value);
            return new ShipCombinedMeshResult(combined, materials, includedRenderers);
        }

        private static bool IsOpaqueBatchable(MeshFilter filter, MeshRenderer renderer, Material[] materials)
        {
            if (filter.GetComponent<ShipRenderLayerMarker>() != null ||
                filter.GetComponent<GeneratedShipDecal>() != null) return false;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null) return false;
                string renderType = material.GetTag("RenderType", false, string.Empty);
                ShipMaterialRole role = ShipMaterialLibrary.ResolveRole(material.name);
                if (role == ShipMaterialRole.Decal || role == ShipMaterialRole.Canopy ||
                    material.renderQueue >= 3000 || string.Equals(renderType, "Transparent", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f) return false;
                if (material.HasProperty("_Mode") && material.GetFloat("_Mode") >= 2f) return false;
            }
            return true;
        }

        private static Vector3[] TransformVertices(Vector3[] source, Matrix4x4 matrix)
        {
            Vector3[] result = new Vector3[source.Length];
            for (int i = 0; i < source.Length; i++) result[i] = matrix.MultiplyPoint3x4(source[i]);
            return result;
        }
    }
}
