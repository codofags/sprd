using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Creates polygon offsets using edge-line intersections and rejects invalid/self-crossing results.</summary>
    public static class ProfileOffsetter
    {
        public static bool TryInset(Profile2D source, float distance, out Profile2D inset,
            out string error, float miterLimit = 3f)
        {
            inset = null;
            error = string.Empty;
            if (source == null)
            {
                error = "Source profile is null.";
                return false;
            }
            if (distance <= 0f || float.IsNaN(distance) || float.IsInfinity(distance))
            {
                error = "Inset distance must be finite and greater than zero.";
                return false;
            }
            if (miterLimit < 1f || float.IsNaN(miterLimit) || float.IsInfinity(miterLimit))
            {
                error = "Miter limit must be at least one.";
                return false;
            }

            IReadOnlyList<Vector2> points = source.Points;
            List<Vector2> result = new List<Vector2>(points.Count);
            float orientation = source.IsCounterClockwise ? 1f : -1f;
            const float parallelEpsilon = 0.000001f;

            for (int i = 0; i < points.Count; i++)
            {
                Vector2 previous = points[(i - 1 + points.Count) % points.Count];
                Vector2 current = points[i];
                Vector2 next = points[(i + 1) % points.Count];
                Vector2 edge0 = (current - previous).normalized;
                Vector2 edge1 = (next - current).normalized;
                Vector2 inward0 = new Vector2(-edge0.y, edge0.x) * orientation;
                Vector2 inward1 = new Vector2(-edge1.y, edge1.x) * orientation;
                Vector2 a = current + inward0 * distance;
                Vector2 b = current + inward1 * distance;
                float cross = Cross(edge0, edge1);
                Vector2 offset;

                if (Mathf.Abs(cross) <= parallelEpsilon)
                {
                    Vector2 average = inward0 + inward1;
                    if (average.sqrMagnitude <= parallelEpsilon * parallelEpsilon)
                    {
                        error = "Inset encountered a 180-degree reversal at vertex " + i + ".";
                        return false;
                    }
                    offset = average.normalized * distance;
                }
                else
                {
                    float t = Cross(b - a, edge1) / cross;
                    Vector2 intersection = a + edge0 * t;
                    offset = intersection - current;
                }

                float maxLength = distance * miterLimit;
                if (offset.magnitude > maxLength)
                {
                    error = "Inset exceeds the configured miter limit at vertex " + i + ".";
                    return false;
                }
                result.Add(current + offset);
            }

            Profile2D candidate;
            if (!Profile2D.TryCreate(source.ProfileId + ".inset", ProfileKind.Custom, result,
                out candidate, out error)) return false;

            if (candidate.IsCounterClockwise != source.IsCounterClockwise ||
                Mathf.Abs(candidate.SignedArea) >= Mathf.Abs(source.SignedArea) - 0.000001f)
            {
                error = "Inset did not produce a smaller polygon with the original winding.";
                return false;
            }
            for (int i = 0; i < candidate.Count; i++)
            {
                if (!PointInPolygon(candidate.Points[i], source.Points))
                {
                    error = "Inset produced a point outside the source contour at vertex " + i + ".";
                    return false;
                }
            }
            if (ContoursIntersect(candidate.Points, source.Points))
            {
                error = "Inset contour crosses the source boundary.";
                return false;
            }

            inset = candidate;
            return true;
        }


        private static bool PointInPolygon(Vector2 point, IReadOnlyList<Vector2> polygon)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                Vector2 a = polygon[j];
                Vector2 b = polygon[i];
                if ((a.y > point.y) != (b.y > point.y) &&
                    point.x < a.x + (point.y - a.y) * (b.x - a.x) / (b.y - a.y))
                    inside = !inside;
            }
            return inside;
        }

        private static bool ContoursIntersect(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b)
        {
            for (int i = 0; i < a.Count; i++)
            for (int j = 0; j < b.Count; j++)
            {
                Vector2 a0 = a[i]; Vector2 a1 = a[(i + 1) % a.Count];
                Vector2 b0 = b[j]; Vector2 b1 = b[(j + 1) % b.Count];
                float o1 = Cross(a1 - a0, b0 - a0);
                float o2 = Cross(a1 - a0, b1 - a0);
                float o3 = Cross(b1 - b0, a0 - b0);
                float o4 = Cross(b1 - b0, a1 - b0);
                if (((o1 > 0.000001f && o2 < -0.000001f) || (o1 < -0.000001f && o2 > 0.000001f)) &&
                    ((o3 > 0.000001f && o4 < -0.000001f) || (o3 < -0.000001f && o4 > 0.000001f))) return true;
                if (Mathf.Abs(o1) <= 0.000001f && OnSegment(a0, a1, b0)) return true;
                if (Mathf.Abs(o2) <= 0.000001f && OnSegment(a0, a1, b1)) return true;
                if (Mathf.Abs(o3) <= 0.000001f && OnSegment(b0, b1, a0)) return true;
                if (Mathf.Abs(o4) <= 0.000001f && OnSegment(b0, b1, a1)) return true;
            }
            return false;
        }

        private static bool OnSegment(Vector2 a, Vector2 b, Vector2 p)
        {
            const float epsilon = 0.000001f;
            return p.x >= Mathf.Min(a.x, b.x) - epsilon && p.x <= Mathf.Max(a.x, b.x) + epsilon &&
                   p.y >= Mathf.Min(a.y, b.y) - epsilon && p.y <= Mathf.Max(a.y, b.y) + epsilon;
        }

        private static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }
    }
}
