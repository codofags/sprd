using System.Collections.Generic;
using NUnit.Framework;
using System.Numerics;

namespace SporeShipCreator.Tests
{
    public class MM2ExactSegmentChainNormalizerTests
    {
        private static ExactRational R(long n, long d = 1) { return new ExactRational(new BigInteger(n), new BigInteger(d)); }
        private static ExactVector3 P(long x, long y = 0, long z = 0) { return new ExactVector3(R(x), R(y), R(z)); }
        private static ExactSegment3 S(long a, long b) { return new ExactSegment3(P(a), P(b)); }

        [Test] public void OverlappingFragments_MergeToMaximalSegment()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new[] { S(0, 5), S(3, 8) });
            Assert.AreEqual(1, r.Segments.Count); Assert.AreEqual(S(0, 8), r.Segments[0]);
        }
        [Test] public void EndpointAdjacentFragments_Merge()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new[] { S(0, 2), S(2, 7) });
            Assert.AreEqual(1, r.Segments.Count); Assert.AreEqual(S(0, 7), r.Segments[0]);
        }
        [Test] public void PositiveGap_IsNeverBridged()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new[] { S(0, 2), S(3, 7) });
            Assert.AreEqual(2, r.Segments.Count);
        }
        [Test] public void DuplicateAndReversedFragments_AreCanonicalized()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new[] { S(5, 0), S(0, 5), S(5, 0) });
            Assert.AreEqual(1, r.Segments.Count); Assert.AreEqual(S(0, 5), r.Segments[0]);
        }
        [Test] public void NonCollinearConnectedSegments_RemainSeparate()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new[] { new ExactSegment3(P(0,0), P(2,0)), new ExactSegment3(P(2,0), P(2,2)) });
            Assert.AreEqual(2, r.Segments.Count);
        }
        [Test] public void ParallelDistinctLines_RemainSeparate()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new[] { new ExactSegment3(P(0,0), P(4,0)), new ExactSegment3(P(0,1), P(4,1)) });
            Assert.AreEqual(2, r.Segments.Count);
        }
        [Test] public void Arbitrary3DCollinearFragments_MergeExactly()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new[] { new ExactSegment3(P(0,0,0), P(6,9,12)), new ExactSegment3(P(2,3,4), P(8,12,16)) });
            Assert.AreEqual(1, r.Segments.Count);
            Assert.AreEqual(new ExactSegment3(P(0,0,0), P(8,12,16)), r.Segments[0]);
        }
        [Test] public void RationalCoordinates_MergeWithoutRounding()
        {
            var a = new ExactVector3(R(0), R(0), R(0));
            var b = new ExactVector3(R(1,2), R(1), R(0));
            var c = new ExactVector3(R(1), R(2), R(0));
            var r = ExactSegmentChainNormalizer.Normalize(new[] { new ExactSegment3(a,b), new ExactSegment3(b,c) });
            Assert.AreEqual(1, r.Segments.Count); Assert.AreEqual(new ExactSegment3(a,c), r.Segments[0]);
        }
        [Test] public void IsolatedPoints_AreDeduplicatedAndSorted()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new ExactSegment3[0], new[] { P(3), P(1), P(3), P(2) });
            Assert.AreEqual(3, r.IsolatedPoints.Count); Assert.AreEqual(P(1), r.IsolatedPoints[0]);
            Assert.AreEqual(P(2), r.IsolatedPoints[1]); Assert.AreEqual(P(3), r.IsolatedPoints[2]);
        }
        [Test] public void PointsCoveredBySegments_AreNotReportedAsIsolated()
        {
            var r = ExactSegmentChainNormalizer.Normalize(new[] { S(0, 5) }, new[] { P(2), P(0), P(8) });
            Assert.AreEqual(1, r.IsolatedPoints.Count); Assert.AreEqual(P(8), r.IsolatedPoints[0]);
        }
        [Test] public void MergeIsIndependentOfInputOrder()
        {
            var first = ExactSegmentChainNormalizer.Normalize(new[] { S(4, 8), S(0, 4), S(2, 6) });
            var second = ExactSegmentChainNormalizer.Normalize(new[] { S(2, 6), S(4, 8), S(0, 4) });
            Assert.AreEqual(first.Segments.Count, second.Segments.Count);
            Assert.AreEqual(first.Segments[0], second.Segments[0]);
        }
        [Test] public void NullSegmentInput_IsRejected()
        { Assert.Throws<System.ArgumentNullException>(() => ExactSegmentChainNormalizer.Normalize(null)); }
        [Test] public void DegenerateSegmentConstruction_IsRejected()
        { Assert.Throws<System.ArgumentException>(() => new ExactSegment3(P(1), P(1))); }
    }
}
