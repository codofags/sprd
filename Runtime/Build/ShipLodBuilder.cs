using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public sealed class ShipLodBuildResult : IDisposable
    {
        private readonly List<Mesh> owned;
        public GameObject Root { get; private set; }
        public LODGroup LodGroup { get; private set; }
        public IReadOnlyList<Mesh> GeneratedMeshes { get { return owned.AsReadOnly(); } }
        public ShipLodBuildResult(GameObject root, LODGroup group, IList<Mesh> meshes)
        { Root = root; LodGroup = group; owned = new List<Mesh>(meshes); }
        public void Dispose()
        {
            if (Root != null) ShipAssemblyMeshBuilder.DestroyObject(Root);
            Root = null; LodGroup = null;
            ShipAssemblyMeshBuilder.DestroyMeshes(owned); owned.Clear();
        }
    }

    /// <summary>Builds LOD0/1/2 using conservative deterministic interior-edge collapse; open-boundary vertices are protected.</summary>
    public sealed class ShipLodBuilder
    {
        public ShipLodBuildResult Build(ShipCombinedMeshResult combined, Transform parent = null,
            float lod1Ratio = 0.68f, float lod2Ratio = 0.38f)
        {
            if (combined == null || combined.Mesh == null) throw new ArgumentNullException(nameof(combined));
            if (lod1Ratio <= 0f || lod1Ratio >= 1f || lod2Ratio <= 0f || lod2Ratio >= lod1Ratio)
                throw new ArgumentOutOfRangeException(nameof(lod1Ratio), "Ratios must satisfy 0 < LOD2 < LOD1 < 1.");
            GameObject root = new GameObject("Ship_LOD");
            if (parent != null) root.transform.SetParent(parent, false);
            List<Mesh> owned = new List<Mesh>();
            try
            {
                Mesh l0 = UnityEngine.Object.Instantiate(combined.Mesh); l0.name = combined.Mesh.name + "_LOD0"; owned.Add(l0);
                Mesh l1 = Simplify(combined.Mesh, lod1Ratio); l1.name = combined.Mesh.name + "_LOD1"; owned.Add(l1);
                Mesh l2 = Simplify(combined.Mesh, lod2Ratio); l2.name = combined.Mesh.name + "_LOD2"; owned.Add(l2);
                Renderer[] renderers = new Renderer[3];
                Mesh[] meshes = { l0, l1, l2 };
                bool hasTransparentMaterial = false;
                for (int m = 0; m < combined.Materials.Count; m++)
                {
                    ShipMaterialRole role = ShipMaterialLibrary.ResolveRole(combined.Materials[m] == null ? string.Empty : combined.Materials[m].name);
                    if (role == ShipMaterialRole.Canopy) { hasTransparentMaterial = true; break; }
                }
                for (int i = 0; i < 3; i++)
                {
                    GameObject level = new GameObject("LOD" + i);
                    level.transform.SetParent(root.transform, false);
                    MeshFilter filter = level.AddComponent<MeshFilter>(); filter.sharedMesh = meshes[i];
                    MeshRenderer renderer = level.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = CopyMaterials(combined.Materials);
                    if (hasTransparentMaterial)
                        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderers[i] = renderer;
                }
                LOD[] lods = new LOD[]
                {
                    new LOD(0.40f, new Renderer[] { renderers[0] }),
                    new LOD(0.14f, new Renderer[] { renderers[1] }),
                    new LOD(0.015f, new Renderer[] { renderers[2] })
                };
                LODGroup group = root.AddComponent<LODGroup>();
                group.SetLODs(lods); group.RecalculateBounds(); group.fadeMode = LODFadeMode.CrossFade; group.animateCrossFading = true;
                return new ShipLodBuildResult(root, group, owned);
            }
            catch
            {
                ShipAssemblyMeshBuilder.DestroyObject(root); ShipAssemblyMeshBuilder.DestroyMeshes(owned); throw;
            }
        }

        private static Material[] CopyMaterials(IReadOnlyList<Material> materials)
        {
            Material[] result = new Material[materials.Count];
            for (int i = 0; i < result.Length; i++) result[i] = materials[i];
            return result;
        }

        // Conservative simplifier: only collapses interior edges shared by exactly two triangles
        // in the same submesh. Open-boundary and material-boundary vertices are never moved.
        private static Mesh Simplify(Mesh source, float ratio)
        {
            Vector3[] v = source.vertices; int n = v.Length;
            List<int[]> submeshTris = new List<int[]>();
            for (int s = 0; s < source.subMeshCount; s++)
            {
                if (source.GetTopology(s) != MeshTopology.Triangles)
                    throw new InvalidOperationException("LOD simplification requires triangle topology in submesh " + s + ".");
                submeshTris.Add(source.GetTriangles(s));
            }
            HashSet<int> boundary = new HashSet<int>();
            Dictionary<string, int> edgeSubmeshMembership = new Dictionary<string, int>();
            List<Edge> candidates = new List<Edge>();
            for (int sub = 0; sub < source.subMeshCount; sub++)
            {
                if (source.GetTopology(sub) != MeshTopology.Triangles)
                    throw new InvalidOperationException("LOD simplification requires triangle topology in submesh " + sub + ".");
                int[] tri = submeshTris[sub];
                Dictionary<string, int> geometricUse = new Dictionary<string, int>();
                Dictionary<string, List<long>> geometricIndexEdges = new Dictionary<string, List<long>>();
                for (int t = 0; t + 2 < tri.Length; t += 3)
                {
                    AddGeometricEdge(tri[t], tri[t + 1], v, geometricUse, geometricIndexEdges);
                    AddGeometricEdge(tri[t + 1], tri[t + 2], v, geometricUse, geometricIndexEdges);
                    AddGeometricEdge(tri[t + 2], tri[t], v, geometricUse, geometricIndexEdges);
                }
                foreach (KeyValuePair<string, int> edge in geometricUse)
                {
                    int memberships; edgeSubmeshMembership.TryGetValue(edge.Key, out memberships);
                    edgeSubmeshMembership[edge.Key] = memberships + 1;
                    List<long> indexEdges = geometricIndexEdges[edge.Key];
                    if (edge.Value != 2)
                    {
                        for (int k = 0; k < indexEdges.Count; k++)
                        {
                            boundary.Add((int)(indexEdges[k] >> 32));
                            boundary.Add((int)(indexEdges[k] & 0xffffffff));
                        }
                    }
                    else
                    {
                        // Candidate edges remain index-local so baked render-corner splits at
                        // creases, material boundaries and UV seams are preserved, while the
                        // manifold/boundary classification is based on quantized positions.
                        for (int k = 0; k < indexEdges.Count; k++)
                        {
                            int ia = (int)(indexEdges[k] >> 32), ib = (int)(indexEdges[k] & 0xffffffff);
                            if (!boundary.Contains(ia) && !boundary.Contains(ib))
                                candidates.Add(new Edge(ia, ib, (v[ia] - v[ib]).sqrMagnitude));
                        }
                    }
                }
            }
            HashSet<string> materialBoundaryPositions = new HashSet<string>();
            foreach (KeyValuePair<string, int> edge in edgeSubmeshMembership)
            {
                if (edge.Value <= 1) continue;
                int separator = edge.Key.IndexOf('|');
                if (separator > 0)
                {
                    materialBoundaryPositions.Add(edge.Key.Substring(0, separator));
                    materialBoundaryPositions.Add(edge.Key.Substring(separator + 1));
                }
            }
            if (materialBoundaryPositions.Count > 0)
                for (int i = 0; i < n; i++)
                    if (materialBoundaryPositions.Contains(PositionKey(v[i]))) boundary.Add(i);
            candidates.Sort((a, b) => a.Length.CompareTo(b.Length));
            int originalTriangles = 0; for (int i = 0; i < submeshTris.Count; i++) originalTriangles += submeshTris[i].Length / 3;
            int target = Mathf.Max(4, Mathf.RoundToInt(originalTriangles * ratio));
            int[] parent = new int[n]; for (int i = 0; i < n; i++) parent[i] = i;
            int estimated = originalTriangles;
            for (int i = 0; i < candidates.Count && estimated > target; i++)
            {
                int a = Find(parent, candidates[i].A), b = Find(parent, candidates[i].B);
                if (a == b || boundary.Contains(a) || boundary.Contains(b)) continue;
                if (WouldInvertOrDegenerate(a, b, parent, v, submeshTris)) continue;
                parent[b] = a;
                estimated = Mathf.Max(0, estimated - 2);
            }

            Dictionary<int, int> remap = new Dictionary<int, int>();
            List<Vector3> nv = new List<Vector3>(); List<Vector3> nn = new List<Vector3>();
            List<Vector4> nt = new List<Vector4>(); List<Color32> nc = new List<Color32>();
            List<Vector4>[] nuv = new List<Vector4>[8]; for (int c = 0; c < 8; c++) nuv[c] = new List<Vector4>();
            Vector3[] normals = source.normals; Vector4[] tangents = source.tangents; Color32[] colors = source.colors32;
            List<Vector4>[] oldUv = new List<Vector4>[8]; for (int c = 0; c < 8; c++) { oldUv[c] = new List<Vector4>(); source.GetUVs(c, oldUv[c]); }
            for (int i = 0; i < n; i++)
            {
                int r = Find(parent, i); if (remap.ContainsKey(r)) continue;
                remap[r] = nv.Count; nv.Add(v[r]);
                nn.Add(normals != null && normals.Length == n ? normals[r] : Vector3.up);
                nt.Add(tangents != null && tangents.Length == n ? tangents[r] : new Vector4(1,0,0,1));
                Color32 color = colors != null && colors.Length == n ? colors[r] : ShipVertexChannels.Neutral;
                color.a = 255;
                nc.Add(color);
                for (int c = 0; c < 8; c++) nuv[c].Add(oldUv[c].Count == n ? oldUv[c][r] : Vector4.zero);
            }
            Mesh result = new Mesh { name = source.name + "_Simplified" };
            if (nv.Count > 65535) result.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            result.SetVertices(nv); result.SetNormals(nn); result.SetTangents(nt); result.SetColors(nc);
            for (int c = 0; c < 8; c++) result.SetUVs(c, nuv[c]);
            result.subMeshCount = submeshTris.Count;
            for (int s = 0; s < submeshTris.Count; s++)
            {
                List<int> outTris = new List<int>();
                int[] tris = submeshTris[s];
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = remap[Find(parent, tris[t])], b = remap[Find(parent, tris[t+1])], c = remap[Find(parent, tris[t+2])];
                    if (a == b || b == c || c == a) continue;
                    outTris.Add(a); outTris.Add(b); outTris.Add(c);
                }
                result.SetTriangles(outTris, s, false);
            }
            result.RecalculateBounds();
            return result;
        }

        private struct Edge { public int A, B; public float Length; public Edge(int a,int b,float l){A=Mathf.Min(a,b);B=Mathf.Max(a,b);Length=l;} }
        private static void AddGeometricEdge(int a, int b, Vector3[] vertices,
            Dictionary<string, int> use, Dictionary<string, List<long>> indexEdges)
        {
            string ka = PositionKey(vertices[a]), kb = PositionKey(vertices[b]);
            string key = string.CompareOrdinal(ka, kb) <= 0 ? ka + "|" + kb : kb + "|" + ka;
            int count; use.TryGetValue(key, out count); use[key] = count + 1;
            List<long> edges;
            if (!indexEdges.TryGetValue(key, out edges)) { edges = new List<long>(); indexEdges.Add(key, edges); }
            int lo = Mathf.Min(a, b), hi = Mathf.Max(a, b);
            long indexKey = ((long)lo << 32) | (uint)hi;
            if (!edges.Contains(indexKey)) edges.Add(indexKey);
        }
        private static string PositionKey(Vector3 p)
        {
            const float scale = 100000f;
            return Mathf.RoundToInt(p.x * scale) + "," + Mathf.RoundToInt(p.y * scale) + "," + Mathf.RoundToInt(p.z * scale);
        }
        private static bool WouldInvertOrDegenerate(int keep, int remove, int[] parent, Vector3[] vertices, List<int[]> submeshes)
        {
            for (int s = 0; s < submeshes.Count; s++)
            {
                int[] tris = submeshes[s];
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = Find(parent, tris[t]), b = Find(parent, tris[t + 1]), c = Find(parent, tris[t + 2]);
                    if (a != remove && b != remove && c != remove && a != keep && b != keep && c != keep) continue;
                    Vector3 oldNormal = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                    int na = a == remove ? keep : a, nb = b == remove ? keep : b, nc = c == remove ? keep : c;
                    if (na == nb || nb == nc || nc == na) continue;
                    Vector3 newNormal = Vector3.Cross(vertices[nb] - vertices[na], vertices[nc] - vertices[na]);
                    if (newNormal.sqrMagnitude < 1e-12f || Vector3.Dot(oldNormal, newNormal) <= 0f) return true;
                }
            }
            return false;
        }
        private static int Find(int[] p,int x){while(p[x]!=x){p[x]=p[p[x]];x=p[x];}return x;}

    }
}
