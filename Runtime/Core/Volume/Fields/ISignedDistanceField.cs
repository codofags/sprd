using System;

namespace SporeShipCreator
{
    public interface ISignedDistanceField
    {
        float Sample(KernelVector3 point);
        KernelVector3 EstimateGradient(KernelVector3 point, float epsilon = 0.001f);
        KernelBounds3 GetBounds();
    }

    public abstract class SignedDistanceField : ISignedDistanceField
    {
        public abstract float Sample(KernelVector3 point);
        public abstract KernelBounds3 GetBounds();

        public KernelVector3 EstimateGradient(KernelVector3 point, float epsilon = 0.001f)
        {
            if (!point.IsFinite) throw new ArgumentException("SDF sample point must be finite.", nameof(point));
            if (!IsFinite(epsilon) || epsilon <= 0f) throw new ArgumentOutOfRangeException(nameof(epsilon));
            KernelVector3 dx = new KernelVector3(epsilon, 0f, 0f);
            KernelVector3 dy = new KernelVector3(0f, epsilon, 0f);
            KernelVector3 dz = new KernelVector3(0f, 0f, epsilon);
            KernelVector3 gradient = new KernelVector3(
                Sample(point + dx) - Sample(point - dx),
                Sample(point + dy) - Sample(point - dy),
                Sample(point + dz) - Sample(point - dz));
            return (gradient / (2f * epsilon)).Normalized;
        }

        protected static void ValidatePoint(KernelVector3 point)
        {
            if (!point.IsFinite) throw new ArgumentException("SDF sample point must be finite.", nameof(point));
        }
        protected static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
