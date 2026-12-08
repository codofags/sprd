using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    /// <summary>Immutable, versioned preset for a module schema. Explicit part parameters override preset values.</summary>
    public sealed class ModuleVariantDefinition
    {
        public string VariantId { get; }
        public string SchemaId { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public ParamBlock DefaultParameters { get; }

        public ModuleVariantDefinition(string variantId, string schemaId, string displayName,
            string description, ParamBlock defaultParameters)
        {
            if (string.IsNullOrWhiteSpace(variantId)) throw new ArgumentException("VariantId is required.", nameof(variantId));
            if (string.IsNullOrWhiteSpace(schemaId)) throw new ArgumentException("SchemaId is required.", nameof(schemaId));
            if (string.IsNullOrWhiteSpace(displayName)) throw new ArgumentException("DisplayName is required.", nameof(displayName));
            if (defaultParameters == null) throw new ArgumentNullException(nameof(defaultParameters));
            if (!string.Equals(schemaId, defaultParameters.SchemaId, StringComparison.Ordinal))
                throw new ArgumentException("Variant defaults must use the declared schema.", nameof(defaultParameters));
            VariantId = variantId; SchemaId = schemaId; DisplayName = displayName;
            Description = description ?? string.Empty; DefaultParameters = defaultParameters;
            ParamBlockValidationResult validation = ParamBlockValidator.Validate(defaultParameters);
            if (!validation.IsValid)
                throw new ArgumentException("Variant defaults are invalid: " + validation.Issues[0].Message, nameof(defaultParameters));
        }

        /// <summary>Merge authored overrides over this variant's defaults without mutating either block.</summary>
        public ParamBlock ApplyTo(ParamBlock authored)
        {
            if (authored == null) throw new ArgumentNullException(nameof(authored));
            if (!string.Equals(authored.SchemaId, SchemaId, StringComparison.Ordinal))
                throw new ArgumentException("Authored parameter schema does not match variant schema.", nameof(authored));
            var values = new SortedDictionary<string, ParamValue>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, ParamValue> pair in DefaultParameters.Values) values[pair.Key] = pair.Value;
            foreach (KeyValuePair<string, ParamValue> pair in authored.Values) values[pair.Key] = pair.Value;
            var extensions = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> pair in DefaultParameters.Extensions) extensions[pair.Key] = pair.Value;
            foreach (KeyValuePair<string, byte[]> pair in authored.Extensions) extensions[pair.Key] = pair.Value;
            return new ParamBlock(SchemaId, values, extensions);
        }
    }

    /// <summary>Deterministic built-in registry for reusable module presets. Registration is immutable at runtime.</summary>
    public static class ModuleVariantRegistry
    {
        private static readonly ReadOnlyCollection<ModuleVariantDefinition> variants;
        private static readonly Dictionary<string, ModuleVariantDefinition> byId;
        public static IReadOnlyList<ModuleVariantDefinition> All => variants;

        static ModuleVariantRegistry()
        {
            var items = new List<ModuleVariantDefinition>
            {
                CreateNacelle("nacelle.standard.v1", "Standard Nacelle", "Balanced engine pod for general-purpose ships.", 3.0, 0.45, 24, 0.0, true),
                CreateNacelle("nacelle.compact.v1", "Compact Nacelle", "Short, narrow engine pod for light craft.", 2.0, 0.30, 20, 0.08, true),
                CreateNacelle("nacelle.heavy.v1", "Heavy Nacelle", "Long, high-volume engine pod for heavy craft.", 5.0, 0.80, 32, -0.10, true)
            };
            items.Sort((a, b) => StringComparer.Ordinal.Compare(a.VariantId, b.VariantId));
            byId = new Dictionary<string, ModuleVariantDefinition>(StringComparer.Ordinal);
            foreach (ModuleVariantDefinition item in items)
            {
                if (byId.ContainsKey(item.VariantId)) throw new InvalidOperationException("Duplicate module variant: " + item.VariantId);
                byId.Add(item.VariantId, item);
            }
            variants = items.AsReadOnly();
        }

        public static ModuleVariantDefinition Find(string variantId)
            => variantId != null && byId.TryGetValue(variantId, out ModuleVariantDefinition value) ? value : null;

        public static bool TryCreateParameters(string variantId, ParamBlock authoredOverrides,
            out ParamBlock parameters, out string error)
        {
            parameters = null; error = string.Empty;
            ModuleVariantDefinition definition = Find(variantId);
            if (definition == null) { error = "Unknown module variant '" + variantId + "'."; return false; }
            try
            {
                parameters = definition.ApplyTo(authoredOverrides ?? new ParamBlock(definition.SchemaId));
                ParamBlockValidationResult validation = ParamBlockValidator.Validate(parameters);
                if (!validation.IsValid) { error = validation.Issues[0].Message; parameters = null; return false; }
                parameters = validation.NormalizedBlock;
                return true;
            }
            catch (ArgumentException exception) { error = exception.Message; return false; }
        }

        private static ModuleVariantDefinition CreateNacelle(string id, string name, string description,
            double length, double radius, long segments, double taper, bool engineEnabled)
        {
            var defaults = new Dictionary<string, ParamValue>(StringComparer.Ordinal)
            {
                { "length", ParamValue.FromFloat(length) },
                { "radius", ParamValue.FromFloat(radius) },
                { "segments", ParamValue.FromInteger(segments) },
                { "taper", ParamValue.FromFloat(taper) },
                { "engineEnabled", ParamValue.FromBoolean(engineEnabled) },
                { "crossSection", ParamValue.FromVector2(new Vector2d(1d, 1d)) }
            };
            return new ModuleVariantDefinition(id, "module.nacelle.v1", name, description,
                new ParamBlock("module.nacelle.v1", defaults));
        }
    }
}
