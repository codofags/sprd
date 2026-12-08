using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using Ship.Model;

namespace SporeShipCreator
{
    public enum DocumentGeometryIssueCode
    {
        UnsupportedPartKind = 0,
        HullParameterMissing = 1,
        HullParameterInvalid = 2,
        HullSweepFailed = 3,
        HullRenderBakeFailed = 4,
        ModuleParameterInvalid = 5,
        ModuleGeometryBuildFailed = 6,
        SkeletonGraphInvalid = 7,
        TopologyExpectationUnavailable = 8
    }

    public sealed class DocumentGeometryIssue
    {
        public DocumentGeometryIssueCode Code { get; }
        public string PartId { get; }
        public string Message { get; }

        internal DocumentGeometryIssue(DocumentGeometryIssueCode code, string partId, string message)
        { Code = code; PartId = partId ?? string.Empty; Message = message ?? string.Empty; }

        public override string ToString() => Code + " [" + PartId + "]: " + Message;
    }

    /// <summary>
    /// A generated hull remains in its part-local coordinate system. WorldTransform is carried separately
    /// so downstream baking can apply the exact affine transform, including shear, without lossy TRS decomposition.
    /// </summary>
    public sealed class EvaluatedHullGeometry
    {
        public PartId PartId { get; }
        public AffineTransform3d WorldTransform { get; }
        public HullPartDocument SourceDocument { get; }
        public ParametricSweepResult Sweep { get; }
        public MeshTopologyExpectation TopologyExpectation { get; }
        /// <summary>Authoritative owner-scoped shell map for the known single-shell hull sweep contract.</summary>
        public ShellNestingExpectation ShellNestingExpectation { get; }
        /// <summary>Render-ready local-space payload. WorldTransform remains separate to preserve affine shear.</summary>
        public RenderMeshData RenderData { get; }

        internal EvaluatedHullGeometry(PartId partId, AffineTransform3d worldTransform,
            HullPartDocument sourceDocument, ParametricSweepResult sweep, RenderMeshData renderData)
        {
            PartId = partId; WorldTransform = worldTransform; SourceDocument = sourceDocument;
            Sweep = sweep; RenderData = renderData;
            // ParametricHullSweep has one simple closed section loop and closes both ends
            // (flat, inset, and pointed caps all preserve a disk topology): one outward sphere shell.
            TopologyExpectation = new MeshTopologyExpectation(new[] { 0 }, new[] { 1 });
            ShellNestingExpectation = DocumentSolidRegionExpectationFactory.CreateGeneratedSingleShell(
                sweep == null ? null : sweep.Topology, 0);
        }
    }

    public sealed class EvaluatedModuleGeometry
    {
        public PartId PartId { get; }
        public AffineTransform3d WorldTransform { get; }
        public HalfEdgeMesh Topology { get; }
        public RenderMeshData RenderData { get; }
        public bool EngineEnabled { get; }
        public IReadOnlyList<ShipMaterialRole> MaterialRoles { get; }
        public MeshTopologyExpectation TopologyExpectation { get; }
        /// <summary>Null means no authoritative shell identity map is available; certification stays UNKNOWN.</summary>
        public ShellNestingExpectation ShellNestingExpectation { get; }

        internal EvaluatedModuleGeometry(PartId partId, AffineTransform3d worldTransform,
            HalfEdgeMesh topology, RenderMeshData renderData, bool engineEnabled,
            IList<ShipMaterialRole> materialRoles = null, MeshTopologyExpectation topologyExpectation = null,
            ShellNestingExpectation shellNestingExpectation = null)
        {
            PartId = partId; WorldTransform = worldTransform; Topology = topology;
            RenderData = renderData; EngineEnabled = engineEnabled;
            var roleCopy = materialRoles == null ? new List<ShipMaterialRole>() : new List<ShipMaterialRole>(materialRoles);
            while (roleCopy.Count < (renderData == null ? 0 : renderData.SubmeshCount)) roleCopy.Add(ShipMaterialRole.PrimaryArmor);
            MaterialRoles = roleCopy.AsReadOnly();
            TopologyExpectation = topologyExpectation;
            ShellNestingExpectation = shellNestingExpectation;
        }
    }

    public sealed class DocumentGeometryBuildResult
    {
        private readonly IReadOnlyList<EvaluatedHullGeometry> hulls;
        private readonly IReadOnlyList<EvaluatedModuleGeometry> modules;
        private readonly IReadOnlyList<DocumentGeometryIssue> issues;
        public bool Succeeded { get; }
        public IReadOnlyList<EvaluatedHullGeometry> Hulls => hulls;
        public IReadOnlyList<EvaluatedModuleGeometry> Modules => modules;
        public IReadOnlyList<DocumentGeometryIssue> Issues => issues;
        public int SkippedNonHullPartCount { get; }
        /// <summary>Present only for a whole-ship SkeletonGraph build; contains the exact accepted assembly diagnostics.</summary>
        public SkeletonJunctionAssembly SkeletonAssembly { get; }
        /// <summary>
        /// v2.5 certification status for the produced final mesh data. Build success and mathematical
        /// certification are separate: unimplemented proof obligations remain UNKNOWN and therefore
        /// IsCertifiedForRelease remains false.
        /// </summary>
        public GeometryCertificationReport Certification { get; }
        public int SourceVersion { get; }
        public long SourceRevision { get; }
        public string SourceDocumentFingerprint { get; }
        public DocumentSolidRegionCertificationSet SolidRegionCertificates { get; }
        public IReadOnlyList<DocumentSolidRegionCertificationEntry> SolidRegionCertificationEntries
        { get { return SolidRegionCertificates.Entries; } }
        public CertificationStatus SolidRegionsStatus
        { get { return SolidRegionCertificates.Status; } }
        public bool IsSolidRegionCertified
        { get { return SolidRegionCertificates != null && SolidRegionCertificates.IsCertified; } }
        public bool IsCertifiedForRelease
        { get { return Succeeded && Issues.Count == 0 && Certification != null &&
            Certification.Status == CertificationStatus.CertifiedValid && IsSolidRegionCertified; } }

