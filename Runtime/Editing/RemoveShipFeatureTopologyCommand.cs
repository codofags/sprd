using System;

namespace SporeShipCreator
{
    /// <summary>Removes optional authored topology attached to a feature; Undo restores the exact topology archive.</summary>
    public sealed class RemoveShipFeatureTopologyCommand : IShipEditCommand
    {
        private readonly string featureId;
        private HalfEdgeMeshArchive before;
        private bool captured;
        public string Name => "Remove feature topology";
        public RemoveShipFeatureTopologyCommand(string featureId)
        { if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId)); this.featureId = featureId; }
        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            // Must remain valid after Apply (when the topology is absent) and after Undo (when it is present).
            return new EditImpact(Name, ShipDirtyKind.Authoring | ShipDirtyKind.ShellGeometry | ShipDirtyKind.PreviewMeshes | ShipDirtyKind.Metrics | ShipDirtyKind.Validation | ShipDirtyKind.Export, new[] { ShipDependencyGraph.TopologyEntityId(featureId) });
        }
        public void Apply(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            if (!captured)
            {
                before = document.CopyFeatureTopologyArchive(featureId);
                if (before == null) throw new InvalidOperationException("Feature '" + featureId + "' has no topology to remove.");
                captured = true;
            }
            document.ReplaceFeatureTopology(featureId, null);
        }
        public void Revert(ShipDesignDocument document)
        { document.EnsureMutationScopeActive(); if (!captured || before == null) throw new InvalidOperationException("There is no authored topology to restore."); document.ReplaceFeatureTopology(featureId, before); }
    }
}
