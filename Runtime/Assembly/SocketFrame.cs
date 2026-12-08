using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Oriented mounting frame in the owning module's local space.
    /// For a host socket, +Z points outward toward the child. For a child mount frame, +Z points
    /// outward from the child toward its parent. The two directions oppose after attachment.
    /// </summary>
    [Serializable]
    public struct SocketFrame
    {
        [SerializeField] private Vector3 position;
        [SerializeField] private Quaternion rotation;

        public Vector3 Position { get { return position; } }
        public Quaternion Rotation { get { return rotation; } }
        public Vector3 Right { get { return rotation * Vector3.right; } }
        public Vector3 Up { get { return rotation * Vector3.up; } }
        public Vector3 Forward { get { return rotation * Vector3.forward; } }
        public Matrix4x4 Matrix { get { return Matrix4x4.TRS(position, rotation, Vector3.one); } }

        public SocketFrame(Vector3 position, Quaternion rotation)
        {
            if (!AssemblyMath.IsFinite(position)) throw new ArgumentException("Socket position contains NaN or Infinity.", nameof(position));
            if (!AssemblyMath.IsFinite(rotation)) throw new ArgumentException("Socket rotation contains NaN or Infinity.", nameof(rotation));
            float magnitudeSquared = rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w;
            if (magnitudeSquared < 0.000001f) throw new ArgumentException("Socket rotation cannot be a zero quaternion.", nameof(rotation));
            this.position = position;
            this.rotation = rotation.normalized;
        }

        public static SocketFrame FromForward(Vector3 position, Vector3 forward, Vector3 up)
        {
            if (forward.sqrMagnitude < 0.000001f) throw new ArgumentException("Socket forward vector cannot be zero.", nameof(forward));
            if (up.sqrMagnitude < 0.000001f) throw new ArgumentException("Socket up vector cannot be zero.", nameof(up));
            Vector3 f = forward.normalized;
            Vector3 u = Vector3.ProjectOnPlane(up.normalized, f);
            if (u.sqrMagnitude < 0.000001f) throw new ArgumentException("Socket up vector must not be parallel to forward.", nameof(up));
            return new SocketFrame(position, Quaternion.LookRotation(f, u.normalized));
        }

        /// <summary>Calculates child-root TRS in the parent module's local coordinate space.</summary>
        public static AssemblyTransform CalculateAttachment(SocketFrame hostSocket, SocketFrame childMount)
        {
            Quaternion desiredChildMountRotation = Quaternion.LookRotation(-hostSocket.Forward, hostSocket.Up);
            Quaternion childRootRotation = desiredChildMountRotation * Quaternion.Inverse(childMount.Rotation);
            Vector3 childRootPosition = hostSocket.Position - childRootRotation * childMount.Position;
            return new AssemblyTransform(childRootPosition, childRootRotation, Vector3.one);
        }

        public static bool IsFiniteFrame(SocketFrame frame)
        {
            return AssemblyMath.IsFinite(frame.position) && AssemblyMath.IsFinite(frame.rotation);
        }
    }
}
