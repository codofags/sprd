using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Opaque PBR material bank. Hulls use Spore/ShipHull with triplanar detail and
    /// baked vertex channels. Surface shading follows physical material response and scene lighting.
    /// </summary>
    public static class ShipMaterialLibrary
    {
        private static readonly Dictionary<string, ShipPalette> palettes =
            new Dictionary<string, ShipPalette>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, ShipMaterialSet> cache =
            new Dictionary<string, ShipMaterialSet>(StringComparer.Ordinal);

        static ShipMaterialLibrary()
        {
            Add("kestrel-gold-red-graphite", "Kestrel Gold / Red", Hex("D7A52C"), Hex("C83A32"), Hex("F3C54B"), Hex("1C222C"), Hex("89939F"), Hex("252B35"), Hex("102E42"), Hex("E9EEF2"));
            Add("kestrel-gold-graphite", "Kestrel Gold", Hex("D9AE3A"), Hex("B98A29"), Hex("F3CD67"), Hex("1C222C"), Hex("929BA4"), Hex("252B35"), Hex("102E42"), Hex("E8EDF2"));
            Add("kestrel-red-gold-graphite", "Kestrel Red / Gold", Hex("B93431"), Hex("D8A72F"), Hex("F1C650"), Hex("202630"), Hex("8F98A2"), Hex("242A34"), Hex("102C3D"), Hex("F2ECE5"));
            Add("fighter-scarlet-titanium", "Fighter Scarlet", Hex("A92F36"), Hex("6D7B89"), Hex("F0B84A"), Hex("242B34"), Hex("AEB7C0"), Hex("252B34"), Hex("122C3C"), Hex("F1F3F4"));
            Add("fighter-white-red-graphite", "Fighter White / Red", Hex("DDE3E8"), Hex("A92F36"), Hex("E0AA43"), Hex("252B34"), Hex("AEB8C1"), Hex("242A33"), Hex("102D40"), Hex("F7F7F4"));
            Add("fighter-navy-silver", "Fighter Navy / Silver", Hex("263D5A"), Hex("8796A7"), Hex("D6A94E"), Hex("202833"), Hex("ADB7C2"), Hex("222934"), Hex("122B40"), Hex("EEF1F4"));
            Add("fighter-orange-graphite", "Fighter Orange", Hex("D66A25"), Hex("E1B23E"), Hex("F4D071"), Hex("252A31"), Hex("A3ADB7"), Hex("242A33"), Hex("102B3D"), Hex("F1F1EB"));
            Add("interceptor-navy-silver", "Sentinel Navy / Silver", Hex("263B58"), Hex("9CA8B4"), Hex("D0A84C"), Hex("1D2530"), Hex("ADB7C1"), Hex("252C36"), Hex("102B3C"), Hex("E7EDF2"));
            Add("interceptor-olive-steel", "Sentinel Olive / Steel", Hex("686D4D"), Hex("858B80"), Hex("C6A64B"), Hex("292E2B"), Hex("A5AAA3"), Hex("292E2B"), Hex("102B35"), Hex("E6E8E4"));
            Add("interceptor-blue-silver", "Sentinel Blue / Silver", Hex("294D74"), Hex("A4B1BC"), Hex("D6B35B"), Hex("202A35"), Hex("B2BDC6"), Hex("252D38"), Hex("102F43"), Hex("F0F3F5"));
            Add("interceptor-graphite-crimson", "Sentinel Graphite / Crimson", Hex("343A43"), Hex("A5353C"), Hex("D8A84B"), Hex("1E242D"), Hex("939EA8"), Hex("252B35"), Hex("102B3C"), Hex("F0ECEB"));
            Add("explorer-white-orange", "Explorer White / Orange", Hex("DDE2E2"), Hex("D96C2A"), Hex("E9B84E"), Hex("3B434A"), Hex("AEB7BD"), Hex("293039"), Hex("143849"), Hex("F1F3EF"));
            Add("explorer-white-teal", "Explorer White / Teal", Hex("DCE6E4"), Hex("2C9295"), Hex("D6B75A"), Hex("303B40"), Hex("AAB9BB"), Hex("263238"), Hex("123744"), Hex("EFF4F2"));
            Add("explorer-white-blue", "Explorer White / Blue", Hex("E0E5EA"), Hex("557FA6"), Hex("D5B45D"), Hex("303943"), Hex("AEB8C4"), Hex("28313B"), Hex("142E42"), Hex("F1F4F7"));
            Add("explorer-white-amber", "Explorer White / Amber", Hex("E0E2DE"), Hex("C28B34"), Hex("E8C76B"), Hex("363C3B"), Hex("AEB7B0"), Hex("292F30"), Hex("14323C"), Hex("F2F1E9"));
            Add("industrial-yellow-dark-steel", "Industrial Yellow / Steel", Hex("D5A91E"), Hex("69717A"), Hex("F3C842"), Hex("30363D"), Hex("A4ADB5"), Hex("292F36"), Hex("102B3C"), Hex("F0F1EA"));
            Add("industrial-olive-steel", "Industrial Olive / Steel", Hex("77784D"), Hex("59635F"), Hex("C9AD54"), Hex("30362F"), Hex("A5ADA5"), Hex("272E2B"), Hex("102C36"), Hex("E9E9E2"));
            Add("industrial-yellow-graphite", "Industrial Yellow / Graphite", Hex("D5AA23"), Hex("A7ADB1"), Hex("EFCA55"), Hex("242A32"), Hex("AEB5BB"), Hex("252B34"), Hex("102E40"), Hex("F0F2EF"));
            Add("spore-organic", "Spore Organic / Bioceramic", Hex("7DBF9C"), Hex("316D68"), Hex("E6C47B"), Hex("253D3B"), Hex("B7C8B5"), Hex("1B302F"), Hex("173D4A"), Hex("F0E8D5"));
        }

        public static bool IsPaletteRegistered(string paletteId)
        {
            ShipPalette ignored;
            return !string.IsNullOrWhiteSpace(paletteId) && palettes.TryGetValue(paletteId, out ignored);
        }

        public static ShipPalette GetPalette(string paletteId)
        {
            ShipPalette palette;
            if (!string.IsNullOrEmpty(paletteId) && palettes.TryGetValue(paletteId, out palette)) return palette;
            return palettes["kestrel-gold-red-graphite"];
        }

        public static IReadOnlyCollection<ShipPalette> GetAllPalettes() { return palettes.Values; }

        public static ShipMaterialSet GetOrCreate(string paletteId, int seed)
        {
            ShipPalette palette = GetPalette(paletteId);
            string key = "builtin:" + palette.PaletteId + ":" + seed;
            ShipMaterialSet result;
            if (cache.TryGetValue(key, out result)) return result;

            Texture2D detail = ShipTextureCache.GetHullDetailMap(seed, ShipHullDetailGenerator.DefaultSize);
            Texture2D detailNormal = ShipTextureCache.GetHullDetailNormalMap(seed, ShipHullDetailGenerator.DefaultSize);
            Texture2D decalAtlas = ShipDecalAtlas.CreateAtlas(Mathf.Abs(seed % 10000), seed & 1);
            Dictionary<ShipMaterialRole, Material> map = new Dictionary<ShipMaterialRole, Material>();
            Shader hullShader = FindHullShader();
            Shader glassShader = Shader.Find("Spore/CanopyGlass");
            Shader decalShader = Shader.Find("Spore/ShipDecal");

            map[ShipMaterialRole.PrimaryArmor] = CreateHullMaterial(hullShader, GetDefinition(palette, ShipMaterialRole.PrimaryArmor), detail, detailNormal);
            map[ShipMaterialRole.SecondaryArmor] = CreateHullMaterial(hullShader, GetDefinition(palette, ShipMaterialRole.SecondaryArmor), detail, detailNormal);
            map[ShipMaterialRole.AccentArmor] = CreateHullMaterial(hullShader, GetDefinition(palette, ShipMaterialRole.AccentArmor), detail, detailNormal);
            map[ShipMaterialRole.Structure] = CreateHullMaterial(hullShader, GetDefinition(palette, ShipMaterialRole.Structure), detail, detailNormal);
            map[ShipMaterialRole.BareMetal] = CreateHullMaterial(hullShader, GetDefinition(palette, ShipMaterialRole.BareMetal), detail, detailNormal);
            map[ShipMaterialRole.DarkMetal] = CreateHullMaterial(hullShader, GetDefinition(palette, ShipMaterialRole.DarkMetal), detail, detailNormal);
            map[ShipMaterialRole.Canopy] = CreateCanopyMaterial(glassShader, detail);
            map[ShipMaterialRole.Decal] = CreateSimpleMaterial(decalShader, "Decal", palette.Decal, Color.black, decalAtlas);

            result = new ShipMaterialSet(palette, seed, detail, detailNormal, decalAtlas, map);
            cache.Add(key, result);
            return result;
        }


        /// <summary>Returns a stable built-in palette binding for a generated material instance.</summary>
        public static bool TryGetStableBinding(Material material, out string paletteId, out int seed, out ShipMaterialRole role)
        {
            paletteId = string.Empty;
            seed = 0;
            role = ShipMaterialRole.PrimaryArmor;
            if (material == null) return false;
            foreach (ShipMaterialSet set in cache.Values)
            {
                foreach (KeyValuePair<ShipMaterialRole, Material> pair in set.Materials)
                {
                    if (!ReferenceEquals(pair.Value, material)) continue;
                    paletteId = set.Palette.PaletteId;
                    seed = set.Seed;
                    role = pair.Key;
                    return true;
                }
            }
            return false;
        }

        /// <summary>Resolves a previously captured built-in palette/material-role binding.</summary>
        public static Material ResolveStableBinding(string paletteId, int seed, ShipMaterialRole role)
        {
            if (!IsPaletteRegistered(paletteId))
                throw new KeyNotFoundException("Unknown stable ship material palette '" + (paletteId ?? string.Empty) + "'.");
            if (!Enum.IsDefined(typeof(ShipMaterialRole), role))
                throw new ArgumentOutOfRangeException(nameof(role));
            Material material = GetOrCreate(paletteId, seed).Get(role);
            if (material == null)
                throw new InvalidOperationException("The requested palette material role is unavailable: " + role + ".");
            return material;
        }

        /// <summary>Resolves the same palette material as the legacy Mesh-name path without allocating a Unity Mesh.</summary>
        public static Material GetMaterialForPart(ShipBuildContext context, string partName)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                throw new ArgumentNullException(nameof(context));
            ShipMaterialSet set = GetOrCreate(context.Blueprint.DNA.PaletteId, context.Blueprint.DNA.Seed);
            return set.Get(ResolveRole(partName));
        }

        /// <summary>Creates one compatibility assignment per topology part, retaining the part's authoritative slot map.</summary>
        public static IList<Material> CreateTopologyCompatibilityAssignments(IList<ModuleGeometryPart> parts)
        {
            List<Material> result = new List<Material>(parts == null ? 0 : parts.Count);
            if (parts == null) return result;
            for (int i = 0; i < parts.Count; i++)
            {
                ModuleGeometryPart part = parts[i];
                if (part == null) throw new ArgumentException("Topology parts cannot contain null entries.", nameof(parts));
                if (part.Materials == null || part.Materials.Count == 0)
                    throw new InvalidOperationException("Topology part '" + part.PartId + "' has no material slot map.");
                result.Add(part.Materials[0]);
            }
            return result;
        }

        public static ShipMaterialRole ResolveRole(string meshName)
        {
            string name = (meshName ?? string.Empty).ToLowerInvariant();
            if (ContainsAny(name, "decal", "marking", "stencil")) return ShipMaterialRole.Decal;
            if (ContainsAny(name, "rear_manifold", "rearmanifold", "engine_manifold")) return ShipMaterialRole.Structure;
            if (ContainsAny(name, "canopy", "glass", "visor", "dome")) return ShipMaterialRole.Canopy;
            if (ContainsAny(name, "energyinset", "energy-inset", "recessed-inset", "cavity", "louver", "intake")) return ShipMaterialRole.DarkMetal;
            if (ContainsAny(name, "cannon", "barrel", "missile", "bomb", "ordnance", "sensor", "weapon", "nozzle", "manifold", "engine", "exhaust", "intakelip", "fastener", "rivet", "bolt", "conduit", "lens", "ring", "rim")) return ShipMaterialRole.BareMetal;
            if (ContainsAny(name, "innercabin", "interior", "dark")) return ShipMaterialRole.DarkMetal;
            if (ContainsAny(name, "secondary", "red", "crimson")) return ShipMaterialRole.SecondaryArmor;
            if (ContainsAny(name, "accent", "stripe", "trim", "warning", "goldroot")) return ShipMaterialRole.AccentArmor;
            if (ContainsAny(name, "spine", "frame", "collar", "coaming", "support", "structure", "root", "pylon")) return ShipMaterialRole.Structure;
            return ShipMaterialRole.PrimaryArmor;
        }

        public static void ClearCache()
        {
            foreach (ShipMaterialSet set in cache.Values)
            {
                foreach (KeyValuePair<ShipMaterialRole, Material> pair in set.Materials)
                {
                    if (pair.Value == null) continue;
                    if (Application.isPlaying) UnityEngine.Object.Destroy(pair.Value);
                    else UnityEngine.Object.DestroyImmediate(pair.Value);
                }
                if (set.DecalAtlas != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(set.DecalAtlas);
                    else UnityEngine.Object.DestroyImmediate(set.DecalAtlas);
                }
            }
            cache.Clear();
            ShipTextureCache.Clear();
        }

        public static ShipMaterialDefinition GetDefinition(ShipPalette palette, ShipMaterialRole role)
        {
            if (palette == null) throw new ArgumentNullException(nameof(palette));
            switch (role)
            {
                case ShipMaterialRole.PrimaryArmor:
                    return new ShipMaterialDefinition(role, palette.Primary, palette.Structure, 0.72f, 0.70f, 0.34f, 0.62f, 0f);
                case ShipMaterialRole.SecondaryArmor:
                    return new ShipMaterialDefinition(role, palette.Secondary, palette.Structure, 0.70f, 0.68f, 0.32f, 0.62f, 0f);
                case ShipMaterialRole.AccentArmor:
                    return new ShipMaterialDefinition(role, palette.Accent, palette.Structure, 0.78f, 0.74f, 0.28f, 0.60f, 0f);
                case ShipMaterialRole.Structure:
                    return new ShipMaterialDefinition(role, palette.Structure, palette.Structure, 0.76f, 0.54f, 0.18f, 0.68f, 0f);
                case ShipMaterialRole.BareMetal:
                    return new ShipMaterialDefinition(role, palette.BareMetal, palette.Structure, 0.92f, 0.72f, 0.22f, 0.58f, 0f);
                case ShipMaterialRole.DarkMetal:
                    return new ShipMaterialDefinition(role, palette.DarkMetal, palette.Structure, 0.82f, 0.58f, 0.12f, 0.78f, 0f);
                default:
                    throw new ArgumentOutOfRangeException(nameof(role), "Role does not use a hull PBR definition.");
            }
        }

        private static Material CreateHullMaterial(Shader shader, ShipMaterialDefinition definition, Texture2D detail, Texture2D detailNormal)
        {
            if (shader == null) throw new InvalidOperationException("Required Spore/ShipHull shader is unavailable. Import the package Built-in shader asset before building ships.");
            Material material = new Material(shader)
            {
                name = "ShipMetal_" + definition.Role + "_" + ColorUtility.ToHtmlStringRGB(definition.BaseColor)
            };
            SetColor(material, "_BaseColor", definition.BaseColor);
            SetColor(material, "_Color", definition.BaseColor);
            SetColor(material, "_StructureColor", definition.StructureColor);
            SetColor(material, "_PanelColor", Color.Lerp(definition.BaseColor, Color.white, 0.12f));
            SetFloat(material, "_Metallic", definition.Metallic);
            SetFloat(material, "_Smoothness", Mathf.Clamp01(definition.Smoothness * 0.78f));
            SetFloat(material, "_EdgeWearStrength", definition.EdgeWear * 0.55f);
            SetFloat(material, "_AOStrength", definition.AoStrength);
            SetFloat(material, "_PanelScale", 4.0f);
            SetFloat(material, "_PanelContrast", 0.55f);
            SetFloat(material, "_MicroNormalStrength", 0.22f);
            SetFloat(material, "_RoughnessVariation", 0.18f);
            SetFloat(material, "_VertexColorInfluence", 0f);
            SetTexture(material, "_DetailMap", detail);
            SetTexture(material, "_DetailNormalMap", detailNormal);
            SetTexture(material, "_MainTex", Texture2D.whiteTexture);
            SetTexture(material, "_BumpMap", detailNormal);
            SetFloat(material, "_BumpScale", 0.72f);
            SetFloat(material, "_Mode", 0f);
            SetFloat(material, "_SpecularHighlights", 1f);
            SetFloat(material, "_GlossyReflections", 1f);
            material.renderQueue = -1;
            return material;
        }

        private static Material CreateCanopyMaterial(Shader shader, Texture2D detail)
        {
            Color darkCobalt = new Color(0.015f, 0.035f, 0.055f, 0.94f);
            Color edgeFresnel = new Color(0.055f, 0.22f, 0.34f, 1f);
            Material material = CreateSimpleMaterial(shader, "Canopy", darkCobalt, edgeFresnel * 0.35f, detail);
            if (material != null)
            {
                SetColor(material, "_GlassColor", darkCobalt);
                SetColor(material, "_Color", darkCobalt);
                SetColor(material, "_BaseColor", darkCobalt);
                SetColor(material, "_FresnelColor", edgeFresnel * 0.35f);
                SetFloat(material, "_ReflectionStrength", 0.36f);
                SetFloat(material, "_GlassFresnel", 3.2f);
            }
            return material;
        }

        private static Material CreateSimpleMaterial(Shader shader, string name, Color color,
            Color fresnelColor, Texture2D detail)
        {
            if (shader == null)
                return CreateHullMaterial(FindHullShader(),
                    new ShipMaterialDefinition(ShipMaterialRole.BareMetal, color, color, 0.72f, 0.66f, 0f, 0f, 0f), detail, null);
            Material material = new Material(shader) { name = "Ship" + name };
            SetColor(material, "_Color", color);
            SetColor(material, "_BaseColor", color);
            SetColor(material, "_GlassColor", color);
            SetColor(material, "_FresnelColor", fresnelColor);
            SetColor(material, "_Tint", color);
            SetTexture(material, "_MainTex", detail);
            SetTexture(material, "_BaseMap", detail);
            SetTexture(material, "_DetailMap", detail);
            return material;
        }

        private static Shader FindHullShader() { return ShipMaterialFactory.FindV6HullShader(); }

        private static void Add(string id, string name, Color primary, Color secondary, Color accent,
            Color structure, Color bareMetal, Color darkMetal, Color glass, Color decal)
        {
            palettes.Add(id, new ShipPalette(id, name, primary, secondary, accent,
                structure, bareMetal, darkMetal, glass, decal));
        }

        private static Color Hex(string html)
        {
            Color color;
            return ColorUtility.TryParseHtmlString("#" + html, out color) ? color : Color.white;
        }

        private static void SetColor(Material material, string property, Color value)
        { if (material != null && material.HasProperty(property)) material.SetColor(property, value); }
        private static void SetFloat(Material material, string property, float value)
        { if (material != null && material.HasProperty(property)) material.SetFloat(property, value); }
        private static void SetTexture(Material material, string property, Texture value)
        { if (material != null && material.HasProperty(property)) material.SetTexture(property, value); }

        private static bool ContainsAny(string value, params string[] tokens)
        {
            for (int i = 0; i < tokens.Length; i++)
                if (value.IndexOf(tokens[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }
    }
}
