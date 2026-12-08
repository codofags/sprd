using System;
using System.Collections.Generic;
using UnityEngine;
using NUnit.Framework;
using Ship.Model;

namespace SporeShipCreator.Tests
{
    /// <summary>
    /// MM1.5 document/build integration regressions. These tests intentionally exercise the public
    /// ShipDocument -> DocumentEvaluator -> DocumentGeometryAdapter path, not private report helpers.
    /// </summary>
    public sealed class MM1DocumentCertificationIntegrationTests
    {
        [Test]
        public void GeneratedHull_ProducesExplicitSingleShellAndCertifiedSolidRegionReport()
        {
            EvaluatedShip ship = EvaluateHull(8d, 1501L, 1001UL);
            DocumentGeometryBuildResult build = DocumentGeometryAdapter.Build(ship);

            Assert.IsTrue(build.Succeeded, Issues(build));
            Assert.AreEqual(1, build.Hulls.Count);
            Assert.AreEqual(1, build.SolidRegionCertificationEntries.Count);
            Assert.NotNull(build.Hulls[0].ShellNestingExpectation);
            Assert.AreEqual(1, build.Hulls[0].ShellNestingExpectation.Bindings.Count);

            ShellNestingBinding binding = build.Hulls[0].ShellNestingExpectation.Bindings[0];
            Assert.AreEqual(1UL, binding.Id.Value);
            Assert.IsFalse(binding.ExpectedParentShellId.HasValue);
            Assert.AreEqual(0, binding.ExpectedGenus);
            Assert.AreEqual(build.Hulls[0].Sweep.Topology.FaceCount, binding.FaceIds.Count);

            DocumentSolidRegionCertificationEntry entry = build.SolidRegionCertificationEntries[0];
            Assert.AreEqual(ship.Parts[0].Source.Id, entry.PartId);
            Assert.AreEqual(CertificationStatus.CertifiedValid, entry.Status, entry.Diagnostic);
            Assert.AreEqual(CertificationStatus.CertifiedValid, build.SolidRegionsStatus, build.SolidRegionCertificates.Diagnostic);
            Assert.IsTrue(build.IsSolidRegionCertified);
            Assert.IsFalse(build.IsCertifiedForRelease,
                "One-region exact certification does not discharge the separate legacy/clearance obligations.");
        }

        [Test]
        public void GeneratedNacelle_UsesOwnerScopedSingleShellExpectation()
        {
            EvaluatedShip ship = EvaluateHullWithNacelle();
            DocumentGeometryBuildResult build = DocumentGeometryAdapter.Build(ship);

            Assert.IsTrue(build.Succeeded, Issues(build));
            Assert.AreEqual(1, build.Hulls.Count);
            Assert.AreEqual(1, build.Modules.Count);
            EvaluatedModuleGeometry module = build.Modules[0];
            Assert.NotNull(module.ShellNestingExpectation);
            Assert.AreEqual(1, module.ShellNestingExpectation.Bindings.Count);
            Assert.AreEqual(1UL, module.ShellNestingExpectation.Bindings[0].Id.Value);
            Assert.AreEqual(0, module.ShellNestingExpectation.Bindings[0].ExpectedGenus);

            Assert.AreEqual(2, build.SolidRegionCertificationEntries.Count);
            Assert.AreEqual(CertificationStatus.CertifiedValid,
                build.SolidRegionCertificationEntries[0].Status,
                build.SolidRegionCertificationEntries[0].Diagnostic);
            Assert.AreEqual(CertificationStatus.CertifiedValid,
                build.SolidRegionCertificationEntries[1].Status,
                build.SolidRegionCertificationEntries[1].Diagnostic);
        }

