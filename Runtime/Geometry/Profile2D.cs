using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    public enum ProfileKind
    {
        Custom,
        ChamferedTrapezoid,
        StealthHex,
        BeveledOctagon,
        DShape,
        Wedge,
        AirfoilSection
    }

    /// <summary>
    /// Immutable, validated simple 2D polygon. Vertices are ordered around the perimeter;
    /// the winding direction is preserved because it is part of the mesh-generation contract.
    /// </summary>
    public sealed class Profile2D
    {
        private readonly Vector2[] points;
        private readonly ReadOnlyCollection<Vector2> readOnlyPoints;

        public string ProfileId { get; private set; }
        public ProfileKind Kind { get; private set; }
        public int Count { get { return points.Length; } }
        public IReadOnlyList<Vector2> Points { get { return readOnlyPoints; } }
        public bool IsCounterClockwise { get; private set; }
        public float SignedArea { get; private set; }

        private Profile2D(string profileId, ProfileKind kind, Vector2[] validatedPoints, float signedArea)
        {
            ProfileId = profileId ?? string.Empty;
            Kind = kind;
            points = validatedPoints;
            readOnlyPoints = Array.AsReadOnly(points);
            SignedArea = signedArea;
            IsCounterClockwise = signedArea > 0f;
        }

        public Vector2[] ToArray()
        {
            return (Vector2[])points.Clone();
        }

        public static Profile2D Create(string profileId, ProfileKind kind, IList<Vector2> source, float epsilon = MeshGeometryTolerance.Profile)
        {
            Profile2D result;
            string error;
            if (!TryCreate(profileId, kind, source, out result, out error, epsilon))
                throw new ArgumentException(error, nameof(source));
            return result;
        }

        public static bool TryCreate(string profileId, ProfileKind kind, IList<Vector2> source,
            out Profile2D profile, out string error, float epsilon = MeshGeometryTolerance.Profile)
        {
            profile = null;
            error = string.Empty;
            if (epsilon <= 0f || !IsFinite(epsilon))
            {
                error = "Profile epsilon must be finite and greater than zero.";
                return false;
            }
            if (source == null || source.Count < 3)
            {
                error = "A profile must contain at least three points.";
                return false;
            }
            if (source.Count > 512)
            {
                error = "A profile cannot contain more than 512 points.";
                return false;
            }

            Vector2[] copy = new Vector2[source.Count];
            float epsilonSquared = epsilon * epsilon;
            for (int i = 0; i < source.Count; i++)
            {
                Vector2 p = source[i];
                if (!IsFinite(p.x) || !IsFinite(p.y))
                {
                    error = "Profile contains NaN or Infinity at point " + i + ".";
                    return false;
                }
                copy[i] = p;
                Vector2 next = source[(i + 1) % source.Count];
                if ((p - next).sqrMagnitude <= epsilonSquared)
                {
                    error = "Profile contains a zero-length edge at point " + i + ".";
                    return false;
                }
            }

            float area = CalculateSignedArea(copy);
            if (Mathf.Abs(area) <= epsilon)
            {
                error = "Profile area is too small or degenerate.";
                return false;
            }

            if (HasSelfIntersection(copy, epsilon))
            {
                error = "Profile contour self-intersects or touches itself.";
                return false;
            }

            profile = new Profile2D(profileId, kind, copy, area);
            return true;
        }

        public static float CalculateSignedArea(IList<Vector2> vertices)
        {
            if (vertices == null || vertices.Count < 3) return 0f;
            double sum = 0.0;
            for (int i = 0; i < vertices.Count; i++)
            {
                Vector2 a = vertices[i];
                Vector2 b = vertices[(i + 1) % vertices.Count];
                sum += (double)a.x * b.y - (double)b.x * a.y;
            }
            return (float)(sum * 0.5);
        }

        private static bool HasSelfIntersection(Vector2[] p, float epsilon)
        {
            int count = p.Length;
            for (int i = 0; i < count; i++)
            {
                int iNext = (i + 1) % count;
                for (int j = i + 1; j < count; j++)
                {
                    int jNext = (j + 1) % count;
                    if (i == j || iNext == j || jNext == i) continue;
                    if (SegmentsIntersect(p[i], p[iNext], p[j], p[jNext], epsilon)) return true;
                }
            }
            return false;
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

        private static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
