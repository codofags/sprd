using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>A simple polygon region with one outer contour and zero or more interior void contours.</summary>
    public sealed class PolygonRegion2D
    {
        private readonly Profile2D[] holes;
        private ReadOnlyCollection<Profile2D> readOnlyHoles;
        public Profile2D Outer { get; private set; }
        public IReadOnlyList<Profile2D> Holes
        {
            get
            {
                if (readOnlyHoles == null) readOnlyHoles = Array.AsReadOnly(holes);
                return readOnlyHoles;
            }
        }

        internal PolygonRegion2D(Profile2D outer, IList<Profile2D> innerContours)
        {
            Outer = outer ?? throw new ArgumentNullException(nameof(outer));
            holes = new Profile2D[innerContours == null ? 0 : innerContours.Count];
            for (int i = 0; i < holes.Length; i++) holes[i] = innerContours[i];
            readOnlyHoles = Array.AsReadOnly(holes);
        }
    }

    /// <summary>
    /// Exact contour difference for a strictly contained interior cutout. Boundary-crossing or
    /// overlapping cutters are rejected rather than approximated. The result retains a true hole.
    /// </summary>
    public static class PolygonBoolean2D
    {
        public static bool TryDifference(Profile2D subject, Profile2D cutter,
            out PolygonRegion2D result, out string error, float epsilon = MeshGeometryTolerance.Polygon)
        {
            result = null;
            error = string.Empty;
            if (epsilon <= 0f || float.IsNaN(epsilon) || float.IsInfinity(epsilon))
            {
                error = "Boolean epsilon must be finite and greater than zero.";
                return false;
            }
            if (subject == null || cutter == null)
            {
                error = "Subject and cutter profiles are required.";
                return false;
            }
            if (ContoursIntersect(subject.Points, cutter.Points, epsilon))
            {
                error = "This difference operation requires the cutter to remain strictly inside the subject contour.";
                return false;
            }
            for (int i = 0; i < cutter.Count; i++)
            {
                if (!PointInPolygon(cutter.Points[i], subject.Points, epsilon))
                {
                    error = "Cutter point " + i + " lies outside the subject contour.";
                    return false;
                }
            }
            if (Mathf.Abs(cutter.SignedArea) >= Mathf.Abs(subject.SignedArea) - epsilon)
            {
                error = "Cutter area must be smaller than subject area.";
                return false;
            }
            result = new PolygonRegion2D(subject, new[] { cutter });
            return true;
        }

        /// <summary>
        /// Creates one polygon region with several strictly interior, pairwise-disjoint holes.
        /// The operation is exact for contained cutouts; boundary-crossing or overlapping cutters are rejected.
        /// </summary>
        public static bool TryDifference(Profile2D subject, IList<Profile2D> cutters,
            out PolygonRegion2D result, out string error, float epsilon = MeshGeometryTolerance.Polygon)
        {
            result = null;
            error = string.Empty;
            if (epsilon <= 0f || float.IsNaN(epsilon) || float.IsInfinity(epsilon))
            {
                error = "Boolean epsilon must be finite and greater than zero.";
                return false;
            }
            if (subject == null)
            {
                error = "Subject profile is required.";
                return false;
            }
            if (cutters == null || cutters.Count == 0)
            {
                result = new PolygonRegion2D(subject, Array.Empty<Profile2D>());
                return true;
            }

            double removedArea = 0d;
            for (int i = 0; i < cutters.Count; i++)
            {
                Profile2D cutter = cutters[i];
                if (cutter == null)
                {
                    error = "Cutter " + i + " is null.";
                    return false;
                }
                if (ContoursIntersect(subject.Points, cutter.Points, epsilon))
                {
                    error = "Cutter " + i + " touches or crosses the subject boundary.";
                    return false;
                }
                for (int pointIndex = 0; pointIndex < cutter.Count; pointIndex++)
                {
                    if (!PointInPolygon(cutter.Points[pointIndex], subject.Points, epsilon))
                    {
                        error = "Cutter " + i + " point " + pointIndex + " lies outside the subject contour.";
                        return false;
                    }
                }
                removedArea += Math.Abs((double)cutter.SignedArea);
                for (int j = 0; j < i; j++)
                {
                    Profile2D other = cutters[j];
                    if (ContoursIntersect(cutter.Points, other.Points, epsilon) ||
                        PointInPolygon(cutter.Points[0], other.Points, epsilon) ||
                        PointInPolygon(other.Points[0], cutter.Points, epsilon))
                    {
                        error = "Cutters " + j + " and " + i + " intersect, overlap or contain one another.";
                        return false;
                    }
                }
            }
            if (removedArea >= Math.Abs((double)subject.SignedArea) - epsilon)
            {
                error = "Combined cutter area must be smaller than the subject area.";
                return false;
            }
            result = new PolygonRegion2D(subject, cutters);
            return true;
        }

        private static bool ContoursIntersect(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b, float epsilon)
        {
            for (int i = 0; i < a.Count; i++)
            {
                Vector2 a0 = a[i]; Vector2 a1 = a[(i + 1) % a.Count];
                for (int j = 0; j < b.Count; j++)
                {
                    Vector2 b0 = b[j]; Vector2 b1 = b[(j + 1) % b.Count];
                    if (SegmentsIntersect(a0, a1, b0, b1, epsilon)) return true;
                }
            }
            return false;
        }

        private static bool PointInPolygon(Vector2 point, IReadOnlyList<Vector2> polygon, float epsilon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector2 a = polygon[j]; Vector2 b = polygon[i];
                Vector2 edge = b - a;
                float edgeLenSq = edge.sqrMagnitude;
                float cross = Cross(edge, point - a);
                if (edgeLenSq > 0f && cross * cross <= epsilon * epsilon * edgeLenSq &&
                    point.x >= Mathf.Min(a.x, b.x) - epsilon && point.x <= Mathf.Max(a.x, b.x) + epsilon &&
                    point.y >= Mathf.Min(a.y, b.y) - epsilon && point.y <= Mathf.Max(a.y, b.y) + epsilon)
                    return false; // A cutout touching the outer boundary is not a valid interior hole.
                bool crosses = (a.y > point.y) != (b.y > point.y);
                if (crosses)
                {
                    float x = a.x + (point.y - a.y) * (b.x - a.x) / (b.y - a.y);
                    if (point.x < x) inside = !inside;
                }
            }
            return inside;
        }

        private static bool SegmentsIntersect(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float epsilon)
        {
            float o1 = Cross(b - a, c - a);
            float o2 = Cross(b - a, d - a);
            float o3 = Cross(d - c, a - c);
            float o4 = Cross(d - c, b - c);
            if (((o1 > epsilon && o2 < -epsilon) || (o1 < -epsilon && o2 > epsilon)) &&
                ((o3 > epsilon && o4 < -epsilon) || (o3 < -epsilon && o4 > epsilon))) return true;
            if (Mathf.Abs(o1) <= epsilon && OnSegment(a, b, c, epsilon)) return true;
            if (Mathf.Abs(o2) <= epsilon && OnSegment(a, b, d, epsilon)) return true;
            if (Mathf.Abs(o3) <= epsilon && OnSegment(c, d, a, epsilon)) return true;
            if (Mathf.Abs(o4) <= epsilon && OnSegment(c, d, b, epsilon)) return true;
            return false;
        }

        private static bool OnSegment(Vector2 a, Vector2 b, Vector2 p, float epsilon)
        {
            return p.x >= Mathf.Min(a.x, b.x) - epsilon && p.x <= Mathf.Max(a.x, b.x) + epsilon &&
                   p.y >= Mathf.Min(a.y, b.y) - epsilon && p.y <= Mathf.Max(a.y, b.y) + epsilon;
        }

        private static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }
    }

    public sealed class PolygonTriangulation2D
    {
        public Vector2[] Vertices { get; private set; }
        public int[] Triangles { get; private set; }

        internal PolygonTriangulation2D(List<Vector2> vertices, List<int> triangles)
        {
            Vertices = vertices.ToArray();
            Triangles = triangles.ToArray();
        }

        public float CalculateArea()
        {
            double sum = 0.0;
            for (int i = 0; i < Triangles.Length; i += 3)
            {
                Vector2 a = Vertices[Triangles[i]];
                Vector2 b = Vertices[Triangles[i + 1]];
                Vector2 c = Vertices[Triangles[i + 2]];
                sum += Math.Abs((double)(b.x - a.x) * (c.y - a.y) - (double)(b.y - a.y) * (c.x - a.x)) * 0.5;
            }
            return (float)sum;
        }
    }

    /// <summary>
    /// Scanline tessellation for polygon regions with holes. Horizontal slabs are split at every
    /// contour vertex Y, so each emitted cell is a convex triangle or trapezoid.
    /// </summary>
    public static class PolygonRegionTriangulator
    {
        private struct ScanEdge
        {
            public Vector2 A;
            public Vector2 B;
            public float MidX;
            public float XAt(float y) { return A.x + (y - A.y) * (B.x - A.x) / (B.y - A.y); }
        }

        private struct PointKey : IEquatable<PointKey>
        {
            public readonly long X;
            public readonly long Y;
            public PointKey(Vector2 point, float inverseTolerance)
            {
                X = (long)Math.Round(point.x * inverseTolerance);
                Y = (long)Math.Round(point.y * inverseTolerance);
            }
            public bool Equals(PointKey other) { return X == other.X && Y == other.Y; }
            public override bool Equals(object obj) { return obj is PointKey && Equals((PointKey)obj); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int x = (int)(X ^ (X >> 32));
                    int y = (int)(Y ^ (Y >> 32));
                    return x * 397 ^ y;
                }
            }
        }

        public static bool TryTriangulate(PolygonRegion2D region, out PolygonTriangulation2D triangulation,
            out string error, float epsilon = MeshGeometryTolerance.Polygon)
        {
            triangulation = null;
            error = string.Empty;
            if (epsilon <= 0f || float.IsNaN(epsilon) || float.IsInfinity(epsilon))
            {
                error = "Region triangulation epsilon must be finite and greater than zero.";
                return false;
            }
            if (region == null || region.Outer == null)
            {
                error = "Polygon region is null or has no outer contour.";
                return false;
            }

            List<IReadOnlyList<Vector2>> contours = new List<IReadOnlyList<Vector2>> { region.Outer.Points };
            for (int i = 0; i < region.Holes.Count; i++) contours.Add(region.Holes[i].Points);
            List<float> levels = new List<float>();
            for (int c = 0; c < contours.Count; c++)
                for (int p = 0; p < contours[c].Count; p++) levels.Add(contours[c][p].y);
            levels.Sort();
            RemoveNearDuplicateLevels(levels, epsilon);
            if (levels.Count < 2)
            {
                error = "Polygon region has no vertical extent.";
                return false;
            }

            List<Vector2> outputVertices = new List<Vector2>();
            List<int> outputTriangles = new List<int>();
            Dictionary<PointKey, int> vertexMap = new Dictionary<PointKey, int>();
            float inverseTolerance = 1f / Mathf.Max(epsilon, 0.0000001f);

            for (int slab = 0; slab < levels.Count - 1; slab++)
            {
                float y0 = levels[slab];
                float y1 = levels[slab + 1];
                if (y1 - y0 <= epsilon) continue;
                float midY = (y0 + y1) * 0.5f;
                List<ScanEdge> intersections = new List<ScanEdge>();

                for (int c = 0; c < contours.Count; c++)
                {
                    IReadOnlyList<Vector2> contour = contours[c];
                    for (int i = 0; i < contour.Count; i++)
                    {
                        Vector2 a = contour[i];
                        Vector2 b = contour[(i + 1) % contour.Count];
                        if ((a.y <= midY && b.y > midY) || (b.y <= midY && a.y > midY))
                        {
                            ScanEdge edge = new ScanEdge { A = a, B = b };
                            edge.MidX = edge.XAt(midY);
                            intersections.Add(edge);
                        }
                    }
                }

                intersections.Sort((a, b) => a.MidX.CompareTo(b.MidX));
                if ((intersections.Count & 1) != 0)
                {
                    error = "Odd scanline intersection count; contours may overlap or be invalid.";
                    return false;
                }

                for (int i = 0; i < intersections.Count; i += 2)
                {
                    ScanEdge left = intersections[i];
                    ScanEdge right = intersections[i + 1];
                    Vector2 lb = new Vector2(left.XAt(y0), y0);
                    Vector2 rb = new Vector2(right.XAt(y0), y0);
                    Vector2 rt = new Vector2(right.XAt(y1), y1);
                    Vector2 lt = new Vector2(left.XAt(y1), y1);
                    float bottomWidth = rb.x - lb.x;
                    float topWidth = rt.x - lt.x;
                    if (bottomWidth < -epsilon || topWidth < -epsilon)
                    {
                        error = "Scanline boundaries crossed inside a slab.";
                        return false;
                    }
                    if (bottomWidth <= epsilon && topWidth <= epsilon) continue;

                    if (bottomWidth <= epsilon)
                    {
                        AddTriangle(lb, rt, lt, outputVertices, outputTriangles, vertexMap, inverseTolerance, epsilon);
                    }
                    else if (topWidth <= epsilon)
                    {
                        AddTriangle(lb, rb, lt, outputVertices, outputTriangles, vertexMap, inverseTolerance, epsilon);
                    }
                    else
                    {
                        AddTriangle(lb, rb, rt, outputVertices, outputTriangles, vertexMap, inverseTolerance, epsilon);
                        AddTriangle(lb, rt, lt, outputVertices, outputTriangles, vertexMap, inverseTolerance, epsilon);
                    }
                }
            }

            if (outputTriangles.Count == 0)
            {
                error = "Polygon region produced no triangles.";
                return false;
            }
            ConformTriangleEdges(outputVertices, outputTriangles, epsilon);
            triangulation = new PolygonTriangulation2D(outputVertices, outputTriangles);
            float expectedArea = Mathf.Abs(region.Outer.SignedArea);
            for (int i = 0; i < region.Holes.Count; i++) expectedArea -= Mathf.Abs(region.Holes[i].SignedArea);
            float actualArea = triangulation.CalculateArea();
            float tolerance = Mathf.Max(0.0001f, expectedArea * 0.0001f);
            if (expectedArea <= 0f || Mathf.Abs(actualArea - expectedArea) > tolerance)
            {
                triangulation = null;
                error = "Triangulated area does not match outer area minus interior voids. Expected " +
                    expectedArea + ", got " + actualArea + ".";
                return false;
            }
            return true;
        }

        /// <summary>Builds the planar region directly as shared-index Half-Edge triangles.</summary>
        public static HalfEdgeMesh BuildPlanarTopology(PolygonTriangulation2D triangulation, float z = 0f)
        {
            if (triangulation == null) throw new ArgumentNullException(nameof(triangulation));
            if (triangulation.Vertices == null || triangulation.Vertices.Length < 3 ||
                triangulation.Triangles == null || triangulation.Triangles.Length < 3 ||
                triangulation.Triangles.Length % 3 != 0)
                throw new ArgumentException("Planar triangulation must contain vertices and complete triangles.", nameof(triangulation));

            List<KernelVector3> positions = new List<KernelVector3>(triangulation.Vertices.Length);
            for (int i = 0; i < triangulation.Vertices.Length; i++)
            {
                Vector2 point = triangulation.Vertices[i];
                if (float.IsNaN(point.x) || float.IsInfinity(point.x) ||
                    float.IsNaN(point.y) || float.IsInfinity(point.y))
                    throw new ArgumentException("Planar triangulation contains a non-finite vertex at " + i + ".", nameof(triangulation));
                positions.Add(new KernelVector3(point.x, point.y, z));
            }

            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>(triangulation.Triangles.Length / 3);
            for (int i = 0; i < triangulation.Triangles.Length; i += 3)
            {
                int a = triangulation.Triangles[i];
                int b = triangulation.Triangles[i + 1];
                int c = triangulation.Triangles[i + 2];
                if (a < 0 || b < 0 || c < 0 || a >= positions.Count || b >= positions.Count || c >= positions.Count)
                    throw new ArgumentException("Planar triangulation contains an out-of-range index at triangle " + (i / 3) + ".", nameof(triangulation));
                faces.Add(new HalfEdgeFaceInput(new List<int> { a, b, c }));
            }

            HalfEdgeMesh topology;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out topology, out report, out error))
                throw new InvalidOperationException("Planar region topology build failed: " + error +
                    (report == null ? string.Empty : " " + report.ToSummary()));
            report = HalfEdgeTopologyValidator.Validate(topology, false);
            if (!report.IsValid)
                throw new InvalidOperationException("Planar region topology is invalid: " + report.ToSummary());
            return topology;
        }

        /// <summary>
        /// Splits any triangle edge at vertices introduced by neighboring scanline slabs.
        /// This removes T-junctions at hole corners and contour crossings on slab boundaries.
        /// </summary>
        private static void ConformTriangleEdges(List<Vector2> vertices, List<int> triangles, float epsilon)
        {
            List<Vector2> sourceVertices = new List<Vector2>(vertices);
            List<int> sourceTriangles = new List<int>(triangles);
            triangles.Clear();
            for (int i = 0; i < sourceTriangles.Count; i += 3)
            {
                int a = sourceTriangles[i];
                int b = sourceTriangles[i + 1];
                int c = sourceTriangles[i + 2];
                List<int> boundary = new List<int>();
                AppendEdgePoints(a, b, sourceVertices, boundary, epsilon);
                AppendEdgePoints(b, c, sourceVertices, boundary, epsilon);
                AppendEdgePoints(c, a, sourceVertices, boundary, epsilon);

                if (boundary.Count == 3)
                {
                    triangles.Add(a); triangles.Add(b); triangles.Add(c);
                    continue;
                }

                Vector2 center = Vector2.zero;
                for (int p = 0; p < boundary.Count; p++) center += sourceVertices[boundary[p]];
                center /= boundary.Count;
                int centerIndex = vertices.Count;
                vertices.Add(center);
                for (int p = 0; p < boundary.Count; p++)
                {
                    int current = boundary[p];
                    int next = boundary[(p + 1) % boundary.Count];
                    Vector2 va = sourceVertices[current] - center;
                    Vector2 vb = sourceVertices[next] - center;
                    if (Cross(va, vb) >= 0f)
                    {
                        triangles.Add(centerIndex); triangles.Add(current); triangles.Add(next);
                    }
                    else
                    {
                        triangles.Add(centerIndex); triangles.Add(next); triangles.Add(current);
                    }
                }
            }
        }

        private static void AppendEdgePoints(int startIndex, int endIndex, List<Vector2> vertices,
            List<int> boundary, float epsilon)
        {
            Vector2 a = vertices[startIndex];
            Vector2 b = vertices[endIndex];
            Vector2 edge = b - a;
            float lengthSquared = edge.sqrMagnitude;
            boundary.Add(startIndex);
            if (lengthSquared <= epsilon * epsilon) return;

            List<KeyValuePair<float, int>> pointsOnEdge = new List<KeyValuePair<float, int>>();
            for (int i = 0; i < vertices.Count; i++)
            {
                if (i == startIndex || i == endIndex) continue;
                Vector2 relative = vertices[i] - a;
                float t = Vector2.Dot(relative, edge) / lengthSquared;
                if (t <= epsilon || t >= 1f - epsilon) continue;
                float distance = Mathf.Abs(Cross(edge, relative));
                if (distance <= epsilon * Mathf.Sqrt(lengthSquared))
                    pointsOnEdge.Add(new KeyValuePair<float, int>(t, i));
            }
            pointsOnEdge.Sort((x, y) => x.Key.CompareTo(y.Key));
            int lastIndex = -1;
            for (int i = 0; i < pointsOnEdge.Count; i++)
            {
                int index = pointsOnEdge[i].Value;
                if (index == lastIndex) continue;
                boundary.Add(index);
                lastIndex = index;
            }
        }

        private static void AddTriangle(Vector2 a, Vector2 b, Vector2 c,
            List<Vector2> vertices, List<int> triangles, Dictionary<PointKey, int> map,
            float inverseTolerance, float epsilon)
        {
            float area2 = Cross(b - a, c - a);
            if (Mathf.Abs(area2) <= epsilon) return;
            if (area2 < 0f) { Vector2 swap = b; b = c; c = swap; }
            int ia = GetVertex(a, vertices, map, inverseTolerance);
            int ib = GetVertex(b, vertices, map, inverseTolerance);
            int ic = GetVertex(c, vertices, map, inverseTolerance);
            if (ia == ib || ib == ic || ic == ia) return;
            triangles.Add(ia); triangles.Add(ib); triangles.Add(ic);
        }

        private static int GetVertex(Vector2 point, List<Vector2> vertices,
            Dictionary<PointKey, int> map, float inverseTolerance)
        {
            PointKey key = new PointKey(point, inverseTolerance);
            int index;
            if (map.TryGetValue(key, out index)) return index;
            index = vertices.Count;
            vertices.Add(point);
            map.Add(key, index);
            return index;
        }

        private static void RemoveNearDuplicateLevels(List<float> levels, float epsilon)
        {
            for (int i = levels.Count - 1; i > 0; i--)
                if (Mathf.Abs(levels[i] - levels[i - 1]) <= epsilon) levels.RemoveAt(i);
        }

        private static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }
    }
}
