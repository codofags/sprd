using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactContactChainKind
    {
        Open = 0,
        Closed = 1,
        Branched = 2
    }

    /// <summary>One exact segment witness and its two independent triangle-intersection endpoint witnesses.</summary>
    public sealed class ExactContactSegmentWitness
    {
        public ExactSegment3 Segment { get; private set; }
        public TopologyId FaceIdA { get; private set; }
        public TopologyId FaceIdB { get; private set; }
        public int TriangleIdA { get; private set; }
        public int TriangleIdB { get; private set; }
        public ExactIntersectionProvenance StartProvenance { get; private set; }
        public ExactIntersectionProvenance EndProvenance { get; private set; }

        public ExactContactSegmentWitness(ExactSegment3 segment, TopologyId faceIdA, TopologyId faceIdB,
            int triangleIdA, int triangleIdB, ExactIntersectionProvenance start, ExactIntersectionProvenance end)
        {
            if (!faceIdA.IsValid || !faceIdB.IsValid) throw new ArgumentException("Both source face IDs must be valid.");
            if (triangleIdA < 0 || triangleIdB < 0) throw new ArgumentOutOfRangeException("Triangle IDs must be non-negative.");
            if (!start.Point.Position.Equals(segment.Start) || !end.Point.Position.Equals(segment.End))
                throw new ArgumentException("Endpoint provenance must match the canonical exact segment endpoints.");
            Segment = segment; FaceIdA = faceIdA; FaceIdB = faceIdB;
            TriangleIdA = triangleIdA; TriangleIdB = triangleIdB;
            StartProvenance = start; EndProvenance = end;
        }
    }

    public sealed class ExactContactChain
    {
        private readonly ExactVector3[] vertices;
        private readonly ExactContactSegmentWitness[] segments;
        private readonly IReadOnlyList<ExactIntersectionProvenance>[] nodeProvenance;
        public ExactContactChainKind Kind { get; private set; }
        public TopologyId FaceIdA { get; private set; }
        public TopologyId FaceIdB { get; private set; }
        public IReadOnlyList<ExactVector3> Vertices { get { return Array.AsReadOnly(vertices); } }
        public IReadOnlyList<ExactContactSegmentWitness> Segments { get { return Array.AsReadOnly(segments); } }
        public int BranchVertexCount { get; private set; }
        public IReadOnlyList<IReadOnlyList<ExactIntersectionProvenance>> NodeProvenance { get { return Array.AsReadOnly(nodeProvenance); } }

        internal ExactContactChain(ExactContactChainKind kind, TopologyId faceA, TopologyId faceB,
            List<ExactVector3> points, List<ExactContactSegmentWitness> edges,
            List<List<ExactIntersectionProvenance>> provenance, int branches)
        {
            Kind = kind; FaceIdA = faceA; FaceIdB = faceB; BranchVertexCount = branches;
            vertices = points.ToArray(); segments = edges.ToArray(); nodeProvenance = new IReadOnlyList<ExactIntersectionProvenance>[provenance.Count];
            for (int i = 0; i < provenance.Count; i++) nodeProvenance[i] = Array.AsReadOnly(provenance[i].ToArray());
        }
    }

    /// <summary>
    /// Builds exact connected contact components. Connectivity is based only on exact endpoint identity
    /// and a stable ordered source-face pair. Branches are retained as branched components, never guessed
    /// into an arbitrary linear path. The builder does not infer B-Rep edge IDs from triangle indices.
    /// </summary>
    public static class ExactContactChainBuilder
    {
        private sealed class EdgeRecord
        {
            public ExactContactSegmentWitness Witness;
            public int A, B;
            public bool Used;
        }
        private sealed class FacePairGroup
        {
            public TopologyId A, B;
            public readonly List<EdgeRecord> Edges = new List<EdgeRecord>();
            public readonly List<ExactVector3> Points = new List<ExactVector3>();
            public readonly List<List<ExactIntersectionProvenance>> Provenance = new List<List<ExactIntersectionProvenance>>();
        }

        public static IReadOnlyList<ExactContactChain> Build(IEnumerable<ExactContactSegmentWitness> witnesses)
        {
            if (witnesses == null) throw new ArgumentNullException(nameof(witnesses));
            var groups = new List<FacePairGroup>();
            foreach (ExactContactSegmentWitness witness in witnesses)
            {
                if (witness == null) throw new ArgumentException("Contact witness collection contains null.", nameof(witnesses));
                FacePairGroup group = FindGroup(groups, witness.FaceIdA, witness.FaceIdB);
                if (group == null) { group = new FacePairGroup { A = witness.FaceIdA, B = witness.FaceIdB }; groups.Add(group); }
                if (HasDuplicateSegment(group, witness.Segment)) throw new ArgumentException("Duplicate exact contact segment in the same source-face pair.", nameof(witnesses));
                int a = GetPoint(group, witness.Segment.Start, witness.StartProvenance);
                int b = GetPoint(group, witness.Segment.End, witness.EndProvenance);
                group.Edges.Add(new EdgeRecord { Witness = witness, A = a, B = b });
            }

            groups.Sort((x,y) => { int c=x.A.CompareTo(y.A); return c!=0?c:x.B.CompareTo(y.B); });
            for (int g=0;g<groups.Count;g++)
                groups[g].Edges.Sort((x,y) => CompareWitness(x.Witness,y.Witness));
            var result = new List<ExactContactChain>();
            for (int g = 0; g < groups.Count; g++) BuildGroup(groups[g], result);
            return result.AsReadOnly();
        }

        private static void BuildGroup(FacePairGroup group, List<ExactContactChain> output)
        {
            var adjacency = new List<int>[group.Points.Count];
            for (int i = 0; i < adjacency.Length; i++) adjacency[i] = new List<int>();
            for (int i = 0; i < group.Edges.Count; i++)
            { adjacency[group.Edges[i].A].Add(i); adjacency[group.Edges[i].B].Add(i); }
            for (int i=0;i<adjacency.Length;i++)
                adjacency[i].Sort((x,y) => CompareWitness(group.Edges[x].Witness,group.Edges[y].Witness));
            for (int seed = 0; seed < group.Edges.Count; seed++)
            {
                if (group.Edges[seed].Used) continue;
                var componentEdges = new List<int>(); var componentPoints = new List<int>();
                var queue = new Queue<int>(); var seenPoints = new bool[group.Points.Count];
                queue.Enqueue(group.Edges[seed].A); seenPoints[group.Edges[seed].A] = true;
                while (queue.Count > 0)
                {
                    int p = queue.Dequeue(); componentPoints.Add(p);
                    for (int k = 0; k < adjacency[p].Count; k++)
                    {
                        int ei = adjacency[p][k];
                        if (!group.Edges[ei].Used) { group.Edges[ei].Used = true; componentEdges.Add(ei); }
                        int other = group.Edges[ei].A == p ? group.Edges[ei].B : group.Edges[ei].A;
                        if (!seenPoints[other]) { seenPoints[other] = true; queue.Enqueue(other); }
                    }
                }
                int branches = 0, endpoints = 0;
                for (int i = 0; i < componentPoints.Count; i++)
                { int degree = adjacency[componentPoints[i]].Count; if (degree > 2) branches++; if (degree == 1) endpoints++; }
                ExactContactChainKind kind = branches > 0 ? ExactContactChainKind.Branched : (endpoints == 0 ? ExactContactChainKind.Closed : ExactContactChainKind.Open);
                if (kind == ExactContactChainKind.Branched)
                    output.Add(CreateUnordered(group, componentPoints, componentEdges, kind, branches));
                else
                    output.Add(CreateOrdered(group, adjacency, componentPoints, componentEdges, kind));
            }
        }

        private static ExactContactChain CreateUnordered(FacePairGroup group, List<int> points, List<int> edges, ExactContactChainKind kind, int branches)
        {
            points.Sort((x,y) => ExactSegmentChainNormalizer.ComparePoints(group.Points[x], group.Points[y]));
            edges.Sort((x,y) => CompareWitness(group.Edges[x].Witness, group.Edges[y].Witness));
            return Make(group, points, edges, kind, branches);
        }

        private static ExactContactChain CreateOrdered(FacePairGroup group, List<int>[] adjacency,
            List<int> componentPoints, List<int> componentEdges, ExactContactChainKind kind)
        {
            int start = -1;
            for (int i = 0; i < componentPoints.Count; i++)
            {
                int p = componentPoints[i];
                if (kind == ExactContactChainKind.Open && adjacency[p].Count == 1 &&
                    (start < 0 || ExactSegmentChainNormalizer.ComparePoints(group.Points[p], group.Points[start]) < 0)) start = p;
            }
            if (start < 0) { start = componentPoints[0]; for (int i=1;i<componentPoints.Count;i++) if (ExactSegmentChainNormalizer.ComparePoints(group.Points[componentPoints[i]], group.Points[start])<0) start=componentPoints[i]; }
            var orderedPoints = new List<int>(); var orderedEdges = new List<int>();
            int current = start, previousEdge = -1;
            while (true)
            {
                orderedPoints.Add(current); int nextEdge = -1;
                for (int i = 0; i < adjacency[current].Count; i++)
                { int candidate = adjacency[current][i]; if (candidate != previousEdge && !Contains(orderedEdges, candidate)) { nextEdge = candidate; break; } }
                if (nextEdge < 0) break;
                orderedEdges.Add(nextEdge); EdgeRecord e = group.Edges[nextEdge];
                current = e.A == current ? e.B : e.A; previousEdge = nextEdge;
                if (kind == ExactContactChainKind.Closed && current == start) break;
            }
            return Make(group, orderedPoints, orderedEdges, kind, 0);
        }

        private static ExactContactChain Make(FacePairGroup group, List<int> points, List<int> edges, ExactContactChainKind kind, int branches)
        {
            var p = new List<ExactVector3>(); var prov = new List<List<ExactIntersectionProvenance>>();
            for (int i=0;i<points.Count;i++) { p.Add(group.Points[points[i]]); prov.Add(group.Provenance[points[i]]); }
            var e = new List<ExactContactSegmentWitness>(); for (int i=0;i<edges.Count;i++) e.Add(group.Edges[edges[i]].Witness);
            return new ExactContactChain(kind, group.A, group.B, p, e, prov, branches);
        }

        private static int GetPoint(FacePairGroup group, ExactVector3 point, ExactIntersectionProvenance provenance)
        {
            for (int i=0;i<group.Points.Count;i++) if (group.Points[i].Equals(point))
            { if (!ContainsProvenance(group.Provenance[i], provenance)) group.Provenance[i].Add(provenance); return i; }
            group.Points.Add(point); group.Provenance.Add(new List<ExactIntersectionProvenance> { provenance }); return group.Points.Count-1;
        }
        private static FacePairGroup FindGroup(List<FacePairGroup> groups, TopologyId a, TopologyId b)
        { for(int i=0;i<groups.Count;i++) if(groups[i].A==a && groups[i].B==b) return groups[i]; return null; }
        private static bool HasDuplicateSegment(FacePairGroup g, ExactSegment3 s)
        { for(int i=0;i<g.Edges.Count;i++) if(g.Edges[i].Witness.Segment.Equals(s)) return true; return false; }
        private static bool ContainsProvenance(List<ExactIntersectionProvenance> list, ExactIntersectionProvenance p)
        { for(int i=0;i<list.Count;i++) if(list[i].Equals(p)) return true; return false; }
        private static bool Contains(List<int> list, int value) { for(int i=0;i<list.Count;i++) if(list[i]==value) return true; return false; }
        private static int CompareWitness(ExactContactSegmentWitness a, ExactContactSegmentWitness b)
        { int c=ExactSegmentChainNormalizer.ComparePoints(a.Segment.Start,b.Segment.Start); return c!=0?c:ExactSegmentChainNormalizer.ComparePoints(a.Segment.End,b.Segment.End); }
    }
}
