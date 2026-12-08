using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Orthonormal tangent frame attached to a hit surface.</summary>
    public struct SurfaceFrame
    {
        public readonly Vector3 Position;
        public readonly Vector3 Normal;
        public readonly Vector3 Tangent;
        public readonly Vector3 Bitangent;
        public readonly Quaternion Rotation;

        public SurfaceFrame(Vector3 position, Vector3 normal, Vector3 tangentHint)
        {
            Position = position;
            Normal = normal.sqrMagnitude > 1e-10f ? normal.normalized : Vector3.up;
            Vector3 projected = tangentHint - Vector3.Dot(tangentHint, Normal) * Normal;
            if (projected.sqrMagnitude < 1e-8f)
            {
                Vector3 fallback = Mathf.Abs(Vector3.Dot(Normal, Vector3.forward)) < 0.9f
                    ? Vector3.forward : Vector3.right;
                projected = fallback - Vector3.Dot(fallback, Normal) * Normal;
            }
            Tangent = projected.normalized;
            Bitangent = Vector3.Cross(Normal, Tangent).normalized;
            Rotation = Quaternion.LookRotation(Normal, Bitangent);
        }

        public static SurfaceFrame FromHit(SurfaceHit hit, Vector3 tangentHint)
        {
            return new SurfaceFrame(hit.Point, hit.Normal, tangentHint);
        }
    }
}
