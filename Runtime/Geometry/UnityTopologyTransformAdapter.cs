using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Unity Matrix4x4 adapter for the Unity-independent Half-Edge topology transform.</summary>
    public static class UnityTopologyTransformAdapter
    {
        public static HalfEdgeMesh Transform(HalfEdgeMesh source, Matrix4x4 matrix)
        {
            if (!Finite(matrix.m30) || !Finite(matrix.m31) || !Finite(matrix.m32) || !Finite(matrix.m33) ||
                Mathf.Abs(matrix.m30) > 1e-6f || Mathf.Abs(matrix.m31) > 1e-6f ||
                Mathf.Abs(matrix.m32) > 1e-6f || Mathf.Abs(matrix.m33 - 1f) > 1e-6f)
                throw new ArgumentException("Topology transform accepts finite affine Matrix4x4 values only.", nameof(matrix));

            KernelAffineTransform3 transform = new KernelAffineTransform3(
                matrix.m00, matrix.m01, matrix.m02, matrix.m03,
                matrix.m10, matrix.m11, matrix.m12, matrix.m13,
                matrix.m20, matrix.m21, matrix.m22, matrix.m23);
            return HalfEdgeTopologyTransform.Transform(source, transform);
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
