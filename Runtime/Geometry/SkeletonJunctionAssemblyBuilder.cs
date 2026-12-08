using System;
using System.Collections.Generic;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>One complete, closed Half-Edge mesh assembled around one multiway branch junction.</summary>
    public sealed class SkeletonJunctionAssembly
    {
        public HalfEdgeMesh Mesh { get; private set; }
        public TopologyValidationReport Validation { get; private set; }
        public TriangleMeshIntersectionReport IntersectionValidation { get; private set; }
        public string JunctionId { get; private set; }
        public float JunctionRadius { get; private set; }
        public int PortCount { get; private set; }
        public int StitchedPortCount { get; private set; }
        public float MaximumBoundaryConformDisplacement { get; private set; }
        /// <summary>Compatibility alias for the pre-G4.8 collar-distance metric.</summary>
        public float MaximumStitchDistance { get { return MaximumBoundaryConformDisplacement; } }
        public double SignedVolume { get; private set; }
        public RenderMeshData RenderData { get; private set; }
        public float MaximumSeamNormalAngleDegrees { get; private set; }
        public int SeamNormalPairCount { get; private set; }
        /// <summary>The exact preflight plan consumed by a multi-station assembly, or null for legacy single-hub builds.</summary>
        public SkeletonJunctionRadiusPlan ConstraintPlan { get; private set; }
        /// <summary>Per-span clearance certificates measured after port trimming and boundary conformation.</summary>
        public IReadOnlyList<SkeletonTrimmedSurfaceClearanceRecord> TrimmedSurfaceClearanceReports { get; private set; }
        /// <summary>Complete unordered-pair clearance matrix for all pre-weld BranchPatch and SweepSpan components.</summary>
        public SkeletonSurfaceClearanceMatrixReport GlobalSurfaceClearanceMatrix { get; private set; }

        internal SkeletonJunctionAssembly(HalfEdgeMesh mesh, TopologyValidationReport validation,
            TriangleMeshIntersectionReport intersectionValidation, RenderMeshData renderData,
            string junctionId, float radius, int portCount, int stitchedPortCount,
            float maximumBoundaryConformDisplacement, double signedVolume, float maximumSeamNormalAngleDegrees,
            int seamNormalPairCount, SkeletonJunctionRadiusPlan constraintPlan = null,
            IList<SkeletonTrimmedSurfaceClearanceRecord> trimmedSurfaceClearanceReports = null,
            SkeletonSurfaceClearanceMatrixReport globalSurfaceClearanceMatrix = null)
        {
            Mesh = mesh; Validation = validation; IntersectionValidation = intersectionValidation; RenderData = renderData;
            JunctionId = junctionId; JunctionRadius = radius;
            PortCount = portCount; StitchedPortCount = stitchedPortCount;
            MaximumBoundaryConformDisplacement = maximumBoundaryConformDisplacement; SignedVolume = signedVolume;
            MaximumSeamNormalAngleDegrees = maximumSeamNormalAngleDegrees;
            SeamNormalPairCount = seamNormalPairCount;
            ConstraintPlan = constraintPlan;
            TrimmedSurfaceClearanceReports = new List<SkeletonTrimmedSurfaceClearanceRecord>(
                trimmedSurfaceClearanceReports ?? new SkeletonTrimmedSurfaceClearanceRecord[0]).AsReadOnly();
            GlobalSurfaceClearanceMatrix = globalSurfaceClearanceMatrix;
        }
    }

    /// <summary>
    /// Builds the branch patch and connects every incident SkeletonSpan using real boundary loops.
    /// Each sweep cap at the junction is removed by its explicit sweep-face metadata. The sweep
    /// boundary is conformed to the immutable hub port and topologically welded with shared vertex
    /// identities; no intermediate collar faces are generated. The result must be a closed manifold.
    /// </summary>
    public static class SkeletonJunctionAssemblyBuilder
    {
        public static bool TryBuild(ShipSkeletonGraph graph, string junctionId,
            out SkeletonJunctionAssembly assembly, out string error,
            float requestedJunctionRadius = 1.35f, int longitudeSegments = 64, int latitudeSegments = 32,
            float maximumStitchDistance = 0.30f, ParametricSweepOptions sweepOptions = null)
        {
            assembly = null;
            error = string.Empty;
            if (graph == null) { error = "Skeleton graph is null."; return false; }
            if (string.IsNullOrWhiteSpace(junctionId)) { error = "Junction ID is required."; return false; }
            SkeletonJunction junction;
            if (!graph.Junctions.TryGetValue(junctionId, out junction))
            { error = "Junction '" + junctionId + "' does not exist."; return false; }
            if (junction.Kind != JunctionKind.Branch)
            { error = "Only Branch junctions can be assembled as a multiway hub."; return false; }
            if (!IsFinite(requestedJunctionRadius) || requestedJunctionRadius <= 0.05f)
            { error = "Requested junction radius must be finite and greater than 0.05."; return false; }
            if (!IsFinite(maximumStitchDistance) || maximumStitchDistance <= 0f)
            { error = "Maximum stitch distance must be finite and positive."; return false; }

            float minimumAdjacentLength;
            if (!TryGetMinimumAdjacentLength(graph, junctionId, out minimumAdjacentLength, out error)) return false;

            // A port site must remain on the first span segment. This prevents trimming a short branch
            // beyond its next control point, which would fold the sweep back over itself.
            float radius = Math.Min(requestedJunctionRadius, minimumAdjacentLength * 0.55f);
            if (!IsFinite(radius) || radius <= 0.12f)
            { error = "Incident spans are too short to place a stable junction port: resolved radius=" + radius + "."; return false; }

            SkeletonMultiwayJunctionPatch patch;
            if (!SkeletonMultiwayJunctionPatchBuilder.TryBuild(graph, junctionId, out patch, out error,
                radius, longitudeSegments, latitudeSegments)) return false;
            // Keep the source UV-sphere patch geodesic. Flattening the six vertices of each
            // removed vertex star into a tangent plane creates local folds in neighbouring
            // sphere triangles (the exact 32-intersection regression). For direct boundary welds
            // the loops do not need to be planar: only their six-vertex correspondence matters.
            // The sweep endpoint is conformed to this immutable 3D loop below.
            TriangleMeshIntersectionReport patchIntersection = TriangleMeshIntersectionValidator.Validate(patch.Mesh);
            if (!patchIntersection.IsValid)
            { error = "Geodesic multiway hub patch is self-intersecting before span assembly: " + patchIntersection.ToSummary(); return false; }

            HalfEdgeMesh combined = patch.Mesh;
            ParametricSweepOptions resolvedSweepOptions = sweepOptions ?? new ParametricSweepOptions
            {
                Quality = SweepQuality.Preview,
                ArcSamplesPerSegment = 32,
                UseAdaptiveSampling = false
            };
            float endpointScale = Math.Max(0.08f, 0.22f * radius / requestedJunctionRadius);
            float maximumBoundaryConformDisplacement = 0f;
            var seamLoops = new List<TopologyId[]>();
            int stitched = 0;

            for (int p = 0; p < patch.Ports.Count; p++)
            {
                SkeletonJunctionPort port = patch.Ports[p];
                SkeletonSpan original;
                if (!graph.Spans.TryGetValue(port.SpanId, out original))
                { error = "Patch references missing span '" + port.SpanId + "'."; return false; }

                bool junctionAtStart = original.FromJunctionId == junctionId;
                SkeletonSpan trimmed;
                if (!TryTrimSpanAtPort(original, junctionAtStart, port.SurfaceCenter, port.Direction,
                    radius, out trimmed, out error))
                { error = "Span '" + original.Id + "' trim failed: " + error; return false; }

                float startScale = junctionAtStart ? endpointScale : EndpointScale(graph.Junctions[original.FromJunctionId].Kind);
                float endScale = junctionAtStart ? EndpointScale(graph.Junctions[original.ToJunctionId].Kind) : endpointScale;
                HullPartDocument document;
                ParametricSweepResult sweep;
                try
                {
                    int spanMaterialSlot = MaterialSlotForRole(original.Role);
                    document = SkeletonSpanSweepAdapter.BuildJunctionDocument(trimmed, startScale, endScale,
                        junctionAtStart, radius, materialSlot: spanMaterialSlot, previewRings: 24, finalRings: 64);
                    sweep = ParametricHullSweep.Build(document, resolvedSweepOptions);
                }
                catch (Exception exception)
                { error = "Span '" + original.Id + "' sweep failed: " + exception.Message; return false; }

                HalfEdgeMesh openSpan;
                if (!TryRemoveJunctionCap(sweep, junctionAtStart, out openSpan, out error))
                { error = "Span '" + original.Id + "' could not expose junction boundary: " + error; return false; }

                List<BoundaryLoop> spanLoops = openSpan.GetBoundaryLoops(out error);
                if (spanLoops == null || spanLoops.Count != 1 || spanLoops[0].VertexIds.Count != 6)
                { error = "Span '" + original.Id + "' must expose exactly one six-vertex junction loop. " + error; return false; }

                // Keep the already-built hub surface immutable while adding branches. Locate the
                // corresponding open hub ring, then weld the sweep endpoint directly to that ring.
                // The boundary join remaps the sweep ring vertices to the hub ring IDs, so no
                // intermediate collar strip is created and no post-hoc deformation is applied to
                // the hub shell around previously connected ports.
                List<BoundaryLoop> patchLoops = combined.GetBoundaryLoops(out error);
                if (patchLoops == null)
                { error = "Span '" + original.Id + "' could not inspect remaining hub ports: " + error; return false; }
                int patchLoopIndex = FindNearestLoop(combined, patchLoops, port.SurfaceCenter);
                if (patchLoopIndex < 0)
                { error = "Span '" + original.Id + "' could not resolve its hub boundary loop."; return false; }
                BoundaryLoop patchLoop = patchLoops[patchLoopIndex];
                if (patchLoop.VertexIds.Count != spanLoops[0].VertexIds.Count)
                { error = "Span '" + original.Id + "' hub/sweep boundary counts differ (" + patchLoop.VertexIds.Count + " / " + spanLoops[0].VertexIds.Count + ")."; return false; }

                int alignmentOffset;
                float conformDisplacement;
                if (!TryConformSpanBoundaryToPatch(ref openSpan, spanLoops[0], combined, patchLoop,
                    Math.Max(maximumStitchDistance, radius * 0.5f), out alignmentOffset,
                    out conformDisplacement, out error))
                { error = "Span '" + original.Id + "' sweep-boundary conformation failed: " + error; return false; }

                // Distinguish deformation-induced sweep self-intersection from a collision against
                // the already-built hub. The final gate remains unchanged and still checks the
                // complete joined shell after every port.
                TriangleMeshIntersectionReport conformIntersection = TriangleMeshIntersectionValidator.Validate(openSpan);
                if (!conformIntersection.IsValid)
                {
                    error = "Endpoint-conformed sweep for span '" + original.Id +
                        "' is self-intersecting before hub weld: " + conformIntersection.ToSummary();
                    return false;
                }

                float weldTolerance = TopologyTolerancePolicy.FromBounds(GetBounds(combined)).Weld;
                SkeletonCollarStitchResult stitch = SkeletonCollarStitcher.JoinCoincidentBoundaryLoops(combined, openSpan,
                    new SkeletonCollarStitchOptions
                    {
                        BoundaryLoopA = patchLoopIndex,
                        BoundaryLoopB = 0,
                        EqualizeRingCounts = false,
                        AlignmentOffset = alignmentOffset,
                        MaximumPairDistance = weldTolerance
                    });
                if (!stitch.Success)
                { error = "Span '" + original.Id + "' direct hub/sweep boundary weld failed: " + stitch.Error; return false; }

                seamLoops.Add(ToTopologyIdArray(patchLoop.VertexIds));
                combined = stitch.Mesh;
                maximumBoundaryConformDisplacement = Math.Max(maximumBoundaryConformDisplacement, conformDisplacement);
                stitched++;

                // Validate incrementally so a failure identifies the exact branch that introduced
                // an intersection. This is the same strict triangle-level gate used at completion;
                // it is not a relaxed preflight and does not skip seam-adjacent pairs.
                TriangleMeshIntersectionReport partialIntersection = TriangleMeshIntersectionValidator.Validate(combined);
                if (!partialIntersection.IsValid)
                {
                    error = "Junction became self-intersecting after directly welding span '" + original.Id +
                        "' (port " + stitched + "/" + patch.Ports.Count + "): " + partialIntersection.ToSummary();
                    return false;
                }
            }

            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(combined, true);
            if (!validation.IsValid)
            { error = "Assembled junction is not a closed manifold: " + validation.ToSummary(); return false; }
            List<BoundaryLoop> remaining = combined.GetBoundaryLoops(out error);
            if (remaining == null || remaining.Count != 0)
            { error = "Assembled junction still has open boundaries: " + (remaining == null ? error : remaining.Count.ToString()); return false; }

            double signedVolume = ComputeSignedVolume(combined);
            KernelBounds3 bounds = GetBounds(combined);
            double volumeTolerance = Math.Max(bounds.DiagonalLength * bounds.DiagonalLength * bounds.DiagonalLength * 1e-12d, 1e-30d);
            if (double.IsNaN(signedVolume) || double.IsInfinity(signedVolume) || signedVolume <= volumeTolerance)
            { error = "Closed junction has non-positive or degenerate signed volume: " + signedVolume + " (tolerance " + volumeTolerance + ")."; return false; }

            TriangleMeshIntersectionReport intersectionValidation = TriangleMeshIntersectionValidator.Validate(combined);
            if (!intersectionValidation.IsValid)
            { error = "Assembled junction contains triangle-level self-intersections: " + intersectionValidation.ToSummary(); return false; }

            RenderMeshData renderData;
            if (!HalfEdgeMeshBaker.TryBuildRenderData(combined, out renderData, out error, smoothAngleDegrees: 48f))
            { error = "Closed junction could not be rendered: " + error; return false; }
            if (renderData == null)
            { error = "Closed junction render adapter returned no render data."; return false; }

            if (!TryMeasureSeamNormalContinuity(combined, seamLoops,
                out float maximumSeamAngle, out int seamPairCount, out error))
            { error = "Could not measure welded seam normal continuity: " + error; return false; }
            assembly = new SkeletonJunctionAssembly(combined, validation, intersectionValidation, renderData,
                junctionId, radius, patch.Ports.Count, stitched, maximumBoundaryConformDisplacement, signedVolume,
                maximumSeamAngle, seamPairCount);
            return true;
        }

        internal static bool TryMeasureSeamNormalContinuity(HalfEdgeMesh mesh,
            IList<TopologyId[]> seamLoops, out float maximumAngleDegrees, out int pairCount, out string error)
        {
            maximumAngleDegrees = 0f;
            pairCount = 0;
            error = string.Empty;
            if (mesh == null) { error = "Mesh is null."; return false; }
            if (seamLoops == null || seamLoops.Count == 0)
            { error = "No welded junction seam loops were retained."; return false; }

            float maximum = 0f;
            int measured = 0;
            for (int loopIndex = 0; loopIndex < seamLoops.Count; loopIndex++)
            {
                TopologyId[] seam = seamLoops[loopIndex];
                if (seam == null || seam.Length < 3)
                { error = "A retained seam loop is null or has fewer than three vertices."; return false; }
                for (int edge = 0; edge < seam.Length; edge++)
                {
                    TopologyId a = seam[edge];
                    TopologyId b = seam[(edge + 1) % seam.Length];
                    int firstFace = -1, secondFace = -1, incidence = 0;
                    for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
                    {
                        TopologyId[] faceLoop = mesh.GetFaceVertexIds(faceIndex);
                        bool hasEdge = false;
                        for (int corner = 0; corner < faceLoop.Length; corner++)
                        {
                            TopologyId current = faceLoop[corner];
                            TopologyId next = faceLoop[(corner + 1) % faceLoop.Length];
                            if ((current == a && next == b) || (current == b && next == a))
                            { hasEdge = true; break; }
                        }
                        if (!hasEdge) continue;
                        if (incidence == 0) firstFace = faceIndex;
                        else if (incidence == 1) secondFace = faceIndex;
                        incidence++;
                    }
                    if (incidence != 2)
                    { error = "Welded seam edge " + a + "-" + b + " has " + incidence + " incident faces; expected exactly two."; return false; }
                    KernelVector3 normalA = mesh.GetFaceNormal(firstFace);
                    KernelVector3 normalB = mesh.GetFaceNormal(secondFace);
                    if (!normalA.IsFinite || !normalB.IsFinite || normalA.Magnitude <= 1e-8f || normalB.Magnitude <= 1e-8f)
                    { error = "A face adjacent to welded seam edge " + a + "-" + b + " has no finite normal."; return false; }
                    double dot = KernelVector3.Dot(normalA, normalB);
                    dot = Math.Max(-1d, Math.Min(1d, dot));
                    float angle = (float)(Math.Acos(dot) * (180d / Math.PI));
                    if (!IsFinite(angle)) { error = "A welded seam normal angle is not finite."; return false; }
                    maximum = Math.Max(maximum, angle);
                    measured++;
                }
            }
            if (measured == 0)
            { error = "No welded seam edge pairs were measured."; return false; }
            maximumAngleDegrees = maximum;
            pairCount = measured;
            return true;
        }

        internal static TopologyId[] ToTopologyIdArray(IReadOnlyList<TopologyId> values)
        {
            var result = new TopologyId[values.Count];
            for (int i = 0; i < values.Count; i++) result[i] = values[i];
            return result;
        }

        private static bool TryGetMinimumAdjacentLength(ShipSkeletonGraph graph, string junctionId,
            out float minimum, out string error)
        {
            minimum = float.PositiveInfinity;
            error = string.Empty;
            int count = 0;
            foreach (SkeletonSpan span in graph.Spans.Values)
            {
                bool atStart = span.FromJunctionId == junctionId;
                bool atEnd = span.ToJunctionId == junctionId;
                if (!atStart && !atEnd) continue;
                Vector3d a = atStart ? span.Spine[0] : span.Spine[span.Spine.Count - 1];
                Vector3d b = atStart ? span.Spine[1] : span.Spine[span.Spine.Count - 2];
                double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
                double length = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (double.IsNaN(length) || double.IsInfinity(length) || length <= 1e-6)
                { error = "Span '" + span.Id + "' has a degenerate first segment at the junction."; return false; }
                minimum = Math.Min(minimum, (float)length);
                count++;
            }
            if (count < 3 || !IsFinite(minimum))
            { error = "Branch junction requires at least three valid incident spans."; return false; }
            return true;
        }

        internal static bool TryTrimSpanAtPort(SkeletonSpan source, bool junctionAtStart,
            KernelVector3 surfaceCenter, KernelVector3 direction, float radius,
            out SkeletonSpan result, out string error)
        {
            result = null;
            error = string.Empty;
            if (!direction.IsFinite || Math.Abs(direction.Magnitude - 1f) > 1e-3f)
            { error = "Port direction is not a finite unit vector."; return false; }

            int endpointIndex = junctionAtStart ? 0 : source.Spine.Count - 1;
            Vector3d endpoint = source.Spine[endpointIndex];
            KernelVector3 junctionCenter = new KernelVector3((float)endpoint.X, (float)endpoint.Y, (float)endpoint.Z);
            KernelVector3 outwardNormal = (surfaceCenter - junctionCenter).Normalized;
            if (!outwardNormal.IsFinite || Math.Abs(outwardNormal.Magnitude - 1f) > 1e-3f)
            { error = "Could not derive a finite outward normal for the selected hub port."; return false; }
            float normalAlignment = KernelVector3.Dot(outwardNormal, direction);
            if (normalAlignment < 0.90f)
            { error = "Selected hub-port normal diverges too far from span '" + source.Id + "' direction (dot=" + normalAlignment + ")."; return false; }

            int adjacentIndex = junctionAtStart ? 1 : source.Spine.Count - 2;
            Vector3d adjacent = source.Spine[adjacentIndex];
            double dx = adjacent.X - surfaceCenter.X, dy = adjacent.Y - surfaceCenter.Y, dz = adjacent.Z - surfaceCenter.Z;
            double remaining = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            // The first sweep tangent must leave the spherical patch along the port's radial
            // normal, not along an approximate graph tangent. A longer axial lead gives the
            // narrow root section room to clear the hub before it expands.
            float axialLead = Math.Min(radius * 0.45f, (float)remaining * 0.50f);
            if (remaining <= 1e-5 || axialLead <= 1e-5f)
            { error = "Not enough length remains after trimming to establish a stable port tangent."; return false; }

            KernelVector3 lead = surfaceCenter + outwardNormal * axialLead;
            double forward = dx * outwardNormal.X + dy * outwardNormal.Y + dz * outwardNormal.Z;
            if (forward <= axialLead * 1.10f)
            { error = "Trimmed branch does not continue beyond the outward-normal lead point."; return false; }

            var points = new List<Vector3d>(source.Spine.Count + 1);
            Vector3d centerPoint = new Vector3d(surfaceCenter.X, surfaceCenter.Y, surfaceCenter.Z);
            Vector3d leadPoint = new Vector3d(lead.X, lead.Y, lead.Z);
            if (junctionAtStart)
            {
                points.Add(centerPoint);
                points.Add(leadPoint);
                for (int i = 1; i < source.Spine.Count; i++) points.Add(source.Spine[i]);
            }
            else
            {
                for (int i = 0; i < source.Spine.Count - 1; i++) points.Add(source.Spine[i]);
                points.Add(leadPoint);
                points.Add(centerPoint);
            }

            try
            {
                result = new SkeletonSpan(source.Id, source.FromJunctionId, source.ToJunctionId, points,
                    source.TaperPower, source.UpHint, source.ProfileFamily, source.Profile, source.Role,
                    source.Symmetry, source.HardEdges, source.ProfileOverrides);
                return true;
            }
            catch (Exception exception) { error = exception.Message; return false; }
        }

        /// <summary>
        /// Moves only the sweep's open endpoint ring onto the immutable hub port ring. The hub
        /// shell is never deformed after construction. The returned reverse-cyclic offset is also
        /// passed to the topology joiner so the exact same vertex correspondence is welded.
        /// </summary>
        internal static bool TryConformSpanBoundaryToPatch(ref HalfEdgeMesh spanMesh, BoundaryLoop spanLoop,
            HalfEdgeMesh patchMesh, BoundaryLoop patchLoop, float maximumDisplacement,
            out int alignmentOffset, out float observedMaximumDisplacement, out string error)
        {
            alignmentOffset = -1;
            observedMaximumDisplacement = 0f;
            error = string.Empty;
            if (spanMesh == null || patchMesh == null || spanLoop == null || patchLoop == null)
            { error = "Span mesh, patch mesh or boundary loop is null."; return false; }
            int count = spanLoop.VertexIds.Count;
            if (count < 3 || patchLoop.VertexIds.Count != count)
            { error = "Hub/sweep boundary loops must have the same count of at least three vertices."; return false; }
            if (!IsFinite(maximumDisplacement) || maximumDisplacement <= 0f)
            { error = "Maximum sweep-boundary displacement must be finite and positive."; return false; }

            KernelVector3[] spanPositions = new KernelVector3[count];
            KernelVector3[] patchPositions = new KernelVector3[count];
            for (int i = 0; i < count; i++)
            {
                if (!spanMesh.TryGetVertexPosition(spanLoop.VertexIds[i], out spanPositions[i]) ||
                    !patchMesh.TryGetVertexPosition(patchLoop.VertexIds[i], out patchPositions[i]))
                { error = "A hub/sweep boundary vertex could not be resolved."; return false; }
            }

            // A least-distance cyclic correspondence is not necessarily a valid geometric one.
            // Moving only the endpoint ring can fold the first sweep strip for one rotation while
            // another rotation of the same six-corner loop remains simple. Evaluate every legal
            // reverse-cyclic correspondence against the unchanged sweep and retain only candidates
            // that pass both open-manifold and full triangle-level intersection validation.
            double bestValidScore = double.PositiveInfinity;
            HalfEdgeMesh bestValidMesh = null;
            int bestValidOffset = -1;
            float bestValidMaximumDisplacement = 0f;
            var candidateDiagnostics = new List<string>(count);

            for (int offset = 0; offset < count; offset++)
            {
                var replacements = new Dictionary<TopologyId, KernelVector3>(count);
                double score = 0d;
                float candidateMaximumDisplacement = 0f;
                bool withinDisplacementLimit = true;
                for (int i = 0; i < count; i++)
                {
                    int j = Mod(offset - i, count);
                    KernelVector3 delta = spanPositions[j] - patchPositions[i];
                    float displacement = delta.Magnitude;
                    if (!IsFinite(displacement))
                    {
                        withinDisplacementLimit = false;
                        candidateDiagnostics.Add("offset " + offset + ": non-finite boundary displacement at corner " + i + ".");
                        break;
                    }
                    score += delta.SqrMagnitude;
                    candidateMaximumDisplacement = Math.Max(candidateMaximumDisplacement, displacement);
                    if (displacement > maximumDisplacement) withinDisplacementLimit = false;
                    replacements.Add(spanLoop.VertexIds[j], patchPositions[i]);
                }
                if (!withinDisplacementLimit)
                {
                    if (candidateMaximumDisplacement > maximumDisplacement)
                        candidateDiagnostics.Add("offset " + offset + ": maximum displacement " +
                            candidateMaximumDisplacement + " exceeds " + maximumDisplacement + ".");
                    continue;
                }

                try
                {
                    TopologyEditResult moved = HalfEdgeMeshOperations.MoveVertices(spanMesh, replacements);
                    TopologyValidationReport topology = HalfEdgeTopologyValidator.Validate(moved.Mesh, false);
                    if (!topology.IsValid)
                    {
                        candidateDiagnostics.Add("offset " + offset + ": open topology invalid: " + topology.ToSummary());
                        continue;
                    }

                    TriangleMeshIntersectionReport intersections = TriangleMeshIntersectionValidator.Validate(moved.Mesh);
                    if (!intersections.IsValid)
                    {
                        candidateDiagnostics.Add("offset " + offset + ": " + intersections.ToSummary());
                        continue;
                    }

                    if (score < bestValidScore)
                    {
                        bestValidScore = score;
                        bestValidMesh = moved.Mesh;
                        bestValidOffset = offset;
                        bestValidMaximumDisplacement = candidateMaximumDisplacement;
                    }
                }
                catch (Exception exception)
                {
                    candidateDiagnostics.Add("offset " + offset + ": conformation failed: " + exception.Message);
                }
            }

            if (bestValidMesh == null)
            {
                error = "No self-intersection-free reverse-cyclic boundary correspondence exists within the " +
                    "displacement limit " + maximumDisplacement + ". Candidates: " + string.Join(" | ", candidateDiagnostics.ToArray());
                return false;
            }

            spanMesh = bestValidMesh;
            alignmentOffset = bestValidOffset;
            observedMaximumDisplacement = bestValidMaximumDisplacement;
            return true;
        }

        internal static bool TryRemoveJunctionCap(ParametricSweepResult sweep, bool atStart,
            out HalfEdgeMesh openMesh, out string error)
        {
            openMesh = null;
            error = string.Empty;
            if (sweep == null || sweep.Topology == null) { error = "Sweep topology is null."; return false; }
            TopologyId capFaceId = default(TopologyId);
            int matches = 0;
            for (int i = 0; i < sweep.FaceMetadata.Count; i++)
            {
                SweepFaceMetadata metadata = sweep.FaceMetadata[i];
                if (!metadata.IsCap) continue;
                bool endpointMatch = atStart ? metadata.UMin <= 1e-6f : metadata.UMin >= 1f - 1e-6f;
                if (!endpointMatch) continue;
                capFaceId = metadata.FaceId;
                matches++;
            }
            if (matches != 1 || !capFaceId.IsValid)
            { error = "Expected exactly one flat cap face at the junction endpoint, found " + matches + "."; return false; }

            HalfEdgeMesh source = sweep.Topology;
            TopologyValidationReport report;
            try
            {
                // RemoveFace owns the record-level rebuild inside Core.Geometry and preserves
                // all surviving stable IDs; Runtime never touches internal topology records.
                TopologyEditResult edit = HalfEdgeMeshOperations.RemoveFace(source, capFaceId);
                openMesh = edit.Mesh;
                report = HalfEdgeTopologyValidator.Validate(openMesh, false);
            }
            catch (Exception exception)
            {
                error = "Could not remove the junction cap through the public topology API: " + exception.Message;
                return false;
            }
            if (!report.IsValid) { openMesh = null; error = "Uncapped sweep failed topology validation: " + report.ToSummary(); return false; }
            List<BoundaryLoop> loops = openMesh.GetBoundaryLoops(out error);
            if (loops == null || loops.Count != 1 || loops[0].VertexIds.Count != 6)
            { openMesh = null; error = "Removing the cap did not expose exactly one six-vertex boundary loop. " + error; return false; }
            return true;
        }

        internal static int FindNearestLoop(HalfEdgeMesh mesh, IList<BoundaryLoop> loops, KernelVector3 target)
        {
            int best = -1;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < loops.Count; i++)
            {
                KernelVector3 center = KernelVector3.Zero;
                for (int v = 0; v < loops[i].VertexIds.Count; v++)
                {
                    KernelVector3 p;
                    if (!mesh.TryGetVertexPosition(loops[i].VertexIds[v], out p)) return -1;
                    center += p;
                }
                center /= loops[i].VertexIds.Count;
                float distance = (center - target).SqrMagnitude;
                if (distance < bestDistance) { bestDistance = distance; best = i; }
            }
            return best;
        }


        internal static KernelBounds3 GetBounds(HalfEdgeMesh mesh)
        {
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                KernelVector3 p = mesh.GetVertex(i).Position;
                bounds = bounds.IsValid ? bounds.Encapsulate(p) : new KernelBounds3(p, p);
            }
            return bounds;
        }

        internal static double ComputeSignedVolume(HalfEdgeMesh mesh)
        {
            if (mesh == null || mesh.VertexCount == 0) return 0d;
            double rx = 0d, ry = 0d, rz = 0d;
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                KernelVector3 p = mesh.GetVertex(i).Position;
                rx += p.X; ry += p.Y; rz += p.Z;
            }
            rx /= mesh.VertexCount; ry /= mesh.VertexCount; rz /= mesh.VertexCount;
            double volume6 = 0d;
            for (int f = 0; f < mesh.FaceCount; f++)
            {
                int[] loop = mesh.GetFaceVertexIndices(f);
                if (loop.Length < 3) continue;
                KernelVector3 p0 = mesh.GetVertex(loop[0]).Position;
                double ax = p0.X - rx, ay = p0.Y - ry, az = p0.Z - rz;
                for (int c = 1; c < loop.Length - 1; c++)
                {
                    KernelVector3 pb = mesh.GetVertex(loop[c]).Position;
                    KernelVector3 pc = mesh.GetVertex(loop[c + 1]).Position;
                    double bx = pb.X - rx, by = pb.Y - ry, bz = pb.Z - rz;
                    double cx = pc.X - rx, cy = pc.Y - ry, cz = pc.Z - rz;
                    volume6 += ax * (by * cz - bz * cy) + ay * (bz * cx - bx * cz) + az * (bx * cy - by * cx);
                }
            }
            return volume6 / 6d;
        }

        /// <summary>Stable material-slot map shared by the SkeletonGraph document renderer.</summary>
        public static int MaterialSlotForRole(SpanRole role)
        {
            switch (role)
            {
                case SpanRole.Body: return 1;
                case SpanRole.Wing: return 2;
                case SpanRole.Keel: return 3;
                case SpanRole.Nacelle: return 4;
                case SpanRole.Pylon: return 5;
                case SpanRole.Fin: return 2;
                case SpanRole.Bridge: return 1;
                default: throw new ArgumentOutOfRangeException(nameof(role));
            }
        }

        internal static float EndpointScale(JunctionKind kind)
        {
            switch (kind)
            {
                case JunctionKind.Branch: return 0.22f;
                case JunctionKind.Root: return 0.18f;
                case JunctionKind.Terminal: return 0.16f;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        // Positive modulo for reverse-cyclic boundary-ring correspondence.
        private static int Mod(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
