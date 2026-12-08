using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Topology domains that may own an optional, typed attribute channel.</summary>
    public enum TopologyAttributeDomain
    {
        Vertex = 0,
        HalfEdge = 1,
        Edge = 2,
        Face = 3,
        Corner = 4
    }

    /// <summary>
    /// Stable attribute address. Corner values are identified by (FaceId, VertexId), never by
    /// a transient polygon-corner array index. For non-corner domains OwnerId is invalid.
    /// </summary>
    public struct TopologyAttributeKey : IEquatable<TopologyAttributeKey>
    {
        public readonly TopologyAttributeDomain Domain;
        public readonly TopologyId ElementId;
        public readonly TopologyId OwnerId;

        private TopologyAttributeKey(TopologyAttributeDomain domain, TopologyId elementId, TopologyId ownerId)
        {
            if (!Enum.IsDefined(typeof(TopologyAttributeDomain), domain)) throw new ArgumentOutOfRangeException(nameof(domain));
            if (!elementId.IsValid) throw new ArgumentException("Attribute element ID must be valid.", nameof(elementId));
            if (domain == TopologyAttributeDomain.Corner && !ownerId.IsValid)
                throw new ArgumentException("Corner attributes require a valid owning FaceId.", nameof(ownerId));
            if (domain != TopologyAttributeDomain.Corner && ownerId.IsValid)
                throw new ArgumentException("Only corner attributes may specify an owner ID.", nameof(ownerId));
            Domain = domain;
            ElementId = elementId;
            OwnerId = ownerId;
        }

        public static TopologyAttributeKey ForVertex(TopologyId id) { return new TopologyAttributeKey(TopologyAttributeDomain.Vertex, id, default(TopologyId)); }
        public static TopologyAttributeKey ForHalfEdge(TopologyId id) { return new TopologyAttributeKey(TopologyAttributeDomain.HalfEdge, id, default(TopologyId)); }
        public static TopologyAttributeKey ForEdge(TopologyId id) { return new TopologyAttributeKey(TopologyAttributeDomain.Edge, id, default(TopologyId)); }
        public static TopologyAttributeKey ForFace(TopologyId id) { return new TopologyAttributeKey(TopologyAttributeDomain.Face, id, default(TopologyId)); }
        public static TopologyAttributeKey ForCorner(TopologyId faceId, TopologyId vertexId) { return new TopologyAttributeKey(TopologyAttributeDomain.Corner, vertexId, faceId); }

        public bool Equals(TopologyAttributeKey other)
        { return Domain == other.Domain && ElementId == other.ElementId && OwnerId == other.OwnerId; }
        public override bool Equals(object obj) { return obj is TopologyAttributeKey && Equals((TopologyAttributeKey)obj); }
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = (int)Domain;
                hash = (hash * 397) ^ ElementId.GetHashCode();
                return (hash * 397) ^ OwnerId.GetHashCode();
            }
        }
    }

    /// <summary>Non-generic view of a typed topology attribute sidecar.</summary>
    public interface ITopologyAttributeLayer
    {
        string Name { get; }
        TopologyAttributeDomain Domain { get; }
        int Count { get; }
        Type ValueType { get; }
        TopologyAttributeKey GetKey(int index);
        object GetBoxedValue(int index);
        bool ValidateAgainst(HalfEdgeMesh topology, out string error);
    }

    /// <summary>Optional capability for sidecars that can re-address face/corner keys after face splitting.</summary>
    public interface ITopologyAttributeLayerFaceRemappable
    {
        ITopologyAttributeLayer RemapFaces(
            IDictionary<TopologyId, List<TopologyId>> sourceToResultFaceIds,
            IDictionary<TopologyId, HashSet<TopologyId>> resultFaceVertices);
    }

    /// <summary>
    /// Immutable sidecar attribute channel keyed by stable topology IDs. It is intentionally
    /// independent of HalfEdgeMesh storage so adding custom metadata does not mutate core records.
    /// </summary>
    public sealed class TopologyAttributeLayer<T> : ITopologyAttributeLayer, ITopologyAttributeLayerFaceRemappable
    {
        private readonly TopologyAttributeKey[] keys;
        private readonly T[] values;
        private readonly Dictionary<TopologyAttributeKey, int> indexByKey;

        public string Name { get; private set; }
        public TopologyAttributeDomain Domain { get; private set; }
        public int Count { get { return values.Length; } }
        public Type ValueType { get { return typeof(T); } }

        public TopologyAttributeKey GetKey(int index) { return keys[index]; }
        public object GetBoxedValue(int index) { return values[index]; }

        public TopologyAttributeLayer(string name, TopologyAttributeDomain domain,
            IList<TopologyAttributeKey> keys, IList<T> values)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Attribute layer name is required.", nameof(name));
            if (!Enum.IsDefined(typeof(TopologyAttributeDomain), domain)) throw new ArgumentOutOfRangeException(nameof(domain));
            if (keys == null) throw new ArgumentNullException(nameof(keys));
            if (values == null) throw new ArgumentNullException(nameof(values));
            if (keys.Count != values.Count) throw new ArgumentException("Attribute key/value counts must match.");
            Name = name;
            Domain = domain;
            this.keys = new TopologyAttributeKey[keys.Count];
            this.values = new T[values.Count];
            indexByKey = new Dictionary<TopologyAttributeKey, int>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                TopologyAttributeKey key = keys[i];
                if (key.Domain != domain) throw new ArgumentException("Attribute key domain does not match layer domain.", nameof(keys));
                if (indexByKey.ContainsKey(key)) throw new ArgumentException("Attribute layer contains duplicate stable keys.", nameof(keys));
                this.keys[i] = key;
                this.values[i] = values[i];
                indexByKey.Add(key, i);
            }
        }

        public bool TryGet(TopologyId elementId, out T value)
        {
            if (Domain == TopologyAttributeDomain.Corner)
                throw new InvalidOperationException("Use TryGetCorner(faceId, vertexId) for corner-domain layers.");
            int index;
            if (indexByKey.TryGetValue(CreateKey(elementId), out index)) { value = values[index]; return true; }
            value = default(T);
            return false;
        }

        public bool TryGetCorner(TopologyId faceId, TopologyId vertexId, out T value)
        {
            if (Domain != TopologyAttributeDomain.Corner)
                throw new InvalidOperationException("TryGetCorner is valid only for corner-domain layers.");
            int index;
            if (indexByKey.TryGetValue(TopologyAttributeKey.ForCorner(faceId, vertexId), out index)) { value = values[index]; return true; }
            value = default(T);
            return false;
        }

        public TopologyAttributeKey[] CopyKeys() { return (TopologyAttributeKey[])keys.Clone(); }
        public T[] CopyValues() { return (T[])values.Clone(); }

        /// <summary>
        /// Re-addresses face and corner sidecars after a topology operation that splits faces.
        /// Vertex/edge/half-edge keys remain stable and are copied unchanged. Face values are
        /// duplicated to every child face; corner values are copied only to child faces that
        /// still contain the addressed vertex.
        /// </summary>
        public ITopologyAttributeLayer RemapFaces(
            IDictionary<TopologyId, List<TopologyId>> sourceToResultFaceIds,
            IDictionary<TopologyId, HashSet<TopologyId>> resultFaceVertices)
        {
            if (sourceToResultFaceIds == null) throw new ArgumentNullException(nameof(sourceToResultFaceIds));
            if (resultFaceVertices == null) throw new ArgumentNullException(nameof(resultFaceVertices));
            if (Domain != TopologyAttributeDomain.Face && Domain != TopologyAttributeDomain.Corner)
                return new TopologyAttributeLayer<T>(Name, Domain, CopyKeys(), CopyValues());

            List<TopologyAttributeKey> remappedKeys = new List<TopologyAttributeKey>();
            List<T> remappedValues = new List<T>();
            for (int i = 0; i < keys.Length; i++)
            {
                TopologyAttributeKey sourceKey = keys[i];
                List<TopologyId> targets;
                if (!sourceToResultFaceIds.TryGetValue(
                    Domain == TopologyAttributeDomain.Face ? sourceKey.ElementId : sourceKey.OwnerId, out targets))
                    continue;

                for (int targetIndex = 0; targetIndex < targets.Count; targetIndex++)
                {
                    TopologyId targetFace = targets[targetIndex];
                    if (Domain == TopologyAttributeDomain.Corner)
                    {
                        HashSet<TopologyId> vertices;
                        if (!resultFaceVertices.TryGetValue(targetFace, out vertices) || !vertices.Contains(sourceKey.ElementId))
                            continue;
                        remappedKeys.Add(TopologyAttributeKey.ForCorner(targetFace, sourceKey.ElementId));
                    }
                    else
                    {
                        remappedKeys.Add(TopologyAttributeKey.ForFace(targetFace));
                    }
                    remappedValues.Add(values[i]);
                }
            }
            return new TopologyAttributeLayer<T>(Name, Domain, remappedKeys, remappedValues);
        }

        public bool ValidateAgainst(HalfEdgeMesh topology, out string error)
        {
            if (topology == null) { error = "Topology is null."; return false; }
            for (int i = 0; i < keys.Length; i++)
            {
                TopologyAttributeKey key = keys[i];
                bool elementExists;
                switch (Domain)
                {
                    case TopologyAttributeDomain.Vertex:
                        elementExists = topology.ContainsVertexId(key.ElementId);
                        break;
                    case TopologyAttributeDomain.HalfEdge:
                        elementExists = topology.TryGetHalfEdgeIndex(key.ElementId, out _);
                        break;
                    case TopologyAttributeDomain.Edge:
                        elementExists = topology.ContainsEdgeId(key.ElementId);
                        break;
                    case TopologyAttributeDomain.Face:
                        elementExists = topology.ContainsFaceId(key.ElementId);
                        break;
                    case TopologyAttributeDomain.Corner:
                        elementExists = topology.ContainsVertexId(key.ElementId) && topology.ContainsFaceId(key.OwnerId) &&
                            IsFaceCorner(topology, key.OwnerId, key.ElementId);
                        break;
                    default:
                        error = "Unsupported attribute domain " + Domain + ".";
                        return false;
                }
                if (!elementExists)
                {
                    error = "Attribute layer '" + Name + "' contains a " + Domain + " key that is not present in the topology (element " + key.ElementId + ").";
                    return false;
                }
            }
            error = string.Empty;
            return true;
        }

        private static bool IsFaceCorner(HalfEdgeMesh topology, TopologyId faceId, TopologyId vertexId)
        {
            int faceIndex;
            if (!topology.TryGetFaceIndex(faceId, out faceIndex)) return false;
            TopologyId[] vertices = topology.GetFaceVertexIds(faceIndex);
            for (int i = 0; i < vertices.Length; i++)
                if (vertices[i] == vertexId) return true;
            return false;
        }

        private TopologyAttributeKey CreateKey(TopologyId elementId)
        {
            switch (Domain)
            {
                case TopologyAttributeDomain.Vertex: return TopologyAttributeKey.ForVertex(elementId);
                case TopologyAttributeDomain.HalfEdge: return TopologyAttributeKey.ForHalfEdge(elementId);
                case TopologyAttributeDomain.Edge: return TopologyAttributeKey.ForEdge(elementId);
                case TopologyAttributeDomain.Face: return TopologyAttributeKey.ForFace(elementId);
                default: throw new InvalidOperationException("Unsupported attribute domain.");
            }
        }
    }
}
