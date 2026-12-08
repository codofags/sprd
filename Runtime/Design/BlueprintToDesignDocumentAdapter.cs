using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Temporary boundary between existing Blueprint v1-v3 projects and the new authoring document.</summary>
    public static class BlueprintToDesignDocumentAdapter
    {
        public static ShipDesignDocument Import(ShipBlueprintV6 blueprint)
        {
            return Import(blueprint, null);
        }

        public static ShipDesignDocument Import(ShipBlueprintV6 blueprint, IList<HullPartDocument> hullParts)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));
            ShipBlueprintV6 migrated = ShipDesignDocument.CloneBlueprint(blueprint);
            List<ShipDesignHullPartRecord> hullRecords = new List<ShipDesignHullPartRecord>();
            if (hullParts != null)
                for (int i = 0; i < hullParts.Count; i++) hullRecords.Add(ShipDesignHullPartRecord.FromDocument(hullParts[i]));
            return new ShipDesignDocument(ShipStableId.New("document"), 0L,
                migrated, ShipDesignDocument.BuildFeatureIndex(migrated, null), null, null, hullRecords);
        }

        /// <summary>
        /// Re-bases an existing authoring document onto a changed Blueprint while preserving stable
        /// FeatureIds, topology archives and voxel data for nodes that still exist. Geometry belonging
        /// to deleted nodes is discarded; new nodes receive fresh feature records.
        /// </summary>
        public static ShipDesignDocument Rebase(ShipDesignDocument existing, ShipBlueprintV6 replacement)
        {
            if (existing == null) throw new ArgumentNullException(nameof(existing));
            if (replacement == null) throw new ArgumentNullException(nameof(replacement));
            ShipBlueprintV6 migrated = ShipDesignDocument.CloneBlueprint(replacement);
            ShipDesignDocumentSnapshot snapshot = existing.CreateSnapshot();
            List<ShipDesignFeatureRecord> previousFeatures = new List<ShipDesignFeatureRecord>();
            for (int i = 0; i < snapshot.Features.Count; i++) previousFeatures.Add(snapshot.Features[i].Clone());
            List<ShipDesignFeatureRecord> features = ShipDesignDocument.BuildFeatureIndex(migrated, previousFeatures);
            HashSet<string> validFeatureIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < features.Count; i++) validFeatureIds.Add(features[i].FeatureId);
            ShipBlueprintV6 previousBlueprint = snapshot.Blueprint;
            List<ShipDesignGeometryRecord> geometry = new List<ShipDesignGeometryRecord>();
            for (int i = 0; i < snapshot.Geometry.Count; i++)
            {
                ShipDesignGeometryRecord record = snapshot.Geometry[i];
                if (!validFeatureIds.Contains(record.FeatureId)) continue;
                ShipDesignFeatureRecord feature = null;
                for (int f = 0; f < features.Count; f++)
                    if (string.Equals(features[f].FeatureId, record.FeatureId, StringComparison.Ordinal)) { feature = features[f]; break; }
                if (feature == null) continue;
                ShipBlueprintNode oldNode = previousBlueprint.FindNode(feature.SourceNodeId);
                ShipBlueprintNode newNode = migrated.FindNode(feature.SourceNodeId);
                // A module replacement changes the source geometry contract; do not attach an
                // authored topology from the old module to a new module with the same NodeId.
                if (oldNode == null || newNode == null ||
                    !string.Equals(oldNode.ModuleId, newNode.ModuleId, StringComparison.Ordinal)) continue;
                geometry.Add(record.Clone());
            }
            return new ShipDesignDocument(existing.DocumentId, checked(existing.Revision.Value + 1L),
                migrated, features, geometry, snapshot.CopyVoxelGridArchive(), snapshot.CopyHullParts());
        }

        /// <summary>Imports legacy v6 JSON through the existing schema 1/2/3 migration reader.</summary>
        public static ShipDesignDocument ImportJson(string blueprintJson)
        {
            return Import(ShipBlueprintSerializer.FromJson(blueprintJson));
        }

        /// <summary>Exports the supported H0 authoring subset without dropping Blueprint fields.</summary>
        public static ShipBlueprintV6 Export(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return document.CopyBlueprint();
        }
    }

    public static class ShipStableId
    {
        public static string New(string prefix)
        {
            string safePrefix = string.IsNullOrWhiteSpace(prefix) ? "id" : prefix.Trim();
            return safePrefix + "/" + Guid.NewGuid().ToString("N");
        }
    }
}
