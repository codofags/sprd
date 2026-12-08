using Unity.Mathematics;

namespace SporeShipCreator
{
    public static class MathFinite
    {
        public static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        public static bool IsFinite(float2 value) => IsFinite(value.x) && IsFinite(value.y);
        public static bool IsFinite(float3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        public static float3 NormalizeSafe(float3 value, float3 fallback)
        {
            float lengthSq = math.lengthsq(value);
            if (!IsFinite(lengthSq) || lengthSq <= 1e-20f) return fallback;
            return value * math.rsqrt(lengthSq);
        }
    }
}
