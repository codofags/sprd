using System;
using System.Collections.Generic;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>One deterministic port cut into a branching-junction surface patch.</summary>
    public sealed class SkeletonJunctionPort
    {
        public string SpanId { get; private set; }
        public KernelVector3 Direction { get; private set; }
        public KernelVector3 SurfaceCenter { get; private set; }
        public int BoundaryLoopIndex { get; private set; }
        public int BoundaryVertexCount { get; private set; }

        internal SkeletonJunctionPort(string spanId, KernelVector3 direction, KernelVector3 surfaceCenter,
            int boundaryLoopIndex, int boundaryVertexCount)
        {
            SpanId = spanId;
            Direction = direction;
            SurfaceCenter = surfaceCenter;
            BoundaryLoopIndex = boundaryLoopIndex;
            BoundaryVertexCount = boundaryVertexCount;
        }
    }

    /// <summary>
    /// A manifold sphere-like junction surface with one disjoint open boundary loop per incident span.
    /// It is a connector patch, not a closed solid; each exposed loop is intended to be stitched to
    /// the matching open span sweep with SkeletonCollarStitcher.
    /// </summary>
    public sealed class SkeletonMultiwayJunctionPatch
    {
        private readonly SkeletonJunctionPort[] ports;
        public HalfEdgeMesh Mesh { get; private set; }
        public IReadOnlyList<SkeletonJunctionPort> Ports { get { return Array.AsReadOnly(ports); } }
        internal SkeletonMultiwayJunctionPatch(HalfEdgeMesh mesh, SkeletonJunctionPort[] ports)
        { Mesh = mesh; this.ports = ports; }
    }

    /// <summary>
    /// Creates a multi-port junction patch by removing disjoint vertex stars from a triangulated UV sphere.
    /// Every cut is selected at a six-valent interior vertex, yielding a six-edge boundary loop that can
    /// be matched deterministically to the six-corner skeleton profile without resampling or welding hacks.
    /// </summary>
    public static class SkeletonMultiwayJunctionPatchBuilder
    {
        private sealed class PortRequest
        {
            public string SpanId;
            public KernelVector3 Direction;
        }

        public static bool TryBuild(ShipSkeletonGraph graph, string junctionId,
            out SkeletonMultiwayJunctionPatch patch, out string error,
            float radius = 1.25f, int longitudeSegments = 64, int latitudeSegments = 32)
        {
            patch = null;
            error = string.Empty;
            if (graph == null) { error = "Skeleton graph is null."; return false; }
            if (string.IsNullOrWhiteSpace(junctionId)) { error = "Junction ID is required."; return false; }
            SkeletonJunction junction;
            if (!graph.Junctions.TryGetValue(junctionId, out junction))
            { error = "Junction '" + junctionId + "' does not exist."; return false; }
            if (junction.Kind != JunctionKind.Branch)
            { error = "Multiway patches can only be built for Branch junctions."; return false; }
            if (!IsFinite(radius) || radius <= 0.05f)
            { error = "Junction patch radius must be finite and greater than 0.05."; return false; }
            if (longitudeSegments < 24 || longitudeSegments > 128 || longitudeSegments % 4 != 0 ||
                latitudeSegments < 12 || latitudeSegments > 64)
            { error = "Junction patch tessellation is outside the supported range."; return false; }

            KernelVector3 junctionCenter;
            List<PortRequest> requests;
            if (!TryCollectPorts(graph, junctionId, out junctionCenter, out requests, out error)) return false;

            try
            {
                List<KernelVector3> spherePositions;
                List<int[]> sphereFaces;
                BuildUvSphere(junctionCenter, radius, longitudeSegments, latitudeSegments,
                    out spherePositions, out sphereFaces);

                List<HashSet<int>> neighbours;
                List<List<int>> incidentFaces;
                BuildVertexAdjacency(spherePositions.Count, sphereFaces, out neighbours, out incidentFaces);
                List<int> candidates = new List<int>();
                for (int vertex = 1; vertex < spherePositions.Count - 1; vertex++)
                    if (neighbours[vertex].Count == 6 && incidentFaces[vertex].Count == 6)
                        candidates.Add(vertex);

                var selectedCenters = new HashSet<int>();
                var occupied = new HashSet<int>();
                var selected = new List<int>(requests.Count);
                for (int p = 0; p < requests.Count; p++)
                {
                    int bestVertex = -1;
                    float bestDot = -2f;
                    for (int c = 0; c < candidates.Count; c++)
                    {
                        int candidate = candidates[c];
                        if (occupied.Contains(candidate)) continue;
                        bool overlaps = false;
                        foreach (int neighbour in neighbours[candidate])
                        {
                            if (occupied.Contains(neighbour)) { overlaps = true; break; }
                        }
                        if (overlaps) continue;
                        KernelVector3 radial = (spherePositions[candidate] - junctionCenter).Normalized;
                        float alignment = KernelVector3.Dot(radial, requests[p].Direction);
                        if (alignment > bestDot)
                        { bestDot = alignment; bestVertex = candidate; }
                    }
                    if (bestVertex < 0)
                    {
                        error = "Could not allocate a disjoint six-valent port site for span '" + requests[p].SpanId + "'. Increase sphere tessellation or revise branch directions.";
                        return false;
                    }
                    if (bestDot < 0.90f)
                    {
                        error = "Best port site for span '" + requests[p].SpanId + "' deviates too far from its span direction (dot=" + bestDot + ").";
                        return false;
                    }
                    selected.Add(bestVertex);
                    selectedCenters.Add(bestVertex);
                    occupied.Add(bestVertex);
                    foreach (int neighbour in neighbours[bestVertex]) occupied.Add(neighbour);
                }

                // Remove only the six faces incident to each selected center vertex. Their six neighbours
                // become a clean, disjoint boundary loop; no source face is split or silently discarded twice.
                List<int[]> remainingFaces = new List<int[]>(sphereFaces.Count - selected.Count * 6);
                for (int f = 0; f < sphereFaces.Count; f++)
                {
                    int[] face = sphereFaces[f];
                    if (selectedCenters.Contains(face[0]) || selectedCenters.Contains(face[1]) || selectedCenters.Contains(face[2]))
                        continue;
                    remainingFaces.Add(face);
                }

                HalfEdgeMesh mesh;
                if (!TryBuildCompacted(spherePositions, remainingFaces, out mesh, out error))
                    return false;

                TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(mesh, false);
                if (!validation.IsValid)
                { error = "Multiway junction patch failed half-edge validation: " + validation.ToSummary(); return false; }

                // Validate the untouched geodesic patch before it is exposed to any assembly
                // operation. The patch is formed by removing disjoint vertex stars from a convex
                // UV sphere, so it must already be non-self-intersecting at this stage.
                TriangleMeshIntersectionReport patchIntersection = TriangleMeshIntersectionValidator.Validate(mesh);
                if (!patchIntersection.IsValid)
                {
                    error = "Multiway junction source patch contains triangle-level self-intersections: " +
                        patchIntersection.ToSummary();
                    return false;
                }

                List<BoundaryLoop> loops = mesh.GetBoundaryLoops(out error);
                if (loops == null) return false;
                if (loops.Count != requests.Count)
                {
                    error = "Junction patch produced " + loops.Count + " boundary loops for " + requests.Count + " incident spans.";
                    return false;
                }

                bool[] loopUsed = new bool[loops.Count];
                SkeletonJunctionPort[] ports = new SkeletonJunctionPort[requests.Count];
                for (int p = 0; p < requests.Count; p++)
                {
                    KernelVector3 expectedCenter = spherePositions[selected[p]];
                    int bestLoop = -1;
                    float bestDistance = float.PositiveInfinity;
                    for (int l = 0; l < loops.Count; l++)
                    {
                        if (loopUsed[l]) continue;
                        KernelVector3 centroid = LoopCentroid(mesh, loops[l]);
                        float distance = (centroid - expectedCenter).SqrMagnitude;
                        if (distance < bestDistance) { bestDistance = distance; bestLoop = l; }
                    }
                    if (bestLoop < 0 || loops[bestLoop].VertexIds.Count != 6)
                    {
                        error = "Could not map a six-vertex boundary loop to span '" + requests[p].SpanId + "'.";
                        return false;
                    }
                    loopUsed[bestLoop] = true;
                    ports[p] = new SkeletonJunctionPort(requests[p].SpanId, requests[p].Direction,
                        expectedCenter, bestLoop, loops[bestLoop].VertexIds.Count);
                }

                int expectedBoundaryEdges = requests.Count * 6;
                if (validation.BoundaryEdgeCount != expectedBoundaryEdges)
                {
                    error = "Junction patch boundary edge count mismatch. Expected " + expectedBoundaryEdges + ", got " + validation.BoundaryEdgeCount + ".";
                    return false;
                }
                patch = new SkeletonMultiwayJunctionPatch(mesh, ports);
                return true;
            }
            catch (Exception exception)
            {
                patch = null;
                error = "Multiway junction patch generation failed: " + exception.Message;
                return false;
            }
        }

        private static bool TryCollectPorts(ShipSkeletonGraph graph, string junctionId,
            out KernelVector3 center, out List<PortRequest> ports, out string error)
        {
            center = KernelVector3.Zero;
            ports = new List<PortRequest>();
            error = string.Empty;
            bool hasCenter = false;
            foreach (SkeletonSpan span in graph.Spans.Values)
            {
                bool from = span.FromJunctionId == junctionId;
                bool to = span.ToJunctionId == junctionId;
                if (!from && !to) continue;
                Vector3d endpoint = from ? span.Spine[0] : span.Spine[span.Spine.Count - 1];
                Vector3d adjacent = from ? span.Spine[1] : span.Spine[span.Spine.Count - 2];
                KernelVector3 p = new KernelVector3((float)endpoint.X, (float)endpoint.Y, (float)endpoint.Z);
                if (!hasCenter) { center = p; hasCenter = true; }
                else if ((center - p).SqrMagnitude > 1e-8f)
                { error = "Incident span endpoints do not share one junction position."; return false; }
                KernelVector3 next = new KernelVector3((float)adjacent.X, (float)adjacent.Y, (float)adjacent.Z);
                KernelVector3 direction = (next - p).Normalized;
                if (direction.SqrMagnitude < 0.999f)
                { error = "Span '" + span.Id + "' has a degenerate tangent at junction '" + junctionId + "'."; return false; }
                ports.Add(new PortRequest { SpanId = span.Id, Direction = direction });
            }
            ports.Sort((a, b) => string.CompareOrdinal(a.SpanId, b.SpanId));
            if (!hasCenter || ports.Count < 3)
            { error = "A Branch junction requires at least three valid incident spans."; return false; }
            return true;
        }

        private static void BuildUvSphere(KernelVector3 center, float radius, int longitudeSegments,
            int latitudeSegments, out List<KernelVector3> positions, out List<int[]> faces)
        {
            positions = new List<KernelVector3>(2 + (latitudeSegments - 1) * longitudeSegments);
            faces = new List<int[]>(longitudeSegments * (2 * latitudeSegments - 2));
            positions.Add(new KernelVector3(center.X, center.Y + radius, center.Z));
            for (int latitude = 1; latitude < latitudeSegments; latitude++)
            {
                double theta = Math.PI * latitude / latitudeSegments;
                for (int longitude = 0; longitude < longitudeSegments; longitude++)
                {
                    double phi = 2.0 * Math.PI * longitude / longitudeSegments;
                    float x = center.X + (float)(Math.Sin(phi) * Math.Sin(theta)) * radius;
                    float y = center.Y + (float)Math.Cos(theta) * radius;
                    float z = center.Z + (float)(Math.Cos(phi) * Math.Sin(theta)) * radius;
                    positions.Add(new KernelVector3(x, y, z));
                }
            }
            int southPole = positions.Count;
            positions.Add(new KernelVector3(center.X, center.Y - radius, center.Z));

            int firstRing = 1;
            for (int longitude = 0; longitude < longitudeSegments; longitude++)
            {
                int next = (longitude + 1) % longitudeSegments;
                faces.Add(new[] { 0, firstRing + longitude, firstRing + next });
            }
            int lastRing = 1 + (latitudeSegments - 2) * longitudeSegments;
            for (int latitude = 0; latitude < latitudeSegments - 2; latitude++)
            {
                int upper = 1 + latitude * longitudeSegments;
                int lower = upper + longitudeSegments;
                for (int longitude = 0; longitude < longitudeSegments; longitude++)
                {
                    int next = (longitude + 1) % longitudeSegments;
                    int a = upper + longitude;
                    int b = lower + longitude;
                    int c = lower + next;
                    int d = upper + next;
                    faces.Add(new[] { a, b, c });
                    faces.Add(new[] { a, c, d });
                }
            }
            for (int longitude = 0; longitude < longitudeSegments; longitude++)
            {
                int next = (longitude + 1) % longitudeSegments;
                faces.Add(new[] { lastRing + longitude, southPole, lastRing + next });
            }
        }

        private static void BuildVertexAdjacency(int vertexCount, IList<int[]> faces,
            out List<HashSet<int>> neighbours, out List<List<int>> incidentFaces)
        {
            neighbours = new List<HashSet<int>>(vertexCount);
            incidentFaces = new List<List<int>>(vertexCount);
            for (int i = 0; i < vertexCount; i++)
            { neighbours.Add(new HashSet<int>()); incidentFaces.Add(new List<int>()); }
            for (int f = 0; f < faces.Count; f++)
            {
                int[] face = faces[f];
                for (int c = 0; c < face.Length; c++)
                {
                    int vertex = face[c];
                    neighbours[vertex].Add(face[(c + 1) % face.Length]);
                    neighbours[vertex].Add(face[(c + face.Length - 1) % face.Length]);
                    incidentFaces[vertex].Add(f);
                }
            }
        }

        private static bool TryBuildCompacted(IList<KernelVector3> sourcePositions, IList<int[]> sourceFaces,
            out HalfEdgeMesh mesh, out string error)
        {
            mesh = null;
            error = string.Empty;
            int[] remap = new int[sourcePositions.Count];
            for (int i = 0; i < remap.Length; i++) remap[i] = -1;
            var positions = new List<KernelVector3>();
            var faces = new List<HalfEdgeFaceInput>(sourceFaces.Count);
            for (int f = 0; f < sourceFaces.Count; f++)
            {
                int[] source = sourceFaces[f];
                int[] mapped = new int[source.Length];
                for (int c = 0; c < source.Length; c++)
                {
                    int sourceIndex = source[c];
                    if (remap[sourceIndex] < 0)
                    { remap[sourceIndex] = positions.Count; positions.Add(sourcePositions[sourceIndex]); }
                    mapped[c] = remap[sourceIndex];
                }
                faces.Add(new HalfEdgeFaceInput(mapped, 0, 0, 1));
            }
            if (!HalfEdgeMeshBuilder.TryBuild(positions, faces, out mesh,
                out TopologyValidationReport report, out error))
            { mesh = null; error = "Half-edge patch construction failed: " + error; return false; }
            if (report == null || !report.IsValid)
            { mesh = null; error = "Half-edge patch construction returned invalid topology: " + (report == null ? "missing report" : report.ToSummary()); return false; }
            return true;
        }

        private static KernelVector3 LoopCentroid(HalfEdgeMesh mesh, BoundaryLoop loop)
        {
            KernelVector3 sum = KernelVector3.Zero;
            for (int i = 0; i < loop.VertexIds.Count; i++)
            {
                KernelVector3 p;
                if (!mesh.TryGetVertexPosition(loop.VertexIds[i], out p))
                    throw new InvalidOperationException("Boundary loop references a missing vertex.");
                sum += p;
            }
            return sum / loop.VertexIds.Count;
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
