using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Deterministic topology operations. Each operation creates a new validated mesh; source is never mutated.</summary>
    public static class HalfEdgeMeshOperations
    {

        public static TopologyEditResult SetEdgeCrease(HalfEdgeMesh source, TopologyId edgeId, float creaseWeight, bool isSharp)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!IsFinite(creaseWeight) || creaseWeight < 0f || creaseWeight > 1f)
                throw new ArgumentOutOfRangeException(nameof(creaseWeight));
            if (!source.TryGetEdgeIndex(edgeId, out int edgeIndex)) throw new ArgumentException("Edge ID was not found.", nameof(edgeId));
            HalfEdgeEdgeData[] edges = source.CopyEdges();
            HalfEdgeEdgeData edge = edges[edgeIndex];
            edge.CreaseWeight = creaseWeight;
            edge.IsSharp = isSharp;
            edges[edgeIndex] = edge;
            HalfEdgeMesh result = new HalfEdgeMesh(source.CopyVertices(), source.CopyHalfEdges(), edges,
                source.CopyFaces(), checked(source.Revision + 1L));
            TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(result);
            if (!report.IsValid) throw new InvalidOperationException("Crease edit rejected: " + report.ToSummary());
            return new TopologyEditResult(result, BuildIdentityRemap(source, result), report);
        }

        public static TopologyEditResult MarkHardEdge(HalfEdgeMesh source, TopologyId edgeId, bool isHard)
        {
            return SetEdgeCrease(source, edgeId, isHard ? 1f : 0f, isHard);
        }

        public static TopologyEditResult MarkSeam(HalfEdgeMesh source, TopologyId edgeId, bool isSeam)
        {
            return SetEdgeSeam(source, edgeId, isSeam);
        }

        public static TopologyEditResult SetEdgeTagMask(HalfEdgeMesh source, TopologyId edgeId, uint tagMask)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            int index; if (!source.TryGetEdgeIndex(edgeId, out index)) throw new ArgumentException("Edge ID was not found.", nameof(edgeId));
            HalfEdgeEdgeData[] edges = source.CopyEdges(); HalfEdgeEdgeData edge = edges[index]; edge.TagMask = tagMask; edges[index] = edge;
            HalfEdgeMesh result = new HalfEdgeMesh(source.CopyVertices(), source.CopyHalfEdges(), edges, source.CopyFaces(), checked(source.Revision + 1L));
            TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(result);
            if (!report.IsValid) throw new InvalidOperationException("Edge tag edit rejected: " + report.ToSummary());
            return new TopologyEditResult(result, BuildIdentityRemap(source, result), report);
        }

        public static TopologyEditResult SetVertexSeamGroup(HalfEdgeMesh source, TopologyId vertexId, int seamGroup)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (seamGroup < 0) throw new ArgumentOutOfRangeException(nameof(seamGroup));
            int index; if (!source.TryGetVertexIndex(vertexId, out index)) throw new ArgumentException("Vertex ID was not found.", nameof(vertexId));
            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source); vertices[index].SeamGroup = seamGroup;
            return Rebuild(source, vertices, HalfEdgeMeshBuilder.ToFaceRecords(source), null);
        }

        public static TopologyEditResult SetEdgeSeam(HalfEdgeMesh source, TopologyId edgeId, bool isSeam)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!source.TryGetEdgeIndex(edgeId, out int edgeIndex)) throw new ArgumentException("Edge ID was not found.", nameof(edgeId));
            HalfEdgeEdgeData[] edges = source.CopyEdges();
            HalfEdgeEdgeData edge = edges[edgeIndex]; edge.IsSeam = isSeam; edges[edgeIndex] = edge;
            HalfEdgeMesh result = new HalfEdgeMesh(source.CopyVertices(), source.CopyHalfEdges(), edges, source.CopyFaces(), checked(source.Revision + 1L));
            TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(result);
            if (!report.IsValid) throw new InvalidOperationException("Seam edit rejected: " + report.ToSummary());
            return new TopologyEditResult(result, BuildIdentityRemap(source, result), report);
        }

        /// <summary>
        /// Moves multiple existing vertices in one immutable topology rebuild. All positions are
        /// validated before rebuilding, and stable vertex/face identities are preserved.
        /// </summary>
        public static TopologyEditResult MoveVertices(HalfEdgeMesh source,
            IDictionary<TopologyId, KernelVector3> newPositions)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (newPositions == null) throw new ArgumentNullException(nameof(newPositions));
            if (newPositions.Count == 0) throw new ArgumentException("At least one vertex position is required.", nameof(newPositions));

            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            foreach (KeyValuePair<TopologyId, KernelVector3> entry in newPositions)
            {
                if (!entry.Value.IsFinite)
                    throw new ArgumentException("Replacement position for vertex " + entry.Key + " is not finite.", nameof(newPositions));
                int index;
                if (!source.TryGetVertexIndex(entry.Key, out index))
                    throw new ArgumentException("Vertex ID was not found: " + entry.Key + ".", nameof(newPositions));
                vertices[index].Position = entry.Value;
            }

            return Rebuild(source, vertices, HalfEdgeMeshBuilder.ToFaceRecords(source), null);
        }

        public static TopologyEditResult MoveVertex(HalfEdgeMesh source, TopologyId vertexId, KernelVector3 newPosition)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!newPosition.IsFinite) throw new ArgumentException("New vertex position must be finite.", nameof(newPosition));
            int index;
            if (!source.TryGetVertexIndex(vertexId, out index)) throw new ArgumentException("Vertex ID was not found.", nameof(vertexId));
            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            vertices[index].Position = newPosition;
            return Rebuild(source, vertices, HalfEdgeMeshBuilder.ToFaceRecords(source), null);
        }

        /// <summary>
        /// Welds two boundary loops that already belong to the same mesh. The loops must have
        /// equal vertex counts and coincident corresponding positions. The second loop is mapped
        /// in reverse-cyclic order onto the first loop, preserving the first loop's vertex IDs.
        /// No faces are added, removed, or ignored.
        /// </summary>
        public static TopologyEditResult WeldCoincidentBoundaryLoops(HalfEdgeMesh source,
            int boundaryLoopA, int boundaryLoopB, float maximumPairDistance, int alignmentOffset = -1)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!IsFinite(maximumPairDistance) || maximumPairDistance <= 0f)
                throw new ArgumentOutOfRangeException(nameof(maximumPairDistance));
            if (boundaryLoopA < 0 || boundaryLoopB < 0 || boundaryLoopA == boundaryLoopB)
                throw new ArgumentOutOfRangeException(nameof(boundaryLoopA), "Two distinct non-negative loop indices are required.");

            string boundaryError;
            List<BoundaryLoop> loops = source.GetBoundaryLoops(out boundaryError);
            if (loops == null) throw new InvalidOperationException("Boundary enumeration failed: " + boundaryError);
            if (boundaryLoopA >= loops.Count || boundaryLoopB >= loops.Count)
                throw new ArgumentOutOfRangeException(nameof(boundaryLoopA), "Boundary loop index is outside the current mesh loop list.");

            BoundaryLoop loopA = loops[boundaryLoopA];
            BoundaryLoop loopB = loops[boundaryLoopB];
            int count = loopA.VertexIds.Count;
            if (count < 3 || loopB.VertexIds.Count != count)
                throw new InvalidOperationException("Same-mesh boundary loops must have the same count of at least three vertices.");
            if (alignmentOffset < -1 || alignmentOffset >= count)
                throw new ArgumentOutOfRangeException(nameof(alignmentOffset));

            var idsA = new HashSet<TopologyId>(loopA.VertexIds);
            for (int i = 0; i < count; i++)
                if (idsA.Contains(loopB.VertexIds[i]))
                    throw new InvalidOperationException("The selected boundary loops share vertex identities and are not disjoint loops.");

            int start = alignmentOffset >= 0 ? alignmentOffset : 0;
            int end = alignmentOffset >= 0 ? alignmentOffset + 1 : count;
            int bestOffset = -1;
            double bestScore = double.PositiveInfinity;
            float bestMaximum = 0f;
            for (int offset = start; offset < end; offset++)
            {
                double score = 0d;
                float maximum = 0f;
                bool within = true;
                for (int i = 0; i < count; i++)
                {
                    int j = Mod(offset - i, count);
                    if (!source.TryGetVertexPosition(loopA.VertexIds[i], out KernelVector3 a) ||
                        !source.TryGetVertexPosition(loopB.VertexIds[j], out KernelVector3 b))
                        throw new InvalidOperationException("A boundary-loop vertex ID could not be resolved.");
                    float distance = (a - b).Magnitude;
                    if (!IsFinite(distance)) throw new InvalidOperationException("A boundary correspondence has a non-finite distance.");
                    score += (double)distance * distance;
                    maximum = Math.Max(maximum, distance);
                    if (distance > maximumPairDistance) within = false;
                }
                if (within && score < bestScore)
                {
                    bestScore = score;
                    bestMaximum = maximum;
                    bestOffset = offset;
                }
            }
            if (bestOffset < 0)
                throw new InvalidOperationException("No reverse-cyclic same-mesh boundary correspondence is within MaximumPairDistance=" + maximumPairDistance + ".");

            var mapB = new Dictionary<TopologyId, TopologyId>(count);
            var removeVertices = new HashSet<TopologyId>(loopB.VertexIds);
            for (int i = 0; i < count; i++)
                mapB.Add(loopB.VertexIds[Mod(bestOffset - i, count)], loopA.VertexIds[i]);

            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            vertices.RemoveAll(v => removeVertices.Contains(v.Id));
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            for (int f = 0; f < faces.Count; f++)
            {
                TopologyFaceRecord face = faces[f];
                var seen = new HashSet<TopologyId>();
                for (int c = 0; c < face.VertexIds.Length; c++)
                {
                    if (mapB.TryGetValue(face.VertexIds[c], out TopologyId survivor))
                        face.VertexIds[c] = survivor;
                    if (!seen.Add(face.VertexIds[c]))
                        throw new InvalidOperationException("Boundary weld would collapse face " + face.Id + " by mapping repeated corners.");
                }
            }

            TopologyEditResult result = Rebuild(source, vertices, faces, null);
            if (result == null || result.Mesh == null || !result.Validation.IsValid)
                throw new InvalidOperationException("Same-mesh boundary weld failed topology validation.");
            List<BoundaryLoop> remaining = result.Mesh.GetBoundaryLoops(out boundaryError);
            if (remaining == null)
                throw new InvalidOperationException("Could not inspect boundary loops after same-mesh weld: " + boundaryError);
            if (remaining.Count != loops.Count - 2)
                throw new InvalidOperationException("Same-mesh boundary weld changed the open-loop count unexpectedly. Expected " + (loops.Count - 2) + ", got " + remaining.Count + ".");
            return result;
        }

        private static int Mod(int value, int modulus)
        {
            int result = value % modulus;
            return result < 0 ? result + modulus : result;
        }

        public static TopologyEditResult SplitEdge(HalfEdgeMesh source, TopologyId edgeId)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            int edgeIndex;
            if (!source.TryGetEdgeIndex(edgeId, out edgeIndex)) throw new ArgumentException("Edge ID was not found.", nameof(edgeId));
            HalfEdgeEdgeData edge = source.GetEdge(edgeIndex);
            HalfEdgeData halfEdge = source.GetHalfEdge(edge.HalfEdgeA);
            TopologyId a = source.GetVertex(halfEdge.OriginVertex).Id;
            TopologyId b = source.GetVertex(source.GetHalfEdge(halfEdge.Next).OriginVertex).Id;
            KernelVector3 pa, pb;
            source.TryGetVertexPosition(a, out pa); source.TryGetVertexPosition(b, out pb);

            TopologyIdAllocator allocator = HalfEdgeMeshBuilder.CreateAllocatorAfter(source);
            TopologyId midpointId = allocator.Next();
            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            int seamA = source.GetVertex(halfEdge.OriginVertex).SeamGroup;
            int seamB = source.GetVertex(source.GetHalfEdge(halfEdge.Next).OriginVertex).SeamGroup;
            vertices.Add(new TopologyVertexRecord(midpointId, (pa + pb) * 0.5f, seamA == seamB ? seamA : 0));
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            for (int f = 0; f < faces.Count; f++)
            {
                List<TopologyId> loop = new List<TopologyId>();
                TopologyId[] oldLoop = faces[f].VertexIds;
                for (int c = 0; c < oldLoop.Length; c++)
                {
                    TopologyId current = oldLoop[c];
                    TopologyId next = oldLoop[(c + 1) % oldLoop.Length];
                    loop.Add(current);
                    if ((current == a && next == b) || (current == b && next == a)) loop.Add(midpointId);
                }
                faces[f].VertexIds = loop.ToArray();
            }

            HalfEdgeMesh resultMesh;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.TryBuildFromRecords(vertices, faces, source, allocator, HalfEdgeMeshBuilder.GetScaleAwareMinimumEdgeLength(vertices),
                out resultMesh, out report, out error)) throw new InvalidOperationException("SplitEdge failed: " + error);
            TopologyIdRemap remap = BuildIdentityRemap(source, resultMesh);
            List<TopologyId> splitTargets = FindEdgesBetween(resultMesh, a, midpointId, b);
            remap.SetTargets(edgeId, splitTargets.ToArray());
            remap.SetTargets(midpointId, new[] { midpointId });
            return new TopologyEditResult(resultMesh, remap, report);
        }

        public static TopologyEditResult ExtrudeFace(HalfEdgeMesh source, TopologyId faceId, float distance)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!IsFinite(distance) || distance <= 0f) throw new ArgumentOutOfRangeException(nameof(distance), "Extrusion distance must be finite and positive.");
            int faceIndex;
            if (!source.TryGetFaceIndex(faceId, out faceIndex)) throw new ArgumentException("Face ID was not found.", nameof(faceId));
            KernelVector3 normal = source.GetFaceNormal(faceIndex);
            if (normal.SqrMagnitude <= 0.999f) throw new InvalidOperationException("Cannot extrude a degenerate face.");

            TopologyId[] oldLoop = source.GetFaceVertexIds(faceIndex);
            TopologyIdAllocator allocator = HalfEdgeMeshBuilder.CreateAllocatorAfter(source);
            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            Dictionary<TopologyId, TopologyId> extruded = new Dictionary<TopologyId, TopologyId>();
            for (int i = 0; i < oldLoop.Length; i++)
            {
                KernelVector3 p;
                source.TryGetVertexPosition(oldLoop[i], out p);
                TopologyId id = allocator.Next();
                extruded.Add(oldLoop[i], id);
                int oldVertexIndex; source.TryGetVertexIndex(oldLoop[i], out oldVertexIndex);
                vertices.Add(new TopologyVertexRecord(id, p + normal * distance, source.GetVertex(oldVertexIndex).SeamGroup));
            }

            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            faces[faceIndex].VertexIds = MapLoop(oldLoop, extruded);
            for (int i = 0; i < oldLoop.Length; i++)
            {
                int next = (i + 1) % oldLoop.Length;
                TopologyId[] side = { oldLoop[i], oldLoop[next], extruded[oldLoop[next]], extruded[oldLoop[i]] };
                faces.Add(new TopologyFaceRecord(allocator.Next(), side,
                    source.GetFace(faceIndex).MaterialSlot, source.GetFace(faceIndex).PanelId, source.GetFace(faceIndex).SmoothingGroup,
                    source.GetFace(faceIndex).ZoneId, source.GetFace(faceIndex).PartRoleId, source.GetFace(faceIndex).TagMask));
            }
            return Rebuild(source, vertices, faces, allocator);
        }

        /// <summary>Creates a proportional inset towards the face centroid. This GK0 operation is not a constant-width offset.</summary>
        public static TopologyEditResult InsetFaceTowardsCentroid(HalfEdgeMesh source, TopologyId faceId, float amount)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!IsFinite(amount) || amount <= 0f || amount >= 0.49f)
                throw new ArgumentOutOfRangeException(nameof(amount), "Inset fraction must be greater than zero and less than 0.49.");
            int faceIndex;
            if (!source.TryGetFaceIndex(faceId, out faceIndex)) throw new ArgumentException("Face ID was not found.", nameof(faceId));
            TopologyId[] oldLoop = source.GetFaceVertexIds(faceIndex);
            KernelVector3 centroid = KernelVector3.Zero;
            for (int i = 0; i < oldLoop.Length; i++)
            {
                KernelVector3 p; source.TryGetVertexPosition(oldLoop[i], out p); centroid += p;
            }
            centroid /= oldLoop.Length;

            TopologyIdAllocator allocator = HalfEdgeMeshBuilder.CreateAllocatorAfter(source);
            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            Dictionary<TopologyId, TopologyId> inset = new Dictionary<TopologyId, TopologyId>();
            for (int i = 0; i < oldLoop.Length; i++)
            {
                KernelVector3 p; source.TryGetVertexPosition(oldLoop[i], out p);
                TopologyId id = allocator.Next();
                inset.Add(oldLoop[i], id);
                int oldVertexIndex; source.TryGetVertexIndex(oldLoop[i], out oldVertexIndex);
                vertices.Add(new TopologyVertexRecord(id, KernelVector3.Lerp(p, centroid, amount), source.GetVertex(oldVertexIndex).SeamGroup));
            }
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            faces[faceIndex].VertexIds = MapLoop(oldLoop, inset);
            for (int i = 0; i < oldLoop.Length; i++)
            {
                int next = (i + 1) % oldLoop.Length;
                TopologyId[] band = { oldLoop[i], oldLoop[next], inset[oldLoop[next]], inset[oldLoop[i]] };
                faces.Add(new TopologyFaceRecord(allocator.Next(), band,
                    source.GetFace(faceIndex).MaterialSlot, source.GetFace(faceIndex).PanelId, source.GetFace(faceIndex).SmoothingGroup,
                    source.GetFace(faceIndex).ZoneId, source.GetFace(faceIndex).PartRoleId, source.GetFace(faceIndex).TagMask));
            }
            return Rebuild(source, vertices, faces, allocator);
        }

        /// <summary>Mirrors a one-sided surface using the model-scale weld tolerance.</summary>
        public static TopologyEditResult MirrorAndWeld(HalfEdgeMesh source, KernelVector3 planePoint,
            KernelVector3 planeNormal)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return MirrorAndWeld(source, planePoint, planeNormal, TopologyTolerancePolicy.FromMesh(source).Weld);
        }

        /// <summary>Mirrors a one-sided surface across a plane and welds vertices lying on the seam within tolerance.</summary>
        public static TopologyEditResult MirrorAndWeld(HalfEdgeMesh source, KernelVector3 planePoint,
            KernelVector3 planeNormal, float weldTolerance)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!planePoint.IsFinite || !planeNormal.IsFinite) throw new ArgumentException("Mirror plane must be finite.");
            if (!IsFinite(weldTolerance) || weldTolerance <= 0f) throw new ArgumentOutOfRangeException(nameof(weldTolerance));
            KernelVector3 n = planeNormal.Normalized;
            if (n.SqrMagnitude < 0.999f) throw new ArgumentException("Mirror plane normal must be non-zero.", nameof(planeNormal));

            // Mirror-and-weld is defined for a surface that has an explicit open seam on the mirror plane.
            // A merely one-sided closed/disconnected surface would mirror without actually welding anything.
            bool hasBoundarySeam = false;
            for (int e = 0; e < source.EdgeCount; e++)
            {
                HalfEdgeEdgeData sourceEdge = source.GetEdge(e);
                if (!sourceEdge.IsBoundary) continue;
                HalfEdgeData boundaryHalfEdge = source.GetHalfEdge(sourceEdge.HalfEdgeA);
                int destinationIndex = source.GetHalfEdge(boundaryHalfEdge.Next).OriginVertex;
                KernelVector3 startPoint = source.GetVertex(boundaryHalfEdge.OriginVertex).Position;
                KernelVector3 endPoint = source.GetVertex(destinationIndex).Position;
                float startDistance = Math.Abs(KernelVector3.Dot(startPoint - planePoint, n));
                float endDistance = Math.Abs(KernelVector3.Dot(endPoint - planePoint, n));
                if (startDistance <= weldTolerance && endDistance <= weldTolerance)
                { hasBoundarySeam = true; break; }
            }
            if (!hasBoundarySeam)
                throw new InvalidOperationException("MirrorAndWeld requires at least one boundary edge lying on the mirror plane.");

            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            TopologyIdAllocator allocator = HalfEdgeMeshBuilder.CreateAllocatorAfter(source);
            Dictionary<TopologyId, TopologyId> mirrorIds = new Dictionary<TopologyId, TopologyId>();
            for (int i = 0; i < source.VertexCount; i++)
            {
                HalfEdgeVertexData v = source.GetVertex(i);
                float signed = KernelVector3.Dot(v.Position - planePoint, n);
                if (signed < -weldTolerance)
                    throw new InvalidOperationException("MirrorAndWeld requires a one-sided source mesh; vertex " + v.Id + " lies behind the mirror plane.");
                if (Math.Abs(signed) <= weldTolerance) mirrorIds[v.Id] = v.Id;
                else
                {
                    TopologyId mirroredId = allocator.Next();
                    mirrorIds[v.Id] = mirroredId;
                    KernelVector3 reflected = v.Position - n * (2f * signed);
                    int sourceVertexIndex; source.TryGetVertexIndex(v.Id, out sourceVertexIndex);
                    vertices.Add(new TopologyVertexRecord(mirroredId, reflected, source.GetVertex(sourceVertexIndex).SeamGroup));
                }
            }

            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            int sourceFaceCount = faces.Count;
            for (int f = 0; f < sourceFaceCount; f++)
            {
                TopologyFaceRecord face = faces[f];
                bool entirelyOnPlane = true;
                for (int c = 0; c < face.VertexIds.Length; c++)
                {
                    KernelVector3 p; source.TryGetVertexPosition(face.VertexIds[c], out p);
                    if (Math.Abs(KernelVector3.Dot(p - planePoint, n)) > weldTolerance)
                    { entirelyOnPlane = false; break; }
                }
                if (entirelyOnPlane) continue;
                TopologyId[] mirroredLoop = new TopologyId[face.VertexIds.Length];
                for (int c = 0; c < face.VertexIds.Length; c++)
                    mirroredLoop[c] = mirrorIds[face.VertexIds[face.VertexIds.Length - 1 - c]];
                faces.Add(new TopologyFaceRecord(allocator.Next(), mirroredLoop, face.MaterialSlot, face.PanelId, face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
            }
            return Rebuild(source, vertices, faces, allocator);
        }

        /// <summary>Removes one face and compacts orphaned vertices. Removing the final face is not supported by this surface-mesh builder.</summary>
        /// <summary>Adds a polygon using existing vertex IDs. Isolated vertices are not valid authoring topology.</summary>
        public static TopologyEditResult AddFace(HalfEdgeMesh source, IList<TopologyId> vertexIds,
            int materialSlot = 0, int panelId = 0, int smoothingGroup = 0, int zoneId = 0,
            int partRoleId = 0, uint tagMask = 0U)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (vertexIds == null) throw new ArgumentNullException(nameof(vertexIds));
            if (vertexIds.Count < 3) throw new ArgumentException("A face requires at least three vertex IDs.", nameof(vertexIds));
            if (materialSlot < 0 || panelId < 0 || smoothingGroup < 0 || zoneId < 0 || partRoleId < 0)
                throw new ArgumentOutOfRangeException(nameof(materialSlot), "Face material/panel/smoothing/zone/role values must be non-negative.");
            TopologyId[] copied = new TopologyId[vertexIds.Count];
            HashSet<TopologyId> unique = new HashSet<TopologyId>();
            for (int i = 0; i < vertexIds.Count; i++)
            {
                if (!source.ContainsVertexId(vertexIds[i])) throw new ArgumentException("Face references an unknown vertex ID " + vertexIds[i] + ".", nameof(vertexIds));
                if (!unique.Add(vertexIds[i])) throw new ArgumentException("Face repeats vertex ID " + vertexIds[i] + ".", nameof(vertexIds));
                copied[i] = vertexIds[i];
            }
            TopologyIdAllocator allocator = HalfEdgeMeshBuilder.CreateAllocatorAfter(source);
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            faces.Add(new TopologyFaceRecord(allocator.Next(), copied, materialSlot, panelId, smoothingGroup, zoneId, partRoleId, tagMask));
            return Rebuild(source, HalfEdgeMeshBuilder.ToVertexRecords(source), faces, allocator);
        }

        public static TopologyEditResult RemoveFace(HalfEdgeMesh source, TopologyId faceId)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            int faceIndex; if (!source.TryGetFaceIndex(faceId, out faceIndex)) throw new ArgumentException("Face ID was not found.", nameof(faceId));
            if (source.FaceCount <= 1) throw new InvalidOperationException("Cannot remove the final face; an empty topology document is not represented by HalfEdgeMesh.");
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source); faces.RemoveAt(faceIndex);
            return Rebuild(source, CollectReferencedVertices(source, faces), faces, null);
        }

        /// <summary>Immutable equivalent of Compact(): rebuilds active topology without orphaned vertices while preserving surviving stable IDs.</summary>
        public static TopologyEditResult Compact(HalfEdgeMesh source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            return Rebuild(source, CollectReferencedVertices(source, faces), faces, null);
        }

        public static TopologyEditResult ReverseFace(HalfEdgeMesh source, TopologyId faceId)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            int faceIndex; if (!source.TryGetFaceIndex(faceId, out faceIndex)) throw new ArgumentException("Face ID was not found.", nameof(faceId));
            // Reversing one face in a connected manifold would make all shared edges inconsistent.
            // Therefore this command reverses the complete connected face component containing the selection.
            HashSet<int> component = GetConnectedFaceComponent(source, faceIndex);
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            for (int i = 0; i < faces.Count; i++) if (component.Contains(i)) Array.Reverse(faces[i].VertexIds);
            return Rebuild(source, HalfEdgeMeshBuilder.ToVertexRecords(source), faces, null);
        }

        public static TopologyEditResult FlipNormals(HalfEdgeMesh source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            for (int i = 0; i < faces.Count; i++) Array.Reverse(faces[i].VertexIds);
            return Rebuild(source, HalfEdgeMeshBuilder.ToVertexRecords(source), faces, null);
        }

        public enum WeldMode { TopologicalOnly = 0, ByPosition = 1, ByPositionAndNormal = 2, ByPositionAndSeamGroup = 3 }

        /// <summary>Scale-aware convenience overload. Relative epsilon is multiplied by the mesh bounds diagonal.</summary>
        public static TopologyEditResult WeldVerticesRelative(HalfEdgeMesh source, float relativeEpsilon,
            WeldMode mode = WeldMode.ByPosition, float normalAngleDegrees = 30f)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!IsFinite(relativeEpsilon) || relativeEpsilon <= 0f) throw new ArgumentOutOfRangeException(nameof(relativeEpsilon));
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < source.VertexCount; i++)
            {
                KernelVector3 position = source.GetVertex(i).Position;
                bounds = bounds.IsValid ? bounds.Encapsulate(position) : new KernelBounds3(position, position);
            }
            float diagonal = bounds.DiagonalLength;
            if (!IsFinite(diagonal) || diagonal <= 0f) throw new InvalidOperationException("Cannot derive a weld tolerance from degenerate mesh bounds.");
            return WeldVertices(source, Math.Max(diagonal * relativeEpsilon, 1e-12f), mode, normalAngleDegrees);
        }

        public static TopologyEditResult WeldVertices(HalfEdgeMesh source, float epsilon, WeldMode mode = WeldMode.ByPosition, float normalAngleDegrees = 30f)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!IsFinite(epsilon) || epsilon <= 0f) throw new ArgumentOutOfRangeException(nameof(epsilon));
            if (!Enum.IsDefined(typeof(WeldMode), mode)) throw new ArgumentOutOfRangeException(nameof(mode));
            if (!IsFinite(normalAngleDegrees) || normalAngleDegrees < 0f || normalAngleDegrees > 180f) throw new ArgumentOutOfRangeException(nameof(normalAngleDegrees));
            if (mode == WeldMode.TopologicalOnly)
                return new TopologyEditResult(source, BuildIdentityRemap(source, source), HalfEdgeTopologyValidator.Validate(source));

            int count = source.VertexCount;
            int[] parent = new int[count]; for (int i = 0; i < count; i++) parent[i] = i;
            Dictionary<SpatialCell, List<int>> cells = new Dictionary<SpatialCell, List<int>>();
            KernelVector3[] vertexNormals = mode == WeldMode.ByPositionAndNormal ? CalculateVertexNormals(source) : null;
            float normalCos = (float)Math.Cos(normalAngleDegrees * Math.PI / 180.0);
            for (int i = 0; i < count; i++)
            {
                KernelVector3 p = source.GetVertex(i).Position; SpatialCell cell = SpatialCell.From(p, epsilon);
                for (int x = -1; x <= 1; x++) for (int y = -1; y <= 1; y++) for (int z = -1; z <= 1; z++)
                {
                    List<int> candidates; if (!cells.TryGetValue(cell.Offset(x, y, z), out candidates)) continue;
                    for (int k = 0; k < candidates.Count; k++)
                    {
                        int j = candidates[k]; KernelVector3 q = source.GetVertex(j).Position;
                        if ((p - q).SqrMagnitude > epsilon * epsilon) continue;
                        if (mode == WeldMode.ByPositionAndSeamGroup && source.GetVertex(i).SeamGroup != source.GetVertex(j).SeamGroup) continue;
                        if (mode == WeldMode.ByPositionAndNormal && KernelVector3.Dot(vertexNormals[i], vertexNormals[j]) < normalCos) continue;
                        Union(parent, i, j);
                    }
                }
                List<int> bucket; if (!cells.TryGetValue(cell, out bucket)) { bucket = new List<int>(); cells.Add(cell, bucket); } bucket.Add(i);
            }

            List<TopologyVertexRecord> vertices = new List<TopologyVertexRecord>();
            TopologyId[] mapped = new TopologyId[count];
            Dictionary<int, TopologyId> canonical = new Dictionary<int, TopologyId>();
            for (int i = 0; i < count; i++)
            {
                int root = Find(parent, i); TopologyId id;
                if (!canonical.TryGetValue(root, out id)) { HalfEdgeVertexData v = source.GetVertex(root); id = v.Id; canonical.Add(root, id); vertices.Add(new TopologyVertexRecord(id, v.Position, v.SeamGroup)); }
                mapped[i] = id;
            }
            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            for (int f = 0; f < faces.Count; f++)
            {
                TopologyId[] loop = faces[f].VertexIds; HashSet<TopologyId> unique = new HashSet<TopologyId>();
                for (int c = 0; c < loop.Length; c++)
                {
                    int oldIndex; if (!source.TryGetVertexIndex(loop[c], out oldIndex)) throw new InvalidOperationException("Weld source face references an unknown vertex.");
                    loop[c] = mapped[oldIndex];
                    if (!unique.Add(loop[c])) throw new InvalidOperationException("Weld would collapse face " + faces[f].Id + " below a simple polygon; operation rejected atomically.");
                }
                faces[f].VertexIds = loop;
            }
            TopologyEditResult rebuilt = Rebuild(source, vertices, faces, null);
            // When several geometrically duplicated edges collapse to one edge, preserve the
            // strongest edge semantics instead of depending on which source edge was encountered first.
            Dictionary<UndirectedTopologyKey, HalfEdgeEdgeData> mergedEdgeAttributes = new Dictionary<UndirectedTopologyKey, HalfEdgeEdgeData>();
            for (int edgeIndex = 0; edgeIndex < source.EdgeCount; edgeIndex++)
            {
                HalfEdgeEdgeData oldEdge = source.GetEdge(edgeIndex);
                HalfEdgeData oldHalfEdge = source.GetHalfEdge(oldEdge.HalfEdgeA);
                int oldA = oldHalfEdge.OriginVertex;
                int oldB = source.GetHalfEdge(oldHalfEdge.Next).OriginVertex;
                TopologyId newA = mapped[oldA];
                TopologyId newB = mapped[oldB];
                if (newA == newB) continue;
                UndirectedTopologyKey key = new UndirectedTopologyKey(newA.Value, newB.Value);
                HalfEdgeEdgeData aggregate;
                if (!mergedEdgeAttributes.TryGetValue(key, out aggregate)) aggregate = oldEdge;
                else
                {
                    aggregate.IsSharp = aggregate.IsSharp || oldEdge.IsSharp;
                    aggregate.IsSeam = aggregate.IsSeam || oldEdge.IsSeam;
                    aggregate.CreaseWeight = Math.Max(aggregate.CreaseWeight, oldEdge.CreaseWeight);
                    aggregate.TagMask |= oldEdge.TagMask;
                }
                mergedEdgeAttributes[key] = aggregate;
            }

            HalfEdgeMesh target = rebuilt.Mesh;
            HalfEdgeEdgeData[] targetEdges = target.CopyEdges();
            bool attributesChanged = false;
            for (int edgeIndex = 0; edgeIndex < target.EdgeCount; edgeIndex++)
            {
                HalfEdgeEdgeData targetEdge = targetEdges[edgeIndex];
                HalfEdgeData targetHalfEdge = target.GetHalfEdge(targetEdge.HalfEdgeA);
                TopologyId a = target.GetVertex(targetHalfEdge.OriginVertex).Id;
                TopologyId b = target.GetVertex(target.GetHalfEdge(targetHalfEdge.Next).OriginVertex).Id;
                HalfEdgeEdgeData aggregate;
                if (!mergedEdgeAttributes.TryGetValue(new UndirectedTopologyKey(a.Value, b.Value), out aggregate)) continue;
                targetEdge.IsSharp = aggregate.IsSharp;
                targetEdge.IsSeam = aggregate.IsSeam;
                targetEdge.CreaseWeight = aggregate.CreaseWeight;
                targetEdge.TagMask = aggregate.TagMask;
                targetEdges[edgeIndex] = targetEdge;
                attributesChanged = true;
            }
            if (!attributesChanged)
                return new TopologyEditResult(rebuilt.Mesh, BuildWeldRemap(source, rebuilt.Mesh, mapped), rebuilt.Validation);
            HalfEdgeMesh withMergedAttributes = new HalfEdgeMesh(target.CopyVertices(), target.CopyHalfEdges(),
                targetEdges, target.CopyFaces(), target.Revision);
            TopologyValidationReport mergedReport = HalfEdgeTopologyValidator.Validate(withMergedAttributes);
            if (!mergedReport.IsValid) throw new InvalidOperationException("Weld edge-attribute merge failed validation: " + mergedReport.ToSummary());
            return new TopologyEditResult(withMergedAttributes, BuildWeldRemap(source, withMergedAttributes, mapped), mergedReport);
        }

        private static List<TopologyVertexRecord> CollectReferencedVertices(HalfEdgeMesh source, List<TopologyFaceRecord> faces)
        {
            HashSet<TopologyId> used = new HashSet<TopologyId>();
            for (int f = 0; f < faces.Count; f++) for (int c = 0; c < faces[f].VertexIds.Length; c++) used.Add(faces[f].VertexIds[c]);
            List<TopologyVertexRecord> result = new List<TopologyVertexRecord>();
            for (int i = 0; i < source.VertexCount; i++)
            { HalfEdgeVertexData v = source.GetVertex(i); if (used.Contains(v.Id)) result.Add(new TopologyVertexRecord(v.Id, v.Position, v.SeamGroup)); }
            return result;
        }

        private static HashSet<int> GetConnectedFaceComponent(HalfEdgeMesh source, int seedFace)
        {
            HashSet<int> result = new HashSet<int>(); Queue<int> queue = new Queue<int>(); result.Add(seedFace); queue.Enqueue(seedFace);
            while (queue.Count > 0)
            {
                int f = queue.Dequeue(); TopologyId[] neighbors = source.GetAdjacentFaces(f);
                for (int i = 0; i < neighbors.Length; i++) { int index; if (source.TryGetFaceIndex(neighbors[i], out index) && result.Add(index)) queue.Enqueue(index); }
            }
            return result;
        }

        private static KernelVector3[] CalculateVertexNormals(HalfEdgeMesh source)
        {
            KernelVector3[] values = new KernelVector3[source.VertexCount];
            for (int f = 0; f < source.FaceCount; f++)
            {
                KernelVector3 n = source.GetFaceNormal(f); float area = source.GetFaceArea(f); int[] loop = source.GetFaceVertexIndices(f);
                for (int c = 0; c < loop.Length; c++) values[loop[c]] += n * area;
            }
            for (int i = 0; i < values.Length; i++) values[i] = values[i].Normalized;
            return values;
        }

        private static int Find(int[] parent, int value) { while (parent[value] != value) { parent[value] = parent[parent[value]]; value = parent[value]; } return value; }
        private static void Union(int[] parent, int a, int b) { int ra = Find(parent, a), rb = Find(parent, b); if (ra != rb) { if (ra < rb) parent[rb] = ra; else parent[ra] = rb; } }

        private struct SpatialCell : IEquatable<SpatialCell>
        {
            public long X, Y, Z;
            public SpatialCell(long x, long y, long z) { X=x; Y=y; Z=z; }
            public SpatialCell Offset(int x, int y, int z) { return new SpatialCell(checked(X+x), checked(Y+y), checked(Z+z)); }
            public static SpatialCell From(KernelVector3 p, float size)
            {
                double x=Math.Floor((double)p.X/size), y=Math.Floor((double)p.Y/size), z=Math.Floor((double)p.Z/size);
                if (x<long.MinValue+2 || x>long.MaxValue-2 || y<long.MinValue+2 || y>long.MaxValue-2 || z<long.MinValue+2 || z>long.MaxValue-2)
                    throw new ArgumentOutOfRangeException(nameof(p), "Spatial hash coordinate exceeds the supported integer cell range.");
                return new SpatialCell((long)x,(long)y,(long)z);
            }
            public bool Equals(SpatialCell other) { return X==other.X && Y==other.Y && Z==other.Z; }
            public override bool Equals(object obj) { return obj is SpatialCell && Equals((SpatialCell)obj); }
            public override int GetHashCode() { unchecked { int h=X.GetHashCode(); h=(h*397)^Y.GetHashCode(); return (h*397)^Z.GetHashCode(); } }
        }

        private static TopologyEditResult Rebuild(HalfEdgeMesh source, List<TopologyVertexRecord> vertices,
            List<TopologyFaceRecord> faces, TopologyIdAllocator suppliedAllocator)
        {
            TopologyIdAllocator allocator = suppliedAllocator ?? HalfEdgeMeshBuilder.CreateAllocatorAfter(source);
            HalfEdgeMesh mesh;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.TryBuildFromRecords(vertices, faces, source, allocator, HalfEdgeMeshBuilder.GetScaleAwareMinimumEdgeLength(vertices),
                out mesh, out report, out error)) throw new InvalidOperationException("Topology operation rejected: " + error);
            return new TopologyEditResult(mesh, BuildIdentityRemap(source, mesh), report);
        }

        private static TopologyIdRemap BuildIdentityRemap(HalfEdgeMesh source, HalfEdgeMesh target)
        {
            Dictionary<TopologyId, TopologyId[]> map = new Dictionary<TopologyId, TopologyId[]>();
            for (int i = 0; i < source.VertexCount; i++)
            {
                TopologyId id = source.GetVertex(i).Id;
                map[id] = target.ContainsVertexId(id) ? new[] { id } : new TopologyId[0];
            }
            for (int i = 0; i < source.EdgeCount; i++)
            {
                TopologyId id = source.GetEdge(i).Id;
                map[id] = target.ContainsEdgeId(id) ? new[] { id } : new TopologyId[0];
            }
            for (int i = 0; i < source.FaceCount; i++)
            {
                TopologyId id = source.GetFace(i).Id;
                map[id] = target.ContainsFaceId(id) ? new[] { id } : new TopologyId[0];
            }
            for (int i = 0; i < source.HalfEdgeCount; i++)
            {
                TopologyId id = source.GetHalfEdge(i).Id;
                map[id] = target.TryGetHalfEdgeIndex(id, out _) ? new[] { id } : new TopologyId[0];
            }
            return new TopologyIdRemap(map);
        }

        /// <summary>
        /// Builds a complete source-to-target ID remap for positional welding. Removed duplicate
        /// vertices resolve to their canonical survivor; duplicate edges and half-edges resolve
        /// through their remapped directed/undirected endpoints. Face IDs remain stable.
        /// </summary>
        private static TopologyIdRemap BuildWeldRemap(HalfEdgeMesh source, HalfEdgeMesh target, TopologyId[] mappedVertexIds)
        {
            if (mappedVertexIds == null || mappedVertexIds.Length != source.VertexCount)
                throw new ArgumentException("Weld vertex remap does not match the source vertex count.", nameof(mappedVertexIds));

            Dictionary<DirectedTopologyKey, TopologyId> targetHalfEdges = new Dictionary<DirectedTopologyKey, TopologyId>(target.HalfEdgeCount);
            for (int i = 0; i < target.HalfEdgeCount; i++)
            {
                HalfEdgeData h = target.GetHalfEdge(i);
                TopologyId from = target.GetVertex(h.OriginVertex).Id;
                TopologyId to = target.GetVertex(target.GetHalfEdge(h.Next).OriginVertex).Id;
                targetHalfEdges[new DirectedTopologyKey(from.Value, to.Value)] = h.Id;
            }

            Dictionary<UndirectedTopologyKey, TopologyId> targetEdges = new Dictionary<UndirectedTopologyKey, TopologyId>(target.EdgeCount);
            for (int i = 0; i < target.EdgeCount; i++)
            {
                HalfEdgeEdgeData edge = target.GetEdge(i);
                HalfEdgeData h = target.GetHalfEdge(edge.HalfEdgeA);
                TopologyId from = target.GetVertex(h.OriginVertex).Id;
                TopologyId to = target.GetVertex(target.GetHalfEdge(h.Next).OriginVertex).Id;
                targetEdges[new UndirectedTopologyKey(from.Value, to.Value)] = edge.Id;
            }

            Dictionary<TopologyId, TopologyId[]> map = new Dictionary<TopologyId, TopologyId[]>();
            for (int i = 0; i < source.VertexCount; i++)
            {
                TopologyId oldId = source.GetVertex(i).Id;
                TopologyId newId = mappedVertexIds[i];
                map[oldId] = target.ContainsVertexId(newId) ? new[] { newId } : new TopologyId[0];
            }
            for (int i = 0; i < source.EdgeCount; i++)
            {
                HalfEdgeEdgeData edge = source.GetEdge(i);
                HalfEdgeData h = source.GetHalfEdge(edge.HalfEdgeA);
                TopologyId from = mappedVertexIds[h.OriginVertex];
                TopologyId to = mappedVertexIds[source.GetHalfEdge(h.Next).OriginVertex];
                TopologyId targetId;
                map[edge.Id] = from != to && targetEdges.TryGetValue(new UndirectedTopologyKey(from.Value, to.Value), out targetId)
                    ? new[] { targetId } : new TopologyId[0];
            }
            for (int i = 0; i < source.FaceCount; i++)
            {
                TopologyId id = source.GetFace(i).Id;
                map[id] = target.ContainsFaceId(id) ? new[] { id } : new TopologyId[0];
            }
            for (int i = 0; i < source.HalfEdgeCount; i++)
            {
                HalfEdgeData h = source.GetHalfEdge(i);
                TopologyId from = mappedVertexIds[h.OriginVertex];
                TopologyId to = mappedVertexIds[source.GetHalfEdge(h.Next).OriginVertex];
                TopologyId targetId;
                map[h.Id] = from != to && targetHalfEdges.TryGetValue(new DirectedTopologyKey(from.Value, to.Value), out targetId)
                    ? new[] { targetId } : new TopologyId[0];
            }
            return new TopologyIdRemap(map);
        }

        private static List<TopologyId> FindEdgesBetween(HalfEdgeMesh mesh, TopologyId a, TopologyId midpoint, TopologyId b)
        {
            List<TopologyId> result = new List<TopologyId>(2);
            for (int i = 0; i < mesh.EdgeCount; i++)
            {
                HalfEdgeEdgeData edge = mesh.GetEdge(i);
                HalfEdgeData h = mesh.GetHalfEdge(edge.HalfEdgeA);
                TopologyId from = mesh.GetVertex(h.OriginVertex).Id;
                TopologyId to = mesh.GetVertex(mesh.GetHalfEdge(h.Next).OriginVertex).Id;
                if ((from == a && to == midpoint) || (from == midpoint && to == a) ||
                    (from == b && to == midpoint) || (from == midpoint && to == b)) result.Add(edge.Id);
            }
            return result;
        }

        private static TopologyId[] MapLoop(TopologyId[] source, Dictionary<TopologyId, TopologyId> map)
        {
            TopologyId[] result = new TopologyId[source.Length];
            for (int i = 0; i < source.Length; i++) result[i] = map[source[i]];
            return result;
        }
        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
