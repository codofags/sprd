using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    /// <summary>
    /// Independent exact-coordinate tests for the MM2.0.1 triangle intersection audit.
    /// Expected points are authored as rational values, not calculated by the production algorithm.
    /// </summary>
    public sealed class MM2ExactTriangleIntersectionTests
    {
        private static ExactRational R(long numerator, long denominator = 1)
        {
            return new ExactRational(new System.Numerics.BigInteger(numerator), new System.Numerics.BigInteger(denominator));
        }

        private static ExactVector3 P(long x, long y, long z)
        {
            return new ExactVector3(new ExactRational(x), new ExactRational(y), new ExactRational(z));
        }

        private static ExactVector3 P(ExactRational x, ExactRational y, ExactRational z)
        {
            return new ExactVector3(x, y, z);
        }

        private static ExactIntersectionResult Classify(ExactVector3[] a, ExactVector3[] b)
        {
            Assert.AreEqual(3, a.Length);
            Assert.AreEqual(3, b.Length);
            return ExactTriangleIntersection.Classify(a[0], a[1], a[2], b[0], b[1], b[2]);
        }

        private static void AssertKind(ExactIntersectionKind expected, ExactIntersectionResult actual)
        {
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected, actual.Kind);
            Assert.AreEqual(expected == ExactIntersectionKind.Empty, actual.IsEmpty);
        }

        private static void AssertPoints(ExactIntersectionResult actual, params ExactVector3[] expected)
        {
            CollectionAssert.AreEquivalent(expected, actual.Points,
                "The exact intersection point set differs from the independently calculated oracle.");
        }

        private static void AssertSameGeometry(ExactIntersectionResult a, ExactIntersectionResult b)
        {
            Assert.AreEqual(a.Kind, b.Kind);
            CollectionAssert.AreEquivalent(a.Points, b.Points);
        }

        private static ExactVector3[][] Permutations(ExactVector3[] v)
        {
            return new[]
            {
                new[] { v[0], v[1], v[2] },
                new[] { v[0], v[2], v[1] },
                new[] { v[1], v[0], v[2] },
                new[] { v[1], v[2], v[0] },
                new[] { v[2], v[0], v[1] },
                new[] { v[2], v[1], v[0] }
            };
        }

        [Test]
        public void NonCoplanarTriangles_IntersectInExactSegment()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b = { P(1, -1, -1), P(1, 3, -1), P(1, 1, 1) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Segment, result);
            AssertPoints(result, P(1, 0, 0), P(1, 2, 0));
        }

        [Test]
        public void NonCoplanarTriangles_TouchAtOneExactPoint()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b = { P(1, -1, -1), P(1, 1, -1), P(1, 0, 0) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Point, result);
            AssertPoints(result, P(1, 0, 0));
        }

        [Test]
        public void NonCoplanarTriangles_SeparatedIntervalsAreEmpty()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b = { P(1, 5, -1), P(1, 7, -1), P(1, 6, 1) };
            AssertKind(ExactIntersectionKind.Empty, Classify(a, b));
        }

        [Test]
        public void CoplanarTriangle_ContainedTriangleReturnsContainedArea()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b = { P(1, 1, 0), P(3, 1, 0), P(1, 3, 0) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Area, result);
            AssertPoints(result, b);
        }

        [Test]
        public void CoplanarTriangles_TouchAlongOneFullEdge()
        {
            ExactVector3[] a = { P(0, 0, 0), P(2, 0, 0), P(0, 2, 0) };
            ExactVector3[] b = { P(2, 0, 0), P(0, 0, 0), P(2, -2, 0) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Segment, result);
            AssertPoints(result, P(0, 0, 0), P(2, 0, 0));
        }

        [Test]
        public void CoplanarTriangles_TouchAtOneVertex()
        {
            ExactVector3[] a = { P(0, 0, 0), P(2, 0, 0), P(0, 2, 0) };
            ExactVector3[] b = { P(0, 0, 0), P(-2, 0, 0), P(0, -2, 0) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Point, result);
            AssertPoints(result, P(0, 0, 0));
        }

        [Test]
        public void CoplanarTriangles_PartialAreaOverlapHasExactClippingVertices()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b = { P(2, -1, 0), P(5, 2, 0), P(2, 3, 0) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Area, result);
            AssertPoints(result, P(2, 0, 0), P(3, 0, 0), P(R(7, 2), R(1, 2), R(0)), P(2, 2, 0));
        }

        [Test]
        public void IdenticalTriangle_WithDifferentVertexOrderReturnsCoincident()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b = { P(0, 4, 0), P(0, 0, 0), P(4, 0, 0) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Coincident, result);
            AssertPoints(result, a);
        }

        [Test]
        public void DegenerateSegmentTriangle_OverlappingIntervalIsExactSegment()
        {
            ExactVector3[] triangle = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] degenerate = { P(-1, 1, 0), P(2, 1, 0), P(1, 1, 0) };
            ExactIntersectionResult result = Classify(triangle, degenerate);

            AssertKind(ExactIntersectionKind.Segment, result);
            AssertPoints(result, P(0, 1, 0), P(2, 1, 0));
        }

        [Test]
        public void DegeneratePointTriangle_ContainedPointReturnsPoint()
        {
            ExactVector3[] triangle = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3 point = P(1, 1, 0);
            ExactVector3[] degenerate = { point, point, point };
            ExactIntersectionResult result = Classify(triangle, degenerate);

            AssertKind(ExactIntersectionKind.Point, result);
            AssertPoints(result, point);
        }

        [Test]
        public void DegeneratePointTriangle_OutsidePointReturnsEmpty()
        {
            ExactVector3[] triangle = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3 point = P(5, 1, 0);
            ExactVector3[] degenerate = { point, point, point };
            AssertKind(ExactIntersectionKind.Empty, Classify(triangle, degenerate));
        }

        [Test]
        public void DegenerateSegmentTriangle_DisjointCollinearSegmentReturnsEmpty()
        {
            ExactVector3[] triangle = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] degenerate = { P(5, 1, 0), P(7, 1, 0), P(6, 1, 0) };
            AssertKind(ExactIntersectionKind.Empty, Classify(triangle, degenerate));
        }

        [Test]
        public void ParallelDistinctPlanes_AreNotTreatedAsCoplanar()
        {
            ExactRational epsilon = ExactRational.FromSingle(float.Epsilon);
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b =
            {
                P(new ExactRational(0), new ExactRational(0), epsilon),
                P(new ExactRational(4), new ExactRational(0), epsilon),
                P(new ExactRational(0), new ExactRational(4), epsilon)
            };
            AssertKind(ExactIntersectionKind.Empty, Classify(a, b));
        }

        [Test]
        public void NonCoplanarIntersection_PreservesHalfIntegerCoordinateExactly()
        {
            ExactVector3[] a = { P(0, 0, 0), P(3, 0, 0), P(0, 3, 0) };
            ExactVector3[] b = { P(1, -1, -1), P(1, 2, -1), P(1, 1, 1) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Segment, result);
            AssertPoints(result,
                P(1, 0, 0),
                P(R(1), R(3, 2), R(0)));
        }

        [Test]
        public void SegmentSegment_CollinearPartialOverlapReturnsExactSegment()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(2, 0, 0) };
            ExactVector3[] b = { P(1, 0, 0), P(5, 0, 0), P(3, 0, 0) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Segment, result);
            AssertPoints(result, P(1, 0, 0), P(4, 0, 0));
        }

        [Test]
        public void SegmentSegment_NonParallelCrossingReturnsPoint()
        {
            ExactVector3[] a = { P(0, 0, 0), P(2, 0, 0), P(1, 0, 0) };
            ExactVector3[] b = { P(1, -1, 0), P(1, 1, 0), P(1, 0, 0) };
            ExactIntersectionResult result = Classify(a, b);

            AssertKind(ExactIntersectionKind.Point, result);
            AssertPoints(result, P(1, 0, 0));
        }

        [Test]
        public void SegmentSegment_SkewSegmentsReturnEmpty()
        {
            ExactVector3[] a = { P(0, 0, 0), P(2, 0, 0), P(1, 0, 0) };
            ExactVector3[] b = { P(0, 1, 1), P(0, 3, 1), P(0, 2, 1) };
            AssertKind(ExactIntersectionKind.Empty, Classify(a, b));
        }

        [Test]
        public void SegmentSegment_CollinearDisjointSegmentsReturnEmpty()
        {
            ExactVector3[] a = { P(0, 0, 0), P(1, 0, 0), P(1, 0, 0) };
            ExactVector3[] b = { P(2, 0, 0), P(3, 0, 0), P(3, 0, 0) };
            AssertKind(ExactIntersectionKind.Empty, Classify(a, b));
        }

        [Test]
        public void PointAndSegment_EndpointTouchReturnsPoint()
        {
            ExactVector3[] point = { P(2, 0, 0), P(2, 0, 0), P(2, 0, 0) };
            ExactVector3[] segment = { P(0, 0, 0), P(2, 0, 0), P(1, 0, 0) };
            ExactIntersectionResult result = Classify(point, segment);
            AssertKind(ExactIntersectionKind.Point, result);
            AssertPoints(result, P(2, 0, 0));
        }

        [Test]
        public void PointAndSegment_OutsideSegmentReturnsEmpty()
        {
            ExactVector3[] point = { P(3, 0, 0), P(3, 0, 0), P(3, 0, 0) };
            ExactVector3[] segment = { P(0, 0, 0), P(2, 0, 0), P(1, 0, 0) };
            AssertKind(ExactIntersectionKind.Empty, Classify(point, segment));
        }

        [Test]
        public void PointAndTriangle_OffPlaneReturnsEmpty()
        {
            ExactVector3[] triangle = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3 point = P(1, 1, 1);
            ExactVector3[] degenerate = { point, point, point };
            AssertKind(ExactIntersectionKind.Empty, Classify(triangle, degenerate));
        }

        [Test]
        public void TriangleIntersection_IsSymmetricUnderOperandSwap()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b = { P(1, -1, -1), P(1, 3, -1), P(1, 1, 1) };
            AssertSameGeometry(Classify(a, b), Classify(b, a));
        }

        [Test]
        public void CoplanarIntersection_IsInvariantUnderAllVertexPermutations()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactVector3[] b = { P(2, -1, 0), P(5, 2, 0), P(2, 3, 0) };
            ExactIntersectionResult expected = Classify(a, b);
            ExactVector3[][] permutationsA = Permutations(a);
            ExactVector3[][] permutationsB = Permutations(b);

            for (int i = 0; i < permutationsA.Length; i++)
                for (int j = 0; j < permutationsB.Length; j++)
                    AssertSameGeometry(expected, Classify(permutationsA[i], permutationsB[j]));
        }

        [Test]
        public void IdenticalTriangle_RemainsCoincidentUnderAllVertexPermutations()
        {
            ExactVector3[] a = { P(0, 0, 0), P(4, 0, 0), P(0, 4, 0) };
            ExactIntersectionResult expected = Classify(a, a);
            ExactVector3[][] permutations = Permutations(a);

            for (int i = 0; i < permutations.Length; i++)
                AssertSameGeometry(expected, Classify(a, permutations[i]));
        }

        [Test]
        public void ExactOrientPredicates_ReturnExpectedSigns()
        {
            Assert.AreEqual(1, ExactTriangleIntersection.Orient2D(
                new ExactVector2(new ExactRational(0), new ExactRational(0)),
                new ExactVector2(new ExactRational(1), new ExactRational(0)),
                new ExactVector2(new ExactRational(0), new ExactRational(1))));
            Assert.AreEqual(-1, ExactTriangleIntersection.Orient2D(
                new ExactVector2(new ExactRational(0), new ExactRational(0)),
                new ExactVector2(new ExactRational(0), new ExactRational(1)),
                new ExactVector2(new ExactRational(1), new ExactRational(0))));
            Assert.AreEqual(1, ExactTriangleIntersection.Orient3D(
                P(0, 0, 0), P(1, 0, 0), P(0, 1, 0), P(0, 0, 1)));
            Assert.AreEqual(-1, ExactTriangleIntersection.Orient3D(
                P(0, 0, 0), P(0, 1, 0), P(1, 0, 0), P(0, 0, 1)));
            Assert.AreEqual(0, ExactTriangleIntersection.Orient3D(
                P(0, 0, 0), P(1, 0, 0), P(0, 1, 0), P(2, 2, 0)));
        }

        [Test]
        public void KernelInput_RejectsNaNAndInfinity()
        {
            KernelVector3 a0 = new KernelVector3(0f, 0f, 0f);
            KernelVector3 a1 = new KernelVector3(1f, 0f, 0f);
            KernelVector3 a2 = new KernelVector3(0f, 1f, 0f);
            KernelVector3 b0 = new KernelVector3(float.NaN, 0f, 0f);
            KernelVector3 b1 = new KernelVector3(1f, 0f, 0f);
            KernelVector3 b2 = new KernelVector3(0f, 1f, 0f);
            Assert.Throws<ArgumentException>(() => ExactTriangleIntersection.Classify(a0, a1, a2, b0, b1, b2));

            b0 = new KernelVector3(float.PositiveInfinity, 0f, 0f);
            KernelVector3 invalid = b0;
            Assert.Throws<ArgumentException>(() => ExactTriangleIntersection.Classify(a0, a1, a2, invalid, b1, b2));
        }

        [Test]
        public void KernelInput_UsesExactBinary32CoordinatesAtLargeMagnitude()
        {
            const float origin = 16777216f; // 2^24; adjacent binary32 values are spaced by 2.
            KernelVector3 a0 = new KernelVector3(origin, 0f, 0f);
            KernelVector3 a1 = new KernelVector3(origin + 4f, 0f, 0f);
            KernelVector3 a2 = new KernelVector3(origin, 4f, 0f);
            KernelVector3 b0 = new KernelVector3(origin + 2f, -1f, -1f);
            KernelVector3 b1 = new KernelVector3(origin + 2f, 3f, -1f);
            KernelVector3 b2 = new KernelVector3(origin + 2f, 1f, 1f);

            ExactIntersectionResult result = ExactTriangleIntersection.Classify(a0, a1, a2, b0, b1, b2);
            AssertKind(ExactIntersectionKind.Segment, result);
            AssertPoints(result, P(16777218, 0, 0), P(16777218, 2, 0));
        }
    }
}
