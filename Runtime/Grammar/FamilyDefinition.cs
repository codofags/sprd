using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace SporeShipCreator
{
    /// <summary>Immutable family entry containing its compatible construction schemes.</summary>
    public sealed class FamilyDefinition
    {
        private readonly ReadOnlyCollection<ShipFamilyScheme> schemes;
        public ShipFamily Family { get; private set; }
        public string DisplayName { get; private set; }
        public string Description { get; private set; }
        public IReadOnlyList<ShipFamilyScheme> Schemes { get { return schemes; } }

        public FamilyDefinition(ShipFamily family, string displayName, string description,
            IList<ShipFamilyScheme> sourceSchemes)
        {
            if (!Enum.IsDefined(typeof(ShipFamily), family)) throw new ArgumentOutOfRangeException(nameof(family));
            if (string.IsNullOrEmpty(displayName)) throw new ArgumentException("Family display name is required.", nameof(displayName));
            if (sourceSchemes == null || sourceSchemes.Count < 4)
                throw new ArgumentException("Each family must define at least four construction schemes.", nameof(sourceSchemes));
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            List<ShipFamilyScheme> copy = new List<ShipFamilyScheme>(sourceSchemes.Count);
            for (int i = 0; i < sourceSchemes.Count; i++)
            {
                ShipFamilyScheme scheme = sourceSchemes[i];
                if (scheme == null || scheme.Family != family)
                    throw new ArgumentException("Every scheme must belong to its containing family.", nameof(sourceSchemes));
                if (!ids.Add(scheme.SchemeId))
                    throw new ArgumentException("Duplicate scheme ID '" + scheme.SchemeId + "'.", nameof(sourceSchemes));
                copy.Add(scheme);
            }
            Family = family;
            DisplayName = displayName;
            Description = description ?? string.Empty;
            schemes = copy.AsReadOnly();
        }

        public ShipFamilyScheme FindScheme(string schemeId)
        {
            for (int i = 0; i < schemes.Count; i++)
                if (string.Equals(schemes[i].SchemeId, schemeId, StringComparison.Ordinal)) return schemes[i];
            return null;
        }
    }
}
