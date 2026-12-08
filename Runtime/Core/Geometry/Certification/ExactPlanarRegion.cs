using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactRegionBuildStatus { Success = 0, InvalidInput = 1, SelfIntersectingLoop = 2, TouchingLoops = 3, HoleOutsideOuter = 4, NestedHolesUnsupported = 5 }
    public enum ExactRegionPointLocation { Outside = 0, Inside = 1, Boundary = 2 }

    /// <summary>Validated planar region: one CCW outer loop and zero or more CW, pairwise-disjoint holes.</summary>
    public sealed class ExactPlanarRegion
    {
        private readonly ExactVector2[] outer;
        private readonly ExactVector2[][] holes;
        public IReadOnlyList<ExactVector2> OuterBoundary { get { return Array.AsReadOnly(outer); } }
        public int HoleCount { get { return holes.Length; } }
        public IReadOnlyList<ExactVector2> GetHole(int index) { return Array.AsReadOnly(holes[index]); }
        public int BoundaryLoopCount { get { return holes.Length + 1; } }
        /// <summary>Orientation of the source outer loop before canonical normalization.</summary>
        public int SourceOrientationSign { get; private set; }
        internal ExactPlanarRegion(List<ExactVector2> o, List<List<ExactVector2>> h, int sourceOrientationSign)
        {
            outer = o.ToArray(); holes = new ExactVector2[h.Count][];
            for (int i = 0; i < h.Count; i++) holes[i] = h[i].ToArray();
            SourceOrientationSign = sourceOrientationSign < 0 ? -1 : 1;
        }
        public ExactRegionPointLocation Locate(ExactVector2 point)
        {
            ExactRegionPointLocation outerLocation = ExactPlanarRegionBuilder.LocateInLoop(point, outer);
            if (outerLocation != ExactRegionPointLocation.Inside) return outerLocation;
            for (int i = 0; i < holes.Length; i++)
            {
                ExactRegionPointLocation location = ExactPlanarRegionBuilder.LocateInLoop(point, holes[i]);
                if (location == ExactRegionPointLocation.Boundary) return ExactRegionPointLocation.Boundary;
                if (location == ExactRegionPointLocation.Inside) return ExactRegionPointLocation.Outside;
            }
            return ExactRegionPointLocation.Inside;
        }
    }

    public sealed class ExactPlanarRegionBuildResult
    {
        public ExactRegionBuildStatus Status { get; private set; }
        public string Diagnostic { get; private set; }
        public ExactPlanarRegion Region { get; private set; }
        internal ExactPlanarRegionBuildResult(ExactRegionBuildStatus s, string d, ExactPlanarRegion r) { Status=s; Diagnostic=d ?? string.Empty; Region=r; }
    }

    /// <summary>Exact validation and canonical orientation of a polygonal region with disjoint holes.</summary>
    public static class ExactPlanarRegionBuilder
    {
        public static ExactPlanarRegionBuildResult Build(IList<ExactVector2> outer, IList<IList<ExactVector2>> holes)
        {
            if (outer == null || holes == null) return Fail(ExactRegionBuildStatus.InvalidInput, "Outer loop and holes collection are required.");
            int sourceOrientationSign = GetSignedAreaSign(outer);
            List<ExactVector2> normalizedOuter;
            if (!TryNormalizeSimpleLoop(outer, true, out normalizedOuter)) return Fail(ExactRegionBuildStatus.InvalidInput, "Outer loop must contain at least three distinct consecutive vertices and non-zero area.");
            var normalizedHoles = new List<List<ExactVector2>>();
            for (int i=0;i<holes.Count;i++)
            {
                List<ExactVector2> hole;
                if (holes[i] == null || !TryNormalizeSimpleLoop(holes[i], false, out hole))
                    return Fail(ExactRegionBuildStatus.InvalidInput, "Hole " + i + " is degenerate or has zero area.");
                if (!LoopsDisjoint(normalizedOuter, hole)) return Fail(ExactRegionBuildStatus.TouchingLoops, "Hole " + i + " touches or crosses the outer boundary.");
                if (LocateInLoop(hole[0], normalizedOuter) != ExactRegionPointLocation.Inside)
                    return Fail(ExactRegionBuildStatus.HoleOutsideOuter, "Hole " + i + " is not strictly inside the outer loop.");
                for (int j=0;j<normalizedHoles.Count;j++)
                {
                    if (!LoopsDisjoint(normalizedHoles[j], hole)) return Fail(ExactRegionBuildStatus.TouchingLoops, "Hole loops touch or intersect.");
                    if (LocateInLoop(hole[0], normalizedHoles[j]) != ExactRegionPointLocation.Outside ||
                        LocateInLoop(normalizedHoles[j][0], hole) != ExactRegionPointLocation.Outside)
                        return Fail(ExactRegionBuildStatus.NestedHolesUnsupported, "Nested holes/islands require a multi-region contour tree and are not accepted by this contract.");
                }
                normalizedHoles.Add(hole);
            }
            return new ExactPlanarRegionBuildResult(ExactRegionBuildStatus.Success, string.Empty,
                new ExactPlanarRegion(normalizedOuter, normalizedHoles, sourceOrientationSign));
        }

        internal static ExactRegionPointLocation LocateInLoop(ExactVector2 p, IList<ExactVector2> loop)
        {
            int winding=0;
            for (int i=0;i<loop.Count;i++)
            {
                ExactVector2 a=loop[i], b=loop[(i+1)%loop.Count], ab=b-a, ap=p-a;
                if (ExactVector2.Cross(ab,ap).IsZero && Between(p.X,a.X,b.X) && Between(p.Y,a.Y,b.Y)) return ExactRegionPointLocation.Boundary;
                if (a.Y<=p.Y) { if (b.Y>p.Y && ExactVector2.Cross(ab,ap).Sign>0) winding++; }
                else if (b.Y<=p.Y && ExactVector2.Cross(ab,ap).Sign<0) winding--;
            }
            return winding==0 ? ExactRegionPointLocation.Outside : ExactRegionPointLocation.Inside;
        }

        /// <summary>Returns twice the signed area of a closed polygonal loop.</summary>
        /// <remarks>The read-only contract allows callers to inspect immutable region boundaries without exposing mutation.</remarks>
        public static ExactRational SignedArea2(IReadOnlyList<ExactVector2> p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            ExactRational a=ExactRational.Zero;
            for(int i=0;i<p.Count;i++) { ExactVector2 x=p[i], y=p[(i+1)%p.Count]; a += x.X*y.Y-x.Y*y.X; }
            return a;
        }
        private static bool TryNormalizeSimpleLoop(IList<ExactVector2> input, bool ccw, out List<ExactVector2> loop)
        {
            loop=new List<ExactVector2>();
            if(input.Count<3) return false;
            for(int i=0;i<input.Count;i++)
            {
                if(input[i].Equals(input[(i+1)%input.Count])) return false;
                for(int j=0;j<i;j++) if(input[i].Equals(input[j])) return false;
                loop.Add(input[i]);
            }
            if(!IsSimple(loop)) return false;
            int sign=SignedArea2(loop).Sign; if(sign==0) return false;
            if((ccw && sign<0)||(!ccw && sign>0)) loop.Reverse();
            return true;
        }
        private static bool IsSimple(IList<ExactVector2> loop)
        {
            for(int i=0;i<loop.Count;i++) for(int j=i+1;j<loop.Count;j++)
            {
                bool adjacent=j==i+1 || (i==0 && j==loop.Count-1);
                ExactSegment2Intersection hit=ExactSegment2IntersectionClassifier.Classify(new ExactSegment2(loop[i],loop[(i+1)%loop.Count]),new ExactSegment2(loop[j],loop[(j+1)%loop.Count]));
                if(hit.Kind==ExactSegment2IntersectionKind.None) continue;
                if(adjacent && hit.Kind==ExactSegment2IntersectionKind.Point) continue;
                return false;
            }
            return true;
        }
        private static bool LoopsDisjoint(IList<ExactVector2> a,IList<ExactVector2> b)
        {
            for(int i=0;i<a.Count;i++) for(int j=0;j<b.Count;j++)
                if(ExactSegment2IntersectionClassifier.Classify(new ExactSegment2(a[i],a[(i+1)%a.Count]),new ExactSegment2(b[j],b[(j+1)%b.Count])).Kind!=ExactSegment2IntersectionKind.None) return false;
            return true;
        }
        private static int GetSignedAreaSign(IList<ExactVector2> points)
        {
            if (points == null || points.Count < 3) return 0;
            ExactRational area = ExactRational.Zero;
            for (int i = 0; i < points.Count; i++)
                area += ExactVector2.Cross(points[i], points[(i + 1) % points.Count]);
            return area.Sign;
        }
        private static bool Between(ExactRational p,ExactRational a,ExactRational b) { return p >= (a<=b?a:b) && p <= (a>=b?a:b); }
        private static ExactPlanarRegionBuildResult Fail(ExactRegionBuildStatus s,string d) { return new ExactPlanarRegionBuildResult(s,d,null); }
    }

    public enum ExactRegionConstraintStatus { Accepted = 0, InvalidInput = 1, BoundaryOverlap = 2, CrossesBoundary = 3, OutsideRegion = 4, EndpointNotOnRegion = 5 }
    public sealed class ExactRegionConstraintResult
    {
        public ExactRegionConstraintStatus Status { get; private set; }
        public string Diagnostic { get; private set; }
        internal ExactRegionConstraintResult(ExactRegionConstraintStatus s,string d) { Status=s; Diagnostic=d ?? string.Empty; }
    }

    /// <summary>Exact preflight for a segment intended as a cut inside a validated region.</summary>
    public static class ExactPlanarRegionConstraintValidator
    {
        public static ExactRegionConstraintResult Validate(ExactPlanarRegion region, ExactSurfaceConstraint constraint)
        {
            if(region==null || constraint==null) return new ExactRegionConstraintResult(ExactRegionConstraintStatus.InvalidInput,"Region and constraint are required.");
            ExactRegionPointLocation a=region.Locate(constraint.Start), b=region.Locate(constraint.End);
            if(a==ExactRegionPointLocation.Outside || b==ExactRegionPointLocation.Outside)
                return new ExactRegionConstraintResult(ExactRegionConstraintStatus.OutsideRegion,"Constraint endpoint lies outside the region.");
            if(a!=ExactRegionPointLocation.Boundary && b!=ExactRegionPointLocation.Boundary)
                return new ExactRegionConstraintResult(ExactRegionConstraintStatus.EndpointNotOnRegion,"At least one constraint endpoint must lie on a region boundary for this cut contract.");
            var cut=new ExactSegment2(constraint.Start,constraint.End);
            for(int loop=0;loop<region.BoundaryLoopCount;loop++)
            {
                IReadOnlyList<ExactVector2> points=loop==0?region.OuterBoundary:region.GetHole(loop-1);
                for(int i=0;i<points.Count;i++)
                {
                    ExactSegment2 edge=new ExactSegment2(points[i],points[(i+1)%points.Count]);
                    ExactSegment2Intersection hit=ExactSegment2IntersectionClassifier.Classify(cut,edge);
                    if(hit.Kind==ExactSegment2IntersectionKind.OverlapSegment)
                        return new ExactRegionConstraintResult(ExactRegionConstraintStatus.BoundaryOverlap,"Constraint overlaps a region boundary edge.");
                    if(hit.Kind==ExactSegment2IntersectionKind.Point && !hit.Point.Equals(cut.Start) && !hit.Point.Equals(cut.End))
                        return new ExactRegionConstraintResult(ExactRegionConstraintStatus.CrossesBoundary,"Constraint crosses a region boundary away from its endpoints.");
                }
            }
            ExactVector2 midpoint=(constraint.Start+constraint.End)*(new ExactRational(1)/new ExactRational(2));
            if(region.Locate(midpoint)!=ExactRegionPointLocation.Inside)
                return new ExactRegionConstraintResult(ExactRegionConstraintStatus.OutsideRegion,"Constraint midpoint is not strictly inside the region.");
            return new ExactRegionConstraintResult(ExactRegionConstraintStatus.Accepted,string.Empty);
        }
    }

    public sealed class ExactPlanarRegionCertificate
    {
        public int SourceFaceId { get; private set; }
        public int BoundaryLoopCount { get; private set; }
        public int HoleCount { get { return BoundaryLoopCount-1; } }
        public ExactRational SignedArea2 { get; private set; }
        internal ExactPlanarRegionCertificate(int id,int loops,ExactRational area) { SourceFaceId=id; BoundaryLoopCount=loops; SignedArea2=area; }
    }
    public static class ExactPlanarRegionCertifier
    {
        public static ExactPlanarRegionCertificate Certify(int sourceFaceId,ExactPlanarRegion region)
        {
            if(region==null) throw new ArgumentNullException(nameof(region));
            ExactRational area=ExactPlanarRegionBuilder.SignedArea2(region.OuterBoundary);
            for(int i=0;i<region.HoleCount;i++) area+=ExactPlanarRegionBuilder.SignedArea2(region.GetHole(i));
            if(area.Sign<=0) throw new InvalidOperationException("Region certificate rejected: net oriented area must be strictly positive.");
            return new ExactPlanarRegionCertificate(sourceFaceId,region.BoundaryLoopCount,area);
        }
    }
}
