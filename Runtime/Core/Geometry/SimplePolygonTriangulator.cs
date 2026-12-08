using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Engine-independent ear clipping for simple polygon contours. No fan fallback is permitted.</summary>
    public static class SimplePolygonTriangulator
    {
        public static bool TryTriangulate(IReadOnlyList<KernelVector2> points, bool counterClockwise,
            out List<int> triangles, out string error)
        {
            return TryTriangulate(points, counterClockwise, out triangles, out error, 0f);
        }

        /// <param name="areaEpsilon">Cross-product/area tolerance. Zero selects a scale-relative tolerance.</param>
        public static bool TryTriangulate(IReadOnlyList<KernelVector2> points, bool counterClockwise,
            out List<int> triangles, out string error, float areaEpsilon)
        {
            triangles = new List<int>();
            error = string.Empty;
            if (points == null || points.Count < 3)
            { error = "Triangulation requires at least three points."; return false; }
            if (!IsFinite(areaEpsilon) || areaEpsilon < 0f)
            { error = "Triangulation area epsilon must be finite and non-negative."; return false; }

            float minX = float.PositiveInfinity, minY = float.PositiveInfinity;
            float maxX = float.NegativeInfinity, maxY = float.NegativeInfinity;
            for (int i = 0; i < points.Count; i++)
            {
                KernelVector2 p = points[i];
                if (!p.IsFinite) { error = "Triangulation input contains NaN or Infinity at point " + i + "."; return false; }
                minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y);
                maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y);
                // Adjacent edge length is checked after the scale-relative tolerance is known.
            }

            float diagonal = (float)Math.Sqrt((double)(maxX - minX) * (maxX - minX) + (double)(maxY - minY) * (maxY - minY));
            if (!IsFinite(diagonal) || diagonal <= 1e-20f)
            { error = "Polygon bounds are degenerate."; return false; }
            float linearEpsilon = Math.Max(diagonal * 1e-7f, 1e-12f);
            float crossEpsilon = areaEpsilon > 0f ? areaEpsilon : Math.Max(diagonal * diagonal * 1e-10f, 1e-20f);
            float minimumEdgeSquared = linearEpsilon * linearEpsilon;
            for (int i = 0; i < points.Count; i++)
            {
                KernelVector2 edge = points[(i + 1) % points.Count] - points[i];
                if (edge.SqrMagnitude <= minimumEdgeSquared)
                { error = "Polygon contains a repeated or near-zero-length adjacent edge at index " + i + "."; return false; }
            }

            double signedAreaTwice = 0.0;
            for (int i = 0; i < points.Count; i++)
            {
                KernelVector2 a = points[i];
                KernelVector2 b = points[(i + 1) % points.Count];
                signedAreaTwice += (double)a.X * b.Y - (double)a.Y * b.X;
            }
            if (Math.Abs(signedAreaTwice) <= crossEpsilon * 2.0)
            { error = "Polygon area is zero or below the scale-relative tolerance."; return false; }

            if (!IsSimplePolygon(points, linearEpsilon, crossEpsilon, out error)) return false;
            float orientation = counterClockwise ? 1f : -1f;
            // Check that the caller-provided winding agrees with the contour itself.
            if ((signedAreaTwice > 0.0) != counterClockwise)
            { error = "Provided polygon winding flag does not match the contour signed area."; return false; }

            if (points.Count == 4)
            {
                List<int> quadTriangles;
                if (TryTriangulateQuadByShortestDiagonal(points, orientation, crossEpsilon, out quadTriangles))
                { triangles = quadTriangles; return true; }
            }

            List<int> remaining = new List<int>(points.Count);
            for (int i = 0; i < points.Count; i++) remaining.Add(i);

            int guard = checked(points.Count * points.Count * 2);
            while (remaining.Count > 3 && guard-- > 0)
            {
                bool clipped = false;
                for (int i = 0; i < remaining.Count; i++)
                {
                    int previous = remaining[(i - 1 + remaining.Count) % remaining.Count];
                    int current = remaining[i];
                    int next = remaining[(i + 1) % remaining.Count];
                    KernelVector2 a = points[previous];
                    KernelVector2 b = points[current];
                    KernelVector2 c = points[next];
                    float cross = KernelVector2.Cross(b - a, c - b) * orientation;
                    // Preserve collinear contour vertices; only strictly convex ears are clipped.
                    if (cross <= crossEpsilon) continue;

                    bool containsPoint = false;
                    for (int j = 0; j < remaining.Count; j++)
                    {
                        int candidate = remaining[j];
                        if (candidate == previous || candidate == current || candidate == next) continue;
                        if (PointInTriangle(points[candidate], a, b, c, orientation, crossEpsilon))
                        { containsPoint = true; break; }
                    }
                    if (containsPoint) continue;

                    if (remaining.Count == 4)
                    {
                        int finalA = remaining[(i + 1) % remaining.Count];
                        int finalB = remaining[(i + 2) % remaining.Count];
                        int finalC = remaining[(i + 3) % remaining.Count];
                        float finalCross = KernelVector2.Cross(points[finalB] - points[finalA],
                            points[finalC] - points[finalB]) * orientation;
                        if (finalCross <= crossEpsilon) continue;
                    }

                    triangles.Add(previous); triangles.Add(current); triangles.Add(next);
                    remaining.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped)
                {
                    triangles.Clear();
                    error = "Ear clipping could not find a valid ear; polygon may be degenerate or numerically unstable.";
                    return false;
                }
            }

            if (remaining.Count != 3)
            { triangles.Clear(); error = "Triangulation ended with an invalid polygon remainder."; return false; }
            float finalArea = KernelVector2.Cross(points[remaining[1]] - points[remaining[0]],
                points[remaining[2]] - points[remaining[1]]) * orientation;
            if (finalArea <= crossEpsilon)
            { triangles.Clear(); error = "Final triangle is degenerate."; return false; }
            triangles.Add(remaining[0]); triangles.Add(remaining[1]); triangles.Add(remaining[2]);

            if (triangles.Count != (points.Count - 2) * 3)
            { triangles.Clear(); error = "Triangulation did not produce exactly n-2 triangles."; return false; }
            return true;
        }

        private static bool TryTriangulateQuadByShortestDiagonal(IReadOnlyList<KernelVector2> p, float orientation, float epsilon, out List<int> triangles)
        {
            triangles = null;
            bool diag02 = KernelVector2.Cross(p[1]-p[0],p[2]-p[1])*orientation > epsilon &&
                          KernelVector2.Cross(p[2]-p[0],p[3]-p[2])*orientation > epsilon;
            bool diag13 = KernelVector2.Cross(p[1]-p[0],p[3]-p[1])*orientation > epsilon &&
                          KernelVector2.Cross(p[2]-p[1],p[3]-p[2])*orientation > epsilon;
            if (!diag02 && !diag13) return false;
            float length02=(p[2]-p[0]).SqrMagnitude, length13=(p[3]-p[1]).SqrMagnitude;
            bool use02=diag02 && (!diag13 || length02<=length13);
            triangles = use02 ? new List<int>{0,1,2,0,2,3} : new List<int>{0,1,3,1,2,3};
            return true;
        }

        private static bool IsSimplePolygon(IReadOnlyList<KernelVector2> points, float linearEpsilon,
            float crossEpsilon, out string error)
        {
            error = string.Empty;
            int count = points.Count;
            for (int i = 0; i < count; i++)
            {
                int iNext = (i + 1) % count;
                for (int j = i + 1; j < count; j++)
                {
                    int jNext = (j + 1) % count;
                    if (i == j || iNext == j || jNext == i) continue; // Adjacent edges share an expected endpoint.
                    if (SegmentsIntersect(points[i], points[iNext], points[j], points[jNext], linearEpsilon, crossEpsilon))
                    {
                        error = "Polygon is self-intersecting or has a non-adjacent touching edge pair (" + i + "," + j + ").";
                        return false;
                    }
                }
            }
            return true;
        }

        private static bool SegmentsIntersect(KernelVector2 a, KernelVector2 b, KernelVector2 c, KernelVector2 d,
            float linearEpsilon, float crossEpsilon)
        {
            float o1 = KernelVector2.Cross(b - a, c - a);
            float o2 = KernelVector2.Cross(b - a, d - a);
            float o3 = KernelVector2.Cross(d - c, a - c);
            float o4 = KernelVector2.Cross(d - c, b - c);
            if (((o1 > crossEpsilon && o2 < -crossEpsilon) || (o1 < -crossEpsilon && o2 > crossEpsilon)) &&
                ((o3 > crossEpsilon && o4 < -crossEpsilon) || (o3 < -crossEpsilon && o4 > crossEpsilon))) return true;
            return (Math.Abs(o1) <= crossEpsilon && OnSegment(a, b, c, linearEpsilon)) ||
                   (Math.Abs(o2) <= crossEpsilon && OnSegment(a, b, d, linearEpsilon)) ||
                   (Math.Abs(o3) <= crossEpsilon && OnSegment(c, d, a, linearEpsilon)) ||
                   (Math.Abs(o4) <= crossEpsilon && OnSegment(c, d, b, linearEpsilon));
        }

        private static bool OnSegment(KernelVector2 a, KernelVector2 b, KernelVector2 p, float epsilon)
        {
            return p.X >= Math.Min(a.X, b.X) - epsilon && p.X <= Math.Max(a.X, b.X) + epsilon &&
                   p.Y >= Math.Min(a.Y, b.Y) - epsilon && p.Y <= Math.Max(a.Y, b.Y) + epsilon;
        }

        private static bool PointInTriangle(KernelVector2 p, KernelVector2 a, KernelVector2 b, KernelVector2 c,
            float orientation, float epsilon)
        {
            float ab = KernelVector2.Cross(b - a, p - a) * orientation;
            float bc = KernelVector2.Cross(c - b, p - b) * orientation;
            float ca = KernelVector2.Cross(a - c, p - c) * orientation;
            return ab >= -epsilon && bc >= -epsilon && ca >= -epsilon;
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
