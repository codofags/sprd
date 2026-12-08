using System;
using System.Collections.Generic;
using System.Globalization;

namespace SporeShipCreator
{
    [Serializable]
    public sealed class HalfEdgeMeshArchive
    {
        public int formatVersion = 0;
        public long revision = 1L;
        public List<HalfEdgeVertexArchive> vertices = new List<HalfEdgeVertexArchive>();
        public List<HalfEdgeHalfEdgeArchive> halfEdges = new List<HalfEdgeHalfEdgeArchive>();
        public List<HalfEdgeEdgeArchive> edges = new List<HalfEdgeEdgeArchive>();
        public List<HalfEdgeFaceArchive> faces = new List<HalfEdgeFaceArchive>();

        public HalfEdgeMeshArchive Clone()
        {
            HalfEdgeMeshArchive copy = new HalfEdgeMeshArchive { formatVersion = formatVersion, revision = revision };
            if (vertices != null) for (int i = 0; i < vertices.Count; i++) copy.vertices.Add(vertices[i] == null ? null : vertices[i].Clone());
            if (halfEdges != null) for (int i = 0; i < halfEdges.Count; i++) copy.halfEdges.Add(halfEdges[i] == null ? null : halfEdges[i].Clone());
            if (edges != null) for (int i = 0; i < edges.Count; i++) copy.edges.Add(edges[i] == null ? null : edges[i].Clone());
            if (faces != null) for (int i = 0; i < faces.Count; i++) copy.faces.Add(faces[i] == null ? null : faces[i].Clone());
            return copy;
        }
    }

    [Serializable]
    public sealed class HalfEdgeVertexArchive
    {
        public string id;
        public KernelVector3 position;
        public int outgoingHalfEdge;
        public int seamGroup;
        public HalfEdgeVertexArchive Clone() { return new HalfEdgeVertexArchive { id = id, position = position, outgoingHalfEdge = outgoingHalfEdge, seamGroup = seamGroup }; }
    }

    [Serializable]
    public sealed class HalfEdgeHalfEdgeArchive
    {
        public string id;
        public int originVertex, twin, next, previous, face, edge;
        public HalfEdgeHalfEdgeArchive Clone() { return new HalfEdgeHalfEdgeArchive { id = id, originVertex = originVertex, twin = twin, next = next, previous = previous, face = face, edge = edge }; }
    }

    [Serializable]
    public sealed class HalfEdgeEdgeArchive
    {
        public string id;
        public int halfEdgeA, halfEdgeB;
        public float creaseWeight;
        public bool isSharp;
        public bool isBoundary;
        public bool isSeam;
        public uint tagMask;
        public HalfEdgeEdgeArchive Clone() { return new HalfEdgeEdgeArchive { id = id, halfEdgeA = halfEdgeA, halfEdgeB = halfEdgeB, creaseWeight = creaseWeight, isSharp = isSharp, isBoundary = isBoundary, isSeam = isSeam, tagMask = tagMask }; }
    }

    [Serializable]
    public sealed class HalfEdgeFaceArchive
    {
        public string id;
        public int firstHalfEdge, degree, materialSlot, panelId, smoothingGroup, zoneId, partRoleId;
        public uint tagMask;
        public HalfEdgeFaceArchive Clone() { return new HalfEdgeFaceArchive { id = id, firstHalfEdge = firstHalfEdge, degree = degree, materialSlot = materialSlot, panelId = panelId, smoothingGroup = smoothingGroup, zoneId = zoneId, partRoleId = partRoleId, tagMask = tagMask }; }
    }

