using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Strongly typed stable identifiers. Values are serialized as strings, never Unity instance IDs.</summary>
    [Serializable]
    public struct ShipFeatureId : IEquatable<ShipFeatureId>
    {
        [SerializeField] private string value;
        public string Value => value ?? string.Empty;
        public bool IsValid => !string.IsNullOrWhiteSpace(value);
        public ShipFeatureId(string value) { this.value = Validate(value, nameof(value)); }
        public static ShipFeatureId New() => new ShipFeatureId(ShipStableId.New("feature"));
        public bool Equals(ShipFeatureId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is ShipFeatureId other && Equals(other);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value;
        public static bool operator ==(ShipFeatureId a, ShipFeatureId b) => a.Equals(b);
        public static bool operator !=(ShipFeatureId a, ShipFeatureId b) => !a.Equals(b);
        internal static string Validate(string id, string parameterName)
        { if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Stable ID cannot be empty.", parameterName); return id; }
    }

    [Serializable]
    public struct ShipAnchorId : IEquatable<ShipAnchorId>
    {
        [SerializeField] private string value;
        public string Value => value ?? string.Empty;
        public bool IsValid => !string.IsNullOrWhiteSpace(value);
        public ShipAnchorId(string value) { this.value = ShipFeatureId.Validate(value, nameof(value)); }
        public static ShipAnchorId New() => new ShipAnchorId(ShipStableId.New("anchor"));
        public bool Equals(ShipAnchorId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is ShipAnchorId other && Equals(other);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value;
        public static bool operator ==(ShipAnchorId a, ShipAnchorId b) => a.Equals(b);
        public static bool operator !=(ShipAnchorId a, ShipAnchorId b) => !a.Equals(b);
    }

    [Serializable]
    public struct ShipConnectorId : IEquatable<ShipConnectorId>
    {
        [SerializeField] private string value;
        public string Value => value ?? string.Empty;
        public bool IsValid => !string.IsNullOrWhiteSpace(value);
        public ShipConnectorId(string value) { this.value = ShipFeatureId.Validate(value, nameof(value)); }
        public static ShipConnectorId New() => new ShipConnectorId(ShipStableId.New("connector"));
        public bool Equals(ShipConnectorId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is ShipConnectorId other && Equals(other);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value;
        public static bool operator ==(ShipConnectorId a, ShipConnectorId b) => a.Equals(b);
        public static bool operator !=(ShipConnectorId a, ShipConnectorId b) => !a.Equals(b);
    }

    [Serializable]
    public struct ShipConstraintId : IEquatable<ShipConstraintId>
    {
        [SerializeField] private string value;
        public string Value => value ?? string.Empty;
        public bool IsValid => !string.IsNullOrWhiteSpace(value);
        public ShipConstraintId(string value) { this.value = ShipFeatureId.Validate(value, nameof(value)); }
        public static ShipConstraintId New() => new ShipConstraintId(ShipStableId.New("constraint"));
        public bool Equals(ShipConstraintId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is ShipConstraintId other && Equals(other);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value;
        public static bool operator ==(ShipConstraintId a, ShipConstraintId b) => a.Equals(b);
        public static bool operator !=(ShipConstraintId a, ShipConstraintId b) => !a.Equals(b);
    }

    [Serializable]
    public struct ShipRelationId : IEquatable<ShipRelationId>
    {
        [SerializeField] private string value;
        public string Value => value ?? string.Empty;
        public bool IsValid => !string.IsNullOrWhiteSpace(value);
        public ShipRelationId(string value) { this.value = ShipFeatureId.Validate(value, nameof(value)); }
        public static ShipRelationId New() => new ShipRelationId(ShipStableId.New("relation"));
        public bool Equals(ShipRelationId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is ShipRelationId other && Equals(other);
        public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        public override string ToString() => Value;
        public static bool operator ==(ShipRelationId a, ShipRelationId b) => a.Equals(b);
        public static bool operator !=(ShipRelationId a, ShipRelationId b) => !a.Equals(b);
    }
}
