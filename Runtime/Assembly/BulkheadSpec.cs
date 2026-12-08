using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Versioned cross-section contract shared by two mating assembly modules.</summary>
    [Serializable]
    public sealed class BulkheadSpec
    {
        [SerializeField] private string profileId;
        [SerializeField] private int profileVersion;
        [SerializeField] private float tolerance;
        [SerializeField] private float flangeDepth;
        [NonSerialized] private Profile2D crossSection;

        public string ProfileId { get { return profileId; } }
        public int ProfileVersion { get { return profileVersion; } }
        public float Tolerance { get { return tolerance; } }
        public float FlangeDepth { get { return flangeDepth; } }
        public Profile2D CrossSection { get { return crossSection; } }

        public BulkheadSpec(string profileId, int profileVersion, Profile2D crossSection,
            float tolerance = 0.001f, float flangeDepth = 0.08f)
        {
            if (string.IsNullOrEmpty(profileId)) throw new ArgumentException("Bulkhead profile ID cannot be empty.", nameof(profileId));
            if (profileVersion < 1) throw new ArgumentOutOfRangeException(nameof(profileVersion));
            if (crossSection == null) throw new ArgumentNullException(nameof(crossSection));
            if (!AssemblyMath.IsFinite(tolerance) || tolerance <= 0f) throw new ArgumentOutOfRangeException(nameof(tolerance));
            if (!AssemblyMath.IsFinite(flangeDepth) || flangeDepth < 0f) throw new ArgumentOutOfRangeException(nameof(flangeDepth));
            this.profileId = profileId;
            this.profileVersion = profileVersion;
            this.crossSection = crossSection;
            this.tolerance = tolerance;
            this.flangeDepth = flangeDepth;
        }
    }
}
