using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    public enum WingVariant
    {
        ForwardSweptKestrel,
        SweptDeltaFighter,
        TwinXWing,
        TiePanelWing,
        HeavyBoxThrusterWing
    }

    public enum WingSide
    {
        Left,
        Right
    }

    /// <summary>One chord/thickness section in the wing-local span/chord coordinate system.</summary>
    [Serializable]
    public struct WingProfileStation
    {
        public float Span { get; private set; }
        public float LeadingEdge { get; private set; }
        public float Chord { get; private set; }
        public float HalfThickness { get; private set; }
        public float CenterY { get; private set; }

        public WingProfileStation(float span, float leadingEdge, float chord, float halfThickness, float centerY)
        {
            if (!IsFinite(span) || !IsFinite(leadingEdge) || !IsFinite(chord) ||
                !IsFinite(halfThickness) || !IsFinite(centerY))
                throw new ArgumentException("Wing station values must be finite.");
            if (span < 0f || chord <= 0.01f || halfThickness <= 0.001f)
                throw new ArgumentOutOfRangeException(nameof(span), "Wing station dimensions are outside the valid range.");
            Span = span;
            LeadingEdge = leadingEdge;
            Chord = chord;
            HalfThickness = halfThickness;
            CenterY = centerY;
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    /// <summary>
    /// Immutable parametric wing description. Canonical 2D coordinates are (U=span, V=chord).
    /// Generated Unity mesh coordinates map to (X=V, Y=thickness, Z=-U).
    /// Left-side assembly mirrors V in local X so its leading edge still faces ship +Z.
    /// </summary>
    public sealed class WingProfile
    {
        private readonly WingProfileStation[] stations;
        private readonly ReadOnlyCollection<WingProfileStation> readOnlyStations;

        public WingVariant Variant { get; private set; }
        public float Span { get; private set; }
        public float RootChord { get; private set; }
        public float TipChord { get; private set; }
        public float SweepAtTip { get; private set; }
        public float PanelLift { get; private set; }
        public float RecessDepth { get; private set; }
        public float XWingSpreadDegrees { get; private set; }
        public Vector2 EnergyWindowCenter { get; private set; }
        public Profile2D Planform { get; private set; }
        public Profile2D EnergyWindow { get; private set; }
        public Profile2D AccentPanel { get; private set; }
        public Profile2D GoldRootPanel { get; private set; }
        public IReadOnlyList<WingProfileStation> Stations { get { return readOnlyStations; } }

        private WingProfile(WingVariant variant, WingProfileStation[] source, float span,
            float rootChord, float tipChord, float sweepAtTip, float panelLift, float recessDepth,
            Vector2 energyWindowCenter, Profile2D planform, Profile2D energyWindow, Profile2D accentPanel, Profile2D goldRootPanel,
            float xWingSpreadDegrees)
        {
            Variant = variant;
            stations = (WingProfileStation[])source.Clone();
            readOnlyStations = Array.AsReadOnly(stations);
            Span = span;
            RootChord = rootChord;
            TipChord = tipChord;
            SweepAtTip = sweepAtTip;
            PanelLift = panelLift;
            RecessDepth = recessDepth;
            XWingSpreadDegrees = xWingSpreadDegrees;
            EnergyWindowCenter = energyWindowCenter;
            Planform = planform;
            EnergyWindow = energyWindow;
            AccentPanel = accentPanel;
            GoldRootPanel = goldRootPanel;
        }

        public static WingProfile Create(WingVariant variant, ShipParameters parameters, SeedContext random = null)
        {
            if (!Enum.IsDefined(typeof(WingVariant), variant)) throw new ArgumentOutOfRangeException(nameof(variant));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));

            float span = Mathf.Max(0.65f, parameters.WingSpan);
            float rootChord = Mathf.Max(0.35f, parameters.WingRootChord);
            float tipChord = Mathf.Max(0.20f, parameters.WingTipChord);
            // Master-seed dimensional variation is already baked into ShipParameters.
            // Do not multiply sweep/chord by a second independent factor here, which would
            // exceed the authored +/-20% geometry window and make DNA sliders non-predictable.
            float sweepInput = Mathf.Clamp(parameters.WingSweep, -1.5f, 1.5f);
            float sweepMultiplier;
            float tipChordMultiplier;
            float rootThicknessMultiplier;

            switch (variant)
            {
                case WingVariant.ForwardSweptKestrel:
                    // Positive chord offset moves aft after SocketFrame attachment; forward sweep is negative.
                    sweepMultiplier = -0.50f;
                    tipChordMultiplier = 0.90f;
                    rootThicknessMultiplier = 1.42f;
                    break;
                case WingVariant.SweptDeltaFighter:
                    sweepMultiplier = 0.78f;
                    tipChordMultiplier = 1.10f;
                    rootThicknessMultiplier = 1.28f;
                    break;
                case WingVariant.TwinXWing:
                    sweepMultiplier = 0.28f;
                    tipChordMultiplier = 0.78f;
                    rootThicknessMultiplier = 1.18f;
                    break;
                case WingVariant.TiePanelWing:
                    sweepMultiplier = 0.08f;
                    tipChordMultiplier = 1.22f;
                    rootThicknessMultiplier = 1.10f;
                    break;
                case WingVariant.HeavyBoxThrusterWing:
                    sweepMultiplier = 0.36f;
                    tipChordMultiplier = 1.28f;
                    rootThicknessMultiplier = 1.72f;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(variant));
            }

            float sweep = sweepInput * span * sweepMultiplier;
            float resolvedTipChord = Mathf.Clamp(tipChord * tipChordMultiplier, 0.18f, 8f);
            float baseHalfThickness = Mathf.Max(parameters.ArmorThickness * 1.25f, rootChord * 0.055f);
            float rootHalfThickness = baseHalfThickness * rootThicknessMultiplier;
            float tipHalfThickness = Mathf.Max(parameters.ArmorThickness * 0.35f, rootHalfThickness * 0.34f);
            float dihedral = parameters.WingDihedral;

            List<WingProfileStation> stationList = new List<WingProfileStation>(5);
            // The first short, oversized section is the integrated root collar. It transitions
            // into the aerodynamic planform instead of being a separately positioned plate.
            stationList.Add(new WingProfileStation(0f, -rootChord * 0.035f,
                rootChord * 1.07f, rootHalfThickness * 1.28f, 0f));
            stationList.Add(new WingProfileStation(span * 0.12f, 0f,
                rootChord, rootHalfThickness, dihedral * span * 0.12f));
            stationList.Add(new WingProfileStation(span * 0.38f, sweep * 0.38f,
                Mathf.Lerp(rootChord, resolvedTipChord, 0.40f), Mathf.Lerp(rootHalfThickness, tipHalfThickness, 0.40f), dihedral * span * 0.38f));
            stationList.Add(new WingProfileStation(span * 0.72f, sweep * 0.72f,
                Mathf.Lerp(rootChord, resolvedTipChord, 0.78f), Mathf.Lerp(rootHalfThickness, tipHalfThickness, 0.78f), dihedral * span * 0.72f));
            stationList.Add(new WingProfileStation(span, sweep,
                resolvedTipChord, tipHalfThickness, dihedral * span));

            WingProfileStation[] stations = stationList.ToArray();
            Profile2D planform = BuildPlanform(stations);

            // Fixed normalized panel anchor: material details may not perturb fitted geometry.
            float windowU = Mathf.Clamp(span * 0.55f, span * 0.42f, span * 0.64f);
            float windowFraction = 0.55f;
            float semiStraight = span * 0.105f;
            float radiusU = span * 0.055f;
            float windowMinU = windowU - semiStraight - radiusU;
            float windowMaxU = windowU + semiStraight + radiusU;
            float minWindowChord = Mathf.Min(Sample(stations, windowMinU).Chord, Sample(stations, windowMaxU).Chord);
            for (int i = 0; i < stations.Length; i++)
                if (stations[i].Span >= windowMinU && stations[i].Span <= windowMaxU)
                    minWindowChord = Mathf.Min(minWindowChord, stations[i].Chord);
            float radiusV = Mathf.Max(0.006f, minWindowChord * 0.105f);
            Profile2D window = BuildSweepAlignedCapsule(stations, windowU, windowFraction,
                semiStraight, radiusU, radiusV);
            WingProfileStation windowStation = Sample(stations, windowU);
            float windowV = windowStation.LeadingEdge + windowStation.Chord * windowFraction;

            if (!IsProfileContained(planform, window, MeshGeometryTolerance.Position))
                throw new InvalidOperationException("Wing energy window is not contained in its armor planform.");

            Profile2D accent = BuildAccentPanel(stations);
            if (!IsProfileContained(planform, accent, MeshGeometryTolerance.Position))
                throw new InvalidOperationException("Wing red armor accent is not contained in its planform.");
            Profile2D goldRoot = BuildGoldRootPanel(stations);
            if (!IsProfileContained(planform, goldRoot, MeshGeometryTolerance.Position))
                throw new InvalidOperationException("Wing gold root panel is not contained in its planform.");

            // Physical standoff is intentionally much larger than a depth-buffer epsilon.
            // This keeps independently triangulated armor overlays clear of the lofted airfoil skin.
            float panelLift = Mathf.Max(0.018f, parameters.ArmorThickness * 0.25f);
            float recessDepth = Mathf.Min(panelLift * 0.58f, rootHalfThickness * 0.16f);
            float xWingSpread = variant == WingVariant.TwinXWing ? 26f : 0f;
            return new WingProfile(variant, stations, span, rootChord, resolvedTipChord, sweep,
                panelLift, recessDepth, new Vector2(windowU, windowV), planform, window, accent, goldRoot, xWingSpread);
        }

        internal static bool IsProfileContained(Profile2D outer, Profile2D inner, float tolerance)
        {
            if (outer == null || inner == null || outer.Count < 3 || inner.Count < 3) return false;
            IReadOnlyList<Vector2> outerPoints = outer.Points;
            IReadOnlyList<Vector2> innerPoints = inner.Points;
            for (int i = 0; i < innerPoints.Count; i++)
            {
                Vector2 a = innerPoints[i];
                Vector2 b = innerPoints[(i + 1) % innerPoints.Count];
                for (int sample = 0; sample <= 4; sample++)
                {
                    Vector2 point = Vector2.Lerp(a, b, sample * 0.25f);
                    if (!PointInPolygonOrBoundary(point, outerPoints, tolerance)) return false;
                }
            }
            return Mathf.Abs(inner.SignedArea) < Mathf.Abs(outer.SignedArea) - tolerance;
        }

        private static bool PointInPolygonOrBoundary(Vector2 point, IReadOnlyList<Vector2> polygon, float tolerance)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector2 a = polygon[j], b = polygon[i];
                Vector2 edge = b - a;
                float edgeLengthSq = edge.sqrMagnitude;
                if (edgeLengthSq > 1e-12f)
                {
                    float t = Mathf.Clamp01(Vector2.Dot(point - a, edge) / edgeLengthSq);
                    if (Vector2.Distance(point, a + edge * t) <= tolerance) return true;
                }
                if ((a.y > point.y) != (b.y > point.y))
                {
                    float x = a.x + (point.y - a.y) * (b.x - a.x) / (b.y - a.y);
                    if (point.x < x) inside = !inside;
                }
            }
            return inside;
        }

        public WingProfileStation Sample(float spanPosition) { return Sample(stations, spanPosition); }

        internal static WingProfileStation Sample(IReadOnlyList<WingProfileStation> values, float spanPosition)
        {
            if (values == null || values.Count == 0) throw new ArgumentException("Wing stations are required.", nameof(values));
            float u = Mathf.Clamp(spanPosition, values[0].Span, values[values.Count - 1].Span);
            for (int i = 0; i < values.Count - 1; i++)
            {
                WingProfileStation a = values[i];
                WingProfileStation b = values[i + 1];
                if (u <= b.Span)
                {
                    float t = Mathf.InverseLerp(a.Span, b.Span, u);
                    return new WingProfileStation(u,
                        Mathf.Lerp(a.LeadingEdge, b.LeadingEdge, t),
                        Mathf.Lerp(a.Chord, b.Chord, t),
                        Mathf.Lerp(a.HalfThickness, b.HalfThickness, t),
                        Mathf.Lerp(a.CenterY, b.CenterY, t));
                }
            }
            return values[values.Count - 1];
        }

        internal static Profile2D BuildPlanform(IReadOnlyList<WingProfileStation> source)
        {
            List<Vector2> points = new List<Vector2>(source.Count * 2);
            for (int i = 0; i < source.Count; i++)
                points.Add(new Vector2(source[i].Span, source[i].LeadingEdge));
            for (int i = source.Count - 1; i >= 0; i--)
                points.Add(new Vector2(source[i].Span, source[i].LeadingEdge + source[i].Chord));
            return CreateNormalized("profile.wing.planform.v1", ProfileKind.Custom, points);
        }

        /// <summary>
        /// Builds a capsule in (span, chord-fraction) parameter space and maps it through the
        /// interpolated planform stations. The contour follows sweep and remains inside the
        /// leading/trailing edges even for extreme span, chord and sweep values.
        /// </summary>
        private static Profile2D BuildSweepAlignedCapsule(
            IReadOnlyList<WingProfileStation> source, float centerU, float chordFraction,
            float halfStraight, float radiusU, float radiusV)
        {
            if (source == null || source.Count < 2) throw new ArgumentException("At least two wing stations are required.", nameof(source));
            if (halfStraight < 0f || radiusU <= 0f || radiusV <= 0f) throw new ArgumentOutOfRangeException(nameof(radiusU));

            // Construct in parameter space (span, chord fraction), not world chord units.
            // Mapping every contour point through Sample follows sweep and chord taper, including
            // extreme profiles where a world-space ellipse could protrude beyond either edge.
            float minU = source[0].Span, maxU = source[source.Count - 1].Span;
            float startU = Mathf.Clamp(centerU - halfStraight, minU + radiusU, maxU - radiusU);
            float endU = Mathf.Clamp(centerU + halfStraight, minU + radiusU, maxU - radiusU);
            if (endU < startU) { float mid = Mathf.Clamp(centerU, minU + radiusU, maxU - radiusU); startU = endU = mid; }
            float maxChord = Mathf.Max(Sample(source, startU).Chord, Sample(source, endU).Chord);
            for (int i = 0; i < source.Count; i++)
                if (source[i].Span >= startU - radiusU && source[i].Span <= endU + radiusU)
                    maxChord = Mathf.Max(maxChord, source[i].Chord);
            float radiusFraction = Mathf.Min(0.12f, radiusV / Mathf.Max(maxChord, 0.0001f));
            float fraction = Mathf.Clamp(chordFraction, radiusFraction + 0.015f, 1f - radiusFraction - 0.015f);
            const int capSegments = 12;
            List<Vector2> parameterPoints = new List<Vector2>((capSegments + 1) * 2);
            for (int i = 0; i <= capSegments; i++)
            {
                float angle = Mathf.Lerp(-90f, 90f, i / (float)capSegments) * Mathf.Deg2Rad;
                parameterPoints.Add(new Vector2(endU + Mathf.Cos(angle) * radiusU, fraction + Mathf.Sin(angle) * radiusFraction));
            }
            for (int i = 0; i <= capSegments; i++)
            {
                float angle = Mathf.Lerp(90f, 270f, i / (float)capSegments) * Mathf.Deg2Rad;
                parameterPoints.Add(new Vector2(startU + Mathf.Cos(angle) * radiusU, fraction + Mathf.Sin(angle) * radiusFraction));
            }
            // Insert every planform station crossed by a capsule edge before mapping. This
            // keeps polygon edges aligned with the piecewise-linear station interpolation at
            // the 0.38 / 0.72 span breaks instead of cutting across a planform kink.
            List<Vector2> splitParameterPoints = new List<Vector2>(parameterPoints.Count + source.Count);
            for (int i = 0; i < parameterPoints.Count; i++)
            {
                Vector2 a = parameterPoints[i];
                Vector2 b = parameterPoints[(i + 1) % parameterPoints.Count];
                splitParameterPoints.Add(a);
                if (Mathf.Abs(b.x - a.x) < 0.000001f) continue;
                for (int stationIndex = 1; stationIndex < source.Count - 1; stationIndex++)
                {
                    float stationU = source[stationIndex].Span;
                    if ((stationU > Mathf.Min(a.x, b.x) + 0.000001f) && (stationU < Mathf.Max(a.x, b.x) - 0.000001f))
                    {
                        float t = Mathf.InverseLerp(a.x, b.x, stationU);
                        splitParameterPoints.Add(new Vector2(stationU, Mathf.Lerp(a.y, b.y, t)));
                    }
                }
            }
            List<Vector2> mapped = new List<Vector2>(splitParameterPoints.Count);
            for (int i = 0; i < splitParameterPoints.Count; i++)
            {
                float u = Mathf.Clamp(splitParameterPoints[i].x, minU, maxU);
                float f = Mathf.Clamp01(splitParameterPoints[i].y);
                WingProfileStation station = Sample(source, u);
                mapped.Add(new Vector2(u, station.LeadingEdge + station.Chord * f));
            }
            return CreateNormalized("profile.wing.energy-window.v3", ProfileKind.Custom, mapped);
        }

        /// <summary>Creates a narrow panel following the leading-edge chord fraction across span.</summary>
        internal static Profile2D BuildLongitudinalPanel(
            IReadOnlyList<WingProfileStation> source, float u0, float u1,
            float lowerChordFraction, float upperChordFraction, string profileId)
        {
            if (source == null || source.Count < 2)
                throw new ArgumentException("At least two wing stations are required.", nameof(source));
            if (string.IsNullOrEmpty(profileId))
                throw new ArgumentException("A profile ID is required.", nameof(profileId));
            if (u1 <= u0)
                throw new ArgumentOutOfRangeException(nameof(u1), "Panel end span must exceed start span.");
            if (lowerChordFraction < 0f || upperChordFraction > 1f ||
                upperChordFraction <= lowerChordFraction)
                throw new ArgumentOutOfRangeException(nameof(lowerChordFraction),
                    "Panel chord fractions must satisfy 0 <= lower < upper <= 1.");

            float minSpan = source[0].Span;
            float maxSpan = source[source.Count - 1].Span;
            u0 = Mathf.Clamp(u0, minSpan, maxSpan);
            u1 = Mathf.Clamp(u1, minSpan, maxSpan);
            if (u1 <= u0)
                throw new ArgumentException("Clamped panel span has no positive width.");

            List<float> spans = GetPanelStations(source, u0, u1);
            List<Vector2> points = new List<Vector2>(spans.Count * 2);
            for (int i = 0; i < spans.Count; i++)
            {
                WingProfileStation st = Sample(source, spans[i]);
                points.Add(new Vector2(spans[i], st.LeadingEdge + st.Chord * lowerChordFraction));
            }
            for (int i = spans.Count - 1; i >= 0; i--)
            {
                WingProfileStation st = Sample(source, spans[i]);
                points.Add(new Vector2(spans[i], st.LeadingEdge + st.Chord * upperChordFraction));
            }
            return CreateNormalized(profileId, ProfileKind.Custom, points);
        }

        private static Profile2D BuildCapsule(float centerU, float centerV,
            float halfStraight, float radiusU, float radiusV)
        {
            List<Vector2> points = new List<Vector2>(14);
            const int capSegments = 7;
            // Positive-span cap, followed by negative-span cap: a true stadium rather than an ellipse.
            for (int i = 0; i <= capSegments; i++)
            {
                float angle = Mathf.Lerp(-90f, 90f, i / (float)capSegments) * Mathf.Deg2Rad;
                points.Add(new Vector2(centerU + halfStraight + Mathf.Cos(angle) * radiusU,
                    centerV + Mathf.Sin(angle) * radiusV));
            }
            for (int i = 0; i <= capSegments; i++)
            {
                float angle = Mathf.Lerp(90f, 270f, i / (float)capSegments) * Mathf.Deg2Rad;
                points.Add(new Vector2(centerU - halfStraight + Mathf.Cos(angle) * radiusU,
                    centerV + Mathf.Sin(angle) * radiusV));
            }
            return CreateNormalized("profile.wing.energy-window.v1", ProfileKind.Custom, points);
        }

        private static List<float> GetPanelStations(IReadOnlyList<WingProfileStation> source, float u0, float u1)
        {
            List<float> spans = new List<float> { u0 };
            for (int i = 0; i < source.Count; i++)
                if (source[i].Span > u0 + 0.000001f && source[i].Span < u1 - 0.000001f) spans.Add(source[i].Span);
            spans.Add(u1);
            return spans;
        }

        private static Profile2D BuildAccentPanel(IReadOnlyList<WingProfileStation> source)
        {
            float min = source[0].Span, span = source[source.Count - 1].Span - min;
            float u0 = min + span * 0.19f, u1 = min + span * 0.70f;
            List<float> stations = GetPanelStations(source, u0, u1);
            List<Vector2> points = new List<Vector2>(stations.Count * 2);
            for (int i = 0; i < stations.Count; i++)
            {
                float t = Mathf.InverseLerp(u0, u1, stations[i]); WingProfileStation st = Sample(source, stations[i]);
                points.Add(new Vector2(stations[i], st.LeadingEdge + st.Chord * Mathf.Lerp(0.66f, 0.62f, t)));
            }
            for (int i = stations.Count - 1; i >= 0; i--)
            {
                float t = Mathf.InverseLerp(u0, u1, stations[i]); WingProfileStation st = Sample(source, stations[i]);
                points.Add(new Vector2(stations[i], st.LeadingEdge + st.Chord * Mathf.Lerp(0.90f, 0.88f, t)));
            }
            return CreateNormalized("profile.wing.accent-panel.v2", ProfileKind.Custom, points);
        }

        private static Profile2D BuildGoldRootPanel(IReadOnlyList<WingProfileStation> source)
        {
            float min = source[0].Span, span = source[source.Count - 1].Span - min;
            float u0 = min + span * 0.055f, u1 = min + span * 0.285f;
            List<float> stations = GetPanelStations(source, u0, u1);
            List<Vector2> points = new List<Vector2>(stations.Count * 2);
            for (int i = 0; i < stations.Count; i++)
            {
                float t = Mathf.InverseLerp(u0, u1, stations[i]); WingProfileStation st = Sample(source, stations[i]);
                points.Add(new Vector2(stations[i], st.LeadingEdge + st.Chord * Mathf.Lerp(0.18f, 0.22f, t)));
            }
            for (int i = stations.Count - 1; i >= 0; i--)
            {
                float t = Mathf.InverseLerp(u0, u1, stations[i]); WingProfileStation st = Sample(source, stations[i]);
                points.Add(new Vector2(stations[i], st.LeadingEdge + st.Chord * Mathf.Lerp(0.52f, 0.48f, t)));
            }
            return CreateNormalized("profile.wing.gold-root-panel.v2", ProfileKind.Custom, points);
        }

        internal static Profile2D CreateNormalized(string id, ProfileKind kind, IList<Vector2> points)
        {
            List<Vector2> normalized = new List<Vector2>(points);
            if (Profile2D.CalculateSignedArea(normalized) < 0f) normalized.Reverse();
            return Profile2D.Create(id, kind, normalized);
        }
    }
}
