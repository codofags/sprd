using UnityEngine;

namespace SporeShipCreator
{
    public enum ShipDecalType
    {
        HazardStripes = 0,
        Chevron = 1,
        FactionRoundel = 2,
        TacticalBars = 3,
        WarningTriangle = 4,
        SerialStencil = 5,
        MaintenanceStamp = 6,
        DirectionArrow = 7,
        UnitCode = 8,
        RedWhiteStripe = 9,
        ServiceMark = 10,
        CargoMark = 11
    }

    /// <summary>Runtime-generated 512x512 atlas: four readable stencil tiles.</summary>
    public static class ShipDecalAtlas
    {
        public const int AtlasSize = 1024;

        /// <summary>UV rectangle for one quadrant. UV origin is lower-left in Unity mesh convention.</summary>
        public static Rect GetTileRect(ShipDecalType type, float insetPixels = 2f)
        {
            if (!System.Enum.IsDefined(typeof(ShipDecalType), type))
                throw new System.ArgumentOutOfRangeException(nameof(type));
            float inset = Mathf.Clamp(insetPixels / AtlasSize, 0f, 0.02f);
            const float cell = 0.25f;
            int index = (int)type;
            float x = (index % 4) * cell;
            float y = (index / 4) * cell;
            return new Rect(x + inset, y + inset, cell - inset * 2f, cell - inset * 2f);
        }

