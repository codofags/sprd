using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SporeShipCreator
{
    /// <summary>Proof result for the full interpolated SectionProfileTrack, not just its sampled rings.</summary>
    public sealed class SweepProfileSimplicityReport
    {
        public CertificationStatus Status { get; private set; }
        public int KeyIntervals { get; private set; }
        public int SubintervalsVisited { get; private set; }
        public long PredicateCount { get; private set; }
        public string Diagnostic { get; private set; }

        internal SweepProfileSimplicityReport(CertificationStatus status, int keyIntervals,
            int subintervalsVisited, long predicateCount, string diagnostic)
        {
            Status = status; KeyIntervals = keyIntervals; SubintervalsVisited = subintervalsVisited;
            PredicateCount = predicateCount; Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>
    /// Certifies every cross-section in the continuous profile family used by ParametricHullSweep.
    /// The current proof covers the exact smoothstep interpolation when all bevels are zero. A profile
    /// with bevels is conservatively UNKNOWN until the normalized-offset bevel construction has its
    /// own interval derivative and clearance proof.
    /// </summary>
    public static class SweepProfileSimplicityCertificate
    {
        private struct PointFamily
        {
            public ExactRational Ax, Ay, Dx, Dy;
            public RationalInterval AtX(RationalInterval parameter)
            { return RationalInterval.Point(Ax) + parameter * Dx; }
            public RationalInterval AtY(RationalInterval parameter)
            { return RationalInterval.Point(Ay) + parameter * Dy; }
            public ExactVector2 At(ExactRational parameter)
            { return new ExactVector2(Ax + Dx * parameter, Ay + Dy * parameter); }
        }

        private struct IntervalPoint
        {
            public RationalInterval X, Y;
            public IntervalPoint(RationalInterval x, RationalInterval y) { X = x; Y = y; }
        }

        private sealed class Budget
        {
            public int Nodes;
            public long Predicates;
            public readonly int MaximumNodes;
            public readonly long MaximumPredicates;
            public Budget(int maximumNodes, long maximumPredicates)
            { MaximumNodes = maximumNodes; MaximumPredicates = maximumPredicates; }
        }

        public static SweepProfileSimplicityReport Validate(SectionProfileTrack track,
            int maximumDepth = 24, int maximumNodes = 100000, long maximumPredicates = 4000000L)
        {
            if (track == null) throw new ArgumentNullException(nameof(track));
            if (maximumDepth < 0) throw new ArgumentOutOfRangeException(nameof(maximumDepth));
            if (maximumNodes < 1) throw new ArgumentOutOfRangeException(nameof(maximumNodes));
            if (maximumPredicates < 1) throw new ArgumentOutOfRangeException(nameof(maximumPredicates));

            SectionProfileKey[] keys = track.CopyKeys();
            var budget = new Budget(maximumNodes, maximumPredicates);
            for (int k = 0; k < keys.Length; k++)
            {
                SectionProfile profile = keys[k].Profile;
                for (int c = 0; c < profile.Count; c++)
                {
                    if (profile.GetCorner(c).Bevel > 1e-6f)
                        return new SweepProfileSimplicityReport(CertificationStatus.Unknown, keys.Length - 1,
                            budget.Nodes, budget.Predicates,
                            "Profile key interval " + Math.Max(0, k - 1) + " contains beveled corners; the normalized-offset bevel family is not yet interval-certified.");
                }
            }

            for (int keyIndex = 0; keyIndex + 1 < keys.Length; keyIndex++)
            {
                int count = keys[keyIndex].Profile.Count;
                var family = new PointFamily[count];
                for (int i = 0; i < count; i++)
                {
                    float2 a = keys[keyIndex].Profile.GetCorner(i).Position;
                    float2 b = keys[keyIndex + 1].Profile.GetCorner(i).Position;
                    ExactRational ax = ExactRational.FromSingle(a.x);
                    ExactRational ay = ExactRational.FromSingle(a.y);
                    family[i] = new PointFamily
                    {
                        Ax = ax,
                        Ay = ay,
                        Dx = ExactRational.FromSingle(b.x) - ax,
                        Dy = ExactRational.FromSingle(b.y) - ay
                    };
                }

                RationalInterval initial = new RationalInterval(ExactRational.Zero, ExactRational.One);
                string failure;
                if (!CertifyInterval(family, initial, 0, maximumDepth, budget, out failure))
                {
                    CertificationStatus status = failure.StartsWith("WITNESS:", StringComparison.Ordinal)
                        ? CertificationStatus.CertifiedInvalid : CertificationStatus.Unknown;
                    return new SweepProfileSimplicityReport(status, keys.Length - 1,
                        budget.Nodes, budget.Predicates,
                        "Profile key interval " + keyIndex + ": " + failure);
                }
            }

            return new SweepProfileSimplicityReport(CertificationStatus.CertifiedValid, keys.Length - 1,
                budget.Nodes, budget.Predicates,
                "Every smoothstep-interpolated un-beveled section is certified closed, regular and simple over all profile-key intervals.");
        }

        private static bool CertifyInterval(PointFamily[] points, RationalInterval parameter, int depth,
            int maximumDepth, Budget budget, out string failure)
        {
            failure = string.Empty;
            if (++budget.Nodes > budget.MaximumNodes)
            { failure = "UNKNOWN: profile simplicity subdivision node budget exhausted."; return false; }

            int count = points.Length;
            var intervalPoints = new IntervalPoint[count];
            for (int i = 0; i < count; i++)
                intervalPoints[i] = new IntervalPoint(points[i].AtX(parameter), points[i].AtY(parameter));

            bool resolved = true;
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                RationalInterval dx = intervalPoints[next].X - intervalPoints[i].X;
                RationalInterval dy = intervalPoints[next].Y - intervalPoints[i].Y;
                RationalInterval lengthSquared = dx.Square() + dy.Square();
                budget.Predicates++;
                if (budget.Predicates > budget.MaximumPredicates)
                { failure = "UNKNOWN: profile simplicity predicate budget exhausted."; return false; }
                if (lengthSquared.Lower <= ExactRational.Zero) resolved = false;
            }

            // Adjacent edges are allowed their common endpoint, but not a collinear reversal
            // that overlaps an interval of positive length.
            for (int i = 0; i < count; i++)
            {
                int prev = (i + count - 1) % count;
                int next = (i + 1) % count;
                RationalInterval turn = Orient(intervalPoints[prev], intervalPoints[i], intervalPoints[next]);
                RationalInterval incomingX = intervalPoints[i].X - intervalPoints[prev].X;
                RationalInterval incomingY = intervalPoints[i].Y - intervalPoints[prev].Y;
                RationalInterval outgoingX = intervalPoints[next].X - intervalPoints[i].X;
                RationalInterval outgoingY = intervalPoints[next].Y - intervalPoints[i].Y;
                RationalInterval dot = incomingX * outgoingX + incomingY * outgoingY;
                budget.Predicates += 2;
                if (budget.Predicates > budget.MaximumPredicates)
                { failure = "UNKNOWN: profile simplicity predicate budget exhausted."; return false; }
                if (!turn.ExcludesZero && dot.Lower <= ExactRational.Zero) resolved = false;
            }

            // Non-adjacent closed edges must be strictly separated. Orient intervals are
            // evaluated over the complete interpolation parameter interval.
            for (int i = 0; i < count; i++)
            {
                int iNext = (i + 1) % count;
                for (int j = i + 1; j < count; j++)
                {
                    int jNext = (j + 1) % count;
                    if (iNext == j || jNext == i) continue;
                    RationalInterval o1 = Orient(intervalPoints[i], intervalPoints[iNext], intervalPoints[j]);
                    RationalInterval o2 = Orient(intervalPoints[i], intervalPoints[iNext], intervalPoints[jNext]);
                    RationalInterval o3 = Orient(intervalPoints[j], intervalPoints[jNext], intervalPoints[i]);
                    RationalInterval o4 = Orient(intervalPoints[j], intervalPoints[jNext], intervalPoints[iNext]);
                    budget.Predicates += 4;
                    if (budget.Predicates > budget.MaximumPredicates)
                    { failure = "UNKNOWN: profile simplicity predicate budget exhausted."; return false; }
                    bool separated = SameStrictSign(o1, o2) || SameStrictSign(o3, o4);
                    if (!separated) resolved = false;
                }
            }

            if (resolved) return true;

            ExactRational sample = (parameter.Lower + parameter.Upper) / new ExactRational(2);
            if (HasExactIntersectionAt(points, sample, out string witness))
            { failure = "WITNESS: " + witness + " at exact smoothstep blend " + sample + "."; return false; }

            if (depth >= maximumDepth || parameter.IsPoint)
            { failure = "UNKNOWN: unresolved profile predicates at depth " + depth + ", parameter=" + parameter + "."; return false; }

            ExactRational midpoint = sample;
            RationalInterval left = new RationalInterval(parameter.Lower, midpoint);
            RationalInterval right = new RationalInterval(midpoint, parameter.Upper);
            if (!CertifyInterval(points, left, depth + 1, maximumDepth, budget, out failure)) return false;
            return CertifyInterval(points, right, depth + 1, maximumDepth, budget, out failure);
        }

        private static bool HasExactIntersectionAt(PointFamily[] points, ExactRational parameter, out string witness)
        {
            witness = string.Empty;
            int count = points.Length;
            var values = new ExactVector2[count];
            for (int i = 0; i < count; i++) values[i] = points[i].At(parameter);

            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                if (values[i].Equals(values[next]))
                { witness = "zero-length profile edge " + i; return true; }
                int prev = (i + count - 1) % count;
                ExactVector2 incoming = values[i] - values[prev];
                ExactVector2 outgoing = values[next] - values[i];
                if (ExactTriangleIntersection.Orient2D(values[prev], values[i], values[next]) == 0 &&
                    ExactVector2.Cross(incoming, outgoing).IsZero &&
                    incoming.X * outgoing.X + incoming.Y * outgoing.Y <= ExactRational.Zero)
                { witness = "adjacent profile edges overlap at corner " + i; return true; }
            }

            for (int i = 0; i < count; i++)
            {
                int iNext = (i + 1) % count;
                for (int j = i + 1; j < count; j++)
                {
                    int jNext = (j + 1) % count;
                    if (iNext == j || jNext == i) continue;
                    if (SegmentsIntersect(values[i], values[iNext], values[j], values[jNext]))
                    { witness = "non-adjacent profile edges " + i + " and " + j + " intersect"; return true; }
                }
            }
            return false;
        }

        private static bool SegmentsIntersect(ExactVector2 a, ExactVector2 b, ExactVector2 c, ExactVector2 d)
        {
            int o1 = ExactTriangleIntersection.Orient2D(a, b, c);
            int o2 = ExactTriangleIntersection.Orient2D(a, b, d);
            int o3 = ExactTriangleIntersection.Orient2D(c, d, a);
            int o4 = ExactTriangleIntersection.Orient2D(c, d, b);
            if (o1 == 0 && OnSegment(a, b, c)) return true;
            if (o2 == 0 && OnSegment(a, b, d)) return true;
            if (o3 == 0 && OnSegment(c, d, a)) return true;
            if (o4 == 0 && OnSegment(c, d, b)) return true;
            return o1 * o2 < 0 && o3 * o4 < 0;
        }

        private static bool OnSegment(ExactVector2 a, ExactVector2 b, ExactVector2 p)
        {
            ExactRational minX = a.X <= b.X ? a.X : b.X;
            ExactRational maxX = a.X >= b.X ? a.X : b.X;
            ExactRational minY = a.Y <= b.Y ? a.Y : b.Y;
            ExactRational maxY = a.Y >= b.Y ? a.Y : b.Y;
            return p.X >= minX && p.X <= maxX && p.Y >= minY && p.Y <= maxY;
        }

        private static RationalInterval Orient(IntervalPoint a, IntervalPoint b, IntervalPoint c)
        {
            return (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        }

        private static bool SameStrictSign(RationalInterval a, RationalInterval b)
        {
            return (a.Lower > ExactRational.Zero && b.Lower > ExactRational.Zero) ||
                   (a.Upper < ExactRational.Zero && b.Upper < ExactRational.Zero);
        }
    }
}
