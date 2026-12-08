using System;
using UnityEngine;

namespace SporeShipCreator
{
    public enum ShipDesignFeatureKind
    {
        Root = 0,
        Structural = 1,
        Functional = 2,
        Component = 3,
        Detail = 4,
        Effect = 5,
        Legacy = 6
    }

    /// <summary>
    /// Stable authoring identity for one editable feature. A Blueprint-backed feature keeps
    /// the source NodeId so the temporary v6 compatibility adapter can round-trip it exactly.
    /// </summary>
    [Serializable]
    public sealed class ShipDesignFeatureRecord
    {
        [SerializeField] private string featureId;
        [SerializeField] private string sourceNodeId;
        [SerializeField] private ShipDesignFeatureKind kind;
        [SerializeField] private ShipBlueprintNodeRole role;

        public string FeatureId => featureId ?? string.Empty;
        public ShipFeatureId StableFeatureId => new ShipFeatureId(FeatureId);
        public string SourceNodeId => sourceNodeId ?? string.Empty;
        public ShipDesignFeatureKind Kind => kind;
        public ShipBlueprintNodeRole Role => role;

        public ShipDesignFeatureRecord(string featureId, string sourceNodeId,
            ShipDesignFeatureKind kind, ShipBlueprintNodeRole role)
        {
            if (string.IsNullOrWhiteSpace(featureId))
                throw new ArgumentException("FeatureId cannot be empty.", nameof(featureId));
            if (string.IsNullOrWhiteSpace(sourceNodeId))
                throw new ArgumentException("SourceNodeId cannot be empty for a Blueprint-backed feature.", nameof(sourceNodeId));
            this.featureId = featureId;
            this.sourceNodeId = sourceNodeId;
            this.kind = Enum.IsDefined(typeof(ShipDesignFeatureKind), kind) ? kind : ShipDesignFeatureKind.Legacy;
            this.role = Enum.IsDefined(typeof(ShipBlueprintNodeRole), role) ? role : ShipBlueprintNodeRole.Part;
        }

        public ShipDesignFeatureRecord Clone()
        {
            return new ShipDesignFeatureRecord(FeatureId, SourceNodeId, Kind, Role);
        }

        internal static ShipDesignFeatureKind FromNode(ShipBlueprintNode node)
        {
            if (node == null) return ShipDesignFeatureKind.Legacy;
            if (node.Role == ShipBlueprintNodeRole.Root) return ShipDesignFeatureKind.Root;
            switch (node.Role)
            {
                case ShipBlueprintNodeRole.CoreChassis:
                case ShipBlueprintNodeRole.Nose:
                case ShipBlueprintNodeRole.LeftWing:
                case ShipBlueprintNodeRole.RightWing:
                case ShipBlueprintNodeRole.Tail:
                case ShipBlueprintNodeRole.SidePod:
                    return ShipDesignFeatureKind.Structural;
                case ShipBlueprintNodeRole.Cockpit:
                case ShipBlueprintNodeRole.EngineBlock:
                case ShipBlueprintNodeRole.Ordnance:
                    return ShipDesignFeatureKind.Functional;
                case ShipBlueprintNodeRole.Details:
                    return ShipDesignFeatureKind.Detail;
            }
            switch (node.NodeKind)
            {
                case ShipNodeKind.Body:
                case ShipNodeKind.SecondaryHull:
                case ShipNodeKind.WingFin:
                    return ShipDesignFeatureKind.Structural;
                case ShipNodeKind.Cockpit:
                case ShipNodeKind.Thruster:
                case ShipNodeKind.Weapon:
                case ShipNodeKind.SpaceModule:
                    return ShipDesignFeatureKind.Functional;
                case ShipNodeKind.Effect:
                    return ShipDesignFeatureKind.Effect;
                case ShipNodeKind.Detail:
                    return ShipDesignFeatureKind.Detail;
                default:
                    return ShipDesignFeatureKind.Component;
            }
        }
    }
}
