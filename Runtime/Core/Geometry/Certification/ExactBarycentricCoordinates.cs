using System;

namespace SporeShipCreator
{
    /// <summary>Outcome of an exact barycentric-coordinate calculation.</summary>
    public enum ExactBarycentricStatus
    {
        Success = 0,
        DegenerateTriangle = 1,
        PointOffPlane = 2
    }

    /// <summary>Exact location of a coplanar point relative to a triangle.</summary>
    public enum ExactPointContainment
    {
        Outside = 0,
        Boundary = 1,
        Inside = 2
    }

    /// <summary>
    /// Barycentric coordinates relative to an ordered triangle (A,B,C).
    /// Coordinates are exact rationals and always sum exactly to one.
    /// </summary>
    public readonly struct ExactBarycentricCoordinates : IEquatable<ExactBarycentricCoordinates>
    {
        public ExactRational A { get; }
        public ExactRational B { get; }
        public ExactRational C { get; }
        public bool IsValid { get; }

        public ExactBarycentricCoordinates(ExactRational a, ExactRational b, ExactRational c)
        {
            if (a + b + c != ExactRational.One)
                throw new ArgumentException("Barycentric coordinates must sum exactly to one.");
            A = a;
            B = b;
            C = c;
            IsValid = true;
        }

        public ExactPointContainment Containment
        {
            get
            {
                if (!IsValid) throw new InvalidOperationException("Default barycentric coordinates are not a valid result.");
                if (A < ExactRational.Zero || B < ExactRational.Zero || C < ExactRational.Zero)
                    return ExactPointContainment.Outside;
                return A.IsZero || B.IsZero || C.IsZero
                    ? ExactPointContainment.Boundary
                    : ExactPointContainment.Inside;
            }
        }

        public bool IsInsideOrOnBoundary { get { return IsValid && Containment != ExactPointContainment.Outside; } }
        public bool IsStrictlyInside { get { return IsValid && Containment == ExactPointContainment.Inside; } }

        public ExactVector3 Reconstruct(ExactVector3 a, ExactVector3 b, ExactVector3 c)
        {
            if (!IsValid) throw new InvalidOperationException("Cannot reconstruct from invalid barycentric coordinates.");
            return a * A + b * B + c * C;
        }

        public bool Equals(ExactBarycentricCoordinates other)
        {
            return A == other.A && B == other.B && C == other.C;
        }
        public override bool Equals(object obj)
        {
            return obj is ExactBarycentricCoordinates && Equals((ExactBarycentricCoordinates)obj);
        }
        public override int GetHashCode()
        {
            unchecked { return ((A.GetHashCode() * 397) ^ B.GetHashCode()) * 397 ^ C.GetHashCode(); }
        }
    }

    /// <summary>Exact barycentric calculations for non-degenerate triangles.</summary>
    public static class ExactBarycentricCalculator
    {
        /// <summary>
        /// Computes exact barycentric coordinates for a point on the triangle plane.
        /// Returns PointOffPlane or DegenerateTriangle without fabricating coordinates.
        /// A successful result may be Inside, Boundary, or Outside.
        /// </summary>
        public static ExactBarycentricStatus TryCompute(
            ExactVector3 point,
            ExactVector3 a,
            ExactVector3 b,
            ExactVector3 c,
            out ExactBarycentricCoordinates coordinates)
        {
            coordinates = default(ExactBarycentricCoordinates);

            ExactVector3 ab = b - a;
            ExactVector3 ac = c - a;
            ExactVector3 ap = point - a;
            ExactVector3 normal = ExactVector3.Cross(ab, ac);

            if (normal.X.IsZero && normal.Y.IsZero && normal.Z.IsZero)
                return ExactBarycentricStatus.DegenerateTriangle;

            if (!ExactVector3.Dot(normal, ap).IsZero)
                return ExactBarycentricStatus.PointOffPlane;

            ExactRational d00 = ExactVector3.Dot(ab, ab);
            ExactRational d01 = ExactVector3.Dot(ab, ac);
            ExactRational d11 = ExactVector3.Dot(ac, ac);
            ExactRational d20 = ExactVector3.Dot(ap, ab);
            ExactRational d21 = ExactVector3.Dot(ap, ac);
            ExactRational denominator = d00 * d11 - d01 * d01;

            // The exact cross-product check above proves this denominator is non-zero.
            if (denominator.IsZero)
                return ExactBarycentricStatus.DegenerateTriangle;

            ExactRational beta = (d11 * d20 - d01 * d21) / denominator;
            ExactRational gamma = (d00 * d21 - d01 * d20) / denominator;
            ExactRational alpha = ExactRational.One - beta - gamma;
            coordinates = new ExactBarycentricCoordinates(alpha, beta, gamma);
            return ExactBarycentricStatus.Success;
        }
    }
}
