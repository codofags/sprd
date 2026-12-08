using System;
using System.Collections.Generic;
using System.Numerics;

namespace SporeShipCreator
{
    /// <summary>
    /// A non-negative rational upper bound whose provenance must be a separately sound interval or
    /// operation-level proof. Unknown is explicit and propagates; numerical samples are not bounds.
    /// </summary>
    public struct CertifiedUpperBound
    {
        public bool IsKnown { get; private set; }
        public ExactRational Value { get; private set; }
        public string Diagnostic { get; private set; }

        private CertifiedUpperBound(bool known, ExactRational value, string diagnostic)
        {
            IsKnown = known; Value = value; Diagnostic = diagnostic ?? string.Empty;
        }

        public static CertifiedUpperBound Known(ExactRational value, string provenance)
        {
            if (value.Sign < 0) throw new ArgumentOutOfRangeException(nameof(value), "An upper error bound must be non-negative.");
            if (string.IsNullOrWhiteSpace(provenance))
                throw new ArgumentException("A certified bound must identify its proof source.", nameof(provenance));
            return new CertifiedUpperBound(true, value, provenance);
        }

        public static CertifiedUpperBound Unknown(string reason)
        {
            return new CertifiedUpperBound(false, ExactRational.Zero,
                string.IsNullOrWhiteSpace(reason) ? "No certified upper bound was supplied." : reason);
        }
    }

    public sealed class AffineTransformErrorStep
    {
        public CertifiedUpperBound MatrixNormUpper { get; private set; }
        public CertifiedUpperBound MatrixRepresentationErrorUpper { get; private set; }
        public CertifiedUpperBound ComputedInputPointNormUpper { get; private set; }
        public CertifiedUpperBound ArithmeticRoundingErrorUpper { get; private set; }

        public AffineTransformErrorStep(CertifiedUpperBound matrixNormUpper,
            CertifiedUpperBound matrixRepresentationErrorUpper,
            CertifiedUpperBound computedInputPointNormUpper,
            CertifiedUpperBound arithmeticRoundingErrorUpper)
        {
            MatrixNormUpper = matrixNormUpper;
            MatrixRepresentationErrorUpper = matrixRepresentationErrorUpper;
            ComputedInputPointNormUpper = computedInputPointNormUpper;
            ArithmeticRoundingErrorUpper = arithmeticRoundingErrorUpper;
        }
    }

    public sealed class AffineTransformErrorReport
    {
        public bool IsResolved { get; private set; }
        public ExactRational InitialErrorUpper { get; private set; }
        public ExactRational InitialErrorContribution { get; private set; }
        public ExactRational TransformAddedErrorUpper { get; private set; }
        public ExactRational FinalErrorUpper { get; private set; }
        public IReadOnlyList<ExactRational> RecurrenceValues { get; private set; }
        public string Diagnostic { get; private set; }

