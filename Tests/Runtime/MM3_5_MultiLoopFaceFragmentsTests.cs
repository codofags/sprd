using System.Collections.Generic;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM3_5_MultiLoopFaceFragmentsTests
    {
        private static ExactRational R(long value) { return new ExactRational(value); }
        private static ExactVector2 P(long x, long y) { return new ExactVector2(R(x), R(y)); }
        private static List<ExactVector2> OuterCcw()
        {
            return new List<ExactVector2> { P(0, 0), P(10, 0), P(10, 10), P(0, 10) };
        }
        private static List<ExactVector2> HoleCcw()
        {
            return new List<ExactVector2> { P(3, 3), P(7, 3), P(7, 7), P(3, 7) };
        }
        private static IList<ExactVector2> AsLoop(List<ExactVector2> points) { return points; }

        [Test]
        public void OneHole_BuildsOneFragmentWithTwoOrientedBoundaryLoops()
        {
            var regionResult = ExactPlanarRegionBuilder.Build(OuterCcw(),
                new List<IList<ExactVector2>> { AsLoop(HoleCcw()) });
            Assert.AreEqual(ExactRegionBuildStatus.Success, regionResult.Status, regionResult.Diagnostic);

            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(51, regionResult.Region,
                new List<ExactSurfaceConstraint>());

            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Fragments.Count);
            ExactFaceFragment fragment = result.Fragments[0];
            Assert.AreEqual(51, fragment.SourceFaceId);
            Assert.AreEqual(2, fragment.BoundaryLoopCount);
            Assert.AreEqual(1, fragment.HoleCount);
            Assert.AreEqual(4, fragment.OuterBoundary.Count);
            Assert.AreEqual(4, fragment.GetHole(0).Count);
            Assert.AreEqual(R(168), fragment.SignedArea2);
            Assert.AreEqual(8, fragment.ArrangementEdgeIndices.Count);
            Assert.AreEqual(8, result.Arrangement.Edges.Count);
            Assert.AreEqual(1, result.Adjacency.FragmentCount);
            Assert.AreEqual(0, result.Adjacency.Links.Count);
        }

        [Test]
        public void MultipleDisjointHoles_ArePreservedAsSeparateLoops()
        {
            var secondHole = new List<ExactVector2> { P(1, 1), P(2, 1), P(2, 2), P(1, 2) };
            var regionResult = ExactPlanarRegionBuilder.Build(OuterCcw(),
                new List<IList<ExactVector2>> { AsLoop(HoleCcw()), AsLoop(secondHole) });
            Assert.AreEqual(ExactRegionBuildStatus.Success, regionResult.Status, regionResult.Diagnostic);

            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(52, regionResult.Region,
                new List<ExactSurfaceConstraint>());

            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(3, result.Fragments[0].BoundaryLoopCount);
            Assert.AreEqual(2, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(166), result.Fragments[0].SignedArea2);
            Assert.AreEqual(12, result.Arrangement.Edges.Count);
            Assert.IsTrue(ExactFaceFragmentCertifier.Certify(result.Fragments[0], result.Arrangement).IsValid);
        }

        [Test]
        public void ClockwiseSourceOuterLoop_PreservesOriginalOrientationOnFragment()
        {
            var outer = OuterCcw();
            outer.Reverse();
            var regionResult = ExactPlanarRegionBuilder.Build(outer,
                new List<IList<ExactVector2>> { AsLoop(HoleCcw()) });
            Assert.AreEqual(ExactRegionBuildStatus.Success, regionResult.Status, regionResult.Diagnostic);
            Assert.AreEqual(-1, regionResult.Region.SourceOrientationSign);

            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(53, regionResult.Region,
                new List<ExactSurfaceConstraint>());

            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(-1, result.Fragments[0].OrientationSign);
            Assert.AreEqual(R(-168), result.Fragments[0].SignedArea2);
            Assert.Less(ExactPlanarRegionBuilder.SignedArea2(result.Fragments[0].OuterBoundary).Sign, 0);
            Assert.Greater(ExactPlanarRegionBuilder.SignedArea2(result.Fragments[0].GetHole(0)).Sign, 0);
        }

        [Test]
        public void OuterToHoleBridge_OnMultiLoopRegionExtractsOneMaterialFragment()
        {
            var regionResult = ExactPlanarRegionBuilder.Build(OuterCcw(),
                new List<IList<ExactVector2>> { AsLoop(HoleCcw()) });
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 5), P(3, 5), 71)
            };

            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(54, regionResult.Region, constraints);

            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(1, result.Fragments.Count);
            Assert.AreEqual(1, result.Fragments[0].HoleCount);
            Assert.AreEqual(R(168), result.Fragments[0].SignedArea2);
            Assert.AreEqual(0, result.Adjacency.Links.Count,
                "A bridge joining an outer boundary to a hole does not split the material region.");

            // The two attachment vertices node one outer and one hole edge, so the physical
            // boundary is represented by 10 atomic arrangement edges. The single bridge edge
            // remains in the arrangement but must not be referenced by the fragment boundary.
            ExactFaceFragment fragment = result.Fragments[0];
            Assert.AreEqual(5, fragment.OuterBoundary.Count);
            Assert.AreEqual(5, fragment.GetHole(0).Count);
            Assert.AreEqual(10, fragment.ArrangementEdgeIndices.Count);
            Assert.AreEqual(11, result.Arrangement.Edges.Count);
            int bridgeEdgeIndex = -1;
            for (int i = 0; i < result.Arrangement.Edges.Count; i++)
                if (result.Arrangement.Edges[i].Segment.Equals(new ExactSegment2(P(0, 5), P(3, 5))))
                    bridgeEdgeIndex = i;
            Assert.GreaterOrEqual(bridgeEdgeIndex, 0, "The bridge must remain present as a constraint edge in the arrangement.");
            CollectionAssert.DoesNotContain(fragment.ArrangementEdgeIndices, bridgeEdgeIndex,
                "The non-separating bridge must not appear in the fragment's physical boundary edge references.");
        }

        [Test]
        public void SingleLoopRegion_DelegatesToExistingConstraintSplitter()
        {
            var regionResult = ExactPlanarRegionBuilder.Build(OuterCcw(), new List<IList<ExactVector2>>());
            var constraints = new List<ExactSurfaceConstraint>
            {
                new ExactSurfaceConstraint(P(0, 5), P(10, 5), 72)
            };

            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(55, regionResult.Region, constraints);

            Assert.AreEqual(ExactSurfaceArrangementStatus.Success, result.Status, result.Diagnostic);
            Assert.AreEqual(2, result.Fragments.Count);
            Assert.AreEqual(1, result.Adjacency.Links.Count);
            Assert.AreEqual(0, result.Fragments[0].HoleCount);
            Assert.AreEqual(0, result.Fragments[1].HoleCount);
        }

        [Test]
        public void NullRegion_IsRejectedWithoutThrowing()
        {
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(56,
                (ExactPlanarRegion)null, new List<ExactSurfaceConstraint>());
            Assert.AreEqual(ExactSurfaceArrangementStatus.InvalidInput, result.Status);
            Assert.IsNotNull(result.Diagnostic);
        }

        [Test]
        public void FragmentCertificateReportsSourceAndExactNetArea()
        {
            var regionResult = ExactPlanarRegionBuilder.Build(OuterCcw(),
                new List<IList<ExactVector2>> { AsLoop(HoleCcw()) });
            ExactSurfaceArrangementResult result = ExactSurfaceArrangementBuilder.Build(57, regionResult.Region,
                new List<ExactSurfaceConstraint>());

            ExactFaceFragmentCertificate certificate = ExactFaceFragmentCertifier.Certify(result.Fragments[0], result.Arrangement);

            Assert.IsTrue(certificate.IsValid, certificate.Diagnostic);
            Assert.AreEqual(ExactFaceFragmentCertificationStatus.Certified, certificate.Status);
            Assert.AreEqual(57, certificate.SourceFaceId);
            Assert.AreEqual(0, certificate.FragmentId);
            Assert.AreEqual(2, certificate.BoundaryLoopCount);
            Assert.AreEqual(8, certificate.BoundaryEdgeCount);
            Assert.AreEqual(R(168), certificate.SignedArea2);
        }
    }
}
