using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum BRepContactFeature
    {
        Unknown = 0,
        Vertex = 1,
        Edge = 2,
        FaceInterior = 3,
        Ambiguous = 4,
        NotOnFace = 5
    }

    public enum BRepContactMappingStatus
    {
        Mapped = 0,
        Ambiguous = 1,
        NotOnFace = 2,
        InvalidSourceFace = 3,
        NotOnBRepEdge = 4
    }

    public sealed class BRepNodeContactMapping
    {
        private readonly TopologyId[] vertexIds;
        private readonly TopologyId[] edgeIds;
        public ExactVector3 Position { get; private set; }
        public TopologyId SourceFaceId { get; private set; }
        public BRepContactFeature Feature { get; private set; }
        public BRepContactMappingStatus Status { get; private set; }
        public IReadOnlyList<TopologyId> VertexIds { get { return Array.AsReadOnly(vertexIds); } }
        public IReadOnlyList<TopologyId> EdgeIds { get { return Array.AsReadOnly(edgeIds); } }

        internal BRepNodeContactMapping(ExactVector3 point, TopologyId face,
            BRepContactFeature feature, BRepContactMappingStatus status,
            List<TopologyId> vertices, List<TopologyId> edges)
        {
            Position = point; SourceFaceId = face; Feature = feature; Status = status;
            vertexIds = vertices.ToArray(); edgeIds = edges.ToArray();
        }
    }

    public sealed class BRepSegmentContactMapping
    {
        private readonly TopologyId[] edgeIds;
        public ExactSegment3 Segment { get; private set; }
        public BRepContactMappingStatus Status { get; private set; }
        public IReadOnlyList<TopologyId> EdgeIds { get { return Array.AsReadOnly(edgeIds); } }
        internal BRepSegmentContactMapping(ExactSegment3 segment, BRepContactMappingStatus status, List<TopologyId> edges)
        { Segment = segment; Status = status; edgeIds = edges.ToArray(); }
    }

    public sealed class BRepContactChainMapping
    {
        private readonly BRepNodeContactMapping[] nodes;
        private readonly BRepSegmentContactMapping[] segments;
        public TopologyId SourceFaceId { get; private set; }
        public IReadOnlyList<BRepNodeContactMapping> Nodes { get { return Array.AsReadOnly(nodes); } }
        public IReadOnlyList<BRepSegmentContactMapping> Segments { get { return Array.AsReadOnly(segments); } }
        internal BRepContactChainMapping(TopologyId face, List<BRepNodeContactMapping> n, List<BRepSegmentContactMapping> s)
        { SourceFaceId = face; nodes = n.ToArray(); segments = s.ToArray(); }
    }

    /// <summary>
    /// Exact mapping from a contact chain to the authored B-Rep loop of its source face.
    /// All coordinates are transformed as exact rationals. A triangle witness is never treated
    /// as an authored edge ID; only HalfEdgeMesh face-loop topology supplies B-Rep IDs.
    /// </summary>
    public static class BRepContactChainMapper
    {
        private sealed class FaceLoop
        {
            public int FaceIndex;
            public int[] VertexIndices;
            public TopologyId[] VertexIds;
            public TopologyId[] EdgeIds;
            public ExactVector3[] Points;
        }

        public static BRepContactChainMapping Map(ExactContactChain chain, HalfEdgeMesh mesh,
            ExactAffineTransform3 transform, bool mapMeshA)
        {
            if (chain == null) throw new ArgumentNullException(nameof(chain));
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            TopologyId faceId = mapMeshA ? chain.FaceIdA : chain.FaceIdB;
            int faceIndex;
            if (!mesh.TryGetFaceIndex(faceId, out faceIndex))
                throw new ArgumentException("The chain source face ID is not present in the supplied mesh.", nameof(chain));

            FaceLoop loop = BuildLoop(mesh, transform, faceIndex);
            var nodes = new List<BRepNodeContactMapping>();
            for (int i = 0; i < chain.Vertices.Count; i++)
                nodes.Add(MapPoint(chain.Vertices[i], faceId, loop));

            var segments = new List<BRepSegmentContactMapping>();
            for (int i = 0; i < chain.Segments.Count; i++)
                segments.Add(MapSegment(chain.Segments[i].Segment, loop));
            return new BRepContactChainMapping(faceId, nodes, segments);
        }

        private static FaceLoop BuildLoop(HalfEdgeMesh mesh, ExactAffineTransform3 transform, int faceIndex)
        {
            int[] vi = mesh.GetFaceVertexIndices(faceIndex);
            TopologyId[] vertexIds = mesh.GetFaceVertexIds(faceIndex);
            TopologyId[] edgeIds = mesh.GetFaceEdges(faceIndex);
            if (vi == null || vi.Length < 3 || edgeIds.Length != vi.Length)
                throw new InvalidOperationException("The source B-Rep face has an invalid boundary loop.");
            var points = new ExactVector3[vi.Length];
            for (int i = 0; i < vi.Length; i++)
                points[i] = transform.TransformPoint(ExactVector3.FromKernel(mesh.GetVertex(vi[i]).Position));
            return new FaceLoop { FaceIndex = faceIndex, VertexIndices = vi, VertexIds = vertexIds, EdgeIds = edgeIds, Points = points };
        }

        private static BRepNodeContactMapping MapPoint(ExactVector3 point, TopologyId faceId, FaceLoop loop)
        {
            var vertices = new List<TopologyId>();
            var edges = new List<TopologyId>();
            for (int i = 0; i < loop.Points.Length; i++)
                if (point.Equals(loop.Points[i])) AddUnique(vertices, loop.VertexIds[i]);
            if (vertices.Count == 1)
                return new BRepNodeContactMapping(point, faceId, BRepContactFeature.Vertex,
                    BRepContactMappingStatus.Mapped, vertices, edges);
            if (vertices.Count > 1)
                return new BRepNodeContactMapping(point, faceId, BRepContactFeature.Ambiguous,
                    BRepContactMappingStatus.Ambiguous, vertices, edges);

            for (int i = 0; i < loop.Points.Length; i++)
            {
                ExactRational t;
                if (ExactSegmentParameter.TryGetParameter(point, loop.Points[i],
                    loop.Points[(i + 1) % loop.Points.Length], out t))
                    AddUnique(edges, loop.EdgeIds[i]);
            }
            if (edges.Count == 1)
                return new BRepNodeContactMapping(point, faceId, BRepContactFeature.Edge,
                    BRepContactMappingStatus.Mapped, vertices, edges);
            if (edges.Count > 1)
                return new BRepNodeContactMapping(point, faceId, BRepContactFeature.Ambiguous,
                    BRepContactMappingStatus.Ambiguous, vertices, edges);

            if (!IsInsideOrOnFace(point, loop.Points))
                return new BRepNodeContactMapping(point, faceId, BRepContactFeature.NotOnFace,
                    BRepContactMappingStatus.NotOnFace, vertices, edges);

            return new BRepNodeContactMapping(point, faceId, BRepContactFeature.FaceInterior,
                BRepContactMappingStatus.Mapped, vertices, edges);
        }

        private static BRepSegmentContactMapping MapSegment(ExactSegment3 segment, FaceLoop loop)
        {
            var candidates = new List<TopologyId>();
            for (int i = 0; i < loop.Points.Length; i++)
            {
                ExactRational ta, tb;
                if (ExactSegmentParameter.TryGetParameter(segment.Start, loop.Points[i],
                        loop.Points[(i + 1) % loop.Points.Length], out ta) &&
                    ExactSegmentParameter.TryGetParameter(segment.End, loop.Points[i],
                        loop.Points[(i + 1) % loop.Points.Length], out tb))
                    AddUnique(candidates, loop.EdgeIds[i]);
            }
            if (candidates.Count == 1)
                return new BRepSegmentContactMapping(segment, BRepContactMappingStatus.Mapped, candidates);
            if (candidates.Count > 1)
                return new BRepSegmentContactMapping(segment, BRepContactMappingStatus.Ambiguous, candidates);
            return new BRepSegmentContactMapping(segment, BRepContactMappingStatus.NotOnBRepEdge, candidates);
        }

        private static bool IsInsideOrOnFace(ExactVector3 point, ExactVector3[] polygon)
        {
            ExactVector3 normal = new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero);
            for (int i = 1; i + 1 < polygon.Length; i++)
            {
                normal = ExactVector3.Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0]);
                if (!normal.X.IsZero || !normal.Y.IsZero || !normal.Z.IsZero) break;
            }
            if (normal.X.IsZero && normal.Y.IsZero && normal.Z.IsZero) return false;
            if (!ExactVector3.Dot(normal, point - polygon[0]).IsZero) return false;

            int drop = !normal.X.IsZero ? 0 : (!normal.Y.IsZero ? 1 : 2);
            ExactRational px = Coordinate(point, drop == 0 ? 1 : 0);
            ExactRational py = Coordinate(point, drop == 2 ? 1 : 2);
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                ExactRational ax = Coordinate(polygon[j], drop == 0 ? 1 : 0);
                ExactRational ay = Coordinate(polygon[j], drop == 2 ? 1 : 2);
                ExactRational bx = Coordinate(polygon[i], drop == 0 ? 1 : 0);
                ExactRational by = Coordinate(polygon[i], drop == 2 ? 1 : 2);
                bool straddles = (ay > py) != (by > py);
                if (straddles)
                {
                    // Solve the edge equation for the horizontal ray y = py:
                    // xIntersect = ax + (py - ay) * (bx - ax) / (by - ay).
                    // The straddle predicate guarantees by != ay, while bx == ax is
                    // perfectly valid for a vertical projected edge. The previous
                    // expression divided by (bx - ax), causing DivideByZeroException
                    // on exactly those valid polygon edges.
                    ExactRational x = ax + (py - ay) * (bx - ax) / (by - ay);
                    if (px < x) inside = !inside;
                }
            }
            return inside;
        }

        private static ExactRational Coordinate(ExactVector3 p, int axis)
        { return axis == 0 ? p.X : (axis == 1 ? p.Y : p.Z); }

        private static void AddUnique(List<TopologyId> values, TopologyId value)
        { if (!values.Contains(value)) values.Add(value); }
    }
}
