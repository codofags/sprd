using System;
using System.Collections.Generic;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Creates render materials from native ShipDocument palette/paint parameters.
    /// CAD material slots retain the physical role assigned by the source CAD component name.
    /// </summary>
    public static class DocumentRenderMaterialFactory
    {
        public static Material[] CreateMaterials(ParamBlock parameters, Palette palette, ulong documentSeed,
            IReadOnlyList<ShipMaterialRole> roles, int submeshCount, string ownerName)
        {
            if (submeshCount < 1) throw new ArgumentOutOfRangeException(nameof(submeshCount));
            Shader shader = ShipMaterialFactory.FindV6HullShader();
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) throw new InvalidOperationException("Neither Spore/ShipHull nor Built-in Standard shader is available.");

            bool paintEnabled = ReadBool(parameters, "paintEnabled", false);
            PartPaintFinish finish = ReadEnum(parameters, "paintFinish", PartPaintFinish.Enamel);
            PartPaintPattern pattern = ReadEnum(parameters, "paintPattern", PartPaintPattern.Solid);
            Color paintBase = ReadColor(parameters, "paintBaseColor", Color.white);
            Color coat = ReadColor(parameters, "paintCoatColor", new Color(.12f, .16f, .20f, 1f));
            Color detail = ReadColor(parameters, "paintDetailColor", new Color(.85f, .68f, .24f, 1f));
            float coatAmount = Mathf.Clamp01(ReadFloat(parameters, "paintCoatAmount", .25f));
            GetHullDetailTextures(documentSeed, out Texture2D detailMap, out Texture2D detailNormalMap);

            Material[] result = new Material[submeshCount];
            try
            {
                for (int slot = 0; slot < submeshCount; slot++)
                {
                    ShipMaterialRole role = roles != null && slot < roles.Count ? roles[slot] : ShipMaterialRole.PrimaryArmor;
                    Color baseColor = ResolvePaletteColor(palette, role);
                    if (paintEnabled)
                    {
                        baseColor = paintBase;
                        if (role == ShipMaterialRole.DarkMetal) baseColor = Color.Lerp(baseColor, Color.black, .62f);
                        else if (role == ShipMaterialRole.BareMetal) baseColor = Color.Lerp(baseColor, new Color(.55f, .60f, .66f, 1f), .48f);
                        else if (role == ShipMaterialRole.Structure) baseColor = Color.Lerp(baseColor, Color.black, .28f);
                    }

                    Shader roleShader = ResolveRoleShader(role, shader);
                    Material material = new Material(roleShader)
                    {
                        name = Sanitize(ownerName) + "_" + slot.ToString("D2") + "_" + role + (paintEnabled ? "_Paint" : "_Palette")
                    };
                    result[slot] = material;
                    if (paintEnabled && pattern != PartPaintPattern.Solid && IsHullRole(role) && !material.HasProperty("_PartPattern"))
                        throw new InvalidOperationException("The active hull shader does not expose _PartPattern; refusing to silently discard the authored " + pattern + " paint pattern.");

                    if (role == ShipMaterialRole.Canopy)
                    {
                        Color glassColor = baseColor;
                        SetColor(material, "_GlassColor", glassColor);
                        SetColor(material, "_Color", glassColor);
                        SetColor(material, "_BaseColor", glassColor);
                        SetColor(material, "_FresnelColor", Color.Lerp(detail, glassColor, .3f));
                        SetFloat(material, "_Opacity", .96f);
                        SetFloat(material, "_GlassFresnel", 3.2f);
                        SetFloat(material, "_ReflectionStrength", .36f);
                        SetFloat(material, "_HighlightStrength", .75f);
                    }
                    else if (role == ShipMaterialRole.Decal)
                    {
                        SetColor(material, "_Color", baseColor);
                        SetTexture(material, "_MainTex", GetDecalAtlas(documentSeed));
                        SetFloat(material, "_Cutoff", .02f);
                    }
                    else
                    {
                        SetColor(material, "_BaseColor", baseColor);
                        SetColor(material, "_Color", baseColor);
                        SetColor(material, "_PanelColor", Color.Lerp(baseColor, Color.white, .12f));
                        SetColor(material, "_StructureColor", paintEnabled ? Color.Lerp(baseColor, coat, coatAmount) : baseColor);
                        SetColor(material, "_PartCoatColor", coat);
                        SetColor(material, "_PartDetailColor", detail);
                        SetFloat(material, "_PartPattern", paintEnabled ? (float)pattern : 0f);
                        SetFloat(material, "_PartCoatAmount", paintEnabled ? coatAmount : 0f);
                        SetFloat(material, "_VertexColorInfluence", 0f);
                        SetFloat(material, "_PanelScale", 4f);
                        SetFloat(material, "_PanelContrast", .55f);
                        SetFloat(material, "_MicroNormalStrength", .22f);
                        SetFloat(material, "_EdgeWearStrength", role == ShipMaterialRole.BareMetal ? .12f : .18f);
                        SetFloat(material, "_AOStrength", .62f);
                        SetFloat(material, "_RoughnessVariation", .18f);
                        SetFloat(material, "_BumpScale", .72f);
                        SetTexture(material, "_DetailMap", detailMap);
                        SetTexture(material, "_DetailNormalMap", detailNormalMap);
                        SetTexture(material, "_MainTex", detailMap);
                        SetTexture(material, "_BumpMap", detailNormalMap);

                        switch (paintEnabled ? finish : DefaultFinish(role))
                        {
                            case PartPaintFinish.Metallic:
                                SetFloat(material, "_Metallic", .88f);
                                SetFloat(material, "_Glossiness", .72f);
                                SetFloat(material, "_Smoothness", .72f);
                                break;
                            case PartPaintFinish.Matte:
                                SetFloat(material, "_Metallic", .04f);
                                SetFloat(material, "_Glossiness", .22f);
                                SetFloat(material, "_Smoothness", .22f);
                                break;
                            case PartPaintFinish.Chrome:
                                SetFloat(material, "_Metallic", 1f);
                                SetFloat(material, "_Glossiness", .96f);
                                SetFloat(material, "_Smoothness", .96f);
                                break;
                            default:
                                SetFloat(material, "_Metallic", role == ShipMaterialRole.BareMetal ? .92f : .72f);
                                SetFloat(material, "_Glossiness", .58f);
                                SetFloat(material, "_Smoothness", .58f);
                                break;
                        }
                    }
                }
                return result;
            }
            catch
            {
                for (int i = 0; i < result.Length; i++)
                    if (result[i] != null)
                    {
                        if (Application.isPlaying) UnityEngine.Object.Destroy(result[i]);
                        else UnityEngine.Object.DestroyImmediate(result[i]);
                    }
                throw;
            }
        }

        public static int ToTextureSeed(ulong documentSeed)
        {
            unchecked
            {
                ulong value = documentSeed;
                value ^= value >> 33;
                value *= 0xff51afd7ed558ccdUL;
                value ^= value >> 33;
                value *= 0xc4ceb9fe1a85ec53UL;
                value ^= value >> 33;
                return (int)(uint)value;
            }
        }

        public static Texture2D GetDecalAtlas(ulong documentSeed)
            => ShipTextureCache.GetDecalAtlas(ToTextureSeed(documentSeed));

        public static void GetHullDetailTextures(ulong documentSeed, out Texture2D detail, out Texture2D normal)
        {
            int seed = ToTextureSeed(documentSeed);
            detail = ShipTextureCache.GetHullDetailMap(seed, ShipHullDetailGenerator.DefaultSize);
            normal = ShipTextureCache.GetHullDetailNormalMap(seed, ShipHullDetailGenerator.DefaultSize);
        }

        public static PartPaintFinish ReadFinish(ParamBlock parameters)
            => ReadEnum(parameters, "paintFinish", PartPaintFinish.Enamel);

        public static PartPaintPattern ReadPattern(ParamBlock parameters)
            => ReadEnum(parameters, "paintPattern", PartPaintPattern.Solid);

        private static Shader ResolveRoleShader(ShipMaterialRole role, Shader hullShader)
        {
            if (role == ShipMaterialRole.Canopy)
            {
                Shader glass = Shader.Find("Spore/CanopyGlass");
                if (glass == null) throw new InvalidOperationException("ShipMaterialRole.Canopy requires the package shader 'Spore/CanopyGlass'.");
                return glass;
            }
            if (role == ShipMaterialRole.Decal)
            {
                Shader decal = Shader.Find("Spore/ShipDecal");
                if (decal == null) throw new InvalidOperationException("ShipMaterialRole.Decal requires the package shader 'Spore/ShipDecal'.");
                return decal;
            }
            return hullShader;
        }

        private static bool IsHullRole(ShipMaterialRole role)
            => role != ShipMaterialRole.Canopy && role != ShipMaterialRole.Decal;

        private static PartPaintFinish DefaultFinish(ShipMaterialRole role)
        {
            return role == ShipMaterialRole.BareMetal || role == ShipMaterialRole.Canopy
                ? PartPaintFinish.Metallic : PartPaintFinish.Enamel;
        }

        private static Color ResolvePaletteColor(Palette palette, ShipMaterialRole role)
        {
            string[] keys;
            switch (role)
            {
                case ShipMaterialRole.SecondaryArmor: keys = new[] { "secondary", "secondaryarmor", "secondary_armor" }; break;
                case ShipMaterialRole.AccentArmor: keys = new[] { "accent", "accentarmor", "accent_armor" }; break;
                case ShipMaterialRole.Structure: keys = new[] { "structure", "frame" }; break;
                case ShipMaterialRole.BareMetal: keys = new[] { "baremetal", "bare_metal", "metal" }; break;
                case ShipMaterialRole.DarkMetal: keys = new[] { "darkmetal", "dark_metal" }; break;
                case ShipMaterialRole.Canopy: keys = new[] { "canopy", "glass" }; break;
                case ShipMaterialRole.Decal: keys = new[] { "decal", "marking" }; break;
                default: keys = new[] { "primary", "primaryarmor", "primary_armor" }; break;
            }
            if (palette != null)
            {
                foreach (KeyValuePair<string, ColorRgba> pair in palette.Zones)
                {
                    string normalized = Normalize(pair.Key);
                    for (int i = 0; i < keys.Length; i++)
                        if (normalized == Normalize(keys[i]))
                        {
                            ColorRgba c = pair.Value;
                            return new Color((float)c.R, (float)c.G, (float)c.B, (float)c.A);
                        }
                }
            }
            switch (role)
            {
                case ShipMaterialRole.SecondaryArmor: return Hex("A83D3D");
                case ShipMaterialRole.AccentArmor: return Hex("D1A640");
                case ShipMaterialRole.Structure: return Hex("303944");
                case ShipMaterialRole.BareMetal: return Hex("929DA7");
                case ShipMaterialRole.DarkMetal: return Hex("252C36");
                case ShipMaterialRole.Canopy: return Hex("102E42");
                case ShipMaterialRole.Decal: return Hex("E9EEF2");
                default: return Hex("758A9D");
            }
        }

        private static bool ReadBool(ParamBlock p, string key, bool fallback)
            => p != null && p.TryGetValue(key, out ParamValue v) && v.Kind == ParamValueKind.Boolean ? v.AsBoolean() : fallback;
        private static float ReadFloat(ParamBlock p, string key, float fallback)
            => p != null && p.TryGetValue(key, out ParamValue v) && v.Kind == ParamValueKind.Float ? (float)v.AsFloat() : fallback;
        private static Color ReadColor(ParamBlock p, string key, Color fallback)
        {
            if (p == null || !p.TryGetValue(key, out ParamValue v) || v.Kind != ParamValueKind.Color) return fallback;
            ParamColor c = v.AsColor();
            return new Color((float)c.R, (float)c.G, (float)c.B, (float)c.A);
        }
        private static T ReadEnum<T>(ParamBlock p, string key, T fallback) where T : struct
        {
            if (p == null || !p.TryGetValue(key, out ParamValue v) || v.Kind != ParamValueKind.String) return fallback;
            return Enum.TryParse(v.AsString(), true, out T parsed) && Enum.IsDefined(typeof(T), parsed) ? parsed : fallback;
        }
        private static string Normalize(string value)
        {
            return (value ?? string.Empty).Replace("_", string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty).ToLowerInvariant();
        }
        private static Color Hex(string html)
        {
            Color result;
            return ColorUtility.TryParseHtmlString("#" + html, out result) ? result : Color.gray;
        }
        private static string Sanitize(string value)
        {
            if (string.IsNullOrEmpty(value)) return "ShipPart";
            foreach (char c in System.IO.Path.GetInvalidFileNameChars()) value = value.Replace(c, '_');
            return value.Replace('/', '_').Replace('\\', '_').Replace(' ', '_');
        }
        private static void SetTexture(Material m, string key, Texture texture) { if (m.HasProperty(key)) m.SetTexture(key, texture); }
        private static void SetColor(Material m, string key, Color c) { if (m.HasProperty(key)) m.SetColor(key, c); }
        private static void SetFloat(Material m, string key, float v) { if (m.HasProperty(key)) m.SetFloat(key, v); }
    }
}
