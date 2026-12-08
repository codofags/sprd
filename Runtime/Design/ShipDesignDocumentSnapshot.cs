using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace SporeShipCreator
{
    /// <summary>
    /// Immutable read model handed to evaluators/jobs. The Blueprint is defensively cloned
    /// because its legacy PartTransform/Attachment/paint DTOs are mutable reference types.
    /// </summary>
    public sealed class ShipDesignDocumentSnapshot
    {
        private readonly string documentId;
        private readonly long revision;
        private readonly ShipBlueprintV6 blueprint;
        private readonly ReadOnlyCollection<ShipDesignFeatureRecord> features;
        private readonly ReadOnlyCollection<ShipDesignGeometryRecord> geometry;
        private readonly SparseVoxelGridArchive voxelGrid;
        private readonly ReadOnlyCollection<ShipDesignHullPartRecord> hullParts;

        public string DocumentId => documentId;
        public DocumentRevision Revision => new DocumentRevision(revision);
        public ShipBlueprintV6 Blueprint => ShipDesignDocument.CloneBlueprint(blueprint);
        public IReadOnlyList<ShipDesignFeatureRecord> Features => features;
        public IReadOnlyList<ShipDesignGeometryRecord> Geometry => geometry;
        public int VoxelChunkCount => voxelGrid == null || voxelGrid.chunks == null ? 0 : voxelGrid.chunks.Count;
        public IReadOnlyList<ShipDesignHullPartRecord> HullParts
        { get { List<ShipDesignHullPartRecord> copy = new List<ShipDesignHullPartRecord>(); for (int i = 0; i < hullParts.Count; i++) copy.Add(hullParts[i].Clone()); return copy.AsReadOnly(); } }
        public bool TryGetFeatureTopology(string featureId, out HalfEdgeMesh topology)
        { return TryGetFeatureTopology(featureId, "main", out topology); }

        public bool TryGetFeatureTopology(string featureId, string partId, out HalfEdgeMesh topology)
        {
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? "main" : partId.Trim();
            for (int i = 0; i < geometry.Count; i++)
                if (string.Equals(geometry[i].FeatureId, featureId, StringComparison.Ordinal) && string.Equals(geometry[i].PartId, normalizedPartId, StringComparison.Ordinal))
                { topology = geometry[i].CreateTopology(); return true; }
            topology = null; return false;
        }
        public bool TryGetFeatureGeometryPart(string featureId, string partId, out ModuleGeometryPart part)
        {
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? "main" : partId.Trim();
            for (int i = 0; i < geometry.Count; i++)
                if (string.Equals(geometry[i].FeatureId, featureId, StringComparison.Ordinal) &&
                    string.Equals(geometry[i].PartId, normalizedPartId, StringComparison.Ordinal))
                { part = geometry[i].CreateGeometryPart(); return true; }
            part = null;
            return false;
        }

        public SparseVoxelGrid CreateVoxelGrid() => SparseVoxelGridPersistence.Restore(voxelGrid);
        internal SparseVoxelGridArchive CopyVoxelGridArchive() => voxelGrid == null ? new SparseVoxelGridArchive() : voxelGrid.Clone();
        internal List<ShipDesignHullPartRecord> CopyHullParts()
        { List<ShipDesignHullPartRecord> copy = new List<ShipDesignHullPartRecord>(); for (int i = 0; i < hullParts.Count; i++) copy.Add(hullParts[i].Clone()); return copy; }
        public bool TryGetHullPart(string hullPartId, out HullPartDocument hullPart)
        { for (int i = 0; i < hullParts.Count; i++) if (string.Equals(hullParts[i].id, hullPartId, StringComparison.Ordinal)) { hullPart = hullParts[i].ToDocument(); return true; } hullPart = null; return false; }

        internal ShipDesignDocumentSnapshot(string documentId, long revision,
            ShipBlueprintV6 blueprint, IList<ShipDesignFeatureRecord> features, IList<ShipDesignGeometryRecord> geometry,
            SparseVoxelGridArchive voxelGrid, IList<ShipDesignHullPartRecord> hullParts)
        {
            this.documentId = documentId ?? string.Empty;
            this.revision = revision;
            this.blueprint = ShipDesignDocument.CloneBlueprint(blueprint);
            List<ShipDesignFeatureRecord> copy = new List<ShipDesignFeatureRecord>();
            if (features != null)
                for (int i = 0; i < features.Count; i++) copy.Add(features[i].Clone());
            this.features = copy.AsReadOnly();
            List<ShipDesignGeometryRecord> geometryCopy = new List<ShipDesignGeometryRecord>();
            if (geometry != null) for (int i = 0; i < geometry.Count; i++) geometryCopy.Add(geometry[i].Clone());
            this.geometry = geometryCopy.AsReadOnly();
            this.voxelGrid = voxelGrid == null ? new SparseVoxelGridArchive() : voxelGrid.Clone();
            List<ShipDesignHullPartRecord> hullCopy = new List<ShipDesignHullPartRecord>();
            if (hullParts != null) for (int i = 0; i < hullParts.Count; i++) hullCopy.Add(hullParts[i].Clone());
            this.hullParts = hullCopy.AsReadOnly();
        }
    }

    /// <summary>Strongly typed, monotonically increasing authoring revision.</summary>
    public struct DocumentRevision : IEquatable<DocumentRevision>, IComparable<DocumentRevision>
    {
        public long Value { get; }

        public DocumentRevision(long value)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            Value = value;
        }

        public int CompareTo(DocumentRevision other) => Value.CompareTo(other.Value);
        public bool Equals(DocumentRevision other) => Value == other.Value;
        public override bool Equals(object obj) => obj is DocumentRevision other && Equals(other);
        public override int GetHashCode() => Value.GetHashCode();
        public override string ToString() => Value.ToString();
        public static bool operator ==(DocumentRevision left, DocumentRevision right) => left.Equals(right);
        public static bool operator !=(DocumentRevision left, DocumentRevision right) => !left.Equals(right);
        public static bool operator <(DocumentRevision left, DocumentRevision right) => left.Value < right.Value;
        public static bool operator >(DocumentRevision left, DocumentRevision right) => left.Value > right.Value;
    }
}
