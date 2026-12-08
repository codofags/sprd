using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public class MM2ExactPlanarArrangementTests
    {
        private static ExactRational R(long n, long d = 1) { return new ExactRational(new BigInteger(n), new BigInteger(d)); }
        private static ExactVector2 P(long x, long y) { return new ExactVector2(R(x), R(y)); }
        private static ExactSegment2 S(long ax, long ay, long bx, long by) { return new ExactSegment2(P(ax, ay), P(bx, by)); }

        [Test] public void ProperCrossing_ReturnsExactRationalPointAndParameters()
        {
            var hit = ExactSegment2IntersectionClassifier.Classify(S(0, 0, 3, 3), S(0, 2, 3, 0));
            Assert.AreEqual(ExactSegment2IntersectionKind.Point, hit.Kind);
            Assert.AreEqual(P(6, 6) * R(1, 5), hit.Point);
            Assert.AreEqual(R(2, 5), hit.ParameterA0);
            Assert.AreEqual(R(2, 5), hit.ParameterB0);
        }

        [Test] public void EndpointTouch_IsSinglePoint()
        {
            var hit = ExactSegment2IntersectionClassifier.Classify(S(0, 0, 2, 0), S(2, 0, 2, 3));
            Assert.AreEqual(ExactSegment2IntersectionKind.Point, hit.Kind);
            Assert.AreEqual(P(2, 0), hit.Point);
        }

        [Test] public void ParallelDistinctSegments_DoNotIntersect()
        { Assert.AreEqual(ExactSegment2IntersectionKind.None, ExactSegment2IntersectionClassifier.Classify(S(0,0,3,0), S(0,1,3,1)).Kind); }

        [Test] public void CollinearPartialOverlap_ReturnsCanonicalOverlap()
        {
            var hit = ExactSegment2IntersectionClassifier.Classify(S(0, 0, 8, 0), S(3, 0, 10, 0));
            Assert.AreEqual(ExactSegment2IntersectionKind.OverlapSegment, hit.Kind);
            Assert.AreEqual(new ExactSegment2(P(3,0), P(8,0)), hit.Overlap);
        }

        [Test] public void CollinearEndpointTouch_IsPointNotOverlap()
        { Assert.AreEqual(ExactSegment2IntersectionKind.Point, ExactSegment2IntersectionClassifier.Classify(S(0,0,2,0), S(2,0,5,0)).Kind); }

        [Test] public void CollinearSeparatedSegments_DoNotIntersect()
        { Assert.AreEqual(ExactSegment2IntersectionKind.None, ExactSegment2IntersectionClassifier.Classify(S(0,0,2,0), S(3,0,5,0)).Kind); }

        [Test] public void VerticalSegments_AreHandledWithoutDivisionByZero()
        {
            var hit = ExactSegment2IntersectionClassifier.Classify(S(1,0,1,5), S(0,2,3,2));
            Assert.AreEqual(ExactSegment2IntersectionKind.Point, hit.Kind);
            Assert.AreEqual(P(1,2), hit.Point);
        }

        [Test] public void Arrangement_SplitsProperCrossingIntoFourEdges()
        {
            var arrangement = ExactPlanarArrangementBuilder.Build(new[] { S(0,0,4,4), S(0,4,4,0) });
            Assert.AreEqual(5, arrangement.Vertices.Count);
            Assert.AreEqual(4, arrangement.Edges.Count);
            int center = -1;
            for (int i = 0; i < arrangement.Vertices.Count; i++)
                if (arrangement.Vertices[i].Position.Equals(P(2,2))) center = i;
            Assert.GreaterOrEqual(center, 0);
            Assert.AreEqual(2, arrangement.Vertices[center].SourceSegmentIndices.Count);
        }

        [Test] public void Arrangement_CoalescesCoincidentAtomicEdgesAndPreservesSources()
        {
            var arrangement = ExactPlanarArrangementBuilder.Build(new[] { S(0,0,6,0), S(2,0,4,0) });
            Assert.AreEqual(4, arrangement.Vertices.Count);
            Assert.AreEqual(3, arrangement.Edges.Count);
            int sharedEdges = 0;
            for (int i = 0; i < arrangement.Edges.Count; i++)
                if (arrangement.Edges[i].SourceSegmentIndices.Count == 2) sharedEdges++;
            Assert.AreEqual(1, sharedEdges);
        }

        [Test] public void Arrangement_IsDeterministicAcrossInputOrder()
        {
            var a = ExactPlanarArrangementBuilder.Build(new[] { S(0,0,4,4), S(0,4,4,0), S(2,-1,2,5) });
            var b = ExactPlanarArrangementBuilder.Build(new[] { S(2,-1,2,5), S(0,4,4,0), S(0,0,4,4) });
            Assert.AreEqual(a.Vertices.Count, b.Vertices.Count);
            Assert.AreEqual(a.Edges.Count, b.Edges.Count);
            for (int i = 0; i < a.Vertices.Count; i++) Assert.AreEqual(a.Vertices[i].Position, b.Vertices[i].Position);
            for (int i = 0; i < a.Edges.Count; i++) Assert.AreEqual(a.Edges[i].Segment, b.Edges[i].Segment);
        }

        [Test] public void Projection_RoundTripsObliquePlaneExactly()
        {
            // Plane x + 2y + 3z = 14; drop Z because its normal component is largest.
            ExactVector3 a = new ExactVector3(R(14), R(0), R(0));
            ExactVector3 b = new ExactVector3(R(10), R(2), R(0));
            ExactVector3 c = new ExactVector3(R(11), R(0), R(1));
            ExactCoplanarProjection projection;
            Assert.IsTrue(ExactCoplanarProjection.TryCreate(a, b, c, out projection));
            ExactVector3 p = new ExactVector3(R(9), R(1), R(1));
            ExactVector2 p2;
            Assert.IsTrue(projection.TryProject(p, out p2));
            Assert.AreEqual(p, projection.Unproject(p2));
        }

        [Test] public void Projection_RejectsPointOutsidePlane()
        {
            ExactCoplanarProjection projection;
            Assert.IsTrue(ExactCoplanarProjection.TryCreate(new ExactVector3(R(0),R(0),R(0)), new ExactVector3(R(1),R(0),R(0)), new ExactVector3(R(0),R(1),R(0)), out projection));
            ExactVector2 projected;
            Assert.IsFalse(projection.TryProject(new ExactVector3(R(1),R(1),R(1)), out projected));
        }

        [Test] public void Projection_RejectsDegeneratePlane()
        {
            ExactCoplanarProjection projection;
            Assert.IsFalse(ExactCoplanarProjection.TryCreate(new ExactVector3(R(0),R(0),R(0)), new ExactVector3(R(1),R(1),R(1)), new ExactVector3(R(2),R(2),R(2)), out projection));
            Assert.IsNull(projection);
        }

        [Test] public void DegenerateSegmentConstruction_IsRejected()
        { Assert.Throws<ArgumentException>(() => new ExactSegment2(P(1,1), P(1,1))); }

        [Test] public void NullArrangementInput_IsRejected()
        { Assert.Throws<ArgumentNullException>(() => ExactPlanarArrangementBuilder.Build(null)); }
    }
}
