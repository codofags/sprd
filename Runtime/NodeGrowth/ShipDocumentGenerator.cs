using System;
using System.Collections.Generic;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Result of producing a native SkeletonGraph-backed ShipDocument.</summary>
    public sealed class ShipDocumentGenerationResult
    {
        public bool Succeeded { get; }
        public ShipDocument Document { get; }
        public string Message { get; }
        public int GeneratedPartCount { get; }
        public int StructuralPartCount { get; }
        /// <summary>Canonical geometry payload produced by the same document adapter used by editor preview/export.</summary>
        public DocumentGeometryBuildResult Geometry { get; }
        /// <summary>Complete document/assembly validation report; null when generation failed before geometry validation.</summary>
        public DocumentAssemblyGeometryValidationResult GeometryValidation { get; }

        internal ShipDocumentGenerationResult(bool succeeded, ShipDocument document, string message,
            int generatedPartCount, int structuralPartCount, DocumentGeometryBuildResult geometry = null,
            DocumentAssemblyGeometryValidationResult geometryValidation = null)
        {
            Succeeded = succeeded;
            Document = document;
            Message = message ?? string.Empty;
            GeneratedPartCount = generatedPartCount;
            StructuralPartCount = structuralPartCount;
            Geometry = geometry;
            GeometryValidation = geometryValidation;
        }
    }

    /// <summary>
    /// Creates a native document whose authoritative structure is ShipSkeletonGraph. The document has
    /// one typed root record; all structural spans and junctions live in the graph and are evaluated by
    /// DocumentGeometryAdapter. There is no ShipNodeGrowthGenerator, ParametricPartCatalog or Blueprint
    /// fallback in this generation path.
    /// </summary>
    public static class ShipDocumentGenerator
    {
        public static ShipDocumentGenerationResult Generate(string shipName, int seed,
            SkeletonArchetype archetype = SkeletonArchetype.Auto, string paletteId = "spore-organic")
        {
            if (string.IsNullOrWhiteSpace(shipName)) shipName = "Unnamed Spore Vessel";
            shipName = shipName.Trim();
            if (!Enum.IsDefined(typeof(SkeletonArchetype), archetype))
                return Failure("Unknown SkeletonGraph archetype '" + archetype + "'.");
            if (string.IsNullOrWhiteSpace(paletteId)) paletteId = "spore-organic";
            if (!ShipMaterialLibrary.IsPaletteRegistered(paletteId))
                return Failure("Unknown ship palette '" + paletteId + "'. Choose a registered ShipMaterialLibrary palette.");

            SkeletonArchetype resolvedArchetype = archetype == SkeletonArchetype.Auto
                ? ResolveAutoArchetype(seed) : archetype;
            try
            {
                ShipSkeletonGraph graph = SkeletonArchetypePlanner.Build(resolvedArchetype, seed);
                if (graph == null || graph.Spans.Count < 3 || graph.Junctions.Count < 3)
                    return Failure("SkeletonGraph planner returned an incomplete structural graph.");

                PartId rootId = ParametricPartDocumentFactory.StablePartId(
                    "skeleton-graph.root:" + resolvedArchetype + ":" + seed.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + shipName);
                var rootValues = new Dictionary<string, ParamValue>(StringComparer.Ordinal)
                {
                    ["archetype"] = ParamValue.FromString(resolvedArchetype.ToString()),
                    ["rootSpanId"] = ParamValue.FromString(graph.RootSpanId),
                    ["spanCount"] = ParamValue.FromInteger(graph.Spans.Count),
                    ["junctionCount"] = ParamValue.FromInteger(graph.Junctions.Count)
                };
                var root = new Part(rootId, PartKind.Hull, null, Attachment.None, Transform3d.Identity,
                    new ParamBlock("hull.skeleton-root.v1", rootValues), PartOrigin.Auto,
                    tags: new[] { "skeleton-graph-generated", "topology-first", "structural-root" },
                    userLabel: shipName);

                var settingsValues = new Dictionary<string, ParamValue>(StringComparer.Ordinal)
                {
                    ["generatorType"] = ParamValue.FromString("skeleton-graph-cad"),
                    ["shipName"] = ParamValue.FromString(shipName),
                    ["seed"] = ParamValue.FromInteger(seed),
                    ["archetype"] = ParamValue.FromString(resolvedArchetype.ToString()),
                    ["preset"] = ParamValue.FromString(resolvedArchetype.ToString()),
                    ["paletteId"] = ParamValue.FromString(paletteId),
                    ["rootSpanId"] = ParamValue.FromString(graph.RootSpanId),
                    ["spanCount"] = ParamValue.FromInteger(graph.Spans.Count),
                    ["junctionCount"] = ParamValue.FromInteger(graph.Junctions.Count),
                    ["plannerVersion"] = ParamValue.FromInteger(5),
                    ["geometryPipeline"] = ParamValue.FromString("SkeletonGraph->MultiStationProfileFamilySweep->MultiwayJunction->HalfEdge")
                };
                var document = new ShipDocument(1, unchecked((ulong)(uint)seed), resolvedArchetype.ToString(),
                    CreateDocumentPalette(paletteId), rootId, new[] { root }, null,
                    new GeneratorSettings(new ParamBlock("generator.v1", settingsValues)), 0, graph);

                DocumentValidationResult documentValidation = DocumentValidator.Validate(document);
                if (!documentValidation.IsValid)
                    return Failure("Generated SkeletonGraph ShipDocument failed model validation: " +
                        documentValidation.ToSummary() + " " + JoinValidationIssues(documentValidation));

                DocumentEvaluationResult evaluation = DocumentEvaluator.Evaluate(document);
                if (!evaluation.Succeeded)
                    return Failure("Generated SkeletonGraph ShipDocument could not be evaluated: " + evaluation.Message);

                var sweepOptions = new ParametricSweepOptions
                {
                    Quality = SweepQuality.Preview,
                    ArcSamplesPerSegment = 32,
                    UseAdaptiveSampling = false
                };
                DocumentAssemblyGeometryValidationResult geometryValidation =
                    DocumentAssemblyGeometryValidator.Validate(evaluation.Ship, sweepOptions);
                if (geometryValidation == null || !geometryValidation.Succeeded)
                    return Failure("SkeletonGraph ShipDocument failed the complete geometry/assembly gate: " +
                        JoinGeometryValidationIssues(geometryValidation));

                DocumentGeometryBuildResult geometry = geometryValidation.Geometry;
                if (geometry == null || geometry.Hulls.Count != 0 || geometry.Modules.Count != 1 ||
                    geometry.Modules[0].PartId != rootId)
                    return Failure("SkeletonGraph geometry adapter must return exactly one assembled topology mesh for the root Hull.");

                HalfEdgeMesh finalMesh = geometry.Modules[0].Topology;
                TopologyValidationReport closed = HalfEdgeTopologyValidator.Validate(finalMesh, true);
                if (!closed.IsValid)
                    return Failure("Final SkeletonGraph assembly is not a closed manifold: " + closed.ToSummary());
                if (geometry.SkeletonAssembly == null || geometry.SkeletonAssembly.IntersectionValidation == null ||
                    !geometry.SkeletonAssembly.IntersectionValidation.IsValid)
                    return Failure("Final SkeletonGraph assembly has no passing triangle-intersection result.");

                int structural = 1;
                return new ShipDocumentGenerationResult(true, document,
                    "SkeletonGraph ShipDocument generated: " + resolvedArchetype + ", " + graph.Spans.Count +
                    " spans, " + graph.Junctions.Count + " junctions; one closed Half-Edge hull passed topology, " +
                    "intersection and document assembly validation. Junction seams: max normal angle " +
                    geometry.SkeletonAssembly.MaximumSeamNormalAngleDegrees.ToString("0.0") + " degrees across " +
                    geometry.SkeletonAssembly.SeamNormalPairCount + " face pairs.",
                    1, structural, geometry, geometryValidation);
            }
            catch (Exception exception)
            {
                return Failure("SkeletonGraph ShipDocument generation failed: " + exception.Message);
            }
        }

        /// <summary>
        /// Source-compatible bridge for older callers. Only presets with an exact SkeletonGraph mapping
        /// are accepted. Unmapped legacy architectures fail explicitly; they are never approximated by
        /// another archetype or silently routed through the retired growth generator.
        /// </summary>
        public static ShipDocumentGenerationResult Generate(string shipName, int seed,
            ShipNodeGrowthPreset preset, ShipParameters parameters = null,
            string paletteId = "spore-organic", int growthDepth = 5)
        {
            switch (preset)
            {
                case ShipNodeGrowthPreset.Auto:
                    return Generate(shipName, seed, SkeletonArchetype.Auto, paletteId);
                case ShipNodeGrowthPreset.Interceptor:
                    return Generate(shipName, seed, SkeletonArchetype.Interceptor, paletteId);
                case ShipNodeGrowthPreset.Cruiser:
                    return Generate(shipName, seed, SkeletonArchetype.Cruiser, paletteId);
                default:
                    return Failure("Legacy preset '" + preset + "' has no exact SkeletonGraph archetype mapping. " +
                        "Choose Auto, Interceptor, Cruiser or HeavyHauler in the topology-first generator.");
            }
        }

        private static SkeletonArchetype ResolveAutoArchetype(int seed)
        {
            uint value = unchecked((uint)seed);
            switch (value % 3u)
            {
                case 0u: return SkeletonArchetype.Interceptor;
                case 1u: return SkeletonArchetype.Cruiser;
                default: return SkeletonArchetype.HeavyHauler;
            }
        }

        private static Palette CreateDocumentPalette(string paletteId)
        {
            ShipPalette source = ShipMaterialLibrary.GetPalette(paletteId);
            return new Palette(new Dictionary<string, ColorRgba>(StringComparer.Ordinal)
            {
                ["primary"] = ToColorRgba(source.Primary),
                ["secondary"] = ToColorRgba(source.Secondary),
                ["accent"] = ToColorRgba(source.Accent),
                ["structure"] = ToColorRgba(source.Structure),
                ["baremetal"] = ToColorRgba(source.BareMetal),
                ["darkmetal"] = ToColorRgba(source.DarkMetal),
                ["canopy"] = ToColorRgba(source.Glass),
                ["decal"] = ToColorRgba(source.Decal)
            });
        }

        private static ColorRgba ToColorRgba(Color color)
            => new ColorRgba(color.r, color.g, color.b, color.a);

        private static string JoinValidationIssues(DocumentValidationResult validation)
        {
            var lines = new List<string>();
            for (int i = 0; i < validation.Issues.Count; i++)
                if (validation.Issues[i].Severity == DocumentIssueSeverity.Error)
                    lines.Add(validation.Issues[i].ToString());
            return string.Join("; ", lines.ToArray());
        }

        private static string JoinGeometryValidationIssues(DocumentAssemblyGeometryValidationResult validation)
        {
            if (validation == null) return "Geometry validator returned null.";
            var lines = new List<string>();
            for (int i = 0; i < validation.Issues.Count; i++) lines.Add(validation.Issues[i].ToString());
            if (lines.Count == 0 && validation.Geometry != null)
                for (int i = 0; i < validation.Geometry.Issues.Count; i++) lines.Add(validation.Geometry.Issues[i].ToString());
            return lines.Count == 0 ? "No geometry diagnostics were returned." : string.Join("; ", lines.ToArray());
        }

        private static ShipDocumentGenerationResult Failure(string message)
            => new ShipDocumentGenerationResult(false, null, message, 0, 0);
    }
}
