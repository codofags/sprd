using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Unity.Mathematics;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>A deterministic, pre-mesh solution for branch-junction radii and span runout.</summary>
    public sealed class SkeletonJunctionRadiusPlan
    {
        private readonly ReadOnlyDictionary<string, float> radii;
        private readonly ReadOnlyCollection<SkeletonConstraintDiagnostic> diagnostics;
        private readonly ReadOnlyCollection<SkeletonSpanConstraintMetric> spanMetrics;

        public IReadOnlyDictionary<string, float> Radii { get { return radii; } }
        public IReadOnlyList<SkeletonConstraintDiagnostic> Diagnostics { get { return diagnostics; } }
        public IReadOnlyList<SkeletonSpanConstraintMetric> SpanMetrics { get { return spanMetrics; } }
        public bool IsFeasible { get; }
        public float RequestedJunctionRadius { get; }
        public float MinimumJunctionRadius { get; }
        public float MaximumRadiusToAdjacentSegment { get; }
        public float MinimumResidualSpanLength { get; }
        public int CurvatureSamplesPerSegment { get; }

        internal SkeletonJunctionRadiusPlan(IDictionary<string, float> radii,
            IList<SkeletonConstraintDiagnostic> diagnostics,
            IList<SkeletonSpanConstraintMetric> spanMetrics, bool isFeasible,
            float requestedJunctionRadius, float minimumJunctionRadius,
            float maximumRadiusToAdjacentSegment, float minimumResidualSpanLength,
            int curvatureSamplesPerSegment)
        {
            this.radii = new ReadOnlyDictionary<string, float>(
                new SortedDictionary<string, float>(radii, StringComparer.Ordinal));
            this.diagnostics = new List<SkeletonConstraintDiagnostic>(diagnostics).AsReadOnly();
            this.spanMetrics = new List<SkeletonSpanConstraintMetric>(spanMetrics).AsReadOnly();
            IsFeasible = isFeasible;
            RequestedJunctionRadius = requestedJunctionRadius;
            MinimumJunctionRadius = minimumJunctionRadius;
            MaximumRadiusToAdjacentSegment = maximumRadiusToAdjacentSegment;
            MinimumResidualSpanLength = minimumResidualSpanLength;
            CurvatureSamplesPerSegment = curvatureSamplesPerSegment;
        }

        public bool TryGetRadius(string junctionId, out float radius)
        {
            return radii.TryGetValue(junctionId, out radius);
        }

        public string ToSummary()
        {
            var builder = new StringBuilder();
            builder.Append(IsFeasible ? "Skeleton constraints feasible." : "Skeleton constraints infeasible.");
            builder.Append(" Branch radii=").Append(radii.Count).Append(", spans=").Append(spanMetrics.Count).Append('.');
            for (int i = 0; i < diagnostics.Count; i++)
            {
                builder.Append("\n[").Append(diagnostics[i].IsError ? "ERROR" : "INFO").Append("] ")
                    .Append(diagnostics[i].Code).Append(" [").Append(diagnostics[i].EntityId).Append("]: ")
                    .Append(diagnostics[i].Message);
            }
            return builder.ToString();
        }

        /// <summary>
        /// Stable, culture-invariant diagnostic dump intended for Headless logs and bug reports.
        /// Infinity is preserved as a readable value for straight spans whose curvature is zero.
        /// </summary>
        public string ToDetailedReport()
        {
            var builder = new StringBuilder();
            builder.Append("CONSTRAINT_PLAN_STATUS=").AppendLine(IsFeasible ? "FEASIBLE" : "INFEASIBLE");
            builder.Append("CONSTRAINT_INPUTS; requestedRadius=").Append(RequestedJunctionRadius.ToString("R", CultureInfo.InvariantCulture))
                .Append("; minimumRadius=").Append(MinimumJunctionRadius.ToString("R", CultureInfo.InvariantCulture))
                .Append("; maximumRadiusToAdjacentSegment=").Append(MaximumRadiusToAdjacentSegment.ToString("R", CultureInfo.InvariantCulture))
                .Append("; minimumResidualSpanLength=").Append(MinimumResidualSpanLength.ToString("R", CultureInfo.InvariantCulture))
                .Append("; curvatureSamplesPerSegment=").Append(CurvatureSamplesPerSegment.ToString(CultureInfo.InvariantCulture))
                .AppendLine();
            builder.AppendLine("JUNCTION_RADII_BEGIN");
            foreach (KeyValuePair<string, float> pair in radii)
                builder.Append(pair.Key).Append('=')
                    .Append(pair.Value.ToString("R", CultureInfo.InvariantCulture)).AppendLine();
            builder.AppendLine("JUNCTION_RADII_END");
            builder.AppendLine("SPAN_METRICS_BEGIN");
            for (int i = 0; i < spanMetrics.Count; i++)
            {
                SkeletonSpanConstraintMetric metric = spanMetrics[i];
                builder.Append("span=").Append(metric.SpanId)
                    .Append("; arcLength=").Append(FormatMetric(metric.ArcLength))
                    .Append("; minimumCurvatureRadius=").Append(FormatMetric(metric.MinimumCurvatureRadius))
                    .Append("; branchStart=").Append(metric.HasBranchStart ? "true" : "false")
                    .Append("; branchEnd=").Append(metric.HasBranchEnd ? "true" : "false")
                    .Append("; twoBranchEnds=").Append(metric.HasTwoBranchEnds ? "true" : "false")
                    .Append("; residualAfterPortTrims=").Append(FormatMetric(metric.ResidualLengthAfterPortTrims))
                    .AppendLine();
            }
            builder.AppendLine("SPAN_METRICS_END");
            builder.AppendLine("CONSTRAINT_DIAGNOSTICS_BEGIN");
            for (int i = 0; i < diagnostics.Count; i++)
            {
                SkeletonConstraintDiagnostic diagnostic = diagnostics[i];
                builder.Append(diagnostic.IsError ? "ERROR" : "INFO")
                    .Append("; code=").Append(diagnostic.Code)
                    .Append("; entity=").Append(diagnostic.EntityId)
                    .Append("; message=").Append(diagnostic.Message)
                    .AppendLine();
            }
            builder.AppendLine("CONSTRAINT_DIAGNOSTICS_END");
            return builder.ToString();
        }

        private static string FormatMetric(double value)
        {
            if (double.IsPositiveInfinity(value)) return "Infinity";
            if (double.IsNegativeInfinity(value)) return "-Infinity";
            if (double.IsNaN(value)) return "NaN";
            return value.ToString("R", CultureInfo.InvariantCulture);
        }
    }

    public readonly struct SkeletonConstraintDiagnostic
    {
        public readonly string Code;
        public readonly string EntityId;
        public readonly string Message;
        public readonly bool IsError;

        public SkeletonConstraintDiagnostic(string code, string entityId, string message, bool isError)
        {
            Code = code ?? string.Empty;
            EntityId = entityId ?? string.Empty;
            Message = message ?? string.Empty;
            IsError = isError;
        }
    }

    public readonly struct SkeletonSpanConstraintMetric
    {
        public readonly string SpanId;
        public readonly double ArcLength;
        public readonly double MinimumCurvatureRadius;
        public readonly bool HasBranchStart;
        public readonly bool HasBranchEnd;
        // Retain the original public field for source compatibility.
        public readonly bool HasTwoBranchEnds;
        public readonly double ResidualLengthAfterPortTrims;

        public SkeletonSpanConstraintMetric(string spanId, double arcLength,
            double minimumCurvatureRadius, bool hasBranchStart, bool hasBranchEnd,
            double residualLengthAfterPortTrims)
        {
            SpanId = spanId ?? string.Empty;
            ArcLength = arcLength;
            MinimumCurvatureRadius = minimumCurvatureRadius;
            HasBranchStart = hasBranchStart;
            HasBranchEnd = hasBranchEnd;
            HasTwoBranchEnds = hasBranchStart && hasBranchEnd;
            ResidualLengthAfterPortTrims = residualLengthAfterPortTrims;
        }

        public SkeletonSpanConstraintMetric(string spanId, double arcLength,
            double minimumCurvatureRadius, bool hasTwoBranchEnds, double residualLengthAfterPortTrims)
            : this(spanId, arcLength, minimumCurvatureRadius,
                hasTwoBranchEnds, hasTwoBranchEnds, residualLengthAfterPortTrims)
        {
        }
    }

    /// <summary>
    /// Solves branch port radii as a graph-wide constraint problem before mesh generation.
    /// The local cap preserves the former radius policy; paired-span constraints can only reduce
    /// radii when both ends would otherwise consume the same structural runout.
    /// </summary>
    public static class SkeletonConstraintSolver
    {
        private const double MinimumSegmentLength = 1e-6d;
        private const float AxialLeadRatio = 0.45f;
        private const float MinimumPortNormalAlignment = 0.90f;
        private const float TrimForwardSafetyFactor = 1.10f;

        public static SkeletonJunctionRadiusPlan Solve(ShipSkeletonGraph graph,
            float requestedJunctionRadius = 1.35f,
            float minimumJunctionRadius = 0.120001f,
            float maximumRadiusToAdjacentSegment = 0.55f,
            float minimumResidualSpanLength = 0.05f,
            int curvatureSamplesPerSegment = 24)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            RequireFinitePositive(requestedJunctionRadius, nameof(requestedJunctionRadius));
            RequireFinitePositive(minimumJunctionRadius, nameof(minimumJunctionRadius));
            RequireFinitePositive(maximumRadiusToAdjacentSegment, nameof(maximumRadiusToAdjacentSegment));
            RequireFinitePositive(minimumResidualSpanLength, nameof(minimumResidualSpanLength));
            if (minimumJunctionRadius >= requestedJunctionRadius)
                throw new ArgumentOutOfRangeException(nameof(minimumJunctionRadius), "Minimum junction radius must be smaller than the requested radius.");
            if (maximumRadiusToAdjacentSegment >= 1f)
                throw new ArgumentOutOfRangeException(nameof(maximumRadiusToAdjacentSegment), "The adjacent-segment radius ratio must be below one.");
            if (MinimumPortNormalAlignment - maximumRadiusToAdjacentSegment <=
                TrimForwardSafetyFactor * AxialLeadRatio * maximumRadiusToAdjacentSegment)
                throw new ArgumentOutOfRangeException(nameof(maximumRadiusToAdjacentSegment),
                    "The radius ratio cannot guarantee the one-ended trim forward-projection gate for the minimum accepted port-normal alignment.");
            if (curvatureSamplesPerSegment < 8 || curvatureSamplesPerSegment > 512)
                throw new ArgumentOutOfRangeException(nameof(curvatureSamplesPerSegment));

            var diagnostics = new List<SkeletonConstraintDiagnostic>();
            var initialRadii = new SortedDictionary<string, float>(StringComparer.Ordinal);
            var radii = new SortedDictionary<string, float>(StringComparer.Ordinal);
            var branchIds = new List<string>();
            var constrainedSpans = new List<SkeletonSpan>();
            var metrics = new List<SkeletonSpanConstraintMetric>();
            bool feasible = true;

            foreach (SkeletonJunction junction in graph.Junctions.Values)
                if (junction.Kind == JunctionKind.Branch) branchIds.Add(junction.Id);

            if (branchIds.Count == 0)
                diagnostics.Add(new SkeletonConstraintDiagnostic("no-branch-junctions", graph.RootSpanId,
                    "The graph has no Branch station; no junction radius requires solving.", false));

            for (int i = 0; i < branchIds.Count; i++)
            {
                string junctionId = branchIds[i];
                float minimumAdjacent = float.PositiveInfinity;
                int incidentCount = 0;
                foreach (SkeletonSpan span in graph.Spans.Values)
                {
                    bool atStart = span.FromJunctionId == junctionId;
                    bool atEnd = span.ToJunctionId == junctionId;
                    if (!atStart && !atEnd) continue;
                    double adjacentLength = atStart
                        ? Distance(span.Spine[0], span.Spine[1])
                        : Distance(span.Spine[span.Spine.Count - 1], span.Spine[span.Spine.Count - 2]);
                    if (!IsFinite(adjacentLength) || adjacentLength <= MinimumSegmentLength)
                    {
                        diagnostics.Add(new SkeletonConstraintDiagnostic("degenerate-junction-runout", span.Id,
                            "The first control segment at Branch '" + junctionId + "' has length " + Format(adjacentLength) + ".", true));
                        feasible = false;
                        continue;
                    }
                    minimumAdjacent = Math.Min(minimumAdjacent, (float)adjacentLength);
                    incidentCount++;
                }

                if (incidentCount < 3 || !IsFinite(minimumAdjacent))
                {
                    diagnostics.Add(new SkeletonConstraintDiagnostic("invalid-branch-incidence", junctionId,
                        "A Branch station requires at least three valid incident spans.", true));
                    feasible = false;
                    continue;
                }

                float localMaximum = Math.Min(requestedJunctionRadius,
                    minimumAdjacent * maximumRadiusToAdjacentSegment);
                if (!IsFinite(localMaximum) || localMaximum < minimumJunctionRadius)
                {
                    diagnostics.Add(new SkeletonConstraintDiagnostic("junction-radius-below-minimum", junctionId,
                        "Available local radius " + Format(localMaximum) + " is below the required minimum " +
                        Format(minimumJunctionRadius) + ". Minimum adjacent segment=" + Format(minimumAdjacent) + ".", true));
                    feasible = false;
                    continue;
                }
                initialRadii.Add(junctionId, localMaximum);
                radii.Add(junctionId, localMaximum);
            }

            // Build stable arc-length metrics once. Catmull-Rom is the actual curve used by the sweep adapter.
            var arcLengths = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (SkeletonSpan span in graph.Spans.Values)
            {
                if (!TryCreateSpline(span, out CatmullRomSpline spline, out string splineError))
                {
                    diagnostics.Add(new SkeletonConstraintDiagnostic("invalid-span-curve", span.Id, splineError, true));
                    feasible = false;
                    continue;
                }

                try
                {
                    double arcLength = spline.BuildArcLengthTable(96).TotalLength;
                    double minimumCurvatureRadius = EstimateMinimumCurvatureRadius(spline, curvatureSamplesPerSegment);
                    arcLengths.Add(span.Id, arcLength);
                    bool branchStart = graph.Junctions[span.FromJunctionId].Kind == JunctionKind.Branch;
                    bool branchEnd = graph.Junctions[span.ToJunctionId].Kind == JunctionKind.Branch;
                    if (branchStart || branchEnd) constrainedSpans.Add(span);
                    metrics.Add(new SkeletonSpanConstraintMetric(span.Id, arcLength,
                        minimumCurvatureRadius, branchStart, branchEnd, double.NaN));
                }
                catch (Exception exception)
                {
                    diagnostics.Add(new SkeletonConstraintDiagnostic("span-analysis-failed", span.Id,
                        "Could not evaluate the authored Catmull-Rom curve: " + exception.Message, true));
                    feasible = false;
                }
            }

            // Solve each connected component of the Branch graph with one shared scale factor.
            // Every span incident to a Branch participates, including Branch-to-Root and
            // Branch-to-Terminal spans that have only one trimmed port. This prevents a short
            // one-ended wing/pylon/fin from escaping the structural runout budget.
            constrainedSpans.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            var branchAdjacency = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            for (int i = 0; i < branchIds.Count; i++)
                branchAdjacency[branchIds[i]] = new List<string>();
            for (int i = 0; i < constrainedSpans.Count; i++)
            {
                SkeletonSpan span = constrainedSpans[i];
                if (graph.Junctions[span.FromJunctionId].Kind != JunctionKind.Branch ||
                    graph.Junctions[span.ToJunctionId].Kind != JunctionKind.Branch) continue;
                if (!branchAdjacency.ContainsKey(span.FromJunctionId) || !branchAdjacency.ContainsKey(span.ToJunctionId) ||
                    !radii.ContainsKey(span.FromJunctionId) || !radii.ContainsKey(span.ToJunctionId))
                    continue;
                branchAdjacency[span.FromJunctionId].Add(span.ToJunctionId);
                branchAdjacency[span.ToJunctionId].Add(span.FromJunctionId);
            }

            var visitedBranches = new HashSet<string>(StringComparer.Ordinal);
            for (int branchIndex = 0; branchIndex < branchIds.Count; branchIndex++)
            {
                string seedBranch = branchIds[branchIndex];
                if (visitedBranches.Contains(seedBranch) || !radii.ContainsKey(seedBranch)) continue;

                var component = new HashSet<string>(StringComparer.Ordinal);
                var pending = new Stack<string>();
                pending.Push(seedBranch);
                visitedBranches.Add(seedBranch);
                while (pending.Count > 0)
                {
                    string current = pending.Pop();
                    component.Add(current);
                    List<string> neighbours = branchAdjacency[current];
                    neighbours.Sort(StringComparer.Ordinal);
                    for (int n = 0; n < neighbours.Count; n++)
                    {
                        string neighbour = neighbours[n];
                        if (!visitedBranches.Add(neighbour)) continue;
                        pending.Push(neighbour);
                    }
                }

                var componentSpans = new List<SkeletonSpan>();
                for (int i = 0; i < constrainedSpans.Count; i++)
                {
                    SkeletonSpan candidate = constrainedSpans[i];
                    bool startInComponent = graph.Junctions[candidate.FromJunctionId].Kind == JunctionKind.Branch &&
                        component.Contains(candidate.FromJunctionId) && radii.ContainsKey(candidate.FromJunctionId);
                    bool endInComponent = graph.Junctions[candidate.ToJunctionId].Kind == JunctionKind.Branch &&
                        component.Contains(candidate.ToJunctionId) && radii.ContainsKey(candidate.ToJunctionId);
                    if (startInComponent || endInComponent) componentSpans.Add(candidate);
                }
                if (componentSpans.Count == 0) continue;

                if (!ComponentFits(componentSpans, initialRadii, arcLengths,
                    minimumJunctionRadius, minimumResidualSpanLength, 0f))
                {
                    for (int i = 0; i < componentSpans.Count; i++)
                    {
                        SkeletonSpan span = componentSpans[i];
                        float startMinimum = graph.Junctions[span.FromJunctionId].Kind == JunctionKind.Branch
                            ? minimumJunctionRadius : 0f;
                        float endMinimum = graph.Junctions[span.ToJunctionId].Kind == JunctionKind.Branch
                            ? minimumJunctionRadius : 0f;
                        double startAdjacent = Distance(span.Spine[0], span.Spine[1]);
                        double endAdjacent = Distance(span.Spine[span.Spine.Count - 1], span.Spine[span.Spine.Count - 2]);
                        double allowed = arcLengths[span.Id] - minimumResidualSpanLength;
                        if (!Fits(startMinimum, endMinimum, startAdjacent, endAdjacent, allowed))
                        {
                            diagnostics.Add(new SkeletonConstraintDiagnostic("branch-span-runout-infeasible", span.Id,
                                "Even the minimum port radii " + Format(minimumJunctionRadius) + " consume more than the " +
                                Format(arcLengths[span.Id]) + " span length while preserving the required " +
                                Format(minimumResidualSpanLength) + " structural core.", true));
                            feasible = false;
                        }
                    }
                    continue;
                }

                if (ComponentFits(componentSpans, initialRadii, arcLengths,
                    minimumJunctionRadius, minimumResidualSpanLength, 1f))
                    continue;

                float scaleLow = 0f;
                float scaleHigh = 1f;
                for (int iteration = 0; iteration < 48; iteration++)
                {
                    float scale = (scaleLow + scaleHigh) * 0.5f;
                    if (ComponentFits(componentSpans, initialRadii, arcLengths,
                        minimumJunctionRadius, minimumResidualSpanLength, scale))
                        scaleLow = scale;
                    else
                        scaleHigh = scale;
                }

                foreach (string junctionId in component)
                    radii[junctionId] = Math.Max(minimumJunctionRadius, initialRadii[junctionId] * scaleLow);
            }

            // The final pass records the remaining structural core after the solved trims.
            var residualBySpan = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < constrainedSpans.Count; i++)
            {
                SkeletonSpan span = constrainedSpans[i];
                if (!arcLengths.TryGetValue(span.Id, out double arcLength)) continue;
                bool branchStart = graph.Junctions[span.FromJunctionId].Kind == JunctionKind.Branch;
                bool branchEnd = graph.Junctions[span.ToJunctionId].Kind == JunctionKind.Branch;
                float startRadius = branchStart && radii.TryGetValue(span.FromJunctionId, out float sr) ? sr : 0f;
                float endRadius = branchEnd && radii.TryGetValue(span.ToJunctionId, out float er) ? er : 0f;
                double startAdjacent = Distance(span.Spine[0], span.Spine[1]);
                double endAdjacent = Distance(span.Spine[span.Spine.Count - 1], span.Spine[span.Spine.Count - 2]);
                double residual = arcLength - PortConsumption(startRadius, startAdjacent) -
                    PortConsumption(endRadius, endAdjacent);
                residualBySpan[span.Id] = residual;
                if (!IsFinite(residual) || residual + 1e-6d < minimumResidualSpanLength)
                {
                    diagnostics.Add(new SkeletonConstraintDiagnostic("branch-span-core-too-short", span.Id,
                        "Solved Branch-port trims leave " + Format(residual) + " units; required=" +
                        Format(minimumResidualSpanLength) + ". BranchStart=" + branchStart + ", BranchEnd=" + branchEnd + ".", true));
                    feasible = false;
                }
            }

            foreach (KeyValuePair<string, float> pair in radii)
            {
                float initial = initialRadii[pair.Key];
                if (pair.Value + 1e-5f < initial)
                    diagnostics.Add(new SkeletonConstraintDiagnostic("junction-radius-reduced", pair.Key,
                        "Graph-wide runout solving reduced the local radius from " + Format(initial) +
                        " to " + Format(pair.Value) + " so connected branch spans retain structural core length.", false));
            }

            var completedMetrics = new List<SkeletonSpanConstraintMetric>(metrics.Count);
            for (int i = 0; i < metrics.Count; i++)
            {
                SkeletonSpanConstraintMetric metric = metrics[i];
                double residual;
                bool hasResidual = residualBySpan.TryGetValue(metric.SpanId, out residual);
                completedMetrics.Add(new SkeletonSpanConstraintMetric(metric.SpanId, metric.ArcLength,
                    metric.MinimumCurvatureRadius, metric.HasBranchStart, metric.HasBranchEnd,
                    hasResidual ? residual : double.NaN));
            }

            diagnostics.Add(new SkeletonConstraintDiagnostic("curvature-metric-advisory", graph.RootSpanId,
                "Per-span minimum centerline curvature radii were measured for diagnostics. They are not used as a hard gate because the sweep's effective bend support depends on its rotation-minimizing frame and profile orientation; the generated triangle mesh remains the authoritative self-intersection gate.", false));

            return new SkeletonJunctionRadiusPlan(radii, diagnostics, completedMetrics, feasible,
                requestedJunctionRadius, minimumJunctionRadius, maximumRadiusToAdjacentSegment,
                minimumResidualSpanLength, curvatureSamplesPerSegment);
        }

        private static bool TryCreateSpline(SkeletonSpan span, out CatmullRomSpline spline, out string error)
        {
            spline = null;
            error = string.Empty;
            var points = new List<float3>(span.Spine.Count);
            for (int i = 0; i < span.Spine.Count; i++)
            {
                Vector3d point = span.Spine[i];
                if (!IsFinite(point.X) || !IsFinite(point.Y) || !IsFinite(point.Z))
                { error = "Control point " + i + " contains NaN or Infinity."; return false; }
                points.Add(new float3((float)point.X, (float)point.Y, (float)point.Z));
                if (i > 0 && Distance(span.Spine[i - 1], point) <= MinimumSegmentLength)
                { error = "Consecutive control points " + (i - 1) + " and " + i + " form a zero-length segment."; return false; }
            }
            try
            {
                spline = new CatmullRomSpline(points);
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        private static double EstimateMinimumCurvatureRadius(CatmullRomSpline spline, int samplesPerSegment)
        {
            double minimumRadius = double.PositiveInfinity;
            float inverseSegmentCount = 1f / spline.SegmentCount;
            float derivativeStep = inverseSegmentCount / (samplesPerSegment * 4f);
            for (int segment = 0; segment < spline.SegmentCount; segment++)
            {
                for (int sample = 1; sample <= samplesPerSegment; sample++)
                {
                    float local = sample / (float)(samplesPerSegment + 1);
                    float t = (segment + local) * inverseSegmentCount;
                    float3 first = spline.EvaluateDerivative(t);
                    float3 before = spline.EvaluateDerivative(t - derivativeStep);
                    float3 after = spline.EvaluateDerivative(t + derivativeStep);
                    float3 second = (after - before) / (2f * derivativeStep);
                    double speed = math.length(first);
                    if (!IsFinite(speed) || speed <= 1e-7d) continue;
                    double curvature = math.length(math.cross(first, second)) / (speed * speed * speed);
                    if (IsFinite(curvature) && curvature > 1e-8d)
                        minimumRadius = Math.Min(minimumRadius, 1d / curvature);
                }
            }
            return minimumRadius;
        }

        private static bool ComponentFits(IList<SkeletonSpan> spans,
            IDictionary<string, float> initialRadii, IDictionary<string, double> arcLengths,
            float minimumRadius, float minimumResidualLength, float scale)
        {
            for (int i = 0; i < spans.Count; i++)
            {
                SkeletonSpan span = spans[i];
                float startRadius = initialRadii.ContainsKey(span.FromJunctionId)
                    ? Math.Max(minimumRadius, initialRadii[span.FromJunctionId] * scale) : 0f;
                float endRadius = initialRadii.ContainsKey(span.ToJunctionId)
                    ? Math.Max(minimumRadius, initialRadii[span.ToJunctionId] * scale) : 0f;
                double startAdjacent = Distance(span.Spine[0], span.Spine[1]);
                double endAdjacent = Distance(span.Spine[span.Spine.Count - 1], span.Spine[span.Spine.Count - 2]);
                double availableLength = arcLengths[span.Id] - minimumResidualLength;
                if (!Fits(startRadius, endRadius, startAdjacent, endAdjacent, availableLength))
                    return false;
            }
            return true;
        }

        private static bool Fits(float startRadius, float endRadius, double startAdjacent,
            double endAdjacent, double availableLength)
        {
            if ((startRadius > 0f && startAdjacent <= startRadius) ||
                (endRadius > 0f && endAdjacent <= endRadius) || availableLength <= 0d)
                return false;
            double consumed = PortConsumption(startRadius, startAdjacent) +
                PortConsumption(endRadius, endAdjacent);
            return IsFinite(consumed) && consumed <= availableLength;
        }

        private static double PortConsumption(float radius, double adjacentLength)
        {
            if (radius <= 0f) return 0d;
            if (adjacentLength <= radius) return double.PositiveInfinity;
            // TryTrimSpanAtPort caps the lead at 0.45 * radius. Use that maximum rather than
            // the smaller collinear estimate: a valid sphere port may be angled up to acos(0.90)
            // from the graph tangent, which can leave more distance for the axial lead.
            return radius * (1d + AxialLeadRatio);
        }

        private static double Distance(Vector3d a, Vector3d b)
        {
            double x = a.X - b.X;
            double y = a.Y - b.Y;
            double z = a.Z - b.Z;
            return Math.Sqrt(x * x + y * y + z * z);
        }

        private static void RequireFinitePositive(float value, string name)
        {
            if (!IsFinite(value) || value <= 0f) throw new ArgumentOutOfRangeException(name);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        private static string Format(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
