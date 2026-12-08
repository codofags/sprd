using System;
using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public class MM2ExactContactChainBuilderTests
    {
        private static ExactRational R(long n) { return new ExactRational(new BigInteger(n), BigInteger.One); }
        private static ExactVector3 P(long x,long y=0,long z=0) { return new ExactVector3(R(x),R(y),R(z)); }
        private static ExactIntersectionProvenance Prov(ExactVector3 p, int triA=0, int triB=0)
        {
            ExactVector3 a=P(-100,-100), b=P(100,-100), c=P(0,100);
            ExactPointProvenance pa,pb;
            Assert.IsTrue(ExactPointProvenance.TryCreateTriangle(p,a,b,c,1,triA,out pa));
            Assert.IsTrue(ExactPointProvenance.TryCreateTriangle(p,a,b,c,2,triB,out pb));
            ExactIntersectionProvenance result;
            Assert.IsTrue(ExactIntersectionProvenance.TryCreate(p,pa,pb,out result));
            return result;
        }
        private static ExactContactSegmentWitness W(ExactVector3 a, ExactVector3 b, ulong faceA=10, ulong faceB=20, int ta=0, int tb=0)
        {
            var s=new ExactSegment3(a,b);
            return new ExactContactSegmentWitness(s,new TopologyId(faceA),new TopologyId(faceB),ta,tb,Prov(s.Start,ta,tb),Prov(s.End,ta,tb));
        }

        [Test] public void ConnectedFragments_BuildOneOpenOrderedChain()
        {
            var chains=ExactContactChainBuilder.Build(new[]{W(P(0),P(2)),W(P(2),P(5)),W(P(5),P(8))});
            Assert.AreEqual(1,chains.Count); Assert.AreEqual(ExactContactChainKind.Open,chains[0].Kind);
            Assert.AreEqual(4,chains[0].Vertices.Count); Assert.AreEqual(3,chains[0].Segments.Count);
            Assert.AreEqual(P(0),chains[0].Vertices[0]); Assert.AreEqual(P(8),chains[0].Vertices[3]);
        }
        [Test] public void ClosedSquare_BuildsClosedLoopWithoutDuplicatingStartVertex()
        {
            var chains=ExactContactChainBuilder.Build(new[]{W(P(0,0),P(1,0)),W(P(1,0),P(1,1)),W(P(1,1),P(0,1)),W(P(0,1),P(0,0))});
            Assert.AreEqual(1,chains.Count); Assert.AreEqual(ExactContactChainKind.Closed,chains[0].Kind);
            Assert.AreEqual(4,chains[0].Vertices.Count); Assert.AreEqual(4,chains[0].Segments.Count);
        }
        [Test] public void TBranch_IsReportedAsBranchedNotArbitrarilyLinearized()
        {
            var chains=ExactContactChainBuilder.Build(new[]{W(P(0),P(1)),W(P(1),P(2)),W(P(1),P(1,1))});
            Assert.AreEqual(1,chains.Count); Assert.AreEqual(ExactContactChainKind.Branched,chains[0].Kind);
            Assert.AreEqual(1,chains[0].BranchVertexCount); Assert.AreEqual(3,chains[0].Segments.Count);
        }
        [Test] public void DisconnectedSegments_AreSeparateComponents()
        {
            var chains=ExactContactChainBuilder.Build(new[]{W(P(0),P(1)),W(P(4),P(5))});
            Assert.AreEqual(2,chains.Count);
        }
        [Test] public void DifferentSourceFacePairs_AreNeverJoined()
        {
            var chains=ExactContactChainBuilder.Build(new[]{W(P(0),P(1)),W(P(1),P(2),10,21)});
            Assert.AreEqual(2,chains.Count);
        }
        [Test] public void EndpointProvenance_IsPreservedOnEveryNode()
        {
            var chains=ExactContactChainBuilder.Build(new[]{W(P(0),P(1),10,20,3,4),W(P(1),P(2),10,20,5,6)});
            Assert.AreEqual(chains[0].Vertices.Count, chains[0].NodeProvenance.Count, "Every chain vertex must have a provenance collection.");
            Assert.AreEqual(3, chains[0].NodeProvenance.Count, "Two connected segments have three distinct endpoint nodes.");
            Assert.AreEqual(2,chains[0].NodeProvenance[1].Count, "The shared middle node must retain both independent intersection witnesses.");
        }
        [Test] public void ReversedInput_IsCanonicalAndDeterministic()
        {
            var a=ExactContactChainBuilder.Build(new[]{W(P(0),P(1)),W(P(1),P(2))});
            var b=ExactContactChainBuilder.Build(new[]{W(P(2),P(1)),W(P(1),P(0))});
            Assert.AreEqual(a[0].Kind,b[0].Kind); Assert.AreEqual(a[0].Vertices.Count,b[0].Vertices.Count);
            for(int i=0;i<a[0].Vertices.Count;i++) Assert.AreEqual(a[0].Vertices[i],b[0].Vertices[i]);
        }
        [Test] public void DuplicateSegmentInSameFacePair_IsRejected()
        { Assert.Throws<ArgumentException>(()=>ExactContactChainBuilder.Build(new[]{W(P(0),P(1)),W(P(0),P(1))})); }
        [Test] public void NullCollection_IsRejected()
        { Assert.Throws<ArgumentNullException>(()=>ExactContactChainBuilder.Build(null)); }
        [Test] public void NullWitness_IsRejected()
        { Assert.Throws<ArgumentException>(()=>ExactContactChainBuilder.Build(new ExactContactSegmentWitness[]{null})); }
        [Test] public void EndpointProvenanceMismatch_IsRejected()
        {
            var s=new ExactSegment3(P(0),P(1));
            Assert.Throws<ArgumentException>(()=>new ExactContactSegmentWitness(s,new TopologyId(1),new TopologyId(2),0,0,Prov(P(7)),Prov(P(1))));
        }
        [Test] public void SameGeometricNodeRetainsDistinctTriangleWitnesses()
        {
            var chains=ExactContactChainBuilder.Build(new[]{W(P(0),P(1),10,20,0,0),W(P(1),P(2),10,20,7,9)});
            Assert.AreEqual(2,chains[0].NodeProvenance[1].Count);
        }
    }
}
