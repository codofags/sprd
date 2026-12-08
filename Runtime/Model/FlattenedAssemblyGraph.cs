using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    /// <summary>One concrete part occurrence in a fully expanded host/subassembly hierarchy.</summary>
    public sealed class FlattenedAssemblyNode
    {
        public string NodeId { get; }
        public string InstancePath { get; }
        public SubassemblyId? DefinitionId { get; }
        public PartId SourcePartId { get; }
        public PartKind Kind { get; }
        public IReadOnlyList<string> Tags { get; }
        public string ParentNodeId { get; }
        public Attachment Attachment { get; }
        public bool IsSubassemblyRoot { get; }
        public AffineTransform3d WorldTransform { get; }
        internal FlattenedAssemblyNode(string nodeId, string path, SubassemblyId? definitionId,
            PartId sourcePartId, PartKind kind, IReadOnlyList<string> tags, string parentNodeId, Attachment attachment, bool isRoot, AffineTransform3d world)
        {
            NodeId = nodeId; InstancePath = path; DefinitionId = definitionId; SourcePartId = sourcePartId; Kind = kind; Tags = tags;
            ParentNodeId = parentNodeId; Attachment = attachment; IsSubassemblyRoot = isRoot; WorldTransform = world;
        }
    }

    /// <summary>Deterministic, occurrence-aware graph. Source PartIds are preserved and never globally remapped.</summary>
    public sealed class FlattenedAssemblyGraph
    {
        private readonly ReadOnlyCollection<FlattenedAssemblyNode> nodes;
        private readonly ReadOnlyDictionary<string, FlattenedAssemblyNode> byId;
        private readonly ReadOnlyCollection<string> issues;
        public IReadOnlyList<FlattenedAssemblyNode> Nodes => nodes;
        public IReadOnlyDictionary<string, FlattenedAssemblyNode> ById => byId;
        public IReadOnlyList<string> Issues => issues;
        public bool Succeeded => issues.Count == 0;

        private FlattenedAssemblyGraph(List<FlattenedAssemblyNode> nodes, Dictionary<string, FlattenedAssemblyNode> byId, List<string> issues)
        { this.nodes = nodes.AsReadOnly(); this.byId = new ReadOnlyDictionary<string, FlattenedAssemblyNode>(byId); this.issues = issues.AsReadOnly(); }

        public static string MakeNodeId(string instancePath, PartId partId)
        {
            string path = instancePath ?? string.Empty;
            return "I" + path.Length + ":" + path + "|P:" + partId;
        }

        public static FlattenedAssemblyGraph Build(SubassemblyAssemblyDocument assembly, SubassemblyEvaluationResult evaluation)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            if (evaluation == null) throw new ArgumentNullException(nameof(evaluation));
            var output = new List<FlattenedAssemblyNode>();
            var index = new Dictionary<string, FlattenedAssemblyNode>(StringComparer.Ordinal);
            var issues = new List<string>();
            if (!evaluation.Succeeded)
            {
                issues.Add("Cannot flatten a failed subassembly evaluation.");
                return new FlattenedAssemblyGraph(output, index, issues);
            }
            var instances = new Dictionary<string, EvaluatedSubassemblyInstance>(StringComparer.Ordinal);
            foreach (EvaluatedSubassemblyInstance instance in evaluation.Instances) instances.Add(instance.InstancePath, instance);

            foreach (EvaluatedSubassemblyPart evaluated in evaluation.Parts)
            {
                string parentNodeId = null;
                Attachment attachment = evaluated.Part.Source.Attachment;
                bool isSubassemblyRoot = false;
                if (evaluated.Part.Source.ParentId.HasValue)
                {
                    parentNodeId = MakeNodeId(evaluated.InstancePath, evaluated.Part.Source.ParentId.Value);
                }
                else if (evaluated.InstancePath != "$host")
                {
                    if (!instances.TryGetValue(evaluated.InstancePath, out EvaluatedSubassemblyInstance instance))
                    { issues.Add("Missing evaluated instance metadata for '" + evaluated.InstancePath + "'."); continue; }
                    parentNodeId = MakeNodeId(instance.ParentInstancePath, instance.ParentPartId);
                    attachment = instance.Attachment;
                    isSubassemblyRoot = evaluated.Part.Source.Id == instance.RootPartId;
                }
                string nodeId = MakeNodeId(evaluated.InstancePath, evaluated.Part.Source.Id);
                var node = new FlattenedAssemblyNode(nodeId, evaluated.InstancePath, evaluated.DefinitionId,
                    evaluated.Part.Source.Id, evaluated.Part.Source.Kind, evaluated.Part.Source.Tags, parentNodeId, attachment, isSubassemblyRoot, evaluated.WorldTransform);
                if (index.ContainsKey(nodeId)) { issues.Add("Duplicate flattened node id '" + nodeId + "'."); continue; }
                index.Add(nodeId, node); output.Add(node);
            }

            foreach (FlattenedAssemblyNode node in output)
                if (!string.IsNullOrEmpty(node.ParentNodeId) && !index.ContainsKey(node.ParentNodeId))
                    issues.Add("Node '" + node.NodeId + "' references missing parent node '" + node.ParentNodeId + "'.");

            output.Sort((a, b) => StringComparer.Ordinal.Compare(a.NodeId, b.NodeId));
            return new FlattenedAssemblyGraph(output, index, issues);
        }

        /// <summary>Pairs exempt from narrow-phase collision checks by the existing mating contract.</summary>
        public ISet<string> BuildPermittedMatingPairKeys()
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlattenedAssemblyNode node in nodes)
            {
                if (!node.IsSubassemblyRoot || node.Attachment.Mode != AttachmentMode.OnSocket || string.IsNullOrEmpty(node.ParentNodeId)) continue;
                result.Add(PairKey(node.NodeId, node.ParentNodeId));
            }
            return result;
        }

        /// <summary>Internal document hierarchy pairs retain the established mating exemption; unrelated instances do not.</summary>
        public ISet<string> BuildSameDocumentAncestorPairKeys()
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlattenedAssemblyNode node in nodes)
            {
                string cursor = node.ParentNodeId;
                while (!string.IsNullOrEmpty(cursor) && byId.TryGetValue(cursor, out FlattenedAssemblyNode parent))
                {
                    if (string.Equals(node.InstancePath, parent.InstancePath, StringComparison.Ordinal))
                        result.Add(PairKey(node.NodeId, parent.NodeId));
                    cursor = parent.ParentNodeId;
                }
            }
            return result;
        }

        public static string PairKey(string a, string b)
        { return string.CompareOrdinal(a, b) <= 0 ? a + "\n" + b : b + "\n" + a; }
    }
}