        [Test]
        public void CadLoft_NearPlanarBinary32SideQuadsAreSplitForExactBRepCertification()
        {
            const int pointCount = 24;
            const float radius = 0.3f;
            float[] stations = { -1.5f, -0.42f, 0.42f, 1.5f };
            float[] scales = { 1f, 1.035f, 1.035f, 1f };
            const string profileTopologyId = "test.nacelle.exact-planarity";
            var sections = new List<CadLoftSection>(stations.Length);

            for (int sectionIndex = 0; sectionIndex < stations.Length; sectionIndex++)
            {
                var points = new List<Vector2>(pointCount);
                for (int pointIndex = 0; pointIndex < pointCount; pointIndex++)
                {
                    double angle = Math.PI * 2d * pointIndex / pointCount;
                    points.Add(new Vector2(
                        (float)(Math.Cos(angle) * radius * scales[sectionIndex]),
                        (float)(Math.Sin(angle) * radius * scales[sectionIndex])));
                }

                Profile2D profile = Profile2D.Create(profileTopologyId, ProfileKind.Custom, points);
                sections.Add(new CadLoftSection(stations[sectionIndex], profile));
            }

            HalfEdgeMesh topology = CadLoft.BuildTopology(sections, new CadLoftOptions
            {
                closeEnds = true,
                closeStartCap = true,
                closeEndCap = true,
                subdivisionsPerSegment = 2,
                interpolation = CadLoftInterpolation.Linear,
                allowProfileResampling = false
            });

            ExactMeshGeometryReport exactGeometry = ExactMeshIntersectionValidator.ValidateGeometry(topology);
            Assert.AreEqual(CertificationStatus.CertifiedValid, exactGeometry.Status,
                "Tolerance-close but non-coplanar loft panels must be split into planar triangle faces before exact B-Rep certification. " +
                exactGeometry.Diagnostic);
            Assert.Greater(exactGeometry.TriangleCount, 0);
        }

        [Test]
        public void GenericCatalogGeometryWithoutAuthoritativeShellMap_RemainsUnknown()
        {
            EvaluatedShip ship = EvaluateCatalogRoot("body.saucer.v1", 1503L, 1003UL);
            DocumentGeometryBuildResult build = DocumentGeometryAdapter.Build(ship);

            Assert.IsTrue(build.Succeeded, Issues(build));
            Assert.AreEqual(1, build.Modules.Count);
            Assert.IsNull(build.Modules[0].ShellNestingExpectation,
                "A closed-looking catalog mesh must not receive fabricated persistent shell identity.");
            Assert.AreEqual(CertificationStatus.Unknown, build.SolidRegionsStatus, build.SolidRegionCertificates.Diagnostic);
            Assert.AreEqual(CertificationStatus.Unknown, build.SolidRegionCertificationEntries[0].Status);
            Assert.IsFalse(build.IsSolidRegionCertified);
            Assert.IsFalse(build.IsCertifiedForRelease);
        }

        [Test]
        public void DocumentGeometryBuild_EntriesAreSortedByStablePartId()
        {
            EvaluatedShip ship = EvaluateHullWithNacelle();
            DocumentGeometryBuildResult build = DocumentGeometryAdapter.Build(ship);

            Assert.IsTrue(build.Succeeded, Issues(build));
            Assert.AreEqual(2, build.SolidRegionCertificationEntries.Count);
            Assert.AreEqual(new PartId(0UL, 1UL), build.SolidRegionCertificationEntries[0].PartId);
            Assert.AreEqual(new PartId(0UL, 2UL), build.SolidRegionCertificationEntries[1].PartId);
            Assert.AreEqual(build.SourceDocumentFingerprint,
                build.SolidRegionCertificationEntries[0].SourceDocumentFingerprint);
            Assert.AreEqual(build.SourceDocumentFingerprint,
                build.SolidRegionCertificationEntries[1].SourceDocumentFingerprint);
        }

        [Test]
        public void SolidRegionCertificateFreshness_AcceptsExactSameSourceSnapshot()
        {
            EvaluatedShip ship = EvaluateHull(8d, 1505L, 1005UL);
            DocumentGeometryBuildResult build = DocumentGeometryAdapter.Build(ship);
            Assert.IsTrue(build.Succeeded, Issues(build));

            EvaluatedHullGeometry hull = build.Hulls[0];
            DocumentSolidRegionCertificationEntry entry = build.SolidRegionCertificationEntries[0];
            Assert.IsTrue(entry.IsFreshFor(ship.SourceVersion, ship.SourceRevision,
                build.SourceDocumentFingerprint, hull.Sweep.Topology, hull.WorldTransform,
                hull.ShellNestingExpectation));
        }

