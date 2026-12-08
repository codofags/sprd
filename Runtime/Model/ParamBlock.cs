using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    /// <summary>Immutable named parameter values plus opaque extension payloads preserved for forward compatibility.</summary>
    public sealed class ParamBlock
    {
        private readonly ReadOnlyDictionary<string, ParamValue> values;
        private readonly ReadOnlyDictionary<string, byte[]> extensions;

        public string SchemaId { get; }
        public IReadOnlyDictionary<string, ParamValue> Values => values;
        public IReadOnlyDictionary<string, byte[]> Extensions => new ReadOnlyDictionary<string, byte[]>(CloneBytes(extensions));

        public ParamBlock(string schemaId, IDictionary<string, ParamValue> values = null, IDictionary<string, byte[]> extensions = null)
        {
            if (string.IsNullOrWhiteSpace(schemaId)) throw new ArgumentException("SchemaId is required.", nameof(schemaId));
            SchemaId = schemaId;
            var valueCopy = new SortedDictionary<string, ParamValue>(StringComparer.Ordinal);
            if (values != null)
                foreach (KeyValuePair<string, ParamValue> pair in values)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key)) throw new ArgumentException("Parameter names cannot be empty.", nameof(values));
                    valueCopy.Add(pair.Key, pair.Value);
                }
            this.values = new ReadOnlyDictionary<string, ParamValue>(valueCopy);

            var extensionCopy = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            if (extensions != null)
                foreach (KeyValuePair<string, byte[]> pair in extensions)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key)) throw new ArgumentException("Extension names cannot be empty.", nameof(extensions));
                    if (pair.Value == null) throw new ArgumentException("Extension payload cannot be null.", nameof(extensions));
                    extensionCopy.Add(pair.Key, (byte[])pair.Value.Clone());
                }
            this.extensions = new ReadOnlyDictionary<string, byte[]>(extensionCopy);
        }

        public bool TryGetValue(string name, out ParamValue value) => values.TryGetValue(name, out value);

        public byte[] GetExtension(string name)
        {
            if (!extensions.TryGetValue(name, out byte[] bytes)) return null;
            return (byte[])bytes.Clone();
        }

        private static SortedDictionary<string, byte[]> CloneBytes(IDictionary<string, byte[]> source)
        {
            var result = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> pair in source) result.Add(pair.Key, (byte[])pair.Value.Clone());
            return result;
        }
    }
}
