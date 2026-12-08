using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum NoseVariant
    {
        Needle,
        ViperStealth,
        BluntHammer,
        ForkedInterceptor
    }

    /// <summary>
    /// Nose geometry is authored from the exact front bulkhead profile provided by CoreChassisModule.
    /// Local +Z points toward the parent bulkhead; the solid extends along local -Z.
    /// </summary>
    public sealed class NoseAssembly : IShipModule
    {
        private readonly NoseVariant variant;
        private readonly float lengthOverride;

        public string ModuleId { get { return GetModuleId(variant); } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.Nose; } }
        public NoseVariant Variant { get { return variant; } }

        public NoseAssembly(NoseVariant variant, float lengthOverride = 0f)
        {
            if (!Enum.IsDefined(typeof(NoseVariant), variant)) throw new ArgumentOutOfRangeException(nameof(variant));
            if (lengthOverride < 0f || float.IsNaN(lengthOverride) || float.IsInfinity(lengthOverride))
                throw new ArgumentOutOfRangeException(nameof(lengthOverride), "Nose length override must be zero (automatic) or finite and positive.");
            this.variant = variant;
            this.lengthOverride = lengthOverride;
        }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            ShipParameters p = GetParameters(context);
            float resolvedLength = ResolveFittedLength(context, p);
            if (resolvedLength < 0.35f)
                throw new InvalidOperationException("Nose length must be at least 0.35 m to create a stable CAD loft.");
            Profile2D front = CoreChassisModule.CreateFrontProfile(p, CoreChassisModule.GetArchitecture(context.Blueprint));
            BulkheadSpec bulkhead = new BulkheadSpec(CoreChassisModule.FrontBulkheadId, 1,
                front, 0.001f, p.ArmorThickness);
            ShipMountSlot root = new ShipMountSlot("nose-root", MountSlotType.NoseRoot,
                CoreChassisModule.FrontNoseCompatibilityKey,
                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up), bulkhead);
            float length = resolvedLength;
            Bounds bounds = new Bounds(new Vector3(0f, 0f, -length * 0.5f),
                new Vector3(p.HullWidth * 0.92f, p.HullHeight * 0.92f, length));
            List<Bounds> sections = new List<Bounds>();
            float[] z = { -length, -length * 0.70f, -length * 0.34f, 0f };
            float tipWidth = variant == NoseVariant.Needle ? 0.035f : variant == NoseVariant.ViperStealth ? 0.12f :
                variant == NoseVariant.BluntHammer ? 0.94f : 0.82f;
            float tipHeight = variant == NoseVariant.Needle ? 0.075f : variant == NoseVariant.ViperStealth ? 0.18f :
                variant == NoseVariant.BluntHammer ? 0.58f : 0.60f;
            for (int i = 0; i < z.Length - 1; i++)
            {
                // Match BuildSectionProfile's SmoothStep progression at the rootward edge;
                // this remains conservative for blunt and forked nose variants too.
                float progress = (i + 1) / 3f;
                float eased = Mathf.SmoothStep(0f, 1f, progress);
                float widthScale = Mathf.Lerp(tipWidth, 1f, eased);
                float heightScale = Mathf.Lerp(tipHeight, 1f, eased);
                float depth = Mathf.Abs(z[i + 1] - z[i]);
                sections.Add(new Bounds(new Vector3(0f, 0f, (z[i] + z[i + 1]) * 0.5f),
                    new Vector3(p.HullWidth * 0.92f * widthScale + 0.02f, p.HullHeight * 0.92f * heightScale + 0.02f, depth + 0.015f)));
            }
            return new ModuleMountContract(ModuleId, NodeType, root, null, bounds, sections);
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                errors.Add("A valid ShipBuildContext and Blueprint DNA are required.");
            if (!Enum.IsDefined(typeof(NoseVariant), variant)) errors.Add("Unknown nose variant.");
            if (context != null && context.Blueprint != null && context.Blueprint.DNA != null && ResolveFittedLength(context, context.Blueprint.DNA.Parameters) < 0.35f)
                errors.Add("Nose length is too small to produce a stable CAD loft.");
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));
            ShipParameters p = context.Blueprint.DNA.Parameters;
            Profile2D rootProfile = CoreChassisModule.CreateFrontProfile(p, CoreChassisModule.GetArchitecture(context.Blueprint));
            float length = ResolveFittedLength(context, p);
            float[] positions = { -length, -length * 0.70f, -length * 0.34f, 0f };
            List<CadLoftSection> sections = new List<CadLoftSection>(positions.Length);
            for (int i = 0; i < positions.Length; i++)
            {
                float progressFromTip = i / (float)(positions.Length - 1);
                Profile2D profile = i == positions.Length - 1
                    ? rootProfile
                    : BuildSectionProfile(rootProfile, progressFromTip);
                sections.Add(new CadLoftSection(positions[i], profile));
            }

            HalfEdgeMesh topology = CadLoft.BuildTopology(sections, new CadLoftOptions
            {
                closeEnds = true,
                closeStartCap = true,
                closeEndCap = false,
                subdivisionsPerSegment = 1
            });
            TopologyValidationReport topologyReport = HalfEdgeTopologyValidator.Validate(topology, false);
            if (!topologyReport.IsValid)
                throw new InvalidOperationException("Nose Half-Edge topology is invalid: " + topologyReport.ToSummary());
            int boundaryEdges = 0;
            for (int i = 0; i < topology.EdgeCount; i++)
                if (topology.GetEdge(i).IsBoundary) boundaryEdges++;
            if (boundaryEdges != rootProfile.Count)
                throw new InvalidOperationException("Nose topology must preserve exactly " + rootProfile.Count +
                    " open mating-boundary edges; actual: " + boundaryEdges + ".");

            Bounds bounds = new Bounds(new Vector3(0f, 0f, -length * 0.5f),
                new Vector3(p.HullWidth * 0.92f, p.HullHeight * 0.92f, length));
            const string partId = "nose-primary-shell";
            IList<Material> materials = ModuleGeometryUtility.ResolvePartMaterialMap(context, partId);
            ModuleGeometryPart part = new ModuleGeometryPart(partId, topology, null, materials);
            return new ModuleBuildResult(ModuleId, new[] { part }, null,
                ShipMaterialLibrary.CreateTopologyCompatibilityAssignments(new[] { part }), bounds,
                new[] { "Nose is authored as native Half-Edge polygon topology; render Mesh is a lazy derived cache.",
                    "Nose root ring reuses the CoreChassis FrontBulkhead profile without recalculation.",
                    "The root mating end is intentionally open to prevent coplanar cap Z-fighting.",
                    "The nose tip is capped; all side surfaces are generated by native CAD lofting." });
        }

        private float ResolveFittedLength(ShipBuildContext context, ShipParameters parameters)
        {
            float length = ResolveLength(parameters);
            NodeFittedParameters fitted = context == null ? null : context.GetFittedParameters("nose");
            return fitted == null ? length : Mathf.Min(length, fitted.MaxLength);
        }

        public float ResolveLength(ShipParameters parameters)
        {
            if (lengthOverride > 0f) return lengthOverride;
            float ratio;
            switch (variant)
            {
                case NoseVariant.Needle: ratio = 0.78f; break;
                case NoseVariant.ViperStealth: ratio = 0.64f; break;
                case NoseVariant.BluntHammer: ratio = 0.38f; break;
                case NoseVariant.ForkedInterceptor: ratio = 0.70f; break;
                default: ratio = 0.64f; break;
            }
            return Mathf.Clamp(parameters.HullLength * ratio, 0.8f, 12f);
        }

        private Profile2D BuildSectionProfile(Profile2D rootProfile, float progressFromTip)
        {
            float widthAtTip;
            float heightAtTip;
            switch (variant)
            {
                case NoseVariant.Needle: widthAtTip = 0.035f; heightAtTip = 0.075f; break;
                case NoseVariant.ViperStealth: widthAtTip = 0.12f; heightAtTip = 0.18f; break;
                case NoseVariant.BluntHammer: widthAtTip = 0.94f; heightAtTip = 0.58f; break;
                case NoseVariant.ForkedInterceptor: widthAtTip = 0.82f; heightAtTip = 0.60f; break;
                default: widthAtTip = 0.1f; heightAtTip = 0.1f; break;
            }

            float eased = Mathf.SmoothStep(0f, 1f, progressFromTip);
            float widthScale = Mathf.Lerp(widthAtTip, 1f, eased);
            float heightScale = Mathf.Lerp(heightAtTip, 1f, eased);
            List<Vector2> points = new List<Vector2>(rootProfile.Count);
            for (int i = 0; i < rootProfile.Count; i++)
                points.Add(new Vector2(rootProfile.Points[i].x * widthScale,
                    rootProfile.Points[i].y * heightScale));

            if (variant == NoseVariant.ForkedInterceptor)
                ApplyForkNotch(points, rootProfile, 1f - eased);

            return Profile2D.Create(rootProfile.ProfileId, rootProfile.Kind, points);
        }

        private static void ApplyForkNotch(List<Vector2> points, Profile2D root, float strength)
        {
            if (points.Count != 8 || strength <= 0.0001f) return;
            float maxX = 0f;
            float maxY = 0f;
            for (int i = 0; i < root.Count; i++)
            {
                maxX = Mathf.Max(maxX, Mathf.Abs(root.Points[i].x));
                maxY = Mathf.Max(maxY, Mathf.Abs(root.Points[i].y));
            }
            // Points 4 and 5 are the top contour vertices of the eight-point chamfered chassis profile.
            float currentRightX = points[4].x;
            float currentLeftX = points[5].x;
            float currentY = (points[4].y + points[5].y) * 0.5f;
            points[4] = new Vector2(Mathf.Lerp(currentRightX, maxX * 0.22f, strength),
                Mathf.Lerp(currentY, maxY * 0.04f, strength));
            points[5] = new Vector2(Mathf.Lerp(currentLeftX, -maxX * 0.22f, strength),
                Mathf.Lerp(currentY, maxY * 0.04f, strength));
        }

        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                throw new ArgumentNullException(nameof(context), "A valid build context and Blueprint DNA are required.");
            return context.Blueprint.DNA.Parameters;
        }

        private static string GetModuleId(NoseVariant variant)
        {
            switch (variant)
            {
                case NoseVariant.Needle: return "nose.needle.v1";
                case NoseVariant.ViperStealth: return "nose.viper-stealth.v1";
                case NoseVariant.BluntHammer: return "nose.blunt-hammer.v1";
                case NoseVariant.ForkedInterceptor: return "nose.forked-interceptor.v1";
                default: return "nose.unknown.v1";
            }
        }

        private static string VariantToToken(NoseVariant variant)
        {
            return variant.ToString();
        }
    }
}
