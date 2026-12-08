using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactSurfaceArrangementStatus
    {
        Success = 0,
        InvalidInput = 1,
        UnsupportedConstraint = 2,
        NonSimpleBoundary = 3,
        NonManifoldArrangement = 4
    }

    public sealed class ExactSurfaceConstraint
    {
        public ExactVector2 Start { get; private set; }
        public ExactVector2 End { get; private set; }
        public int SourceId { get; private set; }
        public ExactSurfaceConstraint(ExactVector2 start, ExactVector2 end, int sourceId)
        {
            if (start.Equals(end)) throw new ArgumentException("A surface constraint must have distinct endpoints.");
            Start = start; End = end; SourceId = sourceId;
        }
    }

    public sealed class ExactFaceFragment
    {
        private readonly ExactVector2[] boundary;
        private readonly ExactVector2[][] holes;
        private readonly int[] arrangementEdgeIndices;
        public int FragmentId { get; private set; }
        public int SourceFaceId { get; private set; }
        public int OrientationSign { get; private set; }
        /// <summary>Compatibility alias for the oriented outer boundary walk.</summary>
        public IReadOnlyList<ExactVector2> Boundary { get { return OuterBoundary; } }
        public IReadOnlyList<ExactVector2> OuterBoundary { get { return Array.AsReadOnly(boundary); } }
        public int HoleCount { get { return holes.Length; } }
        public int BoundaryLoopCount { get { return holes.Length + 1; } }
        public IReadOnlyList<ExactVector2> GetHole(int index) { return Array.AsReadOnly(holes[index]); }
        public ExactRational SignedArea2 { get; private set; }
        public IReadOnlyList<int> ArrangementEdgeIndices { get { return Array.AsReadOnly(arrangementEdgeIndices); } }
        internal ExactFaceFragment(int id, int faceId, int orientation, List<ExactVector2> points, List<int> edges)
            : this(id, faceId, orientation, points, new List<List<ExactVector2>>(), edges) { }
        internal ExactFaceFragment(int id, int faceId, int orientation, List<ExactVector2> outer,
            List<List<ExactVector2>> innerLoops, List<int> edges)
        {
            FragmentId = id; SourceFaceId = faceId; OrientationSign = orientation < 0 ? -1 : 1;
            boundary = outer.ToArray(); holes = new ExactVector2[innerLoops.Count][];
            SignedArea2 = ExactPlanarRegionBuilder.SignedArea2(OuterBoundary);
            for (int i = 0; i < innerLoops.Count; i++)
            {
                holes[i] = innerLoops[i].ToArray();
                SignedArea2 += ExactPlanarRegionBuilder.SignedArea2(Array.AsReadOnly(holes[i]));
            }
            arrangementEdgeIndices = edges.ToArray();
        }
    }

    public sealed class ExactFragmentAdjacency
    {
        public int FragmentA { get; private set; }
        public int FragmentB { get; private set; }
        public ExactSegment2 SharedBoundary { get; private set; }
        public int ArrangementEdgeIndex { get; private set; }
        internal ExactFragmentAdjacency(int a, int b, ExactSegment2 edge, int edgeIndex)
        { FragmentA = Math.Min(a, b); FragmentB = Math.Max(a, b); SharedBoundary = edge; ArrangementEdgeIndex = edgeIndex; }
    }

    public sealed class ExactFragmentAdjacencyGraph
    {
        private readonly ExactFragmentAdjacency[] links;
        public IReadOnlyList<ExactFragmentAdjacency> Links { get { return Array.AsReadOnly(links); } }
        public int FragmentCount { get; private set; }
        internal ExactFragmentAdjacencyGraph(int count, List<ExactFragmentAdjacency> values)
        { FragmentCount = count; links = values.ToArray(); }
        public bool AreAdjacent(int a, int b)
        {
            for (int i = 0; i < links.Length; i++)
                if ((links[i].FragmentA == a && links[i].FragmentB == b) || (links[i].FragmentA == b && links[i].FragmentB == a)) return true;
            return false;
        }
    }

    public sealed class ExactSurfaceArrangementResult
    {
        private readonly ExactFaceFragment[] fragments;
        public ExactSurfaceArrangementStatus Status { get; private set; }
        public string Diagnostic { get; private set; }
        public ExactPlanarArrangement Arrangement { get; private set; }
        public IReadOnlyList<ExactFaceFragment> Fragments { get { return Array.AsReadOnly(fragments); } }
        public ExactFragmentAdjacencyGraph Adjacency { get; private set; }
        internal ExactSurfaceArrangementResult(ExactSurfaceArrangementStatus status, string diagnostic,
            ExactPlanarArrangement arrangement, List<ExactFaceFragment> values, ExactFragmentAdjacencyGraph adjacency)
        { Status = status; Diagnostic = diagnostic ?? string.Empty; Arrangement = arrangement; fragments = values.ToArray(); Adjacency = adjacency; }
    }

    /// <summary>
    /// Exact single-loop face splitter. Contract: one simple polygon boundary and
    /// boundary-to-boundary constraints. Constraints may cross or overlap; arrangement splitting
    /// is exact. For multi-loop region topology and cuts between outer/hole loops use
    /// ExactPlanarDcelBuilder.BuildRegion; this legacy API still returns only certified fragments.
    /// </summary>
    public static class ExactSurfaceArrangementBuilder
    {
        private struct Arc
        {
            public int From, To, Edge;
            public bool Used;
        }
        private sealed class EdgeUse { public int Fragment; public int Edge; }

        public static ExactSurfaceArrangementResult Build(int sourceFaceId, IList<ExactVector2> boundary,
            IList<ExactSurfaceConstraint> constraints)
        {
            var emptyFragments = new List<ExactFaceFragment>();
            if (boundary == null || constraints == null || boundary.Count < 3)
                return Fail(ExactSurfaceArrangementStatus.InvalidInput, "Boundary must contain at least three points; collections cannot be null.");
            for (int i = 0; i < boundary.Count; i++)
                if (boundary[i].Equals(boundary[(i + 1) % boundary.Count]))
                    return Fail(ExactSurfaceArrangementStatus.InvalidInput, "Boundary contains a zero-length edge.");

            ExactRational area2 = SignedArea2(boundary);
            int orientation = area2.Sign;
            var normalized = new List<ExactVector2>(boundary.Count);
            if (orientation > 0) for (int i = 0; i < boundary.Count; i++) normalized.Add(boundary[i]);
            else for (int i = boundary.Count - 1; i >= 0; i--) normalized.Add(boundary[i]);

            if (!IsSimple(normalized)) return Fail(ExactSurfaceArrangementStatus.NonSimpleBoundary, "Boundary self-intersects or has non-adjacent touching edges.");
            if (area2.IsZero) return Fail(ExactSurfaceArrangementStatus.InvalidInput, "Boundary has zero signed area.");

            var segments = new List<ExactSegment2>();
            for (int i = 0; i < normalized.Count; i++) segments.Add(new ExactSegment2(normalized[i], normalized[(i + 1) % normalized.Count]));
            for (int i = 0; i < constraints.Count; i++)
            {
                ExactSurfaceConstraint c = constraints[i];
                if (LocatePoint(c.Start, normalized) == PointLocation.Outside ||
                    LocatePoint(c.End, normalized) == PointLocation.Outside)
                    return Fail(ExactSurfaceArrangementStatus.UnsupportedConstraint,
                        "Constraint " + c.SourceId + " has an endpoint outside the source face.");
                var s = new ExactSegment2(c.Start, c.End);
                for (int j = 0; j < normalized.Count; j++)
                {
                    ExactSegment2Intersection hit = ExactSegment2IntersectionClassifier.Classify(s, segments[j]);
                    if (hit.Kind == ExactSegment2IntersectionKind.OverlapSegment)
                        return Fail(ExactSurfaceArrangementStatus.UnsupportedConstraint, "A constraint overlaps a source boundary edge.");
                    if (hit.Kind == ExactSegment2IntersectionKind.Point &&
                        !hit.Point.Equals(c.Start) && !hit.Point.Equals(c.End))
                        return Fail(ExactSurfaceArrangementStatus.UnsupportedConstraint, "A constraint crosses the source boundary away from its endpoints.");
                }
                ExactVector2 midpoint = (c.Start + c.End) * (new ExactRational(1) / new ExactRational(2));
                if (LocatePoint(midpoint, normalized) == PointLocation.Outside)
                    return Fail(ExactSurfaceArrangementStatus.UnsupportedConstraint,
                        "Constraint " + c.SourceId + " leaves the source face interior.");
                segments.Add(s);
            }

            ExactPlanarArrangement arrangement = ExactPlanarArrangementBuilder.Build(segments);
            string networkDiagnostic;
            if (!ValidateConstraintNetworks(normalized, constraints.Count, arrangement, out networkDiagnostic))
                return Fail(ExactSurfaceArrangementStatus.UnsupportedConstraint, networkDiagnostic);
            List<ExactFaceFragment> fragments;
            ExactFragmentAdjacencyGraph graph;
            if (!ExtractFragments(sourceFaceId, orientation, arrangement, out fragments, out graph))
                return new ExactSurfaceArrangementResult(ExactSurfaceArrangementStatus.NonManifoldArrangement,
                    "Arrangement graph did not produce a consistent set of simple bounded cycles.", arrangement, emptyFragments, null);
            return new ExactSurfaceArrangementResult(ExactSurfaceArrangementStatus.Success, string.Empty, arrangement, fragments, graph);
        }

        /// <summary>
        /// Builds a fragment model directly from a validated region with multiple boundary loops.
        /// Multi-loop regions without cuts are fully represented. This fragment-returning overload
        /// still rejects constraints on regions containing holes; use ExactPlanarDcelBuilder.BuildRegion
        /// for their half-edge topology until MM3.9 adds face grouping and fragment extraction.
        /// Single-loop regions delegate to the established arrangement builder.
        /// </summary>
        public static ExactSurfaceArrangementResult Build(int sourceFaceId, ExactPlanarRegion region,
            IList<ExactSurfaceConstraint> constraints)
        {
            if (region == null || constraints == null)
                return Fail(ExactSurfaceArrangementStatus.InvalidInput, "A validated region and constraint collection are required.");

            if (region.HoleCount == 0)
            {
                var boundary = new List<ExactVector2>(region.OuterBoundary);
                if (region.SourceOrientationSign < 0) boundary.Reverse();
                return Build(sourceFaceId, boundary, constraints);
            }

            ExactPlanarDcelBuildResult dcelResult = ExactPlanarDcelBuilder.BuildRegion(sourceFaceId, region, constraints);
            if (!dcelResult.IsSuccess)
            {
                ExactSurfaceArrangementStatus mappedStatus = dcelResult.Status == ExactPlanarDcelStatus.InvalidInput
                    ? ExactSurfaceArrangementStatus.InvalidInput
                    : (dcelResult.Status == ExactPlanarDcelStatus.ConstraintOutsideRegion ||
                       dcelResult.Status == ExactPlanarDcelStatus.ConstraintBoundaryOverlap ||
                       dcelResult.Status == ExactPlanarDcelStatus.ConstraintCrossesBoundary ||
                       dcelResult.Status == ExactPlanarDcelStatus.InvalidConstraintNetwork
                        ? ExactSurfaceArrangementStatus.UnsupportedConstraint
                        : ExactSurfaceArrangementStatus.NonManifoldArrangement);
                return new ExactSurfaceArrangementResult(mappedStatus,
                    "Multi-loop DCEL construction failed: " + dcelResult.Diagnostic,
                    dcelResult.Arrangement, new List<ExactFaceFragment>(), null);
            }

            ExactPlanarDcelFaceExtractionResult extraction = ExactPlanarDcelFaceExtractor.Extract(dcelResult.Dcel, region);
            if (!extraction.IsSuccess)
                return new ExactSurfaceArrangementResult(ExactSurfaceArrangementStatus.NonManifoldArrangement,
                    "Multi-loop DCEL face extraction failed: " + extraction.Diagnostic,
                    dcelResult.Arrangement, new List<ExactFaceFragment>(), null);

            return new ExactSurfaceArrangementResult(ExactSurfaceArrangementStatus.Success, string.Empty,
                dcelResult.Arrangement, new List<ExactFaceFragment>(extraction.Fragments), extraction.Adjacency);
        }

        private static void AddLoopSegments(IList<ExactVector2> loop, List<ExactSegment2> segments)
        {
            for (int i = 0; i < loop.Count; i++)
                segments.Add(new ExactSegment2(loop[i], loop[(i + 1) % loop.Count]));
        }

        private static bool ExtractFragments(int faceId, int orientation, ExactPlanarArrangement arrangement,
            out List<ExactFaceFragment> fragments, out ExactFragmentAdjacencyGraph graph)
        {
            fragments = new List<ExactFaceFragment>(); graph = null;
            var vertexIndex = new Dictionary<ExactVector2, int>();
            for (int i = 0; i < arrangement.Vertices.Count; i++) vertexIndex.Add(arrangement.Vertices[i].Position, i);
            var arcs = new List<Arc>();
            var outgoing = new List<int>[arrangement.Vertices.Count];
            for (int i = 0; i < outgoing.Length; i++) outgoing[i] = new List<int>();
            for (int i = 0; i < arrangement.Edges.Count; i++)
            {
                ExactSegment2 e = arrangement.Edges[i].Segment;
                int a = vertexIndex[e.Start], b = vertexIndex[e.End];
                int ai = arcs.Count; arcs.Add(new Arc { From = a, To = b, Edge = i });
                int bi = arcs.Count; arcs.Add(new Arc { From = b, To = a, Edge = i });
                outgoing[a].Add(ai); outgoing[b].Add(bi);
            }
            for (int v = 0; v < outgoing.Length; v++)
            {
                outgoing[v].Sort((ia, ib) => CompareDirections(
                    arrangement.Vertices[arcs[ia].To].Position - arrangement.Vertices[v].Position,
                    arrangement.Vertices[arcs[ib].To].Position - arrangement.Vertices[v].Position));
            }

            var cycleEdges = new List<List<int>>();
            for (int seed = 0; seed < arcs.Count; seed++)
            {
                if (arcs[seed].Used) continue;
                var path = new List<int>(); int current = seed; int guard = 0;
                while (!arcs[current].Used && guard++ <= arcs.Count + 1)
                {
                    Arc arc = arcs[current]; arc.Used = true; arcs[current] = arc; path.Add(current);
                    int reverse = FindReverse(arcs, current);
                    List<int> around = outgoing[arc.To]; int position = around.IndexOf(reverse);
                    if (position < 0 || around.Count == 0) return false;
                    current = around[(position - 1 + around.Count) % around.Count];
                    if (current == seed) break;
                }
                if (current != seed) continue;
                var points = new List<ExactVector2>(); var edges = new List<int>();
                for (int i = 0; i < path.Count; i++) { points.Add(arrangement.Vertices[arcs[path[i]].From].Position); edges.Add(arcs[path[i]].Edge); }
                ExactRational area = SignedArea2(points);
                if (area.Sign > 0) cycleEdges.Add(path);
            }
            if (cycleEdges.Count == 0) return false;

            var edgeUses = new Dictionary<int, List<EdgeUse>>();
            for (int f = 0; f < cycleEdges.Count; f++)
            {
                var points = new List<ExactVector2>(); var edgeIds = new List<int>();
                List<int> path = cycleEdges[f];
                for (int i = 0; i < path.Count; i++)
                {
                    Arc a = arcs[path[i]]; points.Add(arrangement.Vertices[a.From].Position); edgeIds.Add(a.Edge);
                    List<EdgeUse> uses; if (!edgeUses.TryGetValue(a.Edge, out uses)) { uses = new List<EdgeUse>(); edgeUses.Add(a.Edge, uses); }
                    uses.Add(new EdgeUse { Fragment = f, Edge = a.Edge });
                }
                if (orientation < 0) points.Reverse();
                fragments.Add(new ExactFaceFragment(f, faceId, orientation, points, edgeIds));
            }
            var links = new List<ExactFragmentAdjacency>();
            foreach (KeyValuePair<int, List<EdgeUse>> item in edgeUses)
            {
                if (item.Value.Count == 2 && item.Value[0].Fragment != item.Value[1].Fragment)
                    links.Add(new ExactFragmentAdjacency(item.Value[0].Fragment, item.Value[1].Fragment,
                        arrangement.Edges[item.Key].Segment, item.Key));
                else if (item.Value.Count > 2) return false;
            }
            links.Sort((a, b) => { int c = a.FragmentA.CompareTo(b.FragmentA); return c != 0 ? c : a.FragmentB.CompareTo(b.FragmentB); });
            graph = new ExactFragmentAdjacencyGraph(fragments.Count, links);
            return true;
        }

        private static int FindReverse(List<Arc> arcs, int index)
        { Arc a = arcs[index]; for (int i = 0; i < arcs.Count; i++) if (arcs[i].From == a.To && arcs[i].To == a.From && arcs[i].Edge == a.Edge) return i; return -1; }

        private static int CompareDirections(ExactVector2 a, ExactVector2 b)
        {
            int ha = (a.Y.Sign > 0 || (a.Y.IsZero && a.X.Sign >= 0)) ? 0 : 1;
            int hb = (b.Y.Sign > 0 || (b.Y.IsZero && b.X.Sign >= 0)) ? 0 : 1;
            if (ha != hb) return ha.CompareTo(hb);
            int cross = ExactVector2.Cross(a, b).Sign;
            if (cross != 0) return -cross;
            ExactRational la = a.X * a.X + a.Y * a.Y, lb = b.X * b.X + b.Y * b.Y;
            return la.CompareTo(lb);
        }

        private enum PointLocation { Outside = 0, Inside = 1, Boundary = 2 }

        private static PointLocation LocatePoint(ExactVector2 point, IList<ExactVector2> polygon)
        {
            int winding = 0;
            for (int i = 0; i < polygon.Count; i++)
            {
                ExactVector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
                ExactVector2 ab = b - a, ap = point - a;
                if (ExactVector2.Cross(ab, ap).IsZero &&
                    point.X >= Min(a.X, b.X) && point.X <= Max(a.X, b.X) &&
                    point.Y >= Min(a.Y, b.Y) && point.Y <= Max(a.Y, b.Y))
                    return PointLocation.Boundary;
                if (a.Y <= point.Y)
                {
                    if (b.Y > point.Y && ExactVector2.Cross(ab, ap).Sign > 0) winding++;
                }
                else if (b.Y <= point.Y && ExactVector2.Cross(ab, ap).Sign < 0) winding--;
            }
            return winding == 0 ? PointLocation.Outside : PointLocation.Inside;
        }

        // Every connected constraint component must attach to the source boundary at
        // two or more distinct vertices. Interior vertices must have degree >= 2.
        // This excludes dangling wires and isolated internal loops, which do not yet
        // have a supported face-with-hole representation.
        private static bool ValidateConstraintNetworks(IList<ExactVector2> boundary, int constraintCount,
            ExactPlanarArrangement arrangement, out string diagnostic)
        {
            diagnostic = string.Empty;
            if (constraintCount == 0) return true;
            var indices = new Dictionary<ExactVector2, int>();
            for (int i = 0; i < arrangement.Vertices.Count; i++) indices.Add(arrangement.Vertices[i].Position, i);
            var adjacency = new List<int>[arrangement.Vertices.Count];
            for (int i = 0; i < adjacency.Length; i++) adjacency[i] = new List<int>();
            for (int e = 0; e < arrangement.Edges.Count; e++)
            {
                ExactPlanarArrangementEdge edge = arrangement.Edges[e];
                bool isConstraint = false;
                for (int k = 0; k < edge.SourceSegmentIndices.Count; k++)
                    if (edge.SourceSegmentIndices[k] >= boundary.Count) { isConstraint = true; break; }
                if (!isConstraint) continue;
                int a = indices[edge.Segment.Start], b = indices[edge.Segment.End];
                adjacency[a].Add(b); adjacency[b].Add(a);
            }
            var visited = new bool[adjacency.Length];
            for (int seed = 0; seed < adjacency.Length; seed++)
            {
                if (visited[seed] || adjacency[seed].Count == 0) continue;
                var queue = new Queue<int>(); queue.Enqueue(seed); visited[seed] = true;
                int boundaryAttachments = 0;
                while (queue.Count > 0)
                {
                    int v = queue.Dequeue();
                    ExactVector2 p = arrangement.Vertices[v].Position;
                    if (IsOnBoundary(p, boundary)) boundaryAttachments++;
                    else if (adjacency[v].Count < 2)
                    {
                        diagnostic = "Constraint network has an interior degree-1 endpoint; dangling constraints cannot split a face.";
                        return false;
                    }
                    for (int n = 0; n < adjacency[v].Count; n++)
                        if (!visited[adjacency[v][n]]) { visited[adjacency[v][n]] = true; queue.Enqueue(adjacency[v][n]); }
                }
                if (boundaryAttachments < 2)
                {
                    diagnostic = "Constraint network must connect to at least two distinct source-boundary vertices; isolated loops and one-ended networks are unsupported.";
                    return false;
                }
            }
            return true;
        }

        private static bool IsSimple(IList<ExactVector2> p)
        {
            for (int i = 0; i < p.Count; i++) for (int j = i + 1; j < p.Count; j++)
            {
                if (j == i || j == i + 1 || (i == 0 && j == p.Count - 1)) continue;
                ExactSegment2Intersection hit = ExactSegment2IntersectionClassifier.Classify(
                    new ExactSegment2(p[i], p[(i + 1) % p.Count]), new ExactSegment2(p[j], p[(j + 1) % p.Count]));
                if (hit.Kind != ExactSegment2IntersectionKind.None) return false;
            }
            return true;
        }
        private static bool IsOnBoundary(ExactVector2 p, IList<ExactVector2> polygon)
        {
            for (int i = 0; i < polygon.Count; i++)
            {
                ExactVector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
                if (ExactVector2.Cross(b - a, p - a).IsZero &&
                    p.X >= Min(a.X, b.X) && p.X <= Max(a.X, b.X) && p.Y >= Min(a.Y, b.Y) && p.Y <= Max(a.Y, b.Y)) return true;
            }
            return false;
        }
        private static ExactRational SignedArea2(IList<ExactVector2> p)
        { ExactRational sum = ExactRational.Zero; for (int i = 0; i < p.Count; i++) sum += ExactVector2.Cross(p[i], p[(i + 1) % p.Count]); return sum; }
        private static ExactRational Min(ExactRational a, ExactRational b) { return a <= b ? a : b; }
        private static ExactRational Max(ExactRational a, ExactRational b) { return a >= b ? a : b; }
        private static ExactSurfaceArrangementResult Fail(ExactSurfaceArrangementStatus status, string message)
        { return new ExactSurfaceArrangementResult(status, message, null, new List<ExactFaceFragment>(), null); }
    }
}
