using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SporeShipCreator
{
    public enum CurveInterpolationMode { Linear = 0, SmoothStep = 1 }

    public readonly struct ScalarCurveKey
    {
        public readonly float Time;
        public readonly float Value;
        public ScalarCurveKey(float time, float value) { Time = time; Value = value; }
    }

    public readonly struct Float2CurveKey
    {
        public readonly float Time;
        public readonly float2 Value;
        public Float2CurveKey(float time, float2 value) { Time = time; Value = value; }
    }

    /// <summary>Immutable engine-independent scalar curve with deterministic interpolation.</summary>
    public sealed class ScalarCurve
    {
        private readonly ScalarCurveKey[] keys;
        public int Count => keys.Length;

        public ScalarCurve(IList<ScalarCurveKey> source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.Count < 1 || source.Count > 4096) throw new ArgumentException("Curve requires 1..4096 keys.", nameof(source));
            keys = new ScalarCurveKey[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                ScalarCurveKey key = source[i];
                if (!MathFinite.IsFinite(key.Time) || !MathFinite.IsFinite(key.Value) || key.Time < 0f || key.Time > 1f)
                    throw new ArgumentException("Curve key " + i + " is not finite or has time outside [0,1].", nameof(source));
                if (i > 0 && key.Time <= keys[i - 1].Time)
                    throw new ArgumentException("Curve key times must be strictly increasing.", nameof(source));
                keys[i] = key;
            }
        }

        public ulong ComputeStableHash()
        {
            ulong hash = StableHash64.Add(StableHash64.Begin, "scalar-curve.v1");
            hash = StableHash64.Add(hash, keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                hash = StableHash64.Add(hash, keys[i].Time);
                hash = StableHash64.Add(hash, keys[i].Value);
            }
            return hash;
        }

        public float Evaluate(float time, CurveInterpolationMode mode = CurveInterpolationMode.Linear)
        {
            float t = CatmullRomSpline.ClampParameter(time);
            if (keys.Length == 1 || t <= keys[0].Time) return keys[0].Value;
            if (t >= keys[keys.Length - 1].Time) return keys[keys.Length - 1].Value;
            int upper = FindUpperKey(t);
            ScalarCurveKey a = keys[upper - 1];
            ScalarCurveKey b = keys[upper];
            float alpha = (t - a.Time) / (b.Time - a.Time);
            if (mode == CurveInterpolationMode.SmoothStep) alpha = alpha * alpha * (3f - 2f * alpha);
            return math.lerp(a.Value, b.Value, alpha);
        }

        private int FindUpperKey(float time)
        {
            int low = 1, high = keys.Length - 1;
            while (low < high)
            {
                int mid = low + ((high - low) >> 1);
                if (keys[mid].Time < time) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        public ScalarCurveKey[] CopyKeys() => (ScalarCurveKey[])keys.Clone();
    }

    /// <summary>Immutable 2D curve suitable for hull scale (sx, sy) along normalized spine distance.</summary>
    public sealed class Float2Curve
    {
        private readonly Float2CurveKey[] keys;
        public int Count => keys.Length;

        public Float2Curve(IList<Float2CurveKey> source, bool requirePositiveValues = true)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (source.Count < 1 || source.Count > 4096) throw new ArgumentException("Curve requires 1..4096 keys.", nameof(source));
            keys = new Float2CurveKey[source.Count];
            for (int i = 0; i < source.Count; i++)
            {
                Float2CurveKey key = source[i];
                if (!MathFinite.IsFinite(key.Time) || !MathFinite.IsFinite(key.Value) || key.Time < 0f || key.Time > 1f)
                    throw new ArgumentException("Curve key " + i + " is not finite or has time outside [0,1].", nameof(source));
                if (requirePositiveValues && (key.Value.x <= 0f || key.Value.y <= 0f))
                    throw new ArgumentException("Scale curve values must be positive.", nameof(source));
                if (i > 0 && key.Time <= keys[i - 1].Time)
                    throw new ArgumentException("Curve key times must be strictly increasing.", nameof(source));
                keys[i] = key;
            }
        }

        public ulong ComputeStableHash()
        {
            ulong hash = StableHash64.Add(StableHash64.Begin, "float2-curve.v1");
            hash = StableHash64.Add(hash, keys.Length);
            for (int i = 0; i < keys.Length; i++)
            {
                hash = StableHash64.Add(hash, keys[i].Time);
                hash = StableHash64.Add(hash, keys[i].Value);
            }
            return hash;
        }

        public float2 Evaluate(float time, CurveInterpolationMode mode = CurveInterpolationMode.Linear)
        {
            float t = CatmullRomSpline.ClampParameter(time);
            if (keys.Length == 1 || t <= keys[0].Time) return keys[0].Value;
            if (t >= keys[keys.Length - 1].Time) return keys[keys.Length - 1].Value;
            int upper = FindUpperKey(t);
            Float2CurveKey a = keys[upper - 1];
            Float2CurveKey b = keys[upper];
            float alpha = (t - a.Time) / (b.Time - a.Time);
            if (mode == CurveInterpolationMode.SmoothStep) alpha = alpha * alpha * (3f - 2f * alpha);
            return math.lerp(a.Value, b.Value, alpha);
        }

        private int FindUpperKey(float time)
        {
            int low = 1, high = keys.Length - 1;
            while (low < high)
            {
                int mid = low + ((high - low) >> 1);
                if (keys[mid].Time < time) low = mid + 1;
                else high = mid;
            }
            return low;
        }

        public Float2CurveKey[] CopyKeys() => (Float2CurveKey[])keys.Clone();
    }
}
