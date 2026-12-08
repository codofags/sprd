using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Describes how stable topology identities survive a topology operation.</summary>
    public sealed class TopologyIdRemap
    {
        private readonly Dictionary<TopologyId, TopologyId[]> targets;
        internal TopologyIdRemap(Dictionary<TopologyId, TopologyId[]> values) { targets = values; }
        public bool ContainsSource(TopologyId source) { return targets.ContainsKey(source); }
        public IReadOnlyList<TopologyId> GetTargets(TopologyId source)
        {
            TopologyId[] values;
            if (!targets.TryGetValue(source, out values)) return Array.AsReadOnly(new TopologyId[0]);
            return Array.AsReadOnly((TopologyId[])values.Clone());
        }
        public bool TryGetSingleTarget(TopologyId source, out TopologyId target)
        {
            TopologyId[] values;
            if (targets.TryGetValue(source, out values) && values.Length == 1) { target = values[0]; return true; }
            target = default(TopologyId);
            return false;
        }
        internal void SetTargets(TopologyId source, TopologyId[] values) { targets[source] = values ?? new TopologyId[0]; }
    }

    public sealed class TopologyEditResult
    {
        public HalfEdgeMesh Mesh { get; private set; }
        public TopologyIdRemap IdRemap { get; private set; }
        public TopologyValidationReport Validation { get; private set; }
        internal TopologyEditResult(HalfEdgeMesh mesh, TopologyIdRemap remap, TopologyValidationReport validation)
        { Mesh = mesh; IdRemap = remap; Validation = validation; }
    }
}
