using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Constraints applied by a host socket to a module being attached.</summary>
    [Serializable]
    public sealed class ModuleConstraints
    {
        [SerializeField] private string[] allowedModuleIds;
        [SerializeField] private float minimumUniformScale;
        [SerializeField] private float maximumUniformScale;
        private ReadOnlyCollection<string> readOnlyAllowedModuleIds;

        public float MinimumUniformScale { get { return minimumUniformScale; } }
        public float MaximumUniformScale { get { return maximumUniformScale; } }
        public IReadOnlyList<string> AllowedModuleIds
        {
            get
            {
                if (allowedModuleIds == null) allowedModuleIds = new string[0];
                if (readOnlyAllowedModuleIds == null) readOnlyAllowedModuleIds = Array.AsReadOnly(allowedModuleIds);
                return readOnlyAllowedModuleIds;
            }
        }

        public static ModuleConstraints Any { get { return new ModuleConstraints(null, 0.01f, 100f); } }

        public ModuleConstraints(IList<string> allowedModuleIds = null,
            float minimumUniformScale = 0.01f, float maximumUniformScale = 100f)
        {
            if (!AssemblyMath.IsFinite(minimumUniformScale) || !AssemblyMath.IsFinite(maximumUniformScale) ||
                minimumUniformScale <= 0f || maximumUniformScale < minimumUniformScale)
                throw new ArgumentOutOfRangeException(nameof(minimumUniformScale), "Invalid scale constraint range.");
            this.allowedModuleIds = allowedModuleIds == null ? new string[0] : CopyIds(allowedModuleIds);
            this.minimumUniformScale = minimumUniformScale;
            this.maximumUniformScale = maximumUniformScale;
            readOnlyAllowedModuleIds = Array.AsReadOnly(this.allowedModuleIds);
        }

        public bool AllowsModule(string moduleId)
        {
            if (allowedModuleIds == null || allowedModuleIds.Length == 0) return true;
            for (int i = 0; i < allowedModuleIds.Length; i++)
                if (string.Equals(allowedModuleIds[i], moduleId, StringComparison.Ordinal)) return true;
            return false;
        }

        private static string[] CopyIds(IList<string> values)
        {
            string[] result = new string[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                if (string.IsNullOrEmpty(values[i])) throw new ArgumentException("Allowed module IDs cannot be empty.");
                result[i] = values[i];
            }
            return result;
        }
    }

    /// <summary>Named attachment port expressed in the owning module's local coordinate system.</summary>
    [Serializable]
    public sealed class ShipMountSlot
    {
        [SerializeField] private string slotId;
        [SerializeField] private MountSlotType type;
        [SerializeField] private string compatibilityKey;
        [SerializeField] private SocketFrame frame;
        [SerializeField] private bool hasAllowedIntersectionBounds;
        [SerializeField] private Bounds allowedIntersectionBounds;
        [NonSerialized] private BulkheadSpec bulkhead;
        [NonSerialized] private ModuleConstraints constraints;

        public string SlotId { get { return slotId; } }
        public MountSlotType Type { get { return type; } }
        public string CompatibilityKey { get { return compatibilityKey; } }
        public SocketFrame Frame { get { return frame; } }
        public BulkheadSpec Bulkhead { get { return bulkhead; } }
        public ModuleConstraints Constraints { get { return constraints ?? ModuleConstraints.Any; } }
        public bool HasAllowedIntersectionBounds { get { return hasAllowedIntersectionBounds; } }
        public Bounds AllowedIntersectionBounds { get { return allowedIntersectionBounds; } }

        public ShipMountSlot(string slotId, MountSlotType type, string compatibilityKey,
            SocketFrame frame, BulkheadSpec bulkhead = null, ModuleConstraints constraints = null,
            Bounds? allowedIntersectionBounds = null)
        {
            if (string.IsNullOrEmpty(slotId)) throw new ArgumentException("Slot ID cannot be empty.", nameof(slotId));
            if (string.IsNullOrEmpty(compatibilityKey)) throw new ArgumentException("Compatibility key cannot be empty.", nameof(compatibilityKey));
            if (!Enum.IsDefined(typeof(MountSlotType), type)) throw new ArgumentOutOfRangeException(nameof(type));
            if (!SocketFrame.IsFiniteFrame(frame)) throw new ArgumentException("Socket frame is invalid.", nameof(frame));
            this.slotId = slotId;
            this.type = type;
            this.compatibilityKey = compatibilityKey;
            this.frame = frame;
            this.bulkhead = bulkhead;
            this.constraints = constraints ?? ModuleConstraints.Any;
            if (allowedIntersectionBounds.HasValue)
            {
                if (!AssemblyMath.IsValidBounds(allowedIntersectionBounds.Value))
                    throw new ArgumentException("Allowed intersection bounds are invalid.", nameof(allowedIntersectionBounds));
                hasAllowedIntersectionBounds = true;
                this.allowedIntersectionBounds = allowedIntersectionBounds.Value;
            }
            else
            {
                hasAllowedIntersectionBounds = false;
                this.allowedIntersectionBounds = new Bounds();
            }
        }
    }
}
