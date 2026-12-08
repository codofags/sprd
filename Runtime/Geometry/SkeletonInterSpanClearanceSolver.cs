using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Ship.Model;

namespace SporeShipCreator
{
    public enum SkeletonInterSpanClearanceStatus
    {
        Clear = 0,
        AtRisk = 1,
        Infeasible = 2,
        JunctionInterface = 3
    }

    public sealed class SkeletonInterSpanClearanceOptions
    {
        public float MinimumClearance { get; set; } = 0.05f;
        public float NumericInflation { get; set; } = 1e-5f;
        public int MaximumDepth { get; set; } = 18;
        public int MaximumNodePairs { get; set; } = 20000;

        internal void Validate()
        {
            if (!MathFinite.IsFinite(MinimumClearance) || MinimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(MinimumClearance));
            if (!MathFinite.IsFinite(NumericInflation) || NumericInflation <= 0f)
                throw new ArgumentOutOfRangeException(nameof(NumericInflation));
            if (MaximumDepth < 1 || MaximumDepth > 30) throw new ArgumentOutOfRangeException(nameof(MaximumDepth));
            if (MaximumNodePairs < 16 || MaximumNodePairs > 2_000_000) throw new ArgumentOutOfRangeException(nameof(MaximumNodePairs));
        }
    }

    public sealed class SkeletonInterSpanClearancePair
    {
        public string SpanA { get; }
        public string SpanB { get; }
        public SkeletonInterSpanClearanceStatus Status { get; }
        /// <summary>Legacy isotropic threshold: radiusA + radiusB + requested surface clearance.</summary>
        public double RequiredCenterlineDistance { get; }
        public double RequestedSurfaceClearance { get; }
        public double CertifiedLowerBound { get; }
        public int BezierSegmentPairsVisited { get; }
        public double CertifiedSurfaceClearanceLowerBound { get; }
        public string CertificateMethod { get; }
        public float3 SeparatingAxis { get; }
        public string Diagnostic { get; }

        internal SkeletonInterSpanClearancePair(string spanA, string spanB,
            SkeletonInterSpanClearanceStatus status, double requiredDistance,
            double lowerBound, int visited, string diagnostic,
            double surfaceClearanceLowerBound, string certificateMethod,
            float3 separatingAxis, double requestedSurfaceClearance)
        {
            SpanA = spanA; SpanB = spanB; Status = status;
            RequiredCenterlineDistance = requiredDistance;
            RequestedSurfaceClearance = requestedSurfaceClearance;
            CertifiedLowerBound = lowerBound;
            BezierSegmentPairsVisited = visited; Diagnostic = diagnostic ?? string.Empty;
            CertifiedSurfaceClearanceLowerBound = surfaceClearanceLowerBound;
            CertificateMethod = certificateMethod ?? "none";
            SeparatingAxis = separatingAxis;
        }
    }

    public sealed class SkeletonInterSpanClearancePlan
    {
        private readonly SkeletonInterSpanClearancePair[] pairs;
        public IReadOnlyList<SkeletonInterSpanClearancePair> Pairs => pairs;
        public int ClearCount { get; }
        public int AtRiskCount { get; }
        public int InfeasibleCount { get; }
        public int JunctionInterfaceCount { get; }
        public bool HasAtRisk => AtRiskCount > 0 || JunctionInterfaceCount > 0;

        internal SkeletonInterSpanClearancePlan(IList<SkeletonInterSpanClearancePair> source)
        {
            pairs = new SkeletonInterSpanClearancePair[source.Count];
            int clear = 0, risk = 0, infeasible = 0, junction = 0;
            for (int i = 0; i < source.Count; i++)
            {
                pairs[i] = source[i];
                switch (pairs[i].Status)
                {
                    case SkeletonInterSpanClearanceStatus.Clear: clear++; break;
                    case SkeletonInterSpanClearanceStatus.AtRisk: risk++; break;
                    case SkeletonInterSpanClearanceStatus.Infeasible: infeasible++; break;
                    case SkeletonInterSpanClearanceStatus.JunctionInterface: junction++; break;
                }
            }
            ClearCount = clear; AtRiskCount = risk; InfeasibleCount = infeasible; JunctionInterfaceCount = junction;
        }

