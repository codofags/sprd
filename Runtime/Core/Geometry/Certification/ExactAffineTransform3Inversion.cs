using System;

namespace SporeShipCreator
{
    /// <summary>
    /// Exact inversion for ExactAffineTransform3. Singular transforms are rejected;
    /// no epsilon or floating-point approximation is used.
    /// </summary>
    public static class ExactAffineTransform3Inversion
    {
        /// <summary>
        /// Returns false when the linear part has exactly zero determinant.
        /// On failure, inverse is set to Identity.
        /// </summary>
        public static bool TryInvert(ExactAffineTransform3 transform, out ExactAffineTransform3 inverse)
        {
            ExactRational det = transform.Determinant;
            if (det.IsZero)
            {
                inverse = ExactAffineTransform3.Identity;
                return false;
            }

            ExactRational i00 = (transform.M11 * transform.M22 - transform.M12 * transform.M21) / det;
            ExactRational i01 = (transform.M02 * transform.M21 - transform.M01 * transform.M22) / det;
            ExactRational i02 = (transform.M01 * transform.M12 - transform.M02 * transform.M11) / det;

            ExactRational i10 = (transform.M12 * transform.M20 - transform.M10 * transform.M22) / det;
            ExactRational i11 = (transform.M00 * transform.M22 - transform.M02 * transform.M20) / det;
            ExactRational i12 = (transform.M02 * transform.M10 - transform.M00 * transform.M12) / det;

            ExactRational i20 = (transform.M10 * transform.M21 - transform.M11 * transform.M20) / det;
            ExactRational i21 = (transform.M01 * transform.M20 - transform.M00 * transform.M21) / det;
            ExactRational i22 = (transform.M00 * transform.M11 - transform.M01 * transform.M10) / det;

            ExactVector3 t = transform.Translation;
            ExactVector3 inverseTranslation = new ExactVector3(
                -(i00 * t.X + i01 * t.Y + i02 * t.Z),
                -(i10 * t.X + i11 * t.Y + i12 * t.Z),
                -(i20 * t.X + i21 * t.Y + i22 * t.Z));

            inverse = new ExactAffineTransform3(
                i00, i01, i02,
                i10, i11, i12,
                i20, i21, i22,
                inverseTranslation);
            return true;
        }
    }
}