    /// <summary>Lossless persistence bridge for authoring topology. Runtime index buffers are rebuilt exactly, stable IDs are preserved.</summary>
    public static class HalfEdgeMeshPersistence
    {
        public static HalfEdgeMeshArchive Capture(HalfEdgeMesh mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            HalfEdgeMeshArchive archive = new HalfEdgeMeshArchive { formatVersion = 3, revision = mesh.Revision };
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                HalfEdgeVertexData value = mesh.GetVertex(i);
                archive.vertices.Add(new HalfEdgeVertexArchive { id = value.Id.Value.ToString(CultureInfo.InvariantCulture), position = value.Position, outgoingHalfEdge = value.OutgoingHalfEdge, seamGroup = value.SeamGroup });
            }
            for (int i = 0; i < mesh.HalfEdgeCount; i++)
            {
                HalfEdgeData value = mesh.GetHalfEdge(i);
                archive.halfEdges.Add(new HalfEdgeHalfEdgeArchive { id = value.Id.Value.ToString(CultureInfo.InvariantCulture), originVertex = value.OriginVertex, twin = value.Twin, next = value.Next, previous = value.Previous, face = value.Face, edge = value.Edge });
            }
            for (int i = 0; i < mesh.EdgeCount; i++)
            {
                HalfEdgeEdgeData value = mesh.GetEdge(i);
                archive.edges.Add(new HalfEdgeEdgeArchive { id = value.Id.Value.ToString(CultureInfo.InvariantCulture), halfEdgeA = value.HalfEdgeA, halfEdgeB = value.HalfEdgeB, creaseWeight = value.CreaseWeight, isSharp = value.IsSharp, isBoundary = value.IsBoundary, isSeam = value.IsSeam, tagMask = value.TagMask });
            }
            for (int i = 0; i < mesh.FaceCount; i++)
            {
                HalfEdgeFaceData value = mesh.GetFace(i);
                archive.faces.Add(new HalfEdgeFaceArchive { id = value.Id.Value.ToString(CultureInfo.InvariantCulture), firstHalfEdge = value.FirstHalfEdge, degree = value.Degree, materialSlot = value.MaterialSlot, panelId = value.PanelId, smoothingGroup = value.SmoothingGroup, zoneId = value.ZoneId, partRoleId = value.PartRoleId, tagMask = value.TagMask });
            }
            return archive;
        }

