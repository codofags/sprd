using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SporeShipCreator
{
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    public struct PackedGeometryVertex
    {
        public const int StrideBytes = 68;
        public Vector3 Position;
        public Vector3 Normal;
        public Vector4 Tangent;
        // Unity's canonical vertex attribute order is Position, Normal, Tangent, Color, UV0...
        // Keep the struct memory layout identical to the descriptors used by UnityMeshDataWriter.
        public Color32 Color;
        public Vector2 UV0;
        public Vector2 UV1;
        /// <summary>Part-local XZ paint coordinates; preserved when world transforms are baked into render vertices.</summary>
        public Vector2 UV2;
        public PackedGeometryVertex(Vector3 position, Vector3 normal, Vector4 tangent,
            Vector2 uv0, Vector2 uv1, Vector2 uv2, Color32 color)
        { Position = position; Normal = normal; Tangent = tangent; UV0 = uv0; UV1 = uv1; UV2 = uv2; Color = color; }
    }

    public struct PackedSubmeshRange
    {
        public int MaterialSlot;
        public int IndexStart;
        public int IndexCount;
        public PackedSubmeshRange(int materialSlot, int indexStart, int indexCount)
        { MaterialSlot = materialSlot; IndexStart = indexStart; IndexCount = indexCount; }
    }

    /// <summary>Immutable packed render output. All attributes required by Unity MeshData are explicit in the snapshot.</summary>
    public sealed class PackedGeometrySnapshot
    {
        private readonly PackedGeometryVertex[] vertices;
        private readonly int[] indices;
        private readonly PackedSubmeshRange[] submeshes;
        public int VertexCount { get { return vertices.Length; } }
        public int IndexCount { get { return indices.Length; } }
        public int SubmeshCount { get { return submeshes.Length; } }
        public KernelBounds3 Bounds { get; private set; }
        public long SourceTopologyRevision { get; private set; }

        internal PackedGeometrySnapshot(PackedGeometryVertex[] vertices, int[] indices,
            PackedSubmeshRange[] submeshes, KernelBounds3 bounds, long sourceTopologyRevision)
        {
            this.vertices = (PackedGeometryVertex[])vertices.Clone();
            this.indices = (int[])indices.Clone();
            this.submeshes = (PackedSubmeshRange[])submeshes.Clone();
            Bounds = bounds;
            if (sourceTopologyRevision < 1L) throw new ArgumentOutOfRangeException(nameof(sourceTopologyRevision));
            SourceTopologyRevision = sourceTopologyRevision;
            Validate();
        }

        public PackedGeometryVertex[] CopyVertices() { return (PackedGeometryVertex[])vertices.Clone(); }
        public int[] CopyIndices() { return (int[])indices.Clone(); }
        public PackedSubmeshRange[] CopySubmeshes() { return (PackedSubmeshRange[])submeshes.Clone(); }
        internal PackedGeometryVertex[] GetVerticesUnsafeForWriter() { return vertices; }
        internal int[] GetIndicesUnsafeForWriter() { return indices; }
        internal PackedSubmeshRange[] GetSubmeshesUnsafeForWriter() { return submeshes; }

        private void Validate()
        {
            if (!Bounds.IsValid) throw new ArgumentException("Packed geometry bounds are invalid.");
            if (vertices.Length == 0 || indices.Length == 0 || indices.Length % 3 != 0)
                throw new ArgumentException("Packed geometry requires vertices and complete triangle indices.");
            if (submeshes.Length == 0) throw new ArgumentException("Packed geometry requires at least one submesh.");
            for (int i = 0; i < vertices.Length; i++)
            {
                PackedGeometryVertex v = vertices[i];
                if (!IsFinite(v.Position) || !IsFinite(v.Normal) || !IsFinite(v.Tangent) || !IsFinite(v.UV0) || !IsFinite(v.UV1) || !IsFinite(v.UV2))
                    throw new ArgumentException("Packed vertex " + i + " contains non-finite attributes.");
                Vector3 tangentDirection = new Vector3(v.Tangent.x, v.Tangent.y, v.Tangent.z);
                if (v.Normal.sqrMagnitude < 0.5f || tangentDirection.sqrMagnitude < 0.5f || Mathf.Abs(v.Tangent.w) < 0.5f)
                    throw new ArgumentException("Packed vertex " + i + " has a zero/invalid normal or tangent frame.");
                if (Mathf.Abs(Vector3.Dot(v.Normal.normalized, tangentDirection.normalized)) > 0.02f)
                    throw new ArgumentException("Packed vertex " + i + " tangent is not orthogonal to its normal.");
                if (v.Color.a != 255) throw new ArgumentException("Packed vertex " + i + " has a non-neutral reserved alpha channel; A must be 255.");
                float boundsEpsilon = Math.Max(Bounds.DiagonalLength * 1e-6f, 1e-12f);
                if (v.Position.x < Bounds.Min.X - boundsEpsilon || v.Position.x > Bounds.Max.X + boundsEpsilon ||
                    v.Position.y < Bounds.Min.Y - boundsEpsilon || v.Position.y > Bounds.Max.Y + boundsEpsilon ||
                    v.Position.z < Bounds.Min.Z - boundsEpsilon || v.Position.z > Bounds.Max.Z + boundsEpsilon)
                    throw new ArgumentException("Packed vertex " + i + " lies outside the snapshot bounds.");
            }
            for (int i = 0; i < indices.Length; i++)
                if (indices[i] < 0 || indices[i] >= vertices.Length)
                    throw new ArgumentException("Packed index " + i + " is outside the vertex buffer.");
            int expectedStart = 0;
            int previousMaterialSlot = -1;
            for (int i = 0; i < submeshes.Length; i++)
            {
                PackedSubmeshRange range = submeshes[i];
                if (range.MaterialSlot < 0 || range.MaterialSlot <= previousMaterialSlot || range.IndexStart != expectedStart ||
                    range.IndexCount <= 0 || range.IndexCount % 3 != 0 || range.IndexCount > indices.Length - expectedStart)
                    throw new ArgumentException("Packed submesh ranges must have unique ascending non-negative material slots and valid positive, triangle-aligned contiguous index ranges.");
                previousMaterialSlot = range.MaterialSlot;
                expectedStart = checked(expectedStart + range.IndexCount);
            }
            if (expectedStart != indices.Length) throw new ArgumentException("Packed submesh ranges do not cover the full index buffer.");
        }
        private static bool IsFinite(Vector3 v) { return IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z); }
        private static bool IsFinite(Vector4 v) { return IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z) && IsFinite(v.w); }
        private static bool IsFinite(Vector2 v) { return IsFinite(v.x) && IsFinite(v.y); }
        private static bool IsFinite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
    }
}
