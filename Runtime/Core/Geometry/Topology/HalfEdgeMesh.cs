using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public struct HalfEdgeVertexData
    {
        public TopologyId Id;
        public KernelVector3 Position;
        public int OutgoingHalfEdge;
        public int SeamGroup;
        public HalfEdgeVertexData(TopologyId id, KernelVector3 position, int outgoingHalfEdge, int seamGroup = 0)
        { Id = id; Position = position; OutgoingHalfEdge = outgoingHalfEdge; SeamGroup = seamGroup; }
    }

    /// <summary>
    /// Directed half-edge. OriginVertex is the start vertex; destination is the origin of Next.
    /// Boundary half-edges are first-class records with Face == -1 and a valid reciprocal Twin.
    /// </summary>
    public struct HalfEdgeData
    {
        public TopologyId Id;
        public int OriginVertex;
        public int Twin;
        public int Next;
        public int Previous;
        public int Face;
        public int Edge;
        public bool IsBoundary { get { return Face == -1; } }

        public HalfEdgeData(TopologyId id, int originVertex, int twin, int next, int previous, int face, int edge)
        {
            Id = id;
            OriginVertex = originVertex;
            Twin = twin;
            Next = next;
            Previous = previous;
            Face = face;
            Edge = edge;
        }
    }

    public struct HalfEdgeEdgeData
    {
        public TopologyId Id;
        public int HalfEdgeA;
        public int HalfEdgeB;
        public float CreaseWeight;
        public bool IsSharp;
        public bool IsSeam;
        public uint TagMask;
        /// <summary>True when exactly one of the two half-edges is an exterior boundary half-edge.</summary>
        public bool IsBoundary;

        public HalfEdgeEdgeData(TopologyId id, int halfEdgeA, int halfEdgeB, float creaseWeight, bool isSharp, bool isBoundary = false, bool isSeam = false, uint tagMask = 0U)
        {
            Id = id;
            HalfEdgeA = halfEdgeA;
            HalfEdgeB = halfEdgeB;
            CreaseWeight = creaseWeight;
            IsSharp = isSharp;
            IsBoundary = isBoundary;
            IsSeam = isSeam;
            TagMask = tagMask;
        }
    }

    public struct HalfEdgeFaceData
    {
        public TopologyId Id;
        public int FirstHalfEdge;
        public int Degree;
        public int MaterialSlot;
        public int PanelId;
        public int SmoothingGroup;
        public int ZoneId;
        public int PartRoleId;
        public uint TagMask;
        public HalfEdgeFaceData(TopologyId id, int firstHalfEdge, int degree, int materialSlot, int panelId,
            int smoothingGroup = 0, int zoneId = 0, int partRoleId = 0, uint tagMask = 0U)
        {
            Id = id; FirstHalfEdge = firstHalfEdge; Degree = degree; MaterialSlot = materialSlot; PanelId = panelId;
            SmoothingGroup = smoothingGroup; ZoneId = zoneId; PartRoleId = partRoleId; TagMask = tagMask;
        }
    }

    public sealed class HalfEdgeFaceInput
    {
        private readonly int[] vertexIndices;
        public int MaterialSlot { get; private set; }
        public int PanelId { get; private set; }
        public int SmoothingGroup { get; private set; }
        public int ZoneId { get; private set; }
        public int PartRoleId { get; private set; }
        public uint TagMask { get; private set; }
        public IReadOnlyList<int> VertexIndices { get { return Array.AsReadOnly(vertexIndices); } }

        public HalfEdgeFaceInput(IList<int> indices, int materialSlot = 0, int panelId = 0,
            int smoothingGroup = 0, int zoneId = 0, int partRoleId = 0, uint tagMask = 0U)
        {
            if (indices == null) throw new ArgumentNullException(nameof(indices));
            vertexIndices = new int[indices.Count];
            for (int i = 0; i < indices.Count; i++) vertexIndices[i] = indices[i];
            MaterialSlot = materialSlot;
            PanelId = panelId;
            SmoothingGroup = smoothingGroup;
            ZoneId = zoneId;
            PartRoleId = partRoleId;
            TagMask = tagMask;
        }

        internal int[] CopyIndices() { return (int[])vertexIndices.Clone(); }
    }

    public sealed class BoundaryLoop
    {
        private readonly TopologyId[] vertexIds;
        private readonly TopologyId[] edgeIds;
        public IReadOnlyList<TopologyId> VertexIds { get { return Array.AsReadOnly(vertexIds); } }
        public IReadOnlyList<TopologyId> EdgeIds { get { return Array.AsReadOnly(edgeIds); } }
        internal BoundaryLoop(TopologyId[] vertices, TopologyId[] edges)
        { vertexIds = vertices; edgeIds = edges; }
    }

    public sealed class HalfEdgeMesh
    {
        private readonly HalfEdgeVertexData[] vertices;
        private readonly HalfEdgeData[] halfEdges;
        private readonly HalfEdgeEdgeData[] edges;
        private readonly HalfEdgeFaceData[] faces;
        private readonly Dictionary<TopologyId, int> vertexById;
        private readonly Dictionary<TopologyId, int> halfEdgeById;
        private readonly Dictionary<TopologyId, int> edgeById;
        private readonly Dictionary<TopologyId, int> faceById;

        public int VertexCount { get { return vertices.Length; } }
        public int HalfEdgeCount { get { return halfEdges.Length; } }
        public int EdgeCount { get { return edges.Length; } }
        public int FaceCount { get { return faces.Length; } }
        public long Revision { get; private set; }

        internal HalfEdgeMesh(HalfEdgeVertexData[] vertices, HalfEdgeData[] halfEdges,
            HalfEdgeEdgeData[] edges, HalfEdgeFaceData[] faces, long revision = 1L)
        {
            this.vertices = vertices ?? throw new ArgumentNullException(nameof(vertices));
            this.halfEdges = halfEdges ?? throw new ArgumentNullException(nameof(halfEdges));
            this.edges = edges ?? throw new ArgumentNullException(nameof(edges));
            this.faces = faces ?? throw new ArgumentNullException(nameof(faces));
            if (revision < 1L) throw new ArgumentOutOfRangeException(nameof(revision));
            Revision = revision;
            vertexById = BuildIndex(vertices, v => v.Id);
            halfEdgeById = BuildIndex(halfEdges, e => e.Id);
            edgeById = BuildIndex(edges, e => e.Id);
            faceById = BuildIndex(faces, f => f.Id);
        }

        public HalfEdgeVertexData GetVertex(int index) { return vertices[ValidateIndex(index, vertices.Length, nameof(index))]; }
        public HalfEdgeData GetHalfEdge(int index) { return halfEdges[ValidateIndex(index, halfEdges.Length, nameof(index))]; }
        public HalfEdgeEdgeData GetEdge(int index) { return edges[ValidateIndex(index, edges.Length, nameof(index))]; }
        public HalfEdgeFaceData GetFace(int index) { return faces[ValidateIndex(index, faces.Length, nameof(index))]; }
        public bool TryGetVertexIndex(TopologyId id, out int index) { return vertexById.TryGetValue(id, out index); }
        public bool TryGetHalfEdgeIndex(TopologyId id, out int index) { return halfEdgeById.TryGetValue(id, out index); }
        public bool TryGetEdgeIndex(TopologyId id, out int index) { return edgeById.TryGetValue(id, out index); }
        public bool TryGetFaceIndex(TopologyId id, out int index) { return faceById.TryGetValue(id, out index); }
        public bool ContainsVertexId(TopologyId id) { return vertexById.ContainsKey(id); }
        public bool ContainsEdgeId(TopologyId id) { return edgeById.ContainsKey(id); }
        public bool ContainsFaceId(TopologyId id) { return faceById.ContainsKey(id); }

        public TopologyId[] GetFaceHalfEdges(int faceIndex)
        {
            HalfEdgeFaceData face = GetFace(faceIndex);
            TopologyId[] result = new TopologyId[face.Degree];
            int current = face.FirstHalfEdge;
            for (int i = 0; i < face.Degree; i++)
            {
                result[i] = halfEdges[current].Id;
                current = halfEdges[current].Next;
            }
            return result;
        }

        public TopologyId[] GetFaceVertices(int faceIndex) { return GetFaceVertexIds(faceIndex); }

        public TopologyId[] GetFaceVertexIds(int faceIndex)
        {
            HalfEdgeFaceData face = GetFace(faceIndex);
            TopologyId[] result = new TopologyId[face.Degree];
            int current = face.FirstHalfEdge;
            for (int i = 0; i < face.Degree; i++)
            {
                result[i] = vertices[halfEdges[current].OriginVertex].Id;
                current = halfEdges[current].Next;
            }
            return result;
        }

        public int[] GetFaceVertexIndices(int faceIndex)
        {
            HalfEdgeFaceData face = GetFace(faceIndex);
            int[] result = new int[face.Degree];
            int current = face.FirstHalfEdge;
            for (int i = 0; i < face.Degree; i++)
            {
                result[i] = halfEdges[current].OriginVertex;
                current = halfEdges[current].Next;
            }
            return result;
        }

        /// <summary>Returns the unnormalised Newell area normal (magnitude is twice polygon area).</summary>
        public KernelVector3 GetFaceAreaNormal(int faceIndex)
        {
            int[] loop = GetFaceVertexIndices(faceIndex);
            KernelVector3 normal = KernelVector3.Zero;
            for (int i = 0; i < loop.Length; i++)
            {
                KernelVector3 a = vertices[loop[i]].Position;
                KernelVector3 b = vertices[loop[(i + 1) % loop.Length]].Position;
                normal += new KernelVector3((a.Y - b.Y) * (a.Z + b.Z),
                    (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
            }
            return normal;
        }

        public KernelVector3 GetFaceNormal(int faceIndex)
        {
            KernelVector3 areaNormal = GetFaceAreaNormal(faceIndex);
            float magnitude = areaNormal.Magnitude;
            return magnitude > 0f && !float.IsNaN(magnitude) && !float.IsInfinity(magnitude)
                ? areaNormal / magnitude : KernelVector3.Zero;
        }

        public TopologyId[] GetFaceEdges(int faceIndex)
        {
            HalfEdgeFaceData face = GetFace(faceIndex);
            TopologyId[] result = new TopologyId[face.Degree];
            int current = face.FirstHalfEdge;
            for (int i = 0; i < face.Degree; i++)
            {
                result[i] = edges[halfEdges[current].Edge].Id;
                current = halfEdges[current].Next;
            }
            return result;
        }

        public TopologyId[] GetAdjacentFaces(int faceIndex)
        {
            HalfEdgeFaceData face = GetFace(faceIndex);
            SortedSet<TopologyId> result = new SortedSet<TopologyId>();
            int current = face.FirstHalfEdge;
            for (int i = 0; i < face.Degree; i++)
            {
                int twin = halfEdges[current].Twin;
                int adjacent = halfEdges[twin].Face;
                if (adjacent >= 0 && adjacent != faceIndex) result.Add(faces[adjacent].Id);
                current = halfEdges[current].Next;
            }
            TopologyId[] values = new TopologyId[result.Count]; result.CopyTo(values); return values;
        }

        public TopologyId[] GetFaceNeighbors(int faceIndex) { return GetAdjacentFaces(faceIndex); }

        public TopologyId[] GetEdgeFaces(int edgeIndex)
        {
            HalfEdgeEdgeData edge = GetEdge(edgeIndex);
            SortedSet<TopologyId> result = new SortedSet<TopologyId>();
            int a = halfEdges[edge.HalfEdgeA].Face;
            int b = halfEdges[edge.HalfEdgeB].Face;
            if (a >= 0) result.Add(faces[a].Id);
            if (b >= 0) result.Add(faces[b].Id);
            TopologyId[] values = new TopologyId[result.Count]; result.CopyTo(values); return values;
        }

        /// <summary>Returns incident outgoing half-edges in radial order using h = h.twin.next.</summary>
        public TopologyId[] GetVertexHalfEdges(int vertexIndex)
        {
            HalfEdgeVertexData vertex = GetVertex(vertexIndex);
            if (vertex.OutgoingHalfEdge < 0 || vertex.OutgoingHalfEdge >= halfEdges.Length)
                throw new InvalidOperationException("Vertex " + vertex.Id + " has no valid outgoing half-edge.");
            List<TopologyId> result = new List<TopologyId>();
            int start = vertex.OutgoingHalfEdge;
            int current = start;
            int guard = halfEdges.Length + 1;
            do
            {
                if (guard-- <= 0 || current < 0 || current >= halfEdges.Length)
                    throw new InvalidOperationException("Radial half-edge traversal failed to close around vertex " + vertex.Id + ".");
                HalfEdgeData h = halfEdges[current];
                if (h.OriginVertex != vertexIndex || h.Twin < 0 || h.Twin >= halfEdges.Length)
                    throw new InvalidOperationException("Radial traversal encountered an invalid outgoing half-edge at vertex " + vertex.Id + ".");
                result.Add(h.Id);
                int twinNext = halfEdges[h.Twin].Next;
                if (twinNext < 0 || twinNext >= halfEdges.Length)
                    throw new InvalidOperationException("Radial traversal encountered an invalid twin.next link at vertex " + vertex.Id + ".");
                current = twinNext;
            }
            while (current != start);
            return result.ToArray();
        }

        public TopologyId[] GetVertexNeighbors(int vertexIndex)
        {
            TopologyId[] radial = GetVertexHalfEdges(vertexIndex);
            SortedSet<TopologyId> result = new SortedSet<TopologyId>();
            for (int i = 0; i < radial.Length; i++)
            {
                int halfEdgeIndex;
                if (!TryGetHalfEdgeIndex(radial[i], out halfEdgeIndex))
                    throw new InvalidOperationException("Radial traversal returned an unknown half-edge ID.");
                int destination = halfEdges[halfEdgeIndex].Next;
                result.Add(vertices[halfEdges[destination].OriginVertex].Id);
            }
            TopologyId[] values = new TopologyId[result.Count]; result.CopyTo(values); return values;
        }

        public TopologyId[] GetVertexFaces(int vertexIndex)
        {
            TopologyId[] radial = GetVertexHalfEdges(vertexIndex);
            SortedSet<TopologyId> result = new SortedSet<TopologyId>();
            for (int i = 0; i < radial.Length; i++)
            {
                int halfEdgeIndex;
                if (!TryGetHalfEdgeIndex(radial[i], out halfEdgeIndex))
                    throw new InvalidOperationException("Radial traversal returned an unknown half-edge ID.");
                int face = halfEdges[halfEdgeIndex].Face;
                if (face >= 0) result.Add(faces[face].Id);
            }
            TopologyId[] values = new TopologyId[result.Count]; result.CopyTo(values); return values;
        }

        public TopologyId[] GetBoundaryEdges()
        {
            List<TopologyId> result = new List<TopologyId>();
            for (int i = 0; i < edges.Length; i++) if (edges[i].IsBoundary) result.Add(edges[i].Id);
            result.Sort();
            return result.ToArray();
        }

        public float GetFaceArea(int faceIndex)
        {
            return GetFaceAreaNormal(faceIndex).Magnitude * 0.5f;
        }

        public bool TryGetVertexPosition(TopologyId id, out KernelVector3 position)
        {
            int index;
            if (vertexById.TryGetValue(id, out index)) { position = vertices[index].Position; return true; }
            position = KernelVector3.Zero;
            return false;
        }

        /// <summary>Traverses explicit exterior half-edge loops (Face == -1). Twin is always valid.</summary>
        public List<BoundaryLoop> GetBoundaryLoops(out string error)
        {
            error = string.Empty;
            List<BoundaryLoop> result = new List<BoundaryLoop>();
            bool[] visited = new bool[halfEdges.Length];
            for (int start = 0; start < halfEdges.Length; start++)
            {
                if (!halfEdges[start].IsBoundary || visited[start]) continue;
                List<TopologyId> loopVertices = new List<TopologyId>();
                List<TopologyId> loopEdges = new List<TopologyId>();
                int current = start;
                int guard = halfEdges.Length + 1;
                while (guard-- > 0)
                {
                    if (current < 0 || current >= halfEdges.Length)
                    { error = "Boundary traversal reached an invalid half-edge index."; return result; }
                    if (visited[current])
                    {
                        if (current != start) { error = "Boundary traversal entered a previously visited loop before closing."; return result; }
                        break;
                    }

                    HalfEdgeData edge = halfEdges[current];
                    if (!edge.IsBoundary)
                    { error = "Boundary traversal entered a face half-edge."; return result; }
                    if (edge.OriginVertex < 0 || edge.OriginVertex >= vertices.Length || edge.Edge < 0 || edge.Edge >= edges.Length)
                    { error = "Boundary traversal found an invalid vertex or edge reference."; return result; }
                    if (edge.Next < 0 || edge.Next >= halfEdges.Length || edge.Previous < 0 || edge.Previous >= halfEdges.Length)
                    { error = "Boundary traversal found an invalid next/previous reference."; return result; }

                    visited[current] = true;
                    loopVertices.Add(vertices[edge.OriginVertex].Id);
                    loopEdges.Add(edges[edge.Edge].Id);
                    current = edge.Next;
                    if (current == start) break;
                }
                if (guard <= 0) { error = "Boundary loop did not close within the half-edge count."; return result; }
                if (loopVertices.Count < 3) { error = "Boundary loop has fewer than three edges."; return result; }
                result.Add(new BoundaryLoop(loopVertices.ToArray(), loopEdges.ToArray()));
            }
            return result;
        }

        internal HalfEdgeVertexData[] CopyVertices() { return (HalfEdgeVertexData[])vertices.Clone(); }
        internal HalfEdgeData[] CopyHalfEdges() { return (HalfEdgeData[])halfEdges.Clone(); }
        internal HalfEdgeEdgeData[] CopyEdges() { return (HalfEdgeEdgeData[])edges.Clone(); }
        internal HalfEdgeFaceData[] CopyFaces() { return (HalfEdgeFaceData[])faces.Clone(); }

        internal TopologyId FindNextIdFloor()
        {
            ulong max = 0UL;
            for (int i = 0; i < vertices.Length; i++) if (vertices[i].Id.Value > max) max = vertices[i].Id.Value;
            for (int i = 0; i < halfEdges.Length; i++) if (halfEdges[i].Id.Value > max) max = halfEdges[i].Id.Value;
            for (int i = 0; i < edges.Length; i++) if (edges[i].Id.Value > max) max = edges[i].Id.Value;
            for (int i = 0; i < faces.Length; i++) if (faces[i].Id.Value > max) max = faces[i].Id.Value;
            return max == 0UL ? default(TopologyId) : new TopologyId(max);
        }

        private static Dictionary<TopologyId, int> BuildIndex<T>(T[] source, Func<T, TopologyId> idSelector)
        {
            Dictionary<TopologyId, int> result = new Dictionary<TopologyId, int>(source.Length);
            for (int i = 0; i < source.Length; i++) result.Add(idSelector(source[i]), i);
            return result;
        }

        private static int ValidateIndex(int index, int count, string name)
        {
            if (index < 0 || index >= count) throw new ArgumentOutOfRangeException(name);
            return index;
        }
    }

    internal sealed class TopologyVertexRecord
    {
        public TopologyId Id;
        public KernelVector3 Position;
        public int SeamGroup;
        public TopologyVertexRecord(TopologyId id, KernelVector3 position, int seamGroup = 0) { Id = id; Position = position; SeamGroup = seamGroup; }
    }

    internal sealed class TopologyFaceRecord
    {
        public TopologyId Id;
        public TopologyId[] VertexIds;
        public int MaterialSlot;
        public int PanelId;
        public int SmoothingGroup;
        public int ZoneId;
        public int PartRoleId;
        public uint TagMask;
        public TopologyFaceRecord(TopologyId id, TopologyId[] vertexIds, int materialSlot, int panelId,
            int smoothingGroup = 0, int zoneId = 0, int partRoleId = 0, uint tagMask = 0U)
        {
            Id = id; VertexIds = (TopologyId[])vertexIds.Clone(); MaterialSlot = materialSlot; PanelId = panelId;
            SmoothingGroup = smoothingGroup; ZoneId = zoneId; PartRoleId = partRoleId; TagMask = tagMask;
        }
    }

    internal struct DirectedTopologyKey : IEquatable<DirectedTopologyKey>
    {
        public ulong A, B;
        public DirectedTopologyKey(ulong a, ulong b) { A = a; B = b; }
        public bool Equals(DirectedTopologyKey other) { return A == other.A && B == other.B; }
        public override bool Equals(object obj) { return obj is DirectedTopologyKey && Equals((DirectedTopologyKey)obj); }
        public override int GetHashCode() { unchecked { return (A.GetHashCode() * 397) ^ B.GetHashCode(); } }
    }

    internal struct UndirectedTopologyKey : IEquatable<UndirectedTopologyKey>
    {
        public ulong A, B;
        public UndirectedTopologyKey(ulong a, ulong b)
        { if (a <= b) { A = a; B = b; } else { A = b; B = a; } }
        public bool Equals(UndirectedTopologyKey other) { return A == other.A && B == other.B; }
        public override bool Equals(object obj) { return obj is UndirectedTopologyKey && Equals((UndirectedTopologyKey)obj); }
        public override int GetHashCode() { unchecked { return (A.GetHashCode() * 397) ^ B.GetHashCode(); } }
    }
}
