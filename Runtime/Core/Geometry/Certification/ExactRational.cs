using System;
using System.Numerics;

namespace SporeShipCreator
{
    /// <summary>
    /// Exact rational value. Binary32/Binary64 inputs are decoded as their exact dyadic values;
    /// all subsequent arithmetic is performed with arbitrary-precision integers.
    /// The default(struct) value is deliberately the exact zero.
    /// </summary>
    public struct ExactRational : IEquatable<ExactRational>, IComparable<ExactRational>
    {
        private readonly BigInteger numerator;
        private readonly BigInteger denominator;

        private BigInteger N { get { return denominator.IsZero ? BigInteger.Zero : numerator; } }
        private BigInteger D { get { return denominator.IsZero ? BigInteger.One : denominator; } }

        public int Sign { get { return N.Sign; } }
        public bool IsZero { get { return N.IsZero; } }
        public BigInteger Numerator { get { return N; } }
        public BigInteger Denominator { get { return D; } }

        public static ExactRational Zero { get { return default(ExactRational); } }
        public static ExactRational One { get { return new ExactRational(BigInteger.One, BigInteger.One); } }

        public ExactRational(long value) : this(new BigInteger(value), BigInteger.One) { }

        public ExactRational(BigInteger numerator, BigInteger denominator)
        {
            if (denominator.IsZero) throw new DivideByZeroException("An exact rational denominator cannot be zero.");
            if (numerator.IsZero)
            {
                this.numerator = BigInteger.Zero;
                this.denominator = BigInteger.One;
                return;
            }

            if (denominator.Sign < 0)
            {
                numerator = BigInteger.Negate(numerator);
                denominator = BigInteger.Negate(denominator);
            }

            BigInteger gcd = BigInteger.GreatestCommonDivisor(BigInteger.Abs(numerator), denominator);
            this.numerator = numerator / gcd;
            this.denominator = denominator / gcd;
        }

        public static ExactRational FromSingle(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), "Exact predicates require finite binary32 coordinates.");

            int bits = BitConverter.SingleToInt32Bits(value);
            bool negative = (bits & unchecked((int)0x80000000)) != 0;
            int exponentBits = (bits >> 23) & 0xff;
            int fraction = bits & 0x7fffff;
            if (exponentBits == 0 && fraction == 0) return Zero;

            BigInteger significand;
            int exponent2;
            if (exponentBits == 0)
            {
                significand = new BigInteger(fraction);
                exponent2 = -149;
            }
            else
            {
                significand = new BigInteger((1 << 23) | fraction);
                exponent2 = exponentBits - 127 - 23;
            }

