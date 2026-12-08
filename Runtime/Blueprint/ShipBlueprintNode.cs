using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    public enum ShipNodeKind
    {
        LegacyModule = 0, Body = 1, SecondaryHull = 2, Cockpit = 3, WingFin = 4,
        Thruster = 5, Weapon = 6, SpaceModule = 7, Detail = 8, Effect = 9
    }

    public enum ShipBlueprintNodeRole
    {
        Root,
        CoreChassis,
        Nose,
        Cockpit,
        LeftWing,
        RightWing,
        EngineBlock,
        Tail,
        Ordnance,
        Details,
        SidePod,
        Part
    }

    /// <summary>
    /// Immutable node in the v6 assembly plan. ModuleId is intentionally unresolved in the
    /// DNA phase; ShipGrammarResolver will assign a compatible implementation in a later phase.
    /// </summary>
    [Serializable]
    public sealed class ShipBlueprintNode
    {
        [SerializeField] private string nodeId;
        [SerializeField] private string parentNodeId;
        [SerializeField] private ShipBlueprintNodeRole role;
        [SerializeField] private string moduleId;
        [SerializeField] private int subSeed;
        [SerializeField] private bool locked;
        [SerializeField] private ShipBlueprintNode[] children;
        [SerializeField] private PartTransformSpec partTransform;
        [SerializeField] private SurfaceAttachmentSpec surfaceAttachment;
        [SerializeField] private ShipNodeKind nodeKind;
        [SerializeField] private PartPaintSpec paintSpec;
        [SerializeField] private NodePort nodePort;

        [NonSerialized] private ReadOnlyCollection<ShipBlueprintNode> readOnlyChildren;

        public string NodeId => nodeId;
        public string ParentNodeId => parentNodeId;
        public ShipBlueprintNodeRole Role => role;
        public string ModuleId => moduleId;
        public int SubSeed => subSeed;
        public bool Locked => locked;
        public PartTransformSpec PartTransform => partTransform;
        public SurfaceAttachmentSpec SurfaceAttachment => surfaceAttachment;
        public ShipNodeKind NodeKind => nodeKind;
        public PartPaintSpec PaintSpec => paintSpec;
        public NodePort Port => Enum.IsDefined(typeof(NodePort), nodePort) && nodePort != NodePort.Unspecified
            ? nodePort : NodePort.Surface;
        public IReadOnlyList<ShipBlueprintNode> Children => GetChildrenView();

        // Original constructor retained for existing callers and serialized Blueprint compatibility.
        public ShipBlueprintNode(string nodeId, string parentNodeId, ShipBlueprintNodeRole role,
            string moduleId, int subSeed, bool locked, IList<ShipBlueprintNode> children = null,
            PartTransformSpec partTransform = null, SurfaceAttachmentSpec surfaceAttachment = null)
            : this(nodeId, parentNodeId, role, moduleId, subSeed, locked, children,
                partTransform, surfaceAttachment, ShipNodeKind.LegacyModule, null, NodePort.Surface)
        {
        }

        public ShipBlueprintNode(string nodeId, string parentNodeId, ShipBlueprintNodeRole role,
            string moduleId, int subSeed, bool locked, IList<ShipBlueprintNode> children,
            PartTransformSpec partTransform, SurfaceAttachmentSpec surfaceAttachment,
            ShipNodeKind nodeKind, PartPaintSpec paintSpec)
            : this(nodeId, parentNodeId, role, moduleId, subSeed, locked, children,
                partTransform, surfaceAttachment, nodeKind, paintSpec, NodePort.Surface)
        {
        }

        public ShipBlueprintNode(string nodeId, string parentNodeId, ShipBlueprintNodeRole role,
            string moduleId, int subSeed, bool locked, IList<ShipBlueprintNode> children,
            PartTransformSpec partTransform, SurfaceAttachmentSpec surfaceAttachment,
            ShipNodeKind nodeKind, PartPaintSpec paintSpec, NodePort nodePort)
        {
            if (string.IsNullOrEmpty(nodeId)) throw new ArgumentException("Node ID cannot be empty.", nameof(nodeId));
            this.nodeId = nodeId;
            this.parentNodeId = parentNodeId ?? string.Empty;
            this.role = role;
            this.moduleId = moduleId ?? string.Empty;
            this.subSeed = subSeed;
            this.locked = locked;
            this.children = children == null ? new ShipBlueprintNode[0] : CopyChildren(children);
            this.partTransform = partTransform == null ? null : partTransform.Clone();
            this.surfaceAttachment = surfaceAttachment == null ? null : surfaceAttachment.Clone();
            this.nodeKind = Enum.IsDefined(typeof(ShipNodeKind), nodeKind) ? nodeKind : ShipNodeKind.LegacyModule;
            this.paintSpec = paintSpec == null ? null : paintSpec.Clone();
            this.nodePort = Enum.IsDefined(typeof(NodePort), nodePort) ? nodePort : NodePort.Surface;
            readOnlyChildren = Array.AsReadOnly(this.children);
        }

        public ShipBlueprintNode WithLocked(bool value)
        {
            return new ShipBlueprintNode(nodeId, parentNodeId, role, moduleId, subSeed, value, children,
                partTransform, surfaceAttachment, nodeKind, paintSpec, Port);
        }

        public ShipBlueprintNode WithModuleId(string value)
        {
            return new ShipBlueprintNode(nodeId, parentNodeId, role, value, subSeed, locked, children,
                partTransform, surfaceAttachment, nodeKind, paintSpec, Port);
        }

        public ShipBlueprintNode WithSubSeed(int value)
        {
            return new ShipBlueprintNode(nodeId, parentNodeId, role, moduleId, value, locked, children,
                partTransform, surfaceAttachment, nodeKind, paintSpec, Port);
        }

        public ShipBlueprintNode WithChildren(IList<ShipBlueprintNode> value)
        {
            return new ShipBlueprintNode(nodeId, parentNodeId, role, moduleId, subSeed, locked, value,
                partTransform, surfaceAttachment, nodeKind, paintSpec, Port);
        }

        public ShipBlueprintNode WithPartPlacement(PartTransformSpec transform, SurfaceAttachmentSpec attachment)
        {
            return new ShipBlueprintNode(nodeId, parentNodeId, role, moduleId, subSeed, locked,
                children, transform, attachment, nodeKind, paintSpec, Port);
        }

        public ShipBlueprintNode WithPaintSpec(PartPaintSpec value)
        {
            return new ShipBlueprintNode(nodeId, parentNodeId, role, moduleId, subSeed, locked,
                children, partTransform, surfaceAttachment, nodeKind, value, Port);
        }

        private IReadOnlyList<ShipBlueprintNode> GetChildrenView()
        {
            if (children == null) children = new ShipBlueprintNode[0];
            if (readOnlyChildren == null) readOnlyChildren = Array.AsReadOnly(children);
            return readOnlyChildren;
        }

        private static ShipBlueprintNode[] CopyChildren(IList<ShipBlueprintNode> source)
        {
            ShipBlueprintNode[] copy = new ShipBlueprintNode[source.Count];
            for (int i = 0; i < source.Count; i++) copy[i] = source[i];
            return copy;
        }
    }
}
