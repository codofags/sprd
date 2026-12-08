using System;

namespace SporeShipCreator
{
    /// <summary>
    /// Exact 3D affine transform whose stored coefficients are exact rationals. Convert finite
    /// binary64 source coefficients with ExactRational.FromDouble; the transform itself then adds
    /// no floating-point uncertainty to exact mesh predicates.
    /// </summary>
    public readonly struct ExactAffineTransform3
    {
        public readonly ExactRational M00, M01, M02;
        public readonly ExactRational M10, M11, M12;
        public readonly ExactRational M20, M21, M22;
        public readonly ExactVector3 Translation;

        public static ExactAffineTransform3 Identity
        {
            get
            {
                return new ExactAffineTransform3(
                    ExactRational.One, ExactRational.Zero, ExactRational.Zero,
                    ExactRational.Zero, ExactRational.One, ExactRational.Zero,
                    ExactRational.Zero, ExactRational.Zero, ExactRational.One,
                    new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero));
            }
        }

        public ExactAffineTransform3(ExactRational m00, ExactRational m01, ExactRational m02,
            ExactRational m10, ExactRational m11, ExactRational m12,
            ExactRational m20, ExactRational m21, ExactRational m22,
            ExactVector3 translation)
        {
            M00 = m00; M01 = m01; M02 = m02;
            M10 = m10; M11 = m11; M12 = m12;
            M20 = m20; M21 = m21; M22 = m22;
            Translation = translation;
        }

        public ExactRational Determinant
        {
            get
            {
                return M00 * (M11 * M22 - M12 * M21) -
                    M01 * (M10 * M22 - M12 * M20) +
                    M02 * (M10 * M21 - M11 * M20);
            }
        }

        public ExactVector3 TransformPoint(ExactVector3 point)
        {
            return new ExactVector3(
                M00 * point.X + M01 * point.Y + M02 * point.Z + Translation.X,
                M10 * point.X + M11 * point.Y + M12 * point.Z + Translation.Y,
                M20 * point.X + M21 * point.Y + M22 * point.Z + Translation.Z);
        }
    }
}
