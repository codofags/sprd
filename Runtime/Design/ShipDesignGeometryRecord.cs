using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SporeShipCreator
{
    [Serializable]
    public sealed class ShellNestingBindingArchive
    {
        public string shellId;
        public List<string> faceIds = new List<string>();
        public string expectedParentShellId;
        public int expectedGenus;

        public ShellNestingBindingArchive Clone()
        {
            ShellNestingBindingArchive copy = new ShellNestingBindingArchive
            {
                shellId = shellId,
                expectedParentShellId = expectedParentShellId,
                expectedGenus = expectedGenus
            };
            if (faceIds != null) copy.faceIds.AddRange(faceIds);
            return copy;
        }
    }

    /// <summary>Persistent topology payload, typed sidecars and material-slot bindings for one stable feature part.</summary>
    [Serializable]
    public sealed class ShipDesignGeometryRecord
    {
        [SerializeField] private string featureId;
        [SerializeField] private string partId;
        [SerializeField] private HalfEdgeMeshArchive topology;
        [SerializeField] private List<TopologyAttributeLayerArchive> attributeLayers = new List<TopologyAttributeLayerArchive>();
        [SerializeField] private List<ShipDesignMaterialSlotArchive> materialSlots = new List<ShipDesignMaterialSlotArchive>();
        [SerializeField] private List<ShellNestingBindingArchive> shellNestingBindings = new List<ShellNestingBindingArchive>();
        [SerializeField] private List<string> pendingShellIdentityIds = new List<string>();
        // Store 64-bit IDs as invariant strings: Unity JsonUtility's supported primitive set is
        // implementation-specific for unsigned 64-bit values, and strings preserve every bit exactly.
        [SerializeField] private string nextShellIdValueText = "1";

        public string FeatureId => featureId ?? string.Empty;
        public string PartId => string.IsNullOrWhiteSpace(partId) ? "main" : partId;
        public long TopologyRevision => topology == null ? 0L : topology.revision;
        public int AttributeLayerCount => attributeLayers == null ? 0 : attributeLayers.Count;
        public int MaterialSlotCount => materialSlots == null ? 0 : materialSlots.Count;
        public bool HasShellNestingMetadata => shellNestingBindings != null && shellNestingBindings.Count > 0;
        /// <summary>
        /// Previously active ShellIds awaiting an explicit document decision after a topology change.
        /// They are candidates only: no shell identity or nesting certificate is implied until rebound.
        /// </summary>
        public IReadOnlyList<ShellId> PendingShellIdentityIds
        {
            get
            {
                var result = new List<ShellId>(pendingShellIdentityIds == null ? 0 : pendingShellIdentityIds.Count);
                if (pendingShellIdentityIds != null)
                    for (int i = 0; i < pendingShellIdentityIds.Count; i++)
                    {
                        ulong value;
                        if (ulong.TryParse(pendingShellIdentityIds[i], NumberStyles.None, CultureInfo.InvariantCulture, out value) && value != 0UL)
                            result.Add(new ShellId(value));
                    }
                return result.AsReadOnly();
            }
        }
        /// <summary>Next shell identity value; zero means the identity space is exhausted.</summary>
        public ulong NextShellIdValue
        {
            get
            {
                if (string.IsNullOrEmpty(nextShellIdValueText)) return 1UL;
                ulong value;
                if (!ulong.TryParse(nextShellIdValueText, NumberStyles.None, CultureInfo.InvariantCulture, out value))
                    throw new FormatException("Persisted next ShellId allocator value is not a valid unsigned 64-bit integer.");
                return value;
            }
        }
        public ShellIdAllocator CreateShellIdAllocator() => ShellIdAllocator.Restore(NextShellIdValue);
        internal HalfEdgeMeshArchive CopyArchive() => topology == null ? null : topology.Clone();
        internal IList<TopologyAttributeLayerArchive> CopyAttributeLayerArchives() => CloneAttributeArchives(attributeLayers);
        internal IList<ShipDesignMaterialSlotArchive> CopyMaterialSlotArchives() => CloneMaterialArchives(materialSlots);

        public ShipDesignGeometryRecord(string featureId, HalfEdgeMesh mesh) : this(featureId, "main", mesh) { }

        public ShipDesignGeometryRecord(string featureId, string partId, HalfEdgeMesh mesh)
        {
            if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId));
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(mesh);
            if (!validation.IsValid) throw new ArgumentException("Feature topology is invalid: " + validation.ToSummary(), nameof(mesh));
            this.featureId = featureId;
            this.partId = NormalizePartId(partId);
            topology = HalfEdgeMeshPersistence.Capture(mesh);
            attributeLayers = new List<TopologyAttributeLayerArchive>();
            materialSlots = new List<ShipDesignMaterialSlotArchive>();
        }

        /// <summary>Captures the complete canonical payload. RenderMesh/RenderMeshData caches are deliberately excluded.</summary>
        internal ShipDesignGeometryRecord(string featureId, string partId, ModuleGeometryPart part)
        {
            if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId));
            if (part == null) throw new ArgumentNullException(nameof(part));
            this.featureId = featureId;
            this.partId = NormalizePartId(string.IsNullOrWhiteSpace(partId) ? part.PartId : partId);
            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(part.Topology);
            if (!validation.IsValid) throw new ArgumentException("Feature topology is invalid: " + validation.ToSummary(), nameof(part));
            topology = HalfEdgeMeshPersistence.Capture(part.Topology);
            attributeLayers = new List<TopologyAttributeLayerArchive>(part.AttributeLayers.Count);
            for (int i = 0; i < part.AttributeLayers.Count; i++)
                attributeLayers.Add(TopologyAttributeLayerArchive.Capture(part.AttributeLayers[i]));
            materialSlots = new List<ShipDesignMaterialSlotArchive>(part.Materials.Count);
            for (int i = 0; i < part.Materials.Count; i++)
                materialSlots.Add(ShipDesignMaterialSlotArchive.Capture(part.Materials[i]));
            ValidateArchivedSidecars(part.Topology, attributeLayers);
            ValidateMaterialSlots(part.Topology, materialSlots);
        }

        internal ShipDesignGeometryRecord(string featureId, HalfEdgeMeshArchive archive) : this(featureId, "main", archive) { }

        internal ShipDesignGeometryRecord(string featureId, string partId, HalfEdgeMeshArchive archive)
            : this(featureId, partId, archive, null, null) { }

        internal ShipDesignGeometryRecord(string featureId, string partId, HalfEdgeMeshArchive archive,
            IList<TopologyAttributeLayerArchive> archivedLayers, IList<ShipDesignMaterialSlotArchive> archivedMaterials)
            : this(featureId, partId, archive, archivedLayers, archivedMaterials, null) { }

        internal ShipDesignGeometryRecord(string featureId, string partId, HalfEdgeMeshArchive archive,
            IList<TopologyAttributeLayerArchive> archivedLayers, IList<ShipDesignMaterialSlotArchive> archivedMaterials,
            IList<ShellNestingBindingArchive> archivedShellBindings)
            : this(featureId, partId, archive, archivedLayers, archivedMaterials, archivedShellBindings, null, 0UL, false) { }

        internal ShipDesignGeometryRecord(string featureId, string partId, HalfEdgeMeshArchive archive,
            IList<TopologyAttributeLayerArchive> archivedLayers, IList<ShipDesignMaterialSlotArchive> archivedMaterials,
            IList<ShellNestingBindingArchive> archivedShellBindings, ulong archivedNextShellIdValue)
            : this(featureId, partId, archive, archivedLayers, archivedMaterials, archivedShellBindings, null, archivedNextShellIdValue, true) { }

        internal ShipDesignGeometryRecord(string featureId, string partId, HalfEdgeMeshArchive archive,
            IList<TopologyAttributeLayerArchive> archivedLayers, IList<ShipDesignMaterialSlotArchive> archivedMaterials,
            IList<ShellNestingBindingArchive> archivedShellBindings, ulong archivedNextShellIdValue,
            bool hasArchivedNextShellIdValue)
            : this(featureId, partId, archive, archivedLayers, archivedMaterials, archivedShellBindings,
                null, archivedNextShellIdValue, hasArchivedNextShellIdValue, true) { }

        internal ShipDesignGeometryRecord(string featureId, string partId, HalfEdgeMeshArchive archive,
            IList<TopologyAttributeLayerArchive> archivedLayers, IList<ShipDesignMaterialSlotArchive> archivedMaterials,
            IList<ShellNestingBindingArchive> archivedShellBindings, IList<string> archivedPendingShellIdentityIds,
            ulong archivedNextShellIdValue, bool hasArchivedNextShellIdValue)
            : this(featureId, partId, archive, archivedLayers, archivedMaterials, archivedShellBindings,
                archivedPendingShellIdentityIds, archivedNextShellIdValue, hasArchivedNextShellIdValue, true) { }

        // validateShellMetadata is false only for trusted in-memory clones and the write path that has
        // just run ShellNestingValidator. Persistence restore always uses the validating overload.
        internal ShipDesignGeometryRecord(string featureId, string partId, HalfEdgeMeshArchive archive,
            IList<TopologyAttributeLayerArchive> archivedLayers, IList<ShipDesignMaterialSlotArchive> archivedMaterials,
            IList<ShellNestingBindingArchive> archivedShellBindings, IList<string> archivedPendingShellIdentityIds,
            ulong archivedNextShellIdValue, bool hasArchivedNextShellIdValue, bool validateShellMetadata)
        {
            if (string.IsNullOrWhiteSpace(featureId)) throw new ArgumentException("Feature ID cannot be empty.", nameof(featureId));
            if (archive == null) throw new ArgumentNullException(nameof(archive));
            HalfEdgeMesh restored = HalfEdgeMeshPersistence.Restore(archive);
            this.featureId = featureId;
            this.partId = NormalizePartId(partId);
            topology = archive.Clone();
            attributeLayers = CloneAttributeArchives(archivedLayers);
            materialSlots = CloneMaterialArchives(archivedMaterials);
            shellNestingBindings = CloneShellNestingArchives(archivedShellBindings);
            pendingShellIdentityIds = NormalizePendingShellIdentityIds(archivedPendingShellIdentityIds, shellNestingBindings);
            nextShellIdValueText = NormalizeNextShellIdValue(archivedNextShellIdValue, shellNestingBindings,
                pendingShellIdentityIds, hasArchivedNextShellIdValue).ToString(CultureInfo.InvariantCulture);
            ValidateArchivedSidecars(restored, attributeLayers);
            ValidateMaterialSlots(restored, materialSlots);
            if (validateShellMetadata) ValidateShellNestingMetadata(restored);
        }

        public HalfEdgeMesh CreateTopology() => HalfEdgeMeshPersistence.Restore(topology);

        /// <summary>
        /// Restores the authoritative ShellId-to-FaceTopologyId map for this topology part.
        /// Null means no shell identity contract was persisted; certification must then remain UNKNOWN.
        /// </summary>
        public ShellNestingExpectation CreateShellNestingExpectation()
        {
            if (!HasShellNestingMetadata) return null;
            var bindings = new List<ShellNestingBinding>(shellNestingBindings.Count);
            for (int i = 0; i < shellNestingBindings.Count; i++)
            {
                ShellNestingBindingArchive saved = shellNestingBindings[i];
                if (saved == null) throw new FormatException("Shell nesting metadata contains a null binding at index " + i + ".");
                ulong shellValue, parentValue;
                if (!ulong.TryParse(saved.shellId, NumberStyles.None, CultureInfo.InvariantCulture, out shellValue) || shellValue == 0UL)
                    throw new FormatException("Shell nesting metadata contains an invalid ShellId at index " + i + ".");
                ShellId? parent = null;
                if (!string.IsNullOrEmpty(saved.expectedParentShellId))
                {
                    if (!ulong.TryParse(saved.expectedParentShellId, NumberStyles.None, CultureInfo.InvariantCulture, out parentValue) || parentValue == 0UL)
                        throw new FormatException("Shell nesting metadata contains an invalid parent ShellId at index " + i + ".");
                    parent = new ShellId(parentValue);
                }
                if (saved.faceIds == null || saved.faceIds.Count == 0)
                    throw new FormatException("Shell nesting metadata contains an empty face set at index " + i + ".");
                var faceIds = new List<TopologyId>(saved.faceIds.Count);
                for (int f = 0; f < saved.faceIds.Count; f++)
                {
                    ulong faceValue;
                    if (!ulong.TryParse(saved.faceIds[f], NumberStyles.None, CultureInfo.InvariantCulture, out faceValue) || faceValue == 0UL)
                        throw new FormatException("Shell nesting metadata contains an invalid FaceTopologyId in binding " + i + ".");
                    faceIds.Add(new TopologyId(faceValue));
                }
                bindings.Add(new ShellNestingBinding(new ShellId(shellValue), faceIds, parent, saved.expectedGenus));
            }
            return new ShellNestingExpectation(bindings);
        }

        internal IList<ShellNestingBindingArchive> CopyShellNestingBindingArchives()
        { return CloneShellNestingArchives(shellNestingBindings); }
        internal IList<string> CopyPendingShellIdentityIds()
        { return pendingShellIdentityIds == null ? new List<string>() : new List<string>(pendingShellIdentityIds); }

        /// <summary>Applies an explicit document-authored shell identity/remap without changing topology.</summary>
        public ShipDesignGeometryRecord WithShellNestingExpectation(ShellNestingExpectation expectation)
        {
            if (expectation == null) throw new ArgumentNullException(nameof(expectation));
            ValidateShellIdContinuity(expectation);
            HalfEdgeMesh mesh = CreateTopology();
            ShellNestingReport nestingReport = ShellNestingValidator.Validate(mesh, expectation);
            if (nestingReport.Status != CertificationStatus.CertifiedValid)
                throw new ArgumentException("Shell nesting contract is not exactly certified: " + nestingReport.Summary, nameof(expectation));
            List<ShellNestingBindingArchive> archives = CaptureShellNestingArchives(expectation);
            ulong nextId = AdvanceShellIdFloor(NextShellIdValue, expectation);
            return new ShipDesignGeometryRecord(FeatureId, PartId, topology, attributeLayers, materialSlots,
                archives, new List<string>(), nextId, true, false);
        }

        public IReadOnlyList<ITopologyAttributeLayer> CreateAttributeLayers()
        {
            List<ITopologyAttributeLayer> result = new List<ITopologyAttributeLayer>(AttributeLayerCount);
            if (attributeLayers != null)
                for (int i = 0; i < attributeLayers.Count; i++) result.Add(attributeLayers[i].Restore());
            return result.AsReadOnly();
        }

        public IReadOnlyList<Material> ResolveMaterials()
        {
            List<Material> result = new List<Material>(MaterialSlotCount);
            if (materialSlots != null)
                for (int i = 0; i < materialSlots.Count; i++) result.Add(materialSlots[i].Resolve());
            return result.AsReadOnly();
        }

        /// <summary>Reconstructs a complete topology-backed part with material slots and sidecars restored.</summary>
        public ModuleGeometryPart CreateGeometryPart()
        {
            return new ModuleGeometryPart(PartId, CreateTopology(), new List<ITopologyAttributeLayer>(CreateAttributeLayers()),
                new List<Material>(ResolveMaterials()));
        }

        /// <summary>
        /// Replaces the topology and invalidates the old nesting certificate. Previously active shell
        /// identities move to the pending set so a later explicit face-to-shell remap can preserve
        /// identity through a split/merge without inferring which component should inherit an ID.
        /// </summary>
        public ShipDesignGeometryRecord WithTopology(HalfEdgeMesh replacement)
        {
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(replacement);
            if (!validation.IsValid) throw new ArgumentException("Replacement topology is invalid: " + validation.ToSummary(), nameof(replacement));
            return WithTopology(HalfEdgeMeshPersistence.Capture(replacement));
        }

        /// <summary>
        /// Attempts a conservative one-to-one face identity remap. ShellIds are retained only when
        /// every old face has exactly one target, every target face is covered exactly once, and the
        /// exact shell/nesting certificate remains valid on the replacement. Any split, merge,
        /// added/removed face, or changed containment contract falls back to pending identity candidates.
        /// </summary>
        public ShipDesignGeometryRecord WithTopology(HalfEdgeMesh replacement, TopologyIdRemap idRemap)
        {
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(replacement);
            if (!validation.IsValid) throw new ArgumentException("Replacement topology is invalid: " + validation.ToSummary(), nameof(replacement));
            if (idRemap == null || !HasShellNestingMetadata) return WithTopology(HalfEdgeMeshPersistence.Capture(replacement));

            ShellNestingExpectation current = CreateShellNestingExpectation();
            var mappedBindings = new List<ShellNestingBinding>(current.Bindings.Count);
            var mappedFaceIds = new HashSet<TopologyId>();
            for (int i = 0; i < current.Bindings.Count; i++)
            {
                ShellNestingBinding binding = current.Bindings[i];
                var faces = new List<TopologyId>(binding.FaceIds.Count);
                for (int f = 0; f < binding.FaceIds.Count; f++)
                {
                    TopologyId mapped;
                    int targetFaceIndex;
                    if (!idRemap.TryGetSingleTarget(binding.FaceIds[f], out mapped) || !mapped.IsValid ||
                        !replacement.TryGetFaceIndex(mapped, out targetFaceIndex) || !mappedFaceIds.Add(mapped))
                        return WithTopology(HalfEdgeMeshPersistence.Capture(replacement));
                    faces.Add(mapped);
                }
                mappedBindings.Add(new ShellNestingBinding(binding.Id, faces,
                    binding.ExpectedParentShellId, binding.ExpectedGenus));
            }

            // Do not infer ownership of new faces from proximity or component index.
            if (mappedFaceIds.Count != replacement.FaceCount)
                return WithTopology(HalfEdgeMeshPersistence.Capture(replacement));

            ShellNestingExpectation mappedExpectation = new ShellNestingExpectation(mappedBindings);
            ShellNestingReport report = ShellNestingValidator.Validate(replacement, mappedExpectation);
            if (report.Status != CertificationStatus.CertifiedValid)
                return WithTopology(HalfEdgeMeshPersistence.Capture(replacement));

            List<ShellNestingBindingArchive> mappedArchives = CaptureShellNestingArchives(mappedExpectation);
            ulong allocatorFloor = NextShellIdValue;
            return new ShipDesignGeometryRecord(FeatureId, PartId,
                HalfEdgeMeshPersistence.Capture(replacement), attributeLayers, materialSlots,
                mappedArchives, new List<string>(), allocatorFloor, true, false);
        }

        internal ShipDesignGeometryRecord WithTopology(HalfEdgeMeshArchive replacement)
        {
            if (replacement == null) return null;
            List<string> candidates = MergeShellIdentityCandidates(pendingShellIdentityIds, shellNestingBindings);
            return new ShipDesignGeometryRecord(FeatureId, PartId, replacement,
                attributeLayers, materialSlots, null, candidates, NextShellIdValue, true, false);
        }

        /// <summary>Transfers identity candidates from the previous record when a geometry rebuild creates a fresh record.</summary>
        internal ShipDesignGeometryRecord WithShellIdentityRemapCandidatesFrom(ShipDesignGeometryRecord previous)
        {
            if (previous == null || HasShellNestingMetadata) return this;
            List<string> candidates = MergeShellIdentityCandidates(pendingShellIdentityIds, shellNestingBindings);
            // Both operands are pending identity strings here. Do not pass this list to the
            // active-binding merger below: that overload accepts ShellNestingBindingArchive.
            candidates = MergeShellIdentityCandidateIds(candidates, previous.pendingShellIdentityIds);
            candidates = MergeShellIdentityCandidates(candidates, previous.shellNestingBindings);
            ulong currentFloor = NextShellIdValue;
            ulong previousFloor = previous.NextShellIdValue;
            ulong mergedFloor = currentFloor == 0UL || previousFloor == 0UL
                ? 0UL : Math.Max(currentFloor, previousFloor);
            return new ShipDesignGeometryRecord(FeatureId, PartId, topology, attributeLayers, materialSlots,
                null, candidates, mergedFloor, true, false);
        }

        /// <summary>
        /// Preserves the monotonic ShellId allocator when a replacement record is installed at the
        /// same FeatureId/PartId address. Zero is the exhausted sentinel and dominates every value.
        /// The replacement's own shell map is retained; callers must have validated it for its topology.
        /// </summary>
        internal ShipDesignGeometryRecord WithShellIdAllocatorFloorAtLeast(ulong minimumNextValue)
        {
            ulong currentFloor = NextShellIdValue;
            ulong merged = currentFloor == 0UL || minimumNextValue == 0UL
                ? 0UL : Math.Max(currentFloor, minimumNextValue);
            if (merged == currentFloor) return this;
            return new ShipDesignGeometryRecord(FeatureId, PartId, topology, attributeLayers, materialSlots,
                shellNestingBindings, pendingShellIdentityIds, merged, true, false);
        }

        internal ShipDesignGeometryRecord Clone()
        {
            return new ShipDesignGeometryRecord(FeatureId, PartId, topology, attributeLayers, materialSlots,
                shellNestingBindings, pendingShellIdentityIds, NextShellIdValue, true, false);
        }

        private void ValidateShellNestingMetadata(HalfEdgeMesh restored)
        {
            if (!HasShellNestingMetadata) return;
            ShellNestingExpectation expectation = CreateShellNestingExpectation();
            ShellNestingReport report = ShellNestingValidator.Validate(restored, expectation);
            if (report.Status != CertificationStatus.CertifiedValid)
                throw new ArgumentException("Persisted shell nesting metadata is not certified against its archived topology: " + report.Summary);
        }

        private static void ValidateArchivedSidecars(HalfEdgeMesh mesh, IList<TopologyAttributeLayerArchive> layers)
        {
            if (layers == null) return;
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < layers.Count; i++)
            {
                if (layers[i] == null) throw new ArgumentException("Geometry archive contains a null topology attribute layer.");
                ITopologyAttributeLayer restored = layers[i].Restore();
                if (!names.Add(restored.Name)) throw new ArgumentException("Duplicate topology attribute layer '" + restored.Name + "'.");
                string error;
                if (!restored.ValidateAgainst(mesh, out error))
                    throw new ArgumentException("Topology attribute layer '" + restored.Name + "' is invalid: " + error);
            }
        }

        private static void ValidateMaterialSlots(HalfEdgeMesh mesh, IList<ShipDesignMaterialSlotArchive> slots)
        {
            if (slots == null || slots.Count == 0) return;
            for (int i = 0; i < mesh.FaceCount; i++)
            {
                int slot = mesh.GetFace(i).MaterialSlot;
                if (slot < 0 || slot >= slots.Count)
                    throw new ArgumentException("Topology face " + i + " references material slot " + slot + " outside archived slot map of " + slots.Count + " entries.");
            }
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] == null) throw new ArgumentException("Material slot archive contains a null descriptor at index " + i + ".");
                slots[i].ValidateBinding();
            }
        }

        private static ulong NormalizeNextShellIdValue(ulong archivedNextValue, IList<ShellNestingBindingArchive> bindings,
            IList<string> pendingIds, bool allocatorStatePresent)
        {
            // Current documents persist an explicit presence flag because zero means exhausted.
            // A non-zero persisted value must be strictly above every assigned ShellId; otherwise
            // the next allocation could silently recycle a live identity.
            if (allocatorStatePresent)
            {
                if (archivedNextValue != 0UL)
                {
                    if (bindings != null)
                        for (int i = 0; i < bindings.Count; i++)
                        {
                            ShellNestingBindingArchive binding = bindings[i];
                            ulong value;
                            if (binding == null || !ulong.TryParse(binding.shellId, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value == 0UL) continue;
                            if (archivedNextValue <= value) throw new ArgumentException("Persisted ShellId allocator state would reuse an existing ShellId: next=" + archivedNextValue + ", existing=" + value + ".");
                        }
                    if (pendingIds != null)
                        for (int i = 0; i < pendingIds.Count; i++)
                        {
                            ulong value;
                            if (!ulong.TryParse(pendingIds[i], NumberStyles.None, CultureInfo.InvariantCulture, out value) || value == 0UL) continue;
                            if (archivedNextValue <= value) throw new ArgumentException("Persisted ShellId allocator state would reuse a pending ShellId: next=" + archivedNextValue + ", pending=" + value + ".");
                        }
                }
                return archivedNextValue;
            }
            ulong next = 1UL;
            if (bindings != null)
                for (int i = 0; i < bindings.Count; i++)
                {
                    ShellNestingBindingArchive binding = bindings[i];
                    ulong value;
                    if (binding == null || !ulong.TryParse(binding.shellId, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value == 0UL) continue;
                    if (next != 0UL && value >= next) next = value == ulong.MaxValue ? 0UL : value + 1UL;
                }
            if (pendingIds != null)
                for (int i = 0; i < pendingIds.Count; i++)
                {
                    ulong value;
                    if (!ulong.TryParse(pendingIds[i], NumberStyles.None, CultureInfo.InvariantCulture, out value) || value == 0UL) continue;
                    if (next != 0UL && value >= next) next = value == ulong.MaxValue ? 0UL : value + 1UL;
                }
            return next;
        }

        private void ValidateShellIdContinuity(ShellNestingExpectation expectation)
        {
            var currentlyAssigned = new HashSet<ulong>();
            if (shellNestingBindings != null)
            {
                for (int i = 0; i < shellNestingBindings.Count; i++)
                {
                    ShellNestingBindingArchive binding = shellNestingBindings[i];
                    ulong value;
                    if (binding == null || !ulong.TryParse(binding.shellId, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value == 0UL)
                        throw new FormatException("Existing shell metadata contains an invalid ShellId at index " + i + ".");
                    currentlyAssigned.Add(value);
                }
            }

            var remapCandidates = new HashSet<ulong>();
            if (pendingShellIdentityIds != null)
                for (int i = 0; i < pendingShellIdentityIds.Count; i++)
                {
                    ulong value;
                    if (!ulong.TryParse(pendingShellIdentityIds[i], NumberStyles.None, CultureInfo.InvariantCulture, out value) || value == 0UL)
                        throw new FormatException("Pending shell identity metadata contains an invalid ShellId at index " + i + ".");
                    remapCandidates.Add(value);
                }

            for (int i = 0; i < expectation.Bindings.Count; i++)
            {
                ulong requested = expectation.Bindings[i].Id.Value;
                if (currentlyAssigned.Contains(requested) || remapCandidates.Contains(requested)) continue;
                ulong allocatorFloor = NextShellIdValue;
                if (allocatorFloor == 0UL || requested < allocatorFloor)
                    throw new ArgumentException("ShellId " + requested + " is not currently active and is below the persisted monotonic allocator floor " +
                        allocatorFloor + "; retired identities cannot be reused. Allocate a fresh ShellId.", nameof(expectation));
            }
        }

        private static ulong AdvanceShellIdFloor(ulong currentNextValue, ShellNestingExpectation expectation)
        {
            ulong next = currentNextValue;
            for (int i = 0; i < expectation.Bindings.Count; i++)
            {
                ulong value = expectation.Bindings[i].Id.Value;
                if (next != 0UL && value >= next) next = value == ulong.MaxValue ? 0UL : value + 1UL;
            }
            return next;
        }


        private static List<string> NormalizePendingShellIdentityIds(IList<string> source,
            IList<ShellNestingBindingArchive> activeBindings)
        {
            var result = new List<string>();
            var seen = new HashSet<ulong>();
            if (activeBindings != null)
                for (int i = 0; i < activeBindings.Count; i++)
                {
                    ShellNestingBindingArchive binding = activeBindings[i];
                    ulong active;
                    if (binding == null || !ulong.TryParse(binding.shellId, NumberStyles.None, CultureInfo.InvariantCulture, out active) || active == 0UL)
                        continue; // Active metadata validation reports the precise malformed record.
                    seen.Add(active);
                }
            if (source != null)
                for (int i = 0; i < source.Count; i++)
                {
                    ulong value;
                    if (!ulong.TryParse(source[i], NumberStyles.None, CultureInfo.InvariantCulture, out value) || value == 0UL)
                        throw new ArgumentException("Pending shell identity list contains an invalid ShellId at index " + i + ".");
                    if (!seen.Add(value))
                        throw new ArgumentException("Pending shell identity list contains a duplicate or still-active ShellId " + value + ".");
                    result.Add(value.ToString(CultureInfo.InvariantCulture));
                }
            result.Sort((a, b) => ulong.Parse(a, CultureInfo.InvariantCulture).CompareTo(ulong.Parse(b, CultureInfo.InvariantCulture)));
            return result;
        }

        private static List<string> MergeShellIdentityCandidateIds(IList<string> first, IList<string> second)
        {
            var values = new SortedSet<ulong>();
            AddPendingShellIdentityCandidates(values, first, nameof(first));
            AddPendingShellIdentityCandidates(values, second, nameof(second));
            var result = new List<string>(values.Count);
            foreach (ulong value in values) result.Add(value.ToString(CultureInfo.InvariantCulture));
            return result;
        }

        private static void AddPendingShellIdentityCandidates(SortedSet<ulong> target,
            IList<string> source, string parameterName)
        {
            if (source == null) return;
            for (int i = 0; i < source.Count; i++)
            {
                ulong value;
                if (!ulong.TryParse(source[i], NumberStyles.None, CultureInfo.InvariantCulture, out value) || value == 0UL)
                    throw new ArgumentException("Pending shell identity candidates contain an invalid ShellId at index " + i + ".", parameterName);
                target.Add(value);
            }
        }

        private static List<string> MergeShellIdentityCandidates(IList<string> existingCandidates,
            IList<ShellNestingBindingArchive> activeBindings)
        {
            var values = new SortedSet<ulong>();
            if (existingCandidates != null)
                for (int i = 0; i < existingCandidates.Count; i++)
                {
                    ulong value;
                    if (ulong.TryParse(existingCandidates[i], NumberStyles.None, CultureInfo.InvariantCulture, out value) && value != 0UL)
                        values.Add(value);
                }
            if (activeBindings != null)
                for (int i = 0; i < activeBindings.Count; i++)
                {
                    ShellNestingBindingArchive binding = activeBindings[i];
                    ulong value;
                    if (binding != null && ulong.TryParse(binding.shellId, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value != 0UL)
                        values.Add(value);
                }
            var result = new List<string>(values.Count);
            foreach (ulong value in values) result.Add(value.ToString(CultureInfo.InvariantCulture));
            return result;
        }

        private static List<ShellNestingBindingArchive> CaptureShellNestingArchives(ShellNestingExpectation expectation)
        {
            var copy = new List<ShellNestingBindingArchive>(expectation.Bindings.Count);
            for (int i = 0; i < expectation.Bindings.Count; i++)
            {
                ShellNestingBinding binding = expectation.Bindings[i];
                var saved = new ShellNestingBindingArchive
                {
                    shellId = binding.Id.Value.ToString(CultureInfo.InvariantCulture),
                    expectedParentShellId = binding.ExpectedParentShellId.HasValue
                        ? binding.ExpectedParentShellId.Value.Value.ToString(CultureInfo.InvariantCulture) : string.Empty,
                    expectedGenus = binding.ExpectedGenus
                };
                for (int f = 0; f < binding.FaceIds.Count; f++)
                    saved.faceIds.Add(binding.FaceIds[f].Value.ToString(CultureInfo.InvariantCulture));
                copy.Add(saved);
            }
            return copy;
        }

        private static List<ShellNestingBindingArchive> CloneShellNestingArchives(IList<ShellNestingBindingArchive> source)
        {
            var copy = new List<ShellNestingBindingArchive>();
            if (source != null)
                for (int i = 0; i < source.Count; i++) copy.Add(source[i] == null ? null : source[i].Clone());
            return copy;
        }

        private static List<TopologyAttributeLayerArchive> CloneAttributeArchives(IList<TopologyAttributeLayerArchive> source)
        {
            List<TopologyAttributeLayerArchive> copy = new List<TopologyAttributeLayerArchive>();
            if (source != null) for (int i = 0; i < source.Count; i++) copy.Add(source[i] == null ? null : source[i].Clone());
            return copy;
        }

        private static List<ShipDesignMaterialSlotArchive> CloneMaterialArchives(IList<ShipDesignMaterialSlotArchive> source)
        {
            List<ShipDesignMaterialSlotArchive> copy = new List<ShipDesignMaterialSlotArchive>();
            if (source != null) for (int i = 0; i < source.Count; i++) copy.Add(source[i] == null ? null : source[i].Clone());
            return copy;
        }

        private static string NormalizePartId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Geometry part ID cannot be empty.", nameof(value));
            return value.Trim();
        }
    }
}
