using System.Collections.Generic;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM3_9_DcelFaceExtractionTests
    {
        private static ExactRational R(long value) { return new ExactRational(value); }
        private static ExactVector2 P(long x, long y) { return new ExactVector2(R(x), R(y)); }

        private static List<ExactVector2> Square(long min, long max)
        {
            return new List<ExactVector2> { P(min, min), P(max, min), P(max, max), P(min, max) };
        }

        private static ExactPlanarRegion Region(List<ExactVector2> outer, params List<ExactVector2>[] holeValues)
        {
            var holes = new List<IList<ExactVector2>>();
            for (int i = 0; i < holeValues.Length; i++) holes.Add(holeValues[i]);
            ExactPlanarRegionBuildResult result = ExactPlanarRegionBuilder.Build(outer, holes);
            Assert.AreEqual(ExactRegionBuildStatus.Success, result.Status, result.Diagnostic);
            return result.Region;
        }

        [Test]
        public void AnnulusWithoutCuts_GroupsOuterAndHoleWalksIntoOneMaterialFace()
        {
            var hole = new List<ExactVector2> { P(3, 3), P(3, 7), P(7, 7), P(7, 3) };
            ExactPlanarRegion region = Region(Square(0, 10), hole);
            ExactPlanarDcelBuildResult build = ExactPlanarDcelBuilder.BuildRegion(900, region,
                new List<ExactSurfaceConstraint>());
            Assert.AreEqual(ExactPlanarDcelStatus.Success, build.Status, build.Diagnostic);

            ExactPlanarDcelFaceExtractionResult result = ExactPlanarDcelFaceExtractor.Extract(build.Dcel, region);

            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Faces.Count);
            Assert.AreEqual(1, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(168), result.Fragments[0].SignedArea2);
            Assert.AreEqual(2, result.Faces[0].BoundaryWalkIds.Count,
                "The positive outer walk and the surrounding side of the disconnected hole walk belong to the same material face.");
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void OuterToHoleBridge_IsRemovedFromFragmentBoundaryButRetainsHole()
        {
            var hole = new List<ExactVector2> { P(4, 4), P(6, 4), P(6, 6), P(4, 6) };
            ExactPlanarRegion region = Region(Square(0, 10), hole);
            var cut = new ExactSurfaceConstraint(P(0, 5), P(4, 5), 901);
            ExactPlanarDcelBuildResult build = ExactPlanarDcelBuilder.BuildRegion(901, region,
                new List<ExactSurfaceConstraint> { cut });
            Assert.AreEqual(ExactPlanarDcelStatus.Success, build.Status, build.Diagnostic);

            ExactPlanarDcelFaceExtractionResult result = ExactPlanarDcelFaceExtractor.Extract(build.Dcel, region);

            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Faces.Count);
            Assert.AreEqual(1, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(192), result.Fragments[0].SignedArea2);

            // Both bridge attachment points split one existing source-boundary edge:
            // 4 outer + 4 hole edges become 5 + 5 atomic boundary edges. The bridge
            // itself is a non-separating constraint edge and must not be a fragment edge.
            ExactFaceFragment fragment = result.Fragments[0];
            Assert.AreEqual(5, fragment.OuterBoundary.Count);
            Assert.AreEqual(5, fragment.GetHole(0).Count);
            Assert.AreEqual(10, fragment.ArrangementEdgeIndices.Count);
            Assert.AreEqual(11, build.Arrangement.Edges.Count);

            int bridgeEdgeIndex = -1;
            int boundaryAtomicEdgeCount = 0;
            int constraintAtomicEdgeCount = 0;
            for (int i = 0; i < build.Arrangement.Edges.Count; i++)
            {
                ExactPlanarArrangementEdge edge = build.Arrangement.Edges[i];
                if (edge.Segment.Equals(new ExactSegment2(P(0, 5), P(4, 5)))) bridgeEdgeIndex = i;
                bool fromBoundary = false;
                bool fromConstraint = false;
                for (int source = 0; source < edge.SourceSegmentIndices.Count; source++)
                {
                    if (edge.SourceSegmentIndices[source] < 8) fromBoundary = true;
                    else fromConstraint = true;
                }
                if (fromBoundary) boundaryAtomicEdgeCount++;
                if (fromConstraint) constraintAtomicEdgeCount++;
            }
            Assert.AreEqual(10, boundaryAtomicEdgeCount);
            Assert.AreEqual(1, constraintAtomicEdgeCount);
            Assert.GreaterOrEqual(bridgeEdgeIndex, 0, "The arrangement must retain the bridge as an input constraint edge.");
            CollectionAssert.DoesNotContain(fragment.ArrangementEdgeIndices, bridgeEdgeIndex,
                "The non-separating bridge must be excluded from physical fragment boundary edges.");
            for (int i = 0; i < fragment.ArrangementEdgeIndices.Count; i++)
            {
                ExactPlanarArrangementEdge edge = build.Arrangement.Edges[fragment.ArrangementEdgeIndices[i]];
                for (int source = 0; source < edge.SourceSegmentIndices.Count; source++)
                    Assert.Less(edge.SourceSegmentIndices[source], 8,
                        "A physical fragment boundary reference must not point to the bridge constraint source.");
            }
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void HoleToHoleBridge_ReconstructsBothInnerLoopsOfSingleMaterialFace()
        {
            var holeA = new List<ExactVector2> { P(3, 3), P(3, 6), P(5, 6), P(5, 3) };
            var holeB = new List<ExactVector2> { P(8, 3), P(8, 6), P(10, 6), P(10, 3) };
            ExactPlanarRegion region = Region(Square(0, 14), holeA, holeB);
            var cut = new ExactSurfaceConstraint(P(5, 4), P(8, 4), 902);
            ExactPlanarDcelBuildResult build = ExactPlanarDcelBuilder.BuildRegion(902, region,
                new List<ExactSurfaceConstraint> { cut });
            Assert.AreEqual(ExactPlanarDcelStatus.Success, build.Status, build.Diagnostic);

            ExactPlanarDcelFaceExtractionResult result = ExactPlanarDcelFaceExtractor.Extract(build.Dcel, region);

            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(2, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(368), result.Fragments[0].SignedArea2);
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void TwoOuterToHoleBridges_ReconstructOuterLoopAndBothHoles()
        {
            var holeA = new List<ExactVector2> { P(3, 3), P(5, 3), P(5, 5), P(3, 5) };
            var holeB = new List<ExactVector2> { P(9, 8), P(11, 8), P(11, 10), P(9, 10) };
            ExactPlanarRegion region = Region(Square(0, 14), holeA, holeB);
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 4), P(3, 4), 909),
                new ExactSurfaceConstraint(P(14, 9), P(11, 9), 910)
            };
            ExactPlanarDcelBuildResult build = ExactPlanarDcelBuilder.BuildRegion(909, region, constraints);
            Assert.AreEqual(ExactPlanarDcelStatus.Success, build.Status, build.Diagnostic);

            ExactPlanarDcelFaceExtractionResult result = ExactPlanarDcelFaceExtractor.Extract(build.Dcel, region);

            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(2, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(376), result.Fragments[0].SignedArea2);
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void OuterToOuterCutSplitsAnnularRegionAndBuildsAdjacency()
        {
            var hole = new List<ExactVector2> { P(4, 4), P(6, 4), P(6, 6), P(4, 6) };
            ExactPlanarRegion region = Region(Square(0, 10), hole);
            var cut = new ExactSurfaceConstraint(P(0, 2), P(10, 2), 903);

            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(903, region,
                new List<ExactSurfaceConstraint> { cut });

            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(2, result.Fragments.Count);
            Assert.AreEqual(1, result.Fragments[0].HoleCount + result.Fragments[1].HoleCount);
            Assert.AreEqual(R(192), SumAreas(result.Fragments));
            Assert.AreEqual(1, result.Adjacency.Links.Count);
            Assert.IsTrue(result.Adjacency.AreAdjacent(0, 1));
            for (int i = 0; i < result.Fragments.Count; i++)
                Assert.IsTrue(ExactFaceFragmentCertifier.Certify(result.Fragments[i], result.Arrangement).IsValid);
        }

        [Test]
        public void CrossingConstraints_ExtractFourFragmentsWithFourAdjacencyLinks()
        {
            ExactPlanarRegion region = Region(Square(0, 10));
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 5), P(10, 5), 904),
                new ExactSurfaceConstraint(P(5, 0), P(5, 10), 905)
            };
            ExactPlanarDcelBuildResult build = ExactPlanarDcelBuilder.BuildRegion(904, region, constraints);
            Assert.AreEqual(ExactPlanarDcelStatus.Success, build.Status, build.Diagnostic);

            ExactPlanarDcelFaceExtractionResult result = ExactPlanarDcelFaceExtractor.Extract(build.Dcel, region);

            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(4, result.Fragments.Count);
            Assert.AreEqual(4, result.Adjacency.Links.Count);
            Assert.AreEqual(R(200), SumAreas(result.Fragments));
        }

        [Test]
        public void ClockwiseSourceRegion_PreservesFragmentAndHoleOrientation()
        {
            var outer = Square(0, 10);
            outer.Reverse();
            var hole = new List<ExactVector2> { P(3, 3), P(7, 3), P(7, 7), P(3, 7) };
            ExactPlanarRegion region = Region(outer, hole);
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(906, region,
                new List<ExactSurfaceConstraint>());

            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(-1, result.Fragments[0].OrientationSign);
            Assert.AreEqual(R(-168), result.Fragments[0].SignedArea2);
            Assert.Less(ExactPlanarRegionBuilder.SignedArea2(result.Fragments[0].OuterBoundary).Sign, 0);
            Assert.Greater(ExactPlanarRegionBuilder.SignedArea2(result.Fragments[0].GetHole(0)).Sign, 0);
        }

        [Test]
        public void IdenticalDcelExtractionInputs_ProduceStableFragmentAndAdjacencyOrdering()
        {
            ExactPlanarRegion region = Region(Square(0, 10));
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 3), P(10, 7), 907),
                new ExactSurfaceConstraint(P(0, 7), P(10, 3), 908)
            };
            ExactPlanarDcelBuildResult firstBuild = ExactPlanarDcelBuilder.BuildRegion(907, region, constraints);
            ExactPlanarDcelBuildResult secondBuild = ExactPlanarDcelBuilder.BuildRegion(907, region, constraints);
            Assert.AreEqual(ExactPlanarDcelStatus.Success, firstBuild.Status, firstBuild.Diagnostic);
            Assert.AreEqual(ExactPlanarDcelStatus.Success, secondBuild.Status, secondBuild.Diagnostic);

            ExactPlanarDcelFaceExtractionResult first = ExactPlanarDcelFaceExtractor.Extract(firstBuild.Dcel, region);
            ExactPlanarDcelFaceExtractionResult second = ExactPlanarDcelFaceExtractor.Extract(secondBuild.Dcel, region);

            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, first.Status, first.Diagnostic);
            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, second.Status, second.Diagnostic);
            Assert.AreEqual(first.Fragments.Count, second.Fragments.Count);
            Assert.AreEqual(first.Adjacency.Links.Count, second.Adjacency.Links.Count);
            for (int i = 0; i < first.Fragments.Count; i++)
            {
                Assert.AreEqual(first.Fragments[i].FragmentId, second.Fragments[i].FragmentId);
                Assert.AreEqual(first.Fragments[i].SignedArea2, second.Fragments[i].SignedArea2);
                Assert.AreEqual(first.Fragments[i].ArrangementEdgeIndices.Count,
                    second.Fragments[i].ArrangementEdgeIndices.Count);
            }
        }

        private static ExactRational SumAreas(IReadOnlyList<ExactFaceFragment> fragments)
        {
            ExactRational sum = ExactRational.Zero;
            for (int i = 0; i < fragments.Count; i++) sum += fragments[i].SignedArea2;
            return sum;
        }
    }
}
