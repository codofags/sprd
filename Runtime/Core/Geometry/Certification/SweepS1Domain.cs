using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// A point on the Sweep parameter circle. TurnFraction is in R/Z, not a closed [0,1]
    /// coordinate; 0 and 1 are the same parameter value by construction.
    /// </summary>
    public struct SweepS1Parameter : IEquatable<SweepS1Parameter>
    {
        public ExactRational Longitudinal { get; private set; }
        public ExactRational TurnFraction { get; private set; }

        public SweepS1Parameter(ExactRational longitudinal, ExactRational turnFraction)
        {
            Longitudinal = longitudinal;
            TurnFraction = SweepS1Domain.NormalizeTurn(turnFraction);
        }

        public bool Equals(SweepS1Parameter other)
        {
            return Longitudinal == other.Longitudinal && TurnFraction == other.TurnFraction;
        }
        public override bool Equals(object obj) { return obj is SweepS1Parameter && Equals((SweepS1Parameter)obj); }
        public override int GetHashCode() { unchecked { return (Longitudinal.GetHashCode() * 397) ^ TurnFraction.GetHashCode(); } }
    }

    public struct SweepTurnInterval
    {
        public ExactRational Lower { get; private set; }
        public ExactRational Upper { get; private set; }
        public SweepTurnInterval(ExactRational lower, ExactRational upper)
        {
            if (lower < ExactRational.Zero || upper > ExactRational.One || lower > upper)
                throw new ArgumentOutOfRangeException(nameof(lower), "A canonical S1 interval must lie in [0,1].");
            Lower = lower; Upper = upper;
        }
    }

    /// <summary>
    /// Exact factor-domain utilities for D=[0,L]xS1. Angular values are fractions of a turn so
    /// seam identity is exact and does not depend on comparing two rounded representations of 0
    /// and 2*pi. Surface evaluators map this canonical cyclic coordinate to their angle parameter.
    /// </summary>
    public static class SweepS1Domain
    {
        public static ExactRational NormalizeTurn(ExactRational turnFraction)
        {
            BigIntegerDivision floor = FloorQuotient(turnFraction);
            return turnFraction - new ExactRational(floor.Quotient, System.Numerics.BigInteger.One);
        }

        public static bool AreSameAngle(ExactRational a, ExactRational b)
        {
            return NormalizeTurn(a) == NormalizeTurn(b);
        }

        public static bool AreSameParameter(SweepS1Parameter a, SweepS1Parameter b)
        {
            return a.Longitudinal == b.Longitudinal && AreSameAngle(a.TurnFraction, b.TurnFraction);
        }

        public static SweepAngularArc CreateArc(ExactRational startTurn, ExactRational spanTurns)
        {
            return new SweepAngularArc(NormalizeTurn(startTurn), spanTurns);
        }

        private struct BigIntegerDivision
        {
            public System.Numerics.BigInteger Quotient;
            public BigIntegerDivision(System.Numerics.BigInteger quotient) { Quotient = quotient; }
        }

        private static BigIntegerDivision FloorQuotient(ExactRational value)
        {
            System.Numerics.BigInteger remainder;
            System.Numerics.BigInteger quotient = System.Numerics.BigInteger.DivRem(
                value.Numerator, value.Denominator, out remainder);
            if (value.Sign < 0 && !remainder.IsZero) quotient -= System.Numerics.BigInteger.One;
            return new BigIntegerDivision(quotient);
        }
    }

    /// <summary>Closed angular arc on S1, represented by start turn plus a positive span <= 1.</summary>
    public sealed class SweepAngularArc
    {
        public ExactRational StartTurn { get; private set; }
        public ExactRational SpanTurns { get; private set; }
        public bool IsFullCircle { get { return SpanTurns == ExactRational.One; } }

        internal SweepAngularArc(ExactRational startTurn, ExactRational spanTurns)
        {
            if (spanTurns <= ExactRational.Zero || spanTurns > ExactRational.One)
                throw new ArgumentOutOfRangeException(nameof(spanTurns), "Angular arc span must be in (0,1] turns.");
            StartTurn = startTurn;
            SpanTurns = spanTurns;
        }

        public bool Contains(ExactRational turnFraction)
        {
            if (IsFullCircle) return true;
            ExactRational offset = SweepS1Domain.NormalizeTurn(turnFraction - StartTurn);
            return offset <= SpanTurns;
        }

        public IReadOnlyList<SweepTurnInterval> SplitAtSeam()
        {
            var result = new List<SweepTurnInterval>(2);
            ExactRational end = StartTurn + SpanTurns;
            if (end <= ExactRational.One)
            {
                result.Add(new SweepTurnInterval(StartTurn, end));
            }
            else
            {
                result.Add(new SweepTurnInterval(StartTurn, ExactRational.One));
                result.Add(new SweepTurnInterval(ExactRational.Zero, end - ExactRational.One));
            }
            return result.AsReadOnly();
        }
    }
}
