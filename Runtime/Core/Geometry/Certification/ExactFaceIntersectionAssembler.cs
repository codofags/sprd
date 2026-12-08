using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>One local triangle-pair result with stable source face/triangle identities.</summary>
    public sealed class ExactTrianglePairWitness
    {
        public TopologyId FaceIdA { get; private set; }
        public TopologyId FaceIdB { get; private set; }
        public int TriangleIdA { get; private set; }
        public int TriangleIdB { get; private set; }
        public ExactVector3 A0 { get; private set; }
        public ExactVector3 A1 { get; private set; }
        public ExactVector3 A2 { get; private set; }
        public ExactVector3 B0 { get; private set; }
        public ExactVector3 B1 { get; private set; }
        public ExactVector3 B2 { get; private set; }
        public ExactIntersectionResult Intersection { get; private set; }

        public ExactTrianglePairWitness(TopologyId faceA, TopologyId faceB, int triangleA, int triangleB,
            ExactVector3 a0, ExactVector3 a1, ExactVector3 a2, ExactVector3 b0, ExactVector3 b1, ExactVector3 b2)
        {
            if (!faceA.IsValid || !faceB.IsValid) throw new ArgumentException("Source face IDs must be valid.");
            if (triangleA < 0 || triangleB < 0) throw new ArgumentOutOfRangeException("Triangle IDs must be non-negative.");
            FaceIdA = faceA; FaceIdB = faceB; TriangleIdA = triangleA; TriangleIdB = triangleB;
            A0 = a0; A1 = a1; A2 = a2; B0 = b0; B1 = b1; B2 = b2;
            Intersection = ExactTriangleIntersection.Classify(a0, a1, a2, b0, b1, b2);
        }
    }

    public sealed class ExactFaceIntersectionAreaPatch
    {
        private readonly ExactVector3[] vertices;
        private readonly ExactIntersectionProvenance[] provenance;
        public TopologyId FaceIdA { get; private set; }
        public TopologyId FaceIdB { get; private set; }
        public int TriangleIdA { get; private set; }
        public int TriangleIdB { get; private set; }
        public ExactIntersectionKind Kind { get; private set; }
        public IReadOnlyList<ExactVector3> Vertices { get { return Array.AsReadOnly(vertices); } }
        public IReadOnlyList<ExactIntersectionProvenance> VertexProvenance { get { return Array.AsReadOnly(provenance); } }
        internal ExactFaceIntersectionAreaPatch(ExactTrianglePairWitness w, List<ExactVector3> points, List<ExactIntersectionProvenance> p)
        { FaceIdA=w.FaceIdA; FaceIdB=w.FaceIdB; TriangleIdA=w.TriangleIdA; TriangleIdB=w.TriangleIdB; Kind=w.Intersection.Kind; vertices=points.ToArray(); provenance=p.ToArray(); }
    }

    public sealed class ExactFaceIntersection
    {
        private readonly ExactContactChain[] chains;
        private readonly ExactVector3[] isolatedPoints;
        private readonly ExactIntersectionProvenance[] pointProvenance;
        private readonly ExactFaceIntersectionAreaPatch[] areaPatches;
        private readonly ExactContactSegmentWitness[] triangleSegmentWitnesses;
        public TopologyId FaceIdA { get; private set; }
        public TopologyId FaceIdB { get; private set; }
        public IReadOnlyList<ExactContactChain> Chains { get { return Array.AsReadOnly(chains); } }
        public IReadOnlyList<ExactVector3> IsolatedPoints { get { return Array.AsReadOnly(isolatedPoints); } }
        public IReadOnlyList<ExactIntersectionProvenance> PointProvenance { get { return Array.AsReadOnly(pointProvenance); } }
        public IReadOnlyList<ExactFaceIntersectionAreaPatch> AreaPatches { get { return Array.AsReadOnly(areaPatches); } }
        public IReadOnlyList<ExactContactSegmentWitness> TriangleSegmentWitnesses { get { return Array.AsReadOnly(triangleSegmentWitnesses); } }
        public bool HasArea { get { return areaPatches.Length != 0; } }
        internal ExactFaceIntersection(TopologyId a, TopologyId b, List<ExactContactChain> c, List<ExactVector3> p,
            List<ExactIntersectionProvenance> pp, List<ExactFaceIntersectionAreaPatch> area, List<ExactContactSegmentWitness> rawSegments)
        { FaceIdA=a; FaceIdB=b; chains=c.ToArray(); isolatedPoints=p.ToArray(); pointProvenance=pp.ToArray(); areaPatches=area.ToArray(); triangleSegmentWitnesses=rawSegments.ToArray(); }
    }

    /// <summary>
    /// Assembles exact triangle-pair witnesses into face-pair objects. It preserves local area patches
    /// separately (no unproven polygon union), deduplicates exact isolated points, and delegates segment
    /// connectivity/branch classification to ExactContactChainBuilder.
    /// </summary>
    public static class ExactFaceIntersectionAssembler
    {
        private sealed class FacePair
        {
            public TopologyId A, B;
            public readonly List<ExactContactSegmentWitness> Segments = new List<ExactContactSegmentWitness>();
            public readonly List<ExactVector3> Points = new List<ExactVector3>();
            public readonly List<ExactIntersectionProvenance> PointProvenance = new List<ExactIntersectionProvenance>();
            public readonly List<ExactFaceIntersectionAreaPatch> Areas = new List<ExactFaceIntersectionAreaPatch>();
        }

        public static IReadOnlyList<ExactFaceIntersection> Assemble(IEnumerable<ExactTrianglePairWitness> witnesses)
        {
            if (witnesses == null) throw new ArgumentNullException(nameof(witnesses));
            var groups = new List<FacePair>();
            foreach (ExactTrianglePairWitness w in witnesses)
            {
                if (w == null) throw new ArgumentException("Witness collection contains null.", nameof(witnesses));
                ExactIntersectionResult hit = w.Intersection;
                // Empty witnesses must not materialize an otherwise empty face-pair group.
                if (hit.Kind == ExactIntersectionKind.Empty) continue;
                FacePair g = Find(groups, w.FaceIdA, w.FaceIdB);
                if (g == null) { g = new FacePair { A=w.FaceIdA, B=w.FaceIdB }; groups.Add(g); }
                if (hit.Kind == ExactIntersectionKind.Point)
                {
                    AddPoint(g, w, hit.Points[0]);
                }
                else if (hit.Kind == ExactIntersectionKind.Segment)
                {
                    AddSegment(g, w, hit.Points[0], hit.Points[1]);
                }
                else if (hit.Kind == ExactIntersectionKind.Area || hit.Kind == ExactIntersectionKind.Coincident)
                {
                    var p = new List<ExactVector3>(); var provenance = new List<ExactIntersectionProvenance>();
                    for (int i=0;i<hit.Points.Count;i++) { p.Add(hit.Points[i]); provenance.Add(CreateProvenance(w, hit.Points[i])); }
                    g.Areas.Add(new ExactFaceIntersectionAreaPatch(w,p,provenance));
                }
                else throw new InvalidOperationException("Unknown exact triangle intersection kind.");
            }
            groups.Sort((x,y)=>{ int c=x.A.CompareTo(y.A); return c!=0?c:x.B.CompareTo(y.B); });
            var output = new List<ExactFaceIntersection>();
            for (int i=0;i<groups.Count;i++)
            {
                FacePair g=groups[i];
                var uniqueSegments = new List<ExactContactSegmentWitness>();
                for (int s=0;s<g.Segments.Count;s++)
                {
                    bool duplicate=false;
                    for(int k=0;k<uniqueSegments.Count;k++) if(uniqueSegments[k].Segment.Equals(g.Segments[s].Segment)) { duplicate=true; break; }
                    if(!duplicate) uniqueSegments.Add(g.Segments[s]);
                }
                IReadOnlyList<ExactContactChain> built=ExactContactChainBuilder.Build(uniqueSegments);
                var chains=new List<ExactContactChain>(built);
                output.Add(new ExactFaceIntersection(g.A,g.B,chains,g.Points,g.PointProvenance,g.Areas,g.Segments));
            }
            return output.AsReadOnly();
        }

        private static void AddSegment(FacePair g, ExactTrianglePairWitness w, ExactVector3 a, ExactVector3 b)
        {
            if (a.Equals(b)) { AddPoint(g,w,a); return; }
            var segment=new ExactSegment3(a,b);
            ExactIntersectionProvenance pa=CreateProvenance(w,segment.Start), pb=CreateProvenance(w,segment.End);
            g.Segments.Add(new ExactContactSegmentWitness(segment,w.FaceIdA,w.FaceIdB,w.TriangleIdA,w.TriangleIdB,pa,pb));
        }
        private static void AddPoint(FacePair g, ExactTrianglePairWitness w, ExactVector3 point)
        {
            ExactIntersectionProvenance p=CreateProvenance(w,point);
            for(int i=0;i<g.Points.Count;i++) if(g.Points[i].Equals(point))
            {
                for(int j=0;j<g.PointProvenance.Count;j++) if(g.PointProvenance[j].Equals(p)) return;
                g.PointProvenance.Add(p); return;
            }
            g.Points.Add(point); g.PointProvenance.Add(p);
        }
        private static ExactIntersectionProvenance CreateProvenance(ExactTrianglePairWitness w, ExactVector3 p)
        {
            ExactPointProvenance a,b;
            if(!ExactPointProvenance.TryCreateTriangle(p,w.A0,w.A1,w.A2,0,(int)w.TriangleIdA,out a) ||
               !ExactPointProvenance.TryCreateTriangle(p,w.B0,w.B1,w.B2,1,(int)w.TriangleIdB,out b) ||
               !ExactIntersectionProvenance.TryCreate(p,a,b,out ExactIntersectionProvenance result))
                throw new InvalidOperationException("Intersection point could not be certified against both source triangles.");
            return result;
        }
        private static FacePair Find(List<FacePair> groups,TopologyId a,TopologyId b)
        { for(int i=0;i<groups.Count;i++) if(groups[i].A==a && groups[i].B==b) return groups[i]; return null; }
    }
}
