using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Result of a mesh-space surface ray query.</summary>
    public struct SurfaceHit
    {
        public readonly MeshFilter Target;
        public readonly Vector3 Point;
        public readonly Vector3 Normal;
        public readonly Vector2 UV;
        public readonly int TriangleIndex;
        public readonly Vector3 Barycentric;
        public readonly float Distance;

        public SurfaceHit(MeshFilter target, Vector3 point, Vector3 normal, Vector2 uv,
            int triangleIndex, Vector3 barycentric, float distance)
        {
            Target = target;
            Point = point;
            Normal = normal;
            UV = uv;
            TriangleIndex = triangleIndex;
            Barycentric = barycentric;
            Distance = distance;
        }
    }
}
