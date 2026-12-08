using System;
using System.Collections.Generic;

namespace Ship.Model
{
    public sealed class SkeletonGraphValidationIssue
    {
        public string Path { get; }
        public string Message { get; }

        internal SkeletonGraphValidationIssue(string path, string message)
        {
            Path = path ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public override string ToString() => Path + ": " + Message;
    }

    public sealed class SkeletonGraphValidationResult
    {
        private readonly IReadOnlyList<SkeletonGraphValidationIssue> issues;
        public bool IsValid => issues.Count == 0;
        public IReadOnlyList<SkeletonGraphValidationIssue> Issues => issues;

        internal SkeletonGraphValidationResult(List<SkeletonGraphValidationIssue> issues)
        {
            this.issues = issues.AsReadOnly();
        }

        public string ToSummary() => "SkeletonGraph validation " + (IsValid ? "passed" : "failed") +
            "; issues=" + issues.Count + ".";
    }

    /// <summary>
    /// Validates numeric and structural graph invariants before document evaluation or CAD generation.
    /// The graph constructor already rejects duplicate IDs, disconnected graphs, invalid degrees and
    /// mismatched junction endpoints; this validator additionally rejects non-finite coordinates,
    /// zero-length spine edges, invalid frame hints and malformed enum/flag values.
    /// </summary>
    public static class SkeletonGraphValidator
    {
        public const double DefaultPositionTolerance = 1e-6;
        public const double MinimumSegmentLength = 1e-6;

        public static SkeletonGraphValidationResult Validate(ShipSkeletonGraph graph,
            double positionTolerance = DefaultPositionTolerance)
        {
            var issues = new List<SkeletonGraphValidationIssue>();
            if (graph == null)
            {
                issues.Add(new SkeletonGraphValidationIssue("graph", "Graph is null."));
                return new SkeletonGraphValidationResult(issues);
            }
            if (!IsFinite(positionTolerance) || positionTolerance <= 0d)
            {
                issues.Add(new SkeletonGraphValidationIssue("tolerance", "Position tolerance must be finite and positive."));
                return new SkeletonGraphValidationResult(issues);
            }
            if (string.IsNullOrWhiteSpace(graph.RootSpanId) || !graph.Spans.ContainsKey(graph.RootSpanId))
                issues.Add(new SkeletonGraphValidationIssue("rootSpanId", "Root span ID is missing from the graph."));

            var junctionPositions = new Dictionary<string, Vector3d>(StringComparer.Ordinal);
            foreach (SkeletonJunction junction in graph.Junctions.Values)
            {
                if (junction == null)
                {
                    issues.Add(new SkeletonGraphValidationIssue("junction", "Null junction entry."));
                    continue;
                }
                if (!Enum.IsDefined(typeof(JunctionKind), junction.Kind))
                    issues.Add(new SkeletonGraphValidationIssue("junction." + junction.Id + ".kind", "Unknown junction kind."));
            }

            foreach (SkeletonSpan span in graph.Spans.Values)
            {
                string path = "span." + (span == null ? "(null)" : span.Id);
                if (span == null)
                {
                    issues.Add(new SkeletonGraphValidationIssue("span", "Null span entry."));
                    continue;
                }
                if (span.Spine == null || span.Spine.Count < 2)
                {
                    issues.Add(new SkeletonGraphValidationIssue(path + ".spine", "At least two points are required."));
                    continue;
                }
                if (!IsFinite(span.TaperPower) || span.TaperPower <= 0d)
                    issues.Add(new SkeletonGraphValidationIssue(path + ".taperPower", "Taper power must be finite and positive."));
                if (!Enum.IsDefined(typeof(ProfileFamilyId), span.ProfileFamily) ||
                    !Enum.IsDefined(typeof(SpanRole), span.Role) ||
                    !Enum.IsDefined(typeof(SpanSymmetryRole), span.Symmetry))
                    issues.Add(new SkeletonGraphValidationIssue(path, "Span contains an unknown enum value."));
                if ((((int)span.HardEdges) & ~((int)HardEdgeMask.All)) != 0)
                    issues.Add(new SkeletonGraphValidationIssue(path + ".hardEdges", "HardEdgeMask contains unsupported bits."));
                if (!IsFinite(span.UpHint.X) || !IsFinite(span.UpHint.Y) || !IsFinite(span.UpHint.Z) ||
                    LengthSquared(span.UpHint) <= MinimumSegmentLength * MinimumSegmentLength)
                    issues.Add(new SkeletonGraphValidationIssue(path + ".upHint", "UpHint must be finite and non-zero."));
                ValidateProfile(span.Profile, path + ".profile", issues);
                for (int keyIndex = 0; keyIndex < span.ProfileOverrides.Count; keyIndex++)
                {
                    ProfileKey key = span.ProfileOverrides[keyIndex];
                    if (key == null) issues.Add(new SkeletonGraphValidationIssue(path + ".profileOverrides[" + keyIndex + "]", "Profile key is null."));
                    else ValidateProfile(key.Parameters, path + ".profileOverrides[" + keyIndex + "]", issues);
                }

                for (int pointIndex = 0; pointIndex < span.Spine.Count; pointIndex++)
                {
                    Vector3d point = span.Spine[pointIndex];
                    if (!IsFinite(point.X) || !IsFinite(point.Y) || !IsFinite(point.Z))
                    {
                        issues.Add(new SkeletonGraphValidationIssue(path + ".spine[" + pointIndex + "]", "Spine point must be finite."));
                        continue;
                    }
                    if (pointIndex > 0)
                    {
                        Vector3d previous = span.Spine[pointIndex - 1];
                        if (!IsFinite(previous.X) || !IsFinite(previous.Y) || !IsFinite(previous.Z)) continue;
                        double dx = point.X - previous.X, dy = point.Y - previous.Y, dz = point.Z - previous.Z;
                        if (dx * dx + dy * dy + dz * dz <= MinimumSegmentLength * MinimumSegmentLength)
                            issues.Add(new SkeletonGraphValidationIssue(path + ".spine[" + pointIndex + "]", "Adjacent spine points form a zero-length or degenerate segment."));
                    }
                }

                ValidateJunctionEndpoint(junctionPositions, span.FromJunctionId, span.Spine[0],
                    path + ".fromJunctionId", positionTolerance, issues);
                ValidateJunctionEndpoint(junctionPositions, span.ToJunctionId, span.Spine[span.Spine.Count - 1],
                    path + ".toJunctionId", positionTolerance, issues);
            }

            return new SkeletonGraphValidationResult(issues);
        }

