using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>Builds parameterized cross-sections for topology-first SkeletonSpan geometry.</summary>
    public static class SkeletonProfileFamilyLibrary
    {
        public static SectionProfile Build(ProfileFamilyId family, ProfileParams parameters, HardEdgeMask hardEdges, string profileId = null)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (!Enum.IsDefined(typeof(ProfileFamilyId), family)) throw new ArgumentOutOfRangeException(nameof(family));

            float width = (float)parameters.WidthRatio;
            float height = FamilyHeight(family);
            float chineY = math.clamp((float)parameters.ChineHeight, -0.75f, 0.75f) * height;
            float angle = math.clamp((float)parameters.ChineAngle, 5f, 85f) * (math.PI / 180f);
            float chineInset = math.clamp(math.tan(angle) * 0.18f, 0.04f, 0.42f);
            float crown = math.clamp((float)parameters.DeckCrown, 0f, 0.35f) * height;
            float belly = math.clamp((float)parameters.BellyFlatness, 0f, 1f);
            float leadingSharpness = math.clamp((float)parameters.LeadingEdgeSharpness, 0f, 1f);
            // A sharper leading edge contracts the upper contour and reduces the crown, while
            // preserving the same six-corner correspondence required by profile interpolation.
            float upperHalf = width * FamilyUpperRatio(family) * math.lerp(1f, 0.58f, leadingSharpness);
            float leadingCrown = crown * math.lerp(1f, 0.48f, leadingSharpness);
            float lowerHalf = width * (0.92f - belly * 0.12f);

            // Stable six-corner CCW contour. Chine corners remain explicit topology vertices.
            var corners = new List<ProfileCorner>(6)
            {
                new ProfileCorner(new float2(-lowerHalf, -height), 0f, IsHard(hardEdges, 0), 0),
                new ProfileCorner(new float2(lowerHalf, -height), 0f, IsHard(hardEdges, 1), 1),
                new ProfileCorner(new float2(width, chineY), 0f, IsHard(hardEdges, 2) || hardEdges == HardEdgeMask.All, 2),
                new ProfileCorner(new float2(upperHalf, height + crown), 0f, IsHard(hardEdges, 3), 3),
                new ProfileCorner(new float2(-upperHalf, height + crown), 0f, IsHard(hardEdges, 4) || hardEdges == HardEdgeMask.All, 3),
                new ProfileCorner(new float2(-width, chineY), 0f, IsHard(hardEdges, 5) || hardEdges == HardEdgeMask.All, 2)
            };

            // Angle controls the chine shoulder position without changing corner correspondence.
            corners[2] = new ProfileCorner(new float2(width - chineInset * width, chineY), 0f,
                IsHard(hardEdges, 2) || hardEdges == HardEdgeMask.UpperChine || hardEdges == HardEdgeMask.All, 2);
            corners[5] = new ProfileCorner(new float2(-width + chineInset * width, chineY), 0f,
                IsHard(hardEdges, 5) || hardEdges == HardEdgeMask.LowerChine || hardEdges == HardEdgeMask.All, 2);

            return new SectionProfile(string.IsNullOrWhiteSpace(profileId) ? family.ToString() : profileId, corners);
        }

        private static bool IsHard(HardEdgeMask mask, int corner)
        {
            if (mask == HardEdgeMask.All) return true;
            if (corner == 2) return (mask & HardEdgeMask.UpperChine) != 0;
            if (corner == 5) return (mask & HardEdgeMask.LowerChine) != 0;
            if (corner == 3) return (mask & HardEdgeMask.LeadingEdge) != 0;
            if (corner == 0 || corner == 1 || corner == 4) return (mask & HardEdgeMask.TrailingEdge) != 0;
            return false;
        }

        private static float FamilyHeight(ProfileFamilyId family)
        {
            switch (family)
            {
                case ProfileFamilyId.Keel: return 0.72f;
                case ProfileFamilyId.Wide: return 0.42f;
                case ProfileFamilyId.Blade: return 0.24f;
                case ProfileFamilyId.Chine: return 0.52f;
                case ProfileFamilyId.Pod: return 0.62f;
                default: throw new ArgumentOutOfRangeException(nameof(family));
            }
        }

        private static float FamilyUpperRatio(ProfileFamilyId family)
        {
            switch (family)
            {
                case ProfileFamilyId.Keel: return 0.68f;
                case ProfileFamilyId.Wide: return 0.96f;
                case ProfileFamilyId.Blade: return 0.52f;
                case ProfileFamilyId.Chine: return 0.78f;
                case ProfileFamilyId.Pod: return 0.84f;
                default: throw new ArgumentOutOfRangeException(nameof(family));
            }
        }
    }

    /// <summary>Converts one document SkeletonSpan into the existing validated half-edge sweep input.</summary>
    public static class SkeletonSpanSweepAdapter
    {
        public static HullPartDocument BuildDocument(SkeletonSpan span, int materialSlot = 0, int previewRings = 24, int finalRings = 64)
        {
            return BuildDocument(span, 0.28f, 0.28f, materialSlot, previewRings, finalRings);
        }

        /// <summary>
        /// Builds a span with endpoint-aware taper. Root/terminal ends taper down; branch junction ends
        /// stay full-size so the preview fairing can cover the intersection instead of exposing tiny tips.
        /// </summary>
        public static HullPartDocument BuildDocument(ShipSkeletonGraph graph, SkeletonSpan span,
            int materialSlot = 0, int previewRings = 24, int finalRings = 64)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            if (span == null) throw new ArgumentNullException(nameof(span));
            if (!graph.Spans.ContainsKey(span.Id)) throw new ArgumentException("Span does not belong to the supplied skeleton graph.", nameof(span));
            float startScale = EndpointScale(graph.Junctions[span.FromJunctionId].Kind);
            float endScale = EndpointScale(graph.Junctions[span.ToJunctionId].Kind);
            return BuildDocument(span, startScale, endScale, materialSlot, previewRings, finalRings);
        }

        private static float EndpointScale(JunctionKind kind)
        {
            switch (kind)
            {
                case JunctionKind.Branch: return 1f;
                case JunctionKind.Root: return 0.18f;
                case JunctionKind.Terminal: return 0.16f;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        public static HullPartDocument BuildDocument(SkeletonSpan span, float startScale, float endScale,
            int materialSlot = 0, int previewRings = 24, int finalRings = 64)
        {
            if (span == null) throw new ArgumentNullException(nameof(span));
            if (!MathFinite.IsFinite(startScale) || !MathFinite.IsFinite(endScale) || startScale <= 0f || endScale <= 0f)
                throw new ArgumentOutOfRangeException(nameof(startScale), "Endpoint scales must be finite and positive.");
            var points = new List<float3>(span.Spine.Count);
            for (int i = 0; i < span.Spine.Count; i++)
            {
                Vector3d p = span.Spine[i];
                points.Add(new float3((float)p.X, (float)p.Y, (float)p.Z));
            }

            var profileKeys = new List<SectionProfileKey>();
            profileKeys.Add(new SectionProfileKey(0f, SkeletonProfileFamilyLibrary.Build(span.ProfileFamily, span.Profile, span.HardEdges, span.Id + ".profile.0")));
            for (int i = 0; i < span.ProfileOverrides.Count; i++)
            {
                ProfileKey key = span.ProfileOverrides[i];
                if (key.T <= 0f || key.T >= 1f) continue;
                profileKeys.Add(new SectionProfileKey((float)key.T,
                    SkeletonProfileFamilyLibrary.Build(span.ProfileFamily, key.Parameters, span.HardEdges, span.Id + ".profile." + i)));
            }
            profileKeys.Add(new SectionProfileKey(1f, SkeletonProfileFamilyLibrary.Build(span.ProfileFamily, span.Profile, span.HardEdges, span.Id + ".profile.end")));

            float taper = (float)math.clamp(span.TaperPower, 0.05d, 8d);
            float start = math.max(0.08f, math.pow(startScale, taper));
            float end = math.max(0.08f, math.pow(endScale, taper));
            var scale = new Float2Curve(new List<Float2CurveKey>
            {
                new Float2CurveKey(0f, new float2(start, start)),
                new Float2CurveKey(0.18f, new float2(math.lerp(start, 1f, 0.72f), math.lerp(start, 1f, 0.72f))),
                new Float2CurveKey(0.82f, new float2(math.lerp(end, 1f, 0.72f), math.lerp(end, 1f, 0.72f))),
                new Float2CurveKey(1f, new float2(end, end))
            });
            Vector3d up = span.UpHint;
            float3 initialUp = new float3((float)up.X, (float)up.Y, (float)up.Z);
            if (math.lengthsq(initialUp) <= 1e-10f) initialUp = new float3(0f, 1f, 0f);
            return new HullPartDocument(span.Id, new CatmullRomSpline(points), new SectionProfileTrack(profileKeys), scale,
                null, initialUp, HullCapMode.Flat, HullCapMode.Flat, previewRings: previewRings, finalRings: finalRings,
                maxSegmentLength: 0.5f, chordError: 0.01f, materialSlot: materialSlot);
        }

        /// <summary>
        /// Builds a span document with a distance-aware, slow cross-section expansion at one
        /// junction end. The first section is deliberately held at the port scale while it clears
        /// the hub surface; it then expands smoothly into the authored span profile.
        /// </summary>
        public static HullPartDocument BuildJunctionDocument(SkeletonSpan span, float startScale, float endScale,
            bool junctionAtStart, float junctionRadius, int materialSlot = 0,
            int previewRings = 24, int finalRings = 64)
        {
            if (!MathFinite.IsFinite(junctionRadius) || junctionRadius <= 0f)
                throw new ArgumentOutOfRangeException(nameof(junctionRadius));

            HullPartDocument baseline = BuildDocument(span, startScale, endScale,
                materialSlot, previewRings, finalRings);
            SplineArcLengthTable arc = baseline.Spine.BuildArcLengthTable(96);
            float totalLength = arc.TotalLength;
            if (!MathFinite.IsFinite(totalLength) || totalLength <= 1e-5f)
                throw new InvalidOperationException("Junction span has no usable arc length for root-scale transition.");

            // Reserve enough runout for the port neck, while capping the transition so the
            // opposite terminal/root taper still has its own independent interval.
            float transitionLength = math.min(junctionRadius * 2.1f, totalLength * 0.58f);
            if (transitionLength <= 1e-5f)
                throw new InvalidOperationException("Junction root-scale transition collapsed to zero length.");
            // Float2Curve stores independent X/Y scale components. This adapter starts from
            // scalar endpoint scales and therefore requires a uniform baseline before deriving
            // the scalar transition used by DistanceScaleKey.
            float2 effectiveStartScale2 = baseline.ScaleCurve.Evaluate(0f);
            float2 effectiveEndScale2 = baseline.ScaleCurve.Evaluate(1f);
            if (math.abs(effectiveStartScale2.x - effectiveStartScale2.y) > 1e-5f ||
                math.abs(effectiveEndScale2.x - effectiveEndScale2.y) > 1e-5f)
                throw new InvalidOperationException("Junction root-scale transition requires a uniform baseline scale curve.");
            float effectiveStartScale = effectiveStartScale2.x;
            float effectiveEndScale = effectiveEndScale2.x;
            float portScale = junctionAtStart ? effectiveStartScale : effectiveEndScale;
            float oppositeScale = junctionAtStart ? effectiveEndScale : effectiveStartScale;

            var distanceKeys = new List<DistanceScaleKey>(9);
            if (junctionAtStart)
            {
                AddDistanceScaleKey(distanceKeys, 0f, portScale);
                AddDistanceScaleKey(distanceKeys, transitionLength * 0.25f, portScale);
                AddDistanceScaleKey(distanceKeys, transitionLength * 0.50f, math.lerp(portScale, 1f, 0.20f));
                AddDistanceScaleKey(distanceKeys, transitionLength * 0.80f, math.lerp(portScale, 1f, 0.58f));
                AddDistanceScaleKey(distanceKeys, transitionLength, 1f);
                AddDistanceScaleKey(distanceKeys, totalLength * 0.82f, math.lerp(oppositeScale, 1f, 0.72f));
                AddDistanceScaleKey(distanceKeys, totalLength, oppositeScale);
            }
            else
            {
                AddDistanceScaleKey(distanceKeys, 0f, oppositeScale);
                AddDistanceScaleKey(distanceKeys, totalLength * 0.18f, math.lerp(oppositeScale, 1f, 0.72f));
                AddDistanceScaleKey(distanceKeys, totalLength * 0.40f, 1f);
                AddDistanceScaleKey(distanceKeys, totalLength - transitionLength, 1f);
                AddDistanceScaleKey(distanceKeys, totalLength - transitionLength * 0.80f, math.lerp(portScale, 1f, 0.58f));
                AddDistanceScaleKey(distanceKeys, totalLength - transitionLength * 0.50f, math.lerp(portScale, 1f, 0.20f));
                AddDistanceScaleKey(distanceKeys, totalLength - transitionLength * 0.25f, portScale);
                AddDistanceScaleKey(distanceKeys, totalLength, portScale);
            }

            distanceKeys.Sort((a, b) => a.Distance.CompareTo(b.Distance));
            var curveKeys = new List<Float2CurveKey>(distanceKeys.Count);
            float previousTime = -1f;
            for (int i = 0; i < distanceKeys.Count; i++)
            {
                float time = arc.ParameterAtDistance(distanceKeys[i].Distance);
                if (time <= previousTime + 1e-6f)
                    throw new InvalidOperationException("Junction root-scale keys collapsed in spline parameter space.");
                float scale = math.max(0.02f, distanceKeys[i].Scale);
                curveKeys.Add(new Float2CurveKey(time, new float2(scale, scale)));
                previousTime = time;
            }

            var scaleCurve = new Float2Curve(curveKeys);
            return new HullPartDocument(baseline.Id, baseline.Spine, baseline.ProfileKeys, scaleCurve,
                baseline.TwistCurve, baseline.InitialUp, baseline.StartCap, baseline.EndCap,
                baseline.StartInset, baseline.EndInset, baseline.PreviewRings, baseline.FinalRings,
                baseline.MaxSegmentLength, baseline.ChordError, baseline.MaterialSlot,
                baseline.StartCapDepth, baseline.EndCapDepth);
        }

        /// <summary>
        /// Builds one trunk span that terminates at Branch junctions on both ends. Both endpoint
        /// neck transitions are authored in arc-length space; neither endpoint taper is allowed to
        /// consume the transition interval of the opposite junction.
        /// </summary>
        public static HullPartDocument BuildBothJunctionDocument(SkeletonSpan span,
            float startScale, float endScale, float startJunctionRadius, float endJunctionRadius,
            int materialSlot = 0, int previewRings = 24, int finalRings = 64)
        {
            if (!MathFinite.IsFinite(startJunctionRadius) || startJunctionRadius <= 0f ||
                !MathFinite.IsFinite(endJunctionRadius) || endJunctionRadius <= 0f)
                throw new ArgumentOutOfRangeException(nameof(startJunctionRadius), "Both junction radii must be finite and positive.");

            HullPartDocument baseline = BuildDocument(span, startScale, endScale,
                materialSlot, previewRings, finalRings);
            SplineArcLengthTable arc = baseline.Spine.BuildArcLengthTable(128);
            float totalLength = arc.TotalLength;
            if (!MathFinite.IsFinite(totalLength) || totalLength <= 1e-5f)
                throw new InvalidOperationException("Branch-to-branch span has no usable arc length.");

            float startTransition = math.min(startJunctionRadius * 2.1f, totalLength * 0.34f);
            float endTransition = math.min(endJunctionRadius * 2.1f, totalLength * 0.34f);
            if (startTransition <= 1e-5f || endTransition <= 1e-5f ||
                startTransition + endTransition >= totalLength * 0.90f)
                throw new InvalidOperationException("Opposing junction root-clearance intervals overlap or collapse. span=" +
                    span.Id + ", length=" + totalLength + ", transitions=" + startTransition + "/" + endTransition + ".");

            var distanceKeys = new List<DistanceScaleKey>(10);
            AddDistanceScaleKey(distanceKeys, 0f, startScale);
            AddDistanceScaleKey(distanceKeys, startTransition * 0.25f, startScale);
            AddDistanceScaleKey(distanceKeys, startTransition * 0.50f, math.lerp(startScale, 1f, 0.20f));
            AddDistanceScaleKey(distanceKeys, startTransition * 0.80f, math.lerp(startScale, 1f, 0.58f));
            AddDistanceScaleKey(distanceKeys, startTransition, 1f);
            AddDistanceScaleKey(distanceKeys, totalLength - endTransition, 1f);
            AddDistanceScaleKey(distanceKeys, totalLength - endTransition * 0.80f, math.lerp(endScale, 1f, 0.58f));
            AddDistanceScaleKey(distanceKeys, totalLength - endTransition * 0.50f, math.lerp(endScale, 1f, 0.20f));
            AddDistanceScaleKey(distanceKeys, totalLength - endTransition * 0.25f, endScale);
            AddDistanceScaleKey(distanceKeys, totalLength, endScale);
            distanceKeys.Sort((a, b) => a.Distance.CompareTo(b.Distance));

            var curveKeys = new List<Float2CurveKey>(distanceKeys.Count);
            float previousTime = -1f;
            for (int i = 0; i < distanceKeys.Count; i++)
            {
                float time = arc.ParameterAtDistance(distanceKeys[i].Distance);
                if (time <= previousTime + 1e-6f)
                    throw new InvalidOperationException("Opposing junction scale keys collapsed in spline parameter space.");
                float scale = math.max(0.02f, distanceKeys[i].Scale);
                curveKeys.Add(new Float2CurveKey(time, new float2(scale, scale)));
                previousTime = time;
            }

            return new HullPartDocument(baseline.Id, baseline.Spine, baseline.ProfileKeys,
                new Float2Curve(curveKeys), baseline.TwistCurve, baseline.InitialUp,
                baseline.StartCap, baseline.EndCap, baseline.StartInset, baseline.EndInset,
                baseline.PreviewRings, baseline.FinalRings, baseline.MaxSegmentLength,
                baseline.ChordError, baseline.MaterialSlot, baseline.StartCapDepth, baseline.EndCapDepth);
        }

        private readonly struct DistanceScaleKey
        {
            public readonly float Distance;
            public readonly float Scale;
            public DistanceScaleKey(float distance, float scale) { Distance = distance; Scale = scale; }
        }

        private static void AddDistanceScaleKey(List<DistanceScaleKey> keys, float distance, float scale)
        {
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            if (!MathFinite.IsFinite(distance) || !MathFinite.IsFinite(scale))
                throw new ArgumentOutOfRangeException(nameof(distance), "Junction scale keys must be finite.");
            if (distance < 0f) distance = 0f;
            for (int i = 0; i < keys.Count; i++)
            {
                if (Math.Abs(keys[i].Distance - distance) <= 1e-5f)
                {
                    keys[i] = new DistanceScaleKey(distance, scale);
                    return;
                }
            }
            keys.Add(new DistanceScaleKey(distance, scale));
        }

        public static ParametricSweepResult Build(SkeletonSpan span, ParametricSweepOptions options = null, int materialSlot = 0)
        {
            return ParametricHullSweep.Build(BuildDocument(span, materialSlot), options);
        }

        public static ParametricSweepResult Build(ShipSkeletonGraph graph, SkeletonSpan span,
            ParametricSweepOptions options = null, int materialSlot = 0)
        {
            return ParametricHullSweep.Build(BuildDocument(graph, span, materialSlot), options);
        }
    }
}