        [Test]
        public void SolidRegionCertificateFreshness_RejectsChangedDocumentRevision()
        {
            EvaluatedShip ship = EvaluateHull(8d, 1506L, 1006UL);
            DocumentGeometryBuildResult build = DocumentGeometryAdapter.Build(ship);
            EvaluatedHullGeometry hull = build.Hulls[0];
            DocumentSolidRegionCertificationEntry entry = build.SolidRegionCertificationEntries[0];

            Assert.IsFalse(entry.IsFreshFor(ship.SourceVersion, ship.SourceRevision + 1L,
                build.SourceDocumentFingerprint, hull.Sweep.Topology, hull.WorldTransform,
                hull.ShellNestingExpectation));
        }

        [Test]
        public void SolidRegionCertificateFreshness_RejectsChangedSourceIdentity()
        {
            EvaluatedShip first = EvaluateHull(8d, 1507L, 1007UL);
            EvaluatedShip second = EvaluateHull(8d, 1507L, 1008UL);
            DocumentGeometryBuildResult firstBuild = DocumentGeometryAdapter.Build(first);
            DocumentGeometryBuildResult secondBuild = DocumentGeometryAdapter.Build(second);
            EvaluatedHullGeometry hull = firstBuild.Hulls[0];
            DocumentSolidRegionCertificationEntry entry = firstBuild.SolidRegionCertificationEntries[0];

            Assert.AreNotEqual(firstBuild.SourceDocumentFingerprint, secondBuild.SourceDocumentFingerprint);
            Assert.IsFalse(entry.IsFreshFor(second.SourceVersion, second.SourceRevision,
                secondBuild.SourceDocumentFingerprint, hull.Sweep.Topology, hull.WorldTransform,
                hull.ShellNestingExpectation));
        }

        [Test]
        public void SolidRegionCertificateFreshness_RejectsChangedOpaqueSourceExtensionEvenWhenGeometryIsIdentical()
        {
            EvaluatedShip first = EvaluateHullWithExtension(8d, 1514L, 1014UL, new byte[] { 0x10, 0x20, 0x30 });
            EvaluatedShip second = EvaluateHullWithExtension(8d, 1514L, 1014UL, new byte[] { 0x10, 0x20, 0x31 });
            DocumentGeometryBuildResult firstBuild = DocumentGeometryAdapter.Build(first);
            DocumentGeometryBuildResult secondBuild = DocumentGeometryAdapter.Build(second);
            EvaluatedHullGeometry firstHull = firstBuild.Hulls[0];
            EvaluatedHullGeometry secondHull = secondBuild.Hulls[0];
            DocumentSolidRegionCertificationEntry entry = firstBuild.SolidRegionCertificationEntries[0];

            Assert.AreEqual(entry.TopologyFingerprint, secondBuild.SolidRegionCertificationEntries[0].TopologyFingerprint,
                "The opaque extension intentionally does not affect generated geometry.");
            Assert.AreNotEqual(firstBuild.SourceDocumentFingerprint, secondBuild.SourceDocumentFingerprint,
                "Every source extension payload must participate in the source snapshot fingerprint.");
            Assert.IsFalse(entry.IsFreshFor(second.SourceVersion, second.SourceRevision,
                secondBuild.SourceDocumentFingerprint, secondHull.Sweep.Topology,
                secondHull.WorldTransform, secondHull.ShellNestingExpectation));
            Assert.AreEqual(firstHull.Sweep.Topology.FaceCount, secondHull.Sweep.Topology.FaceCount);
        }

        [Test]
        public void SolidRegionCertificateFreshness_RejectsChangedWorldTransform()
        {
            EvaluatedShip ship = EvaluateHull(8d, 1508L, 1009UL);
            DocumentGeometryBuildResult build = DocumentGeometryAdapter.Build(ship);
            EvaluatedHullGeometry hull = build.Hulls[0];
            DocumentSolidRegionCertificationEntry entry = build.SolidRegionCertificationEntries[0];
            AffineTransform3d shifted = AffineTransform3d.FromLocal(new Transform3d(
                new Vector3d(1d, 0d, 0d), Quaterniond.Identity, new Vector3d(1d, 1d, 1d)));

            Assert.IsFalse(entry.IsFreshFor(ship.SourceVersion, ship.SourceRevision,
                build.SourceDocumentFingerprint, hull.Sweep.Topology, shifted,
                hull.ShellNestingExpectation));
        }

