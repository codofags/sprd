using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Semantic role of a large structural hull mass. These are not equipment parts.</summary>
    public enum ShipHullStructureRole
    {
        PortHull = 0,
        StarboardHull = 1,
        Forebody = 2,
        Aftbody = 3,
        DorsalHull = 4,
        VentralHull = 5,
        AuxiliaryHull = 6,
        TailBoom = 7
    }

    /// <summary>
    /// One hull-mass placement in the architecture graph. The planner only describes topology,
    /// hull forms and mount intent; surface frames are resolved later against the actual parent CAD mesh.
    /// </summary>
    public sealed class ShipHullStructurePlacement
    {
        public string Stem { get; private set; }
        public string ParentNodeId { get; private set; }
        public string ModuleId { get; private set; }
        public ShipHullStructureRole Role { get; private set; }
        public NodePort ParentPort { get; private set; }
        public bool MirroredPair { get; private set; }
        public float Scale { get; private set; }
        public Vector3 ParentLocalOffset { get; private set; }
        public Vector3 LocalRotationEuler { get; private set; }

        public ShipHullStructurePlacement(string stem, string parentNodeId, string moduleId,
            ShipHullStructureRole role, NodePort parentPort, bool mirroredPair, float scale,
            Vector3 parentLocalOffset, Vector3 localRotationEuler)
        {
            if (string.IsNullOrEmpty(stem)) throw new ArgumentException("Hull placement stem is required.", nameof(stem));
            if (string.IsNullOrEmpty(parentNodeId)) throw new ArgumentException("Hull parent ID is required.", nameof(parentNodeId));
            if (string.IsNullOrEmpty(moduleId) || !moduleId.StartsWith("body.", StringComparison.Ordinal))
                throw new ArgumentException("Structural hull placements must use a body.* CAD form.", nameof(moduleId));
            Stem = stem;
            ParentNodeId = parentNodeId;
            ModuleId = moduleId;
            Role = role;
            ParentPort = parentPort;
            MirroredPair = mirroredPair;
            Scale = Mathf.Clamp(scale, .12f, 1.25f);
            ParentLocalOffset = parentLocalOffset;
            LocalRotationEuler = localRotationEuler;
        }
    }

    /// <summary>Immutable structural-only graph, produced before any cockpit, engine, wing or weapon is selected.</summary>
    public sealed class ShipHullArchitecturePlan
    {
        private readonly ReadOnlyCollection<ShipHullStructurePlacement> placements;
        public string RootNodeId { get; private set; }
        public string RootModuleId { get; private set; }
        public ShipNodeGrowthPreset Preset { get; private set; }
        public int GrowthDepth { get; private set; }
        public IReadOnlyList<ShipHullStructurePlacement> Placements { get { return placements; } }
        public int HullNodeCount
        {
            get
            {
                int count = 1;
                for (int i = 0; i < placements.Count; i++) count += placements[i].MirroredPair ? 2 : 1;
                return count;
            }
        }

        internal ShipHullArchitecturePlan(string rootNodeId, string rootModuleId,
            ShipNodeGrowthPreset preset, int growthDepth, IList<ShipHullStructurePlacement> source)
        {
            RootNodeId = rootNodeId;
            RootModuleId = rootModuleId;
            Preset = preset;
            GrowthDepth = growthDepth;
            placements = new List<ShipHullStructurePlacement>(source).AsReadOnly();
        }

        public string GetPortHullId() { return FindPairNodeId("side-hull", false); }
        public string GetStarboardHullId() { return FindPairNodeId("side-hull", true); }
        public bool HasAftbody { get { return HasStem("aft-hull"); } }
        public bool HasDorsalHull { get { return HasStem("dorsal-hull"); } }
        public bool HasForebody { get { return HasStem("forebody"); } }
        public string GetAftbodyId() { return HasAftbody ? RootNodeId + ".aft-hull" : RootNodeId; }
        public string GetDorsalHullId() { return HasDorsalHull ? RootNodeId + ".dorsal-hull" : RootNodeId; }
        public string GetForebodyId() { return HasForebody ? RootNodeId + ".forebody" : RootNodeId; }

        private bool HasStem(string stem)
        {
            for (int i = 0; i < placements.Count; i++)
                if (string.Equals(placements[i].Stem, stem, StringComparison.Ordinal)) return true;
            return false;
        }

        private string FindPairNodeId(string stem, bool starboard)
        {
            for (int i = 0; i < placements.Count; i++)
            {
                if (!placements[i].MirroredPair || !string.Equals(placements[i].Stem, stem, StringComparison.Ordinal)) continue;
                return RootNodeId + "." + stem + (starboard ? ".right" : ".left");
            }
            string singleStem = starboard ? "starboard-hull" : "port-hull";
            return HasStem(singleStem) ? RootNodeId + "." + singleStem : string.Empty;
        }
    }

    /// <summary>
    /// Stage A: creates only the macro structural masses. It never queries the module registry,
    /// chooses functional equipment or creates decorative geometry.
    /// </summary>
    public static class ShipHullArchitecturePlanner
    {
        public static ShipHullArchitecturePlan Build(string rootModuleId, ShipNodeGrowthPreset preset,
            int seed, int growthDepth, string rootNodeId = "body.root")
        {
            if (string.IsNullOrEmpty(rootModuleId)) throw new ArgumentException("Root hull form is required.", nameof(rootModuleId));
            if (!Enum.IsDefined(typeof(ShipNodeGrowthPreset), preset) || preset == ShipNodeGrowthPreset.Auto)
                throw new ArgumentException("Hull architecture requires a resolved preset.", nameof(preset));
            int depth = Mathf.Clamp(growthDepth, 1, 8);
            SeedContext random = SeedContext.FromSeed(seed).CreateSubstream("hull-architecture", preset.ToString());
            List<ShipHullStructurePlacement> placements = new List<ShipHullStructurePlacement>();

            // The first growth step is already a multi-mass ship: a central keel and two attached hulls.
            if (preset == ShipNodeGrowthPreset.AsymmetricScout)
            {
                placements.Add(new ShipHullStructurePlacement("port-hull", rootNodeId,
                    "body.nacelle-streamlined.v1", ShipHullStructureRole.PortHull, NodePort.Left, false,
                    random.Range(.58f, .70f), new Vector3(0f, .02f, .12f), new Vector3(0f, 0f, -4f)));
                placements.Add(new ShipHullStructurePlacement("starboard-hull", rootNodeId,
                    "body.forebody-knife.v1", ShipHullStructureRole.StarboardHull, NodePort.Right, false,
                    random.Range(.55f, .66f), new Vector3(0f, -.02f, -.16f), new Vector3(0f, 0f, 3f)));
            }
            else
            {
                string sideForm = SelectSideHullForm(preset, random);
                float sideScale = preset == ShipNodeGrowthPreset.Catamaran ? .76f :
                    (preset == ShipNodeGrowthPreset.Cruiser ? .68f :
                    (preset == ShipNodeGrowthPreset.Interceptor ? .54f : .64f));

                // A saucer is a horizontal XZ disk with a thin radial edge. Mounting a large
                // structural nacelle by shooting a +X ray at the thin edge is not a stable CAD
                // contact: after taper/bulge morphs the requested tangent line can pass between
                // the narrow rim triangles. These pods are designed to sit on the deck near the
                // outer radius, so query the real +Y deck surface at a mirrored lateral station.
                // This remains a strict triangle-surface query; no bounds/free-air fallback exists.
                bool deckMountedDisc = string.Equals(rootModuleId, "body.saucer.v1", StringComparison.Ordinal);
                NodePort sidePort = deckMountedDisc ? NodePort.Top : NodePort.Right;
                Vector3 sideOffset = deckMountedDisc
                    ? new Vector3(1.02f, 0f, .04f)
                    : new Vector3(0f, .02f, .04f);
                placements.Add(new ShipHullStructurePlacement("side-hull", rootNodeId,
                    sideForm, ShipHullStructureRole.StarboardHull, sidePort, true,
                    sideScale * random.Range(.92f, 1.08f), sideOffset, Vector3.zero));
            }

            // Depth 2 grows the ship's longitudinal structure, not arbitrary surface greebles.
            if (depth >= 2)
            {
                string foreForm = "body.forebody-knife.v1";
                placements.Add(new ShipHullStructurePlacement("forebody", rootNodeId,
                    foreForm, ShipHullStructureRole.Forebody, NodePort.Front, false,
                    preset == ShipNodeGrowthPreset.Interceptor ? .44f : .48f,
                    Vector3.zero, Vector3.zero));
                placements.Add(new ShipHullStructurePlacement("aft-hull", rootNodeId,
                    "body.aft-engine-block.v1",
                    ShipHullStructureRole.Aftbody, NodePort.Rear, false, .88f,
                    Vector3.zero, Vector3.zero));
            }

            // Depth 3 introduces a separate raised dorsal mass. The bridge will mount to this hull,
            // not sit as a box directly on the original root primitive.
            if (depth >= 3)
            {
                string dorsalForm = "body.dorsal-command.v1";
                placements.Add(new ShipHullStructurePlacement("dorsal-hull", rootNodeId,
                    dorsalForm, ShipHullStructureRole.DorsalHull, NodePort.Top, false, .44f,
                    new Vector3(0f, 0f, .10f), Vector3.zero));
            }

            if (depth >= 4)
            {
                placements.Add(new ShipHullStructurePlacement("ventral-hull", rootNodeId,
                    "body.ventral-keel.v1", ShipHullStructureRole.VentralHull, NodePort.Bottom, false,
                    .36f, new Vector3(0f, 0f, -.12f), Vector3.zero));
            }

            // Later stages grow additional structural volumes before micro-detailing.
            if (depth >= 6)
            {
                bool deckMountedDisc = string.Equals(rootModuleId, "body.saucer.v1", StringComparison.Ordinal);
                placements.Add(new ShipHullStructurePlacement("aft-boom", rootNodeId,
                    "body.tail-boom.v1", ShipHullStructureRole.TailBoom,
                    deckMountedDisc ? NodePort.Top : NodePort.Right, true,
                    .42f, deckMountedDisc ? new Vector3(.96f, 0f, -.42f) : new Vector3(0f, -.08f, -.42f),
                    Vector3.zero));
            }
            if (depth >= 8)
            {
                string hostId = rootNodeId + ".dorsal-hull";
                placements.Add(new ShipHullStructurePlacement("upper-auxiliary-hull", hostId,
                    "body.dorsal-command.v1", ShipHullStructureRole.AuxiliaryHull, NodePort.Front, false,
                    .30f, new Vector3(0f, .02f, -.10f), Vector3.zero));
            }

            return new ShipHullArchitecturePlan(rootNodeId, rootModuleId, preset, depth, placements);
        }

        private static string SelectSideHullForm(ShipNodeGrowthPreset preset, SeedContext random)
        {
            // These are independent primary hull masses, not decorative pods.
            // Keep the catalogue choice deterministic but let the silhouette vary by family.
            switch (preset)
            {
                case ShipNodeGrowthPreset.Catamaran:
                case ShipNodeGrowthPreset.Cruiser:
                    return random.NextBool() ? "body.nacelle-streamlined.v1" : "body.aft-engine-block.v1";
                case ShipNodeGrowthPreset.Interceptor:
                    return random.NextBool() ? "body.forebody-knife.v1" : "body.nacelle-streamlined.v1";
                case ShipNodeGrowthPreset.Saucer:
                case ShipNodeGrowthPreset.OrbitalRing:
                    return "body.nacelle-streamlined.v1";
                default:
                    return random.NextBool() ? "body.nacelle-streamlined.v1" : "body.ventral-keel.v1";
            }
        }
    }

    /// <summary>A single functional/non-structural attachment request, applied only after the hull graph exists.</summary>
    public sealed class ShipComponentPlacement
    {
        public string Stem { get; private set; }
        public string ParentNodeId { get; private set; }
        public string ModuleId { get; private set; }
        public ShipNodeKind Kind { get; private set; }
        public NodePort ParentPort { get; private set; }
        public bool MirroredPair { get; private set; }
        public float Scale { get; private set; }
        public Vector3 ParentLocalOffset { get; private set; }
        public Vector3 LocalRotationEuler { get; private set; }
        public string SymmetryPairId { get; private set; }

        public ShipComponentPlacement(string stem, string parentNodeId, string moduleId,
            ShipNodeKind kind, NodePort parentPort, bool mirroredPair, float scale,
            Vector3 offset, Vector3 rotation, string symmetryPairId = "")
        {
            Stem = stem;
            ParentNodeId = parentNodeId;
            ModuleId = moduleId;
            Kind = kind;
            ParentPort = parentPort;
            MirroredPair = mirroredPair;
            Scale = Mathf.Clamp(scale, .08f, 1.5f);
            ParentLocalOffset = offset;
            LocalRotationEuler = rotation;
            SymmetryPairId = symmetryPairId ?? string.Empty;
        }
    }

    /// <summary>Stage B: places functional systems on already planned hull masses.</summary>
    public sealed class ShipComponentAttachmentPlan
    {
        private readonly ReadOnlyCollection<ShipComponentPlacement> placements;
        public IReadOnlyList<ShipComponentPlacement> Placements { get { return placements; } }
        internal ShipComponentAttachmentPlan(IList<ShipComponentPlacement> source)
        { placements = new List<ShipComponentPlacement>(source).AsReadOnly(); }
    }

    public static class ShipComponentAttachmentPlanner
    {
        /// <summary>
        /// Plans only the core functional systems. The returned plan is independent from the
        /// later detail pass: it contains the bridge/cockpit, main propulsion and primary wings.
        /// </summary>
        public static ShipComponentAttachmentPlan Build(ShipHullArchitecturePlan hull,
            ShipNodeGrowthPreset preset, int seed)
        {
            if (hull == null) throw new ArgumentNullException(nameof(hull));
            SeedContext random = SeedContext.FromSeed(seed).CreateSubstream("component-attachment", preset.ToString());
            List<ShipComponentPlacement> items = new List<ShipComponentPlacement>();
            string root = hull.RootNodeId;
            string cockpitHost = hull.GetDorsalHullId();
            string aftHost = hull.GetAftbodyId();
            string rightHull = hull.GetStarboardHullId();
            string leftHull = hull.GetPortHullId();

            // At depth 1 this makes the minimum ship functional without placeholder detail nodes.
            string cockpit = random.NextBool() ? "cockpit.bridge-tower.v1" : "cockpit.bubble-dome.v1";
            items.Add(new ShipComponentPlacement("bridge", cockpitHost, cockpit,
                ShipNodeKind.Cockpit, NodePort.Top, false, .78f, Vector3.zero, Vector3.zero));

            string engine = preset == ShipNodeGrowthPreset.Cruiser || preset == ShipNodeGrowthPreset.OrbitalRing
                ? "engine.ion-cluster.v1" : "engine.shock-thruster.v1";
            items.Add(new ShipComponentPlacement("drive", aftHost, engine,
                ShipNodeKind.Thruster, NodePort.Rear, true, .52f,
                new Vector3(.31f, 0f, 0f), Vector3.zero));

            string wingModule = preset == ShipNodeGrowthPreset.Interceptor
                ? "wing.curved-crescent.v1" : "wing.truss-shield.v1";
            if (!string.IsNullOrEmpty(rightHull) && !string.IsNullOrEmpty(leftHull))
            {
                items.Add(new ShipComponentPlacement("wing", rightHull, wingModule,
                    ShipNodeKind.WingFin, NodePort.Right, false, .90f,
                    new Vector3(.02f, 0f, 0f), Vector3.zero, "primary-wing-pair"));
                items.Add(new ShipComponentPlacement("wing", leftHull, wingModule,
                    ShipNodeKind.WingFin, NodePort.Left, false, .90f,
                    new Vector3(-.02f, 0f, 0f), Vector3.zero, "primary-wing-pair"));
            }
            else
            {
                items.Add(new ShipComponentPlacement("wing", root, wingModule,
                    ShipNodeKind.WingFin, NodePort.Right, true, .68f,
                    Vector3.zero, Vector3.zero));
            }

            return new ShipComponentAttachmentPlan(items);
        }
    }

    /// <summary>Optional equipment and small visual attachments, planned after core systems.</summary>
    public sealed class ShipDetailAttachmentPlan
    {
        private readonly ReadOnlyCollection<ShipComponentPlacement> placements;
        public IReadOnlyList<ShipComponentPlacement> Placements { get { return placements; } }
        internal ShipDetailAttachmentPlan(IList<ShipComponentPlacement> source)
        { placements = new List<ShipComponentPlacement>(source).AsReadOnly(); }
    }

    public static class ShipDetailAttachmentPlanner
    {
        public static ShipDetailAttachmentPlan Build(ShipHullArchitecturePlan hull,
            ShipNodeGrowthPreset preset, int growthDepth)
        {
            if (hull == null) throw new ArgumentNullException(nameof(hull));
            int depth = Mathf.Clamp(growthDepth, 1, 8);
            List<ShipComponentPlacement> items = new List<ShipComponentPlacement>();
            string root = hull.RootNodeId;
            string cockpitHost = hull.GetDorsalHullId();
            string aftHost = hull.GetAftbodyId();
            string rightHull = hull.GetStarboardHullId();
            string leftHull = hull.GetPortHullId();
            string cockpitNodeId = cockpitHost + ".bridge";

            if (depth >= 2)
            {
                items.Add(new ShipComponentPlacement("mast", cockpitNodeId,
                    "detail.branched-antenna.v1", ShipNodeKind.Detail, NodePort.Top,
                    false, .48f, Vector3.zero, Vector3.zero));
                items.Add(new ShipComponentPlacement("radar", cockpitNodeId,
                    "detail.dish-radar.v1", ShipNodeKind.SpaceModule, NodePort.Rear,
                    false, .46f, Vector3.zero, Vector3.zero));
                AddWingChild(items, rightHull, "wing", "hardpoint", "detail.hardpoint-clamp.v1",
                    ShipNodeKind.Weapon, NodePort.Bottom, .34f, "primary-hardpoint-pair",
                    new Vector3(0f, 0f, -.18f));
                AddWingChild(items, leftHull, "wing", "hardpoint", "detail.hardpoint-clamp.v1",
                    ShipNodeKind.Weapon, NodePort.Bottom, .34f, "primary-hardpoint-pair",
                    new Vector3(0f, 0f, -.18f));
            }
            if (depth >= 3)
            {
                AddWingChild(items, rightHull, "wing", "underwing-turret", "detail.turret-twin.v1",
                    ShipNodeKind.Weapon, NodePort.Bottom, .25f, "underwing-turret-pair",
                    new Vector3(0f, 0f, .24f));
                AddWingChild(items, leftHull, "wing", "underwing-turret", "detail.turret-twin.v1",
                    ShipNodeKind.Weapon, NodePort.Bottom, .25f, "underwing-turret-pair",
                    new Vector3(0f, 0f, .24f));
                items.Add(new ShipComponentPlacement("fore-porthole", hull.GetForebodyId(),
                    "detail.porthole.v1", ShipNodeKind.Detail, NodePort.Top, true,
                    .32f, new Vector3(.22f, 0f, -.04f), Vector3.zero));
            }
            if (depth >= 4)
            {
                items.Add(new ShipComponentPlacement("radiator", root,
                    "detail.radiator-fin.v1", ShipNodeKind.Detail, NodePort.Top, true,
                    .30f, new Vector3(.36f, .02f, -.28f), Vector3.zero));
                items.Add(new ShipComponentPlacement("hull-collar", root,
                    "ring.collar-clamp.v1", ShipNodeKind.SpaceModule, NodePort.Top, false,
                    .32f, new Vector3(0f, .03f, -.18f), Vector3.zero));
            }
            if (depth >= 5)
            {
                AddHullChild(items, rightHull, "maneuver-drive", "engine.mini-thruster.v1",
                    ShipNodeKind.Thruster, NodePort.Rear, .30f, Vector3.zero, "maneuver-drive-pair");
                AddHullChild(items, leftHull, "maneuver-drive", "engine.mini-thruster.v1",
                    ShipNodeKind.Thruster, NodePort.Rear, .30f, Vector3.zero, "maneuver-drive-pair");
                items.Add(new ShipComponentPlacement("turret", cockpitHost,
                    "detail.turret-twin.v1", ShipNodeKind.Weapon, NodePort.Rear,
                    false, .28f, Vector3.zero, Vector3.zero));
            }
            if (depth >= 6)
            {
                items.Add(new ShipComponentPlacement("tail-stabilizer", aftHost,
                    "wing.truss-shield.v1", ShipNodeKind.WingFin, NodePort.Top,
                    true, .26f, new Vector3(.34f, .02f, -.12f), new Vector3(0f, 0f, 90f)));
                items.Add(new ShipComponentPlacement("sensor-farm", rightHull,
                    "detail.comms-array.v1", ShipNodeKind.SpaceModule, NodePort.Top,
                    false, .28f, new Vector3(0f, 0f, -.12f), Vector3.zero, "sensor-farm-pair"));
                items.Add(new ShipComponentPlacement("sensor-farm", leftHull,
                    "detail.comms-array.v1", ShipNodeKind.SpaceModule, NodePort.Top,
                    false, .28f, new Vector3(0f, 0f, -.12f), Vector3.zero, "sensor-farm-pair"));
            }
            if (depth >= 7)
            {
                AddHullChild(items, rightHull, "tip-light", "engine.mini-thruster.v1",
                    ShipNodeKind.Effect, NodePort.Top, .18f, new Vector3(0f, 0f, .42f), "tip-light-pair");
                AddHullChild(items, leftHull, "tip-light", "engine.mini-thruster.v1",
                    ShipNodeKind.Effect, NodePort.Top, .18f, new Vector3(0f, 0f, .42f), "tip-light-pair");
            }
            if (depth >= 8)
            {
                items.Add(new ShipComponentPlacement("bow-shield", hull.GetForebodyId(),
                    "detail.bow-shield.v1", ShipNodeKind.Detail, NodePort.Top,
                    true, .20f, new Vector3(.22f, 0f, .40f), Vector3.zero));
                items.Add(new ShipComponentPlacement("micro-portal", root,
                    "detail.light-portal.v1", ShipNodeKind.Detail, NodePort.Top,
                    true, .16f, new Vector3(.42f, .035f, .60f), Vector3.zero));
            }
            return new ShipDetailAttachmentPlan(items);
        }

        private static void AddWingChild(List<ShipComponentPlacement> items, string host,
            string parentStem, string stem, string module, ShipNodeKind kind,
            NodePort port, float scale, string pairId, Vector3 offset = default(Vector3))
        {
            if (string.IsNullOrEmpty(host)) return;
            items.Add(new ShipComponentPlacement(stem, host + "." + parentStem, module,
                kind, port, false, scale, offset, Vector3.zero, pairId));
        }

        private static void AddHullChild(List<ShipComponentPlacement> items, string host,
            string stem, string module, ShipNodeKind kind, NodePort port,
            float scale, Vector3 offset, string symmetryPairId = "")
        {
            if (string.IsNullOrEmpty(host)) return;
            items.Add(new ShipComponentPlacement(stem, host, module, kind,
                port, false, scale, offset, Vector3.zero, symmetryPairId));
        }
    }
}
