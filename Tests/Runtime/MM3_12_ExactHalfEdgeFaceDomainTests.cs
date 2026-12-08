using System.Collections.Generic;
using NUnit.Framework;
using SporeShipCreator;

namespace SporeShipCreator.Tests
{
    public sealed class MM3_12_ExactHalfEdgeFaceDomainTests
    {
        [Test]
        public void PlanarQuad_BuildsExactDomainAndRoundTripsEveryVertex()
        {
            HalfEdgeMesh mesh = BuildMesh(
                new[] { V(0, 0, 0), V(4, 0, 0), V(4, 2, 0), V(0, 2, 0) },
                new[] { 0, 1, 2, 3 });

            ExactHalfEdgeFaceDomainBuildResult result = ExactHalfEdgeFaceDomainBuilder.Build(mesh, 0);

            Assert.IsTrue(result.IsSuccess, result.Diagnostic);
            Assert.AreEqual(mesh.GetFace(0).Id, result.Domain.FaceId);
            Assert.AreEqual(4, result.Domain.BoundaryVertexCount);
            Assert.AreEqual(0, result.Domain.Region.HoleCount);
            for (int i = 0; i < result.Domain.BoundaryVertexCount; i++)
            {
                ExactVector2 projected = result.Domain.BoundaryPoints[i];
                ExactVector3 recovered = result.Domain.Unproject(projected);
                ExactVector3 source = ExactVector3.FromKernel(mesh.GetVertex(mesh.GetFaceVertexIndices(0)[i]).Position);
                Assert.AreEqual(source, recovered, "Exact round-trip at face corner " + i);
            }
        }

        [Test]
        public void ClockwiseFace_PreservesSourceOrientationSign()
        {
            HalfEdgeMesh mesh = BuildMesh(
                new[] { V(0, 0, 0), V(0, 3, 0), V(3, 3, 0), V(3, 0, 0) },
                new[] { 0, 1, 2, 3 });

            ExactHalfEdgeFaceDomainBuildResult result = ExactHalfEdgeFaceDomainBuilder.Build(mesh, 0);

            Assert.IsTrue(result.IsSuccess, result.Diagnostic);
            Assert.AreEqual(-1, result.Domain.Region.SourceOrientationSign);
            Assert.Greater(ExactPlanarRegionBuilder.SignedArea2(result.Domain.Region.OuterBoundary).Sign, 0,
                "Region boundary is canonically CCW while source winding is retained separately.");
        }

        [Test]
        public void NonPlanarQuad_IsRejectedWithoutEpsilonFlattening()
        {
            HalfEdgeMesh mesh = BuildMesh(
                new[] { V(0, 0, 0), V(4, 0, 0), V(4, 2, 0.000001f), V(0, 2, 0) },
                new[] { 0, 1, 2, 3 });

            ExactHalfEdgeFaceDomainBuildResult result = ExactHalfEdgeFaceDomainBuilder.Build(mesh, 0);

            Assert.AreEqual(ExactHalfEdgeFaceDomainStatus.NonPlanarFace, result.Status);
            Assert.IsNull(result.Domain);
            StringAssert.Contains("No epsilon projection or snapping", result.Diagnostic);
        }

        [Test]
        public void ConcavePlanarFace_BuildsValidRegion()
        {
            HalfEdgeMesh mesh = BuildMesh(
                new[] { V(0, 0, 0), V(4, 0, 0), V(4, 4, 0), V(2, 2, 0), V(0, 4, 0) },
                new[] { 0, 1, 2, 3, 4 });

            ExactHalfEdgeFaceDomainBuildResult result = ExactHalfEdgeFaceDomainBuilder.Build(mesh, 0);

            Assert.IsTrue(result.IsSuccess, result.Diagnostic);
            Assert.AreEqual(5, result.Domain.BoundaryVertexCount);
        }

        [Test]
        public void RealFaceDiagonalCut_ExtractsTwoExactFragmentsAndAdjacency()
        {
            HalfEdgeMesh mesh = BuildMesh(
                new[] { V(0, 0, 0), V(4, 0, 0), V(4, 2, 0), V(0, 2, 0) },
                new[] { 0, 1, 2, 3 });
            ExactHalfEdgeFaceDomainBuildResult domainBuild = ExactHalfEdgeFaceDomainBuilder.Build(mesh, 0);
            Assert.IsTrue(domainBuild.IsSuccess, domainBuild.Diagnostic);
            ExactHalfEdgeFaceDomain domain = domainBuild.Domain;
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(domain.BoundaryPoints[0], domain.BoundaryPoints[2], 1200)
            };

