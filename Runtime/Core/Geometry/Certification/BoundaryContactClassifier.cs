using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ContactDimension
    {
        Point = 0,
        Curve = 1,
        Area = 2
    }

    public enum ContactPlaneRelation
    {
        Transverse = 0,
        Coplanar = 1,
        ParallelDisjoint = 2
    }

    public enum ContactFeature
    {
        Vertex = 0,
        Edge = 1,
        Face = 2,
        Unknown = 3
    }

    public enum OutwardNormalRelation
    {
        Same = 0,
        Opposite = 1,
        NotApplicable = 2,
        Unknown = 3
    }

    public enum BoundaryContactClass
    {
        PointContact = 0,
        EdgeContact = 1,
        FaceContact = 2,
        CoplanarOverlap = 3,
        TransverseIntersection = 4,
        CoincidentPatch = 5,
        InteriorFaceSubdivisionWitness = 6,
        Unknown = 7
    }

    public enum BoundaryRelation
    {
        Disjoint = 0,
        Contact = 1,
        MixedContact = 2,
        Unknown = 3
    }

    public enum MaterialRelation
    {
        Separated = 0,
        Touching = 1,
        PositiveVolumeOverlap = 2,
        Unknown = 3
    }

    /// <summary>One exact triangle-pair witness. PatchCount is deliberately a triangle-pair count.</summary>
    public sealed class BoundaryContactPatch
    {
        private readonly ExactVector3[] witnessPoints;
        public TopologyId FaceIdA { get; private set; }
        public TopologyId FaceIdB { get; private set; }
        public int TriangleIndexA { get; private set; }
        public int TriangleIndexB { get; private set; }
        public ExactIntersectionKind ExactIntersectionKind { get; private set; }
        public ContactDimension Dimension { get; private set; }
        public ContactPlaneRelation PlaneRelation { get; private set; }
        public ContactFeature FeatureA { get; private set; }
        public ContactFeature FeatureB { get; private set; }
        public OutwardNormalRelation OutwardNormalRelation { get; private set; }
        public BoundaryContactClass Classification { get; private set; }
        public IReadOnlyList<ExactVector3> ExactWitnessPoints { get { return Array.AsReadOnly(witnessPoints); } }
        public string Diagnostic { get; private set; }

        internal BoundaryContactPatch(TopologyId faceA, TopologyId faceB, int triangleA, int triangleB,
            ExactIntersectionResult intersection, ContactDimension dimension, ContactPlaneRelation planeRelation,
            ContactFeature featureA, ContactFeature featureB, OutwardNormalRelation normalRelation,
            BoundaryContactClass classification, string diagnostic)
        {
            FaceIdA = faceA; FaceIdB = faceB; TriangleIndexA = triangleA; TriangleIndexB = triangleB;
            ExactIntersectionKind = intersection.Kind; Dimension = dimension; PlaneRelation = planeRelation;
            FeatureA = featureA; FeatureB = featureB; OutwardNormalRelation = normalRelation;
            Classification = classification; Diagnostic = diagnostic ?? string.Empty;
            witnessPoints = new ExactVector3[intersection.Points.Count];
            for (int i = 0; i < witnessPoints.Length; i++) witnessPoints[i] = intersection.Points[i];
        }
    }

    public sealed class ContactRelationReport
    {
        private readonly List<BoundaryContactPatch> patches;
        private readonly List<string> diagnostics;
        private readonly List<BRepContactChainMapping> bRepContactMappings;
        public IReadOnlyList<BRepContactChainMapping> BRepContactMappings { get { return bRepContactMappings.AsReadOnly(); } }
        public CertificationStatus ClassificationStatus { get; private set; }
        public BoundaryRelation BoundaryRelation { get; private set; }
        public MaterialRelation MaterialRelation { get; private set; }
        public IReadOnlyList<BoundaryContactPatch> Patches { get { return patches.AsReadOnly(); } }
        public IReadOnlyList<string> Diagnostics { get { return diagnostics.AsReadOnly(); } }
        public long CandidatePairCount { get; private set; }
        public long TestedPairCount { get; private set; }
        public bool ResourceLimitReached { get; private set; }
        /// <summary>Exact nesting precondition reports reused by downstream SolidRegion relation analysis.</summary>
        public ShellNestingReport NestingReportA { get; private set; }
        public ShellNestingReport NestingReportB { get; private set; }
        public string Summary { get; private set; }

        internal ContactRelationReport(CertificationStatus status, BoundaryRelation boundary,
            MaterialRelation material, List<BoundaryContactPatch> patches, long candidates,
            long tested, bool resourceLimitReached, List<string> diagnostics,
            ShellNestingReport nestingReportA = null, ShellNestingReport nestingReportB = null,
            List<BRepContactChainMapping> bRepContactMappings = null)
        {
            ClassificationStatus = status; BoundaryRelation = boundary; MaterialRelation = material;
            this.patches = patches ?? new List<BoundaryContactPatch>();
            this.diagnostics = diagnostics ?? new List<string>();
            this.bRepContactMappings = bRepContactMappings ?? new List<BRepContactChainMapping>();
            CandidatePairCount = candidates; TestedPairCount = tested;
            ResourceLimitReached = resourceLimitReached;
            NestingReportA = nestingReportA;
            NestingReportB = nestingReportB;
            Summary = status + ": boundary=" + boundary + "; material=" + material +
                "; patches=" + this.patches.Count + "; candidates=" + candidates +
                "; tested=" + tested + (resourceLimitReached ? "; resource-limit" : string.Empty) +
                (this.diagnostics.Count == 0 ? string.Empty : "; " + string.Join(" | ", this.diagnostics.ToArray()));
        }

        /// <summary>
        /// Returns a copy of this report with exact downstream B-Rep chain mappings attached.
        /// The original classifier evidence and strict penetration result are not modified.
        /// </summary>
        public ContactRelationReport WithBRepContactMappings(IEnumerable<BRepContactChainMapping> mappings)
        {
            if (mappings == null) throw new ArgumentNullException(nameof(mappings));
            var copy = new List<BRepContactChainMapping>();
            foreach (BRepContactChainMapping mapping in mappings)
            {
                if (mapping == null) throw new ArgumentException("B-Rep mapping collection contains null.", nameof(mappings));
                copy.Add(mapping);
            }
            return new ContactRelationReport(ClassificationStatus, BoundaryRelation, MaterialRelation,
                new List<BoundaryContactPatch>(patches), CandidatePairCount, TestedPairCount,
                ResourceLimitReached, new List<string>(diagnostics), NestingReportA, NestingReportB, copy);
        }
    }

    /// <summary>
    /// Exact boundary contact classification for two different SolidRegions. This is diagnostic and
    /// Boolean-relation orchestration only; it does not relax ExactMeshPenetrationValidator.ValidatePair.
    /// </summary>
    public static class BoundaryContactClassifier
    {
        private struct ExactBounds
        {
            public ExactRational MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        }

        public static ContactRelationReport ClassifyPair(HalfEdgeMesh meshA, ShellNestingExpectation nestingA,
            HalfEdgeMesh meshB, ShellNestingExpectation nestingB, long maximumPairTests = 2000000L)
        {
            return ClassifyPair(meshA, ExactAffineTransform3.Identity, nestingA,
                meshB, ExactAffineTransform3.Identity, nestingB, maximumPairTests);
        }

        public static ContactRelationReport ClassifyPair(HalfEdgeMesh meshA, ExactAffineTransform3 transformA,
            ShellNestingExpectation nestingA, HalfEdgeMesh meshB, ExactAffineTransform3 transformB,
            ShellNestingExpectation nestingB, long maximumPairTests = 2000000L)
        {
            if (meshA == null || meshB == null) throw new ArgumentNullException(meshA == null ? nameof(meshA) : nameof(meshB));
            if (maximumPairTests < 1L) throw new ArgumentOutOfRangeException(nameof(maximumPairTests));

            ShellNestingReport nestingReportA = null;
            ShellNestingReport nestingReportB = null;
            var patches = new List<BoundaryContactPatch>();
            var diagnostics = new List<string>();
            if (transformA.Determinant.IsZero || transformB.Determinant.IsZero)
            {
                diagnostics.Add("A singular affine transform collapses one of the SolidRegions.");
                return new ContactRelationReport(CertificationStatus.CertifiedInvalid,
                    BoundaryRelation.Unknown, MaterialRelation.Unknown, patches, 0L, 0L, false, diagnostics, nestingReportA, nestingReportB);
            }

            nestingReportA = ShellNestingValidator.Validate(meshA, transformA, nestingA);
            if (nestingReportA.Status != CertificationStatus.CertifiedValid)
            {
                diagnostics.Add("SolidRegion A shell-nesting precondition: " + nestingReportA.Summary);
                return new ContactRelationReport(nestingReportA.Status, BoundaryRelation.Unknown,
                    MaterialRelation.Unknown, patches, 0L, 0L, false, diagnostics, nestingReportA, nestingReportB);
            }
            nestingReportB = ShellNestingValidator.Validate(meshB, transformB, nestingB);
            if (nestingReportB.Status != CertificationStatus.CertifiedValid)
            {
                diagnostics.Add("SolidRegion B shell-nesting precondition: " + nestingReportB.Summary);
                return new ContactRelationReport(nestingReportB.Status, BoundaryRelation.Unknown,
                    MaterialRelation.Unknown, patches, 0L, 0L, false, diagnostics, nestingReportA, nestingReportB);
            }

            var trianglesA = new List<ExactMeshTriangleCell>();
            var trianglesB = new List<ExactMeshTriangleCell>();
            string errorA, errorB;
            bool triangulatedA = ExactMeshPenetrationValidator.TryTriangulate(meshA, transformA, trianglesA, out errorA);
            bool triangulatedB = ExactMeshPenetrationValidator.TryTriangulate(meshB, transformB, trianglesB, out errorB);
            if (!triangulatedA || !triangulatedB)
            {
                diagnostics.Add("Exact triangle conversion is unresolved: " +
                    (string.IsNullOrEmpty(errorA) ? errorB : errorA));
                return new ContactRelationReport(CertificationStatus.Unknown, BoundaryRelation.Unknown,
                    MaterialRelation.Unknown, patches, 0L, 0L, false, diagnostics, nestingReportA, nestingReportB);
            }

            if (trianglesA.Count == 0 || trianglesB.Count == 0)
            {
                diagnostics.Add("At least one SolidRegion has no exact triangle cells.");
                return new ContactRelationReport(CertificationStatus.Unknown, BoundaryRelation.Unknown,
                    MaterialRelation.Unknown, patches, 0L, 0L, false, diagnostics, nestingReportA, nestingReportB);
            }

            long candidates = 0L;
            long tested = 0L;
            for (int i = 0; i < trianglesA.Count; i++)
            {
                ExactMeshTriangleCell a = trianglesA[i];
                ExactBounds boundsA = Bounds(a);
                for (int j = 0; j < trianglesB.Count; j++)
                {
                    ExactMeshTriangleCell b = trianglesB[j];
                    if (!BoundsIntersect(boundsA, Bounds(b))) continue;
                    candidates++;
                    if (tested >= maximumPairTests)
                    {
                        diagnostics.Add("Exact triangle-pair budget exhausted; untested candidate contacts remain.");
                        return new ContactRelationReport(CertificationStatus.Unknown, BoundaryRelation.Unknown,
                            MaterialRelation.Unknown, patches, candidates, tested, true, diagnostics, nestingReportA, nestingReportB);
                    }
                    tested++;

                    ExactIntersectionResult intersection = ExactTriangleIntersection.Classify(
                        a.A, a.B, a.C, b.A, b.B, b.C);
                    if (intersection.IsEmpty) continue;
                    BoundaryContactPatch patch = ClassifyPatch(meshA, a, transformA, meshB, b,
                        transformB, intersection);
                    patches.Add(patch);
                    if (patch.Classification == BoundaryContactClass.Unknown)
                    {
                        diagnostics.Add("A non-empty exact triangle intersection could not be assigned a certified contact class: " +
                            patch.Diagnostic);
                        return new ContactRelationReport(CertificationStatus.Unknown, BoundaryRelation.Unknown,
                            MaterialRelation.Unknown, patches, candidates, tested, false, diagnostics, nestingReportA, nestingReportB);
                    }
                }
            }

            if (patches.Count == 0)
            {
                MeshTopologyExpectation topologyExpectationA;
                MeshTopologyExpectation topologyExpectationB;
                string topologyDiagnosticA, topologyDiagnosticB;
                bool topologyExpectationAValid = nestingA.TryBuildTopologyExpectation(out topologyExpectationA, out topologyDiagnosticA);
                bool topologyExpectationBValid = nestingB.TryBuildTopologyExpectation(out topologyExpectationB, out topologyDiagnosticB);
                if (!topologyExpectationAValid || !topologyExpectationBValid)
                {
                    diagnostics.Add("Could not build authoritative topology expectations: " +
                        topologyDiagnosticA + " | " + topologyDiagnosticB);
                    return new ContactRelationReport(CertificationStatus.Unknown, BoundaryRelation.Disjoint,
                        MaterialRelation.Unknown, patches, candidates, tested, false, diagnostics, nestingReportA, nestingReportB);
                }

                ExactMeshPenetrationReport penetration = ExactMeshPenetrationValidator.ValidatePair(
                    meshA, transformA, topologyExpectationA, meshB, transformB, topologyExpectationB, maximumPairTests);
                if (penetration.Status == CertificationStatus.CertifiedValid)
                {
                    diagnostics.Add("All cross-boundary triangle pairs are empty and strict bidirectional material containment proves separation.");
                    return new ContactRelationReport(CertificationStatus.CertifiedValid, BoundaryRelation.Disjoint,
                        MaterialRelation.Separated, patches, candidates, tested, false, diagnostics, nestingReportA, nestingReportB);
                }
                if (penetration.Status == CertificationStatus.CertifiedInvalid)
                {
                    diagnostics.Add("Boundaries are disjoint; the strict containment gate found a material overlap witness: " + penetration.Diagnostic);
                    return new ContactRelationReport(CertificationStatus.CertifiedValid, BoundaryRelation.Disjoint,
                        MaterialRelation.PositiveVolumeOverlap, patches, candidates, tested, false, diagnostics, nestingReportA, nestingReportB);
                }
                diagnostics.Add("Boundary scan is disjoint, but the strict material relation gate is unresolved: " + penetration.Diagnostic);
                return new ContactRelationReport(CertificationStatus.Unknown, BoundaryRelation.Disjoint,
                    MaterialRelation.Unknown, patches, candidates, tested, false, diagnostics, nestingReportA, nestingReportB);
            }

            BoundaryRelation boundaryRelation = AggregateBoundaryRelation(patches);
            MaterialRelation materialRelation = AggregateContactMaterialRelation(patches);
            diagnostics.Add("Full exact cross-boundary scan completed. Every stored patch is one exact triangle-pair witness, not a merged topological contact component.");
            return new ContactRelationReport(CertificationStatus.CertifiedValid, boundaryRelation,
                materialRelation, patches, candidates, tested, false, diagnostics, nestingReportA, nestingReportB);
        }

        private static BoundaryContactPatch ClassifyPatch(HalfEdgeMesh meshA, ExactMeshTriangleCell a,
            ExactAffineTransform3 transformA, HalfEdgeMesh meshB, ExactMeshTriangleCell b,
            ExactAffineTransform3 transformB, ExactIntersectionResult intersection)
        {
            ContactPlaneRelation plane = GetPlaneRelation(a, b);
            ContactDimension dimension = intersection.Kind == ExactIntersectionKind.Point
                ? ContactDimension.Point
                : (intersection.Kind == ExactIntersectionKind.Segment ? ContactDimension.Curve : ContactDimension.Area);

            ExactVector3 witness = GetWitness(intersection);
            // Feature classification is performed against the authored polygon face boundary, not
            // the temporary ear-clipping triangles. A triangulation diagonal is not a B-Rep edge.
            ContactFeature featureA = ClassifyFaceFeature(meshA, transformA, a.FaceIndex, witness);
            ContactFeature featureB = ClassifyFaceFeature(meshB, transformB, b.FaceIndex, witness);
            OutwardNormalRelation normalRelation = OutwardNormalRelation.NotApplicable;
            if (plane == ContactPlaneRelation.Coplanar)
            {
                int orientedDotSign = ExactVector3.Dot(a.Normal, b.Normal).Sign *
                    transformA.Determinant.Sign * transformB.Determinant.Sign;
                normalRelation = orientedDotSign > 0 ? OutwardNormalRelation.Same :
                    (orientedDotSign < 0 ? OutwardNormalRelation.Opposite : OutwardNormalRelation.Unknown);
            }

            BoundaryContactClass classification = BoundaryContactClass.Unknown;
            string diagnostic = "kind=" + intersection.Kind + "; plane=" + plane +
                "; featureA=" + featureA + "; featureB=" + featureB + "; outwardNormals=" + normalRelation + ".";

            if (intersection.Kind == ExactIntersectionKind.Point)
            {
                if (featureA == ContactFeature.Face && featureB == ContactFeature.Face)
                    classification = BoundaryContactClass.InteriorFaceSubdivisionWitness;
                else
                    classification = featureA != ContactFeature.Unknown && featureB != ContactFeature.Unknown
                        ? BoundaryContactClass.PointContact : BoundaryContactClass.Unknown;
            }
            else if (intersection.Kind == ExactIntersectionKind.Segment)
            {
                if (plane == ContactPlaneRelation.Transverse &&
                    featureA == ContactFeature.Face && featureB == ContactFeature.Face)
                    classification = BoundaryContactClass.TransverseIntersection;
                else if (featureA == ContactFeature.Face && featureB == ContactFeature.Face)
                    classification = BoundaryContactClass.InteriorFaceSubdivisionWitness;
                else if (featureA != ContactFeature.Unknown && featureB != ContactFeature.Unknown)
                    classification = BoundaryContactClass.EdgeContact;
            }
            else if (intersection.Kind == ExactIntersectionKind.Area)
            {
                if (plane == ContactPlaneRelation.Coplanar && normalRelation == OutwardNormalRelation.Opposite)
                    classification = BoundaryContactClass.FaceContact;
                else if (plane == ContactPlaneRelation.Coplanar && normalRelation == OutwardNormalRelation.Same)
                    classification = BoundaryContactClass.CoplanarOverlap;
            }
            else if (intersection.Kind == ExactIntersectionKind.Coincident)
            {
                if (plane == ContactPlaneRelation.Coplanar &&
                    (normalRelation == OutwardNormalRelation.Same || normalRelation == OutwardNormalRelation.Opposite))
                    classification = BoundaryContactClass.CoincidentPatch;
            }

            if (classification == BoundaryContactClass.Unknown)
                diagnostic += " The exact witness does not satisfy a certified MM1.2 feature relation.";
            return new BoundaryContactPatch(meshA.GetFace(a.FaceIndex).Id, meshB.GetFace(b.FaceIndex).Id,
                a.LocalTriangleIndex, b.LocalTriangleIndex, intersection, dimension, plane,
                featureA, featureB, normalRelation, classification, diagnostic);
        }

        private static ContactPlaneRelation GetPlaneRelation(ExactMeshTriangleCell a, ExactMeshTriangleCell b)
        {
            ExactVector3 normalCross = ExactVector3.Cross(a.Normal, b.Normal);
            if (normalCross.X.IsZero && normalCross.Y.IsZero && normalCross.Z.IsZero)
                return ExactVector3.Dot(a.Normal, b.A - a.A).IsZero
                    ? ContactPlaneRelation.Coplanar : ContactPlaneRelation.ParallelDisjoint;
            return ContactPlaneRelation.Transverse;
        }

        private static ExactVector3 GetWitness(ExactIntersectionResult intersection)
        {
            if (intersection.Points.Count == 0)
                return new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero);
            ExactVector3 sum = new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero);
            for (int i = 0; i < intersection.Points.Count; i++) sum += intersection.Points[i];
            return sum / new ExactRational(intersection.Points.Count);
        }

        private static ContactFeature ClassifyFaceFeature(HalfEdgeMesh mesh, ExactAffineTransform3 transform,
            int faceIndex, ExactVector3 point)
        {
            int[] vertexIndices = mesh.GetFaceVertexIndices(faceIndex);
            if (vertexIndices == null || vertexIndices.Length < 3) return ContactFeature.Unknown;
            var vertices = new ExactVector3[vertexIndices.Length];
            for (int i = 0; i < vertexIndices.Length; i++)
            {
                vertices[i] = transform.TransformPoint(ExactVector3.FromKernel(
                    mesh.GetVertex(vertexIndices[i]).Position));
                if (point.Equals(vertices[i])) return ContactFeature.Vertex;
            }

            for (int i = 0; i < vertices.Length; i++)
                if (PointOnSegment(point, vertices[i], vertices[(i + 1) % vertices.Length]))
                    return ContactFeature.Edge;

            // The point is already an exact witness on one triangulated cell of this face. If it
            // is not on an authored polygon boundary vertex/edge, it belongs to the B-Rep face
            // interior, even when it lies on an artificial ear-clipping diagonal.
            return ContactFeature.Face;
        }

        private static bool PointOnSegment(ExactVector3 point, ExactVector3 a, ExactVector3 b)
        {
            ExactVector3 edge = b - a;
            ExactVector3 offset = point - a;
            ExactVector3 cross = ExactVector3.Cross(edge, offset);
            if (!cross.X.IsZero || !cross.Y.IsZero || !cross.Z.IsZero) return false;
            return point.X >= Min(a.X, b.X) && point.X <= Max(a.X, b.X) &&
                point.Y >= Min(a.Y, b.Y) && point.Y <= Max(a.Y, b.Y) &&
                point.Z >= Min(a.Z, b.Z) && point.Z <= Max(a.Z, b.Z);
        }

        private static BoundaryRelation AggregateBoundaryRelation(List<BoundaryContactPatch> patches)
        {
            BoundaryContactClass? first = null;
            for (int i = 0; i < patches.Count; i++)
            {
                BoundaryContactClass classification = patches[i].Classification;
                if (classification == BoundaryContactClass.InteriorFaceSubdivisionWitness) continue;
                if (first.HasValue && first.Value != classification) return BoundaryRelation.MixedContact;
                first = classification;
            }
            // An all-artifact set means the triangle decomposition supplied no B-Rep feature
            // witness. Do not call it either contact or disjoint.
            return first.HasValue ? BoundaryRelation.Contact : BoundaryRelation.Unknown;
        }

        private static MaterialRelation AggregateContactMaterialRelation(List<BoundaryContactPatch> patches)
        {
            bool hasTouchingFaceWitness = false;
            bool hasUnresolvedPointOrEdge = false;
            for (int i = 0; i < patches.Count; i++)
            {
                BoundaryContactPatch patch = patches[i];
                if (patch.Classification == BoundaryContactClass.InteriorFaceSubdivisionWitness) continue;
                if (patch.Classification == BoundaryContactClass.TransverseIntersection ||
                    patch.Classification == BoundaryContactClass.CoplanarOverlap)
                    return MaterialRelation.PositiveVolumeOverlap;
                if (patch.Classification == BoundaryContactClass.CoincidentPatch)
                {
                    if (patch.OutwardNormalRelation == OutwardNormalRelation.Same)
                        return MaterialRelation.PositiveVolumeOverlap;
                    if (patch.OutwardNormalRelation == OutwardNormalRelation.Opposite)
                        hasTouchingFaceWitness = true;
                    else hasUnresolvedPointOrEdge = true;
                }
                else if (patch.Classification == BoundaryContactClass.FaceContact)
                    hasTouchingFaceWitness = true;
                else if (patch.Classification == BoundaryContactClass.PointContact ||
                    patch.Classification == BoundaryContactClass.EdgeContact)
                    hasUnresolvedPointOrEdge = true;
                else hasUnresolvedPointOrEdge = true;
            }

            // A complete scan containing only opposite-oriented area contacts proves a face-to-face
            // material-side separation witness. Point/edge-only cases stay UNKNOWN without local-cone proof.
            if (hasTouchingFaceWitness && !hasUnresolvedPointOrEdge) return MaterialRelation.Touching;
            return MaterialRelation.Unknown;
        }

        private static ExactBounds Bounds(ExactMeshTriangleCell triangle)
        {
            return new ExactBounds
            {
                MinX = triangle.MinX, MinY = triangle.MinY, MinZ = triangle.MinZ,
                MaxX = triangle.MaxX, MaxY = triangle.MaxY, MaxZ = triangle.MaxZ
            };
        }

        private static bool BoundsIntersect(ExactBounds a, ExactBounds b)
        {
            return a.MinX <= b.MaxX && a.MaxX >= b.MinX &&
                a.MinY <= b.MaxY && a.MaxY >= b.MinY &&
                a.MinZ <= b.MaxZ && a.MaxZ >= b.MinZ;
        }

        private static ExactRational Min(ExactRational a, ExactRational b) { return a <= b ? a : b; }
        private static ExactRational Max(ExactRational a, ExactRational b) { return a >= b ? a : b; }
    }
}
