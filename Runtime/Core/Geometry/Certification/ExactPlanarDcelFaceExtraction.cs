using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactPlanarDcelFaceExtractionStatus
    {
        Success = 0,
        InvalidInput = 1,
        InvalidBoundaryWalk = 2,
        AmbiguousFaceOwnership = 3,
        InvalidFragment = 4,
        InvalidAdjacency = 5,
        AreaConservationFailed = 6,
        NoMaterialFaces = 7
    }

    /// <summary>
    /// A bounded material face extracted from one or more DCEL boundary walks.
    /// BoundaryWalkIds records all walks which contributed outer or inner boundary loops.
    /// </summary>
    public sealed class ExactPlanarDcelFace
    {
        private readonly int[] boundaryWalkIds;

        public int Id { get; private set; }
        public int SourceFaceId { get; private set; }
        public ExactFaceFragment Fragment { get; private set; }
        public IReadOnlyList<int> BoundaryWalkIds { get { return Array.AsReadOnly(boundaryWalkIds); } }

        internal ExactPlanarDcelFace(int id, int sourceFaceId, ExactFaceFragment fragment,
            List<int> walkIds)
        {
            Id = id;
            SourceFaceId = sourceFaceId;
            Fragment = fragment;
            walkIds.Sort();
            boundaryWalkIds = walkIds.ToArray();
        }
    }

    public sealed class ExactPlanarDcelFaceExtractionResult
    {
        private readonly ExactPlanarDcelFace[] faces;
        private readonly ExactFaceFragment[] fragments;

        public ExactPlanarDcelFaceExtractionStatus Status { get; private set; }
        public string Diagnostic { get; private set; }
        public IReadOnlyList<ExactPlanarDcelFace> Faces { get { return Array.AsReadOnly(faces); } }
        public IReadOnlyList<ExactFaceFragment> Fragments { get { return Array.AsReadOnly(fragments); } }
        public ExactFragmentAdjacencyGraph Adjacency { get; private set; }
        public bool IsSuccess { get { return Status == ExactPlanarDcelFaceExtractionStatus.Success; } }

        internal ExactPlanarDcelFaceExtractionResult(ExactPlanarDcelFaceExtractionStatus status,
            string diagnostic, List<ExactPlanarDcelFace> values, ExactFragmentAdjacencyGraph adjacency)
        {
            Status = status;
            Diagnostic = diagnostic ?? string.Empty;
            faces = values.ToArray();
            fragments = new ExactFaceFragment[values.Count];
            for (int i = 0; i < values.Count; i++) fragments[i] = values[i].Fragment;
            Adjacency = adjacency;
        }
    }

    /// <summary>
    /// Groups DCEL boundary walks into material faces and extracts certified face fragments.
    /// Local side witnesses are exact rational points: each witness is placed before the first
    /// exact ray/arrangement intersection, not by a geometric epsilon or vertex displacement.
    /// </summary>
    public static class ExactPlanarDcelFaceExtractor
    {
        private sealed class LoopData
        {
            public readonly List<ExactVector2> Points = new List<ExactVector2>();
            public readonly List<int> HalfEdgeIds = new List<int>();
            public readonly List<int> EdgeIndices = new List<int>();
            public ExactRational Area2;
            public int FirstHalfEdgeId;
        }

        private sealed class FaceDraft
        {
            public LoopData Outer;
            public readonly List<LoopData> Holes = new List<LoopData>();
            public readonly List<int> BoundaryWalkIds = new List<int>();
            public int SortKey;
        }

        private sealed class EdgeUse
        {
            public int FragmentId;
            public int Direction;
        }

        public static ExactPlanarDcelFaceExtractionResult Extract(ExactPlanarDcel dcel,
            ExactPlanarRegion sourceRegion)
        {
            var empty = new List<ExactPlanarDcelFace>();
            if (dcel == null || sourceRegion == null || dcel.Arrangement == null || dcel.SourceFaceId < 0)
                return Fail(ExactPlanarDcelFaceExtractionStatus.InvalidInput,
                    "A region-backed DCEL with a valid source face ID is required.");

            ExactPlanarRegionCertificate regionCertificate;
            try { regionCertificate = ExactPlanarRegionCertifier.Certify(dcel.SourceFaceId, sourceRegion); }
            catch (InvalidOperationException ex)
            {
                return Fail(ExactPlanarDcelFaceExtractionStatus.InvalidInput,
                    "Source region certification failed: " + ex.Message);
            }

            var drafts = new List<FaceDraft>();
            var negativeLoops = new List<LoopData>();
            var negativeWalkIds = new List<int>();

            for (int walkIndex = 0; walkIndex < dcel.BoundaryWalks.Count; walkIndex++)
            {
                ExactPlanarDcelBoundaryWalk walk = dcel.BoundaryWalks[walkIndex];
                List<LoopData> loops;
                string splitDiagnostic;
                if (!TrySplitWalk(dcel, walk, out loops, out splitDiagnostic))
                    return Fail(ExactPlanarDcelFaceExtractionStatus.InvalidBoundaryWalk,
                        "Boundary walk " + walk.Id + " cannot be decomposed: " + splitDiagnostic);

                int positiveCount = 0;
                int negativeCount = 0;
                for (int i = 0; i < loops.Count; i++)
                {
                    if (loops[i].Area2.Sign > 0) positiveCount++;
                    else if (loops[i].Area2.Sign < 0) negativeCount++;
                }

                if (positiveCount > 0)
                {
                    // A single DCEL face walk may contain one positive outer loop plus one or
                    // more negative loops joined to it by graph-theoretic bridge edges.
                    if (positiveCount != 1)
                        return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                            "Boundary walk " + walk.Id + " decomposes into multiple positive shells.");

                    LoopData outer = null;
                    for (int i = 0; i < loops.Count; i++)
                        if (loops[i].Area2.Sign > 0) { outer = loops[i]; break; }

                    ExactVector2 outerWitness;
                    if (!TryFindLeftWitness(dcel, outer, out outerWitness))
                        return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                            "No exact local left-side witness could be certified for positive loop in walk " + walk.Id + ".");

                    ExactRegionPointLocation outerLocation = sourceRegion.Locate(outerWitness);
                    if (outerLocation == ExactRegionPointLocation.Boundary)
                        return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                            "Positive loop witness lies on the source region boundary.");

                    // Positive shells inside a source hole are valid DCEL faces, but are not
                    // material fragments of the source face and must be excluded.
                    if (outerLocation == ExactRegionPointLocation.Inside)
                    {
                        var draft = new FaceDraft { Outer = outer, SortKey = outer.FirstHalfEdgeId };
                        draft.BoundaryWalkIds.Add(walk.Id);

                        for (int i = 0; i < loops.Count; i++)
                        {
                            LoopData inner = loops[i];
                            if (inner.Area2.Sign >= 0) continue;
                            ExactVector2 innerWitness;
                            if (!TryFindLeftWitness(dcel, inner, out innerWitness))
                                return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                                    "No exact local witness could be certified for an inner loop in walk " + walk.Id + ".");
                            ExactRegionPointLocation innerLocation = sourceRegion.Locate(innerWitness);
                            if (innerLocation == ExactRegionPointLocation.Boundary)
                                return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                                    "An inner-loop witness lies on the source region boundary.");
                            if (innerLocation == ExactRegionPointLocation.Inside)
                            {
                                ExactRegionPointLocation containment = LocateLoop(innerWitness, outer);
                                if (containment == ExactRegionPointLocation.Boundary)
                                    return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                                        "An inner-loop witness lies on its candidate outer boundary.");
                                if (containment == ExactRegionPointLocation.Inside)
                                    draft.Holes.Add(inner);
                            }
                        }
                        drafts.Add(draft);
                    }
                }

                if (walk.OrientationSign < 0)
                {
                    for (int i = 0; i < loops.Count; i++)
                    {
                        if (loops[i].Area2.Sign >= 0) continue;
                        negativeLoops.Add(loops[i]);
                        if (!negativeWalkIds.Contains(walk.Id)) negativeWalkIds.Add(walk.Id);
                    }
                }
            }

            if (drafts.Count == 0)
                return Fail(ExactPlanarDcelFaceExtractionStatus.NoMaterialFaces,
                    "The DCEL contains no bounded face whose certified left side lies inside the source material region.");

            // Negative walks from disconnected hole components have their left side in the
            // surrounding material face. Attach each such loop to the smallest containing face.
            for (int i = 0; i < negativeLoops.Count; i++)
            {
                LoopData hole = negativeLoops[i];
                ExactVector2 witness;
                if (!TryFindLeftWitness(dcel, hole, out witness))
                    return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                        "No exact local left-side witness could be certified for a negative loop.");

                ExactRegionPointLocation regionLocation = sourceRegion.Locate(witness);
                if (regionLocation == ExactRegionPointLocation.Boundary)
                    return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                        "A negative-loop witness lies on the source region boundary.");
                if (regionLocation == ExactRegionPointLocation.Outside)
                    continue; // Exterior boundary or the interior of a source hole.

                int owner = FindSmallestContainingFace(drafts, witness);
                if (owner < 0)
                    return Fail(ExactPlanarDcelFaceExtractionStatus.AmbiguousFaceOwnership,
                        "A negative boundary loop lies in material but has no unique containing bounded face.");

                if (!ContainsEquivalentLoop(drafts[owner].Holes, hole))
                    drafts[owner].Holes.Add(hole);
            }

            drafts.Sort(CompareFaceDrafts);
            var faces = new List<ExactPlanarDcelFace>(drafts.Count);
            var edgeUses = new Dictionary<int, List<EdgeUse>>();
            ExactRational summedArea = ExactRational.Zero;

            for (int i = 0; i < drafts.Count; i++)
            {
                FaceDraft draft = drafts[i];
                var outerPoints = OrientLoop(draft.Outer.Points, dcel.SourceOrientationSign);
                var holePoints = new List<List<ExactVector2>>();
                var allLoops = new List<LoopData> { draft.Outer };
                for (int h = 0; h < draft.Holes.Count; h++)
                {
                    holePoints.Add(OrientLoop(draft.Holes[h].Points, dcel.SourceOrientationSign));
                    allLoops.Add(draft.Holes[h]);
                }

                var edgeIndices = new List<int>();
                var edgeSet = new HashSet<int>();
                for (int l = 0; l < allLoops.Count; l++)
                {
                    LoopData loop = allLoops[l];
                    for (int e = 0; e < loop.EdgeIndices.Count; e++)
                    {
                        int edgeIndex = loop.EdgeIndices[e];
                        if (!edgeSet.Add(edgeIndex))
                            return Fail(ExactPlanarDcelFaceExtractionStatus.InvalidFragment,
                                "A fragment references the same arrangement edge more than once.");
                        edgeIndices.Add(edgeIndex);

                        int halfEdgeId = loop.HalfEdgeIds[e];
                        ExactPlanarDcelHalfEdge halfEdge = dcel.HalfEdges[halfEdgeId];
                        ExactSegment2 arrangementSegment = dcel.Arrangement.Edges[edgeIndex].Segment;
                        int direction = dcel.Vertices[halfEdge.OriginVertexId].Position.Equals(arrangementSegment.Start) ? 1 : -1;
                        direction *= dcel.SourceOrientationSign;
                        List<EdgeUse> uses;
                        if (!edgeUses.TryGetValue(edgeIndex, out uses))
                        {
                            uses = new List<EdgeUse>();
                            edgeUses.Add(edgeIndex, uses);
                        }
                        uses.Add(new EdgeUse { FragmentId = i, Direction = direction });
                    }
                }
                edgeIndices.Sort();

                var fragment = new ExactFaceFragment(i, dcel.SourceFaceId, dcel.SourceOrientationSign,
                    outerPoints, holePoints, edgeIndices);
                ExactFaceFragmentCertificate certificate = ExactFaceFragmentCertifier.Certify(fragment, dcel.Arrangement);
                if (!certificate.IsValid)
                    return Fail(ExactPlanarDcelFaceExtractionStatus.InvalidFragment,
                        "Fragment " + i + " failed exact certification: " + certificate.Diagnostic);

                ExactRational outerArea = ExactPlanarRegionBuilder.SignedArea2(outerPoints);
                ExactRational netArea = outerArea;
                for (int h = 0; h < holePoints.Count; h++) netArea += ExactPlanarRegionBuilder.SignedArea2(holePoints[h]);
                summedArea += netArea;

                var walkIds = new List<int>(draft.BoundaryWalkIds);
                for (int n = 0; n < negativeWalkIds.Count; n++)
                {
                    for (int h = 0; h < draft.Holes.Count; h++)
                    {
                        if (LoopHasWalk(dcel, draft.Holes[h], negativeWalkIds[n]))
                        {
                            if (!walkIds.Contains(negativeWalkIds[n])) walkIds.Add(negativeWalkIds[n]);
                        }
                    }
                }
                faces.Add(new ExactPlanarDcelFace(i, dcel.SourceFaceId, fragment, walkIds));
            }

            ExactRational expectedArea = regionCertificate.SignedArea2 * new ExactRational(dcel.SourceOrientationSign);
            if (summedArea != expectedArea)
                return Fail(ExactPlanarDcelFaceExtractionStatus.AreaConservationFailed,
                    "The exact sum of extracted material fragment areas differs from the source region. Expected " + expectedArea + ", got " + summedArea + ".");

            List<ExactFragmentAdjacency> links;
            string adjacencyDiagnostic;
            if (!BuildAndValidateAdjacency(dcel, sourceRegion, edgeUses, out links, out adjacencyDiagnostic))
                return Fail(ExactPlanarDcelFaceExtractionStatus.InvalidAdjacency, adjacencyDiagnostic);

            return new ExactPlanarDcelFaceExtractionResult(ExactPlanarDcelFaceExtractionStatus.Success,
                string.Empty, faces, new ExactFragmentAdjacencyGraph(faces.Count, links));
        }

        private static bool TrySplitWalk(ExactPlanarDcel dcel, ExactPlanarDcelBoundaryWalk walk,
            out List<LoopData> loops, out string diagnostic)
        {
            loops = new List<LoopData>();
            diagnostic = string.Empty;
            IReadOnlyList<int> ids = walk.HalfEdgeIds;
            if (ids.Count < 2)
            {
                diagnostic = "A boundary walk has fewer than two half-edges.";
                return false;
            }

            // Remove only true bridge half-edges (both directions belong to this same face walk).
            // Reconnect the remaining directed edges by exact endpoint vertex IDs. This is more
            // general than splitting the cyclic array into runs: several bridge excursions may
            // divide one physical contour into multiple disjoint runs in the original walk order.
            var nonBridge = new List<int>();
            var outgoingByVertex = new Dictionary<int, int>();
            var incomingVertices = new HashSet<int>();
            for (int i = 0; i < ids.Count; i++)
            {
                ExactPlanarDcelHalfEdge edge = dcel.HalfEdges[ids[i]];
                if (dcel.HalfEdges[edge.TwinId].BoundaryWalkId == walk.Id) continue;

                if (outgoingByVertex.ContainsKey(edge.OriginVertexId))
                {
                    diagnostic = "After bridge removal, a boundary vertex has more than one outgoing edge in the same face walk.";
                    return false;
                }
                if (!incomingVertices.Add(edge.TargetVertexId))
                {
                    diagnostic = "After bridge removal, a boundary vertex has more than one incoming edge in the same face walk.";
                    return false;
                }
                outgoingByVertex.Add(edge.OriginVertexId, edge.Id);
                nonBridge.Add(edge.Id);
            }

            if (nonBridge.Count == 0)
            {
                diagnostic = "Bridge removal left no contour edges.";
                return false;
            }
            if (outgoingByVertex.Count != incomingVertices.Count)
            {
                diagnostic = "The non-bridge boundary edge set is not a collection of closed directed loops.";
                return false;
            }
            foreach (int origin in outgoingByVertex.Keys)
            {
                if (!incomingVertices.Contains(origin))
                {
                    diagnostic = "A non-bridge boundary vertex has no matching incoming edge.";
                    return false;
                }
            }

            var remaining = new HashSet<int>(nonBridge);
            while (remaining.Count > 0)
            {
                int seed = int.MaxValue;
                foreach (int edgeId in remaining) if (edgeId < seed) seed = edgeId;
                var cycle = new List<int>();
                int current = seed;
                int guard = 0;
                while (true)
                {
                    if (guard++ > nonBridge.Count + 1)
                    {
                        diagnostic = "A reconstructed boundary loop exceeded the finite edge guard.";
                        return false;
                    }
                    if (!remaining.Remove(current))
                    {
                        if (current == seed) break;
                        diagnostic = "A reconstructed boundary loop merged into a different loop.";
                        return false;
                    }
                    cycle.Add(current);
                    ExactPlanarDcelHalfEdge edge = dcel.HalfEdges[current];
                    int next;
                    if (!outgoingByVertex.TryGetValue(edge.TargetVertexId, out next))
                    {
                        diagnostic = "A reconstructed boundary loop has an open endpoint.";
                        return false;
                    }
                    current = next;
                    if (current == seed) break;
                    if (!remaining.Contains(current))
                    {
                        diagnostic = "A reconstructed boundary loop entered an already consumed edge.";
                        return false;
                    }
                }

                LoopData loop;
                if (!TryCreateLoop(dcel, cycle, out loop, out diagnostic)) return false;
                loops.Add(loop);
            }
            return true;
        }

        private static bool TryCreateLoop(ExactPlanarDcel dcel, List<int> halfEdgeIds,
            out LoopData loop, out string diagnostic)
        {
            loop = null;
            diagnostic = string.Empty;
            if (halfEdgeIds.Count < 3)
            {
                diagnostic = "A boundary loop has fewer than three non-bridge edges.";
                return false;
            }

            var result = new LoopData();
            result.FirstHalfEdgeId = int.MaxValue;
            for (int i = 0; i < halfEdgeIds.Count; i++)
            {
                ExactPlanarDcelHalfEdge edge = dcel.HalfEdges[halfEdgeIds[i]];
                ExactPlanarDcelHalfEdge next = dcel.HalfEdges[halfEdgeIds[(i + 1) % halfEdgeIds.Count]];
                if (edge.TargetVertexId != next.OriginVertexId)
                {
                    diagnostic = "A boundary run is not a closed contiguous half-edge cycle.";
                    return false;
                }
                ExactVector2 point = dcel.Vertices[edge.OriginVertexId].Position;
                if (result.Points.Contains(point))
                {
                    diagnostic = "A decomposed boundary loop repeats a vertex and is not a simple contour candidate.";
                    return false;
                }
                result.Points.Add(point);
                result.HalfEdgeIds.Add(edge.Id);
                result.EdgeIndices.Add(edge.ArrangementEdgeIndex);
                if (edge.Id < result.FirstHalfEdgeId) result.FirstHalfEdgeId = edge.Id;
            }

            result.Area2 = ExactPlanarRegionBuilder.SignedArea2(result.Points);
            if (result.Area2.IsZero)
            {
                diagnostic = "A decomposed boundary loop has zero exact signed area.";
                return false;
            }
            loop = result;
            return true;
        }

        private static bool TryFindLeftWitness(ExactPlanarDcel dcel, LoopData loop, out ExactVector2 witness)
        {
            witness = default(ExactVector2);
            for (int i = 0; i < loop.HalfEdgeIds.Count; i++)
            {
                ExactPlanarDcelHalfEdge halfEdge = dcel.HalfEdges[loop.HalfEdgeIds[i]];
                ExactVector2 a = dcel.Vertices[halfEdge.OriginVertexId].Position;
                ExactVector2 b = dcel.Vertices[halfEdge.TargetVertexId].Position;
                ExactVector2 direction = b - a;
                ExactVector2 leftNormal = new ExactVector2(-direction.Y, direction.X);
                ExactVector2 midpoint = (a + b) * (ExactRational.One / new ExactRational(2));
                ExactVector2 rayEnd = midpoint + leftNormal;
                var ray = new ExactSegment2(midpoint, rayEnd);
                bool blocked = false;
                bool hasPositiveIntersection = false;
                ExactRational nearest = ExactRational.One;

                for (int e = 0; e < dcel.Arrangement.Edges.Count; e++)
                {
                    ExactSegment2Intersection hit = ExactSegment2IntersectionClassifier.Classify(ray,
                        dcel.Arrangement.Edges[e].Segment);
                    if (hit.Kind == ExactSegment2IntersectionKind.None) continue;
                    if (hit.Kind == ExactSegment2IntersectionKind.OverlapSegment)
                    {
                        blocked = true;
                        break;
                    }
                    if (hit.Point.Equals(midpoint) && e == halfEdge.ArrangementEdgeIndex) continue;
                    ExactRational parameter = !leftNormal.X.IsZero
                        ? (hit.Point.X - midpoint.X) / leftNormal.X
                        : (hit.Point.Y - midpoint.Y) / leftNormal.Y;
                    if (parameter.IsZero)
                    {
                        blocked = true;
                        break;
                    }
                    if (parameter.Sign > 0 && parameter <= ExactRational.One &&
                        (!hasPositiveIntersection || parameter < nearest))
                    {
                        nearest = parameter;
                        hasPositiveIntersection = true;
                    }
                }
                if (blocked) continue;

                ExactRational scale = hasPositiveIntersection
                    ? nearest / new ExactRational(2)
                    : ExactRational.One;
                ExactVector2 candidate = midpoint + leftNormal * scale;
                if (ExactVector2.Cross(direction, candidate - midpoint).Sign <= 0) continue;

                // Certify the open midpoint-to-witness segment contains no arrangement contact.
                var witnessRay = new ExactSegment2(midpoint, candidate);
                bool clear = true;
                for (int e = 0; e < dcel.Arrangement.Edges.Count; e++)
                {
                    ExactSegment2Intersection hit = ExactSegment2IntersectionClassifier.Classify(witnessRay,
                        dcel.Arrangement.Edges[e].Segment);
                    if (hit.Kind == ExactSegment2IntersectionKind.None) continue;
                    if (hit.Kind == ExactSegment2IntersectionKind.Point && hit.Point.Equals(midpoint) &&
                        e == halfEdge.ArrangementEdgeIndex) continue;
                    clear = false;
                    break;
                }
                if (!clear) continue;
                witness = candidate;
                return true;
            }
            return false;
        }

        private static int FindSmallestContainingFace(List<FaceDraft> drafts, ExactVector2 point)
        {
            int best = -1;
            ExactRational bestArea = ExactRational.Zero;
            for (int i = 0; i < drafts.Count; i++)
            {
                FaceDraft draft = drafts[i];
                if (LocateLoop(point, draft.Outer) != ExactRegionPointLocation.Inside) continue;
                bool inHole = false;
                for (int h = 0; h < draft.Holes.Count; h++)
                {
                    ExactRegionPointLocation holeLocation = LocateLoop(point, draft.Holes[h]);
                    if (holeLocation == ExactRegionPointLocation.Boundary) return -1;
                    if (holeLocation == ExactRegionPointLocation.Inside) { inHole = true; break; }
                }
                if (inHole) continue;

                ExactRational area = draft.Outer.Area2.Abs();
                if (best < 0 || area < bestArea)
                {
                    best = i;
                    bestArea = area;
                }
                else if (area == bestArea)
                {
                    return -1;
                }
            }
            return best;
        }

        private static ExactRegionPointLocation LocateLoop(ExactVector2 point, LoopData loop)
        {
            return ExactPlanarRegionBuilder.LocateInLoop(point, loop.Points);
        }

        private static bool ContainsEquivalentLoop(List<LoopData> loops, LoopData candidate)
        {
            for (int i = 0; i < loops.Count; i++)
            {
                if (loops[i].EdgeIndices.Count != candidate.EdgeIndices.Count) continue;
                bool same = true;
                for (int j = 0; j < candidate.EdgeIndices.Count; j++)
                    if (!loops[i].EdgeIndices.Contains(candidate.EdgeIndices[j])) { same = false; break; }
                if (same) return true;
            }
            return false;
        }

        private static bool LoopHasWalk(ExactPlanarDcel dcel, LoopData loop, int walkId)
        {
            for (int i = 0; i < loop.HalfEdgeIds.Count; i++)
                if (dcel.HalfEdges[loop.HalfEdgeIds[i]].BoundaryWalkId == walkId) return true;
            return false;
        }

        private static List<ExactVector2> OrientLoop(List<ExactVector2> points, int sourceOrientation)
        {
            var result = new List<ExactVector2>(points.Count);
            if (sourceOrientation >= 0)
            {
                result.AddRange(points);
            }
            else
            {
                for (int i = points.Count - 1; i >= 0; i--) result.Add(points[i]);
            }
            return result;
        }

        private static int CompareFaceDrafts(FaceDraft a, FaceDraft b)
        {
            int c = a.SortKey.CompareTo(b.SortKey);
            if (c != 0) return c;
            c = ExactSegment2.ComparePoints(a.Outer.Points[0], b.Outer.Points[0]);
            if (c != 0) return c;
            return a.Outer.Area2.CompareTo(b.Outer.Area2);
        }

        private static bool BuildAndValidateAdjacency(ExactPlanarDcel dcel, ExactPlanarRegion region,
            Dictionary<int, List<EdgeUse>> edgeUses,
            out List<ExactFragmentAdjacency> links, out string diagnostic)
        {
            links = new List<ExactFragmentAdjacency>();
            diagnostic = string.Empty;
            int boundarySegmentCount = region.OuterBoundary.Count;
            for (int h = 0; h < region.HoleCount; h++) boundarySegmentCount += region.GetHole(h).Count;

            var firstHalfEdgeByArrangementEdge = new int[dcel.Arrangement.Edges.Count];
            for (int i = 0; i < firstHalfEdgeByArrangementEdge.Length; i++) firstHalfEdgeByArrangementEdge[i] = -1;
            for (int i = 0; i < dcel.HalfEdges.Count; i++)
            {
                int edge = dcel.HalfEdges[i].ArrangementEdgeIndex;
                if (firstHalfEdgeByArrangementEdge[edge] < 0) firstHalfEdgeByArrangementEdge[edge] = i;
            }

            for (int edgeIndex = 0; edgeIndex < dcel.Arrangement.Edges.Count; edgeIndex++)
            {
                List<EdgeUse> uses;
                if (!edgeUses.TryGetValue(edgeIndex, out uses)) uses = new List<EdgeUse>();
                if (uses.Count > 2)
                {
                    diagnostic = "Arrangement edge " + edgeIndex + " is used by more than two material fragments.";
                    return false;
                }

                int firstHalfEdgeId = firstHalfEdgeByArrangementEdge[edgeIndex];
                if (firstHalfEdgeId < 0)
                {
                    diagnostic = "Arrangement edge " + edgeIndex + " has no DCEL half-edge pair.";
                    return false;
                }
                ExactPlanarDcelHalfEdge firstHalfEdge = dcel.HalfEdges[firstHalfEdgeId];
                bool isBridge = dcel.HalfEdges[firstHalfEdge.TwinId].BoundaryWalkId == firstHalfEdge.BoundaryWalkId;

                bool hasBoundarySource = false;
                bool hasConstraintSource = false;
                IReadOnlyList<int> sources = dcel.Arrangement.Edges[edgeIndex].SourceSegmentIndices;
                for (int s = 0; s < sources.Count; s++)
                {
                    if (sources[s] < boundarySegmentCount) hasBoundarySource = true;
                    else hasConstraintSource = true;
                }

                if (uses.Count == 0)
                {
                    if (!isBridge || !hasConstraintSource)
                    {
                        diagnostic = "Unreferenced arrangement edge " + edgeIndex + " is not a validated non-separating constraint bridge.";
                        return false;
                    }
                }
                else if (uses.Count == 1)
                {
                    if (!hasBoundarySource || hasConstraintSource || isBridge)
                    {
                        diagnostic = "Single-use arrangement edge " + edgeIndex + " is not a physical source boundary edge.";
                        return false;
                    }
                }
                else
                {
                    if (!hasConstraintSource || isBridge)
                    {
                        diagnostic = "Two-fragment arrangement edge " + edgeIndex + " is not a separating constraint edge.";
                        return false;
                    }
                    if (uses[0].FragmentId == uses[1].FragmentId || uses[0].Direction == uses[1].Direction)
                    {
                        diagnostic = "Adjacent fragments do not use shared arrangement edge " + edgeIndex + " in opposite directions.";
                        return false;
                    }
                    links.Add(new ExactFragmentAdjacency(uses[0].FragmentId, uses[1].FragmentId,
                        dcel.Arrangement.Edges[edgeIndex].Segment, edgeIndex));
                }
            }

            return true;
        }

        private static ExactPlanarDcelFaceExtractionResult Fail(ExactPlanarDcelFaceExtractionStatus status,
            string diagnostic)
        {
            return new ExactPlanarDcelFaceExtractionResult(status, diagnostic,
                new List<ExactPlanarDcelFace>(), null);
        }
    }
}
