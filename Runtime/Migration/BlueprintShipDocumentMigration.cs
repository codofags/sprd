using System;
using System.Collections.Generic;
using System.Text;
using Ship.Model;

namespace SporeShipCreator
{
    public enum BlueprintMigrationSeverity { Warning = 0, Error = 1 }

    public sealed class BlueprintMigrationIssue
    {
        public BlueprintMigrationSeverity Severity { get; }
        public string NodeId { get; }
        public string Code { get; }
        public string Message { get; }
        public string SourceParentNodeId { get; }
        public string SourceRole { get; }
        public string SourceNodeKind { get; }
        public string SourceModuleId { get; }
        public bool HasSourceTransform { get; }
        public bool HasSourceAttachment { get; }
        public bool HasSourcePaint { get; }
        public int SourceSubSeed { get; }
        public bool SourceLocked { get; }
        public string SourcePort { get; }
        public bool HasSourceCatalogDefinition { get; }
        public string SourceCatalogDisplayName { get; }
        public string SourceCatalogCategory { get; }
        public string SourceCatalogShape { get; }

        public BlueprintMigrationIssue(BlueprintMigrationSeverity severity, string nodeId, string code, string message,
            string sourceParentNodeId = null, string sourceRole = null, string sourceNodeKind = null,
            string sourceModuleId = null, bool hasSourceTransform = false,
            bool hasSourceAttachment = false, bool hasSourcePaint = false,
            int sourceSubSeed = 0, bool sourceLocked = false, string sourcePort = null,
            bool hasSourceCatalogDefinition = false, string sourceCatalogDisplayName = null,
            string sourceCatalogCategory = null, string sourceCatalogShape = null)
        {
            Severity = severity; NodeId = nodeId ?? string.Empty; Code = code ?? string.Empty;
            Message = message ?? string.Empty; SourceParentNodeId = sourceParentNodeId ?? string.Empty;
            SourceRole = sourceRole ?? string.Empty; SourceNodeKind = sourceNodeKind ?? string.Empty;
            SourceModuleId = sourceModuleId ?? string.Empty; HasSourceTransform = hasSourceTransform;
            HasSourceAttachment = hasSourceAttachment; HasSourcePaint = hasSourcePaint;
            SourceSubSeed = sourceSubSeed; SourceLocked = sourceLocked; SourcePort = sourcePort ?? string.Empty;
            HasSourceCatalogDefinition = hasSourceCatalogDefinition;
            SourceCatalogDisplayName = sourceCatalogDisplayName ?? string.Empty;
            SourceCatalogCategory = sourceCatalogCategory ?? string.Empty;
            SourceCatalogShape = sourceCatalogShape ?? string.Empty;
        }
        public override string ToString() => Severity + " " + Code + " [" + NodeId + "]: " + Message;
    }

    public sealed class BlueprintMigrationResult
    {
        private readonly List<BlueprintMigrationIssue> issues;
        public ShipDocument Document { get; }
        public IReadOnlyList<BlueprintMigrationIssue> Issues => issues.AsReadOnly();
        public bool IsComplete { get; }
        public bool HasErrors
        {
            get { for (int i = 0; i < issues.Count; i++) if (issues[i].Severity == BlueprintMigrationSeverity.Error) return true; return false; }
        }
        internal BlueprintMigrationResult(ShipDocument document, List<BlueprintMigrationIssue> issues, bool complete)
        { Document = document; this.issues = issues; IsComplete = complete; }
    }

    /// <summary>
    /// v6 Blueprint -> ShipDocument one-way importer. It converts the root hull and every exact
    /// ParametricPartCatalog ModuleId attached through an explicit Surface mount, retaining source role
    /// and node semantics as metadata. Unknown IDs, unmapped parents and socket mounts remain errors.
    /// The complete source Blueprint JSON remains in GeneratorSettings for recovery.
    /// </summary>
    public static class BlueprintShipDocumentMigration
    {
        public const string SourceBlueprintExtension = "legacy.blueprint.v6.json";
        public const string SourceNodeIdExtension = "legacy.blueprint.root-node-id";

