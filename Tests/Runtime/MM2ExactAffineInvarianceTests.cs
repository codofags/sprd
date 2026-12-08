using System.Numerics;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM2ExactAffineInvarianceTests
    {
        private static ExactRational Q(long n, long d = 1)
        {
            return new ExactRational(new BigInteger(n), new BigInteger(d));
        }

        private static ExactVector3 P(long x, long y, long z)
        {
            return new ExactVector3(Q(x), Q(y), Q(z));
        }

        private static ExactAffineTransform3 T(
            long a00, long a01, long a02,
            long a10, long a11, long a12,
            long a20, long a21, long a22,
            long tx = 0, long ty = 0, long tz = 0)
        {
            return new ExactAffineTransform3(
                Q(a00), Q(a01), Q(a02),
                Q(a10), Q(a11), Q(a12),
                Q(a20), Q(a21), Q(a22), P(tx, ty, tz));
        }

        private static ExactBarycentricCoordinates Compute(
            ExactVector3 p, ExactVector3 a, ExactVector3 b, ExactVector3 c)
        {
            ExactBarycentricCoordinates result;
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(p, a, b, c, out result));
            return result;
        }

        private static void AssertSame(
            ExactBarycentricCoordinates expected, ExactBarycentricCoordinates actual)
        {
            Assert.AreEqual(expected.A, actual.A);
            Assert.AreEqual(expected.B, actual.B);
            Assert.AreEqual(expected.C, actual.C);
            Assert.AreEqual(Q(1), actual.A + actual.B + actual.C);
        }

        [Test]
        public void Identity_PreservesBarycentricCoordinates()
        {
            ExactVector3 a = P(0, 0, 0), b = P(6, 0, 0), c = P(0, 6, 0), p = P(2, 2, 0);
            ExactAffineTransform3 transform = ExactAffineTransform3.Identity;
            AssertSame(Compute(p, a, b, c),
                Compute(transform.TransformPoint(p), transform.TransformPoint(a),
                    transform.TransformPoint(b), transform.TransformPoint(c)));
        }

        [Test]
        public void Translation_PreservesBarycentricCoordinates()
        {
            VerifyInvariant(T(1,0,0, 0,1,0, 0,0,1, 17,-9,4));
        }

        [Test]
        public void NonUniformScaling_PreservesBarycentricCoordinates()
        {
            VerifyInvariant(T(2,0,0, 0,3,0, 0,0,5));
        }

        [Test]
        public void Shear_PreservesBarycentricCoordinates()
        {
            VerifyInvariant(T(1,2,0, 0,1,3, 0,0,1, -2,5,7));
        }

        [Test]
        public void Reflection_PreservesCoordinatesDespiteNegativeDeterminant()
        {
            ExactAffineTransform3 transform = T(-1,0,0, 0,1,0, 0,0,1);
            Assert.IsTrue(transform.Determinant < Q(0));
            VerifyInvariant(transform);
        }

        [Test]
        public void RationalCoefficients_PreserveCoordinatesExactly()
        {
            ExactAffineTransform3 transform = new ExactAffineTransform3(
                Q(3,2), Q(1,3), Q(0),
                Q(0), Q(5,4), Q(2,7),
                Q(1,5), Q(0), Q(7,3),
                new ExactVector3(Q(1,7), Q(-2,9), Q(4,11)));
            VerifyInvariant(transform);
        }

        [Test]
        public void BoundaryPoint_RemainsBoundaryUnderInvertibleTransform()
        {
            ExactVector3 a = P(0,0,0), b = P(6,0,0), c = P(0,6,0), p = P(3,0,0);
            ExactAffineTransform3 transform = T(1,2,0, 0,1,1, 0,0,2, 3,-4,8);
            ExactBarycentricCoordinates before = Compute(p,a,b,c);
            ExactBarycentricCoordinates after = Compute(transform.TransformPoint(p),
                transform.TransformPoint(a), transform.TransformPoint(b), transform.TransformPoint(c));
            AssertSame(before, after);
            Assert.AreEqual(ExactPointContainment.Boundary, after.Containment);
        }

        [Test]
        public void OutsidePoint_RemainsOutsideUnderInvertibleTransform()
        {
            ExactVector3 a = P(0,0,0), b = P(6,0,0), c = P(0,6,0), p = P(8,8,0);
            ExactAffineTransform3 transform = T(1,2,0, 0,1,1, 0,0,2, 3,-4,8);
            ExactBarycentricCoordinates before = Compute(p,a,b,c);
            ExactBarycentricCoordinates after = Compute(transform.TransformPoint(p),
                transform.TransformPoint(a), transform.TransformPoint(b), transform.TransformPoint(c));
            AssertSame(before, after);
            Assert.AreEqual(ExactPointContainment.Outside, after.Containment);
        }

        [Test]
        public void Inverse_RoundTripsPointExactly()
        {
            ExactAffineTransform3 transform = T(2,1,0, 0,3,1, 1,0,2, 7,-5,11);
            ExactAffineTransform3 inverse;
            Assert.IsTrue(ExactAffineTransform3Inversion.TryInvert(transform, out inverse));
            ExactVector3 point = new ExactVector3(Q(2,3), Q(-5,7), Q(11,4));
            Assert.IsTrue(inverse.TransformPoint(transform.TransformPoint(point)).Equals(point));
            Assert.IsTrue(transform.TransformPoint(inverse.TransformPoint(point)).Equals(point));
        }

        [Test]
        public void Inverse_ComposesToIdentityOnBasisAndOrigin()
        {
            ExactAffineTransform3 transform = T(1,2,0, 0,1,3, 2,0,1, 4,-3,8);
            ExactAffineTransform3 inverse;
            Assert.IsTrue(ExactAffineTransform3Inversion.TryInvert(transform, out inverse));
            Assert.IsTrue(inverse.TransformPoint(transform.TransformPoint(P(0,0,0))).Equals(P(0,0,0)));
            Assert.IsTrue(inverse.TransformPoint(transform.TransformPoint(P(1,0,0))).Equals(P(1,0,0)));
            Assert.IsTrue(inverse.TransformPoint(transform.TransformPoint(P(0,1,0))).Equals(P(0,1,0)));
            Assert.IsTrue(inverse.TransformPoint(transform.TransformPoint(P(0,0,1))).Equals(P(0,0,1)));
        }

        [Test]
        public void SingularTransform_IsRejectedForInversion()
        {
            ExactAffineTransform3 singular = T(1,2,3, 2,4,6, 0,1,1, 9,8,7);
            Assert.AreEqual(Q(0), singular.Determinant);
            ExactAffineTransform3 inverse;
            Assert.IsFalse(ExactAffineTransform3Inversion.TryInvert(singular, out inverse));
            Assert.IsTrue(inverse.TransformPoint(P(3,4,5)).Equals(P(3,4,5)));
        }

        [Test]
        public void NearSingularButNonZeroDeterminant_IsNotRejected()
        {
            ExactAffineTransform3 transform = new ExactAffineTransform3(
                Q(1), Q(0), Q(0),
                Q(0), Q(1), Q(0),
                Q(0), Q(0), new ExactRational(BigInteger.One, BigInteger.Pow(new BigInteger(10), 80)),
                P(0,0,0));
            Assert.IsFalse(transform.Determinant.IsZero);
            ExactAffineTransform3 inverse;
            Assert.IsTrue(ExactAffineTransform3Inversion.TryInvert(transform, out inverse));
            Assert.AreEqual(Q(1), inverse.M22 * transform.M22);
        }

        private static void VerifyInvariant(ExactAffineTransform3 transform)
        {
            Assert.IsFalse(transform.Determinant.IsZero, "The invariance test requires an invertible affine map.");
            ExactVector3 a = P(0,0,0), b = P(6,0,0), c = P(0,6,0), p = P(2,2,0);
            ExactBarycentricCoordinates before = Compute(p,a,b,c);
            ExactBarycentricCoordinates after = Compute(transform.TransformPoint(p),
                transform.TransformPoint(a), transform.TransformPoint(b), transform.TransformPoint(c));
            AssertSame(before, after);
            Assert.AreEqual(before.Containment, after.Containment);
        }
    }
}
