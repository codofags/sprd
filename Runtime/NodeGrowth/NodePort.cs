using UnityEngine;

namespace SporeShipCreator
{
    public enum NodePort { Unspecified = 0, Front = 1, Rear = 2, Top = 3, Bottom = 4, Left = 5, Right = 6, Surface = 7 }
    public enum ShipNodeGrowthPreset { Auto, Saucer, Cruiser, OrbitalRing, Catamaran, Interceptor, AsymmetricScout }

    public struct NodePortFrame
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Vector3 Up;
        public NodePortFrame(Vector3 position, Vector3 normal, Vector3 up)
        {
            Position = position;
            Normal = normal.normalized;
            Up = up;
        }
    }
}
