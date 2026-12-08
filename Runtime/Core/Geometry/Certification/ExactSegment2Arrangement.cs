using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactSegment2IntersectionKind
    {
        None = 0,
        Point = 1,
        OverlapSegment = 2
    }

    /// <summary>Canonical non-degenerate segment in exact 2D rational coordinates.</summary>
    public readonly struct ExactSegment2 : IEquatable<ExactSegment2>
    {
        public ExactVector2 Start { get; }
        public ExactVector2 End { get; }

        public ExactSegment2(ExactVector2 a, ExactVector2 b)
        {
            if (a.Equals(b)) throw new ArgumentException("A segment must have two distinct endpoints.");
            if (ComparePoints(a, b) <= 0) { Start = a; End = b; }
            else { Start = b; End = a; }
        }

        public bool Equals(ExactSegment2 other) { return Start.Equals(other.Start) && End.Equals(other.End); }
        public override bool Equals(object obj) { return obj is ExactSegment2 && Equals((ExactSegment2)obj); }
        public override int GetHashCode() { unchecked { return Start.GetHashCode() * 397 ^ End.GetHashCode(); } }

        internal static int ComparePoints(ExactVector2 a, ExactVector2 b)
        {
            int c = a.X.CompareTo(b.X);
            return c != 0 ? c : a.Y.CompareTo(b.Y);
        }
    }

    /// <summary>Exact result of intersecting two closed 2D segments.</summary>
    public sealed class ExactSegment2Intersection
    {
        public ExactSegment2IntersectionKind Kind { get; private set; }
        public ExactVector2 Point { get; private set; }
        public ExactSegment2 Overlap { get; private set; }
        public ExactRational ParameterA0 { get; private set; }
        public ExactRational ParameterA1 { get; private set; }
        public ExactRational ParameterB0 { get; private set; }
        public ExactRational ParameterB1 { get; private set; }

        internal ExactSegment2Intersection(ExactSegment2IntersectionKind kind, ExactVector2 point,
            ExactSegment2 overlap, ExactRational a0, ExactRational a1, ExactRational b0, ExactRational b1)
        {
            Kind = kind; Point = point; Overlap = overlap;
            ParameterA0 = a0; ParameterA1 = a1; ParameterB0 = b0; ParameterB1 = b1;
        }
    }

    /// <summary>
    /// Exact closed-segment intersection. Handles proper crossings, endpoint contacts and
    /// collinear overlap without tolerances or floating-point conversion.
    /// </summary>
    public static class ExactSegment2IntersectionClassifier
    {
        public static ExactSegment2Intersection Classify(ExactSegment2 a, ExactSegment2 b)
        {
            ExactVector2 p = a.Start, q = b.Start;
            ExactVector2 r = a.End - a.Start, s = b.End - b.Start;
            ExactVector2 qp = q - p;
            ExactRational denominator = ExactVector2.Cross(r, s);
            ExactRational qCrossR = ExactVector2.Cross(qp, r);

            if (!denominator.IsZero)
            {
                ExactRational t = ExactVector2.Cross(qp, s) / denominator;
                ExactRational u = qCrossR / denominator;
                if (!InUnitInterval(t) || !InUnitInterval(u)) return None();
                ExactVector2 point = p + r * t;
                return new ExactSegment2Intersection(ExactSegment2IntersectionKind.Point, point,
                    default(ExactSegment2), t, t, u, u);
            }

            if (!qCrossR.IsZero) return None();

            // Collinear: parameterize B endpoints on A using a guaranteed non-zero component.
            int axis = !r.X.IsZero ? 0 : 1;
            ExactRational pAxis = Coordinate(p, axis);
            ExactRational rAxis = Coordinate(r, axis);
            ExactRational t0 = (Coordinate(b.Start, axis) - pAxis) / rAxis;
            ExactRational t1 = (Coordinate(b.End, axis) - pAxis) / rAxis;
            ExactRational lowB = t0 <= t1 ? t0 : t1;
            ExactRational highB = t0 >= t1 ? t0 : t1;
            ExactRational low = lowB > ExactRational.Zero ? lowB : ExactRational.Zero;
            ExactRational high = highB < ExactRational.One ? highB : ExactRational.One;
            if (low > high) return None();

            ExactVector2 first = p + r * low;
            ExactRational uFirst = ParameterOn(b, first);
            if (low == high)
                return new ExactSegment2Intersection(ExactSegment2IntersectionKind.Point, first,
                    default(ExactSegment2), low, low, uFirst, uFirst);

            ExactVector2 second = p + r * high;
            ExactRational uSecond = ParameterOn(b, second);
            var overlap = new ExactSegment2(first, second);
            return new ExactSegment2Intersection(ExactSegment2IntersectionKind.OverlapSegment, default(ExactVector2),
                overlap, low, high, uFirst, uSecond);
        }

        private static ExactRational ParameterOn(ExactSegment2 segment, ExactVector2 point)
        {
            ExactVector2 d = segment.End - segment.Start;
            int axis = !d.X.IsZero ? 0 : 1;
            return (Coordinate(point, axis) - Coordinate(segment.Start, axis)) / Coordinate(d, axis);
        }

        private static ExactRational Coordinate(ExactVector2 p, int axis) { return axis == 0 ? p.X : p.Y; }
        private static ExactRational Coordinate(ExactVector2 p, int axis, bool unused) { return Coordinate(p, axis); }
        private static bool InUnitInterval(ExactRational t) { return t >= ExactRational.Zero && t <= ExactRational.One; }
        private static ExactSegment2Intersection None()
        { return new ExactSegment2Intersection(ExactSegment2IntersectionKind.None, default(ExactVector2), default(ExactSegment2), ExactRational.Zero, ExactRational.Zero, ExactRational.Zero, ExactRational.Zero); }
    }

    public sealed class ExactPlanarArrangementVertex
    {
        private readonly int[] sourceSegmentIndices;
        public ExactVector2 Position { get; private set; }
        public IReadOnlyList<int> SourceSegmentIndices { get { return Array.AsReadOnly(sourceSegmentIndices); } }
        internal ExactPlanarArrangementVertex(ExactVector2 p, List<int> sources)
        { Position = p; sources.Sort(); sourceSegmentIndices = sources.ToArray(); }
    }

    public sealed class ExactPlanarArrangementEdge
    {
        private readonly int[] sourceSegmentIndices;
        public ExactSegment2 Segment { get; private set; }
        public IReadOnlyList<int> SourceSegmentIndices { get { return Array.AsReadOnly(sourceSegmentIndices); } }
        internal ExactPlanarArrangementEdge(ExactSegment2 segment, List<int> sources)
        { Segment = segment; sources.Sort(); sourceSegmentIndices = sources.ToArray(); }
    }

    public sealed class ExactPlanarArrangement
    {
        private readonly ExactPlanarArrangementVertex[] vertices;
        private readonly ExactPlanarArrangementEdge[] edges;
        public IReadOnlyList<ExactPlanarArrangementVertex> Vertices { get { return Array.AsReadOnly(vertices); } }
        public IReadOnlyList<ExactPlanarArrangementEdge> Edges { get { return Array.AsReadOnly(edges); } }
        internal ExactPlanarArrangement(List<ExactPlanarArrangementVertex> v, List<ExactPlanarArrangementEdge> e)
        { vertices = v.ToArray(); edges = e.ToArray(); }
    }

    /// <summary>
    /// Builds a deterministic exact arrangement of closed segments. Every input segment is split
    /// at all pairwise point contacts and overlap endpoints. Coincident atomic edges are coalesced
    /// while retaining every source input index.
    /// </summary>
    public static class ExactPlanarArrangementBuilder
    {
        private sealed class SplitPoint
        {
            public ExactRational T;
            public ExactVector2 Point;
        }

        public static ExactPlanarArrangement Build(IList<ExactSegment2> input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var splits = new List<SplitPoint>[input.Count];
            for (int i = 0; i < input.Count; i++)
            {
                splits[i] = new List<SplitPoint>();
                splits[i].Add(new SplitPoint { T = ExactRational.Zero, Point = input[i].Start });
                splits[i].Add(new SplitPoint { T = ExactRational.One, Point = input[i].End });
            }

            for (int i = 0; i < input.Count; i++)
            for (int j = i + 1; j < input.Count; j++)
            {
                ExactSegment2Intersection hit = ExactSegment2IntersectionClassifier.Classify(input[i], input[j]);
                if (hit.Kind == ExactSegment2IntersectionKind.Point)
                {
                    AddSplit(splits[i], hit.ParameterA0, hit.Point);
                    AddSplit(splits[j], hit.ParameterB0, hit.Point);
                }
                else if (hit.Kind == ExactSegment2IntersectionKind.OverlapSegment)
                {
                    AddSplit(splits[i], hit.ParameterA0, hit.Overlap.Start);
                    AddSplit(splits[i], hit.ParameterA1, hit.Overlap.End);
                    ExactRational u0 = ParameterOn(input[j], hit.Overlap.Start);
                    ExactRational u1 = ParameterOn(input[j], hit.Overlap.End);
                    AddSplit(splits[j], u0, hit.Overlap.Start);
                    AddSplit(splits[j], u1, hit.Overlap.End);
                }
            }

            var edgeSources = new Dictionary<ExactSegment2, List<int>>();
            var vertexSources = new Dictionary<ExactVector2, List<int>>();
            for (int i = 0; i < input.Count; i++)
            {
                splits[i].Sort((a, b) => a.T.CompareTo(b.T));
                var unique = new List<SplitPoint>();
                for (int k = 0; k < splits[i].Count; k++)
                    if (unique.Count == 0 || !unique[unique.Count - 1].Point.Equals(splits[i][k].Point)) unique.Add(splits[i][k]);
                for (int k = 0; k < unique.Count; k++) AddSource(vertexSources, unique[k].Point, i);
                for (int k = 0; k + 1 < unique.Count; k++)
                {
                    if (unique[k].Point.Equals(unique[k + 1].Point)) continue;
                    var edge = new ExactSegment2(unique[k].Point, unique[k + 1].Point);
                    AddSource(edgeSources, edge, i);
                }
            }

            var vertexList = new List<ExactPlanarArrangementVertex>();
            foreach (KeyValuePair<ExactVector2, List<int>> item in vertexSources)
                vertexList.Add(new ExactPlanarArrangementVertex(item.Key, item.Value));
            vertexList.Sort((a, b) => ExactSegment2.ComparePoints(a.Position, b.Position));

            var edgeList = new List<ExactPlanarArrangementEdge>();
            foreach (KeyValuePair<ExactSegment2, List<int>> item in edgeSources)
                edgeList.Add(new ExactPlanarArrangementEdge(item.Key, item.Value));
            edgeList.Sort((a, b) =>
            {
                int c = ExactSegment2.ComparePoints(a.Segment.Start, b.Segment.Start);
                return c != 0 ? c : ExactSegment2.ComparePoints(a.Segment.End, b.Segment.End);
            });
            return new ExactPlanarArrangement(vertexList, edgeList);
        }

        private static void AddSplit(List<SplitPoint> values, ExactRational t, ExactVector2 point)
        { for (int i = 0; i < values.Count; i++) if (values[i].T == t) return; values.Add(new SplitPoint { T = t, Point = point }); }

        private static ExactRational ParameterOn(ExactSegment2 s, ExactVector2 p)
        {
            ExactVector2 d = s.End - s.Start;
            return !d.X.IsZero ? (p.X - s.Start.X) / d.X : (p.Y - s.Start.Y) / d.Y;
        }

        private static void AddSource<TKey>(Dictionary<TKey, List<int>> map, TKey key, int source)
        {
            List<int> values;
            if (!map.TryGetValue(key, out values)) { values = new List<int>(); map.Add(key, values); }
            if (!values.Contains(source)) values.Add(source);
        }
    }

    /// <summary>Exact dominant-axis projection of one non-degenerate 3D plane into 2D.</summary>
    public sealed class ExactCoplanarProjection
    {
        private readonly ExactVector3 origin;
        private readonly ExactVector3 normal;
        private readonly int droppedAxis;
        public int DroppedAxis { get { return droppedAxis; } }

        private ExactCoplanarProjection(ExactVector3 o, ExactVector3 n, int drop)
        { origin = o; normal = n; droppedAxis = drop; }

        public static bool TryCreate(ExactVector3 a, ExactVector3 b, ExactVector3 c, out ExactCoplanarProjection projection)
        {
            ExactVector3 n = ExactVector3.Cross(b - a, c - a);
            if (n.X.IsZero && n.Y.IsZero && n.Z.IsZero) { projection = null; return false; }
            ExactRational ax = n.X.Abs(), ay = n.Y.Abs(), az = n.Z.Abs();
            int drop = ax >= ay && ax >= az ? 0 : (ay >= az ? 1 : 2);
            projection = new ExactCoplanarProjection(a, n, drop);
            return true;
        }

        public bool TryProject(ExactVector3 point, out ExactVector2 projected)
        {
            if (!ExactVector3.Dot(normal, point - origin).IsZero) { projected = default(ExactVector2); return false; }
            projected = droppedAxis == 0 ? new ExactVector2(point.Y, point.Z) :
                (droppedAxis == 1 ? new ExactVector2(point.X, point.Z) : new ExactVector2(point.X, point.Y));
            return true;
        }

        public ExactVector3 Unproject(ExactVector2 point)
        {
            if (droppedAxis == 0)
            {
                ExactRational y = point.X, z = point.Y;
                ExactRational x = origin.X - (normal.Y * (y - origin.Y) + normal.Z * (z - origin.Z)) / normal.X;
                return new ExactVector3(x, y, z);
            }
            if (droppedAxis == 1)
            {
                ExactRational x = point.X, z = point.Y;
                ExactRational y = origin.Y - (normal.X * (x - origin.X) + normal.Z * (z - origin.Z)) / normal.Y;
                return new ExactVector3(x, y, z);
            }
            else
            {
                ExactRational x = point.X, y = point.Y;
                ExactRational z = origin.Z - (normal.X * (x - origin.X) + normal.Y * (y - origin.Y)) / normal.Z;
                return new ExactVector3(x, y, z);
            }
        }
    }
}
