using System.Collections.Generic;
using System.Numerics;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    /// <summary>
    /// Cross-stage acceptance tests for the MM2 exact intersection pipeline.
    /// These tests intentionally exercise the public contracts in sequence rather than
    /// re-testing individual arithmetic helpers.
    /// </summary>
    public sealed class MM2AcceptanceIntegrationTests
    {
        private static ExactRational R(long value) { return new ExactRational(new BigInteger(value), BigInteger.One); }
        private static ExactVector3 P(long x, long y, long z)
        { return new ExactVector3(R(x), R(y), R(z)); }

        private static HalfEdgeMesh BuildSourceTriangle(out TopologyId faceId)
        {
            HalfEdgeMesh mesh;
            TopologyValidationReport report;
            string error;
            bool built = HalfEdgeMeshBuilder.FromPolygons(
                new List<KernelVector3>
                {
                    new KernelVector3(0, 0, 0),
                    new KernelVector3(4, 0, 0),
                    new KernelVector3(0, 4, 0)
                },
                new List<HalfEdgeFaceInput> { new HalfEdgeFaceInput(new[] { 0, 1, 2 }) },
                out mesh, out report, out error);
            Assert.IsTrue(built, error);
            faceId = mesh.GetFace(0).Id;
            return mesh;
        }

        private static ExactTrianglePairWitness CrossingWitness(TopologyId faceA)
        {
            // A is the authored XY triangle. B lies in x=1 and crosses z=0.
            // The exact intersection is the segment (1,0,0) -- (1,3,0),
            // whose endpoints lie on two different authored boundary edges of A.
            return new ExactTrianglePairWitness(
                faceA, new TopologyId(9000), 12, 34,
                P(0, 0, 0), P(4, 0, 0), P(0, 4, 0),
                P(1, -1, -1), P(1, 5, -1), P(1, 1, 1));
        }

        [Test]
        public void TriangleIntersection_FaceAssembly_AndBRepMapping_FormOneExactPipeline()
        {
            TopologyId faceA;
            HalfEdgeMesh source = BuildSourceTriangle(out faceA);
            ExactTrianglePairWitness witness = CrossingWitness(faceA);

            Assert.AreEqual(ExactIntersectionKind.Segment, witness.Intersection.Kind,
                "The fixture must represent a proper segment intersection.");

            IReadOnlyList<ExactFaceIntersection> assembled = ExactFaceIntersectionAssembler.Assemble(new[] { witness });
            Assert.AreEqual(1, assembled.Count);
            Assert.AreEqual(faceA, assembled[0].FaceIdA);
            Assert.AreEqual(new TopologyId(9000), assembled[0].FaceIdB);
            Assert.AreEqual(1, assembled[0].Chains.Count);

            ExactContactChain chain = assembled[0].Chains[0];
            Assert.AreEqual(ExactContactChainKind.Open, chain.Kind);
            Assert.AreEqual(2, chain.Vertices.Count);
            Assert.AreEqual(1, chain.Segments.Count);
            Assert.AreEqual(2, chain.NodeProvenance.Count);
            for (int i = 0; i < chain.NodeProvenance.Count; i++)
            {
                Assert.AreEqual(1, chain.NodeProvenance[i].Count);
                ExactIntersectionProvenance provenance = chain.NodeProvenance[i][0];
                Assert.AreEqual(chain.Vertices[i], provenance.Point.Position);
                Assert.AreEqual(0, provenance.First.MeshId);
                Assert.AreEqual(1, provenance.Second.MeshId);
            }

            BRepContactChainMapping mapped = BRepContactChainMapper.Map(
                chain, source, ExactAffineTransform3.Identity, true);
            Assert.AreEqual(faceA, mapped.SourceFaceId);
            Assert.AreEqual(2, mapped.Nodes.Count);
            Assert.AreEqual(1, mapped.Segments.Count);
            for (int i = 0; i < mapped.Nodes.Count; i++)
            {
                Assert.AreEqual(BRepContactFeature.Edge, mapped.Nodes[i].Feature);
                Assert.AreEqual(BRepContactMappingStatus.Mapped, mapped.Nodes[i].Status);
                Assert.AreEqual(1, mapped.Nodes[i].EdgeIds.Count);
            }
            Assert.AreEqual(BRepContactMappingStatus.NotOnBRepEdge, mapped.Segments[0].Status,
                "The contact segment crosses the face interior and must not be invented as one authored B-Rep edge.");
            Assert.AreEqual(0, mapped.Segments[0].EdgeIds.Count);
        }

        [Test]
        public void DuplicateTriangleWitnesses_PreserveRawEvidence_ButBuildOneChainEdge()
        {
            TopologyId faceA;
            BuildSourceTriangle(out faceA);
            ExactTrianglePairWitness witness = CrossingWitness(faceA);

            ExactFaceIntersection result = ExactFaceIntersectionAssembler.Assemble(
                new[] { witness, witness })[0];

            Assert.AreEqual(2, result.TriangleSegmentWitnesses.Count,
                "Both original triangle-pair witnesses must remain inspectable.");
            Assert.AreEqual(1, result.Chains.Count);
            Assert.AreEqual(1, result.Chains[0].Segments.Count,
                "An identical geometric segment must not be fed twice into the chain builder.");
        }

        [Test]
        public void EmptyWitnessOnly_DoesNotEmitAnEmptyFacePair()
        {
            var empty = new ExactTrianglePairWitness(
                new TopologyId(10), new TopologyId(20), 0, 0,
                P(0, 0, 0), P(4, 0, 0), P(0, 4, 0),
                P(0, 0, 2), P(4, 0, 2), P(0, 4, 2));

            Assert.AreEqual(ExactIntersectionKind.Empty, empty.Intersection.Kind);
            Assert.AreEqual(0, ExactFaceIntersectionAssembler.Assemble(new[] { empty }).Count);
        }

        [Test]
        public void FacePairOrdering_IsIndependentOfWitnessInputOrder()
        {
            ExactVector3 a = P(0, 0, 0), b = P(4, 0, 0), c = P(0, 4, 0);
            var low = new ExactTrianglePairWitness(new TopologyId(10), new TopologyId(20), 0, 0, a, b, c, a, b, c);
            var high = new ExactTrianglePairWitness(new TopologyId(30), new TopologyId(40), 0, 0, a, b, c, a, b, c);

            IReadOnlyList<ExactFaceIntersection> forward = ExactFaceIntersectionAssembler.Assemble(new[] { high, low });
            IReadOnlyList<ExactFaceIntersection> reverse = ExactFaceIntersectionAssembler.Assemble(new[] { low, high });

            Assert.AreEqual(2, forward.Count);
            Assert.AreEqual(forward.Count, reverse.Count);
            for (int i = 0; i < forward.Count; i++)
            {
                Assert.AreEqual(forward[i].FaceIdA, reverse[i].FaceIdA);
                Assert.AreEqual(forward[i].FaceIdB, reverse[i].FaceIdB);
            }
        }
    }
}
