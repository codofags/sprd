using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Stable physical-surface material palette used by a ship family or livery.</summary>
    public sealed class ShipPalette
    {
        public string PaletteId { get; private set; }
        public string DisplayName { get; private set; }
        public Color Primary { get; private set; }
        public Color Secondary { get; private set; }
        public Color Accent { get; private set; }
        public Color Structure { get; private set; }
        public Color BareMetal { get; private set; }
        public Color DarkMetal { get; private set; }
        public Color Glass { get; private set; }
        public Color Decal { get; private set; }

        public ShipPalette(string paletteId, string displayName, Color primary, Color secondary,
            Color accent, Color structure, Color bareMetal, Color darkMetal, Color glass, Color decal)
        {
            if (string.IsNullOrEmpty(paletteId)) throw new ArgumentException("Palette ID is required.", nameof(paletteId));
            PaletteId = paletteId;
            DisplayName = string.IsNullOrEmpty(displayName) ? paletteId : displayName;
            Primary = primary;
            Secondary = secondary;
            Accent = accent;
            Structure = structure;
            BareMetal = bareMetal;
            DarkMetal = darkMetal;
            Glass = glass;
            Decal = decal;
        }
    }

    public enum ShipMaterialRole
    {
        PrimaryArmor = 0,
        SecondaryArmor = 1,
        AccentArmor = 2,
        Structure = 3,
        BareMetal = 4,
        DarkMetal = 5,
        Canopy = 6,
        Decal = 8
    }

    /// <summary>Immutable PBR values for one physical surface material role.</summary>
    public sealed class ShipMaterialDefinition
    {
        public ShipMaterialRole Role { get; private set; }
        public Color BaseColor { get; private set; }
        public Color StructureColor { get; private set; }
        public float Metallic { get; private set; }
        public float Smoothness { get; private set; }
        public float EdgeWear { get; private set; }
        public float AoStrength { get; private set; }
        public float ClearCoat { get; private set; }

        public ShipMaterialDefinition(ShipMaterialRole role, Color baseColor, Color structureColor,
            float metallic, float smoothness, float edgeWear, float aoStrength, float clearCoat)
        {
            Role = role;
            BaseColor = baseColor;
            StructureColor = structureColor;
            Metallic = Mathf.Clamp01(metallic);
            Smoothness = Mathf.Clamp01(smoothness);
            EdgeWear = Mathf.Clamp01(edgeWear);
            AoStrength = Mathf.Clamp01(aoStrength);
            ClearCoat = Mathf.Clamp01(clearCoat);
        }
    }
}
