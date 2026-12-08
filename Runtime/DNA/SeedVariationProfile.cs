using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Normalized, deterministic layout controls. Critical dimensions are not independently
    /// randomized: the controls are converted into a coupled, hull-aware budget downstream.
    /// </summary>
    [Serializable]
    public struct ShipLayoutSeedHandles
    {
        [Range(0f, 1f)] public float HullLengthT;
        [Range(0f, 1f)] public float HullWidthT;
        [Range(0f, 1f)] public float HullHeightT;
        [Range(0f, 1f)] public float WingSpanT;
        [Range(0f, 1f)] public float WingChordT;
        [Range(0f, 1f)] public float WingRailT;
        [Range(0f, 1f)] public float CockpitRailT;
        [Range(0f, 1f)] public float SidePodRailT;
        [Range(0f, 1f)] public float WingSweepRatio;
        [Range(0f, 1f)] public float DihedralT;

        public float DihedralRatio { get { return DihedralT * 2f - 1f; } }
        public float DihedralDegrees { get { return DihedralRatio * 12f; } }
    }

    /// <summary>
    /// Deterministic normalized drivers only. The handles are consumed by ShipNodeLayoutPlanner;
    /// this class does not modify ShipParameters or any hull dimensions.
    /// </summary>
    public static class SeedVariationProfile
    {
        public static ShipLayoutSeedHandles CreateHandles(int masterSeed, string schemeId)
        {
            SeedContext random = SeedContext.FromSeed(masterSeed)
                .CreateSubstream("ship-layout", "normalized-handles:" + (schemeId ?? string.Empty));
            return new ShipLayoutSeedHandles
            {
                HullLengthT = random.NextFloat(),
                HullWidthT = random.NextFloat(),
                HullHeightT = random.NextFloat(),
                WingSpanT = random.NextFloat(),
                WingChordT = random.NextFloat(),
                WingRailT = random.NextFloat(),
                CockpitRailT = random.NextFloat(),
                SidePodRailT = random.NextFloat(),
                WingSweepRatio = random.NextFloat(),
                DihedralT = random.NextFloat()
            };
        }

        // Deliberately no Apply(ShipParameters): seeds may choose normalized layout drivers,
        // but they must never mutate the macro hull before Stage 2 has allocated budgets.

    }
}
