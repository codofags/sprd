using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Deterministic cross-mesh contact AO for the combined ship mesh. The spatial hash stores
    /// triangle AABBs, while exact ray/triangle tests are used for visibility queries.
    /// AO is multiplied into the existing green vertex channel; authored edge, paint and
    /// the reserved alpha channel is kept neutral.
    /// </summary>
    public sealed class CombinedShipAmbientOcclusionBaker
    {
        public sealed class Options
        {
            [Range(4, 32)] public int RaysPerVertex = 12;
            [Range(0.05f, 0.8f)] public float RadiusOfShipDiagonal = 0.075f;
            [Range(0f, 1f)] public float Strength = 0.52f;
            [Min(0.001f)] public float MinimumRadius = 0.24f;
            [Min(0.001f)] public float MaximumRadius = 1.25f;
            [Min(0.0001f)] public float SurfaceBias = 0.012f;
        }

        private struct Cell : IEquatable<Cell>
        {
            public readonly int X, Y, Z;
            public Cell(int x, int y, int z) { X = x; Y = y; Z = z; }
            public bool Equals(Cell other) { return X == other.X && Y == other.Y && Z == other.Z; }
            public override bool Equals(object obj) { return obj is Cell && Equals((Cell)obj); }
            public override int GetHashCode()
            {
                unchecked { return ((X * 73856093) ^ (Y * 19349663) ^ (Z * 83492791)); }
            }
        }

        private struct Triangle
        {
            public Vector3 A, B, C;
            public Vector3 Min, Max;
        }

        private sealed class TriangleGrid
        {
            public readonly Dictionary<Cell, List<int>> Buckets = new Dictionary<Cell, List<int>>();
            public readonly Triangle[] Triangles;
            public readonly List<int> LargeTriangles = new List<int>();
            public readonly Vector3 Min;
            public readonly float CellSize;

            public TriangleGrid(Triangle[] triangles, Bounds bounds, float cellSize)
            {
                Triangles = triangles;
                Min = bounds.min;
                CellSize = cellSize;
                for (int i = 0; i < triangles.Length; i++)
                {
                    Triangle t = triangles[i];
                    Cell lo = ToCell(t.Min), hi = ToCell(t.Max);
                    long cellCount = (long)(hi.X - lo.X + 1) * (hi.Y - lo.Y + 1) * (hi.Z - lo.Z + 1);
                    if (cellCount > 4096)
                    {
                        // Keep very large triangles in a small global fallback list. A centroid-only
                        // bucket would miss intersections near the edges of a large panel.
                        LargeTriangles.Add(i);
                        continue;
                    }
                    for (int x = lo.X; x <= hi.X; x++)
                    for (int y = lo.Y; y <= hi.Y; y++)
                    for (int z = lo.Z; z <= hi.Z; z++) Add(new Cell(x, y, z), i);
                }
            }

            public Cell ToCell(Vector3 p)
            {
                Vector3 q = (p - Min) / CellSize;
                return new Cell(Mathf.FloorToInt(q.x), Mathf.FloorToInt(q.y), Mathf.FloorToInt(q.z));
            }

            private void Add(Cell cell, int triangle)
            {
                List<int> list;
                if (!Buckets.TryGetValue(cell, out list)) { list = new List<int>(8); Buckets.Add(cell, list); }
                list.Add(triangle);
            }
        }

        public int Bake(Mesh combinedMesh, Options options = null)
        {
            if (combinedMesh == null) throw new ArgumentNullException(nameof(combinedMesh));
            options = options ?? new Options();
            if (options.RaysPerVertex < 4 || options.RaysPerVertex > 32)
                throw new ArgumentOutOfRangeException(nameof(options.RaysPerVertex));
            if (options.Strength < 0f || options.Strength > 1f)
                throw new ArgumentOutOfRangeException(nameof(options.Strength));

            Vector3[] vertices = combinedMesh.vertices;
            if (vertices.Length == 0) return 0;
            Vector3[] normals = combinedMesh.normals;
            if (normals == null || normals.Length != vertices.Length)
                throw new InvalidOperationException("Combined ship AO requires a valid normal for every vertex.");

            List<Triangle> triangleList = new List<Triangle>();
            Bounds shipBounds = new Bounds(vertices[0], Vector3.zero);
            for (int i = 1; i < vertices.Length; i++) shipBounds.Encapsulate(vertices[i]);
            for (int sub = 0; sub < combinedMesh.subMeshCount; sub++)
            {
                if (combinedMesh.GetTopology(sub) != MeshTopology.Triangles)
                    throw new InvalidOperationException("Combined ship AO requires triangle topology in submesh " + sub + ".");
                int[] indices = combinedMesh.GetTriangles(sub);
                for (int t = 0; t + 2 < indices.Length; t += 3)
                {
                    Vector3 a = vertices[indices[t]], b = vertices[indices[t + 1]], c = vertices[indices[t + 2]];
                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    if (!IsFinite(cross) || cross.sqrMagnitude < 1e-16f) continue;
                    Triangle tri = new Triangle { A = a, B = b, C = c };
                    tri.Min = Vector3.Min(a, Vector3.Min(b, c));
                    tri.Max = Vector3.Max(a, Vector3.Max(b, c));
                    triangleList.Add(tri);
                }
            }
            if (triangleList.Count == 0) return 0;

            float diagonal = Mathf.Max(shipBounds.size.x, Mathf.Max(shipBounds.size.y, shipBounds.size.z));
            float radius = Mathf.Clamp(diagonal * options.RadiusOfShipDiagonal,
                options.MinimumRadius, options.MaximumRadius);
            float cellSize = Mathf.Max(0.12f, diagonal / 28f);
            TriangleGrid grid = new TriangleGrid(triangleList.ToArray(), shipBounds, cellSize);
            Color32[] colors = combinedMesh.colors32;
            if (colors == null || colors.Length != vertices.Length)
            {
                colors = new Color32[vertices.Length];
                for (int i = 0; i < colors.Length; i++) colors[i] = ShipVertexChannels.Neutral;
            }

            int[] visited = new int[grid.Triangles.Length];
            int rayStamp = 0;
            float bias = Mathf.Max(options.SurfaceBias, cellSize * 0.035f);
            float step = Mathf.Max(cellSize * 0.42f, radius / 48f);
            int samples = options.RaysPerVertex;
            const float goldenAngle = 2.39996323f;

            for (int v = 0; v < vertices.Length; v++)
            {
                Vector3 normal = SafeNormal(normals[v]);
                Vector3 reference = Mathf.Abs(Vector3.Dot(normal, Vector3.up)) < 0.92f ? Vector3.up : Vector3.right;
                Vector3 tangent = Vector3.Cross(reference, normal).normalized;
                Vector3 bitangent = Vector3.Cross(normal, tangent).normalized;
                Vector3 origin = vertices[v] + normal * bias;
                int blocked = 0;

                for (int r = 0; r < samples; r++)
                {
                    float u = (r + 0.5f) / samples;
                    float cosTheta = Mathf.Sqrt(1f - u);
                    float sinTheta = Mathf.Sqrt(u);
                    float phi = r * goldenAngle + (v % 17) * 0.173f;
                    Vector3 direction = (tangent * (Mathf.Cos(phi) * sinTheta) +
                        bitangent * (Mathf.Sin(phi) * sinTheta) + normal * cosTheta).normalized;
                    rayStamp++;
                    if (rayStamp == int.MaxValue) { Array.Clear(visited, 0, visited.Length); rayStamp = 1; }
                    if (IsOccluded(origin, direction, radius, step, grid, visited, rayStamp)) blocked++;
                }

                float crossAo = 1f - (blocked / (float)samples) * options.Strength;
                Color32 c = colors[v];
                float existing = c.g / 255f;
                c.g = (byte)Mathf.Clamp(Mathf.RoundToInt(existing * crossAo * 255f), 0, 255);
                c.a = 255;
                colors[v] = c;
            }

            combinedMesh.colors32 = colors;
            return vertices.Length;
        }

        private static bool IsOccluded(Vector3 origin, Vector3 direction, float radius, float step,
            TriangleGrid grid, int[] visited, int stamp)
        {
            // Large panels can span thousands of grid cells. Test these few triangles once per ray
            // so the acceleration structure never sacrifices correctness for insertion cost.
            for (int i = 0; i < grid.LargeTriangles.Count; i++)
            {
                Triangle large = grid.Triangles[grid.LargeTriangles[i]];
                float largeDistance;
                if (RayTriangle(origin, direction, large.A, large.B, large.C, out largeDistance) &&
                    largeDistance > step * 0.35f && largeDistance <= radius)
                    return true;
            }

            int steps = Mathf.CeilToInt(radius / step);
            for (int s = 1; s <= steps; s++)
            {
                Vector3 sample = origin + direction * Mathf.Min(radius, s * step);
                List<int> candidates;
                if (!grid.Buckets.TryGetValue(grid.ToCell(sample), out candidates)) continue;
                for (int c = 0; c < candidates.Count; c++)
                {
                    int id = candidates[c];
                    if (visited[id] == stamp) continue;
                    visited[id] = stamp;
                    float distance;
                    Triangle t = grid.Triangles[id];
                    if (RayTriangle(origin, direction, t.A, t.B, t.C, out distance) && distance > step * 0.35f && distance <= radius)
                        return true;
                }
            }
            return false;
        }

        private static bool RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            distance = 0f;
            Vector3 e1 = b - a, e2 = c - a;
            Vector3 p = Vector3.Cross(direction, e2);
            float determinant = Vector3.Dot(e1, p);
            if (Mathf.Abs(determinant) < 1e-8f) return false;
            float inverse = 1f / determinant;
            Vector3 t = origin - a;
            float u = Vector3.Dot(t, p) * inverse;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(t, e1);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f) return false;
            distance = Vector3.Dot(e2, q) * inverse;
            return distance > 0f && !float.IsNaN(distance) && !float.IsInfinity(distance);
        }

        private static Vector3 SafeNormal(Vector3 value)
        {
            double sq = (double)value.x * value.x + (double)value.y * value.y + (double)value.z * value.z;
            if (sq < 1e-20 || double.IsNaN(sq) || double.IsInfinity(sq)) return Vector3.up;
            float inverse = (float)(1.0 / Math.Sqrt(sq));
            return new Vector3(value.x * inverse, value.y * inverse, value.z * inverse);
        }

        private static bool IsFinite(Vector3 v)
        {
            return !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
                   !float.IsNaN(v.y) && !float.IsInfinity(v.y) &&
                   !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        }
    }
}
