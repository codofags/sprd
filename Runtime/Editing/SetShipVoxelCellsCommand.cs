using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    [Serializable]
    public struct ShipVoxelCellChange
    {
        public VoxelCellCoord Coordinate;
        public VoxelCell Value;
        public ShipVoxelCellChange(VoxelCellCoord coordinate, VoxelCell value) { Coordinate = coordinate; Value = value; }
    }

    /// <summary>Transactional batch edit for the document-owned sparse voxel grid.</summary>
    public sealed class SetShipVoxelCellsCommand : IShipEditCommand
    {
        private readonly string featureId;
        private readonly string name;
        private readonly ShipVoxelCellChange[] after;
        private ShipVoxelCellChange[] before;
        private bool capturedBefore;
        public string Name => name;

        public SetShipVoxelCellsCommand(string featureId, IList<ShipVoxelCellChange> changes, string commandName = "Edit voxel cells")
        {
            if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId));
            if (changes == null || changes.Count == 0) throw new ArgumentException("At least one voxel change is required.", nameof(changes));
            this.featureId = featureId.Trim();
            name = string.IsNullOrWhiteSpace(commandName) ? "Edit voxel cells" : commandName;
            after = new ShipVoxelCellChange[changes.Count];
            HashSet<VoxelCellCoord> unique = new HashSet<VoxelCellCoord>();
            for (int i = 0; i < changes.Count; i++)
            {
                if (!unique.Add(changes[i].Coordinate)) throw new ArgumentException("Voxel command contains duplicate cell coordinates.", nameof(changes));
                after[i] = changes[i];
            }
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            EnsureFeature(document);
            return new EditImpact(name,
                ShipDirtyKind.Authoring | ShipDirtyKind.StructuralRegions | ShipDirtyKind.PreviewMeshes |
                ShipDirtyKind.Metrics | ShipDirtyKind.Validation | ShipDirtyKind.Export,
                new[] { ShipDependencyGraph.VoxelEntityId(featureId) });
        }

        public void Apply(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            EnsureFeature(document);
            SparseVoxelGrid grid = document.CreateVoxelGrid();
            if (!capturedBefore)
            {
                before = new ShipVoxelCellChange[after.Length];
                for (int i = 0; i < after.Length; i++) before[i] = new ShipVoxelCellChange(after[i].Coordinate, grid.GetCell(after[i].Coordinate));
                capturedBefore = true;
            }
            for (int i = 0; i < after.Length; i++) grid.SetCell(after[i].Coordinate, after[i].Value);
            document.ReplaceVoxelGrid(SparseVoxelGridPersistence.Capture(grid));
        }

        public void Revert(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            EnsureFeature(document);
            if (!capturedBefore) throw new InvalidOperationException("Voxel command has not been applied yet.");
            SparseVoxelGrid grid = document.CreateVoxelGrid();
            for (int i = 0; i < before.Length; i++) grid.SetCell(before[i].Coordinate, before[i].Value);
            document.ReplaceVoxelGrid(SparseVoxelGridPersistence.Capture(grid));
        }

        private void EnsureFeature(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            for (int i = 0; i < document.Features.Count; i++) if (document.Features[i].FeatureId == featureId) return;
            throw new KeyNotFoundException("Unknown feature '" + featureId + "'.");
        }
    }
}
