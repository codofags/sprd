using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace SporeShipCreator
{
    /// <summary>
    /// Built-in construction grammar. Each family has four intentionally authored schemes;
    /// each scheme selects a compatible set of modules and an actual geometry parameter profile.
    /// </summary>
    public static class FamilyCatalog
    {
        private static readonly ReadOnlyDictionary<ShipFamily, FamilyDefinition> definitions;
        private static readonly ReadOnlyCollection<FamilyDefinition> allDefinitions;

        static FamilyCatalog()
        {
            Dictionary<ShipFamily, FamilyDefinition> map = new Dictionary<ShipFamily, FamilyDefinition>();
            Add(map, CreateKestrel());
            Add(map, CreateFighter());
            Add(map, CreateInterceptor());
            Add(map, CreateExplorer());
            Add(map, CreateHauler());
            Add(map, CreateCorvette());
            Add(map, CreateFrigate());
            Add(map, CreateOrbital());
            definitions = new ReadOnlyDictionary<ShipFamily, FamilyDefinition>(map);
            List<FamilyDefinition> ordered = new List<FamilyDefinition>();
            for (int i = 0; i < (int)ShipFamily.Orbital + 1; i++)
                ordered.Add(map[(ShipFamily)i]);
            allDefinitions = ordered.AsReadOnly();
        }

        public static IReadOnlyList<FamilyDefinition> All { get { return allDefinitions; } }

        public static FamilyDefinition GetDefinition(ShipFamily family)
        {
            FamilyDefinition definition;
            if (!definitions.TryGetValue(family, out definition))
                throw new ArgumentOutOfRangeException(nameof(family), "Unknown ship family.");
            return definition;
        }

        public static ShipFamilyScheme FindScheme(ShipFamily family, string schemeId)
        {
            return GetDefinition(family).FindScheme(schemeId);
        }

        public static IReadOnlyList<string> GetCompatibleModuleIds(ShipFamily family,
            ShipBlueprintNodeRole role, string nodeId)
        {
            FamilyDefinition definition = GetDefinition(family);
            bool isRight = nodeId != null && nodeId.IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0;
            WingSide wingSide = isRight ? WingSide.Right : WingSide.Left;
            SidePodSide podSide = isRight ? SidePodSide.Right : SidePodSide.Left;
            bool outer = nodeId != null && nodeId.IndexOf("outer", StringComparison.OrdinalIgnoreCase) >= 0;
            List<string> ids = new List<string>();

            for (int i = 0; i < definition.Schemes.Count; i++)
            {
                ShipFamilyScheme scheme = definition.Schemes[i];
                string id = scheme.GetModuleId(role, wingSide, podSide, outer);
                AddUnique(ids, id);
            }

            if (role == ShipBlueprintNodeRole.Details && family != ShipFamily.Orbital)
                AddUnique(ids, HullDetailsModule.DetailsModuleId);
            if (role == ShipBlueprintNodeRole.SidePod || role == ShipBlueprintNodeRole.Ordnance)
                AddUnique(ids, ShipGrammarResolver.NoneModuleId);

            return ids.AsReadOnly();
        }

        public static bool IsCompatibleModule(ShipFamily family, ShipBlueprintNodeRole role,
            string nodeId, string moduleId)
        {
            IReadOnlyList<string> allowed = GetCompatibleModuleIds(family, role, nodeId);
            for (int i = 0; i < allowed.Count; i++)
                if (string.Equals(allowed[i], moduleId, StringComparison.Ordinal)) return true;
            return false;
        }

        private static void Add(Dictionary<ShipFamily, FamilyDefinition> map, FamilyDefinition definition)
        {
            if (map.ContainsKey(definition.Family))
                throw new InvalidOperationException("Duplicate family definition: " + definition.Family);
            map.Add(definition.Family, definition);
        }

        private static ShipFamilyGeometryProfile G(float length, float width, float height, float armor,
            float span, float rootChord, float tipChord, float sweep, float dihedral,
            float cockpit, float engine)
        {
            return new ShipFamilyGeometryProfile(length, width, height, armor, span,
                rootChord, tipChord, sweep, dihedral, cockpit, engine);
        }

        private static ShipFamilyScheme S(string id, string name, ShipFamily family, string palette,
            ShipFamilyGeometryProfile geometry, NoseVariant nose, CockpitVariant cockpit,
            WingVariant wing, EngineVariant engine, bool sidePods, SidePodVariant pod,
            TailVariant tail, OrdnanceVariant? inner, OrdnanceVariant? outer)
        {
            return new ShipFamilyScheme(id, name, family, palette, geometry, nose, cockpit,
                wing, engine, sidePods, pod, tail, inner, outer,
                GetCoreArchitecture(id), IncludesWings(id));
        }

        private static FamilyDefinition CreateKestrel()
        {
            const ShipFamily f = ShipFamily.Kestrel;
            return new FamilyDefinition(f, "Kestrel",
                "Gold/red interceptor with a dark dorsal spine, swept wings and an integrated energy canopy.",
                new[]
                {
                    S("kestrel-goldguard", "Goldguard", f, "kestrel-gold-red-graphite",
                        G(1.00f, 1.04f, 0.98f, 1.00f, 1.12f, 1.08f, 0.92f, 1.00f, 0.92f, 1.00f, 1.08f),
                        NoseVariant.ViperStealth, CockpitVariant.IntegratedKestrelDome,
                        WingVariant.ForwardSweptKestrel, EngineVariant.TwinBoxVector, true,
                        SidePodVariant.RamAirIntake, TailVariant.DualStabilizer,
                        OrdnanceVariant.TwinCannonPod, OrdnanceVariant.MissileRack),
                    S("kestrel-needle-spear", "Needle Spear", f, "kestrel-gold-graphite",
                        G(1.12f, 0.90f, 0.88f, 0.92f, 1.22f, 0.92f, 0.78f, 1.08f, 0.72f, 0.90f, 0.94f),
                        NoseVariant.Needle, CockpitVariant.IntegratedKestrelDome,
                        WingVariant.ForwardSweptKestrel, EngineVariant.SingleHeavyTurbine, true,
                        SidePodVariant.RamAirIntake, TailVariant.SingleFin,
                        OrdnanceVariant.TwinCannonPod, null),
                    S("kestrel-crimson-x", "Crimson X", f, "kestrel-red-gold-graphite",
                        G(0.98f, 1.12f, 1.00f, 1.06f, 1.20f, 1.04f, 0.84f, 1.12f, 1.05f, 1.08f, 1.10f),
                        NoseVariant.ViperStealth, CockpitVariant.FighterBubbleCanopy,
                        WingVariant.TwinXWing, EngineVariant.TripleClusterNozzle, true,
                        SidePodVariant.TurbineNacelle, TailVariant.VTail,
                        OrdnanceVariant.MissileRack, OrdnanceVariant.HeavyBomb),
                    S("kestrel-vector-warden", "Vector Warden", f, "kestrel-gold-red-graphite",
                        G(1.05f, 1.18f, 1.04f, 1.10f, 1.04f, 1.18f, 1.10f, 0.82f, 0.58f, 1.06f, 1.28f),
                        NoseVariant.BluntHammer, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.HeavyBoxThrusterWing, EngineVariant.QuadJetPack, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.Winglets,
                        OrdnanceVariant.TwinCannonPod, OrdnanceVariant.SensorPod)
                });
        }

        private static FamilyDefinition CreateFighter()
        {
            const ShipFamily f = ShipFamily.Fighter;
            return new FamilyDefinition(f, "Fighter",
                "Fast, narrow aerospace fighter with a needle or stealth nose, swept wings and compact engines.",
                new[]
                {
                    S("fighter-viper-spear", "Viper Spear", f, "fighter-scarlet-titanium",
                        G(1.10f, 0.86f, 0.84f, 0.88f, 1.26f, 0.90f, 0.76f, 1.18f, 0.62f, 0.88f, 0.92f),
                        NoseVariant.Needle, CockpitVariant.FighterBubbleCanopy,
                        WingVariant.SweptDeltaFighter, EngineVariant.SingleHeavyTurbine, false,
                        SidePodVariant.RamAirIntake, TailVariant.SingleFin,
                        OrdnanceVariant.TwinCannonPod, OrdnanceVariant.MissileRack),
                    S("fighter-heavy-viper", "Heavy Viper", f, "fighter-white-red-graphite",
                        G(1.02f, 0.94f, 0.92f, 0.98f, 1.18f, 1.00f, 0.88f, 1.04f, 0.78f, 1.00f, 1.06f),
                        NoseVariant.ViperStealth, CockpitVariant.FighterBubbleCanopy,
                        WingVariant.ForwardSweptKestrel, EngineVariant.TwinBoxVector, false,
                        SidePodVariant.RamAirIntake, TailVariant.DualStabilizer,
                        OrdnanceVariant.TwinCannonPod, OrdnanceVariant.SensorPod),
                    S("fighter-interceptor-x", "Interceptor X", f, "fighter-navy-silver",
                        G(0.98f, 1.02f, 0.96f, 1.02f, 1.12f, 1.08f, 0.80f, 1.22f, 1.10f, 0.90f, 1.18f),
                        NoseVariant.ForkedInterceptor, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.TwinXWing, EngineVariant.TripleClusterNozzle, false,
                        SidePodVariant.RamAirIntake, TailVariant.VTail,
                        OrdnanceVariant.MissileRack, OrdnanceVariant.HeavyBomb),
                    S("fighter-starfalcon", "Star Falcon", f, "fighter-orange-graphite",
                        G(1.04f, 0.92f, 0.90f, 0.92f, 1.08f, 0.96f, 0.98f, 0.88f, 0.52f, 0.94f, 1.12f),
                        NoseVariant.BluntHammer, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.TiePanelWing, EngineVariant.QuadJetPack, true,
                        SidePodVariant.RamAirIntake, TailVariant.Winglets,
                        OrdnanceVariant.TwinCannonPod, null)
                });
        }

        private static FamilyDefinition CreateInterceptor()
        {
            const ShipFamily f = ShipFamily.Interceptor;
            return new FamilyDefinition(f, "Interceptor / Sentinel",
                "Wide armored interceptor with a forked or wedge nose, heavy panels, visor and powerful nozzle clusters.",
                new[]
                {
                    S("sentinel-fork", "Sentinel Fork", f, "interceptor-navy-silver",
                        G(0.98f, 1.16f, 1.04f, 1.16f, 1.20f, 1.12f, 0.78f, 1.28f, 0.92f, 0.78f, 1.35f),
                        NoseVariant.ForkedInterceptor, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.TiePanelWing, EngineVariant.QuadJetPack, true,
                        SidePodVariant.TurbineNacelle, TailVariant.DualStabilizer,
                        OrdnanceVariant.MissileRack, OrdnanceVariant.HeavyBomb),
                    S("sentinel-heavy", "Sentinel Heavy", f, "interceptor-olive-steel",
                        G(1.12f, 1.25f, 1.18f, 1.30f, 1.10f, 1.34f, 1.10f, 0.92f, 0.58f, 0.82f, 1.50f),
                        NoseVariant.BluntHammer, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.HeavyBoxThrusterWing, EngineVariant.TripleClusterNozzle, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.VTail,
                        OrdnanceVariant.HeavyBomb, OrdnanceVariant.MissileRack),
                    S("sentinel-x", "Sentinel X", f, "interceptor-blue-silver",
                        G(0.94f, 1.08f, 0.98f, 1.08f, 1.26f, 1.02f, 0.82f, 1.16f, 1.18f, 0.88f, 1.18f),
                        NoseVariant.ViperStealth, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.TwinXWing, EngineVariant.TwinBoxVector, true,
                        SidePodVariant.TurbineNacelle, TailVariant.Winglets,
                        OrdnanceVariant.TwinCannonPod, OrdnanceVariant.SensorPod),
                    S("sentinel-lance", "Sentinel Lance", f, "interceptor-graphite-crimson",
                        G(1.08f, 1.06f, 1.00f, 1.12f, 1.18f, 1.10f, 0.72f, 1.32f, 0.84f, 0.76f, 1.26f),
                        NoseVariant.Needle, CockpitVariant.IntegratedKestrelDome,
                        WingVariant.SweptDeltaFighter, EngineVariant.SingleHeavyTurbine, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.SingleFin,
                        OrdnanceVariant.MissileRack, OrdnanceVariant.MissileRack)
                });
        }

        private static FamilyDefinition CreateExplorer()
        {
            const ShipFamily f = ShipFamily.Explorer;
            return new FamilyDefinition(f, "Explorer / Science",
                "Long-range survey ship with wide sensor wings, external utility pods and restrained armament.",
                new[]
                {
                    S("explorer-surveyor", "Surveyor", f, "explorer-white-orange",
                        G(1.20f, 0.92f, 0.88f, 0.86f, 1.42f, 0.86f, 0.70f, 0.76f, 1.22f, 1.12f, 0.88f),
                        NoseVariant.Needle, CockpitVariant.FighterBubbleCanopy,
                        WingVariant.TiePanelWing, EngineVariant.TripleClusterNozzle, true,
                        SidePodVariant.RamAirIntake, TailVariant.Winglets,
                        OrdnanceVariant.SensorPod, OrdnanceVariant.SensorPod),
                    S("explorer-dragonfly", "Dragonfly", f, "explorer-white-teal",
                        G(1.10f, 0.84f, 0.82f, 0.80f, 1.50f, 0.78f, 0.64f, 0.68f, 1.38f, 1.16f, 0.82f),
                        NoseVariant.ViperStealth, CockpitVariant.FighterBubbleCanopy,
                        WingVariant.TwinXWing, EngineVariant.TwinBoxVector, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.SingleFin,
                        OrdnanceVariant.SensorPod, null),
                    S("explorer-orbital", "Orbital Survey", f, "explorer-white-blue",
                        G(1.26f, 0.98f, 0.92f, 0.90f, 1.34f, 0.92f, 0.72f, 0.80f, 1.12f, 1.25f, 0.92f),
                        NoseVariant.BluntHammer, CockpitVariant.IntegratedKestrelDome,
                        WingVariant.ForwardSweptKestrel, EngineVariant.SingleHeavyTurbine, true,
                        SidePodVariant.TurbineNacelle, TailVariant.VTail,
                        OrdnanceVariant.SensorPod, OrdnanceVariant.SensorPod),
                    S("explorer-deepfield", "Deepfield", f, "explorer-white-amber",
                        G(1.32f, 0.96f, 0.92f, 0.88f, 1.38f, 0.90f, 0.76f, 0.84f, 0.98f, 1.08f, 1.04f),
                        NoseVariant.ForkedInterceptor, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.SweptDeltaFighter, EngineVariant.QuadJetPack, true,
                        SidePodVariant.RamAirIntake, TailVariant.DualStabilizer,
                        OrdnanceVariant.SensorPod, OrdnanceVariant.MissileRack)
                });
        }

        private static FamilyDefinition CreateHauler()
        {
            const ShipFamily f = ShipFamily.Hauler;
            return new FamilyDefinition(f, "Hauler / Gunship",
                "Heavy armored carrier with broad central chassis, thick wing roots, side pods and large engine clusters.",
                new[]
                {
                    S("hauler-heavy-lifter", "Heavy Lifter", f, "industrial-yellow-dark-steel",
                        G(1.38f, 1.52f, 1.28f, 1.25f, 1.10f, 1.48f, 1.20f, 0.64f, 0.34f, 1.18f, 1.62f),
                        NoseVariant.BluntHammer, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.HeavyBoxThrusterWing, EngineVariant.QuadJetPack, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.DualStabilizer,
                        OrdnanceVariant.HeavyBomb, OrdnanceVariant.HeavyBomb),
                    S("hauler-gunship", "Armored Gunship", f, "industrial-yellow-graphite",
                        G(1.28f, 1.42f, 1.22f, 1.32f, 1.16f, 1.38f, 1.06f, 0.78f, 0.42f, 1.08f, 1.48f),
                        NoseVariant.ViperStealth, CockpitVariant.FighterBubbleCanopy,
                        WingVariant.HeavyBoxThrusterWing, EngineVariant.TripleClusterNozzle, true,
                        SidePodVariant.TurbineNacelle, TailVariant.VTail,
                        OrdnanceVariant.TwinCannonPod, OrdnanceVariant.MissileRack),
                    S("hauler-box-wing", "Box Wing Transport", f, "industrial-yellow-dark-steel",
                        G(1.44f, 1.58f, 1.32f, 1.22f, 1.04f, 1.52f, 1.28f, 0.58f, 0.28f, 1.22f, 1.58f),
                        NoseVariant.Needle, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.TiePanelWing, EngineVariant.QuadJetPack, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.Winglets,
                        OrdnanceVariant.HeavyBomb, OrdnanceVariant.SensorPod),
                    S("hauler-twin-engine", "Twin Engine Hauler", f, "industrial-olive-steel",
                        G(1.34f, 1.46f, 1.26f, 1.30f, 1.08f, 1.42f, 1.14f, 0.70f, 0.50f, 1.12f, 1.42f),
                        NoseVariant.ForkedInterceptor, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.TwinXWing, EngineVariant.TwinBoxVector, true,
                        SidePodVariant.TurbineNacelle, TailVariant.DualStabilizer,
                        OrdnanceVariant.TwinCannonPod, OrdnanceVariant.HeavyBomb)
                });
        }

        private static FamilyDefinition CreateCorvette()
        {
            const ShipFamily f = ShipFamily.Corvette;
            return new FamilyDefinition(f, "Corvette / Escort",
                "Compact fast escort with a faceted stepped hull, tucked service systems and a high-output engine cluster.",
                new[]
                {
                    S("corvette-rapier", "Rapier", f, "explorer-white-blue",
                        G(1.24f, 0.94f, 0.92f, 0.96f, 1.10f, 1.02f, 0.72f, 0.82f, 0.62f, 0.92f, 1.18f),
                        NoseVariant.Needle, CockpitVariant.IntegratedKestrelDome,
                        WingVariant.SweptDeltaFighter, EngineVariant.TripleClusterNozzle, true,
                        SidePodVariant.RamAirIntake, TailVariant.VTail,
                        OrdnanceVariant.TwinCannonPod, OrdnanceVariant.MissileRack),
                    S("corvette-lancer", "Lancer", f, "interceptor-blue-silver",
                        G(1.32f, 1.02f, 0.98f, 1.06f, 1.18f, 1.10f, 0.68f, 0.94f, 0.70f, 0.88f, 1.28f),
                        NoseVariant.ViperStealth, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.ForwardSweptKestrel, EngineVariant.TwinBoxVector, true,
                        SidePodVariant.TurbineNacelle, TailVariant.DualStabilizer,
                        OrdnanceVariant.MissileRack, OrdnanceVariant.MissileRack),
                    S("corvette-guardian", "Guardian", f, "industrial-olive-steel",
                        G(1.18f, 1.12f, 1.14f, 1.22f, 1.00f, 1.16f, 0.88f, 0.62f, 0.38f, 1.02f, 1.24f),
                        NoseVariant.BluntHammer, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.HeavyBoxThrusterWing, EngineVariant.QuadJetPack, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.DualStabilizer,
                        OrdnanceVariant.HeavyBomb, OrdnanceVariant.TwinCannonPod),
                    S("corvette-spectre", "Spectre", f, "fighter-navy-silver",
                        G(1.30f, 0.90f, 0.88f, 0.90f, 1.22f, 0.94f, 0.62f, 1.10f, 0.86f, 0.82f, 1.12f),
                        NoseVariant.ForkedInterceptor, CockpitVariant.FighterBubbleCanopy,
                        WingVariant.TwinXWing, EngineVariant.TripleClusterNozzle, false,
                        SidePodVariant.RamAirIntake, TailVariant.Winglets,
                        OrdnanceVariant.SensorPod, OrdnanceVariant.MissileRack)
                });
        }

        private static FamilyDefinition CreateFrigate()
        {
            const ShipFamily f = ShipFamily.Frigate;
            return new FamilyDefinition(f, "Frigate / Line Ship",
                "Long multi-role line ship with a stepped armored hull, dorsal machinery, external coolant runs and heavy rear rings.",
                new[]
                {
                    S("frigate-archon", "Archon", f, "interceptor-navy-silver",
                        G(1.72f, 1.46f, 1.30f, 1.42f, 1.30f, 1.34f, 0.90f, 0.72f, 0.42f, 1.08f, 1.52f),
                        NoseVariant.BluntHammer, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.HeavyBoxThrusterWing, EngineVariant.QuadJetPack, true,
                        SidePodVariant.TurbineNacelle, TailVariant.DualStabilizer,
                        OrdnanceVariant.HeavyBomb, OrdnanceVariant.MissileRack),
                    S("frigate-longbow", "Longbow", f, "explorer-white-blue",
                        G(1.86f, 1.22f, 1.18f, 1.24f, 1.42f, 1.28f, 0.76f, 0.86f, 0.58f, 0.96f, 1.36f),
                        NoseVariant.Needle, CockpitVariant.IntegratedKestrelDome,
                        WingVariant.ForwardSweptKestrel, EngineVariant.TripleClusterNozzle, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.VTail,
                        OrdnanceVariant.MissileRack, OrdnanceVariant.MissileRack),
                    S("frigate-arsenal", "Arsenal", f, "industrial-yellow-dark-steel",
                        G(1.58f, 1.60f, 1.42f, 1.52f, 1.18f, 1.52f, 1.12f, 0.54f, 0.30f, 1.12f, 1.66f),
                        NoseVariant.BluntHammer, CockpitVariant.ArmoredSlitVisor,
                        WingVariant.TiePanelWing, EngineVariant.QuadJetPack, true,
                        SidePodVariant.ArmoredFuelPod, TailVariant.DualStabilizer,
                        OrdnanceVariant.HeavyBomb, OrdnanceVariant.HeavyBomb),
                    S("frigate-pathfinder", "Pathfinder", f, "explorer-white-teal",
                        G(1.78f, 1.28f, 1.24f, 1.18f, 1.48f, 1.24f, 0.82f, 0.68f, 0.74f, 1.18f, 1.30f),
                        NoseVariant.ViperStealth, CockpitVariant.FighterBubbleCanopy,
                        WingVariant.TwinXWing, EngineVariant.TwinBoxVector, true,
                        SidePodVariant.TurbineNacelle, TailVariant.Winglets,
                        OrdnanceVariant.SensorPod, OrdnanceVariant.SensorPod)
                });
        }


        private static FamilyDefinition CreateOrbital()
        {
            const ShipFamily f = ShipFamily.Orbital;
            return new FamilyDefinition(f, "Orbital / Ringships",
                "Non-aerodynamic Spore-style saucer craft, halo cruisers, mandible interceptors and scientific orbital vessels assembled from freeform surface parts.",
                new[]
                {
                    S("orbital-saucer-guardian", "Saucer Guardian", f, "explorer-white-teal",
                        G(1.12f, 1.42f, 0.86f, 1.02f, 0.76f, 0.94f, 0.66f, 0.48f, 0.32f, 1.12f, 1.24f),
                        NoseVariant.BluntHammer, CockpitVariant.ArmoredSlitVisor, WingVariant.TiePanelWing,
                        EngineVariant.TripleClusterNozzle, false, SidePodVariant.TurbineNacelle, TailVariant.Winglets,
                        null, null),
                    S("orbital-ring-cruiser", "Warp Halo Cruiser", f, "explorer-white-blue",
                        G(1.34f, 1.58f, 0.92f, 1.10f, 0.82f, 1.02f, 0.72f, 0.42f, 0.28f, 1.04f, 1.48f),
                        NoseVariant.Needle, CockpitVariant.IntegratedKestrelDome, WingVariant.TiePanelWing,
                        EngineVariant.QuadJetPack, false, SidePodVariant.ArmoredFuelPod, TailVariant.DualStabilizer,
                        null, null),
                    S("orbital-mandible-interceptor", "Mandible Interceptor", f, "fighter-navy-silver",
                        G(1.02f, 1.20f, 0.90f, 0.96f, 0.88f, 0.92f, 0.70f, 0.72f, 0.46f, 0.94f, 1.12f),
                        NoseVariant.ForkedInterceptor, CockpitVariant.FighterBubbleCanopy, WingVariant.SweptDeltaFighter,
                        EngineVariant.TripleClusterNozzle, false, SidePodVariant.RamAirIntake, TailVariant.VTail,
                        OrdnanceVariant.TwinCannonPod, null),
                    S("orbital-surveyor", "Orbital Surveyor", f, "explorer-white-amber",
                        G(1.18f, 1.36f, 1.10f, 0.92f, 0.72f, 0.86f, 0.58f, 0.36f, 0.24f, 1.18f, 0.92f),
                        NoseVariant.BluntHammer, CockpitVariant.IntegratedKestrelDome, WingVariant.TiePanelWing,
                        EngineVariant.SingleHeavyTurbine, false, SidePodVariant.RamAirIntake, TailVariant.SingleFin,
                        null, null)
                });
        }

        private static CoreArchitecture GetCoreArchitecture(string schemeId)
        {
            switch (schemeId)
            {
                case "kestrel-goldguard": return CoreArchitecture.LegacyKestrel;
                case "kestrel-needle-spear": return CoreArchitecture.StealthWedge;
                case "kestrel-crimson-x": return CoreArchitecture.VerticalBWing;
                case "kestrel-vector-warden": return CoreArchitecture.TwinBoomHauler;
                case "fighter-viper-spear": return CoreArchitecture.StealthWedge;
                case "fighter-heavy-viper": return CoreArchitecture.LegacyKestrel;
                case "fighter-interceptor-x": return CoreArchitecture.VerticalBWing;
                case "fighter-starfalcon": return CoreArchitecture.StealthWedge;
                case "sentinel-fork": return CoreArchitecture.StealthWedge;
                case "sentinel-heavy": return CoreArchitecture.VerticalBWing;
                case "sentinel-x": return CoreArchitecture.TwinBoomHauler;
                case "sentinel-lance": return CoreArchitecture.CylindricalCorvette;
                case "explorer-surveyor": return CoreArchitecture.CylindricalCorvette;
                case "explorer-dragonfly": return CoreArchitecture.VerticalBWing;
                case "explorer-orbital": return CoreArchitecture.CylindricalCorvette;
                case "explorer-deepfield": return CoreArchitecture.StealthWedge;
                case "hauler-heavy-lifter": return CoreArchitecture.TwinBoomHauler;
                case "hauler-gunship": return CoreArchitecture.TwinBoomHauler;
                case "hauler-box-wing": return CoreArchitecture.TwinBoomHauler;
                case "hauler-twin-engine": return CoreArchitecture.LegacyKestrel;
                case "corvette-rapier": return CoreArchitecture.CylindricalCorvette;
                case "corvette-lancer": return CoreArchitecture.StealthWedge;
                case "corvette-guardian": return CoreArchitecture.VerticalBWing;
                case "corvette-spectre": return CoreArchitecture.CylindricalCorvette;
                case "frigate-archon": return CoreArchitecture.CylindricalCorvette;
                case "frigate-longbow": return CoreArchitecture.TwinBoomHauler;
                case "frigate-arsenal": return CoreArchitecture.StealthWedge;
                case "frigate-pathfinder": return CoreArchitecture.VerticalBWing;
                case "orbital-saucer-guardian": return CoreArchitecture.OrbitalSaucer;
                case "orbital-ring-cruiser": return CoreArchitecture.TwinBoomHauler;
                case "orbital-mandible-interceptor": return CoreArchitecture.StealthWedge;
                case "orbital-surveyor": return CoreArchitecture.LegacyKestrel;
                default: return CoreArchitecture.LegacyKestrel;
            }
        }

        private static bool IncludesWings(string schemeId)
        {
            // A few escort / line-ship variants rely on nacelles and tailplanes rather than full wings.
            return schemeId != "corvette-rapier" && schemeId != "corvette-guardian" &&
                   schemeId != "frigate-archon" && schemeId != "hauler-heavy-lifter" &&
                   !schemeId.StartsWith("orbital-", StringComparison.Ordinal);
        }

        private static void AddUnique(List<string> values, string value)
        {
            if (string.IsNullOrEmpty(value)) return;
            for (int i = 0; i < values.Count; i++)
                if (string.Equals(values[i], value, StringComparison.Ordinal)) return;
            values.Add(value);
        }
    }
}
