using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace SporeShipCreator
{
    [Flags]
    public enum ShipDirtyKind
    {
        None = 0,
        Authoring = 1 << 0,
        FeatureIndex = 1 << 1,
        DerivedParameters = 1 << 2,
        ShellGeometry = 1 << 3,
        StructuralRegions = 1 << 4,
        ComponentAttachments = 1 << 5,
        PreviewMeshes = 1 << 6,
        Materials = 1 << 7,
        Metrics = 1 << 8,
        Validation = 1 << 9,
        Export = 1 << 10,
        AllDerived = DerivedParameters | ShellGeometry | StructuralRegions |
                     ComponentAttachments | PreviewMeshes | Metrics | Validation | Export
    }

    /// <summary>Declarative invalidation emitted by an edit command; contains no Unity objects.</summary>
    public sealed class EditImpact
    {
        private readonly ReadOnlyCollection<string> changedEntityIds;

        public string Description { get; }
        public ShipDirtyKind DirtyKinds { get; }
        public IReadOnlyList<string> ChangedEntityIds => changedEntityIds;

        public EditImpact(string description, ShipDirtyKind dirtyKinds, IEnumerable<string> changedEntityIds)
        {
            Description = description ?? string.Empty;
            DirtyKinds = dirtyKinds;
            List<string> copy = new List<string>();
            HashSet<string> unique = new HashSet<string>(StringComparer.Ordinal);
            if (changedEntityIds != null)
            {
                foreach (string id in changedEntityIds)
                {
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    if (unique.Add(id)) copy.Add(id);
                }
            }
            copy.Sort(StringComparer.Ordinal);
            this.changedEntityIds = copy.AsReadOnly();
        }

        public static EditImpact ForBlueprintNode(ShipDesignDocument document, string nodeId,
            string description, ShipDirtyKind kinds)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (string.IsNullOrWhiteSpace(nodeId)) throw new ArgumentException("Node ID cannot be empty.", nameof(nodeId));
            string featureEntityId = ShipDependencyGraph.FeatureEntityId(nodeId);
            for (int i = 0; i < document.Features.Count; i++)
            {
                ShipDesignFeatureRecord feature = document.Features[i];
                if (string.Equals(feature.SourceNodeId, nodeId, StringComparison.Ordinal))
                {
                    featureEntityId = feature.FeatureId;
                    break;
                }
            }
            return new EditImpact(description, kinds, new[] { featureEntityId });
        }
    }

    public sealed class DependencyInvalidation
    {
        private readonly ReadOnlyCollection<string> affectedEntityIds;
        private readonly ReadOnlyCollection<string> evaluationOrder;

        public DocumentRevision Revision { get; }
        public ShipDirtyKind DirtyKinds { get; }
        public IReadOnlyList<string> AffectedEntityIds => affectedEntityIds;
        public IReadOnlyList<string> EvaluationOrder => evaluationOrder;
        public bool IsStaleRequest { get; }

        internal DependencyInvalidation(DocumentRevision revision, ShipDirtyKind dirtyKinds,
            IList<string> affected, IList<string> ordered, bool stale)
        {
            Revision = revision;
            DirtyKinds = dirtyKinds;
            affectedEntityIds = new List<string>(affected ?? new List<string>()).AsReadOnly();
            evaluationOrder = new List<string>(ordered ?? new List<string>()).AsReadOnly();
            IsStaleRequest = stale;
        }
    }
}
