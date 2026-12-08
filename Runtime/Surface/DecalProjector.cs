using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SporeShipCreator
{
    /// <summary>
    /// Conformal mesh decal projection. Source triangles are clipped against the projector
    /// rectangle and depth slab; resulting vertices lie on the source mesh (plus a small normal
    /// offset), so the decal follows hard-surface facets rather than floating as a flat card.
    /// </summary>
    public static class DecalProjector
    {
        private struct ProjectedVertex
        {
            public Vector3 WorldPosition;
            public Vector3 WorldNormal;
            public Vector3 ProjectorPosition;

            public ProjectedVertex(Vector3 worldPosition, Vector3 worldNormal, Vector3 projectorPosition)
            {
                WorldPosition = worldPosition;
                WorldNormal = worldNormal;
                ProjectorPosition = projectorPosition;
            }

            public static ProjectedVertex Lerp(ProjectedVertex a, ProjectedVertex b, float t)
            {
                return new ProjectedVertex(
                    Vector3.LerpUnclamped(a.WorldPosition, b.WorldPosition, t),
                    Vector3.Slerp(a.WorldNormal, b.WorldNormal, t).normalized,
                    Vector3.LerpUnclamped(a.ProjectorPosition, b.ProjectorPosition, t));
            }
        }

        public static DecalProjectionResult Project(MeshFilter target, Transform projector,
            Vector2 size, float depth, float normalOffset = 0.0008f, bool cullBackfaces = true, bool flipU = true, Rect? atlasRect = null)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (target.sharedMesh == null) throw new ArgumentException("Target MeshFilter has no Mesh.", nameof(target));
            if (projector == null) throw new ArgumentNullException(nameof(projector));
            if (size.x <= 0f || size.y <= 0f || depth <= 0f ||
                float.IsNaN(size.x) || float.IsNaN(size.y) || float.IsNaN(depth) ||
                float.IsInfinity(size.x) || float.IsInfinity(size.y) || float.IsInfinity(depth))
                throw new ArgumentOutOfRangeException(nameof(size), "Decal size and depth must be finite and positive.");
            if (float.IsNaN(normalOffset) || float.IsInfinity(normalOffset))
                throw new ArgumentOutOfRangeException(nameof(normalOffset));
            Rect uvRect = atlasRect ?? new Rect(0f, 0f, 1f, 1f);
            if (uvRect.width <= 0f || uvRect.height <= 0f ||
                uvRect.xMin < 0f || uvRect.yMin < 0f || uvRect.xMax > 1f || uvRect.yMax > 1f)
                throw new ArgumentOutOfRangeException(nameof(atlasRect), "Atlas UV rect must be a positive rectangle inside 0..1.");

            if (IsMirroredBasis(projector.localToWorldMatrix))
                throw new InvalidOperationException("Mirrored decal projectors are rejected to prevent mirrored serial text and faction marks.");

            Mesh source = target.sharedMesh;
            Vector3[] sourceVertices = source.vertices;
            Vector3[] sourceNormals = source.normals;
            Matrix4x4 localToWorld = target.transform.localToWorldMatrix;
            Matrix4x4 worldToLocal = target.transform.worldToLocalMatrix;
            Matrix4x4 projectorWorldToLocal = projector.worldToLocalMatrix;

            List<Vector3> outVertices = new List<Vector3>();
            List<Vector3> outNormals = new List<Vector3>();
            List<Vector2> outUv = new List<Vector2>();
            List<int> outTriangles = new List<int>();
            int visited = 0;
            int rejectedBackfaces = 0;

            for (int sub = 0; sub < source.subMeshCount; sub++)
            {
                if (source.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] indices = source.GetTriangles(sub);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    int ia = indices[i], ib = indices[i + 1], ic = indices[i + 2];
                    if (ia < 0 || ib < 0 || ic < 0 ||
                        ia >= sourceVertices.Length || ib >= sourceVertices.Length || ic >= sourceVertices.Length) continue;
                    visited++;

                    Vector3 wa = localToWorld.MultiplyPoint3x4(sourceVertices[ia]);
                    Vector3 wb = localToWorld.MultiplyPoint3x4(sourceVertices[ib]);
                    Vector3 wc = localToWorld.MultiplyPoint3x4(sourceVertices[ic]);
                    Vector3 faceNormal = Vector3.Cross(wb - wa, wc - wa).normalized;
                    Vector3 facingLocal = projector.localToWorldMatrix.transpose.MultiplyVector(faceNormal);
                    if (cullBackfaces && facingLocal.z >= 0f)
                    {
                        rejectedBackfaces++;
                        continue;
                    }

                    Vector3 na = GetWorldNormal(target, sourceNormals, sourceVertices.Length, ia, faceNormal);
                    Vector3 nb = GetWorldNormal(target, sourceNormals, sourceVertices.Length, ib, faceNormal);
                    Vector3 nc = GetWorldNormal(target, sourceNormals, sourceVertices.Length, ic, faceNormal);

                    List<ProjectedVertex> polygon = new List<ProjectedVertex>(8)
                    {
                        MakeVertex(wa, na, projectorWorldToLocal),
                        MakeVertex(wb, nb, projectorWorldToLocal),
                        MakeVertex(wc, nc, projectorWorldToLocal)
                    };

                    float halfX = size.x * 0.5f;
                    float halfY = size.y * 0.5f;
                    float halfZ = depth * 0.5f;
                    Clip(polygon, 0, 1f, halfX);
                    Clip(polygon, 0, -1f, halfX);
                    Clip(polygon, 1, 1f, halfY);
                    Clip(polygon, 1, -1f, halfY);
                    Clip(polygon, 2, 1f, halfZ);
                    Clip(polygon, 2, -1f, halfZ);
                    if (polygon.Count < 3) continue;

                    int first = outVertices.Count;
                    for (int polygonIndex = 0; polygonIndex < polygon.Count; polygonIndex++)
                    {
                        ProjectedVertex pv = polygon[polygonIndex];
                        Vector3 localPosition = worldToLocal.MultiplyPoint3x4(
                            pv.WorldPosition + pv.WorldNormal * normalOffset);
                        Vector3 localNormal = localToWorld.transpose.MultiplyVector(pv.WorldNormal).normalized;
                        float u = pv.ProjectorPosition.x / size.x + 0.5f;
                        // Default horizontal correction preserves readable text when the
                        // projector looks at a +Z-facing surface from its front side.
                        if (flipU) u = 1f - u;
                        float uvV = pv.ProjectorPosition.y / size.y + 0.5f;
                        Vector2 uv = new Vector2(
                            Mathf.Lerp(uvRect.xMin, uvRect.xMax, u),
                            Mathf.Lerp(uvRect.yMin, uvRect.yMax, uvV));
                        outVertices.Add(localPosition);
                        outNormals.Add(localNormal);
                        outUv.Add(uv);
                    }
                    for (int tri = 1; tri < polygon.Count - 1; tri++)
                    {
                        outTriangles.Add(first);
                        outTriangles.Add(first + tri);
                        outTriangles.Add(first + tri + 1);
                    }
                }
            }

            if (outVertices.Count == 0)
                return new DecalProjectionResult(null, visited, 0, rejectedBackfaces);

            Mesh decal = new Mesh { name = "ConformalShipDecal" };
            if (outVertices.Count > 65535) decal.indexFormat = IndexFormat.UInt32;
            decal.SetVertices(outVertices);
            decal.SetNormals(outNormals);
            decal.SetUVs(0, outUv);
            decal.SetTriangles(outTriangles, 0, false);
            decal.RecalculateBounds();
            return new DecalProjectionResult(decal, visited, outTriangles.Count / 3, rejectedBackfaces);
        }

        private static ProjectedVertex MakeVertex(Vector3 world, Vector3 normal, Matrix4x4 projectorWorldToLocal)
        {
            return new ProjectedVertex(world, normal, projectorWorldToLocal.MultiplyPoint3x4(world));
        }

        internal static bool IsMirroredBasis(Matrix4x4 localToWorld)
        {
            return localToWorld.determinant < 0f;
        }

        private static Vector3 GetWorldNormal(MeshFilter target, Vector3[] normals, int vertexCount,
            int index, Vector3 faceNormal)
        {
            if (normals == null || normals.Length != vertexCount) return faceNormal;
            return target.transform.worldToLocalMatrix.transpose.MultiplyVector(normals[index]).normalized;
        }

        // Clips against sign * coordinate <= limit.
        private static void Clip(List<ProjectedVertex> polygon, int axis, float sign, float limit)
        {
            if (polygon.Count == 0) return;
            List<ProjectedVertex> output = new List<ProjectedVertex>(polygon.Count + 2);
            ProjectedVertex previous = polygon[polygon.Count - 1];
            float previousDistance = limit - sign * Coordinate(previous.ProjectorPosition, axis);
            bool previousInside = previousDistance >= -1e-6f;

            for (int i = 0; i < polygon.Count; i++)
            {
                ProjectedVertex current = polygon[i];
                float currentDistance = limit - sign * Coordinate(current.ProjectorPosition, axis);
                bool currentInside = currentDistance >= -1e-6f;

                if (currentInside != previousInside)
                {
                    float denominator = previousDistance - currentDistance;
                    float t = Mathf.Abs(denominator) < 1e-8f ? 0f : previousDistance / denominator;
                    output.Add(ProjectedVertex.Lerp(previous, current, Mathf.Clamp01(t)));
                }
                if (currentInside) output.Add(current);

                previous = current;
                previousDistance = currentDistance;
                previousInside = currentInside;
            }

            polygon.Clear();
            polygon.AddRange(output);
        }

        private static float Coordinate(Vector3 value, int axis)
        {
            return axis == 0 ? value.x : axis == 1 ? value.y : value.z;
        }
    }
}
