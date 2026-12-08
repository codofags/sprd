using System;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Bakes an exact ShipDocument affine transform into a Unity mesh without losing tangent-space
    /// orientation. This is shared by Editor preview and native Prefab export.
    /// </summary>
    public static class AffineMeshTransformBaker
    {
        public static void Bake(Mesh mesh, AffineTransform3d world, bool reverseWinding, string label)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            label = string.IsNullOrEmpty(label) ? mesh.name : label;

            double determinant = world.Determinant;
            if (!Finite(determinant) || Math.Abs(determinant) <= 1e-12d)
                throw new InvalidOperationException("World transform for '" + label + "' is singular or non-finite.");
            bool reflected = determinant < 0d;
            if (reflected != reverseWinding)
                throw new InvalidOperationException("Winding metadata does not match the affine determinant for '" + label + "'.");

            Matrix4x4 matrix = ToMatrix(world, label);
            Matrix4x4 normalMatrix = matrix.inverse.transpose;
            Vector3[] vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = matrix.MultiplyPoint3x4(vertices[i]);
            mesh.vertices = vertices;

            Vector3[] normals = mesh.normals;
            if (normals.Length != vertices.Length)
                throw new InvalidOperationException("Mesh '" + label + "' does not have a complete normal channel.");
            for (int i = 0; i < normals.Length; i++)
            {
                normals[i] = normalMatrix.MultiplyVector(normals[i]).normalized;
                if (!Finite(normals[i]))
                    throw new InvalidOperationException("Normal transform produced a non-finite value for '" + label + "'.");
            }
            mesh.normals = normals;

            Vector4[] tangents = mesh.tangents;
            if (tangents.Length != vertices.Length)
                throw new InvalidOperationException("Mesh '" + label + "' does not have a complete tangent channel.");
            float handedness = reflected ? -1f : 1f;
            for (int i = 0; i < tangents.Length; i++)
            {
                Vector4 source = tangents[i];
                Vector3 tangent = matrix.MultiplyVector(new Vector3(source.x, source.y, source.z));
                tangent -= normals[i] * Vector3.Dot(normals[i], tangent);
                if (tangent.sqrMagnitude <= 1e-12f || !Finite(tangent))
                    throw new InvalidOperationException("Tangent transform produced a degenerate frame for '" + label + "' at vertex " + i + ".");
                tangent.Normalize();
                tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, source.w * handedness);
            }
            mesh.tangents = tangents;

            if (reflected)
            {
                for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
                {
                    int[] triangles = mesh.GetTriangles(submesh);
                    for (int t = 0; t + 2 < triangles.Length; t += 3)
                    {
                        int swap = triangles[t + 1];
                        triangles[t + 1] = triangles[t + 2];
                        triangles[t + 2] = swap;
                    }
                    mesh.SetTriangles(triangles, submesh, false);
                }
            }

            mesh.RecalculateBounds();
            mesh.name = Sanitize(label);
        }

        private static Matrix4x4 ToMatrix(AffineTransform3d value, string label)
        {
            double[] components = { value.M00, value.M01, value.M02, value.M10, value.M11, value.M12,
                value.M20, value.M21, value.M22, value.Translation.X, value.Translation.Y, value.Translation.Z };
            for (int i = 0; i < components.Length; i++)
                if (!Finite(components[i]) || !Finite((float)components[i]))
                    throw new InvalidOperationException("World transform for '" + label + "' cannot be represented safely in Unity floats.");

            Matrix4x4 matrix = Matrix4x4.identity;
            matrix.m00 = (float)value.M00; matrix.m01 = (float)value.M01; matrix.m02 = (float)value.M02;
            matrix.m10 = (float)value.M10; matrix.m11 = (float)value.M11; matrix.m12 = (float)value.M12;
            matrix.m20 = (float)value.M20; matrix.m21 = (float)value.M21; matrix.m22 = (float)value.M22;
            matrix.m03 = (float)value.Translation.X; matrix.m13 = (float)value.Translation.Y; matrix.m23 = (float)value.Translation.Z;
            return matrix;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);

        private static string Sanitize(string value)
        {
            if (string.IsNullOrEmpty(value)) return "ShipPart";
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) value = value.Replace(c, '_');
            return value.Replace('/', '_').Replace('\\', '_').Replace(' ', '_');
        }
    }
}