        [Test]
        public void SolidRegionCertificateFreshness_RejectsChangedShellIdentityMap()
        {
            EvaluatedShip ship = EvaluateHull(8d, 1509L, 1010UL);
            DocumentGeometryBuildResult build = DocumentGeometryAdapter.Build(ship);
            EvaluatedHullGeometry hull = build.Hulls[0];
            DocumentSolidRegionCertificationEntry entry = build.SolidRegionCertificationEntries[0];
            ShellNestingBinding original = hull.ShellNestingExpectation.Bindings[0];
            var changedMap = new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(77UL), new List<TopologyId>(original.FaceIds),
                    original.ExpectedParentShellId, original.ExpectedGenus)
            });

            Assert.IsFalse(entry.IsFreshFor(ship.SourceVersion, ship.SourceRevision,
                build.SourceDocumentFingerprint, hull.Sweep.Topology, hull.WorldTransform, changedMap));
        }

        [Test]
        public void SolidRegionCertificateFreshness_RejectsChangedTopologyFingerprint()
        {
            EvaluatedShip first = EvaluateHull(8d, 1510L, 1011UL);
            EvaluatedShip second = EvaluateHull(10d, 1510L, 1011UL);
            DocumentGeometryBuildResult firstBuild = DocumentGeometryAdapter.Build(first);
            DocumentGeometryBuildResult secondBuild = DocumentGeometryAdapter.Build(second);
            EvaluatedHullGeometry firstHull = firstBuild.Hulls[0];
            EvaluatedHullGeometry secondHull = secondBuild.Hulls[0];
            DocumentSolidRegionCertificationEntry entry = firstBuild.SolidRegionCertificationEntries[0];

            Assert.AreEqual(firstHull.Sweep.Topology.Revision, secondHull.Sweep.Topology.Revision,
                "This fixture intentionally relies on content fingerprint, not revision alone.");
            Assert.IsFalse(entry.IsFreshFor(first.SourceVersion, first.SourceRevision,
                firstBuild.SourceDocumentFingerprint, secondHull.Sweep.Topology,
                firstHull.WorldTransform, firstHull.ShellNestingExpectation));
        }

        [Test]
        public void DocumentAssemblyValidation_UsesSameGeometryCertificatesAndKeepsFloatClearanceUnknown()
        {
            EvaluatedShip ship = EvaluateHull(8d, 1511L, 1012UL);
            DocumentAssemblyGeometryValidationResult result = DocumentAssemblyGeometryValidator.Validate(ship);

            Assert.IsTrue(result.Succeeded, result.ToSummary() + " " + string.Join(" | ", Issues(result)));
            Assert.NotNull(result.Geometry);
            Assert.AreSame(result.Geometry.SolidRegionCertificates.Entries,
                result.Geometry.SolidRegionCertificationEntries,
                "The exposed entry list must be the exact immutable list held by the certificate set.");
            Assert.NotNull(result.MeshValidation);
            Assert.IsTrue(result.MeshValidation.IsValid, result.MeshValidation.ToDetailedSummary());
            Assert.AreEqual(DocumentCertificationCategoryStatus.NotRequired,
                result.CertificationSummary.InterRegionRelationStatus);
            Assert.AreEqual(DocumentCertificationCategoryStatus.Unknown,
                result.CertificationSummary.ClearanceStatus,
                "Unity float/tolerance clearance diagnostics are not an exact clearance certificate.");
            Assert.AreEqual(CertificationStatus.Unknown, result.CertificationSummary.Status);
            Assert.IsFalse(result.IsCertifiedForRelease);
        }

        [Test]
        public void DocumentAssemblyValidation_MultipleRegionsKeepInterRegionRelationUnknown()
        {
            EvaluatedShip ship = EvaluateHullWithNacelle();
            DocumentAssemblyGeometryValidationResult result = DocumentAssemblyGeometryValidator.Validate(ship);

            Assert.AreEqual(2, result.Geometry.SolidRegionCertificationEntries.Count);
            Assert.AreEqual(DocumentCertificationCategoryStatus.Unknown,
                result.CertificationSummary.InterRegionRelationStatus,
                "A float/tolerance assembly diagnostic is not an exact relation certificate for two SolidRegions.");
            Assert.AreEqual(DocumentCertificationCategoryStatus.Unknown,
                result.CertificationSummary.ClearanceStatus);
            Assert.AreEqual(CertificationStatus.Unknown, result.Geometry.Certification.Status,
                "The legacy penetration-free gate must leave an attached ancestor/descendant pair UNKNOWN until an attachment-aware exact relation proof exists. " +
                (result.Geometry.Certification == null ? "Legacy certification report is missing." : result.Geometry.Certification.Diagnostic));
            StringAssert.Contains("attachmentAncestorPairsUnknown=1", result.Geometry.Certification.Diagnostic,
                "The fixture must exercise exactly one owner/child attachment pair, not an unrelated UNKNOWN condition.");
            Assert.AreEqual(CertificationStatus.Unknown, result.CertificationSummary.Status,
                result.CertificationSummary.Diagnostic);
            Assert.IsFalse(result.IsCertifiedForRelease);
        }

        [Test]
        public void DocumentCertificationSummary_UnknownClearancePreventsReleasePass()
        {
            var summary = new DocumentCertificationSummary(
                DocumentCertificationCategoryStatus.CertifiedValid,
                DocumentCertificationCategoryStatus.CertifiedValid,
                DocumentCertificationCategoryStatus.CertifiedValid,
                DocumentCertificationCategoryStatus.NotRequired,
                DocumentCertificationCategoryStatus.Unknown,
                DocumentCertificationCategoryStatus.CertifiedValid);

            Assert.AreEqual(DocumentCertificationCategoryStatus.NotRequired,
                summary.InterRegionRelationStatus);
            Assert.AreEqual(DocumentCertificationCategoryStatus.Unknown, summary.ClearanceStatus);
            Assert.AreEqual(CertificationStatus.Unknown, summary.Status);
            Assert.IsFalse(summary.IsCertifiedForRelease);
        }

        [Test]
        public void DocumentCertificationSummary_CertifiedInvalidDominatesUnknown()
        {
            var summary = new DocumentCertificationSummary(
                DocumentCertificationCategoryStatus.CertifiedValid,
                DocumentCertificationCategoryStatus.Unknown,
                DocumentCertificationCategoryStatus.CertifiedInvalid,
                DocumentCertificationCategoryStatus.NotRequired,
                DocumentCertificationCategoryStatus.Unknown,
                DocumentCertificationCategoryStatus.CertifiedValid);

            Assert.AreEqual(CertificationStatus.CertifiedInvalid, summary.Status);
        }

        [Test]
        public void DocumentCertificationSummary_NotRequiredRemainsAnExplicitOutOfScopeCategory()
        {
            var summary = new DocumentCertificationSummary(
                DocumentCertificationCategoryStatus.CertifiedValid,
                DocumentCertificationCategoryStatus.CertifiedValid,
                DocumentCertificationCategoryStatus.CertifiedValid,
                DocumentCertificationCategoryStatus.NotRequired,
                DocumentCertificationCategoryStatus.CertifiedValid,
                DocumentCertificationCategoryStatus.CertifiedValid);

            Assert.AreEqual(DocumentCertificationCategoryStatus.NotRequired,
                summary.InterRegionRelationStatus);
            Assert.AreEqual(CertificationStatus.CertifiedValid, summary.Status);
        }

        private static EvaluatedShip EvaluateHull(double length, long revision, ulong seed)
        {
            PartId rootId = new PartId(0UL, 1UL);
            var values = new Dictionary<string, ParamValue>
            {
                ["length"] = ParamValue.FromFloat(length),
                ["profileSides"] = ParamValue.FromInteger(8),
                ["spineSegments"] = ParamValue.FromInteger(8)
            };
            var root = new Part(rootId, PartKind.Hull, null, Attachment.None,
                Transform3d.Identity, new ParamBlock("hull.v1", values));
            var document = new ShipDocument(1, seed, "mm1.5-test", Palette.Empty,
                rootId, new[] { root }, revision: revision);
            DocumentEvaluationResult evaluated = DocumentEvaluator.Evaluate(document);
            Assert.IsTrue(evaluated.Succeeded, evaluated.Message);
            return evaluated.Ship;
        }

        private static EvaluatedShip EvaluateHullWithExtension(double length, long revision, ulong seed, byte[] extension)
        {
            PartId rootId = new PartId(0UL, 1UL);
            var values = new Dictionary<string, ParamValue>
            {
                ["length"] = ParamValue.FromFloat(length),
                ["profileSides"] = ParamValue.FromInteger(8),
                ["spineSegments"] = ParamValue.FromInteger(8)
            };
            var extensions = new Dictionary<string, byte[]>
            {
                ["mm1.5-proof-payload"] = (byte[])extension.Clone()
            };
            var root = new Part(rootId, PartKind.Hull, null, Attachment.None,
                Transform3d.Identity, new ParamBlock("hull.v1", values, extensions));
            var document = new ShipDocument(1, seed, "mm1.5-extension-test", Palette.Empty,
                rootId, new[] { root }, revision: revision);
            DocumentEvaluationResult evaluated = DocumentEvaluator.Evaluate(document);
            Assert.IsTrue(evaluated.Succeeded, evaluated.Message);
            return evaluated.Ship;
        }

        private static EvaluatedShip EvaluateHullWithNacelle()
        {
            PartId rootId = new PartId(0UL, 1UL);
            PartId nacelleId = new PartId(0UL, 2UL);
            var hullValues = new Dictionary<string, ParamValue>
            {
                ["length"] = ParamValue.FromFloat(8d),
                ["profileSides"] = ParamValue.FromInteger(8),
                ["spineSegments"] = ParamValue.FromInteger(8)
            };
            var nacelleValues = new Dictionary<string, ParamValue>
            {
                ["length"] = ParamValue.FromFloat(3d),
                ["radius"] = ParamValue.FromFloat(0.3d)
            };
            var root = new Part(rootId, PartKind.Hull, null, Attachment.None,
                Transform3d.Identity, new ParamBlock("hull.v1", hullValues));
            var nacelle = new Part(nacelleId, PartKind.Module, rootId,
                new Attachment(AttachmentMode.OnSpine, t: 0.5d), Transform3d.Identity,
                new ParamBlock("module.nacelle.v1", nacelleValues));
            var document = new ShipDocument(1, 1013UL, "mm1.5-nacelle-test", Palette.Empty,
                rootId, new[] { root, nacelle }, revision: 1513L);
            DocumentEvaluationResult evaluated = DocumentEvaluator.Evaluate(document);
            Assert.IsTrue(evaluated.Succeeded, evaluated.Message);
            return evaluated.Ship;
        }

        private static EvaluatedShip EvaluateCatalogRoot(string moduleId, long revision, ulong seed)
        {
            PartId rootId = new PartId(0UL, 1UL);
            var root = new Part(rootId, PartKind.Hull, null, Attachment.None,
                Transform3d.Identity, ParametricPartDocumentParameters.CreateDefault(moduleId));
            var document = new ShipDocument(1, seed, "mm1.5-catalog-test", Palette.Empty,
                rootId, new[] { root }, revision: revision);
            DocumentEvaluationResult evaluated = DocumentEvaluator.Evaluate(document);
            Assert.IsTrue(evaluated.Succeeded, evaluated.Message);
            return evaluated.Ship;
        }

        private static string Issues(DocumentGeometryBuildResult result)
        {
            if (result == null) return "Geometry build result is null.";
            var lines = new List<string>();
            for (int i = 0; i < result.Issues.Count; i++) lines.Add(result.Issues[i].ToString());
            return string.Join(" | ", lines.ToArray());
        }

        private static string Issues(DocumentAssemblyGeometryValidationResult result)
        {
            if (result == null) return "Document assembly validation result is null.";
            var lines = new List<string>();
            for (int i = 0; i < result.Issues.Count; i++) lines.Add(result.Issues[i].ToString());
            return string.Join(" | ", lines.ToArray());
        }
    }
}
