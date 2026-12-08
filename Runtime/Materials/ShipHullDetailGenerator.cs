using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Deterministic 4-channel aircraft-surface detail map.
    /// R=panel seams, G=directional brushed grain, B=micro scratches, A=rivets.
    /// Geometry and material masks remain the source of large-scale shape information.
    /// </summary>
    public static class ShipHullDetailGenerator
    {
        public const int DefaultSize = 512;

        public static Texture2D Generate(int seed, int size = DefaultSize)
        {
            if (size < 64 || size > 2048) throw new ArgumentOutOfRangeException(nameof(size), "Detail map size must be 64..2048.");
            Color32[] pixels = new Color32[size * size];
            uint state = unchecked((uint)seed) ^ 0x9E3779B9u;
            if (state == 0u) state = 0xA341316Cu;

            // Subtle, directional, non-periodic brushed-metal base.
            for (int y = 0; y < size; y++)
            {
                int rowNoise = Next(ref state, 17) - 8;
                for (int x = 0; x < size; x++)
                {
                    int fine = Next(ref state, 9) - 4;
                    byte grain = (byte)Mathf.Clamp(128 + rowNoise + fine, 96, 160);
                    pixels[y * size + x] = new Color32(0, grain, 0, 0);
                }
            }

            // Asymmetric broken panel seams. Segment endpoints are intentionally irregular;
            // this is not a repeated world-space frac() grid.
            int panelRuns = Mathf.Max(12, size / 7);
            for (int i = 0; i < panelRuns; i++)
            {
                bool vertical = Next(ref state, 2) == 0;
                int x0 = Next(ref state, size);
                int y0 = Next(ref state, size);
                int length = size / 14 + Next(ref state, size / 5 + 1);
                int x1 = x0 + (vertical ? Next(ref state, 9) - 4 : length);
                int y1 = y0 + (vertical ? length : Next(ref state, 9) - 4);
                DrawLine(pixels, size, x0, y0, x1, y1, Next(ref state, 1, 4), 210);
                if (Next(ref state, 3) == 0)
                    DrawLine(pixels, size, x1, y1, x1 + Next(ref state, 25) - 12,
                        y1 + Next(ref state, 25) - 12, 1, 130);
            }

            // Long, fine horizontal/diagonal brushing strokes in G.
            int brushRuns = size * 2;
            for (int i = 0; i < brushRuns; i++)
            {
                int x = Next(ref state, size);
                int y = Next(ref state, size);
                int length = Next(ref state, 5, Mathf.Max(6, size / 20));
                int deltaY = Next(ref state, 3) - 1;
                byte value = (byte)Next(ref state, 112, 145);
                DrawChannelLine(pixels, size, x, y, x + length, y + deltaY, 1, 1, value);
            }

            // Fine scratches are sparse and directional; keep their contrast low.
            int scratchCount = size * 2 / 3;
            for (int i = 0; i < scratchCount; i++)
            {
                int x = Next(ref state, size);
                int y = Next(ref state, size);
                int len = Next(ref state, 2, Mathf.Max(3, size / 80));
                byte value = (byte)Next(ref state, 90, 210);
                DrawChannelLine(pixels, size, x, y, x + len, y + (Next(ref state, 3) - 1), 2, 1, value);
            }

            // Small fastener marks, deliberately irregularly distributed.
            int rivetCount = size / 2;
            for (int i = 0; i < rivetCount; i++)
            {
                int x = Next(ref state, size);
                int y = Next(ref state, size);
                int radius = Next(ref state, 1, 3);
                DrawDisk(pixels, size, x, y, radius, 3, 220);
            }

            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "ShipHullDetailMap_" + seed + "_" + size,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Repeat,
                anisoLevel = 8
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            return texture;
        }

        private static int Next(ref uint state, int maxExclusive)
        {
            if (maxExclusive <= 0) return 0;
            return Next(ref state, 0, maxExclusive);
        }

        private static int Next(ref uint state, int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return minInclusive + (int)(state % (uint)(maxExclusive - minInclusive));
        }

        private static void DrawLine(Color32[] pixels, int size, int x0, int y0, int x1, int y1, int width, byte value)
        {
            int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            while (true)
            {
                DrawDisk(pixels, size, x0, y0, Mathf.Max(0, width - 1), 0, value);
                if (x0 == x1 && y0 == y1) break;
                int twice = 2 * error;
                if (twice >= dy) { error += dy; x0 += sx; }
                if (twice <= dx) { error += dx; y0 += sy; }
            }
        }

        private static void DrawChannelLine(Color32[] pixels, int size, int x0, int y0, int x1, int y1,
            int channel, int width, byte value)
        {
            int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            while (true)
            {
                SetChannelDisk(pixels, size, x0, y0, width, channel, value);
                if (x0 == x1 && y0 == y1) break;
                int twice = 2 * error;
                if (twice >= dy) { error += dy; x0 += sx; }
                if (twice <= dx) { error += dx; y0 += sy; }
            }
        }

        private static void DrawDisk(Color32[] pixels, int size, int cx, int cy, int radius, int channel, byte value)
        {
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                if (x * x + y * y <= radius * radius)
                    SetChannel(pixels, size, cx + x, cy + y, channel, value);
        }

        private static void SetChannelDisk(Color32[] pixels, int size, int cx, int cy, int radius, int channel, byte value)
        {
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                if (x * x + y * y <= radius * radius)
                    SetChannel(pixels, size, cx + x, cy + y, channel, value);
        }

        private static void SetChannel(Color32[] pixels, int size, int x, int y, int channel, byte value)
        {
            if (x < 0 || y < 0 || x >= size || y >= size) return;
            int index = y * size + x;
            Color32 c = pixels[index];
            if (channel == 0) c.r = Math.Max(c.r, value);
            else if (channel == 1) c.g = value;
            else if (channel == 2) c.b = Math.Max(c.b, value);
            else c.a = Math.Max(c.a, value);
            pixels[index] = c;
        }
    }
}