        public static bool TryRestore(HalfEdgeMeshArchive archive, out HalfEdgeMesh mesh, out TopologyValidationReport report, out string error)
        {
            mesh = null; report = null; error = string.Empty;
            if (archive == null) { error = "Topology archive is null."; return false; }
            if (archive.revision < 1L) { error = "Topology archive revision must be positive."; return false; }
            if (archive.formatVersion < 0 || archive.formatVersion > 3)
            { error = "Unsupported topology archive format version " + archive.formatVersion + "."; return false; }
            if (archive.vertices == null || archive.halfEdges == null || archive.edges == null || archive.faces == null)
            { error = "Topology archive buffers cannot be null."; return false; }
            if (archive.vertices.Count == 0 || archive.faces.Count == 0)
            { error = "Topology archive must contain vertices and faces."; return false; }
            try
            {
                HalfEdgeVertexData[] vertices = new HalfEdgeVertexData[archive.vertices.Count];
                HalfEdgeData[] halfEdges = new HalfEdgeData[archive.halfEdges.Count];
                HalfEdgeEdgeData[] edges = new HalfEdgeEdgeData[archive.edges.Count];
                HalfEdgeFaceData[] faces = new HalfEdgeFaceData[archive.faces.Count];
                for (int i = 0; i < vertices.Length; i++)
                {
                    HalfEdgeVertexArchive value = archive.vertices[i];
                    if (value == null || !value.position.IsFinite) { error = "Invalid topology vertex archive entry " + i + "."; return false; }
                    vertices[i] = new HalfEdgeVertexData(ParseId(value.id), value.position, value.outgoingHalfEdge, archive.formatVersion >= 3 ? value.seamGroup : 0);
                }
                for (int i = 0; i < halfEdges.Length; i++)
                {
                    HalfEdgeHalfEdgeArchive value = archive.halfEdges[i];
                    if (value == null) { error = "Null half-edge archive entry " + i + "."; return false; }
                    halfEdges[i] = new HalfEdgeData(ParseId(value.id), value.originVertex, value.twin, value.next, value.previous, value.face, value.edge);
                }
                for (int i = 0; i < edges.Length; i++)
                {
                    HalfEdgeEdgeArchive value = archive.edges[i];
                    if (value == null) { error = "Null edge archive entry " + i + "."; return false; }
                    bool boundary = archive.formatVersion >= 2 ? value.isBoundary : value.halfEdgeB < 0;
                    edges[i] = new HalfEdgeEdgeData(ParseId(value.id), value.halfEdgeA, value.halfEdgeB, value.creaseWeight, value.isSharp, boundary, archive.formatVersion >= 3 && value.isSeam, archive.formatVersion >= 3 ? value.tagMask : 0U);
                }
                for (int i = 0; i < faces.Length; i++)
                {
                    HalfEdgeFaceArchive value = archive.faces[i];
                    if (value == null || value.degree < 3 || value.materialSlot < 0)
                    { error = "Invalid topology face archive entry " + i + "."; return false; }
                    faces[i] = new HalfEdgeFaceData(ParseId(value.id), value.firstHalfEdge, value.degree, value.materialSlot, value.panelId,
                        archive.formatVersion >= 3 ? value.smoothingGroup : 0, archive.formatVersion >= 3 ? value.zoneId : 0,
                        archive.formatVersion >= 3 ? value.partRoleId : 0, archive.formatVersion >= 3 ? value.tagMask : 0U);
                }

                // Archives written before format v2 used Twin = -1 / HalfEdgeB = -1 for an
                // open edge. Rebuild their indices from polygon face loops, preserving all
                // existing vertex, face, edge and interior half-edge stable IDs.
                if (archive.formatVersion < 2)
                {
                    HalfEdgeMesh legacyMesh = new HalfEdgeMesh(vertices, halfEdges, edges, faces, archive.revision);
                    List<TopologyVertexRecord> vertexRecords = HalfEdgeMeshBuilder.ToVertexRecords(legacyMesh);
                    List<TopologyFaceRecord> faceRecords = HalfEdgeMeshBuilder.ToFaceRecords(legacyMesh);
                    TopologyIdAllocator allocator = HalfEdgeMeshBuilder.CreateAllocatorAfter(legacyMesh);
                    string migrationError;
                    if (!HalfEdgeMeshBuilder.TryBuildFromRecords(vertexRecords, faceRecords, legacyMesh, allocator,
                        TopologyTolerancePolicy.FromMesh(legacyMesh).MinimumEdgeLength, out mesh, out report, out migrationError))
                    {
                        error = "Legacy topology archive migration failed: " + migrationError;
                        mesh = null;
                        report = null;
                        return false;
                    }
                    return true;
                }

                mesh = new HalfEdgeMesh(vertices, halfEdges, edges, faces, archive.revision);
                report = HalfEdgeTopologyValidator.Validate(mesh);
                if (!report.IsValid) { error = report.ToSummary(); mesh = null; return false; }
                return true;
            }
            catch (Exception exception)
            {
                error = "Topology archive could not be restored: " + exception.Message;
                mesh = null; report = null; return false;
            }
        }

        public static HalfEdgeMesh Restore(HalfEdgeMeshArchive archive)
        {
            HalfEdgeMesh mesh; TopologyValidationReport report; string error;
            if (!TryRestore(archive, out mesh, out report, out error))
                throw new InvalidOperationException("Topology archive restore failed: " + error);
            return mesh;
        }

        private static TopologyId ParseId(string value)
        {
            ulong parsed;
            if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed) || parsed == 0UL)
                throw new FormatException("Topology stable ID is missing or invalid: '" + (value ?? "<null>") + "'.");
            return new TopologyId(parsed);
        }
    }
}
