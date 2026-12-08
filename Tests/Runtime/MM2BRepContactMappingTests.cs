using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public class MM2BRepContactMappingTests
    {
        private static ExactRational R(long n, long d = 1)
        { return new ExactRational(new BigInteger(n), new BigInteger(d)); }
        private static ExactVector3 P(long x, long y, long z = 0)
        { return new ExactVector3(R(x), R(y), R(z)); }

        private static HalfEdgeMesh BuildQuad(out TopologyId faceId)
        {
            HalfEdgeMesh mesh;
            TopologyValidationReport report;
            string error;
            bool ok = HalfEdgeMeshBuilder.FromPolygons(
                new List<KernelVector3> {
                    new KernelVector3(0,0,0), new KernelVector3(4,0,0),
                    new KernelVector3(4,4,0), new KernelVector3(0,4,0)
                }, new List<HalfEdgeFaceInput> { new HalfEdgeFaceInput(new[] { 0,1,2,3 }) },
                out mesh, out report, out error);
            Assert.IsTrue(ok, error);
            faceId = mesh.GetFace(0).Id;
            return mesh;
        }

        private static ExactIntersectionProvenance Provenance(ExactVector3 p, int meshId, int triId)
        {
            ExactPointProvenance a, b;
            ExactVector3 a0 = P(-100,-100, (long)p.Z.ToDouble()), a1 = P(100,-100, (long)p.Z.ToDouble()), a2 = P(0,100, (long)p.Z.ToDouble());
            ExactVector3 b0 = P(-100,-100, (long)p.Z.ToDouble()), b1 = P(100,-100, (long)p.Z.ToDouble()), b2 = P(0,100, (long)p.Z.ToDouble());
            Assert.IsTrue(ExactPointProvenance.TryCreateTriangle(p, a0, a1, a2, meshId, triId, out a));
            Assert.IsTrue(ExactPointProvenance.TryCreateTriangle(p, b0, b1, b2, meshId + 1, triId + 100, out b));
            ExactIntersectionProvenance result;
            Assert.IsTrue(ExactIntersectionProvenance.TryCreate(p, a, b, out result));
            return result;
        }

        private static ExactContactChain Chain(HalfEdgeMesh mesh, TopologyId faceId, ExactVector3 a, ExactVector3 b)
        {
            var witness = new ExactContactSegmentWitness(new ExactSegment3(a,b), faceId,
                new TopologyId(9000), 1, 2, Provenance(new ExactSegment3(a,b).Start, 1, 1),
                Provenance(new ExactSegment3(a,b).End, 1, 2));
            IReadOnlyList<ExactContactChain> chains = ExactContactChainBuilder.Build(new[] { witness });
            Assert.AreEqual(1, chains.Count);
            return chains[0];
        }

        [Test]
        public void PointAtAuthoredVertex_MapsToVertexTopologyId()
        {
            TopologyId face;
            HalfEdgeMesh mesh = BuildQuad(out face);
            ExactContactChain chain = Chain(mesh, face, P(0,0), P(2,0));
            BRepContactChainMapping mapped = BRepContactChainMapper.Map(chain, mesh, ExactAffineTransform3.Identity, true);
            Assert.AreEqual(BRepContactFeature.Vertex, mapped.Nodes[0].Feature);
            Assert.AreEqual(BRepContactMappingStatus.Mapped, mapped.Nodes[0].Status);
            Assert.AreEqual(mesh.GetFaceVertexIds(0)[0], mapped.Nodes[0].VertexIds[0]);
        }

        [Test]
        public void PointInAuthoredEdge_MapsToEdgeTopologyId()
        {
            TopologyId face;
            HalfEdgeMesh mesh = BuildQuad(out face);
            ExactContactChain chain = Chain(mesh, face, P(1,0), P(3,0));
            BRepContactChainMapping mapped = BRepContactChainMapper.Map(chain, mesh, ExactAffineTransform3.Identity, true);
            Assert.AreEqual(BRepContactFeature.Edge, mapped.Nodes[0].Feature);
            Assert.AreEqual(BRepContactMappingStatus.Mapped, mapped.Nodes[0].Status);
            Assert.AreEqual(mesh.GetFaceEdges(0)[0], mapped.Nodes[0].EdgeIds[0]);
            Assert.AreEqual(BRepContactMappingStatus.Mapped, mapped.Segments[0].Status);
            Assert.AreEqual(mesh.GetFaceEdges(0)[0], mapped.Segments[0].EdgeIds[0]);
        }

        [Test]
        public void PointInFaceInterior_IsNotInventedAsBRepEdge()
        {
            TopologyId face;
            HalfEdgeMesh mesh = BuildQuad(out face);
            ExactContactChain chain = Chain(mesh, face, P(1,1), P(2,1));
            BRepContactChainMapping mapped = BRepContactChainMapper.Map(chain, mesh, ExactAffineTransform3.Identity, true);
            Assert.AreEqual(BRepContactFeature.FaceInterior, mapped.Nodes[0].Feature);
            Assert.AreEqual(BRepContactMappingStatus.Mapped, mapped.Nodes[0].Status);
            Assert.AreEqual(BRepContactMappingStatus.NotOnBRepEdge, mapped.Segments[0].Status);
            Assert.AreEqual(0, mapped.Segments[0].EdgeIds.Count);
        }

        [Test]
        public void PointInFaceInterior_WithVerticalProjectedEdges_DoesNotDivideByZero()
        {
            TopologyId face;
            HalfEdgeMesh mesh = BuildQuad(out face);
            // The quad has vertical left/right edges in the XY projection. This is a
            // regression case for ray casting: bx-ax is zero on those edges, but
            // the correct intersection formula divides by the non-zero by-ay.
            ExactContactChain chain = Chain(mesh, face, P(2,2), P(3,2));
            BRepContactChainMapping mapped = BRepContactChainMapper.Map(
                chain, mesh, ExactAffineTransform3.Identity, true);
            Assert.AreEqual(BRepContactFeature.FaceInterior, mapped.Nodes[0].Feature);
            Assert.AreEqual(BRepContactMappingStatus.Mapped, mapped.Nodes[0].Status);
            Assert.AreEqual(BRepContactMappingStatus.NotOnBRepEdge, mapped.Segments[0].Status);
        }

        [Test]
        public void PointOutsideSourceFace_IsNotMapped()
        {
            TopologyId face;
            HalfEdgeMesh mesh = BuildQuad(out face);
            ExactContactChain chain = Chain(mesh, face, P(5,1), P(6,1));
            BRepContactChainMapping mapped = BRepContactChainMapper.Map(chain, mesh, ExactAffineTransform3.Identity, true);
            Assert.AreEqual(BRepContactFeature.NotOnFace, mapped.Nodes[0].Feature);
            Assert.AreEqual(BRepContactMappingStatus.NotOnFace, mapped.Nodes[0].Status);
        }

        [Test]
        public void ExactAffineTransform_IsAppliedBeforeTopologyClassification()
        {
            TopologyId face;
            HalfEdgeMesh mesh = BuildQuad(out face);
            ExactAffineTransform3 translated = new ExactAffineTransform3(
                R(1),R(0),R(0), R(0),R(1),R(0), R(0),R(0),R(1),
                new ExactVector3(R(10),R(-2),R(5)));
            ExactContactChain translatedChain = Chain(mesh, face,
                new ExactVector3(R(11),R(-2),R(5)), new ExactVector3(R(13),R(-2),R(5)));
            BRepContactChainMapping mapped = BRepContactChainMapper.Map(translatedChain, mesh, translated, true);
            Assert.AreEqual(BRepContactFeature.Edge, mapped.Nodes[0].Feature);
            Assert.AreEqual(BRepContactMappingStatus.Mapped, mapped.Segments[0].Status);
        }

        [Test]
        public void InvalidFaceId_IsRejectedRatherThanGuessed()
        {
            TopologyId face;
            HalfEdgeMesh mesh = BuildQuad(out face);
            ExactContactChain chain = Chain(mesh, face, P(1,0), P(3,0));
            Assert.Throws<System.ArgumentException>(() => BRepContactChainMapper.Map(
                chain, mesh, ExactAffineTransform3.Identity, false));
        }
    }
}
