using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SporeShipCreator
{
    public readonly struct ProfileCorner
    {
        public readonly float2 Position;
        public readonly float Bevel;
        public readonly bool Hard;
        public readonly int ZoneId;

        public ProfileCorner(float2 position, float bevel = 0f, bool hard = true, int zoneId = 0)
        {
            Position = position;
            Bevel = bevel;
            Hard = hard;
            ZoneId = zoneId;
        }
    }

    /// <summary>Immutable validated polygonal cross-section with stable corner order.</summary>
    public sealed class SectionProfile
    {
        private readonly ProfileCorner[] corners;
        public string Id { get; }
        public int Count => corners.Length;
        public float SignedArea { get; }
        public bool IsCounterClockwise => SignedArea > 0f;

        public SectionProfile(string id, IList<ProfileCorner> source, float epsilon = 1e-5f)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.Count < 3 || source.Count > 512) throw new ArgumentException("A section profile requires 3..512 corners.", nameof(source));
            if (!MathFinite.IsFinite(epsilon) || epsilon <= 0f) throw new ArgumentOutOfRangeException(nameof(epsilon));
            Id = id ?? string.Empty;
            corners = new ProfileCorner[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                ProfileCorner corner = source[i];
                if (!MathFinite.IsFinite(corner.Position) || !MathFinite.IsFinite(corner.Bevel) || corner.Bevel < 0f)
                    throw new ArgumentException("Profile corner " + i + " contains invalid position or bevel.", nameof(source));
                float2 next = source[(i + 1) % source.Count].Position;
                if (math.lengthsq(corner.Position - next) <= epsilon * epsilon)
                    throw new ArgumentException("Profile contains a zero-length edge at corner " + i + ".", nameof(source));
                corners[i] = corner;
            }

            SignedArea = CalculateSignedArea(corners);
            if (math.abs(SignedArea) <= epsilon) throw new ArgumentException("Profile area is degenerate.", nameof(source));
            if (HasSelfIntersection(corners, epsilon)) throw new ArgumentException("Profile contour self-intersects or touches itself.", nameof(source));
        }

        public ulong ComputeStableHash()
        {
            ulong hash = StableHash64.Add(StableHash64.Begin, "section-profile.v1");
            hash = StableHash64.Add(hash, corners.Length);
            for (int i = 0; i < corners.Length; i++)
            {
                hash = StableHash64.Add(hash, corners[i].Position);
                hash = StableHash64.Add(hash, corners[i].Bevel);
                hash = StableHash64.Add(hash, corners[i].Hard);
                hash = StableHash64.Add(hash, corners[i].ZoneId);
            }
            return hash;
        }

        public ProfileCorner GetCorner(int index) => corners[index];
        public ProfileCorner[] CopyCorners() => (ProfileCorner[])corners.Clone();
        public float2[] CopyPositions()
        {
            float2[] result = new float2[corners.Length];
            for (int i = 0; i < result.Length; i++) result[i] = corners[i].Position;
            return result;
        }

        private static float CalculateSignedArea(ProfileCorner[] values)
        {
            double sum = 0d;
            for (int i = 0; i < values.Length; i++)
            {
                float2 a = values[i].Position;
                float2 b = values[(i + 1) % values.Length].Position;
                sum += (double)a.x * b.y - (double)b.x * a.y;
            }
            return (float)(0.5d * sum);
        }

        private static bool HasSelfIntersection(ProfileCorner[] values, float epsilon)
        {
            int count = values.Length;
            for (int i = 0; i < count; i++)
            {
                int iNext = (i + 1) % count;
                for (int j = i + 1; j < count; j++)
                {
                    int jNext = (j + 1) % count;
                    if (i == j || iNext == j || jNext == i) continue;
                    if (SegmentsIntersect(values[i].Position, values[iNext].Position,
                        values[j].Position, values[jNext].Position, epsilon)) return true;
                }
            }
            return false;
        }

        private static bool SegmentsIntersect(float2 a, float2 b, float2 c, float2 d, float epsilon)
        {
            float o1 = Cross(b - a, c - a);
            float o2 = Cross(b - a, d - a);
            float o3 = Cross(d - c, a - c);
            float o4 = Cross(d - c, b - c);
            if (((o1 > epsilon && o2 < -epsilon) || (o1 < -epsilon && o2 > epsilon)) &&
                ((o3 > epsilon && o4 < -epsilon) || (o3 < -epsilon && o4 > epsilon))) return true;
            return (math.abs(o1) <= epsilon && OnSegment(a, b, c, epsilon)) ||
                   (math.abs(o2) <= epsilon && OnSegment(a, b, d, epsilon)) ||
                   (math.abs(o3) <= epsilon && OnSegment(c, d, a, epsilon)) ||
                   (math.abs(o4) <= epsilon && OnSegment(c, d, b, epsilon));
        }

        private static bool OnSegment(float2 a, float2 b, float2 p, float e)
        {
            return p.x >= math.min(a.x, b.x) - e && p.x <= math.max(a.x, b.x) + e &&
                   p.y >= math.min(a.y, b.y) - e && p.y <= math.max(a.y, b.y) + e;
        }

        private static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;
    }

    public readonly struct SectionProfileKey
    {
        public readonly float T;
        public readonly SectionProfile Profile;
        public SectionProfileKey(float t, SectionProfile profile) { T = t; Profile = profile; }
    }

    /// <summary>
    /// Ordered profile stations. Every station has exactly the same corner count, winding,
    /// hard-edge flags and zone IDs; only positions and bevel widths may vary along the sweep.
    /// </summary>
    public sealed class SectionProfileTrack
    {
        private readonly SectionProfileKey[] keys;
        public int KeyCount => keys.Length;
        public int CornerCount => keys[0].Profile.Count;

        public SectionProfileTrack(IList<SectionProfileKey> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.Count < 2 || source.Count > 1024) throw new ArgumentException("A profile track requires 2..1024 keys.", nameof(source));
            keys = new SectionProfileKey[source.Count];
            int cornerCount = source[0].Profile == null ? 0 : source[0].Profile.Count;
            bool winding = source[0].Profile != null && source[0].Profile.IsCounterClockwise;
            if (cornerCount < 3) throw new ArgumentException("Profile track contains an empty profile.", nameof(source));

            for (int i = 0; i < source.Count; i++)
            {
                SectionProfileKey key = source[i];
                if (!MathFinite.IsFinite(key.T) || key.T < 0f || key.T > 1f || key.Profile == null)
                    throw new ArgumentException("Profile key " + i + " is invalid.", nameof(source));
                if (i > 0 && key.T <= keys[i - 1].T)
                    throw new ArgumentException("Profile key parameters must be strictly increasing.", nameof(source));
                if (key.Profile.Count != cornerCount || key.Profile.IsCounterClockwise != winding)
                    throw new ArgumentException("All profile stations must have equal corner count and winding.", nameof(source));
                if (i > 0)
                {
                    for (int c = 0; c < cornerCount; c++)
                    {
                        ProfileCorner a = source[0].Profile.GetCorner(c);
                        ProfileCorner b = key.Profile.GetCorner(c);
                        if (a.Hard != b.Hard || a.ZoneId != b.ZoneId)
                            throw new ArgumentException("Hard-edge and zone metadata must remain stable for corner " + c + ".", nameof(source));
                    }
                }
                keys[i] = key;
            }
        }

        public ulong ComputeStableHash()
        {
            ulong hash = StableHash64.Add(StableHash64.Begin, "section-profile-track.v1");
            hash = StableHash64.Add(hash, keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                hash = StableHash64.Add(hash, keys[i].T);
                hash = StableHash64.Add(hash, keys[i].Profile.ComputeStableHash());
            }
            return hash;
        }

        public SectionProfile Evaluate(float t, string resultId = "section.sample")
        {
            float value = CatmullRomSpline.ClampParameter(t);
            if (value <= keys[0].T) return CloneWithId(keys[0].Profile, resultId);
            if (value >= keys[keys.Length - 1].T) return CloneWithId(keys[keys.Length - 1].Profile, resultId);
            int upper = FindUpperKey(value);
            SectionProfileKey a = keys[upper - 1];
            SectionProfileKey b = keys[upper];
            float alpha = (value - a.T) / (b.T - a.T);
            ProfileCorner[] corners = new ProfileCorner[CornerCount];
            for (int i = 0; i < corners.Length; i++)
            {
                ProfileCorner ca = a.Profile.GetCorner(i);
                ProfileCorner cb = b.Profile.GetCorner(i);
                corners[i] = new ProfileCorner(math.lerp(ca.Position, cb.Position, alpha),
                    math.lerp(ca.Bevel, cb.Bevel, alpha), ca.Hard, ca.ZoneId);
            }
            return new SectionProfile(resultId, corners);
        }

        private int FindUpperKey(float t)
        {
            int low = 1, high = keys.Length - 1;
            while (low < high)
            {
                int mid = low + ((high - low) >> 1);
                if (keys[mid].T < t) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        private static SectionProfile CloneWithId(SectionProfile source, string id) => new SectionProfile(id, source.CopyCorners());
        public SectionProfileKey[] CopyKeys() => (SectionProfileKey[])keys.Clone();
    }
}
