using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Creates the stable structural skeleton before module grammar is resolved.</summary>
    public static class ShipBlueprintBuilder
    {
        public static ShipBlueprintV6 CreateSkeleton(ShipDNA dna)
        {
            if (dna == null) throw new System.ArgumentNullException(nameof(dna));
            SeedContext rootSeed = SeedContext.FromSeed(dna.Seed);
            List<ShipBlueprintNode> children = new List<ShipBlueprintNode>();

            Add(children, rootSeed, "core", ShipBlueprintNodeRole.CoreChassis);
            Add(children, rootSeed, "nose", ShipBlueprintNodeRole.Nose);
            Add(children, rootSeed, "cockpit", ShipBlueprintNodeRole.Cockpit);
            Add(children, rootSeed, "left-wing", ShipBlueprintNodeRole.LeftWing);
            Add(children, rootSeed, "right-wing", ShipBlueprintNodeRole.RightWing);
            Add(children, rootSeed, "engines", ShipBlueprintNodeRole.EngineBlock);
            Add(children, rootSeed, "tail", ShipBlueprintNodeRole.Tail);
            Add(children, rootSeed, "ordnance", ShipBlueprintNodeRole.Ordnance);
            Add(children, rootSeed, "details", ShipBlueprintNodeRole.Details);

            ShipBlueprintNode root = new ShipBlueprintNode(
                "ship", string.Empty, ShipBlueprintNodeRole.Root, "ship.root",
                rootSeed.CreateSubstream("ship", "node").SubSeed, false, children);

            return new ShipBlueprintV6(dna, root);
        }

        private static void Add(List<ShipBlueprintNode> target, SeedContext rootSeed,
            string nodeId, ShipBlueprintNodeRole role)
        {
            SeedContext moduleSeed = rootSeed.CreateSubstream(nodeId, "module");
            target.Add(new ShipBlueprintNode(nodeId, "ship", role, string.Empty,
                moduleSeed.SubSeed, false));
        }
    }
}
