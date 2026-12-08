using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    /// <summary>Engine-independent mount role; names intentionally map to the existing assembly MountSlotType enum.</summary>
    public enum SocketSlotType
    {
        Root, FrontBulkhead, RearBulkhead, NoseRoot, EngineRoot, LeftWingMount, RightWingMount,
        WingRoot, CockpitDeck, CockpitRoot, DorsalSpine, Belly, SideIntake, SidePodRoot,
        TailMount, TailRoot, WeaponMount, WeaponRoot, Utility, DorsalFin
    }

    /// <summary>Engine-independent, typed compatibility contract for one authored socket or child root mount.</summary>
    public sealed class SocketMountSpec
    {
        private readonly ReadOnlyCollection<string> allowedPartSchemaIds;
        public SocketSlotType SlotType { get; }
        public string CompatibilityKey { get; }
        public IReadOnlyList<string> AllowedPartSchemaIds => allowedPartSchemaIds;
        public double MinimumUniformScale { get; }
        public double MaximumUniformScale { get; }

        public SocketMountSpec(SocketSlotType slotType, string compatibilityKey,
            IEnumerable<string> allowedPartSchemaIds = null,
            double minimumUniformScale = 0.01d, double maximumUniformScale = 100d)
        {
            if (!Enum.IsDefined(typeof(SocketSlotType), slotType)) throw new ArgumentOutOfRangeException(nameof(slotType));
            SlotType = slotType;
            CompatibilityKey = compatibilityKey ?? string.Empty;
            if (!Finite(minimumUniformScale) || !Finite(maximumUniformScale) || minimumUniformScale <= 0d || maximumUniformScale < minimumUniformScale)
                throw new ArgumentOutOfRangeException(nameof(minimumUniformScale), "Uniform scale range must be finite, positive and ordered.");
            MinimumUniformScale = minimumUniformScale;
            MaximumUniformScale = maximumUniformScale;
            var copy = new List<string>();
            if (allowedPartSchemaIds != null)
                foreach (string id in allowedPartSchemaIds)
                {
                    if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Allowed part schema IDs cannot be empty.", nameof(allowedPartSchemaIds));
                    if (copy.Contains(id)) throw new ArgumentException("Allowed part schema IDs cannot contain duplicates.", nameof(allowedPartSchemaIds));
                    copy.Add(id);
                }
            copy.Sort(StringComparer.Ordinal);
            this.allowedPartSchemaIds = copy.AsReadOnly();
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
