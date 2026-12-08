using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace SporeShipCreator
{
    /// <summary>
    /// Immutable, renderer- and document-neutral output of the deterministic growth planner.
    /// Native ShipDocument generation consumes this directly; Blueprint is only an optional
    /// compatibility projection for older callers.
    /// </summary>
    public sealed class ShipNodeGrowthPlan
    {
        public string ShipName { get; }
        public int Seed { get; }
        public int NameSeed { get; }
        public ShipNodeGrowthPreset Preset { get; }
        public ShipParameters Parameters { get; }
        public string PaletteId { get; }
        public int GrowthDepth { get; }
        public ShipNodeGrowthPlanNode Root { get; }

        internal ShipNodeGrowthPlan(string shipName, int seed, int nameSeed,
            ShipNodeGrowthPreset preset, ShipParameters parameters, string paletteId,
            int growthDepth, ShipNodeGrowthPlanNode root)
        {
            ShipName = shipName ?? string.Empty;
            Seed = seed;
            NameSeed = nameSeed;
            Preset = preset;
            ShipParameters resolved = parameters ?? ShipParameters.Defaults();
            Parameters = new ShipParameters(resolved.Values);
            PaletteId = paletteId ?? string.Empty;
            GrowthDepth = growthDepth;
            Root = root ?? throw new ArgumentNullException(nameof(root));
        }


    }

    /// <summary>One exact CAD catalogue node in a deterministic growth plan.</summary>
    public sealed class ShipNodeGrowthPlanNode
    {
        private readonly ReadOnlyCollection<ShipNodeGrowthPlanNode> children;
        public string NodeId { get; }
        public string ParentNodeId { get; }
        public string ModuleId { get; }
        public int SubSeed { get; }
        public ShipNodeKind Kind { get; }
        public NodePort Port { get; }
        private readonly PartTransformSpec partTransform;
        private readonly SurfaceAttachmentSpec surfaceAttachment;
        private readonly PartPaintSpec paintSpec;
        public PartTransformSpec PartTransform => partTransform == null ? null : partTransform.Clone();
        public SurfaceAttachmentSpec SurfaceAttachment => surfaceAttachment == null ? null : surfaceAttachment.Clone();
        public PartPaintSpec PaintSpec => paintSpec == null ? null : paintSpec.Clone();
        public bool Locked { get; }
        public IReadOnlyList<ShipNodeGrowthPlanNode> Children => children;

        internal ShipNodeGrowthPlanNode(string nodeId, string parentNodeId, string moduleId,
            int subSeed, ShipNodeKind kind, NodePort port, PartTransformSpec transform,
            SurfaceAttachmentSpec attachment, PartPaintSpec paint, bool locked,
            IList<ShipNodeGrowthPlanNode> children)
        {
            if (string.IsNullOrWhiteSpace(nodeId)) throw new ArgumentException("Growth node ID cannot be empty.", nameof(nodeId));
            NodeId = nodeId;
            ParentNodeId = parentNodeId ?? string.Empty;
            ModuleId = moduleId ?? string.Empty;
            SubSeed = subSeed;
            Kind = kind;
            Port = port;
            partTransform = transform == null ? null : transform.Clone();
            surfaceAttachment = attachment == null ? null : attachment.Clone();
            paintSpec = paint == null ? null : paint.Clone();
            Locked = locked;
            var copy = children == null ? new List<ShipNodeGrowthPlanNode>() : new List<ShipNodeGrowthPlanNode>(children);
            this.children = copy.AsReadOnly();
        }


    }
}
