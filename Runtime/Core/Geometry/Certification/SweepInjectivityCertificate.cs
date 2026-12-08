using System;
using System.Collections.Generic;
using System.Numerics;

namespace SporeShipCreator
{
    public sealed class SweepLocalNeighborhood
    {
        public int FirstCellIndex { get; private set; }
        public int LastCellIndex { get; private set; }
        public RationalInterval LongitudinalRange { get; private set; }

        internal SweepLocalNeighborhood(int firstCellIndex, int lastCellIndex, RationalInterval range)
        {
            FirstCellIndex = firstCellIndex;
            LastCellIndex = lastCellIndex;
            LongitudinalRange = range;
        }
    }

    public sealed class SweepGlobalCellPair
    {
        public int FirstCellIndex { get; private set; }
        public int SecondCellIndex { get; private set; }
        /// <summary>Axes are (sA, turnA, sB, turnB), with each angular turn represented on [0,1].</summary>
        public RationalIntervalBox4 ParameterBox { get; private set; }

        internal SweepGlobalCellPair(int firstCellIndex, int secondCellIndex, RationalIntervalBox4 parameterBox)
        {
            FirstCellIndex = firstCellIndex;
            SecondCellIndex = secondCellIndex;
            ParameterBox = parameterBox;
        }
    }

    /// <summary>
    /// Exact partition of [0,L]. Knots are strictly increasing, start at zero and end at L;
    /// closed cells overlap only at common boundaries, so their union has no gaps.
    /// </summary>
    public sealed class SweepInjectivityCoveragePlan
    {
        private readonly RationalInterval[] cells;
        private readonly SweepLocalNeighborhood[] localNeighborhoods;
        private readonly SweepGlobalCellPair[] globalPairs;

        public ExactRational Length { get; private set; }
        public int CellCount { get { return cells.Length; } }
        public IReadOnlyList<RationalInterval> Cells { get { return Array.AsReadOnly(cells); } }
        public IReadOnlyList<SweepLocalNeighborhood> LocalNeighborhoods { get { return Array.AsReadOnly(localNeighborhoods); } }
        public IReadOnlyList<SweepGlobalCellPair> GlobalPairs { get { return Array.AsReadOnly(globalPairs); } }

        public SweepInjectivityCoveragePlan(ExactRational length, IList<ExactRational> knots)
        {
            if (length.Sign <= 0) throw new ArgumentOutOfRangeException(nameof(length), "Sweep length must be strictly positive.");
            if (knots == null || knots.Count < 2) throw new ArgumentException("At least the two endpoint knots are required.", nameof(knots));
            if (knots[0] != ExactRational.Zero || knots[knots.Count - 1] != length)
                throw new ArgumentException("The longitudinal partition must begin at 0 and end at L.", nameof(knots));

            Length = length;
            cells = new RationalInterval[knots.Count - 1];
            for (int i = 0; i < cells.Length; i++)
            {
                if (knots[i] >= knots[i + 1])
                    throw new ArgumentException("Longitudinal knots must be strictly increasing; zero-length cells are forbidden.", nameof(knots));
                cells[i] = new RationalInterval(knots[i], knots[i + 1]);
            }

            var local = new List<SweepLocalNeighborhood>(cells.Length * 2 - 1);
            for (int i = 0; i < cells.Length; i++)
            {
                local.Add(new SweepLocalNeighborhood(i, i, cells[i]));
                if (i + 1 < cells.Length)
                    local.Add(new SweepLocalNeighborhood(i, i + 1,
                        new RationalInterval(cells[i].Lower, cells[i + 1].Upper)));
            }
            localNeighborhoods = local.ToArray();

            var global = new List<SweepGlobalCellPair>();
            RationalInterval fullTurn = new RationalInterval(ExactRational.Zero, ExactRational.One);
            for (int i = 0; i < cells.Length; i++)
            {
                for (int j = i + 2; j < cells.Length; j++)
                {
                    var parameterBox = new RationalIntervalBox4(cells[i], fullTurn, cells[j], fullTurn);
                    global.Add(new SweepGlobalCellPair(i, j, parameterBox));
                }
            }
            globalPairs = global.ToArray();
        }
    }

    public sealed class SweepLocalTheoremReport
    {
        public CertificationStatus Status { get; private set; }
        public bool CurvatureIsCertifiedZero { get; private set; }
        public ExactRational ThetaUpperBound { get; private set; }
        public ExactRational CurvatureUpperBound { get; private set; }
        public ExactRational RadiusUpperBound { get; private set; }
        public string Diagnostic { get; private set; }