        public string ToDetailedReport()
        {
            var text = new System.Text.StringBuilder(1024);
            text.Append("INTER_SPAN_CLEARANCE_STATUS; clear=").Append(ClearCount)
                .Append("; atRisk=").Append(AtRiskCount).Append("; infeasible=").Append(InfeasibleCount)
                .Append("; junctionInterface=").Append(JunctionInterfaceCount).Append("; pairs=").Append(pairs.Length).AppendLine();
            for (int i = 0; i < pairs.Length; i++)
            {
                SkeletonInterSpanClearancePair p = pairs[i];
                text.Append("pair=").Append(p.SpanA).Append("<->").Append(p.SpanB)
                    .Append("; status=").Append(p.Status)
                    .Append("; requiredIsotropicCenterlineDistance=").Append(p.RequiredCenterlineDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("; requestedSurfaceClearance=").Append(p.RequestedSurfaceClearance.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("; certifiedCenterlineLowerBound=").Append(p.CertifiedLowerBound.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("; certifiedSurfaceGap=").Append(p.CertifiedSurfaceClearanceLowerBound.ToString("R", System.Globalization.CultureInfo.InvariantCulture))
                    .Append("; certificate=").Append(p.CertificateMethod)
                    .Append("; axis=(").Append(p.SeparatingAxis.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(",")
                    .Append(p.SeparatingAxis.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(",")
                    .Append(p.SeparatingAxis.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append(")")
                    .Append("; visited=").Append(p.BezierSegmentPairsVisited)
                    .Append("; diagnostic=").Append(p.Diagnostic).AppendLine();
            }
            text.Append("NOTE; This is a PRE-TRIM source-graph preflight. Straight Bezier pieces may use a directional cross-section support certificate; curved pieces use the conservative isotropic AABB envelope. Port trimming and boundary conformation are not included here. Shared-junction interfaces remain delegated to assembled-mesh validation.");
            return text.ToString();
        }
    }

    /// <summary>
    /// Conservative pre-trim inter-span screening. Cubic Catmull-Rom segments are converted exactly
    /// to cubic Bezier form. Exactly straight pieces can be certified with oriented cross-section
    /// support intervals; all other pieces retain the conservative adaptive AABB fallback. This
    /// solver never substitutes for final triangle-mesh intersection validation.
    /// </summary>
    public static class SkeletonInterSpanClearanceSolver
    {
        private readonly struct Bezier3
        {
            public readonly float3 P0, P1, P2, P3;
            public Bezier3(float3 p0, float3 p1, float3 p2, float3 p3) { P0 = p0; P1 = p1; P2 = p2; P3 = p3; }
            public Aabb Bounds(float inflation) => Aabb.From(P0, P1, P2, P3, inflation);
            public float3 SplitExtent => Bounds(0f).Extent;
            public void Split(out Bezier3 left, out Bezier3 right)
            {
                float3 a = (P0 + P1) * 0.5f;
                float3 b = (P1 + P2) * 0.5f;
                float3 c = (P2 + P3) * 0.5f;
                float3 d = (a + b) * 0.5f;
                float3 e = (b + c) * 0.5f;
                float3 f = (d + e) * 0.5f;
                left = new Bezier3(P0, a, d, f);
                right = new Bezier3(f, e, c, P3);
            }
        }

        private readonly struct Aabb
        {
            public readonly float3 Min, Max;
            public float3 Extent => Max - Min;
            private Aabb(float3 min, float3 max) { Min = min; Max = max; }
            public static Aabb From(float3 a, float3 b, float3 c, float3 d, float e)
            {
                float3 rawMin = math.min(math.min(a, b), math.min(c, d));
                float3 rawMax = math.max(math.max(a, b), math.max(c, d));
                float3 absolute = math.max(math.abs(rawMin), math.abs(rawMax));
                float magnitude = math.max(absolute.x, math.max(absolute.y, absolute.z));
                float inflation = e + magnitude * 2e-6f;
                float3 min = rawMin - new float3(inflation);
                float3 max = rawMax + new float3(inflation);
                return new Aabb(min, max);
            }
            public double DistanceLowerBound(Aabb other)
            {
                double x = Math.Max(0d, Math.Max((double)Min.x - other.Max.x, (double)other.Min.x - Max.x));
                double y = Math.Max(0d, Math.Max((double)Min.y - other.Max.y, (double)other.Min.y - Max.y));
                double z = Math.Max(0d, Math.Max((double)Min.z - other.Max.z, (double)other.Min.z - Max.z));
                return Math.Sqrt(x * x + y * y + z * z);
            }
        }

        private sealed class PairAccumulator
        {
            public bool AllSeparated = true;
            public double MinimumCertifiedLowerBound = double.PositiveInfinity;
            public double MinimumCertifiedSurfaceGap = double.PositiveInfinity;
            public float3 SurfaceGapAxis;
            public int DirectionalSegmentPairs;
            public int AabbCertifiedLeaves;
            public int Visited;

            public void RecordSurfaceGap(double gap, float3 axis)
            {
                if (gap < MinimumCertifiedSurfaceGap)
                {
                    MinimumCertifiedSurfaceGap = gap;
                    SurfaceGapAxis = axis;
                }
            }
        }

        public static SkeletonInterSpanClearancePlan Analyze(ShipSkeletonGraph graph,
            SkeletonInterSpanClearanceOptions options = null)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            options = options ?? new SkeletonInterSpanClearanceOptions();
            options.Validate();

            var spans = new List<SkeletonSpan>(graph.Spans.Values);
            var curves = new Dictionary<string, CatmullRomSpline>(StringComparer.Ordinal);
            var radii = new Dictionary<string, double>(StringComparer.Ordinal);
            var result = new List<SkeletonInterSpanClearancePair>(spans.Count * Math.Max(0, spans.Count - 1) / 2);
            for (int i = 0; i < spans.Count; i++)
            {
                curves.Add(spans[i].Id, CreateSpline(spans[i]));
                radii.Add(spans[i].Id, GetConservativeProfileRadius(spans[i]));
            }

            for (int i = 0; i < spans.Count; i++)
            for (int j = i + 1; j < spans.Count; j++)
            {
                SkeletonSpan a = spans[i], b = spans[j];
                double required = radii[a.Id] + radii[b.Id] + options.MinimumClearance;
                bool shareJunction = a.FromJunctionId == b.FromJunctionId || a.FromJunctionId == b.ToJunctionId ||
                    a.ToJunctionId == b.FromJunctionId || a.ToJunctionId == b.ToJunctionId;
                if (shareJunction)
                {
                    result.Add(new SkeletonInterSpanClearancePair(a.Id, b.Id,
                        SkeletonInterSpanClearanceStatus.JunctionInterface, required, 0d, 0,
                        "The spans share a graph junction. The source curves intentionally meet here; this pair is not certified by the pre-trim test and must remain covered by assembled-mesh validation.",
                        0d, "none", default(float3), options.MinimumClearance));
                    continue;
                }

                PairAccumulator accumulator = AnalyzeCurves(curves[a.Id], curves[b.Id],
                    radii[a.Id], radii[b.Id], options, required);
                SkeletonInterSpanClearanceStatus status = accumulator.AllSeparated
                    ? SkeletonInterSpanClearanceStatus.Clear : SkeletonInterSpanClearanceStatus.AtRisk;
                string diagnostic = accumulator.AllSeparated
                    ? "Every Bezier segment pair is separated either by a directional straight-sweep support certificate or by the conservative isotropic AABB envelope bound."
                    : "At least one Bezier segment pair has no certified separating plane and the conservative isotropic AABB fallback could not prove the requested clearance. This is not proof of a physical collision.";
                result.Add(CreatePair(a.Id, b.Id, status, required, options.MinimumClearance, accumulator, diagnostic));
            }
            return new SkeletonInterSpanClearancePlan(result);
        }

        /// <summary>Public deterministic primitive used by regression tests and other preflight tools.</summary>
        public static SkeletonInterSpanClearancePair AnalyzeCurvePair(string idA, CatmullRomSpline curveA,
            double profileRadiusA, string idB, CatmullRomSpline curveB, double profileRadiusB,
            SkeletonInterSpanClearanceOptions options = null)
        {
            if (string.IsNullOrWhiteSpace(idA) || string.IsNullOrWhiteSpace(idB)) throw new ArgumentException("Span IDs are required.");
            if (curveA == null || curveB == null) throw new ArgumentNullException(curveA == null ? nameof(curveA) : nameof(curveB));
            if (!IsFinite(profileRadiusA) || !IsFinite(profileRadiusB) || profileRadiusA < 0d || profileRadiusB < 0d)
                throw new ArgumentOutOfRangeException(nameof(profileRadiusA));
            options = options ?? new SkeletonInterSpanClearanceOptions();
            options.Validate();
            double required = profileRadiusA + profileRadiusB + options.MinimumClearance;
            PairAccumulator accumulator = AnalyzeCurves(curveA, curveB,
                profileRadiusA, profileRadiusB, options, required);
            SkeletonInterSpanClearanceStatus status = accumulator.AllSeparated
                ? SkeletonInterSpanClearanceStatus.Clear : SkeletonInterSpanClearanceStatus.AtRisk;
            string diagnostic = accumulator.AllSeparated
                ? "All Bezier segment pairs have a certified separating-plane proof or an isotropic AABB envelope proof."
                : "At least one Bezier segment pair remains unresolved; conservative result is AT_RISK.";
            return CreatePair(idA, idB, status, required, options.MinimumClearance, accumulator, diagnostic);
        }

        private static SkeletonInterSpanClearancePair CreatePair(string idA, string idB,
            SkeletonInterSpanClearanceStatus status, double required, double requestedSurfaceClearance,
            PairAccumulator accumulator, string diagnostic)
        {
            double centerlineLowerBound = accumulator.AllSeparated ? accumulator.MinimumCertifiedLowerBound : 0d;
            if (double.IsPositiveInfinity(centerlineLowerBound)) centerlineLowerBound = 0d;
            double surfaceGap = accumulator.AllSeparated ? accumulator.MinimumCertifiedSurfaceGap : 0d;
            if (double.IsPositiveInfinity(surfaceGap)) surfaceGap = 0d;
            string method = !accumulator.AllSeparated ? "unresolved" :
                accumulator.DirectionalSegmentPairs > 0 && accumulator.AabbCertifiedLeaves > 0
                    ? "directional-straight-sweep+isotropic-aabb"
                    : accumulator.DirectionalSegmentPairs > 0 ? "directional-straight-sweep" :
                    accumulator.AabbCertifiedLeaves > 0 ? "isotropic-aabb" : "unresolved";
            return new SkeletonInterSpanClearancePair(idA, idB, status, required,
                centerlineLowerBound, accumulator.Visited, diagnostic, surfaceGap, method,
                accumulator.SurfaceGapAxis, requestedSurfaceClearance);
        }

        private static PairAccumulator AnalyzeCurves(CatmullRomSpline a, CatmullRomSpline b,
            double radiusA, double radiusB, SkeletonInterSpanClearanceOptions options, double requiredDistance)
        {
            var accumulator = new PairAccumulator();
            for (int i = 0; i < a.SegmentCount; i++)
            {
                Bezier3 ba = ToBezier(a, i);
                for (int j = 0; j < b.SegmentCount; j++)
                {
                    Bezier3 bb = ToBezier(b, j);
                    if (TryDirectionalStraightSweepSeparation(ba, radiusA, bb, radiusB,
                        options.MinimumClearance, options.NumericInflation, out double surfaceGap, out float3 axis))
                    {
                        accumulator.DirectionalSegmentPairs++;
                        accumulator.RecordSurfaceGap(surfaceGap, axis);
                        double centerlineLowerBound = ba.Bounds(options.NumericInflation)
                            .DistanceLowerBound(bb.Bounds(options.NumericInflation));
                        if (centerlineLowerBound < accumulator.MinimumCertifiedLowerBound)
                            accumulator.MinimumCertifiedLowerBound = centerlineLowerBound;
                        continue;
                    }

                    if (!AnalyzeNodePair(ba, bb, requiredDistance, radiusA + radiusB,
                        options, 0, accumulator))
                        accumulator.AllSeparated = false;
                }
            }
            if (double.IsPositiveInfinity(accumulator.MinimumCertifiedLowerBound)) accumulator.MinimumCertifiedLowerBound = 0d;
            return accumulator;
        }

        private static bool AnalyzeNodePair(Bezier3 a, Bezier3 b, double required,
            double profileRadiusSum, SkeletonInterSpanClearanceOptions options, int depth, PairAccumulator accumulator)
        {
            accumulator.Visited++;
            Aabb boundsA = a.Bounds(options.NumericInflation);
            Aabb boundsB = b.Bounds(options.NumericInflation);
            double lowerBound = boundsA.DistanceLowerBound(boundsB);
            if (lowerBound > required)
            {
                if (lowerBound < accumulator.MinimumCertifiedLowerBound) accumulator.MinimumCertifiedLowerBound = lowerBound;
                accumulator.AabbCertifiedLeaves++;
                accumulator.RecordSurfaceGap(lowerBound - profileRadiusSum, default(float3));
                return true;
            }
            if (depth >= options.MaximumDepth || accumulator.Visited >= options.MaximumNodePairs) return false;

            float3 extentA = a.SplitExtent, extentB = b.SplitExtent;
            double sizeA = math.lengthsq(extentA), sizeB = math.lengthsq(extentB);
            if (sizeA >= sizeB)
            {
                a.Split(out Bezier3 left, out Bezier3 right);
                bool leftClear = AnalyzeNodePair(left, b, required, profileRadiusSum, options, depth + 1, accumulator);
                bool rightClear = AnalyzeNodePair(right, b, required, profileRadiusSum, options, depth + 1, accumulator);
                return leftClear && rightClear;
            }
            else
            {
                b.Split(out Bezier3 left, out Bezier3 right);
                bool leftClear = AnalyzeNodePair(a, left, required, profileRadiusSum, options, depth + 1, accumulator);
                bool rightClear = AnalyzeNodePair(a, right, required, profileRadiusSum, options, depth + 1, accumulator);
                return leftClear && rightClear;
            }
        }

        /// <summary>
        /// Proves separation for two exactly straight Bezier pieces using a separating-plane
        /// support bound for their oriented circular sweep envelopes. Unlike the isotropic
        /// centerline-radius test, the cross-section contributes only in the plane normal to
        /// each piece's tangent. No geometry is moved and no search over gap values is performed.
        /// Curved pieces are deliberately left to the conservative AABB fallback.
        /// </summary>
        private static bool TryDirectionalStraightSweepSeparation(Bezier3 a, double radiusA,
            Bezier3 b, double radiusB, double minimumClearance, double numericInflation,
            out double certifiedGap, out float3 separatingAxis)
        {
            certifiedGap = 0d;
            separatingAxis = default(float3);
            if (!TryGetStraightDirection(a, numericInflation, out float3 directionA) ||
                !TryGetStraightDirection(b, numericInflation, out float3 directionB))
                return false;

            float3 centerDelta = ((b.P0 + b.P3) - (a.P0 + a.P3)) * 0.5f;
            float3[] candidates =
            {
                directionA,
                directionB,
                math.cross(directionA, directionB),
                centerDelta,
                math.cross(directionA, centerDelta),
                math.cross(directionB, centerDelta),
                new float3(1f, 0f, 0f),
                new float3(0f, 1f, 0f),
                new float3(0f, 0f, 1f)
            };

            for (int i = 0; i < candidates.Length; i++)
            {
                float3 axis = candidates[i];
                float lengthSq = math.lengthsq(axis);
                if (!MathFinite.IsFinite(lengthSq) || lengthSq <= 1e-12f) continue;
                axis /= math.sqrt(lengthSq);

                // The generated frame tangents are float-normalized. Subtract a small
                // angular allowance from the measured alignment so round-off can only
                // enlarge the support disk, never make the certificate optimistic.
                const double alignmentInflation = 2e-5d;
                double dotA = Math.Abs(Dot(axis, directionA)) - alignmentInflation;
                double dotB = Math.Abs(Dot(axis, directionB)) - alignmentInflation;
                dotA = Math.Max(0d, Math.Min(1d, dotA));
                dotB = Math.Max(0d, Math.Min(1d, dotB));
                double supportA = radiusA * Math.Sqrt(Math.Max(0d, 1d - dotA * dotA));
                double supportB = radiusB * Math.Sqrt(Math.Max(0d, 1d - dotB * dotB));

                GetProjectedCenterlineBounds(a, axis, numericInflation, out double minA, out double maxA);
                GetProjectedCenterlineBounds(b, axis, numericInflation, out double minB, out double maxB);
                minA -= supportA; maxA += supportA;
                minB -= supportB; maxB += supportB;

                double gap = Math.Max(minB - maxA, minA - maxB);
                if (gap > minimumClearance)
                {
                    certifiedGap = gap;
                    separatingAxis = axis;
                    return true;
                }
            }
            return false;
        }

        private static bool TryGetStraightDirection(Bezier3 curve, double numericInflation, out float3 direction)
        {
            direction = default(float3);
            double dx = (double)curve.P3.x - curve.P0.x;
            double dy = (double)curve.P3.y - curve.P0.y;
            double dz = (double)curve.P3.z - curve.P0.z;
            double length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            if (length <= Math.Max(1e-10d, numericInflation * 4d)) return false;
            direction = new float3((float)(dx / length), (float)(dy / length), (float)(dz / length));

            double coordinateMagnitude = MaxAbsCoordinate(curve);
            double tolerance = numericInflation + coordinateMagnitude * 2e-6d;
            if (!ControlPointOnLine(curve.P1, curve.P0, direction, tolerance) ||
                !ControlPointOnLine(curve.P2, curve.P0, direction, tolerance))
                return false;

            // The derivative of a cubic Bezier is a quadratic Bezier with these three
            // control vectors. Same-sign axial projections prove a non-reversing path.
            // Also bound each derivative control's lateral component: otherwise two nearly
            // collinear position controls could still create a sharp local tangent change.
            double p0 = DerivativeAxialProjection(curve.P1, curve.P0, direction);
            double p1 = DerivativeAxialProjection(curve.P2, curve.P1, direction);
            double p2 = DerivativeAxialProjection(curve.P3, curve.P2, direction);
            double derivativeTolerance = tolerance * 6d;
            double minimumAxial = Math.Min(p0, Math.Min(p1, p2));
            if (p0 <= derivativeTolerance || p1 <= derivativeTolerance || p2 <= derivativeTolerance)
                return false;
            double maximumLateral = Math.Max(PerpendicularDerivativeLength(curve.P1, curve.P0, direction),
                Math.Max(PerpendicularDerivativeLength(curve.P2, curve.P1, direction),
                    PerpendicularDerivativeLength(curve.P3, curve.P2, direction)));
            return maximumLateral <= Math.Max(1e-10d, minimumAxial * 1e-6d);
        }

        private static double DerivativeAxialProjection(float3 a, float3 b, float3 direction)
        {
            double x = 3d * ((double)a.x - b.x);
            double y = 3d * ((double)a.y - b.y);
            double z = 3d * ((double)a.z - b.z);
            return x * direction.x + y * direction.y + z * direction.z;
        }

        private static double PerpendicularDerivativeLength(float3 a, float3 b, float3 direction)
        {
            double x = 3d * ((double)a.x - b.x);
            double y = 3d * ((double)a.y - b.y);
            double z = 3d * ((double)a.z - b.z);
            double axial = x * direction.x + y * direction.y + z * direction.z;
            double rx = x - axial * direction.x;
            double ry = y - axial * direction.y;
            double rz = z - axial * direction.z;
            return Math.Sqrt(rx * rx + ry * ry + rz * rz);
        }

        private static bool ControlPointOnLine(float3 point, float3 origin, float3 direction, double tolerance)
        {
            double x = (double)point.x - origin.x;
            double y = (double)point.y - origin.y;
            double z = (double)point.z - origin.z;
            double projection = x * direction.x + y * direction.y + z * direction.z;
            double rx = x - projection * direction.x;
            double ry = y - projection * direction.y;
            double rz = z - projection * direction.z;
            return Math.Sqrt(rx * rx + ry * ry + rz * rz) <= tolerance;
        }

        private static void GetProjectedCenterlineBounds(Bezier3 curve, float3 axis,
            double numericInflation, out double minimum, out double maximum)
        {
            double p0 = Dot(curve.P0, axis), p1 = Dot(curve.P1, axis);
            double p2 = Dot(curve.P2, axis), p3 = Dot(curve.P3, axis);
            minimum = Math.Min(Math.Min(p0, p1), Math.Min(p2, p3));
            maximum = Math.Max(Math.Max(p0, p1), Math.Max(p2, p3));
            double inflation = numericInflation + MaxAbsCoordinate(curve) * 2e-6d;
            minimum -= inflation;
            maximum += inflation;
        }

        private static double Dot(float3 a, float3 b)
            => (double)a.x * b.x + (double)a.y * b.y + (double)a.z * b.z;

        private static double MaxAbsCoordinate(Bezier3 curve)
        {
            double maximum = 0d;
            float3[] points = { curve.P0, curve.P1, curve.P2, curve.P3 };
            for (int i = 0; i < points.Length; i++)
            {
                maximum = Math.Max(maximum, Math.Abs((double)points[i].x));
                maximum = Math.Max(maximum, Math.Abs((double)points[i].y));
                maximum = Math.Max(maximum, Math.Abs((double)points[i].z));
            }
            return maximum;
        }

        private static Bezier3 ToBezier(CatmullRomSpline spline, int segment)
        {
            // CatmullRomSpline lives in a different assembly. Its segment evaluators are
            // intentionally internal, so derive the exact Hermite tangents from the public
            // ControlPoints and Tension contract instead of widening that API.
            IReadOnlyList<float3> points = spline.ControlPoints;
            if (segment < 0 || segment >= spline.SegmentCount)
                throw new ArgumentOutOfRangeException(nameof(segment));

            float3 p1 = points[segment];
            float3 p2 = points[segment + 1];
            float3 p0 = points[segment > 0 ? segment - 1 : 0];
            float3 p3 = points[segment + 2 < points.Count ? segment + 2 : points.Count - 1];

            // Keep this identical to CatmullRomSpline.GetTangents:
            // one-sided endpoint tangents and tension-scaled interior tangents.
            float3 m1 = segment == 0 ? (p2 - p1) : (p2 - p0) * spline.Tension;
            float3 m2 = segment == spline.SegmentCount - 1 ? (p2 - p1) : (p3 - p1) * spline.Tension;

            // Cubic Hermite -> cubic Bezier conversion. The resulting curve is exact,
            // not a sampled approximation, for the source Catmull-Rom segment.
            return new Bezier3(p1, p1 + m1 / 3f, p2 - m2 / 3f, p2);
        }

        private static CatmullRomSpline CreateSpline(SkeletonSpan span)
        {
            var points = new List<float3>(span.Spine.Count);
            for (int i = 0; i < span.Spine.Count; i++)
            {
                Vector3d p = span.Spine[i];
                if (!IsFinite(p.X) || !IsFinite(p.Y) || !IsFinite(p.Z))
                    throw new ArgumentException("Span '" + span.Id + "' contains a non-finite control point.");
                points.Add(new float3((float)p.X, (float)p.Y, (float)p.Z));
            }
            return new CatmullRomSpline(points);
        }

        private static double GetConservativeProfileRadius(SkeletonSpan span)
        {
            double maximumSquared = 0d;
            AccumulateProfileRadius(span, span.Profile, ref maximumSquared);
            for (int i = 0; i < span.ProfileOverrides.Count; i++)
                AccumulateProfileRadius(span, span.ProfileOverrides[i].Parameters, ref maximumSquared);
            double radius = Math.Sqrt(maximumSquared);
            if (!IsFinite(radius)) throw new ArgumentException("Span '" + span.Id + "' has a non-finite profile envelope.");
            // Current SkeletonSpanSweepAdapter scale curves never exceed 1.0. This is a source-graph
            // envelope bound, not a guarantee for custom documents with externally supplied scales.
            return radius;
        }

        private static void AccumulateProfileRadius(SkeletonSpan span, ProfileParams parameters, ref double maximumSquared)
        {
            SectionProfile profile = SkeletonProfileFamilyLibrary.Build(span.ProfileFamily, parameters, span.HardEdges, span.Id + ".clearance");
            for (int i = 0; i < profile.Count; i++)
            {
                float2 p = profile.GetCorner(i).Position;
                double squared = (double)p.x * p.x + (double)p.y * p.y;
                if (squared > maximumSquared) maximumSquared = squared;
            }
        }

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