        public static BlueprintMigrationResult Import(ShipBlueprintV6 blueprint, bool allowPartial = false)
        {
            if (blueprint == null) throw new ArgumentNullException(nameof(blueprint));
            var issues = new List<BlueprintMigrationIssue>();

            ShipParameterValues dna = blueprint.DNA.Parameters.Values;
            var values = new Dictionary<string, ParamValue>(StringComparer.Ordinal)
            {
                ["length"] = ParamValue.FromFloat(dna.hullLength),
                ["profileSides"] = ParamValue.FromInteger(16),
                ["spineSegments"] = ParamValue.FromInteger(32),
                ["profileKeys"] = ParamValue.FromProfileList(new ParamProfileList(new[]
                {
                    new ParamProfileKey(0d, new Vector2d(dna.hullWidth * 0.5d, dna.hullHeight * 0.5d)),
                    new ParamProfileKey(1d, new Vector2d(dna.hullWidth * 0.5d, dna.hullHeight * 0.5d))
                }))
            };

            PartId rootId = StablePartId(blueprint.Root.NodeId);
            var root = new Part(rootId, PartKind.Hull, null, Attachment.None, Transform3d.Identity,
                new ParamBlock("hull.v1", values), PartOrigin.User, blueprint.Root.Locked,
                userLabel: "Legacy Blueprint Root (" + blueprint.Root.NodeId + ")",
                tags: new[] { "legacy-blueprint", "legacy-node:" + blueprint.Root.NodeId });

            var importedParts = new List<Part> { root };
            AppendCatalogNodes(blueprint.Root, rootId, true, importedParts, issues);

            string sourceJson = ShipBlueprintSerializer.ToJson(blueprint, false);
            byte[] sourceBytes = Encoding.UTF8.GetBytes(sourceJson);
            var generatorValues = new Dictionary<string, ParamValue>(StringComparer.Ordinal)
            {
                ["seed"] = ParamValue.FromInteger(blueprint.DNA.Seed),
                ["generatorVersion"] = ParamValue.FromInteger(blueprint.DNA.GeneratorVersion),
                ["family"] = ParamValue.FromString(blueprint.DNA.Family.ToString()),
                ["paletteId"] = ParamValue.FromString(blueprint.DNA.PaletteId),
                ["shipName"] = ParamValue.FromString(blueprint.DNA.ShipName),
                ["assemblyMode"] = ParamValue.FromString(blueprint.DNA.AssemblyMode.ToString()),
                ["hullLength"] = ParamValue.FromFloat(dna.hullLength),
                ["hullWidth"] = ParamValue.FromFloat(dna.hullWidth),
                ["hullHeight"] = ParamValue.FromFloat(dna.hullHeight),
                ["armorThickness"] = ParamValue.FromFloat(dna.armorThickness),
                ["wingSpan"] = ParamValue.FromFloat(dna.wingSpan),
                ["wingRootChord"] = ParamValue.FromFloat(dna.wingRootChord),
                ["wingTipChord"] = ParamValue.FromFloat(dna.wingTipChord),
                ["wingSweep"] = ParamValue.FromFloat(dna.wingSweep),
                ["wingDihedral"] = ParamValue.FromFloat(dna.wingDihedral),
                ["cockpitScale"] = ParamValue.FromFloat(dna.cockpitScale),
                ["engineScale"] = ParamValue.FromFloat(dna.engineScale),
                ["detailDensity"] = ParamValue.FromFloat(dna.detailDensity),
                ["asymmetry"] = ParamValue.FromFloat(dna.asymmetry),
                ["wingRailT"] = ParamValue.FromFloat(dna.wingRailT),
                ["cockpitRailT"] = ParamValue.FromFloat(dna.cockpitRailT),
                ["sidePodRailT"] = ParamValue.FromFloat(dna.sidePodRailT),
                ["layoutRailsInitialized"] = ParamValue.FromBoolean(dna.layoutRailsInitialized),
                ["migrationComplete"] = ParamValue.FromBoolean(false),
                ["migratedCatalogPartCount"] = ParamValue.FromInteger(importedParts.Count - 1)
            };
            var extensions = new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                [SourceBlueprintExtension] = sourceBytes,
                [SourceNodeIdExtension] = Encoding.UTF8.GetBytes(blueprint.Root.NodeId)
            };
            var settings = new GeneratorSettings(new ParamBlock("generator.v1", generatorValues, extensions));
            var document = new ShipDocument(1, unchecked((ulong)(uint)blueprint.DNA.Seed),
                blueprint.DNA.Family.ToString(), Palette.Empty, rootId, importedParts, null, settings);