            ExactHalfEdgeFaceArrangementResult result = ExactHalfEdgeFaceArrangementBuilder.Build(domain, constraints);

            Assert.IsTrue(result.IsSuccess, result.Diagnostic);
            Assert.AreEqual(2, result.Extraction.Fragments.Count);
            Assert.AreEqual(1, result.Extraction.Adjacency.Links.Count);
            ExactRational sum = ExactRational.Zero;
            for (int i = 0; i < result.Extraction.Fragments.Count; i++)
                sum += result.Extraction.Fragments[i].SignedArea2;
            ExactRational sourceArea = ExactPlanarRegionBuilder.SignedArea2(domain.Region.OuterBoundary);
            Assert.AreEqual(sourceArea, sum, "Fragment area conservation is exact.");
        }

        [Test]
        public void TriangleEdgeMidpointCut_ExtractsTwoExactFragments()
        {
            HalfEdgeMesh mesh = BuildMesh(
                new[] { V(0, 0, 0), V(4, 0, 0), V(4, 2, 0) },
                new[] { 0, 1, 2 });
            ExactHalfEdgeFaceDomainBuildResult domainBuild = ExactHalfEdgeFaceDomainBuilder.Build(mesh, 0);
            Assert.IsTrue(domainBuild.IsSuccess, domainBuild.Diagnostic);
            ExactHalfEdgeFaceDomain domain = domainBuild.Domain;
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(domain.GetBoundaryEdgeMidpoint(0), domain.GetBoundaryEdgeMidpoint(1), 1202)
            };

            ExactHalfEdgeFaceArrangementResult result = ExactHalfEdgeFaceArrangementBuilder.Build(domain, constraints);

            Assert.IsTrue(result.IsSuccess, result.Diagnostic);
            Assert.AreEqual(2, result.Extraction.Fragments.Count);
            Assert.AreEqual(1, result.Extraction.Adjacency.Links.Count);
            ExactRational sum = ExactRational.Zero;
            for (int i = 0; i < result.Extraction.Fragments.Count; i++)
                sum += result.Extraction.Fragments[i].SignedArea2;
            Assert.AreEqual(ExactPlanarRegionBuilder.SignedArea2(domain.Region.OuterBoundary), sum);
        }

        [Test]
        public void AdjacentBoundaryVertices_AreRejectedAsAConstraintOverlap()
        {
            HalfEdgeMesh mesh = BuildMesh(
                new[] { V(0, 0, 0), V(4, 0, 0), V(4, 2, 0), V(0, 2, 0) },
                new[] { 0, 1, 2, 3 });
            ExactHalfEdgeFaceDomainBuildResult domainBuild = ExactHalfEdgeFaceDomainBuilder.Build(mesh, 0);
            Assert.IsTrue(domainBuild.IsSuccess, domainBuild.Diagnostic);
            ExactHalfEdgeFaceDomain domain = domainBuild.Domain;
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(domain.BoundaryPoints[0], domain.BoundaryPoints[1], 1201)
            };

            ExactHalfEdgeFaceArrangementResult result = ExactHalfEdgeFaceArrangementBuilder.Build(domain, constraints);

            Assert.IsFalse(result.IsSuccess);
            Assert.IsNotNull(result.DcelBuild);
            Assert.AreEqual(ExactPlanarDcelStatus.ConstraintBoundaryOverlap, result.DcelBuild.Status);
        }

        [Test]
        public void InvalidFaceIndex_IsRejected()
        {
            HalfEdgeMesh mesh = BuildMesh(
                new[] { V(0, 0, 0), V(1, 0, 0), V(0, 1, 0) },
                new[] { 0, 1, 2 });

            ExactHalfEdgeFaceDomainBuildResult result = ExactHalfEdgeFaceDomainBuilder.Build(mesh, 1);

            Assert.AreEqual(ExactHalfEdgeFaceDomainStatus.InvalidInput, result.Status);
            Assert.IsNull(result.Domain);
        }

        private static HalfEdgeMesh BuildMesh(IList<KernelVector3> positions, int[] faceVertices)
        {
            var faces = new List<HalfEdgeFaceInput> { new HalfEdgeFaceInput(faceVertices) };
            HalfEdgeMesh mesh;
            TopologyValidationReport report;
            string error;
            bool built = HalfEdgeMeshBuilder.FromPolygons(positions, faces, out mesh, out report, out error);
            Assert.IsTrue(built, error);
            Assert.IsNotNull(mesh);
            Assert.IsNotNull(report);
            return mesh;
        }

        private static KernelVector3 V(float x, float y, float z)
        {
            return new KernelVector3(x, y, z);
        }
    }
}