        public static Texture2D CreateAtlas(int serialNumber = 2407, int decalVariant = 0)
        {
            const int size = AtlasSize;
            const int tile = size / 4;
            Color32 clear = new Color32(255, 255, 255, 0);
            Color32 ink = new Color32(12, 19, 28, 255);
            Color32 yellow = new Color32(255, 190, 45, 255);
            Color32 white = new Color32(232, 241, 247, 255);
            Color32 red = new Color32(228, 50, 49, 255);
            Color32[] pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = clear;

            // Tile 0 (row 0, col 0): alternating diagonal hazard stripes.
            for (int y = 18; y < tile - 18; y++)
            for (int x = 18; x < tile - 18; x++)
            {
                int band = Mathf.FloorToInt((x + y * 0.85f) / 22f) % 2;
                pixels[y * size + x] = band == 0 ? yellow : ink;
            }

            // Tile 1 (row 0, col 1): stencil chevrons.
            int ox = tile;
            for (int k = 0; k < 3; k++)
            {
                int cx = ox + 68 + k * 58;
                DrawLine(pixels, size, cx - 18, 54, cx + 10, 128, white, 8);
                DrawLine(pixels, size, cx + 10, 128, cx - 18, 202, white, 8);
            }

            // Tile 4 (row 1, col 0): warning triangle and exclamation mark.
            int oy = tile;
            DrawLine(pixels, size, 76, oy + 198, 128, oy + 58, yellow, 12);
            DrawLine(pixels, size, 128, oy + 58, 180, oy + 198, yellow, 12);
            DrawLine(pixels, size, 180, oy + 198, 76, oy + 198, yellow, 12);
            DrawLine(pixels, size, 128, oy + 104, 128, oy + 158, ink, 11);
            DrawDisk(pixels, size, 128, oy + 178, 7, ink);

            // Tile 5 (row 1, col 1): serial stencil.
            int tx = tile;
            for (int i = 0; i < 7; i++)
            {
                int h = 28 + ((i * 13 + 7) % 3) * 13;
                DrawRect(pixels, size, tx + 34 + i * 23, oy + 58, 12, h, i == 0 ? red : white);
            }
            DrawRect(pixels, size, tx + 40, oy + 152, 126, 16, white);
            DrawRect(pixels, size, tx + 40, oy + 180, 84, 9, yellow);
            DrawNumber(pixels, size, Mathf.Clamp(serialNumber, 0, 9999), tx + 88, oy + 145, 3, ink);
            DrawText(pixels, size, "WARNING", tx + 25, oy + 207, 4, yellow);
            if ((decalVariant & 1) == 1)
                DrawLine(pixels, size, tx + 38, oy + 35, tx + 205, oy + 35, red, 7);

            // Tile 2: faction roundel with ring, inner disk and a high-contrast centre.
            int x2 = tile * 2;
            DrawRing(pixels, size, x2 + tile / 2, tile / 2, tile * 0.34f, tile * 0.27f, white);
            DrawRing(pixels, size, x2 + tile / 2, tile / 2, tile * 0.22f, tile * 0.16f, red);
            DrawDisk(pixels, size, x2 + tile / 2, tile / 2, tile / 9, yellow);

            // Tile 3: tactical bars / squad marking.
            int x3 = tile * 3;
            for (int b = 0; b < 4; b++) DrawRect(pixels, size, x3 + 32, 38 + b * 43, tile - 64 - b * 13, 15, b == 0 ? red : white);
            DrawRect(pixels, size, x3 + 32, tile - 40, tile - 64, 8, yellow);

            // Tile 6: maintenance plate with bolt heads and service label.
            int x6 = tile * 2, y6 = tile;
            DrawRect(pixels, size, x6 + 28, y6 + 38, tile - 56, tile - 76, ink);
            DrawRect(pixels, size, x6 + 40, y6 + 50, tile - 80, 14, yellow);
            DrawText(pixels, size, "SERVICE", x6 + 50, y6 + 86, 4, white);
            for (int b = 0; b < 4; b++) DrawDisk(pixels, size, x6 + 28 + (b % 2) * (tile - 56), y6 + 38 + (b / 2) * (tile - 76), 7, white);

            // Tile 7: directional arrow and docking alignment marks.
            int x7 = tile * 3, y7 = tile;
            DrawLine(pixels, size, x7 + tile / 2, y7 + 32, x7 + tile / 2, y7 + tile - 38, white, 14);
            DrawLine(pixels, size, x7 + tile / 2, y7 + 32, x7 + 42, y7 + 112, yellow, 14);
            DrawLine(pixels, size, x7 + tile / 2, y7 + 32, x7 + tile - 42, y7 + 112, yellow, 14);
            DrawLine(pixels, size, x7 + 35, y7 + tile - 30, x7 + tile - 35, y7 + tile - 30, red, 8);

            // Tile 8: numbered unit blocks.
            for (int b = 0; b < 5; b++)
            {
                int bx = 18 + b * 45;
                DrawRect(pixels, size, bx, tile * 2 + 40, 32, tile - 80, b == 0 ? red : white);
                DrawRect(pixels, size, bx + 7, tile * 2 + 52, 18, 7, ink);
            }

            // Tile 9: diagonal red/white warning bands.
            int x9 = tile;
            for (int y = tile * 2 + 18; y < tile * 3 - 18; y++)
            for (int x = x9 + 18; x < x9 + tile - 18; x++)
                if (((x - x9 + y) / 19) % 2 == 0) pixels[y * size + x] = red;
                else pixels[y * size + x] = white;

            // Tile 10: service glyph and segmented status bars.
            int x10 = tile * 2, y10 = tile * 2;
            DrawRing(pixels, size, x10 + tile / 2, y10 + tile / 2, tile * 0.33f, tile * 0.27f, yellow);
            DrawLine(pixels, size, x10 + tile / 2, y10 + 45, x10 + tile / 2, y10 + tile - 44, white, 12);
            DrawRect(pixels, size, x10 + 48, y10 + 54, tile - 96, 9, red);

            // Tile 11: cargo handling stencil.
            int x11 = tile * 3, y11 = tile * 2;
            DrawRect(pixels, size, x11 + 30, y11 + 34, tile - 60, tile - 68, ink);
            DrawLine(pixels, size, x11 + 56, y11 + tile / 2, x11 + tile - 56, y11 + tile / 2, yellow, 12);
            DrawLine(pixels, size, x11 + 56, y11 + 74, x11 + 56, y11 + tile - 74, white, 10);
            DrawLine(pixels, size, x11 + tile - 56, y11 + 74, x11 + tile - 56, y11 + tile - 74, white, 10);

            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "Spore Ship Decal Atlas",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 4
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            return texture;
        }

        private static void DrawText(Color32[] pixels, int size, string text, int x, int y, int scale, Color32 color)
        {
            int cursor = x;
            for (int i = 0; i < text.Length; i++)
            {
                string[] rows = Glyph(text[i]);
                for (int row = 0; row < rows.Length; row++)
                    for (int col = 0; col < rows[row].Length; col++)
                        if (rows[row][col] == '1')
                            DrawRect(pixels, size, cursor + col * scale, y + row * scale, scale, scale, color);
                cursor += 6 * scale;
            }
        }

