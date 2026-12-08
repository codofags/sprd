using System.Collections.Generic;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM3SurfaceArrangementFragmentAdjacencyTests
    {
        private static ExactRational R(long n) { return new ExactRational(n); }
        private static ExactVector2 P(long x, long y) { return new ExactVector2(R(x), R(y)); }
        private static List<ExactVector2> SquareCcw()
        { return new List<ExactVector2> { P(0, 0), P(4, 0), P(4, 4), P(0, 4) }; }

        [Test]
        public void OneBoundaryToBoundaryConstraint_SplitsSquareIntoTwoFragments()
        {
            var constraints = new List<ExactSurfaceConstraint> { new ExactSurfaceConstraint(P(0, 0), P(4, 4), 17) };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(42, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(2, result.Fragments.Count);
            Assert.AreEqual(42, result.Fragments[0].SourceFaceId);
            Assert.AreEqual(2, result.Adjacency.FragmentCount);
            Assert.AreEqual(1, result.Adjacency.Links.Count);
            Assert.IsTrue(result.Adjacency.AreAdjacent(0, 1));
        }

        [Test]
        public void TwoCrossingConstraints_CreateFourFragmentsAndFourAdjacencyLinks()
        {
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 2), P(4, 2), 1),
                new ExactSurfaceConstraint(P(2, 0), P(2, 4), 2)
            };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(7, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(4, result.Fragments.Count);
            Assert.AreEqual(4, result.Adjacency.Links.Count);
            Assert.AreEqual(4, result.Adjacency.FragmentCount);
        }

        [Test]
        public void ClockwiseSourceBoundary_PreservesFragmentOrientation()
        {
            var boundary = new List<ExactVector2> { P(0, 0), P(0, 4), P(4, 4), P(4, 0) };
            var constraints = new List<ExactSurfaceConstraint> { new ExactSurfaceConstraint(P(0, 2), P(4, 2), 3) };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(9, boundary, constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(2, result.Fragments.Count);
            for (int i = 0; i < result.Fragments.Count; i++)
                Assert.AreEqual(-1, result.Fragments[i].OrientationSign);
        }

        [Test]
        public void InteriorEndedConstraint_IsExplicitlyRejected()
        {
            var constraints = new List<ExactSurfaceConstraint> { new ExactSurfaceConstraint(P(1, 1), P(4, 4), 8) };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(1, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.UnsupportedConstraint, result.Status);
            Assert.IsNotNull(result.Diagnostic);
        }

        [Test]
        public void SelfIntersectingSourceBoundary_IsRejected()
        {
            var bow = new List<ExactVector2> { P(0, 0), P(4, 4), P(0, 4), P(4, 0) };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(1, bow, new List<ExactSurfaceConstraint>());
            Assert.AreEqual(ExactSurfaceArrangementStatus.NonSimpleBoundary, result.Status);
        }

        [Test]
        public void NoConstraints_ReturnsSingleFragmentWithoutAdjacency()
        {
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(5, SquareCcw(), new List<ExactSurfaceConstraint>());
            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void CoincidentConstraints_AreCoalescedWithoutDuplicateAdjacency()
        {
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 2), P(4, 2), 11),
                new ExactSurfaceConstraint(P(4, 2), P(0, 2), 12)
            };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(2, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(2, result.Fragments.Count);
            Assert.AreEqual(1, result.Adjacency.Links.Count);
        }


        [Test]
        public void InteriorJunctionConnectedToThreeBoundaryPoints_CreatesThreeFragments()
        {
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 2), P(2, 2), 31),
                new ExactSurfaceConstraint(P(2, 2), P(4, 2), 32),
                new ExactSurfaceConstraint(P(2, 2), P(2, 4), 33)
            };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(12, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(3, result.Fragments.Count);
            Assert.AreEqual(3, result.Adjacency.FragmentCount);
            Assert.AreEqual(3, result.Adjacency.Links.Count);
        }

        [Test]
        public void BoundaryToInteriorDanglingConstraint_IsRejectedExplicitly()
        {
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 2), P(2, 2), 41)
            };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(13, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.UnsupportedConstraint, result.Status);
            StringAssert.Contains("degree-1", result.Diagnostic);
        }

        [Test]
        public void IsolatedInternalConstraintLoop_IsRejectedExplicitly()
        {
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(1, 1), P(3, 1), 51),
                new ExactSurfaceConstraint(P(3, 1), P(2, 3), 52),
                new ExactSurfaceConstraint(P(2, 3), P(1, 1), 53)
            };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(14, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.UnsupportedConstraint, result.Status);
            StringAssert.Contains("two distinct", result.Diagnostic);
        }

        [Test]
        public void ConstraintEndpointOutsideSourceFace_IsRejected()
        {
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 2), P(5, 2), 61)
            };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(15, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.UnsupportedConstraint, result.Status);
            StringAssert.Contains("outside", result.Diagnostic);
        }

        [Test]
        public void BoundaryConstraintEndpointMayLieInsideBoundaryEdge()
        {
            var constraints = new List<ExactSurfaceConstraint> { new ExactSurfaceConstraint(P(2, 0), P(2, 4), 21) };
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(4, SquareCcw(), constraints);
            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(2, result.Fragments.Count);
        }
    }
}
