using System;

namespace SporeShipCreator
{
    /// <summary>
    /// Closed exact-rational interval. Arithmetic is exact, so every result is an outward enclosure
    /// without relying on floating-point rounding modes. Non-algebraic primitives (for example sin)
    /// must be supplied by a separately proven enclosure; they must never be sampled and guessed.
    /// </summary>
    public struct RationalInterval : IEquatable<RationalInterval>
    {
        public ExactRational Lower { get; private set; }
        public ExactRational Upper { get; private set; }
        public bool ContainsZero { get { return Lower <= ExactRational.Zero && Upper >= ExactRational.Zero; } }
        public bool IsPoint { get { return Lower == Upper; } }
        public ExactRational Width { get { return Upper - Lower; } }

        public RationalInterval(ExactRational lower, ExactRational upper)
        {
            if (lower > upper) throw new ArgumentException("Interval lower bound must not exceed upper bound.");
            Lower = lower; Upper = upper;
        }

        public static RationalInterval Point(ExactRational value) { return new RationalInterval(value, value); }
        public bool Contains(ExactRational value) { return value >= Lower && value <= Upper; }
        public bool ExcludesZero { get { return Upper < ExactRational.Zero || Lower > ExactRational.Zero; } }

        /// <summary>Exact range enclosure of x*x, avoiding the dependency overestimate below zero.</summary>
        public RationalInterval Square()
        {
            ExactRational low;
            if (ContainsZero) low = ExactRational.Zero;
            else
            {
                ExactRational a = Lower * Lower;
                ExactRational b = Upper * Upper;
                low = a <= b ? a : b;
            }
            ExactRational upperA = Lower * Lower;
            ExactRational upperB = Upper * Upper;
            return new RationalInterval(low, upperA >= upperB ? upperA : upperB);
        }

        /// <summary>Exact range enclosure of |x|.</summary>
        public RationalInterval AbsoluteValue()
        {
            if (ContainsZero)
            {
                ExactRational a = Lower.Abs();
                ExactRational b = Upper.Abs();
                return new RationalInterval(ExactRational.Zero, a >= b ? a : b);
            }
            ExactRational x = Lower.Abs();
            ExactRational y = Upper.Abs();
            return new RationalInterval(x <= y ? x : y, x >= y ? x : y);
        }

        public static RationalInterval operator +(RationalInterval a, RationalInterval b)
        {
            return new RationalInterval(a.Lower + b.Lower, a.Upper + b.Upper);
        }
        public static RationalInterval operator -(RationalInterval a, RationalInterval b)
        {
            return new RationalInterval(a.Lower - b.Upper, a.Upper - b.Lower);
        }
        public static RationalInterval operator -(RationalInterval a)
        {
            return new RationalInterval(-a.Upper, -a.Lower);
        }
        public static RationalInterval operator *(RationalInterval a, RationalInterval b)
        {
            ExactRational p0 = a.Lower * b.Lower;
            ExactRational p1 = a.Lower * b.Upper;
            ExactRational p2 = a.Upper * b.Lower;
            ExactRational p3 = a.Upper * b.Upper;
            ExactRational min = Min(Min(p0, p1), Min(p2, p3));
            ExactRational max = Max(Max(p0, p1), Max(p2, p3));
            return new RationalInterval(min, max);
        }
        public static RationalInterval operator *(RationalInterval a, ExactRational b)
        {
            return a * Point(b);
        }
        public static RationalInterval operator *(ExactRational a, RationalInterval b)
        {
            return Point(a) * b;
        }
        public static RationalInterval operator /(RationalInterval a, RationalInterval b)
        {
            if (b.ContainsZero) throw new DivideByZeroException("Interval divisor contains zero; refine the interval or return UNKNOWN.");
            ExactRational r0 = ExactRational.One / b.Lower;
            ExactRational r1 = ExactRational.One / b.Upper;
            return a * new RationalInterval(Min(r0, r1), Max(r0, r1));
        }
        public bool Equals(RationalInterval other) { return Lower == other.Lower && Upper == other.Upper; }
        public override bool Equals(object obj) { return obj is RationalInterval && Equals((RationalInterval)obj); }
        public override int GetHashCode() { unchecked { return (Lower.GetHashCode() * 397) ^ Upper.GetHashCode(); } }
        public override string ToString() { return "[" + Lower + ", " + Upper + "]"; }
        private static ExactRational Min(ExactRational a, ExactRational b) { return a <= b ? a : b; }
        private static ExactRational Max(ExactRational a, ExactRational b) { return a >= b ? a : b; }
    }

    public struct RationalIntervalVector3
    {
        public RationalInterval X;
        public RationalInterval Y;
        public RationalInterval Z;
        public RationalIntervalVector3(RationalInterval x, RationalInterval y, RationalInterval z) { X = x; Y = y; Z = z; }
        public bool ExcludesZeroVector { get { return X.ExcludesZero || Y.ExcludesZero || Z.ExcludesZero; } }
    }

    /// <summary>Compact closed four-dimensional box with no gaps introduced by bisection.</summary>
    public sealed class RationalIntervalBox4
    {
        private readonly RationalInterval[] axes;
        public RationalInterval this[int dimension] { get { return axes[dimension]; } }
        public int DimensionCount { get { return 4; } }

        public RationalIntervalBox4(RationalInterval x0, RationalInterval x1,
            RationalInterval x2, RationalInterval x3)
        {
            axes = new[] { x0, x1, x2, x3 };
        }

        private RationalIntervalBox4(RationalInterval[] values) { axes = values; }

        public bool TryBisect(int dimension, out RationalIntervalBox4 lower, out RationalIntervalBox4 upper)
        {
            if (dimension < 0 || dimension >= 4) throw new ArgumentOutOfRangeException(nameof(dimension));
            RationalInterval source = axes[dimension];
            if (source.IsPoint)
            {
                lower = null; upper = null; return false;
            }
            ExactRational midpoint = (source.Lower + source.Upper) / new ExactRational(2);
            RationalInterval[] left = (RationalInterval[])axes.Clone();
            RationalInterval[] right = (RationalInterval[])axes.Clone();
            left[dimension] = new RationalInterval(source.Lower, midpoint);
            right[dimension] = new RationalInterval(midpoint, source.Upper);
            lower = new RationalIntervalBox4(left);
            upper = new RationalIntervalBox4(right);
            return true;
        }

        public ExactRational MaximumWidth()
        {
            ExactRational width = axes[0].Width;
            for (int i = 1; i < 4; i++) if (axes[i].Width > width) width = axes[i].Width;
            return width;
        }

        public int WidestDimension()
        {
            int result = 0;
            for (int i = 1; i < 4; i++) if (axes[i].Width > axes[result].Width) result = i;
            return result;
        }
    }
}
