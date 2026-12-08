using System;

namespace SporeShipCreator
{
    /// <summary>Single source of truth for slot-to-module compatibility.</summary>
    public static class ModuleCompatibilityRules
    {
        public static bool CanConnect(ShipMountSlot hostSlot, ShipMountSlot childMount,
            string childModuleId, out string error)
        {
            error = string.Empty;
            if (hostSlot == null || childMount == null)
            {
                error = "Host slot and child mount slot are both required.";
                return false;
            }
            if (hostSlot.Type != childMount.Type)
            {
                error = "Mount slot types differ: '" + hostSlot.Type + "' vs '" + childMount.Type + "'.";
                return false;
            }
            if (!string.Equals(hostSlot.CompatibilityKey, childMount.CompatibilityKey, StringComparison.Ordinal))
            {
                error = "Compatibility keys differ: '" + hostSlot.CompatibilityKey + "' vs '" + childMount.CompatibilityKey + "'.";
                return false;
            }
            if (!hostSlot.Constraints.AllowsModule(childModuleId))
            {
                error = "Module '" + childModuleId + "' is not allowed in slot '" + hostSlot.SlotId + "'.";
                return false;
            }
            return true;
        }
    }
}
