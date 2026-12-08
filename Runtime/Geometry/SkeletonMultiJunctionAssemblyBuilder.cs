using System;
using System.Collections.Generic;
using Unity.Mathematics;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>
    /// Builds a whole ship containing multiple Branch stations. Every SkeletonSpan is swept once;
    /// spans between two Branch stations expose two boundary loops and are welded at both ends.
    /// No structural span is duplicated to fake a second junction.
    /// </summary>
    public static class SkeletonMultiJunctionAssemblyBuilder
    {
        private sealed class BranchPortInfo
        {
            public string JunctionId;
            public string SpanId;
            public KernelVector3 SurfaceCenter;
            public KernelVector3 Direction;
            public float Radius;
            public KernelVector3[] BoundaryPositions;
        }

        internal sealed class BranchPatchInfo
        {
            public string JunctionId;
            public float Radius;
            public SkeletonMultiwayJunctionPatch Patch;
        }

        public static bool TryBuild(ShipSkeletonGraph graph, out SkeletonJunctionAssembly assembly,
            out string error, float requestedJunctionRadius = 1.35f,
            int longitudeSegments = 64, int latitudeSegments = 32,
            float maximumStitchDistance = 0.30f, ParametricSweepOptions sweepOptions = null,
            float minimumResidualSpanLength = 0.05f, float minimumSurfaceClearance = 0.05f)
        {
            return TryBuild(graph, out assembly, out error, out SkeletonJunctionRadiusPlan ignoredPlan,
                requestedJunctionRadius, longitudeSegments, latitudeSegments, maximumStitchDistance,
                sweepOptions, minimumResidualSpanLength, minimumSurfaceClearance);
        }

        /// <summary>
        /// Multi-station build overload that returns the exact graph-wide plan used by this build.
        /// The plan is assigned as soon as preflight completes and is retained on the assembly.
        /// </summary>
        public static bool TryBuild(ShipSkeletonGraph graph, out SkeletonJunctionAssembly assembly,
            out string error, out SkeletonJunctionRadiusPlan constraintPlan,
            float requestedJunctionRadius = 1.35f,
            int longitudeSegments = 64, int latitudeSegments = 32,
            float maximumStitchDistance = 0.30f, ParametricSweepOptions sweepOptions = null,
            float minimumResidualSpanLength = 0.05f, float minimumSurfaceClearance = 0.05f)
        {
            assembly = null;
            error = string.Empty;
            constraintPlan = null;
            if (graph == null) { error = "Skeleton graph is null."; return false; }
            if (!IsFinite(requestedJunctionRadius) || requestedJunctionRadius <= 0.05f)
            { error = "Requested junction radius must be finite and greater than 0.05."; return false; }
            if (!IsFinite(maximumStitchDistance) || maximumStitchDistance <= 0f)
            { error = "Maximum stitch distance must be finite and positive."; return false; }
            if (!IsFinite(minimumSurfaceClearance) || minimumSurfaceClearance < 0f)
            { error = "Minimum trimmed-surface clearance must be finite and non-negative."; return false; }

            SkeletonGraphValidationResult graphValidation = SkeletonGraphValidator.Validate(graph);
            if (!graphValidation.IsValid)
            { error = "Multi-junction graph validation failed: " + graphValidation.ToSummary(); return false; }

            var branchIds = new List<string>();
            foreach (SkeletonJunction junction in graph.Junctions.Values)
                if (junction.Kind == JunctionKind.Branch) branchIds.Add(junction.Id);
            if (branchIds.Count < 2)
            { error = "Multi-junction assembly requires at least two Branch stations."; return false; }

            // Solve all Branch radii before creating any patch or sweep. This preserves the existing
            // per-station cap but also accounts for spans trimmed from both ends as one shared budget.
            try
            {
                constraintPlan = SkeletonConstraintSolver.Solve(graph, requestedJunctionRadius,
                    minimumResidualSpanLength: minimumResidualSpanLength);
            }
            catch (Exception exception)
            {
                error = "Skeleton constraint preflight could not be evaluated: " + exception.Message;
                return false;
            }
            if (constraintPlan == null || !constraintPlan.IsFeasible)
            {
                error = "Skeleton constraint preflight failed before mesh generation: " +
                    (constraintPlan == null ? "No constraint plan was returned." : constraintPlan.ToSummary());
                return false;
            }

            var patches = new List<BranchPatchInfo>(branchIds.Count);
            var ports = new Dictionary<string, BranchPortInfo>(StringComparer.Ordinal);
            var surfaceComponents = new List<SkeletonSurfaceClearanceComponent>(branchIds.Count + graph.Spans.Count);
            int totalPorts = 0;
            float maximumRadius = 0f;

            for (int branchIndex = 0; branchIndex < branchIds.Count; branchIndex++)
            {
                string junctionId = branchIds[branchIndex];
                if (!constraintPlan.TryGetRadius(junctionId, out float radius))
                {
                    error = "Constraint solver did not return a radius for Branch '" + junctionId + "'.";
                    return false;
                }
                if (!SkeletonMultiwayJunctionPatchBuilder.TryBuild(graph, junctionId,
                    out SkeletonMultiwayJunctionPatch patch, out error,
                    radius, longitudeSegments, latitudeSegments))
                {
                    error = "Branch patch '" + junctionId + "' failed: " + error;
                    return false;
                }

                List<BoundaryLoop> loops = patch.Mesh.GetBoundaryLoops(out error);
                if (loops == null || loops.Count != patch.Ports.Count)
                { error = "Branch patch '" + junctionId + "' returned an unexpected boundary-loop count."; return false; }
                var patchSurfaceComponent = new SkeletonSurfaceClearanceComponent(
                    junctionId, SkeletonSurfaceComponentKind.BranchPatch, patch.Mesh);

                for (int portIndex = 0; portIndex < patch.Ports.Count; portIndex++)
                {
                    SkeletonJunctionPort port = patch.Ports[portIndex];
                    if (port.BoundaryLoopIndex < 0 || port.BoundaryLoopIndex >= loops.Count)
                    { error = "Branch patch '" + junctionId + "' has an invalid loop index for '" + port.SpanId + "'."; return false; }
                    BoundaryLoop loop = loops[port.BoundaryLoopIndex];
                    if (loop.VertexIds.Count != 6)
                    { error = "Branch port '" + junctionId + "/" + port.SpanId + "' is not a six-corner loop."; return false; }

                    var boundaryPositions = new KernelVector3[loop.VertexIds.Count];
                    for (int v = 0; v < loop.VertexIds.Count; v++)
                    {
                        if (!patch.Mesh.TryGetVertexPosition(loop.VertexIds[v], out boundaryPositions[v]))
                        { error = "Could not read a boundary vertex for '" + junctionId + "/" + port.SpanId + "'."; return false; }
                    }
                    TopologyId[] boundaryVertexIds = SkeletonJunctionAssemblyBuilder.ToTopologyIdArray(loop.VertexIds);
                    var info = new BranchPortInfo
                    {
                        JunctionId = junctionId,
                        SpanId = port.SpanId,
                        SurfaceCenter = port.SurfaceCenter,
                        Direction = port.Direction,
                        Radius = radius,
                        BoundaryPositions = boundaryPositions
                    };
                    ports.Add(PortKey(junctionId, port.SpanId), info);
                    patchSurfaceComponent.AddInterfaceBand(
                        SkeletonGlobalSurfaceClearanceMatrixAnalyzer.PortConnectionKey(junctionId, port.SpanId),
                        boundaryVertexIds);
                    totalPorts++;
                }

                patches.Add(new BranchPatchInfo { JunctionId = junctionId, Radius = radius, Patch = patch });
                surfaceComponents.Add(patchSurfaceComponent);
                maximumRadius = Math.Max(maximumRadius, radius);
            }

            if (!TryCombinePatchMeshes(patches, out HalfEdgeMesh combined, out error)) return false;
            TopologyValidationReport patchTopology = HalfEdgeTopologyValidator.Validate(combined, false);
            if (!patchTopology.IsValid)
            { error = "Combined multi-station junction patches have invalid topology: " + patchTopology.ToSummary(); return false; }
            TriangleMeshIntersectionReport patchIntersections = TriangleMeshIntersectionValidator.Validate(combined);
            if (!patchIntersections.IsValid)
            { error = "Distinct Branch station patches overlap before span assembly: " + patchIntersections.ToSummary(); return false; }

            ParametricSweepOptions resolvedSweepOptions = sweepOptions ?? new ParametricSweepOptions
            {
                Quality = SweepQuality.Preview,
                ArcSamplesPerSegment = 32,
                UseAdaptiveSampling = false
            };
            var seamLoops = new List<TopologyId[]>(totalPorts);
            var trimmedSurfaceClearanceReports = new List<SkeletonTrimmedSurfaceClearanceRecord>(graph.Spans.Count);
            int stitchedPorts = 0;
            float maximumConformDisplacement = 0f;

            foreach (SkeletonSpan original in graph.Spans.Values)
            {
                BranchPortInfo startPort;
                BranchPortInfo endPort;
                bool hasStartPort = ports.TryGetValue(PortKey(original.FromJunctionId, original.Id), out startPort);
                bool hasEndPort = ports.TryGetValue(PortKey(original.ToJunctionId, original.Id), out endPort);
                if (!hasStartPort && !hasEndPort)
                { error = "Span '" + original.Id + "' does not connect to any Branch station; this multi-station graph form does not emit disconnected structural spans."; return false; }

                SkeletonSpan trimmed = original;
                if (hasStartPort && !SkeletonJunctionAssemblyBuilder.TryTrimSpanAtPort(trimmed, true,
                    startPort.SurfaceCenter, startPort.Direction, startPort.Radius, out trimmed, out error))
                { error = "Span '" + original.Id + "' start-port trim failed: " + error; return false; }
                if (hasEndPort && !SkeletonJunctionAssemblyBuilder.TryTrimSpanAtPort(trimmed, false,
                    endPort.SurfaceCenter, endPort.Direction, endPort.Radius, out trimmed, out error))
                { error = "Span '" + original.Id + "' end-port trim failed: " + error; return false; }

                float startScale = hasStartPort ? PortScale(startPort.Radius, requestedJunctionRadius) :
                    SkeletonJunctionAssemblyBuilder.EndpointScale(graph.Junctions[original.FromJunctionId].Kind);
                float endScale = hasEndPort ? PortScale(endPort.Radius, requestedJunctionRadius) :
                    SkeletonJunctionAssemblyBuilder.EndpointScale(graph.Junctions[original.ToJunctionId].Kind);
                int materialSlot = SkeletonJunctionAssemblyBuilder.MaterialSlotForRole(original.Role);
                HullPartDocument document;
                ParametricSweepResult sweep;
                try
                {
                    if (hasStartPort && hasEndPort)
                    {
                        document = SkeletonSpanSweepAdapter.BuildBothJunctionDocument(trimmed,
                            startScale, endScale, startPort.Radius, endPort.Radius,
                            materialSlot, previewRings: 24, finalRings: 64);
                    }
                    else if (hasStartPort)
                    {
                        document = SkeletonSpanSweepAdapter.BuildJunctionDocument(trimmed,
                            startScale, endScale, true, startPort.Radius,
                            materialSlot, previewRings: 24, finalRings: 64);
                    }
                    else
                    {
                        document = SkeletonSpanSweepAdapter.BuildJunctionDocument(trimmed,
                            startScale, endScale, false, endPort.Radius,
                            materialSlot, previewRings: 24, finalRings: 64);
                    }
                    sweep = ParametricHullSweep.Build(document, resolvedSweepOptions);
                }
                catch (Exception exception)
                { error = "Span '" + original.Id + "' multi-station sweep failed: " + exception.Message; return false; }

                if (!TryRemoveBranchCaps(sweep, hasStartPort, hasEndPort,
                    out HalfEdgeMesh openSpan, out error))
                { error = "Span '" + original.Id + "' could not expose its Branch endpoint ring(s): " + error; return false; }

                if (hasStartPort && hasEndPort)
                {
                    // Measure the first and last Catmull-Rom segments with the exact sampling
                    // density used by ParametricHullSweep. These segments terminate at the lead
                    // control points inserted by TryTrimSpanAtPort, so the correction reaches zero
                    // at the geometric end of each lead rather than at an assumed chord distance.
                    if (!TryMeasureTerminalSplineSegments(document.Spine, resolvedSweepOptions.ArcSamplesPerSegment,
                        out float startLeadLength, out float endLeadLength, out float totalArcLength, out error))
                    {
                        error = "Span '" + original.Id + "' could not measure its two-ended conformation intervals: " + error;
                        return false;
                    }
                    if (totalArcLength - startLeadLength - endLeadLength < minimumResidualSpanLength)
                    {
                        error = "Span '" + original.Id + "' has insufficient measured spline length between its lead intervals: " +
                            "startLead=" + startLeadLength + ", endLead=" + endLeadLength +
                            ", arcLength=" + totalArcLength + ", minimumResidual=" + minimumResidualSpanLength + ".";
                        return false;
                    }

                    if (!TryConnectTwoEndedSpan(ref combined, openSpan, sweep, original, surfaceComponents, startPort, endPort,
                        startLeadLength, endLeadLength, totalArcLength, maximumStitchDistance, minimumSurfaceClearance,
                        out float displacement, out HalfEdgeMesh preparedSurface,
                        out TriangleMeshClearanceReport surfaceClearance,
                        out TopologyId[] seamA, out TopologyId[] seamB, out error))
                    { error = "Span '" + original.Id + "' failed to connect both Branch stations: " + error; return false; }
                    seamLoops.Add(seamA);
                    seamLoops.Add(seamB);
                    if (!TryRegisterSpanSurfaceComponent(surfaceComponents, original, preparedSurface,
                        startPort, endPort, out error)) return false;
                    trimmedSurfaceClearanceReports.Add(new SkeletonTrimmedSurfaceClearanceRecord(original.Id, surfaceClearance));
                    maximumConformDisplacement = Math.Max(maximumConformDisplacement, displacement);
                    stitchedPorts += 2;
                }
                else
                {
                    BranchPortInfo port = hasStartPort ? startPort : endPort;
                    // A one-ended branch must use the same physical lead interval as the
                    // two-ended path. Final sweep resolution exposes endpoint-to-hub clearance
                    // that a boundary-ring-only correction can hide at Preview resolution.
                    if (!TryMeasureTerminalSplineSegments(document.Spine, resolvedSweepOptions.ArcSamplesPerSegment,
                        out float oneEndedStartLeadLength, out float oneEndedEndLeadLength,
                        out float oneEndedTotalArcLength, out error))
                    {
                        error = "Span '" + original.Id + "' could not measure its one-ended conformation interval: " + error;
                        return false;
                    }
                    bool portAtStart = hasStartPort;
                    float oneEndedLeadLength = portAtStart ? oneEndedStartLeadLength : oneEndedEndLeadLength;
                    if (oneEndedLeadLength >= oneEndedTotalArcLength - 1e-5f)
                    {
                        error = "Span '" + original.Id + "' has no residual spline length beyond its Branch lead: " +
                            "lead=" + oneEndedLeadLength + ", arcLength=" + oneEndedTotalArcLength + ".";
                        return false;
                    }

                    if (!TryConnectOneEndedSpan(ref combined, openSpan, sweep, original, surfaceComponents, port,
                        portAtStart, oneEndedLeadLength, oneEndedTotalArcLength,
                        maximumStitchDistance, minimumSurfaceClearance, out float displacement,
                        out HalfEdgeMesh preparedSurface, out TriangleMeshClearanceReport surfaceClearance,
                        out TopologyId[] seam, out error))
                    { error = "Span '" + original.Id + "' failed to connect Branch station '" + port.JunctionId + "': " + error; return false; }
                    seamLoops.Add(seam);
                    if (!TryRegisterSpanSurfaceComponent(surfaceComponents, original, preparedSurface,
                        hasStartPort ? startPort : null, hasEndPort ? endPort : null, out error)) return false;
                    trimmedSurfaceClearanceReports.Add(new SkeletonTrimmedSurfaceClearanceRecord(original.Id, surfaceClearance));
                    maximumConformDisplacement = Math.Max(maximumConformDisplacement, displacement);
                    stitchedPorts++;
                }

                TriangleMeshIntersectionReport incremental = TriangleMeshIntersectionValidator.Validate(combined);
                if (!incremental.IsValid)
                { error = "Multi-station assembly became self-intersecting after span '" + original.Id + "': " + incremental.ToSummary(); return false; }
            }

            SkeletonSurfaceClearanceMatrixReport globalClearanceMatrix;
            try
            {
                globalClearanceMatrix = SkeletonGlobalSurfaceClearanceMatrixAnalyzer.Analyze(
                    surfaceComponents, minimumSurfaceClearance);
            }
            catch (Exception exception)
            {
                error = "Global surface-clearance matrix could not be evaluated: " + exception.Message;
                return false;
            }
            if (globalClearanceMatrix == null || !globalClearanceMatrix.IsSatisfied)
            {
                string summary = globalClearanceMatrix == null ? "No matrix report was returned." : globalClearanceMatrix.ToSummary();
                string failingPair = string.Empty;
                if (globalClearanceMatrix != null)
                    for (int i = 0; i < globalClearanceMatrix.Pairs.Count; i++)
                        if (!globalClearanceMatrix.Pairs[i].Report.IsSatisfied)
                        { failingPair = " First failing pair: " + globalClearanceMatrix.Pairs[i].ToSummary(); break; }
                error = "Global surface-clearance matrix failed closed: " + summary + "." + failingPair;
                return false;
            }

            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(combined, true);
            if (!validation.IsValid)
            { error = "Multi-station ship assembly is not a closed manifold: " + validation.ToSummary(); return false; }
            List<BoundaryLoop> remainingLoops = combined.GetBoundaryLoops(out error);
            if (remainingLoops == null || remainingLoops.Count != 0)
            { error = "Multi-station ship assembly still has open boundaries: " + (remainingLoops == null ? error : remainingLoops.Count.ToString()); return false; }

            double signedVolume = SkeletonJunctionAssemblyBuilder.ComputeSignedVolume(combined);
            KernelBounds3 bounds = SkeletonJunctionAssemblyBuilder.GetBounds(combined);
            double volumeTolerance = Math.Max(bounds.DiagonalLength * bounds.DiagonalLength * bounds.DiagonalLength * 1e-12d, 1e-30d);
            if (double.IsNaN(signedVolume) || double.IsInfinity(signedVolume) || signedVolume <= volumeTolerance)
            { error = "Multi-station ship assembly has non-positive or degenerate signed volume: " + signedVolume + " (tolerance " + volumeTolerance + ")."; return false; }

            TriangleMeshIntersectionReport finalIntersections = TriangleMeshIntersectionValidator.Validate(combined);
            if (!finalIntersections.IsValid)
            { error = "Multi-station ship assembly contains triangle-level self-intersections: " + finalIntersections.ToSummary(); return false; }

            if (!SkeletonJunctionAssemblyBuilder.TryMeasureSeamNormalContinuity(combined, seamLoops,
                out float maximumSeamAngle, out int seamPairCount, out error))
            { error = "Could not measure multi-station welded seam continuity: " + error; return false; }

            if (!HalfEdgeMeshBaker.TryBuildRenderData(combined, out RenderMeshData renderData,
                out error, smoothAngleDegrees: 48f))
            { error = "Multi-station ship could not be rendered: " + error; return false; }
            if (renderData == null)
            { error = "Multi-station render adapter returned no render data."; return false; }

            string combinedJunctionId = string.Join("+", branchIds.ToArray());
            assembly = new SkeletonJunctionAssembly(combined, validation, finalIntersections,
                renderData, combinedJunctionId, maximumRadius, totalPorts, stitchedPorts,
                maximumConformDisplacement, signedVolume, maximumSeamAngle, seamPairCount, constraintPlan,
                trimmedSurfaceClearanceReports, globalClearanceMatrix);
            return true;
        }

        private static bool TryRegisterSpanSurfaceComponent(
            IList<SkeletonSurfaceClearanceComponent> components, SkeletonSpan span,
            HalfEdgeMesh preparedSurface, BranchPortInfo startPort, BranchPortInfo endPort,
            out string error)
        {
            error = string.Empty;
            if (preparedSurface == null)
            { error = "Span '" + span.Id + "' has no retained pre-weld surface for the global clearance matrix."; return false; }
            List<BoundaryLoop> loops = preparedSurface.GetBoundaryLoops(out error);
            int expected = (startPort != null ? 1 : 0) + (endPort != null ? 1 : 0);
            if (loops == null || loops.Count != expected)
            { error = "Span '" + span.Id + "' retained surface has " + (loops == null ? "unreadable" : loops.Count.ToString()) + " interface loops; expected " + expected + "."; return false; }

            var component = new SkeletonSurfaceClearanceComponent(
                span.Id, SkeletonSurfaceComponentKind.SweepSpan, preparedSurface);
            int startLoopIndex = startPort == null ? -1 :
                SkeletonJunctionAssemblyBuilder.FindNearestLoop(preparedSurface, loops, startPort.SurfaceCenter);
            int endLoopIndex = endPort == null ? -1 :
                SkeletonJunctionAssemblyBuilder.FindNearestLoop(preparedSurface, loops, endPort.SurfaceCenter);
            if ((startPort != null && startLoopIndex < 0) || (endPort != null && endLoopIndex < 0))
            { error = "Could not identify every retained port-interface loop for span '" + span.Id + "'."; return false; }
            if (startPort != null && endPort != null && startLoopIndex == endLoopIndex)
            { error = "Both Branch endpoints of span '" + span.Id + "' resolved to the same retained boundary loop."; return false; }
            if (startPort != null)
            {
                if (loops[startLoopIndex].VertexIds.Count != 6)
                { error = "Retained start interface loop for span '" + span.Id + "' is not a six-vertex port."; return false; }
                component.AddInterfaceBand(
                    SkeletonGlobalSurfaceClearanceMatrixAnalyzer.PortConnectionKey(startPort.JunctionId, span.Id),
                    loops[startLoopIndex].VertexIds);
            }
            if (endPort != null)
            {
                if (loops[endLoopIndex].VertexIds.Count != 6)
                { error = "Retained end interface loop for span '" + span.Id + "' is not a six-vertex port."; return false; }
                component.AddInterfaceBand(
                    SkeletonGlobalSurfaceClearanceMatrixAnalyzer.PortConnectionKey(endPort.JunctionId, span.Id),
                    loops[endLoopIndex].VertexIds);
            }
            components.Add(component);
            return true;
        }

        internal static bool TryCombinePatchMeshes(IList<BranchPatchInfo> patches,
            out HalfEdgeMesh combined, out string error)
        {
            combined = null;
            error = string.Empty;
            var positions = new List<KernelVector3>();
            var faces = new List<HalfEdgeFaceInput>();
            for (int patchIndex = 0; patchIndex < patches.Count; patchIndex++)
            {
                HalfEdgeMesh mesh = patches[patchIndex].Patch.Mesh;
                int offset = positions.Count;
                for (int v = 0; v < mesh.VertexCount; v++)
                    positions.Add(mesh.GetVertex(v).Position);
                for (int f = 0; f < mesh.FaceCount; f++)
                {
                    HalfEdgeFaceData face = mesh.GetFace(f);
                    int[] local = mesh.GetFaceVertexIndices(f);
                    int[] indices = new int[local.Length];
                    for (int c = 0; c < local.Length; c++) indices[c] = offset + local[c];
                    faces.Add(new HalfEdgeFaceInput(indices, face.MaterialSlot, face.PanelId,
                        face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
                }
            }
            if (!HalfEdgeMeshBuilder.TryBuild(positions, faces, out combined,
                out TopologyValidationReport report, out error)) return false;
            if (!report.IsValid)
            { combined = null; error = "Combined patch topology is invalid: " + report.ToSummary(); return false; }
            return true;
        }

        internal static bool TryRemoveBranchCaps(ParametricSweepResult sweep, bool removeStart,
            bool removeEnd, out HalfEdgeMesh openMesh, out string error)
        {
            openMesh = null;
            error = string.Empty;
            if (sweep == null || sweep.Topology == null)
            { error = "Sweep topology is null."; return false; }
            var removeIds = new List<TopologyId>(2);
            int startMatches = 0, endMatches = 0;
            for (int i = 0; i < sweep.FaceMetadata.Count; i++)
            {
                SweepFaceMetadata metadata = sweep.FaceMetadata[i];
                if (!metadata.IsCap) continue;
                if (removeStart && metadata.UMin <= 1e-6f)
                { removeIds.Add(metadata.FaceId); startMatches++; }
                if (removeEnd && metadata.UMin >= 1f - 1e-6f)
                { removeIds.Add(metadata.FaceId); endMatches++; }
            }
            if ((removeStart && startMatches != 1) || (removeEnd && endMatches != 1))
            { error = "Expected one flat cap for each Branch endpoint; start=" + startMatches + ", end=" + endMatches + "."; return false; }
            if (!removeStart && !removeEnd)
            { openMesh = sweep.Topology; return true; }

            openMesh = sweep.Topology;
            try
            {
                for (int i = 0; i < removeIds.Count; i++)
                    openMesh = HalfEdgeMeshOperations.RemoveFace(openMesh, removeIds[i]).Mesh;
            }
            catch (Exception exception)
            { openMesh = null; error = "Removing Branch endpoint caps failed: " + exception.Message; return false; }

            TopologyValidationReport topology = HalfEdgeTopologyValidator.Validate(openMesh, false);
            if (!topology.IsValid)
            { openMesh = null; error = "Uncapped branch-to-branch sweep has invalid topology: " + topology.ToSummary(); return false; }
            List<BoundaryLoop> loops = openMesh.GetBoundaryLoops(out error);
            int expected = (removeStart ? 1 : 0) + (removeEnd ? 1 : 0);
            if (loops == null || loops.Count != expected)
            { openMesh = null; error = "Removing Branch caps exposed " + (loops == null ? "an unreadable" : loops.Count.ToString()) + " loops; expected " + expected + "."; return false; }
            for (int i = 0; i < loops.Count; i++)
                if (loops[i].VertexIds.Count != 6)
                { openMesh = null; error = "Branch endpoint loop " + i + " has " + loops[i].VertexIds.Count + " vertices; expected six."; return false; }
            return true;
        }

        private static bool TryConnectOneEndedSpan(ref HalfEdgeMesh combined, HalfEdgeMesh openSpan,
            ParametricSweepResult sweep, SkeletonSpan span,
            IList<SkeletonSurfaceClearanceComponent> surfaceComponents,
            BranchPortInfo port, bool portAtStart, float leadLength, float totalArcLength,
            float maximumStitchDistance, float minimumSurfaceClearance,
            out float selectedMaximumDisplacement, out HalfEdgeMesh selectedOpenSpan,
            out TriangleMeshClearanceReport selectedSurfaceClearance,
            out TopologyId[] seamLoop, out string error)
        {
            selectedMaximumDisplacement = 0f;
            selectedOpenSpan = null;
            selectedSurfaceClearance = null;
            seamLoop = null;
            error = string.Empty;
            List<BoundaryLoop> spanLoops = openSpan.GetBoundaryLoops(out error);
            if (spanLoops == null || spanLoops.Count != 1 || spanLoops[0].VertexIds.Count != 6)
            { error = "Expected one six-vertex open sweep boundary."; return false; }
            int patchLoopIndex = FindLoopByPositions(combined, port.BoundaryPositions, -1, out error);
            if (patchLoopIndex < 0) return false;
            List<BoundaryLoop> patchLoops = combined.GetBoundaryLoops(out error);
            if (patchLoops == null) return false;
            BoundaryLoop patchLoop = patchLoops[patchLoopIndex];
            BoundaryLoop spanLoop = spanLoops[0];
            if (patchLoop.VertexIds.Count != spanLoop.VertexIds.Count)
            { error = "Patch and span boundary counts differ."; return false; }

            float displacementLimit = Math.Max(maximumStitchDistance, port.Radius * 0.5f);
            float weldTolerance = TopologyTolerancePolicy.FromBounds(SkeletonJunctionAssemblyBuilder.GetBounds(combined)).Weld;
            double bestScore = double.PositiveInfinity;
            HalfEdgeMesh bestMesh = null;
            HalfEdgeMesh bestOpenSpan = null;
            float bestMaximum = 0f;
            TriangleMeshClearanceReport bestSurfaceClearance = null;
            var candidateDiagnostics = new List<string>(spanLoop.VertexIds.Count);

            for (int offset = 0; offset < spanLoop.VertexIds.Count; offset++)
            {
                if (!TryBuildReplacementMap(openSpan, spanLoop, port.BoundaryPositions,
                    offset, displacementLimit, out Dictionary<TopologyId, KernelVector3> endpointTargets,
                    out _, out _, out string mapError))
                {
                    candidateDiagnostics.Add("offset " + offset + ": mapping rejected: " + mapError);
                    continue;
                }

                if (!TryBuildDistributedSingleEndpointReplacementMap(sweep, openSpan, spanLoop,
                    endpointTargets, portAtStart, leadLength, totalArcLength,
                    out Dictionary<TopologyId, KernelVector3> replacements,
                    out double distributedEnergy, out float candidateMaximum, out string conformationError))
                {
                    candidateDiagnostics.Add("offset " + offset + ": distributed ring conformation rejected: " + conformationError);
                    continue;
                }
                try
                {
                    HalfEdgeMesh moved = HalfEdgeMeshOperations.MoveVertices(openSpan, replacements).Mesh;
                    TopologyValidationReport movedTopology = HalfEdgeTopologyValidator.Validate(moved, false);
                    if (!movedTopology.IsValid)
                    {
                        candidateDiagnostics.Add("offset " + offset + ": moved topology rejected: " + movedTopology.ToSummary());
                        continue;
                    }
                    TriangleMeshIntersectionReport movedIntersection = TriangleMeshIntersectionValidator.Validate(moved);
                    if (!movedIntersection.IsValid)
                    {
                        candidateDiagnostics.Add("offset " + offset + ": open span self-intersection: " + movedIntersection.ToSummary());
                        continue;
                    }

                    if (!TryAnalyzeCandidateSurfaceClearance(surfaceComponents, span, moved, port, null,
                        minimumSurfaceClearance, out TriangleMeshClearanceReport candidateSurfaceClearance,
                        out string clearanceDiagnostic))
                    {
                        candidateDiagnostics.Add("offset " + offset + ": component surface clearance rejected: " + clearanceDiagnostic);
                        continue;
                    }

                    SkeletonCollarStitchResult joined = SkeletonCollarStitcher.JoinCoincidentBoundaryLoops(combined, moved,
                        new SkeletonCollarStitchOptions
                        {
                            BoundaryLoopA = patchLoopIndex,
                            BoundaryLoopB = 0,
                            EqualizeRingCounts = false,
                            AlignmentOffset = offset,
                            MaximumPairDistance = weldTolerance
                        });
                    if (!joined.Success)
                    {
                        candidateDiagnostics.Add("offset " + offset + ": weld rejected: " + joined.Error);
                        continue;
                    }
                    TriangleMeshIntersectionReport wholeIntersection = TriangleMeshIntersectionValidator.Validate(joined.Mesh);
                    if (!wholeIntersection.IsValid)
                    {
                        candidateDiagnostics.Add("offset " + offset + ": joined assembly intersection: " + wholeIntersection.ToSummary());
                        continue;
                    }
                    candidateDiagnostics.Add("offset " + offset + ": accepted; deformationEnergy=" + distributedEnergy + "; maxDisplacement=" + candidateMaximum);
                    if (distributedEnergy < bestScore)
                    {
                        bestScore = distributedEnergy;
                        bestMesh = joined.Mesh;
                        bestOpenSpan = moved;
                        bestMaximum = candidateMaximum;
                        bestSurfaceClearance = candidateSurfaceClearance;
                        seamLoop = SkeletonJunctionAssemblyBuilder.ToTopologyIdArray(patchLoop.VertexIds);
                    }
                }
                catch (Exception exception)
                {
                    candidateDiagnostics.Add("offset " + offset + ": exception: " + exception.Message);
                }
            }

            if (bestMesh == null)
            {
                error = "No globally collision-free boundary mapping for span '" + port.SpanId +
                    "' at Branch '" + port.JunctionId + "'. radius=" + port.Radius +
                    "; surfaceCenter=" + port.SurfaceCenter + "; direction=" + port.Direction +
                    "; displacementLimit=" + displacementLimit + "; weldTolerance=" + weldTolerance +
                    ". Candidate results: " + string.Join(" || ", candidateDiagnostics.ToArray());
                return false;
            }
            combined = bestMesh;
            selectedMaximumDisplacement = bestMaximum;
            selectedOpenSpan = bestOpenSpan;
            selectedSurfaceClearance = bestSurfaceClearance;
            return true;
        }

        private static bool TryConnectTwoEndedSpan(ref HalfEdgeMesh combined, HalfEdgeMesh openSpan,
            ParametricSweepResult sweep, SkeletonSpan span,
            IList<SkeletonSurfaceClearanceComponent> surfaceComponents,
            BranchPortInfo startPort, BranchPortInfo endPort,
            float startLeadLength, float endLeadLength, float totalArcLength,
            float maximumStitchDistance, float minimumSurfaceClearance,
            out float selectedMaximumDisplacement,
            out HalfEdgeMesh selectedOpenSpan, out TriangleMeshClearanceReport selectedSurfaceClearance,
            out TopologyId[] seamStart, out TopologyId[] seamEnd, out string error)
        {
            selectedMaximumDisplacement = 0f;
            selectedOpenSpan = null;
            selectedSurfaceClearance = null;
            seamStart = null;
            seamEnd = null;
            error = string.Empty;
            List<BoundaryLoop> spanLoops = openSpan.GetBoundaryLoops(out error);
            if (spanLoops == null || spanLoops.Count != 2 || spanLoops[0].VertexIds.Count != 6 || spanLoops[1].VertexIds.Count != 6)
            { error = "A Branch-to-Branch span must expose exactly two six-vertex boundary loops."; return false; }

            int spanStartIndex = FindNearestLoop(openSpan, spanLoops, startPort.SurfaceCenter);
            int spanEndIndex = FindNearestLoop(openSpan, spanLoops, endPort.SurfaceCenter);
            if (spanStartIndex < 0 || spanEndIndex < 0 || spanStartIndex == spanEndIndex)
            { error = "Could not uniquely associate both open sweep endpoints with their Branch stations."; return false; }
            int patchStartIndex = FindLoopByPositions(combined, startPort.BoundaryPositions, -1, out error);
            if (patchStartIndex < 0) return false;
            int patchEndIndex = FindLoopByPositions(combined, endPort.BoundaryPositions, patchStartIndex, out error);
            if (patchEndIndex < 0) return false;
            List<BoundaryLoop> patchLoops = combined.GetBoundaryLoops(out error);
            if (patchLoops == null) return false;
            BoundaryLoop patchStartLoop = patchLoops[patchStartIndex];
            BoundaryLoop patchEndLoop = patchLoops[patchEndIndex];
            BoundaryLoop spanStartLoop = spanLoops[spanStartIndex];
            BoundaryLoop spanEndLoop = spanLoops[spanEndIndex];
            TopologyId[] patchEndIds = SkeletonJunctionAssemblyBuilder.ToTopologyIdArray(patchEndLoop.VertexIds);
            float startLimit = Math.Max(maximumStitchDistance, startPort.Radius * 0.5f);
            float endLimit = Math.Max(maximumStitchDistance, endPort.Radius * 0.5f);
            float weldTolerance = TopologyTolerancePolicy.FromBounds(SkeletonJunctionAssemblyBuilder.GetBounds(combined)).Weld;
            double bestScore = double.PositiveInfinity;
            HalfEdgeMesh bestMesh = null;
            HalfEdgeMesh bestOpenSpan = null;
            float bestMaximum = 0f;
            TriangleMeshClearanceReport bestSurfaceClearance = null;
            TopologyId[] bestStartSeam = null;
            TopologyId[] bestEndSeam = null;
            string firstFailure = string.Empty;
            var candidateDiagnostics = new List<string>(36);
            int evaluatedCorrespondences = 0;

            // M4.21.11 diagnostic only: establish whether the Final-resolution source sweep
            // already violates self-intersection or interface-clearance gates before any
            // endpoint correspondence/deformation is applied. These are observations only;
            // they do not alter candidate acceptance or skip any existing validation.
            TriangleMeshIntersectionReport sourceSweepIntersection =
                TriangleMeshIntersectionValidator.Validate(openSpan);
            bool sourceSweepClearancePassed = TryAnalyzeCandidateSurfaceClearance(
                surfaceComponents, span, openSpan, startPort, endPort,
                minimumSurfaceClearance, out TriangleMeshClearanceReport sourceSweepClearance,
                out string sourceSweepClearanceDiagnostic);
            string sourcePreConformationDiagnostics =
                "ringCount=" + (sweep == null ? -1 : sweep.RingCount) +
                "; startLeadLength=" + startLeadLength +
                "; endLeadLength=" + endLeadLength +
                "; totalArcLength=" + totalArcLength +
                "; startLeadRange=" + (startLeadLength / totalArcLength) +
                "; endLeadRange=" + (endLeadLength / totalArcLength) +
                "; sourceSweepIntersection=" +
                (sourceSweepIntersection == null ? "no-report" : sourceSweepIntersection.ToSummary()) +
                "; sourceSweepClearancePassed=" + sourceSweepClearancePassed +
                "; sourceSweepClearance=" +
                (sourceSweepClearance == null ? "no-report" : sourceSweepClearance.ToSummary()) +
                (string.IsNullOrEmpty(sourceSweepClearanceDiagnostic) ? string.Empty :
                    "; sourceSweepClearanceDiagnostic=" + sourceSweepClearanceDiagnostic);

            for (int offsetStart = 0; offsetStart < 6; offsetStart++)
            {
                if (!TryBuildReplacementMap(openSpan, spanStartLoop, startPort.BoundaryPositions,
                    offsetStart, startLimit, out Dictionary<TopologyId, KernelVector3> replacementsStart,
                    out _, out _, out string startError))
                {
                    string diagnostic = "start offset " + offsetStart + ": " + startError;
                    candidateDiagnostics.Add(diagnostic);
                    if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                    continue;
                }

                for (int offsetEnd = 0; offsetEnd < 6; offsetEnd++)
                {
                    if (!TryBuildReplacementMap(openSpan, spanEndLoop, endPort.BoundaryPositions,
                        offsetEnd, endLimit, out Dictionary<TopologyId, KernelVector3> replacementsEnd,
                        out _, out _, out string endError))
                    {
                        string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": " + endError;
                        candidateDiagnostics.Add(diagnostic);
                        if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                        continue;
                    }
                    if (!TryBuildDistributedReplacementMap(sweep, openSpan,
                        spanStartLoop, replacementsStart, startLeadLength,
                        spanEndLoop, replacementsEnd, endLeadLength, totalArcLength,
                        out Dictionary<TopologyId, KernelVector3> combinedReplacements,
                        out double distributedEnergy, out float distributedMaximum,
                        out string conformationError))
                    {
                        string diagnostic = "offsets " + offsetStart + "/" + offsetEnd +
                            ": distributed ring conformation rejected: " + conformationError;
                        candidateDiagnostics.Add(diagnostic);
                        if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                        continue;
                    }

                    try
                    {
                        evaluatedCorrespondences++;
                        HalfEdgeMesh moved = HalfEdgeMeshOperations.MoveVertices(openSpan, combinedReplacements).Mesh;
                        TopologyValidationReport movedTopology = HalfEdgeTopologyValidator.Validate(moved, false);
                        if (!movedTopology.IsValid)
                        {
                            string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": topology rejected: " + movedTopology.ToSummary();
                            candidateDiagnostics.Add(diagnostic);
                            if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                            continue;
                        }
                        TriangleMeshIntersectionReport movedIntersection = TriangleMeshIntersectionValidator.Validate(moved);
                        if (!movedIntersection.IsValid)
                        {
                            string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": sweep self-intersection: " + movedIntersection.ToSummary();
                            candidateDiagnostics.Add(diagnostic);
                            if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                            continue;
                        }

                        if (!TryAnalyzeCandidateSurfaceClearance(surfaceComponents, span, moved, startPort, endPort,
                            minimumSurfaceClearance, out TriangleMeshClearanceReport candidateSurfaceClearance,
                            out string clearanceDiagnostic))
                        {
                            string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": component surface clearance: " + clearanceDiagnostic;
                            candidateDiagnostics.Add(diagnostic);
                            if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                            continue;
                        }

                        SkeletonCollarStitchResult firstJoin = SkeletonCollarStitcher.JoinCoincidentBoundaryLoops(combined, moved,
                            new SkeletonCollarStitchOptions
                            {
                                BoundaryLoopA = patchStartIndex,
                                BoundaryLoopB = spanStartIndex,
                                EqualizeRingCounts = false,
                                AlignmentOffset = offsetStart,
                                MaximumPairDistance = weldTolerance
                            });
                        if (!firstJoin.Success)
                        {
                            string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": first endpoint weld: " + firstJoin.Error;
                            candidateDiagnostics.Add(diagnostic);
                            if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                            continue;
                        }

                        int patchEndLoopAfterJoin = FindLoopByIds(firstJoin.Mesh, patchEndIds, out string loopError);
                        if (patchEndLoopAfterJoin < 0)
                        {
                            string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": end patch loop was lost after first weld: " + loopError;
                            candidateDiagnostics.Add(diagnostic);
                            if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                            continue;
                        }
                        int spanEndLoopAfterJoin = FindLoopByPositions(firstJoin.Mesh, endPort.BoundaryPositions,
                            patchEndLoopAfterJoin, out loopError);
                        if (spanEndLoopAfterJoin < 0)
                        {
                            string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": unwelded span end loop could not be reacquired: " + loopError;
                            candidateDiagnostics.Add(diagnostic);
                            if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                            continue;
                        }

                        TopologyEditResult secondWeld = HalfEdgeMeshOperations.WeldCoincidentBoundaryLoops(
                            firstJoin.Mesh, patchEndLoopAfterJoin, spanEndLoopAfterJoin, weldTolerance, -1);
                        if (secondWeld == null || secondWeld.Mesh == null || !secondWeld.Validation.IsValid)
                        {
                            string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": second endpoint weld returned invalid topology.";
                            candidateDiagnostics.Add(diagnostic);
                            if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                            continue;
                        }
                        TriangleMeshIntersectionReport wholeIntersection = TriangleMeshIntersectionValidator.Validate(secondWeld.Mesh);
                        if (!wholeIntersection.IsValid)
                        {
                            string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": global intersection: " + wholeIntersection.ToSummary();
                            candidateDiagnostics.Add(diagnostic);
                            if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                            continue;
                        }

                        double score = distributedEnergy;
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestMesh = secondWeld.Mesh;
                            bestOpenSpan = moved;
                            bestMaximum = distributedMaximum;
                            bestSurfaceClearance = candidateSurfaceClearance;
                            bestStartSeam = SkeletonJunctionAssemblyBuilder.ToTopologyIdArray(patchStartLoop.VertexIds);
                            bestEndSeam = patchEndIds;
                        }
                    }
                    catch (Exception exception)
                    {
                        string diagnostic = "offsets " + offsetStart + "/" + offsetEnd + ": exception: " + exception.Message;
                        candidateDiagnostics.Add(diagnostic);
                        if (string.IsNullOrEmpty(firstFailure)) firstFailure = diagnostic;
                    }
                }
            }

            if (bestMesh == null)
            {
                error = "No globally collision-free pair of endpoint correspondences for Branch-to-Branch span '" + span.Id +
                    "'. evaluatedCorrespondences=" + evaluatedCorrespondences + "/36; firstFailure=" + firstFailure +
                    "; preConformationDiagnostics={" + sourcePreConformationDiagnostics +
                    "}. Candidate diagnostics: " + string.Join(" || ", candidateDiagnostics.ToArray());
                return false;
            }
            combined = bestMesh;
            selectedMaximumDisplacement = bestMaximum;
            selectedOpenSpan = bestOpenSpan;
            selectedSurfaceClearance = bestSurfaceClearance;
            seamStart = bestStartSeam;
            seamEnd = bestEndSeam;
            return true;
        }

        private struct ParametricRingVertex
        {
            public TopologyId Id;
            public float PerimeterCoordinate;
            public ParametricRingVertex(TopologyId id, float perimeterCoordinate)
            { Id = id; PerimeterCoordinate = perimeterCoordinate; }
        }

        /// <summary>
        /// Applies endpoint correspondence corrections to every sweep ring, fading each correction
        /// to zero over the exact axial lead authored at that end. The endpoint rings still land
        /// exactly on the immutable BranchPatch loops; the untouched middle section remains fixed.
        /// Ring correspondence is recovered from the stable parametric vertex IDs and perimeter UV.
        /// </summary>
        private static bool TryBuildDistributedReplacementMap(ParametricSweepResult sweep,
            HalfEdgeMesh mesh, BoundaryLoop startLoop,
            Dictionary<TopologyId, KernelVector3> startTargets, float startLeadLength,
            BoundaryLoop endLoop, Dictionary<TopologyId, KernelVector3> endTargets, float endLeadLength,
            float totalArcLength, out Dictionary<TopologyId, KernelVector3> replacements,
            out double deformationEnergy, out float maximumDisplacement, out string error)
        {
            replacements = new Dictionary<TopologyId, KernelVector3>();
            deformationEnergy = 0d;
            maximumDisplacement = 0f;
            error = string.Empty;
            if (sweep == null || sweep.Topology == null || mesh == null)
            { error = "Sweep result or open mesh is null."; return false; }
            if (sweep.ParametricVertexIds == null || sweep.ParametricCoordinates == null ||
                sweep.ParametricVertexIds.Count != sweep.ParametricCoordinates.Count)
            { error = "Sweep parametric vertex identity/coordinate arrays are incomplete."; return false; }
            if (!IsFinite(totalArcLength) || totalArcLength <= 1e-5f ||
                !IsFinite(startLeadLength) || !IsFinite(endLeadLength) ||
                startLeadLength <= 1e-5f || endLeadLength <= 1e-5f)
            { error = "Two-ended conformation lengths must be finite and positive."; return false; }

            float startRange = startLeadLength / totalArcLength;
            float endRange = endLeadLength / totalArcLength;
            if (!IsFinite(startRange) || !IsFinite(endRange) || startRange <= 0f || endRange <= 0f ||
                startRange + endRange >= 1f - 1e-6f)
            {
                error = "The two physical lead intervals overlap or consume the complete sweep: normalized=" +
                    startRange + "/" + endRange + ".";
                return false;
            }

            var rings = new SortedDictionary<float, List<ParametricRingVertex>>();
            var uvById = new Dictionary<TopologyId, float2>(sweep.ParametricVertexIds.Count);
            for (int i = 0; i < sweep.ParametricVertexIds.Count; i++)
            {
                TopologyId id = sweep.ParametricVertexIds[i];
                float2 uv = sweep.ParametricCoordinates[i];
                if (!IsFinite(uv.x) || !IsFinite(uv.y) || uv.x < -1e-6f || uv.x > 1.000001f ||
                    uv.y < -1e-6f || uv.y > 1.000001f)
                { error = "A sweep vertex has invalid normalized parametric coordinates."; return false; }
                if (uvById.ContainsKey(id))
                { error = "Sweep parametric vertex IDs are not unique."; return false; }
                uvById.Add(id, uv);
                if (!mesh.TryGetVertexPosition(id, out _))
                { error = "A parametric sweep vertex ID is absent from the uncapped topology."; return false; }

                if (!rings.TryGetValue(uv.x, out List<ParametricRingVertex> ring))
                {
                    ring = new List<ParametricRingVertex>(6);
                    rings.Add(uv.x, ring);
                }
                ring.Add(new ParametricRingVertex(id, uv.y));
            }

            if (rings.Count != sweep.RingCount)
            {
                error = "Parametric ring count differs from the sweep station count: groups=" +
                    rings.Count + ", expected=" + sweep.RingCount + ".";
                return false;
            }
            foreach (KeyValuePair<float, List<ParametricRingVertex>> item in rings)
            {
                if (item.Value.Count != 6)
                {
                    error = "A parametric sweep ring does not contain exactly six profile vertices: u=" +
                        item.Key + ", count=" + item.Value.Count + ".";
                    return false;
                }
                item.Value.Sort((a, b) => a.PerimeterCoordinate.CompareTo(b.PerimeterCoordinate));
                for (int i = 1; i < item.Value.Count; i++)
                {
                    if (item.Value[i].PerimeterCoordinate <= item.Value[i - 1].PerimeterCoordinate + 1e-7f)
                    {
                        error = "A sweep ring has ambiguous perimeter-coordinate ordering at u=" + item.Key + ".";
                        return false;
                    }
                }
            }

            KeyValuePair<float, List<ParametricRingVertex>> firstRing = First(rings);
            KeyValuePair<float, List<ParametricRingVertex>> lastRing = Last(rings);
            if (Math.Abs(firstRing.Key) > 1e-6f || Math.Abs(lastRing.Key - 1f) > 1e-6f)
            { error = "Parametric sweep endpoint stations are not normalized to 0 and 1."; return false; }

            if (!TryBuildEndpointDeltaByProfileIndex(mesh, firstRing.Value, startLoop, startTargets,
                out KernelVector3[] startDeltas, out error)) return false;
            if (!TryBuildEndpointDeltaByProfileIndex(mesh, lastRing.Value, endLoop, endTargets,
                out KernelVector3[] endDeltas, out error)) return false;

            foreach (KeyValuePair<float, List<ParametricRingVertex>> item in rings)
            {
                float u = item.Key;
                float startWeight = InverseSmoothStepWeight(u, startRange);
                float endWeight = InverseSmoothStepWeight(1f - u, endRange);
                List<ParametricRingVertex> ring = item.Value;
                for (int profileIndex = 0; profileIndex < ring.Count; profileIndex++)
                {
                    KernelVector3 delta = startDeltas[profileIndex] * startWeight +
                        endDeltas[profileIndex] * endWeight;
                    if (!delta.IsFinite)
                    { error = "Distributed endpoint correction produced a non-finite displacement."; return false; }
                    float distance = delta.Magnitude;
                    if (!IsFinite(distance))
                    { error = "Distributed endpoint correction has a non-finite magnitude."; return false; }
                    if (distance <= 1e-9f) continue;
                    if (!mesh.TryGetVertexPosition(ring[profileIndex].Id, out KernelVector3 source))
                    { error = "A ring vertex could not be resolved while building the distributed correction."; return false; }
                    replacements.Add(ring[profileIndex].Id, source + delta);
                    deformationEnergy += delta.SqrMagnitude;
                    maximumDisplacement = Math.Max(maximumDisplacement, distance);
                }
            }

            // The exact target positions must survive the weighting calculation at both endpoints.
            if (!EndpointTargetsMatch(mesh, firstRing.Value, replacements, startTargets) ||
                !EndpointTargetsMatch(mesh, lastRing.Value, replacements, endTargets))
            { error = "Distributed correction did not preserve exact endpoint boundary correspondence."; return false; }
            return true;
        }

        /// <summary>
        /// Applies a single Branch-port correspondence to every parametric sweep ring, fading the
        /// endpoint correction to zero over the exact terminal Catmull-Rom lead segment. The
        /// opposite endpoint and the body beyond the lead interval remain unchanged. This is the
        /// one-ended counterpart of TryBuildDistributedReplacementMap and intentionally retains
        /// the same strict topology, intersection, clearance and weld gates at the call site.
        /// </summary>
        private static bool TryBuildDistributedSingleEndpointReplacementMap(
            ParametricSweepResult sweep, HalfEdgeMesh mesh, BoundaryLoop endpointLoop,
            Dictionary<TopologyId, KernelVector3> endpointTargets, bool portAtStart,
            float leadLength, float totalArcLength,
            out Dictionary<TopologyId, KernelVector3> replacements,
            out double deformationEnergy, out float maximumDisplacement, out string error)
        {
            replacements = new Dictionary<TopologyId, KernelVector3>();
            deformationEnergy = 0d;
            maximumDisplacement = 0f;
            error = string.Empty;
            if (sweep == null || sweep.Topology == null || mesh == null || endpointLoop == null)
            { error = "Sweep result, open mesh, or Branch endpoint loop is null."; return false; }
            if (sweep.ParametricVertexIds == null || sweep.ParametricCoordinates == null ||
                sweep.ParametricVertexIds.Count != sweep.ParametricCoordinates.Count)
            { error = "Sweep parametric vertex identity/coordinate arrays are incomplete."; return false; }
            if (!IsFinite(totalArcLength) || totalArcLength <= 1e-5f ||
                !IsFinite(leadLength) || leadLength <= 1e-5f || leadLength >= totalArcLength - 1e-5f)
            { error = "Single-ended conformation requires a finite positive lead shorter than the total sweep arc length."; return false; }
            if (endpointLoop.VertexIds.Count != 6 || endpointTargets == null || endpointTargets.Count != 6)
            { error = "Single-ended Branch loop and target map must each contain six vertices."; return false; }

            float normalizedLeadLength = leadLength / totalArcLength;
            if (!IsFinite(normalizedLeadLength) || normalizedLeadLength <= 0f || normalizedLeadLength >= 1f)
            { error = "Single-ended normalized lead interval is invalid: " + normalizedLeadLength + "."; return false; }

            var rings = new SortedDictionary<float, List<ParametricRingVertex>>();
            var seenIds = new HashSet<TopologyId>();
            for (int i = 0; i < sweep.ParametricVertexIds.Count; i++)
            {
                TopologyId id = sweep.ParametricVertexIds[i];
                float2 uv = sweep.ParametricCoordinates[i];
                if (!IsFinite(uv.x) || !IsFinite(uv.y) || uv.x < -1e-6f || uv.x > 1.000001f ||
                    uv.y < -1e-6f || uv.y > 1.000001f)
                { error = "A sweep vertex has invalid normalized parametric coordinates."; return false; }
                if (!seenIds.Add(id))
                { error = "Sweep parametric vertex IDs are not unique."; return false; }
                if (!mesh.TryGetVertexPosition(id, out _))
                { error = "A parametric sweep vertex ID is absent from the uncapped topology."; return false; }

                if (!rings.TryGetValue(uv.x, out List<ParametricRingVertex> ring))
                {
                    ring = new List<ParametricRingVertex>(6);
                    rings.Add(uv.x, ring);
                }
                ring.Add(new ParametricRingVertex(id, uv.y));
            }

            if (rings.Count != sweep.RingCount)
            {
                error = "Parametric ring count differs from the sweep station count: groups=" +
                    rings.Count + ", expected=" + sweep.RingCount + ".";
                return false;
            }
            foreach (KeyValuePair<float, List<ParametricRingVertex>> item in rings)
            {
                if (item.Value.Count != 6)
                {
                    error = "A parametric sweep ring does not contain exactly six profile vertices: u=" +
                        item.Key + ", count=" + item.Value.Count + ".";
                    return false;
                }
                item.Value.Sort((a, b) => a.PerimeterCoordinate.CompareTo(b.PerimeterCoordinate));
                for (int i = 1; i < item.Value.Count; i++)
                {
                    if (item.Value[i].PerimeterCoordinate <= item.Value[i - 1].PerimeterCoordinate + 1e-7f)
                    {
                        error = "A sweep ring has ambiguous perimeter-coordinate ordering at u=" + item.Key + ".";
                        return false;
                    }
                }
            }

            KeyValuePair<float, List<ParametricRingVertex>> firstRing = First(rings);
            KeyValuePair<float, List<ParametricRingVertex>> lastRing = Last(rings);
            if (Math.Abs(firstRing.Key) > 1e-6f || Math.Abs(lastRing.Key - 1f) > 1e-6f)
            { error = "Parametric sweep endpoint stations are not normalized to 0 and 1."; return false; }

            List<ParametricRingVertex> endpointRing = portAtStart ? firstRing.Value : lastRing.Value;
            if (!TryBuildEndpointDeltaByProfileIndex(mesh, endpointRing, endpointLoop,
                endpointTargets, out KernelVector3[] endpointDeltas, out error)) return false;

            foreach (KeyValuePair<float, List<ParametricRingVertex>> item in rings)
            {
                float distanceFromEndpoint = portAtStart ? item.Key : 1f - item.Key;
                float weight = InverseSmoothStepWeight(distanceFromEndpoint, normalizedLeadLength);
                if (weight <= 0f) continue;
                List<ParametricRingVertex> ring = item.Value;
                for (int profileIndex = 0; profileIndex < ring.Count; profileIndex++)
                {
                    KernelVector3 delta = endpointDeltas[profileIndex] * weight;
                    if (!delta.IsFinite)
                    { error = "Distributed single-ended correction produced a non-finite displacement."; return false; }
                    float distance = delta.Magnitude;
                    if (!IsFinite(distance))
                    { error = "Distributed single-ended correction has a non-finite magnitude."; return false; }
                    if (distance <= 1e-9f) continue;
                    if (!mesh.TryGetVertexPosition(ring[profileIndex].Id, out KernelVector3 source))
                    { error = "A ring vertex could not be resolved while building the distributed correction."; return false; }
                    replacements.Add(ring[profileIndex].Id, source + delta);
                    deformationEnergy += delta.SqrMagnitude;
                    maximumDisplacement = Math.Max(maximumDisplacement, distance);
                }
            }

            if (!EndpointTargetsMatch(mesh, endpointRing, replacements, endpointTargets))
            { error = "Distributed single-ended correction did not preserve exact Branch endpoint correspondence."; return false; }

            // The far cap is not a Branch interface and must remain byte-for-byte at its original
            // positions; only the selected endpoint's lead interval is allowed to move.
            List<ParametricRingVertex> untouchedRing = portAtStart ? lastRing.Value : firstRing.Value;
            for (int i = 0; i < untouchedRing.Count; i++)
            {
                if (replacements.ContainsKey(untouchedRing[i].Id))
                { error = "Distributed single-ended correction moved the non-Branch terminal ring."; return false; }
            }
            return true;
        }

        private static bool TryBuildEndpointDeltaByProfileIndex(HalfEdgeMesh mesh,
            List<ParametricRingVertex> endpointRing, BoundaryLoop sourceLoop,
            Dictionary<TopologyId, KernelVector3> targets, out KernelVector3[] deltas, out string error)
        {
            deltas = new KernelVector3[6];
            error = string.Empty;
            if (endpointRing == null || endpointRing.Count != 6 || sourceLoop == null ||
                sourceLoop.VertexIds.Count != 6 || targets == null || targets.Count != 6)
            { error = "Endpoint ring, boundary loop, and target map must each contain six vertices."; return false; }

            var profileIndexById = new Dictionary<TopologyId, int>(6);
            for (int i = 0; i < endpointRing.Count; i++) profileIndexById.Add(endpointRing[i].Id, i);
            var assigned = new bool[6];
            for (int i = 0; i < sourceLoop.VertexIds.Count; i++)
            {
                TopologyId id = sourceLoop.VertexIds[i];
                if (!profileIndexById.TryGetValue(id, out int profileIndex))
                { error = "A Branch boundary vertex does not belong to its parametric endpoint ring."; return false; }
                if (assigned[profileIndex])
                { error = "Two boundary vertices map to the same parametric profile corner."; return false; }
                if (!targets.TryGetValue(id, out KernelVector3 target) ||
                    !mesh.TryGetVertexPosition(id, out KernelVector3 source))
                { error = "An endpoint target or source vertex position is unavailable."; return false; }
                KernelVector3 delta = target - source;
                if (!delta.IsFinite)
                { error = "An endpoint profile-corner displacement is non-finite."; return false; }
                deltas[profileIndex] = delta;
                assigned[profileIndex] = true;
            }
            for (int i = 0; i < assigned.Length; i++)
                if (!assigned[i])
                { error = "Endpoint boundary mapping omitted profile corner " + i + "."; return false; }
            return true;
        }

        private static bool EndpointTargetsMatch(HalfEdgeMesh mesh,
            List<ParametricRingVertex> endpointRing,
            Dictionary<TopologyId, KernelVector3> distributed,
            Dictionary<TopologyId, KernelVector3> endpointTargets)
        {
            for (int i = 0; i < endpointRing.Count; i++)
            {
                TopologyId id = endpointRing[i].Id;
                if (!endpointTargets.TryGetValue(id, out KernelVector3 expected)) return false;
                if (!mesh.TryGetVertexPosition(id, out KernelVector3 source)) return false;
                if (!distributed.TryGetValue(id, out KernelVector3 actual)) actual = source;
                if ((actual - expected).Magnitude > 1e-5f) return false;
            }
            return true;
        }

        private static float InverseSmoothStepWeight(float distanceFromEndpoint, float normalizedLeadLength)
        {
            if (distanceFromEndpoint <= 0f) return 1f;
            if (distanceFromEndpoint >= normalizedLeadLength) return 0f;
            float t = distanceFromEndpoint / normalizedLeadLength;
            float smooth = t * t * (3f - 2f * t);
            return 1f - smooth;
        }

        private static KeyValuePair<float, List<ParametricRingVertex>> First(
            SortedDictionary<float, List<ParametricRingVertex>> values)
        {
            foreach (KeyValuePair<float, List<ParametricRingVertex>> item in values) return item;
            throw new InvalidOperationException("A parametric ring collection is empty.");
        }

        private static KeyValuePair<float, List<ParametricRingVertex>> Last(
            SortedDictionary<float, List<ParametricRingVertex>> values)
        {
            KeyValuePair<float, List<ParametricRingVertex>> result = default(KeyValuePair<float, List<ParametricRingVertex>>);
            foreach (KeyValuePair<float, List<ParametricRingVertex>> item in values) result = item;
            return result;
        }

        private static bool TryMeasureTerminalSplineSegments(CatmullRomSpline spine,
            int samplesPerSegment, out float startSegmentLength, out float endSegmentLength,
            out float totalLength, out string error)
        {
            startSegmentLength = 0f;
            endSegmentLength = 0f;
            totalLength = 0f;
            error = string.Empty;
            if (spine == null || samplesPerSegment < 2 || samplesPerSegment > 4096)
            { error = "Spline or arc sampling configuration is invalid."; return false; }
            try
            {
                SplineArcLengthTable arc = spine.BuildArcLengthTable(samplesPerSegment);
                float[] distances = arc.CopyDistances();
                int expectedSamples = spine.SegmentCount * samplesPerSegment + 1;
                if (distances == null || distances.Length != expectedSamples ||
                    spine.SegmentCount < 2 || !IsFinite(arc.TotalLength) || arc.TotalLength <= 1e-5f)
                { error = "Arc-length table does not match the spline control-point segment structure."; return false; }
                int endSegmentStartIndex = (spine.SegmentCount - 1) * samplesPerSegment;
                startSegmentLength = distances[samplesPerSegment];
                endSegmentLength = arc.TotalLength - distances[endSegmentStartIndex];
                totalLength = arc.TotalLength;
                if (!IsFinite(startSegmentLength) || !IsFinite(endSegmentLength) ||
                    startSegmentLength <= 1e-5f || endSegmentLength <= 1e-5f)
                { error = "A terminal Catmull-Rom segment has no finite measurable length."; return false; }
                return true;
            }
            catch (Exception exception)
            {
                error = "Arc-length measurement failed: " + exception.Message;
                return false;
            }
        }

        private static bool TryAnalyzeCandidateSurfaceClearance(
            IList<SkeletonSurfaceClearanceComponent> existingComponents, SkeletonSpan span,
            HalfEdgeMesh candidateSurface, BranchPortInfo startPort, BranchPortInfo endPort,
            float minimumSurfaceClearance, out TriangleMeshClearanceReport representativeReport,
            out string diagnostic)
        {
            representativeReport = null;
            diagnostic = string.Empty;
            if (existingComponents == null || existingComponents.Count == 0)
            { diagnostic = "No registered surface components are available for candidate validation."; return false; }
            if (span == null || candidateSurface == null)
            { diagnostic = "Candidate span or candidate surface is null."; return false; }

            List<BoundaryLoop> loops = candidateSurface.GetBoundaryLoops(out string loopError);
            int expectedLoops = (startPort != null ? 1 : 0) + (endPort != null ? 1 : 0);
            if (loops == null || loops.Count != expectedLoops)
            {
                diagnostic = "Candidate span '" + span.Id + "' has " +
                    (loops == null ? "unreadable" : loops.Count.ToString()) +
                    " interface loops; expected " + expectedLoops + ". " + loopError;
                return false;
            }

            var candidate = new SkeletonSurfaceClearanceComponent(
                span.Id, SkeletonSurfaceComponentKind.SweepSpan, candidateSurface);
            int startLoop = startPort == null ? -1 : SkeletonJunctionAssemblyBuilder.FindNearestLoop(
                candidateSurface, loops, startPort.SurfaceCenter);
            int endLoop = endPort == null ? -1 : SkeletonJunctionAssemblyBuilder.FindNearestLoop(
                candidateSurface, loops, endPort.SurfaceCenter);
            if ((startPort != null && startLoop < 0) || (endPort != null && endLoop < 0) ||
                (startPort != null && endPort != null && startLoop == endLoop))
            {
                diagnostic = "Candidate span '" + span.Id + "' interface loop identities could not be resolved unambiguously.";
                return false;
            }
            if (startPort != null)
                candidate.AddInterfaceBand(
                    SkeletonGlobalSurfaceClearanceMatrixAnalyzer.PortConnectionKey(startPort.JunctionId, span.Id),
                    loops[startLoop].VertexIds);
            if (endPort != null)
                candidate.AddInterfaceBand(
                    SkeletonGlobalSurfaceClearanceMatrixAnalyzer.PortConnectionKey(endPort.JunctionId, span.Id),
                    loops[endLoop].VertexIds);

            SkeletonSurfaceClearanceMatrixReport matrix;
            try
            {
                matrix = SkeletonGlobalSurfaceClearanceMatrixAnalyzer.AnalyzeCandidateAgainstExisting(
                    existingComponents, candidate, minimumSurfaceClearance);
            }
            catch (Exception exception)
            {
                diagnostic = "Candidate component matrix failed: " + exception.Message;
                return false;
            }
            if (matrix == null)
            {
                diagnostic = "Candidate component matrix returned null.";
                return false;
            }

            double lowestMeasured = double.PositiveInfinity;
            TriangleMeshClearanceReport connectedFallback = null;
            var failures = new List<string>();
            for (int i = 0; i < matrix.Pairs.Count; i++)
            {
                SkeletonSurfaceClearanceMatrixPair pair = matrix.Pairs[i];
                if (pair.Report.Status == TriangleMeshClearanceStatus.Clear)
                {
                    if (representativeReport == null || pair.Report.MinimumMeasuredDistance < lowestMeasured)
                    {
                        lowestMeasured = pair.Report.MinimumMeasuredDistance;
                        representativeReport = pair.Report;
                    }
                }
                else if (pair.Report.Status == TriangleMeshClearanceStatus.ConnectedInterface && connectedFallback == null)
                {
                    connectedFallback = pair.Report;
                }
                if (!pair.Report.IsSatisfied) failures.Add(pair.ToSummary());
            }
            if (representativeReport == null) representativeReport = connectedFallback;

            if (matrix.IsSatisfied) return true;
            diagnostic = matrix.ToSummary() + "; failingPairs=" + string.Join(" || ", failures.ToArray());
            return false;
        }

        private static bool TryBuildReplacementMap(HalfEdgeMesh mesh, BoundaryLoop sourceLoop,
            KernelVector3[] targetPositions, int offset, float maximumDisplacement,
            out Dictionary<TopologyId, KernelVector3> replacements, out double score,
            out float maximum, out string error)
        {
            replacements = new Dictionary<TopologyId, KernelVector3>(sourceLoop.VertexIds.Count);
            score = 0d;
            maximum = 0f;
            error = string.Empty;
            int count = sourceLoop.VertexIds.Count;
            if (count < 3 || targetPositions == null || targetPositions.Length != count)
            { error = "Source and target boundary counts differ."; return false; }
            for (int i = 0; i < count; i++)
            {
                int j = Mod(offset - i, count);
                if (!mesh.TryGetVertexPosition(sourceLoop.VertexIds[j], out KernelVector3 source))
                { error = "A source boundary vertex could not be resolved."; return false; }
                KernelVector3 delta = source - targetPositions[i];
                float distance = delta.Magnitude;
                if (!IsFinite(distance)) { error = "A boundary displacement is non-finite."; return false; }
                if (distance > maximumDisplacement)
                { error = "Maximum displacement " + distance + " exceeds " + maximumDisplacement + "."; return false; }
                replacements.Add(sourceLoop.VertexIds[j], targetPositions[i]);
                score += delta.SqrMagnitude;
                maximum = Math.Max(maximum, distance);
            }
            return true;
        }

        private static int FindLoopByPositions(HalfEdgeMesh mesh, KernelVector3[] targetPositions,
            int excludedLoopIndex, out string error)
        {
            error = string.Empty;
            List<BoundaryLoop> loops = mesh.GetBoundaryLoops(out error);
            if (loops == null) return -1;
            int bestIndex = -1;
            double bestScore = double.PositiveInfinity;
            float bestMaximum = float.PositiveInfinity;
            for (int loopIndex = 0; loopIndex < loops.Count; loopIndex++)
            {
                if (loopIndex == excludedLoopIndex || loops[loopIndex].VertexIds.Count != targetPositions.Length) continue;
                BoundaryLoop loop = loops[loopIndex];
                double loopScore = double.PositiveInfinity;
                float loopMaximum = float.PositiveInfinity;
                int count = targetPositions.Length;
                for (int reverse = 0; reverse < 2; reverse++)
                    for (int offset = 0; offset < count; offset++)
                    {
                        double score = 0d;
                        float maximum = 0f;
                        bool valid = true;
                        for (int i = 0; i < count; i++)
                        {
                            int j = reverse == 1 ? Mod(offset - i, count) : Mod(offset + i, count);
                            if (!mesh.TryGetVertexPosition(loop.VertexIds[j], out KernelVector3 p)) { valid = false; break; }
                            float distance = (p - targetPositions[i]).Magnitude;
                            score += distance * distance;
                            maximum = Math.Max(maximum, distance);
                        }
                        if (valid && (score < loopScore || (score == loopScore && maximum < loopMaximum)))
                        { loopScore = score; loopMaximum = maximum; }
                    }
                if (loopScore < bestScore || (loopScore == bestScore && loopMaximum < bestMaximum))
                { bestScore = loopScore; bestMaximum = loopMaximum; bestIndex = loopIndex; }
            }
            if (bestIndex < 0 || bestMaximum > 1e-5f)
            { error = "Could not find the exact unconsumed patch boundary loop (best maximum distance=" + bestMaximum + ")."; return -1; }
            return bestIndex;
        }

        private static int FindLoopByIds(HalfEdgeMesh mesh, TopologyId[] ids, out string error)
        {
            error = string.Empty;
            List<BoundaryLoop> loops = mesh.GetBoundaryLoops(out error);
            if (loops == null) return -1;
            var expected = new HashSet<TopologyId>(ids);
            for (int i = 0; i < loops.Count; i++)
            {
                if (loops[i].VertexIds.Count != ids.Length) continue;
                bool match = true;
                for (int v = 0; v < loops[i].VertexIds.Count; v++)
                    if (!expected.Contains(loops[i].VertexIds[v])) { match = false; break; }
                if (match) return i;
            }
            error = "No remaining boundary loop has the retained patch vertex IDs.";
            return -1;
        }

        private static int FindNearestLoop(HalfEdgeMesh mesh, IList<BoundaryLoop> loops, KernelVector3 target)
        {
            int best = -1;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < loops.Count; i++)
            {
                KernelVector3 center = KernelVector3.Zero;
                for (int v = 0; v < loops[i].VertexIds.Count; v++)
                {
                    if (!mesh.TryGetVertexPosition(loops[i].VertexIds[v], out KernelVector3 p)) return -1;
                    center += p;
                }
                center /= loops[i].VertexIds.Count;
                float distance = (center - target).SqrMagnitude;
                if (distance < bestDistance) { bestDistance = distance; best = i; }
            }
            return best;
        }

        private static string PortKey(string junctionId, string spanId) => junctionId + "\u001f" + spanId;
        internal static float PortScale(float radius, float requestedRadius) => Math.Max(0.08f, 0.22f * radius / requestedRadius);
        private static int Mod(int value, int modulus) { int result = value % modulus; return result < 0 ? result + modulus : result; }
        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
