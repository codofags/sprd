using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum SidePodVariant
    {
        RamAirIntake,
        ArmoredFuelPod,
        TurbineNacelle
    }

    public enum SidePodSide
    {
        Left,
        Right
    }

    /// <summary>Side-mounted nacelle; after mating, intake direction is aligned to ship-forward (+Z) on both sides.</summary>
    public sealed class SidePodAssembly : IShipModule
    {
        public const string CoreCompatibilityKey = "socket.core-side-intake.v1";
        internal const float CoreClearanceMinimum = 0.025f;
        internal static float GetMountStationZ(ShipParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            // The side-socket frame reverses the local mount normal; the built nacelle
            // extends ship-forward (+Z) from this rear-side root station.
            return -parameters.HullLength * 0.12f;
        }

        private readonly SidePodVariant variant;
        private readonly SidePodSide side;

        public string ModuleId { get { return "side-pod." + Token(variant) + "." + side.ToString().ToLowerInvariant() + ".v1"; } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.SidePod; } }
        public SidePodVariant Variant { get { return variant; } }
        public SidePodSide Side { get { return side; } }

        public SidePodAssembly(SidePodVariant variant, SidePodSide side)
        {
            if (!Enum.IsDefined(typeof(SidePodVariant), variant)) throw new ArgumentOutOfRangeException(nameof(variant));
            if (!Enum.IsDefined(typeof(SidePodSide), side)) throw new ArgumentOutOfRangeException(nameof(side));
            this.variant = variant;
            this.side = side;
        }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            ShipParameters p = GetParameters(context);
            float width, height, length;
            ResolveFittedDimensions(context, p, out width, out height, out length);
            ShipLayoutSeedHandles layoutHandles = ShipLayoutBudget.GetHandlesForBlueprint(context.Blueprint);
            LayoutNodeSlot plannedPod = context.GetLayoutSlot(side == SidePodSide.Right ? "right-side-pod" : "left-side-pod");
            float podZ = plannedPod == null
                ? ShipLayoutBudget.GetSidePodRootStation(p, layoutHandles.SidePodRailT)
                : plannedPod.SocketFrame.Position.z;
            CoreArchitecture coreArchitecture = GetCoreArchitecture(context.Blueprint);
            HullFormEnvelope envelope = new HullFormEnvelope(p, coreArchitecture);
            float rootWallX = envelope.GetSideWallX(podZ, 0f);
            ShipMountSlot root = new ShipMountSlot("side-pod-root", MountSlotType.SidePodRoot,
                CoreCompatibilityKey,
                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
            float direction = side == SidePodSide.Right ? 1f : -1f;
            List<Bounds> sections = new List<Bounds>();
            for (int i = 0; i < 3; i++)
            {
                float segmentLength = length / 3f;
                float localX = direction * (i + 0.5f) * segmentLength;
                float minimumOffset = float.PositiveInfinity;
                float maximumOffset = float.NegativeInfinity;
                for (int longitudinal = 0; longitudinal <= 4; longitudinal++)
                for (int vertical = 0; vertical <= 4; vertical++)
                {
                    float sampleZ = podZ + (i + (longitudinal / 4f)) * segmentLength;
                    float sampleY = Mathf.Lerp(-height * .5f, height * .5f, vertical / 4f);
                    float offset = rootWallX - envelope.GetSideWallX(sampleZ, sampleY);
                    minimumOffset = Mathf.Min(minimumOffset, offset);
                    maximumOffset = Mathf.Max(maximumOffset, offset);
                }
                float offsetCentre = (minimumOffset + maximumOffset) * .5f;
                float paddedWidth = width + 0.02f + maximumOffset - minimumOffset;
                sections.Add(new Bounds(new Vector3(localX, 0f, offsetCentre),
                    new Vector3(segmentLength + 0.015f, height + 0.02f, paddedWidth)));
            }
            Bounds bounds = sections[0];
            for (int i = 1; i < sections.Count; i++) bounds.Encapsulate(sections[i]);
            List<ShipMountSlot> provided = new List<ShipMountSlot>();
            if (ShipLayoutBudget.GetSidePodWingLayoutMode(coreArchitecture, true) == SidePodWingLayoutMode.ShoulderPod)
            {
                float embed = Mathf.Clamp(Mathf.Max(.025f, p.ArmorThickness * .35f), .025f, .04f);
                Vector3 outerSeat = new Vector3(0f, 0f, width * .5f - embed);
                SocketFrame outerWingFrame = SocketFrame.FromForward(outerSeat, Vector3.back, Vector3.up);
                Bounds seam = new Bounds(outerSeat,
                    new Vector3(Mathf.Max(.35f, p.WingRootChord * 1.45f),
                        Mathf.Max(.16f, height * .85f), embed + .05f));
                LayoutNodeSlot plannedWing = context.GetLayoutSlot(side == SidePodSide.Right ? "right-wing" : "left-wing");
                if (plannedWing != null && string.Equals(plannedWing.ParentNodeId,
                    side == SidePodSide.Right ? "right-side-pod" : "left-side-pod", StringComparison.Ordinal))
                {
                    // Stage 2 owns this transform. Stage 4 must reuse it verbatim instead of
                    // reconstructing the outer socket from a selected SidePod variant.
                    outerWingFrame = plannedWing.SocketFrame;
                    if (plannedWing.MountEmbedZone.size.sqrMagnitude > 0.0000001f)
                        seam = plannedWing.MountEmbedZone;
                }
                provided.Add(new ShipMountSlot("outer-wing-mount", MountSlotType.WingRoot,
                    WingAssembly.WingRootCompatibilityKey, outerWingFrame, null, null, seam));
            }
            return new ModuleMountContract(ModuleId, NodeType, root, provided, bounds, sections);
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                errors.Add("Side pod requires a valid ShipBuildContext and ShipDNA.");
            if (!Enum.IsDefined(typeof(SidePodVariant), variant)) errors.Add("Unknown side-pod variant.");
            if (!Enum.IsDefined(typeof(SidePodSide), side)) errors.Add("Unknown side-pod side.");
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));
            ShipParameters p = context.Blueprint.DNA.Parameters;
            float width, height, length;
            ResolveFittedDimensions(context, p, out width, out height, out length);
            float halfW = width * 0.5f;
            float halfH = height * 0.5f;
            Profile2D root = CreatePodProfile(halfW, halfH);
            float[] positions = { -length, -length * 0.76f, -length * 0.28f, 0f };
            float[] scales = ResolveScales();
            List<Profile2D> profiles = new List<Profile2D>(positions.Length);
            for (int i = 0; i < positions.Length; i++)
                profiles.Add(ModuleGeometryUtility.ScaleProfile(root, scales[i], scales[i]));

            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            float podYaw = side == SidePodSide.Right ? -90f : 90f;
            ShipLayoutSeedHandles layoutHandles = ShipLayoutBudget.GetHandlesForBlueprint(context.Blueprint);
            LayoutNodeSlot plannedPod = context.GetLayoutSlot(side == SidePodSide.Right ? "right-side-pod" : "left-side-pod");
            float podZ = plannedPod == null
                ? ShipLayoutBudget.GetSidePodRootStation(p, layoutHandles.SidePodRailT)
                : plannedPod.SocketFrame.Position.z;
            HullFormEnvelope envelope = new HullFormEnvelope(p, GetCoreArchitecture(context.Blueprint));
            float rootWallX = envelope.GetSideWallX(podZ, 0f);
            float longitudinalSign = side == SidePodSide.Right ? 1f : -1f;
            try
            {
                string shellId = "SidePod_Shell_" + Token(variant) + "_" + side;
                ModuleGeometryPart shellSource = ModuleGeometryUtility.BuildLoftPart(
                    shellId, positions, profiles, true, true, context);
                parts.Add(ConformPart(shellSource, Vector3.zero, podYaw,
                    envelope, podZ, rootWallX, longitudinalSign));

                float lipDepth = Mathf.Min(Mathf.Max(p.ArmorThickness * 0.75f, length * 0.035f), length * 0.12f);
                Profile2D lipProfile = ModuleGeometryUtility.ScaleProfile(root, 0.82f, 0.82f);
                string lipId = "SidePod_IntakeLip_" + side;
                ModuleGeometryPart lipSource = ModuleGeometryUtility.BuildBeveledPrismPart(
                    lipId, lipProfile, lipDepth, Mathf.Min(halfW, halfH) * 0.10f,
                    lipDepth * 0.18f, context);
                parts.Add(ConformPart(lipSource, new Vector3(0f, 0f, -length * 0.88f), podYaw,
                    envelope, podZ, rootWallX, longitudinalSign));

                if (variant == SidePodVariant.RamAirIntake || variant == SidePodVariant.TurbineNacelle)
                {
                    float louverWidth = width * 0.30f;
                    float louverHeight = Mathf.Max(p.ArmorThickness * 0.16f, height * 0.045f);
                    Profile2D louverProfile = ProfileLibrary.BeveledOctagon(louverWidth * 0.5f,
                        louverHeight * 0.5f, louverHeight * 0.18f);
                    for (int i = -1; i <= 1; i++)
                    {
                        string louverId = "SidePod_IntakeLouver_" + i + "_" + side;
                        ModuleGeometryPart louverSource = ModuleGeometryUtility.BuildBeveledPrismPart(
                            louverId, louverProfile, lipDepth * 0.35f,
                            louverHeight * 0.12f, lipDepth * 0.08f, context);
                        parts.Add(ConformPart(louverSource,
                            new Vector3(0f, i * height * 0.15f, -length * 0.90f), podYaw,
                            envelope, podZ, rootWallX, longitudinalSign));
                    }
                }

                Bounds bounds = ModuleGeometryUtility.CalculateTopologyBounds(parts);
                return ModuleGeometryUtility.CreateTopologyBuildResult(ModuleId, parts, bounds,
                    new[]
                    {
                        "Side pod is a native Half-Edge longitudinal CAD nacelle; its intake faces ship-forward (+Z) on both sides.",
                        "Loft, bevelled intake lip and louver solids remain canonical topology through side-socket rotation and hull-sidewall conformance.",
                        "The non-affine hull-sidewall conform preserves stable topology IDs and material/attribute sidecars; no Unity Mesh is created during module authoring.",
                        "Left/right geometry is mirrored by frame-aware rotation, never by negative Transform scale."
                    });
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
        }

        private static ModuleGeometryPart ConformPart(ModuleGeometryPart source, Vector3 localTranslation,
            float yawDegrees, HullFormEnvelope envelope, float rootZ, float rootWallX, float longitudinalSign)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (envelope == null) throw new ArgumentNullException(nameof(envelope));
            Quaternion rotation = Quaternion.AngleAxis(yawDegrees, Vector3.up);
            try
            {
                return ModuleGeometryUtility.MapPartPositions(source, point =>
                {
                    Vector3 mapped = rotation * (point + localTranslation);
                    float shipZ = rootZ + longitudinalSign * mapped.x;
                    float localOffset = rootWallX - envelope.GetSideWallX(shipZ, mapped.y);
                    mapped.z += localOffset;
                    return mapped;
                });
            }
            finally
            {
                // The replacement owns a rebuilt topology and copied material/attribute maps.
                // The source had no Unity render cache, but dispose it consistently on success/failure.
                source.Dispose();
            }
        }

        private static CoreArchitecture GetCoreArchitecture(ShipBlueprintV6 blueprint)
        {
            if (blueprint == null || blueprint.Root == null) return CoreArchitecture.LegacyKestrel;
            Stack<ShipBlueprintNode> pending = new Stack<ShipBlueprintNode>();
            pending.Push(blueprint.Root);
            while (pending.Count > 0)
            {
                ShipBlueprintNode node = pending.Pop();
                if (node.Role == ShipBlueprintNodeRole.CoreChassis)
                    return CoreChassisModule.GetArchitecture(node.ModuleId);
                for (int i = 0; i < node.Children.Count; i++) pending.Push(node.Children[i]);
            }
            return CoreArchitecture.LegacyKestrel;
        }

        internal static float GetLateralHalfExtent(ShipParameters parameters, SidePodVariant variant)
        {
            float width, height, length;
            ResolveDimensions(parameters, variant, out width, out height, out length);
            return width * .5f + .01f;
        }

        internal static void GetInstalledDimensions(ShipParameters parameters, ShipBlueprintV6 blueprint,
            out float width, out float height, out float length)
        {
            SidePodVariant installed = SidePodVariant.ArmoredFuelPod;
            if (blueprint != null && blueprint.Root != null)
            {
                Stack<ShipBlueprintNode> pending = new Stack<ShipBlueprintNode>();
                pending.Push(blueprint.Root);
                while (pending.Count > 0)
                {
                    ShipBlueprintNode node = pending.Pop();
                    if (node.Role == ShipBlueprintNodeRole.SidePod && !string.IsNullOrEmpty(node.ModuleId) &&
                        node.ModuleId != ShipGrammarResolver.NoneModuleId)
                    {
                        string id = node.ModuleId.ToLowerInvariant();
                        if (id.Contains("ram-air-intake")) installed = SidePodVariant.RamAirIntake;
                        else if (id.Contains("turbine-nacelle")) installed = SidePodVariant.TurbineNacelle;
                        else installed = SidePodVariant.ArmoredFuelPod;
                        break;
                    }
                    for (int i = 0; i < node.Children.Count; i++) pending.Push(node.Children[i]);
                }
            }
            ResolveDimensions(parameters, installed, out width, out height, out length);
        }

        private Profile2D CreatePodProfile(float halfWidth, float halfHeight)
        {
            switch (variant)
            {
                case SidePodVariant.RamAirIntake:
                    return ProfileLibrary.DShape(halfWidth, halfHeight, 6);
                case SidePodVariant.ArmoredFuelPod:
                    return ProfileLibrary.ChamferedTrapezoid(halfWidth, halfWidth * 0.82f,
                        halfHeight, Mathf.Min(halfWidth, halfHeight) * 0.22f);
                case SidePodVariant.TurbineNacelle:
                    return ProfileLibrary.StealthHex(halfWidth, halfHeight, 0.58f);
                default:
                    return ProfileLibrary.BeveledOctagon(halfWidth, halfHeight,
                        Mathf.Min(halfWidth, halfHeight) * 0.25f);
            }
        }

        private float[] ResolveScales()
        {
            switch (variant)
            {
                case SidePodVariant.RamAirIntake: return new[] { 0.58f, 0.92f, 1f, 0.88f };
                case SidePodVariant.ArmoredFuelPod: return new[] { 0.72f, 1f, 0.98f, 0.80f };
                case SidePodVariant.TurbineNacelle: return new[] { 0.50f, 0.84f, 1f, 0.96f };
                default: return new[] { 0.58f, 0.92f, 1f, 0.88f };
            }
        }

        /// <summary>
        /// Maximum X half-extent after the pod is mated to its Core SideIntake socket.
        /// The armored fuel pod is the widest supported interchangeable variant.
        /// Core uses this when placing the shared left/right socket so every variant clears
        /// the conservative Core envelope without weakening AssemblyValidator.
        /// </summary>
        internal static float GetMaximumLateralHalfExtent(ShipParameters parameters)
        {
            return ShipLayoutBudget.GetMaximumSidePodHalfWidth(parameters);
        }

        internal static float GetMaximumLongitudinalLength(ShipParameters parameters)
        {
            return ShipLayoutBudget.GetMaximumSidePodLength(parameters);
        }

        internal static float GetMaximumVerticalHalfExtent(ShipParameters parameters)
        {
            return ShipLayoutBudget.GetMaximumSidePodHalfHeight(parameters);
        }

        private static float ResolveClampedDimension(float value, float minimum, float maximum)
        {
            maximum = Mathf.Max(minimum, maximum);
            return Mathf.Clamp(value, minimum, maximum);
        }

        private void ResolveFittedDimensions(ShipBuildContext context, ShipParameters p,
            out float width, out float height, out float length)
        {
            ResolveDimensions(p, out width, out height, out length);
            if (context == null) return;
            string id = side == SidePodSide.Right ? "right-side-pod" : "left-side-pod";
            NodeFittedParameters fitted = context.GetFittedParameters(id);
            if (fitted == null) return;
            // All side-pod variants are fitted to the common Stage-2 envelope. This keeps
            // their Core and outer-wing sockets invariant when Stage 3 changes the variant.
            width = fitted.MaxWidth;
            height = fitted.MaxHeight;
            length = fitted.MaxLength;
        }

        private void ResolveDimensions(ShipParameters p, out float width, out float height, out float length)
        {
            ResolveDimensions(p, variant, out width, out height, out length);
        }

        private static void ResolveDimensions(ShipParameters p, SidePodVariant variant,
            out float width, out float height, out float length)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            float variantScale = GetVariantScale(variant);
            width = ResolveClampedDimension(p.HullLength * 0.16f * variantScale, 0.24f, p.HullLength * 0.20f);
            height = ResolveClampedDimension(p.HullHeight * 0.32f * variantScale, 0.18f, p.HullHeight * 0.42f);
            length = ResolveClampedDimension(p.HullLength * 0.36f * variantScale, 0.55f, p.HullLength * 0.46f);
        }

        private static float GetVariantScale(SidePodVariant value)
        {
            switch (value)
            {
                case SidePodVariant.ArmoredFuelPod: return 1.12f;
                case SidePodVariant.TurbineNacelle: return 0.94f;
                default: return 1f;
            }
        }

        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                throw new ArgumentNullException(nameof(context));
            return context.Blueprint.DNA.Parameters;
        }

        private static string Token(SidePodVariant value)
        {
            switch (value)
            {
                case SidePodVariant.RamAirIntake: return "ram-air-intake";
                case SidePodVariant.ArmoredFuelPod: return "armored-fuel";
                case SidePodVariant.TurbineNacelle: return "turbine-nacelle";
                default: return "unknown";
            }
        }
    }
}
