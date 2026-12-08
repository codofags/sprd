using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Immutable identity and design inputs for one v6 ship generation.</summary>
    [Serializable]
    public sealed class ShipDNA
    {
        public const int CurrentGeneratorVersion = 6;

        [SerializeField] private int seed;
        [SerializeField] private int generatorVersion;
        [SerializeField] private ShipFamily family;
        [SerializeField] private ShipParameters parameters;
        [SerializeField] private string paletteId;
        [SerializeField] private string shipName;
        [SerializeField] private ShipAssemblyMode assemblyMode;

        public int Seed => seed;
        public int GeneratorVersion => generatorVersion;
        public ShipFamily Family => family;
        public ShipParameters Parameters => parameters;
        public string PaletteId => paletteId;
        public string ShipName => shipName ?? string.Empty;
        public ShipAssemblyMode AssemblyMode => assemblyMode;

        public ShipDNA(int seed, ShipFamily family, ShipParameters parameters = null, string paletteId = "")
            : this(seed, family, parameters, paletteId, string.Empty, ShipAssemblyMode.AerospaceStrict)
        {
        }

        public ShipDNA(int seed, ShipFamily family, ShipParameters parameters, string paletteId,
            string shipName, ShipAssemblyMode assemblyMode)
        {
            this.seed = seed;
            generatorVersion = CurrentGeneratorVersion;
            this.family = Enum.IsDefined(typeof(ShipFamily), family) ? family : ShipFamily.Kestrel;
            this.parameters = parameters ?? ShipParameters.Defaults();
            this.paletteId = paletteId ?? string.Empty;
            this.shipName = shipName ?? string.Empty;
            this.assemblyMode = Enum.IsDefined(typeof(ShipAssemblyMode), assemblyMode)
                ? assemblyMode : ShipAssemblyMode.AerospaceStrict;
        }

        internal ShipDNA(int seed, int version, ShipFamily family, ShipParameters parameters, string paletteId)
            : this(seed, version, family, parameters, paletteId, string.Empty, ShipAssemblyMode.AerospaceStrict)
        {
        }

        internal ShipDNA(int seed, int version, ShipFamily family, ShipParameters parameters,
            string paletteId, string shipName, ShipAssemblyMode assemblyMode)
        {
            this.seed = seed;
            generatorVersion = version > 0 ? version : CurrentGeneratorVersion;
            this.family = Enum.IsDefined(typeof(ShipFamily), family) ? family : ShipFamily.Kestrel;
            this.parameters = parameters ?? ShipParameters.Defaults();
            this.paletteId = paletteId ?? string.Empty;
            this.shipName = shipName ?? string.Empty;
            this.assemblyMode = Enum.IsDefined(typeof(ShipAssemblyMode), assemblyMode)
                ? assemblyMode : ShipAssemblyMode.AerospaceStrict;
        }
    }
}
