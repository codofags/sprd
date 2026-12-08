using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// MeshFilter-only ray queries. This avoids requiring a MeshCollider and does not mutate
    /// the source Mesh. Ray direction is transformed without normalization so hit t remains
    /// in world-distance units even under non-uniform target scale.
    /// </summary>
    public static class SurfaceQueryService
    {
        public static bool TryRaycast(MeshFilter target, Ray worldRay, out SurfaceHit hit,
            float maxDistance = float.PositiveInfinity, bool twoSided = true)
        {
            hit = default(SurfaceHit);
            if (target == null || target.sharedMesh == null || maxDistance < 0f) return false;

            Mesh mesh = target.sharedMesh;
            Vector3[] vertices = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector2[] uv = mesh.uv;
            Matrix4x4 worldToLocal = target.transform.worldToLocalMatrix;
            Vector3 normalizedWorldDirection = worldRay.direction.normalized;
            if (normalizedWorldDirection.sqrMagnitude < 1e-14f) return false;
            Vector3 origin = worldToLocal.MultiplyPoint3x4(worldRay.origin);
            Vector3 direction = worldToLocal.MultiplyVector(normalizedWorldDirection);
            if (direction.sqrMagnitude < 1e-14f) return false;

            float nearest = maxDistance;
            bool found = false;
            int globalTriangle = 0;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] indices = mesh.GetTriangles(sub);
                for (int i = 0; i + 2 < indices.Length; i += 3, globalTriangle++)
                {
                    int ia = indices[i], ib = indices[i + 1], ic = indices[i + 2];
                    if (ia < 0 || ib < 0 || ic < 0 ||
                        ia >= vertices.Length || ib >= vertices.Length || ic >= vertices.Length) continue;

                    Vector3 a = vertices[ia], b = vertices[ib], c = vertices[ic];
                    float t, u, v;
                    if (!RayTriangle(origin, direction, a, b, c, twoSided, out t, out u, out v)) continue;
                    if (t < 0f || t > nearest) continue;

                    Vector3 localPoint = origin + direction * t;
                    Vector3 worldPoint = target.transform.TransformPoint(localPoint);
                    float worldDistance = Vector3.Distance(worldRay.origin, worldPoint);
                    if (worldDistance > maxDistance || worldDistance >= nearest) continue;

                    Vector3 localNormal;
                    if (normals != null && normals.Length == vertices.Length)
                        localNormal = (normals[ia] * (1f - u - v) + normals[ib] * u + normals[ic] * v).normalized;
                    else
                        localNormal = Vector3.Cross(b - a, c - a).normalized;

                    Vector3 worldNormal = target.transform.worldToLocalMatrix.transpose
                        .MultiplyVector(localNormal).normalized;
                    Vector2 hitUv = uv != null && uv.Length == vertices.Length
                        ? uv[ia] * (1f - u - v) + uv[ib] * u + uv[ic] * v
                        : Vector2.zero;

                    nearest = worldDistance;
                    hit = new SurfaceHit(target, worldPoint, worldNormal, hitUv,
                        globalTriangle, new Vector3(1f - u - v, u, v), worldDistance);
                    found = true;
                }
            }
            return found;
        }

        private static bool RayTriangle(Vector3 origin, Vector3 direction, Vector3 a,
            Vector3 b, Vector3 c, bool twoSided, out float t, out float u, out float v)
        {
            const float epsilon = 1e-8f;
            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            if (twoSided ? Mathf.Abs(determinant) < epsilon : determinant < epsilon)
            {
                t = u = v = 0f;
                return false;
            }
            float inverse = 1f / determinant;
            Vector3 s = origin - a;
            u = Vector3.Dot(s, p) * inverse;
            if (u < 0f || u > 1f) { t = v = 0f; return false; }
            Vector3 q = Vector3.Cross(s, edge1);
            v = Vector3.Dot(direction, q) * inverse;
            if (v < 0f || u + v > 1f) { t = 0f; return false; }
            t = Vector3.Dot(edge2, q) * inverse;
            return t >= 0f;
        }
    }
}
