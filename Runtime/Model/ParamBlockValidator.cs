using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Ship.Model
{
    public enum ParamValidationCode { SchemaUnknown = 0, ParamMissing = 1, ParamType = 2, ParamRange = 3, ParamEnum = 4, ParamNonFinite = 5 }

    public sealed class ParamValidationIssue
    {
        public ParamValidationCode Code { get; }
        public string SchemaId { get; }
        public string ParameterName { get; }
        public string Message { get; }
        public ParamValidationIssue(ParamValidationCode code, string schemaId, string parameterName, string message)
        { Code = code; SchemaId = schemaId ?? string.Empty; ParameterName = parameterName ?? string.Empty; Message = message ?? string.Empty; }
    }

    public sealed class ParamBlockValidationResult
    {
        private readonly IReadOnlyList<ParamValidationIssue> issues;
        public bool IsValid => issues.Count == 0;
        public IReadOnlyList<ParamValidationIssue> Issues => issues;
        public ParamBlock NormalizedBlock { get; }
        internal ParamBlockValidationResult(ParamBlock normalizedBlock, List<ParamValidationIssue> issues)
        { NormalizedBlock = normalizedBlock; this.issues = issues.AsReadOnly(); }
    }

    /// <summary>Validates schema-defined values, supplies optional defaults and preserves unknown values as opaque extensions.</summary>
    public static class ParamBlockValidator
    {
        public static ParamBlockValidationResult Validate(ParamBlock block)
        {
            if (block == null) throw new ArgumentNullException(nameof(block));
            ParamSchema schema = ParamSchemaRegistry.Find(block.SchemaId);
            var issues = new List<ParamValidationIssue>();
            if (schema == null)
            {
                issues.Add(new ParamValidationIssue(ParamValidationCode.SchemaUnknown, block.SchemaId, string.Empty,
                    "No schema registered for '" + block.SchemaId + "'."));
                return new ParamBlockValidationResult(block, issues);
            }

            var known = new SortedDictionary<string, ParamValue>(StringComparer.Ordinal);
            var extensions = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> pair in block.Extensions) extensions.Add(pair.Key, pair.Value);

            foreach (KeyValuePair<string, ParamValue> pair in block.Values)
            {
                if (!schema.TryGetParam(pair.Key, out ParamDef definition))
                {
                    if (extensions.ContainsKey(pair.Key))
                        issues.Add(new ParamValidationIssue(ParamValidationCode.ParamType, block.SchemaId, pair.Key,
                            "Unknown parameter collides with an existing extension key."));
                    else extensions.Add(pair.Key, EncodeUnknown(pair.Value));
                    continue;
                }
                known.Add(pair.Key, pair.Value);
                ValidateValue(block.SchemaId, definition, pair.Value, issues);
            }

            foreach (ParamDef definition in schema.Params)
            {
                if (known.ContainsKey(definition.Name)) continue;
                if (definition.Required)
                    issues.Add(new ParamValidationIssue(ParamValidationCode.ParamMissing, block.SchemaId, definition.Name,
                        "Required parameter '" + definition.Name + "' is missing from schema '" + block.SchemaId + "'."));
                else if (definition.HasDefault) known.Add(definition.Name, definition.Default);
            }

            return new ParamBlockValidationResult(new ParamBlock(block.SchemaId, known, extensions), issues);
        }

        private static void ValidateValue(string schemaId, ParamDef definition, ParamValue value, List<ParamValidationIssue> issues)
        {
            if (!TypeMatches(definition.Type, value.Kind))
            {
                issues.Add(new ParamValidationIssue(ParamValidationCode.ParamType, schemaId, definition.Name,
                    "Parameter '" + definition.Name + "' expects " + definition.Type + " but received " + value.Kind + "."));
                return;
            }
            if (definition.Type == ParamType.Enum)
            {
                string actual = value.AsString();
                bool allowed = false;
                foreach (string candidate in definition.EnumValues)
                    if (string.Equals(candidate, actual, StringComparison.Ordinal)) { allowed = true; break; }
                if (!allowed)
                    issues.Add(new ParamValidationIssue(ParamValidationCode.ParamEnum, schemaId, definition.Name,
                        "Value '" + actual + "' is not declared for parameter '" + definition.Name + "'."));
            }
            if (ContainsNonFinite(value))
            {
                issues.Add(new ParamValidationIssue(ParamValidationCode.ParamNonFinite, schemaId, definition.Name,
                    "Parameter '" + definition.Name + "' contains NaN or Infinity."));
                return;
            }
            double numeric;
            if (TryGetNumeric(value, out numeric) && (numeric < definition.Min || numeric > definition.Max))
                issues.Add(new ParamValidationIssue(ParamValidationCode.ParamRange, schemaId, definition.Name,
                    "Parameter '" + definition.Name + "' is outside the declared range [" + definition.Min + ", " + definition.Max + "]."));
        }

        private static bool TypeMatches(ParamType expected, ParamValueKind actual)
        {
            switch (expected)
            {
                case ParamType.Float: return actual == ParamValueKind.Float;
                case ParamType.Int: return actual == ParamValueKind.Integer;
                case ParamType.Bool: return actual == ParamValueKind.Boolean;
                case ParamType.Enum: return actual == ParamValueKind.String;
                case ParamType.Float2: return actual == ParamValueKind.Vector2;
                case ParamType.Float3: return actual == ParamValueKind.Vector3;
                case ParamType.Curve: return actual == ParamValueKind.Curve;
                case ParamType.Spline: return actual == ParamValueKind.Spline;
                case ParamType.Color: return actual == ParamValueKind.Color;
                case ParamType.ProfileList: return actual == ParamValueKind.ProfileList;
                case ParamType.String: return actual == ParamValueKind.String;
                default: return false;
            }
        }

        private static bool ContainsNonFinite(ParamValue value)
        {
            switch (value.Kind)
            {
                case ParamValueKind.Float: return double.IsNaN(value.AsFloat()) || double.IsInfinity(value.AsFloat());
                case ParamValueKind.Vector2:
                    Vector2d v2 = value.AsVector2(); return !Finite(v2.X) || !Finite(v2.Y);
                case ParamValueKind.Vector3:
                    Vector3d v3 = value.AsVector3(); return !Finite(v3.X) || !Finite(v3.Y) || !Finite(v3.Z);
                case ParamValueKind.Color:
                    ParamColor c = value.AsColor(); return !Finite(c.R) || !Finite(c.G) || !Finite(c.B) || !Finite(c.A);
                case ParamValueKind.Curve:
                    foreach (ParamCurveKey k in value.AsCurve().Keys)
                        if (!Finite(k.T) || !Finite(k.Value) || !Finite(k.InTangent) || !Finite(k.OutTangent)) return true;
                    return false;
                case ParamValueKind.Spline:
                    foreach (ParamSplinePoint p in value.AsSpline().Points)
                        if (!Finite(p.Position.X) || !Finite(p.Position.Y) || !Finite(p.Position.Z) || !Finite(p.Roll)) return true;
                    return false;
                case ParamValueKind.ProfileList:
                    foreach (ParamProfileKey k in value.AsProfileList().Keys)
                        if (!Finite(k.T) || !Finite(k.Size.X) || !Finite(k.Size.Y) || !Finite(k.CornerRadius)) return true;
                    return false;
                default: return false;
            }
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);

        private static bool TryGetNumeric(ParamValue value, out double numeric)
        {
            if (value.Kind == ParamValueKind.Float) { numeric = value.AsFloat(); return true; }
            if (value.Kind == ParamValueKind.Integer) { numeric = value.AsInteger(); return true; }
            numeric = 0; return false;
        }

        // Stable little-endian, tagged encoding. It is opaque to this schema version and is retained byte-for-byte.
        private static byte[] EncodeUnknown(ParamValue value)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write((byte)value.Kind);
                switch (value.Kind)
                {
                    case ParamValueKind.Float: writer.Write(value.AsFloat()); break;
                    case ParamValueKind.Integer: writer.Write(value.AsInteger()); break;
                    case ParamValueKind.Boolean: writer.Write(value.AsBoolean()); break;
                    case ParamValueKind.String:
                        byte[] utf8 = Encoding.UTF8.GetBytes(value.AsString());
                        writer.Write(utf8.Length); writer.Write(utf8); break;
                    case ParamValueKind.Vector3:
                        Vector3d vector = value.AsVector3();
                        writer.Write(vector.X); writer.Write(vector.Y); writer.Write(vector.Z); break;
                    case ParamValueKind.Vector2:
                        Vector2d vector2 = value.AsVector2(); writer.Write(vector2.X); writer.Write(vector2.Y); break;
                    case ParamValueKind.Color:
                        ParamColor color = value.AsColor(); writer.Write(color.R); writer.Write(color.G); writer.Write(color.B); writer.Write(color.A); break;
                    case ParamValueKind.Curve:
                        ParamCurve curve = value.AsCurve(); writer.Write(curve.Keys.Count);
                        foreach (ParamCurveKey key in curve.Keys) { writer.Write(key.T); writer.Write(key.Value); writer.Write(key.InTangent); writer.Write(key.OutTangent); } break;
                    case ParamValueKind.Spline:
                        ParamSpline spline = value.AsSpline(); writer.Write(spline.Points.Count);
                        foreach (ParamSplinePoint point in spline.Points) { writer.Write(point.Position.X); writer.Write(point.Position.Y); writer.Write(point.Position.Z); writer.Write(point.Roll); } break;
                    case ParamValueKind.ProfileList:
                        ParamProfileList profiles = value.AsProfileList(); writer.Write(profiles.Keys.Count);
                        foreach (ParamProfileKey key in profiles.Keys) { writer.Write(key.T); writer.Write(key.Size.X); writer.Write(key.Size.Y); writer.Write(key.CornerRadius); } break;
                    case ParamValueKind.Null: break;
                    default: throw new ArgumentOutOfRangeException(nameof(value));
                }
                writer.Flush();
                return stream.ToArray();
            }
        }
    }
}
