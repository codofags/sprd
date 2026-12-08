using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace SporeShipCreator
{
    /// <summary>Immutable validated-shape assembly snapshot. Geometric validation is performed separately.</summary>
    public sealed class AssemblyPlan
    {
        private readonly ReadOnlyCollection<AssemblyConnection> connections;
        private readonly ReadOnlyCollection<AssemblySiblingOverlapPermission> siblingOverlapPermissions;

        public AssemblyNode Root { get; private set; }
        public IReadOnlyList<AssemblyConnection> Connections { get { return connections; } }
        public IReadOnlyList<AssemblySiblingOverlapPermission> SiblingOverlapPermissions
        {
            get { return siblingOverlapPermissions; }
        }

        internal AssemblyPlan(AssemblyNode root, IList<AssemblyConnection> connections,
            IList<AssemblySiblingOverlapPermission> siblingOverlapPermissions = null)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            this.connections = (connections == null ? new List<AssemblyConnection>() :
                new List<AssemblyConnection>(connections)).AsReadOnly();
            this.siblingOverlapPermissions = (siblingOverlapPermissions == null
                ? new List<AssemblySiblingOverlapPermission>()
                : new List<AssemblySiblingOverlapPermission>(siblingOverlapPermissions)).AsReadOnly();
        }

        public AssemblyNode FindNode(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) return null;
            return FindNodeRecursive(Root, nodeId);
        }

        private static AssemblyNode FindNodeRecursive(AssemblyNode node, string nodeId)
        {
            if (node.NodeId == nodeId) return node;
            for (int i = 0; i < node.Children.Count; i++)
            {
                AssemblyNode found = FindNodeRecursive(node.Children[i], nodeId);
                if (found != null) return found;
            }
            return null;
        }
    }
}
