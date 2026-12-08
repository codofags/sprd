using System;

namespace SporeShipCreator
{
    /// <summary>Non-destructive field union: inside if either child field is inside.</summary>
    public sealed class SdfUnionField : SignedDistanceField
    {
        public ISignedDistanceField A { get; private set; }
        public ISignedDistanceField B { get; private set; }
        public SdfUnionField(ISignedDistanceField a, ISignedDistanceField b)
        { A = a ?? throw new ArgumentNullException(nameof(a)); B = b ?? throw new ArgumentNullException(nameof(b)); }
        public override float Sample(KernelVector3 point) { ValidatePoint(point); return Math.Min(A.Sample(point), B.Sample(point)); }
        public override KernelBounds3 GetBounds() { return KernelBounds3.Union(A.GetBounds(), B.GetBounds()); }
    }

    /// <summary>Non-destructive field difference: subtract B from A. Its conservative bounds remain A's bounds.</summary>
    public sealed class SdfDifferenceField : SignedDistanceField
    {
        public ISignedDistanceField A { get; private set; }
        public ISignedDistanceField B { get; private set; }
        public SdfDifferenceField(ISignedDistanceField a, ISignedDistanceField b)
        { A = a ?? throw new ArgumentNullException(nameof(a)); B = b ?? throw new ArgumentNullException(nameof(b)); }
        public override float Sample(KernelVector3 point) { ValidatePoint(point); return Math.Max(A.Sample(point), -B.Sample(point)); }
        public override KernelBounds3 GetBounds() { return A.GetBounds(); }
    }
}