        internal DocumentGeometryBuildResult(List<EvaluatedHullGeometry> hulls,
            List<EvaluatedModuleGeometry> modules, List<DocumentGeometryIssue> issues,
            int skippedNonHullPartCount, bool succeeded, SkeletonJunctionAssembly skeletonAssembly = null,
            int sourceVersion = -1, long sourceRevision = -1L, string sourceDocumentFingerprint = null,
            IReadOnlyList<EvaluatedPart> sourceParts = null)
        {
            this.hulls = hulls.AsReadOnly(); this.modules = modules.AsReadOnly(); this.issues = issues.AsReadOnly();
            SkippedNonHullPartCount = skippedNonHullPartCount; Succeeded = succeeded;
            SkeletonAssembly = skeletonAssembly;
            SourceVersion = sourceVersion;
            SourceRevision = sourceRevision;
            SourceDocumentFingerprint = sourceDocumentFingerprint ?? string.Empty;
            SolidRegionCertificates = BuildSolidRegionCertificates(this.hulls, this.modules,
                sourceVersion, sourceRevision, SourceDocumentFingerprint);
            Certification = BuildV25Certification(this.hulls, this.modules, sourceParts);
        }

        private static DocumentSolidRegionCertificationSet BuildSolidRegionCertificates(
            IReadOnlyList<EvaluatedHullGeometry> hulls, IReadOnlyList<EvaluatedModuleGeometry> modules,
            int sourceVersion, long sourceRevision, string sourceDocumentFingerprint)
        {
            var entries = new List<DocumentSolidRegionCertificationEntry>(hulls.Count + modules.Count);
            for (int i = 0; i < hulls.Count; i++)
            {
                EvaluatedHullGeometry hull = hulls[i];
                HalfEdgeMesh mesh = hull == null || hull.Sweep == null ? null : hull.Sweep.Topology;
                entries.Add(BuildSolidRegionEntry(hull == null ? default(PartId) : hull.PartId,
                    "Hull", sourceVersion, sourceRevision, sourceDocumentFingerprint, mesh,
                    hull == null ? default(AffineTransform3d) : hull.WorldTransform,
                    hull == null ? null : hull.ShellNestingExpectation));
            }
            for (int i = 0; i < modules.Count; i++)
            {
                EvaluatedModuleGeometry module = modules[i];
                entries.Add(BuildSolidRegionEntry(module == null ? default(PartId) : module.PartId,
                    "Module", sourceVersion, sourceRevision, sourceDocumentFingerprint,
                    module == null ? null : module.Topology,
                    module == null ? default(AffineTransform3d) : module.WorldTransform,
                    module == null ? null : module.ShellNestingExpectation));
            }
            return new DocumentSolidRegionCertificationSet(entries);
        }

        private static DocumentSolidRegionCertificationEntry BuildSolidRegionEntry(PartId partId,
            string sourceLabel, int sourceVersion, long sourceRevision, string sourceDocumentFingerprint,
            HalfEdgeMesh mesh, AffineTransform3d worldTransform, ShellNestingExpectation expectation)
        {
            if (mesh == null)
                return new DocumentSolidRegionCertificationEntry(partId, sourceLabel, sourceVersion,
                    sourceRevision, sourceDocumentFingerprint, null, worldTransform, expectation, null,
                    "No canonical HalfEdge topology is available for this structural geometry part.");
            try
            {
                ExactAffineTransform3 exactTransform = ToExactTransform(worldTransform);
                SolidRegionCertificationReport report = SolidRegionCertificationValidator.Validate(
                    mesh, exactTransform, expectation);
                return new DocumentSolidRegionCertificationEntry(partId, sourceLabel, sourceVersion,
                    sourceRevision, sourceDocumentFingerprint, mesh, worldTransform, expectation, report, null);
            }
            catch (Exception exception)
            {
                return new DocumentSolidRegionCertificationEntry(partId, sourceLabel, sourceVersion,
                    sourceRevision, sourceDocumentFingerprint, mesh, worldTransform, expectation, null,
                    "SolidRegion certification could not complete: " + exception.Message);
            }
        }

        private sealed class CertificationMeshInput
        {
            public PartId PartId;
            public HalfEdgeMesh Mesh;
            public AffineTransform3d WorldTransform;
            public MeshTopologyExpectation TopologyExpectation;
            public string Label;
        }

