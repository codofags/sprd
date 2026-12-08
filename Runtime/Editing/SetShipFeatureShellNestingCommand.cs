using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// Persists an explicit ShellId/FaceTopologyId/parent contract for one feature topology part.
    /// After topology edits, a new complete mapping must be submitted explicitly; pending identities
    /// are candidates only and never carry a nesting certificate across the edit.
    /// </summary>
    public sealed class SetShipFeatureShellNestingCommand : IShipEditCommand
    {
        private readonly string featureId;
        private readonly string partId;
        private readonly ShellNestingExpectation expectation;
        private readonly string name;
        private ShipDesignGeometryRecord before;
        private ShipDesignGeometryRecord after;
        private bool capturedBefore;

        public string Name { get { return name; } }

        public SetShipFeatureShellNestingCommand(string featureId, string partId,
            ShellNestingExpectation expectation, string commandName = "Set shell nesting contract")
        {
            if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId));
            if (string.IsNullOrWhiteSpace(partId)) throw new ArgumentException("Part ID cannot be empty.", nameof(partId));
            if (expectation == null) throw new ArgumentNullException(nameof(expectation));
            this.featureId = featureId.Trim();
            this.partId = partId.Trim();
            this.expectation = expectation;
            name = string.IsNullOrWhiteSpace(commandName) ? "Set shell nesting contract" : commandName;
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            EnsureFeature(document);
            if (document.CopyFeatureGeometryRecord(featureId, partId) == null)
                throw new KeyNotFoundException("Feature part '" + featureId + "/" + partId + "' has no topology record.");
            return new EditImpact(name,
                ShipDirtyKind.Authoring | ShipDirtyKind.ShellGeometry | ShipDirtyKind.Metrics |
                ShipDirtyKind.Validation | ShipDirtyKind.Export,
                new[] { ShipDependencyGraph.TopologyEntityId(featureId) });
        }

        public void Apply(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            EnsureFeature(document);
            if (!capturedBefore)
            {
                before = document.CopyFeatureGeometryRecord(featureId, partId);
                if (before == null)
                    throw new KeyNotFoundException("Feature part '" + featureId + "/" + partId + "' has no topology record.");
                after = before.WithShellNestingExpectation(expectation);
                capturedBefore = true;
            }
            document.ReplaceFeatureGeometryRecord(featureId, partId, after);
        }

        public void Revert(ShipDesignDocument document)
        {
            document.EnsureMutationScopeActive();
            EnsureFeature(document);
            if (!capturedBefore) throw new InvalidOperationException("Shell nesting command has not been applied yet.");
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
