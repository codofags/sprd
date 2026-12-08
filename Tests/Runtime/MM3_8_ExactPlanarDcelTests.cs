using System.Collections.Generic;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM3_8_ExactPlanarDcelTests
    {
        private static ExactRational R(long value) { return new ExactRational(value); }
        private static ExactVector2 P(long x, long y) { return new ExactVector2(R(x), R(y)); }

        private static List<ExactVector2> Square(long min, long max)
        {
            return new List<ExactVector2> { P(min, min), P(max, min), P(max, max), P(min, max) };
        }

        private static ExactPlanarRegion BuildRegion(List<ExactVector2> outer, params List<ExactVector2>[] holeValues)
        {
            var holes = new List<IList<ExactVector2>>();
            for (int i = 0; i < holeValues.Length; i++) holes.Add(holeValues[i]);
            ExactPlanarRegionBuildResult result = ExactPlanarRegionBuilder.Build(outer, holes);
            Assert.AreEqual(ExactRegionBuildStatus.Success, result.Status, result.Diagnostic);
            return result.Region;
        }

        [Test]
        public void SimpleSquare_CreatesTwoOppositeBoundaryWalks()
        {
            ExactPlanarRegion region = BuildRegion(Square(0, 4));
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.BuildRegion(10, region,
                new List<ExactSurfaceConstraint>());

            Assert.AreEqual(ExactPlanarDcelStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(10, result.Dcel.SourceFaceId);
            Assert.AreEqual(1, result.Dcel.ConnectedComponentCount);
            Assert.AreEqual(4, result.Dcel.Vertices.Count);
            Assert.AreEqual(8, result.Dcel.HalfEdges.Count);
            Assert.AreEqual(2, result.Dcel.BoundaryWalks.Count);
            Assert.AreEqual(1, CountWalksWithSign(result.Dcel, 1));
            Assert.AreEqual(1, CountWalksWithSign(result.Dcel, -1));
            AssertDcelReciprocity(result.Dcel);
        }

        [Test]
        public void AnnulusWithoutCuts_PreservesBothLoopComponents()
        {
            var hole = new List<ExactVector2> { P(3, 3), P(3, 7), P(7, 7), P(7, 3) };
            ExactPlanarRegion region = BuildRegion(Square(0, 10), hole);
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.BuildRegion(11, region,
                new List<ExactSurfaceConstraint>());

            Assert.AreEqual(ExactPlanarDcelStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(2, result.Dcel.ConnectedComponentCount);
            Assert.AreEqual(8, result.Dcel.Vertices.Count);
            Assert.AreEqual(16, result.Dcel.HalfEdges.Count);
            Assert.AreEqual(4, result.Dcel.BoundaryWalks.Count);
            Assert.AreEqual(2, CountWalksWithSign(result.Dcel, 1));
            Assert.AreEqual(2, CountWalksWithSign(result.Dcel, -1));
            AssertAllWalkAreaSumsToZero(result.Dcel);
            AssertDcelReciprocity(result.Dcel);
        }

        [Test]
        public void OuterToHoleBridge_IsRepresentedAsOneRepeatedEdgeBoundaryWalk()
        {
            var hole = new List<ExactVector2> { P(4, 4), P(4, 6), P(6, 6), P(6, 4) };
            ExactPlanarRegion region = BuildRegion(Square(0, 10), hole);
            var cut = new ExactSurfaceConstraint(P(0, 5), P(4, 5), 301);
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.BuildRegion(12, region,
                new List<ExactSurfaceConstraint> { cut });

            Assert.AreEqual(ExactPlanarDcelStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Dcel.ConnectedComponentCount);
            Assert.AreEqual(3, result.Dcel.BoundaryWalks.Count);
            ExactSegment2 cutSegment = new ExactSegment2(cut.Start, cut.End);
            int cutEdge = FindArrangementEdge(result.Arrangement, cutSegment);
            Assert.GreaterOrEqual(cutEdge, 0);
            int walksContainingBothDirections = 0;
            for (int i = 0; i < result.Dcel.BoundaryWalks.Count; i++)
            {
                int count = 0;
                IReadOnlyList<int> edges = result.Dcel.BoundaryWalks[i].ArrangementEdgeIndices;
                for (int j = 0; j < edges.Count; j++) if (edges[j] == cutEdge) count++;
                if (count == 2) walksContainingBothDirections++;
            }
            Assert.AreEqual(1, walksContainingBothDirections,
                "Both directed uses of a bridge must remain in the same face boundary walk.");
            AssertDcelReciprocity(result.Dcel);
        }

        [Test]
        public void HoleToHoleBridge_IsAcceptedAcrossDifferentInnerLoops()
        {
            var holeA = new List<ExactVector2> { P(3, 3), P(3, 6), P(5, 6), P(5, 3) };
            var holeB = new List<ExactVector2> { P(8, 3), P(8, 6), P(10, 6), P(10, 3) };
            ExactPlanarRegion region = BuildRegion(Square(0, 14), holeA, holeB);
            var cut = new ExactSurfaceConstraint(P(5, 4), P(8, 4), 302);
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.BuildRegion(13, region,
                new List<ExactSurfaceConstraint> { cut });

            Assert.AreEqual(ExactPlanarDcelStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(2, result.Dcel.ConnectedComponentCount,
                "The outer boundary remains one graph component; the two holes and bridge form the other.");
            AssertDcelReciprocity(result.Dcel);
        }

        [Test]
        public void ConstraintCrossingAHole_IsRejectedBeforeDcelConstruction()
        {
            var hole = new List<ExactVector2> { P(4, 4), P(4, 6), P(6, 6), P(6, 4) };
            ExactPlanarRegion region = BuildRegion(Square(0, 10), hole);
            var cut = new ExactSurfaceConstraint(P(0, 5), P(10, 5), 303);
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.BuildRegion(14, region,
                new List<ExactSurfaceConstraint> { cut });

            Assert.AreEqual(ExactPlanarDcelStatus.ConstraintCrossesBoundary, result.Status);
            Assert.IsNull(result.Dcel);
        }

        [Test]
        public void DanglingBoundaryToInteriorConstraint_IsRejected()
        {
            ExactPlanarRegion region = BuildRegion(Square(0, 10));
            var cut = new ExactSurfaceConstraint(P(0, 5), P(4, 5), 304);
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.BuildRegion(15, region,
                new List<ExactSurfaceConstraint> { cut });

            Assert.AreEqual(ExactPlanarDcelStatus.InvalidConstraintNetwork, result.Status);
            StringAssert.Contains("degree-1", result.Diagnostic);
        }

        [Test]
        public void CrossingConstraints_AreNodedAtExactRationalIntersection()
        {
            ExactPlanarRegion region = BuildRegion(Square(0, 10));
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 5), P(10, 5), 401),
                new ExactSurfaceConstraint(P(5, 0), P(5, 10), 402)
            };
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.BuildRegion(16, region, constraints);

            Assert.AreEqual(ExactPlanarDcelStatus.Success, result.Status, result.Diagnostic);
            bool foundIntersectionVertex = false;
            for (int i = 0; i < result.Dcel.Vertices.Count; i++)
                if (result.Dcel.Vertices[i].Position.Equals(P(5, 5))) foundIntersectionVertex = true;
            Assert.IsTrue(foundIntersectionVertex);
            Assert.AreEqual(5, result.Dcel.BoundaryWalks.Count,
                "Four bounded cells plus the exterior boundary walk are expected for a crossed rectangular partition.");
            AssertDcelReciprocity(result.Dcel);
        }

        [Test]
        public void ReversedSourceOrientation_IsRetainedAsMetadata()
        {
            var clockwise = new List<ExactVector2> { P(0, 0), P(0, 10), P(10, 10), P(10, 0) };
            ExactPlanarRegion region = BuildRegion(clockwise);
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.BuildRegion(17, region,
                new List<ExactSurfaceConstraint>());

            Assert.AreEqual(ExactPlanarDcelStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(-1, result.Dcel.SourceOrientationSign);
        }

        [Test]
        public void SingleOpenSegmentArrangement_ProducesValidZeroAreaWalk()
        {
            var segments = new List<ExactSegment2> { new ExactSegment2(P(0, 0), P(3, 0)) };
            ExactPlanarArrangement arrangement = ExactPlanarArrangementBuilder.Build(segments);
            ExactPlanarDcelBuildResult result = ExactPlanarDcelBuilder.Build(arrangement);

            Assert.AreEqual(ExactPlanarDcelStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Dcel.BoundaryWalks.Count);
            Assert.IsFalse(result.Dcel.BoundaryWalks[0].HasNonZeroArea);
            Assert.AreEqual(2, result.Dcel.BoundaryWalks[0].HalfEdgeIds.Count);
        }

        [Test]
        public void IdenticalInputs_ProduceDeterministicDcelOrdering()
        {
            ExactPlanarRegion region = BuildRegion(Square(0, 10));
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 3), P(10, 7), 501),
                new ExactSurfaceConstraint(P(0, 7), P(10, 3), 502)
            };
            ExactPlanarDcelBuildResult first = ExactPlanarDcelBuilder.BuildRegion(18, region, constraints);
            ExactPlanarDcelBuildResult second = ExactPlanarDcelBuilder.BuildRegion(18, region, constraints);

            Assert.AreEqual(ExactPlanarDcelStatus.Success, first.Status, first.Diagnostic);
            Assert.AreEqual(ExactPlanarDcelStatus.Success, second.Status, second.Diagnostic);
            Assert.AreEqual(first.Dcel.Vertices.Count, second.Dcel.Vertices.Count);
            Assert.AreEqual(first.Dcel.HalfEdges.Count, second.Dcel.HalfEdges.Count);
            Assert.AreEqual(first.Dcel.BoundaryWalks.Count, second.Dcel.BoundaryWalks.Count);
            for (int i = 0; i < first.Dcel.Vertices.Count; i++)
                Assert.IsTrue(first.Dcel.Vertices[i].Position.Equals(second.Dcel.Vertices[i].Position));
            for (int i = 0; i < first.Dcel.HalfEdges.Count; i++)
            {
                Assert.AreEqual(first.Dcel.HalfEdges[i].TwinId, second.Dcel.HalfEdges[i].TwinId);
                Assert.AreEqual(first.Dcel.HalfEdges[i].NextId, second.Dcel.HalfEdges[i].NextId);
                Assert.AreEqual(first.Dcel.HalfEdges[i].PreviousId, second.Dcel.HalfEdges[i].PreviousId);
            }
        }

        private static int CountWalksWithSign(ExactPlanarDcel dcel, int sign)
        {
            int count = 0;
            for (int i = 0; i < dcel.BoundaryWalks.Count; i++)
                if (dcel.BoundaryWalks[i].OrientationSign == sign) count++;
            return count;
        }

        private static int FindArrangementEdge(ExactPlanarArrangement arrangement, ExactSegment2 segment)
        {
            for (int i = 0; i < arrangement.Edges.Count; i++)
                if (arrangement.Edges[i].Segment.Equals(segment)) return i;
            return -1;
        }

        private static void AssertAllWalkAreaSumsToZero(ExactPlanarDcel dcel)
        {
            ExactRational sum = ExactRational.Zero;
            for (int i = 0; i < dcel.BoundaryWalks.Count; i++) sum += dcel.BoundaryWalks[i].SignedArea2;
            Assert.IsTrue(sum.IsZero);
        }

        private static void AssertDcelReciprocity(ExactPlanarDcel dcel)
        {
            var seen = new bool[dcel.HalfEdges.Count];
            for (int i = 0; i < dcel.HalfEdges.Count; i++)
            {
                ExactPlanarDcelHalfEdge edge = dcel.HalfEdges[i];
                Assert.AreEqual(i, edge.Id);
                Assert.GreaterOrEqual(edge.TwinId, 0);
                Assert.AreEqual(i, dcel.HalfEdges[edge.TwinId].TwinId);
                Assert.AreEqual(edge.OriginVertexId, dcel.HalfEdges[edge.TwinId].TargetVertexId);
                Assert.AreEqual(edge.TargetVertexId, dcel.HalfEdges[edge.TwinId].OriginVertexId);
                Assert.AreEqual(i, dcel.HalfEdges[edge.NextId].PreviousId);
                Assert.AreEqual(i, dcel.HalfEdges[edge.PreviousId].NextId);
                Assert.GreaterOrEqual(edge.BoundaryWalkId, 0);
            }
            for (int w = 0; w < dcel.BoundaryWalks.Count; w++)
            {
                IReadOnlyList<int> ids = dcel.BoundaryWalks[w].HalfEdgeIds;
                for (int i = 0; i < ids.Count; i++)
                {
                    Assert.IsFalse(seen[ids[i]], "Half-edge appears in more than one boundary walk.");
                    seen[ids[i]] = true;
                    Assert.AreEqual(w, dcel.HalfEdges[ids[i]].BoundaryWalkId);
                }
            }
            for (int i = 0; i < seen.Length; i++) Assert.IsTrue(seen[i], "Every half-edge must belong to exactly one walk.");
        }
    }
}
