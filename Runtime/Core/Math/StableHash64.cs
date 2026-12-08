using System;
using Unity.Mathematics;

namespace SporeShipCreator
{
    /// <summary>
    /// Platform-independent FNV-1a 64-bit hashing for deterministic geometry/evaluation cache keys.
    /// Values are appended in explicit little-endian byte order; no runtime HashCode APIs are used.
    /// </summary>
    public static class StableHash64
    {
        public const ulong OffsetBasis = 14695981039346656037UL;
        public const ulong Prime = 1099511628211UL;

        public static ulong Begin => OffsetBasis;

        public static ulong Add(ulong hash, byte value)
        {
            unchecked { return (hash ^ value) * Prime; }
        }

        public static ulong Add(ulong hash, bool value) => Add(hash, (byte)(value ? 1 : 0));

        public static ulong Add(ulong hash, int value) => AddUInt32(hash, unchecked((uint)value));
        public static ulong Add(ulong hash, uint value) => AddUInt32(hash, value);
        public static ulong Add(ulong hash, long value) => AddUInt64(hash, unchecked((ulong)value));
        public static ulong Add(ulong hash, ulong value) => AddUInt64(hash, value);
        public static ulong Add(ulong hash, float value) => AddUInt32(hash, value == 0f ? 0u : math.asuint(value));
        public static ulong Add(ulong hash, float2 value)
        {
            hash = Add(hash, 0xF2F2F2F2u);
            hash = Add(hash, value.x);
            return Add(hash, value.y);
        }
        public static ulong Add(ulong hash, float3 value)
        {
            hash = Add(hash, 0xF3F3F3F3u);
            hash = Add(hash, value.x);
            hash = Add(hash, value.y);
            return Add(hash, value.z);
        }

        public static ulong Add(ulong hash, string value)
        {
            if (value == null) return AddUInt32(hash, 0xFFFFFFFFu);
            hash = AddUInt32(hash, (uint)value.Length);
            for (int i = 0; i < value.Length; i++)
            {
                ushort code = value[i];
                hash = Add(hash, (byte)(code & 0xFF));
                hash = Add(hash, (byte)(code >> 8));
            }
            return hash;
        }

        public static ulong Hash(string value) => Add(Begin, value);
        public static ulong Hash(int value) => Add(Begin, value);
        public static ulong Hash(float value) => Add(Begin, value);
        public static ulong Hash(float3 value) => Add(Begin, value);

        private static ulong AddUInt32(ulong hash, uint value)
        {
            hash = Add(hash, (byte)value);
            hash = Add(hash, (byte)(value >> 8));
            hash = Add(hash, (byte)(value >> 16));
            return Add(hash, (byte)(value >> 24));
        }

        private static ulong AddUInt64(ulong hash, ulong value)
        {
            for (int i = 0; i < 8; i++)
            {
                hash = Add(hash, (byte)value);
                value >>= 8;
            }
            return hash;
        }
    }
}
