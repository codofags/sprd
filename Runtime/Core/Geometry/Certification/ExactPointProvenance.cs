using System;

namespace SporeShipCreator
{
    /// <summary>Geometric identity is only the exact position; provenance is stored separately.</summary>
    public readonly struct ExactPointIdentity : IEquatable<ExactPointIdentity>
    {
        public ExactVector3 Position { get; }
        public ExactPointIdentity(ExactVector3 position) { Position = position; }
        public bool Equals(ExactPointIdentity other) { return Position.Equals(other.Position); }
        public override bool Equals(object obj) { return obj is ExactPointIdentity && Equals((ExactPointIdentity)obj); }
        public override int GetHashCode() { return Position.GetHashCode(); }
    }

    public enum ExactPointProvenanceKind
    {
        Vertex = 0,
        Edge = 1,
        Triangle = 2
    }

    /// <summary>
    /// One exact witness explaining how a point belongs to a source primitive.
    /// MeshId and PrimitiveId are caller-owned stable IDs, never array positions inferred here.
    /// </summary>
    public readonly struct ExactPointProvenance : IEquatable<ExactPointProvenance>
    {
        public ExactPointProvenanceKind Kind { get; }
        public ExactPointIdentity Point { get; }
        public int MeshId { get; }
        public int PrimitiveId { get; }
        public ExactRational Parameter { get; }
        public ExactBarycentricCoordinates Barycentric { get; }

        private ExactPointProvenance(ExactPointProvenanceKind kind, ExactPointIdentity point, int meshId, int primitiveId,
            ExactRational parameter, ExactBarycentricCoordinates barycentric)
        {
            Kind = kind; Point = point; MeshId = meshId; PrimitiveId = primitiveId;
            Parameter = parameter; Barycentric = barycentric;
        }

        public static bool TryCreateVertex(ExactVector3 point, ExactVector3 vertex,
            int meshId, int vertexId, out ExactPointProvenance provenance)
        {
            provenance = default(ExactPointProvenance);
            if (meshId < 0 || vertexId < 0 || !point.Equals(vertex)) return false;
            provenance = new ExactPointProvenance(ExactPointProvenanceKind.Vertex, new ExactPointIdentity(point), meshId, vertexId,
                ExactRational.Zero, default(ExactBarycentricCoordinates));
            return true;
        }

        public static bool TryCreateEdge(ExactVector3 point, ExactVector3 a, ExactVector3 b,
            int meshId, int edgeId, out ExactPointProvenance provenance)
        {
            provenance = default(ExactPointProvenance);
            if (meshId < 0 || edgeId < 0) return false;
            ExactRational t;
            if (!ExactSegmentParameter.TryGetParameter(point, a, b, out t)) return false;
            provenance = new ExactPointProvenance(ExactPointProvenanceKind.Edge, new ExactPointIdentity(point), meshId, edgeId,
                t, default(ExactBarycentricCoordinates));
            return true;
        }

        public static bool TryCreateTriangle(ExactVector3 point, ExactVector3 a, ExactVector3 b, ExactVector3 c,
            int meshId, int triangleId, out ExactPointProvenance provenance)
        {
            provenance = default(ExactPointProvenance);
            if (meshId < 0 || triangleId < 0) return false;
            ExactBarycentricCoordinates bary;
            if (ExactBarycentricCalculator.TryCompute(point, a, b, c, out bary) != ExactBarycentricStatus.Success ||
                !bary.IsInsideOrOnBoundary || !bary.Reconstruct(a, b, c).Equals(point)) return false;
            provenance = new ExactPointProvenance(ExactPointProvenanceKind.Triangle, new ExactPointIdentity(point), meshId, triangleId,
                ExactRational.Zero, bary);
            return true;
        }

        public bool Equals(ExactPointProvenance other)
        {
            if (Kind != other.Kind || !Point.Equals(other.Point) || MeshId != other.MeshId || PrimitiveId != other.PrimitiveId) return false;
            if (Kind == ExactPointProvenanceKind.Edge) return Parameter == other.Parameter;
            if (Kind == ExactPointProvenanceKind.Triangle) return Barycentric.Equals(other.Barycentric);
            return true;
        }
        public override bool Equals(object obj) { return obj is ExactPointProvenance && Equals((ExactPointProvenance)obj); }
        public override int GetHashCode()
        {
            unchecked
            {
                int h = (((int)Kind * 397 ^ Point.GetHashCode()) * 397 ^ MeshId) * 397 ^ PrimitiveId;
                if (Kind == ExactPointProvenanceKind.Edge) return h * 397 ^ Parameter.GetHashCode();
                if (Kind == ExactPointProvenanceKind.Triangle) return h * 397 ^ Barycentric.GetHashCode();
                return h;
            }
        }
    }

    /// <summary>
    /// An intersection point retains two independent source-triangle witnesses.
    /// Position identity is independent of witness ordering or source IDs.
    /// </summary>
    public readonly struct ExactIntersectionProvenance : IEquatable<ExactIntersectionProvenance>
    {
        public ExactPointIdentity Point { get; }
        public ExactPointProvenance First { get; }
        public ExactPointProvenance Second { get; }

        private ExactIntersectionProvenance(ExactPointIdentity point,
            ExactPointProvenance first, ExactPointProvenance second)
        { Point = point; First = first; Second = second; }

        public static bool TryCreate(ExactVector3 point,
            ExactPointProvenance first, ExactPointProvenance second,
            out ExactIntersectionProvenance intersection)
        {
            intersection = default(ExactIntersectionProvenance);
            if (first.Kind != ExactPointProvenanceKind.Triangle || second.Kind != ExactPointProvenanceKind.Triangle)
                return false;
            ExactPointIdentity identity = new ExactPointIdentity(point);
            if (!first.Point.Equals(identity) || !second.Point.Equals(identity)) return false;
            if (first.MeshId == second.MeshId && first.PrimitiveId == second.PrimitiveId) return false;
            intersection = new ExactIntersectionProvenance(new ExactPointIdentity(point), first, second);
            return true;
        }

        public bool HasSameGeometricPoint(ExactIntersectionProvenance other)
        { return Point.Equals(other.Point); }

        public bool Equals(ExactIntersectionProvenance other)
        {
            return Point.Equals(other.Point) &&
                ((First.Equals(other.First) && Second.Equals(other.Second)) ||
                 (First.Equals(other.Second) && Second.Equals(other.First)));
        }
        public override bool Equals(object obj) { return obj is ExactIntersectionProvenance && Equals((ExactIntersectionProvenance)obj); }
        public override int GetHashCode()
        {
            unchecked { return Point.GetHashCode() * 397 ^ (First.GetHashCode() ^ Second.GetHashCode()); }
        }
    }
}
