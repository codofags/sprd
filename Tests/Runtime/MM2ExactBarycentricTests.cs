using System.Numerics;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM2ExactBarycentricTests
    {
        private static ExactRational Q(long n, long d = 1)
        {
            return new ExactRational(new BigInteger(n), new BigInteger(d));
        }

        private static ExactVector3 P(long x, long y, long z)
        {
            return new ExactVector3(Q(x), Q(y), Q(z));
        }

        private static void AssertCoords(ExactBarycentricCoordinates actual,
            ExactRational a, ExactRational b, ExactRational c)
        {
            Assert.AreEqual(a, actual.A);
            Assert.AreEqual(b, actual.B);
            Assert.AreEqual(c, actual.C);
            Assert.AreEqual(ExactRational.One, actual.A + actual.B + actual.C);
        }

        [Test]
        public void Vertices_ReturnUnitCoordinates()
        {
            ExactVector3 a = P(0, 0, 0), b = P(4, 0, 0), c = P(0, 4, 0);
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.Success, ExactBarycentricCalculator.TryCompute(a, a, b, c, out q));
            AssertCoords(q, Q(1), Q(0), Q(0));
            Assert.AreEqual(ExactPointContainment.Boundary, q.Containment);
            Assert.AreEqual(ExactBarycentricStatus.Success, ExactBarycentricCalculator.TryCompute(b, a, b, c, out q));
            AssertCoords(q, Q(0), Q(1), Q(0));
            Assert.AreEqual(ExactBarycentricStatus.Success, ExactBarycentricCalculator.TryCompute(c, a, b, c, out q));
            AssertCoords(q, Q(0), Q(0), Q(1));
        }

        [Test]
        public void Centroid_HasExactThirds()
        {
            ExactVector3 a = P(0, 0, 0), b = P(6, 0, 0), c = P(0, 6, 0);
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(P(2, 2, 0), a, b, c, out q));
            AssertCoords(q, Q(1, 3), Q(1, 3), Q(1, 3));
            Assert.AreEqual(ExactPointContainment.Inside, q.Containment);
        }

        [Test]
        public void EdgePoint_HasOneZeroCoordinate()
        {
            ExactVector3 a = P(0, 0, 0), b = P(4, 0, 0), c = P(0, 4, 0);
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(P(2, 0, 0), a, b, c, out q));
            AssertCoords(q, Q(1, 2), Q(1, 2), Q(0));
            Assert.AreEqual(ExactPointContainment.Boundary, q.Containment);
        }

        [Test]
        public void OutsidePointOnPlane_ReturnsCoordinatesAndOutsideClassification()
        {
            ExactVector3 a = P(0, 0, 0), b = P(4, 0, 0), c = P(0, 4, 0);
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(P(4, 4, 0), a, b, c, out q));
            AssertCoords(q, Q(-1), Q(1), Q(1));
            Assert.AreEqual(ExactPointContainment.Outside, q.Containment);
        }

        [Test]
        public void PointOffPlane_IsRejectedAndDoesNotReturnCoordinates()
        {
            ExactVector3 a = P(0, 0, 0), b = P(4, 0, 0), c = P(0, 4, 0);
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.PointOffPlane,
                ExactBarycentricCalculator.TryCompute(P(1, 1, 1), a, b, c, out q));
            Assert.IsFalse(q.IsValid);
        }

        [Test]
        public void DegenerateCollinearTriangle_IsRejected()
        {
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.DegenerateTriangle,
                ExactBarycentricCalculator.TryCompute(P(1, 0, 0), P(0, 0, 0), P(1, 0, 0), P(2, 0, 0), out q));
        }

        [Test]
        public void DegenerateCoincidentTriangle_IsRejected()
        {
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.DegenerateTriangle,
                ExactBarycentricCalculator.TryCompute(P(0, 0, 0), P(0, 0, 0), P(0, 0, 0), P(0, 0, 0), out q));
        }

        [Test]
        public void Reconstruct_RestoresPointExactly()
        {
            ExactVector3 a = P(1, 2, 3), b = P(7, 2, 3), c = P(1, 8, 3), point = P(3, 4, 3);
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(point, a, b, c, out q));
            Assert.AreEqual(point, q.Reconstruct(a, b, c));
        }

        [Test]
        public void VertexPermutation_PermutesCoordinatesButPreservesReconstruction()
        {
            ExactVector3 a = P(0, 0, 0), b = P(6, 0, 0), c = P(0, 6, 0), point = P(1, 2, 0);
            ExactBarycentricCoordinates abc, bca;
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(point, a, b, c, out abc));
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(point, b, c, a, out bca));
            Assert.AreEqual(abc.A, bca.C);
            Assert.AreEqual(abc.B, bca.A);
            Assert.AreEqual(abc.C, bca.B);
            Assert.AreEqual(point, bca.Reconstruct(b, c, a));
        }

        [Test]
        public void ReversedWinding_PreservesGeometricContainment()
        {
            ExactVector3 a = P(0, 0, 0), b = P(4, 0, 0), c = P(0, 4, 0), point = P(1, 1, 0);
            ExactBarycentricCoordinates forward, reverse;
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(point, a, b, c, out forward));
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(point, a, c, b, out reverse));
            Assert.AreEqual(forward.A, reverse.A);
            Assert.AreEqual(forward.B, reverse.C);
            Assert.AreEqual(forward.C, reverse.B);
            Assert.AreEqual(forward.Containment, reverse.Containment);
        }

        [Test]
        public void ExactFractionalCoordinates_AreNotRounded()
        {
            ExactVector3 a = P(0, 0, 0), b = P(3, 0, 0), c = P(0, 3, 0);
            ExactVector3 point = new ExactVector3(Q(1), Q(1), Q(0));
            ExactBarycentricCoordinates q;
            Assert.AreEqual(ExactBarycentricStatus.Success,
                ExactBarycentricCalculator.TryCompute(point, a, b, c, out q));
            AssertCoords(q, Q(1, 3), Q(1, 3), Q(1, 3));
        }
    }
}
