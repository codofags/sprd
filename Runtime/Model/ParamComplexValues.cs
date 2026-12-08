using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    public readonly struct Vector2d : IEquatable<Vector2d>
    {
        public readonly double X, Y;
        public Vector2d(double x, double y) { X = x; Y = y; }
        public bool Equals(Vector2d other) => X.Equals(other.X) && Y.Equals(other.Y);
        public override bool Equals(object obj) => obj is Vector2d other && Equals(other);
        public override int GetHashCode() { unchecked { return (X.GetHashCode() * 397) ^ Y.GetHashCode(); } }
    }

    public readonly struct ParamColor : IEquatable<ParamColor>
    {
        public readonly double R, G, B, A;
        public ParamColor(double r, double g, double b, double a = 1d) { R = r; G = g; B = b; A = a; }
        public bool Equals(ParamColor other) => R.Equals(other.R) && G.Equals(other.G) && B.Equals(other.B) && A.Equals(other.A);
        public override bool Equals(object obj) => obj is ParamColor other && Equals(other);
        public override int GetHashCode() { unchecked { return (((R.GetHashCode() * 397) ^ G.GetHashCode()) * 397 ^ B.GetHashCode()) * 397 ^ A.GetHashCode(); } }
    }

    public readonly struct ParamCurveKey : IEquatable<ParamCurveKey>
    {
        public readonly double T, Value, InTangent, OutTangent;
        public ParamCurveKey(double t, double value, double inTangent = 0, double outTangent = 0)
        {
            ParamValueGuard.Finite(t, nameof(t)); ParamValueGuard.Finite(value, nameof(value));
            ParamValueGuard.Finite(inTangent, nameof(inTangent)); ParamValueGuard.Finite(outTangent, nameof(outTangent));
            if (t < 0 || t > 1) throw new ArgumentOutOfRangeException(nameof(t));
            T = t; Value = value; InTangent = inTangent; OutTangent = outTangent;
        }
        public bool Equals(ParamCurveKey other) => T.Equals(other.T) && Value.Equals(other.Value) && InTangent.Equals(other.InTangent) && OutTangent.Equals(other.OutTangent);
        public override bool Equals(object obj) => obj is ParamCurveKey other && Equals(other);
        public override int GetHashCode() { unchecked { return (((T.GetHashCode() * 397) ^ Value.GetHashCode()) * 397 ^ InTangent.GetHashCode()) * 397 ^ OutTangent.GetHashCode(); } }
    }

    public sealed class ParamCurve : IEquatable<ParamCurve>
    {
        private readonly ReadOnlyCollection<ParamCurveKey> keys;
        public IReadOnlyList<ParamCurveKey> Keys => keys;
        public ParamCurve(IEnumerable<ParamCurveKey> keys)
        {
            var copy = new List<ParamCurveKey>();
            if (keys != null) foreach (ParamCurveKey key in keys) copy.Add(key);
            if (copy.Count < 2) throw new ArgumentException("A curve requires at least two keys.", nameof(keys));
            for (int i = 1; i < copy.Count; i++)
                if (copy[i].T <= copy[i - 1].T) throw new ArgumentException("Curve key T values must be strictly increasing.", nameof(keys));
            this.keys = copy.AsReadOnly();
        }
        public bool Equals(ParamCurve other)
        {
            if (ReferenceEquals(other, null) || keys.Count != other.keys.Count) return false;
            for (int i = 0; i < keys.Count; i++) if (!keys[i].Equals(other.keys[i])) return false;
            return true;
        }
        public override bool Equals(object obj) => Equals(obj as ParamCurve);
        public override int GetHashCode() { unchecked { int h = 17; foreach (ParamCurveKey key in keys) h = h * 31 + key.GetHashCode(); return h; } }
    }

    public readonly struct ParamSplinePoint : IEquatable<ParamSplinePoint>
    {
        public readonly Vector3d Position;
        public readonly double Roll;
        public ParamSplinePoint(Vector3d position, double roll = 0)
        {
            ParamValueGuard.Finite(position.X, nameof(position)); ParamValueGuard.Finite(position.Y, nameof(position)); ParamValueGuard.Finite(position.Z, nameof(position)); ParamValueGuard.Finite(roll, nameof(roll));
            Position = position; Roll = roll;
        }
        public bool Equals(ParamSplinePoint other) => Position.Equals(other.Position) && Roll.Equals(other.Roll);
        public override bool Equals(object obj) => obj is ParamSplinePoint other && Equals(other);
        public override int GetHashCode() { unchecked { return Position.GetHashCode() * 397 ^ Roll.GetHashCode(); } }
    }

    public sealed class ParamSpline : IEquatable<ParamSpline>
    {
        private readonly ReadOnlyCollection<ParamSplinePoint> points;
        public IReadOnlyList<ParamSplinePoint> Points => points;
        public ParamSpline(IEnumerable<ParamSplinePoint> points)
        {
            var copy = new List<ParamSplinePoint>(); if (points != null) foreach (ParamSplinePoint point in points) copy.Add(point);
            if (copy.Count < 2) throw new ArgumentException("A spline requires at least two points.", nameof(points));
            this.points = copy.AsReadOnly();
        }
        public bool Equals(ParamSpline other)
        {
            if (ReferenceEquals(other, null) || points.Count != other.points.Count) return false;
            for (int i = 0; i < points.Count; i++) if (!points[i].Equals(other.points[i])) return false;
            return true;
        }
        public override bool Equals(object obj) => Equals(obj as ParamSpline);
        public override int GetHashCode() { unchecked { int h = 17; foreach (ParamSplinePoint point in points) h = h * 31 + point.GetHashCode(); return h; } }
    }

    public readonly struct ParamProfileKey : IEquatable<ParamProfileKey>
    {
        public readonly double T;
        public readonly Vector2d Size;
        public readonly double CornerRadius;
        public ParamProfileKey(double t, Vector2d size, double cornerRadius = 0)
        {
            ParamValueGuard.Finite(t, nameof(t)); ParamValueGuard.Finite(size.X, nameof(size)); ParamValueGuard.Finite(size.Y, nameof(size)); ParamValueGuard.Finite(cornerRadius, nameof(cornerRadius));
            if (t < 0 || t > 1) throw new ArgumentOutOfRangeException(nameof(t));
            if (size.X <= 0 || size.Y <= 0) throw new ArgumentOutOfRangeException(nameof(size));
            if (cornerRadius < 0) throw new ArgumentOutOfRangeException(nameof(cornerRadius));
            T = t; Size = size; CornerRadius = cornerRadius;
        }
        public bool Equals(ParamProfileKey other) => T.Equals(other.T) && Size.Equals(other.Size) && CornerRadius.Equals(other.CornerRadius);
        public override bool Equals(object obj) => obj is ParamProfileKey other && Equals(other);
        public override int GetHashCode() { unchecked { return (T.GetHashCode() * 397 ^ Size.GetHashCode()) * 397 ^ CornerRadius.GetHashCode(); } }
    }

    public sealed class ParamProfileList : IEquatable<ParamProfileList>
    {
        private readonly ReadOnlyCollection<ParamProfileKey> keys;
        public IReadOnlyList<ParamProfileKey> Keys => keys;
        public ParamProfileList(IEnumerable<ParamProfileKey> keys)
        {
            var copy = new List<ParamProfileKey>(); if (keys != null) foreach (ParamProfileKey key in keys) copy.Add(key);
            if (copy.Count < 2) throw new ArgumentException("A profile list requires at least two keys.", nameof(keys));
            for (int i = 1; i < copy.Count; i++) if (copy[i].T <= copy[i - 1].T) throw new ArgumentException("Profile key T values must be strictly increasing.", nameof(keys));
            this.keys = copy.AsReadOnly();
        }
        public bool Equals(ParamProfileList other)
        {
            if (ReferenceEquals(other, null) || keys.Count != other.keys.Count) return false;
            for (int i = 0; i < keys.Count; i++) if (!keys[i].Equals(other.keys[i])) return false;
            return true;
        }
        public override bool Equals(object obj) => Equals(obj as ParamProfileList);
        public override int GetHashCode() { unchecked { int h = 17; foreach (ParamProfileKey key in keys) h = h * 31 + key.GetHashCode(); return h; } }
    }

    internal static class ParamValueGuard
    {
        public static void Finite(double value, string name)
        { if (double.IsNaN(value) || double.IsInfinity(value)) throw new ArgumentOutOfRangeException(name, "Value must be finite."); }
    }
}
