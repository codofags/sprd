using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    public sealed class ShipMaterialSet
    {
        private readonly ReadOnlyDictionary<ShipMaterialRole, Material> materials;

        public ShipPalette Palette { get; private set; }
        public int Seed { get; private set; }
        public Texture2D DetailMap { get; private set; }
        public Texture2D DetailNormalMap { get; private set; }
        public Texture2D DecalAtlas { get; private set; }
        public IReadOnlyDictionary<ShipMaterialRole, Material> Materials { get { return materials; } }

        internal ShipMaterialSet(ShipPalette palette, int seed, Texture2D detailMap, Texture2D detailNormalMap, Texture2D decalAtlas,
            IDictionary<ShipMaterialRole, Material> source)
        {
            Palette = palette ?? throw new ArgumentNullException(nameof(palette));
            Seed = seed;
            DetailMap = detailMap;
            DetailNormalMap = detailNormalMap;
            DecalAtlas = decalAtlas;
            materials = new ReadOnlyDictionary<ShipMaterialRole, Material>(
                new Dictionary<ShipMaterialRole, Material>(source));
        }

        public Material Get(ShipMaterialRole role)
        {
            Material material;
            return materials.TryGetValue(role, out material) ? material : null;
        }
    }
}
