using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// Builds polygonal topology in O(V + H) expected time using directed/undirected hash maps.
    /// Every undirected edge owns exactly two reciprocal half-edges. Open edges receive an
    /// explicit exterior half-edge (Face == -1), and all boundary half-edges form closed loops.
    /// </summary>
    public static class HalfEdgeMeshBuilder
    {
        /// <summary>Named M2 construction entry point. The returned authoring mesh stores polygons, not triangles.</summary>
        public static bool FromPolygons(IList<KernelVector3> positions, IList<HalfEdgeFaceInput> faceInputs,
            out HalfEdgeMesh mesh, out TopologyValidationReport report, out string error)
        {
            return TryBuild(positions, faceInputs, out mesh, out report, out error);
        }

        public static bool TryBuild(IList<KernelVector3> positions, IList<HalfEdgeFaceInput> faceInputs,
            out HalfEdgeMesh mesh, out TopologyValidationReport report, out string error)
        {
            mesh = null; report = null; error = string.Empty;
            if (positions == null || positions.Count == 0)
            { error = "Vertex positions are null or empty."; return false; }
            TopologyTolerancePolicy tolerance;
            try { tolerance = TopologyTolerancePolicy.FromPositions(positions); }
            catch (Exception exception) { error = exception.Message; return false; }
            return TryBuild(positions, faceInputs, out mesh, out report, out error, tolerance.MinimumEdgeLength);
        }

        public static bool TryBuild(IList<KernelVector3> positions, IList<HalfEdgeFaceInput> faceInputs,
            out HalfEdgeMesh mesh, out TopologyValidationReport report, out string error, float minimumEdgeLength)
        {
            mesh = null;
            report = null;
            error = string.Empty;
            if (positions == null) { error = "Vertex positions are null."; return false; }
            if (faceInputs == null) { error = "Face inputs are null."; return false; }
            if (positions.Count == 0 || faceInputs.Count == 0) { error = "Topology requires vertices and at least one face."; return false; }
            if (!IsFinite(minimumEdgeLength) || minimumEdgeLength <= 0f)
            { error = "Minimum edge length must be finite and positive."; return false; }

            TopologyIdAllocator allocator = new TopologyIdAllocator();
            List<TopologyVertexRecord> vertices = new List<TopologyVertexRecord>(positions.Count);
            List<TopologyFaceRecord> faces = new List<TopologyFaceRecord>(faceInputs.Count);
            for (int i = 0; i < positions.Count; i++)
            {
                if (!positions[i].IsFinite) { error = "Vertex " + i + " contains NaN or Infinity."; return false; }
                vertices.Add(new TopologyVertexRecord(allocator.Next(), positions[i]));
            }
            for (int i = 0; i < faceInputs.Count; i++)
            {
                HalfEdgeFaceInput face = faceInputs[i];
                if (face == null) { error = "Face input " + i + " is null."; return false; }
                if (face.MaterialSlot < 0) { error = "Face " + i + " has a negative material slot."; return false; }
                int[] indices = face.CopyIndices();
                if (indices.Length < 3) { error = "Face " + i + " has fewer than three corners."; return false; }
                TopologyId[] ids = new TopologyId[indices.Length];
                for (int c = 0; c < indices.Length; c++)
                {
                    if (indices[c] < 0 || indices[c] >= vertices.Count)
                    { error = "Face " + i + " references vertex index " + indices[c] + " outside the vertex buffer."; return false; }
                    ids[c] = vertices[indices[c]].Id;
                }
                faces.Add(new TopologyFaceRecord(allocator.Next(), ids, face.MaterialSlot, face.PanelId, face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
            }
            return TryBuildFromRecords(vertices, faces, null, allocator, minimumEdgeLength,
                out mesh, out report, out error);
        }

        internal static bool TryBuildFromRecords(IList<TopologyVertexRecord> vertexRecords,
            IList<TopologyFaceRecord> faceRecords, HalfEdgeMesh previous, TopologyIdAllocator allocator,
            float minimumEdgeLength, out HalfEdgeMesh mesh, out TopologyValidationReport report, out string error)
        {
            mesh = null; report = null; error = string.Empty;
            if (vertexRecords == null || faceRecords == null || allocator == null)
            { error = "Topology rebuild received a null input."; return false; }
            if (vertexRecords.Count == 0 || faceRecords.Count == 0)
            { error = "Topology rebuild requires at least one vertex and one face."; return false; }
            if (!IsFinite(minimumEdgeLength) || minimumEdgeLength <= 0f)
            { error = "Minimum edge length must be finite and positive."; return false; }

            HashSet<TopologyId> allIds = new HashSet<TopologyId>();
            Dictionary<TopologyId, int> vertexIndex = new Dictionary<TopologyId, int>(vertexRecords.Count);
            for (int i = 0; i < vertexRecords.Count; i++)
            {
                TopologyVertexRecord vertex = vertexRecords[i];
                if (vertex == null || !vertex.Id.IsValid || !vertex.Position.IsFinite || vertex.SeamGroup < 0)
                { error = "Vertex record " + i + " is invalid or has a negative seam group."; return false; }
                if (!allIds.Add(vertex.Id)) { error = "Duplicate topology ID " + vertex.Id + "."; return false; }
                vertexIndex.Add(vertex.Id, i);
                allocator.ReserveAbove(vertex.Id);
            }
            for (int i = 0; i < faceRecords.Count; i++)
            {
                TopologyFaceRecord face = faceRecords[i];
                if (face == null || !face.Id.IsValid || face.VertexIds == null || face.VertexIds.Length < 3 ||
                    face.MaterialSlot < 0 || face.SmoothingGroup < 0 || face.ZoneId < 0 || face.PartRoleId < 0)
                { error = "Face record " + i + " is invalid or contains a negative material/smoothing/zone/role field."; return false; }
                if (!allIds.Add(face.Id)) { error = "Duplicate topology ID " + face.Id + "."; return false; }
                allocator.ReserveAbove(face.Id);
                HashSet<TopologyId> faceVertexSet = new HashSet<TopologyId>();
                for (int c = 0; c < face.VertexIds.Length; c++)
                {
                    TopologyId id = face.VertexIds[c];
                    if (!vertexIndex.ContainsKey(id)) { error = "Face " + face.Id + " references missing vertex " + id + "."; return false; }
                    if (!faceVertexSet.Add(id)) { error = "Face " + face.Id + " repeats a vertex ID."; return false; }
                }
            }

            Dictionary<DirectedTopologyKey, TopologyId> oldHalfEdgeIds = new Dictionary<DirectedTopologyKey, TopologyId>();
            Dictionary<UndirectedTopologyKey, HalfEdgeEdgeData> oldEdges = new Dictionary<UndirectedTopologyKey, HalfEdgeEdgeData>();
            if (previous != null)
            {
                for (int i = 0; i < previous.HalfEdgeCount; i++)
                {
                    HalfEdgeData h = previous.GetHalfEdge(i);
                    if (h.OriginVertex < 0 || h.OriginVertex >= previous.VertexCount ||
                        h.Next < 0 || h.Next >= previous.HalfEdgeCount) continue;
                    TopologyId from = previous.GetVertex(h.OriginVertex).Id;
                    TopologyId to = previous.GetVertex(previous.GetHalfEdge(h.Next).OriginVertex).Id;
                    oldHalfEdgeIds[new DirectedTopologyKey(from.Value, to.Value)] = h.Id;
                    allocator.ReserveAbove(h.Id);
                }
                for (int i = 0; i < previous.EdgeCount; i++)
                {
                    HalfEdgeEdgeData edge = previous.GetEdge(i);
                    if (edge.HalfEdgeA < 0 || edge.HalfEdgeA >= previous.HalfEdgeCount) continue;
                    HalfEdgeData h = previous.GetHalfEdge(edge.HalfEdgeA);
                    if (h.OriginVertex < 0 || h.OriginVertex >= previous.VertexCount ||
                        h.Next < 0 || h.Next >= previous.HalfEdgeCount) continue;
                    TopologyId a = previous.GetVertex(h.OriginVertex).Id;
                    TopologyId b = previous.GetVertex(previous.GetHalfEdge(h.Next).OriginVertex).Id;
                    oldEdges[new UndirectedTopologyKey(a.Value, b.Value)] = edge;
                    allocator.ReserveAbove(edge.Id);
                }
            }

            List<HalfEdgeVertexData> vertices = new List<HalfEdgeVertexData>(vertexRecords.Count);
            for (int i = 0; i < vertexRecords.Count; i++)
                vertices.Add(new HalfEdgeVertexData(vertexRecords[i].Id, vertexRecords[i].Position, -1, vertexRecords[i].SeamGroup));

            List<HalfEdgeData> halfEdges = new List<HalfEdgeData>();
            List<HalfEdgeEdgeData> edges = new List<HalfEdgeEdgeData>();
            List<HalfEdgeFaceData> faces = new List<HalfEdgeFaceData>(faceRecords.Count);
            Dictionary<UndirectedTopologyKey, int> edgeByPair = new Dictionary<UndirectedTopologyKey, int>();

            // First pass: build only face loops and pair shared interior edges.
            for (int f = 0; f < faceRecords.Count; f++)
            {
                TopologyFaceRecord face = faceRecords[f];
                int first = halfEdges.Count;
                int degree = face.VertexIds.Length;
                faces.Add(new HalfEdgeFaceData(face.Id, first, degree, face.MaterialSlot, face.PanelId, face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
                int[] loopIndices = new int[degree];
                for (int c = 0; c < degree; c++) loopIndices[c] = vertexIndex[face.VertexIds[c]];

                for (int c = 0; c < degree; c++)
                {
                    int origin = loopIndices[c];
                    int destination = loopIndices[(c + 1) % degree];
                    TopologyId originId = vertices[origin].Id;
                    TopologyId destinationId = vertices[destination].Id;
                    if (origin == destination || (vertices[origin].Position - vertices[destination].Position).Magnitude < minimumEdgeLength)
                    { error = "Face " + face.Id + " contains a zero-length or too-short edge."; return false; }

                    DirectedTopologyKey directedKey = new DirectedTopologyKey(originId.Value, destinationId.Value);
                    UndirectedTopologyKey pair = new UndirectedTopologyKey(originId.Value, destinationId.Value);
                    int edgeIndex;
                    int twin = -1;
                    if (!edgeByPair.TryGetValue(pair, out edgeIndex))
                    {
                        HalfEdgeEdgeData oldEdge;
                        bool hadOldEdge = oldEdges.TryGetValue(pair, out oldEdge);
                        TopologyId edgeId = hadOldEdge ? oldEdge.Id : allocator.Next();
                        if (!allIds.Add(edgeId)) { error = "Edge stable ID collided with another topology element."; return false; }
                        edges.Add(new HalfEdgeEdgeData(edgeId, halfEdges.Count, -1,
                            hadOldEdge ? oldEdge.CreaseWeight : 0f,
                            hadOldEdge && oldEdge.IsSharp, false, hadOldEdge && oldEdge.IsSeam, hadOldEdge ? oldEdge.TagMask : 0U));
                        edgeIndex = edges.Count - 1;
                        edgeByPair.Add(pair, edgeIndex);
                    }
                    else
                    {
                        HalfEdgeEdgeData existingEdge = edges[edgeIndex];
                        if (existingEdge.HalfEdgeB >= 0)
                        { error = "Non-manifold edge " + originId + " - " + destinationId + " has more than two incident faces."; return false; }
                        int primaryIndex = existingEdge.HalfEdgeA;
                        HalfEdgeData primary = halfEdges[primaryIndex];
                        TopologyId primaryOrigin = vertices[primary.OriginVertex].Id;
                        TopologyId primaryDestination = vertices[halfEdges[primary.Next].OriginVertex].Id;
                        if (primaryOrigin != destinationId || primaryDestination != originId)
                        { error = "Adjacent faces use the same edge direction (duplicate directed edge); winding is inconsistent."; return false; }
                        twin = primaryIndex;
                        primary.Twin = halfEdges.Count;
                        halfEdges[primaryIndex] = primary;
                        existingEdge.HalfEdgeB = halfEdges.Count;
                        edges[edgeIndex] = existingEdge;
                    }

                    TopologyId halfEdgeId;
                    if (!oldHalfEdgeIds.TryGetValue(directedKey, out halfEdgeId)) halfEdgeId = allocator.Next();
                    else allocator.ReserveAbove(halfEdgeId);
                    if (!allIds.Add(halfEdgeId)) { error = "Half-edge stable ID collided with another topology element."; return false; }
                    HalfEdgeData data = new HalfEdgeData(halfEdgeId, origin, twin,
                        first + (c + 1) % degree, first + (c - 1 + degree) % degree, f, edgeIndex);
                    halfEdges.Add(data);
                    HalfEdgeVertexData vertex = vertices[origin];
                    if (vertex.OutgoingHalfEdge < 0) { vertex.OutgoingHalfEdge = halfEdges.Count - 1; vertices[origin] = vertex; }
                }
            }

            // Second pass: make a real exterior twin for every open edge.
            for (int edgeIndex = 0; edgeIndex < edges.Count; edgeIndex++)
            {
                HalfEdgeEdgeData edge = edges[edgeIndex];
                if (edge.HalfEdgeB >= 0) continue;
                int interiorIndex = edge.HalfEdgeA;
                HalfEdgeData interior = halfEdges[interiorIndex];
                int destination = halfEdges[interior.Next].OriginVertex;
                TopologyId fromId = vertices[destination].Id;
                TopologyId toId = vertices[interior.OriginVertex].Id;
                DirectedTopologyKey boundaryKey = new DirectedTopologyKey(fromId.Value, toId.Value);
                TopologyId boundaryId;
                if (!oldHalfEdgeIds.TryGetValue(boundaryKey, out boundaryId)) boundaryId = allocator.Next();
                else allocator.ReserveAbove(boundaryId);
                if (!allIds.Add(boundaryId)) { error = "Boundary half-edge stable ID collided with another topology element."; return false; }

                int boundaryIndex = halfEdges.Count;
                halfEdges.Add(new HalfEdgeData(boundaryId, destination, interiorIndex, -1, -1, -1, edgeIndex));
                interior.Twin = boundaryIndex;
                halfEdges[interiorIndex] = interior;
                edge.HalfEdgeB = boundaryIndex;
                edge.IsBoundary = true;
                edges[edgeIndex] = edge;
            }

            // Third pass: link exterior half-edges into boundary loops. A manifold boundary vertex
            // must have exactly one outgoing exterior half-edge.
            Dictionary<int, int> boundaryOutgoingByVertex = new Dictionary<int, int>();
            for (int i = 0; i < halfEdges.Count; i++)
            {
                HalfEdgeData h = halfEdges[i];
                if (!h.IsBoundary) continue;
                if (boundaryOutgoingByVertex.ContainsKey(h.OriginVertex))
                { error = "Non-manifold boundary vertex (bow-tie/disconnected face fan) " + vertices[h.OriginVertex].Id + " has multiple outgoing boundary half-edges."; return false; }
                boundaryOutgoingByVertex.Add(h.OriginVertex, i);
            }

            for (int i = 0; i < halfEdges.Count; i++)
            {
                HalfEdgeData boundary = halfEdges[i];
                if (!boundary.IsBoundary) continue;
                int destination = halfEdges[boundary.Twin].OriginVertex;
                int next;
                if (!boundaryOutgoingByVertex.TryGetValue(destination, out next))
                { error = "Boundary loop is open at vertex " + vertices[destination].Id + "."; return false; }
                boundary.Next = next;
                halfEdges[i] = boundary;
            }
            for (int i = 0; i < halfEdges.Count; i++)
            {
                HalfEdgeData boundary = halfEdges[i];
                if (!boundary.IsBoundary) continue;
                HalfEdgeData next = halfEdges[boundary.Next];
                if (next.Previous >= 0 && next.Previous != i)
                { error = "Boundary vertex has more than one incoming boundary half-edge."; return false; }
                next.Previous = i;
                halfEdges[boundary.Next] = next;
            }

            long revision = previous == null ? 1L : checked(previous.Revision + 1L);
            mesh = new HalfEdgeMesh(vertices.ToArray(), halfEdges.ToArray(), edges.ToArray(), faces.ToArray(), revision);
            TopologyTolerancePolicy tolerance = TopologyTolerancePolicy.FromBounds(GetBounds(vertices));
            report = HalfEdgeTopologyValidator.Validate(mesh, false, minimumEdgeLength, tolerance.MinimumFaceArea);
            if (!report.IsValid)
            {
                error = report.ToSummary();
                mesh = null;
                return false;
            }
            return true;
        }

        internal static KernelBounds3 GetBounds(IList<HalfEdgeVertexData> vertices)
        {
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < vertices.Count; i++)
                bounds = bounds.IsValid ? bounds.Encapsulate(vertices[i].Position) : new KernelBounds3(vertices[i].Position, vertices[i].Position);
            return bounds;
        }

        internal static float GetScaleAwareMinimumEdgeLength(IList<TopologyVertexRecord> vertices)
        {
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < vertices.Count; i++)
                bounds = bounds.IsValid ? bounds.Encapsulate(vertices[i].Position) : new KernelBounds3(vertices[i].Position, vertices[i].Position);
            return TopologyTolerancePolicy.FromBounds(bounds).MinimumEdgeLength;
        }

        internal static List<TopologyVertexRecord> ToVertexRecords(HalfEdgeMesh mesh)
        {
            List<TopologyVertexRecord> result = new List<TopologyVertexRecord>(mesh.VertexCount);
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                HalfEdgeVertexData v = mesh.GetVertex(i);
                result.Add(new TopologyVertexRecord(v.Id, v.Position, v.SeamGroup));
            }
            return result;
        }

        internal static List<TopologyFaceRecord> ToFaceRecords(HalfEdgeMesh mesh)
        {
            List<TopologyFaceRecord> result = new List<TopologyFaceRecord>(mesh.FaceCount);
            for (int i = 0; i < mesh.FaceCount; i++)
            {
                HalfEdgeFaceData f = mesh.GetFace(i);
                result.Add(new TopologyFaceRecord(f.Id, mesh.GetFaceVertexIds(i), f.MaterialSlot, f.PanelId, f.SmoothingGroup, f.ZoneId, f.PartRoleId, f.TagMask));
            }
            return result;
        }

        internal static TopologyIdAllocator CreateAllocatorAfter(HalfEdgeMesh mesh)
        {
            TopologyId max = mesh.FindNextIdFloor();
            TopologyIdAllocator allocator = new TopologyIdAllocator();
            allocator.ReserveAbove(max);
            return allocator;
        }

        internal static bool BuildOrThrow(List<TopologyVertexRecord> vertices, List<TopologyFaceRecord> faces,
            HalfEdgeMesh previous, TopologyIdAllocator allocator, out HalfEdgeMesh result)
        {
            TopologyValidationReport report;
            string error;
            float minimumEdgeLength = GetScaleAwareMinimumEdgeLength(vertices);
            if (!TryBuildFromRecords(vertices, faces, previous, allocator, minimumEdgeLength, out result, out report, out error))
                throw new InvalidOperationException("Topology operation rejected: " + error);
            return true;
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