            if (negative) significand = BigInteger.Negate(significand);
            return exponent2 >= 0
                ? new ExactRational(significand << exponent2, BigInteger.One)
                : new ExactRational(significand, BigInteger.One << -exponent2);
        }

        public static ExactRational FromDouble(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value), "Exact predicates require finite binary64 coordinates.");

            long bits = BitConverter.DoubleToInt64Bits(value);
            bool negative = (bits & unchecked((long)0x8000000000000000UL)) != 0;
            int exponentBits = (int)((bits >> 52) & 0x7ffL);
            long fraction = bits & 0x000fffffffffffffL;
            if (exponentBits == 0 && fraction == 0L) return Zero;

            BigInteger significand;
            int exponent2;
            if (exponentBits == 0)
            {
                significand = new BigInteger(fraction);
                exponent2 = -1074;
            }
            else
            {
                significand = new BigInteger((1L << 52) | fraction);
                exponent2 = exponentBits - 1023 - 52;
            }

            if (negative) significand = BigInteger.Negate(significand);
            return exponent2 >= 0
                ? new ExactRational(significand << exponent2, BigInteger.One)
                : new ExactRational(significand, BigInteger.One << -exponent2);
        }

        public ExactRational Abs() { return Sign < 0 ? -this : this; }
        public double ToDouble() { return (double)N / (double)D; }
        public float ToSingle() { return (float)ToDouble(); }

        public int CompareTo(ExactRational other)
        {
            return (N * other.D).CompareTo(other.N * D);
        }

        public bool Equals(ExactRational other)
        {
            return N == other.N && D == other.D;
        }

        public override bool Equals(object obj)
        {
            return obj is ExactRational && Equals((ExactRational)obj);
        }

        public override int GetHashCode()
        {
            unchecked { return (N.GetHashCode() * 397) ^ D.GetHashCode(); }
        }

        public override string ToString()
        {
            return D.IsOne ? N.ToString() : N + "/" + D;
        }

        public static ExactRational operator +(ExactRational a, ExactRational b)
        {
            return new ExactRational(a.N * b.D + b.N * a.D, a.D * b.D);
        }
        public static ExactRational operator -(ExactRational a, ExactRational b)
        {
            return new ExactRational(a.N * b.D - b.N * a.D, a.D * b.D);
        }
        public static ExactRational operator -(ExactRational a)
        {
            return new ExactRational(BigInteger.Negate(a.N), a.D);
        }
        public static ExactRational operator *(ExactRational a, ExactRational b)
        {
            return new ExactRational(a.N * b.N, a.D * b.D);
        }
        public static ExactRational operator /(ExactRational a, ExactRational b)
        {
            if (b.N.IsZero) throw new DivideByZeroException();
            return new ExactRational(a.N * b.D, a.D * b.N);
        }

        public static bool operator ==(ExactRational a, ExactRational b) { return a.Equals(b); }
        public static bool operator !=(ExactRational a, ExactRational b) { return !a.Equals(b); }
        public static bool operator <(ExactRational a, ExactRational b) { return a.CompareTo(b) < 0; }
        public static bool operator >(ExactRational a, ExactRational b) { return a.CompareTo(b) > 0; }
        public static bool operator <=(ExactRational a, ExactRational b) { return a.CompareTo(b) <= 0; }
        public static bool operator >=(ExactRational a, ExactRational b) { return a.CompareTo(b) >= 0; }
    }

    public struct ExactVector2 : IEquatable<ExactVector2>
    {
        public readonly ExactRational X;
        public readonly ExactRational Y;

        public ExactVector2(ExactRational x, ExactRational y) { X = x; Y = y; }
        public static ExactVector2 FromKernel(KernelVector2 value)
        {
            return new ExactVector2(ExactRational.FromSingle(value.X), ExactRational.FromSingle(value.Y));
        }
        public static ExactVector2 operator +(ExactVector2 a, ExactVector2 b) { return new ExactVector2(a.X + b.X, a.Y + b.Y); }
        public static ExactVector2 operator -(ExactVector2 a, ExactVector2 b) { return new ExactVector2(a.X - b.X, a.Y - b.Y); }
        public static ExactVector2 operator *(ExactVector2 a, ExactRational s) { return new ExactVector2(a.X * s, a.Y * s); }
        public static ExactRational Cross(ExactVector2 a, ExactVector2 b) { return a.X * b.Y - a.Y * b.X; }
        public bool Equals(ExactVector2 other) { return X == other.X && Y == other.Y; }
        public override bool Equals(object obj) { return obj is ExactVector2 && Equals((ExactVector2)obj); }
        public override int GetHashCode() { unchecked { return (X.GetHashCode() * 397) ^ Y.GetHashCode(); } }
    }

    public struct ExactVector3 : IEquatable<ExactVector3>
    {
        public readonly ExactRational X;
        public readonly ExactRational Y;
        public readonly ExactRational Z;

        public ExactVector3(ExactRational x, ExactRational y, ExactRational z) { X = x; Y = y; Z = z; }
        public static ExactVector3 FromKernel(KernelVector3 value)
        {
            return new ExactVector3(ExactRational.FromSingle(value.X), ExactRational.FromSingle(value.Y), ExactRational.FromSingle(value.Z));
        }
        public static ExactVector3 operator +(ExactVector3 a, ExactVector3 b) { return new ExactVector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        public static ExactVector3 operator -(ExactVector3 a, ExactVector3 b) { return new ExactVector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        public static ExactVector3 operator *(ExactVector3 a, ExactRational s) { return new ExactVector3(a.X * s, a.Y * s, a.Z * s); }
        public static ExactVector3 operator /(ExactVector3 a, ExactRational s) { return new ExactVector3(a.X / s, a.Y / s, a.Z / s); }
        public static ExactRational Dot(ExactVector3 a, ExactVector3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public static ExactVector3 Cross(ExactVector3 a, ExactVector3 b)
        {
            return new ExactVector3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }
        public bool Equals(ExactVector3 other) { return X == other.X && Y == other.Y && Z == other.Z; }
        public override bool Equals(object obj) { return obj is ExactVector3 && Equals((ExactVector3)obj); }
        public override int GetHashCode()
        {
            unchecked { return ((X.GetHashCode() * 397) ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode(); }
        }
        public override string ToString() { return "(" + X + ", " + Y + ", " + Z + ")"; }
    }
}
