using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>An immutable, non-degenerate exact segment with canonical endpoint order.</summary>
    public readonly struct ExactSegment3 : IEquatable<ExactSegment3>
    {
        public ExactVector3 Start { get; }
        public ExactVector3 End { get; }

        public ExactSegment3(ExactVector3 a, ExactVector3 b)
        {
            if (a.Equals(b)) throw new ArgumentException("A segment must have two distinct endpoints.");
            if (ExactSegmentChainNormalizer.ComparePoints(a, b) <= 0) { Start = a; End = b; }
            else { Start = b; End = a; }
        }

        public bool Equals(ExactSegment3 other) { return Start.Equals(other.Start) && End.Equals(other.End); }
        public override bool Equals(object obj) { return obj is ExactSegment3 && Equals((ExactSegment3)obj); }
        public override int GetHashCode() { unchecked { return Start.GetHashCode() * 397 ^ End.GetHashCode(); } }
    }

    /// <summary>Deterministic exact normalization of collinear segment fragments and isolated points.</summary>
    public sealed class ExactSegmentChainNormalization
    {
        private readonly ExactSegment3[] segments;
        private readonly ExactVector3[] points;
        public IReadOnlyList<ExactSegment3> Segments { get { return Array.AsReadOnly(segments); } }
        public IReadOnlyList<ExactVector3> IsolatedPoints { get { return Array.AsReadOnly(points); } }
        internal ExactSegmentChainNormalization(List<ExactSegment3> s, List<ExactVector3> p)
        { segments = s.ToArray(); points = p.ToArray(); }
    }

    /// <summary>
    /// Merges exactly collinear overlapping or endpoint-adjacent segment fragments into maximal
    /// segments. It never bridges a positive gap and never merges merely connected non-collinear
    /// edges. All decisions use ExactRational arithmetic; no epsilon or float conversion occurs.
    /// </summary>
    public static class ExactSegmentChainNormalizer
    {
        public static ExactSegmentChainNormalization Normalize(IEnumerable<ExactSegment3> inputSegments,
            IEnumerable<ExactVector3> inputPoints = null)
        {
            if (inputSegments == null) throw new ArgumentNullException(nameof(inputSegments));
            var segments = new List<ExactSegment3>(inputSegments);
            segments.Sort(CompareSegments);

            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < segments.Count && !changed; i++)
                {
                    for (int j = i + 1; j < segments.Count; j++)
                    {
                        ExactSegment3 merged;
                        if (!TryMerge(segments[i], segments[j], out merged)) continue;
                        segments[i] = merged;
                        segments.RemoveAt(j);
                        segments.Sort(CompareSegments);
                        changed = true;
                        break;
                    }
                }
            }

            var points = new List<ExactVector3>();
            if (inputPoints != null)
            {
                foreach (ExactVector3 point in inputPoints)
                {
                    bool represented = false;
                    for (int i = 0; i < segments.Count; i++)
                        if (IsOnSegment(point, segments[i])) { represented = true; break; }
                    if (!represented && !Contains(points, point)) points.Add(point);
                }
            }
            points.Sort(ComparePoints);
            return new ExactSegmentChainNormalization(segments, points);
        }

        private static bool TryMerge(ExactSegment3 a, ExactSegment3 b, out ExactSegment3 merged)
        {
            merged = default(ExactSegment3);
            ExactVector3 da = a.End - a.Start;
            ExactVector3 db = b.End - b.Start;
            ExactVector3 crossDirections = ExactVector3.Cross(da, db);
            if (!crossDirections.X.IsZero || !crossDirections.Y.IsZero || !crossDirections.Z.IsZero) return false;
            ExactVector3 offset = b.Start - a.Start;
            ExactVector3 crossOffset = ExactVector3.Cross(da, offset);
            if (!crossOffset.X.IsZero || !crossOffset.Y.IsZero || !crossOffset.Z.IsZero) return false;

            int axis = !da.X.IsZero ? 0 : (!da.Y.IsZero ? 1 : 2);
            ExactRational a0 = Coordinate(a.Start, axis), a1 = Coordinate(a.End, axis);
            ExactRational b0 = Coordinate(b.Start, axis), b1 = Coordinate(b.End, axis);
            ExactRational low = a0 <= b0 ? a0 : b0;
            ExactRational high = a1 >= b1 ? a1 : b1;
            ExactRational overlapLow = a0 >= b0 ? a0 : b0;
            ExactRational overlapHigh = a1 <= b1 ? a1 : b1;
            // Equality is endpoint adjacency; strict separation is a real gap.
            if (overlapLow > overlapHigh && !(a1 == b0 || b1 == a0)) return false;

            ExactVector3 start = low == a0 ? a.Start : (low == b0 ? b.Start : PointAt(a, axis, low));
            ExactVector3 end = high == a1 ? a.End : (high == b1 ? b.End : PointAt(a, axis, high));
            merged = new ExactSegment3(start, end);
            return true;
        }

        private static bool IsOnSegment(ExactVector3 p, ExactSegment3 s)
        {
            ExactVector3 d = s.End - s.Start;
            ExactVector3 c = ExactVector3.Cross(d, p - s.Start);
            if (!c.X.IsZero || !c.Y.IsZero || !c.Z.IsZero) return false;
            int axis = !d.X.IsZero ? 0 : (!d.Y.IsZero ? 1 : 2);
            ExactRational v = Coordinate(p, axis);
            return v >= Coordinate(s.Start, axis) && v <= Coordinate(s.End, axis);
        }

        private static ExactVector3 PointAt(ExactSegment3 s, int axis, ExactRational coordinate)
        {
            ExactVector3 d = s.End - s.Start;
            return s.Start + d * ((coordinate - Coordinate(s.Start, axis)) / Coordinate(d, axis));
        }
        private static ExactRational Coordinate(ExactVector3 p, int axis)
        { return axis == 0 ? p.X : (axis == 1 ? p.Y : p.Z); }
        private static bool Contains(List<ExactVector3> points, ExactVector3 p)
        { for (int i = 0; i < points.Count; i++) if (points[i].Equals(p)) return true; return false; }

        internal static int ComparePoints(ExactVector3 a, ExactVector3 b)
        {
            int c = a.X.CompareTo(b.X); if (c != 0) return c;
            c = a.Y.CompareTo(b.Y); return c != 0 ? c : a.Z.CompareTo(b.Z);
        }
        private static int CompareSegments(ExactSegment3 a, ExactSegment3 b)
        {
            int c = ComparePoints(a.Start, b.Start); return c != 0 ? c : ComparePoints(a.End, b.End);
        }
    }
}
