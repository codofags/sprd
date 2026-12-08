using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Stable serializable material slot reference; generated Material objects are rebuilt from palette/seed/role.</summary>
    [Serializable]
    public sealed class ShipDesignMaterialSlotArchive
    {
        public string paletteId;
        public int seed;
        public int role;
        public bool isNull;

        public ShipDesignMaterialSlotArchive Clone()
        {
            return new ShipDesignMaterialSlotArchive { paletteId = paletteId, seed = seed, role = role, isNull = isNull };
        }

        public static ShipDesignMaterialSlotArchive Capture(Material material)
        {
            if (material == null) return new ShipDesignMaterialSlotArchive { isNull = true };
            string palette;
            int materialSeed;
            ShipMaterialRole materialRole;
            if (!ShipMaterialLibrary.TryGetStableBinding(material, out palette, out materialSeed, out materialRole))
                throw new NotSupportedException("Material '" + material.name + "' is not owned by ShipMaterialLibrary and has no stable runtime persistence binding. Register an explicit material asset binding before saving this part.");
            return new ShipDesignMaterialSlotArchive
            {
                paletteId = palette,
                seed = materialSeed,
                role = (int)materialRole,
                isNull = false
            };
        }

        public void ValidateBinding()
        {
            if (isNull)
            {
                if (!string.IsNullOrEmpty(paletteId)) throw new FormatException("Null material slot must not contain a palette ID.");
                return;
            }
            if (string.IsNullOrWhiteSpace(paletteId)) throw new FormatException("Material slot palette ID is missing.");
            if (!ShipMaterialLibrary.IsPaletteRegistered(paletteId))
                throw new FormatException("Material slot references an unknown palette '" + paletteId + "'.");
            if (!Enum.IsDefined(typeof(ShipMaterialRole), role)) throw new FormatException("Material slot contains an unknown material role.");
        }

        public Material Resolve()
        {
            ValidateBinding();
            if (isNull) return null;
            return ShipMaterialLibrary.ResolveStableBinding(paletteId, seed, (ShipMaterialRole)role);
        }
    }
}
