using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Independent obligations required before a mesh can be treated as one certified SolidRegion.</summary>
    public enum SolidRegionCertificationCheck
    {
        TransformNonsingular = 0,
        HalfEdgeStructure = 1,
        ExactFaceGeometry = 2,
        ExactSelfIntersectionFree = 3,
        ClosedTopologyAndShellIdentity = 4,
        ShellNestingForest = 5,
        MaterialOrientation = 6,
        MaterialOccupancy = 7
    }

    public sealed class SolidRegionCertificationEvidence
    {
        public SolidRegionCertificationCheck Check { get; private set; }
        public CertificationStatus Status { get; private set; }
        public string Diagnostic { get; private set; }

        internal SolidRegionCertificationEvidence(SolidRegionCertificationCheck check,
            CertificationStatus status, string diagnostic)
        {
            Check = check;
            Status = status;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>
    /// Domain-level SolidRegion certificate. It deliberately complements rather than replaces the
    /// legacy GeometryCertificationReport: assembly clearance is not a property of one SolidRegion,
    /// while shell nesting, material orientation and occupancy are.
    /// </summary>
    public sealed class SolidRegionCertificationReport
    {
        private readonly List<SolidRegionCertificationEvidence> evidence;
        public CertificationStatus Status { get; private set; }
        public IReadOnlyList<SolidRegionCertificationEvidence> Evidence { get { return evidence.AsReadOnly(); } }
        public ShellNestingReport ShellNesting { get; private set; }
        public ExactMeshGeometryReport ExactFaceGeometry { get; private set; }
        public ExactMeshIntersectionReport ExactSelfIntersection { get; private set; }
        public string Diagnostic { get; private set; }

        internal HalfEdgeMesh SourceMesh { get; private set; }
        internal ExactAffineTransform3 SourceTransform { get; private set; }
        internal ShellNestingExpectation SourceExpectation { get; private set; }

        internal SolidRegionCertificationReport(HalfEdgeMesh sourceMesh,
            ExactAffineTransform3 sourceTransform, ShellNestingExpectation sourceExpectation,
            List<SolidRegionCertificationEvidence> items, ShellNestingReport nesting,
            ExactMeshGeometryReport geometry, ExactMeshIntersectionReport selfIntersection)
        {
            SourceMesh = sourceMesh;
            SourceTransform = sourceTransform;
            SourceExpectation = sourceExpectation;
            evidence = items ?? new List<SolidRegionCertificationEvidence>();
            ShellNesting = nesting;
            ExactFaceGeometry = geometry;
            ExactSelfIntersection = selfIntersection;

            bool hasInvalid = false;
            bool hasUnknown = false;
            var parts = new List<string>(evidence.Count);
            for (int i = 0; i < evidence.Count; i++)
            {
                SolidRegionCertificationEvidence item = evidence[i];
                hasInvalid |= item.Status == CertificationStatus.CertifiedInvalid;
                hasUnknown |= item.Status == CertificationStatus.Unknown;
                parts.Add(item.Check + "=" + item.Status +
                    (string.IsNullOrEmpty(item.Diagnostic) ? string.Empty : " (" + item.Diagnostic + ")"));
            }
            Status = hasInvalid ? CertificationStatus.CertifiedInvalid :
                (hasUnknown ? CertificationStatus.Unknown : CertificationStatus.CertifiedValid);
            Diagnostic = Status + ": " + string.Join("; ", parts.ToArray());
        }

        public bool TryGet(SolidRegionCertificationCheck check,
            out SolidRegionCertificationEvidence item)
        {
            for (int i = 0; i < evidence.Count; i++)
            {
                if (evidence[i].Check == check)
                {
                    item = evidence[i];
                    return true;
                }
            }
            item = null;
            return false;
        }
    }

    /// <summary>
    /// Composes the already existing exact and HalfEdge validators into a SolidRegion-level gate.
    /// No predicate is reimplemented here. Missing ShellNestingExpectation remains UNKNOWN.
    /// </summary>
    public static class SolidRegionCertificationValidator
    {
        public static SolidRegionCertificationReport Validate(HalfEdgeMesh mesh,
            ShellNestingExpectation expectation)
        {
            return Validate(mesh, ExactAffineTransform3.Identity, expectation);
        }

        public static SolidRegionCertificationReport Validate(HalfEdgeMesh mesh,
            ExactAffineTransform3 transform, ShellNestingExpectation expectation,
            long maximumSelfIntersectionPairs = 2000000L)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (maximumSelfIntersectionPairs < 1L)
                throw new ArgumentOutOfRangeException(nameof(maximumSelfIntersectionPairs));

            var items = new List<SolidRegionCertificationEvidence>(8);
            CertificationStatus transformStatus = transform.Determinant.IsZero
                ? CertificationStatus.CertifiedInvalid : CertificationStatus.CertifiedValid;
            items.Add(new SolidRegionCertificationEvidence(
                SolidRegionCertificationCheck.TransformNonsingular, transformStatus,
                transformStatus == CertificationStatus.CertifiedValid
                    ? "Exact affine determinant is non-zero."
                    : "A singular affine transform collapses the represented three-dimensional region."));

            TopologyValidationReport halfEdge = null;
            try
            {
                // This is the structural pass. Closedness/orientation is resolved by exact B-Rep gates below.
                halfEdge = HalfEdgeTopologyValidator.Validate(mesh, requireClosed: false);
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.HalfEdgeStructure,
                    halfEdge.IsValid ? CertificationStatus.CertifiedValid : CertificationStatus.CertifiedInvalid,
                    halfEdge.ToSummary()));
            }
            catch (Exception exception)
            {
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.HalfEdgeStructure, CertificationStatus.Unknown,
                    "HalfEdge structural validation did not complete: " + exception.Message));
            }

            ExactMeshGeometryReport geometry = null;
            try
            {
                geometry = ExactMeshIntersectionValidator.ValidateGeometry(mesh);
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.ExactFaceGeometry, geometry.Status,
                    geometry.Diagnostic + " [faces=" + geometry.FaceCount + ", triangles=" + geometry.TriangleCount + "]"));
            }
            catch (Exception exception)
            {
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.ExactFaceGeometry, CertificationStatus.Unknown,
                    "Exact face geometry validation did not complete: " + exception.Message));
            }

            ExactMeshIntersectionReport selfIntersection = null;
            try
            {
                selfIntersection = TriangleMeshIntersectionValidator.ValidateCertified(mesh, maximumSelfIntersectionPairs);
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.ExactSelfIntersectionFree, selfIntersection.Status,
                    selfIntersection.Diagnostic + " [triangles=" + selfIntersection.TriangleCount +
                    ", candidates=" + selfIntersection.CandidatePairCount +
                    ", tested=" + selfIntersection.TestedPairCount + "]"));
            }
            catch (Exception exception)
            {
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.ExactSelfIntersectionFree, CertificationStatus.Unknown,
                    "Exact self-intersection validation did not complete: " + exception.Message));
            }

            ShellNestingReport nesting = null;
            try
            {
                nesting = ShellNestingValidator.Validate(mesh, transform, expectation,
                    maximumSelfIntersectionPairs);
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.ClosedTopologyAndShellIdentity, nesting.Status,
                    nesting.Summary + " The nesting preparation includes exact closed topology, complete face ownership and inter-shell boundary separation."));
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.ShellNestingForest, nesting.Status,
                    nesting.Summary));
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.MaterialOrientation, nesting.Status,
                    nesting.Status == CertificationStatus.CertifiedValid
                        ? "Every shell's exact signed-volume sign matches (-1)^Depth."
                        : nesting.Summary));
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.MaterialOccupancy, nesting.Status,
                    nesting.Status == CertificationStatus.CertifiedValid
                        ? "The disjoint nested shell forest with alternating orientation yields material winding 1 and void/exterior winding 0."
                        : "Material occupancy cannot be certified until the complete shell forest is certified. " + nesting.Summary));
            }
            catch (Exception exception)
            {
                CertificationStatus status = CertificationStatus.Unknown;
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.ClosedTopologyAndShellIdentity, status,
                    "Exact shell nesting validation did not complete: " + exception.Message));
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.ShellNestingForest, status,
                    "Exact shell nesting validation did not complete: " + exception.Message));
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.MaterialOrientation, status,
                    "Material orientation depends on an unresolved shell nesting report."));
                items.Add(new SolidRegionCertificationEvidence(
                    SolidRegionCertificationCheck.MaterialOccupancy, status,
                    "Material occupancy depends on an unresolved shell nesting report."));
            }

            return new SolidRegionCertificationReport(mesh, transform, expectation, items,
                nesting, geometry, selfIntersection);
        }
    }
}
