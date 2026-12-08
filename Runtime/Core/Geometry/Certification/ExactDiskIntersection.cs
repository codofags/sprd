using System;

namespace SporeShipCreator
{
    public enum ExactDiskIntersectionKind
    {
        Empty = 0,
        Point = 1,
        Area = 2,
        Coincident = 3,
        Unknown = 4
    }

    public sealed class ExactDiskIntersectionResult
    {
        public ExactDiskIntersectionKind Kind { get; private set; }
        public ExactRational CenterDistanceSquared { get; private set; }
        public ExactRational InnerRadiusDifferenceSquared { get; private set; }
        public ExactRational OuterRadiusSumSquared { get; private set; }
        public string Diagnostic { get; private set; }

        internal ExactDiskIntersectionResult(ExactDiskIntersectionKind kind,
            ExactRational distanceSquared, ExactRational innerSquared, ExactRational outerSquared, string diagnostic)
        {
            Kind = kind; CenterDistanceSquared = distanceSquared;
            InnerRadiusDifferenceSquared = innerSquared; OuterRadiusSumSquared = outerSquared;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }


    public sealed class ExactDiskIntervalIntersectionResult
    {
        public bool IsResolved { get; private set; }
        public ExactDiskIntersectionKind Kind { get; private set; }
        public RationalInterval CenterDistanceSquared { get; private set; }
        public RationalInterval InnerRadiusDifferenceSquared { get; private set; }
        public RationalInterval OuterRadiusSumSquared { get; private set; }
        public string Diagnostic { get; private set; }

