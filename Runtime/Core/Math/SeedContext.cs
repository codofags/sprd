using System;

namespace SporeShipCreator
{
    /// <summary>
    /// Stable, isolated pseudo-random stream with an explicit algorithm and no global state.
    /// The algorithm is part of the v6 generator compatibility contract.
    /// </summary>
    public sealed class SeedContext
    {
        public const int AlgorithmVersion = 1;

        private readonly int rootSeed;
        private readonly uint streamKey;
        private uint state;
        private readonly uint increment;

        public int RootSeed => rootSeed;
        public int SubSeed => unchecked((int)Mix(HashInt(rootSeed), streamKey));

        private SeedContext(int seed, uint stream)
        {
            rootSeed = seed;
            streamKey = stream;
            increment = (stream << 1) | 1u;
            state = 0u;
            NextUInt();
            state = unchecked(state + (uint)seed);
            NextUInt();
        }

        public static SeedContext FromSeed(int seed)
        {
            uint stream = Mix(HashInt(seed), 0x9E3779B9u);
            return new SeedContext(seed, stream);
        }

        /// <summary>
        /// Creates a stream based only on the current root seed, stable node ID and purpose.
        /// Consuming this stream cannot advance or otherwise affect its parent or siblings.
        /// </summary>
        public SeedContext CreateSubstream(string nodeId, string purposeId)
        {
            string stableNodeId = nodeId ?? string.Empty;
            string stablePurposeId = purposeId ?? string.Empty;
            uint hash = HashInt(rootSeed);
            hash = AppendInt(hash, stableNodeId.Length);
            hash = HashString(stableNodeId, hash);
            hash = AppendInt(hash, stablePurposeId.Length);
            hash = HashString(stablePurposeId, hash);
            uint childSeed = Mix(hash, 0x85EBCA6Bu);
            uint childStream = Mix(hash, 0xC2B2AE35u);
            return new SeedContext(unchecked((int)childSeed), childStream);
        }

        public uint NextUInt()
        {
            uint oldState = state;
            state = unchecked(oldState * 747796405u + increment);
            uint word = unchecked(((oldState >> (int)((oldState >> 28) + 4)) ^ oldState) * 277803737u);
            return (word >> 22) ^ word;
        }

        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive)
                throw new ArgumentOutOfRangeException(nameof(maxExclusive), "maxExclusive must be greater than minInclusive.");

            uint bound = (uint)((long)maxExclusive - minInclusive);
            uint threshold = unchecked((uint)(0u - bound)) % bound;
            uint value;
            do { value = NextUInt(); } while (value < threshold);
            return (int)(minInclusive + (long)(value % bound));
        }

        public float NextFloat()
        {
            // Exactly 24 random mantissa bits; result is in [0, 1).
            return (NextUInt() >> 8) * (1f / 16777216f);
        }

        public float Range(float minInclusive, float maxInclusive)
        {
            if (maxInclusive < minInclusive)
                throw new ArgumentOutOfRangeException(nameof(maxInclusive));
            return minInclusive + (maxInclusive - minInclusive) * NextFloat();
        }

        public bool NextBool() => (NextUInt() & 1u) != 0u;

        public static uint StableHash(string value)
        {
            return HashString(value ?? string.Empty, 2166136261u);
        }

        private static uint AppendInt(uint hash, int value)
        {
            unchecked
            {
                uint data = (uint)value;
                for (int i = 0; i < 4; i++)
                {
                    hash ^= (byte)(data & 0xFFu);
                    hash *= 16777619u;
                    data >>= 8;
                }
                return hash;
            }
        }

        private static uint HashInt(int value)
        {
            uint hash = 2166136261u;
            uint data = unchecked((uint)value);
            for (int i = 0; i < 4; i++)
            {
                hash ^= (byte)(data & 0xFFu);
                hash = unchecked(hash * 16777619u);
                data >>= 8;
            }
            return hash;
        }

        // Hash UTF-16 code units explicitly so behavior is independent of locale/encoding APIs.
        private static uint HashString(string value, uint hash)
        {
            for (int i = 0; i < value.Length; i++)
            {
                ushort code = value[i];
                hash ^= (byte)(code & 0xFF);
                hash = unchecked(hash * 16777619u);
                hash ^= (byte)(code >> 8);
                hash = unchecked(hash * 16777619u);
            }
            return hash;
        }

        private static uint Mix(uint value, uint salt)
        {
            unchecked
            {
                uint x = value ^ salt;
                x ^= x >> 16;
                x *= 0x7FEB352Du;
                x ^= x >> 15;
                x *= 0x846CA68Bu;
                x ^= x >> 16;
                return x;
            }
        }
    }
}
