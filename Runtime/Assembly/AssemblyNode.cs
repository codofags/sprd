using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Immutable runtime node in the assembly tree.</summary>
    public sealed class AssemblyNode
    {
        private readonly ReadOnlyCollection<ShipMountSlot> mountSlots;
        private readonly ReadOnlyCollection<Bounds> localClearanceVolumes;
        private readonly ReadOnlyCollection<Matrix4x4> localClearanceVolumeLocalTransforms;
        private readonly ReadOnlyCollection<AssemblyNode> children;

        public string NodeId { get; private set; }
        public string ParentNodeId { get; private set; }
        public string ModuleId { get; private set; }
        public AssemblyNodeType NodeType { get; private set; }
        public AssemblyTransform LocalTransform { get; private set; }
        public ShipMountSlot RootMount { get; private set; }
        public IReadOnlyList<ShipMountSlot> MountSlots { get { return mountSlots; } }
        public IReadOnlyList<AssemblyNode> Children { get { return children; } }
        public bool HasLocalBounds { get; private set; }
        public Bounds LocalBounds { get; private set; }
        public IReadOnlyList<Bounds> LocalClearanceVolumes { get { return localClearanceVolumes; } }
        public IReadOnlyList<Matrix4x4> LocalClearanceVolumeLocalTransforms
        {
            get { return localClearanceVolumeLocalTransforms; }
        }

        internal AssemblyNode(string nodeId, string parentNodeId, ModuleMountContract contract,
            AssemblyTransform localTransform, IList<AssemblyNode> children)
        {
            NodeId = nodeId;
            ParentNodeId = parentNodeId ?? string.Empty;
            ModuleId = contract.ModuleId;
            NodeType = contract.NodeType;
            RootMount = contract.RootMount;
            LocalTransform = localTransform;
            mountSlots = new List<ShipMountSlot>(contract.ProvidedSlots).AsReadOnly();
            this.children = (children == null ? new List<AssemblyNode>() : new List<AssemblyNode>(children)).AsReadOnly();
            HasLocalBounds = contract.HasLocalBounds;
            LocalBounds = contract.LocalBounds;
            localClearanceVolumes = new List<Bounds>(contract.LocalClearanceVolumes).AsReadOnly();
            localClearanceVolumeLocalTransforms =
                new List<Matrix4x4>(contract.LocalClearanceVolumeLocalTransforms).AsReadOnly();
        }
    }

    public sealed class AssemblyConnection
    {
        public string ParentNodeId { get; private set; }
        public string ParentSlotId { get; private set; }
        public string ChildNodeId { get; private set; }
        public string ChildMountSlotId { get; private set; }
        public AssemblyTransform ChildLocalTransform { get; private set; }
        public BulkheadMatchResult BulkheadMatch { get; private set; }
        public bool IsSurfaceAttachment { get; private set; }
        public bool HasAllowedIntersectionBounds { get; private set; }
        public Bounds AllowedIntersectionBoundsInParent { get; private set; }
        public PartTransformSpec PartTransformOverride { get; private set; }

        internal AssemblyConnection(string parentNodeId, string parentSlotId, string childNodeId,
            string childMountSlotId, AssemblyTransform childLocalTransform, BulkheadMatchResult bulkheadMatch,
            bool isSurfaceAttachment = false, Bounds? allowedIntersectionBoundsInParent = null,
            PartTransformSpec partTransformOverride = null)
        {
            ParentNodeId = parentNodeId;
            ParentSlotId = parentSlotId;
            ChildNodeId = childNodeId;
            ChildMountSlotId = childMountSlotId;
            ChildLocalTransform = childLocalTransform;
            BulkheadMatch = bulkheadMatch;
            IsSurfaceAttachment = isSurfaceAttachment;
            HasAllowedIntersectionBounds = allowedIntersectionBoundsInParent.HasValue;
            AllowedIntersectionBoundsInParent = allowedIntersectionBoundsInParent ?? new Bounds();
            PartTransformOverride = partTransformOverride == null ? null : partTransformOverride.Clone();
        }
    }
}