        internal AffineTransformErrorReport(bool resolved, ExactRational initialUpper,
            ExactRational initialContribution, ExactRational addedTransformError,
            ExactRational finalUpper, List<ExactRational> values, string diagnostic)
        {
            IsResolved = resolved; InitialErrorUpper = initialUpper;
            InitialErrorContribution = initialContribution; TransformAddedErrorUpper = addedTransformError;
            FinalErrorUpper = finalUpper; RecurrenceValues = values.AsReadOnly(); Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>Implements e_j <= ||A_j||e_(j-1) + eps_A,j ||xhat_(j-1)|| + rho_j.</summary>
    public static class AffineTransformErrorPropagator
    {
        public static AffineTransformErrorReport Propagate(CertifiedUpperBound initialError,
            IList<AffineTransformErrorStep> steps)
        {
            if (!initialError.IsKnown)
                return new AffineTransformErrorReport(false, ExactRational.Zero, ExactRational.Zero,
                    ExactRational.Zero, ExactRational.Zero, new List<ExactRational>(),
                    "Initial vertex/coordinate error is UNKNOWN: " + initialError.Diagnostic);
            if (steps == null)
                return new AffineTransformErrorReport(false, ExactRational.Zero, ExactRational.Zero,
                    ExactRational.Zero, ExactRational.Zero, new List<ExactRational>(),
                    "Affine transform operation sequence is UNKNOWN.");

            ExactRational error = initialError.Value;
            ExactRational initialContribution = initialError.Value;
            var recurrence = new List<ExactRational>(steps.Count + 1) { error };
            for (int i = 0; i < steps.Count; i++)
            {
                AffineTransformErrorStep step = steps[i];
                if (step == null || !step.MatrixNormUpper.IsKnown ||
                    !step.MatrixRepresentationErrorUpper.IsKnown ||
                    !step.ComputedInputPointNormUpper.IsKnown ||
                    !step.ArithmeticRoundingErrorUpper.IsKnown)
                {
                    string detail = step == null ? "null transform step" :
                        string.Join("; ", new[] { step.MatrixNormUpper.Diagnostic,
                            step.MatrixRepresentationErrorUpper.Diagnostic,
                            step.ComputedInputPointNormUpper.Diagnostic,
                            step.ArithmeticRoundingErrorUpper.Diagnostic });
                    return new AffineTransformErrorReport(false, initialError.Value, ExactRational.Zero,
                        ExactRational.Zero, ExactRational.Zero, recurrence,
                        "Affine transform step " + i + " has an unresolved bound: " + detail);
                }

                error = step.MatrixNormUpper.Value * error +
                    step.MatrixRepresentationErrorUpper.Value * step.ComputedInputPointNormUpper.Value +
                    step.ArithmeticRoundingErrorUpper.Value;
                initialContribution = step.MatrixNormUpper.Value * initialContribution;
                recurrence.Add(error);
            }
            ExactRational transformAdded = error - initialContribution;
            return new AffineTransformErrorReport(true, initialError.Value, initialContribution,
                transformAdded, error, recurrence,
                "Every affine level was bounded with the per-operation recurrence; initial coordinate error was propagated separately and no gamma_(4K) shortcut was used.");
        }

        /// <summary>Conservative gamma_7 factor for a 4-product, 3-add binary32 dot product.</summary>
        public static ExactRational Gamma7Binary32
        {
            get
            {
                ExactRational u = ExactRational.One / new ExactRational(1L << 24);
                return new ExactRational(7) * u / (ExactRational.One - new ExactRational(7) * u);
            }
        }

        public static CertifiedUpperBound DotProduct4RoundingBound(CertifiedUpperBound componentwiseProductNormUpper,
            string provenance)
        {
            if (!componentwiseProductNormUpper.IsKnown)
                return CertifiedUpperBound.Unknown(componentwiseProductNormUpper.Diagnostic);
            return CertifiedUpperBound.Known(Gamma7Binary32 * componentwiseProductNormUpper.Value,
                provenance ?? "gamma_7 binary32 dot-product bound");
        }
    }

    public sealed class SurfaceCellErrorInput
    {
        public bool CellAndSeamCoverageIsComplete { get; private set; }
        public CertifiedUpperBound FullHessianNormUpper { get; private set; }
        public CertifiedUpperBound ParametricDiameterUpper { get; private set; }
        public CertifiedUpperBound ArcLengthDerivativeNormUpper { get; private set; }
        public CertifiedUpperBound ArcLengthInversionErrorUpper { get; private set; }
        public CertifiedUpperBound MaximumRadiusUpper { get; private set; }
        public CertifiedUpperBound SinHalfRmfAngleUpper { get; private set; }
        public CertifiedUpperBound CoordinateInfinityNormUpper { get; private set; }
        public CertifiedUpperBound SeamMismatchUpper { get; private set; }
        public AffineTransformErrorReport AffineError { get; private set; }

        public SurfaceCellErrorInput(bool completeCoverage,
            CertifiedUpperBound hessianNormUpper,
            CertifiedUpperBound parametricDiameterUpper,
            CertifiedUpperBound arcLengthDerivativeNormUpper,
            CertifiedUpperBound arcLengthInversionErrorUpper,
            CertifiedUpperBound maximumRadiusUpper,
            CertifiedUpperBound sinHalfRmfAngleUpper,
            CertifiedUpperBound coordinateInfinityNormUpper,
            CertifiedUpperBound seamMismatchUpper,
            AffineTransformErrorReport affineError)
        {
            CellAndSeamCoverageIsComplete = completeCoverage;
            FullHessianNormUpper = hessianNormUpper;
            ParametricDiameterUpper = parametricDiameterUpper;
            ArcLengthDerivativeNormUpper = arcLengthDerivativeNormUpper;
            ArcLengthInversionErrorUpper = arcLengthInversionErrorUpper;
            MaximumRadiusUpper = maximumRadiusUpper;
            SinHalfRmfAngleUpper = sinHalfRmfAngleUpper;
            CoordinateInfinityNormUpper = coordinateInfinityNormUpper;
            SeamMismatchUpper = seamMismatchUpper;
            AffineError = affineError;
        }
    }

    public sealed class SurfaceCellErrorReport
    {
        public bool IsResolved { get; private set; }
        public ExactRational EtaGeometry { get; private set; }
        public ExactRational EtaArcLength { get; private set; }
        public ExactRational EtaRmf { get; private set; }
        public ExactRational EtaFloat32 { get; private set; }
        public ExactRational EtaAffine { get; private set; }
        public ExactRational EtaSeam { get; private set; }
        public ExactRational EtaTotal { get; private set; }
        public string Diagnostic { get; private set; }

        internal SurfaceCellErrorReport(bool resolved, ExactRational geometry, ExactRational arc,
            ExactRational rmf, ExactRational float32, ExactRational affine, ExactRational seam,
            ExactRational total, string diagnostic)
        {
            IsResolved = resolved; EtaGeometry = geometry; EtaArcLength = arc; EtaRmf = rmf;
            EtaFloat32 = float32; EtaAffine = affine; EtaSeam = seam; EtaTotal = total;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>
    /// Computes v2.5 §6.4-6.8 cell bounds from caller-supplied proof-backed inputs.
    /// All quantities are exact non-negative rational upper bounds. Any missing Hessian,
    /// arc-length, RMF, coordinate, affine or seam bound yields UNKNOWN.
    /// </summary>
    public static class SurfaceCellErrorBudget
    {
        private static readonly ExactRational U32 = ExactRational.One / new ExactRational(1L << 24);
        private static readonly ExactRational MinSubnormal32 = new ExactRational(BigInteger.One, BigInteger.One << 149);
        // Rational upper bound: sqrt(3) < 1.7320508075688772936.
        private static readonly ExactRational Sqrt3Upper = new ExactRational(
            BigInteger.Parse("17320508075688772936"), BigInteger.Parse("10000000000000000000"));

        public static CertifiedUpperBound DirectBinary32QuantizationBound(CertifiedUpperBound coordinateInfinityNormUpper)
        {
            if (!coordinateInfinityNormUpper.IsKnown)
                return CertifiedUpperBound.Unknown(coordinateInfinityNormUpper.Diagnostic);
            return CertifiedUpperBound.Known(Sqrt3Upper *
                (U32 * coordinateInfinityNormUpper.Value + MinSubnormal32),
                "sqrt(3) upper bound times u32*||x||_infinity + 2^-149 for direct binary32 round-to-nearest quantization");
        }

        public static SurfaceCellErrorReport Calculate(SurfaceCellErrorInput input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            if (!input.CellAndSeamCoverageIsComplete)
                return Unknown("The parameter cell/patch-seam coverage is not complete.");
            CertifiedUpperBound[] required =
            {
                input.FullHessianNormUpper, input.ParametricDiameterUpper,
                input.ArcLengthDerivativeNormUpper, input.ArcLengthInversionErrorUpper,
                input.MaximumRadiusUpper, input.SinHalfRmfAngleUpper,
                input.CoordinateInfinityNormUpper, input.SeamMismatchUpper
            };
            for (int i = 0; i < required.Length; i++)
                if (!required[i].IsKnown) return Unknown("A required error term is UNKNOWN: " + required[i].Diagnostic);
            if (input.AffineError == null || !input.AffineError.IsResolved)
                return Unknown("Affine-transform rounding recurrence is UNKNOWN.");

            ExactRational h = input.ParametricDiameterUpper.Value;
            ExactRational etaGeometry = input.FullHessianNormUpper.Value * h * h / new ExactRational(6);
            ExactRational etaArc = input.ArcLengthDerivativeNormUpper.Value * input.ArcLengthInversionErrorUpper.Value;
            ExactRational etaRmf = new ExactRational(2) * input.MaximumRadiusUpper.Value * input.SinHalfRmfAngleUpper.Value;
            ExactRational directFloat32 = DirectBinary32QuantizationBound(input.CoordinateInfinityNormUpper).Value;
            if (input.AffineError.InitialErrorUpper != directFloat32)
                return Unknown("Affine recurrence e0 does not match the already-accounted direct binary32 quantization bound; refusing double-counting or omission.");
            // e0 is propagated through every affine level. Keep that propagated contribution in
            // eta32 and add only the transform-generated residual as etaAffine.
            ExactRational etaFloat32 = input.AffineError.InitialErrorContribution;
            ExactRational etaAffine = input.AffineError.TransformAddedErrorUpper;
            ExactRational etaSeam = input.SeamMismatchUpper.Value;
            ExactRational total = etaGeometry + etaArc + etaRmf + etaFloat32 + etaAffine + etaSeam;

            return new SurfaceCellErrorReport(true, etaGeometry, etaArc, etaRmf, etaFloat32,
                etaAffine, etaSeam, total,
                "Per-cell Hausdorff upper bound uses H*h^2/6 plus certified arc, RMF, binary32, affine and seam terms.");
        }

        private static SurfaceCellErrorReport Unknown(string diagnostic)
        {
            return new SurfaceCellErrorReport(false, ExactRational.Zero, ExactRational.Zero,
                ExactRational.Zero, ExactRational.Zero, ExactRational.Zero, ExactRational.Zero,
                ExactRational.Zero, diagnostic);
        }
    }

    public sealed class SurfaceErrorBudgetReport
    {
        public bool IsResolved { get; private set; }
        public ExactRational EtaUpperBound { get; private set; }
        public int CoveredCellCount { get; private set; }
        public string Diagnostic { get; private set; }

        internal SurfaceErrorBudgetReport(bool resolved, ExactRational eta, int count, string diagnostic)
        { IsResolved = resolved; EtaUpperBound = eta; CoveredCellCount = count; Diagnostic = diagnostic ?? string.Empty; }
    }

    public static class SurfaceErrorBudgetAggregator
    {
        public static SurfaceErrorBudgetReport Aggregate(IList<SurfaceCellErrorReport> cells, bool fullDomainCovered)
        {
            if (!fullDomainCovered || cells == null || cells.Count == 0)
                return new SurfaceErrorBudgetReport(false, ExactRational.Zero, cells == null ? 0 : cells.Count,
                    "The full surface/patch-cell domain was not covered.");
            ExactRational maximum = ExactRational.Zero;
            for (int i = 0; i < cells.Count; i++)
            {
                if (cells[i] == null || !cells[i].IsResolved)
                    return new SurfaceErrorBudgetReport(false, ExactRational.Zero, cells.Count,
                        "Cell " + i + " has no finite certified Hausdorff bound.");
                if (cells[i].EtaTotal > maximum) maximum = cells[i].EtaTotal;
            }
            return new SurfaceErrorBudgetReport(true, maximum, cells.Count,
                "Every cell and seam in the declared complete domain has a bound; eta_X is the maximum cell budget.");
        }
    }

    public sealed class ClearanceTransferReport
    {
        public CertificationStatus Status { get; private set; }
        public ExactRational MeshDistanceLowerBound { get; private set; }
        public string Diagnostic { get; private set; }
        internal ClearanceTransferReport(CertificationStatus status, ExactRational lower, string diagnostic)
        { Status = status; MeshDistanceLowerBound = lower; Diagnostic = diagnostic ?? string.Empty; }
    }

    public static class CertifiedClearanceTransfer
    {
        /// <summary>
        /// Transfers a proven analytic-surface distance lower bound to the two approximating meshes.
        /// A violation is certified only with a concrete mesh-distance upper-bound witness.
        /// </summary>
        public static ClearanceTransferReport Evaluate(CertifiedUpperBound surfaceDistanceLowerBound,
            SurfaceErrorBudgetReport errorA, SurfaceErrorBudgetReport errorB,
            ExactRational requiredClearance, CertifiedUpperBound meshWitnessDistanceUpperBound = default(CertifiedUpperBound))
        {
            if (requiredClearance.Sign < 0) throw new ArgumentOutOfRangeException(nameof(requiredClearance));
            if (!surfaceDistanceLowerBound.IsKnown || errorA == null || !errorA.IsResolved || errorB == null || !errorB.IsResolved)
                return new ClearanceTransferReport(CertificationStatus.Unknown, ExactRational.Zero,
                    "Surface distance or one of the two independent Hausdorff budgets is UNKNOWN.");
            ExactRational meshLower = surfaceDistanceLowerBound.Value - errorA.EtaUpperBound - errorB.EtaUpperBound;
            if (meshLower >= requiredClearance)
                return new ClearanceTransferReport(CertificationStatus.CertifiedValid, meshLower,
                    "Certified: dist(meshA,meshB) >= dist(surfaceA,surfaceB) - (etaA+etaB) >= required clearance.");
            if (meshWitnessDistanceUpperBound.IsKnown && meshWitnessDistanceUpperBound.Value < requiredClearance)
                return new ClearanceTransferReport(CertificationStatus.CertifiedInvalid, meshLower,
                    "A concrete mesh-pair witness has distance strictly below the required clearance.");
            return new ClearanceTransferReport(CertificationStatus.Unknown, meshLower,
                "The transferred lower bound is insufficient; without a below-threshold witness the clearance result is UNKNOWN.");
        }
    }
}
