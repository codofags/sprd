using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Canonical immutable render payload produced by Geometry Kernel bake and consumed by Unity backends.</summary>
    public sealed class RenderMeshData
    {
        private readonly PackedGeometrySnapshot packed;
        public int VertexCount { get { return packed.VertexCount; } }
        public int IndexCount { get { return packed.IndexCount; } }
        public int SubmeshCount { get { return packed.SubmeshCount; } }
        public KernelBounds3 Bounds { get { return packed.Bounds; } }
        public long SourceTopologyRevision { get { return packed.SourceTopologyRevision; } }
        internal PackedGeometrySnapshot Packed { get { return packed; } }

        internal RenderMeshData(PackedGeometrySnapshot packed)
        {
            this.packed = packed ?? throw new System.ArgumentNullException(nameof(packed));
        }

        public PackedGeometryVertex[] CopyVertices() { return packed.CopyVertices(); }
        public int[] CopyIndices() { return packed.CopyIndices(); }
        public PackedSubmeshRange[] CopySubmeshes() { return packed.CopySubmeshes(); }
    }
}
