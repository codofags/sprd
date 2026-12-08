using NUnit.Framework;
using System.Numerics;

namespace SporeShipCreator.Tests
{
    public class MM2ExactSegmentParameterTests
    {
        private static ExactRational R(long n, long d = 1)
        { return new ExactRational(new BigInteger(n), new BigInteger(d)); }
        private static ExactVector3 P(long x, long y, long z)
        { return new ExactVector3(R(x), R(y), R(z)); }
        private static ExactVector3 P(ExactRational x, ExactRational y, ExactRational z)
        { return new ExactVector3(x, y, z); }

        [Test] public void StartEndpoint_HasZeroParameter()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.OnSegment, ExactSegmentParameter.Classify(P(2, 3, 4), P(2, 3, 4), P(8, 9, 10), out t));
            Assert.AreEqual(R(0), t);
        }

        [Test] public void EndEndpoint_HasOneParameter()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.OnSegment, ExactSegmentParameter.Classify(P(8, 9, 10), P(2, 3, 4), P(8, 9, 10), out t));
            Assert.AreEqual(R(1), t);
        }

        [Test] public void InteriorPoint_ReturnsExactHalf()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.OnSegment, ExactSegmentParameter.Classify(P(5, 6, 7), P(2, 3, 4), P(8, 9, 10), out t));
            Assert.AreEqual(R(1, 2), t);
        }

        [Test] public void RationalThird_IsNotRounded()
        {
            ExactRational t;
            var a = P(0, 0, 0); var b = P(3, 6, 9); var p = P(1, 2, 3);
            Assert.AreEqual(ExactSegmentParameterStatus.OnSegment, ExactSegmentParameter.Classify(p, a, b, out t));
            Assert.AreEqual(R(1, 3), t);
        }

        [Test] public void OutsideBeforeStart_ReturnsNegativeParameter()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.OutsideSegment, ExactSegmentParameter.Classify(P(-1, 0, 0), P(0, 0, 0), P(2, 0, 0), out t));
            Assert.AreEqual(R(-1, 2), t);
        }

        [Test] public void OutsideAfterEnd_ReturnsParameterGreaterThanOne()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.OutsideSegment, ExactSegmentParameter.Classify(P(3, 0, 0), P(0, 0, 0), P(2, 0, 0), out t));
            Assert.AreEqual(R(3, 2), t);
        }

        [Test] public void PointOffSupportingLine_IsRejected()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.NotOnSupportingLine, ExactSegmentParameter.Classify(P(1, 1, 0), P(0, 0, 0), P(2, 0, 0), out t));
        }

        [Test] public void ParameterIsIndependentOfChosenAxis()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.OnSegment, ExactSegmentParameter.Classify(P(2, 4, 6), P(1, 2, 3), P(4, 8, 12), out t));
            Assert.AreEqual(R(1, 3), t);
        }

        [Test] public void ReversingEndpoints_MapsTToOneMinusT()
        {
            ExactRational forward, reverse;
            Assert.AreEqual(ExactSegmentParameterStatus.OnSegment, ExactSegmentParameter.Classify(P(1, 2, 3), P(0, 0, 0), P(3, 6, 9), out forward));
            Assert.AreEqual(ExactSegmentParameterStatus.OnSegment, ExactSegmentParameter.Classify(P(1, 2, 3), P(3, 6, 9), P(0, 0, 0), out reverse));
            Assert.AreEqual(R(1), forward + reverse);
        }

        [Test] public void DegenerateSegmentAtSamePoint_HasDedicatedStatus()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.DegenerateSegmentMatch, ExactSegmentParameter.Classify(P(1, 2, 3), P(1, 2, 3), P(1, 2, 3), out t));
            Assert.AreEqual(R(0), t);
        }

        [Test] public void DegenerateSegmentDifferentPoint_IsRejected()
        {
            ExactRational t;
            Assert.AreEqual(ExactSegmentParameterStatus.DegenerateSegmentMismatch, ExactSegmentParameter.Classify(P(2, 2, 3), P(1, 2, 3), P(1, 2, 3), out t));
        }

        [Test] public void TryGetParameter_OnlyAcceptsClosedSegment()
        {
            ExactRational t;
            Assert.IsTrue(ExactSegmentParameter.TryGetParameter(P(1, 0, 0), P(0, 0, 0), P(2, 0, 0), out t));
            Assert.IsFalse(ExactSegmentParameter.TryGetParameter(P(3, 0, 0), P(0, 0, 0), P(2, 0, 0), out t));
        }
    }
}
