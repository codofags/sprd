using System;

namespace SporeShipCreator
{
    public sealed class SphereSdf : SignedDistanceField
    {
        public KernelVector3 Center { get; private set; }
        public float Radius { get; private set; }
        public SphereSdf(KernelVector3 center, float radius)
        {
            if (!center.IsFinite) throw new ArgumentException("Sphere center must be finite.", nameof(center));
            if (!IsFinite(radius) || radius <= 0f) throw new ArgumentOutOfRangeException(nameof(radius));
            Center = center; Radius = radius;
        }
        public override float Sample(KernelVector3 point)
        {
            ValidatePoint(point);
            return (point - Center).Magnitude - Radius;
        }
        public override KernelBounds3 GetBounds()
        {
            KernelVector3 extents = new KernelVector3(Radius, Radius, Radius);
            return KernelBounds3.FromCenterExtents(Center, extents);
        }
    }

    /// <summary>Axis-aligned box SDF. Rotation can be represented by transforming the sample point in a later field node.</summary>
    public sealed class BoxSdf : SignedDistanceField
    {
        public KernelVector3 Center { get; private set; }
        public KernelVector3 HalfExtents { get; private set; }
        public BoxSdf(KernelVector3 center, KernelVector3 halfExtents)
        {
            if (!center.IsFinite) throw new ArgumentException("Box center must be finite.", nameof(center));
            if (!halfExtents.IsFinite || halfExtents.X <= 0f || halfExtents.Y <= 0f || halfExtents.Z <= 0f)
                throw new ArgumentOutOfRangeException(nameof(halfExtents));
            Center = center; HalfExtents = halfExtents;
        }
        public override float Sample(KernelVector3 point)
        {
            ValidatePoint(point);
            KernelVector3 q = KernelVector3.Abs(point - Center) - HalfExtents;
            KernelVector3 outside = KernelVector3.Max(q, KernelVector3.Zero);
            float outsideDistance = outside.Magnitude;
            float insideDistance = Math.Min(Math.Max(q.X, Math.Max(q.Y, q.Z)), 0f);
            return outsideDistance + insideDistance;
        }
        public override KernelBounds3 GetBounds() { return KernelBounds3.FromCenterExtents(Center, HalfExtents); }
    }

    public sealed class CapsuleSdf : SignedDistanceField
    {
        public KernelVector3 PointA { get; private set; }
        public KernelVector3 PointB { get; private set; }
        public float Radius { get; private set; }
        public CapsuleSdf(KernelVector3 pointA, KernelVector3 pointB, float radius)
        {
            if (!pointA.IsFinite || !pointB.IsFinite) throw new ArgumentException("Capsule endpoints must be finite.");
            if (!IsFinite(radius) || radius <= 0f) throw new ArgumentOutOfRangeException(nameof(radius));
            if ((pointB - pointA).SqrMagnitude <= 1e-20f) throw new ArgumentException("Capsule endpoints must not coincide.");
            PointA = pointA; PointB = pointB; Radius = radius;
        }
        public override float Sample(KernelVector3 point)
        {
            ValidatePoint(point);
            KernelVector3 pa = point - PointA;
            KernelVector3 ba = PointB - PointA;
            float h = Math.Max(0f, Math.Min(1f, KernelVector3.Dot(pa, ba) / ba.SqrMagnitude));
            return (pa - ba * h).Magnitude - Radius;
        }
        public override KernelBounds3 GetBounds()
        {
            KernelVector3 radius = new KernelVector3(Radius, Radius, Radius);
            return new KernelBounds3(KernelVector3.Min(PointA, PointB) - radius, KernelVector3.Max(PointA, PointB) + radius);
        }
    }
}