        private static void ValidateJunctionEndpoint(Dictionary<string, Vector3d> positions, string junctionId,
            Vector3d point, string path, double tolerance, List<SkeletonGraphValidationIssue> issues)
        {
            if (!IsFinite(point.X) || !IsFinite(point.Y) || !IsFinite(point.Z)) return;
            if (!positions.TryGetValue(junctionId, out Vector3d existing))
            {
                positions.Add(junctionId, point);
                return;
            }
            double dx = point.X - existing.X, dy = point.Y - existing.Y, dz = point.Z - existing.Z;
            if (dx * dx + dy * dy + dz * dz > tolerance * tolerance)
                issues.Add(new SkeletonGraphValidationIssue(path, "Junction endpoint does not coincide with the other incident spans."));
        }

        private static void ValidateProfile(ProfileParams profile, string path,
            List<SkeletonGraphValidationIssue> issues)
        {
            if (profile == null)
            {
                issues.Add(new SkeletonGraphValidationIssue(path, "Profile parameters are missing."));
                return;
            }
            if (!IsFinite(profile.ChineHeight) || !IsFinite(profile.ChineAngle) ||
                !IsFinite(profile.WidthRatio) || !IsFinite(profile.BellyFlatness) ||
                !IsFinite(profile.LeadingEdgeSharpness) || !IsFinite(profile.DeckCrown) || profile.WidthRatio <= 0d)
                issues.Add(new SkeletonGraphValidationIssue(path, "Profile parameters must be finite and WidthRatio must be positive."));
        }

        private static double LengthSquared(Vector3d value)
            => value.X * value.X + value.Y * value.Y + value.Z * value.Z;

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
