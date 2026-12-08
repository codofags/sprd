using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// H0 scheduler boundary: expands edit impacts and rejects stale evaluation results.
    /// It does not run geometry jobs yet; H1/H2 add the actual evaluator queues.
    /// </summary>
    public sealed class ShipDependencyScheduler : IShipDependencyScheduler
    {
        private readonly ShipDependencyGraph graph;
        private readonly HashSet<string> pendingDirtyEntities = new HashSet<string>(StringComparer.Ordinal);
        private long latestRevision = -1;
        private ShipDirtyKind pendingDirtyKinds;

        public ShipDirtyKind PendingDirtyKinds => pendingDirtyKinds;
        public DocumentRevision LatestRevision => new DocumentRevision(Math.Max(0L, latestRevision));
        public int PendingDirtyEntityCount => pendingDirtyEntities.Count;

        public ShipDependencyScheduler(ShipDependencyGraph graph)
        {
            this.graph = graph ?? throw new ArgumentNullException(nameof(graph));
        }

        public void RegisterHullPart(string hullPartId)
        {
            graph.RegisterHullPart(hullPartId);
        }

        public DependencyInvalidation Invalidate(EditImpact impact, DocumentRevision revision)
        {
            if (impact == null) throw new ArgumentNullException(nameof(impact));
            if (revision.Value < latestRevision)
                return new DependencyInvalidation(revision, ShipDirtyKind.None,
                    new List<string>(), new List<string>(), true);

            latestRevision = revision.Value;
            DependencyInvalidation invalidation = graph.Invalidate(impact, revision);
            for (int i = 0; i < invalidation.AffectedEntityIds.Count; i++)
                pendingDirtyEntities.Add(invalidation.AffectedEntityIds[i]);
            pendingDirtyKinds |= impact.DirtyKinds;
            return invalidation;
        }

        public bool CanApplyResult(DocumentRevision resultRevision, DocumentRevision currentDocumentRevision)
        {
            return resultRevision == currentDocumentRevision && resultRevision.Value == latestRevision;
        }

        public IReadOnlyList<string> ConsumePending(DocumentRevision currentDocumentRevision)
        {
            if (latestRevision >= 0 && currentDocumentRevision.Value != latestRevision)
                return new string[0];
            List<string> result = new List<string>(pendingDirtyEntities);
            result.Sort(StringComparer.Ordinal);
            pendingDirtyEntities.Clear();
            pendingDirtyKinds = ShipDirtyKind.None;
            return result.AsReadOnly();
        }

        public void CancelObsolete(DocumentRevision currentDocumentRevision)
        {
            if (latestRevision == currentDocumentRevision.Value) return;
            pendingDirtyEntities.Clear();
            pendingDirtyKinds = ShipDirtyKind.None;
            latestRevision = currentDocumentRevision.Value;
        }
    }
}
