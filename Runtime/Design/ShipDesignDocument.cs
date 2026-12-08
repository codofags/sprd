using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Persistent authoring root for the visual editor. Blueprint remains a compatibility payload;
    /// native Half-Edge geometry, voxel data and parameter-only hull parts are stored as document data.
    /// All writes are internal and are performed by edit commands/transactions.
    /// </summary>
    [Serializable]
    public sealed class ShipDesignDocument
    {
        public const int CurrentSchemaVersion = 6;

        [SerializeField] private int documentSchemaVersion = CurrentSchemaVersion;
        [SerializeField] private string documentId;
        [SerializeField] private long revision;
        [SerializeField] private ShipBlueprintV6 blueprint;
        [SerializeField] private List<ShipDesignFeatureRecord> features = new List<ShipDesignFeatureRecord>();
        [SerializeField] private List<ShipDesignGeometryRecord> geometry = new List<ShipDesignGeometryRecord>();
        [SerializeField] private SparseVoxelGridArchive voxelGrid = new SparseVoxelGridArchive();
        [SerializeField] private List<ShipDesignHullPartRecord> hullParts = new List<ShipDesignHullPartRecord>();

        [NonSerialized] private ReadOnlyCollection<ShipDesignFeatureRecord> featureView;
        [NonSerialized] private bool mutationScopeActive;
        [NonSerialized] private bool editTransactionActive;

        public int DocumentSchemaVersion => documentSchemaVersion;
        public string DocumentId => documentId ?? string.Empty;
        public DocumentRevision Revision => new DocumentRevision(revision);

        /// <summary>Returns a defensive copy; callers cannot mutate the document's source-of-truth.</summary>
        public ShipBlueprintV6 Blueprint => CloneBlueprint(blueprint);
        public IReadOnlyList<ShipDesignFeatureRecord> Features => GetFeatureView();
        public int GeometryFeatureCount => geometry == null ? 0 : geometry.Count;
        public IReadOnlyList<ShipDesignGeometryRecord> Geometry => (geometry ?? new List<ShipDesignGeometryRecord>()).AsReadOnly();
        public int VoxelChunkCount => voxelGrid == null || voxelGrid.chunks == null ? 0 : voxelGrid.chunks.Count;
        public bool HasVoxelData => VoxelChunkCount > 0;
        public int HullPartCount => hullParts == null ? 0 : hullParts.Count;
        public IReadOnlyList<ShipDesignHullPartRecord> HullParts => CloneHullParts(hullParts).AsReadOnly();

        internal ShipDesignDocument(string id, long initialRevision, ShipBlueprintV6 source,
            IList<ShipDesignFeatureRecord> featureRecords) : this(id, initialRevision, source, featureRecords, null, null) { }

        internal ShipDesignDocument(string id, long initialRevision, ShipBlueprintV6 source,
            IList<ShipDesignFeatureRecord> featureRecords, IList<ShipDesignGeometryRecord> geometryRecords, SparseVoxelGridArchive voxelArchive)
            : this(id, initialRevision, source, featureRecords, geometryRecords, voxelArchive, null) { }

        internal ShipDesignDocument(string id, long initialRevision, ShipBlueprintV6 source,
            IList<ShipDesignFeatureRecord> featureRecords, IList<ShipDesignGeometryRecord> geometryRecords,
            SparseVoxelGridArchive voxelArchive, IList<ShipDesignHullPartRecord> hullPartRecords)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Document ID cannot be empty.", nameof(id));
            if (initialRevision < 0) throw new ArgumentOutOfRangeException(nameof(initialRevision));
            if (source == null) throw new ArgumentNullException(nameof(source));
            documentId = id;
            revision = initialRevision;
            blueprint = CloneBlueprint(source);
            features = CloneFeatures(featureRecords);
            if (features.Count == 0) features = BuildFeatureIndex(blueprint, null);
            ValidateFeatureIndex(blueprint, features);
            geometry = CloneGeometry(geometryRecords);
            voxelGrid = voxelArchive == null ? new SparseVoxelGridArchive() : voxelArchive.Clone();
            hullParts = CloneHullParts(hullPartRecords);
            ValidateHullParts(hullParts);
            ValidateGeometryIndex(features, geometry);
            SparseVoxelGridPersistence.Restore(voxelGrid);
        }

        public ShipDesignDocumentSnapshot CreateSnapshot()
        {
            return new ShipDesignDocumentSnapshot(DocumentId, revision, blueprint, features, geometry, voxelGrid, hullParts);
        }

        public bool TryGetHullPart(string hullPartId, out HullPartDocument hullPart)
        {
            if (string.IsNullOrWhiteSpace(hullPartId)) throw new ArgumentException("Hull part ID is required.", nameof(hullPartId));
            if (hullParts == null) { hullPart = null; return false; }
            for (int i = 0; i < hullParts.Count; i++)
                if (string.Equals(hullParts[i].id, hullPartId, StringComparison.Ordinal))
                { hullPart = hullParts[i].ToDocument(); return true; }
            hullPart = null; return false;
        }

        internal void ReplaceHullPart(HullPartDocument hullPart)
        {
            if (hullPart == null) throw new ArgumentNullException(nameof(hullPart));
            ReplaceHullPartRecord(hullPart.Id, ShipDesignHullPartRecord.FromDocument(hullPart));
        }

        internal ShipDesignHullPartRecord CopyHullPartRecord(string hullPartId)
        {
            if (string.IsNullOrWhiteSpace(hullPartId)) throw new ArgumentException("Hull part ID is required.", nameof(hullPartId));
            if (hullParts == null) return null;
            for (int i = 0; i < hullParts.Count; i++)
                if (string.Equals(hullParts[i].id, hullPartId, StringComparison.Ordinal)) return hullParts[i].Clone();
            return null;
        }

        /// <summary>Atomically adds, replaces or removes one parameter-only hull record.</summary>
        internal void ReplaceHullPartRecord(string hullPartId, ShipDesignHullPartRecord replacement)
        {
            EnsureMutationScopeActive();
            if (string.IsNullOrWhiteSpace(hullPartId)) throw new ArgumentException("Hull part ID is required.", nameof(hullPartId));
            if (replacement != null)
            {
                if (!string.Equals(replacement.id, hullPartId, StringComparison.Ordinal))
                    throw new ArgumentException("Hull replacement identity does not match the requested ID.", nameof(replacement));
                replacement = replacement.Clone();
                replacement.ToDocument();
            }
            List<ShipDesignHullPartRecord> candidate = CloneHullParts(hullParts);
            int index = candidate.FindIndex(x => string.Equals(x.id, hullPartId, StringComparison.Ordinal));
            if (replacement == null && index < 0) return;
            long nextRevision = checked(revision + 1L);
            if (replacement == null) candidate.RemoveAt(index);
            else if (index >= 0) candidate[index] = replacement;
            else candidate.Add(replacement);
            candidate.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            ValidateHullParts(candidate);
            hullParts = candidate;
            revision = nextRevision;
        }

        internal List<ShipDesignHullPartRecord> CopyHullParts() => CloneHullParts(hullParts);

        internal ShipBlueprintV6 CopyBlueprint()
        {
            return CloneBlueprint(blueprint);
        }

        /// <summary>Returns a newly reconstructed immutable topology for a feature, never the stored archive.</summary>
        public bool TryGetFeatureTopology(string featureId, out HalfEdgeMesh topology)
        {
            return TryGetFeatureTopology(featureId, "main", out topology);
        }

        public bool TryGetFeatureTopology(string featureId, string partId, out HalfEdgeMesh topology)
        {
            ValidateFeatureExists(featureId);
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? "main" : partId.Trim();
            for (int i = 0; i < geometry.Count; i++)
            {
                if (string.Equals(geometry[i].FeatureId, featureId, StringComparison.Ordinal) &&
                    string.Equals(geometry[i].PartId, normalizedPartId, StringComparison.Ordinal))
                { topology = geometry[i].CreateTopology(); return true; }
            }
            topology = null;
            return false;
        }

        public IReadOnlyList<ShipDesignGeometryRecord> GetFeatureGeometryParts(string featureId)
        {
            ValidateFeatureExists(featureId);
            List<ShipDesignGeometryRecord> result = new List<ShipDesignGeometryRecord>();
            for (int i = 0; i < geometry.Count; i++)
                if (string.Equals(geometry[i].FeatureId, featureId, StringComparison.Ordinal)) result.Add(geometry[i].Clone());
            return result.AsReadOnly();
        }

        public HalfEdgeMesh GetFeatureTopology(string featureId)
        {
            HalfEdgeMesh topology;
            if (!TryGetFeatureTopology(featureId, out topology))
                throw new KeyNotFoundException("Feature '" + featureId + "' has no authored topology.");
            return topology;
        }

        public SparseVoxelGrid CreateVoxelGrid() => SparseVoxelGridPersistence.Restore(voxelGrid);

        internal HalfEdgeMeshArchive CopyFeatureTopologyArchive(string featureId)
        {
            return CopyFeatureTopologyArchive(featureId, "main");
        }

        internal HalfEdgeMeshArchive CopyFeatureTopologyArchive(string featureId, string partId)
        {
            ValidateFeatureExists(featureId);
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? "main" : partId.Trim();
            for (int i = 0; i < geometry.Count; i++)
                if (string.Equals(geometry[i].FeatureId, featureId, StringComparison.Ordinal) &&
                    string.Equals(geometry[i].PartId, normalizedPartId, StringComparison.Ordinal)) return geometry[i].CopyArchive();
            return null;
        }

        internal void ReplaceFeatureTopology(string featureId, HalfEdgeMeshArchive archive)
        {
            ReplaceFeatureTopologyPart(featureId, "main", archive);
        }

        internal void ReplaceFeatureTopologyPart(string featureId, string partId, HalfEdgeMeshArchive archive)
        {
            ReplaceFeatureTopologyPart(featureId, partId, archive, null);
        }

        internal void ReplaceFeatureTopologyPart(string featureId, string partId, HalfEdgeMeshArchive archive,
            TopologyIdRemap idRemap)
        {
            EnsureMutationScopeActive();
            ValidateFeatureExists(featureId);
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? "main" : partId.Trim();
            int existing = geometry.FindIndex(record => string.Equals(record.FeatureId, featureId, StringComparison.Ordinal) &&
                string.Equals(record.PartId, normalizedPartId, StringComparison.Ordinal));
            ShipDesignGeometryRecord replacement = archive == null
                ? null
                : (existing >= 0
                    ? (idRemap == null
                        ? geometry[existing].WithTopology(archive)
                        : geometry[existing].WithTopology(HalfEdgeMeshPersistence.Restore(archive), idRemap))
                    : new ShipDesignGeometryRecord(featureId, normalizedPartId, archive));
            if (replacement == null && existing < 0) return;
            long nextRevision = checked(revision + 1L);
            if (replacement == null) geometry.RemoveAt(existing);
            else if (existing >= 0) geometry[existing] = replacement;
            else geometry.Add(replacement);
            geometry.Sort((a, b) => { int featureOrder = string.CompareOrdinal(a.FeatureId, b.FeatureId); return featureOrder != 0 ? featureOrder : string.CompareOrdinal(a.PartId, b.PartId); });
            revision = nextRevision;
        }

        /// <summary>Stores a complete geometry part, including topology sidecars and stable material slot bindings.</summary>
        internal void ReplaceFeatureGeometryPart(string featureId, string partId, ModuleGeometryPart part)
        {
            EnsureMutationScopeActive();
            ValidateFeatureExists(featureId);
            if (part == null) throw new ArgumentNullException(nameof(part));
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? part.PartId : partId.Trim();
            ShipDesignGeometryRecord replacement = new ShipDesignGeometryRecord(featureId, normalizedPartId, part);
            int existing = geometry.FindIndex(record => string.Equals(record.FeatureId, featureId, StringComparison.Ordinal) &&
                string.Equals(record.PartId, normalizedPartId, StringComparison.Ordinal));
            if (existing >= 0)
                replacement = replacement.WithShellIdentityRemapCandidatesFrom(geometry[existing])
                    .WithShellIdAllocatorFloorAtLeast(geometry[existing].NextShellIdValue);
            long nextRevision = checked(revision + 1L);
            if (existing >= 0) geometry[existing] = replacement;
            else geometry.Add(replacement);
            geometry.Sort((a, b) => { int featureOrder = string.CompareOrdinal(a.FeatureId, b.FeatureId); return featureOrder != 0 ? featureOrder : string.CompareOrdinal(a.PartId, b.PartId); });
            revision = nextRevision;
        }

        public bool TryGetFeatureGeometryPart(string featureId, string partId, out ModuleGeometryPart part)
        {
            ValidateFeatureExists(featureId);
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? "main" : partId.Trim();
            for (int i = 0; i < geometry.Count; i++)
            {
                if (string.Equals(geometry[i].FeatureId, featureId, StringComparison.Ordinal) &&
                    string.Equals(geometry[i].PartId, normalizedPartId, StringComparison.Ordinal))
                {
                    part = geometry[i].CreateGeometryPart();
                    return true;
                }
            }
            part = null;
            return false;
        }

        internal ShipDesignGeometryRecord CopyFeatureGeometryRecord(string featureId, string partId)
        {
            ValidateFeatureExists(featureId);
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? "main" : partId.Trim();
            for (int i = 0; i < geometry.Count; i++)
                if (string.Equals(geometry[i].FeatureId, featureId, StringComparison.Ordinal) &&
                    string.Equals(geometry[i].PartId, normalizedPartId, StringComparison.Ordinal)) return geometry[i].Clone();
            return null;
        }

        internal void ReplaceFeatureGeometryRecord(string featureId, string partId, ShipDesignGeometryRecord record)
        {
            EnsureMutationScopeActive();
            ValidateFeatureExists(featureId);
            string normalizedPartId = string.IsNullOrWhiteSpace(partId) ? "main" : partId.Trim();
            if (record != null && (!string.Equals(record.FeatureId, featureId, StringComparison.Ordinal) ||
                !string.Equals(record.PartId, normalizedPartId, StringComparison.Ordinal)))
                throw new ArgumentException("Replacement geometry record identity does not match the requested feature/part.", nameof(record));
            int existing = geometry.FindIndex(item => string.Equals(item.FeatureId, featureId, StringComparison.Ordinal) &&
                string.Equals(item.PartId, normalizedPartId, StringComparison.Ordinal));
            if (record == null && existing < 0) return;
            long nextRevision = checked(revision + 1L);
            if (record == null) geometry.RemoveAt(existing);
            else if (existing >= 0)
            {
                ShipDesignGeometryRecord replacement = record;
                if (!replacement.HasShellNestingMetadata)
                    replacement = replacement.WithShellIdentityRemapCandidatesFrom(geometry[existing]);
                geometry[existing] = replacement.WithShellIdAllocatorFloorAtLeast(geometry[existing].NextShellIdValue).Clone();
            }
            else geometry.Add(record.Clone());
            geometry.Sort((a, b) => { int featureOrder = string.CompareOrdinal(a.FeatureId, b.FeatureId); return featureOrder != 0 ? featureOrder : string.CompareOrdinal(a.PartId, b.PartId); });
            revision = nextRevision;
        }

        internal SparseVoxelGridArchive CopyVoxelGridArchive() => voxelGrid == null ? new SparseVoxelGridArchive() : voxelGrid.Clone();

        internal void ReplaceVoxelGrid(SparseVoxelGridArchive archive)
        {
            EnsureMutationScopeActive();
            if (archive == null) throw new ArgumentNullException(nameof(archive));
            SparseVoxelGridPersistence.Restore(archive);
            SparseVoxelGridArchive safeCopy = archive.Clone();
            long nextRevision = checked(revision + 1L);
            voxelGrid = safeCopy;
            revision = nextRevision;
        }

        private void ValidateFeatureExists(string featureId)
        {
            if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId));
            for (int i = 0; i < features.Count; i++)
                if (string.Equals(features[i].FeatureId, featureId, StringComparison.Ordinal)) return;
            throw new KeyNotFoundException("Unknown ShipDesign FeatureId '" + featureId + "'.");
        }

        internal IDisposable BeginEditTransaction()
        {
            if (editTransactionActive)
                throw new InvalidOperationException("Only one edit transaction may be active for a ShipDesignDocument.");
            editTransactionActive = true;
            return new EditTransactionLease(this);
        }

        internal void EnsureNoActiveEditTransaction()
        {
            if (editTransactionActive)
                throw new InvalidOperationException("Commit or cancel the active edit transaction before using command history.");
        }

        internal IDisposable BeginMutationScope()
        {
            if (mutationScopeActive)
                throw new InvalidOperationException("Nested or concurrent document mutation scopes are not supported.");
            mutationScopeActive = true;
            return new MutationScope(this);
        }

        internal void ReplaceBlueprint(ShipBlueprintV6 replacement)
        {
            if (!mutationScopeActive)
                throw new InvalidOperationException("ShipDesignDocument can only be changed inside a ShipEditTransaction or history operation.");
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            long nextRevision = checked(revision + 1L);
            ShipBlueprintV6 safeCopy = CloneBlueprint(replacement);
            List<ShipDesignFeatureRecord> rebuilt = BuildFeatureIndex(safeCopy, features);
            ValidateFeatureIndex(safeCopy, rebuilt);
            ValidateGeometryIndex(rebuilt, geometry);
            blueprint = safeCopy;
            features = rebuilt;
            featureView = null;
            revision = nextRevision;
        }


        private sealed class EditTransactionLease : IDisposable
        {
            private ShipDesignDocument owner;
            public EditTransactionLease(ShipDesignDocument owner) { this.owner = owner; }
            public void Dispose()
            {
                if (owner == null) return;
                owner.editTransactionActive = false;
                owner = null;
            }
        }

        private sealed class MutationScope : IDisposable
        {
            private ShipDesignDocument owner;
            public MutationScope(ShipDesignDocument owner) { this.owner = owner; }
            public void Dispose()
            {
                if (owner == null) return;
                owner.mutationScopeActive = false;
                owner = null;
            }
        }

        internal static ShipBlueprintV6 CloneBlueprint(ShipBlueprintV6 source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.SchemaVersion > ShipBlueprintV6.CurrentSchemaVersion)
                throw new NotSupportedException("Blueprint schema " + source.SchemaVersion + " is newer than this package supports.");
            ShipDNA sourceDNA = source.DNA;
            ShipDNA dnaCopy = new ShipDNA(sourceDNA.Seed, sourceDNA.GeneratorVersion, sourceDNA.Family,
                new ShipParameters(sourceDNA.Parameters.Values), sourceDNA.PaletteId,
                sourceDNA.ShipName, sourceDNA.AssemblyMode);
            return new ShipBlueprintV6(dnaCopy, CloneNode(source.Root), source.SchemaVersion);
        }

        /// <summary>Pure managed deep copy: safe for snapshots and does not invoke Unity JsonUtility.</summary>
        private static ShipBlueprintNode CloneNode(ShipBlueprintNode source)
        {
            if (source == null) throw new ArgumentException("Blueprint tree contains a null node.", nameof(source));
            List<ShipBlueprintNode> children = new List<ShipBlueprintNode>(source.Children.Count);
            for (int i = 0; i < source.Children.Count; i++) children.Add(CloneNode(source.Children[i]));
            return new ShipBlueprintNode(source.NodeId, source.ParentNodeId, source.Role,
                source.ModuleId, source.SubSeed, source.Locked, children,
                source.PartTransform == null ? null : source.PartTransform.Clone(),
                source.SurfaceAttachment == null ? null : source.SurfaceAttachment.Clone(),
                source.NodeKind, source.PaintSpec == null ? null : source.PaintSpec.Clone(), source.Port);
        }

        internal void EnsureMutationScopeActive()
        {
            if (!mutationScopeActive)
                throw new InvalidOperationException("Authoring commands must execute inside a document mutation scope.");
        }

        internal static List<ShipDesignFeatureRecord> BuildFeatureIndex(ShipBlueprintV6 source,
            IList<ShipDesignFeatureRecord> existing)
        {
            Dictionary<string, ShipDesignFeatureRecord> previous = new Dictionary<string, ShipDesignFeatureRecord>(StringComparer.Ordinal);
            if (existing != null)
            {
                for (int i = 0; i < existing.Count; i++)
                {
                    ShipDesignFeatureRecord record = existing[i];
                    if (record != null && !string.IsNullOrEmpty(record.SourceNodeId))
                        previous[record.SourceNodeId] = record;
                }
            }

            List<ShipDesignFeatureRecord> result = new List<ShipDesignFeatureRecord>();
            CollectFeatureRecords(source.Root, result, previous);
            return result;
        }

        private static void CollectFeatureRecords(ShipBlueprintNode node,
            List<ShipDesignFeatureRecord> result, Dictionary<string, ShipDesignFeatureRecord> previous)
        {
            if (node == null) return;
            ShipDesignFeatureRecord old;
            string stableId = previous.TryGetValue(node.NodeId, out old)
                ? old.FeatureId : "feature/" + node.NodeId;
            result.Add(new ShipDesignFeatureRecord(stableId, node.NodeId,
                ShipDesignFeatureRecord.FromNode(node), node.Role));
            for (int i = 0; i < node.Children.Count; i++)
                CollectFeatureRecords(node.Children[i], result, previous);
        }

        internal static void ValidateFeatureIndex(ShipBlueprintV6 source,
            IList<ShipDesignFeatureRecord> records)
        {
            HashSet<string> featureIds = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> indexedNodeIds = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, ShipBlueprintNode> nodesById = new Dictionary<string, ShipBlueprintNode>(StringComparer.Ordinal);
            CollectNodes(source.Root, nodesById);
            if (records == null) throw new ArgumentNullException(nameof(records));
            for (int i = 0; i < records.Count; i++)
            {
                ShipDesignFeatureRecord record = records[i];
                if (record == null) throw new ArgumentException("Feature index contains a null record.");
                if (!featureIds.Add(record.FeatureId))
                    throw new ArgumentException("Duplicate FeatureId '" + record.FeatureId + "'.");
                ShipBlueprintNode sourceNode;
                if (!nodesById.TryGetValue(record.SourceNodeId, out sourceNode))
                    throw new ArgumentException("Feature '" + record.FeatureId + "' references unknown Blueprint node '" + record.SourceNodeId + "'.");
                if (!indexedNodeIds.Add(record.SourceNodeId))
                    throw new ArgumentException("Blueprint node '" + record.SourceNodeId + "' has more than one feature record.");
                if (record.Role != sourceNode.Role || record.Kind != ShipDesignFeatureRecord.FromNode(sourceNode))
                    throw new ArgumentException("Feature metadata does not match Blueprint node '" + record.SourceNodeId + "'.");
            }
            if (records.Count != nodesById.Count || indexedNodeIds.Count != nodesById.Count)
                throw new ArgumentException("Feature index must contain exactly one record for every Blueprint node in H0.");
        }

        private static void CollectNodes(ShipBlueprintNode node, Dictionary<string, ShipBlueprintNode> nodes)
        {
            if (node == null) return;
            nodes.Add(node.NodeId, node);
            for (int i = 0; i < node.Children.Count; i++) CollectNodes(node.Children[i], nodes);
        }

        private IReadOnlyList<ShipDesignFeatureRecord> GetFeatureView()
        {
            if (features == null) features = new List<ShipDesignFeatureRecord>();
            if (featureView == null)
            {
                List<ShipDesignFeatureRecord> copy = CloneFeatures(features);
                featureView = copy.AsReadOnly();
            }
            return featureView;
        }

        private static List<ShipDesignFeatureRecord> CloneFeatures(IList<ShipDesignFeatureRecord> source)
        {
            List<ShipDesignFeatureRecord> result = new List<ShipDesignFeatureRecord>();
            if (source != null)
                for (int i = 0; i < source.Count; i++) result.Add(source[i] == null ? null : source[i].Clone());
            return result;
        }

        private static List<ShipDesignGeometryRecord> CloneGeometry(IList<ShipDesignGeometryRecord> source)
        {
            List<ShipDesignGeometryRecord> result = new List<ShipDesignGeometryRecord>();
            if (source != null) for (int i = 0; i < source.Count; i++) result.Add(source[i] == null ? null : source[i].Clone());
            return result;
        }

        internal static void ValidateGeometryIndex(IList<ShipDesignFeatureRecord> featureRecords,
            IList<ShipDesignGeometryRecord> geometryRecords)
        {
            HashSet<string> known = new HashSet<string>(StringComparer.Ordinal);
            if (featureRecords != null) for (int i = 0; i < featureRecords.Count; i++) known.Add(featureRecords[i].FeatureId);
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            if (geometryRecords == null) throw new ArgumentNullException(nameof(geometryRecords));
            for (int i = 0; i < geometryRecords.Count; i++)
            {
                ShipDesignGeometryRecord record = geometryRecords[i];
                if (record == null) throw new ArgumentException("Geometry index contains a null record.");
                if (!known.Contains(record.FeatureId)) throw new ArgumentException("Geometry record references unknown feature '" + record.FeatureId + "'.");
                string key = record.FeatureId + "\u001f" + record.PartId;
                if (!seen.Add(key)) throw new ArgumentException("Duplicate geometry part '" + record.PartId + "' for feature '" + record.FeatureId + "'.");
                record.CreateTopology();
            }
        }

        private static List<ShipDesignHullPartRecord> CloneHullParts(IList<ShipDesignHullPartRecord> source)
        {
            List<ShipDesignHullPartRecord> copy = new List<ShipDesignHullPartRecord>();
            if (source != null) for (int i = 0; i < source.Count; i++) copy.Add(source[i] == null ? null : source[i].Clone());
            return copy;
        }

        private static void ValidateHullParts(IList<ShipDesignHullPartRecord> records)
        {
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < records.Count; i++)
            {
                if (records[i] == null || string.IsNullOrWhiteSpace(records[i].id) || !ids.Add(records[i].id))
                    throw new ArgumentException("Hull part records contain a null, empty or duplicate ID.");
                records[i].ToDocument();
            }
        }

        internal static ShipDesignDocument Restore(string id, long restoredRevision,
            int schemaVersion, ShipBlueprintV6 restoredBlueprint, IList<ShipDesignFeatureRecord> restoredFeatures)
        {
            return Restore(id, restoredRevision, schemaVersion, restoredBlueprint, restoredFeatures, null, null);
        }

        internal static ShipDesignDocument Restore(string id, long restoredRevision,
            int schemaVersion, ShipBlueprintV6 restoredBlueprint, IList<ShipDesignFeatureRecord> restoredFeatures,
            IList<ShipDesignGeometryRecord> restoredGeometry, SparseVoxelGridArchive restoredVoxelGrid)
        {
            return Restore(id, restoredRevision, schemaVersion, restoredBlueprint, restoredFeatures, restoredGeometry, restoredVoxelGrid, null);
        }

        internal static ShipDesignDocument Restore(string id, long restoredRevision,
            int schemaVersion, ShipBlueprintV6 restoredBlueprint, IList<ShipDesignFeatureRecord> restoredFeatures,
            IList<ShipDesignGeometryRecord> restoredGeometry, SparseVoxelGridArchive restoredVoxelGrid,
            IList<ShipDesignHullPartRecord> restoredHullParts)
        {
            if (schemaVersion <= 0 || schemaVersion > CurrentSchemaVersion)
                throw new NotSupportedException("Unsupported ShipDesignDocument schema version " + schemaVersion + ".");
            ShipDesignDocument document = new ShipDesignDocument(id, restoredRevision, restoredBlueprint,
                restoredFeatures, restoredGeometry, restoredVoxelGrid, restoredHullParts);
            document.documentSchemaVersion = CurrentSchemaVersion;
            return document;
        }
    }
}