        internal ExactDiskIntervalIntersectionResult(bool resolved, ExactDiskIntersectionKind kind,
            RationalInterval distanceSquared, RationalInterval innerSquared, RationalInterval outerSquared, string diagnostic)
        {
            IsResolved = resolved; Kind = kind; CenterDistanceSquared = distanceSquared;
            InnerRadiusDifferenceSquared = innerSquared; OuterRadiusSumSquared = outerSquared;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>
    /// Exact set classification for two coplanar closed disks. This implements the corrected
    /// v2.5 |R1-R2| boundary, including zero radii and the equal-center unequal-radius case.
    /// Coplanarity is a precondition of this API; non-coplanar normal-disk classification is a
    /// separate predicate and must not be inferred from this result.
    /// </summary>
    public static class ExactDiskIntersection
    {
        public static ExactDiskIntersectionResult ClassifyCoplanar(KernelVector2 centerA, float radiusA,
            KernelVector2 centerB, float radiusB)
        {
            if (!centerA.IsFinite || !centerB.IsFinite)
                throw new ArgumentException("Disk centers must have finite coordinates.");
            if (float.IsNaN(radiusA) || float.IsInfinity(radiusA) || radiusA < 0f)
                throw new ArgumentOutOfRangeException(nameof(radiusA));
            if (float.IsNaN(radiusB) || float.IsInfinity(radiusB) || radiusB < 0f)
                throw new ArgumentOutOfRangeException(nameof(radiusB));

            return ClassifyExact(ExactVector2.FromKernel(centerA), ExactRational.FromSingle(radiusA),
                ExactVector2.FromKernel(centerB), ExactRational.FromSingle(radiusB));
        }

        private static ExactDiskIntersectionResult ClassifyExact(ExactVector2 centerA, ExactRational radiusA,
            ExactVector2 centerB, ExactRational radiusB)
        {
            ExactVector2 delta = centerB - centerA;
            ExactRational distanceSquared = delta.X * delta.X + delta.Y * delta.Y;

            if (radiusA.IsZero && radiusB.IsZero)
            {
                bool same = distanceSquared.IsZero;
                return Result(same ? ExactDiskIntersectionKind.Point : ExactDiskIntersectionKind.Empty,
                    distanceSquared, ExactRational.Zero, ExactRational.Zero,
                    same ? "Two zero-radius disks are the same point." : "Distinct zero-radius disks do not intersect.");
            }
            if (radiusA.IsZero)
            {
                bool inside = distanceSquared <= radiusB * radiusB;
                return Result(inside ? ExactDiskIntersectionKind.Point : ExactDiskIntersectionKind.Empty,
                    distanceSquared, ExactRational.Zero, radiusB * radiusB,
                    inside ? "The zero-radius disk is a point contained in disk B." : "The point disk lies outside disk B.");
            }
            if (radiusB.IsZero)
            {
                bool inside = distanceSquared <= radiusA * radiusA;
                return Result(inside ? ExactDiskIntersectionKind.Point : ExactDiskIntersectionKind.Empty,
                    distanceSquared, ExactRational.Zero, radiusA * radiusA,
                    inside ? "The zero-radius disk is a point contained in disk A." : "The point disk lies outside disk A.");
            }

            ExactRational radiusDifference = (radiusA - radiusB).Abs();
            ExactRational radiusSum = radiusA + radiusB;
            ExactRational innerSquared = radiusDifference * radiusDifference;
            ExactRational outerSquared = radiusSum * radiusSum;
            if (distanceSquared > outerSquared)
                return Result(ExactDiskIntersectionKind.Empty, distanceSquared, innerSquared, outerSquared,
                    "Center distance exceeds R1+R2.");
            if (distanceSquared == outerSquared)
                return Result(ExactDiskIntersectionKind.Point, distanceSquared, innerSquared, outerSquared,
                    "External tangency produces exactly one point.");
            if (distanceSquared.IsZero && radiusDifference.IsZero)
                return Result(ExactDiskIntersectionKind.Coincident, distanceSquared, innerSquared, outerSquared,
                    "Equal positive disks with equal centers coincide.");
            if (!innerSquared.IsZero && distanceSquared == innerSquared)
                return Result(ExactDiskIntersectionKind.Point, distanceSquared, innerSquared, outerSquared,
                    "Internal tangency produces exactly one point.");
            return Result(ExactDiskIntersectionKind.Area, distanceSquared, innerSquared, outerSquared,
                "The closed disks have an intersection with positive area.");
        }

        /// <summary>
        /// Classifies all disk pairs represented by closed rational input intervals. A category is
        /// returned only when every represented configuration has that same category; any interval
        /// that straddles the internal/external tangency thresholds returns Unknown.
        /// </summary>
        public static ExactDiskIntervalIntersectionResult ClassifyCoplanarIntervals(
            RationalInterval centerAX, RationalInterval centerAY, RationalInterval radiusA,
            RationalInterval centerBX, RationalInterval centerBY, RationalInterval radiusB)
        {
            if (radiusA.Lower.Sign < 0 || radiusB.Lower.Sign < 0)
                throw new ArgumentOutOfRangeException(nameof(radiusA), "Disk radius intervals must be non-negative.");

            RationalInterval dx = centerBX - centerAX;
            RationalInterval dy = centerBY - centerAY;
            RationalInterval distanceSquared = dx.Square() + dy.Square();
            RationalInterval sum = radiusA + radiusB;
            RationalInterval outerSquared = sum.Square();
            RationalInterval difference = (radiusA - radiusB).AbsoluteValue();
            RationalInterval innerSquared = difference.Square();

            bool exactInputs = centerAX.IsPoint && centerAY.IsPoint && centerBX.IsPoint && centerBY.IsPoint &&
                radiusA.IsPoint && radiusB.IsPoint;
            if (exactInputs)
            {
                var exact = ClassifyExact(
                    new ExactVector2(centerAX.Lower, centerAY.Lower), radiusA.Lower,
                    new ExactVector2(centerBX.Lower, centerBY.Lower), radiusB.Lower);
                return IntervalResult(exact.Kind, distanceSquared, innerSquared, outerSquared,
                    "All interval inputs are points; exact rational disk classification was used.");
            }

            bool aIsPoint = radiusA.IsPoint && radiusA.Lower.IsZero;
            bool bIsPoint = radiusB.IsPoint && radiusB.Lower.IsZero;
            if (aIsPoint && bIsPoint)
            {
                if (distanceSquared.Upper.IsZero)
                    return IntervalResult(ExactDiskIntersectionKind.Point, distanceSquared, innerSquared, outerSquared,
                        "Both disks are the same point for every represented configuration.");
                if (distanceSquared.Lower.Sign > 0)
                    return IntervalResult(ExactDiskIntersectionKind.Empty, distanceSquared, innerSquared, outerSquared,
                        "The two point disks are distinct for every represented configuration.");
            }
            if (aIsPoint && radiusB.Lower.Sign > 0)
            {
                RationalInterval otherSquared = radiusB.Square();
                if (distanceSquared.Upper <= otherSquared.Lower)
                    return IntervalResult(ExactDiskIntersectionKind.Point, distanceSquared, innerSquared, outerSquared,
                        "The point disk lies inside disk B for every represented configuration.");
                if (distanceSquared.Lower > otherSquared.Upper)
                    return IntervalResult(ExactDiskIntersectionKind.Empty, distanceSquared, innerSquared, outerSquared,
                        "The point disk lies outside disk B for every represented configuration.");
            }
            if (bIsPoint && radiusA.Lower.Sign > 0)
            {
                RationalInterval otherSquared = radiusA.Square();
                if (distanceSquared.Upper <= otherSquared.Lower)
                    return IntervalResult(ExactDiskIntersectionKind.Point, distanceSquared, innerSquared, outerSquared,
                        "The point disk lies inside disk A for every represented configuration.");
                if (distanceSquared.Lower > otherSquared.Upper)
                    return IntervalResult(ExactDiskIntersectionKind.Empty, distanceSquared, innerSquared, outerSquared,
                        "The point disk lies outside disk A for every represented configuration.");
            }

            if (radiusA.Lower.Sign > 0 && radiusB.Lower.Sign > 0)
            {
                if (distanceSquared.Lower > outerSquared.Upper)
                    return IntervalResult(ExactDiskIntersectionKind.Empty, distanceSquared, innerSquared, outerSquared,
                        "The complete distance-squared interval is strictly outside the complete outer-radius-squared interval.");

                if (distanceSquared.Upper < outerSquared.Lower &&
                    (distanceSquared.Upper < innerSquared.Lower || distanceSquared.Lower > innerSquared.Upper))
                    return IntervalResult(ExactDiskIntersectionKind.Area, distanceSquared, innerSquared, outerSquared,
                        "All represented positive-radius disk pairs overlap with positive area and avoid both tangency thresholds.");

                if (distanceSquared.IsPoint && outerSquared.IsPoint && distanceSquared.Lower == outerSquared.Lower)
                    return IntervalResult(ExactDiskIntersectionKind.Point, distanceSquared, innerSquared, outerSquared,
                        "All represented pairs are exactly externally tangent.");
                if (distanceSquared.IsPoint && innerSquared.IsPoint && distanceSquared.Lower == innerSquared.Lower &&
                    !innerSquared.Lower.IsZero && distanceSquared.Lower < outerSquared.Lower)
                    return IntervalResult(ExactDiskIntersectionKind.Point, distanceSquared, innerSquared, outerSquared,
                        "All represented pairs are exactly internally tangent.");
                if (distanceSquared.IsPoint && distanceSquared.Lower.IsZero && innerSquared.IsPoint && innerSquared.Lower.IsZero &&
                    radiusA.IsPoint && radiusB.IsPoint && radiusA.Lower == radiusB.Lower)
                    return IntervalResult(ExactDiskIntersectionKind.Coincident, distanceSquared, innerSquared, outerSquared,
                        "All represented disks are exactly coincident.");
            }

            return IntervalResult(ExactDiskIntersectionKind.Unknown, distanceSquared, innerSquared, outerSquared,
                "The interval enclosure straddles an external/internal tangency or a zero-radius classification boundary.");
        }

        private static ExactDiskIntervalIntersectionResult IntervalResult(ExactDiskIntersectionKind kind,
            RationalInterval distanceSquared, RationalInterval innerSquared, RationalInterval outerSquared, string diagnostic)
        {
            return new ExactDiskIntervalIntersectionResult(kind != ExactDiskIntersectionKind.Unknown, kind,
                distanceSquared, innerSquared, outerSquared, diagnostic);
        }

        private static ExactDiskIntersectionResult Result(ExactDiskIntersectionKind kind,
            ExactRational distanceSquared, ExactRational innerSquared, ExactRational outerSquared, string diagnostic)
        {
            return new ExactDiskIntersectionResult(kind, distanceSquared, innerSquared, outerSquared, diagnostic);
        }
    }
}
