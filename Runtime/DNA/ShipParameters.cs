using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Serializable value payload. All dimensions are expressed in Unity metres.</summary>
    [Serializable]
    public struct ShipParameterValues
    {
        public float hullLength;
        public float hullWidth;
        public float hullHeight;
        public float armorThickness;
        public float wingSpan;
        public float wingRootChord;
        public float wingTipChord;
        public float wingSweep;
        public float wingDihedral;
        public float cockpitScale;
        public float engineScale;
        public float detailDensity;
        public float asymmetry;
        // Normalized layout rails persisted with DNA so interactive edits survive re-resolve/save.
        public float wingRailT;
        public float cockpitRailT;
        public float sidePodRailT;
        public bool layoutRailsInitialized;

        public static ShipParameterValues Default
        {
            get
            {
                return new ShipParameterValues
                {
                    hullLength = 7f,
                    hullWidth = 1.65f,
                    hullHeight = 1.2f,
                    armorThickness = 0.08f,
                    wingSpan = 4.2f,
                    wingRootChord = 2.2f,
                    wingTipChord = 0.8f,
                    wingSweep = 0.48f,
                    wingDihedral = 0.02f,
                    cockpitScale = 1f,
                    engineScale = 1f,
                    detailDensity = 0.55f,
                    asymmetry = 0.04f,
                    wingRailT = 0.5f,
                    cockpitRailT = 0.5f,
                    sidePodRailT = 0.5f,
                    layoutRailsInitialized = true
                };
            }
        }
    }

    /// <summary>
    /// Immutable, validated generation parameters. Mutable inspector DTOs are converted into
    /// this type at the generation boundary so modules only receive valid values.
    /// </summary>
    [Serializable]
    public sealed class ShipParameters
    {
        [SerializeField] private ShipParameterValues values;

        public float HullLength => values.hullLength;
        public float HullWidth => values.hullWidth;
        public float HullHeight => values.hullHeight;
        public float ArmorThickness => values.armorThickness;
        public float WingSpan => values.wingSpan;
        public float WingRootChord => values.wingRootChord;
        public float WingTipChord => values.wingTipChord;
        public float WingSweep => values.wingSweep;
        public float WingDihedral => values.wingDihedral;
        public float CockpitScale => values.cockpitScale;
        public float EngineScale => values.engineScale;
        public float DetailDensity => values.detailDensity;
        public float Asymmetry => values.asymmetry;

        public ShipParameterValues Values => values;

        public ShipParameters() : this(ShipParameterValues.Default) { }

        public ShipParameters(ShipParameterValues source)
        {
            values = Sanitize(source);
        }

        public static ShipParameters Defaults() => new ShipParameters(ShipParameterValues.Default);

        public static ShipParameterValues Sanitize(ShipParameterValues source)
        {
            ShipParameterValues defaults = ShipParameterValues.Default;
            source.hullLength = ClampFinite(source.hullLength, 2f, 30f, defaults.hullLength);
            source.hullWidth = ClampFinite(source.hullWidth, 0.5f, 12f, defaults.hullWidth);
            source.hullHeight = ClampFinite(source.hullHeight, 0.4f, 10f, defaults.hullHeight);
            source.armorThickness = ClampFinite(source.armorThickness, 0.01f, 0.8f, defaults.armorThickness);
            source.wingSpan = ClampFinite(source.wingSpan, 0f, 18f, defaults.wingSpan);
            source.wingRootChord = ClampFinite(source.wingRootChord, 0.15f, 8f, defaults.wingRootChord);
            source.wingTipChord = ClampFinite(source.wingTipChord, 0.05f, 6f, defaults.wingTipChord);
            source.wingSweep = ClampFinite(source.wingSweep, -1.5f, 1.5f, defaults.wingSweep);
            source.wingDihedral = ClampFinite(source.wingDihedral, -0.8f, 0.8f, defaults.wingDihedral);
            source.cockpitScale = ClampFinite(source.cockpitScale, 0.25f, 3f, defaults.cockpitScale);
            source.engineScale = ClampFinite(source.engineScale, 0.2f, 4f, defaults.engineScale);
            source.detailDensity = ClampFinite(source.detailDensity, 0f, 1f, defaults.detailDensity);
            source.asymmetry = ClampFinite(source.asymmetry, 0f, 0.35f, defaults.asymmetry);
            if (!source.layoutRailsInitialized)
            {
                source.wingRailT = defaults.wingRailT;
                source.cockpitRailT = defaults.cockpitRailT;
                source.sidePodRailT = defaults.sidePodRailT;
                source.layoutRailsInitialized = true;
            }
            else
            {
                source.wingRailT = ClampFinite(source.wingRailT, 0f, 1f, defaults.wingRailT);
                source.cockpitRailT = ClampFinite(source.cockpitRailT, 0f, 1f, defaults.cockpitRailT);
                source.sidePodRailT = ClampFinite(source.sidePodRailT, 0f, 1f, defaults.sidePodRailT);
            }
            return source;
        }

        private static float ClampFinite(float value, float min, float max, float fallback)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) value = fallback;
            return Mathf.Clamp(value, min, max);
        }
    }
}
