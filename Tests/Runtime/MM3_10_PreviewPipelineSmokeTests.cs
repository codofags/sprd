using System.Collections.Generic;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    /// <summary>
    /// Guards the exact geometry pipeline used by the MM3.10 Editor preview scenarios.
    /// These tests validate source geometry only; Unity Editor drawing is intentionally non-authoritative.
    /// </summary>
    public sealed class MM3_10_PreviewPipelineSmokeTests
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

        private static ExactPlanarDcelFaceExtractionResult BuildPreviewPipeline(int sourceFaceId,
            ExactPlanarRegion region, List<ExactSurfaceConstraint> constraints)
        {
            ExactPlanarDcelBuildResult dcel = ExactPlanarDcelBuilder.BuildRegion(sourceFaceId, region, constraints);
            Assert.AreEqual(ExactPlanarDcelStatus.Success, dcel.Status, dcel.Diagnostic);
            ExactPlanarDcelFaceExtractionResult extraction = ExactPlanarDcelFaceExtractor.Extract(dcel.Dcel, region);
            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, extraction.Status, extraction.Diagnostic);
            return extraction;
        }

        [Test]
        public void AnnulusScenario_ExtractsOneMaterialFaceWithOneHole()
        {
            ExactPlanarRegion region = BuildRegion(Square(0, 10),
                new List<ExactVector2> { P(3, 3), P(3, 7), P(7, 7), P(7, 3) });
            ExactPlanarDcelFaceExtractionResult result = BuildPreviewPipeline(3100, region,
                new List<ExactSurfaceConstraint>());

            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(1, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(168), result.Fragments[0].SignedArea2);
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void OuterToHoleBridgeScenario_RetainsHoleAndExcludesBridgeFromPhysicalBoundary()
        {
            ExactPlanarRegion region = BuildRegion(Square(0, 10),
                new List<ExactVector2> { P(4, 4), P(6, 4), P(6, 6), P(4, 6) });
            ExactPlanarDcelBuildResult build = ExactPlanarDcelBuilder.BuildRegion(3101, region,
                new List<ExactSurfaceConstraint> { new ExactSurfaceConstraint(P(0, 5), P(4, 5), 901) });
            Assert.AreEqual(ExactPlanarDcelStatus.Success, build.Status, build.Diagnostic);
            ExactPlanarDcelFaceExtractionResult result = ExactPlanarDcelFaceExtractor.Extract(build.Dcel, region);
            Assert.AreEqual(ExactPlanarDcelFaceExtractionStatus.Success, result.Status, result.Diagnostic);

            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(1, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(192), result.Fragments[0].SignedArea2);
            Assert.AreEqual(10, result.Fragments[0].ArrangementEdgeIndices.Count);
            Assert.AreEqual(11, build.Arrangement.Edges.Count);
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void HoleToHoleBridgeScenario_RetainsBothHoles()
        {
            ExactPlanarRegion region = BuildRegion(Square(0, 14),
                new List<ExactVector2> { P(3, 3), P(3, 6), P(5, 6), P(5, 3) },
                new List<ExactVector2> { P(8, 3), P(8, 6), P(10, 6), P(10, 3) });
            ExactPlanarDcelFaceExtractionResult result = BuildPreviewPipeline(3102, region,
                new List<ExactSurfaceConstraint> { new ExactSurfaceConstraint(P(5, 4), P(8, 4), 902) });

            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(2, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(368), result.Fragments[0].SignedArea2);
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void CrossingCutsScenario_ExtractsFourFragmentsAndAdjacencyLinks()
        {
            ExactPlanarRegion region = BuildRegion(Square(0, 10));
            ExactPlanarDcelFaceExtractionResult result = BuildPreviewPipeline(3103, region,
                new List<ExactSurfaceConstraint>
                {
                    new ExactSurfaceConstraint(P(0, 5), P(10, 5), 903),
                    new ExactSurfaceConstraint(P(5, 0), P(5, 10), 904)
                });

            Assert.AreEqual(4, result.Fragments.Count);
            Assert.AreEqual(4, result.Adjacency.Links.Count);
            Assert.AreEqual(R(200), SumAreas(result.Fragments));
        }

        private static ExactRational SumAreas(IReadOnlyList<ExactFaceFragment> fragments)
        {
            ExactRational total = ExactRational.Zero;
            for (int i = 0; i < fragments.Count; i++) total += fragments[i].SignedArea2;
            return total;
        }
    }
}
