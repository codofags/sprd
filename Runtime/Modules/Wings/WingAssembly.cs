using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Canonical span stations shared by wing hardpoint contracts and their physical pylons.</summary>
    internal static class WingHardpointLayout
    {
        public const float InnerSpanFraction = 0.62f;
        public const float OuterSpanFraction = 0.88f;
        public const float InnerChordFraction = 0.18f;
        public const float OuterChordFraction = 0.82f;
        // Fallback width envelopes (metres) for empty optional payload slots. When a concrete
        // Ordnance module is selected, its resolved lateral width replaces this fallback. The
        // same count/station equations feed contracts, CAD pylons, clearances and grammar.
        public const float NominalInnerWidth = 0.24f;
        public const float NominalOuterWidth = 0.26f;

        public static int GetCount(float span, float innerWidth = NominalInnerWidth,
            float outerWidth = NominalOuterWidth)
        {
            if (float.IsNaN(span) || float.IsInfinity(span) || span <= 0f) return 0;
            float uMin = Mathf.Max(.32f * span, .45f);
            float uMax = .88f * span;
            float range = uMax - uMin;
            float deltaU = .55f * (Mathf.Max(.01f, innerWidth) + Mathf.Max(.01f, outerWidth)) + .08f;
            if (range >= deltaU) return 2;
            if (range >= .15f) return 1;
            return 0;
        }

        public static int GetCount(WingProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            return GetCount(profile.Span);
        }

        public static int GetCount(WingProfile profile, float innerWidth, float outerWidth)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            return GetCount(profile.Span, innerWidth, outerWidth);
        }

        public static float GetChordFraction(int index)
        {
            if (index == 0) return InnerChordFraction;
            if (index == 1) return OuterChordFraction;
            throw new ArgumentOutOfRangeException(nameof(index));
        }
        public static float GetSpan(WingProfile profile, int index)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            return GetSpan(profile.Span, index);
        }

        public static float GetSpan(WingProfile profile, int index, float innerWidth, float outerWidth)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            return GetSpan(profile.Span, index, innerWidth, outerWidth);
        }

        public static float GetSpan(float span, int index)
        {
            return GetSpan(span, index, NominalInnerWidth, NominalOuterWidth);
        }

        public static float GetSpan(float span, int index, float innerWidth, float outerWidth)
        {
            int count = GetCount(span, innerWidth, outerWidth);
            if (index < 0 || index >= count) throw new ArgumentOutOfRangeException(nameof(index));
            float uMin = Mathf.Max(.32f * span, .45f);
            float uMax = .88f * span;
            if (count == 1) return Mathf.Clamp(.55f * span, uMin, uMax);
            float deltaU = .55f * (Mathf.Max(.01f, innerWidth) + Mathf.Max(.01f, outerWidth)) + .08f;
            if (index == 0) return uMin;
            return Mathf.Clamp(Mathf.Max(uMin + deltaU, .84f * span), uMin + deltaU, uMax);
        }
    }
    /// <summary>
    /// Complete parametric wing assembly. The module owns its shell, armor skin, recessed energy
    /// pocket, leading-edge strip and structural pylons in one local coordinate frame.
    /// Weapons are independent OrdnanceAssembly children attached to the declared hardpoints.
    /// </summary>
    public sealed class WingAssembly : IShipModule
    {
        public const string WingRootCompatibilityKey = CoreChassisModule.WingCompatibilityKey;
        private readonly WingVariant variant;
        private readonly WingSide side;
        private readonly string nodeId;

        public WingVariant Variant { get { return variant; } }
        public WingSide Side { get { return side; } }
        public string ModuleId { get { return GetModuleId(variant, side); } }
        public AssemblyNodeType NodeType { get { return side == WingSide.Left ? AssemblyNodeType.LeftWing : AssemblyNodeType.RightWing; } }

        public WingAssembly(WingVariant variant, WingSide side, string nodeId = null)
        {
            if (!Enum.IsDefined(typeof(WingVariant), variant)) throw new ArgumentOutOfRangeException(nameof(variant));
            if (!Enum.IsDefined(typeof(WingSide), side)) throw new ArgumentOutOfRangeException(nameof(side));
            this.variant = variant;
            this.side = side;
            this.nodeId = string.IsNullOrEmpty(nodeId)
                ? (side == WingSide.Left ? "left-wing" : "right-wing")
                : nodeId;
        }

        internal static bool TryGetVariant(string moduleId, out WingVariant value)
        {
            value = WingVariant.ForwardSweptKestrel;
            if (string.IsNullOrEmpty(moduleId)) return false;
            foreach (WingVariant candidate in Enum.GetValues(typeof(WingVariant)))
                if (string.Equals(moduleId, GetModuleId(candidate, WingSide.Left), StringComparison.Ordinal) ||
                    string.Equals(moduleId, GetModuleId(candidate, WingSide.Right), StringComparison.Ordinal))
                { value = candidate; return true; }
            return false;
        }

        private void GetPayloadWidths(ShipBuildContext context, ShipParameters parameters,
            out float innerWidth, out float outerWidth)
        {
            ShipBlueprintNode inner = context == null ? null : context.GetNode(nodeId + ".weapon-inner");
            ShipBlueprintNode outer = context == null ? null : context.GetNode(nodeId + ".weapon-outer");
            innerWidth = OrdnanceAssembly.GetLateralWidth(parameters,
                inner == null ? ShipGrammarResolver.NoneModuleId : inner.ModuleId);
            outerWidth = OrdnanceAssembly.GetLateralWidth(parameters,
                outer == null ? ShipGrammarResolver.NoneModuleId : outer.ModuleId);
            if (innerWidth <= 0f) innerWidth = NominalOrdnanceWidth(parameters, true);
            if (outerWidth <= 0f) outerWidth = NominalOrdnanceWidth(parameters, false);
        }

        private static float NominalOrdnanceWidth(ShipParameters parameters, bool inner)
        {
            return Mathf.Max(.16f, parameters.HullWidth * (inner ? .16f : .18f));
        }

        public WingProfile GetProfile(ShipBuildContext context)
        {
            ShipParameters parameters = GetParameters(context);
            NodeFittedParameters fitted = context == null ? null : context.GetFittedParameters(nodeId);
            if (fitted != null) parameters = fitted.ApplyTo(parameters);
            // Geometry is a pure execution of the frozen fit. No random stream may alter
            // the wing planform, energy-window position or X-wing spread after Stage 3.
            return WingProfile.Create(variant, parameters);
        }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            ShipParameters parameters = GetParameters(context);
            WingProfile profile = GetProfile(context);
            float innerPayloadWidth, outerPayloadWidth;
            GetPayloadWidths(context, parameters, out innerPayloadWidth, out outerPayloadWidth);
            List<Bounds> clearanceVolumes = CalculateClearanceVolumes(profile, side,
                parameters.ArmorThickness, innerPayloadWidth, outerPayloadWidth);
            Bounds bounds = AggregateClearanceVolumes(clearanceVolumes);
            ShipMountSlot root = new ShipMountSlot("wing-root", MountSlotType.WingRoot,
                WingRootCompatibilityKey,
                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));

            // Two hardpoints are derived from the exact same span/chord stations as the pylon
            // geometry. External payloads can be replaced without rebuilding the wing shell.
            float pylonDepth = Mathf.Clamp(parameters.ArmorThickness * 1.1f, 0.04f, 0.12f);
            int hardpointCount = WingHardpointLayout.GetCount(profile.Span,
                innerPayloadWidth, outerPayloadWidth);
            List<float> weaponSpans = new List<float>(hardpointCount);
            for (int hardpoint = 0; hardpoint < hardpointCount; hardpoint++)
                weaponSpans.Add(WingHardpointLayout.GetSpan(profile, hardpoint,
                    innerPayloadWidth, outerPayloadWidth));
            List<ShipMountSlot> weaponSlots = new List<ShipMountSlot>(weaponSpans.Count);
            string[] ordnanceIds =
            {
                "ordnance.twin-cannon-pod.v1",
                "ordnance.missile-rack.v1",
                "ordnance.heavy-bomb.v1",
                "ordnance.sensor-pod.v1"
            };
            for (int i = 0; i < weaponSpans.Count; i++)
            {
                float u = weaponSpans[i];
                WingProfileStation station = profile.Sample(u);
                float chordFraction = WingHardpointLayout.GetChordFraction(i);
                float chord = station.LeadingEdge + station.Chord * chordFraction;
                float sideSign = side == WingSide.Right ? -1f : 1f;
                float pylonTopY = station.CenterY - station.HalfThickness * 0.22f - pylonDepth * 0.72f;
                Vector3 position = new Vector3(sideSign * chord, pylonTopY - pylonDepth, -u);
                // Child local +Y is the longitudinal weapon axis. The wing is mounted at +/-90
                // degrees around ship Y, so its local +/-X (side-dependent) maps to ship +Z.
                Vector3 payloadUpHint = side == WingSide.Right ? Vector3.right : Vector3.left;
                SocketFrame weaponFrame = SocketFrame.FromForward(position, Vector3.down, payloadUpHint);
                // Build the slot permission from the same section volumes that AssemblyValidator
                // checks, using the exact child attachment matrix from AssemblyBuilder. At mesh
                // level the permission is narrower still: only the physical pylon may use it.
                Bounds hardpointOverlap = CalculateAllowedOrdnanceOverlap(context, clearanceVolumes, weaponFrame);
                weaponSlots.Add(new ShipMountSlot("weapon-" + (i == 0 ? "inner" : "outer"),
                    MountSlotType.WeaponMount, OrdnanceAssembly.WingCompatibilityKey,
                    weaponFrame, null, new ModuleConstraints(ordnanceIds, 1f, 1f), hardpointOverlap));
            }
            return new ModuleMountContract(ModuleId, NodeType, root, weaponSlots, bounds, clearanceVolumes);
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null ||
                context.Blueprint.DNA.Parameters == null)
            {
                errors.Add("A valid ShipBuildContext with DNA parameters is required.");
                return new ModuleValidationResult(errors);
            }
            if (!Enum.IsDefined(typeof(WingVariant), variant)) errors.Add("Unknown wing variant.");
            if (!Enum.IsDefined(typeof(WingSide), side)) errors.Add("Unknown wing side.");
            if (errors.Count == 0)
            {
                try
                {
                    WingProfile profile = GetProfile(context);
                    if (!WingProfile.IsProfileContained(profile.Planform, profile.EnergyWindow, MeshGeometryTolerance.Position))
                        errors.Add("Energy window is not contained in the regular-grid wing planform.");
                    if (!WingProfile.IsProfileContained(profile.Planform, profile.AccentPanel, MeshGeometryTolerance.Position))
                        errors.Add("Red armor region is not contained in the regular-grid wing planform.");
                    if (!WingProfile.IsProfileContained(profile.Planform, profile.GoldRootPanel, MeshGeometryTolerance.Position))
                        errors.Add("Gold root region is not contained in the regular-grid wing planform.");
                }
                catch (Exception exception)
                {
                    errors.Add("Wing profile validation failed: " + exception.Message);
                }
            }
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid)
                throw new InvalidOperationException(string.Join("; ", validation.Errors));

            ShipParameters parameters = context.Blueprint.DNA.Parameters;
            WingProfile profile = GetProfile(context);
            float innerPayloadWidth, outerPayloadWidth;
            GetPayloadWidths(context, parameters, out innerPayloadWidth, out outerPayloadWidth);

            List<ModuleGeometryPart> geometryParts = new List<ModuleGeometryPart>();
            IList<ModuleGeometryPart> rawWingParts = WingGeometryBuilder.BuildTopologyParts(profile, side,
                parameters.ArmorThickness, innerPayloadWidth, outerPayloadWidth);
            try
            {
                List<ModuleGeometryPart> resolvedWingParts = ModuleGeometryUtility.ResolvePartMaterials(rawWingParts, context);
                geometryParts.AddRange(resolvedWingParts);
            }
            finally
            {
                ModuleGeometryUtility.DisposeGeometryParts(rawWingParts);
            }

            try
            {
                IList<ModuleGeometryPart> surfaceDetailParts = ShipSurfaceDetailBuilder.BuildWingDetails(profile,
                    side, parameters.ArmorThickness, context);
                geometryParts.AddRange(surfaceDetailParts);

                Bounds bounds = CalculateLocalBounds(profile, side, parameters.ArmorThickness,
                    innerPayloadWidth, outerPayloadWidth);
                List<string> diagnostics = new List<string>
                {
                    "Wing geometry is authored directly as Half-Edge topology; Unity Mesh is a derived lazy render cache.",
                    "Main shell, variant solids, armor overlay, energy recess, accent overlays, leading-edge strip and hardpoint pylons are topology-backed geometry parts.",
                    "All overlay regions use one shared regular span/chord grid; selected curved cells are triangulated directly in canonical Half-Edge topology.",
                    "The energy pocket floor and perimeter walls are emitted directly as native open-surface Half-Edge topology.",
                    "Two hardpoint pylons are generated from the same sampled chord/span station data as the mounting contract; weapon payloads remain separate OrdnanceAssembly children.",
                    "Two conformal wing service panels, three vent blades and a combined bare-metal fastener bank are topology-backed details.",
                    side == WingSide.Left
                        ? "Left-side chord coordinates are mirrored locally in geometry generation; no negative Transform scale is used."
                        : "Right-side wing uses the canonical local chord direction."
                };
                if (variant == WingVariant.TwinXWing)
                    diagnostics.Add("Two auxiliary CAD blades are generated as separate topology-backed solids to form the X-wing silhouette.");
                if (variant == WingVariant.HeavyBoxThrusterWing)
                    diagnostics.Add("A closed beveled-octagon tip thruster pod is generated from wing span stations.");
                diagnostics.Add("No wing-authored legacy Mesh payload remains in ModuleBuildResult.");
                IList<Material> compatibilityMaterials = ShipMaterialLibrary.CreateTopologyCompatibilityAssignments(geometryParts);
                return new ModuleBuildResult(ModuleId, geometryParts, null, compatibilityMaterials, bounds, diagnostics);
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(geometryParts);
                throw;
            }
        }

        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null ||
                context.Blueprint.DNA.Parameters == null)
                throw new ArgumentNullException(nameof(context), "A valid build context and DNA parameters are required.");
            return context.Blueprint.DNA.Parameters;
        }

        private static string GetModuleId(WingVariant variant, WingSide side)
        {
            return "wing." + VariantToken(variant) + "." +
                (side == WingSide.Left ? "left" : "right") + ".v1";
        }

        private static string VariantToken(WingVariant variant)
        {
            switch (variant)
            {
                case WingVariant.ForwardSweptKestrel: return "forward-swept-kestrel";
                case WingVariant.SweptDeltaFighter: return "swept-delta-fighter";
                case WingVariant.TwinXWing: return "twin-x";
                case WingVariant.TiePanelWing: return "tie-panel";
                case WingVariant.HeavyBoxThrusterWing: return "heavy-box-thruster";
                default: return "unknown";
            }
        }


        private static Bounds CalculateAllowedOrdnanceOverlap(ShipBuildContext context,
            IReadOnlyList<Bounds> wingClearanceVolumes, SocketFrame weaponFrame)
        {
            OrdnanceVariant[] variants =
            {
                OrdnanceVariant.TwinCannonPod,
                OrdnanceVariant.MissileRack,
                OrdnanceVariant.HeavyBomb,
                OrdnanceVariant.SensorPod
            };

            Bounds allowed = new Bounds();
            bool hasIntersection = false;
            SocketFrame childRoot = SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up);
            // This is the same deterministic transform used by AssemblyBuilder.TryAttach.
            AssemblyTransform childTransform = SocketFrame.CalculateAttachment(weaponFrame, childRoot);
            Matrix4x4 wingToParent = Matrix4x4.identity;

            for (int variantIndex = 0; variantIndex < variants.Length; variantIndex++)
            {
                ModuleMountContract payload = new OrdnanceAssembly(variants[variantIndex]).GetMountContract(context);
                IReadOnlyList<Bounds> payloadVolumes = payload.LocalClearanceVolumes;
                for (int wingIndex = 0; wingIndex < wingClearanceVolumes.Count; wingIndex++)
                {
                    Bounds wingSection = wingClearanceVolumes[wingIndex];
                    for (int payloadIndex = 0; payloadIndex < payloadVolumes.Count; payloadIndex++)
                    {
                        Bounds payloadSection = payloadVolumes[payloadIndex];
                        if (!AssemblyMath.IntersectsObb(wingSection, wingToParent,
                            payloadSection, childTransform.Matrix, 0.0001f))
                            continue;

                        // Keep this calculation byte-for-byte equivalent in meaning to the
                        // parent-local overlap calculation in AssemblyValidator. The aggregate
                        // LocalBounds is not a source for permissions; only the same clearance
                        // sections consumed by the validator participate here.
                        Bounds wingSectionInParent = AssemblyMath.TransformBounds(wingSection, wingToParent);
                        Bounds payloadSectionInParent = AssemblyMath.TransformBounds(payloadSection, childTransform.Matrix);
                        Bounds pairIntersection;
                        if (!AssemblyMath.TryGetIntersection(wingSectionInParent,
                            payloadSectionInParent, out pairIntersection))
                            continue;

                        if (!hasIntersection)
                        {
                            allowed = pairIntersection;
                            hasIntersection = true;
                        }
                        else allowed.Encapsulate(pairIntersection);
                    }
                }
            }

            // Missing geometric contact is a contract error, not an invitation to permit the
            // whole wing. The zero-sized result deliberately fails closed in AssemblyValidator.
            return hasIntersection ? allowed : new Bounds(weaponFrame.Position, Vector3.zero);
        }

        private static List<Bounds> CalculateClearanceVolumes(WingProfile profile, WingSide side, float armorThickness)
        {
            return CalculateClearanceVolumes(profile, side, armorThickness,
                WingHardpointLayout.NominalInnerWidth, WingHardpointLayout.NominalOuterWidth);
        }

        private static List<Bounds> CalculateClearanceVolumes(WingProfile profile, WingSide side,
            float armorThickness, float innerPayloadWidth, float outerPayloadWidth)
        {
            List<Bounds> volumes = new List<Bounds>();
            float sideSign = side == WingSide.Right ? -1f : 1f;
            float overlayLift = profile.PanelLift + Mathf.Clamp(armorThickness * 0.22f, 0.006f, 0.018f) + 0.022f;
            float tipPodMinU = profile.Span * 0.66f;
            float auxMinU = profile.Span * 0.20f;
            float auxMaxU = profile.Span * 0.82f;

            // Build the primary shell sections from the actual station intervals. Split at
            // auxiliary-blade and tip-pod boundaries so accessory envelopes never leak into
            // neighbouring span intervals where the geometry does not exist.
            List<float> breaks = new List<float>(profile.Stations.Count + 3);
            for (int i = 0; i < profile.Stations.Count; i++) breaks.Add(profile.Stations[i].Span);
            if (profile.Variant == WingVariant.TwinXWing)
            {
                breaks.Add(auxMinU);
                breaks.Add(auxMaxU);
            }
            if (profile.Variant == WingVariant.HeavyBoxThrusterWing) breaks.Add(tipPodMinU);
            breaks.Sort();
            for (int i = breaks.Count - 1; i > 0; i--)
                if (Mathf.Abs(breaks[i] - breaks[i - 1]) <= 0.00001f) breaks.RemoveAt(i);

            for (int i = 0; i < breaks.Count - 1; i++)
            {
                float u0 = breaks[i];
                float u1 = breaks[i + 1];
                if (u1 - u0 <= 0.00001f) continue;
                WingProfileStation a = profile.Sample(u0);
                WingProfileStation b = profile.Sample(u1);
                float minChord = Mathf.Min(a.LeadingEdge, b.LeadingEdge);
                float maxChord = Mathf.Max(a.LeadingEdge + a.Chord, b.LeadingEdge + b.Chord);
                float minY = Mathf.Min(a.CenterY - a.HalfThickness, b.CenterY - b.HalfThickness) - 0.015f;
                float maxY = Mathf.Max(a.CenterY + a.HalfThickness, b.CenterY + b.HalfThickness) + overlayLift;

                if (profile.Variant == WingVariant.HeavyBoxThrusterWing &&
                    (u0 + u1) * 0.5f >= tipPodMinU)
                {
                    float tipHalf = Mathf.Max(armorThickness * 1.10f,
                        Mathf.Max(a.HalfThickness, b.HalfThickness) * 1.12f);
                    minY = Mathf.Min(minY, Mathf.Min(a.CenterY, b.CenterY) - tipHalf - 0.02f);
                    maxY = Mathf.Max(maxY, Mathf.Max(a.CenterY, b.CenterY) + tipHalf + 0.02f);
                }

                volumes.Add(CreateWingSectionBounds(sideSign, minChord, maxChord,
                    minY, maxY, -u0, -u1, 0.002f));
            }

            // Pylons are separate, accurately-sized solids. They no longer inflate an entire
            // station interval between the two hardpoints.
            float pylonDepth = Mathf.Clamp(armorThickness * 1.1f, 0.04f, 0.12f);
            float pylonChordLength = Mathf.Max(0.15f, profile.RootChord * 0.105f);
            float pylonSpanWidth = Mathf.Max(0.075f, profile.Span * 0.022f);
            for (int i = 0; i < WingHardpointLayout.GetCount(profile.Span,
                innerPayloadWidth, outerPayloadWidth); i++)
            {
                float u = WingHardpointLayout.GetSpan(profile, i, innerPayloadWidth, outerPayloadWidth);
                WingProfileStation station = profile.Sample(u);
                float chord = station.LeadingEdge + station.Chord * WingHardpointLayout.GetChordFraction(i);
                float lowerY = station.CenterY - station.HalfThickness * 0.22f - pylonDepth * 0.72f;
                float halfX = Mathf.Max(0.025f, pylonChordLength * 0.5f);
                float halfY = Mathf.Max(0.015f, pylonDepth * 0.5f);
                float halfZ = Mathf.Max(0.025f, pylonSpanWidth);
                Vector3 center = new Vector3(sideSign * chord, lowerY - pylonDepth * 0.5f, -u);
                volumes.Add(new Bounds(center, new Vector3(halfX * 2f, halfY * 2f, halfZ * 2f)));
            }

            // Auxiliary blades are independent solids with their own three loft stations.
            // Do not smear their spread over the primary wing or beyond 0.82 * Span.
            if (profile.Variant == WingVariant.TwinXWing)
            {
                AddAuxiliaryBladeClearanceVolumes(profile, sideSign, -1f, volumes);
                AddAuxiliaryBladeClearanceVolumes(profile, sideSign, 1f, volumes);
            }

            if (volumes.Count == 0)
                volumes.Add(new Bounds(Vector3.zero, new Vector3(0.001f, 0.001f, 0.001f)));
            return volumes;
        }

        private static void AddAuxiliaryBladeClearanceVolumes(WingProfile profile, float sideSign,
            float verticalSign, List<Bounds> volumes)
        {
            float start = profile.Span * 0.20f;
            float end = profile.Span * 0.82f;
            float[] fractions = { 0f, 0.42f, 1f };
            for (int i = 0; i < fractions.Length - 1; i++)
            {
                WingProfileStation a = GetAuxiliaryBladeStation(profile, fractions[i], verticalSign);
                WingProfileStation b = GetAuxiliaryBladeStation(profile, fractions[i + 1], verticalSign);
                float minChord = Mathf.Min(a.LeadingEdge, b.LeadingEdge);
                float maxChord = Mathf.Max(a.LeadingEdge + a.Chord, b.LeadingEdge + b.Chord);
                float minY = Mathf.Min(a.CenterY - a.HalfThickness, b.CenterY - b.HalfThickness) - 0.003f;
                float maxY = Mathf.Max(a.CenterY + a.HalfThickness, b.CenterY + b.HalfThickness) + 0.003f;
                volumes.Add(CreateWingSectionBounds(sideSign, minChord, maxChord,
                    minY, maxY, -a.Span, -b.Span, 0.002f));
            }
        }

        private static WingProfileStation GetAuxiliaryBladeStation(WingProfile profile,
            float t, float verticalSign)
        {
            float u = Mathf.Lerp(profile.Span * 0.20f, profile.Span * 0.82f, t);
            WingProfileStation baseStation = profile.Sample(u);
            float chord = baseStation.Chord * Mathf.Lerp(0.50f, 0.36f, t);
            float lead = baseStation.LeadingEdge + baseStation.Chord * Mathf.Lerp(0.20f, 0.45f, t);
            float spreadOffset = Mathf.Tan(profile.XWingSpreadDegrees * Mathf.Deg2Rad) *
                (u - profile.Span * 0.20f) * 0.42f;
            lead += verticalSign * spreadOffset;
            float half = baseStation.HalfThickness * 0.40f;
            float verticalSeparation = baseStation.HalfThickness + half + 0.025f +
                profile.RootChord * 0.10f * t;
            float y = baseStation.CenterY + verticalSign * verticalSeparation;
            return new WingProfileStation(u, lead, chord, half, y);
        }

        private static Bounds CreateWingSectionBounds(float sideSign, float minChord, float maxChord,
            float minY, float maxY, float z0, float z1, float zPadding)
        {
            float minX = sideSign > 0f ? minChord : -maxChord;
            float maxX = sideSign > 0f ? maxChord : -minChord;
            float minZ = Mathf.Min(z0, z1) - zPadding * 0.5f;
            float maxZ = Mathf.Max(z0, z1) + zPadding * 0.5f;
            return new Bounds(new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f,
                (minZ + maxZ) * 0.5f), new Vector3(Mathf.Max(0.001f, maxX - minX),
                Mathf.Max(0.001f, maxY - minY), Mathf.Max(0.001f, maxZ - minZ)));
        }

        private static Bounds CalculateLocalBounds(WingProfile profile, WingSide side, float armorThickness)
        {
            return CalculateLocalBounds(profile, side, armorThickness,
                WingHardpointLayout.NominalInnerWidth, WingHardpointLayout.NominalOuterWidth);
        }

        private static Bounds CalculateLocalBounds(WingProfile profile, WingSide side,
            float armorThickness, float innerPayloadWidth, float outerPayloadWidth)
        {
            return AggregateClearanceVolumes(CalculateClearanceVolumes(profile, side,
                armorThickness, innerPayloadWidth, outerPayloadWidth));
        }

        private static Bounds AggregateClearanceVolumes(IReadOnlyList<Bounds> volumes)
        {
            if (volumes == null || volumes.Count == 0)
                return new Bounds(Vector3.zero, new Vector3(0.001f, 0.001f, 0.001f));
            Bounds aggregate = volumes[0];
            for (int i = 1; i < volumes.Count; i++) aggregate.Encapsulate(volumes[i]);
            return aggregate;
        }

    }
}
