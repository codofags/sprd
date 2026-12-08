using System;

namespace Ship.Model
{
    public enum ParamValueKind
    {
        Null = 0, Float = 1, Integer = 2, Boolean = 3, String = 4, Vector3 = 5,
        Vector2 = 6, Curve = 7, Spline = 8, Color = 9, ProfileList = 10
    }

    /// <summary>Immutable tagged parameter value. Composite payloads are themselves immutable value objects.</summary>
    public readonly struct ParamValue : IEquatable<ParamValue>
    {
        public readonly ParamValueKind Kind;
        private readonly double number;
        private readonly long integer;
        private readonly bool boolean;
        private readonly string text;
        private readonly Vector3d vector3;
        private readonly Vector2d vector2;
        private readonly ParamCurve curve;
        private readonly ParamSpline spline;
        private readonly ParamColor color;
        private readonly ParamProfileList profileList;

        private ParamValue(ParamValueKind kind, double number, long integer, bool boolean, string text,
            Vector3d vector3, Vector2d vector2, ParamCurve curve, ParamSpline spline, ParamColor color, ParamProfileList profileList)
        {
            Kind = kind; this.number = number; this.integer = integer; this.boolean = boolean; this.text = text;
            this.vector3 = vector3; this.vector2 = vector2; this.curve = curve; this.spline = spline; this.color = color; this.profileList = profileList;
        }

        public static ParamValue Null => default(ParamValue);
        public static ParamValue FromFloat(double value) => new ParamValue(ParamValueKind.Float, value, 0, false, null, default(Vector3d), default(Vector2d), null, null, default(ParamColor), null);
        public static ParamValue FromInteger(long value) => new ParamValue(ParamValueKind.Integer, 0, value, false, null, default(Vector3d), default(Vector2d), null, null, default(ParamColor), null);
        public static ParamValue FromBoolean(bool value) => new ParamValue(ParamValueKind.Boolean, 0, 0, value, null, default(Vector3d), default(Vector2d), null, null, default(ParamColor), null);
        public static ParamValue FromString(string value) => new ParamValue(value == null ? ParamValueKind.Null : ParamValueKind.String, 0, 0, false, value, default(Vector3d), default(Vector2d), null, null, default(ParamColor), null);
        public static ParamValue FromVector3(Vector3d value) => new ParamValue(ParamValueKind.Vector3, 0, 0, false, null, value, default(Vector2d), null, null, default(ParamColor), null);
        public static ParamValue FromVector2(Vector2d value) => new ParamValue(ParamValueKind.Vector2, 0, 0, false, null, default(Vector3d), value, null, null, default(ParamColor), null);
        public static ParamValue FromCurve(ParamCurve value) => new ParamValue(value == null ? ParamValueKind.Null : ParamValueKind.Curve, 0, 0, false, null, default(Vector3d), default(Vector2d), value, null, default(ParamColor), null);
        public static ParamValue FromSpline(ParamSpline value) => new ParamValue(value == null ? ParamValueKind.Null : ParamValueKind.Spline, 0, 0, false, null, default(Vector3d), default(Vector2d), null, value, default(ParamColor), null);
        public static ParamValue FromColor(ParamColor value) => new ParamValue(ParamValueKind.Color, 0, 0, false, null, default(Vector3d), default(Vector2d), null, null, value, null);
        public static ParamValue FromProfileList(ParamProfileList value) => new ParamValue(value == null ? ParamValueKind.Null : ParamValueKind.ProfileList, 0, 0, false, null, default(Vector3d), default(Vector2d), null, null, default(ParamColor), value);

        public double AsFloat() { Ensure(ParamValueKind.Float); return number; }
        public long AsInteger() { Ensure(ParamValueKind.Integer); return integer; }
        public bool AsBoolean() { Ensure(ParamValueKind.Boolean); return boolean; }
        public string AsString() { Ensure(ParamValueKind.String); return text; }
        public Vector3d AsVector3() { Ensure(ParamValueKind.Vector3); return vector3; }
        public Vector2d AsVector2() { Ensure(ParamValueKind.Vector2); return vector2; }
        public ParamCurve AsCurve() { Ensure(ParamValueKind.Curve); return curve; }
        public ParamSpline AsSpline() { Ensure(ParamValueKind.Spline); return spline; }
        public ParamColor AsColor() { Ensure(ParamValueKind.Color); return color; }
        public ParamProfileList AsProfileList() { Ensure(ParamValueKind.ProfileList); return profileList; }

        private void Ensure(ParamValueKind expected)
        { if (Kind != expected) throw new InvalidOperationException("ParamValue kind is " + Kind + ", not " + expected + "."); }

        public bool Equals(ParamValue other)
        {
            if (Kind != other.Kind) return false;
            switch (Kind)
            {
                case ParamValueKind.Float: return number.Equals(other.number);
                case ParamValueKind.Integer: return integer == other.integer;
                case ParamValueKind.Boolean: return boolean == other.boolean;
                case ParamValueKind.String: return string.Equals(text, other.text, StringComparison.Ordinal);
                case ParamValueKind.Vector3: return vector3.Equals(other.vector3);
                case ParamValueKind.Vector2: return vector2.Equals(other.vector2);
                case ParamValueKind.Curve: return Equals(curve, other.curve);
                case ParamValueKind.Spline: return Equals(spline, other.spline);
                case ParamValueKind.Color: return color.Equals(other.color);
                case ParamValueKind.ProfileList: return Equals(profileList, other.profileList);
                default: return true;
            }
        }
        public override bool Equals(object obj) => obj is ParamValue other && Equals(other);
        public override int GetHashCode()
        {
            unchecked
            {
                int payload;
                switch (Kind)
                {
                    case ParamValueKind.Float: payload = number.GetHashCode(); break;
                    case ParamValueKind.Integer: payload = integer.GetHashCode(); break;
                    case ParamValueKind.Boolean: payload = boolean.GetHashCode(); break;
                    case ParamValueKind.String: payload = text == null ? 0 : StringComparer.Ordinal.GetHashCode(text); break;
                    case ParamValueKind.Vector3: payload = vector3.GetHashCode(); break;
                    case ParamValueKind.Vector2: payload = vector2.GetHashCode(); break;
                    case ParamValueKind.Curve: payload = curve == null ? 0 : curve.GetHashCode(); break;
                    case ParamValueKind.Spline: payload = spline == null ? 0 : spline.GetHashCode(); break;
                    case ParamValueKind.Color: payload = color.GetHashCode(); break;
                    case ParamValueKind.ProfileList: payload = profileList == null ? 0 : profileList.GetHashCode(); break;
                    default: payload = 0; break;
                }
                return (Kind.GetHashCode() * 397) ^ payload;
            }
        }
        public static bool operator ==(ParamValue a, ParamValue b) => a.Equals(b);
        public static bool operator !=(ParamValue a, ParamValue b) => !a.Equals(b);
    }
}
