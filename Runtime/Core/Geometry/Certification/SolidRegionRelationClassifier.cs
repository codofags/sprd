using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum SolidRegionInteriorRelation
    {
        Disjoint = 0,
        AContainedInB = 1,
        BContainedInA = 2,
        PositiveVolumeOverlap = 3,
        BoundaryTouching = 4,
        Mixed = 5,
        Equal = 6,
        Unknown = 7
    }

    /// <summary>Evidence for one source-shell control point classified against the opposite material region.</summary>
    public sealed class SolidRegionShellProbeEvidence
    {
        public ShellId SourceShellId { get; private set; }
        public TopologyId SourceControlVertexId { get; private set; }
        public bool SourceIsA { get; private set; }
        public ExactPointContainmentKind Kind { get; private set; }
        public int WindingNumber { get; private set; }
        public long RayDirectionIndex { get; private set; }
        public CertificationStatus Status { get; private set; }
        public string Diagnostic { get; private set; }

        internal SolidRegionShellProbeEvidence(bool sourceIsA, ShellId shellId,
            TopologyId controlVertexId, ExactPointContainmentReport report)
        {
            SourceIsA = sourceIsA;
            SourceShellId = shellId;
            SourceControlVertexId = controlVertexId;
            Kind = report == null ? ExactPointContainmentKind.Unknown : report.Kind;
            WindingNumber = report == null ? 0 : report.WindingNumber;
            RayDirectionIndex = report == null ? -1L : report.DirectionIndex;
            Status = report == null ? CertificationStatus.Unknown : report.Status;
            Diagnostic = report == null ? "No exact point-containment result was supplied." : report.Diagnostic;
        }
    }

    /// <summary>
    /// Exact geometric containment of one shell from A relative to one shell from B, in both directions.
    /// Region side is stored separately because ShellId values are scoped to their owning geometry record.
    /// </summary>
    public sealed class SolidRegionCrossShellRelationEvidence
    {
        public ShellId ShellA { get; private set; }
        public ShellId ShellB { get; private set; }
        public ShellNestingPairRelation AInsideB { get; private set; }
        public ShellNestingPairRelation BInsideA { get; private set; }
        public int WindingAInsideB { get; private set; }
        public int WindingBInsideA { get; private set; }
        public long RayDirectionAInsideB { get; private set; }
        public long RayDirectionBInsideA { get; private set; }
        public CertificationStatus Status { get; private set; }
        public string Diagnostic { get; private set; }

        internal SolidRegionCrossShellRelationEvidence(ShellId shellA, ShellId shellB,
            ShellPointContainmentReport aAgainstB, ShellPointContainmentReport bAgainstA)
        {
            ShellA = shellA;
            ShellB = shellB;
            AInsideB = ToRelation(aAgainstB);
            BInsideA = ToRelation(bAgainstA);
            WindingAInsideB = aAgainstB == null ? 0 : aAgainstB.WindingNumber;
            WindingBInsideA = bAgainstA == null ? 0 : bAgainstA.WindingNumber;
            RayDirectionAInsideB = aAgainstB == null ? -1L : aAgainstB.DirectionIndex;
            RayDirectionBInsideA = bAgainstA == null ? -1L : bAgainstA.DirectionIndex;
            Status = aAgainstB == null || bAgainstA == null
                ? CertificationStatus.Unknown
                : (aAgainstB.Status == CertificationStatus.CertifiedInvalid ||
                   bAgainstA.Status == CertificationStatus.CertifiedInvalid
                    ? CertificationStatus.CertifiedInvalid
                    : (aAgainstB.Status == CertificationStatus.CertifiedValid &&
                       bAgainstA.Status == CertificationStatus.CertifiedValid
                        ? CertificationStatus.CertifiedValid : CertificationStatus.Unknown));
            Diagnostic = "A-in-B=" + AInsideB + " (w=" + WindingAInsideB + ", ray=" + RayDirectionAInsideB + "); " +
                "B-in-A=" + BInsideA + " (w=" + WindingBInsideA + ", ray=" + RayDirectionBInsideA + "). " +
                (aAgainstB == null ? "Missing A/B result." : aAgainstB.Diagnostic) + " | " +
                (bAgainstA == null ? "Missing B/A result." : bAgainstA.Diagnostic);
        }

        private static ShellNestingPairRelation ToRelation(ShellPointContainmentReport report)
        {
            if (report == null || report.Status != CertificationStatus.CertifiedValid)
                return ShellNestingPairRelation.Unknown;
            if (report.Kind == ShellPointContainmentKind.InsideShell) return ShellNestingPairRelation.Inside;
            if (report.Kind == ShellPointContainmentKind.OutsideShell) return ShellNestingPairRelation.Outside;
            if (report.Kind == ShellPointContainmentKind.Boundary) return ShellNestingPairRelation.Boundary;
            return ShellNestingPairRelation.Unknown;
        }
    }

    /// <summary>
    /// Exact relation of two certified SolidRegions. In addition to material occupancy probes,
    /// this report records the complete cross-shell containment matrix. That second matrix is needed
    /// to compose a correct shell forest when one disjoint solid lies inside a cavity of the other.
    /// </summary>
    public sealed class SolidRegionRelationReport
    {
        private readonly List<SolidRegionShellProbeEvidence> probes;
        private readonly List<SolidRegionCrossShellRelationEvidence> crossShellRelations;
        public CertificationStatus ClassificationStatus { get; private set; }
        public BoundaryRelation BoundaryRelation { get; private set; }
        public SolidRegionInteriorRelation InteriorRelation { get; private set; }
        public MaterialRelation MaterialRelation { get; private set; }
        public ContactRelationReport BoundaryContact { get; private set; }
        public IReadOnlyList<SolidRegionShellProbeEvidence> ShellProbes { get { return probes.AsReadOnly(); } }
        public IReadOnlyList<SolidRegionCrossShellRelationEvidence> CrossShellRelations { get { return crossShellRelations.AsReadOnly(); } }
        public string Diagnostic { get; private set; }

        internal SolidRegionCertificationReport SourceCertificationA { get; private set; }
        internal SolidRegionCertificationReport SourceCertificationB { get; private set; }

        internal SolidRegionRelationReport(CertificationStatus status,
            BoundaryRelation boundaryRelation, SolidRegionInteriorRelation interiorRelation,
            MaterialRelation materialRelation, ContactRelationReport boundaryContact,
            List<SolidRegionShellProbeEvidence> shellProbes,
            List<SolidRegionCrossShellRelationEvidence> shellRelations,
            SolidRegionCertificationReport sourceA, SolidRegionCertificationReport sourceB,
            string diagnostic)
        {
            ClassificationStatus = status;
            BoundaryRelation = boundaryRelation;
            InteriorRelation = interiorRelation;
            MaterialRelation = materialRelation;
            BoundaryContact = boundaryContact;
            probes = shellProbes ?? new List<SolidRegionShellProbeEvidence>();
            crossShellRelations = shellRelations ?? new List<SolidRegionCrossShellRelationEvidence>();
            SourceCertificationA = sourceA;
            SourceCertificationB = sourceB;
            Diagnostic = diagnostic ?? string.Empty;
        }

        public string Summary
        {
            get
            {
                return ClassificationStatus + ": boundary=" + BoundaryRelation +
                    "; interior=" + InteriorRelation + "; material=" + MaterialRelation +
                    "; materialProbes=" + probes.Count + "; crossShellPairs=" + crossShellRelations.Count +
                    "; " + Diagnostic;
            }
        }
    }

    public static class SolidRegionRelationClassifier
    {
        public static SolidRegionRelationReport ClassifyPair(SolidRegionCertificationReport regionA,
            SolidRegionCertificationReport regionB, long maximumTrianglePairs = 2000000L,
            long maximumPointContainmentQueries = 100000L)
        {
            if (regionA == null) throw new ArgumentNullException(nameof(regionA));
            if (regionB == null) throw new ArgumentNullException(nameof(regionB));
            if (maximumTrianglePairs < 1L) throw new ArgumentOutOfRangeException(nameof(maximumTrianglePairs));
            if (maximumPointContainmentQueries < 1L) throw new ArgumentOutOfRangeException(nameof(maximumPointContainmentQueries));

            var materialProbes = new List<SolidRegionShellProbeEvidence>();
            var crossRelations = new List<SolidRegionCrossShellRelationEvidence>();
            if (regionA.Status == CertificationStatus.CertifiedInvalid ||
                regionB.Status == CertificationStatus.CertifiedInvalid)
                return Result(CertificationStatus.CertifiedInvalid, BoundaryRelation.Unknown,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, null, materialProbes,
                    crossRelations, regionA, regionB, "At least one input SolidRegion is certified invalid.");
            if (regionA.Status != CertificationStatus.CertifiedValid ||
                regionB.Status != CertificationStatus.CertifiedValid)
                return Result(CertificationStatus.Unknown, BoundaryRelation.Unknown,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, null, materialProbes,
                    crossRelations, regionA, regionB, "Both input SolidRegions must be fully certified before relation classification.");

            ContactRelationReport boundary = BoundaryContactClassifier.ClassifyPair(
                regionA.SourceMesh, regionA.SourceTransform, regionA.SourceExpectation,
                regionB.SourceMesh, regionB.SourceTransform, regionB.SourceExpectation,
                maximumTrianglePairs);

            if (boundary.ClassificationStatus == CertificationStatus.CertifiedInvalid)
                return Result(CertificationStatus.CertifiedInvalid, boundary.BoundaryRelation,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary, materialProbes,
                    crossRelations, regionA, regionB, "The MM1.2 boundary relation precondition is invalid: " + boundary.Summary);
            if (boundary.ClassificationStatus != CertificationStatus.CertifiedValid)
                return Result(CertificationStatus.Unknown, boundary.BoundaryRelation,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary, materialProbes,
                    crossRelations, regionA, regionB, "The MM1.2 exact boundary scan is unresolved: " + boundary.Summary);

            if (boundary.BoundaryRelation != BoundaryRelation.Disjoint)
            {
                if (boundary.MaterialRelation == MaterialRelation.PositiveVolumeOverlap)
                    return Result(CertificationStatus.CertifiedValid, boundary.BoundaryRelation,
                        SolidRegionInteriorRelation.PositiveVolumeOverlap, MaterialRelation.PositiveVolumeOverlap,
                        boundary, materialProbes, crossRelations, regionA, regionB,
                        "MM1.2 provided an exact transverse or same-side coplanar material-overlap witness.");
                if (boundary.MaterialRelation == MaterialRelation.Touching)
                    return Result(CertificationStatus.CertifiedValid, boundary.BoundaryRelation,
                        SolidRegionInteriorRelation.BoundaryTouching, MaterialRelation.Touching,
                        boundary, materialProbes, crossRelations, regionA, regionB,
                        "The complete boundary scan contains only certified opposite-oriented area-contact witnesses.");
                return Result(CertificationStatus.Unknown, boundary.BoundaryRelation,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary, materialProbes,
                    crossRelations, regionA, regionB,
                    "Point/edge/mixed boundary contact has no certified local material-cone relation in this MM1 version.");
            }

            ShellNestingPreparedData preparedA;
            ShellNestingPreparedData preparedB;
            CertificationStatus prepareStatusA;
            CertificationStatus prepareStatusB;
            string prepareDiagnosticA;
            string prepareDiagnosticB;
            bool preparedAValid = ShellNestingValidator.TryPrepare(regionA.SourceMesh,
                regionA.SourceTransform, regionA.SourceExpectation, out preparedA,
                out prepareStatusA, out prepareDiagnosticA);
            if (!preparedAValid)
                return Result(prepareStatusA, BoundaryRelation.Disjoint,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary,
                    materialProbes, crossRelations, regionA, regionB,
                    "Could not prepare region A for cross-shell relation tests: " + prepareDiagnosticA);

            bool preparedBValid = ShellNestingValidator.TryPrepare(regionB.SourceMesh,
                regionB.SourceTransform, regionB.SourceExpectation, out preparedB,
                out prepareStatusB, out prepareDiagnosticB);
            if (!preparedBValid)
                return Result(prepareStatusB, BoundaryRelation.Disjoint,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary,
                    materialProbes, crossRelations, regionA, regionB,
                    "Could not prepare region B for cross-shell relation tests: " + prepareDiagnosticB);

            // Bound exact ray queries deterministically before starting the cross-region matrix.
            // Each shell pair costs two shell-relative point queries; each shell adds one material query.
            long requiredQueries;
            try
            {
                requiredQueries = checked(2L * boundary.NestingReportA.Shells.Count *
                    boundary.NestingReportB.Shells.Count + boundary.NestingReportA.Shells.Count +
                    boundary.NestingReportB.Shells.Count);
            }
            catch (OverflowException)
            {
                return Unresolved("The cross-region point-containment query count overflowed its exact budget calculation.");
            }
            if (requiredQueries > maximumPointContainmentQueries)
                return Unresolved("The cross-region exact point-containment budget was exhausted before classification: required=" +
                    requiredQueries + ", limit=" + maximumPointContainmentQueries + ".");

            // Build complete geometric containment evidence between every shell of A and every shell of B.
            // This distinguishes a solid inside the other's cavity from a solid outside the other's outer shell.
            for (int i = 0; i < boundary.NestingReportA.Shells.Count; i++)
            {
                ShellNestingShellResult shellA = boundary.NestingReportA.Shells[i];
                int vertexA;
                if (!regionA.SourceMesh.TryGetVertexIndex(shellA.ControlVertexId, out vertexA))
                    return Unresolved("Region A shell control vertex is missing: " + shellA.ControlVertexId + ".");
                ExactVector3 pointA = regionA.SourceTransform.TransformPoint(
                    ExactVector3.FromKernel(regionA.SourceMesh.GetVertex(vertexA).Position));

                for (int j = 0; j < boundary.NestingReportB.Shells.Count; j++)
                {
                    ShellNestingShellResult shellB = boundary.NestingReportB.Shells[j];
                    int vertexB;
                    if (!regionB.SourceMesh.TryGetVertexIndex(shellB.ControlVertexId, out vertexB))
                        return Unresolved("Region B shell control vertex is missing: " + shellB.ControlVertexId + ".");
                    ExactVector3 pointB = regionB.SourceTransform.TransformPoint(
                        ExactVector3.FromKernel(regionB.SourceMesh.GetVertex(vertexB).Position));

                    ShellPointContainmentReport aAgainstB = ExactMeshPenetrationValidator.ClassifyPointAgainstPreparedShell(
                        pointA, preparedB.TrianglesByShell[shellB.Id],
                        preparedB.SignaturesByShell[shellB.Id].OrientationSign,
                        regionB.SourceTransform.Determinant.Sign);
                    ShellPointContainmentReport bAgainstA = ExactMeshPenetrationValidator.ClassifyPointAgainstPreparedShell(
                        pointB, preparedA.TrianglesByShell[shellA.Id],
                        preparedA.SignaturesByShell[shellA.Id].OrientationSign,
                        regionA.SourceTransform.Determinant.Sign);

                    var evidence = new SolidRegionCrossShellRelationEvidence(shellA.Id, shellB.Id,
                        aAgainstB, bAgainstA);
                    crossRelations.Add(evidence);
                    if (evidence.Status == CertificationStatus.CertifiedInvalid)
                        return Result(CertificationStatus.CertifiedInvalid, BoundaryRelation.Disjoint,
                            SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary,
                            materialProbes, crossRelations, regionA, regionB,
                            "A cross-region shell containment query produced a certified contradiction: " + evidence.Diagnostic);
                    if (evidence.AInsideB == ShellNestingPairRelation.Inside &&
                        evidence.BInsideA == ShellNestingPairRelation.Inside)
                        return Result(CertificationStatus.CertifiedInvalid, BoundaryRelation.Disjoint,
                            SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary,
                            materialProbes, crossRelations, regionA, regionB,
                            "Two closed boundary shells with disjoint boundaries cannot strictly contain one another: " + evidence.Diagnostic);
                    if (evidence.Status != CertificationStatus.CertifiedValid)
                        return Unresolved("A cross-region shell pair is unresolved: " + evidence.Diagnostic);
                }
            }

            // Merge per-shell triangles to preserve the existing global material-winding semantics.
            List<ExactMeshTriangleCell> targetTrianglesA = MergeShellTriangles(preparedA);
            List<ExactMeshTriangleCell> targetTrianglesB = MergeShellTriangles(preparedB);
            if (targetTrianglesA.Count == 0 || targetTrianglesB.Count == 0)
                return Unresolved("A prepared SolidRegion has no exact material triangles.");

            bool allAInsideB = true, allAOutsideB = true;
            bool allBInsideA = true, allBOutsideA = true;
            bool anyAInsideB = false, anyBInsideA = false;

            for (int i = 0; i < boundary.NestingReportA.Shells.Count; i++)
            {
                ShellNestingShellResult shell = boundary.NestingReportA.Shells[i];
                int vertexIndex;
                if (!regionA.SourceMesh.TryGetVertexIndex(shell.ControlVertexId, out vertexIndex))
                    return Unresolved("Shell A control vertex is missing: " + shell.ControlVertexId + ".");
                ExactVector3 point = regionA.SourceTransform.TransformPoint(
                    ExactVector3.FromKernel(regionA.SourceMesh.GetVertex(vertexIndex).Position));
                ExactPointContainmentReport report = ExactMeshPenetrationValidator.ClassifyPointAgainstPreparedMaterial(
                    point, targetTrianglesB, regionB.SourceTransform.Determinant.Sign);
                materialProbes.Add(new SolidRegionShellProbeEvidence(true, shell.Id, shell.ControlVertexId, report));
                if (report != null && report.Status == CertificationStatus.CertifiedInvalid)
                    return Result(CertificationStatus.CertifiedInvalid, BoundaryRelation.Disjoint,
                        SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary,
                        materialProbes, crossRelations, regionA, regionB,
                        "A shell material probe against B produced a certified winding contradiction: " + report.Diagnostic);
                if (!IsStrict(report)) return Unresolved("A shell material probe against B was not strictly classified: " + report.Diagnostic);
                bool inside = report.Kind == ExactPointContainmentKind.InsideMaterial;
                anyAInsideB |= inside;
                allAInsideB &= inside;
                allAOutsideB &= !inside;
            }

            for (int i = 0; i < boundary.NestingReportB.Shells.Count; i++)
            {
                ShellNestingShellResult shell = boundary.NestingReportB.Shells[i];
                int vertexIndex;
                if (!regionB.SourceMesh.TryGetVertexIndex(shell.ControlVertexId, out vertexIndex))
                    return Unresolved("Shell B control vertex is missing: " + shell.ControlVertexId + ".");
                ExactVector3 point = regionB.SourceTransform.TransformPoint(
                    ExactVector3.FromKernel(regionB.SourceMesh.GetVertex(vertexIndex).Position));
                ExactPointContainmentReport report = ExactMeshPenetrationValidator.ClassifyPointAgainstPreparedMaterial(
                    point, targetTrianglesA, regionA.SourceTransform.Determinant.Sign);
                materialProbes.Add(new SolidRegionShellProbeEvidence(false, shell.Id, shell.ControlVertexId, report));
                if (!IsStrict(report)) return Unresolved("B shell material probe against A was not strictly classified: " + report.Diagnostic);
                bool inside = report.Kind == ExactPointContainmentKind.InsideMaterial;
                anyBInsideA |= inside;
                allBInsideA &= inside;
                allBOutsideA &= !inside;
            }

            if (allAInsideB && allBInsideA)
                return Result(CertificationStatus.CertifiedInvalid, BoundaryRelation.Disjoint,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary, materialProbes,
                    crossRelations, regionA, regionB, "Mutual strict material containment contradicts disjoint compact boundaries.");

            if (allAInsideB && allBOutsideA)
                return Result(CertificationStatus.CertifiedValid, BoundaryRelation.Disjoint,
                    SolidRegionInteriorRelation.AContainedInB, MaterialRelation.PositiveVolumeOverlap,
                    boundary, materialProbes, crossRelations, regionA, regionB,
                    "Every connected shell boundary of A is inside B material; every shell boundary of B is outside A material.");

            if (allBInsideA && allAOutsideB)
                return Result(CertificationStatus.CertifiedValid, BoundaryRelation.Disjoint,
                    SolidRegionInteriorRelation.BContainedInA, MaterialRelation.PositiveVolumeOverlap,
                    boundary, materialProbes, crossRelations, regionA, regionB,
                    "Every connected shell boundary of B is inside A material; every shell boundary of A is outside B material.");

            if (allAOutsideB && allBOutsideA)
                return Result(CertificationStatus.CertifiedValid, BoundaryRelation.Disjoint,
                    SolidRegionInteriorRelation.Disjoint, MaterialRelation.Separated,
                    boundary, materialProbes, crossRelations, regionA, regionB,
                    "All shell boundaries are outside opposite material. Cross-shell evidence preserves geometric nesting in cavities/voids.");

            if (anyAInsideB || anyBInsideA)
                return Result(CertificationStatus.CertifiedValid, BoundaryRelation.Disjoint,
                    SolidRegionInteriorRelation.Mixed, MaterialRelation.PositiveVolumeOverlap,
                    boundary, materialProbes, crossRelations, regionA, regionB,
                    "Different connected shell components have different cross-region material relations; the pair is mixed. A complete cross-shell matrix is retained for downstream forest composition.");

            return Unresolved("The shell-probe matrix did not establish a complete material relation.");

            SolidRegionRelationReport Unresolved(string message)
            {
                return Result(CertificationStatus.Unknown, BoundaryRelation.Disjoint,
                    SolidRegionInteriorRelation.Unknown, MaterialRelation.Unknown, boundary,
                    materialProbes, crossRelations, regionA, regionB, message);
            }
        }

        private static List<ExactMeshTriangleCell> MergeShellTriangles(ShellNestingPreparedData prepared)
        {
            var result = new List<ExactMeshTriangleCell>();
            foreach (KeyValuePair<ShellId, List<ExactMeshTriangleCell>> item in prepared.TrianglesByShell)
                result.AddRange(item.Value);
            return result;
        }

        private static bool IsStrict(ExactPointContainmentReport report)
        {
            return report != null && report.Status == CertificationStatus.CertifiedValid &&
                (report.Kind == ExactPointContainmentKind.InsideMaterial ||
                 report.Kind == ExactPointContainmentKind.OutsideMaterial);
        }

        private static SolidRegionRelationReport Result(CertificationStatus status,
            BoundaryRelation boundary, SolidRegionInteriorRelation interior, MaterialRelation material,
            ContactRelationReport contact, List<SolidRegionShellProbeEvidence> probes,
            List<SolidRegionCrossShellRelationEvidence> crossRelations,
            SolidRegionCertificationReport sourceA, SolidRegionCertificationReport sourceB,
            string diagnostic)
        {
            return new SolidRegionRelationReport(status, boundary, interior, material, contact,
                probes, crossRelations, sourceA, sourceB, diagnostic);
        }
    }
}
