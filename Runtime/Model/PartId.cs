using System;
using System.Globalization;

namespace Ship.Model
{
    /// <summary>A stable, value-based 128-bit identifier. It has no Unity or runtime-instance identity.</summary>
    public readonly struct PartId : IEquatable<PartId>, IComparable<PartId>
    {
        public readonly ulong Hi;
        public readonly ulong Lo;

        public PartId(ulong hi, ulong lo)
        {
            if (hi == 0UL && lo == 0UL) throw new ArgumentException("PartId cannot be zero.");
            Hi = hi;
            Lo = lo;
        }

        public bool IsValid => Hi != 0UL || Lo != 0UL;

        public static PartId Parse(string value)
        {
            if (!TryParse(value, out PartId result))
                throw new FormatException("PartId must contain exactly 32 hexadecimal characters.");
            return result;
        }

        public static bool TryParse(string value, out PartId result)
        {
            result = default(PartId);
            if (string.IsNullOrEmpty(value)) return false;
            string text = value.Replace("-", string.Empty);
            if (text.Length != 32) return false;
            if (!ulong.TryParse(text.Substring(0, 16), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong hi)) return false;
            if (!ulong.TryParse(text.Substring(16, 16), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong lo)) return false;
            if (hi == 0UL && lo == 0UL) return false;
            result = new PartId(hi, lo);
            return true;
        }

        public int CompareTo(PartId other)
        {
            int hi = Hi.CompareTo(other.Hi);
            return hi != 0 ? hi : Lo.CompareTo(other.Lo);
        }

        public bool Equals(PartId other) => Hi == other.Hi && Lo == other.Lo;
        public override bool Equals(object obj) => obj is PartId other && Equals(other);
        public override int GetHashCode()
        {
            unchecked { return (Hi.GetHashCode() * 397) ^ Lo.GetHashCode(); }
        }
        public override string ToString() => Hi.ToString("x16", CultureInfo.InvariantCulture) + Lo.ToString("x16", CultureInfo.InvariantCulture);
        public static bool operator ==(PartId left, PartId right) => left.Equals(right);
        public static bool operator !=(PartId left, PartId right) => !left.Equals(right);
    }
}
