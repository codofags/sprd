using System.Collections.Generic;
using NUnit.Framework;
namespace SporeShipCreator.Tests
{
    public sealed class MM3RegionLoopsAndCertificationTests
    {
        private static ExactRational R(long n){return new ExactRational(n);} private static ExactVector2 P(long x,long y){return new ExactVector2(R(x),R(y));}
        private static List<ExactVector2> Outer(){return new List<ExactVector2>{P(0,0),P(10,0),P(10,10),P(0,10)};}
        private static List<ExactVector2> Hole(){return new List<ExactVector2>{P(3,3),P(7,3),P(7,7),P(3,7)};}
        private static IList<ExactVector2> L(List<ExactVector2> p){return p;}
        [Test] public void OneHole_NormalizesOuterAndHoleOrientationAndClassifiesVoid(){var r=ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(Hole())});Assert.AreEqual(ExactRegionBuildStatus.Success,r.Status,r.Diagnostic);Assert.AreEqual(1,r.Region.HoleCount);Assert.AreEqual(ExactRegionPointLocation.Inside,r.Region.Locate(P(1,1)));Assert.AreEqual(ExactRegionPointLocation.Outside,r.Region.Locate(P(5,5)));Assert.AreEqual(ExactRegionPointLocation.Boundary,r.Region.Locate(P(3,5)));Assert.Greater(ExactPlanarRegionBuilder.SignedArea2(r.Region.OuterBoundary).Sign,0);Assert.Less(ExactPlanarRegionBuilder.SignedArea2(r.Region.GetHole(0)).Sign,0);}
        [Test] public void MultipleDisjointHoles_AreAccepted(){var h2=new List<ExactVector2>{P(1,1),P(2,1),P(2,2),P(1,2)};var r=ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(Hole()),L(h2)});Assert.AreEqual(ExactRegionBuildStatus.Success,r.Status,r.Diagnostic);Assert.AreEqual(2,r.Region.HoleCount);Assert.AreEqual(3,r.Region.BoundaryLoopCount);}
        [Test] public void HoleOutsideOuter_IsRejected(){var h=new List<ExactVector2>{P(11,1),P(12,1),P(12,2),P(11,2)};Assert.AreEqual(ExactRegionBuildStatus.HoleOutsideOuter,ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(h)}).Status);}
        [Test] public void TouchingHole_IsRejected(){var h=new List<ExactVector2>{P(0,2),P(2,2),P(2,4),P(0,4)};Assert.AreEqual(ExactRegionBuildStatus.TouchingLoops,ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(h)}).Status);}
        [Test] public void NestedHoles_AreExplicitlyRejected(){var inner=new List<ExactVector2>{P(4,4),P(6,4),P(6,6),P(4,6)};Assert.AreEqual(ExactRegionBuildStatus.NestedHolesUnsupported,ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(Hole()),L(inner)}).Status);}
        [Test] public void SelfIntersectingHole_IsRejected(){var bow=new List<ExactVector2>{P(3,3),P(7,7),P(3,7),P(7,3)};Assert.AreEqual(ExactRegionBuildStatus.InvalidInput,ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(bow)}).Status);}
        [Test] public void CutFromOuterBoundaryToHoleBoundary_IsAccepted(){var r=ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(Hole())}).Region;var c=new ExactSurfaceConstraint(P(0,5),P(3,5),71);Assert.AreEqual(ExactRegionConstraintStatus.Accepted,ExactPlanarRegionConstraintValidator.Validate(r,c).Status);}
        [Test] public void CutCrossingHoleInterior_IsRejected(){var r=ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(Hole())}).Region;var c=new ExactSurfaceConstraint(P(0,5),P(10,5),72);Assert.AreEqual(ExactRegionConstraintStatus.CrossesBoundary,ExactPlanarRegionConstraintValidator.Validate(r,c).Status);}
        [Test] public void CutInsideHole_IsRejected(){var r=ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(Hole())}).Region;var c=new ExactSurfaceConstraint(P(3,4),P(7,4),73);Assert.AreEqual(ExactRegionPointLocation.Outside,r.Locate(P(5,4)));Assert.AreEqual(ExactRegionConstraintStatus.OutsideRegion,ExactPlanarRegionConstraintValidator.Validate(r,c).Status);}
        [Test] public void CertificateUsesOrientedNetAreaAndSourceFace(){var r=ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>{L(Hole())}).Region;var c=ExactPlanarRegionCertifier.Certify(91,r);Assert.AreEqual(91,c.SourceFaceId);Assert.AreEqual(2,c.BoundaryLoopCount);Assert.AreEqual(1,c.HoleCount);Assert.AreEqual(R(168),c.SignedArea2);}
        [Test] public void EmptyHoleCollectionProducesSingleLoopRegion(){var r=ExactPlanarRegionBuilder.Build(Outer(),new List<IList<ExactVector2>>());Assert.AreEqual(ExactRegionBuildStatus.Success,r.Status);Assert.AreEqual(1,r.Region.BoundaryLoopCount);}
    }
}
