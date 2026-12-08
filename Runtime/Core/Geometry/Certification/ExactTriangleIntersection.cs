using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactIntersectionKind
    {
        Empty = 0,
        Point = 1,
        Segment = 2,
        Area = 3,
        Coincident = 4
    }

    public sealed class ExactIntersectionResult
    {
        private readonly List<ExactVector3> points;
        public ExactIntersectionKind Kind { get; private set; }
        public IReadOnlyList<ExactVector3> Points { get { return points.AsReadOnly(); } }

        internal ExactIntersectionResult(ExactIntersectionKind kind, List<ExactVector3> points)
        {
            Kind = kind;
            this.points = points ?? new List<ExactVector3>();
        }

        public bool IsEmpty { get { return Kind == ExactIntersectionKind.Empty; } }
    }

    /// <summary>
    /// Exact predicates and closed-set intersection classification for binary32 triangle inputs.
    /// No geometric epsilon is used. Finite float coordinates are interpreted as exact dyadic
    /// rationals; constructions (line-plane intersections and clipping points) remain rational.
    /// </summary>
    public static class ExactTriangleIntersection
    {
        private enum PrimitiveKind { Point, Segment, Triangle }

        private struct ExactTriangle
        {
            public ExactVector3 A, B, C;
            public ExactVector3 Normal;
            public PrimitiveKind Kind;

            public ExactTriangle(ExactVector3 a, ExactVector3 b, ExactVector3 c)
            {
                A = a; B = b; C = c;
                ExactVector3 ab = b - a;
                ExactVector3 ac = c - a;
                Normal = ExactVector3.Cross(ab, ac);
                if (a.Equals(b) && b.Equals(c)) Kind = PrimitiveKind.Point;
                else if (Normal.X.IsZero && Normal.Y.IsZero && Normal.Z.IsZero) Kind = PrimitiveKind.Segment;
                else Kind = PrimitiveKind.Triangle;
            }
        }

        private struct ExactInterval
        {
            public bool HasLower, HasUpper, Empty;
            public ExactRational Lower, Upper;

            public void AddLinearNonNegative(ExactRational a, ExactRational b)
            {
                if (Empty) return;
                if (b.IsZero)
                {
                    if (a.Sign < 0) Empty = true;
                    return;
                }
                ExactRational boundary = -a / b;
                if (b.Sign > 0)
                {
                    if (!HasLower || boundary > Lower) { Lower = boundary; HasLower = true; }
                }
                else
                {
                    if (!HasUpper || boundary < Upper) { Upper = boundary; HasUpper = true; }
                }
                if (HasLower && HasUpper && Lower > Upper) Empty = true;
            }

            public void Intersect(ExactInterval other)
            {
                if (Empty || other.Empty) { Empty = true; return; }
                if (other.HasLower && (!HasLower || other.Lower > Lower)) { Lower = other.Lower; HasLower = true; }
                if (other.HasUpper && (!HasUpper || other.Upper < Upper)) { Upper = other.Upper; HasUpper = true; }
                if (HasLower && HasUpper && Lower > Upper) Empty = true;
            }
        }

        public static int Orient2D(ExactVector2 a, ExactVector2 b, ExactVector2 c)
        {
            return ExactVector2.Cross(b - a, c - a).Sign;
        }

        public static int Orient3D(ExactVector3 a, ExactVector3 b, ExactVector3 c, ExactVector3 d)
        {
            return ExactVector3.Dot(ExactVector3.Cross(b - a, c - a), d - a).Sign;
        }

        public static ExactIntersectionResult Classify(KernelVector3 a0, KernelVector3 a1, KernelVector3 a2,
            KernelVector3 b0, KernelVector3 b1, KernelVector3 b2)
        {
            if (!a0.IsFinite || !a1.IsFinite || !a2.IsFinite || !b0.IsFinite || !b1.IsFinite || !b2.IsFinite)
                throw new ArgumentException("Exact triangle predicates require finite input coordinates.");
            return Classify(ExactVector3.FromKernel(a0), ExactVector3.FromKernel(a1), ExactVector3.FromKernel(a2),
                ExactVector3.FromKernel(b0), ExactVector3.FromKernel(b1), ExactVector3.FromKernel(b2));
        }

        public static ExactIntersectionResult Classify(ExactVector3 a0, ExactVector3 a1, ExactVector3 a2,
            ExactVector3 b0, ExactVector3 b1, ExactVector3 b2)
        {
            ExactTriangle a = new ExactTriangle(a0, a1, a2);
            ExactTriangle b = new ExactTriangle(b0, b1, b2);

            if (a.Kind == PrimitiveKind.Point && b.Kind == PrimitiveKind.Point)
                return a.A.Equals(b.A) ? Point(a.A) : Empty();
            if (a.Kind == PrimitiveKind.Point && b.Kind == PrimitiveKind.Segment)
                return PointOnSegment(a.A, LongestPair(b.A, b.B, b.C)) ? Point(a.A) : Empty();
            if (a.Kind == PrimitiveKind.Segment && b.Kind == PrimitiveKind.Point)
                return PointOnSegment(b.A, LongestPair(a.A, a.B, a.C)) ? Point(b.A) : Empty();
            if (a.Kind == PrimitiveKind.Point && b.Kind == PrimitiveKind.Triangle)
                return PointInTriangle(a.A, b) ? Point(a.A) : Empty();
            if (a.Kind == PrimitiveKind.Triangle && b.Kind == PrimitiveKind.Point)
                return PointInTriangle(b.A, a) ? Point(b.A) : Empty();
            if (a.Kind == PrimitiveKind.Segment && b.Kind == PrimitiveKind.Segment)
                return SegmentSegment(a, b);
            if (a.Kind == PrimitiveKind.Triangle && b.Kind == PrimitiveKind.Segment)
                return TriangleSegment(a, LongestPair(b.A, b.B, b.C));
            if (a.Kind == PrimitiveKind.Segment && b.Kind == PrimitiveKind.Triangle)
                return TriangleSegment(b, LongestPair(a.A, a.B, a.C));
            return TriangleTriangle(a, b);
        }

        private static ExactIntersectionResult TriangleTriangle(ExactTriangle a, ExactTriangle b)
        {
            ExactVector3 direction = ExactVector3.Cross(a.Normal, b.Normal);
            ExactRational planeDelta = ExactVector3.Dot(a.Normal, b.A - a.A);
            if (direction.X.IsZero && direction.Y.IsZero && direction.Z.IsZero)
            {
                if (!planeDelta.IsZero) return Empty();
                return CoplanarTriangleTriangle(a, b);
            }

            ExactRational cA = ExactVector3.Dot(a.Normal, a.A);
            ExactRational cB = ExactVector3.Dot(b.Normal, b.A);
            ExactVector3 point = (ExactVector3.Cross(b.Normal, direction) * cA +
                                  ExactVector3.Cross(direction, a.Normal) * cB) /
                                 ExactVector3.Dot(direction, direction);

            ExactInterval intervalA;
            ExactInterval intervalB;
            if (!ClipLineToTriangle(point, direction, a, out intervalA) ||
                !ClipLineToTriangle(point, direction, b, out intervalB)) return Empty();
            intervalA.Intersect(intervalB);
            if (intervalA.Empty || !intervalA.HasLower || !intervalA.HasUpper) return Empty();

            ExactVector3 p0 = point + direction * intervalA.Lower;
            if (intervalA.Lower == intervalA.Upper) return Point(p0);
            ExactVector3 p1 = point + direction * intervalA.Upper;
            return Segment(p0, p1);
        }

        private static ExactIntersectionResult CoplanarTriangleTriangle(ExactTriangle a, ExactTriangle b)
        {
            var polygon = new List<ExactVector3> { a.A, a.B, a.C };
            ExactVector3[] clip = { b.A, b.B, b.C };
            for (int edge = 0; edge < 3 && polygon.Count > 0; edge++)
            {
                ExactVector3 edgeStart = clip[edge];
                ExactVector3 edgeEnd = clip[(edge + 1) % 3];
                ExactVector3 edgeVector = edgeEnd - edgeStart;
                var output = new List<ExactVector3>();
                ExactVector3 previous = polygon[polygon.Count - 1];
                ExactRational previousValue = HalfSpaceValue(previous, edgeStart, edgeVector, b.Normal);
                bool previousInside = previousValue.Sign >= 0;

                for (int i = 0; i < polygon.Count; i++)
                {
                    ExactVector3 current = polygon[i];
                    ExactRational currentValue = HalfSpaceValue(current, edgeStart, edgeVector, b.Normal);
                    bool currentInside = currentValue.Sign >= 0;
                    if (previousInside && currentInside)
                    {
                        AddUnique(output, current);
                    }
                    else if (previousInside && !currentInside)
                    {
                        ExactRational t = previousValue / (previousValue - currentValue);
                        AddUnique(output, previous + (current - previous) * t);
                    }
                    else if (!previousInside && currentInside)
                    {
                        ExactRational t = previousValue / (previousValue - currentValue);
                        AddUnique(output, previous + (current - previous) * t);
                        AddUnique(output, current);
                    }
                    previous = current;
                    previousValue = currentValue;
                    previousInside = currentInside;
                }
                RemoveClosingDuplicate(output);
                polygon = output;
            }

            RemoveAllDuplicates(polygon);
            if (polygon.Count == 0) return Empty();
            ExactIntersectionResult shape = ClassifyPointSet(polygon);
            if (shape.Kind == ExactIntersectionKind.Area && SameTriangle(a, b)) return Coincident(polygon);
            return shape;
        }

        private static bool ClipLineToTriangle(ExactVector3 linePoint, ExactVector3 direction,
            ExactTriangle triangle, out ExactInterval interval)
        {
            interval = new ExactInterval();
            ExactVector3[] vertices = { triangle.A, triangle.B, triangle.C };
            for (int i = 0; i < 3; i++)
            {
                ExactVector3 start = vertices[i];
                ExactVector3 edge = vertices[(i + 1) % 3] - start;
                ExactRational a = HalfSpaceValue(linePoint, start, edge, triangle.Normal);
                ExactRational b = ExactVector3.Dot(ExactVector3.Cross(edge, direction), triangle.Normal);
                interval.AddLinearNonNegative(a, b);
                if (interval.Empty) return false;
            }
            return true;
        }

        private static ExactIntersectionResult TriangleSegment(ExactTriangle triangle,
            Tuple<ExactVector3, ExactVector3> segment)
        {
            ExactVector3 p0 = segment.Item1;
            ExactVector3 p1 = segment.Item2;
            ExactRational d0 = ExactVector3.Dot(triangle.Normal, p0 - triangle.A);
            ExactRational d1 = ExactVector3.Dot(triangle.Normal, p1 - triangle.A);
            if (d0.Sign != 0 && d1.Sign != 0 && d0.Sign == d1.Sign) return Empty();

            if (d0.IsZero && d1.IsZero)
            {
                ExactVector3 direction = p1 - p0;
                ExactInterval interval = new ExactInterval { HasLower = true, HasUpper = true,
                    Lower = ExactRational.Zero, Upper = ExactRational.One };
                ExactVector3[] vertices = { triangle.A, triangle.B, triangle.C };
                for (int i = 0; i < 3; i++)
                {
                    ExactVector3 start = vertices[i];
                    ExactVector3 edge = vertices[(i + 1) % 3] - start;
                    interval.AddLinearNonNegative(
                        HalfSpaceValue(p0, start, edge, triangle.Normal),
                        ExactVector3.Dot(ExactVector3.Cross(edge, direction), triangle.Normal));
                    if (interval.Empty) return Empty();
                }
                ExactVector3 q0 = p0 + direction * interval.Lower;
                if (interval.Lower == interval.Upper) return Point(q0);
                return Segment(q0, p0 + direction * interval.Upper);
            }

            ExactRational denominator = d0 - d1;
            if (denominator.IsZero) return Empty();
            ExactRational t = d0 / denominator;
            if (t < ExactRational.Zero || t > ExactRational.One) return Empty();
            ExactVector3 hit = p0 + (p1 - p0) * t;
            return PointInTriangle(hit, triangle) ? Point(hit) : Empty();
        }

        private static ExactIntersectionResult SegmentSegment(ExactTriangle a, ExactTriangle b)
        {
            Tuple<ExactVector3, ExactVector3> pa = LongestPair(a.A, a.B, a.C);
            Tuple<ExactVector3, ExactVector3> pb = LongestPair(b.A, b.B, b.C);
            ExactVector3 p = pa.Item1, q = pb.Item1;
            ExactVector3 u = pa.Item2 - pa.Item1;
            ExactVector3 v = pb.Item2 - pb.Item1;
            ExactVector3 w = q - p;
            ExactVector3 cross = ExactVector3.Cross(u, v);

            if (cross.X.IsZero && cross.Y.IsZero && cross.Z.IsZero)
            {
                ExactVector3 collinear = ExactVector3.Cross(w, u);
                if (!collinear.X.IsZero || !collinear.Y.IsZero || !collinear.Z.IsZero) return Empty();
                int axis = FirstNonZeroAxis(u);
                ExactRational p0 = Coordinate(p, axis), p1 = Coordinate(pa.Item2, axis);
                ExactRational q0 = Coordinate(q, axis), q1 = Coordinate(pb.Item2, axis);
                ExactRational low = Max(Min(p0, p1), Min(q0, q1));
                ExactRational high = Min(Max(p0, p1), Max(q0, q1));
                if (low > high) return Empty();
                ExactVector3 r0 = PointAtCoordinate(p, u, axis, low);
                if (low == high) return Point(r0);
                return Segment(r0, PointAtCoordinate(p, u, axis, high));
            }

            if (!ExactVector3.Dot(w, cross).IsZero) return Empty();
            int component = FirstNonZeroAxis(cross);
            ExactRational tParam = Coordinate(ExactVector3.Cross(w, v), component) / Coordinate(cross, component);
            ExactRational sParam = Coordinate(ExactVector3.Cross(w, u), component) / Coordinate(cross, component);
            if (tParam < ExactRational.Zero || tParam > ExactRational.One ||
                sParam < ExactRational.Zero || sParam > ExactRational.One) return Empty();
            return Point(p + u * tParam);
        }

        private static bool PointInTriangle(ExactVector3 point, ExactTriangle triangle)
        {
            if (!ExactVector3.Dot(triangle.Normal, point - triangle.A).IsZero) return false;
            ExactVector3[] vertices = { triangle.A, triangle.B, triangle.C };
            for (int i = 0; i < 3; i++)
            {
                ExactVector3 edge = vertices[(i + 1) % 3] - vertices[i];
                if (HalfSpaceValue(point, vertices[i], edge, triangle.Normal).Sign < 0) return false;
            }
            return true;
        }

        private static ExactRational HalfSpaceValue(ExactVector3 point, ExactVector3 edgeStart,
            ExactVector3 edge, ExactVector3 normal)
        {
            return ExactVector3.Dot(ExactVector3.Cross(edge, point - edgeStart), normal);
        }

        private static bool PointOnSegment(ExactVector3 point,
            Tuple<ExactVector3, ExactVector3> segment)
        {
            ExactVector3 direction = segment.Item2 - segment.Item1;
            ExactVector3 offset = point - segment.Item1;
            ExactVector3 cross = ExactVector3.Cross(direction, offset);
            if (!cross.X.IsZero || !cross.Y.IsZero || !cross.Z.IsZero) return false;
            int axis = FirstNonZeroAxis(direction);
            ExactRational coordinate = Coordinate(point, axis);
            return coordinate >= Min(Coordinate(segment.Item1, axis), Coordinate(segment.Item2, axis)) &&
                   coordinate <= Max(Coordinate(segment.Item1, axis), Coordinate(segment.Item2, axis));
        }

        private static Tuple<ExactVector3, ExactVector3> LongestPair(ExactVector3 a, ExactVector3 b, ExactVector3 c)
        {
            ExactRational ab = SquaredDistance(a, b);
            ExactRational bc = SquaredDistance(b, c);
            ExactRational ca = SquaredDistance(c, a);
            if (ab >= bc && ab >= ca) return Tuple.Create(a, b);
            if (bc >= ca) return Tuple.Create(b, c);
            return Tuple.Create(c, a);
        }

        private static ExactRational SquaredDistance(ExactVector3 a, ExactVector3 b)
        {
            ExactVector3 d = a - b;
            return ExactVector3.Dot(d, d);
        }

        private static ExactIntersectionResult ClassifyPointSet(List<ExactVector3> points)
        {
            RemoveAllDuplicates(points);
            if (points.Count == 0) return Empty();
            if (points.Count == 1) return Point(points[0]);
            ExactVector3 origin = points[0];
            int second = -1;
            for (int i = 1; i < points.Count; i++)
            {
                if (!points[i].Equals(origin)) { second = i; break; }
            }
            if (second < 0) return Point(origin);
            ExactVector3 direction = points[second] - origin;
            for (int i = second + 1; i < points.Count; i++)
            {
                ExactVector3 cross = ExactVector3.Cross(direction, points[i] - origin);
                if (!cross.X.IsZero || !cross.Y.IsZero || !cross.Z.IsZero) return Area(points);
            }

            int axis = FirstNonZeroAxis(direction);
            ExactVector3 minPoint = points[0], maxPoint = points[0];
            for (int i = 1; i < points.Count; i++)
            {
                if (Coordinate(points[i], axis) < Coordinate(minPoint, axis)) minPoint = points[i];
                if (Coordinate(points[i], axis) > Coordinate(maxPoint, axis)) maxPoint = points[i];
            }
            if (minPoint.Equals(maxPoint)) return Point(minPoint);
            return Segment(minPoint, maxPoint);
        }

        private static bool SameTriangle(ExactTriangle a, ExactTriangle b)
        {
            ExactVector3[] av = { a.A, a.B, a.C };
            ExactVector3[] bv = { b.A, b.B, b.C };
            for (int i = 0; i < 3; i++)
            {
                bool found = false;
                for (int j = 0; j < 3; j++) if (av[i].Equals(bv[j])) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }

        private static int FirstNonZeroAxis(ExactVector3 value)
        {
            if (!value.X.IsZero) return 0;
            if (!value.Y.IsZero) return 1;
            if (!value.Z.IsZero) return 2;
            throw new InvalidOperationException("A non-zero direction was required.");
        }

        private static ExactRational Coordinate(ExactVector3 value, int axis)
        {
            return axis == 0 ? value.X : (axis == 1 ? value.Y : value.Z);
        }

        private static ExactVector3 PointAtCoordinate(ExactVector3 origin, ExactVector3 direction,
            int axis, ExactRational coordinate)
        {
            return origin + direction * ((coordinate - Coordinate(origin, axis)) / Coordinate(direction, axis));
        }

        private static ExactRational Min(ExactRational a, ExactRational b) { return a <= b ? a : b; }
        private static ExactRational Max(ExactRational a, ExactRational b) { return a >= b ? a : b; }

        private static void AddUnique(List<ExactVector3> points, ExactVector3 point)
        {
            for (int i = 0; i < points.Count; i++) if (points[i].Equals(point)) return;
            points.Add(point);
        }

        private static void RemoveClosingDuplicate(List<ExactVector3> points)
        {
            if (points.Count > 1 && points[0].Equals(points[points.Count - 1])) points.RemoveAt(points.Count - 1);
        }

        private static void RemoveAllDuplicates(List<ExactVector3> points)
        {
            for (int i = points.Count - 1; i >= 0; i--)
                for (int j = 0; j < i; j++)
                    if (points[i].Equals(points[j])) { points.RemoveAt(i); break; }
        }

        private static ExactIntersectionResult Empty() { return new ExactIntersectionResult(ExactIntersectionKind.Empty, new List<ExactVector3>()); }
        private static ExactIntersectionResult Point(ExactVector3 point) { return new ExactIntersectionResult(ExactIntersectionKind.Point, new List<ExactVector3> { point }); }
        private static ExactIntersectionResult Segment(ExactVector3 a, ExactVector3 b)
        {
            if (a.Equals(b)) return Point(a);
            return new ExactIntersectionResult(ExactIntersectionKind.Segment, new List<ExactVector3> { a, b });
        }
        private static ExactIntersectionResult Area(List<ExactVector3> points) { return new ExactIntersectionResult(ExactIntersectionKind.Area, new List<ExactVector3>(points)); }
        private static ExactIntersectionResult Coincident(List<ExactVector3> points) { return new ExactIntersectionResult(ExactIntersectionKind.Coincident, new List<ExactVector3>(points)); }
    }
}
