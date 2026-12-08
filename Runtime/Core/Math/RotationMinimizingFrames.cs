using System;
using Unity.Mathematics;

namespace SporeShipCreator
{
    /// <summary>
    /// Right-handed local frame along a path: Right x Up = Tangent (+Z forward).
    /// </summary>
    public readonly struct RotationMinimizingFrame
    {
        public readonly float3 Position;
        public readonly float3 Tangent;
        public readonly float3 Right;
        public readonly float3 Up;
        public readonly float Parameter;
        public readonly float Distance;
        public readonly float NormalizedDistance;

        public RotationMinimizingFrame(float3 position, float3 tangent, float3 right, float3 up,
            float parameter, float distance, float normalizedDistance)
        {
            Position = position;
            Tangent = tangent;
            Right = right;
            Up = up;
            Parameter = parameter;
            Distance = distance;
            NormalizedDistance = normalizedDistance;
        }

        public RotationMinimizingFrame WithTwist(float radians)
        {
            if (!MathFinite.IsFinite(radians)) throw new ArgumentOutOfRangeException(nameof(radians));
            float c = math.cos(radians);
            float s = math.sin(radians);
            float3 right = Right * c + Up * s;
            float3 up = Up * c - Right * s;
            return new RotationMinimizingFrame(Position, Tangent, right, up, Parameter, Distance, NormalizedDistance);
        }
    }

    /// <summary>
    /// Rotation-minimizing frames computed with the double-reflection method.
    /// Unlike Frenet frames this remains well-defined on straight spans and inflection points.
    /// </summary>
    public static class RotationMinimizingFrames
    {
        public static RotationMinimizingFrame[] Build(CatmullRomSpline spline, int sampleCount,
            float3 initialUp, ScalarCurve twistCurve = null, int arcSamplesPerSegment = 48)
        {
            if (spline == null) throw new ArgumentNullException(nameof(spline));
            if (sampleCount < 2 || sampleCount > 1_000_000) throw new ArgumentOutOfRangeException(nameof(sampleCount));
            if (!MathFinite.IsFinite(initialUp) || math.lengthsq(initialUp) <= 1e-12f)
                throw new ArgumentException("Initial up vector must be finite and non-zero.", nameof(initialUp));

            SplineSample[] samples = spline.SampleUniformArcLength(sampleCount, arcSamplesPerSegment);
            RotationMinimizingFrame[] frames = new RotationMinimizingFrame[sampleCount];
            float3 tangent0 = MathFinite.NormalizeSafe(samples[0].Tangent, new float3(0f, 0f, 1f));
            float3 projectedUp = initialUp - tangent0 * math.dot(initialUp, tangent0);
            if (math.lengthsq(projectedUp) <= 1e-10f)
            {
                float3 fallback = math.abs(tangent0.y) < 0.9f ? new float3(0f, 1f, 0f) : new float3(1f, 0f, 0f);
                projectedUp = fallback - tangent0 * math.dot(fallback, tangent0);
            }
            float3 up0 = MathFinite.NormalizeSafe(projectedUp, new float3(0f, 1f, 0f));
            float3 right0 = MathFinite.NormalizeSafe(math.cross(up0, tangent0), new float3(1f, 0f, 0f));
            up0 = MathFinite.NormalizeSafe(math.cross(tangent0, right0), up0);
            frames[0] = CreateFrame(samples[0], tangent0, right0, up0, twistCurve);
            float3 previousTangent = tangent0;
            float3 previousRight = right0;
            float3 previousUp = up0;

            for (int i = 1; i < sampleCount; i++)
            {
                float3 currentTangent = MathFinite.NormalizeSafe(samples[i].Tangent, previousTangent);
                float3 chord = samples[i].Position - samples[i - 1].Position;
                float chordLengthSq = math.lengthsq(chord);
                float3 rightTransported;

                if (chordLengthSq > 1e-12f)
                {
                    float3 reflectedTangent = previousTangent - chord * (2f * math.dot(chord, previousTangent) / chordLengthSq);
                    float3 reflectedRight = previousRight - chord * (2f * math.dot(chord, previousRight) / chordLengthSq);
                    float3 secondReflectionAxis = currentTangent - reflectedTangent;
                    float secondLengthSq = math.lengthsq(secondReflectionAxis);
                    rightTransported = secondLengthSq > 1e-12f
                        ? reflectedRight - secondReflectionAxis * (2f * math.dot(secondReflectionAxis, reflectedRight) / secondLengthSq)
                        : reflectedRight;
                }
                else
                {
                    // Degenerate sampled chord: preserve the previous orientation and reproject.
                    rightTransported = previousRight;
                }

                rightTransported -= currentTangent * math.dot(rightTransported, currentTangent);
                float3 fallbackRight = MathFinite.NormalizeSafe(math.cross(previousUp, currentTangent), previousRight);
                float3 right = MathFinite.NormalizeSafe(rightTransported, fallbackRight);
                float3 up = MathFinite.NormalizeSafe(math.cross(currentTangent, right), previousUp);
                right = MathFinite.NormalizeSafe(math.cross(up, currentTangent), right);
                frames[i] = CreateFrame(samples[i], currentTangent, right, up, twistCurve);
                previousTangent = currentTangent;
                previousRight = right;
                previousUp = up;
            }
            return frames;
        }

        private static RotationMinimizingFrame CreateFrame(SplineSample sample, float3 tangent,
            float3 right, float3 up, ScalarCurve twistCurve)
        {
            RotationMinimizingFrame frame = new RotationMinimizingFrame(sample.Position, tangent, right, up,
                sample.Parameter, sample.Distance, sample.NormalizedDistance);
            return twistCurve == null ? frame : frame.WithTwist(twistCurve.Evaluate(sample.NormalizedDistance));
        }
    }
}
