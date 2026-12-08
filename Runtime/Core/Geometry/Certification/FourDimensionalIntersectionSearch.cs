using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public delegate RationalIntervalVector3 IntervalSurfaceDifferenceEvaluator(RationalIntervalBox4 parameterBox);
    public delegate bool CertifiedRootWitnessEvaluator(RationalIntervalBox4 parameterBox, out string diagnostic);

    public sealed class FourDimensionalIntersectionReport
    {
        public CertificationStatus Status { get; private set; }
        public long ProcessedBoxCount { get; private set; }
        public long ExcludedBoxCount { get; private set; }
        public long SubdivisionCount { get; private set; }
        public bool ResourceLimitReached { get; private set; }
        public string Diagnostic { get; private set; }

        internal FourDimensionalIntersectionReport(CertificationStatus status, long processed,
            long excluded, long subdivisions, bool resourceLimitReached, string diagnostic)
        {
            Status = status; ProcessedBoxCount = processed; ExcludedBoxCount = excluded;
            SubdivisionCount = subdivisions; ResourceLimitReached = resourceLimitReached;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>
    /// Complete 4D interval branch-and-bound for F(u,v,p,q)=rA(u,v)-rB(p,q).
    /// The evaluator must return a sound interval enclosure of all three components over the
    /// complete closed parameter box. A box is excluded only if one component excludes zero.
    /// Krawczyk on a fixed 3D slice may be supplied as a positive root witness; a failed slice
    /// is never used to reject the surrounding 4D box.
    /// </summary>
    public static class FourDimensionalIntersectionSearch
    {
        private sealed class PendingBox
        {
            public RationalIntervalBox4 Box;
            public int Depth;
        }

        public static FourDimensionalIntersectionReport ProveNoIntersection(
            RationalIntervalBox4 root,
            IntervalSurfaceDifferenceEvaluator evaluateDifference,
            CertifiedRootWitnessEvaluator tryProveRoot = null,
            long maximumBoxes = 250000L,
            int maximumDepth = 64,
            ExactRational? minimumWidth = null)
        {
            if (root == null) throw new ArgumentNullException(nameof(root));
            if (evaluateDifference == null) throw new ArgumentNullException(nameof(evaluateDifference));
            if (maximumBoxes < 1L) throw new ArgumentOutOfRangeException(nameof(maximumBoxes));
            if (maximumDepth < 0) throw new ArgumentOutOfRangeException(nameof(maximumDepth));
            ExactRational minWidth = minimumWidth ?? ExactRational.Zero;
            if (minWidth.Sign < 0) throw new ArgumentOutOfRangeException(nameof(minimumWidth));

            var pending = new Stack<PendingBox>();
            pending.Push(new PendingBox { Box = root, Depth = 0 });
            long processed = 0L, excluded = 0L, subdivisions = 0L;

            while (pending.Count > 0)
            {
                if (processed >= maximumBoxes)
                    return new FourDimensionalIntersectionReport(CertificationStatus.Unknown, processed,
                        excluded, subdivisions, true, "4D interval B&B box budget exhausted with unresolved boxes remaining.");

                PendingBox current = pending.Pop();
                processed++;

                if (tryProveRoot != null)
                {
                    try
                    {
                        string witnessDiagnostic;
                        if (tryProveRoot(current.Box, out witnessDiagnostic))
                            return new FourDimensionalIntersectionReport(CertificationStatus.CertifiedInvalid,
                                processed, excluded, subdivisions, false,
                                "A fixed 3D slice contains a certified root; therefore the surfaces intersect. " +
                                (witnessDiagnostic ?? string.Empty));
                    }
                    catch (Exception)
                    {
                        // A failed or unavailable positive witness never excludes this box.
                        // The full 4D interval evaluator below still decides or subdivides it.
                    }
                }

                RationalIntervalVector3 image;
                try { image = evaluateDifference(current.Box); }
                catch (Exception exception)
                {
                    return new FourDimensionalIntersectionReport(CertificationStatus.Unknown,
                        processed, excluded, subdivisions, false,
                        "Could not construct a sound interval image for a 4D box: " + exception.Message);
                }

                if (image.ExcludesZeroVector)
                {
                    excluded++;
                    continue;
                }

                ExactRational width = current.Box.MaximumWidth();
                if (current.Depth >= maximumDepth || width <= minWidth)
                    return new FourDimensionalIntersectionReport(CertificationStatus.Unknown,
                        processed, excluded, subdivisions, false,
                        "An unresolved 4D box could not be refined further; no exclusion or root witness was proven.");

                int splitDimension = current.Box.WidestDimension();
                RationalIntervalBox4 lower, upper;
                if (!current.Box.TryBisect(splitDimension, out lower, out upper))
                    return new FourDimensionalIntersectionReport(CertificationStatus.Unknown,
                        processed, excluded, subdivisions, false,
                        "The unresolved 4D box is a point in every available split dimension.");

                // Closed children [a,m] and [m,b] cover the complete parent, including the split face.
                pending.Push(new PendingBox { Box = upper, Depth = current.Depth + 1 });
                pending.Push(new PendingBox { Box = lower, Depth = current.Depth + 1 });
                subdivisions++;
            }

            return new FourDimensionalIntersectionReport(CertificationStatus.CertifiedValid,
                processed, excluded, subdivisions, false,
                "Every closed box in the complete 4D parameter-domain cover was excluded by an interval component that does not contain zero.");
        }
    }

    public sealed class Krawczyk3DReport
    {
        public CertificationStatus Status { get; private set; }
        public bool PreconditionerIsNonsingular { get; private set; }
        public IReadOnlyInterval3 KrawczykImage { get; private set; }
        public string Diagnostic { get; private set; }

        internal Krawczyk3DReport(CertificationStatus status, bool preconditionerIsNonsingular,
            RationalInterval[] image, string diagnostic)
        {
            Status = status; PreconditionerIsNonsingular = preconditionerIsNonsingular;
            KrawczykImage = new IReadOnlyInterval3(image); Diagnostic = diagnostic ?? string.Empty;
        }
    }

    public sealed class IReadOnlyInterval3
    {
        private readonly RationalInterval[] values;
        public RationalInterval this[int index] { get { return values[index]; } }
        internal IReadOnlyInterval3(RationalInterval[] source) { values = (RationalInterval[])source.Clone(); }
    }

    /// <summary>
    /// Krawczyk inclusion test for a square 3x3 slice. The caller is responsible for supplying
    /// an exact F(y0) and a sound interval enclosure of the complete slice Jacobian on B.
    /// </summary>
    public static class Krawczyk3D
    {
        public static Krawczyk3DReport Evaluate(
            RationalInterval[] box,
            ExactVector3 center,
            ExactVector3 functionAtCenter,
            ExactRational[,] preconditioner,
            RationalInterval[,] jacobian)
        {
            if (box == null || box.Length != 3) throw new ArgumentException("A 3D box is required.", nameof(box));
            if (preconditioner == null || preconditioner.GetLength(0) != 3 || preconditioner.GetLength(1) != 3)
                throw new ArgumentException("A 3x3 preconditioner is required.", nameof(preconditioner));
            if (jacobian == null || jacobian.GetLength(0) != 3 || jacobian.GetLength(1) != 3)
                throw new ArgumentException("A 3x3 interval Jacobian is required.", nameof(jacobian));
            if (!box[0].Contains(center.X) || !box[1].Contains(center.Y) || !box[2].Contains(center.Z))
                throw new ArgumentException("Krawczyk center must lie in the input box.", nameof(center));

            ExactRational determinant = Determinant(preconditioner);
            if (determinant.IsZero)
                return new Krawczyk3DReport(CertificationStatus.Unknown, false, new RationalInterval[3],
                    "The preconditioner is singular; the Krawczyk inclusion theorem cannot be applied.");

            ExactRational[] x0 = { center.X, center.Y, center.Z };
            ExactRational[] f0 = { functionAtCenter.X, functionAtCenter.Y, functionAtCenter.Z };
            var basePoint = new ExactRational[3];
            for (int i = 0; i < 3; i++)
            {
                basePoint[i] = x0[i];
                for (int j = 0; j < 3; j++) basePoint[i] -= preconditioner[i, j] * f0[j];
            }

            var image = new RationalInterval[3];
            bool included = true;
            for (int i = 0; i < 3; i++)
            {
                RationalInterval sum = RationalInterval.Point(ExactRational.Zero);
                for (int j = 0; j < 3; j++)
                {
                    RationalInterval product = RationalInterval.Point(ExactRational.Zero);
                    for (int k = 0; k < 3; k++)
                        product = product + jacobian[k, j] * preconditioner[i, k];

                    RationalInterval matrixEntry = RationalInterval.Point(i == j ? ExactRational.One : ExactRational.Zero) - product;
                    RationalInterval delta = box[j] - RationalInterval.Point(x0[j]);
                    sum = sum + matrixEntry * delta;
                }
                image[i] = RationalInterval.Point(basePoint[i]) + sum;
                if (!(image[i].Lower > box[i].Lower && image[i].Upper < box[i].Upper)) included = false;
            }

            return new Krawczyk3DReport(included ? CertificationStatus.CertifiedInvalid : CertificationStatus.Unknown,
                true, image, included
                    ? "Krawczyk image is strictly inside the 3D slice box; a root exists in the fixed 4D slice."
                    : "Krawczyk inclusion was not established. This is not evidence that the full 4D box is root-free.");
        }

        private static ExactRational Determinant(ExactRational[,] m)
        {
            return m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) -
                   m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) +
                   m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
        }
    }
}
