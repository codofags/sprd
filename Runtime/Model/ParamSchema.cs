using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    public enum ParamType { Float = 0, Int = 1, Bool = 2, Enum = 3, Float2 = 4, Float3 = 5, Curve = 6, Spline = 7, Color = 8, ProfileList = 9, String = 10 }

    public readonly struct ParamDef
    {
        private readonly ReadOnlyCollection<string> enumValues;
        public string Name { get; }
        public ParamType Type { get; }
        public double Min { get; }
        public double Max { get; }
        public ParamValue Default { get; }
        public bool HasDefault { get; }
        public IReadOnlyList<string> EnumValues => enumValues;
        public bool Required { get; }
        public int IntroducedInVersion { get; }

        public ParamDef(string name, ParamType type, double min, double max, ParamValue defaultValue,
            bool hasDefault, bool required, int introducedInVersion = 1, IEnumerable<string> enumValues = null)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Parameter name is required.", nameof(name));
            if (double.IsNaN(min) || double.IsNaN(max) || min > max) throw new ArgumentOutOfRangeException(nameof(min));
            if (introducedInVersion < 1) throw new ArgumentOutOfRangeException(nameof(introducedInVersion));
            Name = name; Type = type; Min = min; Max = max; Default = defaultValue;
            HasDefault = hasDefault; Required = required; IntroducedInVersion = introducedInVersion;
            var copy = new List<string>();
            if (enumValues != null)
                foreach (string item in enumValues)
                {
                    if (string.IsNullOrWhiteSpace(item)) throw new ArgumentException("Enum values cannot be empty.", nameof(enumValues));
                    if (copy.Contains(item)) throw new ArgumentException("Duplicate enum value: " + item, nameof(enumValues));
                    copy.Add(item);
                }
            this.enumValues = copy.AsReadOnly();
            if (type == ParamType.Enum && copy.Count == 0) throw new ArgumentException("Enum parameters require enum values.", nameof(enumValues));
            if (type != ParamType.Enum && copy.Count != 0) throw new ArgumentException("Only Enum parameters may declare enum values.", nameof(enumValues));
            if (required && hasDefault) throw new ArgumentException("Required parameters cannot have defaults.", nameof(hasDefault));
        }
    }

    public sealed class ParamSchema
    {
        private readonly ReadOnlyCollection<ParamDef> parameters;
        private readonly ReadOnlyCollection<string> declaredSockets;
        private readonly ReadOnlyCollection<string> declaredFaceTags;
        private readonly Dictionary<string, ParamDef> byName;
        public string SchemaId { get; }
        public int Version { get; }
        public IReadOnlyList<ParamDef> Params => parameters;
        public IReadOnlyList<string> DeclaredSockets => declaredSockets;
        public IReadOnlyList<string> DeclaredFaceTags => declaredFaceTags;

        public ParamSchema(string schemaId, int version, IEnumerable<ParamDef> parameters,
            IEnumerable<string> declaredSockets = null, IEnumerable<string> declaredFaceTags = null)
        {
            if (string.IsNullOrWhiteSpace(schemaId)) throw new ArgumentException("SchemaId is required.", nameof(schemaId));
            if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
            SchemaId = schemaId; Version = version;
            byName = new Dictionary<string, ParamDef>(StringComparer.Ordinal);
            var defs = new List<ParamDef>();
            if (parameters != null)
                foreach (ParamDef def in parameters)
                {
                    if (byName.ContainsKey(def.Name)) throw new ArgumentException("Duplicate parameter: " + def.Name, nameof(parameters));
                    ValidateDefinition(def);
                    byName.Add(def.Name, def); defs.Add(def);
                }
            defs.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));
            this.parameters = defs.AsReadOnly();
            this.declaredSockets = CopyNames(declaredSockets, nameof(declaredSockets));
            this.declaredFaceTags = CopyNames(declaredFaceTags, nameof(declaredFaceTags));
        }

        public bool TryGetParam(string name, out ParamDef definition) => byName.TryGetValue(name, out definition);

        private static void ValidateDefinition(ParamDef definition)
        {
            if (!definition.HasDefault) return;
            ParamValueKind kind = definition.Default.Kind;
            bool matches;
            switch (definition.Type)
            {
                case ParamType.Float: matches = kind == ParamValueKind.Float; break;
                case ParamType.Int: matches = kind == ParamValueKind.Integer; break;
                case ParamType.Bool: matches = kind == ParamValueKind.Boolean; break;
                case ParamType.Enum: matches = kind == ParamValueKind.String; break;
                case ParamType.Float2: matches = kind == ParamValueKind.Vector2; break;
                case ParamType.Float3: matches = kind == ParamValueKind.Vector3; break;
                case ParamType.Curve: matches = kind == ParamValueKind.Curve; break;
                case ParamType.Spline: matches = kind == ParamValueKind.Spline; break;
                case ParamType.Color: matches = kind == ParamValueKind.Color; break;
                case ParamType.ProfileList: matches = kind == ParamValueKind.ProfileList; break;
                case ParamType.String: matches = kind == ParamValueKind.String; break;
                default: matches = false; break;
            }
            if (!matches) throw new ArgumentException("Default value type does not match parameter '" + definition.Name + "'.");
            double numeric;
            if (kind == ParamValueKind.Float) numeric = definition.Default.AsFloat();
            else if (kind == ParamValueKind.Integer) numeric = definition.Default.AsInteger();
            else numeric = 0;
            if ((kind == ParamValueKind.Float || kind == ParamValueKind.Integer) &&
                (double.IsNaN(numeric) || double.IsInfinity(numeric) || numeric < definition.Min || numeric > definition.Max))
                throw new ArgumentException("Default value is outside the declared range for parameter '" + definition.Name + "'.");
            if (definition.Type == ParamType.Enum)
            {
                bool found = false;
                foreach (string candidate in definition.EnumValues)
                    if (string.Equals(candidate, definition.Default.AsString(), StringComparison.Ordinal)) { found = true; break; }
                if (!found) throw new ArgumentException("Default enum value is not declared for parameter '" + definition.Name + "'.");
            }
        }

        private static ReadOnlyCollection<string> CopyNames(IEnumerable<string> source, string argument)
        {
            var copy = new List<string>();
            if (source != null)
                foreach (string item in source)
                {
                    if (string.IsNullOrWhiteSpace(item)) throw new ArgumentException("Declared names cannot be empty.", argument);
                    if (!copy.Contains(item)) copy.Add(item);
                }
            copy.Sort(StringComparer.Ordinal);
            return copy.AsReadOnly();
        }
    }
}
