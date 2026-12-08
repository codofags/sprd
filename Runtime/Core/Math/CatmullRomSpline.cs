using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SporeShipCreator
{
    /// <summary>
    /// Immutable uniform cubic Catmull-Rom path. The public parameter is normalized to [0,1].
    /// Endpoint tangents are one-sided so a two-point spline evaluates to a straight line.
    /// </summary>
    public sealed class CatmullRomSpline
    {
        private readonly float3[] controlPoints;
        private readonly float tension;

        public int ControlPointCount => controlPoints.Length;
        public int SegmentCount => controlPoints.Length - 1;
        public float Tension => tension;
        public IReadOnlyList<float3> ControlPoints => Array.AsReadOnly(controlPoints);

        public CatmullRomSpline(IList<float3> points, float tangentScale = 0.5f)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            if (points.Count < 2) throw new ArgumentException("A spline requires at least two control points.", nameof(points));
            if (points.Count > 4096) throw new ArgumentException("A spline cannot contain more than 4096 control points.", nameof(points));
            if (!MathFinite.IsFinite(tangentScale) || tangentScale <= 0f || tangentScale > 2f)
                throw new ArgumentOutOfRangeException(nameof(tangentScale), "Tangent scale must be finite and in (0, 2].");

            controlPoints = new float3[points.Count];
            for (int i = 0; i < points.Count; i++)
            {
                if (!MathFinite.IsFinite(points[i]))
                    throw new ArgumentException("Control point " + i + " contains NaN or Infinity.", nameof(points));
                controlPoints[i] = points[i];
            }
            tension = tangentScale;
            ValidateNonDegenerate();
        }

        public ulong ComputeStableHash()
        {
            ulong hash = StableHash64.Add(StableHash64.Begin, "catmull-rom.uniform.v1");
            hash = StableHash64.Add(hash, tension);
            hash = StableHash64.Add(hash, controlPoints.Length);
            for (int i = 0; i < controlPoints.Length; i++) hash = StableHash64.Add(hash, controlPoints[i]);
            return hash;
        }

        public float3 Evaluate(float normalizedParameter)
        {
            float t = ClampParameter(normalizedParameter);
            float scaled = t * SegmentCount;
            int segment = math.min((int)math.floor(scaled), SegmentCount - 1);
            float u = t >= 1f ? 1f : scaled - segment;
            return EvaluateSegment(segment, u);
        }

        /// <summary>Derivative with respect to normalized global parameter, not local segment u.</summary>
        public float3 EvaluateDerivative(float normalizedParameter)
        {
            float t = ClampParameter(normalizedParameter);
            float scaled = t * SegmentCount;
            int segment = math.min((int)math.floor(scaled), SegmentCount - 1);
            float u = t >= 1f ? 1f : scaled - segment;
            return EvaluateSegmentDerivative(segment, u) * SegmentCount;
        }

        public SplineArcLengthTable BuildArcLengthTable(int samplesPerSegment = 32)
        {
            if (samplesPerSegment < 2 || samplesPerSegment > 4096)
                throw new ArgumentOutOfRangeException(nameof(samplesPerSegment));

            int sampleCount = checked(SegmentCount * samplesPerSegment + 1);
            float[] parameters = new float[sampleCount];
            float[] distances = new float[sampleCount];
            float3 previous = Evaluate(0f);
            double total = 0d;
            parameters[0] = 0f;
            distances[0] = 0f;

            for (int i = 1; i < sampleCount; i++)
            {
                float parameter = i == sampleCount - 1 ? 1f : i / (float)(sampleCount - 1);
                float3 current = Evaluate(parameter);
                float3 delta = current - previous;
                float step = math.sqrt(math.max(0f, math.lengthsq(delta)));
                if (!MathFinite.IsFinite(step)) throw new InvalidOperationException("Spline arc-length table contains a non-finite segment.");
                total += step;
                if (total > float.MaxValue) throw new InvalidOperationException("Spline arc length exceeds the supported float range.");
                parameters[i] = parameter;
                distances[i] = (float)total;
                previous = current;
            }

            if (total <= 1e-7d) throw new InvalidOperationException("Spline has no measurable arc length.");
            return new SplineArcLengthTable(parameters, distances, (float)total);
        }

        public SplineSample[] SampleUniformArcLength(int sampleCount, int samplesPerSegment = 32)
        {
            if (sampleCount < 2 || sampleCount > 1_000_000) throw new ArgumentOutOfRangeException(nameof(sampleCount));
            SplineArcLengthTable table = BuildArcLengthTable(samplesPerSegment);
            SplineSample[] samples = new SplineSample[sampleCount];
            for (int i = 0; i < sampleCount; i++)
            {
                float normalizedDistance = i / (float)(sampleCount - 1);
                samples[i] = table.Sample(this, normalizedDistance);
            }
            return samples;
        }

        internal float3 EvaluateSegment(int segment, float u)
        {
            GetSegmentPoints(segment, out float3 p0, out float3 p1, out float3 p2, out float3 p3);
            GetTangents(segment, p0, p1, p2, p3, out float3 m1, out float3 m2);
            float u2 = u * u;
            float u3 = u2 * u;
            float h00 = 2f * u3 - 3f * u2 + 1f;
            float h10 = u3 - 2f * u2 + u;
            float h01 = -2f * u3 + 3f * u2;
            float h11 = u3 - u2;
            return h00 * p1 + h10 * m1 + h01 * p2 + h11 * m2;
        }

        internal float3 EvaluateSegmentDerivative(int segment, float u)
        {
            GetSegmentPoints(segment, out float3 p0, out float3 p1, out float3 p2, out float3 p3);
            GetTangents(segment, p0, p1, p2, p3, out float3 m1, out float3 m2);
            float u2 = u * u;
            float h00 = 6f * u2 - 6f * u;
            float h10 = 3f * u2 - 4f * u + 1f;
            float h01 = -6f * u2 + 6f * u;
            float h11 = 3f * u2 - 2f * u;
            return h00 * p1 + h10 * m1 + h01 * p2 + h11 * m2;
        }

        private void GetSegmentPoints(int segment, out float3 p0, out float3 p1, out float3 p2, out float3 p3)
        {
            p1 = controlPoints[segment];
            p2 = controlPoints[segment + 1];
            p0 = controlPoints[math.max(0, segment - 1)];
            p3 = controlPoints[math.min(controlPoints.Length - 1, segment + 2)];
        }

        private void GetTangents(int segment, float3 p0, float3 p1, float3 p2, float3 p3,
            out float3 m1, out float3 m2)
        {
            m1 = segment == 0 ? (p2 - p1) : (p2 - p0) * tension;
            m2 = segment == SegmentCount - 1 ? (p2 - p1) : (p3 - p1) * tension;
        }

        private void ValidateNonDegenerate()
        {
            bool hasLength = false;
            for (int i = 1; i < controlPoints.Length; i++)
                if (math.lengthsq(controlPoints[i] - controlPoints[i - 1]) > 1e-14f) { hasLength = true; break; }
            if (!hasLength) throw new ArgumentException("All spline control points occupy the same position.");
        }

        /// <summary>
        /// Validates and clamps a normalized spline parameter to [0, 1].
        /// Public so geometry assemblies can apply the exact same parameter contract.
        /// </summary>
        public static float ClampParameter(float t)
        {
            if (!MathFinite.IsFinite(t)) throw new ArgumentOutOfRangeException(nameof(t), "Spline parameter must be finite.");
            return math.clamp(t, 0f, 1f);
        }
    }

    public readonly struct SplineSample
    {
        public readonly float3 Position;
        public readonly float3 Tangent;
        public readonly float Parameter;
        public readonly float Distance;
        public readonly float NormalizedDistance;

        public SplineSample(float3 position, float3 tangent, float parameter, float distance, float normalizedDistance)
        {
            Position = position;
            Tangent = tangent;
            Parameter = parameter;
            Distance = distance;
            NormalizedDistance = normalizedDistance;
        }
    }

    /// <summary>Monotonic lookup table that maps normalized distance to spline parameter.</summary>
    public sealed class SplineArcLengthTable
    {
        private readonly float[] parameters;
        private readonly float[] distances;
        public float TotalLength { get; }
        public int SampleCount => parameters.Length;

        internal SplineArcLengthTable(float[] parameters, float[] distances, float totalLength)
        {
            this.parameters = (float[])parameters.Clone();
            this.distances = (float[])distances.Clone();
            TotalLength = totalLength;
        }

        public float ParameterAtNormalizedDistance(float normalizedDistance)
        {
            float d = math.clamp(CatmullRomSpline.ClampParameter(normalizedDistance), 0f, 1f) * TotalLength;
            return ParameterAtDistance(d);
        }

        public float ParameterAtDistance(float distance)
        {
            if (!MathFinite.IsFinite(distance)) throw new ArgumentOutOfRangeException(nameof(distance));
            float d = math.clamp(distance, 0f, TotalLength);
            int low = 0;
            int high = distances.Length - 1;
            while (low + 1 < high)
            {
                int mid = low + ((high - low) >> 1);
                if (distances[mid] < d) low = mid;
                else high = mid;
            }
            float span = distances[high] - distances[low];
            if (span <= 1e-8f) return parameters[high];
            float alpha = (d - distances[low]) / span;
            return math.lerp(parameters[low], parameters[high], alpha);
        }

        public SplineSample Sample(CatmullRomSpline spline, float normalizedDistance)
        {
            if (spline == null) throw new ArgumentNullException(nameof(spline));
            float u = math.clamp(CatmullRomSpline.ClampParameter(normalizedDistance), 0f, 1f);
            float distance = u * TotalLength;
            float parameter = ParameterAtDistance(distance);
            float3 tangent = spline.EvaluateDerivative(parameter);
            if (math.lengthsq(tangent) <= 1e-12f)
            {
                float beforeT = math.max(0f, parameter - 1e-4f);
                float afterT = math.min(1f, parameter + 1e-4f);
                tangent = spline.Evaluate(afterT) - spline.Evaluate(beforeT);
            }
            tangent = MathFinite.NormalizeSafe(tangent, new float3(0f, 0f, 1f));
            return new SplineSample(spline.Evaluate(parameter), tangent, parameter, distance, u);
        }

        public float[] CopyParameters() => (float[])parameters.Clone();
        public float[] CopyDistances() => (float[])distances.Clone();
    }
}
