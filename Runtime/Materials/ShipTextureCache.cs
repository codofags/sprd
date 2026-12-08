using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Small explicit cache for generated hull detail maps. Call Clear when unloading a tool/session.</summary>
    public static class ShipTextureCache
    {
        private static readonly Dictionary<string, Texture2D> textures =
            new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Texture2D> normalTextures =
            new Dictionary<string, Texture2D>(StringComparer.Ordinal);
        private static readonly Dictionary<int, Texture2D> decalAtlases = new Dictionary<int, Texture2D>();

        public static Texture2D GetHullDetailMap(int seed, int size = ShipHullDetailGenerator.DefaultSize)
        {
            string key = seed + ":" + size;
            Texture2D texture;
            if (textures.TryGetValue(key, out texture) && texture != null) return texture;
            texture = ShipHullDetailGenerator.Generate(seed, size);
            textures[key] = texture;
            return texture;
        }


        public static Texture2D GetDecalAtlas(int seed)
        {
            Texture2D cached;
            if (decalAtlases.TryGetValue(seed, out cached) && cached != null) return cached;
            Texture2D atlas = ShipDecalAtlas.CreateAtlas(Mathf.Abs(seed % 10000), seed & 1);
            atlas.name = "ShipDecalAtlas_" + seed.ToString("x8");
            decalAtlases[seed] = atlas;
            return atlas;
        }

        public static Texture2D GetHullDetailNormalMap(int seed, int size = ShipHullDetailGenerator.DefaultSize, float strength = 3.0f)
        {
            string key = seed + ":" + size + ":" + strength.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            Texture2D cached;
            if (normalTextures.TryGetValue(key, out cached) && cached != null) return cached;

            Texture2D source = GetHullDetailMap(seed, size);
            Color32[] pixels = source.GetPixels32();
            Color32[] normals = new Color32[pixels.Length];
            float scale = Mathf.Clamp(strength, 0.1f, 8f) / 255f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int xm = (x + size - 1) % size, xp = (x + 1) % size;
                int ym = (y + size - 1) % size, yp = (y + 1) % size;
                float hL = Height(pixels[y * size + xm]);
                float hR = Height(pixels[y * size + xp]);
                float hD = Height(pixels[ym * size + x]);
                float hU = Height(pixels[yp * size + x]);
                Vector3 n = new Vector3(-(hR - hL) * scale, -(hU - hD) * scale, 1f).normalized;
                normals[y * size + x] = new Color32(
                    (byte)Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f),
                    (byte)Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f),
                    (byte)Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 255);
            }
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "ShipHullDetailNormalMap_" + seed + "_" + size,
                filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Repeat, anisoLevel = 8
            };
            texture.SetPixels32(normals); texture.Apply(true, false);
            normalTextures[key] = texture;
            return texture;
        }

        private static float Height(Color32 pixel)
        {
            // Channel R stores panel seams, B fine scratches, A rivet depressions.
            return pixel.r * 0.72f + pixel.b * 0.16f + pixel.a * 0.12f;
        }

        public static void Clear()
        {
            foreach (KeyValuePair<string, Texture2D> pair in textures)
            {
                if (pair.Value == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(pair.Value);
                else UnityEngine.Object.DestroyImmediate(pair.Value);
            }
            textures.Clear();
            foreach (KeyValuePair<string, Texture2D> pair in normalTextures)
            {
                if (pair.Value == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(pair.Value);
                else UnityEngine.Object.DestroyImmediate(pair.Value);
            }
            normalTextures.Clear();
            foreach (KeyValuePair<int, Texture2D> pair in decalAtlases)
            {
                if (pair.Value == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(pair.Value);
                else UnityEngine.Object.DestroyImmediate(pair.Value);
            }
            decalAtlases.Clear();
        }
    }
}