        private static GeometryCertificationReport BuildV25Certification(
            IReadOnlyList<EvaluatedHullGeometry> hulls, IReadOnlyList<EvaluatedModuleGeometry> modules,
            IReadOnlyList<EvaluatedPart> sourceParts)
        {
            bool foundMesh = false;
            bool hasInvalid = false;
            bool hasUnknown = false;
            bool topologyInvalid = false;
            bool topologyUnknown = false;
            bool profileInvalid = false;
            bool profileUnknown = false;
            bool meshGeometryInvalid = false;
            bool meshGeometryUnknown = false;
            bool penetrationInvalid = false;
            bool penetrationUnknown = false;
            int testedPenetrationPairs = 0;
            int attachmentAncestorPairsUnknown = 0;
            int sourceHierarchyUnknownPairs = 0;
            long testedPenetrationTrianglePairs = 0L;
            int testedMeshes = 0;
            int testedTriangles = 0;
            int testedProfileTracks = 0;
            var diagnostics = new List<string>();
            var pairwiseMeshes = new List<CertificationMeshInput>();
            Dictionary<PartId, PartId?> parentByPartId = null;
            if (sourceParts != null)
            {
                parentByPartId = new Dictionary<PartId, PartId?>(sourceParts.Count);
                for (int partIndex = 0; partIndex < sourceParts.Count; partIndex++)
                {
                    EvaluatedPart sourcePart = sourceParts[partIndex];
                    if (sourcePart == null || sourcePart.Source == null ||
                        parentByPartId.ContainsKey(sourcePart.Source.Id))
                    {
                        parentByPartId = null;
                        diagnostics.Add("Source part hierarchy is incomplete or contains duplicate PartId values; parent/child penetration exclusions remain UNKNOWN.");
                        break;
                    }
                    parentByPartId.Add(sourcePart.Source.Id, sourcePart.Source.ParentId);
                }
            }

            Action<HalfEdgeMesh, string, MeshTopologyExpectation> validate = (mesh, label, expectation) =>
            {
                if (mesh == null) { hasUnknown = true; topologyUnknown = true; diagnostics.Add(label + ": mesh missing"); return; }
                foundMesh = true;
                try
                {
                    ExactMeshTopologyReport topology = ExactMeshTopologyValidator.Validate(mesh, expectation);
                    if (topology.Status == CertificationStatus.CertifiedInvalid) topologyInvalid = true;
                    else if (topology.Status == CertificationStatus.Unknown) topologyUnknown = true;
                    diagnostics.Add(label + " topology: " + topology.Summary);

                    ExactMeshGeometryReport geometry = ExactMeshIntersectionValidator.ValidateGeometry(mesh);
                    if (geometry.Status == CertificationStatus.CertifiedInvalid) meshGeometryInvalid = true;
                    else if (geometry.Status == CertificationStatus.Unknown) meshGeometryUnknown = true;
                    diagnostics.Add(label + " exact face geometry: " + geometry.Status + " — " + geometry.Diagnostic);

                    ExactMeshIntersectionReport exact = TriangleMeshIntersectionValidator.ValidateCertified(mesh);
                    testedMeshes++;
                    testedTriangles += exact.TriangleCount;
                    if (exact.Status == CertificationStatus.CertifiedInvalid) hasInvalid = true;
                    else if (exact.Status == CertificationStatus.Unknown) hasUnknown = true;
                    diagnostics.Add(label + ": " + exact.Status + " — " + exact.Diagnostic);
                }
                catch (Exception exception)
                {
                    // Both independent checks may have failed before producing a report.
                    // Never let an exception leave topology marked as implicitly resolved.
                    hasUnknown = true;
                    topologyUnknown = true;
                    meshGeometryUnknown = true;
                    diagnostics.Add(label + ": exact test could not complete — " + exception.Message);
                }
            };

            for (int i = 0; i < hulls.Count; i++)
            {
                EvaluatedHullGeometry hull = hulls[i];
                HalfEdgeMesh hullMesh = hull == null || hull.Sweep == null ? null : hull.Sweep.Topology;
                validate(hullMesh, "Hull[" + i + "]", hull == null ? null : hull.TopologyExpectation);
                if (hullMesh != null)
                    pairwiseMeshes.Add(new CertificationMeshInput { PartId = hull.PartId, Mesh = hullMesh,
                        WorldTransform = hull.WorldTransform, TopologyExpectation = hull.TopologyExpectation,
                        Label = "Hull[" + i + "]" });
                if (hull == null || hull.SourceDocument == null || hull.SourceDocument.ProfileKeys == null)
                {
                    profileUnknown = true;
                    diagnostics.Add("Hull[" + i + "] profile family: UNKNOWN — source profile track missing.");
                }
                else
                {
                    try
                    {
                        SweepProfileSimplicityReport profile = SweepProfileSimplicityCertificate.Validate(hull.SourceDocument.ProfileKeys);
                        testedProfileTracks++;
                        if (profile.Status == CertificationStatus.CertifiedInvalid) profileInvalid = true;
                        else if (profile.Status == CertificationStatus.Unknown) profileUnknown = true;
                        diagnostics.Add("Hull[" + i + "] profile family: " + profile.Status +
                            " — " + profile.Diagnostic + " [subintervals=" + profile.SubintervalsVisited +
                            ", predicates=" + profile.PredicateCount + "]");
                    }
                    catch (Exception exception)
                    {
                        profileUnknown = true;
                        diagnostics.Add("Hull[" + i + "] profile family: UNKNOWN — " + exception.Message);
                    }
                }
            }
            for (int i = 0; i < modules.Count; i++)
            {
                EvaluatedModuleGeometry module = modules[i];
                validate(module == null ? null : module.Topology, "Module[" + i + "]",
                    module == null ? null : module.TopologyExpectation);
                if (module != null && module.Topology != null)
                    pairwiseMeshes.Add(new CertificationMeshInput { PartId = module.PartId, Mesh = module.Topology,
                        WorldTransform = module.WorldTransform, TopologyExpectation = module.TopologyExpectation,
                        Label = "Module[" + i + "]" });
            }

            // Cross-object boundary intersections can be disproved or witnessed exactly even
            // before B-Rep shell expectations are wired. Disjoint boundaries alone are not enough
            // for PENETRATION_FREE, so those pairs intentionally remain UNKNOWN below.
            for (int i = 0; i < pairwiseMeshes.Count; i++)
            {
                for (int j = i + 1; j < pairwiseMeshes.Count; j++)
                {
                    CertificationMeshInput a = pairwiseMeshes[i];
                    CertificationMeshInput b = pairwiseMeshes[j];

                    // Attached ancestor/descendant parts have an explicit mating/attachment contract.
                    // The strict ValidatePair gate is intentionally boundary-disjoint + mutual-outside;
                    // applying it to an attached pair would mislabel an expected socket/spine overlap
                    // as CertifiedInvalid. Do not waive the pair: retain UNKNOWN until an exact
                    // attachment-aware relation certificate is available. This mirrors the assembly
                    // collision validator's ancestor/descendant exclusion.
                    if (parentByPartId == null ||
                        !TryGetAncestorRelation(a.PartId, b.PartId, parentByPartId, out bool ancestorRelated))
                    {
                        penetrationUnknown = true;
                        sourceHierarchyUnknownPairs++;
                        diagnostics.Add(a.Label + " <-> " + b.Label +
                            " boundary/containment: UNKNOWN — source parent hierarchy is unavailable or invalid; strict pair gate was not applied without attachment context.");
                        continue;
                    }
                    if (ancestorRelated)
                    {
                        penetrationUnknown = true;
                        attachmentAncestorPairsUnknown++;
                        diagnostics.Add(a.Label + " <-> " + b.Label +
                            " boundary/containment: UNKNOWN — ancestor/descendant attachment pair is governed by its attachment contract; exact attachment-aware material relation is not yet certified.");
                        continue;
                    }

                    try
                    {
                        ExactMeshPenetrationReport pair = ExactMeshPenetrationValidator.ValidatePair(
                            a.Mesh, ToExactTransform(a.WorldTransform), a.TopologyExpectation,
                            b.Mesh, ToExactTransform(b.WorldTransform), b.TopologyExpectation);
                        testedPenetrationPairs++;
                        testedPenetrationTrianglePairs += pair.TestedTrianglePairs;
                        if (pair.Status == CertificationStatus.CertifiedInvalid) penetrationInvalid = true;
                        else if (pair.Status == CertificationStatus.Unknown) penetrationUnknown = true;
                        diagnostics.Add(a.Label + " <-> " + b.Label + " boundary/containment: " +
                            pair.Status + " — " + pair.Diagnostic);
                    }
                    catch (Exception exception)
                    {
                        penetrationUnknown = true;
                        diagnostics.Add(a.Label + " <-> " + b.Label + " boundary/containment: UNKNOWN — " + exception.Message);
                    }
                }
            }
            if (pairwiseMeshes.Count < 2) penetrationUnknown = true;

            CertificationStatus selfIntersectionStatus = !foundMesh || hasUnknown
                ? (hasInvalid ? CertificationStatus.CertifiedInvalid : CertificationStatus.Unknown)
                : (hasInvalid ? CertificationStatus.CertifiedInvalid : CertificationStatus.CertifiedValid);
            if (!foundMesh) diagnostics.Add("No generated mesh was available for certification.");
            string selfIntersectionDiagnostic = "meshes=" + testedMeshes + ", triangles=" + testedTriangles +
                "; " + string.Join(" | ", diagnostics.ToArray());
            CertificationStatus topologyStatus = !foundMesh || topologyUnknown
                ? (topologyInvalid ? CertificationStatus.CertifiedInvalid : CertificationStatus.Unknown)
                : (topologyInvalid ? CertificationStatus.CertifiedInvalid : CertificationStatus.CertifiedValid);

            // GEOMETRY_VALID is established from the final represented meshes, not from a successful
            // render/build return code. The exact triangle path already requires finite coordinates,
            // positive exact face area, planar/simple polygon boundaries, successful exact
            // triangulation, and a complete exact pair pass. Continuous profile-family proofs are
            // additional required inputs for hulls; unresolved profiles keep this subcertificate UNKNOWN.
            CertificationStatus geometryStatus = meshGeometryInvalid || profileInvalid
                ? CertificationStatus.CertifiedInvalid
                : (testedMeshes == 0 || meshGeometryUnknown || profileUnknown
                    ? CertificationStatus.Unknown : CertificationStatus.CertifiedValid);
            CertificationStatus penetrationStatus = penetrationInvalid
                ? CertificationStatus.CertifiedInvalid
                : (penetrationUnknown || testedPenetrationPairs == 0
                    ? CertificationStatus.Unknown : CertificationStatus.CertifiedValid);
            string geometryDiagnostic = "Final-mesh exact geometry: meshes=" + testedMeshes +
                ", invalid=" + meshGeometryInvalid + ", unresolved=" + meshGeometryUnknown +
                "; profile simplicity: tracks=" + testedProfileTracks + ", unresolved=" + profileUnknown +
                "; S1 Sweep injectivity coverage, CAD/Gregory derivative bounds and continuous-surface Hausdorff transfer remain UNKNOWN.";

            return GeometryCertificationReport.Aggregate(new[]
            {
                new CertificationEvidence(CertificationSubcertificate.TopologyValid, topologyStatus,
                    "Exact combinatorial manifold checks and supplied shell-signature contracts are evaluated. Standard hull sweeps, closed nacelle lofts and connected SkeletonGraph regular neighborhoods have constructor-derived expectations; generic catalog parts remain UNKNOWN until their B-Rep expectations are supplied."),
                new CertificationEvidence(CertificationSubcertificate.GeometryValid, geometryStatus,
                    geometryDiagnostic + " Final-mesh geometry validity is separate from render-build success."),
                new CertificationEvidence(CertificationSubcertificate.SelfIntersectionFree, selfIntersectionStatus,
                    selfIntersectionDiagnostic),
                new CertificationEvidence(CertificationSubcertificate.PenetrationFree, penetrationStatus,
                    "Cross-object exact boundary pairs tested=" + testedPenetrationPairs +
                    ", triangle candidates tested=" + testedPenetrationTrianglePairs +
                    ", attachmentAncestorPairsUnknown=" + attachmentAncestorPairsUnknown +
                    ", sourceHierarchyUnknownPairs=" + sourceHierarchyUnknownPairs +
                    ", unresolved=" + penetrationUnknown +
                    "; independent pairs use the strict exact penetration gate; ancestor/descendant attachment pairs remain UNKNOWN until an attachment-aware exact relation proof exists."),
                new CertificationEvidence(CertificationSubcertificate.ClearanceValid, CertificationStatus.Unknown,
                    "Clearance transfer requires certified per-cell Hausdorff budgets and full pair coverage; this is not yet wired into this build gate.")
            });
        }

