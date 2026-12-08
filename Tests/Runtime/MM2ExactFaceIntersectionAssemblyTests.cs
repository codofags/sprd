using System;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM2ExactFaceIntersectionAssemblyTests
    {
        private static ExactVector3 P(long x,long y,long z) { return new ExactVector3(new ExactRational(x),new ExactRational(y),new ExactRational(z)); }
        private static ExactTrianglePairWitness W(int ta, int tb, ExactVector3 a0,ExactVector3 a1,ExactVector3 a2,
            ExactVector3 b0,ExactVector3 b1,ExactVector3 b2)
        { return new ExactTrianglePairWitness(new TopologyId(10),new TopologyId(20),ta,tb,a0,a1,a2,b0,b1,b2); }

        [Test]
        public void NullWitnessCollection_IsRejected()
        { Assert.Throws<ArgumentNullException>(()=>ExactFaceIntersectionAssembler.Assemble(null)); }

        [Test]
        public void NullWitnessEntry_IsRejected()
        { Assert.Throws<ArgumentException>(()=>ExactFaceIntersectionAssembler.Assemble(new ExactTrianglePairWitness[]{null})); }

        [Test]
        public void EmptyTrianglePair_DoesNotCreateFaceIntersection()
        {
            var w=W(0,0,P(0,0,0),P(1,0,0),P(0,1,0),P(0,0,2),P(1,0,2),P(0,1,2));
            Assert.AreEqual(0,ExactFaceIntersectionAssembler.Assemble(new[]{w}).Count);
        }

        [Test]
        public void CoincidentTriangles_AreRetainedAsAreaPatch()
        {
            var a=P(0,0,0); var b=P(4,0,0); var c=P(0,4,0);
            var result=ExactFaceIntersectionAssembler.Assemble(new[]{W(2,7,a,b,c,a,b,c)});
            Assert.AreEqual(1,result.Count); Assert.AreEqual(new TopologyId(10),result[0].FaceIdA);
            Assert.AreEqual(new TopologyId(20),result[0].FaceIdB); Assert.IsTrue(result[0].HasArea);
            Assert.AreEqual(1,result[0].AreaPatches.Count); Assert.AreEqual(3,result[0].AreaPatches[0].Vertices.Count);
            Assert.AreEqual(7,result[0].AreaPatches[0].TriangleIdB);
        }

        [Test]
        public void AreaPatch_PreservesPerVertexTriangleProvenance()
        {
            var a=P(0,0,0); var b=P(4,0,0); var c=P(0,4,0);
            var result=ExactFaceIntersectionAssembler.Assemble(new[]{W(3,8,a,b,c,a,b,c)});
            var patch=result[0].AreaPatches[0];
            Assert.AreEqual(patch.Vertices.Count,patch.VertexProvenance.Count);
            for(int i=0;i<patch.Vertices.Count;i++) Assert.AreEqual(patch.Vertices[i],patch.VertexProvenance[i].Point.Position);
        }

        [Test]
        public void SeparateFacePairs_RemainSeparateAndSorted()
        {
            var a=P(0,0,0); var b=P(4,0,0); var c=P(0,4,0);
            var x=new ExactTrianglePairWitness(new TopologyId(30),new TopologyId(40),0,0,a,b,c,a,b,c);
            var y=new ExactTrianglePairWitness(new TopologyId(10),new TopologyId(20),0,0,a,b,c,a,b,c);
            var result=ExactFaceIntersectionAssembler.Assemble(new[]{x,y});
            Assert.AreEqual(2,result.Count); Assert.AreEqual(new TopologyId(10),result[0].FaceIdA);
            Assert.AreEqual(new TopologyId(30),result[1].FaceIdA);
        }

        [Test]
        public void DuplicateExactPoint_IsStoredOnce()
        {
            var a=P(0,0,0); var b=P(2,0,0); var c=P(0,2,0);
            var d=P(2,0,0); var e=P(3,0,0); var f=P(2,1,0);
            var result=ExactFaceIntersectionAssembler.Assemble(new[]{W(0,0,a,b,c,b,e,f)});
            Assert.AreEqual(1,result.Count); Assert.AreEqual(1,result[0].IsolatedPoints.Count);
            Assert.AreEqual(b,result[0].IsolatedPoints[0]);
        }

        [Test]
        public void AreaAndPointKinds_AreNotCollapsedIntoOneClassification()
        {
            var a=P(0,0,0); var b=P(4,0,0); var c=P(0,4,0);
            var result=ExactFaceIntersectionAssembler.Assemble(new[]{W(0,0,a,b,c,a,b,c)});
            Assert.IsTrue(result[0].HasArea); Assert.AreEqual(0,result[0].IsolatedPoints.Count);
            Assert.AreEqual(0,result[0].Chains.Count);
        }
    }
}
