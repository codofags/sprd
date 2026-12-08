using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Unity JsonUtility adapter for saving and restoring immutable v6 snapshots.</summary>
    public static class ShipBlueprintSerializer
    {
        [Serializable]
        private sealed class SaveData
        {
            public int schemaVersion;
            public int seed;
            public int generatorVersion;
            public int seedAlgorithmVersion;
            public ShipFamily family;
            public string paletteId;
            public string shipName;
            public ShipAssemblyMode assemblyMode;
            public ShipParameterValues parameters;
            public NodeSaveData root;
        }

        [Serializable]
        private sealed class NodeSaveData
        {
            public string nodeId;
            public string parentNodeId;
            public ShipBlueprintNodeRole role;
            public string moduleId;
            public int subSeed;
            public bool locked;
            public List<NodeSaveData> children = new List<NodeSaveData>();
            public PartTransformSpec partTransform;
            public SurfaceAttachmentSpec surfaceAttachment;
            public ShipNodeKind nodeKind;
            public PartPaintSpec paintSpec;
            public NodePort nodePort;
        }

        public static string ToJson(ShipBlueprintV6 blueprint, bool prettyPrint = true)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));
            SaveData data = new SaveData
            {
                schemaVersion = blueprint.SchemaVersion,
                seed = blueprint.DNA.Seed,
                generatorVersion = blueprint.DNA.GeneratorVersion,
                seedAlgorithmVersion = SeedContext.AlgorithmVersion,
                family = blueprint.DNA.Family,
                paletteId = blueprint.DNA.PaletteId,
                shipName = blueprint.DNA.ShipName,
                assemblyMode = blueprint.DNA.AssemblyMode,
                parameters = blueprint.DNA.Parameters.Values,
                root = ToNodeData(blueprint.Root)
            };
            return JsonUtility.ToJson(data, prettyPrint);
        }

        public static ShipBlueprintV6 FromJson(string json)
        {
            if (string.IsNullOrEmpty(json)) throw new ArgumentException("Blueprint JSON is empty.", nameof(json));
            SaveData data;
            try { data = JsonUtility.FromJson<SaveData>(json); }
            catch (Exception exception)
            {
                throw new FormatException("Could not parse v6 ship blueprint JSON.", exception);
            }

            if (data == null || data.root == null)
                throw new FormatException("Blueprint JSON does not contain a root assembly node.");
            if (data.schemaVersion <= 0)
                throw new FormatException("Blueprint does not contain a valid schema version.");
            if (data.schemaVersion > ShipBlueprintV6.CurrentSchemaVersion)
                throw new NotSupportedException("Blueprint schema is newer than this package supports.");
            if (data.generatorVersion > ShipDNA.CurrentGeneratorVersion)
                throw new NotSupportedException("Blueprint was created by a newer generator version.");
            if (!Enum.IsDefined(typeof(ShipFamily), data.family))
                throw new FormatException("Blueprint contains an unknown ship family.");
            if (data.seedAlgorithmVersion > SeedContext.AlgorithmVersion)
                throw new NotSupportedException("Blueprint uses a newer SeedContext algorithm.");
            if (data.seedAlgorithmVersion <= 0)
                throw new FormatException("Blueprint does not contain a valid SeedContext algorithm version.");

            ValidateTree(data.root, string.Empty, 0, new HashSet<string>());
            if (data.root.role != ShipBlueprintNodeRole.Root)
                throw new FormatException("The root assembly node must have role Root.");

            ShipParameterValues migratedParameters = data.parameters;
            if (data.schemaVersion < 3)
            {
                // v1/v2 payloads predate normalized interactive layout rails.
                migratedParameters.wingRailT = .5f;
                migratedParameters.cockpitRailT = .5f;
                migratedParameters.sidePodRailT = .5f;
                migratedParameters.layoutRailsInitialized = true;
            }
            ShipDNA dna = new ShipDNA(data.seed, data.generatorVersion, data.family,
                new ShipParameters(migratedParameters), data.paletteId, data.shipName,
                Enum.IsDefined(typeof(ShipAssemblyMode), data.assemblyMode)
                    ? data.assemblyMode : ShipAssemblyMode.AerospaceStrict);
            ShipBlueprintNode root = FromNodeData(data.root, 0, data.schemaVersion);
            // Data has now been migrated to the current in-memory schema. Persist subsequent
            // edits as the current version so new morph/paint fields are not discarded again.
            return new ShipBlueprintV6(dna, root, ShipBlueprintV6.CurrentSchemaVersion);
        }

        private static void ValidateTree(NodeSaveData data, string expectedParentId, int depth,
            HashSet<string> ids)
        {
            if (data == null) throw new FormatException("Blueprint contains an empty assembly node.");
            if (depth > 32) throw new FormatException("Blueprint assembly tree exceeds the maximum supported depth.");
            if (string.IsNullOrEmpty(data.nodeId)) throw new FormatException("Blueprint node ID is empty.");
            if (data.parentNodeId != (expectedParentId ?? string.Empty))
                throw new FormatException("Invalid parent ID for assembly node '" + data.nodeId + "'.");
            if (!Enum.IsDefined(typeof(ShipBlueprintNodeRole), data.role))
                throw new FormatException("Unknown node role for assembly node '" + data.nodeId + "'.");
            if (!ids.Add(data.nodeId))
                throw new FormatException("Duplicate assembly node ID '" + data.nodeId + "'.");

            if (data.children == null) return;
            if (data.children.Count > 1024)
                throw new FormatException("Assembly node '" + data.nodeId + "' has too many children.");
            for (int i = 0; i < data.children.Count; i++)
                ValidateTree(data.children[i], data.nodeId, depth + 1, ids);
        }

        private static NodeSaveData ToNodeData(ShipBlueprintNode node)
        {
            NodeSaveData result = new NodeSaveData
            {
                nodeId = node.NodeId,
                parentNodeId = node.ParentNodeId,
                role = node.Role,
                moduleId = node.ModuleId,
                subSeed = node.SubSeed,
                locked = node.Locked,
                partTransform = node.PartTransform == null ? null : node.PartTransform.Clone(),
                surfaceAttachment = node.SurfaceAttachment == null ? null : node.SurfaceAttachment.Clone(),
                nodeKind = node.NodeKind,
                paintSpec = node.PaintSpec == null ? null : node.PaintSpec.Clone(),
                nodePort = node.Port
            };
            for (int i = 0; i < node.Children.Count; i++)
                result.children.Add(ToNodeData(node.Children[i]));
            return result;
        }

        private static ShipBlueprintNode FromNodeData(NodeSaveData data, int depth, int schemaVersion)
        {
            if (data == null) throw new FormatException("Blueprint contains an empty assembly node.");
            if (depth > 32) throw new FormatException("Blueprint assembly tree exceeds the maximum supported depth.");
            List<ShipBlueprintNode> children = new List<ShipBlueprintNode>();
            if (data.children != null)
            {
                for (int i = 0; i < data.children.Count; i++)
                    children.Add(FromNodeData(data.children[i], depth + 1, schemaVersion));
            }
            PartTransformSpec partTransform = data.partTransform == null
                ? null : data.partTransform.Clone();
            if (partTransform != null && schemaVersion < 2)
            {
                // Schema 1 predates shape keys. Preserve the legacy geometry convention:
                // roundness=1 keeps the original circular section; taper/bulge remain neutral.
                partTransform.roundness = 1f;
                partTransform.taperFront = 1f;
                partTransform.taperRear = 1f;
                partTransform.bulge = 0f;
            }
            PartPaintSpec migratedPaint = data.paintSpec == null ? null : data.paintSpec.Clone();
            if (migratedPaint != null) migratedPaint.Sanitize();

            return new ShipBlueprintNode(data.nodeId, data.parentNodeId, data.role,
                data.moduleId, data.subSeed, data.locked, children, partTransform,
                data.surfaceAttachment, Enum.IsDefined(typeof(ShipNodeKind), data.nodeKind)
                    ? data.nodeKind : ShipNodeKind.LegacyModule, migratedPaint,
                Enum.IsDefined(typeof(NodePort), data.nodePort) && data.nodePort != NodePort.Unspecified
                    ? data.nodePort : NodePort.Surface);
        }
    }
}
