using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Serializable stable-ID topology attribute sidecar. Values use an explicit type tag.</summary>
    [Serializable]
    public sealed class TopologyAttributeLayerArchive
    {
        public string name;
        public int domain;
        public string valueType;
        public List<TopologyAttributeKeyArchive> keys = new List<TopologyAttributeKeyArchive>();
        public List<string> values = new List<string>();

        public TopologyAttributeLayerArchive Clone()
        {
            TopologyAttributeLayerArchive copy = new TopologyAttributeLayerArchive
            {
                name = name, domain = domain, valueType = valueType,
                keys = new List<TopologyAttributeKeyArchive>(), values = values == null ? new List<string>() : new List<string>(values)
            };
            if (keys != null) for (int i = 0; i < keys.Count; i++) copy.keys.Add(keys[i] == null ? null : keys[i].Clone());
            return copy;
        }

        public static TopologyAttributeLayerArchive Capture(ITopologyAttributeLayer layer)
        {
            if (layer == null) throw new ArgumentNullException(nameof(layer));
            string typeKey = GetTypeKey(layer.ValueType);
            TopologyAttributeLayerArchive archive = new TopologyAttributeLayerArchive
            {
                name = layer.Name, domain = (int)layer.Domain, valueType = typeKey
            };
            for (int i = 0; i < layer.Count; i++)
            {
                TopologyAttributeKey key = layer.GetKey(i);
                archive.keys.Add(new TopologyAttributeKeyArchive
                {
                    elementId = key.ElementId.Value.ToString(CultureInfo.InvariantCulture),
                    ownerId = key.OwnerId.IsValid ? key.OwnerId.Value.ToString(CultureInfo.InvariantCulture) : string.Empty
                });
                archive.values.Add(EncodeValue(layer.GetBoxedValue(i), layer.ValueType));
            }
            return archive;
        }

        public ITopologyAttributeLayer Restore()
        {
            if (string.IsNullOrWhiteSpace(name)) throw new FormatException("Topology attribute layer name is missing.");
            if (!Enum.IsDefined(typeof(TopologyAttributeDomain), domain)) throw new FormatException("Topology attribute layer has an unknown domain.");
            if (keys == null || values == null || keys.Count != values.Count)
                throw new FormatException("Topology attribute layer '" + name + "' has mismatched keys and values.");
            TopologyAttributeDomain attributeDomain = (TopologyAttributeDomain)domain;
            List<TopologyAttributeKey> restoredKeys = new List<TopologyAttributeKey>(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                TopologyAttributeKeyArchive saved = keys[i];
                if (saved == null) throw new FormatException("Topology attribute layer '" + name + "' contains a null key.");
                ulong element = ParseId(saved.elementId, "element");
                ulong owner = string.IsNullOrEmpty(saved.ownerId) ? 0UL : ParseId(saved.ownerId, "owner");
                if (attributeDomain != TopologyAttributeDomain.Corner && owner != 0UL)
                    throw new FormatException("Only corner topology attributes may contain an owner ID.");
                switch (attributeDomain)
                {
                    case TopologyAttributeDomain.Vertex: restoredKeys.Add(TopologyAttributeKey.ForVertex(new TopologyId(element))); break;
                    case TopologyAttributeDomain.HalfEdge: restoredKeys.Add(TopologyAttributeKey.ForHalfEdge(new TopologyId(element))); break;
                    case TopologyAttributeDomain.Edge: restoredKeys.Add(TopologyAttributeKey.ForEdge(new TopologyId(element))); break;
                    case TopologyAttributeDomain.Face: restoredKeys.Add(TopologyAttributeKey.ForFace(new TopologyId(element))); break;
                    case TopologyAttributeDomain.Corner:
                        if (owner == 0UL) throw new FormatException("Corner attribute is missing its owning face ID.");
                        restoredKeys.Add(TopologyAttributeKey.ForCorner(new TopologyId(owner), new TopologyId(element)));
                        break;
                    default: throw new FormatException("Unsupported topology attribute domain.");
                }
            }
            switch (valueType)
            {
                case "string": return Create<string>(attributeDomain, restoredKeys, ParseString);
                case "int32": return Create<int>(attributeDomain, restoredKeys, ParseInt32);
                case "single": return Create<float>(attributeDomain, restoredKeys, ParseSingle);
                case "boolean": return Create<bool>(attributeDomain, restoredKeys, ParseBoolean);
                case "int64": return Create<long>(attributeDomain, restoredKeys, ParseInt64);
                case "uint64": return Create<ulong>(attributeDomain, restoredKeys, ParseUInt64);
                case "uint32": return Create<uint>(attributeDomain, restoredKeys, ParseUInt32);
                case "double": return Create<double>(attributeDomain, restoredKeys, ParseDouble);
                case "vector2": return Create<Vector2>(attributeDomain, restoredKeys, ParseVector2);
                case "vector3": return Create<Vector3>(attributeDomain, restoredKeys, ParseVector3);
                case "vector4": return Create<Vector4>(attributeDomain, restoredKeys, ParseVector4);
                case "color": return Create<Color>(attributeDomain, restoredKeys, ParseColor);
                case "color32": return Create<Color32>(attributeDomain, restoredKeys, ParseColor32);
                default: throw new NotSupportedException("Topology attribute value type '" + valueType + "' is not supported by ShipDesignDocument schema v5.");
            }
        }

        private TopologyAttributeLayer<T> Create<T>(TopologyAttributeDomain layerDomain,
            IList<TopologyAttributeKey> restoredKeys, Func<string, T> parser)
        {
            List<T> restoredValues = new List<T>(values.Count);
            for (int i = 0; i < values.Count; i++)
            {
                try { restoredValues.Add(parser(values[i])); }
                catch (Exception exception) { throw new FormatException("Invalid value " + i + " in topology attribute layer '" + name + "'.", exception); }
            }
            return new TopologyAttributeLayer<T>(name, layerDomain, restoredKeys, restoredValues);
        }

        private static string GetTypeKey(Type type)
        {
            if (type == typeof(string)) return "string";
            if (type == typeof(int)) return "int32";
            if (type == typeof(float)) return "single";
            if (type == typeof(bool)) return "boolean";
            if (type == typeof(long)) return "int64";
            if (type == typeof(ulong)) return "uint64";
            if (type == typeof(uint)) return "uint32";
            if (type == typeof(double)) return "double";
            if (type == typeof(Vector2)) return "vector2";
            if (type == typeof(Vector3)) return "vector3";
            if (type == typeof(Vector4)) return "vector4";
            if (type == typeof(Color)) return "color";
            if (type == typeof(Color32)) return "color32";
            throw new NotSupportedException("Topology attribute value type '" + type.FullName + "' has no persistence codec.");
        }

        private static string EncodeValue(object value, Type type)
        {
            if (type == typeof(string)) return (string)value;
            if (value == null) throw new NotSupportedException("Only string topology attributes may contain null values.");
            if (type == typeof(bool)) return (bool)value ? "1" : "0";
            if (type == typeof(Vector2)) { Vector2 v = (Vector2)value; return F(v.x) + "," + F(v.y); }
            if (type == typeof(Vector3)) { Vector3 v = (Vector3)value; return F(v.x) + "," + F(v.y) + "," + F(v.z); }
            if (type == typeof(Vector4)) { Vector4 v = (Vector4)value; return F(v.x) + "," + F(v.y) + "," + F(v.z) + "," + F(v.w); }
            if (type == typeof(Color)) { Color v = (Color)value; return F(v.r) + "," + F(v.g) + "," + F(v.b) + "," + F(v.a); }
            if (type == typeof(Color32)) { Color32 v = (Color32)value; return v.r + "," + v.g + "," + v.b + "," + v.a; }
            return ((IFormattable)value).ToString(null, CultureInfo.InvariantCulture);
        }

        private static string F(float value) { return value.ToString("R", CultureInfo.InvariantCulture); }
        private static ulong ParseId(string value, string label)
        { ulong result; if (!ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out result) || result == 0UL) throw new FormatException("Invalid topology " + label + " ID."); return result; }
        private static string ParseString(string value) { return value; }
        private static int ParseInt32(string value) { return int.Parse(value, CultureInfo.InvariantCulture); }
        private static float ParseSingle(string value) { return float.Parse(value, CultureInfo.InvariantCulture); }
        private static bool ParseBoolean(string value) { return value == "1" ? true : value == "0" ? false : bool.Parse(value); }
        private static long ParseInt64(string value) { return long.Parse(value, CultureInfo.InvariantCulture); }
        private static ulong ParseUInt64(string value) { return ulong.Parse(value, CultureInfo.InvariantCulture); }
        private static uint ParseUInt32(string value) { return uint.Parse(value, CultureInfo.InvariantCulture); }
        private static double ParseDouble(string value) { return double.Parse(value, CultureInfo.InvariantCulture); }
        private static float[] ParseComponents(string value, int count)
        {
            string[] parts = value.Split(',');
            if (parts.Length != count) throw new FormatException("Expected " + count + " vector/color components.");
            float[] result = new float[count];
            for (int i = 0; i < count; i++) result[i] = float.Parse(parts[i], CultureInfo.InvariantCulture);
            return result;
        }
        private static Vector2 ParseVector2(string value) { float[] v = ParseComponents(value, 2); return new Vector2(v[0], v[1]); }
        private static Vector3 ParseVector3(string value) { float[] v = ParseComponents(value, 3); return new Vector3(v[0], v[1], v[2]); }
        private static Vector4 ParseVector4(string value) { float[] v = ParseComponents(value, 4); return new Vector4(v[0], v[1], v[2], v[3]); }
        private static Color ParseColor(string value) { float[] v = ParseComponents(value, 4); return new Color(v[0], v[1], v[2], v[3]); }
        private static Color32 ParseColor32(string value)
        {
            string[] p = value.Split(',');
            if (p.Length != 4) throw new FormatException("Expected four Color32 components.");
            return new Color32(byte.Parse(p[0], CultureInfo.InvariantCulture), byte.Parse(p[1], CultureInfo.InvariantCulture),
                byte.Parse(p[2], CultureInfo.InvariantCulture), byte.Parse(p[3], CultureInfo.InvariantCulture));
        }
    }

    [Serializable]
    public sealed class TopologyAttributeKeyArchive
    {
        public string elementId;
        public string ownerId;
        public TopologyAttributeKeyArchive Clone() { return new TopologyAttributeKeyArchive { elementId = elementId, ownerId = ownerId }; }
    }
}
