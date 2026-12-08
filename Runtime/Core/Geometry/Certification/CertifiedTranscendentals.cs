using System;
using System.Numerics;

namespace SporeShipCreator
{
    /// <summary>
    /// Sound rational enclosures for pi, sin and cos. The trigonometric range is obtained from
    /// an exact Taylor polynomial at the interval midpoint, a Lagrange remainder, and the
    /// 1-Lipschitz property of sin/cos. Wide or unsupported intervals conservatively return
    /// [-1,1]. No sampled floating-point value is ever used as a certificate.
    /// </summary>
    public static class CertifiedTranscendentals
    {
        // Static field initializers execute in textual order. One must be initialized before
        // BuildPiBounds invokes ArctanReciprocal; otherwise the first access observes default(0).
        private static readonly ExactRational One = ExactRational.One;
        private static readonly ExactRational Seven = new ExactRational(7);
        private static readonly int TaylorTerms = 64;
        private static readonly RationalInterval PiBounds = BuildPiBounds();

        public static RationalInterval Pi { get { return PiBounds; } }

        /// <summary>Converts a canonical turn interval [0,1] to a guaranteed radians interval.</summary>
        public static RationalInterval RadiansFromTurn(RationalInterval turns)
        {
            if (turns.Lower < ExactRational.Zero || turns.Upper > ExactRational.One)
                throw new ArgumentOutOfRangeException(nameof(turns), "Turn interval must be a canonical subset of [0,1].");
            return turns * new RationalInterval(PiBounds.Lower * new ExactRational(2),
                PiBounds.Upper * new ExactRational(2));
        }

        public static RationalInterval SinTurn(RationalInterval turns)
        {
            return Sin(RadiansFromTurn(turns));
        }

        public static RationalInterval CosTurn(RationalInterval turns)
        {
            return Cos(RadiansFromTurn(turns));
        }

        public static RationalInterval Sin(RationalInterval radians)
        {
            return EncloseLipschitzTaylor(radians, true);
        }

        public static RationalInterval Cos(RationalInterval radians)
        {
            return EncloseLipschitzTaylor(radians, false);
        }

        private static RationalInterval EncloseLipschitzTaylor(RationalInterval x, bool sine)
        {
            ExactRational midpoint = (x.Lower + x.Upper) / new ExactRational(2);
            ExactRational halfWidth = x.Width / new ExactRational(2);
            if (midpoint.Abs() > Seven)
                return UnitRange();

            ExactRational c2 = midpoint * midpoint;
            ExactRational term = sine ? midpoint : One;
            ExactRational sum = term;
            for (int k = 0; k < TaylorTerms - 1; k++)
            {
                int denominator;
                if (sine)
                    denominator = checked((2 * k + 2) * (2 * k + 3));
                else
                    denominator = checked((2 * k + 1) * (2 * k + 2));
                term = -(term * c2) / new ExactRational(denominator);
                sum += term;
            }

            // The polynomial has degree at most 127. Taylor's theorem bounds the next
            // remainder by max|f^(128)|*|c|^128/128!, and |sin^(128)|, |cos^(128)| <= 1.
            ExactRational remainder = Pow(midpoint.Abs(), 128) /
                new ExactRational(Factorial(128), BigInteger.One);
            ExactRational radius = halfWidth + remainder;
            ExactRational lower = sum - radius;
            ExactRational upper = sum + radius;
            if (lower < -One) lower = -One;
            if (upper > One) upper = One;
            return new RationalInterval(lower, upper);
        }

        private static RationalInterval BuildPiBounds()
        {
            // Machin: pi = 16 atan(1/5) - 4 atan(1/239). Each atan enclosure uses
            // the alternating series with an exact next-term remainder bound.
            RationalInterval atanOneFifth = ArctanReciprocal(5, 128);
            RationalInterval atanOne239 = ArctanReciprocal(239, 32);
            return atanOneFifth * new ExactRational(16) - atanOne239 * new ExactRational(4);
        }

        private static RationalInterval ArctanReciprocal(int denominator, int terms)
        {
            ExactRational x = One / new ExactRational(denominator);
            ExactRational xSquared = x * x;
            ExactRational power = x;
            ExactRational sum = ExactRational.Zero;
            for (int k = 0; k < terms; k++)
            {
                ExactRational term = power / new ExactRational(2L * k + 1L);
                sum = (k & 1) == 0 ? sum + term : sum - term;
                power *= xSquared;
            }

            ExactRational next = power / new ExactRational(2L * terms + 1L);
            // For an alternating decreasing series, an even number of terms leaves
            // the partial sum below the exact value; an odd number leaves it above.
            return (terms & 1) == 0
                ? new RationalInterval(sum, sum + next)
                : new RationalInterval(sum - next, sum);
        }

        private static ExactRational Pow(ExactRational value, int exponent)
        {
            ExactRational result = One;
            ExactRational factor = value;
            int power = exponent;
            while (power > 0)
            {
                if ((power & 1) != 0) result *= factor;
                power >>= 1;
                if (power > 0) factor *= factor;
            }
            return result;
        }

        private static BigInteger Factorial(int n)
        {
            BigInteger result = BigInteger.One;
            for (int i = 2; i <= n; i++) result *= i;
            return result;
        }

        private static RationalInterval UnitRange()
        {
            return new RationalInterval(-One, One);
        }
    }
}