        internal SweepLocalTheoremReport(CertificationStatus status, bool curvatureIsZero,
            ExactRational theta, ExactRational curvature, ExactRational radius, string diagnostic)
        {
            Status = status; CurvatureIsCertifiedZero = curvatureIsZero;
            ThetaUpperBound = theta; CurvatureUpperBound = curvature;
            RadiusUpperBound = radius; Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>
    /// Applies the local sufficient condition from v2.5 §2.2 to caller-supplied, already certified
    /// rational upper bounds. These are bounds, not point samples. Failure to meet a sufficient
    /// condition returns UNKNOWN; it does not prove that the Sweep actually self-intersects.
    /// </summary>
    public static class SweepLocalTheoremValidator
    {
        // 1.57079632679489661923 is a strict rational lower bound for pi/2.
        private static readonly ExactRational PiOverTwoLowerBound = new ExactRational(
            BigInteger.Parse("157079632679489661923"), BigInteger.Parse("100000000000000000000"));

        public static SweepLocalTheoremReport Evaluate(ExactRational thetaUpperBound,
            ExactRational curvatureUpperBound, ExactRational radiusUpperBound)
        {
            if (thetaUpperBound.Sign < 0) throw new ArgumentOutOfRangeException(nameof(thetaUpperBound));
            if (curvatureUpperBound.Sign < 0) throw new ArgumentOutOfRangeException(nameof(curvatureUpperBound));
            if (radiusUpperBound.Sign < 0) throw new ArgumentOutOfRangeException(nameof(radiusUpperBound));

            bool curvatureZero = curvatureUpperBound.IsZero;
            bool turningBound = thetaUpperBound < PiOverTwoLowerBound;
            bool radiusBound = curvatureZero || radiusUpperBound < ExactRational.One / curvatureUpperBound;
            bool certified = turningBound && radiusBound;
            string diagnostic = certified
                ? (curvatureZero
                    ? "Certified: theta upper bound is below pi/2 and curvature is exactly zero; no finite-radius restriction is needed."
                    : "Certified: theta upper bound is below pi/2 and radius upper bound is strictly below 1/kappa_max.")
                : "The local sufficient condition was not established from the supplied upper bounds; this is UNKNOWN, not proof of a self-intersection.";
            return new SweepLocalTheoremReport(certified ? CertificationStatus.CertifiedValid : CertificationStatus.Unknown,
                curvatureZero, thetaUpperBound, curvatureUpperBound, radiusUpperBound, diagnostic);
        }
    }

    /// <summary>
    /// Aggregates local-theorem, section-profile, and global 4D-box evidence. It returns VALID only
    /// when every planned obligation is present and VALID; missing coverage or UNKNOWN is fail-closed.
    /// </summary>
    public static class SweepInjectivityCertificateAggregator
    {
        public static CertificationEvidence Aggregate(SweepInjectivityCoveragePlan plan,
            IList<CertificationStatus> localNeighborhoodStatuses,
            IList<CertificationStatus> profileSimplicityStatuses,
            IList<CertificationStatus> globalPairStatuses)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            bool invalid = false;
            bool unknown = false;
            Check(localNeighborhoodStatuses, plan.LocalNeighborhoods.Count, "local neighborhoods", ref invalid, ref unknown);
            Check(profileSimplicityStatuses, plan.CellCount, "section profiles", ref invalid, ref unknown);
            Check(globalPairStatuses, plan.GlobalPairs.Count, "global 4D cell pairs", ref invalid, ref unknown);

            CertificationStatus status = invalid ? CertificationStatus.CertifiedInvalid :
                (unknown ? CertificationStatus.Unknown : CertificationStatus.CertifiedValid);
            string diagnostic = "local=" + plan.LocalNeighborhoods.Count + ", profiles=" + plan.CellCount +
                ", global4D=" + plan.GlobalPairs.Count + "; " +
                (status == CertificationStatus.CertifiedValid
                    ? "All local, section-profile and complete global-pair obligations are certified."
                    : status == CertificationStatus.CertifiedInvalid
                        ? "At least one supplied injectivity obligation is proven invalid."
                        : "At least one obligation is missing or unresolved; the complete domain is not certified.");
            return new CertificationEvidence(CertificationSubcertificate.GeometryValid, status, diagnostic);
        }

        private static void Check(IList<CertificationStatus> statuses, int expectedCount, string label,
            ref bool invalid, ref bool unknown)
        {
            if (statuses == null || statuses.Count != expectedCount)
            {
                unknown = true;
                return;
            }
            for (int i = 0; i < statuses.Count; i++)
            {
                if (statuses[i] == CertificationStatus.CertifiedInvalid) invalid = true;
                else if (statuses[i] != CertificationStatus.CertifiedValid) unknown = true;
            }
        }
    }
}