            DocumentValidationResult validation = DocumentValidator.Validate(document);
            if (!validation.IsValid)
            {
                foreach (DocumentIssue issue in validation.Issues)
                    if (issue.Severity == DocumentIssueSeverity.Error)
                        issues.Add(new BlueprintMigrationIssue(BlueprintMigrationSeverity.Error, string.Empty,
                            "ShipDocumentValidation", issue.ToString()));
            }

            bool complete = issues.Count == 0;
            generatorValues["migrationComplete"] = ParamValue.FromBoolean(complete);
            settings = new GeneratorSettings(new ParamBlock("generator.v1", generatorValues, extensions));
            document = new ShipDocument(1, unchecked((ulong)(uint)blueprint.DNA.Seed),
                blueprint.DNA.Family.ToString(), Palette.Empty, rootId, importedParts, null, settings);

            DocumentValidationResult finalValidation = DocumentValidator.Validate(document);
            bool finalDocumentValid = finalValidation.IsValid;
            if (!finalDocumentValid)
            {
                foreach (DocumentIssue issue in finalValidation.Issues)
                    if (issue.Severity == DocumentIssueSeverity.Error)
                        issues.Add(new BlueprintMigrationIssue(BlueprintMigrationSeverity.Error, string.Empty,
                            "FinalShipDocumentValidation", issue.ToString()));
                complete = false;
                generatorValues["migrationComplete"] = ParamValue.FromBoolean(false);
                settings = new GeneratorSettings(new ParamBlock("generator.v1", generatorValues, extensions));
                document = null;
            }

            // Partial import may omit unsupported source nodes, but it must never return an invalid
            // ShipDocument. Unsupported source data remains recoverable in the opaque Blueprint archive.
            if (!finalDocumentValid || (!complete && !allowPartial)) document = null;
            return new BlueprintMigrationResult(document, issues, complete);
        }

        /// <summary>
        /// Returns the original Blueprint only when the supplied document still carries the source
        /// archive and its root hull parameters match the imported snapshot. Modified documents
        /// require an explicit future export mapping; stale source JSON is never emitted as if current.
        /// </summary>
        public static bool TryExportUnmodified(ShipDocument document, out ShipBlueprintV6 blueprint, out string error)
        {
            blueprint = null;
            error = string.Empty;
            if (document == null) { error = "ShipDocument is null."; return false; }
            byte[] bytes = document.GeneratorSettings.Parameters.GetExtension(SourceBlueprintExtension);
            if (bytes == null) { error = "Document has no original Blueprint source archive."; return false; }
            string json = Encoding.UTF8.GetString(bytes);
            ShipBlueprintV6 source;
            try { source = ShipBlueprintSerializer.FromJson(json); }
            catch (Exception ex) { error = "Original Blueprint archive is invalid: " + ex.Message; return false; }
            if (!document.GeneratorSettings.Parameters.TryGetValue("migrationComplete", out ParamValue completeValue) ||
                completeValue.Kind != ParamValueKind.Boolean || !completeValue.AsBoolean() ||
                document.Parts.Count != 1 || !document.TryGetPart(document.RootPartId, out Part root) ||
                root.Kind != PartKind.Hull || root.Params.SchemaId != "hull.v1")
            { error = "Export is supported only for a complete, unchanged single-root migration subset."; return false; }
            if (document.Revision != 0 || document.Seed != unchecked((ulong)(uint)source.DNA.Seed) ||
                !string.Equals(document.Archetype, source.DNA.Family.ToString(), StringComparison.Ordinal) ||
                root.Locked != source.Root.Locked || !root.LocalTransform.Equals(Transform3d.Identity))
            { error = "Document metadata or root state changed; legacy Blueprint export is not lossless."; return false; }
            if (!root.Params.TryGetValue("length", out ParamValue length) ||
                !root.Params.TryGetValue("profileKeys", out ParamValue profiles) || profiles.Kind != ParamValueKind.ProfileList)
            { error = "Root hull is missing required migration parameters."; return false; }
            ParamProfileList keys = profiles.AsProfileList();
            if (keys.Keys.Count != 2 || Math.Abs(keys.Keys[0].Size.X - keys.Keys[1].Size.X) > 1e-9 ||
                Math.Abs(keys.Keys[0].Size.Y - keys.Keys[1].Size.Y) > 1e-9 ||
                Math.Abs(length.AsFloat() - source.DNA.Parameters.HullLength) > 1e-6 ||
                Math.Abs(keys.Keys[0].Size.X * 2d - source.DNA.Parameters.HullWidth) > 1e-6 ||
                Math.Abs(keys.Keys[0].Size.Y * 2d - source.DNA.Parameters.HullHeight) > 1e-6)
            { error = "Root hull parameters changed; legacy Blueprint export mapping is not yet lossless."; return false; }
            blueprint = source;
            return true;
        }