        private static bool TryGetAncestorRelation(PartId a, PartId b,
            Dictionary<PartId, PartId?> parentByPartId, out bool ancestorRelated)
        {
            ancestorRelated = false;
            if (parentByPartId == null || !parentByPartId.ContainsKey(a) || !parentByPartId.ContainsKey(b))
                return false;

            if (!TryIsAncestor(a, b, parentByPartId, out bool aIsAncestor) ||
                !TryIsAncestor(b, a, parentByPartId, out bool bIsAncestor))
                return false;

            ancestorRelated = aIsAncestor || bIsAncestor;
            return true;
        }

        private static bool TryIsAncestor(PartId possibleAncestor, PartId descendant,
            Dictionary<PartId, PartId?> parentByPartId, out bool isAncestor)
        {
            isAncestor = false;
            var visited = new HashSet<PartId>();
            PartId current = descendant;
            while (true)
            {
                if (!parentByPartId.TryGetValue(current, out PartId? parent)) return false;
                if (!parent.HasValue) return true;
                if (!visited.Add(parent.Value)) return false; // cycle in the source hierarchy
                if (parent.Value.Equals(possibleAncestor))
                {
                    isAncestor = true;
                    return true;
                }
                current = parent.Value;
            }
        }

        // Kept in DocumentGeometryBuildResult because BuildV25Certification lives in this class.
        // A private method on DocumentGeometryAdapter is not visible across the class boundary,
        // even though both classes are declared in the same source file and namespace.
        private static ExactAffineTransform3 ToExactTransform(AffineTransform3d transform)
        {
            return new ExactAffineTransform3(
                ExactRational.FromDouble(transform.M00), ExactRational.FromDouble(transform.M01), ExactRational.FromDouble(transform.M02),
                ExactRational.FromDouble(transform.M10), ExactRational.FromDouble(transform.M11), ExactRational.FromDouble(transform.M12),
                ExactRational.FromDouble(transform.M20), ExactRational.FromDouble(transform.M21), ExactRational.FromDouble(transform.M22),
                new ExactVector3(ExactRational.FromDouble(transform.Translation.X),
                    ExactRational.FromDouble(transform.Translation.Y), ExactRational.FromDouble(transform.Translation.Z)));
        }
    }

