using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactPlanarDcelStatus
    {
        Success = 0,
        InvalidInput = 1,
        NonPlanarArrangement = 2,
        ConstraintOutsideRegion = 3,
        ConstraintBoundaryOverlap = 4,
        ConstraintCrossesBoundary = 5,
        InvalidConstraintNetwork = 6,
        RegionCertificationFailed = 7
    }

    public sealed class ExactPlanarDcelVertex
    {
        private readonly int[] outgoingHalfEdges;
        public int Id { get; private set; }
        public ExactVector2 Position { get; private set; }
        public IReadOnlyList<int> OutgoingHalfEdgeIds { get { return Array.AsReadOnly(outgoingHalfEdges); } }

        internal ExactPlanarDcelVertex(int id, ExactVector2 position, List<int> outgoing)
        {
            Id = id;
            Position = position;
            outgoingHalfEdges = outgoing.ToArray();
        }
    }

    public sealed class ExactPlanarDcelHalfEdge
    {
        public int Id { get; private set; }
        public int OriginVertexId { get; private set; }
        public int TargetVertexId { get; private set; }
        public int TwinId { get; private set; }
        public int NextId { get; private set; }
        public int PreviousId { get; private set; }
        public int ArrangementEdgeIndex { get; private set; }
        public int BoundaryWalkId { get; internal set; }

        internal ExactPlanarDcelHalfEdge(int id, int origin, int target, int twin, int edge)
        {
            Id = id;
            OriginVertexId = origin;
            TargetVertexId = target;
            TwinId = twin;
            ArrangementEdgeIndex = edge;
            NextId = -1;
            PreviousId = -1;
            BoundaryWalkId = -1;
        }

        internal void SetNext(int id) { NextId = id; }
        internal void SetPrevious(int id) { PreviousId = id; }
    }

    /// <summary>
    /// One closed boundary walk in the DCEL permutation. A walk may repeat vertices or edges
    /// (for example, a bridge joining an outer loop to a hole); such repetitions are retained.
    /// </summary>
    public sealed class ExactPlanarDcelBoundaryWalk
    {
        private readonly int[] halfEdgeIds;
        private readonly ExactVector2[] points;
        private readonly int[] arrangementEdgeIndices;
        public int Id { get; private set; }
        public IReadOnlyList<int> HalfEdgeIds { get { return Array.AsReadOnly(halfEdgeIds); } }
        public IReadOnlyList<ExactVector2> Points { get { return Array.AsReadOnly(points); } }
        public IReadOnlyList<int> ArrangementEdgeIndices { get { return Array.AsReadOnly(arrangementEdgeIndices); } }
        public ExactRational SignedArea2 { get; private set; }
        public bool HasNonZeroArea { get { return !SignedArea2.IsZero; } }
        public int OrientationSign { get { return SignedArea2.Sign; } }

        internal ExactPlanarDcelBoundaryWalk(int id, List<int> halfEdges,
            List<ExactVector2> positions, List<int> edgeIndices, ExactRational area2)
        {
            Id = id;
            halfEdgeIds = halfEdges.ToArray();
            points = positions.ToArray();
            arrangementEdgeIndices = edgeIndices.ToArray();
            SignedArea2 = area2;
        }
    }

    public sealed class ExactPlanarDcel
    {
        private readonly ExactPlanarDcelVertex[] vertices;
        private readonly ExactPlanarDcelHalfEdge[] halfEdges;
        private readonly ExactPlanarDcelBoundaryWalk[] boundaryWalks;

        public int SourceFaceId { get; private set; }
        public int SourceOrientationSign { get; private set; }
        public ExactPlanarArrangement Arrangement { get; private set; }
        public IReadOnlyList<ExactPlanarDcelVertex> Vertices { get { return Array.AsReadOnly(vertices); } }
        public IReadOnlyList<ExactPlanarDcelHalfEdge> HalfEdges { get { return Array.AsReadOnly(halfEdges); } }
        public IReadOnlyList<ExactPlanarDcelBoundaryWalk> BoundaryWalks { get { return Array.AsReadOnly(boundaryWalks); } }
        public int ConnectedComponentCount { get; private set; }

        internal ExactPlanarDcel(int sourceFaceId, int sourceOrientationSign,
            ExactPlanarArrangement arrangement, List<ExactPlanarDcelVertex> v,
            List<ExactPlanarDcelHalfEdge> h, List<ExactPlanarDcelBoundaryWalk> w, int components)
        {
            SourceFaceId = sourceFaceId;
            SourceOrientationSign = sourceOrientationSign < 0 ? -1 : 1;
            Arrangement = arrangement;
            vertices = v.ToArray();
            halfEdges = h.ToArray();
            boundaryWalks = w.ToArray();
            ConnectedComponentCount = components;
        }
    }

    public sealed class ExactPlanarDcelBuildResult
    {
        public ExactPlanarDcelStatus Status { get; private set; }
        public string Diagnostic { get; private set; }
        public ExactPlanarDcel Dcel { get; private set; }
        public ExactPlanarArrangement Arrangement { get; private set; }
        public bool IsSuccess { get { return Status == ExactPlanarDcelStatus.Success && Dcel != null; } }

        internal ExactPlanarDcelBuildResult(ExactPlanarDcelStatus status, string diagnostic,
            ExactPlanarArrangement arrangement, ExactPlanarDcel dcel)
        {
            Status = status;
            Diagnostic = diagnostic ?? string.Empty;
            Arrangement = arrangement;
            Dcel = dcel;
        }
    }

    /// <summary>
    /// Builds an exact DCEL permutation from a fully noded planar arrangement. The builder
    /// validates atomic edges, exact angular order, reciprocal twins, next/previous permutation,
    /// closed boundary walks and the planar Euler walk count.
    /// </summary>
    public static class ExactPlanarDcelBuilder
    {
        private sealed class HalfEdgeDraft
        {
            public int Id;
            public int Origin;
            public int Target;
            public int Twin;
            public int Edge;
            public int Next = -1;
            public int Previous = -1;
        }

        public static ExactPlanarDcelBuildResult Build(ExactPlanarArrangement arrangement)
        {
            return BuildCore(-1, 1, arrangement);
        }

        /// <summary>
        /// Builds the DCEL from all outer/hole loops and an exact constraint network. Constraints
        /// may join any pair of region boundary loops, including outer-to-hole and hole-to-hole.
        /// Every connected network must attach to at least two distinct region-boundary vertices;
        /// dangling wires and isolated internal loops are rejected.
        /// </summary>
        public static ExactPlanarDcelBuildResult BuildRegion(int sourceFaceId, ExactPlanarRegion region,
            IList<ExactSurfaceConstraint> constraints)
        {
            if (region == null || constraints == null)
                return Fail(ExactPlanarDcelStatus.InvalidInput, "A validated region and non-null constraint list are required.", null);

            try { ExactPlanarRegionCertifier.Certify(sourceFaceId, region); }
            catch (InvalidOperationException ex)
            {
                return Fail(ExactPlanarDcelStatus.RegionCertificationFailed,
                    "Source region certification failed: " + ex.Message, null);
            }

            var segments = new List<ExactSegment2>();
            AddLoop(region.OuterBoundary, segments);
            for (int i = 0; i < region.HoleCount; i++) AddLoop(region.GetHole(i), segments);
            int boundarySegmentCount = segments.Count;

            for (int i = 0; i < constraints.Count; i++)
            {
                ExactSurfaceConstraint constraint = constraints[i];
                if (constraint == null)
                    return Fail(ExactPlanarDcelStatus.InvalidInput, "Constraint list contains null at index " + i + ".", null);

                ExactRegionPointLocation startLocation = region.Locate(constraint.Start);
                ExactRegionPointLocation endLocation = region.Locate(constraint.End);
                if (startLocation == ExactRegionPointLocation.Outside || endLocation == ExactRegionPointLocation.Outside)
                    return Fail(ExactPlanarDcelStatus.ConstraintOutsideRegion,
                        "Constraint " + constraint.SourceId + " has an endpoint outside the material region.", null);

                var cut = new ExactSegment2(constraint.Start, constraint.End);
                for (int edgeIndex = 0; edgeIndex < boundarySegmentCount; edgeIndex++)
                {
                    ExactSegment2Intersection hit = ExactSegment2IntersectionClassifier.Classify(cut, segments[edgeIndex]);
                    if (hit.Kind == ExactSegment2IntersectionKind.OverlapSegment)
                        return Fail(ExactPlanarDcelStatus.ConstraintBoundaryOverlap,
                            "Constraint " + constraint.SourceId + " overlaps a region boundary edge.", null);
                    if (hit.Kind == ExactSegment2IntersectionKind.Point &&
                        !hit.Point.Equals(cut.Start) && !hit.Point.Equals(cut.End))
                        return Fail(ExactPlanarDcelStatus.ConstraintCrossesBoundary,
                            "Constraint " + constraint.SourceId + " crosses a boundary loop away from its endpoints.", null);
                }

                ExactVector2 midpoint = (constraint.Start + constraint.End) * (ExactRational.One / new ExactRational(2));
                if (region.Locate(midpoint) != ExactRegionPointLocation.Inside)
                    return Fail(ExactPlanarDcelStatus.ConstraintOutsideRegion,
                        "Constraint " + constraint.SourceId + " does not have a strictly interior midpoint.", null);
                segments.Add(cut);
            }

            ExactPlanarArrangement arrangement = ExactPlanarArrangementBuilder.Build(segments);
            string networkDiagnostic;
            if (!ValidateNetworks(region, boundarySegmentCount, arrangement, out networkDiagnostic))
                return Fail(ExactPlanarDcelStatus.InvalidConstraintNetwork, networkDiagnostic, arrangement);

            return BuildCore(sourceFaceId, region.SourceOrientationSign, arrangement);
        }

        private static void AddLoop(IReadOnlyList<ExactVector2> loop, List<ExactSegment2> segments)
        {
            for (int i = 0; i < loop.Count; i++)
                segments.Add(new ExactSegment2(loop[i], loop[(i + 1) % loop.Count]));
        }

        private static ExactPlanarDcelBuildResult BuildCore(int sourceFaceId, int sourceOrientationSign,
            ExactPlanarArrangement arrangement)
        {
            if (arrangement == null)
                return Fail(ExactPlanarDcelStatus.InvalidInput, "Arrangement is required.", null);

            int vertexCount = arrangement.Vertices.Count;
            int edgeCount = arrangement.Edges.Count;
            var vertexIndex = new Dictionary<ExactVector2, int>();
            var outgoing = new List<int>[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                ExactVector2 position = arrangement.Vertices[i].Position;
                if (vertexIndex.ContainsKey(position))
                    return Fail(ExactPlanarDcelStatus.NonPlanarArrangement, "Arrangement contains duplicate vertex coordinates.", arrangement);
                vertexIndex.Add(position, i);
                outgoing[i] = new List<int>();
            }

            var drafts = new List<HalfEdgeDraft>(edgeCount * 2);
            var uniqueEdges = new HashSet<ExactSegment2>();
            for (int i = 0; i < edgeCount; i++)
            {
                ExactSegment2 segment = arrangement.Edges[i].Segment;
                if (segment.Start.Equals(segment.End) || !uniqueEdges.Add(segment))
                    return Fail(ExactPlanarDcelStatus.NonPlanarArrangement, "Arrangement contains a zero-length or duplicate edge.", arrangement);
                int a, b;
                if (!vertexIndex.TryGetValue(segment.Start, out a) || !vertexIndex.TryGetValue(segment.End, out b))
                    return Fail(ExactPlanarDcelStatus.NonPlanarArrangement, "An edge endpoint is missing from the arrangement vertex table.", arrangement);
                int forward = drafts.Count;
                int reverse = forward + 1;
                drafts.Add(new HalfEdgeDraft { Id = forward, Origin = a, Target = b, Twin = reverse, Edge = i });
                drafts.Add(new HalfEdgeDraft { Id = reverse, Origin = b, Target = a, Twin = forward, Edge = i });
                outgoing[a].Add(forward);
                outgoing[b].Add(reverse);
            }

            string atomicDiagnostic;
            if (!ValidateAtomicEdges(arrangement, out atomicDiagnostic))
                return Fail(ExactPlanarDcelStatus.NonPlanarArrangement, atomicDiagnostic, arrangement);
            for (int v = 0; v < outgoing.Length; v++)
                if (outgoing[v].Count == 0)
                    return Fail(ExactPlanarDcelStatus.NonPlanarArrangement,
                        "Arrangement contains an isolated vertex with no incident edge.", arrangement);

            for (int v = 0; v < outgoing.Length; v++)
            {
                int vertex = v;
                outgoing[v].Sort((left, right) => CompareDirections(
                    arrangement.Vertices[drafts[left].Target].Position - arrangement.Vertices[vertex].Position,
                    arrangement.Vertices[drafts[right].Target].Position - arrangement.Vertices[vertex].Position));
                for (int i = 1; i < outgoing[v].Count; i++)
                {
                    ExactVector2 previous = arrangement.Vertices[drafts[outgoing[v][i - 1]].Target].Position - arrangement.Vertices[v].Position;
                    ExactVector2 current = arrangement.Vertices[drafts[outgoing[v][i]].Target].Position - arrangement.Vertices[v].Position;
                    if (ExactVector2.Cross(previous, current).IsZero && Dot(previous, current).Sign > 0)
                        return Fail(ExactPlanarDcelStatus.NonPlanarArrangement,
                            "Two outgoing half-edges occupy the same exact ray at vertex " + v + ".", arrangement);
                }
            }

            for (int i = 0; i < drafts.Count; i++)
            {
                HalfEdgeDraft halfEdge = drafts[i];
                List<int> aroundTarget = outgoing[halfEdge.Target];
                int twinPosition = aroundTarget.IndexOf(halfEdge.Twin);
                if (twinPosition < 0 || aroundTarget.Count == 0)
                    return Fail(ExactPlanarDcelStatus.NonPlanarArrangement, "A half-edge twin is absent from its target vertex fan.", arrangement);
                halfEdge.Next = aroundTarget[(twinPosition - 1 + aroundTarget.Count) % aroundTarget.Count];
            }

            for (int i = 0; i < drafts.Count; i++)
            {
                int next = drafts[i].Next;
                if (next < 0 || next >= drafts.Count || drafts[next].Previous != -1)
                    return Fail(ExactPlanarDcelStatus.NonPlanarArrangement,
                        "The next relation is not a one-to-one permutation of half-edges.", arrangement);
                drafts[next].Previous = i;
            }

            var walks = new List<ExactPlanarDcelBoundaryWalk>();
            var visited = new bool[drafts.Count];
            for (int seed = 0; seed < drafts.Count; seed++)
            {
                if (visited[seed]) continue;
                var halfEdgeIds = new List<int>();
                var points = new List<ExactVector2>();
                var edgeIds = new List<int>();
                int current = seed;
                int guard = 0;
                while (true)
                {
                    if (current < 0 || current >= drafts.Count || guard++ > drafts.Count + 1)
                        return Fail(ExactPlanarDcelStatus.NonPlanarArrangement, "Boundary walk escaped the half-edge permutation.", arrangement);
                    if (visited[current])
                    {
                        if (current != seed)
                            return Fail(ExactPlanarDcelStatus.NonPlanarArrangement, "A boundary walk merged into a previously visited walk.", arrangement);
                        break;
                    }
                    visited[current] = true;
                    HalfEdgeDraft h = drafts[current];
                    halfEdgeIds.Add(current);
                    points.Add(arrangement.Vertices[h.Origin].Position);
                    edgeIds.Add(h.Edge);
                    current = h.Next;
                }
                ExactRational area2 = ExactPlanarRegionBuilder.SignedArea2(points);
                int walkId = walks.Count;
                walks.Add(new ExactPlanarDcelBoundaryWalk(walkId, halfEdgeIds, points, edgeIds, area2));
            }

            int components = CountConnectedComponents(outgoing, drafts);
            long expectedWalkCount = (long)edgeCount - vertexCount + 2L * components;
            if (expectedWalkCount != walks.Count)
                return Fail(ExactPlanarDcelStatus.NonPlanarArrangement,
                    "Boundary-walk count violates the planar embedding invariant. Expected " + expectedWalkCount + ", got " + walks.Count + ".", arrangement);

            ExactRational totalArea2 = ExactRational.Zero;
            for (int i = 0; i < walks.Count; i++) totalArea2 += walks[i].SignedArea2;
            if (!totalArea2.IsZero)
                return Fail(ExactPlanarDcelStatus.NonPlanarArrangement,
                    "The signed area sum over all oriented boundary walks is not zero.", arrangement);

            var halfEdges = new List<ExactPlanarDcelHalfEdge>(drafts.Count);
            for (int i = 0; i < drafts.Count; i++)
            {
                HalfEdgeDraft d = drafts[i];
                halfEdges.Add(new ExactPlanarDcelHalfEdge(d.Id, d.Origin, d.Target, d.Twin, d.Edge));
                halfEdges[i].SetNext(d.Next);
                halfEdges[i].SetPrevious(d.Previous);
            }
            for (int w = 0; w < walks.Count; w++)
            {
                IReadOnlyList<int> ids = walks[w].HalfEdgeIds;
                for (int i = 0; i < ids.Count; i++) halfEdges[ids[i]].BoundaryWalkId = w;
            }

            var vertices = new List<ExactPlanarDcelVertex>(vertexCount);
            for (int i = 0; i < vertexCount; i++)
                vertices.Add(new ExactPlanarDcelVertex(i, arrangement.Vertices[i].Position, outgoing[i]));

            var dcel = new ExactPlanarDcel(sourceFaceId, sourceOrientationSign, arrangement,
                vertices, halfEdges, walks, components);
            return new ExactPlanarDcelBuildResult(ExactPlanarDcelStatus.Success, string.Empty, arrangement, dcel);
        }

        private static bool ValidateAtomicEdges(ExactPlanarArrangement arrangement, out string diagnostic)
        {
            diagnostic = string.Empty;
            for (int i = 0; i < arrangement.Edges.Count; i++)
            for (int j = i + 1; j < arrangement.Edges.Count; j++)
            {
                ExactSegment2 a = arrangement.Edges[i].Segment;
                ExactSegment2 b = arrangement.Edges[j].Segment;
                ExactSegment2Intersection hit = ExactSegment2IntersectionClassifier.Classify(a, b);
                if (hit.Kind == ExactSegment2IntersectionKind.None) continue;
                if (hit.Kind == ExactSegment2IntersectionKind.OverlapSegment)
                {
                    diagnostic = "Arrangement contains overlapping atomic edges " + i + " and " + j + ".";
                    return false;
                }
                bool endpointA = hit.Point.Equals(a.Start) || hit.Point.Equals(a.End);
                bool endpointB = hit.Point.Equals(b.Start) || hit.Point.Equals(b.End);
                if (!endpointA || !endpointB)
                {
                    diagnostic = "Arrangement is not fully noded at the intersection of edges " + i + " and " + j + ".";
                    return false;
                }
            }
            return true;
        }

        private static int CountConnectedComponents(List<int>[] outgoing, List<HalfEdgeDraft> halfEdges)
        {
            var visited = new bool[outgoing.Length];
            int components = 0;
            for (int seed = 0; seed < outgoing.Length; seed++)
            {
                if (visited[seed]) continue;
                if (outgoing[seed].Count == 0)
                {
                    visited[seed] = true;
                    continue;
                }
                components++;
                var queue = new Queue<int>();
                queue.Enqueue(seed);
                visited[seed] = true;
                while (queue.Count > 0)
                {
                    int vertex = queue.Dequeue();
                    for (int i = 0; i < outgoing[vertex].Count; i++)
                    {
                        int target = halfEdges[outgoing[vertex][i]].Target;
                        if (!visited[target])
                        {
                            visited[target] = true;
                            queue.Enqueue(target);
                        }
                    }
                }
            }
            return components;
        }

        private static bool ValidateNetworks(ExactPlanarRegion region, int boundarySegmentCount,
            ExactPlanarArrangement arrangement, out string diagnostic)
        {
            diagnostic = string.Empty;
            if (arrangement == null || arrangement.Vertices.Count == 0) return true;
            var vertexIndex = new Dictionary<ExactVector2, int>();
            for (int i = 0; i < arrangement.Vertices.Count; i++) vertexIndex.Add(arrangement.Vertices[i].Position, i);
            var adjacency = new List<int>[arrangement.Vertices.Count];
            for (int i = 0; i < adjacency.Length; i++) adjacency[i] = new List<int>();

            for (int e = 0; e < arrangement.Edges.Count; e++)
            {
                ExactPlanarArrangementEdge edge = arrangement.Edges[e];
                bool isConstraint = false;
                for (int k = 0; k < edge.SourceSegmentIndices.Count; k++)
                {
                    if (edge.SourceSegmentIndices[k] >= boundarySegmentCount)
                    {
                        isConstraint = true;
                        break;
                    }
                }
                if (!isConstraint) continue;
                int a = vertexIndex[edge.Segment.Start];
                int b = vertexIndex[edge.Segment.End];
                adjacency[a].Add(b);
                adjacency[b].Add(a);
            }

            var visited = new bool[adjacency.Length];
            for (int seed = 0; seed < adjacency.Length; seed++)
            {
                if (visited[seed] || adjacency[seed].Count == 0) continue;
                var queue = new Queue<int>();
                queue.Enqueue(seed);
                visited[seed] = true;
                var attachments = new HashSet<int>();
                while (queue.Count > 0)
                {
                    int v = queue.Dequeue();
                    ExactRegionPointLocation location = region.Locate(arrangement.Vertices[v].Position);
                    if (location == ExactRegionPointLocation.Boundary) attachments.Add(v);
                    else if (adjacency[v].Count < 2)
                    {
                        diagnostic = "Constraint network has an interior degree-1 endpoint; dangling wires are not face cuts.";
                        return false;
                    }
                    for (int n = 0; n < adjacency[v].Count; n++)
                    {
                        int next = adjacency[v][n];
                        if (!visited[next])
                        {
                            visited[next] = true;
                            queue.Enqueue(next);
                        }
                    }
                }
                if (attachments.Count < 2)
                {
                    diagnostic = "Each connected constraint network must attach to at least two distinct boundary vertices across the region loops.";
                    return false;
                }
            }
            return true;
        }

        private static int CompareDirections(ExactVector2 a, ExactVector2 b)
        {
            int halfA = (a.Y.Sign > 0 || (a.Y.IsZero && a.X.Sign >= 0)) ? 0 : 1;
            int halfB = (b.Y.Sign > 0 || (b.Y.IsZero && b.X.Sign >= 0)) ? 0 : 1;
            if (halfA != halfB) return halfA.CompareTo(halfB);
            int crossSign = ExactVector2.Cross(a, b).Sign;
            if (crossSign != 0) return -crossSign;
            ExactRational lengthA = a.X * a.X + a.Y * a.Y;
            ExactRational lengthB = b.X * b.X + b.Y * b.Y;
            return lengthA.CompareTo(lengthB);
        }

        private static ExactRational Dot(ExactVector2 a, ExactVector2 b)
        {
            return a.X * b.X + a.Y * b.Y;
        }

        private static ExactPlanarDcelBuildResult Fail(ExactPlanarDcelStatus status, string diagnostic,
            ExactPlanarArrangement arrangement)
        {
            return new ExactPlanarDcelBuildResult(status, diagnostic, arrangement, null);
        }
    }
}
