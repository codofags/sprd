using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum EngineVariant
    {
        SingleHeavyTurbine,
        TripleClusterNozzle,
        TwinBoxVector,
        QuadJetPack
    }

    /// <summary>
    /// Engine module begins at the exact CoreChassis rear bulkhead. Its manifold has an open root
    /// boundary; individual nozzle bodies overlap the rear manifold as explicit CAD solids.
    /// </summary>
    public sealed class EngineAssembly : IShipModule
    {
        private readonly EngineVariant variant;

        public string ModuleId { get { return "engine." + Token(variant) + ".v1"; } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.EngineBlock; } }
        public EngineVariant Variant { get { return variant; } }

        public EngineAssembly(EngineVariant variant)
        {
            if (!Enum.IsDefined(typeof(EngineVariant), variant))
                throw new ArgumentOutOfRangeException(nameof(variant));
            this.variant = variant;
        }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            ShipParameters p = GetParameters(context);
            Profile2D rear = CoreChassisModule.CreateRearProfile(p, CoreChassisModule.GetArchitecture(context.Blueprint));
            BulkheadSpec bulkhead = new BulkheadSpec(CoreChassisModule.RearBulkheadId, 1,
                rear, 0.001f, p.ArmorThickness);
            ShipMountSlot root = new ShipMountSlot("engine-root", MountSlotType.EngineRoot,
                CoreChassisModule.RearEngineCompatibilityKey,
                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up), bulkhead);
            float length = ResolveFittedLength(context, p);
            return new ModuleMountContract(ModuleId, NodeType, root, null,
                CalculateLocalBounds(p, length), CalculateClearanceVolumes(p, length));
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null ||
                context.Blueprint.DNA.Parameters == null)
                errors.Add("Engine requires a valid ShipBuildContext and ShipDNA.");
            if (!Enum.IsDefined(typeof(EngineVariant), variant)) errors.Add("Unknown engine variant.");
            if (errors.Count == 0 && ResolveFittedLength(context, context.Blueprint.DNA.Parameters) < 0.45f)
                errors.Add("Engine length is too small for a stable manifold/nozzle assembly.");
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));

            ShipParameters p = context.Blueprint.DNA.Parameters;
            Profile2D rearProfile = CoreChassisModule.CreateRearProfile(p, CoreChassisModule.GetArchitecture(context.Blueprint));
            float length = ResolveFittedLength(context, p);
            float manifoldDepth = Mathf.Min(length * 0.32f, Mathf.Max(p.ArmorThickness * 4f, p.HullLength * 0.075f));
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();

            try
            {
                Profile2D manifoldBack = ModuleGeometryUtility.ScaleProfile(rearProfile, 0.72f, 0.72f);
                ModuleGeometryPart manifold = ModuleGeometryUtility.BuildLoftPart(
                    "Engine_RearManifold_" + Token(variant),
                    new[] { -manifoldDepth, 0f }, new[] { manifoldBack, rearProfile },
                    true, false, context);
                TopologyValidationReport manifoldReport = HalfEdgeTopologyValidator.Validate(manifold.Topology, false);
                if (!manifoldReport.IsValid || manifoldReport.BoundaryEdgeCount != rearProfile.Count)
                {
                    manifold.Dispose();
                    throw new InvalidOperationException("Engine rear manifold has an invalid open bulkhead: " + manifoldReport.ToSummary());
                }
                parts.Add(manifold);

                int nozzleCount = GetNozzleCount();
                float halfWidth = Mathf.Max(p.ArmorThickness * 1.8f,
                    p.HullWidth * (variant == EngineVariant.SingleHeavyTurbine ? 0.26f :
                    variant == EngineVariant.QuadJetPack ? 0.13f : 0.17f) * p.EngineScale);
                float halfHeight = Mathf.Max(p.ArmorThickness * 1.7f,
                    p.HullHeight * (variant == EngineVariant.SingleHeavyTurbine ? 0.25f :
                    variant == EngineVariant.QuadJetPack ? 0.13f : 0.17f) * p.EngineScale);
                float spacingX = p.HullWidth * 0.23f;
                float spacingY = p.HullHeight * 0.20f;
                float nozzleLength = Mathf.Max(0.55f, length - manifoldDepth * 0.28f);

                for (int i = 0; i < nozzleCount; i++)
                {
                    Vector2 offset = variant == EngineVariant.SingleHeavyTurbine
                        ? Vector2.zero : GetNozzleOffset(i, spacingX, spacingY);
                    float localHalfWidth = halfWidth;
                    float localHalfHeight = halfHeight;
                    if (variant == EngineVariant.TripleClusterNozzle)
                    {
                        localHalfWidth *= 0.82f;
                        localHalfHeight *= 0.86f;
                    }

                    Profile2D section = CreateNozzleProfile(localHalfWidth, localHalfHeight);
                    Profile2D throat = ModuleGeometryUtility.ScaleProfile(section, 0.82f, 0.82f);
                    string nozzleId = "Engine_Nozzle_" + (i + 1) + "_" + Token(variant);
                    parts.Add(ModuleGeometryUtility.BuildLoftPart(nozzleId,
                        new[] { -nozzleLength, -nozzleLength * 0.70f, -manifoldDepth * 0.42f },
                        new[] { throat, section, ModuleGeometryUtility.ScaleProfile(section, 0.92f, 0.92f) },
                        true, true, context,
                        Matrix4x4.Translate(new Vector3(offset.x, offset.y, 0f))));

                    AddNozzlePetals(parts, context, p, offset, localHalfWidth, localHalfHeight,
                        nozzleLength, i, variant);

                    float innerScale = variant == EngineVariant.SingleHeavyTurbine ? 0.50f : 0.54f;
                    Profile2D inner = ModuleGeometryUtility.ScaleProfile(section, innerScale, innerScale);
                    float innerLength = Mathf.Min(nozzleLength * 0.20f,
                        Mathf.Max(p.ArmorThickness * 1.5f, nozzleLength * 0.12f));
                    string exhaustId = "Engine_ExhaustCore_" + (i + 1) + "_" + Token(variant);
                    parts.Add(ModuleGeometryUtility.BuildBeveledPrismPart(exhaustId,
                        inner, innerLength, Mathf.Min(localHalfWidth, localHalfHeight) * 0.10f,
                        innerLength * 0.12f, context,
                        Matrix4x4.Translate(new Vector3(offset.x, offset.y, -nozzleLength * 0.94f))));
                }

                Bounds bounds = CalculateLocalBounds(p, length);
                return ModuleGeometryUtility.CreateTopologyBuildResult(ModuleId, parts, bounds,
                    new[]
                    {
                        "Engine root BulkheadSpec is derived from the exact CoreChassis rear profile.",
                        "Rear manifold is a native loft with the shared open root perimeter; no second coplanar cap is generated.",
                        "Nozzle cluster count and layout are determined by EngineVariant; all nozzle bodies and petals are native topology parts.",
                        "Exhaust cores remain independent topology parts with palette-resolved material roles."
                    });
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
        }

        private Profile2D CreateNozzleProfile(float halfWidth, float halfHeight)
        {
            float bevel = Mathf.Min(halfWidth, halfHeight) * 0.24f;
            if (variant == EngineVariant.TwinBoxVector)
                return ProfileLibrary.ChamferedTrapezoid(halfWidth, halfWidth * 0.88f, halfHeight, bevel);
            if (variant == EngineVariant.TripleClusterNozzle)
                return ProfileLibrary.StealthHex(halfWidth, halfHeight, 0.62f);
            return ProfileLibrary.BeveledOctagon(halfWidth, halfHeight, bevel);
        }

        private static void AddNozzlePetals(List<ModuleGeometryPart> parts, ShipBuildContext context,
            ShipParameters p, Vector2 offset, float halfWidth, float halfHeight,
            float nozzleLength, int nozzleIndex, EngineVariant engineVariant)
        {
            float petalHalfWidth = halfWidth * (engineVariant == EngineVariant.TwinBoxVector ? 0.76f : 0.66f);
            float petalHalfHeight = Mathf.Max(p.ArmorThickness * 0.18f, halfHeight * 0.18f);
            float petalThickness = Mathf.Max(p.ArmorThickness * 0.24f, 0.006f);
            Profile2D petalProfile = ProfileLibrary.Wedge(petalHalfWidth * 2f,
                petalHalfHeight, petalHalfHeight * 0.55f);
            float radialX = Mathf.Max(0f, halfWidth - petalHalfHeight * 0.25f);
            float radialY = Mathf.Max(0f, halfHeight - petalHalfHeight * 0.25f);
            float[] angles = { 0f, 90f, 180f, 270f };
            Vector2[] positions =
            {
                offset + new Vector2(0f, radialY),
                offset + new Vector2(-radialX, 0f),
                offset + new Vector2(0f, -radialY),
                offset + new Vector2(radialX, 0f)
            };
            for (int i = 0; i < angles.Length; i++)
            {
                string petalId = "Engine_NozzlePetal_" + (i + 1) + "_" + nozzleIndex + "_" + engineVariant;
                Matrix4x4 transform = Matrix4x4.TRS(
                    new Vector3(positions[i].x, positions[i].y, -nozzleLength * 0.88f),
                    Quaternion.AngleAxis(angles[i], Vector3.forward), Vector3.one);
                parts.Add(ModuleGeometryUtility.BuildBeveledPrismPart(petalId,
                    petalProfile, petalThickness, Mathf.Min(petalHalfWidth, petalHalfHeight) * 0.12f,
                    petalThickness * 0.10f, context, transform));
            }
        }

        private int GetNozzleCount()
        {
            switch (variant)
            {
                case EngineVariant.SingleHeavyTurbine: return 1;
                case EngineVariant.TripleClusterNozzle: return 3;
                case EngineVariant.TwinBoxVector: return 2;
                case EngineVariant.QuadJetPack: return 4;
                default: return 1;
            }
        }

        private Vector2 GetNozzleOffset(int index, float spacingX, float spacingY)
        {
            if (variant == EngineVariant.SingleHeavyTurbine) return Vector2.zero;
            if (variant == EngineVariant.TripleClusterNozzle)
            {
                switch (index)
                {
                    case 0: return new Vector2(-spacingX, 0f);
                    case 1: return new Vector2(spacingX, 0f);
                    default: return Vector2.zero;
                }
            }
            if (variant == EngineVariant.TwinBoxVector)
                return index == 0 ? new Vector2(-spacingX, 0f) : new Vector2(spacingX, 0f);

            // Four symmetric quadrants; do not leave the former asymmetric 3+1 layout.
            switch (index)
            {
                case 0: return new Vector2(-spacingX, spacingY);
                case 1: return new Vector2(spacingX, spacingY);
                case 2: return new Vector2(-spacingX, -spacingY);
                default: return new Vector2(spacingX, -spacingY);
            }
        }

        private List<Bounds> CalculateClearanceVolumes(ShipParameters p, float length)
        {
            List<Bounds> volumes = new List<Bounds>();
            float manifoldDepth = Mathf.Min(length * 0.32f, Mathf.Max(p.ArmorThickness * 4f, p.HullLength * 0.075f));
            // Root manifold occupies only the mating profile footprint and its actual short depth.
            volumes.Add(new Bounds(new Vector3(0f, 0f, -manifoldDepth * 0.5f),
                new Vector3(p.HullWidth * 0.88f + 0.02f, p.HullHeight * 0.82f + 0.02f, manifoldDepth + 0.02f)));
            float halfWidth = Mathf.Max(p.ArmorThickness * 1.8f,
                p.HullWidth * (variant == EngineVariant.SingleHeavyTurbine ? 0.26f : variant == EngineVariant.QuadJetPack ? 0.13f : 0.17f) * p.EngineScale);
            float halfHeight = Mathf.Max(p.ArmorThickness * 1.7f,
                p.HullHeight * (variant == EngineVariant.SingleHeavyTurbine ? 0.25f : variant == EngineVariant.QuadJetPack ? 0.13f : 0.17f) * p.EngineScale);
            float spacingX = p.HullWidth * 0.23f;
            float spacingY = p.HullHeight * 0.20f;
            float nozzleLength = Mathf.Max(0.55f, length - manifoldDepth * 0.28f);
            for (int i = 0; i < GetNozzleCount(); i++)
            {
                Vector2 offset = variant == EngineVariant.SingleHeavyTurbine ? Vector2.zero : GetNozzleOffset(i, spacingX, spacingY);
                float hw = halfWidth * (variant == EngineVariant.TripleClusterNozzle ? 0.82f : 1f);
                float hh = halfHeight * (variant == EngineVariant.TripleClusterNozzle ? 0.86f : 1f);
                float petalHalfWidth = hw * (variant == EngineVariant.TwinBoxVector ? 0.76f : 0.66f);
                float petalHalfHeight = Mathf.Max(p.ArmorThickness * 0.18f, hh * 0.18f);
                float extentX = Mathf.Max(hw, Mathf.Max(0f, hw - petalHalfHeight * 0.25f) + petalHalfHeight);
                float extentY = Mathf.Max(hh, Mathf.Max(0f, hh - petalHalfHeight * 0.25f) + petalHalfWidth);
                volumes.Add(new Bounds(new Vector3(offset.x, offset.y, -nozzleLength * 0.5f),
                    new Vector3(extentX * 2f + 0.02f, extentY * 2f + 0.02f, nozzleLength + 0.02f)));
            }
            return volumes;
        }

        private Bounds CalculateLocalBounds(ShipParameters p, float length)
        {
            float baseHalfWidth = Mathf.Max(p.ArmorThickness * 1.8f,
                p.HullWidth * (variant == EngineVariant.SingleHeavyTurbine ? 0.26f :
                variant == EngineVariant.QuadJetPack ? 0.13f : 0.17f) * p.EngineScale);
            float baseHalfHeight = Mathf.Max(p.ArmorThickness * 1.7f,
                p.HullHeight * (variant == EngineVariant.SingleHeavyTurbine ? 0.25f :
                variant == EngineVariant.QuadJetPack ? 0.13f : 0.17f) * p.EngineScale);
            float spacingX = p.HullWidth * 0.23f;
            float spacingY = p.HullHeight * 0.20f;
            float maxX = p.HullWidth * 0.5f;
            float maxY = p.HullHeight * 0.5f;

            for (int i = 0; i < GetNozzleCount(); i++)
            {
                Vector2 offset = GetNozzleOffset(i, spacingX, spacingY);
                float nozzleHalfWidth = baseHalfWidth;
                float nozzleHalfHeight = baseHalfHeight;
                if (variant == EngineVariant.TripleClusterNozzle)
                {
                    nozzleHalfWidth *= 0.82f;
                    nozzleHalfHeight *= 0.86f;
                }

                float petalHalfWidth = nozzleHalfWidth * (variant == EngineVariant.TwinBoxVector ? 0.76f : 0.66f);
                float petalHalfHeight = Mathf.Max(p.ArmorThickness * 0.18f, nozzleHalfHeight * 0.18f);
                float radialX = Mathf.Max(0f, nozzleHalfWidth - petalHalfHeight * 0.25f);
                float radialY = Mathf.Max(0f, nozzleHalfHeight - petalHalfHeight * 0.25f);
                float extentX = Mathf.Max(nozzleHalfWidth, radialX + petalHalfHeight);
                float extentY = Mathf.Max(nozzleHalfHeight, radialY + petalHalfWidth);
                maxX = Mathf.Max(maxX, Mathf.Abs(offset.x) + extentX);
                maxY = Mathf.Max(maxY, Mathf.Abs(offset.y) + extentY);
            }

            const float margin = 0.01f;
            return ModuleGeometryUtility.BoundsFromDimensions(
                (maxX + margin) * 2f, (maxY + margin) * 2f, length,
                new Vector3(0f, 0f, -length * 0.5f));
        }

        private float ResolveFittedLength(ShipBuildContext context, ShipParameters p)
        {
            float length = ResolveLength(p);
            NodeFittedParameters fitted = context == null ? null : context.GetFittedParameters("engines");
            return fitted == null ? length : Mathf.Min(length, fitted.MaxLength);
        }

        private float ResolveLength(ShipParameters p)
        {
            float multiplier = variant == EngineVariant.SingleHeavyTurbine ? 0.30f :
                variant == EngineVariant.QuadJetPack ? 0.25f : 0.27f;
            return Mathf.Clamp(p.HullLength * multiplier * p.EngineScale, 0.65f, 10f);
        }

        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                throw new ArgumentNullException(nameof(context));
            return context.Blueprint.DNA.Parameters;
        }

        private static string Token(EngineVariant value)
        {
            switch (value)
            {
                case EngineVariant.SingleHeavyTurbine: return "single-heavy-turbine";
                case EngineVariant.TripleClusterNozzle: return "triple-cluster-nozzle";
                case EngineVariant.TwinBoxVector: return "twin-box-vector";
                case EngineVariant.QuadJetPack: return "quad-jet-pack";
                default: return "unknown";
            }
        }
    }
}