    /// <summary>
    /// Bridges ShipDocument to the existing M3 hull sweep and CAD module loft/render-bake pipeline.
    /// This is an adapter, not a second geometry implementation. Output includes validated topology and
    /// canonical RenderMeshData; exact affine transforms remain separate from local geometry. Unsupported
    /// part kinds and module schemas are explicitly reported rather than silently fabricated.
    /// </summary>
    public static class DocumentGeometryAdapter
    {
        public static DocumentGeometryBuildResult Build(EvaluatedShip ship, ParametricSweepOptions options = null)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
            if (ship.SkeletonGraph != null) return BuildSkeletonGraphDocument(ship, options);
            for (int i = 0; i < ship.Parts.Count; i++)
            {
                if (ship.Parts[i].Source.Params.SchemaId == "hull.skeleton-root.v1")
                {
                    var missingGraphIssues = new List<DocumentGeometryIssue>
                    {
                        new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                            ship.Parts[i].Source.Id.ToString(), "Skeleton root record is missing its authoritative SkeletonGraph. No generic hull/catalog fallback is permitted.")
                    };
                    return new DocumentGeometryBuildResult(new List<EvaluatedHullGeometry>(),
                        new List<EvaluatedModuleGeometry>(), missingGraphIssues, 0, false,
                        sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                }
            }
            var hulls = new List<EvaluatedHullGeometry>();
            var modules = new List<EvaluatedModuleGeometry>();
            var issues = new List<DocumentGeometryIssue>();
            int skipped = 0;

