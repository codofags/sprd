using System;

namespace SporeShipCreator
{
    /// <summary>Describes the exact relation of a point to a closed segment.</summary>
    public enum ExactSegmentParameterStatus
    {
        OnSegment = 0,
        OutsideSegment = 1,
        NotOnSupportingLine = 2,
        DegenerateSegmentMatch = 3,
        DegenerateSegmentMismatch = 4
    }

    /// <summary>
    /// Computes exact rational segment parameters without floating-point tolerances.
    /// For P = A + t(B-A), a point on the supporting line has a unique t when A != B.
    /// </summary>
    public static class ExactSegmentParameter
    {
        public static ExactSegmentParameterStatus Classify(
            ExactVector3 point,
            ExactVector3 a,
            ExactVector3 b,
            out ExactRational parameter)
        {
            parameter = ExactRational.Zero;

            ExactVector3 direction = b - a;
            if (direction.X.IsZero && direction.Y.IsZero && direction.Z.IsZero)
            {
                return point.Equals(a)
                    ? ExactSegmentParameterStatus.DegenerateSegmentMatch
                    : ExactSegmentParameterStatus.DegenerateSegmentMismatch;
            }

            ExactVector3 offset = point - a;
            ExactRational t;
            // Select any non-zero direction component. Exact arithmetic makes the choice immaterial.
            if (!direction.X.IsZero) t = offset.X / direction.X;
            else if (!direction.Y.IsZero) t = offset.Y / direction.Y;
            else t = offset.Z / direction.Z;

            parameter = t;
            if (!(a + direction * t).Equals(point))
                return ExactSegmentParameterStatus.NotOnSupportingLine;

            if (t < ExactRational.Zero || t > ExactRational.One)
                return ExactSegmentParameterStatus.OutsideSegment;

            return ExactSegmentParameterStatus.OnSegment;
        }

        /// <summary>Returns true only when point belongs to the closed, non-degenerate segment.</summary>
        public static bool TryGetParameter(
            ExactVector3 point,
            ExactVector3 a,
            ExactVector3 b,
            out ExactRational parameter)
        {
            return Classify(point, a, b, out parameter) == ExactSegmentParameterStatus.OnSegment;
        }
    }
}
