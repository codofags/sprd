using System;
using UnityEngine;

namespace SporeShipCreator
{
    public sealed class BulkheadMatchResult
    {
        public float MaximumDeviation { get; private set; }
        public float MeanDeviation { get; private set; }
        public bool ReversedPointOrder { get; private set; }
        public bool ReflectedX { get; private set; }
        public int CyclicOffset { get; private set; }

        internal BulkheadMatchResult(float maximumDeviation, float meanDeviation,
            bool reversedPointOrder, bool reflectedX, int cyclicOffset)
        {
            MaximumDeviation = maximumDeviation;
            MeanDeviation = meanDeviation;
            ReversedPointOrder = reversedPointOrder;
            ReflectedX = reflectedX;
            CyclicOffset = cyclicOffset;
        }
    }

    /// <summary>Compares mating profiles using a stable cyclic point correspondence.</summary>
    public static class BulkheadMatcher
    {
        public static bool TryMatch(BulkheadSpec host, BulkheadSpec child,
            out BulkheadMatchResult result, out string error)
        {
            return TryMatch(host, child, false, out result, out error);
        }

        /// <param name="reflectChildX">True when the child mount's local right axis is mirrored in host-frame space.</param>
        public static bool TryMatch(BulkheadSpec host, BulkheadSpec child, bool reflectChildX,
            out BulkheadMatchResult result, out string error)
        {
            result = null;
            error = string.Empty;
            if (host == null || child == null)
            {
                error = "Both sides of a bulkhead connection must provide a BulkheadSpec.";
                return false;
            }
            if (!string.Equals(host.ProfileId, child.ProfileId, StringComparison.Ordinal))
            {
                error = "Bulkhead profile IDs differ: '" + host.ProfileId + "' vs '" + child.ProfileId + "'.";
                return false;
            }
            if (host.ProfileVersion != child.ProfileVersion)
            {
                error = "Bulkhead profile versions differ.";
                return false;
            }
            if (host.CrossSection == null || child.CrossSection == null)
            {
                error = "Bulkhead profile geometry is not available. Recreate the runtime BulkheadSpec from its profile asset.";
                return false;
            }
            if (host.CrossSection.Count != child.CrossSection.Count)
            {
                error = "Bulkhead profiles have different vertex counts.";
                return false;
            }

            float tolerance = Mathf.Min(host.Tolerance, child.Tolerance);
            if (Mathf.Abs(host.FlangeDepth - child.FlangeDepth) > tolerance)
            {
                error = "Bulkhead flange depths differ by more than the connection tolerance.";
                return false;
            }

            int count = host.CrossSection.Count;
            float bestMaximum = float.PositiveInfinity;
            float bestMean = float.PositiveInfinity;
            bool bestReverse = false;
            int bestOffset = 0;
            for (int reverse = 0; reverse < 2; reverse++)
            {
                for (int offset = 0; offset < count; offset++)
                {
                    float maximum = 0f;
                    double sum = 0.0;
                    for (int i = 0; i < count; i++)
                    {
                        int childIndex = reverse == 0
                            ? (i + offset) % count
                            : (offset - i + count * 2) % count;
                        Vector2 hostPoint = host.CrossSection.Points[i];
                        Vector2 childPoint = child.CrossSection.Points[childIndex];
                        if (reflectChildX) childPoint.x = -childPoint.x;
                        float deviation = Vector2.Distance(hostPoint, childPoint);
                        maximum = Mathf.Max(maximum, deviation);
                        sum += deviation;
                    }
                    float mean = (float)(sum / count);
                    if (maximum < bestMaximum)
                    {
                        bestMaximum = maximum;
                        bestMean = mean;
                        bestReverse = reverse != 0;
                        bestOffset = offset;
                    }
                }
            }

            if (bestMaximum > tolerance)
            {
                error = "Bulkhead contour mismatch: maximum point deviation " + bestMaximum.ToString("0.######") +
                    " m exceeds tolerance " + tolerance.ToString("0.######") + " m.";
                return false;
            }

            result = new BulkheadMatchResult(bestMaximum, bestMean, bestReverse, reflectChildX, bestOffset);
            return true;
        }
    }
}
