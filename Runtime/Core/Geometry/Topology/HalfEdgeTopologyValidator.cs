using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public sealed class TopologyValidationReport
    {
        private readonly List<string> errors = new List<string>();
        private readonly List<string> warnings = new List<string>();
        public IReadOnlyList<string> Errors { get { return errors.AsReadOnly(); } }
        public IReadOnlyList<string> Warnings { get { return warnings.AsReadOnly(); } }
        public bool IsValid { get { return errors.Count == 0; } }
        public int ErrorCount { get { return errors.Count; } }
        public int WarningCount { get { return warnings.Count; } }
        /// <summary>Number of undirected mesh edges adjacent to an explicit exterior half-edge.</summary>
        public int BoundaryEdgeCount { get; private set; }
        internal void SetBoundaryEdgeCount(int count) { BoundaryEdgeCount = Math.Max(0, count); }
        internal void AddError(string message) { errors.Add(message ?? "Unknown topology error."); }
        internal void AddWarning(string message) { warnings.Add(message ?? "Unknown topology warning."); }
        public string ToSummary()
        {
            if (IsValid) return "Topology valid; warnings=" + warnings.Count + ".";
            return "Topology invalid; errors=" + errors.Count + ": " + string.Join(" | ", errors.ToArray());
        }
    }

    /// <summary>
    /// Validates a two-sided half-edge structure. Every half-edge must have a valid reciprocal Twin;
    /// open boundaries are represented by exterior half-edges with Face == -1 and linked Next/Previous loops.
    /// </summary>
    public static class HalfEdgeTopologyValidator
    {
        public static TopologyValidationReport Validate(HalfEdgeMesh mesh, bool requireClosed = false)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            try
            {
                TopologyTolerancePolicy tolerance = TopologyTolerancePolicy.FromMesh(mesh);
                return Validate(mesh, requireClosed, tolerance.MinimumEdgeLength, tolerance.MinimumFaceArea);
            }
            catch (Exception exception)
            {
                TopologyValidationReport invalid = new TopologyValidationReport();
                invalid.AddError("Cannot derive scale-aware topology tolerances: " + exception.Message);
                return invalid;
            }
        }

        public static TopologyValidationReport Validate(HalfEdgeMesh mesh, bool requireClosed, float minimumEdgeLength)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            TopologyTolerancePolicy tolerance = TopologyTolerancePolicy.FromMesh(mesh);
            return Validate(mesh, requireClosed, minimumEdgeLength, tolerance.MinimumFaceArea);
        }

        public static TopologyValidationReport Validate(HalfEdgeMesh mesh, bool requireClosed,
            float minimumEdgeLength, float minimumFaceArea)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (!IsFinite(minimumEdgeLength) || minimumEdgeLength <= 0f)
                throw new ArgumentOutOfRangeException(nameof(minimumEdgeLength));
            if (!IsFinite(minimumFaceArea) || minimumFaceArea <= 0f)
                throw new ArgumentOutOfRangeException(nameof(minimumFaceArea));

            TopologyValidationReport report = new TopologyValidationReport();
            KernelBounds3 modelBounds = default(KernelBounds3);
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                KernelVector3 position = mesh.GetVertex(i).Position;
                if (position.IsFinite)
                    modelBounds = modelBounds.IsValid ? modelBounds.Encapsulate(position) : new KernelBounds3(position, position);
            }
            float modelPlanarityTolerance = 1e-10f;
            if (modelBounds.IsValid && modelBounds.DiagonalLength > 1e-20f)
                modelPlanarityTolerance = TopologyTolerancePolicy.FromBounds(modelBounds).Planarity;
            else
                report.AddError("Topology bounds are degenerate; scale-aware face validation is unavailable.");

            HashSet<TopologyId> ids = new HashSet<TopologyId>();
            int[] boundaryOutgoing = new int[mesh.VertexCount];
            int[] boundaryIncoming = new int[mesh.VertexCount];

            for (int i = 0; i < mesh.VertexCount; i++)
            {
                HalfEdgeVertexData vertex = mesh.GetVertex(i);
                if (!vertex.Id.IsValid || !ids.Add(vertex.Id)) report.AddError("Vertex " + i + " has an invalid or duplicate stable ID.");
                if (!vertex.Position.IsFinite) report.AddError("Vertex " + vertex.Id + " has non-finite position data.");
                if (vertex.OutgoingHalfEdge < 0 || vertex.OutgoingHalfEdge >= mesh.HalfEdgeCount)
                    report.AddError("Vertex " + vertex.Id + " has no valid outgoing half-edge.");
                else if (mesh.GetHalfEdge(vertex.OutgoingHalfEdge).OriginVertex != i)
                    report.AddError("Vertex " + vertex.Id + " outgoing half-edge has a different origin.");
            }

            int boundaryEdgeCount = 0;

            // Validate polygon face loops, which are the authoritative editable n-gons.
            for (int i = 0; i < mesh.FaceCount; i++)
            {
                HalfEdgeFaceData face = mesh.GetFace(i);
                if (!face.Id.IsValid || !ids.Add(face.Id)) report.AddError("Face " + i + " has an invalid or duplicate stable ID.");
                if (face.Degree < 3) { report.AddError("Face " + face.Id + " has fewer than three edges."); continue; }
                if (face.MaterialSlot < 0) report.AddError("Face " + face.Id + " has a negative material slot.");
                if (face.SmoothingGroup < 0 || face.ZoneId < 0 || face.PartRoleId < 0)
                    report.AddError("Face " + face.Id + " has a negative smoothing group, zone ID or part role ID.");
                if (face.FirstHalfEdge < 0 || face.FirstHalfEdge >= mesh.HalfEdgeCount)
                { report.AddError("Face " + face.Id + " has an invalid first half-edge."); continue; }

                int current = face.FirstHalfEdge;
                HashSet<int> local = new HashSet<int>();
                HashSet<int> localVertices = new HashSet<int>();
                KernelVector3 areaNormal = KernelVector3.Zero;
                for (int c = 0; c < face.Degree; c++)
                {
                    if (current < 0 || current >= mesh.HalfEdgeCount)
                    { report.AddError("Face " + face.Id + " leaves the half-edge buffer."); break; }
                    if (!local.Add(current))
                    { report.AddError("Face " + face.Id + " loop repeats before its declared degree."); break; }
                    HalfEdgeData h = mesh.GetHalfEdge(current);
                    if (h.Face != i || h.IsBoundary)
                        report.AddError("Face " + face.Id + " loop references a half-edge not owned by this face.");
                    if (h.OriginVertex < 0 || h.OriginVertex >= mesh.VertexCount)
                    { report.AddError("Half-edge " + h.Id + " has an invalid origin vertex."); break; }
                    if (!localVertices.Add(h.OriginVertex)) report.AddError("Face " + face.Id + " repeats a vertex in its polygon loop.");
                    if (h.Next < 0 || h.Next >= mesh.HalfEdgeCount || h.Previous < 0 || h.Previous >= mesh.HalfEdgeCount)
                    { report.AddError("Half-edge " + h.Id + " has invalid next/previous references."); break; }
                    HalfEdgeData next = mesh.GetHalfEdge(h.Next);
                    HalfEdgeData previous = mesh.GetHalfEdge(h.Previous);
                    if (next.Previous != current || previous.Next != current)
                        report.AddError("Half-edge " + h.Id + " next/previous links are not reciprocal.");
                    if (next.OriginVertex < 0 || next.OriginVertex >= mesh.VertexCount)
                    { report.AddError("Half-edge " + h.Id + " next edge has an invalid origin vertex."); break; }
                    KernelVector3 a = mesh.GetVertex(h.OriginVertex).Position;
                    KernelVector3 b = mesh.GetVertex(next.OriginVertex).Position;
                    areaNormal += new KernelVector3((a.Y - b.Y) * (a.Z + b.Z),
                        (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
                    current = h.Next;
                }
                if (local.Count != face.Degree || current != face.FirstHalfEdge)
                    report.AddError("Face " + face.Id + " loop does not close at its declared degree.");
                float doubledArea = areaNormal.Magnitude;
                if (!IsFinite(doubledArea) || doubledArea * 0.5f <= minimumFaceArea)
                {
                    report.AddError("Face " + face.Id + " has zero or near-zero area.");
                }
                else if (local.Count == face.Degree && current == face.FirstHalfEdge)
                {
                    KernelVector3 unitNormal = areaNormal / doubledArea;
                    float maxDeviation;
                    float faceScale;
                    List<KernelVector2> projected = ProjectFace(mesh, GetFaceLoopVertices(mesh, face.FirstHalfEdge, face.Degree),
                        unitNormal, out maxDeviation, out faceScale);
                    float allowedPlanarity = Math.Max(modelPlanarityTolerance, faceScale * 1e-5f);
                    if (maxDeviation > allowedPlanarity)
                        report.AddError("Face " + face.Id + " is non-planar beyond tolerance " + allowedPlanarity + ".");
                    double signedArea = SignedArea(projected);
                    float areaEpsilon = Math.Max(minimumFaceArea, Math.Max(faceScale * faceScale * 1e-10f, 1e-24f));
                    List<int> ignoredTriangles;
                    string polygonError;
                    if (!SimplePolygonTriangulator.TryTriangulate(projected, signedArea > 0.0,
                        out ignoredTriangles, out polygonError, areaEpsilon))
                        report.AddError("Face " + face.Id + " is not a valid simple polygon: " + polygonError);
                }
            }

            // Validate every directed record. Twin and Next/Previous are valid for both interior
            // and exterior half-edges; no -1 sentinel is allowed in these fields.
            for (int i = 0; i < mesh.HalfEdgeCount; i++)
            {
                HalfEdgeData h = mesh.GetHalfEdge(i);
                if (!h.Id.IsValid || !ids.Add(h.Id)) report.AddError("Half-edge " + i + " has an invalid or duplicate stable ID.");
                if (h.OriginVertex < 0 || h.OriginVertex >= mesh.VertexCount)
                { report.AddError("Half-edge " + h.Id + " has invalid origin vertex."); continue; }
                if (h.Face < -1 || h.Face >= mesh.FaceCount) report.AddError("Half-edge " + h.Id + " has invalid face index " + h.Face + ".");
                if (h.Edge < 0 || h.Edge >= mesh.EdgeCount) report.AddError("Half-edge " + h.Id + " has invalid edge index.");
                if (h.Next < 0 || h.Next >= mesh.HalfEdgeCount || h.Previous < 0 || h.Previous >= mesh.HalfEdgeCount)
                    report.AddError("Half-edge " + h.Id + " has invalid next/previous index.");
                else
                {
                    if (mesh.GetHalfEdge(h.Next).Previous != i || mesh.GetHalfEdge(h.Previous).Next != i)
                        report.AddError("Half-edge " + h.Id + " violates next/prev reciprocal invariant.");
                    if (mesh.GetHalfEdge(h.Next).OriginVertex < 0 || mesh.GetHalfEdge(h.Next).OriginVertex >= mesh.VertexCount)
                        report.AddError("Half-edge " + h.Id + " has an invalid destination vertex.");
                    if (h.IsBoundary)
                    {
                        if (!mesh.GetHalfEdge(h.Next).IsBoundary || !mesh.GetHalfEdge(h.Previous).IsBoundary)
                            report.AddError("Boundary half-edge " + h.Id + " is not linked exclusively to the same boundary loop.");
                        boundaryOutgoing[h.OriginVertex]++;
                        int destination = mesh.GetHalfEdge(h.Next).OriginVertex;
                        if (destination >= 0 && destination < mesh.VertexCount) boundaryIncoming[destination]++;
                    }
                }

                if (h.Twin < 0 || h.Twin >= mesh.HalfEdgeCount)
                {
                    report.AddError("Half-edge " + h.Id + " has no valid Twin; explicit boundary twins are required.");
                }
                else
                {
                    if (h.Twin == i) report.AddError("Half-edge " + h.Id + " cannot be its own Twin.");
                    HalfEdgeData twin = mesh.GetHalfEdge(h.Twin);
                    if (twin.Twin != i) report.AddError("Half-edge " + h.Id + " Twin relationship is not reciprocal.");
                    if (twin.Edge != h.Edge) report.AddError("Half-edge " + h.Id + " and its Twin reference different edges.");
                    if (h.Next >= 0 && h.Next < mesh.HalfEdgeCount && twin.Next >= 0 && twin.Next < mesh.HalfEdgeCount)
                    {
                        int destination = mesh.GetHalfEdge(h.Next).OriginVertex;
                        int twinDestination = mesh.GetHalfEdge(twin.Next).OriginVertex;
                        if (h.OriginVertex != twinDestination || destination != twin.OriginVertex)
                            report.AddError("Half-edge " + h.Id + " Twin endpoints do not oppose one another.");
                    }
                    if (h.IsBoundary && twin.Face < 0)
                        report.AddError("Boundary half-edge " + h.Id + " must have an interior face half-edge as its Twin.");
                    if (!h.IsBoundary && twin.Face == h.Face)
                        report.AddError("Interior half-edge " + h.Id + " cannot have a Twin belonging to the same face.");
                }
            }

            for (int v = 0; v < mesh.VertexCount; v++)
            {
                if (boundaryOutgoing[v] > 1 || boundaryIncoming[v] > 1)
                    report.AddError("Boundary vertex " + mesh.GetVertex(v).Id + " has more than one incoming or outgoing boundary half-edge.");
                if ((boundaryOutgoing[v] == 0) != (boundaryIncoming[v] == 0))
                    report.AddError("Boundary vertex " + mesh.GetVertex(v).Id + " has an unbalanced boundary fan.");
            }

            for (int i = 0; i < mesh.EdgeCount; i++)
            {
                HalfEdgeEdgeData edge = mesh.GetEdge(i);
                if (!edge.Id.IsValid || !ids.Add(edge.Id)) report.AddError("Edge " + i + " has an invalid or duplicate stable ID.");
                if (edge.HalfEdgeA < 0 || edge.HalfEdgeA >= mesh.HalfEdgeCount ||
                    edge.HalfEdgeB < 0 || edge.HalfEdgeB >= mesh.HalfEdgeCount)
                { report.AddError("Edge " + edge.Id + " must reference two valid half-edges."); continue; }
                if (edge.HalfEdgeA == edge.HalfEdgeB) report.AddError("Edge " + edge.Id + " cannot reference the same half-edge twice.");
                HalfEdgeData a = mesh.GetHalfEdge(edge.HalfEdgeA);
                HalfEdgeData b = mesh.GetHalfEdge(edge.HalfEdgeB);
                if (a.Edge != i || b.Edge != i || a.Twin != edge.HalfEdgeB || b.Twin != edge.HalfEdgeA)
                    report.AddError("Edge " + edge.Id + " does not own a reciprocal half-edge pair.");
                bool actualBoundary = a.IsBoundary != b.IsBoundary;
                if (edge.IsBoundary) boundaryEdgeCount++;
                if (edge.IsBoundary != actualBoundary)
                    report.AddError("Edge " + edge.Id + " boundary flag does not match its half-edge faces.");
                if (a.IsBoundary && b.IsBoundary)
                    report.AddError("Edge " + edge.Id + " cannot have two exterior half-edges.");
                if (requireClosed && edge.IsBoundary)
                    report.AddError("Closed topology contains boundary edge " + edge.Id + ".");
                if (!IsFinite(edge.CreaseWeight) || edge.CreaseWeight < 0f || edge.CreaseWeight > 1f)
                    report.AddError("Edge " + edge.Id + " crease weight must be in [0,1].");

                if (a.OriginVertex >= 0 && a.OriginVertex < mesh.VertexCount &&
                    a.Next >= 0 && a.Next < mesh.HalfEdgeCount)
                {
                    int destination = mesh.GetHalfEdge(a.Next).OriginVertex;
                    if (destination >= 0 && destination < mesh.VertexCount)
                    {
                        KernelVector3 p0 = mesh.GetVertex(a.OriginVertex).Position;
                        KernelVector3 p1 = mesh.GetVertex(destination).Position;
                        if ((p1 - p0).Magnitude < minimumEdgeLength)
                            report.AddError("Edge " + edge.Id + " is shorter than the minimum edge length.");
                    }
                }
            }

            // A manifold vertex must have one connected incident-face fan (no bow-tie vertices).
            List<HashSet<int>> incidentFaces = new List<HashSet<int>>(mesh.VertexCount);
            List<Dictionary<int, HashSet<int>>> faceAdjacency = new List<Dictionary<int, HashSet<int>>>(mesh.VertexCount);
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                incidentFaces.Add(new HashSet<int>());
                faceAdjacency.Add(new Dictionary<int, HashSet<int>>());
            }
            for (int i = 0; i < mesh.FaceCount; i++)
            {
                int[] loop = mesh.GetFaceVertexIndices(i);
                for (int c = 0; c < loop.Length; c++)
                    if (loop[c] >= 0 && loop[c] < mesh.VertexCount) incidentFaces[loop[c]].Add(i);
            }
            for (int i = 0; i < mesh.EdgeCount; i++)
            {
                HalfEdgeEdgeData edge = mesh.GetEdge(i);
                if (edge.IsBoundary || edge.HalfEdgeA < 0 || edge.HalfEdgeA >= mesh.HalfEdgeCount ||
                    edge.HalfEdgeB < 0 || edge.HalfEdgeB >= mesh.HalfEdgeCount) continue;
                HalfEdgeData a = mesh.GetHalfEdge(edge.HalfEdgeA);
                HalfEdgeData b = mesh.GetHalfEdge(edge.HalfEdgeB);
                if (a.Face < 0 || a.Face >= mesh.FaceCount || b.Face < 0 || b.Face >= mesh.FaceCount ||
                    a.Next < 0 || a.Next >= mesh.HalfEdgeCount) continue;
                int[] endpoints = { a.OriginVertex, mesh.GetHalfEdge(a.Next).OriginVertex };
                for (int e = 0; e < endpoints.Length; e++)
                {
                    int vertexIndex = endpoints[e];
                    if (vertexIndex < 0 || vertexIndex >= mesh.VertexCount) continue;
                    Dictionary<int, HashSet<int>> adjacency = faceAdjacency[vertexIndex];
                    HashSet<int> from;
                    if (!adjacency.TryGetValue(a.Face, out from)) { from = new HashSet<int>(); adjacency.Add(a.Face, from); }
                    from.Add(b.Face);
                    HashSet<int> to;
                    if (!adjacency.TryGetValue(b.Face, out to)) { to = new HashSet<int>(); adjacency.Add(b.Face, to); }
                    to.Add(a.Face);
                }
            }
            for (int vertexIndex = 0; vertexIndex < mesh.VertexCount; vertexIndex++)
            {
                HashSet<int> incident = incidentFaces[vertexIndex];
                if (incident.Count == 0)
                {
                    report.AddError("Vertex " + mesh.GetVertex(vertexIndex).Id + " is not used by any face.");
                    continue;
                }
                if (incident.Count <= 1) continue;
                HashSet<int> visitedFaces = new HashSet<int>();
                Queue<int> queue = new Queue<int>();
                int firstFace = -1;
                foreach (int face in incident) { firstFace = face; break; }
                queue.Enqueue(firstFace);
                visitedFaces.Add(firstFace);
                while (queue.Count > 0)
                {
                    int face = queue.Dequeue();
                    HashSet<int> neighbors;
                    if (!faceAdjacency[vertexIndex].TryGetValue(face, out neighbors)) continue;
                    foreach (int neighbor in neighbors)
                        if (incident.Contains(neighbor) && visitedFaces.Add(neighbor)) queue.Enqueue(neighbor);
                }
                if (visitedFaces.Count != incident.Count)
                    report.AddError("Vertex " + mesh.GetVertex(vertexIndex).Id + " has a disconnected face fan (bow-tie/non-manifold vertex).");
            }

            report.SetBoundaryEdgeCount(boundaryEdgeCount);
            List<BoundaryLoop> loops = mesh.GetBoundaryLoops(out string boundaryError);
            if (!string.IsNullOrEmpty(boundaryError)) report.AddError(boundaryError);
            if (requireClosed && loops.Count != 0) report.AddError("Closed topology has " + loops.Count + " boundary loop(s).");
            ValidateClosedComponentOrientation(mesh, requireClosed, modelBounds, report);
            return report;
        }

        private static void ValidateClosedComponentOrientation(HalfEdgeMesh mesh, bool requireClosed,
            KernelBounds3 bounds, TopologyValidationReport report)
        {
            // Do not dereference potentially invalid links after a prior structural error.
            if (report.ErrorCount > 0) return;
            bool[] visited = new bool[mesh.FaceCount];
            double volumeEpsilon = Math.Max(Math.Pow(Math.Max(bounds.DiagonalLength, 1e-9f), 3.0) * 1e-12, 1e-24);
            for (int seed = 0; seed < mesh.FaceCount; seed++)
            {
                if (visited[seed]) continue;
                Queue<int> queue = new Queue<int>();
                List<int> component = new List<int>();
                visited[seed] = true; queue.Enqueue(seed); bool closed = true;
                while (queue.Count > 0)
                {
                    int faceIndex = queue.Dequeue(); component.Add(faceIndex);
                    HalfEdgeFaceData face = mesh.GetFace(faceIndex); int hIndex = face.FirstHalfEdge;
                    for (int c = 0; c < face.Degree; c++)
                    {
                        HalfEdgeData h = mesh.GetHalfEdge(hIndex); HalfEdgeEdgeData edge = mesh.GetEdge(h.Edge);
                        if (edge.IsBoundary) { closed = false; }
                        else
                        {
                            int neighbor = mesh.GetHalfEdge(h.Twin).Face;
                            if (neighbor >= 0 && !visited[neighbor]) { visited[neighbor] = true; queue.Enqueue(neighbor); }
                        }
                        hIndex = h.Next;
                    }
                }
                if (!closed)
                {
                    if (requireClosed) report.AddError("Closed topology validation encountered an open face component beginning at " + mesh.GetFace(seed).Id + ".");
                    continue;
                }

                double signedVolume = 0.0;
                KernelVector3 reference = mesh.GetVertex(mesh.GetFace(component[0]).FirstHalfEdge >= 0
                    ? mesh.GetHalfEdge(mesh.GetFace(component[0]).FirstHalfEdge).OriginVertex : 0).Position;
                for (int i = 0; i < component.Count; i++)
                {
                    int[] loop = mesh.GetFaceVertexIndices(component[i]);
                    KernelVector3 a = mesh.GetVertex(loop[0]).Position - reference;
                    for (int c = 1; c + 1 < loop.Length; c++)
                    {
                        KernelVector3 b = mesh.GetVertex(loop[c]).Position - reference;
                        KernelVector3 d = mesh.GetVertex(loop[c + 1]).Position - reference;
                        signedVolume += KernelVector3.Dot(a, KernelVector3.Cross(b, d)) / 6.0;
                    }
                }
                if (Math.Abs(signedVolume) <= volumeEpsilon)
                {
                    string message = "Closed component beginning at face " + mesh.GetFace(seed).Id + " has near-zero signed volume; outward orientation cannot be established.";
                    if (requireClosed) report.AddError(message); else report.AddWarning(message);
                }
                else if (signedVolume < 0.0)
                {
                    string message = "Closed component beginning at face " + mesh.GetFace(seed).Id + " is globally oriented inward (signed volume=" + signedVolume.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ").";
                    if (requireClosed) report.AddError(message); else report.AddWarning(message);
                }
            }
        }

        private static int[] GetFaceLoopVertices(HalfEdgeMesh mesh, int firstHalfEdge, int degree)
        {
            int[] result = new int[degree];
            int current = firstHalfEdge;
            for (int i = 0; i < degree; i++)
            {
                result[i] = mesh.GetHalfEdge(current).OriginVertex;
                current = mesh.GetHalfEdge(current).Next;
            }
            return result;
        }

        private static List<KernelVector2> ProjectFace(HalfEdgeMesh mesh, int[] loop, KernelVector3 normal,
            out float maxDeviation, out float faceScale)
        {
            List<KernelVector2> projected = new List<KernelVector2>(loop.Length);
            KernelVector3 origin = mesh.GetVertex(loop[0]).Position;
            KernelVector3 absolute = KernelVector3.Abs(normal);
            int dropAxis = absolute.X >= absolute.Y && absolute.X >= absolute.Z ? 0 :
                (absolute.Y >= absolute.Z ? 1 : 2);
            maxDeviation = 0f;
            faceScale = 0f;
            for (int i = 0; i < loop.Length; i++)
            {
                KernelVector3 point = mesh.GetVertex(loop[i]).Position;
                maxDeviation = Math.Max(maxDeviation, Math.Abs(KernelVector3.Dot(point - origin, normal)));
                KernelVector3 next = mesh.GetVertex(loop[(i + 1) % loop.Length]).Position;
                faceScale = Math.Max(faceScale, (next - point).Magnitude);
                if (dropAxis == 0) projected.Add(new KernelVector2(point.Y, point.Z));
                else if (dropAxis == 1) projected.Add(new KernelVector2(point.Z, point.X));
                else projected.Add(new KernelVector2(point.X, point.Y));
            }
            return projected;
        }

        private static double SignedArea(IReadOnlyList<KernelVector2> points)
        {
            double area = 0.0;
            for (int i = 0; i < points.Count; i++)
            {
                KernelVector2 a = points[i];
                KernelVector2 b = points[(i + 1) % points.Count];
                area += (double)a.X * b.Y - (double)b.X * a.Y;
            }
            return area * 0.5;
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
