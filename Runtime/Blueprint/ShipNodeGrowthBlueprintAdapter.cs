using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// Optional compatibility projection from the shared growth-plan model to the historical Blueprint
    /// DTO. Native ShipDocument creation does not reference or invoke this adapter.
    /// </summary>
    public static class ShipNodeGrowthBlueprintAdapter
    {
        public static ShipBlueprintV6 ToBlueprint(ShipNodeGrowthPlan plan)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            ShipBlueprintNode body = ToBlueprintNode(plan.Root);
            var root = new ShipBlueprintNode("ship", string.Empty,
                ShipBlueprintNodeRole.Root, "ship.architecture.graph.v2", plan.NameSeed, false,
                new[] { body });
            var dna = new ShipDNA(plan.Seed, ShipFamily.Kestrel, plan.Parameters,
                string.IsNullOrEmpty(plan.PaletteId) ? "explorer-white-blue" : plan.PaletteId,
                plan.ShipName, ShipAssemblyMode.SporeFreeform);
            return new ShipBlueprintV6(dna, root);
        }

        private static ShipBlueprintNode ToBlueprintNode(ShipNodeGrowthPlanNode node)
        {
            var children = new List<ShipBlueprintNode>(node.Children.Count);
            for (int i = 0; i < node.Children.Count; i++)
                children.Add(ToBlueprintNode(node.Children[i]));
            return new ShipBlueprintNode(node.NodeId, node.ParentNodeId, ShipBlueprintNodeRole.Part,
                node.ModuleId, node.SubSeed, node.Locked, children, node.PartTransform,
                node.SurfaceAttachment, node.Kind, node.PaintSpec, node.Port);
        }
    }
}
