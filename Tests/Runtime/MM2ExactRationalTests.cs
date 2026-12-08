using System;
using System.Numerics;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    /// <summary>Independent arithmetic and IEEE-754 decoding tests for ExactRational.</summary>
    public sealed class MM2ExactRationalTests
    {
        private static ExactRational Q(long numerator, long denominator = 1)
        {
            return new ExactRational(new BigInteger(numerator), new BigInteger(denominator));
        }

        [Test]
        public void Constructor_ReducesFractionAndNormalizesDenominatorSign()
        {
            Assert.AreEqual(Q(3, 4), Q(6, 8));
            Assert.AreEqual(Q(-3, 4), Q(3, -4));
            Assert.AreEqual(Q(-3, 4), Q(-3, 4));
            Assert.AreEqual(Q(0), Q(0, 999999));
            Assert.AreEqual(new BigInteger(4), Q(6, 8).Denominator);
        }

        [Test]
        public void Constructor_RejectsZeroDenominator()
        {
            Assert.Throws<DivideByZeroException>(() => new ExactRational(BigInteger.One, BigInteger.Zero));
        }

        [Test]
        public void Arithmetic_ProducesExactReducedResults()
        {
            Assert.AreEqual(Q(1, 2), Q(1, 3) + Q(1, 6));
            Assert.AreEqual(Q(1, 6), Q(1, 3) * Q(1, 2));
            Assert.AreEqual(Q(3, 2), Q(2, 3) / Q(4, 9));
            Assert.AreEqual(Q(1, 6), Q(2, 3) - Q(1, 2));
            Assert.AreEqual(Q(-2, 3), -Q(2, 3));
        }

        [Test]
        public void Comparison_UsesExactIntegerCrossProducts()
        {
            BigInteger huge = BigInteger.Pow(new BigInteger(10), 100);
            ExactRational larger = new ExactRational(huge, new BigInteger(3));
            ExactRational smaller = new ExactRational(huge - BigInteger.One, new BigInteger(3));
            Assert.IsTrue(larger > smaller, "ExactRational must compare by exact cross-products.");
            Assert.IsTrue(larger != smaller);
        }

        [Test]
        public void FromSingle_DecodesNormalBinary32Exactly()
        {
            Assert.AreEqual(Q(1), ExactRational.FromSingle(1f));
            Assert.AreEqual(Q(-3, 2), ExactRational.FromSingle(-1.5f));
            Assert.AreEqual(Q(1, 2), ExactRational.FromSingle(0.5f));
        }

        [Test]
        public void FromSingle_DecodesSmallestPositiveSubnormalExactly()
        {
            ExactRational value = ExactRational.FromSingle(float.Epsilon);
            Assert.AreEqual(BigInteger.One, value.Numerator);
            Assert.AreEqual(BigInteger.One << 149, value.Denominator);
        }

        [Test]
        public void FromSingle_CanonicalizesPositiveAndNegativeZero()
        {
            Assert.AreEqual(ExactRational.Zero, ExactRational.FromSingle(0f));
            Assert.AreEqual(ExactRational.Zero, ExactRational.FromSingle(-0f));
            Assert.AreEqual(BigInteger.One, ExactRational.FromSingle(-0f).Denominator);
        }

        [Test]
        public void FromDouble_DecodesSmallestPositiveSubnormalExactly()
        {
            ExactRational value = ExactRational.FromDouble(double.Epsilon);
            Assert.AreEqual(BigInteger.One, value.Numerator);
            Assert.AreEqual(BigInteger.One << 1074, value.Denominator);
        }

        [Test]
        public void FromSingle_RejectsNonFiniteValues()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => ExactRational.FromSingle(float.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => ExactRational.FromSingle(float.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => ExactRational.FromSingle(float.NegativeInfinity));
        }

        [Test]
        public void FromDouble_RejectsNonFiniteValues()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => ExactRational.FromDouble(double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => ExactRational.FromDouble(double.PositiveInfinity));
            Assert.Throws<ArgumentOutOfRangeException>(() => ExactRational.FromDouble(double.NegativeInfinity));
        }

        [Test, Explicit("Known issue R-01: enable after implementing overflow-safe rational-to-double conversion.")]
        public void ToDouble_LargeEqualNumeratorAndDenominatorMustReturnOne()
        {
            BigInteger huge = BigInteger.Pow(new BigInteger(10), 1000);
            ExactRational value = new ExactRational(huge, huge);
            Assert.AreEqual(1.0, value.ToDouble());
        }
    }
}