        private static void DrawNumber(Color32[] pixels, int size, int number, int x, int y, int scale, Color32 color)
        {
            string value = number.ToString("0000");
            int cursor = x;
            for (int i = 0; i < value.Length; i++)
            {
                string[] rows = Glyph(value[i]);
                for (int row = 0; row < rows.Length; row++)
                    for (int col = 0; col < rows[row].Length; col++)
                        if (rows[row][col] == '1')
                            DrawRect(pixels, size, cursor + col * scale, y + row * scale, scale, scale, color);
                cursor += 6 * scale;
            }
        }

        private static string[] Glyph(char c)
        {
            switch (c)
            {
                case '0': return new[] { "111", "101", "101", "101", "111" };
                case '1': return new[] { "010", "110", "010", "010", "111" };
                case '2': return new[] { "111", "001", "111", "100", "111" };
                case '3': return new[] { "111", "001", "111", "001", "111" };
                case '4': return new[] { "101", "101", "111", "001", "001" };
                case '5': return new[] { "111", "100", "111", "001", "111" };
                case '6': return new[] { "111", "100", "111", "101", "111" };
                case '7': return new[] { "111", "001", "010", "010", "010" };
                case '8': return new[] { "111", "101", "111", "101", "111" };
                case '9': return new[] { "111", "101", "111", "001", "111" };
                case 'A': return new[] { "010", "101", "111", "101", "101" };
                case 'G': return new[] { "111", "100", "101", "101", "111" };
                case 'I': return new[] { "111", "010", "010", "010", "111" };
                case 'N': return new[] { "101", "111", "111", "111", "101" };
                case 'R': return new[] { "110", "101", "110", "101", "101" };
                case 'W': return new[] { "101", "101", "111", "111", "101" };
                default: return new[] { "000", "000", "000", "000", "000" };
            }
        }

        private static void DrawLine(Color32[] pixels, int size, int x0, int y0, int x1, int y1, Color32 color, int width)
        {
            int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            while (true)
            {
                DrawDisk(pixels, size, x0, y0, Mathf.Max(0, width - 1), color);
                if (x0 == x1 && y0 == y1) break;
                int twice = 2 * error;
                if (twice >= dy) { error += dy; x0 += sx; }
                if (twice <= dx) { error += dx; y0 += sy; }
            }
        }

        private static void DrawRing(Color32[] pixels, int size, int cx, int cy,
            float outerRadius, float innerRadius, Color32 color)
        {
            if (pixels == null || size <= 0 || pixels.Length != size * size) return;
            if (float.IsNaN(outerRadius) || float.IsInfinity(outerRadius) ||
                float.IsNaN(innerRadius) || float.IsInfinity(innerRadius)) return;

            float outer = Mathf.Max(0f, outerRadius);
            float inner = Mathf.Clamp(innerRadius, 0f, outer);
            float outerSq = outer * outer;
            float innerSq = inner * inner;
            int extent = Mathf.CeilToInt(outer);
            for (int y = -extent; y <= extent; y++)
            for (int x = -extent; x <= extent; x++)
            {
                float distanceSq = x * x + y * y;
                if (distanceSq <= outerSq && distanceSq >= innerSq)
                    SetPixel(pixels, size, cx + x, cy + y, color);
            }
        }

        private static void DrawDisk(Color32[] pixels, int size, int cx, int cy, int radius, Color32 color)
        {
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                if (x * x + y * y <= radius * radius)
                    SetPixel(pixels, size, cx + x, cy + y, color);
        }

        private static void DrawRect(Color32[] pixels, int size, int x, int y, int width, int height, Color32 color)
        {
            for (int py = y; py < y + height; py++)
            for (int px = x; px < x + width; px++)
                SetPixel(pixels, size, px, py, color);
        }

        private static void SetPixel(Color32[] pixels, int size, int x, int y, Color32 color)
        {
            if (x < 0 || y < 0 || x >= size || y >= size) return;
            pixels[y * size + x] = color;
        }
    }
}
