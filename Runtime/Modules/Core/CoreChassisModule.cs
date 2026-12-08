using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// First v6 structural module. The hull is a closed CAD loft and every attachment frame is
    /// derived from the same dimensional/profile data used to construct the hull.
    /// </summary>
    public sealed class CoreChassisModule : IShipModule
    {
        public const string CoreModuleId = "core.kestrel.chamfered.v1";
        public const string CylindricalCoreModuleId = "core.corvette.cylindrical.v1";
        public const string TwinBoomCoreModuleId = "core.hauler.twin-boom.v1";
        public const string StealthWedgeCoreModuleId = "core.wedge.stealth.v1";
        public const string VerticalBWingCoreModuleId = "core.vertical.bwing.v1";
        public const string OrbitalSaucerCoreModuleId = "core.orbital.saucer.v1";
        public const string FrontBulkheadId = "bulkhead.core-front.hex8.v1";
        public const string RearBulkheadId = "bulkhead.core-rear.hex8.v1";
        public const string FrontNoseCompatibilityKey = "socket.core-front.nose-root.v1";
        public const string RearEngineCompatibilityKey = "socket.core-rear.engine-root.v1";
        public const string WingCompatibilityKey = "socket.core-wing.root.v1";
        public const string HullDetailsCompatibilityKey = HullDetailsModule.CoreCompatibilityKey;

        private const string HullProfileId = "profile.core-chassis.section.hex8.v1";
        private const string SpineProfileId = "profile.core-dorsal-spine.hex8.v1";

        private readonly CoreArchitecture architecture;
        public CoreArchitecture Architecture { get { return architecture; } }
        public string ModuleId { get { return GetModuleId(architecture); } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.CoreChassis; } }

        public CoreChassisModule(CoreArchitecture architecture = CoreArchitecture.LegacyKestrel)
        {
            if (!Enum.IsDefined(typeof(CoreArchitecture), architecture)) throw new ArgumentOutOfRangeException(nameof(architecture));
            this.architecture = architecture;
        }

        public static string GetModuleId(CoreArchitecture architecture)
        {
            switch (architecture)
            {
                case CoreArchitecture.LegacyKestrel: return CoreModuleId;
                case CoreArchitecture.CylindricalCorvette: return CylindricalCoreModuleId;
                case CoreArchitecture.TwinBoomHauler: return TwinBoomCoreModuleId;
                case CoreArchitecture.StealthWedge: return StealthWedgeCoreModuleId;
                case CoreArchitecture.VerticalBWing: return VerticalBWingCoreModuleId;
                case CoreArchitecture.OrbitalSaucer: return OrbitalSaucerCoreModuleId;
                default: throw new ArgumentOutOfRangeException(nameof(architecture));
            }
        }

        public static CoreArchitecture GetArchitecture(string moduleId)
        {
            switch (moduleId)
            {
                case CoreModuleId: return CoreArchitecture.LegacyKestrel;
                case CylindricalCoreModuleId: return CoreArchitecture.CylindricalCorvette;
                case TwinBoomCoreModuleId: return CoreArchitecture.TwinBoomHauler;
                case StealthWedgeCoreModuleId: return CoreArchitecture.StealthWedge;
                case VerticalBWingCoreModuleId: return CoreArchitecture.VerticalBWing;
                case OrbitalSaucerCoreModuleId: return CoreArchitecture.OrbitalSaucer;
                default: return CoreArchitecture.LegacyKestrel;
            }
        }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            ShipParameters p = GetParameters(context);
            if (architecture == CoreArchitecture.OrbitalSaucer)
            {
                List<Matrix4x4> clearanceTransforms;
                List<Bounds> clearanceVolumes = CalculateOrbitalSaucerClearanceVolumes(
                    p, out clearanceTransforms);
                Bounds aggregateBounds = AggregateTransformedBounds(
                    clearanceVolumes, clearanceTransforms);
                return new ModuleMountContract(ModuleId, NodeType, null, null,
                    aggregateBounds, clearanceVolumes, clearanceTransforms);
            }
            HullFormEnvelope hullEnvelope = new HullFormEnvelope(p, architecture);
            Profile2D front = hullEnvelope.FrontProfile;
            Profile2D rear = hullEnvelope.RearProfile;
            BulkheadSpec frontBulkhead = new BulkheadSpec(FrontBulkheadId, 1, front, 0.001f, p.ArmorThickness);
            BulkheadSpec rearBulkhead = new BulkheadSpec(RearBulkheadId, 1, rear, 0.001f, p.ArmorThickness);

            float halfWidth = p.HullWidth * 0.5f;
            float halfHeight = p.HullHeight * 0.5f;
            float halfLength = p.HullLength * 0.5f;
            ShipLayoutSeedHandles layout = ShipLayoutBudget.GetHandlesForBlueprint(context.Blueprint);
            bool hasInstalledSidePods = HasInstalledSidePod(context.Blueprint);
            bool hasInstalledWings = HasInstalledWing(context.Blueprint);
            LayoutNodeSlot plannedRightPod = context.GetLayoutSlot("right-side-pod");
            float podZ = hasInstalledSidePods
                ? (plannedRightPod == null
                    ? ShipLayoutBudget.GetSidePodRootStation(p, layout.SidePodRailT)
                    : plannedRightPod.SocketFrame.Position.z)
                : SidePodAssembly.GetMountStationZ(p);
            float installedPodWidth = 0f, installedPodHeight = 0f, sidePodLength = 0f;
            if (hasInstalledSidePods)
            {
                SidePodAssembly.GetInstalledDimensions(p, context.Blueprint,
                    out installedPodWidth, out installedPodHeight, out sidePodLength);
                NodeFittedParameters podFit = context.GetFittedParameters("right-side-pod") ??
                    context.GetFittedParameters("left-side-pod");
                if (podFit != null)
                {
                    installedPodWidth = podFit.MaxWidth;
                    installedPodHeight = podFit.MaxHeight;
                    sidePodLength = podFit.MaxLength;
                }
            }
            bool hasCoreMountedWings = IsWingMountedDirectlyOnCore(context.Blueprint, "left-wing") ||
                IsWingMountedDirectlyOnCore(context.Blueprint, "right-wing");
            LayoutNodeSlot plannedRightWing = context.GetLayoutSlot("right-wing");
            LayoutNodeSlot plannedLeftWing = context.GetLayoutSlot("left-wing");
            bool plannedRightCoreWing = plannedRightWing != null &&
                string.Equals(plannedRightWing.ParentNodeId, "core", StringComparison.Ordinal);
            bool plannedLeftCoreWing = plannedLeftWing != null &&
                string.Equals(plannedLeftWing.ParentNodeId, "core", StringComparison.Ordinal);
            LayoutNodeSlot plannedCoreWing = plannedRightCoreWing ? plannedRightWing :
                (plannedLeftCoreWing ? plannedLeftWing : null);
            float wingZ = ShipLayoutBudget.GetWingRootStation(p, architecture,
                hasInstalledSidePods, podZ, layout.WingRailT);
            if (plannedCoreWing != null) wingZ = plannedCoreWing.SocketFrame.Position.z;
            float dihedralDegrees = layout.DihedralDegrees;
            float socketDepth = Mathf.Max(p.ArmorThickness * 2f, 0.08f);
            float embed = Mathf.Clamp(Mathf.Max(0.025f, p.ArmorThickness * 0.35f), 0.025f, 0.04f);
            float sidePodEmbed = Mathf.Clamp(p.ArmorThickness * 0.35f,
                SidePodAssembly.CoreClearanceMinimum, 0.04f);
            float wingRootZ = wingZ - p.WingRootChord * 0.50f;
            float wingY = architecture == CoreArchitecture.VerticalBWing ? p.HullHeight * 0.18f : 0f;
            float maximumWingRootHalfThickness = plannedCoreWing != null
                ? Mathf.Max(.025f, plannedCoreWing.Budget.MaxHeight * .5f)
                : Mathf.Max(p.ArmorThickness * 1.25f, p.WingRootChord * 0.055f) * 1.72f * 1.28f;
            // A valid Stage-2 slot already contains the sampled wall result, exact SocketFrame and
            // MountEmbedZone. Re-querying the wall here could return +/-Infinity at a changed sample
            // and contradict the frozen plan. Reuse Stage 2 verbatim; only legacy/manual Core-wing
            // Blueprints without a planned slot use the defensive wall-range query below.
            float wingMinWall = halfWidth;
            float wingMaxWall = halfWidth;
            bool hasWingWall = !hasCoreMountedWings || plannedCoreWing != null;
            if (plannedCoreWing != null)
            {
                float plannedWall = Mathf.Abs(plannedCoreWing.SocketFrame.Position.x) + embed;
                wingMinWall = plannedWall;
                wingMaxWall = plannedWall;
            }
            else if (hasCoreMountedWings)
            {
                hasWingWall = ShipLayoutBudget.TryGetSideWallRange(p, architecture,
                    wingRootZ, wingRootZ + p.WingRootChord * 0.65f,
                    wingY - maximumWingRootHalfThickness, wingY + maximumWingRootHalfThickness,
                    out wingMinWall, out wingMaxWall);
            }
            if (hasCoreMountedWings && (!hasWingWall || float.IsNaN(wingMinWall) ||
                float.IsInfinity(wingMinWall) || wingMinWall <= embed))
                throw new InvalidOperationException("Wing layout budget resolved outside the physical Core side wall. " +
                    "architecture=" + architecture + ", z=" + wingRootZ.ToString("0.000") +
                    ", y=" + wingY.ToString("0.000") + ", minimum wall=" +
                    (float.IsInfinity(wingMinWall) ? "unavailable" : wingMinWall.ToString("0.000")));
            float wingX = wingMinWall - embed;
            if (plannedRightWing != null && string.Equals(plannedRightWing.ParentNodeId, "core", StringComparison.Ordinal))
                wingX = plannedRightWing.SocketFrame.Position.x;
            float wingAllowedY = halfHeight * (architecture == CoreArchitecture.VerticalBWing ? 1.75f : 1.15f) + p.ArmorThickness + 0.05f;
            float maximumWingSweepRun = Mathf.Abs(p.WingSweep) * p.WingSpan * 0.82f;
            float wingRootChordZone = p.WingRootChord * 1.42f + maximumWingSweepRun * 2f;
            float wingSwingMargin = (maximumWingRootHalfThickness + 0.03f) *
                Mathf.Sin(Mathf.Abs(dihedralDegrees) * Mathf.Deg2Rad);
            float wingAllowedMinX = wingX - wingSwingMargin;
            float wingAllowedMaxX = Mathf.Max(wingAllowedMinX + 0.04f, wingMaxWall + 0.02f);
            Vector3 wingAllowedSize = new Vector3(wingAllowedMaxX - wingAllowedMinX,
                wingAllowedY * 2f, wingRootChordZone);
            Vector3 wingAllowedCenterRight = new Vector3((wingAllowedMinX + wingAllowedMaxX) * 0.5f,
                wingY, wingZ - p.WingRootChord * 0.50f);
            Bounds wingCollarRight = new Bounds(wingAllowedCenterRight, wingAllowedSize);
            Bounds wingCollarLeft = new Bounds(new Vector3(-wingAllowedCenterRight.x,
                -wingAllowedCenterRight.y, wingAllowedCenterRight.z), wingAllowedSize);

            Bounds frontCollar = new Bounds(new Vector3(0f, 0f, halfLength - socketDepth * 0.5f),
                new Vector3(p.HullWidth * 1.2f, p.HullHeight * 1.2f, socketDepth));
            Bounds rearCollar = new Bounds(new Vector3(0f, 0f, -halfLength + socketDepth * 0.5f),
                new Vector3(p.HullWidth * 1.2f, p.HullHeight * 1.2f, socketDepth));

            if (!hasInstalledSidePods)
            {
                installedPodWidth = SidePodAssembly.GetMaximumLateralHalfExtent(p) * 2f - .02f;
                installedPodHeight = SidePodAssembly.GetMaximumVerticalHalfExtent(p) * 2f - .02f;
                sidePodLength = SidePodAssembly.GetMaximumLongitudinalLength(p);
            }
            float sidePodGeometryHalfWidth = installedPodWidth * 0.5f;
            float sidePodHalfHeight = installedPodHeight * 0.5f + 0.01f;
            float podMinWall, podMaxWall;
            bool hasPodWall = ShipLayoutBudget.TryGetSideWallRange(p, architecture,
                podZ, podZ + sidePodLength, -installedPodHeight * 0.5f,
                installedPodHeight * 0.5f, out podMinWall, out podMaxWall);
            if (hasInstalledSidePods && (!hasPodWall || podMinWall <= sidePodEmbed))
                throw new InvalidOperationException("SidePod footprint has no physical overlap with the Core surface. " +
                    "architecture=" + architecture + ", z=" + podZ.ToString("0.000"));
            if (!hasPodWall) podMinWall = podMaxWall = hullEnvelope.GetSideWallX(podZ, 0f);
            // Position the physical mesh edge on the most inward wall station in the full
            // longitudinal/vertical footprint; the 1 cm stays clearance padding only.
            float sidePodSocketX = podMinWall + sidePodGeometryHalfWidth - sidePodEmbed;
            if (hasInstalledSidePods && plannedRightPod != null)
                sidePodSocketX = plannedRightPod.SocketFrame.Position.x;
            float coreClearanceExtra = p.ArmorThickness * 0.40f;
            float minimumSeamX = podMinWall - sidePodEmbed - 0.01f;
            float maximumSeamX = podMaxWall + coreClearanceExtra;
            float sidePodContactX = (minimumSeamX + maximumSeamX) * 0.5f;
            float sidePodPermissionThickness = maximumSeamX - minimumSeamX + 0.015f;
            float sidePodSocketY = 0f; // Side pods seat directly into the Core sidewall, not below the wing.

            Vector3 rightOut = Quaternion.AngleAxis(dihedralDegrees, Vector3.forward) * Vector3.right;
            Vector3 leftOut = Quaternion.AngleAxis(-dihedralDegrees, Vector3.forward) * Vector3.left;
            ShipBlueprintNode cockpitBlueprintNode = context.GetNode("cockpit");
            float cockpitFootHalfWidth, cockpitFootHalfLength;
            CockpitAssembly.GetMountFootprint(p,
                cockpitBlueprintNode == null ? null : cockpitBlueprintNode.ModuleId,
                out cockpitFootHalfWidth, out cockpitFootHalfLength);
            Vector3 cockpitDeckPosition = CoreKeepOutLayout.GetCockpitDeckPosition(
                p, architecture, layout.CockpitRailT, cockpitFootHalfWidth);
            LayoutNodeSlot plannedCockpit = context.GetLayoutSlot("cockpit");
            if (plannedCockpit != null) cockpitDeckPosition = plannedCockpit.SocketFrame.Position;
            float cockpitZ = cockpitDeckPosition.z;
            float cockpitY = cockpitDeckPosition.y;
            float cockpitCentreDeckY = hullEnvelope.GetDeckY(cockpitZ, 0f);
            float cockpitAllowedMinY = cockpitY - .02f;
            float cockpitAllowedMaxY = cockpitCentreDeckY + .02f;
            if (cockpitAllowedMaxY < cockpitAllowedMinY)
                cockpitAllowedMaxY = cockpitAllowedMinY;
            ShipTailZone tailZone = ShipLayoutBudget.GetTailZone(p);
            LayoutNodeSlot plannedTail = context.GetLayoutSlot("tail");
            float tailZ = plannedTail == null ? tailZone.RootZ : plannedTail.SocketFrame.Position.z;

            List<ShipMountSlot> slots = new List<ShipMountSlot>
            {
                new ShipMountSlot("front-bulkhead", MountSlotType.FrontBulkhead, FrontNoseCompatibilityKey,
                    SocketFrame.FromForward(new Vector3(0f, 0f, halfLength), Vector3.forward, Vector3.up), frontBulkhead,
                    new ModuleConstraints(new[] { "nose.needle.v1", "nose.viper-stealth.v1", "nose.blunt-hammer.v1", "nose.forked-interceptor.v1" }),
                    GetPlannedMountZone(context, "nose", frontCollar)),
                new ShipMountSlot("rear-bulkhead", MountSlotType.RearBulkhead, RearEngineCompatibilityKey,
                    SocketFrame.FromForward(new Vector3(0f, 0f, -halfLength), Vector3.back, Vector3.up), rearBulkhead, null,
                    GetPlannedMountZone(context, "engines", rearCollar)),
                new ShipMountSlot("right-wing-mount", MountSlotType.RightWingMount, WingCompatibilityKey,
                    plannedRightCoreWing
                        ? plannedRightWing.SocketFrame : SocketFrame.FromForward(new Vector3(wingX, wingY, wingZ), rightOut, Vector3.up),
                    null, null,
                    plannedRightCoreWing
                        ? plannedRightWing.MountEmbedZone : wingCollarRight),
                new ShipMountSlot("left-wing-mount", MountSlotType.LeftWingMount, WingCompatibilityKey,
                    plannedLeftCoreWing
                        ? plannedLeftWing.SocketFrame : SocketFrame.FromForward(new Vector3(-wingX, -wingY, wingZ), leftOut, Vector3.up),
                    null, null,
                    plannedLeftCoreWing
                        ? plannedLeftWing.MountEmbedZone : wingCollarLeft),
                new ShipMountSlot("cockpit-deck", MountSlotType.CockpitDeck, "socket.core-cockpit.deck.v1",
                    plannedCockpit != null ? plannedCockpit.SocketFrame : SocketFrame.FromForward(new Vector3(0f, cockpitY, cockpitZ), Vector3.up, Vector3.forward), null, null,
                    GetPlannedMountZone(context, "cockpit",
                        new Bounds(new Vector3(0f, (cockpitAllowedMinY + cockpitAllowedMaxY) * .5f, cockpitZ),
                            new Vector3(cockpitFootHalfWidth * 2f + .04f,
                                Mathf.Max(.001f, cockpitAllowedMaxY - cockpitAllowedMinY),
                                cockpitFootHalfLength * 2f + .04f)))),
                new ShipMountSlot("dorsal-spine", MountSlotType.DorsalSpine, "socket.core-dorsal-spine.v1",
                    SocketFrame.FromForward(new Vector3(0f, halfHeight, -p.HullLength * 0.18f), Vector3.up, Vector3.forward), null, null,
                    new Bounds(new Vector3(0f, halfHeight * 0.90f, -p.HullLength * 0.18f),
                        new Vector3(p.HullWidth * 0.40f, p.ArmorThickness * 2.5f, p.HullLength * 0.22f))),
                new ShipMountSlot("dorsal-fin-mount", MountSlotType.DorsalFin, "socket.core-dorsal-fin.v1",
                    SocketFrame.FromForward(new Vector3(0f, halfHeight * 0.82f, -p.HullLength * 0.34f), Vector3.up, Vector3.forward), null, null,
                    new Bounds(new Vector3(0f, halfHeight * 0.78f, -p.HullLength * 0.34f),
                        new Vector3(p.HullWidth * 0.32f, p.ArmorThickness * 2f, p.HullLength * 0.16f))),
                new ShipMountSlot("belly-mount", MountSlotType.Belly, "socket.core-belly.v1",
                    SocketFrame.FromForward(new Vector3(0f, -halfHeight, -p.HullLength * 0.08f), Vector3.down, Vector3.forward), null, null,
                    new Bounds(new Vector3(0f, -halfHeight * 0.90f, -p.HullLength * 0.08f),
                        new Vector3(p.HullWidth * 0.42f, p.ArmorThickness * 2.5f, p.HullLength * 0.22f))),
                new ShipMountSlot("right-side-intake", MountSlotType.SideIntake, "socket.core-side-intake.v1",
                    SocketFrame.FromForward(new Vector3(sidePodSocketX, sidePodSocketY, podZ), Vector3.right, Vector3.up), null, null,
                    GetPlannedMountZone(context, "right-side-pod",
                        new Bounds(new Vector3(sidePodContactX, sidePodSocketY, podZ + sidePodLength * 0.5f),
                            new Vector3(Mathf.Max(.07f, sidePodPermissionThickness), sidePodHalfHeight * 2.2f,
                                sidePodLength + 0.05f)))),
                new ShipMountSlot("left-side-intake", MountSlotType.SideIntake, "socket.core-side-intake.v1",
                    SocketFrame.FromForward(new Vector3(-sidePodSocketX, sidePodSocketY, podZ), Vector3.left, Vector3.up), null, null,
                    GetPlannedMountZone(context, "left-side-pod",
                        new Bounds(new Vector3(-sidePodContactX, sidePodSocketY, podZ + sidePodLength * 0.5f),
                            new Vector3(Mathf.Max(.07f, sidePodPermissionThickness), sidePodHalfHeight * 2.2f,
                                sidePodLength + 0.05f)))),
                new ShipMountSlot("tail-mount", MountSlotType.TailMount, "socket.core-tail.v1",
                    plannedTail != null ? plannedTail.SocketFrame : SocketFrame.FromForward(new Vector3(0f, 0f, tailZ), Vector3.back, Vector3.up), null, null,
                    GetPlannedMountZone(context, "tail",
                        new Bounds(new Vector3(0f, 0f, tailZone.AftZ + tailZone.Chord * .5f),
                            new Vector3(p.HullWidth, p.HullHeight * 1.10f, tailZone.Chord + .04f)))),
                new ShipMountSlot("hull-details-mount", MountSlotType.Utility, HullDetailsCompatibilityKey,
                    SocketFrame.FromForward(Vector3.zero, Vector3.up, Vector3.forward))
            };

            List<Bounds> coreClearanceVolumes = hullEnvelope.CreateClearanceVolumes(
                p.ArmorThickness * 0.40f, p.ArmorThickness, 0.002f, 4);
            return new ModuleMountContract(ModuleId, NodeType, null, slots, null, coreClearanceVolumes);
        }

        private static Bounds GetPlannedMountZone(ShipBuildContext context, string nodeId, Bounds fallback)
        {
            LayoutNodeSlot slot = context == null ? null : context.GetLayoutSlot(nodeId);
            if (slot == null) return fallback;
            Bounds planned = slot.MountEmbedZone;
            return planned.size.sqrMagnitude > 0.0000001f ? planned : fallback;
        }

        private static bool IsWingMountedDirectlyOnCore(ShipBlueprintV6 blueprint, string nodeId)
        {
            if (blueprint == null || blueprint.Root == null || string.IsNullOrEmpty(nodeId)) return false;
            Stack<ShipBlueprintNode> pending = new Stack<ShipBlueprintNode>();
            pending.Push(blueprint.Root);
            while (pending.Count > 0)
            {
                ShipBlueprintNode node = pending.Pop();
                if (string.Equals(node.NodeId, nodeId, StringComparison.Ordinal))
                    return node.ParentNodeId == "core" && !string.IsNullOrEmpty(node.ModuleId) &&
                        node.ModuleId != ShipGrammarResolver.NoneModuleId;
                for (int i = 0; i < node.Children.Count; i++) pending.Push(node.Children[i]);
            }
            return false;
        }

        private static bool HasInstalledWing(ShipBlueprintV6 blueprint)
        {
            if (blueprint == null || blueprint.Root == null) return false;
            Stack<ShipBlueprintNode> pending = new Stack<ShipBlueprintNode>();
            pending.Push(blueprint.Root);
            while (pending.Count > 0)
            {
                ShipBlueprintNode node = pending.Pop();
                if ((node.Role == ShipBlueprintNodeRole.LeftWing || node.Role == ShipBlueprintNodeRole.RightWing) &&
                    !string.IsNullOrEmpty(node.ModuleId) && node.ModuleId != ShipGrammarResolver.NoneModuleId)
                    return true;
                for (int i = 0; i < node.Children.Count; i++) pending.Push(node.Children[i]);
            }
            return false;
        }


        private static bool HasInstalledSidePod(ShipBlueprintV6 blueprint)
        {
            if (blueprint == null || blueprint.Root == null) return false;
            Stack<ShipBlueprintNode> pending = new Stack<ShipBlueprintNode>();
            pending.Push(blueprint.Root);
            while (pending.Count > 0)
            {
                ShipBlueprintNode node = pending.Pop();
                if (node.Role == ShipBlueprintNodeRole.SidePod &&
                    !string.IsNullOrEmpty(node.ModuleId) && node.ModuleId != ShipGrammarResolver.NoneModuleId)
                    return true;
                for (int i = 0; i < node.Children.Count; i++) pending.Push(node.Children[i]);
            }
            return false;
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null) errors.Add("ShipBuildContext is required.");
            else if (context.Blueprint == null || context.Blueprint.DNA == null || context.Blueprint.DNA.Parameters == null)
                errors.Add("Blueprint DNA and parameters are required.");
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));
            ShipParameters p = context.Blueprint.DNA.Parameters;
            bool hasInstalledWings = HasInstalledWing(context.Blueprint);
            bool hasInstalledSidePods = HasInstalledSidePod(context.Blueprint);
            if (architecture == CoreArchitecture.OrbitalSaucer)
                return BuildOrbitalSaucerCore(context, p);

            List<CadLoftSection> hullSections;
            CadLoftOptions hullOptions;
            BuildArchitectureSections(p, out hullSections, out hullOptions);
            List<ModuleGeometryPart> topologyParts = new List<ModuleGeometryPart>();
            try
            {
                HalfEdgeMesh hullTopology = CadLoft.BuildTopology(hullSections, hullOptions);
                string hullPartId = "CoreChassis_Hull_" + architecture;
                topologyParts.Add(new ModuleGeometryPart(hullPartId, hullTopology, null,
                    ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, hullPartId)));

                if (architecture == CoreArchitecture.TwinBoomHauler)
                {
                    IList<ModuleGeometryPart> booms = BuildTwinBoomParts(p, context);
                    for (int i = 0; i < booms.Count; i++) topologyParts.Add(booms[i]);
                    topologyParts.Add(BuildTwinBoomBridgePart(p, context));
                }

                ModuleGeometryPart dorsalSpine = BuildDorsalSpinePart(p, architecture,
                    ShipLayoutBudget.GetHandlesForBlueprint(context.Blueprint).CockpitRailT, context);
                if (dorsalSpine != null) topologyParts.Add(dorsalSpine);

                IList<ModuleGeometryPart> surfaceDetails = ShipSurfaceDetailBuilder.BuildCoreDetails(p, architecture,
                    hasInstalledWings, hasInstalledSidePods, ShipLayoutBudget.GetHandlesForBlueprint(context.Blueprint), context);
                for (int i = 0; i < surfaceDetails.Count; i++) topologyParts.Add(surfaceDetails[i]);

                Bounds bounds = CalculateLocalBounds(p, architecture);
                return ModuleGeometryUtility.CreateTopologyBuildResult(ModuleId, topologyParts, bounds,
                    new[] { "Core architecture: " + architecture + ".",
                        "Primary hull, TwinBoom secondary hulls, full-width cross bridge and dorsal spine are canonical Half-Edge geometry parts; Unity Mesh objects are derived lazily at the Assembly boundary.",
                        "TwinBoom left/right members are generated from one shared loft definition and translated in topology space, preserving exact mirrored section geometry and stable topology identifiers.",
                        "The full-width cross bridge remains one closed structural member and retains the envelope/clearance contract.",
                        "Front and rear bulkheads are derived from the terminal hull sections.",
                        "Upper-deck access covers, radiator louvers and fasteners are returned as topology-backed ModuleGeometryParts with per-part material maps." });
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(topologyParts);
                throw;
            }
        }


        private ModuleBuildResult BuildOrbitalSaucerCore(ShipBuildContext context, ShipParameters p)
        {
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            try
            {
                float radius = GetOrbitalSaucerRadius(p);
                float halfThickness = Mathf.Max(0.16f, p.HullHeight * 0.24f);
                List<Vector2> profile = new List<Vector2>
                {
                    new Vector2(0f, -halfThickness),
                    new Vector2(radius * 0.36f, -halfThickness),
                    new Vector2(radius * 0.56f, -halfThickness * 0.90f),
                    new Vector2(radius * 0.78f, -halfThickness * 0.62f),
                    new Vector2(radius * 0.94f, -halfThickness * 0.20f),
                    new Vector2(radius, -halfThickness * 0.04f),
                    new Vector2(radius * 0.96f, halfThickness * 0.22f),
                    new Vector2(radius * 0.78f, halfThickness * 0.62f),
                    new Vector2(radius * 0.50f, halfThickness * 0.90f),
                    new Vector2(radius * 0.36f, halfThickness),
                    new Vector2(0f, halfThickness)
                };
                Matrix4x4 revolveAxisToShipY = Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f));
                string hullId = "Core_OrbitalSaucer_PrimaryArmor";
                parts.Add(CadRevolveBuilder.BuildPart(hullId, profile, 64, 360f,
                    ModuleGeometryUtility.ResolvePartMaterialMap(context, hullId), revolveAxisToShipY));

                // A closed metallic annulus is embedded within the armor shell to create a visible
                // structural belt without introducing another assembly-level module intersection.
                float bandRadius = radius * 0.79f;
                float bandTube = Mathf.Max(0.025f, p.ArmorThickness * 0.24f);
                List<Vector2> band = new List<Vector2>(16);
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI * 2f / 16f;
                    band.Add(new Vector2(bandRadius + Mathf.Cos(a) * bandTube,
                        Mathf.Sin(a) * bandTube));
                }
                if (Profile2D.CalculateSignedArea(band) < 0f) band.Reverse();
                string bandId = "Core_OrbitalSaucer_Structure";
                parts.Add(CadRevolveBuilder.BuildPart(bandId, band, 48, 360f,
                    ModuleGeometryUtility.ResolvePartMaterialMap(context, bandId), revolveAxisToShipY));

                // The aft halo is joined to the saucer rim by two mirrored, closed topology sweeps.
                // Their endpoints intentionally embed 2 cm into both structures.
                IList<ModuleGeometryPart> haloSupports = BuildOrbitalHaloSupports(p, context);
                for (int supportIndex = 0; supportIndex < haloSupports.Count; supportIndex++)
                    parts.Add(haloSupports[supportIndex]);

                Bounds bounds = CalculateLocalBounds(p, architecture);
                return ModuleGeometryUtility.CreateTopologyBuildResult(ModuleId, parts, bounds,
                    new[] { "Orbital saucer Core architecture: broad axisymmetric disc hull.",
                        "Primary armor and embedded structural annulus are native Half-Edge revolve parts; no Unity Mesh is created during module authoring.",
                        "Aft halo supports are closed native Half-Edge sweep parts with deliberate structural embed at both endpoints.",
                        "No fixed nose, cockpit, wing, engine or tail sockets; all optional components are surface-attached Parts.",
                        "The structural annulus is integrated into the Core module envelope." });
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
        }

        /// <summary>Returns the same radial hull envelope used by HullFormEnvelope for the OrbitalSaucer architecture.
        /// Kept as a shared datum for grammar placement, clearance volumes and halo support construction.
        /// </summary>
        internal static float GetOrbitalSaucerRadius(ShipParameters p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            return Mathf.Max(p.HullWidth * 0.88f, p.HullLength * 0.205f);
        }

        internal static float GetOrbitalHaloMajorRadius(ShipParameters p)
        {
            float diskRadius = GetOrbitalSaucerRadius(p);
            float ionClusterOuterRadius = Mathf.Max(1.25f * 0.56f, 0.85f * 0.66f) * 0.5f;
            float haloTubeRadius = Mathf.Max(0.025f, (0.22f * 1.08f * 0.5f) * 0.12f);
            // The clear aperture exceeds the disc plus the aft engine cluster envelope by 8 cm.
            return diskRadius + ionClusterOuterRadius + 0.08f + haloTubeRadius + 0.012f;
        }

        internal static float GetOrbitalHaloWidthMultiplier(ShipParameters p)
        {
            // ParametricPartModule computes the torus major radius as (width / 2) * 0.74.
            return GetOrbitalHaloMajorRadius(p) / (2.2f * 0.5f * 0.74f);
        }

        internal static Vector3 GetOrbitalHaloCenter(ShipParameters p)
        {
            return new Vector3(0f, 0f, -GetOrbitalSaucerRadius(p));
        }

        private static IList<ModuleGeometryPart> BuildOrbitalHaloSupports(ShipParameters p, ShipBuildContext context)
        {
            float radius = GetOrbitalSaucerRadius(p);
            float haloRadius = GetOrbitalHaloMajorRadius(p);
            float startX = radius * 0.70f;
            float startRadial = radius * 0.94f;
            float startZ = -Mathf.Sqrt(Mathf.Max(0.0001f,
                startRadial * startRadial - startX * startX));
            float halfThickness = Mathf.Max(0.16f, p.HullHeight * 0.24f);
            float startY = GetOrbitalSaucerTopHeight(startRadial, radius, halfThickness) - 0.02f;
            float endX = startX;
            float endY = Mathf.Sqrt(Mathf.Max(0.0001f, haloRadius * haloRadius - endX * endX));
            float haloZ = -radius;
            float halfSection = Mathf.Max(0.045f, p.ArmorThickness * 0.42f);
            Profile2D section = ProfileLibrary.BeveledOctagon(halfSection, halfSection,
                halfSection * 0.28f);
            List<ModuleGeometryPart> result = new List<ModuleGeometryPart>(2);
            try
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 start = new Vector3(side * startX, startY, startZ);
                    Vector3 end = new Vector3(side * endX, endY, haloZ);
                    List<Vector3> path = new List<Vector3>(4)
                    {
                        start,
                        Vector3.Lerp(start, end, 0.28f),
                        Vector3.Lerp(start, end, 0.72f),
                        end
                    };
                    List<CadSweepStation> stations = CadPathSweep.SampleCatmullRom(path, 3,
                        t => new Vector2(1f - 0.08f * t, 1f - 0.08f * t));
                    string partId = side < 0 ? "Core_OrbitalHaloSupport_Left" : "Core_OrbitalHaloSupport_Right";
                    ModuleGeometryPart support = CadPathSweep.BuildPart(partId, section, stations,
                        Vector3.forward, true, true,
                        new List<Material>(ModuleGeometryUtility.ResolvePartMaterialMap(context, partId)));
                    TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(support.Topology, true);
                    if (!report.IsValid || report.BoundaryEdgeCount != 0)
                    {
                        support.Dispose();
                        throw new InvalidOperationException(partId + " is not a closed topology manifold: " + report.ToSummary());
                    }
                    result.Add(support);
                }
                return result.AsReadOnly();
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(result);
                throw;
            }
        }

        private void BuildArchitectureSections(ShipParameters p, out List<CadLoftSection> sections, out CadLoftOptions options)
        {
            HullFormEnvelope envelope = new HullFormEnvelope(p, architecture);
            sections = new List<CadLoftSection>(envelope.LoftSections);
            options = envelope.CreateLoftOptions();
        }

        private static Profile2D NormalizeLoftProfile(Profile2D source, string profileId)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            List<Vector2> points = new List<Vector2>(32);
            IReadOnlyList<Vector2> sourcePoints = source.Points;
            // The terminal contract uses an 8-corner chamfered polygon. Add one point at
            // the midpoint of each edge: this raises loft density to 16 without changing
            // the exact mating contour or moving any interface vertex.
            if (sourcePoints.Count == 8)
            {
                for (int i = 0; i < sourcePoints.Count; i++)
                {
                    Vector2 a = sourcePoints[i];
                    Vector2 b = sourcePoints[(i + 1) % sourcePoints.Count];
                    points.Add(a);
                    points.Add((a + b) * 0.5f);
                }
            }
            else
            {
                points.AddRange(sourcePoints);
            }
            if (Profile2D.CalculateSignedArea(points) < 0f) points.Reverse();

            // Use the bottom-centre point as the shared profile seam. Superellipse and
            // expanded bulkhead sections then keep corresponding vertices aligned along Z.
            int start = 0;
            float lowestY = float.PositiveInfinity;
            for (int i = 0; i < points.Count; i++) lowestY = Mathf.Min(lowestY, points[i].y);
            float bestCenterDistance = float.PositiveInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].y > lowestY + Mathf.Max(0.0001f, Mathf.Abs(lowestY) * 0.0001f)) continue;
                float distance = Mathf.Abs(points[i].x);
                if (distance < bestCenterDistance) { bestCenterDistance = distance; start = i; }
            }
            if (start != 0)
            {
                List<Vector2> rotated = new List<Vector2>(points.Count);
                for (int i = 0; i < points.Count; i++) rotated.Add(points[(start + i) % points.Count]);
                points = rotated;
            }
            return Profile2D.Create(profileId, ProfileKind.ChamferedTrapezoid, points);
        }

        private static Profile2D MakeSuperSection(float halfWidth, float halfHeight, float squareness, string profileId)
        {
            Profile2D raw = ProfileLibraryEx.SuperEllipse(halfWidth, halfHeight, squareness, 16, profileId + ".raw");
            return NormalizeLoftProfile(raw, profileId);
        }

        private static IList<ModuleGeometryPart> BuildTwinBoomParts(ShipParameters p, ShipBuildContext context)
        {
            List<ModuleGeometryPart> result = new List<ModuleGeometryPart>(2);
            float centerX = HullFormEnvelope.GetTwinBoomCentreX(p);
            List<CadLoftSection> sections = HullFormEnvelope.GetTwinBoomSections(p);
            try
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    string partId = "Core_TwinBoom_" + (side < 0 ? "Left" : "Right");
                    ModuleGeometryPart centered = CadLoft.BuildPart(partId, sections,
                        HullFormEnvelope.CreateTwinBoomOptions(),
                        ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, partId));
                    try
                    {
                        ModuleGeometryPart translated = ModuleGeometryUtility.TransformPart(centered,
                            Matrix4x4.Translate(Vector3.right * (side * centerX)));
                        result.Add(translated);
                    }
                    finally { centered.Dispose(); }
                }
                return result.AsReadOnly();
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(result);
                throw;
            }
        }

        private static ModuleGeometryPart BuildTwinBoomBridgePart(ShipParameters p, ShipBuildContext context)
        {
            const string partId = "Core_TwinBoom_FullWidthCrossBridge";
            ModuleGeometryPart part = CadLoft.BuildPart(partId,
                HullFormEnvelope.GetTwinBoomCrossBridgeSections(p),
                HullFormEnvelope.CreateTwinBoomBridgeOptions(),
                ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, partId));
            TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(part.Topology, true);
            if (!report.IsValid || report.BoundaryEdgeCount != 0)
            {
                part.Dispose();
                throw new InvalidOperationException("Full-width twin-boom cross bridge is not a closed Half-Edge manifold: " + report.ToSummary());
            }
            return part;
        }

        public static Profile2D CreateFrontProfile(ShipParameters parameters)
        {
            return CreateFrontProfile(parameters, CoreArchitecture.LegacyKestrel);
        }

        public static Profile2D CreateRearProfile(ShipParameters parameters)
        {
            return CreateRearProfile(parameters, CoreArchitecture.LegacyKestrel);
        }

        public static Profile2D CreateFrontProfile(ShipParameters parameters, CoreArchitecture coreArchitecture)
        {
            return HullFormEnvelope.CreateFrontProfile(parameters, coreArchitecture);
        }

        public static Profile2D CreateRearProfile(ShipParameters parameters, CoreArchitecture coreArchitecture)
        {
            return HullFormEnvelope.CreateRearProfile(parameters, coreArchitecture);
        }

        public static CoreArchitecture GetArchitecture(ShipBlueprintV6 blueprint)
        {
            if (blueprint == null || blueprint.Root == null) return CoreArchitecture.LegacyKestrel;
            Stack<ShipBlueprintNode> pending = new Stack<ShipBlueprintNode>();
            pending.Push(blueprint.Root);
            while (pending.Count > 0)
            {
                ShipBlueprintNode node = pending.Pop();
                if (node.Role == ShipBlueprintNodeRole.CoreChassis) return GetArchitecture(node.ModuleId);
                for (int i = 0; i < node.Children.Count; i++) pending.Push(node.Children[i]);
            }
            return CoreArchitecture.LegacyKestrel;
        }

        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                throw new ArgumentNullException(nameof(context), "A valid build context and DNA are required.");
            return context.Blueprint.DNA.Parameters;
        }


        internal static Profile2D ScaleProfile(Profile2D source, float scaleX, float scaleY)
        {
            List<Vector2> points = new List<Vector2>(source.Count);
            for (int i = 0; i < source.Count; i++)
                points.Add(new Vector2(source.Points[i].x * scaleX, source.Points[i].y * scaleY));
            return Profile2D.Create(source.ProfileId, source.Kind, points);
        }

        /// <summary>
        /// Builds conservative but shape-following clearance sections for the axisymmetric
        /// saucer hull. Radial/angular cells follow the same upper/lower profile used by
        /// BuildOrbitalSaucerCore instead of treating the complete disk as a solid cuboid.
        /// </summary>
        private static List<Bounds> CalculateOrbitalSaucerClearanceVolumes(
            ShipParameters p, out List<Matrix4x4> localTransforms)
        {
            float radius = GetOrbitalSaucerRadius(p);
            float halfThickness = Mathf.Max(0.16f, p.HullHeight * 0.24f);
            float margin = Mathf.Max(0.002f, p.ArmorThickness * 0.35f);
            float outerRadius = radius + margin;
            const int angularSegments = 24;

            // These stations match the radial profile passed to CadRevolveBuilder.
            // Subdivision is denser where the radial hull profile changes thickness quickly.
            float[] radialStations =
            {
                0f, 0.36f, 0.50f, 0.56f, 0.78f, 0.94f, 0.96f, 1f,
                outerRadius / radius
            };
            int[] radialSubdivisions = { 1, 2, 1, 6, 8, 1, 4, 1 };

            List<Bounds> volumes = new List<Bounds>(600);
            localTransforms = new List<Matrix4x4>(600);
            float halfAngle = Mathf.PI / angularSegments;

            for (int band = 0; band < radialStations.Length - 1; band++)
            {
                float bandStart = radialStations[band] * radius;
                float bandEnd = radialStations[band + 1] * radius;
                int subdivisions = radialSubdivisions[band];
                if (bandEnd - bandStart <= 0.0001f) continue;

                for (int radialIndex = 0; radialIndex < subdivisions; radialIndex++)
                {
                    float r0 = Mathf.Lerp(bandStart, bandEnd, radialIndex / (float)subdivisions);
                    float r1 = Mathf.Lerp(bandStart, bandEnd, (radialIndex + 1) / (float)subdivisions);
                    if (r1 - r0 <= 0.0001f) continue;

                    float profileRadius = Mathf.Min(r0 * Mathf.Cos(halfAngle), radius);
                    float top = GetOrbitalSaucerTopHeight(profileRadius, radius, halfThickness) + margin;
                    float bottom = GetOrbitalSaucerBottomHeight(profileRadius, radius, halfThickness) - margin;
                    float ySize = Mathf.Max(0.001f, top - bottom);
                    float yCenter = (top + bottom) * 0.5f;

                    // The OBB's local X axis is radial, Y is vertical, and Z is tangential.
                    // This tightly encloses each annular sector without an AABB corner reaching
                    // far outside the radial band and inventing solid material near the rim.
                    float radialMin = r0 * Mathf.Cos(halfAngle);
                    float radialMax = r1;
                    float radialSize = Mathf.Max(0.001f, radialMax - radialMin + 0.002f);
                    float radialCenter = (radialMax + radialMin) * 0.5f;
                    float tangentialSize = Mathf.Max(0.001f,
                        2f * r1 * Mathf.Sin(halfAngle) + 0.002f);

                    for (int segment = 0; segment < angularSegments; segment++)
                    {
                        float centerAngle = (segment + 0.5f) * (Mathf.PI * 2f / angularSegments);
                        Bounds section = new Bounds(
                            new Vector3(radialCenter, yCenter, 0f),
                            new Vector3(radialSize, ySize, tangentialSize));
                        Matrix4x4 sectionTransform = Matrix4x4.TRS(Vector3.zero,
                            Quaternion.Euler(0f, -centerAngle * Mathf.Rad2Deg, 0f),
                            Vector3.one);
                        volumes.Add(section);
                        localTransforms.Add(sectionTransform);
                    }
                }
            }

            if (volumes.Count == 0)
            {
                volumes.Add(new Bounds(Vector3.zero,
                    new Vector3(outerRadius * 2f, (halfThickness + margin) * 2f, outerRadius * 2f)));
                localTransforms.Add(Matrix4x4.identity);
            }

            // Add narrow oriented boxes around the two CAD support struts so the broad phase
            // represents the same connected geometry as BuildOrbitalHaloSupports().
            float supportX = radius * 0.70f;
            float supportStartRadius = radius * 0.94f;
            float supportZ = -Mathf.Sqrt(Mathf.Max(0.0001f,
                supportStartRadius * supportStartRadius - supportX * supportX));
            float supportY = GetOrbitalSaucerTopHeight(supportStartRadius, radius, halfThickness) - 0.02f;
            float haloRadius = GetOrbitalHaloMajorRadius(p);
            float endY = Mathf.Sqrt(Mathf.Max(0.0001f, haloRadius * haloRadius - supportX * supportX));
            float supportHalf = Mathf.Max(0.045f, p.ArmorThickness * 0.42f);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 start = new Vector3(side * supportX, supportY, supportZ);
                Vector3 end = new Vector3(side * supportX, endY, -radius);
                Vector3 direction = end - start;
                Vector3 center = (start + end) * 0.5f;
                Bounds supportBounds = new Bounds(Vector3.zero,
                    new Vector3(supportHalf * 2.25f, supportHalf * 2.25f, direction.magnitude + supportHalf * 2f));
                Matrix4x4 supportTransform = Matrix4x4.TRS(center,
                    Quaternion.LookRotation(direction.normalized, Vector3.forward), Vector3.one);
                volumes.Add(supportBounds);
                localTransforms.Add(supportTransform);
            }
            return volumes;
        }

        internal static float GetOrbitalSaucerTopHeight(float radialDistance,
            float radius, float halfThickness)
        {
            // Exact positive-Y envelope after the +90 degree X-axis topology transform. CadRevolveBuilder's
            // lower radial contour becomes the positive-Y side of the ship-space disc.
            float t = Mathf.Clamp01(radialDistance / Mathf.Max(0.001f, radius));
            if (t <= 0.36f) return halfThickness;
            if (t <= 0.56f) return Mathf.Lerp(halfThickness, halfThickness * 0.90f, (t - 0.36f) / 0.20f);
            if (t <= 0.78f) return Mathf.Lerp(halfThickness * 0.90f, halfThickness * 0.62f, (t - 0.56f) / 0.22f);
            if (t <= 0.94f) return Mathf.Lerp(halfThickness * 0.62f, halfThickness * 0.20f, (t - 0.78f) / 0.16f);
            return Mathf.Lerp(halfThickness * 0.20f, halfThickness * 0.04f, (t - 0.94f) / 0.06f);
        }

        private static float GetOrbitalSaucerBottomHeight(float radialDistance,
            float radius, float halfThickness)
        {
            // Exact negative-Y envelope after the profile is rotated into ship space.
            float t = Mathf.Clamp01(radialDistance / Mathf.Max(0.001f, radius));
            if (t <= 0.36f) return -halfThickness;
            if (t <= 0.50f) return Mathf.Lerp(-halfThickness, -halfThickness * 0.90f, (t - 0.36f) / 0.14f);
            if (t <= 0.78f) return Mathf.Lerp(-halfThickness * 0.90f, -halfThickness * 0.62f, (t - 0.50f) / 0.28f);
            if (t <= 0.96f) return Mathf.Lerp(-halfThickness * 0.62f, -halfThickness * 0.22f, (t - 0.78f) / 0.18f);
            return Mathf.Lerp(-halfThickness * 0.22f, -halfThickness * 0.04f, (t - 0.96f) / 0.04f);
        }

        private static Bounds AggregateTransformedBounds(IList<Bounds> volumes,
            IList<Matrix4x4> localTransforms)
        {
            if (volumes == null || volumes.Count == 0)
                return new Bounds(Vector3.zero, Vector3.zero);
            Bounds aggregate = AssemblyMath.TransformBounds(volumes[0],
                localTransforms == null || localTransforms.Count == 0 ? Matrix4x4.identity : localTransforms[0]);
            for (int i = 1; i < volumes.Count; i++)
            {
                Matrix4x4 localTransform = localTransforms == null ||
                    i >= localTransforms.Count ? Matrix4x4.identity : localTransforms[i];
                aggregate.Encapsulate(AssemblyMath.TransformBounds(volumes[i], localTransform));
            }
            return aggregate;
        }

        /// <summary>Canonical conservative lateral envelope shared by bounds and every side socket.</summary>
        internal static float GetEnvelopeHalfWidth(ShipParameters p, CoreArchitecture architecture)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            HullFormEnvelope envelope = new HullFormEnvelope(p, architecture);
            return envelope.GetMaximumHalfWidth() + p.ArmorThickness * .40f;
        }

        private static Bounds CalculateLocalBounds(ShipParameters p, CoreArchitecture architecture = CoreArchitecture.LegacyKestrel)
        {
            if (architecture == CoreArchitecture.OrbitalSaucer)
            {
                List<Matrix4x4> transforms;
                List<Bounds> volumes = CalculateOrbitalSaucerClearanceVolumes(p, out transforms);
                return AggregateTransformedBounds(volumes, transforms);
            }
            HullFormEnvelope envelope = new HullFormEnvelope(p, architecture);
            return envelope.CalculateClearanceBounds(p.ArmorThickness * 0.40f,
                p.ArmorThickness, 0.002f, 4);
        }

        private static ModuleGeometryPart BuildDorsalSpinePart(ShipParameters p, CoreArchitecture architecture,
            float cockpitRailT, ShipBuildContext context)
        {
            float halfWidth = p.HullWidth * 0.5f;
            float halfHeight = p.HullHeight * 0.5f;
            float thickness = Mathf.Max(0.035f, p.ArmorThickness * 0.72f);
            float spineHalfWidth = Mathf.Min(halfWidth * 0.17f, halfWidth * 0.73f * 0.72f);
            Profile2D baseSpine = ProfileLibrary.ChamferedTrapezoid(
                spineHalfWidth, spineHalfWidth * 0.78f, thickness, thickness * 0.25f);
            List<CadLoftSection> sections = new List<CadLoftSection>();
            Bounds cockpitKeepOut = CoreKeepOutLayout.GetCockpitZone(p, architecture, cockpitRailT);
            float frontFlangeStart = p.HullLength * 0.5f - Mathf.Max(p.ArmorThickness * 2f, 0.08f);
            float spineStart = cockpitKeepOut.max.z + 0.045f;
            float spineEnd = frontFlangeStart - 0.045f;
            if (spineEnd - spineStart < Mathf.Max(0.18f, p.HullLength * 0.035f)) return null;
            float[] z = { spineStart, Mathf.Lerp(spineStart, spineEnd, 0.32f),
                Mathf.Lerp(spineStart, spineEnd, 0.72f), spineEnd };
            float[] widthScale = { 0.38f, 0.92f, 1f, 0.42f };
            float[] topScale = { 0.80f, 0.91f, 0.96f, 0.88f };
            for (int i = 0; i < z.Length; i++)
            {
                float centerY = halfHeight * topScale[i] - p.ArmorThickness * 0.12f;
                List<Vector2> points = new List<Vector2>(baseSpine.Count);
                for (int j = 0; j < baseSpine.Count; j++)
                    points.Add(new Vector2(baseSpine.Points[j].x * widthScale[i],
                        baseSpine.Points[j].y + centerY));
                Profile2D section = Profile2D.Create(SpineProfileId, ProfileKind.ChamferedTrapezoid, points);
                sections.Add(new CadLoftSection(z[i], section));
            }
            const string partId = "CoreChassis_DorsalSpine";
            return CadLoft.BuildPart(partId, sections, new CadLoftOptions
            {
                closeEnds = true,
                closeStartCap = true,
                closeEndCap = true,
                subdivisionsPerSegment = 1
            }, ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, partId));
        }
    }
}
