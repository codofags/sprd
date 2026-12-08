using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Versioned persistence envelope for editable authoring data. Preview meshes/caches are excluded.</summary>
    public static class ShipDesignDocumentSerializer
    {
        [Serializable]
        private sealed class SaveData
        {
            public int documentSchemaVersion;
            public string documentId;
            public long revision;
            public string blueprintJson;
            public List<FeatureSaveData> features = new List<FeatureSaveData>();
            public List<GeometrySaveData> geometry = new List<GeometrySaveData>();
            public SparseVoxelGridArchive voxelGrid = new SparseVoxelGridArchive();
            public List<ShipDesignHullPartRecord> hullParts = new List<ShipDesignHullPartRecord>();
        }

        [Serializable]
        private sealed class FeatureSaveData
        {
            public string featureId;
            public string sourceNodeId;
            public ShipDesignFeatureKind kind;
            public ShipBlueprintNodeRole role;
        }

        [Serializable]
        private sealed class GeometrySaveData
        {
            public string featureId;
            public string partId;
            public HalfEdgeMeshArchive topology;
            public List<TopologyAttributeLayerArchive> attributeLayers = new List<TopologyAttributeLayerArchive>();
            public List<ShipDesignMaterialSlotArchive> materialSlots = new List<ShipDesignMaterialSlotArchive>();
            public List<ShellNestingBindingArchive> shellNestingBindings = new List<ShellNestingBindingArchive>();
            public List<string> pendingShellIdentityIds = new List<string>();
            public string nextShellIdValue = "1";
            public bool hasShellIdAllocatorState;
        }

        public static string ToJson(ShipDesignDocument document, bool prettyPrint = true)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            SaveData data = new SaveData
            {
                documentSchemaVersion = document.DocumentSchemaVersion,
                documentId = document.DocumentId,
                revision = document.Revision.Value,
                blueprintJson = ShipBlueprintSerializer.ToJson(document.CopyBlueprint(), false)
            };
            for (int i = 0; i < document.Features.Count; i++)
            {
                ShipDesignFeatureRecord feature = document.Features[i];
                data.features.Add(new FeatureSaveData
                {
                    featureId = feature.FeatureId,
                    sourceNodeId = feature.SourceNodeId,
                    kind = feature.Kind,
                    role = feature.Role
                });
            }
            for (int i = 0; i < document.GeometryFeatureCount; i++)
            {
                ShipDesignGeometryRecord record = document.Geometry[i];
                data.geometry.Add(new GeometrySaveData
                {
                    featureId = record.FeatureId,
                    partId = record.PartId,
                    topology = record.CopyArchive(),
                    attributeLayers = new List<TopologyAttributeLayerArchive>(record.CopyAttributeLayerArchives()),
                    materialSlots = new List<ShipDesignMaterialSlotArchive>(record.CopyMaterialSlotArchives()),
                    shellNestingBindings = new List<ShellNestingBindingArchive>(record.CopyShellNestingBindingArchives()),
                    pendingShellIdentityIds = new List<string>(record.CopyPendingShellIdentityIds()),
                    nextShellIdValue = record.NextShellIdValue.ToString(CultureInfo.InvariantCulture),
                    hasShellIdAllocatorState = true
                });
            }
            data.voxelGrid = document.CopyVoxelGridArchive();
            data.hullParts = document.CopyHullParts();
            return JsonUtility.ToJson(data, prettyPrint);
        }

        public static ShipDesignDocument FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) throw new ArgumentException("Design document JSON is empty.", nameof(json));
            SaveData data;
            try { data = JsonUtility.FromJson<SaveData>(json); }
            catch (Exception exception)
            {
                throw new FormatException("Could not parse ShipDesignDocument JSON.", exception);
            }
            if (data == null) throw new FormatException("Design document JSON produced an empty payload.");
            if (data.documentSchemaVersion <= 0)
                throw new FormatException("Design document does not contain a valid schema version.");
            if (data.documentSchemaVersion > ShipDesignDocument.CurrentSchemaVersion)
                throw new NotSupportedException("Design document schema is newer than this package supports.");
            if (string.IsNullOrWhiteSpace(data.documentId))
                throw new FormatException("Design document ID is missing.");
            if (data.revision < 0) throw new FormatException("Design document revision cannot be negative.");
            if (string.IsNullOrWhiteSpace(data.blueprintJson))
                throw new FormatException("Design document does not contain its Blueprint compatibility payload.");

            ShipBlueprintV6 blueprint = ShipBlueprintSerializer.FromJson(data.blueprintJson);
            List<ShipDesignFeatureRecord> features = new List<ShipDesignFeatureRecord>();
            if (data.features != null)
            {
                for (int i = 0; i < data.features.Count; i++)
                {
                    FeatureSaveData feature = data.features[i];
                    if (feature == null) throw new FormatException("Design document contains a null feature record.");
                    try
                    {
                        features.Add(new ShipDesignFeatureRecord(feature.featureId, feature.sourceNodeId,
                            feature.kind, feature.role));
                    }
                    catch (ArgumentException exception)
                    {
                        throw new FormatException("Design document contains an invalid feature record at index " + i + ".", exception);
                    }
                }
            }
            if (features.Count == 0) features = ShipDesignDocument.BuildFeatureIndex(blueprint, null);
            List<ShipDesignGeometryRecord> geometry = new List<ShipDesignGeometryRecord>();
            if (data.geometry != null)
            {
                for (int i = 0; i < data.geometry.Count; i++)
                {
                    GeometrySaveData saved = data.geometry[i];
                    if (saved == null || string.IsNullOrWhiteSpace(saved.featureId) || saved.topology == null)
                        throw new FormatException("Design document contains an invalid geometry record at index " + i + ".");
                    try
                    {
                        ulong nextShellIdValue = 0UL;
                        if (saved.hasShellIdAllocatorState &&
                            !ulong.TryParse(saved.nextShellIdValue, NumberStyles.None, CultureInfo.InvariantCulture, out nextShellIdValue))
                            throw new FormatException("Design document geometry record " + i + " has an invalid next ShellId allocator value.");
                        geometry.Add(new ShipDesignGeometryRecord(saved.featureId,
                            string.IsNullOrWhiteSpace(saved.partId) ? "main" : saved.partId,
                            saved.topology, saved.attributeLayers, saved.materialSlots, saved.shellNestingBindings,
                            saved.pendingShellIdentityIds, nextShellIdValue, saved.hasShellIdAllocatorState));
                    }
                    catch (Exception exception) { throw new FormatException("Design document geometry record " + i + " is invalid.", exception); }
                }
            }
            try
            {
                return ShipDesignDocument.Restore(data.documentId, data.revision,
                    data.documentSchemaVersion, blueprint, features, geometry, data.voxelGrid, data.hullParts);
            }
            catch (ArgumentException exception)
            {
                throw new FormatException("Design document feature index is inconsistent with its Blueprint.", exception);
            }
        }
    }
}
