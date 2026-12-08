using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public sealed class VertexDataBakeOptions
    {
        public bool GenerateMissingUv0 = true;
        public bool GenerateMissingNormals = true;
        public bool GenerateTangents = true;
        public bool GenerateAmbientOcclusion = true;
        public float AmbientOcclusionRadius = 0f;
        public float AmbientOcclusionStrength = 0.65f;
        public bool RejectAlreadyBaked = true;
        public bool BakeOverNeutralChannels = true;
    }

    /// <summary>
    /// Deterministic channel completion. Existing UVs and authored RGB surface channels are preserved;
    /// reserved vertex alpha is always normalized to 255. UV3.x stores exact integer PanelId metadata
    /// (float-exact up to 16,777,216). Neutral RGB channels receive geometric edge-wear and mesh-space AO.
    /// </summary>
    public sealed class VertexDataBaker
    {
        public const int SchemaVersion = 1;

        public Mesh Bake(Mesh source, ShipMeshSurfaceMetadata metadata = null,
            VertexDataBakeOptions options = null)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            options = options ?? new VertexDataBakeOptions();
            if (options.RejectAlreadyBaked && source.name.EndsWith("_Baked", StringComparison.Ordinal))
                throw new InvalidOperationException("Mesh appears already baked. Bake the original source mesh exactly once.");

            Mesh mesh = UnityEngine.Object.Instantiate(source);
            mesh.name = source.name + "_Baked";
            try
            {
                int count = mesh.vertexCount;
                if (count == 0) throw new InvalidOperationException("Cannot bake an empty mesh.");
                if (options.GenerateMissingNormals && (mesh.normals == null || mesh.normals.Length != count))
                    mesh.RecalculateNormals();

                List<Vector4> uv0 = new List<Vector4>();
                mesh.GetUVs(0, uv0);
                if (options.GenerateMissingUv0 && uv0.Count != count)
                {
                    Vector3[] vertices = mesh.vertices;
                    Vector3 min = vertices[0], max = vertices[0];
                    for (int i = 1; i < count; i++) { min = Vector3.Min(min, vertices[i]); max = Vector3.Max(max, vertices[i]); }
                    Vector3 size = max - min;
                    uv0.Clear();
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 v = vertices[i];
                        float u = size.x >= size.z ? (v.x - min.x) / Mathf.Max(size.x, 0.0001f) : (v.z - min.z) / Mathf.Max(size.z, 0.0001f);
                        float w = (v.y - min.y) / Mathf.Max(size.y, 0.0001f);
                        uv0.Add(new Vector4(u, w, 0f, 0f));
                    }
                    mesh.SetUVs(0, uv0);
                }

                Color32[] colors = mesh.colors32;
                bool hasColors = colors != null && colors.Length == count;
                bool neutralChannels = hasColors && IsNeutralSurfaceChannels(colors);
                if (!hasColors || (options.BakeOverNeutralChannels && neutralChannels))
                    colors = BakeDefaultSurfaceColors(mesh, options);
                // Respect authored metadata where supplied; otherwise preserve source channels.
                if (metadata != null)
                {
                    int[] ids = metadata.PanelIds;
                    ShipSurfaceAttributes[] attrs = metadata.Attributes;
                    if (ids != null && ids.Length != 0 && ids.Length != count)
                        throw new InvalidOperationException("PanelId metadata count must equal Mesh.vertexCount.");
                    if (attrs != null && attrs.Length != 0 && attrs.Length != count)
                        throw new InvalidOperationException("Surface attribute count must equal Mesh.vertexCount.");
                    for (int i = 0; i < count; i++)
                    {
                        if (attrs != null && attrs.Length == count) colors[i] = attrs[i].ToVertexColor();
                    }
                }
                // Alpha is retired from the v6 vertex contract. Normalize retired alpha-mask
                // payloads and every authored source color to the reserved neutral value.
                for (int i = 0; i < colors.Length; i++)
                {
                    Color32 color = colors[i];
                    color.a = 255;
                    colors[i] = color;
                }
                mesh.colors32 = colors;

                // UV3 is reserved by v6 for integer-exact PanelId metadata.
                List<Vector4> uv3 = new List<Vector4>();
                mesh.GetUVs(3, uv3);
                if (metadata != null)
                {
                    int[] panelIds = metadata.PanelIds;
                    ShipSurfaceAttributes[] attrs = metadata.Attributes;
                    bool hasIds = panelIds != null && panelIds.Length == count;
                    bool hasAttrs = attrs != null && attrs.Length == count;
                    if (hasIds || hasAttrs)
                    {
                        uv3.Clear();
                        for (int i = 0; i < count; i++)
                        {
                            int panelId = hasIds ? panelIds[i] : attrs[i].PanelId;
                            uv3.Add(new Vector4(Mathf.Clamp(panelId, 0, 16777216), 0f, 0f, 0f));
                        }
                        mesh.SetUVs(3, uv3);
                    }
                }
                else if (uv3.Count != 0 && uv3.Count != count)
                    throw new InvalidOperationException("Existing UV3 channel has an invalid vertex count.");

                if (options.GenerateTangents)
                {
                    Vector4[] tangents = mesh.tangents;
                    if (tangents == null || tangents.Length != count)
                    {
                        List<Vector4> uv = new List<Vector4>();
                        mesh.GetUVs(0, uv);
                        if (uv.Count == count) mesh.RecalculateTangents();
                    }
                }
                mesh.RecalculateBounds();
                return mesh;
            }
            catch
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
                else UnityEngine.Object.DestroyImmediate(mesh);
                throw;
            }
        }


        private static bool IsNeutralSurfaceChannels(Color32[] colors)
        {
            for (int i = 0; i < colors.Length; i++)
                if (colors[i].r != 0 || colors[i].g != 255 || colors[i].b != 255) return false;
            return true;
        }

        private static Color32[] BakeDefaultSurfaceColors(Mesh mesh, VertexDataBakeOptions options)
        {
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            int count = vertices.Length;
            float[] edge = new float[count];
            List<HashSet<int>> adjacency = new List<HashSet<int>>(count);
            for (int i = 0; i < count; i++) adjacency.Add(new HashSet<int>());
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] tris = mesh.GetTriangles(sub);
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    Link(adjacency, tris[t], tris[t+1]); Link(adjacency, tris[t+1], tris[t+2]); Link(adjacency, tris[t+2], tris[t]);
                }
            }
            for (int i = 0; i < count; i++)
            {
                float curvature = 0f;
                foreach (int neighbour in adjacency[i])
                    curvature = Mathf.Max(curvature, 1f - Mathf.Clamp01(Vector3.Dot(normals[i], normals[neighbour])));
                edge[i] = Mathf.Clamp01(curvature * 0.5f);
            }

            List<int[]> triangleSets = new List<int[]>();
            int triangleCount = 0;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] triangles = mesh.GetTriangles(sub);
                triangleSets.Add(triangles);
                triangleCount += triangles.Length / 3;
            }
            TriangleSpatialGrid spatialGrid = options.GenerateAmbientOcclusion && triangleCount > 0
                ? new TriangleSpatialGrid(vertices, triangleSets, mesh.bounds) : null;
            float[] ao = new float[count];
            for (int i = 0; i < count; i++) ao[i] = 1f;
            if (options.GenerateAmbientOcclusion)
            {
                float radius = options.AmbientOcclusionRadius > 0f
                    ? options.AmbientOcclusionRadius : Mathf.Max(mesh.bounds.size.magnitude * 0.18f, 0.01f);
                Vector3[] dirs = {
                    new Vector3(1,1,0).normalized, new Vector3(-1,1,0).normalized,
                    new Vector3(0,1,1).normalized, new Vector3(0,1,-1).normalized,
                    new Vector3(1,0,1).normalized, new Vector3(-1,0,1).normalized,
                    new Vector3(1,1,1).normalized, new Vector3(-1,1,1).normalized
                };
                for (int i = 0; i < count; i++)
                {
                    int rays = 0, hits = 0;
                    for (int d = 0; d < dirs.Length; d++)
                    {
                        Vector3 direction = Vector3.Dot(dirs[d], normals[i]) >= 0f ? dirs[d] : -dirs[d];
                        if (Vector3.Dot(direction, normals[i]) <= 0.05f) continue;
                        rays++;
                        Vector3 origin = vertices[i] + normals[i] * 0.0005f;
                        if (spatialGrid != null && spatialGrid.Occluded(origin, direction, radius, vertices, i)) hits++;
                    }
                    if (rays > 0) ao[i] = Mathf.Clamp01(1f - (float)hits / rays * options.AmbientOcclusionStrength);
                }
            }
            Color32[] result = new Color32[count];
            for (int i = 0; i < count; i++) result[i] = ShipVertexChannels.Create(edge[i], ao[i], 1f);
            return result;
        }

        private static void Link(List<HashSet<int>> adjacency, int a, int b)
        { if (a == b) return; adjacency[a].Add(b); adjacency[b].Add(a); }

        /// <summary>
        /// Uniform spatial hash for AO ray candidates. Triangle AABBs are inserted into overlapped
        /// cells; rays sample at less than half a cell width, so no traversed cell can be skipped.
        /// Exact occlusion is still decided by RayTriangle (the grid is only a broad phase).
        /// </summary>
        private sealed class TriangleSpatialGrid
        {
            private struct TriangleRef { public int A, B, C; }
            private readonly Vector3 min;
            private readonly Vector3 cellSize;
            private readonly int dimension;
            private readonly Dictionary<int, List<int>> cells = new Dictionary<int, List<int>>();
            private readonly List<TriangleRef> triangles = new List<TriangleRef>();
            private readonly int[] visitStamp;
            private int currentStamp;

            public TriangleSpatialGrid(Vector3[] vertices, List<int[]> triangleSets, Bounds bounds)
            {
                min = bounds.min;
                int total = 0;
                for (int i = 0; i < triangleSets.Count; i++) total += triangleSets[i].Length / 3;
                dimension = Mathf.Clamp(Mathf.CeilToInt(Mathf.Pow(Mathf.Max(1, total) * 0.45f, 1f / 3f)), 4, 18);
                Vector3 size = bounds.size;
                cellSize = new Vector3(Mathf.Max(size.x / dimension, 0.001f),
                    Mathf.Max(size.y / dimension, 0.001f), Mathf.Max(size.z / dimension, 0.001f));

                for (int sub = 0; sub < triangleSets.Count; sub++)
                {
                    int[] indices = triangleSets[sub];
                    for (int t = 0; t + 2 < indices.Length; t += 3)
                    {
                        int a = indices[t], b = indices[t + 1], c = indices[t + 2];
                        if (a < 0 || b < 0 || c < 0 || a >= vertices.Length || b >= vertices.Length || c >= vertices.Length)
                            continue;
                        int id = triangles.Count;
                        triangles.Add(new TriangleRef { A = a, B = b, C = c });
                        Vector3 triMin = Vector3.Min(vertices[a], Vector3.Min(vertices[b], vertices[c]));
                        Vector3 triMax = Vector3.Max(vertices[a], Vector3.Max(vertices[b], vertices[c]));
                        Vector3Int lo = Cell(triMin), hi = Cell(triMax);
                        for (int x = lo.x; x <= hi.x; x++)
                            for (int y = lo.y; y <= hi.y; y++)
                                for (int z = lo.z; z <= hi.z; z++)
                                {
                                    int key = Key(x, y, z);
                                    List<int> bucket;
                                    if (!cells.TryGetValue(key, out bucket))
                                    { bucket = new List<int>(4); cells.Add(key, bucket); }
                                    bucket.Add(id);
                                }
                    }
                }
                visitStamp = new int[triangles.Count];
            }

            public bool Occluded(Vector3 origin, Vector3 direction, float maxDistance,
                Vector3[] vertices, int sourceVertex)
            {
                if (triangles.Count == 0 || maxDistance <= 0f) return false;
                currentStamp++;
                if (currentStamp == int.MaxValue)
                { Array.Clear(visitStamp, 0, visitStamp.Length); currentStamp = 1; }
                float step = Mathf.Max(0.001f, Mathf.Min(cellSize.x, Mathf.Min(cellSize.y, cellSize.z)) * 0.45f);
                int samples = Mathf.Max(1, Mathf.CeilToInt(maxDistance / step));
                for (int sample = 1; sample <= samples; sample++)
                {
                    float distance = Mathf.Min(maxDistance, sample * step);
                    Vector3 point = origin + direction * distance;
                    Vector3Int cell = Cell(point);
                    List<int> bucket;
                    if (!cells.TryGetValue(Key(cell.x, cell.y, cell.z), out bucket)) continue;
                    for (int i = 0; i < bucket.Count; i++)
                    {
                        int id = bucket[i];
                        if (visitStamp[id] == currentStamp) continue;
                        visitStamp[id] = currentStamp;
                        TriangleRef tri = triangles[id];
                        if (tri.A == sourceVertex || tri.B == sourceVertex || tri.C == sourceVertex) continue;
                        if (VertexDataBaker.RayTriangle(origin, direction, vertices[tri.A], vertices[tri.B], vertices[tri.C], maxDistance))
                            return true;
                    }
                }
                return false;
            }

            private Vector3Int Cell(Vector3 point)
            {
                int x = Mathf.Clamp(Mathf.FloorToInt((point.x - min.x) / cellSize.x), 0, dimension - 1);
                int y = Mathf.Clamp(Mathf.FloorToInt((point.y - min.y) / cellSize.y), 0, dimension - 1);
                int z = Mathf.Clamp(Mathf.FloorToInt((point.z - min.z) / cellSize.z), 0, dimension - 1);
                return new Vector3Int(x, y, z);
            }

            private int Key(int x, int y, int z) { return (x * dimension + y) * dimension + z; }
        }

        private static bool RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, float maxDistance)
        {
            Vector3 e1 = b - a, e2 = c - a;
            Vector3 p = Vector3.Cross(direction, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 0.000001f) return false;
            float inv = 1f / det;
            Vector3 t = origin - a;
            float u = Vector3.Dot(t, p) * inv;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(t, e1);
            float v = Vector3.Dot(direction, q) * inv;
            if (v < 0f || u + v > 1f) return false;
            float distance = Vector3.Dot(e2, q) * inv;
            return distance > 0.0001f && distance < maxDistance;
        }

        public void BakeHierarchy(GameObject root, VertexDataBakeOptions options = null)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            MeshFilter[] filters = root.GetComponentsInChildren<MeshFilter>(true);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter filter = filters[i];
                if (filter.GetComponent<ShipRenderLayerMarker>() != null ||
                    filter.GetComponent<GeneratedShipDecal>() != null) continue;
                if (filter.sharedMesh == null) throw new InvalidOperationException("MeshFilter has no mesh: " + filter.name);
                if (filter.GetComponent<ShipMeshBakeStamp>() != null)
                    throw new InvalidOperationException("Mesh is already baked: " + filter.name);
                ShipMeshSurfaceMetadata metadata = filter.GetComponent<ShipMeshSurfaceMetadata>();
                Mesh baked = Bake(filter.sharedMesh, metadata, options);
                filter.sharedMesh = baked;
                ShipRuntimeResourceOwner owner = root.GetComponent<ShipRuntimeResourceOwner>();
                if (owner == null) owner = root.AddComponent<ShipRuntimeResourceOwner>();
                owner.Own(baked);
                ShipMeshBakeStamp stamp = filter.gameObject.AddComponent<ShipMeshBakeStamp>();
                stamp.SetVersion(SchemaVersion);
            }
        }
    }
}