            for (int i = 0; i < ship.Parts.Count; i++)
            {
                EvaluatedPart part = ship.Parts[i];
                if (part.Source.Kind == PartKind.Module && part.Parameters.SchemaId == "module.nacelle.v1")
                {
                    HalfEdgeMesh moduleTopology;
                    RenderMeshData moduleRenderData;
                    bool engineEnabled;
                    string moduleError;
                    if (!DocumentNacelleGeometryBuilder.TryBuild(part, out moduleTopology,
                        out moduleRenderData, out engineEnabled, out moduleError))
                    {
                        issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                            part.Source.Id.ToString(), moduleError));
                        return new DocumentGeometryBuildResult(new List<EvaluatedHullGeometry>(),
                            new List<EvaluatedModuleGeometry>(), issues, skipped, false,
                            sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                    }
                    MeshTopologyExpectation nacelleTopologyExpectation = new MeshTopologyExpectation(new[] { 0 }, new[] { 1 });
                    ShellNestingExpectation nacelleShellExpectation =
                        DocumentSolidRegionExpectationFactory.CreateGeneratedSingleShell(moduleTopology, 0);
                    modules.Add(new EvaluatedModuleGeometry(part.Source.Id, part.WorldTransform,
                        moduleTopology, moduleRenderData, engineEnabled, DefaultMaterialRoles(moduleRenderData),
                        nacelleTopologyExpectation, nacelleShellExpectation));
                    continue;
                }
                if ((part.Source.Kind == PartKind.Module || part.Source.Kind == PartKind.Hull) &&
                    part.Parameters.SchemaId == ParametricPartDocumentParameters.SchemaId)
                {
                    if (!TryBuildCatalogPart(part, out HalfEdgeMesh catalogTopology,
                        out RenderMeshData catalogRenderData, out List<ShipMaterialRole> catalogRoles, out string catalogError))
                    {
                        issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                            part.Source.Id.ToString(), catalogError));
                        return new DocumentGeometryBuildResult(new List<EvaluatedHullGeometry>(),
                            new List<EvaluatedModuleGeometry>(), issues, skipped, false,
                            sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                    }
                    modules.Add(new EvaluatedModuleGeometry(part.Source.Id, part.WorldTransform,
                        catalogTopology, catalogRenderData, false, catalogRoles));
                    continue;
                }
                if (part.Source.Kind != PartKind.Hull)
                {
                    skipped++;
                    issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.UnsupportedPartKind,
                        part.Source.Id.ToString(), "Part kind/schema " + part.Source.Kind + "/" + part.Parameters.SchemaId +
                        " is not yet mapped to an existing geometry builder."));
                    continue;
                }

                HullPartDocument hullDocument;
                string error;
                if (!TryCreateHullDocument(part, out hullDocument, out error))
                {
                    issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.HullParameterInvalid,
                        part.Source.Id.ToString(), error));
                    return new DocumentGeometryBuildResult(new List<EvaluatedHullGeometry>(), new List<EvaluatedModuleGeometry>(), issues, skipped, false,
                        sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                }

                try
                {
                    ParametricSweepResult sweep = ParametricHullSweep.Build(hullDocument, options);
                    TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(sweep.Topology, true);
                    if (!report.IsValid)
                        throw new InvalidOperationException("Generated hull failed closed-manifold validation: " + report.ToSummary());

                    RenderMeshData renderData;
                    string bakeError;
                    if (!ParametricHullSweepRenderAdapter.TryBuildRenderData(sweep, out renderData, out bakeError))
                    {
                        issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.HullRenderBakeFailed,
                            part.Source.Id.ToString(), bakeError));
                        return new DocumentGeometryBuildResult(new List<EvaluatedHullGeometry>(), new List<EvaluatedModuleGeometry>(), issues, skipped, false,
                        sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                    }
                    hulls.Add(new EvaluatedHullGeometry(part.Source.Id, part.WorldTransform, hullDocument, sweep, renderData));
                }
                catch (Exception exception)
                {
                    issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.HullSweepFailed,
                        part.Source.Id.ToString(), exception.Message));
                    return new DocumentGeometryBuildResult(new List<EvaluatedHullGeometry>(), new List<EvaluatedModuleGeometry>(), issues, skipped, false,
                        sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                }
            }

            return new DocumentGeometryBuildResult(hulls, modules, issues, skipped, true,
                sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship),
                sourceParts: ship.Parts);
        }

        private static DocumentGeometryBuildResult BuildSkeletonGraphDocument(EvaluatedShip ship,
            ParametricSweepOptions options)
        {
            var hulls = new List<EvaluatedHullGeometry>();
            var modules = new List<EvaluatedModuleGeometry>();
            var issues = new List<DocumentGeometryIssue>();
            SkeletonGraphValidationResult graphValidation = SkeletonGraphValidator.Validate(ship.SkeletonGraph);
            if (!graphValidation.IsValid)
            {
                for (int i = 0; i < graphValidation.Issues.Count; i++)
                    issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.SkeletonGraphInvalid,
                        "skeletonGraph." + graphValidation.Issues[i].Path, graphValidation.Issues[i].Message));
                return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
            }
            if (ship.Parts.Count != 1 || ship.Parts[0].Source.Kind != PartKind.Hull ||
                ship.Parts[0].Source.ParentId.HasValue ||
                ship.Parts[0].Source.Params.SchemaId != "hull.skeleton-root.v1")
            {
                issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.UnsupportedPartKind,
                    "skeleton", "A SkeletonGraph document must currently contain exactly one unparented Hull root. Structural spans are authored by the SkeletonGraph, not duplicate Part entries."));
                return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
            }

            var branchIds = new List<string>();
            foreach (SkeletonJunction junction in ship.SkeletonGraph.Junctions.Values)
                if (junction.Kind == JunctionKind.Branch) branchIds.Add(junction.Id);
            if (branchIds.Count == 0)
            {
                issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                    "skeleton", "A SkeletonGraph whole-ship build requires at least one Branch junction."));
                return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
            }

            SkeletonJunctionAssembly assembly;
            string assemblyError;
            string assemblyPartId;
            if (branchIds.Count == 1)
            {
                string branchId = branchIds[0];
                int incidentSpanCount = 0;
                foreach (SkeletonSpan span in ship.SkeletonGraph.Spans.Values)
                    if (span.FromJunctionId == branchId || span.ToJunctionId == branchId) incidentSpanCount++;
                if (incidentSpanCount != ship.SkeletonGraph.Spans.Count)
                {
                    issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                        "skeleton", "Single-station assembly requires every structural span to terminate at Branch '" + branchId + "'. Graph has " +
                        ship.SkeletonGraph.Spans.Count + " spans, but only " + incidentSpanCount + " are incident to that station."));
                    return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                }

                assemblyPartId = "skeleton." + branchId;
                if (!SkeletonJunctionAssemblyBuilder.TryBuild(ship.SkeletonGraph, branchId,
                    out assembly, out assemblyError, sweepOptions: options))
                {
                    issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                        assemblyPartId, assemblyError));
                    return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                }
            }
            else
            {
                assemblyPartId = "skeleton.multi-station";
                if (!SkeletonMultiJunctionAssemblyBuilder.TryBuild(ship.SkeletonGraph,
                    out assembly, out assemblyError, sweepOptions: options))
                {
                    issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                        assemblyPartId, assemblyError));
                    return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
                }
            }

            if (assembly == null || assembly.Mesh == null || assembly.RenderData == null)
            {
                issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                    assemblyPartId, "SkeletonGraph assembler returned no complete topology/render payload."));
                return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
            }

            TopologyValidationReport topology = HalfEdgeTopologyValidator.Validate(assembly.Mesh, true);
            if (!topology.IsValid)
            {
                issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                    assemblyPartId, "SkeletonGraph document geometry failed closed topology validation: " + topology.ToSummary()));
                return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
            }
            if (assembly.IntersectionValidation == null || !assembly.IntersectionValidation.IsValid)
            {
                issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.ModuleGeometryBuildFailed,
                    assemblyPartId, "SkeletonGraph document geometry has no passing triangle-intersection result."));
                return new DocumentGeometryBuildResult(hulls, modules, issues, 0, false,
                    sourceVersion: ship.SourceVersion, sourceRevision: ship.SourceRevision,
                        sourceDocumentFingerprint: DocumentGeometryFingerprint.ForEvaluatedShip(ship));
            }

            ShipMaterialRole[] slotRoles =
            {
                ShipMaterialRole.Structure,      // Multiway junction surface.
                ShipMaterialRole.PrimaryArmor,  // Main hull / bridge.
                ShipMaterialRole.SecondaryArmor,// Wings and fins.
                ShipMaterialRole.AccentArmor,   // Keel.
                ShipMaterialRole.BareMetal,     // Nacelles.
                ShipMaterialRole.Structure      // Pylons / booms.
            };
            var materialRoles = new List<ShipMaterialRole>(assembly.RenderData.SubmeshCount);
            for (int slot = 0; slot < assembly.RenderData.SubmeshCount; slot++)
                materialRoles.Add(slot < slotRoles.Length ? slotRoles[slot] : ShipMaterialRole.PrimaryArmor);

            EvaluatedPart root = ship.Parts[0];
            MeshTopologyExpectation skeletonTopologyExpectation;
            string skeletonTopologyReason;
            if (!SkeletonGraphTopologyExpectationBuilder.TryCreate(ship.SkeletonGraph,
                out skeletonTopologyExpectation, out skeletonTopologyReason))
                issues.Add(new DocumentGeometryIssue(DocumentGeometryIssueCode.TopologyExpectationUnavailable,
                    assemblyPartId, "B-Rep topology expectation remains UNKNOWN: " + skeletonTopologyReason));
            ShellNestingExpectation skeletonShellExpectation = null;
            if (skeletonTopologyExpectation != null && skeletonTopologyExpectation.Genera.Count == 1 &&
                skeletonTopologyExpectation.ShellOrientations.Count == 1 &&
                skeletonTopologyExpectation.ShellOrientations[0] == 1)
            {
                skeletonShellExpectation = DocumentSolidRegionExpectationFactory.CreateGeneratedSingleShell(
                    assembly.Mesh, skeletonTopologyExpectation.Genera[0]);
            }
            modules.Add(new EvaluatedModuleGeometry(root.Source.Id, root.WorldTransform,
                assembly.Mesh, assembly.RenderData, false, materialRoles, skeletonTopologyExpectation,
                skeletonShellExpectation));
            return new DocumentGeometryBuildResult(hulls, modules, issues, 0, true, assembly,
                ship.SourceVersion, ship.SourceRevision, DocumentGeometryFingerprint.ForEvaluatedShip(ship),
                ship.Parts);
        }

        private static bool TryBuildCatalogPart(EvaluatedPart part, out HalfEdgeMesh topology,
            out RenderMeshData renderData, out List<ShipMaterialRole> materialRoles, out string error)
        {
            topology = null; renderData = null; materialRoles = new List<ShipMaterialRole>(); error = string.Empty;
            if (!part.Parameters.TryGetValue("moduleId", out ParamValue idValue) || idValue.Kind != ParamValueKind.String)
            { error = "Parametric CAD part is missing its exact moduleId string."; return false; }
            string moduleId = idValue.AsString();
            List<ModuleGeometryPart> components = null;
            try
            {
                components = ParametricPartModule.BuildDocumentGeometryParts(moduleId, part.Parameters);
                var positions = new List<KernelVector3>();
                var faces = new List<HalfEdgeFaceInput>();
                int nextMaterialSlot = 0;
                for (int componentIndex = 0; componentIndex < components.Count; componentIndex++)
                {
                    HalfEdgeMesh source = components[componentIndex].Topology;
                    int vertexOffset = positions.Count;
                    for (int vertexIndex = 0; vertexIndex < source.VertexCount; vertexIndex++)
                        positions.Add(source.GetVertex(vertexIndex).Position);

                    int componentMaxMaterial = -1;
                    for (int faceIndex = 0; faceIndex < source.FaceCount; faceIndex++)
                    {
                        HalfEdgeFaceData face = source.GetFace(faceIndex);
                        int[] sourceLoop = source.GetFaceVertexIndices(faceIndex);
                        var loop = new int[sourceLoop.Length];
                        for (int corner = 0; corner < sourceLoop.Length; corner++)
                            loop[corner] = checked(vertexOffset + sourceLoop[corner]);
                        int materialSlot = checked(nextMaterialSlot + face.MaterialSlot);
                        if (face.MaterialSlot > componentMaxMaterial) componentMaxMaterial = face.MaterialSlot;
                        faces.Add(new HalfEdgeFaceInput(loop, materialSlot, face.PanelId,
                            face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
                    }
                    int componentSlotCount = componentMaxMaterial + 1;
                    ShipMaterialRole role = ShipMaterialLibrary.ResolveRole(components[componentIndex].PartId);
                    for (int slot = 0; slot < componentSlotCount; slot++) materialRoles.Add(role);
                    nextMaterialSlot = checked(nextMaterialSlot + componentSlotCount);
                }

                if (!HalfEdgeMeshBuilder.TryBuild(positions, faces, out topology,
                    out TopologyValidationReport report, out error)) return false;
                report = HalfEdgeTopologyValidator.Validate(topology, true);
                if (!report.IsValid)
                { error = "Merged multi-component CAD topology is not closed and manifold: " + report.ToSummary(); topology = null; return false; }
                if (!HalfEdgeMeshBaker.TryBuildRenderData(topology, out renderData, out error))
                { topology = null; return false; }
                while (materialRoles.Count < renderData.SubmeshCount) materialRoles.Add(ShipMaterialRole.PrimaryArmor);
                if (materialRoles.Count > renderData.SubmeshCount) materialRoles.RemoveRange(renderData.SubmeshCount, materialRoles.Count - renderData.SubmeshCount);
                return true;
            }
            catch (Exception exception)
            {
                topology = null; renderData = null; materialRoles.Clear();
                error = "Exact CAD module '" + (part.Parameters.TryGetValue("moduleId", out ParamValue id) && id.Kind == ParamValueKind.String ? id.AsString() : "(missing)") + "' failed: " + exception.Message;
                return false;
            }
            finally
            {
                if (components != null) ModuleGeometryUtility.DisposeGeometryParts(components);
            }
        }

        private static List<ShipMaterialRole> DefaultMaterialRoles(RenderMeshData renderData)
        {
            int count = renderData == null ? 0 : renderData.SubmeshCount;
            var roles = new List<ShipMaterialRole>(count);
            for (int i = 0; i < count; i++) roles.Add(ShipMaterialRole.PrimaryArmor);
            return roles;
        }

        private static bool TryCreateHullDocument(EvaluatedPart part, out HullPartDocument result, out string error)
        {
            result = null; error = string.Empty;
            ParamBlock p = part.Parameters;
            double length, sidesValue, segmentsValue, bevel, twistDegrees;
            if (!TryFloat(p, "length", out length) || !TryInteger(p, "profileSides", out sidesValue) ||
                !TryInteger(p, "spineSegments", out segmentsValue))
            {
                error = "Required hull parameters length, profileSides or spineSegments are missing or have the wrong type.";
                return false;
            }
            if (!TryFloat(p, "bevel", out bevel)) bevel = 0d;
            if (!TryFloat(p, "twistDegrees", out twistDegrees)) twistDegrees = 0d;
            int sides = (int)sidesValue;
            int spineSegments = (int)segmentsValue;
            if (length <= 0d || length > 500d || sides < 4 || sides > 64 || spineSegments < 2 || spineSegments > 512)
            {
                error = "Hull dimensions are outside the supported schema range.";
                return false;
            }

            string capStart = GetString(p, "capStart", "flat");
            string capEnd = GetString(p, "capEnd", "flat");
            HullCapMode startCap, endCap;
            if (!TryCap(capStart, out startCap) || !TryCap(capEnd, out endCap))
            {
                error = "capStart or capEnd has an unsupported value.";
                return false;
            }

            ParamSpline spline = GetSpline(p, "spine");
            if (spline == null || spline.Points.Count < 2)
            {
                error = "Hull spine must contain at least two control points.";
                return false;
            }
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            for (int i = 0; i < spline.Points.Count; i++)
            {
                double z = spline.Points[i].Position.Z;
                if (z < minZ) minZ = (float)z;
                if (z > maxZ) maxZ = (float)z;
            }
            float zRange = maxZ - minZ;
            if (!MathFinite.IsFinite(zRange) || zRange <= 1e-5f)
            {
                error = "Hull spine must have a non-zero extent along the ship's +Z/-Z longitudinal axis.";
                return false;
            }
            float zScale = (float)(length / zRange);
            var spinePoints = new List<float3>(spline.Points.Count);
            var twistKeys = new List<ScalarCurveKey>(spline.Points.Count);
            ParamCurve authoredTwist = GetCurve(p, "twistCurve");
            for (int i = 0; i < spline.Points.Count; i++)
            {
                ParamSplinePoint point = spline.Points[i];
                float3 position = new float3((float)point.Position.X, (float)point.Position.Y,
                    (float)((point.Position.Z - (minZ + maxZ) * 0.5d) * zScale));
                spinePoints.Add(position);
                float t = i / (float)(spline.Points.Count - 1);
                float twist = (float)point.Roll + math.radians((float)twistDegrees) * t;
                if (authoredTwist != null) twist += math.radians((float)Evaluate(authoredTwist, t));
                twistKeys.Add(new ScalarCurveKey(t, twist));
            }

            ParamProfileList profileList = GetProfileList(p, "profileKeys");
            if (profileList == null)
            {
                error = "profileKeys must contain at least two cross-section keys.";
                return false;
            }
            bool hasCornerBevel = false;
            bool noCornerBevel = false;
            for (int i = 0; i < profileList.Keys.Count; i++)
            {
                bool positive = profileList.Keys[i].CornerRadius > 1e-6;
                hasCornerBevel |= positive; noCornerBevel |= !positive;
            }
            if (hasCornerBevel && noCornerBevel)
            {
                error = "Profile cornerRadius cannot switch between zero and non-zero because the M3 sweep requires stable bevel topology across stations.";
                return false;
            }

            var profileKeys = new List<SectionProfileKey>(profileList.Keys.Count);
            for (int i = 0; i < profileList.Keys.Count; i++)
            {
                ParamProfileKey key = profileList.Keys[i];
                float cornerBevel = (float)Math.Max(bevel, key.CornerRadius);
                var corners = new ProfileCorner[sides];
                for (int c = 0; c < sides; c++)
                {
                    float angle = (math.PI * 2f * c) / sides;
                    float2 position = new float2(math.cos(angle) * (float)key.Size.X,
                        math.sin(angle) * (float)key.Size.Y);
                    corners[c] = new ProfileCorner(position, cornerBevel, true, 0);
                }
                try
                {
                    profileKeys.Add(new SectionProfileKey((float)key.T,
                        new SectionProfile("part." + part.Source.Id + ".profile." + i, corners)));
                }
                catch (Exception exception)
                {
                    error = "Invalid profile key " + i + ": " + exception.Message;
                    return false;
                }
            }

            ParamCurve scale = GetCurve(p, "scaleCurve");
            var scaleKeys = new List<Float2CurveKey>();
            if (scale == null)
            {
                scaleKeys.Add(new Float2CurveKey(0f, new float2(1f, 1f)));
                scaleKeys.Add(new Float2CurveKey(1f, new float2(1f, 1f)));
            }
            else
            {
                for (int i = 0; i < scale.Keys.Count; i++)
                {
                    float value = (float)scale.Keys[i].Value;
                    if (!MathFinite.IsFinite(value) || value <= 0f)
                    {
                        error = "scaleCurve values must be finite and positive.";
                        return false;
                    }
                    scaleKeys.Add(new Float2CurveKey((float)scale.Keys[i].T, new float2(value, value)));
                }
            }

            try
            {
                CatmullRomSpline path = new CatmullRomSpline(spinePoints);
                SectionProfileTrack profiles = new SectionProfileTrack(profileKeys);
                Float2Curve scaleCurve = new Float2Curve(scaleKeys);
                ScalarCurve twistCurve = new ScalarCurve(twistKeys);
                int previewRings = Math.Max(2, Math.Min(32, (int)Math.Ceiling(spineSegments / 2d)));
                int finalRings = Math.Max(previewRings, Math.Min(256, spineSegments));
                result = new HullPartDocument("ship-part-" + part.Source.Id, path, profiles, scaleCurve,
                    twistCurve, new float3(0f, 1f, 0f), startCap, endCap,
                    previewRings: previewRings, finalRings: finalRings,
                    maxSegmentLength: Math.Max(0.05f, (float)length / Math.Max(2, spineSegments)),
                    chordError: Math.Max(0.001f, (float)length * 0.001f));
                return true;
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        private static bool TryFloat(ParamBlock block, string key, out double value)
        {
            value = 0d;
            if (!block.Values.TryGetValue(key, out ParamValue parameter) || parameter.Kind != ParamValueKind.Float) return false;
            value = parameter.AsFloat(); return true;
        }

        private static bool TryInteger(ParamBlock block, string key, out double value)
        {
            value = 0d;
            if (!block.Values.TryGetValue(key, out ParamValue parameter) || parameter.Kind != ParamValueKind.Integer) return false;
            value = parameter.AsInteger(); return true;
        }


        private static string GetString(ParamBlock block, string key, string fallback)
        {
            return block.Values.TryGetValue(key, out ParamValue value) && value.Kind == ParamValueKind.String
                ? value.AsString() : fallback;
        }

        private static ParamSpline GetSpline(ParamBlock block, string key)
            => block.Values.TryGetValue(key, out ParamValue value) && value.Kind == ParamValueKind.Spline ? value.AsSpline() : null;
        private static ParamProfileList GetProfileList(ParamBlock block, string key)
            => block.Values.TryGetValue(key, out ParamValue value) && value.Kind == ParamValueKind.ProfileList ? value.AsProfileList() : null;
        private static ParamCurve GetCurve(ParamBlock block, string key)
            => block.Values.TryGetValue(key, out ParamValue value) && value.Kind == ParamValueKind.Curve ? value.AsCurve() : null;

        private static double Evaluate(ParamCurve curve, double t)
        {
            if (t <= curve.Keys[0].T) return curve.Keys[0].Value;
            if (t >= curve.Keys[curve.Keys.Count - 1].T) return curve.Keys[curve.Keys.Count - 1].Value;
            int upper = 1;
            while (upper < curve.Keys.Count && curve.Keys[upper].T < t) upper++;
            ParamCurveKey a = curve.Keys[upper - 1], b = curve.Keys[upper];
            double alpha = (t - a.T) / (b.T - a.T);
            return a.Value + (b.Value - a.Value) * alpha;
        }

        private static bool TryCap(string value, out HullCapMode mode)
        {
            switch (value)
            {
                case "flat": mode = HullCapMode.Flat; return true;
                case "inset": mode = HullCapMode.Inset; return true;
                case "pointed": mode = HullCapMode.Pointed; return true;
                default: mode = HullCapMode.Flat; return false;
            }
        }
    }
}
