using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// Expected topological signature supplied by the authoritative B-Rep document.
    /// Arrays are unordered multisets of connected-shell genus and orientation (+1 outer, -1 cavity).
    /// Without this contract, structural validity can be established but conformance to the intended
    /// B-Rep cannot be certified, so the report remains UNKNOWN.
    /// </summary>
    public sealed class MeshTopologyExpectation
    {
        private readonly int[] genera;
        private readonly int[] shellOrientations;
        public IReadOnlyList<int> Genera { get { return Array.AsReadOnly(genera); } }
        public IReadOnlyList<int> ShellOrientations { get { return Array.AsReadOnly(shellOrientations); } }

        public MeshTopologyExpectation(IList<int> expectedGenera, IList<int> expectedShellOrientations)
        {
            if (expectedGenera == null) throw new ArgumentNullException(nameof(expectedGenera));
            if (expectedShellOrientations == null) throw new ArgumentNullException(nameof(expectedShellOrientations));
            if (expectedGenera.Count != expectedShellOrientations.Count)
                throw new ArgumentException("Expected genus and shell-orientation arrays must have the same component count.");
            genera = new int[expectedGenera.Count];
            shellOrientations = new int[expectedShellOrientations.Count];
            for (int i = 0; i < genera.Length; i++)
            {
                if (expectedGenera[i] < 0) throw new ArgumentOutOfRangeException(nameof(expectedGenera));
                if (expectedShellOrientations[i] != -1 && expectedShellOrientations[i] != 1)
                    throw new ArgumentOutOfRangeException(nameof(expectedShellOrientations), "Shell orientation must be +1 (outer) or -1 (cavity).");
                genera[i] = expectedGenera[i];
                shellOrientations[i] = expectedShellOrientations[i];
            }
        }
    }

    /// <summary>
    /// Topological signature of the boundary of a regular neighborhood of a connected graph.
    /// A connected graph thickened to balls at vertices and tubes at edges has one closed shell
    /// with genus equal to its cycle rank beta_1 = E - V + 1. The caller must establish graph
    /// connectivity and the one-ball/one-tube construction contract independently.
    /// </summary>
    public static class RegularNeighborhoodTopology
    {
        public static MeshTopologyExpectation ForConnectedGraph(int vertexCount, int edgeCount)
        {
            if (vertexCount < 1) throw new ArgumentOutOfRangeException(nameof(vertexCount));
            if (edgeCount < vertexCount - 1)
                throw new ArgumentOutOfRangeException(nameof(edgeCount),
                    "A connected graph must contain at least V-1 edges.");
            int genus = checked(edgeCount - vertexCount + 1);
            return new MeshTopologyExpectation(new[] { genus }, new[] { 1 });
        }
    }

    public sealed class MeshShellTopologySignature
    {
        public int ComponentIndex { get; internal set; }
        public int VertexCount { get; internal set; }
        public int EdgeCount { get; internal set; }
        public int FaceCount { get; internal set; }
        public long EulerCharacteristic { get; internal set; }
        public int Genus { get; internal set; }
        public int OrientationSign { get; internal set; }
        /// <summary>Deterministic representative vertex for connected-shell containment checks.</summary>
        public int ControlVertexIndex { get; internal set; }
        public TopologyId ControlVertexId { get; internal set; }
        private TopologyId[] faceIds = new TopologyId[0];
        private int[] faceIndices = new int[0];
        public IReadOnlyList<TopologyId> FaceIds { get { return Array.AsReadOnly(faceIds); } }
        /// <summary>Mesh-local indices are diagnostic/cache data only; they are not shell identity.</summary>
        public IReadOnlyList<int> FaceIndices { get { return Array.AsReadOnly(faceIndices); } }
        public ExactRational SignedVolumeSix { get; internal set; }
        internal void SetFaceMembership(HalfEdgeMesh mesh, List<int> indices)
        {
            faceIndices = indices.ToArray();
            faceIds = new TopologyId[faceIndices.Length];
            for (int i = 0; i < faceIndices.Length; i++) faceIds[i] = mesh.GetFace(faceIndices[i]).Id;
            Array.Sort(faceIds);
        }
    }

    public sealed class ExactMeshTopologyReport
    {
        private readonly List<string> errors;
        private readonly List<string> diagnostics;
        private readonly List<MeshShellTopologySignature> shells;
        public CertificationStatus Status { get; private set; }
        public IReadOnlyList<string> Errors { get { return errors.AsReadOnly(); } }
        public IReadOnlyList<string> Diagnostics { get { return diagnostics.AsReadOnly(); } }
        public IReadOnlyList<MeshShellTopologySignature> Shells { get { return shells.AsReadOnly(); } }
        public string Summary { get; private set; }

        internal ExactMeshTopologyReport(CertificationStatus status, List<string> errors,
            List<string> diagnostics, List<MeshShellTopologySignature> shells)
        {
            Status = status; this.errors = errors; this.diagnostics = diagnostics; this.shells = shells;
            Summary = status + ": shells=" + shells.Count + "; errors=" + errors.Count + "; " +
                string.Join(" | ", diagnostics.ToArray()) +
                (errors.Count == 0 ? string.Empty : " | " + string.Join(" | ", errors.ToArray()));
        }
    }

    /// <summary>
    /// Exact combinatorial certificate for closed orientable 2-manifold half-edge shells.
    /// It performs no geometric tolerance tests. Coordinates enter only as exact binary32 values
    /// when computing the signed-volume orientation of each connected shell.
    /// </summary>
    public static class ExactMeshTopologyValidator
    {
        public static ExactMeshTopologyReport Validate(HalfEdgeMesh mesh, MeshTopologyExpectation expectation = null)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            var errors = new List<string>();
            var diagnostics = new List<string>();
            var shells = new List<MeshShellTopologySignature>();

            if (mesh.VertexCount == 0 || mesh.EdgeCount == 0 || mesh.FaceCount == 0 || mesh.HalfEdgeCount == 0)
                errors.Add("A certified closed shell mesh must contain vertices, edges, faces and half-edges.");

            var ids = new HashSet<ulong>();
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                HalfEdgeVertexData v = mesh.GetVertex(i);
                if (!v.Id.IsValid || !ids.Add(v.Id.Value)) errors.Add("Vertex " + i + " has invalid or duplicate stable ID.");
                if (!v.Position.IsFinite) errors.Add("Vertex " + v.Id + " has a non-finite coordinate.");
                if (v.SeamGroup < 0) errors.Add("Vertex " + v.Id + " has a negative seam group.");
            }
            for (int i = 0; i < mesh.FaceCount; i++)
            {
                HalfEdgeFaceData f = mesh.GetFace(i);
                if (!f.Id.IsValid || !ids.Add(f.Id.Value)) errors.Add("Face " + i + " has invalid or duplicate stable ID.");
            }
            for (int i = 0; i < mesh.EdgeCount; i++)
            {
                HalfEdgeEdgeData e = mesh.GetEdge(i);
                if (!e.Id.IsValid || !ids.Add(e.Id.Value)) errors.Add("Edge " + i + " has invalid or duplicate stable ID.");
            }
            for (int i = 0; i < mesh.HalfEdgeCount; i++)
            {
                HalfEdgeData h = mesh.GetHalfEdge(i);
                if (!h.Id.IsValid || !ids.Add(h.Id.Value)) errors.Add("Half-edge " + i + " has invalid or duplicate stable ID.");
            }

            var faceByVertex = new List<HashSet<int>>(mesh.VertexCount);
            for (int i = 0; i < mesh.VertexCount; i++) faceByVertex.Add(new HashSet<int>());
            bool[] halfEdgeOwned = new bool[mesh.HalfEdgeCount];
            bool hasUnresolvedFaceGeometry = false;

            for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
            {
                HalfEdgeFaceData face = mesh.GetFace(faceIndex);
                if (face.Degree < 3 || face.FirstHalfEdge < 0 || face.FirstHalfEdge >= mesh.HalfEdgeCount)
                {
                    errors.Add("Face " + face.Id + " has an invalid degree or first half-edge.");
                    continue;
                }

                int[] loop = new int[face.Degree];
                var localHE = new HashSet<int>();
                var localVertices = new HashSet<int>();
                int current = face.FirstHalfEdge;
                bool complete = true;
                for (int c = 0; c < face.Degree; c++)
                {
                    if (current < 0 || current >= mesh.HalfEdgeCount || !localHE.Add(current))
                    { errors.Add("Face " + face.Id + " half-edge loop repeats or leaves the buffer."); complete = false; break; }
                    HalfEdgeData h = mesh.GetHalfEdge(current);
                    if (h.Face != faceIndex || h.IsBoundary)
                    { errors.Add("Face " + face.Id + " references a half-edge not owned by it."); complete = false; }
                    if (halfEdgeOwned[current]) errors.Add("Half-edge " + h.Id + " is owned by more than one face loop.");
                    halfEdgeOwned[current] = true;
                    if (h.OriginVertex < 0 || h.OriginVertex >= mesh.VertexCount)
                    { errors.Add("Half-edge " + h.Id + " has an invalid origin vertex."); complete = false; break; }
                    if (!localVertices.Add(h.OriginVertex)) errors.Add("Face " + face.Id + " repeats a vertex in its boundary cycle.");
                    loop[c] = h.OriginVertex;
                    faceByVertex[h.OriginVertex].Add(faceIndex);
                    if (h.Next < 0 || h.Next >= mesh.HalfEdgeCount || h.Previous < 0 || h.Previous >= mesh.HalfEdgeCount)
                    { errors.Add("Half-edge " + h.Id + " has invalid next/previous references."); complete = false; break; }
                    HalfEdgeData next = mesh.GetHalfEdge(h.Next);
                    HalfEdgeData previous = mesh.GetHalfEdge(h.Previous);
                    if (next.Previous != current || previous.Next != current)
                        errors.Add("Half-edge " + h.Id + " has non-reciprocal next/previous links.");
                    if (h.Edge < 0 || h.Edge >= mesh.EdgeCount) errors.Add("Half-edge " + h.Id + " has an invalid edge index.");
                    current = h.Next;
                }
                if (!complete || current != face.FirstHalfEdge || localHE.Count != face.Degree)
                    errors.Add("Face " + face.Id + " loop does not close with its declared degree.");
                else
                {
                    string faceGeometryDiagnostic;
                    if (!IsExactlyPlanarAndNondegenerate(mesh, loop, out faceGeometryDiagnostic))
                    {
                        hasUnresolvedFaceGeometry = true;
                        diagnostics.Add("Face " + face.Id + ": " + faceGeometryDiagnostic);
                    }
                }
            }

            for (int vertexIndex = 0; vertexIndex < mesh.VertexCount; vertexIndex++)
            {
                HalfEdgeVertexData vertex = mesh.GetVertex(vertexIndex);
                if (vertex.OutgoingHalfEdge < 0 || vertex.OutgoingHalfEdge >= mesh.HalfEdgeCount)
                    errors.Add("Vertex " + vertex.Id + " has no valid outgoing half-edge.");
                else if (mesh.GetHalfEdge(vertex.OutgoingHalfEdge).OriginVertex != vertexIndex)
                    errors.Add("Vertex " + vertex.Id + " outgoing half-edge has a different origin.");
            }

            var vertexFaceAdjacency = new List<Dictionary<int, List<int>>>(mesh.VertexCount);
            for (int i = 0; i < mesh.VertexCount; i++) vertexFaceAdjacency.Add(new Dictionary<int, List<int>>());
            var faceAdjacency = new List<HashSet<int>>(mesh.FaceCount);
            for (int i = 0; i < mesh.FaceCount; i++) faceAdjacency.Add(new HashSet<int>());

            bool[] edgeOwnedHalfEdges = new bool[mesh.HalfEdgeCount];
            for (int edgeIndex = 0; edgeIndex < mesh.EdgeCount; edgeIndex++)
            {
                HalfEdgeEdgeData edge = mesh.GetEdge(edgeIndex);
                if (edge.IsBoundary) errors.Add("Edge " + edge.Id + " is an open boundary edge; closed shells are required.");
                if (edge.HalfEdgeA < 0 || edge.HalfEdgeA >= mesh.HalfEdgeCount ||
                    edge.HalfEdgeB < 0 || edge.HalfEdgeB >= mesh.HalfEdgeCount)
                { errors.Add("Edge " + edge.Id + " does not have exactly two valid half-edges."); continue; }

                if (edge.HalfEdgeA == edge.HalfEdgeB)
                    errors.Add("Edge " + edge.Id + " references the same half-edge twice.");
                if (edgeOwnedHalfEdges[edge.HalfEdgeA] || edgeOwnedHalfEdges[edge.HalfEdgeB])
                    errors.Add("A half-edge is referenced by more than one undirected edge.");
                edgeOwnedHalfEdges[edge.HalfEdgeA] = true;
                edgeOwnedHalfEdges[edge.HalfEdgeB] = true;
                HalfEdgeData a = mesh.GetHalfEdge(edge.HalfEdgeA);
                HalfEdgeData b = mesh.GetHalfEdge(edge.HalfEdgeB);
                if (a.Edge != edgeIndex || b.Edge != edgeIndex)
                    errors.Add("Edge " + edge.Id + " and its half-edges disagree about edge ownership.");
                if (a.Twin != edge.HalfEdgeB || b.Twin != edge.HalfEdgeA)
                    errors.Add("Edge " + edge.Id + " twin references are not reciprocal.");
                if (a.Face < 0 || a.Face >= mesh.FaceCount || b.Face < 0 || b.Face >= mesh.FaceCount)
                    errors.Add("Edge " + edge.Id + " is not incident to two face half-edges.");
                if (a.OriginVertex < 0 || a.OriginVertex >= mesh.VertexCount ||
                    b.OriginVertex < 0 || b.OriginVertex >= mesh.VertexCount ||
                    a.Next < 0 || a.Next >= mesh.HalfEdgeCount || b.Next < 0 || b.Next >= mesh.HalfEdgeCount)
                { errors.Add("Edge " + edge.Id + " has invalid endpoint references."); continue; }
                int a0 = a.OriginVertex, a1 = mesh.GetHalfEdge(a.Next).OriginVertex;
                int b0 = b.OriginVertex, b1 = mesh.GetHalfEdge(b.Next).OriginVertex;
                if (a0 != b1 || a1 != b0)
                    errors.Add("Edge " + edge.Id + " half-edge directions do not oppose one another.");
                bool facesValid = a.Face >= 0 && a.Face < mesh.FaceCount && b.Face >= 0 && b.Face < mesh.FaceCount;
                if (facesValid)
                {
                    if (a.Face == b.Face) errors.Add("Edge " + edge.Id + " has the same face on both sides.");
                    faceAdjacency[a.Face].Add(b.Face);
                    faceAdjacency[b.Face].Add(a.Face);
                    AddVertexLink(a0, a.Face, b.Face, vertexFaceAdjacency);
                    AddVertexLink(a1, a.Face, b.Face, vertexFaceAdjacency);
                }
            }

            for (int i = 0; i < mesh.HalfEdgeCount; i++)
            {
                HalfEdgeData h = mesh.GetHalfEdge(i);
                if (h.Face < 0 || h.Face >= mesh.FaceCount)
                    errors.Add("Half-edge " + h.Id + " is not assigned to a face; boundary half-edges are forbidden here.");
                if (!halfEdgeOwned[i]) errors.Add("Half-edge " + h.Id + " is not owned by exactly one face loop.");
                if (!edgeOwnedHalfEdges[i]) errors.Add("Half-edge " + h.Id + " is not owned by exactly one undirected edge.");
                if (h.Twin < 0 || h.Twin >= mesh.HalfEdgeCount)
                    errors.Add("Half-edge " + h.Id + " has no valid twin.");
                else if (mesh.GetHalfEdge(h.Twin).Twin != i)
                    errors.Add("Half-edge " + h.Id + " twin relation is not reciprocal.");
            }

            for (int vertex = 0; vertex < mesh.VertexCount; vertex++)
            {
                if (faceByVertex[vertex].Count == 0)
                {
                    errors.Add("Vertex " + mesh.GetVertex(vertex).Id + " is isolated.");
                    continue;
                }
                Dictionary<int, List<int>> link = vertexFaceAdjacency[vertex];
                foreach (int face in faceByVertex[vertex])
                {
                    List<int> neighbors;
                    if (!link.TryGetValue(face, out neighbors) || neighbors.Count != 2)
                        errors.Add("Vertex " + mesh.GetVertex(vertex).Id + " has a non-cyclic local link at face " + mesh.GetFace(face).Id + ".");
                }
                if (!IsConnectedLink(faceByVertex[vertex], link))
                    errors.Add("Vertex " + mesh.GetVertex(vertex).Id + " has multiple disconnected incident-face fans (bow-tie vertex).");
            }

            if (errors.Count > 0)
                return new ExactMeshTopologyReport(CertificationStatus.CertifiedInvalid, errors, diagnostics, shells);

            bool[] visitedFaces = new bool[mesh.FaceCount];
            for (int seed = 0; seed < mesh.FaceCount; seed++)
            {
                if (visitedFaces[seed]) continue;
                var componentFaces = new List<int>();
                var queue = new Queue<int>();
                visitedFaces[seed] = true; queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    int face = queue.Dequeue(); componentFaces.Add(face);
                    foreach (int neighbor in faceAdjacency[face])
                        if (!visitedFaces[neighbor]) { visitedFaces[neighbor] = true; queue.Enqueue(neighbor); }
                }

                var componentVertices = new HashSet<int>();
                var componentEdges = new HashSet<int>();
                for (int i = 0; i < componentFaces.Count; i++)
                {
                    int f = componentFaces[i];
                    int current = mesh.GetFace(f).FirstHalfEdge;
                    for (int c = 0; c < mesh.GetFace(f).Degree; c++)
                    {
                        HalfEdgeData h = mesh.GetHalfEdge(current);
                        componentVertices.Add(h.OriginVertex);
                        componentEdges.Add(h.Edge);
                        current = h.Next;
                    }
                }

                long chi = (long)componentVertices.Count - componentEdges.Count + componentFaces.Count;
                if (chi > 2L || ((2L - chi) & 1L) != 0L)
                {
                    errors.Add("Connected shell component beginning at face " + mesh.GetFace(seed).Id +
                        " has an Euler characteristic incompatible with a closed orientable surface: chi=" + chi + ".");
                    continue;
                }
                long genusLong = (2L - chi) / 2L;
                if (genusLong < 0L || genusLong > int.MaxValue)
                {
                    errors.Add("Connected shell component has an invalid genus derived from chi=" + chi + ".");
                    continue;
                }

                ExactRational signedVolumeSix = hasUnresolvedFaceGeometry
                    ? ExactRational.Zero : ComputeSignedVolumeSix(mesh, componentFaces);
                if (signedVolumeSix.IsZero) hasUnresolvedFaceGeometry = true;
                var shellSignature = new MeshShellTopologySignature
                {
                    ComponentIndex = shells.Count,
                    VertexCount = componentVertices.Count,
                    EdgeCount = componentEdges.Count,
                    FaceCount = componentFaces.Count,
                    EulerCharacteristic = chi,
                    Genus = (int)genusLong,
                    OrientationSign = signedVolumeSix.Sign,
                    ControlVertexIndex = MinimumTopologyIdIndex(mesh, componentVertices),
                    SignedVolumeSix = signedVolumeSix
                };
                shellSignature.ControlVertexId = shellSignature.ControlVertexIndex >= 0
                    ? mesh.GetVertex(shellSignature.ControlVertexIndex).Id : default(TopologyId);
                shellSignature.SetFaceMembership(mesh, componentFaces);
                shells.Add(shellSignature);
            }

            if (errors.Count > 0)
                return new ExactMeshTopologyReport(CertificationStatus.CertifiedInvalid, errors, diagnostics, shells);

            if (hasUnresolvedFaceGeometry)
            {
                diagnostics.Add("Combinatorial manifold checks passed, but exact face planarity/non-zero shell orientation could not be established; geometry-dependent shell orientation remains UNKNOWN.");
                return new ExactMeshTopologyReport(CertificationStatus.Unknown, errors, diagnostics, shells);
            }

            if (expectation == null)
            {
                diagnostics.Add("Half-edge structure, closedness, vertex links, component count and per-shell genus/orientation were computed exactly; no authoritative B-Rep expectation was supplied for conformance.");
                return new ExactMeshTopologyReport(CertificationStatus.Unknown, errors, diagnostics, shells);
            }

            if (!MatchesExpectation(shells, expectation))
            {
                errors.Add("Computed shell topology signature does not match the expected B-Rep component/genus/orientation signature.");
                return new ExactMeshTopologyReport(CertificationStatus.CertifiedInvalid, errors, diagnostics, shells);
            }

            diagnostics.Add("Exact closed-manifold topology and all shell component/genus/orientation signatures match the B-Rep expectation.");
            return new ExactMeshTopologyReport(CertificationStatus.CertifiedValid, errors, diagnostics, shells);
        }

        private static int MinimumTopologyIdIndex(HalfEdgeMesh mesh, HashSet<int> indices)
        {
            int minimumIndex = -1;
            TopologyId minimumId = default(TopologyId);
            foreach (int index in indices)
            {
                TopologyId candidate = mesh.GetVertex(index).Id;
                if (!minimumId.IsValid || candidate.CompareTo(minimumId) < 0)
                {
                    minimumId = candidate;
                    minimumIndex = index;
                }
            }
            return minimumIndex;
        }

        private static bool IsExactlyPlanarAndNondegenerate(HalfEdgeMesh mesh, int[] loop, out string diagnostic)
        {
            diagnostic = string.Empty;
            if (loop == null || loop.Length < 3)
            {
                diagnostic = "Face has fewer than three vertices.";
                return false;
            }
            var points = new ExactVector3[loop.Length];
            for (int i = 0; i < loop.Length; i++)
            {
                KernelVector3 position = mesh.GetVertex(loop[i]).Position;
                if (!position.IsFinite)
                {
                    diagnostic = "Face has non-finite coordinates.";
                    return false;
                }
                points[i] = ExactVector3.FromKernel(position);
            }
            ExactVector3 origin = points[0];
            ExactVector3 normal = new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero);
            for (int i = 1; i < points.Length - 1; i++)
            {
                for (int j = i + 1; j < points.Length; j++)
                {
                    normal = ExactVector3.Cross(points[i] - origin, points[j] - origin);
                    if (!normal.X.IsZero || !normal.Y.IsZero || !normal.Z.IsZero) break;
                }
                if (!normal.X.IsZero || !normal.Y.IsZero || !normal.Z.IsZero) break;
            }
            if (normal.X.IsZero && normal.Y.IsZero && normal.Z.IsZero)
            {
                diagnostic = "Face has zero exact area; shell orientation cannot be derived.";
                return false;
            }
            for (int i = 1; i < points.Length; i++)
            {
                if (!ExactVector3.Dot(normal, points[i] - origin).IsZero)
                {
                    diagnostic = "Face is not exactly planar; its polygonal surface is not a certified planar B-Rep face.";
                    return false;
                }
            }
            return true;
        }

        private static void AddVertexLink(int vertex, int faceA, int faceB,
            List<Dictionary<int, List<int>>> links)
        {
            if (vertex < 0 || vertex >= links.Count) return;
            Dictionary<int, List<int>> link = links[vertex];
            List<int> a;
            if (!link.TryGetValue(faceA, out a)) { a = new List<int>(2); link.Add(faceA, a); }
            a.Add(faceB);
            List<int> b;
            if (!link.TryGetValue(faceB, out b)) { b = new List<int>(2); link.Add(faceB, b); }
            b.Add(faceA);
        }

        private static bool IsConnectedLink(HashSet<int> incidentFaces, Dictionary<int, List<int>> link)
        {
            if (incidentFaces.Count == 0) return false;
            int seed = -1;
            foreach (int face in incidentFaces) { seed = face; break; }
            var visited = new HashSet<int> { seed };
            var queue = new Queue<int>(); queue.Enqueue(seed);
            while (queue.Count > 0)
            {
                int face = queue.Dequeue();
                List<int> neighbors;
                if (!link.TryGetValue(face, out neighbors)) continue;
                for (int i = 0; i < neighbors.Count; i++)
                    if (incidentFaces.Contains(neighbors[i]) && visited.Add(neighbors[i])) queue.Enqueue(neighbors[i]);
            }
            return visited.Count == incidentFaces.Count;
        }

        private static ExactRational ComputeSignedVolumeSix(HalfEdgeMesh mesh, List<int> componentFaces)
        {
            int firstFace = componentFaces[0];
            int firstHalfEdge = mesh.GetFace(firstFace).FirstHalfEdge;
            int referenceVertex = mesh.GetHalfEdge(firstHalfEdge).OriginVertex;
            ExactVector3 reference = ExactVector3.FromKernel(mesh.GetVertex(referenceVertex).Position);
            ExactRational volumeSix = ExactRational.Zero;
            for (int i = 0; i < componentFaces.Count; i++)
            {
                int[] loop = mesh.GetFaceVertexIndices(componentFaces[i]);
                ExactVector3 a = ExactVector3.FromKernel(mesh.GetVertex(loop[0]).Position) - reference;
                for (int c = 1; c + 1 < loop.Length; c++)
                {
                    ExactVector3 b = ExactVector3.FromKernel(mesh.GetVertex(loop[c]).Position) - reference;
                    ExactVector3 d = ExactVector3.FromKernel(mesh.GetVertex(loop[c + 1]).Position) - reference;
                    volumeSix += ExactVector3.Dot(a, ExactVector3.Cross(b, d));
                }
            }
            return volumeSix;
        }

        private static bool MatchesExpectation(List<MeshShellTopologySignature> shells, MeshTopologyExpectation expectation)
        {
            if (shells.Count != expectation.Genera.Count) return false;
            var expected = new List<string>(expectation.Genera.Count);
            var actual = new List<string>(shells.Count);
            for (int i = 0; i < expectation.Genera.Count; i++)
                expected.Add(expectation.Genera[i] + ":" + expectation.ShellOrientations[i]);
            for (int i = 0; i < shells.Count; i++)
                actual.Add(shells[i].Genus + ":" + shells[i].OrientationSign);
            expected.Sort(StringComparer.Ordinal); actual.Sort(StringComparer.Ordinal);
            for (int i = 0; i < expected.Count; i++)
                if (!string.Equals(expected[i], actual[i], StringComparison.Ordinal)) return false;
            return true;
        }
    }
}
