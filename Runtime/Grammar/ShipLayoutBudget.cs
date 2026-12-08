using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum SidePodWingLayoutMode
    {
        TandemByZ,
        ShoulderPod
    }

    public struct ShipTailZone
    {
        public readonly float AftZ;
        public readonly float RootZ;
        public readonly float Chord;

        public ShipTailZone(float aftZ, float rootZ, float chord)
        {
            AftZ = aftZ;
            RootZ = rootZ;
            Chord = chord;
        }
    }

    /// <summary>
    /// Top-down layout budget. The same normalized handles define parameter constraints and
    /// the Core mount stations, so a seed cannot independently move a pod, wing and cockpit
    /// into one another. This class does not grant collision permissions or relax validators.
    /// </summary>
    public static class ShipLayoutBudget
    {
        // Stage-2 geometric defaults. Kept here rather than on assembly classes so the
        // layout planner can allocate space without depending on any component builder.
        public const float NominalInnerOrdnanceWidth = 0.24f;
        public const float NominalOuterOrdnanceWidth = 0.26f;

        public static float GetMaximumSidePodHalfWidth(ShipParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            float width = ResolveDimension(parameters.HullLength * .16f * 1.12f,
                .24f, parameters.HullLength * .20f);
            return width * .5f + .01f;
        }

        public static float GetMaximumSidePodHalfHeight(ShipParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            float height = ResolveDimension(parameters.HullHeight * .32f * 1.12f,
                .18f, parameters.HullHeight * .42f);
            return height * .5f + .01f;
        }

        public static float GetMaximumSidePodLength(ShipParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            return ResolveDimension(parameters.HullLength * .36f * 1.12f,
                .55f, parameters.HullLength * .46f);
        }

        private static float ResolveDimension(float value, float minimum, float maximum)
        {
            return Mathf.Clamp(value, minimum, Mathf.Max(minimum, maximum));
        }

        public static int GetAllowedOrdnanceCount(float span, float innerWidth = NominalInnerOrdnanceWidth,
            float outerWidth = NominalOuterOrdnanceWidth)
        {
            if (float.IsNaN(span) || float.IsInfinity(span) || span <= 0f) return 0;
            float uMin = Mathf.Max(.32f * span, .45f);
            float uMax = .88f * span;
            float available = uMax - uMin;
            float required = .55f * (Mathf.Max(.01f, innerWidth) + Mathf.Max(.01f, outerWidth)) + .08f;
            if (available >= required) return 2;
            if (available >= .15f) return 1;
            return 0;
        }

        public static Vector3 GetCockpitDeckSocket(ShipParameters parameters,
            CoreArchitecture architecture, float railT, float footHalfWidth)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (!Enum.IsDefined(typeof(CoreArchitecture), architecture))
                throw new ArgumentOutOfRangeException(nameof(architecture));
            float z = architecture == CoreArchitecture.OrbitalSaucer
                ? 0f : GetCockpitRailStation(parameters, railT);
            Vector3 socket = GetDeckSocket(parameters, architecture, z, Mathf.Max(.02f, footHalfWidth));
            if (float.IsNaN(socket.y) || float.IsInfinity(socket.y))
                throw new InvalidOperationException("Cockpit rail resolved outside the physical hull deck.");
            return socket;
        }
        private const string RootSchemePrefix = "ship.root.grammar.";

        /// <summary>
        /// Kestrel-style integrated nacelles carry the wing on their outboard shoulder.
        /// Other architectures retain the fore/aft tandem rail to keep their authored silhouette.
        /// </summary>
        public static SidePodWingLayoutMode GetSidePodWingLayoutMode(CoreArchitecture architecture,
            bool includeSidePods)
        {
            return includeSidePods && architecture == CoreArchitecture.LegacyKestrel
                ? SidePodWingLayoutMode.ShoulderPod
                : SidePodWingLayoutMode.TandemByZ;
        }

        public static bool UsesShoulderPodLayout(ShipFamilyScheme scheme)
        {
            return scheme != null && scheme.IncludeSidePods && scheme.IncludeWings &&
                GetSidePodWingLayoutMode(scheme.CoreArchitecture, scheme.IncludeSidePods) == SidePodWingLayoutMode.ShoulderPod;
        }

        public static float GetTailChord(ShipParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            return Mathf.Max(.12f, parameters.HullLength * .12f);
        }

        /// <summary>Tail root datum; its aft edge is always 4 cm ahead of the engine/rear skin.</summary>
        public static ShipTailZone GetTailZone(ShipParameters parameters)
        {
            float halfLength = parameters.HullLength * .5f;
            float aftZ = -halfLength + .04f;
            float chord = Mathf.Min(GetTailChord(parameters), Mathf.Max(.08f, parameters.HullLength * .12f));
            return new ShipTailZone(aftZ, aftZ + chord, chord);
        }

        public static float GetTailRootStation(ShipParameters parameters)
        {
            return GetTailZone(parameters).RootZ;
        }

        public static float GetCockpitLength(ShipParameters parameters)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            // Reserve the longest authored cockpit variant (FighterBubbleCanopy) so every
            // scheme receives the same safe longitudinal rail even when the module is rerolled.
            return Mathf.Clamp(parameters.HullLength * .23f * parameters.CockpitScale,
                .28f, parameters.HullLength * .23f);
        }

        /// <summary>
        /// Analytic sweep limit evaluated against the engine envelope and (for tandem layouts)
        /// the SidePod outer edge. The result is expressed in the DNA WingSweep units; the
        /// 0.78 factor is the largest authored wing-variant sweep multiplier.
        /// </summary>
        public static Vector2 CalculateAnalyticWingSweepRange(ShipParameters parameters,
            CoreArchitecture architecture, bool includeSidePods, float sidePodRearZ, float wingRootStationZ)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            float span = Mathf.Max(.65f, parameters.WingSpan);
            float dihedralRadians = Mathf.Atan(parameters.WingDihedral);
            float cosDihedral = Mathf.Max(.05f, Mathf.Cos(Mathf.Abs(dihedralRadians)));
            HullFormEnvelope envelope = new HullFormEnvelope(parameters, architecture);
            float wingY = architecture == CoreArchitecture.VerticalBWing ? parameters.HullHeight * .18f : 0f;
            float zWingSocket = wingRootStationZ - parameters.WingRootChord * .5f;
            float wall = envelope.GetSideWallX(zWingSocket, wingY);
            if (wall <= 0f) return new Vector2(-.05f, .05f);
            float embed = Mathf.Clamp(parameters.ArmorThickness * .35f, .025f, .04f);
            float xWingSocket = wall - embed;

            float engineHalfWidth = Mathf.Max(parameters.ArmorThickness * 1.8f,
                parameters.HullWidth * .26f * parameters.EngineScale);
            float rEngine = engineHalfWidth + .05f;
            float uEngine = Mathf.Clamp((rEngine - xWingSocket + .12f) / cosDihedral,
                .05f * span, span);
            float engineChord = GetConservativeWingChord(parameters, uEngine);
            float sweepMaxAft = (span / Mathf.Max(.05f, uEngine)) *
                (zWingSocket + parameters.HullLength * .5f - .04f - engineChord);

            float sweepMinForward = -1.5f;
            if (includeSidePods && GetSidePodWingLayoutMode(architecture, true) == SidePodWingLayoutMode.TandemByZ)
            {
                // sidePodRearZ is the rear root station; the pod shell extends +Z from it.
                float podWall = envelope.GetSideWallX(sidePodRearZ, 0f);
                float podHalfWidth = GetMaximumSidePodHalfWidth(parameters);
                float podEmbed = Mathf.Clamp(parameters.ArmorThickness * .35f, .025f, .04f);
                // The SidePod root is inset by one half-width and its outer edge extends
                // another half-width beyond that root: wall + 2*halfWidth - embed.
                float xPodOut = podWall + 2f * podHalfWidth - podEmbed;
                float uPod = Mathf.Clamp((xPodOut - xWingSocket + .12f) / cosDihedral,
                    .05f * span, span);
                float gap = Mathf.Max(.05f, .015f * parameters.HullLength);
                sweepMinForward = (span / Mathf.Max(.05f, uPod)) *
                    (zWingSocket - sidePodRearZ + gap);
            }

            // The signed interval permits forward sweep only up to the pod and aft sweep
            // only up to the engine. It is not symmetrically collapsed to the smaller bound.
            float minimum = Mathf.Clamp(sweepMinForward, -1.5f, 1.5f);
            float maximum = Mathf.Clamp(sweepMaxAft, -1.5f, 1.5f);
            if (maximum < minimum)
            {
                float midpoint = (minimum + maximum) * .5f;
                minimum = midpoint;
                maximum = midpoint;
            }
            return new Vector2(minimum, maximum);
        }

        // Kept for callers that need a symmetric conservative sweep ceiling.
        public static float CalculateAnalyticWingSweepLimit(ShipParameters parameters,
            CoreArchitecture architecture, bool includeSidePods, float sidePodRootZ, float wingRootZ)
        {
            Vector2 range = CalculateAnalyticWingSweepRange(parameters, architecture,
                includeSidePods, sidePodRootZ, wingRootZ);
            return Mathf.Min(Mathf.Abs(range.x), Mathf.Abs(range.y));
        }

        private static float GetConservativeWingChord(ShipParameters parameters, float spanPosition)
        {
            float t = Mathf.Clamp01(spanPosition / Mathf.Max(.05f, parameters.WingSpan));
            float root = Mathf.Max(.35f, parameters.WingRootChord * 1.07f);
            float tip = Mathf.Max(.12f, parameters.WingTipChord * 1.28f);
            return Mathf.Lerp(root, tip, t);
        }

        public static ShipParameters ConstrainParameters(ShipParameters source,
            ShipFamilyScheme scheme, CoreArchitecture architecture)
        {
            return ConstrainParameters(source, scheme, architecture, 0);
        }

        public static ShipParameters ConstrainParameters(ShipParameters source,
            ShipFamilyScheme scheme, CoreArchitecture architecture, int masterSeed)
        {
            if (scheme == null) throw new ArgumentNullException(nameof(scheme));
            return ConstrainParameters(source, scheme, architecture,
                SeedVariationProfile.CreateHandles(masterSeed, scheme.SchemeId));
        }

        /// <summary>
        /// Stage-2 constraint pass. The normalized handles are supplied by the caller; this
        /// method never reads a seed and never mutates HullLength/HullWidth/HullHeight.
        /// </summary>
        public static ShipParameters ConstrainParameters(ShipParameters source,
            ShipFamilyScheme scheme, CoreArchitecture architecture, ShipLayoutSeedHandles handles)
        {
            if (scheme == null) throw new ArgumentNullException(nameof(scheme));
            return ConstrainParameters(source, scheme.Family, architecture,
                scheme.IncludeWings, scheme.IncludeSidePods, handles);
        }

        /// <summary>
        /// Layout-only overload used by Stage 2. It accepts structural flags, never a family
        /// scheme or module catalogue object, so component IDs cannot leak into the layout plan.
        /// </summary>
        public static ShipParameters ConstrainParameters(ShipParameters source, ShipFamily family,
            CoreArchitecture architecture, bool includeWings, bool includeSidePods,
            ShipLayoutSeedHandles handles)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            ShipParameterValues v = source.Values;
            // The seed controls only normalized fitting drivers. Wing dimensions are given a
            // bounded variation window and then clamped against the actual longitudinal rail.
            v.wingSpan *= Mathf.Lerp(.94f, 1.06f, Mathf.Clamp01(handles.WingSpanT));
            v.wingRootChord *= Mathf.Lerp(.95f, 1.05f, Mathf.Clamp01(handles.WingChordT));
            v.wingTipChord *= Mathf.Lerp(.95f, 1.05f, Mathf.Clamp01(handles.WingChordT));
            v.wingSweep *= Mathf.Lerp(.85f, 1.15f, Mathf.Clamp01(handles.WingSweepRatio));
            v.wingDihedral = Mathf.Tan(Mathf.Lerp(-12f, 12f,
                Mathf.Clamp01(handles.DihedralT)) * Mathf.Deg2Rad);
            float length = Mathf.Max(2f, v.hullLength);
            float halfLength = length * .5f;
            float gap = Mathf.Max(.05f, .015f * length);
            float flangeDepth = Mathf.Max(2f * v.armorThickness, .08f);
            float aftSkin = -halfLength + .04f;

            v.wingSpan = includeWings ? Mathf.Clamp(v.wingSpan, .65f, 18f) : 0f;
            v.wingRootChord = includeWings
                ? Mathf.Clamp(v.wingRootChord, .35f, Mathf.Min(8f, length * .36f)) : v.wingRootChord;
            v.wingTipChord = includeWings
                ? Mathf.Clamp(v.wingTipChord, .12f, Mathf.Min(v.wingRootChord * .82f, length * .24f)) : v.wingTipChord;
            v.wingDihedral = Mathf.Clamp(v.wingDihedral,
                -Mathf.Tan(12f * Mathf.Deg2Rad), Mathf.Tan(12f * Mathf.Deg2Rad));

            ShipParameters dimensions = new ShipParameters(v);
            bool shoulderMode = includeSidePods && includeWings &&
                GetSidePodWingLayoutMode(architecture, includeSidePods) == SidePodWingLayoutMode.ShoulderPod;
            float podRoot = includeSidePods
                ? GetSidePodRootStation(dimensions, handles.SidePodRailT)
                : float.PositiveInfinity;
            if (shoulderMode)
            {
                float maximumShoulderChord = GetMaximumSidePodLength(dimensions) * .85f;
                v.wingRootChord = Mathf.Min(v.wingRootChord, maximumShoulderChord);
                v.wingTipChord = Mathf.Min(v.wingTipChord, v.wingRootChord * .82f);
            }
            // Both ends of the sweep envelope are budgeted before a station is selected.
            // The previous one-sided rail let a forward-swept tip cross the nose plane and
            // collapsed an impossible interval to a point outside the actual hull.
            if (includeWings)
            {
                float baseMinZ = aftSkin + .08f + v.wingRootChord * .50f;
                float baseMaxZ = includeSidePods && !shoulderMode
                    ? podRoot - gap - .035f * v.wingRootChord - v.wingRootChord * .50f
                    : halfLength - flangeDepth - gap - v.wingRootChord * .50f;
                float sweepDenominator = Mathf.Max(.65f, v.wingSpan * .82f) * 2f;
                float availableSweepRatio = Mathf.Max(0f, baseMaxZ - baseMinZ) / sweepDenominator;
                v.wingSweep = Mathf.Clamp(v.wingSweep, -availableSweepRatio, availableSweepRatio);
                float sweepRun = Mathf.Abs(v.wingSweep) * v.wingSpan * .82f;
                float minimumWingZ = baseMinZ + sweepRun;
                float maximumWingZ = baseMaxZ - sweepRun;

                if (maximumWingZ < minimumWingZ)
                {
                    // Prioritize a usable physical wing root over preserving an impossible
                    // sweep/chord request. The resulting interval remains inside both rails.
                    v.wingSweep = 0f;
                    float chordBudget = Mathf.Max(.35f,
                        (baseMaxZ - (aftSkin + .08f)) * .92f);
                    v.wingRootChord = Mathf.Min(v.wingRootChord, chordBudget);
                    v.wingTipChord = Mathf.Min(v.wingTipChord, v.wingRootChord * .82f);
                    baseMinZ = aftSkin + .08f + v.wingRootChord * .50f;
                    baseMaxZ = includeSidePods && !shoulderMode
                        ? podRoot - gap - .035f * v.wingRootChord - v.wingRootChord * .50f
                        : halfLength - flangeDepth - gap - v.wingRootChord * .50f;
                    minimumWingZ = baseMinZ;
                    maximumWingZ = Mathf.Max(baseMinZ, baseMaxZ);
                }

                float provisionalWingZ = Mathf.Lerp(minimumWingZ, maximumWingZ,
                    Mathf.Clamp01(handles.WingRailT));
                Vector2 analyticSweepRange = CalculateAnalyticWingSweepRange(new ShipParameters(v),
                    architecture, includeSidePods, podRoot, provisionalWingZ);

                // Do not let the later analytic clamp re-expand a sweep that the longitudinal
                // rail has already reduced. Both constraints are hard limits: the final value
                // must fit the physical fore/aft interval and the Engine/SidePod clearance range.
                float railSweepMin = -availableSweepRatio;
                float railSweepMax = availableSweepRatio;
                float allowedSweepMin = Mathf.Max(railSweepMin, analyticSweepRange.x);
                float allowedSweepMax = Mathf.Min(railSweepMax, analyticSweepRange.y);
                if (allowedSweepMin <= allowedSweepMax)
                {
                    v.wingSweep = Mathf.Clamp(v.wingSweep, allowedSweepMin, allowedSweepMax);
                }
                else
                {
                    // No signed sweep satisfies both envelopes at the requested rail. A
                    // zero-sweep root is the only non-expanding safe fallback; subsequent
                    // Stage-2 wall/OBB checks still reject it if the actual hull has no seat.
                    v.wingSweep = 0f;
                }
            }
            v.wingRailT = Mathf.Clamp01(handles.WingRailT);
            v.cockpitRailT = Mathf.Clamp01(handles.CockpitRailT);
            v.sidePodRailT = Mathf.Clamp01(handles.SidePodRailT);
            v.layoutRailsInitialized = true;
            v.engineScale = Mathf.Clamp(v.engineScale, .55f, 1.45f);
            v.cockpitScale = Mathf.Clamp(v.cockpitScale, .65f, 1.35f);
            return new ShipParameters(v);
        }

        public static ShipParameters ConstrainParameters(ShipParameters source, ShipBlueprintV6 blueprint)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (blueprint == null || blueprint.DNA == null || blueprint.Root == null) return source;
            string schemeId = string.Empty;
            if (!string.IsNullOrEmpty(blueprint.Root.ModuleId) &&
                blueprint.Root.ModuleId.StartsWith(RootSchemePrefix, StringComparison.Ordinal))
                schemeId = blueprint.Root.ModuleId.Substring(RootSchemePrefix.Length);
            if (string.IsNullOrEmpty(schemeId)) return source;
            ShipFamilyScheme scheme = FamilyCatalog.FindScheme(blueprint.DNA.Family, schemeId);
            return scheme == null ? source : ConstrainParameters(source, scheme,
                scheme.CoreArchitecture, GetHandlesForBlueprint(blueprint));
        }

        public static ShipLayoutSeedHandles GetHandlesForBlueprint(ShipBlueprintV6 blueprint)
        {
            if (blueprint == null || blueprint.DNA == null) return SeedVariationProfile.CreateHandles(0, string.Empty);
            string schemeId = string.Empty;
            if (blueprint.Root != null && !string.IsNullOrEmpty(blueprint.Root.ModuleId) &&
                blueprint.Root.ModuleId.StartsWith(RootSchemePrefix, StringComparison.Ordinal))
                schemeId = blueprint.Root.ModuleId.Substring(RootSchemePrefix.Length);
            ShipLayoutSeedHandles handles = SeedVariationProfile.CreateHandles(blueprint.DNA.Seed, schemeId);
            ShipParameterValues values = blueprint.DNA.Parameters.Values;
            handles.WingRailT = Mathf.Clamp01(values.wingRailT);
            handles.CockpitRailT = Mathf.Clamp01(values.cockpitRailT);
            handles.SidePodRailT = Mathf.Clamp01(values.sidePodRailT);
            return handles;
        }

        public static float GetSidePodRootStation(ShipParameters parameters, float railT)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            float halfLength = parameters.HullLength * .5f;
            float rearLimit = -halfLength + .04f;
            float flangeDepth = Mathf.Max(parameters.ArmorThickness * 2f, .08f);
            float podLength = GetMaximumSidePodLength(parameters);
            float frontLimit = halfLength - flangeDepth - .04f - podLength;
            if (frontLimit < rearLimit) return rearLimit;
            // Keep side nacelles in the forward/mid rail so the wing can occupy a separate
            // aft interval. The incoming 0..1 handle remains normalized; this safety window
            // leaves a forward flange margin and guarantees a useful rear wing rail.
            float safeRail = Mathf.Lerp(.74f, .95f, Mathf.Clamp01(railT));
            return Mathf.Lerp(rearLimit, frontLimit, safeRail);
        }

        public static float GetWingRootStation(ShipParameters parameters, bool includeSidePods,
            float sidePodRootStation, float wingRailT)
        {
            return GetWingRootStation(parameters, CoreArchitecture.LegacyKestrel,
                includeSidePods, sidePodRootStation, wingRailT);
        }

        public static float GetWingRootStation(ShipParameters parameters, CoreArchitecture architecture,
            bool includeSidePods, float sidePodRootStation, float wingRailT)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            float halfLength = parameters.HullLength * .5f;
            float aftSkin = -halfLength + .04f;
            float gap = Mathf.Max(.05f, .015f * parameters.HullLength);
            float flangeDepth = Mathf.Max(parameters.ArmorThickness * 2f, .08f);
            float sweepRun = Mathf.Abs(parameters.WingSweep) * parameters.WingSpan * .82f;
            float rootChord = Mathf.Max(.35f, parameters.WingRootChord);
            float minZ = aftSkin + .04f + rootChord * .50f + sweepRun;
            bool tandem = includeSidePods && GetSidePodWingLayoutMode(architecture, true) == SidePodWingLayoutMode.TandemByZ;
            float maxZ = tandem
                ? sidePodRootStation - gap - .035f * rootChord - sweepRun
                : halfLength - flangeDepth - gap - rootChord * .50f - sweepRun;
            // A reversed sweep-expanded interval means the requested sweep cannot fit. The
            // unswept structural rail is still the only safe fallback; never pass reversed
            // min/max arguments to Mathf.Clamp (Unity's result is not a valid interval clamp).
            if (maxZ < minZ)
            {
                float unsweptMin = aftSkin + .04f + rootChord * .5f;
                float unsweptMax = halfLength - flangeDepth - gap - rootChord * .5f;
                if (tandem)
                    unsweptMax = Mathf.Min(unsweptMax,
                        sidePodRootStation - gap - .035f * rootChord - rootChord * .5f);
                if (unsweptMax < unsweptMin)
                    return (unsweptMin + unsweptMax) * .5f;
                return Mathf.Lerp(unsweptMin, unsweptMax, Mathf.Clamp01(wingRailT));
            }
            return Mathf.Lerp(minZ, maxZ, Mathf.Clamp01(wingRailT));
        }

        public static bool TryGetSideWallRange(ShipParameters parameters, CoreArchitecture architecture,
            float zMin, float zMax, float yMin, float yMax, out float minWall, out float maxWall,
            int zSamples = 9, int ySamples = 5)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (zSamples < 2) throw new ArgumentOutOfRangeException(nameof(zSamples));
            if (ySamples < 2) throw new ArgumentOutOfRangeException(nameof(ySamples));
            minWall = float.PositiveInfinity;
            maxWall = float.NegativeInfinity;
            HullFormEnvelope envelope = new HullFormEnvelope(parameters, architecture);
            for (int zi = 0; zi < zSamples; zi++)
            {
                float z = Mathf.Lerp(zMin, zMax, zi / (float)(zSamples - 1));
                for (int yi = 0; yi < ySamples; yi++)
                {
                    float y = Mathf.Lerp(yMin, yMax, yi / (float)(ySamples - 1));
                    float wall = envelope.GetSideWallX(z, y);
                    if (wall <= 0f || float.IsNaN(wall) || float.IsInfinity(wall))
                    {
                        minWall = float.PositiveInfinity;
                        maxWall = float.NegativeInfinity;
                        return false; // The complete mounting footprint must lie on real hull surface.
                    }
                    minWall = Mathf.Min(minWall, wall);
                    maxWall = Mathf.Max(maxWall, wall);
                }
            }
            return !float.IsInfinity(minWall) && !float.IsInfinity(maxWall);
        }

        public static Vector3 GetSideWallSocket(ShipParameters parameters,
            CoreArchitecture architecture, float z, float y)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            HullFormEnvelope envelope = new HullFormEnvelope(parameters, architecture);
            float wall = envelope.GetSideWallX(z, y);
            float embed = Mathf.Clamp(Mathf.Max(.025f, parameters.ArmorThickness * .35f), .025f, .04f);
            if (wall <= embed)
                throw new InvalidOperationException("No mountable physical side wall exists at the requested layout station.");
            return new Vector3(wall - embed, y, z);
        }

        public static Vector3 GetDeckSocket(ShipParameters parameters,
            CoreArchitecture architecture, float z, float footHalfWidth)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            HullFormEnvelope envelope = new HullFormEnvelope(parameters, architecture);
            float edgeX = Mathf.Max(0f, footHalfWidth * .85f);
            float edgeDeck = envelope.GetDeckY(z, edgeX);
            float centreDeck = envelope.GetDeckY(z, 0f);
            if (float.IsNegativeInfinity(edgeDeck) || float.IsNegativeInfinity(centreDeck))
                throw new InvalidOperationException("No physical deck exists under the requested component footprint.");
            return new Vector3(0f, edgeDeck - .01f, z);
        }

        public static float GetCockpitRailStation(ShipParameters parameters, float railT)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            float length = parameters.HullLength;
            float gap = Mathf.Max(.05f, .015f * length);
            float flange = Mathf.Max(2f * parameters.ArmorThickness, .08f);
            ShipTailZone tail = GetTailZone(parameters);
            float cockpitLength = GetCockpitLength(parameters);
            float cockpitBudget = Mathf.Max(.35f, length * .5f - flange - tail.RootZ - 2f * gap);
            cockpitLength = Mathf.Min(cockpitLength, cockpitBudget);
            float minZ = tail.RootZ + gap + .5f * cockpitLength;
            float maxZ = length * .5f - flange - gap - .5f * cockpitLength;
            if (maxZ < minZ)
            {
                float midpoint = (tail.RootZ + length * .5f - flange) * .5f;
                return midpoint;
            }
            return Mathf.Lerp(minZ, maxZ, Mathf.Clamp01(railT));
        }

        public static int GetOrdnancePylonCount(ShipParameters parameters,
            string innerModuleId, string outerModuleId)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            float innerWidth = OrdnanceAssembly.GetLateralWidth(parameters, innerModuleId);
            float outerWidth = OrdnanceAssembly.GetLateralWidth(parameters, outerModuleId);
            if (innerWidth <= 0f) innerWidth = NominalInnerOrdnanceWidth;
            if (outerWidth <= 0f) outerWidth = NominalOuterOrdnanceWidth;
            return GetAllowedOrdnanceCount(parameters.WingSpan, innerWidth, outerWidth);
        }

        public static bool ShouldSuppressInnerOrdnance(ShipParameters parameters, string moduleId)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            return GetOrdnancePylonCount(parameters, moduleId, ShipGrammarResolver.NoneModuleId) == 0;
        }

        public static bool ShouldSuppressOuterOrdnance(ShipParameters parameters, string moduleId)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (string.IsNullOrEmpty(moduleId) || moduleId == ShipGrammarResolver.NoneModuleId) return true;
            return GetAllowedOrdnanceCount(parameters.WingSpan,
                NominalInnerOrdnanceWidth,
                OrdnanceAssembly.GetLateralWidth(parameters, moduleId)) < 2;
        }

    }
}
