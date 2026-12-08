using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    [Serializable]
    public sealed class SkeletonCollarStitchOptions
    {
        public int BoundaryLoopA { get; set; }
        public int BoundaryLoopB { get; set; }
        public bool EqualizeRingCounts { get; set; } = true;
        public float MaximumPairDistance { get; set; } = float.PositiveInfinity;
        /// <summary>Optional explicit reverse-cyclic correspondence selected by a caller that has conformed the source rings.</summary>
        public int AlignmentOffset { get; set; } = -1;
        public float MinimumEdgeLength { get; set; } = 0f;
        public int MaximumRingCount { get; set; } = 512;
        public int SmoothingGroup { get; set; } = 0;
        public int MaterialSlot { get; set; } = 0;
    }

    public sealed class SkeletonCollarStitchResult
    {
        public bool Success { get; private set; }
        public HalfEdgeMesh Mesh { get; private set; }
        public TopologyValidationReport Validation { get; private set; }
        public string Error { get; private set; }
        public int RingCount { get; private set; }
        public float MaximumPairDistance { get; private set; }
        public IReadOnlyList<TopologyId> CollarFaceIds { get; private set; }

        internal SkeletonCollarStitchResult(bool success, HalfEdgeMesh mesh,
            TopologyValidationReport validation, string error, int ringCount, float maxDistance,
            IList<TopologyId> collarFaceIds = null)
        {
            Success = success; Mesh = mesh; Validation = validation; Error = error ?? string.Empty;
            RingCount = ringCount; MaximumPairDistance = maxDistance;
            CollarFaceIds = (collarFaceIds == null ? new List<TopologyId>() : new List<TopologyId>(collarFaceIds)).AsReadOnly();
        }
    }

    /// <summary>
    /// Joins two explicit boundary loops with a welded quad collar. It does not fuse overlapping
    /// closed solids: callers must supply open boundary loops at the intended junction.
    /// Source meshes are never mutated.
    /// </summary>
    public static class SkeletonCollarStitcher
    {
        public static SkeletonCollarStitchResult Stitch(HalfEdgeMesh sourceA, HalfEdgeMesh sourceB,
            SkeletonCollarStitchOptions options = null)
        {
            options = options ?? new SkeletonCollarStitchOptions();
            if (sourceA == null) return Fail("Source mesh A is null.");
            if (sourceB == null) return Fail("Source mesh B is null.");
            if (options.BoundaryLoopA < 0 || options.BoundaryLoopB < 0) return Fail("Boundary loop indices cannot be negative.");
            if (options.MaximumRingCount < 3) return Fail("MaximumRingCount must be at least 3.");
            if (options.MaterialSlot < 0 || options.SmoothingGroup < 0) return Fail("MaterialSlot and SmoothingGroup cannot be negative.");
            if (float.IsNaN(options.MaximumPairDistance) || options.MaximumPairDistance <= 0f) return Fail("MaximumPairDistance must be positive.");

            HalfEdgeMesh a = sourceA;
            HalfEdgeMesh b = sourceB;
            BoundaryLoop loopA, loopB;
            string error;
            if (!TryGetLoop(a, options.BoundaryLoopA, out loopA, out error)) return Fail("Mesh A: " + error);
            if (!TryGetLoop(b, options.BoundaryLoopB, out loopB, out error)) return Fail("Mesh B: " + error);

            int targetCount = Math.Max(loopA.VertexIds.Count, loopB.VertexIds.Count);
            if (targetCount > options.MaximumRingCount) return Fail("Required ring count " + targetCount + " exceeds MaximumRingCount " + options.MaximumRingCount + ".");
            if (loopA.VertexIds.Count != loopB.VertexIds.Count && !options.EqualizeRingCounts)
                return Fail("Boundary loops have different ring counts and equalization is disabled.");

            if (loopA.VertexIds.Count != targetCount)
            {
                if (!TrySplitLoopToCount(ref a, options.BoundaryLoopA, targetCount, options.MinimumEdgeLength, out error)) return Fail("Mesh A ring equalization failed: " + error);
                if (!TryGetLoop(a, options.BoundaryLoopA, out loopA, out error)) return Fail("Mesh A loop reacquisition failed: " + error);
            }
            if (loopB.VertexIds.Count != targetCount)
            {
                if (!TrySplitLoopToCount(ref b, options.BoundaryLoopB, targetCount, options.MinimumEdgeLength, out error)) return Fail("Mesh B ring equalization failed: " + error);
                if (!TryGetLoop(b, options.BoundaryLoopB, out loopB, out error)) return Fail("Mesh B loop reacquisition failed: " + error);
            }

            int count = loopA.VertexIds.Count;
            if (count != loopB.VertexIds.Count) return Fail("Ring equalization did not produce matching counts.");
            if (options.AlignmentOffset < -1 || options.AlignmentOffset >= count)
                return Fail("AlignmentOffset must be -1 (automatic) or a valid ring index.");
            int offset;
            bool reverse;
            float maxPairDistance;
            if (!TryAlignLoops(a, loopA, b, loopB, options.MaximumPairDistance, options.AlignmentOffset,
                out offset, out reverse, out maxPairDistance, out error))
                return Fail(error);

            try
            {
                TopologyIdAllocator allocator = new TopologyIdAllocator();
                allocator.ReserveAbove(a.FindNextIdFloor());
                allocator.ReserveAbove(b.FindNextIdFloor());
                List<TopologyVertexRecord> vertices = new List<TopologyVertexRecord>(a.VertexCount + b.VertexCount);
                List<TopologyFaceRecord> faces = new List<TopologyFaceRecord>(a.FaceCount + b.FaceCount + count);
                Dictionary<TopologyId, TopologyId> mapB = new Dictionary<TopologyId, TopologyId>();

                for (int i = 0; i < a.VertexCount; i++)
                {
                    HalfEdgeVertexData v = a.GetVertex(i);
                    vertices.Add(new TopologyVertexRecord(v.Id, v.Position, v.SeamGroup));
                }
                for (int i = 0; i < b.VertexCount; i++)
                {
                    HalfEdgeVertexData v = b.GetVertex(i);
                    TopologyId id = allocator.Next();
                    mapB.Add(v.Id, id);
                    vertices.Add(new TopologyVertexRecord(id, v.Position, v.SeamGroup));
                }
                for (int i = 0; i < a.FaceCount; i++)
                {
                    HalfEdgeFaceData f = a.GetFace(i);
                    faces.Add(new TopologyFaceRecord(f.Id, a.GetFaceVertexIds(i), f.MaterialSlot, f.PanelId,
                        f.SmoothingGroup, f.ZoneId, f.PartRoleId, f.TagMask));
                }
                for (int i = 0; i < b.FaceCount; i++)
                {
                    HalfEdgeFaceData f = b.GetFace(i);
                    TopologyId[] oldLoop = b.GetFaceVertexIds(i);
                    TopologyId[] remapped = new TopologyId[oldLoop.Length];
                    for (int c = 0; c < oldLoop.Length; c++) remapped[c] = mapB[oldLoop[c]];
                    faces.Add(new TopologyFaceRecord(allocator.Next(), remapped, f.MaterialSlot, f.PanelId,
                        f.SmoothingGroup, f.ZoneId, f.PartRoleId, f.TagMask));
                }

                TopologyId[] ringA = ToIds(loopA.VertexIds);
                TopologyId[] ringB = new TopologyId[count];
                for (int i = 0; i < count; i++)
                {
                    int sourceIndex = reverse ? Mod(offset - i, count) : Mod(offset + i, count);
                    ringB[i] = mapB[loopB.VertexIds[sourceIndex]];
                }

                // BoundaryLoop.VertexIds follows the exterior half-edge direction. The new collar
                // face must use that same direction (the existing interior face runs oppositely),
                // otherwise the rebuild sees duplicate directed edges. B is paired in reverse
                // cyclic order so the second collar rim follows B's exterior boundary direction too.
                List<TopologyId> collarFaceIds = new List<TopologyId>(count);
                for (int i = 0; i < count; i++)
                {
                    int next = (i + 1) % count;
                    TopologyId collarFaceId = allocator.Next();
                    TopologyId[] quad = { ringA[i], ringA[next], ringB[next], ringB[i] };
                    faces.Add(new TopologyFaceRecord(collarFaceId, quad, options.MaterialSlot, 0,
                        options.SmoothingGroup, 0, 0, 0U));
                    collarFaceIds.Add(collarFaceId);
                }

                float minimumEdge = options.MinimumEdgeLength > 0f
                    ? options.MinimumEdgeLength : ComputeMinimumEdge(vertices);
                HalfEdgeMesh stitched;
                TopologyValidationReport report;
                if (!HalfEdgeMeshBuilder.TryBuildFromRecords(vertices, faces, null, allocator,
                    minimumEdge, out stitched, out report, out error))
                    return Fail("Half-edge rebuild rejected collar: " + error);
                report = HalfEdgeTopologyValidator.Validate(stitched, false);
                if (!report.IsValid) return new SkeletonCollarStitchResult(false, null, report,
                    "Stitched topology failed validation: " + report.ToSummary(), count, maxPairDistance, collarFaceIds);
                return new SkeletonCollarStitchResult(true, stitched, report, string.Empty,
                    count, maxPairDistance, collarFaceIds);
            }
            catch (Exception exception)
            {
                return Fail("Collar stitching failed: " + exception.Message);
            }
        }

        /// <summary>
        /// Joins two open boundary loops by welding their corresponding vertices into one shared
        /// ring. Unlike Stitch(), this creates no intermediate collar faces: the source surfaces
        /// become directly adjacent along the welded seam. The B ring is mapped in reverse cyclic
        /// order so the two incident face loops consume every seam edge with opposite directions.
        /// </summary>
        public static SkeletonCollarStitchResult JoinCoincidentBoundaryLoops(HalfEdgeMesh sourceA,
            HalfEdgeMesh sourceB, SkeletonCollarStitchOptions options = null)
        {
            options = options ?? new SkeletonCollarStitchOptions();
            if (sourceA == null) return Fail("Source mesh A is null.");
            if (sourceB == null) return Fail("Source mesh B is null.");
            if (options.BoundaryLoopA < 0 || options.BoundaryLoopB < 0)
                return Fail("Boundary loop indices cannot be negative.");
            if (!IsFinite(options.MaximumPairDistance) || options.MaximumPairDistance <= 0f)
                return Fail("MaximumPairDistance must be finite and positive for a welded seam.");

            BoundaryLoop loopA, loopB;
            string error;
            if (!TryGetLoop(sourceA, options.BoundaryLoopA, out loopA, out error)) return Fail("Mesh A: " + error);
            if (!TryGetLoop(sourceB, options.BoundaryLoopB, out loopB, out error)) return Fail("Mesh B: " + error);
            if (loopA.VertexIds.Count < 3 || loopA.VertexIds.Count != loopB.VertexIds.Count)
                return Fail("Welded boundary loops must have the same count of at least three vertices (A=" +
                    loopA.VertexIds.Count + ", B=" + loopB.VertexIds.Count + "). No resampling is performed.");

            List<BoundaryLoop> sourceLoopsA = sourceA.GetBoundaryLoops(out error);
            if (sourceLoopsA == null) return Fail("Mesh A boundary enumeration failed: " + error);
            List<BoundaryLoop> sourceLoopsB = sourceB.GetBoundaryLoops(out error);
            if (sourceLoopsB == null) return Fail("Mesh B boundary enumeration failed: " + error);

            int count = loopA.VertexIds.Count;
            int expectedRemainingBoundaryLoops = sourceLoopsA.Count + sourceLoopsB.Count - 2;
            int bestOffset = -1;
            double bestScore = double.PositiveInfinity;
            float bestMaximum = 0f;
            int offsetStart = options.AlignmentOffset >= 0 ? options.AlignmentOffset : 0;
            int offsetEnd = options.AlignmentOffset >= 0 ? options.AlignmentOffset + 1 : count;
            if (options.AlignmentOffset < -1 || options.AlignmentOffset >= count)
                return Fail("AlignmentOffset must be -1 (automatic) or a valid boundary-ring index.");
            for (int offset = offsetStart; offset < offsetEnd; offset++)
            {
                double score = 0d;
                float localMaximum = 0f;
                bool valid = true;
                for (int i = 0; i < count; i++)
                {
                    int j = Mod(offset - i, count);
                    KernelVector3 a, b;
                    if (!sourceA.TryGetVertexPosition(loopA.VertexIds[i], out a) ||
                        !sourceB.TryGetVertexPosition(loopB.VertexIds[j], out b))
                        return Fail("A boundary loop contains a vertex ID that cannot be resolved.");
                    float distance = (a - b).Magnitude;
                    if (!IsFinite(distance)) return Fail("A boundary correspondence has a non-finite distance.");
                    if (distance > options.MaximumPairDistance) { valid = false; break; }
                    score += distance * distance;
                    localMaximum = Math.Max(localMaximum, distance);
                }
                if (valid && score < bestScore)
                {
                    bestScore = score;
                    bestOffset = offset;
                    bestMaximum = localMaximum;
                }
            }
            if (bestOffset < 0)
                return Fail("No reverse-cyclic boundary correspondence is within MaximumPairDistance=" +
                    options.MaximumPairDistance + ". The source rings must be conformed before welding.");

            try
            {
                var mapB = new Dictionary<TopologyId, TopologyId>(sourceB.VertexCount);
                var seamB = new HashSet<TopologyId>(loopB.VertexIds);
                for (int i = 0; i < count; i++)
                    mapB.Add(loopB.VertexIds[Mod(bestOffset - i, count)], loopA.VertexIds[i]);

                TopologyIdAllocator allocator = new TopologyIdAllocator();
                allocator.ReserveAbove(sourceA.FindNextIdFloor());
                allocator.ReserveAbove(sourceB.FindNextIdFloor());

                List<TopologyVertexRecord> vertices = new List<TopologyVertexRecord>(
                    sourceA.VertexCount + sourceB.VertexCount - count);
                for (int i = 0; i < sourceA.VertexCount; i++)
                {
                    HalfEdgeVertexData vertex = sourceA.GetVertex(i);
                    vertices.Add(new TopologyVertexRecord(vertex.Id, vertex.Position, vertex.SeamGroup));
                }
                for (int i = 0; i < sourceB.VertexCount; i++)
                {
                    HalfEdgeVertexData vertex = sourceB.GetVertex(i);
                    if (seamB.Contains(vertex.Id)) continue;
                    mapB.Add(vertex.Id, allocator.Next());
                    vertices.Add(new TopologyVertexRecord(mapB[vertex.Id], vertex.Position, vertex.SeamGroup));
                }

                List<TopologyFaceRecord> faces = new List<TopologyFaceRecord>(sourceA.FaceCount + sourceB.FaceCount);
                for (int i = 0; i < sourceA.FaceCount; i++)
                {
                    HalfEdgeFaceData face = sourceA.GetFace(i);
                    faces.Add(new TopologyFaceRecord(face.Id, sourceA.GetFaceVertexIds(i), face.MaterialSlot,
                        face.PanelId, face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
                }
                for (int i = 0; i < sourceB.FaceCount; i++)
                {
                    HalfEdgeFaceData face = sourceB.GetFace(i);
                    TopologyId[] oldLoop = sourceB.GetFaceVertexIds(i);
                    TopologyId[] remapped = new TopologyId[oldLoop.Length];
                    for (int c = 0; c < oldLoop.Length; c++) remapped[c] = mapB[oldLoop[c]];
                    faces.Add(new TopologyFaceRecord(allocator.Next(), remapped, face.MaterialSlot,
                        face.PanelId, face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
                }

                float minimumEdge = options.MinimumEdgeLength > 0f
                    ? options.MinimumEdgeLength : ComputeMinimumEdge(vertices);
                HalfEdgeMesh joined;
                TopologyValidationReport report;
                if (!HalfEdgeMeshBuilder.TryBuildFromRecords(vertices, faces, null, allocator,
                    minimumEdge, out joined, out report, out error))
                    return Fail("Half-edge boundary weld was rejected: " + error);
                report = HalfEdgeTopologyValidator.Validate(joined, false);
                if (!report.IsValid)
                    return new SkeletonCollarStitchResult(false, null, report,
                        "Welded boundary topology failed validation: " + report.ToSummary(), count, bestMaximum);

                // Every welded edge must now have exactly two incident faces. The topology builder
                // validates directed-edge pairing; the explicit loop check guards against a seam
                // that was accidentally left open by a malformed source mesh.
                List<BoundaryLoop> remaining = joined.GetBoundaryLoops(out error);
                if (remaining == null)
                    return Fail("Could not inspect welded boundary loops: " + error);
                if (remaining.Count != expectedRemainingBoundaryLoops)
                    return Fail("Boundary weld changed the open-loop count unexpectedly. Expected " +
                        expectedRemainingBoundaryLoops + " remaining loops, got " + remaining.Count + ".");
                return new SkeletonCollarStitchResult(true, joined, report, string.Empty,
                    count, bestMaximum, null);
            }
            catch (Exception exception)
            {
                return Fail("Boundary-loop weld failed: " + exception.Message);
            }
        }

        private static bool TrySplitLoopToCount(ref HalfEdgeMesh mesh, int loopIndex, int targetCount,
            float minimumEdgeLength, out string error)
        {
            error = string.Empty;
            while (true)
            {
                BoundaryLoop loop;
                if (!TryGetLoop(mesh, loopIndex, out loop, out error)) return false;
                if (loop.VertexIds.Count >= targetCount) return loop.VertexIds.Count == targetCount;
                int longest = -1;
                float longestLength = -1f;
                for (int i = 0; i < loop.VertexIds.Count; i++)
                {
                    KernelVector3 p0, p1;
                    mesh.TryGetVertexPosition(loop.VertexIds[i], out p0);
                    mesh.TryGetVertexPosition(loop.VertexIds[(i + 1) % loop.VertexIds.Count], out p1);
                    float length = (p1 - p0).Magnitude;
                    if (length > longestLength) { longestLength = length; longest = i; }
                }
                float required = minimumEdgeLength > 0f ? minimumEdgeLength : TopologyTolerancePolicy.FromMesh(mesh).MinimumEdgeLength;
                if (longest < 0 || longestLength <= required * 2f)
                { error = "No boundary edge has enough length to split without violating the minimum edge length."; return false; }
                int edgeIndex;
                if (!mesh.TryGetEdgeIndex(loop.EdgeIds[longest], out edgeIndex))
                { error = "Boundary edge disappeared during ring equalization."; return false; }
                TopologyEditResult split = HalfEdgeMeshOperations.SplitEdge(mesh, loop.EdgeIds[longest]);
                mesh = split.Mesh;
            }
        }

        private static bool TryGetLoop(HalfEdgeMesh mesh, int index, out BoundaryLoop loop, out string error)
        {
            List<BoundaryLoop> loops = mesh.GetBoundaryLoops(out error);
            if (!string.IsNullOrEmpty(error)) { loop = null; return false; }
            if (index >= loops.Count) { loop = null; error = "Boundary loop index " + index + " is outside loop count " + loops.Count + "."; return false; }
            loop = loops[index];
            return true;
        }

        private static bool TryAlignLoops(HalfEdgeMesh a, BoundaryLoop loopA, HalfEdgeMesh b, BoundaryLoop loopB,
            float maximumDistance, int explicitOffset, out int bestOffset, out bool bestReverse, out float maxDistance, out string error)
        {
            bestOffset = 0; bestReverse = true; maxDistance = 0f; error = string.Empty;
            int count = loopA.VertexIds.Count;
            double bestScore = double.PositiveInfinity;
            float bestMaximum = 0f;
            int distanceRejected = 0;
            int polygonRejected = 0;
            string firstPolygonFailure = string.Empty;
            TopologyTolerancePolicy combinedTolerance = TopologyTolerancePolicy.FromBounds(GetCombinedBounds(a, b));
            float planarityTolerance = combinedTolerance.Planarity;

            // Opposite cyclic correspondence is required so both exterior boundary loops are
            // consumed with the correct half-edge direction. Distance alone is not sufficient:
            // a low-distance offset can twist one or more collar quads into a bow-tie. Evaluate
            // every cyclic offset and only rank candidates whose complete strip is valid.
            int offsetStart = explicitOffset >= 0 ? explicitOffset : 0;
            int offsetEnd = explicitOffset >= 0 ? explicitOffset + 1 : count;
            for (int offset = offsetStart; offset < offsetEnd; offset++)
            {
                double score = 0d;
                float localMax = 0f;
                KernelVector3[] ringA = new KernelVector3[count];
                KernelVector3[] ringB = new KernelVector3[count];
                for (int i = 0; i < count; i++)
                {
                    int j = Mod(offset - i, count);
                    if (!a.TryGetVertexPosition(loopA.VertexIds[i], out ringA[i]) ||
                        !b.TryGetVertexPosition(loopB.VertexIds[j], out ringB[i]))
                    { error = "Boundary loop contains a vertex ID that cannot be resolved."; return false; }
                    float distance = (ringA[i] - ringB[i]).Magnitude;
                    score += distance * distance;
                    if (distance > localMax) localMax = distance;
                }

                if (localMax > maximumDistance)
                { distanceRejected++; continue; }

                int invalidQuad;
                string quadError;
                if (!AreCollarQuadsValid(ringA, ringB, planarityTolerance, combinedTolerance.MinimumFaceArea,
                    out invalidQuad, out quadError))
                {
                    polygonRejected++;
                    if (string.IsNullOrEmpty(firstPolygonFailure))
                        firstPolygonFailure = "offset " + offset + ", quad " + invalidQuad + ": " + quadError;
                    continue;
                }

                if (score < bestScore)
                {
                    bestScore = score;
                    bestOffset = offset;
                    bestReverse = true;
                    bestMaximum = localMax;
                }
            }

            if (double.IsPositiveInfinity(bestScore))
            {
                error = "No valid cyclic collar alignment exists. candidates=" + (explicitOffset >= 0 ? 1 : count) +
                    ", exceeded maximum pair distance=" + distanceRejected +
                    ", rejected for invalid/non-planar collar quads=" + polygonRejected +
                    (string.IsNullOrEmpty(firstPolygonFailure) ? string.Empty : "; first failure: " + firstPolygonFailure) +
                    ". The source rings must be repositioned or reoriented; no topology validation was bypassed.";
                return false;
            }

            maxDistance = bestMaximum;
            return true;
        }

        private static bool AreCollarQuadsValid(KernelVector3[] ringA, KernelVector3[] ringB,
            float modelPlanarityTolerance, float polygonAreaTolerance, out int invalidQuad, out string error)
        {
            invalidQuad = -1;
            error = string.Empty;
            int count = ringA.Length;
            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                KernelVector3[] points = { ringA[i], ringA[next], ringB[next], ringB[i] };
                KernelVector3 normal = KernelVector3.Zero;
                float faceScale = 0f;
                for (int p = 0; p < 4; p++)
                {
                    KernelVector3 current = points[p];
                    KernelVector3 following = points[(p + 1) % 4];
                    normal += new KernelVector3(
                        (current.Y - following.Y) * (current.Z + following.Z),
                        (current.Z - following.Z) * (current.X + following.X),
                        (current.X - following.X) * (current.Y + following.Y));
                    faceScale = Math.Max(faceScale, (following - current).Magnitude);
                }
                float doubledArea = normal.Magnitude;
                float minimumArea = polygonAreaTolerance;
                if (!IsFinite(doubledArea) || doubledArea * 0.5f <= minimumArea)
                {
                    invalidQuad = i; error = "quad has zero or near-zero area"; return false;
                }

                KernelVector3 unitNormal = normal / doubledArea;
                KernelVector3 origin = points[0];
                KernelVector3 absolute = KernelVector3.Abs(unitNormal);
                int dropAxis = absolute.X >= absolute.Y && absolute.X >= absolute.Z ? 0 :
                    (absolute.Y >= absolute.Z ? 1 : 2);
                List<KernelVector2> projected = new List<KernelVector2>(4);
                float maxDeviation = 0f;
                for (int p = 0; p < 4; p++)
                {
                    KernelVector3 point = points[p];
                    maxDeviation = Math.Max(maxDeviation, Math.Abs(KernelVector3.Dot(point - origin, unitNormal)));
                    if (dropAxis == 0) projected.Add(new KernelVector2(point.Y, point.Z));
                    else if (dropAxis == 1) projected.Add(new KernelVector2(point.Z, point.X));
                    else projected.Add(new KernelVector2(point.X, point.Y));
                }
                float allowedPlanarity = Math.Max(modelPlanarityTolerance, faceScale * 1e-5f);
                if (maxDeviation > allowedPlanarity)
                {
                    invalidQuad = i;
                    error = "quad is non-planar beyond tolerance " + allowedPlanarity + " (deviation=" + maxDeviation + ")";
                    return false;
                }
                double signedArea = 0d;
                for (int p = 0; p < 4; p++)
                {
                    KernelVector2 current = projected[p];
                    KernelVector2 following = projected[(p + 1) % 4];
                    signedArea += (double)current.X * following.Y - (double)current.Y * following.X;
                }
                List<int> triangles;
                string polygonError;
                float areaEpsilon = Math.Max(polygonAreaTolerance, Math.Max(faceScale * faceScale * 1e-10f, 1e-24f));
                if (!SimplePolygonTriangulator.TryTriangulate(projected, signedArea > 0d,
                    out triangles, out polygonError, areaEpsilon))
                {
                    invalidQuad = i;
                    error = polygonError;
                    return false;
                }
            }
            return true;
        }

        private static KernelBounds3 GetCombinedBounds(HalfEdgeMesh a, HalfEdgeMesh b)
        {
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < a.VertexCount; i++)
            {
                KernelVector3 point = a.GetVertex(i).Position;
                bounds = bounds.IsValid ? bounds.Encapsulate(point) : new KernelBounds3(point, point);
            }
            for (int i = 0; i < b.VertexCount; i++)
            {
                KernelVector3 point = b.GetVertex(i).Position;
                bounds = bounds.IsValid ? bounds.Encapsulate(point) : new KernelBounds3(point, point);
            }
            if (!bounds.IsValid) throw new InvalidOperationException("Cannot align collar loops from empty mesh bounds.");
            return bounds;
        }

        private static float ComputeMinimumEdge(IList<TopologyVertexRecord> vertices)
        {
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < vertices.Count; i++)
                bounds = bounds.IsValid ? bounds.Encapsulate(vertices[i].Position) : new KernelBounds3(vertices[i].Position, vertices[i].Position);
            return TopologyTolerancePolicy.FromBounds(bounds).MinimumEdgeLength;
        }

        private static TopologyId[] ToIds(IReadOnlyList<TopologyId> values)
        {
            TopologyId[] result = new TopologyId[values.Count];
            for (int i = 0; i < values.Count; i++) result[i] = values[i];
            return result;
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
        private static int Mod(int value, int modulus) { int result = value % modulus; return result < 0 ? result + modulus : result; }
        private static SkeletonCollarStitchResult Fail(string error)
        { return new SkeletonCollarStitchResult(false, null, null, error, 0, 0f); }
    }
}
