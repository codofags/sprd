using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// Shared geometry-level mirror invariant used by Unity EditMode and Headless.
    /// It compares unique spatial positions, not raw vertex multiplicity, because
    /// topology/render meshes may duplicate positions at seams and hard edges.
    /// </summary>
    public static class SkeletonMirrorSymmetryAudit
    {
        private struct PositionKey : IEquatable<PositionKey>
        {
            public readonly long X;
            public readonly long Y;
            public readonly long Z;

            public PositionKey(long x, long y, long z) { X = x; Y = y; Z = z; }
            public bool Equals(PositionKey other) { return X == other.X && Y == other.Y && Z == other.Z; }
            public override bool Equals(object obj) { return obj is PositionKey && Equals((PositionKey)obj); }
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = X.GetHashCode();
                    hash = (hash * 397) ^ Y.GetHashCode();
                    return (hash * 397) ^ Z.GetHashCode();
                }
            }
        }

        /// <summary>Counts unique source positions whose X-reflection is absent from target.</summary>
        public static int CountUnmatchedUniqueReflections(
            HalfEdgeMesh source, HalfEdgeMesh target, float tolerance, out KernelVector3 firstMissing)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (target == null) throw new ArgumentNullException(nameof(target));
            ValidateTolerance(tolerance);
            var sourcePositions = new List<KernelVector3>(source.VertexCount);
            var targetPositions = new List<KernelVector3>(target.VertexCount);
            for (int i = 0; i < source.VertexCount; i++)
                sourcePositions.Add(source.GetVertex(i).Position);
            for (int i = 0; i < target.VertexCount; i++)
                targetPositions.Add(target.GetVertex(i).Position);
            return CountUnmatchedUniqueReflections(sourcePositions, targetPositions, tolerance, out firstMissing);
        }

        /// <summary>Same matcher for other engine-independent position streams.</summary>
        public static int CountUnmatchedUniqueReflections(
            IList<KernelVector3> source, IList<KernelVector3> target, float tolerance, out KernelVector3 firstMissing)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (target == null) throw new ArgumentNullException(nameof(target));
            ValidateTolerance(tolerance);

            // Keep every target sample in the lookup. Deduplicating target coordinates before
            // matching can discard the only point inside tolerance because proximity is not
            // transitive (A~B and B~C does not imply A~C).
            Dictionary<PositionKey, List<KernelVector3>> targetBuckets = BuildBuckets(target, tolerance, nameof(target));
            var unmatchedBuckets = new Dictionary<PositionKey, List<KernelVector3>>();
            firstMissing = KernelVector3.Zero;
            int unmatchedUnique = 0;
            double toleranceSquared = (double)tolerance * tolerance;

            for (int i = 0; i < source.Count; i++)
            {
                KernelVector3 position = source[i];
                if (!position.IsFinite)
                    throw new ArgumentException("Mirror audit received a non-finite source position at index " + i + ".", nameof(source));

                var reflected = new KernelVector3(-position.X, position.Y, position.Z);
                if (ContainsWithin(targetBuckets, reflected, tolerance, toleranceSquared))
                    continue;

                // Duplicate source vertices (for example UV seams and hard-normal splits)
                // contribute one unmatched spatial position, not one failure per vertex.
                if (ContainsWithin(unmatchedBuckets, reflected, tolerance, toleranceSquared))
                    continue;

                PositionKey missingKey = MakeKey(reflected, tolerance);
                if (!unmatchedBuckets.TryGetValue(missingKey, out List<KernelVector3> missingBucket))
                {
                    missingBucket = new List<KernelVector3>();
                    unmatchedBuckets.Add(missingKey, missingBucket);
                }
                missingBucket.Add(reflected);
                unmatchedUnique++;
                if (unmatchedUnique == 1) firstMissing = reflected;
            }
            return unmatchedUnique;
        }

        private static Dictionary<PositionKey, List<KernelVector3>> BuildBuckets(
            IList<KernelVector3> positions, float tolerance, string parameterName)
        {
            var buckets = new Dictionary<PositionKey, List<KernelVector3>>();
            for (int i = 0; i < positions.Count; i++)
            {
                KernelVector3 position = positions[i];
                if (!position.IsFinite)
                    throw new ArgumentException("Mirror audit received a non-finite position at index " + i + ".", parameterName);
                PositionKey key = MakeKey(position, tolerance);
                if (!buckets.TryGetValue(key, out List<KernelVector3> bucket))
                {
                    bucket = new List<KernelVector3>();
                    buckets.Add(key, bucket);
                }
                bucket.Add(position);
            }
            return buckets;
        }

        private static bool ContainsWithin(
            Dictionary<PositionKey, List<KernelVector3>> buckets,
            KernelVector3 position, float tolerance, double toleranceSquared)
        {
            PositionKey center = MakeKey(position, tolerance);
            for (long dx = -1; dx <= 1; dx++)
            for (long dy = -1; dy <= 1; dy++)
            for (long dz = -1; dz <= 1; dz++)
            {
                var key = new PositionKey(center.X + dx, center.Y + dy, center.Z + dz);
                if (!buckets.TryGetValue(key, out List<KernelVector3> candidates)) continue;
                for (int i = 0; i < candidates.Count; i++)
                    if (DistanceSquared(candidates[i], position) <= toleranceSquared) return true;
            }
            return false;
        }

        private static PositionKey MakeKey(KernelVector3 p, float tolerance)
        {
            return new PositionKey(Quantize(p.X, tolerance), Quantize(p.Y, tolerance), Quantize(p.Z, tolerance));
        }

        private static long Quantize(float value, float tolerance)
        {
            double scaled = Math.Round((double)value / tolerance, MidpointRounding.AwayFromZero);
            if (double.IsNaN(scaled) || double.IsInfinity(scaled) ||
                scaled < long.MinValue + 2d || scaled > long.MaxValue - 2d)
                throw new ArgumentOutOfRangeException(nameof(value), "Position is outside the mirror audit quantization range.");
            return (long)scaled;
        }

        private static double DistanceSquared(KernelVector3 a, KernelVector3 b)
        {
            double dx = (double)a.X - b.X;
            double dy = (double)a.Y - b.Y;
            double dz = (double)a.Z - b.Z;
            return dx * dx + dy * dy + dz * dz;
        }

        private static void ValidateTolerance(float tolerance)
        {
            if (float.IsNaN(tolerance) || float.IsInfinity(tolerance) || tolerance <= 0f)
                throw new ArgumentOutOfRangeException(nameof(tolerance), "Mirror tolerance must be finite and positive.");
        }
    }
}
