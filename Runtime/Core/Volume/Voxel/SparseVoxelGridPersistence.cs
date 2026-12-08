using System;
using System.Collections.Generic;
using System.Globalization;

namespace SporeShipCreator
{
    [Serializable]
    public sealed class SparseVoxelGridArchive
    {
        public int chunkSize = SparseVoxelChunk.DefaultSize;
        public List<SparseVoxelChunkArchive> chunks = new List<SparseVoxelChunkArchive>();
        public SparseVoxelGridArchive Clone()
        {
            SparseVoxelGridArchive copy = new SparseVoxelGridArchive { chunkSize = chunkSize };
            if (chunks == null) copy.chunks = null;
            else for (int i = 0; i < chunks.Count; i++) copy.chunks.Add(chunks[i] == null ? null : chunks[i].Clone());
            return copy;
        }
    }

    [Serializable]
    public sealed class SparseVoxelChunkArchive
    {
        public int x, y, z;
        public List<SparseVoxelCellArchive> cells = new List<SparseVoxelCellArchive>();
        public SparseVoxelChunkArchive Clone()
        {
            SparseVoxelChunkArchive copy = new SparseVoxelChunkArchive { x = x, y = y, z = z };
            if (cells != null) for (int i = 0; i < cells.Count; i++) copy.cells.Add(cells[i] == null ? null : cells[i].Clone());
            return copy;
        }
    }

    [Serializable]
    public sealed class SparseVoxelCellArchive
    {
        public int index;
        public int type;
        public int flags;
        public string sourceFeatureId;
        public float weight;
        public SparseVoxelCellArchive Clone() { return new SparseVoxelCellArchive { index = index, type = type, flags = flags, sourceFeatureId = sourceFeatureId, weight = weight }; }
    }

    /// <summary>Lossless compact persistence adapter. Only non-empty cells are stored.</summary>
    public static class SparseVoxelGridPersistence
    {
        public static SparseVoxelGridArchive Capture(SparseVoxelGrid grid)
        {
            if (grid == null) throw new ArgumentNullException(nameof(grid));
            SparseVoxelGridArchive archive = new SparseVoxelGridArchive { chunkSize = grid.ChunkSize };
            List<VoxelChunkCoord> coordinates = grid.GetChunkCoordinatesSorted();
            for (int i = 0; i < coordinates.Count; i++)
            {
                SparseVoxelChunk chunk;
                if (!grid.TryGetChunk(coordinates[i], out chunk)) continue;
                SparseVoxelChunkArchive saved = new SparseVoxelChunkArchive { x = coordinates[i].X, y = coordinates[i].Y, z = coordinates[i].Z };
                for (int c = 0; c < chunk.CellCount; c++)
                {
                    VoxelCell cell = chunk.GetLinear(c);
                    if (cell.IsEmpty) continue;
                    saved.cells.Add(new SparseVoxelCellArchive
                    {
                        index = c, type = (int)cell.Type, flags = (int)cell.Flags,
                        sourceFeatureId = cell.SourceFeatureId.ToString(CultureInfo.InvariantCulture), weight = cell.Weight
                    });
                }
                if (saved.cells.Count > 0) archive.chunks.Add(saved);
            }
            return archive;
        }

        public static SparseVoxelGrid Restore(SparseVoxelGridArchive archive)
        {
            if (archive == null) return new SparseVoxelGrid();
            SparseVoxelGrid grid = new SparseVoxelGrid(archive.chunkSize);
            HashSet<VoxelChunkCoord> seenChunks = new HashSet<VoxelChunkCoord>();
            if (archive.chunks == null) throw new FormatException("Voxel archive chunk list is null.");
            for (int i = 0; i < archive.chunks.Count; i++)
            {
                SparseVoxelChunkArchive chunk = archive.chunks[i];
                if (chunk == null) throw new FormatException("Voxel archive contains a null chunk at index " + i + ".");
                VoxelChunkCoord coordinate = new VoxelChunkCoord(chunk.x, chunk.y, chunk.z);
                if (!seenChunks.Add(coordinate)) throw new FormatException("Voxel archive contains duplicate chunk coordinate " + coordinate.X + "," + coordinate.Y + "," + coordinate.Z + ".");
                if (chunk.cells == null) throw new FormatException("Voxel archive chunk has a null cell list.");
                if (chunk.cells.Count == 0) throw new FormatException("Voxel archive must not store empty sparse chunks.");
                HashSet<int> seenCells = new HashSet<int>();
                VoxelCellCoord origin = coordinate.GetCellOrigin(grid.ChunkSize);
                for (int c = 0; c < chunk.cells.Count; c++)
                {
                    SparseVoxelCellArchive saved = chunk.cells[c];
                    if (saved == null) throw new FormatException("Voxel archive contains a null cell record.");
                    if (saved.index < 0 || saved.index >= grid.ChunkSize * grid.ChunkSize * grid.ChunkSize)
                        throw new FormatException("Voxel archive cell index is outside its chunk.");
                    if (!seenCells.Add(saved.index)) throw new FormatException("Voxel archive contains a duplicate cell index.");
                    if (saved.type < 0 || saved.type > byte.MaxValue ||
                        !Enum.IsDefined(typeof(VoxelCellType), (VoxelCellType)saved.type) || saved.type == (int)VoxelCellType.Empty)
                        throw new FormatException("Voxel archive contains an invalid or empty stored cell type.");
                    ulong sourceId = 0UL;
                    if (!string.IsNullOrEmpty(saved.sourceFeatureId) &&
                        !ulong.TryParse(saved.sourceFeatureId, NumberStyles.None, CultureInfo.InvariantCulture, out sourceId))
                        throw new FormatException("Voxel source feature ID is invalid.");
                    const int knownFlagMask = (int)(VoxelCellFlags.UserAuthored | VoxelCellFlags.SystemReserved | VoxelCellFlags.StructuralCritical | VoxelCellFlags.KeepOut | VoxelCellFlags.Locked);
                    if ((saved.flags & ~knownFlagMask) != 0) throw new FormatException("Voxel archive contains unknown cell flag bits.");
                    VoxelCell value;
                    try { value = new VoxelCell((VoxelCellType)saved.type, (VoxelCellFlags)saved.flags, sourceId, saved.weight); }
                    catch (Exception exception) { throw new FormatException("Voxel cell payload is invalid.", exception); }
                    int x = saved.index % grid.ChunkSize;
                    int y = (saved.index / grid.ChunkSize) % grid.ChunkSize;
                    int z = saved.index / (grid.ChunkSize * grid.ChunkSize);
                    grid.SetCell(new VoxelCellCoord(checked(origin.X + x), checked(origin.Y + y), checked(origin.Z + z)), value);
                }
            }
            return grid;
        }
    }
}
