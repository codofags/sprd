using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum TailVariant
    {
        SingleFin,
        DualStabilizer,
        VTail,
        Winglets
    }

    /// <summary>Rear fin/stabilizer assembly mounted into the CoreChassis tail collar.</summary>
    public sealed class TailAssembly : IShipModule
    {
        public const string CoreCompatibilityKey = "socket.core-tail.v1";
        private readonly TailVariant variant;

        public string ModuleId { get { return "tail." + Token(variant) + ".v1"; } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.Tail; } }
        public TailVariant Variant { get { return variant; } }

        public TailAssembly(TailVariant variant)
        {
            if (!Enum.IsDefined(typeof(TailVariant), variant)) throw new ArgumentOutOfRangeException(nameof(variant));
            this.variant = variant;
        }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            ShipParameters p = GetParameters(context);
            float fittedDepth = GetFittedDepth(context, p);
            ShipMountSlot root = new ShipMountSlot("tail-root", MountSlotType.TailRoot,
                CoreCompatibilityKey,
                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
            return new ModuleMountContract(ModuleId, NodeType, root, null,
                CalculateLocalBounds(p, fittedDepth), CalculateClearanceVolumes(p, fittedDepth));
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                errors.Add("Tail requires a valid ShipBuildContext and ShipDNA.");
            if (!Enum.IsDefined(typeof(TailVariant), variant)) errors.Add("Unknown tail variant.");
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));
            ShipParameters p = context.Blueprint.DNA.Parameters;
            float depth = GetFittedDepth(context, p);
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            try
            {
                if (variant == TailVariant.SingleFin)
                {
                    parts.Add(BuildFin("Tail_SingleFin", p, p.HullWidth * 0.27f,
                        p.HullHeight * 0.46f, p.HullLength * 0.12f, 0f, 0f, false, 0f, true, depth, context));
                }
                else if (variant == TailVariant.DualStabilizer)
                {
                    parts.Add(BuildFin("Tail_LeftStabilizer", p, p.HullWidth * 0.20f,
                        p.HullHeight * 0.34f, p.HullLength * 0.10f, -p.HullWidth * 0.20f, 0f, true, 0f, false, depth, context));
                    parts.Add(BuildFin("Tail_RightStabilizer", p, p.HullWidth * 0.20f,
                        p.HullHeight * 0.34f, p.HullLength * 0.10f, p.HullWidth * 0.20f, 0f, false, 0f, false, depth, context));
                }
                else if (variant == TailVariant.VTail)
                {
                    parts.Add(BuildFin("Tail_LeftVFin", p, p.HullWidth * 0.19f,
                        p.HullHeight * 0.37f, p.HullLength * 0.11f, -p.HullWidth * 0.22f, -p.HullHeight * 0.08f, true, -24f, false, depth, context));
                    parts.Add(BuildFin("Tail_RightVFin", p, p.HullWidth * 0.19f,
                        p.HullHeight * 0.37f, p.HullLength * 0.11f, p.HullWidth * 0.22f, -p.HullHeight * 0.08f, false, 24f, false, depth, context));
                }
                else
                {
                    parts.Add(BuildFin("Tail_LeftWinglet", p, p.HullWidth * 0.14f,
                        p.HullHeight * 0.25f, p.HullLength * 0.08f, -p.HullWidth * 0.26f, 0f, true, -10f, false, depth, context));
                    parts.Add(BuildFin("Tail_RightWinglet", p, p.HullWidth * 0.14f,
                        p.HullHeight * 0.25f, p.HullLength * 0.08f, p.HullWidth * 0.26f, 0f, false, 10f, false, depth, context));
                }

                Bounds bounds = CalculateLocalBounds(p, depth);
                return ModuleGeometryUtility.CreateTopologyBuildResult(ModuleId, parts, bounds,
                    new[]
                    {
                        "Tail stabilizers are closed thin-section CAD sweeps with chord aligned to ship Z and aft sweep toward -Z.",
                        "Vertical, paired and canted V-tail/winglet variants use rotation-minimizing frames and tapered airfoil sections.",
                        "All fin roots share the CoreChassis tail mount frame; declared bounds remain conservative for the swept geometry.",
                        "Tail material maps are resolved by stable geometry-part identity; render meshes remain lazy derived caches."
                    });
            }
            catch
            {
                for (int i = 0; i < parts.Count; i++) if (parts[i] != null) parts[i].Dispose();
                throw;
            }
        }

        private static ModuleGeometryPart BuildFin(string name, ShipParameters p, float span, float height,
            float chordLength, float xOffset, float yOffset, bool mirror, float cantAngle, bool vertical,
            float fittedDepth, ShipBuildContext context)
        {
            span = Mathf.Max(0.12f, span);
            height = Mathf.Max(0.12f, height);
            chordLength = Mathf.Max(0.05f, Mathf.Min(chordLength, Mathf.Min(ResolveDepth(p), fittedDepth)));

            // Cross-section lives in the local X/Z plane after Bishop framing: thin thickness on
            // X/Y and the aerodynamic chord on ship Z. The section tapers toward the fin tip.
            float halfThickness = Mathf.Max(p.ArmorThickness * 0.22f,
                Mathf.Min(span, height) * 0.018f);
            float halfChord = chordLength * 0.5f;
            Profile2D airfoilSection = ProfileLibraryEx.RoundedBox(halfThickness, halfChord,
                Mathf.Min(halfThickness, halfChord) * 0.28f, 3, "profile.tail-airfoil." + name);

            List<Vector3> controlPoints = new List<Vector3>(4);
            if (vertical)
            {
                // Center fin rises in +Y while its trailing half sweeps aft toward -Z.
                controlPoints.Add(new Vector3(xOffset, yOffset, -chordLength * 0.50f));
                controlPoints.Add(new Vector3(xOffset, yOffset + height * 0.34f, -chordLength * 0.53f));
                controlPoints.Add(new Vector3(xOffset, yOffset + height * 0.70f, -chordLength * 0.57f));
                controlPoints.Add(new Vector3(xOffset, yOffset + height, -chordLength * 0.60f));
            }
            else
            {
                // Paired stabilizers span outward in +/-X; V-tail/winglet cant raises both tips.
                float direction = mirror ? -1f : 1f;
                float rootX = xOffset - direction * span * 0.5f;
                float tipX = xOffset + direction * span * 0.5f;
                float rise = Mathf.Min(height * 0.70f,
                    Mathf.Abs(Mathf.Tan(Mathf.Abs(cantAngle) * Mathf.Deg2Rad)) * span);
                float rootY = yOffset;
                float tipY = yOffset + rise;
                controlPoints.Add(new Vector3(rootX, rootY, -chordLength * 0.50f));
                controlPoints.Add(new Vector3(Mathf.Lerp(rootX, tipX, 0.34f), Mathf.Lerp(rootY, tipY, 0.34f), -chordLength * 0.53f));
                controlPoints.Add(new Vector3(Mathf.Lerp(rootX, tipX, 0.70f), Mathf.Lerp(rootY, tipY, 0.70f), -chordLength * 0.57f));
                controlPoints.Add(new Vector3(tipX, tipY, -chordLength * 0.60f));
            }

            List<CadSweepStation> stations = CadPathSweep.SampleCatmullRom(controlPoints, 3, t =>
                new Vector2(1f - 0.28f * t, 1f - 0.34f * t));
            HalfEdgeMesh topology = CadPathSweep.BuildTopology(airfoilSection, stations,
                Vector3.forward, true, true);
            TopologyValidationReport topologyReport = HalfEdgeTopologyValidator.Validate(topology, true);
            if (!topologyReport.IsValid) throw new InvalidOperationException(name + " topology is invalid: " + topologyReport.ToSummary());
            string partId = "tail-fin-" + name.ToLowerInvariant().Replace('_', '-');
            IList<Material> materials = ModuleGeometryUtility.ResolvePartMaterialMap(context, partId);
            return new ModuleGeometryPart(partId, topology, null, materials);
        }

        private List<Bounds> CalculateClearanceVolumes(ShipParameters p)
        {
            return CalculateClearanceVolumes(p, ResolveDepth(p));
        }

        private List<Bounds> CalculateClearanceVolumes(ShipParameters p, float depth)
        {
            Bounds aggregate = CalculateLocalBounds(p, depth);
            List<Bounds> sections = new List<Bounds>(3);
            float minZ = aggregate.min.z;
            float maxZ = aggregate.max.z;
            for (int i = 0; i < 3; i++)
            {
                float z0 = Mathf.Lerp(minZ, maxZ, i / 3f);
                float z1 = Mathf.Lerp(minZ, maxZ, (i + 1) / 3f);
                sections.Add(new Bounds(new Vector3(aggregate.center.x, aggregate.center.y, (z0 + z1) * 0.5f),
                    new Vector3(aggregate.size.x, aggregate.size.y, z1 - z0 + 0.015f)));
            }
            return sections;
        }

        private Bounds CalculateLocalBounds(ShipParameters p)
        {
            return CalculateLocalBounds(p, ResolveDepth(p));
        }

        private Bounds CalculateLocalBounds(ShipParameters p, float depth)
        {
            Vector2 min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            Vector2 max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);

            if (variant == TailVariant.SingleFin)
            {
                AccumulateFinBounds(p.HullWidth * 0.27f, p.HullHeight * 0.46f,
                    0f, 0f, false, 0f, ref min, ref max);
            }
            else if (variant == TailVariant.DualStabilizer)
            {
                AccumulateFinBounds(p.HullWidth * 0.20f, p.HullHeight * 0.34f,
                    -p.HullWidth * 0.20f, 0f, true, 0f, ref min, ref max);
                AccumulateFinBounds(p.HullWidth * 0.20f, p.HullHeight * 0.34f,
                    p.HullWidth * 0.20f, 0f, false, 0f, ref min, ref max);
            }
            else if (variant == TailVariant.VTail)
            {
                AccumulateFinBounds(p.HullWidth * 0.19f, p.HullHeight * 0.37f,
                    -p.HullWidth * 0.22f, -p.HullHeight * 0.08f, true, -24f, ref min, ref max);
                AccumulateFinBounds(p.HullWidth * 0.19f, p.HullHeight * 0.37f,
                    p.HullWidth * 0.22f, -p.HullHeight * 0.08f, false, 24f, ref min, ref max);
            }
            else
            {
                AccumulateFinBounds(p.HullWidth * 0.14f, p.HullHeight * 0.25f,
                    -p.HullWidth * 0.26f, 0f, true, -10f, ref min, ref max);
                AccumulateFinBounds(p.HullWidth * 0.14f, p.HullHeight * 0.25f,
                    p.HullWidth * 0.26f, 0f, false, 10f, ref min, ref max);
            }

            // CAD bevels remain inside the source profile footprint. Add a small numeric margin
            // so the declared envelope remains conservative after float rounding.
            const float margin = 0.002f;
            min -= Vector2.one * margin;
            max += Vector2.one * margin;
            Vector3 center = new Vector3((min.x + max.x) * 0.5f,
                (min.y + max.y) * 0.5f, -depth * 0.5f);
            Vector3 size = new Vector3(max.x - min.x, max.y - min.y, depth);
            return new Bounds(center, size);
        }

        private static void AccumulateFinBounds(float chord, float height, float xOffset,
            float yOffset, bool mirror, float cantAngle, ref Vector2 min, ref Vector2 max)
        {
            chord = Mathf.Max(0.12f, chord);
            height = Mathf.Max(0.12f, height);
            Vector2[] points =
            {
                new Vector2(-chord * 0.50f, -height * 0.08f),
                new Vector2(chord * 0.50f, -height * 0.08f),
                new Vector2(chord * 0.38f, height * 0.18f),
                new Vector2(chord * 0.14f, height * 0.78f),
                new Vector2(-chord * 0.10f, height),
                new Vector2(-chord * 0.22f, height * 0.52f)
            };
            float radians = cantAngle * Mathf.Deg2Rad;
            float cosine = Mathf.Cos(radians);
            float sine = Mathf.Sin(radians);
            for (int i = 0; i < points.Length; i++)
            {
                float x = mirror ? -points[i].x : points[i].x;
                float y = points[i].y;
                Vector2 rotated = new Vector2(
                    x * cosine - y * sine + xOffset,
                    x * sine + y * cosine + yOffset);
                min = Vector2.Min(min, rotated);
                max = Vector2.Max(max, rotated);
            }
        }

        private static float GetFittedDepth(ShipBuildContext context, ShipParameters p)
        {
            float depth = ResolveDepth(p);
            NodeFittedParameters fitted = context == null ? null : context.GetFittedParameters("tail");
            return fitted == null ? depth : Mathf.Min(depth, fitted.MaxLength);
        }

        private static float ResolveDepth(ShipParameters p)
        {
            return Mathf.Max(0.08f, p.HullLength * 0.12f);
        }

        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                throw new ArgumentNullException(nameof(context));
            return context.Blueprint.DNA.Parameters;
        }

        private static string Token(TailVariant value)
        {
            switch (value)
            {
                case TailVariant.SingleFin: return "single-fin";
                case TailVariant.DualStabilizer: return "dual-stabilizer";
                case TailVariant.VTail: return "v-tail";
                case TailVariant.Winglets: return "winglets";
                default: return "unknown";
            }
        }
    }
}
