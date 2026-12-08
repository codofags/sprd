using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Transactional authoring replacement for a complete topology part, including sidecars and palette slots.</summary>
    public sealed class SetShipFeatureGeometryPartCommand : IShipEditCommand
    {
        private readonly string featureId;
        private readonly string partId;
        private readonly string name;
        private readonly ShipDesignGeometryRecord after;
        private ShipDesignGeometryRecord before;
        private bool capturedBefore;

        public string Name => name;

        public SetShipFeatureGeometryPartCommand(string featureId, ModuleGeometryPart replacement,
            string commandName = "Edit feature geometry part")
            : this(featureId, replacement == null ? null : replacement.PartId, replacement, commandName) { }

        public SetShipFeatureGeometryPartCommand(string featureId, string partId, ModuleGeometryPart replacement,
            string commandName = "Edit feature geometry part")
        {
            if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId));
            if (string.IsNullOrWhiteSpace(partId)) throw new ArgumentException("Part ID cannot be empty.", nameof(partId));
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            this.featureId = featureId.Trim();
            this.partId = partId.Trim();
            name = string.IsNullOrWhiteSpace(commandName) ? "Edit feature geometry part" : commandName;
            after = new ShipDesignGeometryRecord(this.featureId, this.partId, replacement);
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            EnsureFeature(document);
            return new EditImpact(name,
                ShipDirtyKind.Authoring | ShipDirtyKind.ShellGeometry | ShipDirtyKind.PreviewMeshes |
                ShipDirtyKind.Metrics | ShipDirtyKind.Validation | ShipDirtyKind.Export,
                new[] { ShipDependencyGraph.TopologyEntityId(featureId) });
        }

        public void Apply(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            EnsureFeature(document);
            if (!capturedBefore)
            {
                before = document.CopyFeatureGeometryRecord(featureId, partId);
                capturedBefore = true;
            }
            document.ReplaceFeatureGeometryRecord(featureId, partId, after);
        }

        public void Revert(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            EnsureFeature(document);
            if (!capturedBefore) throw new InvalidOperationException("Geometry part command has not been applied yet.");
            document.ReplaceFeatureGeometryRecord(featureId, partId, before);
        }

        private void EnsureFeature(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            for (int i = 0; i < document.Features.Count; i++)
                if (string.Equals(document.Features[i].FeatureId, featureId, StringComparison.Ordinal)) return;
            throw new KeyNotFoundException("Unknown feature '" + featureId + "'.");
        }
    }
}
