using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Family-level geometric multipliers. These alter the actual CAD dimensions before any
    /// module contracts are calculated; they are not renderer-only scale tricks.
    /// </summary>
    public sealed class ShipFamilyGeometryProfile
    {
        public float HullLength { get; private set; }
        public float HullWidth { get; private set; }
        public float HullHeight { get; private set; }
        public float ArmorThickness { get; private set; }
        public float WingSpan { get; private set; }
        public float WingRootChord { get; private set; }
        public float WingTipChord { get; private set; }
        public float WingSweep { get; private set; }
        public float WingDihedral { get; private set; }
        public float CockpitScale { get; private set; }
        public float EngineScale { get; private set; }

        public ShipFamilyGeometryProfile(float hullLength, float hullWidth, float hullHeight,
            float armorThickness, float wingSpan, float wingRootChord, float wingTipChord,
            float wingSweep, float wingDihedral, float cockpitScale, float engineScale)
        {
            HullLength = Positive(hullLength, nameof(hullLength));
            HullWidth = Positive(hullWidth, nameof(hullWidth));
            HullHeight = Positive(hullHeight, nameof(hullHeight));
            ArmorThickness = Positive(armorThickness, nameof(armorThickness));
            WingSpan = Positive(wingSpan, nameof(wingSpan));
            WingRootChord = Positive(wingRootChord, nameof(wingRootChord));
            WingTipChord = Positive(wingTipChord, nameof(wingTipChord));
            WingSweep = Positive(wingSweep, nameof(wingSweep));
            WingDihedral = Positive(wingDihedral, nameof(wingDihedral));
            CockpitScale = Positive(cockpitScale, nameof(cockpitScale));
            EngineScale = Positive(engineScale, nameof(engineScale));
        }

        public ShipParameters Apply(ShipParameters source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            ShipParameterValues v = source.Values;
            v.hullLength *= HullLength;
            v.hullWidth *= HullWidth;
            v.hullHeight *= HullHeight;
            v.armorThickness *= ArmorThickness;
            v.wingSpan *= WingSpan;
            v.wingRootChord *= WingRootChord;
            v.wingTipChord *= WingTipChord;
            v.wingSweep *= WingSweep;
            v.wingDihedral *= WingDihedral;
            v.cockpitScale *= CockpitScale;
            v.engineScale *= EngineScale;
            return new ShipParameters(v);
        }

        private static float Positive(float value, string name)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                throw new ArgumentOutOfRangeException(name, "Family geometry multipliers must be finite and positive.");
            return value;
        }
    }

    /// <summary>One coherent, deterministic construction recipe within a ship family.</summary>
    public sealed class ShipFamilyScheme
    {
        public string SchemeId { get; private set; }
        public string DisplayName { get; private set; }
        public ShipFamily Family { get; private set; }
        public string PaletteId { get; private set; }
        public ShipFamilyGeometryProfile Geometry { get; private set; }
        public CoreArchitecture CoreArchitecture { get; private set; }
        public bool IncludeWings { get; private set; }
        public NoseVariant Nose { get; private set; }
        public CockpitVariant Cockpit { get; private set; }
        public WingVariant Wing { get; private set; }
        public EngineVariant Engine { get; private set; }
        public bool IncludeSidePods { get; private set; }
        public SidePodVariant SidePod { get; private set; }
        public TailVariant Tail { get; private set; }
        public OrdnanceVariant? InnerOrdnance { get; private set; }
        public OrdnanceVariant? OuterOrdnance { get; private set; }

        public ShipFamilyScheme(string schemeId, string displayName, ShipFamily family,
            string paletteId, ShipFamilyGeometryProfile geometry, NoseVariant nose,
            CockpitVariant cockpit, WingVariant wing, EngineVariant engine,
            bool includeSidePods, SidePodVariant sidePod, TailVariant tail,
            OrdnanceVariant? innerOrdnance, OrdnanceVariant? outerOrdnance,
            CoreArchitecture coreArchitecture = CoreArchitecture.LegacyKestrel, bool includeWings = true)
        {
            if (string.IsNullOrEmpty(schemeId)) throw new ArgumentException("Scheme ID is required.", nameof(schemeId));
            if (string.IsNullOrEmpty(displayName)) throw new ArgumentException("Display name is required.", nameof(displayName));
            if (string.IsNullOrEmpty(paletteId)) throw new ArgumentException("Palette ID is required.", nameof(paletteId));
            if (!Enum.IsDefined(typeof(ShipFamily), family)) throw new ArgumentOutOfRangeException(nameof(family));
            if (!Enum.IsDefined(typeof(NoseVariant), nose)) throw new ArgumentOutOfRangeException(nameof(nose));
            if (!Enum.IsDefined(typeof(CockpitVariant), cockpit)) throw new ArgumentOutOfRangeException(nameof(cockpit));
            if (!Enum.IsDefined(typeof(WingVariant), wing)) throw new ArgumentOutOfRangeException(nameof(wing));
            if (!Enum.IsDefined(typeof(EngineVariant), engine)) throw new ArgumentOutOfRangeException(nameof(engine));
            if (!Enum.IsDefined(typeof(CoreArchitecture), coreArchitecture)) throw new ArgumentOutOfRangeException(nameof(coreArchitecture));
            if (!Enum.IsDefined(typeof(SidePodVariant), sidePod)) throw new ArgumentOutOfRangeException(nameof(sidePod));
            if (!Enum.IsDefined(typeof(TailVariant), tail)) throw new ArgumentOutOfRangeException(nameof(tail));
            if (innerOrdnance.HasValue && !Enum.IsDefined(typeof(OrdnanceVariant), innerOrdnance.Value))
                throw new ArgumentOutOfRangeException(nameof(innerOrdnance));
            if (outerOrdnance.HasValue && !Enum.IsDefined(typeof(OrdnanceVariant), outerOrdnance.Value))
                throw new ArgumentOutOfRangeException(nameof(outerOrdnance));

            SchemeId = schemeId;
            DisplayName = displayName;
            Family = family;
            PaletteId = paletteId;
            Geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
            CoreArchitecture = coreArchitecture;
            IncludeWings = includeWings;
            Nose = nose;
            Cockpit = cockpit;
            Wing = wing;
            Engine = engine;
            IncludeSidePods = includeSidePods;
            SidePod = sidePod;
            Tail = tail;
            InnerOrdnance = innerOrdnance;
            OuterOrdnance = outerOrdnance;
        }

        public string GetModuleId(ShipBlueprintNodeRole role, WingSide wingSide = WingSide.Left,
            SidePodSide podSide = SidePodSide.Left, bool outerHardpoint = false)
        {
            if (Family == ShipFamily.Orbital && role != ShipBlueprintNodeRole.CoreChassis && role != ShipBlueprintNodeRole.Part)
                return ShipGrammarResolver.NoneModuleId;
            switch (role)
            {
                case ShipBlueprintNodeRole.CoreChassis: return CoreChassisModule.GetModuleId(CoreArchitecture);
                case ShipBlueprintNodeRole.Nose: return new NoseAssembly(Nose).ModuleId;
                case ShipBlueprintNodeRole.Cockpit: return new CockpitAssembly(Cockpit).ModuleId;
                case ShipBlueprintNodeRole.LeftWing:
                case ShipBlueprintNodeRole.RightWing:
                    return IncludeWings ? new WingAssembly(Wing, wingSide).ModuleId : ShipGrammarResolver.NoneModuleId;
                case ShipBlueprintNodeRole.EngineBlock: return new EngineAssembly(Engine).ModuleId;
                case ShipBlueprintNodeRole.SidePod:
                    return IncludeSidePods ? new SidePodAssembly(SidePod, podSide).ModuleId : ShipGrammarResolver.NoneModuleId;
                case ShipBlueprintNodeRole.Tail: return new TailAssembly(Tail).ModuleId;
                case ShipBlueprintNodeRole.Ordnance:
                    OrdnanceVariant? ordnance = outerHardpoint ? OuterOrdnance : InnerOrdnance;
                    return ordnance.HasValue ? new OrdnanceAssembly(ordnance.Value).ModuleId : ShipGrammarResolver.NoneModuleId;
                case ShipBlueprintNodeRole.Details: return HullDetailsModule.DetailsModuleId;
                default: return string.Empty;
            }
        }
    }
}
