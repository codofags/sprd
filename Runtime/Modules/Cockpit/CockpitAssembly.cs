using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum CockpitVariant
    {
        IntegratedKestrelDome,
        FighterBubbleCanopy,
        ArmoredSlitVisor
    }

    /// <summary>
    /// CAD cockpit module mounted on the core cockpit deck. Local -Z extends away from the deck;
    /// after socket mating this becomes ship +Y. Local +Y remains aligned with ship +Z.
    /// </summary>
    public sealed class CockpitAssembly : IShipModule
    {
        public const string CoreCompatibilityKey = "socket.core-cockpit.deck.v1";

        private readonly CockpitVariant variant;

        public string ModuleId { get { return "cockpit." + Token(variant) + ".v1"; } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.Cockpit; } }
        public CockpitVariant Variant { get { return variant; } }

        public CockpitAssembly(CockpitVariant variant)
        {
            if (!Enum.IsDefined(typeof(CockpitVariant), variant))
                throw new ArgumentOutOfRangeException(nameof(variant));
            this.variant = variant;
        }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            ShipParameters p = GetParameters(context);
            float width, length, height;
            ResolveFittedDimensions(context, p, out width, out length, out height);
            ShipMountSlot root = new ShipMountSlot("cockpit-root", MountSlotType.CockpitRoot,
                CoreCompatibilityKey,
                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
            return new ModuleMountContract(ModuleId, NodeType, root, null, CalculateLocalBounds(p, width, length, height));
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null ||
                context.Blueprint.DNA.Parameters == null)
                errors.Add("Cockpit requires a valid ShipBuildContext and ShipDNA.");
            if (!Enum.IsDefined(typeof(CockpitVariant), variant)) errors.Add("Unknown cockpit variant.");
            if (errors.Count == 0)
            {
                float width, length, height;
                ResolveFittedDimensions(context, context.Blueprint.DNA.Parameters, out width, out length, out height);
                if (width <= 0.08f || length <= 0.10f || height <= 0.08f)
                    errors.Add("Cockpit dimensions are too small for a stable CAD loft.");
            }
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));

            ShipParameters p = context.Blueprint.DNA.Parameters;
            float width, length, height;
            ResolveFittedDimensions(context, p, out width, out length, out height);

            float[] positions = { -height, -height * 0.72f, -height * 0.34f, 0f };
            float[] scales = ResolveSectionScales();
            Profile2D baseProfile = ProfileLibrary.ChamferedTrapezoid(
                width * 0.50f, width * 0.39f, length * 0.50f, Mathf.Min(width, length) * 0.10f);
            List<Profile2D> profiles = new List<Profile2D>(positions.Length);
            for (int i = 0; i < positions.Length; i++)
                profiles.Add(ModuleGeometryUtility.ScaleProfile(baseProfile, scales[i], scales[i]));

            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>(3);
            try
            {
                string canopyId = "Cockpit_Canopy_" + Token(variant);
                ModuleGeometryPart canopy = ModuleGeometryUtility.BuildLoftPart(canopyId,
                    positions, profiles, true, false, context);
                TopologyValidationReport canopyReport = HalfEdgeTopologyValidator.Validate(canopy.Topology, false);
                if (!canopyReport.IsValid || canopyReport.BoundaryEdgeCount != baseProfile.Count)
                {
                    canopy.Dispose();
                    throw new InvalidOperationException("Cockpit canopy has an invalid open root boundary: " + canopyReport.ToSummary());
                }
                parts.Add(canopy);

                float interiorDepth = Mathf.Max(p.ArmorThickness * 0.55f, height * 0.045f);
                Profile2D interiorProfile = ModuleGeometryUtility.ScaleProfile(baseProfile, 0.60f, 0.60f);
                string interiorId = "Cockpit_InnerCabinVolume_" + Token(variant);
                parts.Add(ModuleGeometryUtility.BuildBeveledPrismPart(interiorId, interiorProfile,
                    interiorDepth, Mathf.Min(width, length) * 0.022f,
                    interiorDepth * 0.15f, context,
                    Matrix4x4.Translate(new Vector3(0f, 0f, -height * 0.43f))));

                float collarDepth = Mathf.Max(p.ArmorThickness * 1.25f, height * 0.055f);
                string collarId = "Cockpit_Coaming_" + Token(variant);
                parts.Add(ModuleGeometryUtility.BuildBeveledPrismPart(collarId, baseProfile,
                    collarDepth, Mathf.Min(width, length) * 0.035f,
                    collarDepth * 0.22f, context,
                    Matrix4x4.Translate(new Vector3(0f, 0f, -collarDepth * 0.5f))));

                Bounds bounds = CalculateLocalBounds(p, width, length, height);
                return ModuleGeometryUtility.CreateTopologyBuildResult(ModuleId, parts, bounds,
                    new[]
                    {
                        "Canopy is a native polygon CAD loft with one open mounting boundary and a capped crown.",
                        "The beveled coaming overlaps the canopy root; the root is positioned by CockpitDeck.",
                        "A separate inner cabin topology part provides the dark cockpit interior.",
                        "Canopy, cabin and coaming materials are palette-resolved by their stable part IDs."
                    });
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
        }

        private float[] ResolveSectionScales()
        {
            switch (variant)
            {
                case CockpitVariant.IntegratedKestrelDome: return new[] { 0.14f, 0.58f, 0.88f, 1f };
                case CockpitVariant.FighterBubbleCanopy: return new[] { 0.22f, 0.72f, 0.94f, 1f };
                case CockpitVariant.ArmoredSlitVisor: return new[] { 0.08f, 0.50f, 0.90f, 1f };
                default: return new[] { 0.14f, 0.58f, 0.88f, 1f };
            }
        }

        private void ResolveFittedDimensions(ShipBuildContext context, ShipParameters p,
            out float width, out float length, out float height)
        {
            ResolveDimensions(p, out width, out length, out height);
            NodeFittedParameters fitted = context == null ? null : context.GetFittedParameters("cockpit");
            if (fitted == null) return;
            width = Mathf.Min(width, fitted.MaxWidth);
            height = Mathf.Min(height, fitted.MaxHeight);
            length = Mathf.Min(length, fitted.MaxLength);
        }

        private Bounds CalculateLocalBounds(ShipParameters p, float width, float length, float height)
        {
            float collarDepth = Mathf.Max(p.ArmorThickness * 1.25f, height * 0.055f);
            return ModuleGeometryUtility.BoundsFromDimensions(width * 1.12f, length * 1.12f,
                height + collarDepth, new Vector3(0f, 0f, -height * 0.5f));
        }

        internal static void GetMountFootprint(ShipParameters p, string moduleId,
            out float halfWidth, out float halfLength)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            CockpitVariant selected = CockpitVariant.FighterBubbleCanopy;
            bool found = false;
            for (int i = 0; i < 3; i++)
            {
                CockpitVariant candidate = (CockpitVariant)i;
                if (string.Equals(new CockpitAssembly(candidate).ModuleId, moduleId, StringComparison.Ordinal))
                { selected = candidate; found = true; break; }
            }
            if (!found)
            {
                halfWidth = p.HullWidth * .26f;
                halfLength = p.HullLength * .115f;
                return;
            }
            float width, length, height;
            new CockpitAssembly(selected).ResolveDimensions(p, out width, out length, out height);
            halfWidth = width * .5f;
            halfLength = length * .5f;
        }

        private void ResolveDimensions(ShipParameters p, out float width, out float length, out float height)
        {
            float scale = p.CockpitScale;
            switch (variant)
            {
                case CockpitVariant.IntegratedKestrelDome:
                    width = p.HullWidth * 0.43f * scale;
                    length = p.HullLength * 0.19f * scale;
                    height = p.HullHeight * 0.30f * scale;
                    break;
                case CockpitVariant.FighterBubbleCanopy:
                    width = p.HullWidth * 0.47f * scale;
                    length = p.HullLength * 0.22f * scale;
                    height = p.HullHeight * 0.36f * scale;
                    break;
                case CockpitVariant.ArmoredSlitVisor:
                    width = p.HullWidth * 0.50f * scale;
                    length = p.HullLength * 0.17f * scale;
                    height = p.HullHeight * 0.19f * scale;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(variant));
            }
            width = Mathf.Clamp(width, 0.20f, p.HullWidth * 0.52f);
            length = Mathf.Clamp(length, 0.28f, p.HullLength * 0.23f);
            height = Mathf.Clamp(height, 0.16f, p.HullHeight * 0.42f);
        }

        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                throw new ArgumentNullException(nameof(context));
            return context.Blueprint.DNA.Parameters;
        }

        private static string Token(CockpitVariant value)
        {
            switch (value)
            {
                case CockpitVariant.IntegratedKestrelDome: return "integrated-kestrel-dome";
                case CockpitVariant.FighterBubbleCanopy: return "fighter-bubble-canopy";
                case CockpitVariant.ArmoredSlitVisor: return "armored-slit-visor";
                default: return "unknown";
            }
        }
    }
}
