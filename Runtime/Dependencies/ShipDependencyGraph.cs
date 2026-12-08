using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// Directed acyclic invalidation graph. Edges point from a source entity to entities
    /// that must be reevaluated when that source changes.
    /// </summary>
    public sealed class ShipDependencyGraph
    {
        private readonly Dictionary<string, HashSet<string>> dependents =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        public int NodeCount => dependents.Count;

        public void AddNode(string entityId)
        {
            ValidateId(entityId, nameof(entityId));
            if (!dependents.ContainsKey(entityId))
                dependents.Add(entityId, new HashSet<string>(StringComparer.Ordinal));
        }

        public void RegisterHullPart(string hullPartId)
        {
            ValidateId(hullPartId, nameof(hullPartId));
            string hullEntity = "hull/" + hullPartId;
            string geometryEntity = "hull-geometry/" + hullPartId;
            string meshEntity = "hull-mesh/" + hullPartId;
            string validationEntity = "hull-validation/" + hullPartId;
            AddDependency(hullEntity, geometryEntity);
            AddDependency(geometryEntity, meshEntity);
            AddDependency(geometryEntity, validationEntity);
        }

        public void AddDependency(string sourceEntityId, string dependentEntityId)
        {
            ValidateId(sourceEntityId, nameof(sourceEntityId));
            ValidateId(dependentEntityId, nameof(dependentEntityId));
            if (string.Equals(sourceEntityId, dependentEntityId, StringComparison.Ordinal))
                throw new ArgumentException("A dependency cannot point to itself.");
            AddNode(sourceEntityId);
            AddNode(dependentEntityId);
            if (HasPath(dependentEntityId, sourceEntityId))
                throw new InvalidOperationException("Dependency would introduce a cycle: " + sourceEntityId + " -> " + dependentEntityId + ".");
            dependents[sourceEntityId].Add(dependentEntityId);
        }

        public IReadOnlyList<string> GetDirectDependents(string entityId)
        {
            ValidateId(entityId, nameof(entityId));
            HashSet<string> values;
            if (!dependents.TryGetValue(entityId, out values)) return new string[0];
            List<string> result = new List<string>(values);
            result.Sort(StringComparer.Ordinal);
            return result.AsReadOnly();
        }

        public DependencyInvalidation Invalidate(EditImpact impact, DocumentRevision revision)
        {
            if (impact == null) throw new ArgumentNullException(nameof(impact));
            List<string> roots = new List<string>(impact.ChangedEntityIds);
            return Invalidate(roots, revision, impact.DirtyKinds);
        }

        public DependencyInvalidation Invalidate(IEnumerable<string> changedEntityIds, DocumentRevision revision)
        {
            return Invalidate(changedEntityIds, revision, ShipDirtyKind.AllDerived);
        }

        private DependencyInvalidation Invalidate(IEnumerable<string> changedEntityIds,
            DocumentRevision revision, ShipDirtyKind dirtyKinds)
        {
            HashSet<string> visited = new HashSet<string>(StringComparer.Ordinal);
            Queue<string> queue = new Queue<string>();
            if (changedEntityIds != null)
            {
                foreach (string id in changedEntityIds)
                {
                    if (string.IsNullOrWhiteSpace(id)) continue;
                    if (visited.Add(id)) queue.Enqueue(id);
                }
            }
            while (queue.Count > 0)
            {
                string current = queue.Dequeue();
                HashSet<string> children;
                if (!dependents.TryGetValue(current, out children)) continue;
                List<string> sorted = new List<string>(children);
                sorted.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sorted.Count; i++)
                    if (visited.Add(sorted[i])) queue.Enqueue(sorted[i]);
            }

            List<string> affected = new List<string>(visited);
            affected.Sort(StringComparer.Ordinal);
            List<string> order = TopologicalOrder(visited);
            return new DependencyInvalidation(revision, dirtyKinds, affected, order, false);
        }

        public static string FeatureEntityId(string nodeId)
        {
            if (string.IsNullOrWhiteSpace(nodeId)) throw new ArgumentException("Node ID cannot be empty.", nameof(nodeId));
            return "feature/" + nodeId;
        }

        public static string DerivedEntityId(string featureId) => "derived/" + featureId;
        public static string MeshEntityId(string featureId) => "mesh/" + featureId;
        public static string TopologyEntityId(string featureId) => "topology/" + featureId;
        public static string VoxelEntityId(string featureId) => "voxel/" + featureId;
        public static string VoxelMeshEntityId(string featureId) => "voxel-mesh/" + featureId;
        public static string ValidationEntityId(string featureId) => "validation/" + featureId;

        /// <summary>Creates the H0 dependency skeleton from the current Blueprint feature tree.</summary>
        public static ShipDependencyGraph CreateForDocument(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            ShipDependencyGraph graph = new ShipDependencyGraph();
            string documentEntity = "document/" + document.DocumentId;
            graph.AddNode(documentEntity);
            ShipBlueprintV6 blueprint = document.Blueprint;
            Dictionary<string, string> stableFeatureIds = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < document.Features.Count; i++)
            {
                ShipDesignFeatureRecord feature = document.Features[i];
                stableFeatureIds.Add(feature.SourceNodeId, feature.FeatureId);
            }
            AddNodeDependencies(graph, documentEntity, blueprint.Root, stableFeatureIds);
            // Global parameter edits can affect the entire current hull/assembly tree.
            graph.AddDependency("design/parameters", stableFeatureIds[blueprint.Root.NodeId]);

            // Native M3 hulls are independent document entities. Their parameter edits must
            // invalidate only their own evaluated geometry, render bake and validation outputs.
            IReadOnlyList<ShipDesignHullPartRecord> hullParts = document.HullParts;
            for (int i = 0; i < hullParts.Count; i++)
            {
                graph.RegisterHullPart(hullParts[i].id);
            }
            return graph;
        }

        private static void AddNodeDependencies(ShipDependencyGraph graph, string parentEntity,
            ShipBlueprintNode node, IDictionary<string, string> stableFeatureIds)
        {
            string featureEntity;
            if (!stableFeatureIds.TryGetValue(node.NodeId, out featureEntity))
                throw new InvalidOperationException("No stable FeatureId exists for Blueprint node '" + node.NodeId + "'.");
            string derivedEntity = DerivedEntityId(featureEntity);
            string meshEntity = MeshEntityId(featureEntity);
            graph.AddDependency(parentEntity, featureEntity);
            string topologyEntity = TopologyEntityId(featureEntity);
            string voxelEntity = VoxelEntityId(featureEntity);
            string voxelMeshEntity = VoxelMeshEntityId(featureEntity);
            string validationEntity = ValidationEntityId(featureEntity);
            graph.AddDependency(featureEntity, derivedEntity);
            graph.AddDependency(featureEntity, topologyEntity);
            graph.AddDependency(topologyEntity, derivedEntity);
            graph.AddDependency(derivedEntity, meshEntity);
            graph.AddDependency(topologyEntity, validationEntity);
            graph.AddDependency(featureEntity, voxelEntity);
            graph.AddDependency(voxelEntity, voxelMeshEntity);
            graph.AddDependency(voxelMeshEntity, meshEntity);
            graph.AddDependency(voxelEntity, validationEntity);
            for (int i = 0; i < node.Children.Count; i++)
                AddNodeDependencies(graph, featureEntity, node.Children[i], stableFeatureIds);
        }

        private bool HasPath(string from, string target)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            Stack<string> stack = new Stack<string>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                string current = stack.Pop();
                if (!seen.Add(current)) continue;
                if (string.Equals(current, target, StringComparison.Ordinal)) return true;
                HashSet<string> next;
                if (dependents.TryGetValue(current, out next))
                    foreach (string child in next) stack.Push(child);
            }
            return false;
        }

        private List<string> TopologicalOrder(HashSet<string> subset)
        {
            Dictionary<string, int> indegree = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string id in subset) indegree[id] = 0;
            foreach (string source in subset)
            {
                HashSet<string> children;
                if (!dependents.TryGetValue(source, out children)) continue;
                foreach (string child in children)
                    if (subset.Contains(child)) indegree[child]++;
            }
            SortedSet<string> ready = new SortedSet<string>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, int> pair in indegree)
                if (pair.Value == 0) ready.Add(pair.Key);
            List<string> result = new List<string>(subset.Count);
            while (ready.Count > 0)
            {
                string current = ready.Min;
                ready.Remove(current);
                result.Add(current);
                HashSet<string> children;
                if (!dependents.TryGetValue(current, out children)) continue;
                foreach (string child in children)
                {
                    if (!subset.Contains(child)) continue;
                    indegree[child]--;
                    if (indegree[child] == 0) ready.Add(child);
                }
            }
            if (result.Count != subset.Count)
                throw new InvalidOperationException("Dependency graph contains a cycle.");
            return result;
        }

        private static void ValidateId(string value, string parameterName)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Entity ID cannot be empty.", parameterName);
        }
    }
}
