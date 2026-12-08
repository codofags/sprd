using System;

namespace SporeShipCreator
{
    /// <summary>Whole-grid replacement command for importing/baking voxel data as one Undo step.</summary>
    public sealed class ReplaceShipVoxelGridCommand : IShipEditCommand
    {
        private readonly SparseVoxelGridArchive after;
        private SparseVoxelGridArchive before;
        private bool captured;
        public string Name => "Replace voxel grid";
        public ReplaceShipVoxelGridCommand(SparseVoxelGrid replacement)
        { if (replacement == null) throw new ArgumentNullException(nameof(replacement)); after = SparseVoxelGridPersistence.Capture(replacement); }
        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            System.Collections.Generic.List<string> affected = new System.Collections.Generic.List<string>();
            for (int i = 0; i < document.Features.Count; i++)
                affected.Add(ShipDependencyGraph.VoxelEntityId(document.Features[i].FeatureId));
            return new EditImpact(Name, ShipDirtyKind.Authoring | ShipDirtyKind.StructuralRegions | ShipDirtyKind.PreviewMeshes | ShipDirtyKind.Metrics | ShipDirtyKind.Validation | ShipDirtyKind.Export, affected);
        }
        public void Apply(ShipDesignDocument document)
        { document.EnsureMutationScopeActive(); if (!captured) { before = document.CopyVoxelGridArchive(); captured = true; } document.ReplaceVoxelGrid(after); }
        public void Revert(ShipDesignDocument document)
        { document.EnsureMutationScopeActive(); if (!captured) throw new InvalidOperationException("Voxel grid command has not been applied."); document.ReplaceVoxelGrid(before); }
    }
}
