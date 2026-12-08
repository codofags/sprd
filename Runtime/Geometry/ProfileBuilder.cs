using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Parametric library for smooth, rounded and stepped spacecraft cross-sections.</summary>
    public static class ProfileLibraryEx
    {
        public static Profile2D SuperEllipse(float halfWidth, float halfHeight, float squareness = 2f,
            int segments = 24, string profileId = "profile.super-ellipse")
        {
            halfWidth = Mathf.Max(0.002f, halfWidth);
            halfHeight = Mathf.Max(0.002f, halfHeight);
            squareness = Mathf.Clamp(squareness, 0.6f, 12f);
            segments = Mathf.Clamp(segments, 8, 128);
            float exponent = 2f / squareness;
            List<Vector2> points = new List<Vector2>(segments);
            for (int i = 0; i < segments; i++)
            {
                float angle = i * Mathf.PI * 2f / segments;
                float c = Mathf.Cos(angle);
                float s = Mathf.Sin(angle);
                points.Add(new Vector2(Mathf.Sign(c) * Mathf.Pow(Mathf.Abs(c), exponent) * halfWidth,
                    Mathf.Sign(s) * Mathf.Pow(Mathf.Abs(s), exponent) * halfHeight));
            }
            return Profile2D.Create(profileId, ProfileKind.Custom, points);
        }

        /// <summary>Counter-clockwise rounded rectangle with no duplicated corner vertices.</summary>
        public static Profile2D RoundedBox(float halfWidth, float halfHeight, float cornerRadius,
            int arcSegmentsPerCorner = 4, string profileId = "profile.rounded-box")
        {
            halfWidth = Mathf.Max(0.004f, halfWidth);
            halfHeight = Mathf.Max(0.004f, halfHeight);
            float radius = Mathf.Clamp(cornerRadius, 0.001f, Mathf.Min(halfWidth, halfHeight) * 0.92f);
            arcSegmentsPerCorner = Mathf.Clamp(arcSegmentsPerCorner, 1, 16);
            float ix = halfWidth - radius;
            float iy = halfHeight - radius;
            Vector2[] centers =
            {
                new Vector2(ix, -iy), new Vector2(ix, iy),
                new Vector2(-ix, iy), new Vector2(-ix, -iy)
            };
            float[] starts = { -Mathf.PI * 0.5f, 0f, Mathf.PI * 0.5f, Mathf.PI };
            List<Vector2> points = new List<Vector2>(4 * (arcSegmentsPerCorner + 1));
            for (int corner = 0; corner < 4; corner++)
            {
                // Keep both tangent endpoints. The following corner is separated by a straight side,
                // so its first point is not a duplicate of this arc's final point.
                for (int step = 0; step <= arcSegmentsPerCorner; step++)
                {
                    float angle = starts[corner] + Mathf.PI * 0.5f * step / arcSegmentsPerCorner;
                    points.Add(centers[corner] + new Vector2(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius));
                }
            }
            return Profile2D.Create(profileId, ProfileKind.Custom, points);
        }

        /// <summary>Twenty-point concave section with side trenches and a raised dorsal ridge.</summary>
        public static Profile2D SteppedHullSection(float halfWidth, float halfHeight,
            float trenchDepthRatio = 0.16f, float trenchHeightRatio = 0.34f,
            float dorsalRidgeWidthRatio = 0.24f, float dorsalRidgeHeightRatio = 0.18f,
            string profileId = "profile.stepped-hull")
        {
            halfWidth = Mathf.Max(0.02f, halfWidth);
            halfHeight = Mathf.Max(0.02f, halfHeight);
            float chamfer = Mathf.Min(halfWidth, halfHeight) * 0.13f;
            float trenchDepth = halfWidth * Mathf.Clamp(trenchDepthRatio, 0.03f, 0.32f);
            float trenchHalfHeight = halfHeight * Mathf.Clamp(trenchHeightRatio, 0.10f, 0.42f);
            float ridgeWidth = halfWidth * Mathf.Clamp(dorsalRidgeWidthRatio, 0.08f, 0.40f);
            float ridgeHeight = halfHeight * Mathf.Clamp(dorsalRidgeHeightRatio, 0.02f, 0.35f);
            float bottomWidth = halfWidth * 0.72f;
            float topWidth = halfWidth * 0.92f;
            List<Vector2> points = new List<Vector2>(20)
            {
                new Vector2(-bottomWidth + chamfer, -halfHeight),
                new Vector2(bottomWidth - chamfer, -halfHeight),
                new Vector2(bottomWidth, -halfHeight + chamfer),
                new Vector2(halfWidth, -trenchHalfHeight - chamfer),
                new Vector2(halfWidth, -trenchHalfHeight),
                new Vector2(halfWidth - trenchDepth, -trenchHalfHeight * 0.82f),
                new Vector2(halfWidth - trenchDepth, trenchHalfHeight * 0.82f),
                new Vector2(halfWidth, trenchHalfHeight),
                new Vector2(topWidth, halfHeight - chamfer),
                new Vector2(ridgeWidth + chamfer, halfHeight),
                new Vector2(ridgeWidth, halfHeight + ridgeHeight),
                new Vector2(-ridgeWidth, halfHeight + ridgeHeight),
                new Vector2(-ridgeWidth - chamfer, halfHeight),
                new Vector2(-topWidth, halfHeight - chamfer),
                new Vector2(-halfWidth, trenchHalfHeight),
                new Vector2(-(halfWidth - trenchDepth), trenchHalfHeight * 0.82f),
                new Vector2(-(halfWidth - trenchDepth), -trenchHalfHeight * 0.82f),
                new Vector2(-halfWidth, -trenchHalfHeight),
                new Vector2(-halfWidth, -trenchHalfHeight - chamfer),
                new Vector2(-bottomWidth, -halfHeight + chamfer)
            };
            return Profile2D.Create(profileId, ProfileKind.Custom, points);
        }
    }

    /// <summary>Resamples profiles by perimeter distance and aligns their first point at the upper centre.</summary>
    public static class ProfileResampler
    {
        public static Profile2D Resample(Profile2D source, int targetCount,
            string unifiedProfileId = "profile.morphed")
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (targetCount < 3 || targetCount > 512)
                throw new ArgumentOutOfRangeException(nameof(targetCount), "Target point count must be in [3, 512].");

            List<Vector2> ring = new List<Vector2>(source.Points);
            if (!source.IsCounterClockwise) ring.Reverse();
            List<Vector2> oriented = AlignStartToTopCenter(ring);
            int count = oriented.Count;
            double[] cumulative = new double[count + 1];
            for (int i = 0; i < count; i++)
                cumulative[i + 1] = cumulative[i] + Vector2.Distance(oriented[i], oriented[(i + 1) % count]);
            double totalLength = cumulative[count];
            if (double.IsNaN(totalLength) || double.IsInfinity(totalLength) || totalLength <= 1e-7d)
                throw new InvalidOperationException("Source profile has a degenerate perimeter.");

            List<Vector2> result = new List<Vector2>(targetCount);
            int segment = 0;
            for (int i = 0; i < targetCount; i++)
            {
                double distance = totalLength * i / targetCount;
                while (segment < count - 1 && cumulative[segment + 1] < distance) segment++;
                double segmentLength = cumulative[segment + 1] - cumulative[segment];
                float t = segmentLength > 1e-9d ? (float)((distance - cumulative[segment]) / segmentLength) : 0f;
                result.Add(Vector2.LerpUnclamped(oriented[segment], oriented[(segment + 1) % count], t));
            }
            if (!source.IsCounterClockwise) result.Reverse();
            string id = string.IsNullOrEmpty(unifiedProfileId) ? source.ProfileId : unifiedProfileId;
            return Profile2D.Create(id, ProfileKind.Custom, result);
        }

        private static List<Vector2> AlignStartToTopCenter(List<Vector2> ccwPoints)
        {
            Vector2 centroid = Vector2.zero;
            for (int i = 0; i < ccwPoints.Count; i++) centroid += ccwPoints[i];
            centroid /= ccwPoints.Count;
            int bestEdge = -1;
            Vector2 bestPoint = Vector2.zero;
            float bestY = float.NegativeInfinity;
            for (int i = 0; i < ccwPoints.Count; i++)
            {
                Vector2 a = ccwPoints[i];
                Vector2 b = ccwPoints[(i + 1) % ccwPoints.Count];
                float dx = b.x - a.x;
                if (Mathf.Abs(dx) < 1e-6f) continue;
                if ((a.x <= centroid.x && b.x >= centroid.x) || (b.x <= centroid.x && a.x >= centroid.x))
                {
                    float t = (centroid.x - a.x) / dx;
                    if (t < 0f || t > 1f) continue;
                    float y = Mathf.Lerp(a.y, b.y, t);
                    if (y > centroid.y && y > bestY)
                    {
                        bestY = y;
                        bestEdge = i;
                        bestPoint = new Vector2(centroid.x, y);
                    }
                }
            }

            List<Vector2> reordered = new List<Vector2>(ccwPoints.Count + 1);
            if (bestEdge >= 0)
            {
                if ((bestPoint - ccwPoints[bestEdge]).sqrMagnitude > 1e-8f &&
                    (bestPoint - ccwPoints[(bestEdge + 1) % ccwPoints.Count]).sqrMagnitude > 1e-8f)
                    reordered.Add(bestPoint);
                int start = (bestEdge + 1) % ccwPoints.Count;
                for (int i = 0; i < ccwPoints.Count; i++) reordered.Add(ccwPoints[(start + i) % ccwPoints.Count]);
            }
            else
            {
                int top = 0;
                for (int i = 1; i < ccwPoints.Count; i++)
                    if (ccwPoints[i].y > ccwPoints[top].y) top = i;
                for (int i = 0; i < ccwPoints.Count; i++) reordered.Add(ccwPoints[(top + i) % ccwPoints.Count]);
            }
            return reordered;
        }
    }

    /// <summary>Mutable contour authoring helper with quadratic/cubic Bezier and symmetry support.</summary>
    public sealed class ProfileBuilder
    {
        private readonly List<Vector2> points = new List<Vector2>();

        public ProfileBuilder AddPoint(float x, float y)
        {
            Vector2 point = new Vector2(x, y);
            if (points.Count == 0 || (points[points.Count - 1] - point).sqrMagnitude > 1e-8f)
                points.Add(point);
            return this;
        }

        public ProfileBuilder AddQuadraticBezier(Vector2 control, Vector2 end, int segments = 6)
        {
            if (points.Count == 0) throw new InvalidOperationException("Add an initial point before a Bezier curve.");
            segments = Mathf.Clamp(segments, 2, 32);
            Vector2 start = points[points.Count - 1];
            for (int i = 1; i <= segments; i++)
            {
                float t = i / (float)segments;
                float u = 1f - t;
                Vector2 point = u * u * start + 2f * u * t * control + t * t * end;
                AddPoint(point.x, point.y);
            }
            return this;
        }

        public ProfileBuilder AddCubicBezier(Vector2 control1, Vector2 control2, Vector2 end, int segments = 8)
        {
            if (points.Count == 0) throw new InvalidOperationException("Add an initial point before a Bezier curve.");
            segments = Mathf.Clamp(segments, 2, 48);
            Vector2 start = points[points.Count - 1];
            for (int i = 1; i <= segments; i++)
            {
                float t = i / (float)segments;
                float u = 1f - t;
                Vector2 point = u * u * u * start + 3f * u * u * t * control1 +
                    3f * u * t * t * control2 + t * t * t * end;
                AddPoint(point.x, point.y);
            }
            return this;
        }

        /// <summary>Mirrors a right-half contour authored from bottom centre to top centre.</summary>
        public Profile2D BuildMirroredX(string profileId)
        {
            if (points.Count < 2) throw new InvalidOperationException("At least two points are required to mirror.");
            List<Vector2> full = new List<Vector2>(points.Count * 2);
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 p = points[i];
                if (p.x < -1e-5f) throw new InvalidOperationException("Right-half profile cannot contain negative X.");
                full.Add(Mathf.Abs(p.x) <= 1e-4f ? new Vector2(0f, p.y) : p);
            }
            for (int i = points.Count - 1; i >= 0; i--)
            {
                Vector2 p = points[i];
                if (Mathf.Abs(p.x) <= 1e-4f) continue;
                full.Add(new Vector2(-p.x, p.y));
            }
            if (Profile2D.CalculateSignedArea(full) < 0f) full.Reverse();
            return Profile2D.Create(profileId, ProfileKind.Custom, full);
        }

        public Profile2D Build(string profileId)
        {
            return Profile2D.Create(profileId, ProfileKind.Custom, points);
        }
    }
}
