using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace SporeShipCreator
{
    /// <summary>Unity 2021.3 adapter. Mesh is an output container; the editable topology remains in the kernel.</summary>
    public static class UnityMeshDataWriter
    {
        public static Mesh CreateMesh(RenderMeshData data, string meshName = "HalfEdgeMesh")
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            return CreateMesh(data.Packed, meshName);
        }

        public static bool TryCreateMesh(RenderMeshData data, string meshName, out Mesh mesh, out string error)
        {
            if (data == null) { mesh = null; error = "Render mesh data is null."; return false; }
            return TryCreateMesh(data.Packed, meshName, out mesh, out error);
        }

        public static Mesh CreateMesh(PackedGeometrySnapshot snapshot, string meshName = "HalfEdgeMesh")
        {
            Mesh mesh;
            string error;
            if (!TryCreateMesh(snapshot, meshName, out mesh, out error))
                throw new InvalidOperationException("MeshData output failed: " + error);
            return mesh;
        }

        public static bool TryCreateMesh(PackedGeometrySnapshot snapshot, string meshName,
            out Mesh mesh, out string error)
        {
            mesh = null; error = string.Empty;
            if (snapshot == null) { error = "Packed geometry snapshot is null."; return false; }
            PackedGeometryVertex[] vertices = snapshot.GetVerticesUnsafeForWriter();
            int[] indices = snapshot.GetIndicesUnsafeForWriter();
            PackedSubmeshRange[] ranges = snapshot.GetSubmeshesUnsafeForWriter();
            if (vertices.Length == 0 || indices.Length == 0 || ranges.Length == 0)
            { error = "Packed geometry buffers are empty."; return false; }

            Mesh.MeshDataArray dataArray = default(Mesh.MeshDataArray);
            bool allocated = false;
            bool applied = false;
            Mesh created = null;
            try
            {
                dataArray = Mesh.AllocateWritableMeshData(1);
                allocated = true;
                Mesh.MeshData data = dataArray[0];
                data.SetVertexBufferParams(vertices.Length,
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
                    new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3, 0),
                    new VertexAttributeDescriptor(VertexAttribute.Tangent, VertexAttributeFormat.Float32, 4, 0),
                    new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4, 0),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2, 0),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 2, 0),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 2, 0));

                var vertexData = data.GetVertexData<PackedGeometryVertex>(0);
                for (int i = 0; i < vertices.Length; i++) vertexData[i] = vertices[i];

                bool use16Bit = vertices.Length <= ushort.MaxValue;
                IndexFormat indexFormat = use16Bit ? IndexFormat.UInt16 : IndexFormat.UInt32;
                data.SetIndexBufferParams(indices.Length, indexFormat);
                if (use16Bit)
                {
                    var indexData = data.GetIndexData<ushort>();
                    for (int i = 0; i < indices.Length; i++) indexData[i] = checked((ushort)indices[i]);
                }
                else
                {
                    var indexData = data.GetIndexData<uint>();
                    for (int i = 0; i < indices.Length; i++) indexData[i] = checked((uint)indices[i]);
                }

                int maximumMaterialSlot = -1;
                for (int i = 0; i < ranges.Length; i++)
                {
                    if (ranges[i].MaterialSlot < 0) { error = "Packed submesh has a negative material slot."; return false; }
                    maximumMaterialSlot = Math.Max(maximumMaterialSlot, ranges[i].MaterialSlot);
                }
                if (maximumMaterialSlot > 1023)
                { error = "Material slot " + maximumMaterialSlot + " is above the supported safety limit (1023)."; return false; }

                // MeshRenderer binds material array entries by Unity submesh index. Preserve the
                // authored MaterialSlot instead of compacting slots and silently reassigning paints.
                data.subMeshCount = maximumMaterialSlot + 1;
                Bounds unityBounds = new Bounds(
                    new Vector3(snapshot.Bounds.Center.X, snapshot.Bounds.Center.Y, snapshot.Bounds.Center.Z),
                    new Vector3(snapshot.Bounds.Size.X, snapshot.Bounds.Size.Y, snapshot.Bounds.Size.Z));
                int rangeCursor = 0;
                for (int materialSlot = 0; materialSlot < data.subMeshCount; materialSlot++)
                {
                    int indexStart = 0;
                    int indexCount = 0;
                    if (rangeCursor < ranges.Length && ranges[rangeCursor].MaterialSlot == materialSlot)
                    {
                        indexStart = ranges[rangeCursor].IndexStart;
                        indexCount = ranges[rangeCursor].IndexCount;
                        rangeCursor++;
                    }
                    SubMeshDescriptor descriptor = new SubMeshDescriptor(indexStart, indexCount, MeshTopology.Triangles);
                    descriptor.bounds = unityBounds;
                    descriptor.firstVertex = 0;
                    descriptor.vertexCount = indexCount == 0 ? 0 : vertices.Length;
                    data.SetSubMesh(materialSlot, descriptor, MeshUpdateFlags.Default);
                }
                if (rangeCursor != ranges.Length)
                { error = "Packed submesh material slots are not sorted and unique."; return false; }

                created = new Mesh();
                created.name = string.IsNullOrEmpty(meshName) ? "HalfEdgeMesh" : meshName;
                created.indexFormat = indexFormat;
                Mesh.ApplyAndDisposeWritableMeshData(dataArray, created, MeshUpdateFlags.Default);
                applied = true;
                allocated = false;
                created.bounds = unityBounds;
                mesh = created;
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                if (created != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(created);
                    else UnityEngine.Object.DestroyImmediate(created);
                }
                return false;
            }
            finally
            {
                if (allocated && !applied)
                {
                    try { dataArray.Dispose(); }
                    catch { /* Preserve the original failure; Unity owns disposal after a successful Apply. */ }
                }
            }
        }
    }
}
