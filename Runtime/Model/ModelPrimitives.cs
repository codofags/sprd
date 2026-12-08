using System;
using System.Globalization;

namespace Ship.Model
{
    public enum PartKind { Hull = 0, Module = 1, DetailOp = 2, Paint = 3 }
    public enum PartOrigin { Auto = 0, User = 1 }
    public enum SymmetryRole { Source = 0, Virtual = 1 }
    public enum AttachmentMode { None = 0, OnSpine = 1, OnSurface = 2, OnSocket = 3 }
    public enum Alignment { ToNormal = 0, ToSpineTangent = 1, KeepWorldUp = 2 }
    public enum SymmetryKind { Mirror = 0, Radial = 1 }

    /// <summary>Double precision vector owned by Ship.Model; intentionally independent of engine math libraries.</summary>
    public readonly struct Vector3d : IEquatable<Vector3d>
    {
        public readonly double X, Y, Z;
        public Vector3d(double x, double y, double z) { X = x; Y = y; Z = z; }
        public bool Equals(Vector3d other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is Vector3d other && Equals(other);
        public override int GetHashCode() { unchecked { return ((X.GetHashCode() * 397) ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode(); } }
    }

    public readonly struct Quaterniond : IEquatable<Quaterniond>
    {
        public readonly double X, Y, Z, W;
        public Quaterniond(double x, double y, double z, double w) { X = x; Y = y; Z = z; W = w; }
        public static Quaterniond Identity => new Quaterniond(0d, 0d, 0d, 1d);
        public bool Equals(Quaterniond other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z) && W.Equals(other.W);
        public override bool Equals(object obj) => obj is Quaterniond other && Equals(other);
        public override int GetHashCode() { unchecked { return (((X.GetHashCode() * 397) ^ Y.GetHashCode()) * 397 ^ Z.GetHashCode()) * 397 ^ W.GetHashCode(); } }
    }

    public readonly struct Transform3d : IEquatable<Transform3d>
    {
        public readonly Vector3d Position;
        public readonly Quaterniond Rotation;
        public readonly Vector3d Scale;
        public Transform3d(Vector3d position, Quaterniond rotation, Vector3d scale)
        { Position = position; Rotation = rotation; Scale = scale; }
        public static Transform3d Identity => new Transform3d(new Vector3d(0, 0, 0), Quaterniond.Identity, new Vector3d(1, 1, 1));
        public bool Equals(Transform3d other) => Position.Equals(other.Position) && Rotation.Equals(other.Rotation) && Scale.Equals(other.Scale);
        public override bool Equals(object obj) => obj is Transform3d other && Equals(other);
        public override int GetHashCode() { unchecked { return ((Position.GetHashCode() * 397) ^ Rotation.GetHashCode()) * 397 ^ Scale.GetHashCode(); } }
    }

    /// <summary>Named part-local mounting frame. +Z points outward from the owning part.</summary>
    public readonly struct SocketFrame3d : IEquatable<SocketFrame3d>
    {
        public readonly Vector3d Position;
        public readonly Quaterniond Rotation;
        public SocketFrame3d(Vector3d position, Quaterniond rotation)
        { Position = position; Rotation = rotation; }
        public bool Equals(SocketFrame3d other) => Position.Equals(other.Position) && Rotation.Equals(other.Rotation);
        public override bool Equals(object obj) => obj is SocketFrame3d other && Equals(other);
        public override int GetHashCode() => (Position.GetHashCode() * 397) ^ Rotation.GetHashCode();
    }

    public readonly struct Attachment : IEquatable<Attachment>
    {
        public readonly AttachmentMode Mode;
        public readonly double T;
        public readonly double AngleRad;
        public readonly double RadialOffset;
        public readonly string FaceTag;
        public readonly double U, V, NormalOffset;
        public readonly string SocketName;
        public readonly Alignment Alignment;

        public Attachment(AttachmentMode mode, double t = 0d, double angleRad = 0d, double radialOffset = 0d,
            string faceTag = null, double u = 0d, double v = 0d, double normalOffset = 0d,
            string socketName = null, Alignment alignment = Alignment.ToNormal)
        {
            Mode = mode; T = t; AngleRad = angleRad; RadialOffset = radialOffset;
            FaceTag = faceTag; U = u; V = v; NormalOffset = normalOffset;
            SocketName = socketName; Alignment = alignment;
        }
        public bool Equals(Attachment other) => Mode == other.Mode && T.Equals(other.T) && AngleRad.Equals(other.AngleRad) &&
            RadialOffset.Equals(other.RadialOffset) && string.Equals(FaceTag, other.FaceTag, StringComparison.Ordinal) &&
            U.Equals(other.U) && V.Equals(other.V) && NormalOffset.Equals(other.NormalOffset) &&
            string.Equals(SocketName, other.SocketName, StringComparison.Ordinal) && Alignment == other.Alignment;
        public override bool Equals(object obj) => obj is Attachment other && Equals(other);
        public override int GetHashCode() => Mode.GetHashCode() ^ T.GetHashCode() ^ AngleRad.GetHashCode() ^ RadialOffset.GetHashCode();
        public static Attachment None => new Attachment(AttachmentMode.None);
    }

    public readonly struct SymmetryGroupId : IEquatable<SymmetryGroupId>, IComparable<SymmetryGroupId>
    {
        public readonly ulong Hi, Lo;
        public SymmetryGroupId(ulong hi, ulong lo)
        { if (hi == 0UL && lo == 0UL) throw new ArgumentException("SymmetryGroupId cannot be zero."); Hi = hi; Lo = lo; }
        public bool Equals(SymmetryGroupId other) => Hi == other.Hi && Lo == other.Lo;
        public override bool Equals(object obj) => obj is SymmetryGroupId other && Equals(other);
        public override int GetHashCode() { unchecked { return (Hi.GetHashCode() * 397) ^ Lo.GetHashCode(); } }
        public int CompareTo(SymmetryGroupId other) { int h = Hi.CompareTo(other.Hi); return h != 0 ? h : Lo.CompareTo(other.Lo); }
        public override string ToString() => Hi.ToString("x16", CultureInfo.InvariantCulture) + Lo.ToString("x16", CultureInfo.InvariantCulture);
        public static bool operator ==(SymmetryGroupId a, SymmetryGroupId b) => a.Equals(b);
        public static bool operator !=(SymmetryGroupId a, SymmetryGroupId b) => !a.Equals(b);
    }
}
