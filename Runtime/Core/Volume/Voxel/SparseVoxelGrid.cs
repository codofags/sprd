using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum VoxelCellType : byte
    {
        Empty = 0,
        Hull = 1,
        Interior = 2,
        Frame = 3,
        Armor = 4,
        Engine = 5,
        Reactor = 6,
        Weapon = 7,
        Cargo = 8,
        Cable = 9,
        Reserved = 10
    }

    [Flags]
    public enum VoxelCellFlags : ushort
    {
        None = 0,
        UserAuthored = 1 << 0,
        SystemReserved = 1 << 1,
        StructuralCritical = 1 << 2,
        KeepOut = 1 << 3,
        Locked = 1 << 4
    }

    [Serializable]
    public struct VoxelCell
    {
        public VoxelCellType Type;
        public VoxelCellFlags Flags;
        public ulong SourceFeatureId;
        public float Weight;

        public VoxelCell(VoxelCellType type, VoxelCellFlags flags = VoxelCellFlags.None,
            ulong sourceFeatureId = 0UL, float weight = 1f)
        {
            if (type == VoxelCellType.Empty) { Type = VoxelCellType.Empty; Flags = VoxelCellFlags.None; SourceFeatureId = 0UL; Weight = 0f; return; }
            if (!IsFinite(weight) || weight < 0f || weight > 1f) throw new ArgumentOutOfRangeException(nameof(weight));
            Type = type; Flags = flags; SourceFeatureId = sourceFeatureId; Weight = weight;
        }
        public bool IsEmpty { get { return Type == VoxelCellType.Empty; } }
        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    [Serializable]
    public struct VoxelCellCoord : IEquatable<VoxelCellCoord>, IComparable<VoxelCellCoord>
    {
        public int X, Y, Z;
        public VoxelCellCoord(int x, int y, int z) { X = x; Y = y; Z = z; }
        public bool Equals(VoxelCellCoord other) { return X == other.X && Y == other.Y && Z == other.Z; }
        public override bool Equals(object obj) { return obj is VoxelCellCoord && Equals((VoxelCellCoord)obj); }
        public override int GetHashCode() { unchecked { return ((X * 397) ^ Y) * 397 ^ Z; } }
        public int CompareTo(VoxelCellCoord other)
        {
            int x = X.CompareTo(other.X); if (x != 0) return x;
            int y = Y.CompareTo(other.Y); return y != 0 ? y : Z.CompareTo(other.Z);
        }
    }

    [Serializable]
    public struct VoxelChunkCoord : IEquatable<VoxelChunkCoord>, IComparable<VoxelChunkCoord>
    {
        public int X, Y, Z;
        public VoxelChunkCoord(int x, int y, int z) { X = x; Y = y; Z = z; }
        public bool Equals(VoxelChunkCoord other) { return X == other.X && Y == other.Y && Z == other.Z; }
        public override bool Equals(object obj) { return obj is VoxelChunkCoord && Equals((VoxelChunkCoord)obj); }
        public override int GetHashCode() { unchecked { return ((X * 397) ^ Y) * 397 ^ Z; } }
        public int CompareTo(VoxelChunkCoord other)
        {
            int x = X.CompareTo(other.X); if (x != 0) return x;
            int y = Y.CompareTo(other.Y); return y != 0 ? y : Z.CompareTo(other.Z);
        }
        public static VoxelChunkCoord FromCell(VoxelCellCoord cell, int chunkSize)
        {
            if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
            return new VoxelChunkCoord(FloorDiv(cell.X, chunkSize), FloorDiv(cell.Y, chunkSize), FloorDiv(cell.Z, chunkSize));
        }
        public VoxelCellCoord GetCellOrigin(int chunkSize)
        {
            if (chunkSize <= 0) throw new ArgumentOutOfRangeException(nameof(chunkSize));
            return new VoxelCellCoord(checked(X * chunkSize), checked(Y * chunkSize), checked(Z * chunkSize));
        }
        internal static int FloorDiv(int value, int divisor)
        {
            int quotient = value / divisor;
            int remainder = value % divisor;
            return remainder < 0 ? quotient - 1 : quotient;
        }
    }

    public sealed class SparseVoxelChunk
    {
        public const int DefaultSize = 16;
        private readonly VoxelCell[] cells;
        private int nonEmptyCount;
        public VoxelChunkCoord Coordinate { get; private set; }
        public int Size { get; private set; }
        public int CellCount { get { return cells.Length; } }

        public SparseVoxelChunk(VoxelChunkCoord coordinate, int size = DefaultSize)
        {
            if (size < 4 || size > 64 || (size & (size - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(size), "Chunk size must be a power of two between 4 and 64.");
            Coordinate = coordinate; Size = size;
            cells = new VoxelCell[checked(size * size * size)];
        }
        public VoxelCell Get(int x, int y, int z) { return cells[GetIndex(x, y, z)]; }
        internal void Set(int x, int y, int z, VoxelCell cell)
        {
            int index = GetIndex(x, y, z);
            bool wasEmpty = cells[index].IsEmpty;
            bool isEmpty = cell.IsEmpty;
            cells[index] = cell;
            if (wasEmpty && !isEmpty) nonEmptyCount++;
            else if (!wasEmpty && isEmpty) nonEmptyCount--;
        }
        public VoxelCell GetLinear(int index)
        {
            if (index < 0 || index >= cells.Length) throw new ArgumentOutOfRangeException(nameof(index));
            return cells[index];
        }
        public bool IsEmpty { get { return nonEmptyCount == 0; } }
        public int NonEmptyCount { get { return nonEmptyCount; } }
        public VoxelCell[] CopyCells() { return (VoxelCell[])cells.Clone(); }
        private int GetIndex(int x, int y, int z)
        {
            if (x < 0 || x >= Size || y < 0 || y >= Size || z < 0 || z >= Size)
                throw new ArgumentOutOfRangeException("Chunk-local voxel coordinate is outside the chunk.");
            return x + Size * (y + Size * z);
        }
    }

    /// <summary>Sparse semantic voxel storage. Empty chunks are removed automatically.</summary>
    public sealed class SparseVoxelGrid
    {
        private readonly Dictionary<VoxelChunkCoord, SparseVoxelChunk> chunks = new Dictionary<VoxelChunkCoord, SparseVoxelChunk>();
        public int ChunkSize { get; private set; }
        public int ChunkCount { get { return chunks.Count; } }
        public SparseVoxelGrid(int chunkSize = SparseVoxelChunk.DefaultSize)
        {
            if (chunkSize < 4 || chunkSize > 64 || (chunkSize & (chunkSize - 1)) != 0)
                throw new ArgumentOutOfRangeException(nameof(chunkSize));
            ChunkSize = chunkSize;
        }

        public VoxelCell GetCell(VoxelCellCoord cell)
        {
            int lx, ly, lz;
            VoxelChunkCoord coord = GetChunkAndLocal(cell, out lx, out ly, out lz);
            SparseVoxelChunk chunk;
            return chunks.TryGetValue(coord, out chunk) ? chunk.Get(lx, ly, lz) : default(VoxelCell);
        }

        public void SetCell(VoxelCellCoord cell, VoxelCell value)
        {
            int lx, ly, lz;
            VoxelChunkCoord coord = GetChunkAndLocal(cell, out lx, out ly, out lz);
            SparseVoxelChunk chunk;
            if (!chunks.TryGetValue(coord, out chunk))
            {
                if (value.IsEmpty) return;
                chunk = new SparseVoxelChunk(coord, ChunkSize);
                chunks.Add(coord, chunk);
            }
            chunk.Set(lx, ly, lz, value);
            if (chunk.IsEmpty) chunks.Remove(coord);
        }

        public bool TryGetChunk(VoxelChunkCoord coordinate, out SparseVoxelChunk chunk)
        { return chunks.TryGetValue(coordinate, out chunk); }

        public List<VoxelChunkCoord> GetChunkCoordinatesSorted()
        {
            List<VoxelChunkCoord> result = new List<VoxelChunkCoord>(chunks.Keys);
            result.Sort();
            return result;
        }

        public void Clear() { chunks.Clear(); }

        private VoxelChunkCoord GetChunkAndLocal(VoxelCellCoord cell, out int localX, out int localY, out int localZ)
        {
            VoxelChunkCoord chunk = VoxelChunkCoord.FromCell(cell, ChunkSize);
            localX = cell.X - checked(chunk.X * ChunkSize);
            localY = cell.Y - checked(chunk.Y * ChunkSize);
            localZ = cell.Z - checked(chunk.Z * ChunkSize);
            return chunk;
        }
    }

    public static class SdfVoxelClassifier
    {
        public static VoxelCellType Classify(float signedDistance, float shellThickness)
        {
            if (float.IsNaN(signedDistance) || float.IsInfinity(signedDistance))
                throw new ArgumentException("Signed distance must be finite.", nameof(signedDistance));
            if (float.IsNaN(shellThickness) || float.IsInfinity(shellThickness) || shellThickness <= 0f)
                throw new ArgumentOutOfRangeException(nameof(shellThickness));
            if (signedDistance > 0f) return VoxelCellType.Empty;
            return signedDistance >= -shellThickness ? VoxelCellType.Hull : VoxelCellType.Interior;
        }

        public static SparseVoxelChunk ClassifyChunk(ISignedDistanceField field, VoxelChunkCoord coordinate,
            float cellSize, float shellThickness, int chunkSize = SparseVoxelChunk.DefaultSize)
        {
            if (field == null) throw new ArgumentNullException(nameof(field));
            if (float.IsNaN(cellSize) || float.IsInfinity(cellSize) || cellSize <= 0f) throw new ArgumentOutOfRangeException(nameof(cellSize));
            if (float.IsNaN(shellThickness) || float.IsInfinity(shellThickness) || shellThickness <= 0f) throw new ArgumentOutOfRangeException(nameof(shellThickness));
            SparseVoxelChunk chunk = new SparseVoxelChunk(coordinate, chunkSize);
            VoxelCellCoord origin = coordinate.GetCellOrigin(chunkSize);
            for (int z = 0; z < chunkSize; z++)
            for (int y = 0; y < chunkSize; y++)
            for (int x = 0; x < chunkSize; x++)
            {
                KernelVector3 center = new KernelVector3(
                    (origin.X + x + 0.5f) * cellSize,
                    (origin.Y + y + 0.5f) * cellSize,
                    (origin.Z + z + 0.5f) * cellSize);
                VoxelCellType type = Classify(field.Sample(center), shellThickness);
                if (type != VoxelCellType.Empty) chunk.Set(x, y, z, new VoxelCell(type));
            }
            return chunk;
        }
    }
}