        private static void AppendCatalogNodes(ShipBlueprintNode sourceParent, PartId mappedParentId,
            bool parentMapped, List<Part> parts, List<BlueprintMigrationIssue> issues)
        {
            for (int i = 0; i < sourceParent.Children.Count; i++)
            {
                ShipBlueprintNode child = sourceParent.Children[i];
                ParametricPartDefinition definition = ParametricPartCatalog.Find(child.ModuleId);
                if (!parentMapped || definition == null || child.SurfaceAttachment == null ||
                    child.SurfaceAttachment.mode != PartAttachmentMode.Surface)
                {
                    AddUnsupportedIssue(child, definition, !parentMapped ? "UnsupportedParentNode" :
                        definition == null ? "UnknownLegacyModuleId" :
                        child.SurfaceAttachment == null ? "MissingExplicitSurfaceAttachment" : "UnsupportedSocketAttachment", issues);
                    // Descendants cannot be attached to a part that did not enter ShipDocument.
                    AppendCatalogNodes(child, mappedParentId, false, parts, issues);
                    continue;
                }

                if (!TryConvertCatalogNode(child, mappedParentId, definition, PartOrigin.User,
                    "legacy-blueprint", out Part converted, out string conversionError))
                {
                    AddUnsupportedIssue(child, definition, "InvalidCatalogNodeData", issues, conversionError);
                    AppendCatalogNodes(child, mappedParentId, false, parts, issues);
                    continue;
                }

                parts.Add(converted);
                AppendCatalogNodes(child, converted.Id, true, parts, issues);
            }
        }

        private static void AddUnsupportedIssue(ShipBlueprintNode node, ParametricPartDefinition definition,
            string code, List<BlueprintMigrationIssue> issues, string detail = null)
        {
            bool hasCatalog = definition != null;
            string sourceDescription = hasCatalog
                ? " Exact catalogue entry: name='" + definition.DisplayName + "'; category='" + definition.Category + "'; shape='" + definition.Shape + "'."
                : " No exact ParametricPartCatalog entry exists for this ModuleId.";
            string message = "Node cannot be represented by the current native ShipDocument importer. " +
                "Parent='" + node.ParentNodeId + "'; role='" + node.Role + "'; kind='" + node.NodeKind +
                "'; moduleId='" + node.ModuleId + "'; subSeed=" + node.SubSeed + "; locked=" + node.Locked +
                "; transform=" + (node.PartTransform != null) + "; attachment=" + (node.SurfaceAttachment != null) +
                "; paint=" + (node.PaintSpec != null) + "; port='" + node.Port + "'." + sourceDescription +
                (string.IsNullOrEmpty(detail) ? string.Empty : " Conversion detail: " + detail) +
                " The full node and its descendants remain in the original Blueprint source archive; they were not approximated and no geometry was substituted.";
            issues.Add(new BlueprintMigrationIssue(BlueprintMigrationSeverity.Error, node.NodeId,
                code, message, node.ParentNodeId, node.Role.ToString(), node.NodeKind.ToString(), node.ModuleId,
                node.PartTransform != null, node.SurfaceAttachment != null, node.PaintSpec != null,
                node.SubSeed, node.Locked, node.Port.ToString(), hasCatalog,
                hasCatalog ? definition.DisplayName : null,
                hasCatalog ? definition.Category.ToString() : null,
                hasCatalog ? definition.Shape.ToString() : null));
        }

        internal static bool TryConvertCatalogNode(ShipBlueprintNode node, PartId parentId,
            ParametricPartDefinition definition, PartOrigin origin, string provenanceTag,
            out Part part, out string error)
        {
            if (node == null)
            {
                part = null;
                error = "Source Blueprint node is null.";
                return false;
            }
            return ParametricPartDocumentFactory.TryCreateMountedPart(
                node.NodeId, node.ParentNodeId, node.ModuleId, node.SubSeed, node.Locked,
                node.Role.ToString(), node.NodeKind, node.Port, node.PartTransform,
                node.SurfaceAttachment, node.PaintSpec, parentId, definition, origin,
                provenanceTag, out part, out error);
        }

        internal static PartId StablePartId(string sourceNodeId)
            => ParametricPartDocumentFactory.StablePartId(sourceNodeId);
    }
}
