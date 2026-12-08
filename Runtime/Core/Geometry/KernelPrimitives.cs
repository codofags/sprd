using System;

namespace SporeShipCreator
{
    /// <summary>Engine-independent 2D vector used by polygon topology and triangulation.</summary>
    [Serializable]
    public struct KernelVector2 : IEquatable<KernelVector2>
    {
        public float X;
        public float Y;
        public KernelVector2(float x, float y) { X = x; Y = y; }
        public float SqrMagnitude { get { return X * X + Y * Y; } }
        public float Magnitude { get { return (float)Math.Sqrt(SqrMagnitude); } }
        public bool IsFinite { get { return IsFiniteValue(X) && IsFiniteValue(Y); } }
        public static KernelVector2 Zero { get { return new KernelVector2(0f, 0f); } }
        public static KernelVector2 operator +(KernelVector2 a, KernelVector2 b) { return new KernelVector2(a.X + b.X, a.Y + b.Y); }
        public static KernelVector2 operator -(KernelVector2 a, KernelVector2 b) { return new KernelVector2(a.X - b.X, a.Y - b.Y); }
        public static KernelVector2 operator *(KernelVector2 a, float s) { return new KernelVector2(a.X * s, a.Y * s); }
        public static KernelVector2 operator /(KernelVector2 a, float s)
        {
            if (Math.Abs(s) <= 1e-20f) throw new DivideByZeroException();
            return new KernelVector2(a.X / s, a.Y / s);
        }
        public static float Dot(KernelVector2 a, KernelVector2 b) { return a.X * b.X + a.Y * b.Y; }
        public static float Cross(KernelVector2 a, KernelVector2 b) { return a.X * b.Y - a.Y * b.X; }
        public bool Equals(KernelVector2 other) { return X.Equals(other.X) && Y.Equals(other.Y); }
        public override bool Equals(object obj) { return obj is KernelVector2 && Equals((KernelVector2)obj); }
        public override int GetHashCode() { unchecked { return (X.GetHashCode() * 397) ^ Y.GetHashCode(); } }
        public override string ToString() { return "(" + X + ", " + Y + ")"; }
        private static bool IsFiniteValue(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    /// <summary>Engine-independent geometry vector. Unity conversions live in rendering adapters.</summary>
    [Serializable]
    public struct KernelVector3 : IEquatable<KernelVector3>
    {
        public float X;
        public float Y;
        public float Z;

        public KernelVector3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public float SqrMagnitude { get { return X * X + Y * Y + Z * Z; } }
        public float Magnitude { get { return (float)Math.Sqrt(SqrMagnitude); } }
        public bool IsFinite { get { return IsFiniteValue(X) && IsFiniteValue(Y) && IsFiniteValue(Z); } }
        public KernelVector3 Normalized
        {
            get
            {
                float length = Magnitude;
                return length > 1e-20f ? this / length : Zero;
            }
        }

        public static KernelVector3 Zero { get { return new KernelVector3(0f, 0f, 0f); } }
        public static KernelVector3 One { get { return new KernelVector3(1f, 1f, 1f); } }
        public static KernelVector3 operator +(KernelVector3 a, KernelVector3 b) { return new KernelVector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static KernelVector3 operator -(KernelVector3 a, KernelVector3 b) { return new KernelVector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static KernelVector3 operator -(KernelVector3 a) { return new KernelVector3(-a.X, -a.Y, -a.Z); }
        public static KernelVector3 operator *(KernelVector3 a, float s) { return new KernelVector3(a.X * s, a.Y * s, a.Z * s); }
        public static KernelVector3 operator *(float s, KernelVector3 a) { return a * s; }
        public static KernelVector3 operator /(KernelVector3 a, float s)
        {
            if (Math.Abs(s) <= 1e-20f) throw new DivideByZeroException();
            return new KernelVector3(a.X / s, a.Y / s, a.Z / s);
        }
        public static KernelVector3 Abs(KernelVector3 v) { return new KernelVector3(Math.Abs(v.X), Math.Abs(v.Y), Math.Abs(v.Z)); }
        public static KernelVector3 Min(KernelVector3 a, KernelVector3 b) { return new KernelVector3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)); }
        public static KernelVector3 Max(KernelVector3 a, KernelVector3 b) { return new KernelVector3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)); }
        public static float Dot(KernelVector3 a, KernelVector3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public static KernelVector3 Cross(KernelVector3 a, KernelVector3 b)
        {
            return new KernelVector3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }
        public static KernelVector3 Lerp(KernelVector3 a, KernelVector3 b, float t)
        {
            t = Clamp01(t);
            return a + (b - a) * t;
        }
        public bool Equals(KernelVector3 other) { return X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z); }
        public override bool Equals(object obj) { return obj is KernelVector3 && Equals((KernelVector3)obj); }
        public override int GetHashCode() { unchecked { return ((X.GetHashCode() * 397) ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode(); } }
        public override string ToString() { return "(" + X + ", " + Y + ", " + Z + ")"; }
        private static float Clamp01(float value) { return value < 0f ? 0f : (value > 1f ? 1f : value); }
        private static bool IsFiniteValue(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    [Serializable]
    public struct KernelBounds3
    {
        public KernelVector3 Min;
        public KernelVector3 Max;
        public bool IsValid;

        public KernelBounds3(KernelVector3 min, KernelVector3 max)
        {
            if (!min.IsFinite || !max.IsFinite || min.X > max.X || min.Y > max.Y || min.Z > max.Z)
                throw new ArgumentException("Bounds must be finite and min must not exceed max.");
            Min = min; Max = max; IsValid = true;
        }

        public KernelVector3 Center { get { return (Min + Max) * 0.5f; } }
        public KernelVector3 Size { get { return Max - Min; } }
        public bool Contains(KernelVector3 p)
        {
            return IsValid && p.X >= Min.X && p.X <= Max.X && p.Y >= Min.Y && p.Y <= Max.Y && p.Z >= Min.Z && p.Z <= Max.Z;
        }
        public bool Intersects(KernelBounds3 other)
        {
            return IsValid && other.IsValid && Min.X <= other.Max.X && Max.X >= other.Min.X &&
                   Min.Y <= other.Max.Y && Max.Y >= other.Min.Y && Min.Z <= other.Max.Z && Max.Z >= other.Min.Z;
        }
        public KernelBounds3 Encapsulate(KernelVector3 p)
        {
            if (!p.IsFinite) throw new ArgumentException("Cannot encapsulate a non-finite point.", nameof(p));
            if (!IsValid) return new KernelBounds3(p, p);
            return new KernelBounds3(KernelVector3.Min(Min, p), KernelVector3.Max(Max, p));
        }
        public static KernelBounds3 FromCenterExtents(KernelVector3 center, KernelVector3 extents)
        {
            if (!extents.IsFinite || extents.X < 0f || extents.Y < 0f || extents.Z < 0f)
                throw new ArgumentOutOfRangeException(nameof(extents));
            return new KernelBounds3(center - extents, center + extents);
        }
        public static KernelBounds3 Union(KernelBounds3 a, KernelBounds3 b)
        {
            if (!a.IsValid) return b;
            if (!b.IsValid) return a;
            return new KernelBounds3(KernelVector3.Min(a.Min, b.Min), KernelVector3.Max(a.Max, b.Max));
        }
        public float DiagonalLength { get { return IsValid ? Size.Magnitude : 0f; } }
    }

    [Serializable]
    public struct TopologyId : IEquatable<TopologyId>, IComparable<TopologyId>
    {
        private ulong value;
        public ulong Value { get { return value; } }
        public bool IsValid { get { return value != 0UL; } }
        public TopologyId(ulong value)
        {
            if (value == 0UL) throw new ArgumentOutOfRangeException(nameof(value), "Topology ID zero is reserved as invalid.");
            this.value = value;
        }
        public bool Equals(TopologyId other) { return value == other.value; }
        public override bool Equals(object obj) { return obj is TopologyId && Equals((TopologyId)obj); }
        public override int GetHashCode() { return value.GetHashCode(); }
        public int CompareTo(TopologyId other) { return value.CompareTo(other.value); }
        public override string ToString() { return value.ToString(); }
        public static bool operator ==(TopologyId a, TopologyId b) { return a.Equals(b); }
        public static bool operator !=(TopologyId a, TopologyId b) { return !a.Equals(b); }
    }

    /// <summary>Per-document monotonically increasing ID allocator. IDs survive topology rebuilds through explicit remaps.</summary>
    public sealed class TopologyIdAllocator
    {
        private ulong nextValue;
        public TopologyIdAllocator(ulong firstValue = 1UL)
        {
            if (firstValue == 0UL) throw new ArgumentOutOfRangeException(nameof(firstValue));
            nextValue = firstValue;
        }
        public TopologyId Next()
        {
            if (nextValue == ulong.MaxValue) throw new InvalidOperationException("Topology ID space exhausted.");
            return new TopologyId(nextValue++);
        }
        public void ReserveAbove(TopologyId id)
        {
            if (!id.IsValid) return;
            if (id.Value >= nextValue)
            {
                if (id.Value == ulong.MaxValue) throw new InvalidOperationException("Topology ID space exhausted.");
                nextValue = id.Value + 1UL;
            }
        }
    }
}
