using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace SporeShipCreator.Tests
{
    public sealed class MM1ShellNestingAndContactRelationTests
    {
        private static readonly int[][] PositiveTetraFaces =
        {
            new[] { 0, 2, 1 }, new[] { 0, 1, 3 },
            new[] { 0, 3, 2 }, new[] { 1, 2, 3 }
        };

        [Test]
        public void SingleShell_HasStableFaceMembership_AndExactInsideOutsideBoundaryClassification()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShellNestingExpectation expectation = CreateSingleShellExpectation(mesh, 100UL);

            ShellNestingReport nesting = ShellNestingValidator.Validate(mesh, expectation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, nesting.Status, nesting.Summary);
            Assert.AreEqual(1, nesting.Shells.Count);
            Assert.AreEqual(0, nesting.Shells[0].Depth);
            Assert.IsFalse(nesting.Shells[0].ParentShellId.HasValue);
            Assert.AreEqual(4, nesting.Shells[0].FaceIds.Count);
            Assert.IsTrue(nesting.Shells[0].ControlVertexId.IsValid);

            ShellPointContainmentReport inside = ExactMeshPenetrationValidator.ClassifyPointAgainstShell(
                mesh, ExactAffineTransform3.Identity,
                new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero),
                new ShellId(100UL), expectation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, inside.Status, inside.Diagnostic);
            Assert.AreEqual(ShellPointContainmentKind.InsideShell, inside.Kind);
            Assert.AreEqual(1, inside.WindingNumber);

            ShellPointContainmentReport outside = ExactMeshPenetrationValidator.ClassifyPointAgainstShell(
                mesh, ExactAffineTransform3.Identity,
                new ExactVector3(new ExactRational(5), ExactRational.Zero, ExactRational.Zero),
                new ShellId(100UL), expectation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, outside.Status, outside.Diagnostic);
            Assert.AreEqual(ShellPointContainmentKind.OutsideShell, outside.Kind);
            Assert.AreEqual(0, outside.WindingNumber);

            ExactVector3 boundaryPoint = ExactVector3.FromKernel(mesh.GetVertex(0).Position);
            ShellPointContainmentReport boundary = ExactMeshPenetrationValidator.ClassifyPointAgainstShell(
                mesh, ExactAffineTransform3.Identity, boundaryPoint, new ShellId(100UL), expectation);
            Assert.AreEqual(CertificationStatus.Unknown, boundary.Status, boundary.Diagnostic);
            Assert.AreEqual(ShellPointContainmentKind.Boundary, boundary.Kind);
        }

        [Test]
        public void NestedShells_DeriveImmediateParentDepthAndAlternatingOrientation()
        {
            HalfEdgeMesh mesh = CreateTwoTetrahedra(
                outerOffsetX: 0f, outerScale: 2f,
                innerOffsetX: 0f, innerScale: 0.2f,
                reverseInner: true);
            ShellNestingExpectation expectation = CreateTwoShellExpectation(mesh,
                10UL, 20UL, innerParent: new ShellId(10UL));

            ShellNestingReport report = ShellNestingValidator.Validate(mesh, expectation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Summary);
            Assert.AreEqual(2, report.Shells.Count);
            Assert.AreEqual(1, report.PairRelations.Count);

            ShellNestingShellResult outer, inner;
            Assert.IsTrue(report.TryGetShell(new ShellId(10UL), out outer));
            Assert.IsTrue(report.TryGetShell(new ShellId(20UL), out inner));
            Assert.AreEqual(0, outer.Depth);
            Assert.AreEqual(1, inner.Depth);
            Assert.IsFalse(outer.ParentShellId.HasValue);
            Assert.AreEqual(new ShellId(10UL), inner.ParentShellId.Value);
            Assert.AreEqual(1, outer.OrientationSign);
            Assert.AreEqual(-1, inner.OrientationSign);
        }

        [Test]
        public void ThreeNestedShells_ProduceAlternatingDepthAndOrientationParity()
        {
            HalfEdgeMesh mesh = CreateThreeNestedTetrahedra();
            var outerFaces = new List<TopologyId>();
            var cavityFaces = new List<TopologyId>();
            var islandFaces = new List<TopologyId>();
            for (int i = 0; i < 4; i++) outerFaces.Add(mesh.GetFace(i).Id);
            for (int i = 4; i < 8; i++) cavityFaces.Add(mesh.GetFace(i).Id);
            for (int i = 8; i < 12; i++) islandFaces.Add(mesh.GetFace(i).Id);
            ShellNestingExpectation expectation = new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(101UL), outerFaces, null, 0),
                new ShellNestingBinding(new ShellId(102UL), cavityFaces, new ShellId(101UL), 0),
                new ShellNestingBinding(new ShellId(103UL), islandFaces, new ShellId(102UL), 0)
            });

            ShellNestingReport report = ShellNestingValidator.Validate(mesh, expectation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Summary);
            ShellNestingShellResult outer, cavity, island;
            Assert.IsTrue(report.TryGetShell(new ShellId(101UL), out outer));
            Assert.IsTrue(report.TryGetShell(new ShellId(102UL), out cavity));
            Assert.IsTrue(report.TryGetShell(new ShellId(103UL), out island));
            Assert.AreEqual(0, outer.Depth);
            Assert.AreEqual(1, cavity.Depth);
            Assert.AreEqual(2, island.Depth);
            Assert.AreEqual(1, outer.OrientationSign);
            Assert.AreEqual(-1, cavity.OrientationSign);
            Assert.AreEqual(1, island.OrientationSign);
            Assert.AreEqual(new ShellId(102UL), island.ParentShellId.Value);
        }

        [Test]
        public void NestedShells_WrongParentContractIsRejected()
        {
            HalfEdgeMesh mesh = CreateTwoTetrahedra(0f, 2f, 0f, 0.2f, true);
            ShellNestingExpectation wrongExpectation = CreateTwoShellExpectation(mesh,
                10UL, 20UL, innerParent: null);

            ShellNestingReport report = ShellNestingValidator.Validate(mesh, wrongExpectation);
            Assert.AreEqual(CertificationStatus.CertifiedInvalid, report.Status, report.Summary);
        }

        [Test]
        public void ShellMap_MustCoverEveryFaceExactlyOnce()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            var incomplete = new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(10UL),
                    new[] { mesh.GetFace(0).Id, mesh.GetFace(1).Id, mesh.GetFace(2).Id }, null, 0)
            });

            ShellNestingReport report = ShellNestingValidator.Validate(mesh, incomplete);
            Assert.AreEqual(CertificationStatus.Unknown, report.Status, report.Summary);
            StringAssert.Contains("does not cover the complete mesh face set", report.Summary);
        }

        [Test]
        public void DisjointShells_AreIndependentRoots()
        {
            HalfEdgeMesh mesh = CreateTwoTetrahedra(0f, 1f, 10f, 1f, false);
            ShellNestingExpectation expectation = CreateTwoShellExpectation(mesh, 1UL, 2UL, null);

            ShellNestingReport report = ShellNestingValidator.Validate(mesh, expectation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Summary);
            ShellNestingShellResult first, second;
            Assert.IsTrue(report.TryGetShell(new ShellId(1UL), out first));
            Assert.IsTrue(report.TryGetShell(new ShellId(2UL), out second));
            Assert.AreEqual(0, first.Depth);
            Assert.AreEqual(0, second.Depth);
            Assert.IsFalse(first.ParentShellId.HasValue);
            Assert.IsFalse(second.ParentShellId.HasValue);
        }

        [Test]
        public void StrictPenetrationGate_RemainsInvalidForNestedMaterialVolumes()
        {
            HalfEdgeMesh outer = CreateTetrahedron(0f, 0f, 0f, 2f, false);
            HalfEdgeMesh inner = CreateTetrahedron(0f, 0f, 0f, 0.2f, false);
            ShellNestingExpectation outerMap = CreateSingleShellExpectation(outer, 1UL);
            ShellNestingExpectation innerMap = CreateSingleShellExpectation(inner, 2UL);

            ContactRelationReport relation = BoundaryContactClassifier.ClassifyPair(
                outer, outerMap, inner, innerMap);
            Assert.AreEqual(CertificationStatus.CertifiedValid, relation.ClassificationStatus, relation.Summary);
            Assert.AreEqual(BoundaryRelation.Disjoint, relation.BoundaryRelation);
            Assert.AreEqual(MaterialRelation.PositiveVolumeOverlap, relation.MaterialRelation);

            MeshTopologyExpectation outerTopology = new MeshTopologyExpectation(new[] { 0 }, new[] { 1 });
            MeshTopologyExpectation innerTopology = new MeshTopologyExpectation(new[] { 0 }, new[] { 1 });
            ExactMeshPenetrationReport strict = ExactMeshPenetrationValidator.ValidatePair(
                outer, outerTopology, inner, innerTopology);
            Assert.AreEqual(CertificationStatus.CertifiedInvalid, strict.Status, strict.Diagnostic);
        }

        [Test]
        public void BoundaryContact_ReportsOppositeOrientedCoincidentFacePatch_WithoutGuessingPointEdgeMaterialRelation()
        {
            HalfEdgeMesh upper = CreateTetrahedronSharingBase(apexZ: 1f);
            HalfEdgeMesh lower = CreateTetrahedronSharingBase(apexZ: -1f);
            ShellNestingExpectation upperMap = CreateSingleShellExpectation(upper, 51UL);
            ShellNestingExpectation lowerMap = CreateSingleShellExpectation(lower, 52UL);

            ContactRelationReport report = BoundaryContactClassifier.ClassifyPair(
                upper, upperMap, lower, lowerMap);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.ClassificationStatus, report.Summary);
            Assert.AreNotEqual(BoundaryRelation.Disjoint, report.BoundaryRelation);

            bool foundOppositeCoincidentPatch = false;
            for (int i = 0; i < report.Patches.Count; i++)
            {
                BoundaryContactPatch patch = report.Patches[i];
                if (patch.Classification == BoundaryContactClass.CoincidentPatch &&
                    patch.OutwardNormalRelation == OutwardNormalRelation.Opposite)
                    foundOppositeCoincidentPatch = true;
            }
            Assert.IsTrue(foundOppositeCoincidentPatch,
                "The shared base must be retained as an exact coplanar coincident patch with opposite outward normals.");
            Assert.AreEqual(MaterialRelation.Unknown, report.MaterialRelation,
                "Additional point/edge witnesses must remain unresolved without an exact local-cone proof.");
        }

        [Test]
        public void ContactPairBudgetExhaustion_ReturnsUnknownNotSeparated()
        {
            HalfEdgeMesh a = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            HalfEdgeMesh b = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShellNestingExpectation mapA = CreateSingleShellExpectation(a, 71UL);
            ShellNestingExpectation mapB = CreateSingleShellExpectation(b, 72UL);

            ContactRelationReport report = BoundaryContactClassifier.ClassifyPair(
                a, mapA, b, mapB, maximumPairTests: 1L);
            Assert.AreEqual(CertificationStatus.Unknown, report.ClassificationStatus, report.Summary);
            Assert.IsTrue(report.ResourceLimitReached);
            Assert.AreEqual(MaterialRelation.Unknown, report.MaterialRelation);
        }

        [Test]
        public void GeometryRecord_PersistsShellMapAndMonotonicShellIdAllocatorFloor()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShellNestingExpectation expectation = CreateSingleShellExpectation(mesh, 500UL);
            var record = new ShipDesignGeometryRecord("feature.test", mesh);

            ShipDesignGeometryRecord annotated = record.WithShellNestingExpectation(expectation);
            Assert.IsTrue(annotated.HasShellNestingMetadata);
            Assert.AreEqual(501UL, annotated.NextShellIdValue);
            Assert.IsNotNull(annotated.CreateShellNestingExpectation());
            Assert.AreEqual(4, annotated.CreateShellNestingExpectation().Bindings[0].FaceIds.Count);
            Assert.AreEqual(501UL, annotated.CreateShellIdAllocator().Next().Value);
        }

        [Test]
        public void TopologyEdit_PreservesShellIdentityOnlyWhenOneToOneFaceRemapAndExactNestRemainValid()
        {
            HalfEdgeMesh original = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShipDesignGeometryRecord certified = new ShipDesignGeometryRecord("feature.identity", original)
                .WithShellNestingExpectation(CreateSingleShellExpectation(original, 899UL));
            TopologyEditResult moved = HalfEdgeMeshOperations.MoveVertex(
                original, original.GetVertex(0).Id, new KernelVector3(1.01f, 1f, 1f));

            ShipDesignGeometryRecord remapped = certified.WithTopology(moved.Mesh, moved.IdRemap);
            Assert.IsTrue(remapped.HasShellNestingMetadata,
                "A pure one-to-one face remap with an unchanged exact shell contract should preserve identity.");
            Assert.AreEqual(0, remapped.PendingShellIdentityIds.Count);
            ShellNestingReport report = ShellNestingValidator.Validate(
                remapped.CreateTopology(), remapped.CreateShellNestingExpectation());
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Summary);
            Assert.AreEqual(new ShellId(899UL), report.Shells[0].Id);
        }

        [Test]
        public void TopologyEdit_InvalidatesNestingButKeepsExplicitShellIdentityRemapCandidates()
        {
            HalfEdgeMesh original = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShipDesignGeometryRecord certified = new ShipDesignGeometryRecord("feature.remap", original)
                .WithShellNestingExpectation(CreateSingleShellExpectation(original, 900UL));

            TopologyEditResult moved = HalfEdgeMeshOperations.MoveVertex(
                original, original.GetVertex(0).Id, new KernelVector3(1.01f, 1f, 1f));
            ShipDesignGeometryRecord afterEdit = certified.WithTopology(moved.Mesh);

            Assert.IsFalse(afterEdit.HasShellNestingMetadata,
                "A topology edit must not carry the old nesting certificate across an unverified topology change.");
            Assert.AreEqual(1, afterEdit.PendingShellIdentityIds.Count);
            Assert.AreEqual(new ShellId(900UL), afterEdit.PendingShellIdentityIds[0]);
            Assert.AreEqual(901UL, afterEdit.NextShellIdValue);

            ShipDesignGeometryRecord explicitlyRemapped = afterEdit.WithShellNestingExpectation(
                CreateSingleShellExpectation(moved.Mesh, 900UL));
            Assert.IsTrue(explicitlyRemapped.HasShellNestingMetadata);
            Assert.AreEqual(0, explicitlyRemapped.PendingShellIdentityIds.Count,
                "Pending identities are consumed by an explicit, fully certified remap; unused ones are retired.");
            Assert.AreEqual(901UL, explicitlyRemapped.NextShellIdValue);
        }

        [Test]
        public void ShellMap_RejectsDuplicateIdentityAndDuplicateFaceOwnership()
        {
            HalfEdgeMesh mesh = CreateTwoTetrahedra(0f, 1f, 10f, 1f, false);
            var allFaces = new List<TopologyId>();
            for (int i = 0; i < mesh.FaceCount; i++) allFaces.Add(mesh.GetFace(i).Id);

            Assert.Throws<ArgumentException>(() => new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(1UL), allFaces.GetRange(0, 4), null, 0),
                new ShellNestingBinding(new ShellId(1UL), allFaces.GetRange(4, 4), null, 0)
            }));

            ShellNestingExpectation duplicateOwner = new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(2UL), allFaces.GetRange(0, 4), null, 0),
                new ShellNestingBinding(new ShellId(3UL), new[] { allFaces[3], allFaces[4], allFaces[5], allFaces[6] }, null, 0)
            });
            ShellNestingReport report = ShellNestingValidator.Validate(mesh, duplicateOwner);
            Assert.AreEqual(CertificationStatus.Unknown, report.Status, report.Summary);
        }

        [Test]
        public void ShellMap_RejectsMissingParentAndParentCycles()
        {
            HalfEdgeMesh mesh = CreateTwoTetrahedra(0f, 2f, 0f, 0.2f, true);
            ShellNestingExpectation missingParent = CreateTwoShellExpectation(mesh,
                11UL, 12UL, new ShellId(999UL));
            Assert.AreEqual(CertificationStatus.CertifiedInvalid,
                ShellNestingValidator.Validate(mesh, missingParent).Status);

            var outerFaces = new List<TopologyId>();
            var innerFaces = new List<TopologyId>();
            for (int i = 0; i < 4; i++) outerFaces.Add(mesh.GetFace(i).Id);
            for (int i = 4; i < 8; i++) innerFaces.Add(mesh.GetFace(i).Id);
            ShellNestingExpectation cycle = new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(21UL), outerFaces, new ShellId(22UL), 0),
                new ShellNestingBinding(new ShellId(22UL), innerFaces, new ShellId(21UL), 0)
            });
            Assert.AreEqual(CertificationStatus.CertifiedInvalid,
                ShellNestingValidator.Validate(mesh, cycle).Status);
        }

        [Test]
        public void ShellMap_RejectsGenusAndOrientationMismatch()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            var wrongGenus = new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(31UL), FaceIds(mesh), null, 1)
            });
            Assert.AreEqual(CertificationStatus.CertifiedInvalid,
                ShellNestingValidator.Validate(mesh, wrongGenus).Status);

            HalfEdgeMesh reversed = CreateTetrahedron(0f, 0f, 0f, 1f, true);
            ShellNestingExpectation rootContract = CreateSingleShellExpectation(reversed, 32UL);
            Assert.AreEqual(CertificationStatus.CertifiedInvalid,
                ShellNestingValidator.Validate(reversed, rootContract).Status);
        }

        [Test]
        public void ShellNesting_IsInvariantUnderExactReflectionTransform()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShellNestingExpectation expectation = CreateSingleShellExpectation(mesh, 41UL);
            ExactAffineTransform3 reflection = new ExactAffineTransform3(
                new ExactRational(-1), ExactRational.Zero, ExactRational.Zero,
                ExactRational.Zero, ExactRational.One, ExactRational.Zero,
                ExactRational.Zero, ExactRational.Zero, ExactRational.One,
                new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero));

            ShellNestingReport report = ShellNestingValidator.Validate(mesh, reflection, expectation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Summary);
            ShellPointContainmentReport inside = ExactMeshPenetrationValidator.ClassifyPointAgainstShell(
                mesh, reflection, new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero),
                new ShellId(41UL), expectation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, inside.Status, inside.Diagnostic);
            Assert.AreEqual(ShellPointContainmentKind.InsideShell, inside.Kind);
        }

        [Test]
        public void ContactClassifier_ProvesSeparatedForDisjointNonNestedSolids()
        {
            HalfEdgeMesh a = CreateTetrahedron(-5f, 0f, 0f, 1f, false);
            HalfEdgeMesh b = CreateTetrahedron(5f, 0f, 0f, 1f, false);
            ContactRelationReport report = BoundaryContactClassifier.ClassifyPair(
                a, CreateSingleShellExpectation(a, 61UL), b, CreateSingleShellExpectation(b, 62UL));
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.ClassificationStatus, report.Summary);
            Assert.AreEqual(BoundaryRelation.Disjoint, report.BoundaryRelation);
            Assert.AreEqual(MaterialRelation.Separated, report.MaterialRelation);
        }

        [Test]
        public void ContactClassifier_LeavesPointAndEdgeOnlyMaterialRelationUnknown()
        {
            HalfEdgeMesh pointA = CreateTetrahedronFromPoints(
                new KernelVector3(0f, 0f, 0f), new KernelVector3(1f, 0f, 0f),
                new KernelVector3(0f, 1f, 0f), new KernelVector3(0f, 0f, 1f));
            HalfEdgeMesh pointB = CreateTetrahedronFromPoints(
                new KernelVector3(0f, 0f, 0f), new KernelVector3(-1f, 0f, 0f),
                new KernelVector3(0f, -1f, 0f), new KernelVector3(0f, 0f, -1f));
            ContactRelationReport pointReport = BoundaryContactClassifier.ClassifyPair(
                pointA, CreateSingleShellExpectation(pointA, 71UL),
                pointB, CreateSingleShellExpectation(pointB, 72UL));
            Assert.AreEqual(CertificationStatus.CertifiedValid, pointReport.ClassificationStatus, pointReport.Summary);
            Assert.AreEqual(MaterialRelation.Unknown, pointReport.MaterialRelation);
            Assert.IsTrue(HasPatch(pointReport, BoundaryContactClass.PointContact));

            HalfEdgeMesh edgeA = CreateTetrahedronFromPoints(
                new KernelVector3(0f, 0f, 0f), new KernelVector3(1f, 0f, 0f),
                new KernelVector3(0f, 1f, 0f), new KernelVector3(0f, 0f, 1f));
            HalfEdgeMesh edgeB = CreateTetrahedronFromPoints(
                new KernelVector3(0f, 0f, 0f), new KernelVector3(1f, 0f, 0f),
                new KernelVector3(0f, -1f, 0f), new KernelVector3(0f, 0f, -1f));
            ContactRelationReport edgeReport = BoundaryContactClassifier.ClassifyPair(
                edgeA, CreateSingleShellExpectation(edgeA, 73UL),
                edgeB, CreateSingleShellExpectation(edgeB, 74UL));
            Assert.AreEqual(CertificationStatus.CertifiedValid, edgeReport.ClassificationStatus, edgeReport.Summary);
            Assert.AreEqual(MaterialRelation.Unknown, edgeReport.MaterialRelation);
            Assert.IsTrue(HasPatch(edgeReport, BoundaryContactClass.EdgeContact));
        }

        [Test]
        public void ContactClassifier_IdentifiesTransverseFaceIntersectionAsPositiveVolumeOverlap()
        {
            HalfEdgeMesh a = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            HalfEdgeMesh b = CreateTetrahedron(0.8f, 0f, 0f, 1f, false);
            ContactRelationReport report = BoundaryContactClassifier.ClassifyPair(
                a, CreateSingleShellExpectation(a, 81UL), b, CreateSingleShellExpectation(b, 82UL));
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.ClassificationStatus, report.Summary);
            Assert.IsTrue(HasPatch(report, BoundaryContactClass.TransverseIntersection), report.Summary);
            Assert.AreEqual(MaterialRelation.PositiveVolumeOverlap, report.MaterialRelation);
        }

        [Test]
        public void ShellIdAllocator_UsesMaxValueOnceAndNeverWraps()
        {
            var allocator = new ShellIdAllocator(ulong.MaxValue);
            Assert.AreEqual(ulong.MaxValue, allocator.Next().Value);
            Assert.AreEqual(0UL, allocator.NextValue);
            Assert.Throws<InvalidOperationException>(() => allocator.Next());
            Assert.Throws<InvalidOperationException>(() => ShellIdAllocator.Restore(0UL).Next());
        }

        [Test]
        public void ContactClassifier_SameOrientedCoincidentBoundariesProvePositiveVolumeOverlap()
        {
            HalfEdgeMesh a = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            HalfEdgeMesh b = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ContactRelationReport report = BoundaryContactClassifier.ClassifyPair(
                a, CreateSingleShellExpectation(a, 91UL),
                b, CreateSingleShellExpectation(b, 92UL));

            Assert.AreEqual(CertificationStatus.CertifiedValid, report.ClassificationStatus, report.Summary);
            Assert.AreEqual(MaterialRelation.PositiveVolumeOverlap, report.MaterialRelation);
            bool sameNormalCoincidence = false;
            for (int i = 0; i < report.Patches.Count; i++)
                if (report.Patches[i].Classification == BoundaryContactClass.CoincidentPatch &&
                    report.Patches[i].OutwardNormalRelation == OutwardNormalRelation.Same)
                    sameNormalCoincidence = true;
            Assert.IsTrue(sameNormalCoincidence, report.Summary);
        }

        [Test]
        public void GeometryRecord_PendingShellIdentityCandidatesSurviveJsonAndCanBeExplicitlyRebound()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShipDesignGeometryRecord certified = new ShipDesignGeometryRecord("feature.pending", mesh)
                .WithShellNestingExpectation(CreateSingleShellExpectation(mesh, 950UL));
            ShipDesignGeometryRecord topologyEdited = certified.WithTopology(mesh);

            string json = JsonUtility.ToJson(topologyEdited, false);
            ShipDesignGeometryRecord restored = JsonUtility.FromJson<ShipDesignGeometryRecord>(json);
            Assert.IsFalse(restored.HasShellNestingMetadata);
            Assert.AreEqual(1, restored.PendingShellIdentityIds.Count);
            Assert.AreEqual(new ShellId(950UL), restored.PendingShellIdentityIds[0]);
            Assert.AreEqual(951UL, restored.NextShellIdValue);

            ShipDesignGeometryRecord rebound = restored.WithShellNestingExpectation(
                CreateSingleShellExpectation(restored.CreateTopology(), 950UL));
            Assert.IsTrue(rebound.HasShellNestingMetadata);
            Assert.AreEqual(0, rebound.PendingShellIdentityIds.Count);
        }

        [Test]
        public void GeometryRecord_PendingShellIdentityCandidatesMergeAcrossFreshReplacementRecord()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShipDesignGeometryRecord previous = new ShipDesignGeometryRecord("feature.merge", mesh)
                .WithShellNestingExpectation(CreateSingleShellExpectation(mesh, 975UL))
                .WithTopology(mesh);

            // Rebuilding from a fresh ModuleGeometryPart/mesh record has no active shell map.
            // It must inherit the previous record's retired identity as a pending remap candidate.
            ShipDesignGeometryRecord replacement = new ShipDesignGeometryRecord("feature.merge", mesh)
                .WithShellIdentityRemapCandidatesFrom(previous);

            Assert.IsFalse(replacement.HasShellNestingMetadata);
            Assert.AreEqual(1, replacement.PendingShellIdentityIds.Count);
            Assert.AreEqual(new ShellId(975UL), replacement.PendingShellIdentityIds[0]);
            Assert.AreEqual(976UL, replacement.NextShellIdValue);
        }

        [Test]
        public void GeometryRecord_ShellMapAndAllocatorSurviveUnityJsonSerialization()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            ShipDesignGeometryRecord annotated = new ShipDesignGeometryRecord("feature.json", mesh)
                .WithShellNestingExpectation(CreateSingleShellExpectation(mesh, 900UL));
            string json = JsonUtility.ToJson(annotated, false);
            ShipDesignGeometryRecord restored = JsonUtility.FromJson<ShipDesignGeometryRecord>(json);

            Assert.IsTrue(restored.HasShellNestingMetadata);
            Assert.AreEqual(901UL, restored.NextShellIdValue);
            Assert.AreEqual(CertificationStatus.CertifiedValid,
                ShellNestingValidator.Validate(restored.CreateTopology(), restored.CreateShellNestingExpectation()).Status);
            Assert.AreEqual(901UL, restored.CreateShellIdAllocator().Next().Value);
        }

        private static List<TopologyId> FaceIds(HalfEdgeMesh mesh)
        {
            var ids = new List<TopologyId>(mesh.FaceCount);
            for (int i = 0; i < mesh.FaceCount; i++) ids.Add(mesh.GetFace(i).Id);
            return ids;
        }

        private static bool HasPatch(ContactRelationReport report, BoundaryContactClass classification)
        {
            for (int i = 0; i < report.Patches.Count; i++)
                if (report.Patches[i].Classification == classification) return true;
            return false;
        }

        private static HalfEdgeMesh CreateTetrahedronFromPoints(KernelVector3 a, KernelVector3 b,
            KernelVector3 c, KernelVector3 d)
        {
            var positions = new List<KernelVector3> { a, b, c, d };
            KernelVector3 centroid = (a + b + c + d) * 0.25f;
            var faceIndices = new[]
            {
                new[] { 0, 2, 1 }, new[] { 0, 1, 3 },
                new[] { 0, 3, 2 }, new[] { 1, 2, 3 }
            };
            var faces = new List<HalfEdgeFaceInput>(faceIndices.Length);
            for (int i = 0; i < faceIndices.Length; i++)
            {
                int[] face = faceIndices[i];
                KernelVector3 normal = KernelVector3.Cross(
                    positions[face[1]] - positions[face[0]], positions[face[2]] - positions[face[0]]);
                if (KernelVector3.Dot(normal, centroid - positions[face[0]]) > 0f)
                    faces.Add(new HalfEdgeFaceInput(new[] { face[0], face[2], face[1] }));
                else
                    faces.Add(new HalfEdgeFaceInput(new[] { face[0], face[1], face[2] }));
            }
            return BuildMesh(positions, faces);
        }

        private static ShellNestingExpectation CreateSingleShellExpectation(HalfEdgeMesh mesh, ulong shellId)
        {
            var faceIds = new List<TopologyId>(mesh.FaceCount);
            for (int i = 0; i < mesh.FaceCount; i++) faceIds.Add(mesh.GetFace(i).Id);
            return new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(shellId), faceIds, null, 0)
            });
        }

        private static ShellNestingExpectation CreateTwoShellExpectation(HalfEdgeMesh mesh,
            ulong outerShellId, ulong innerShellId, ShellId? innerParent)
        {
            var outerFaces = new List<TopologyId>(4);
            var innerFaces = new List<TopologyId>(4);
            for (int i = 0; i < 4; i++) outerFaces.Add(mesh.GetFace(i).Id);
            for (int i = 4; i < 8; i++) innerFaces.Add(mesh.GetFace(i).Id);
            return new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(outerShellId), outerFaces, null, 0),
                new ShellNestingBinding(new ShellId(innerShellId), innerFaces, innerParent, 0)
            });
        }

        private static HalfEdgeMesh CreateTetrahedron(float offsetX, float offsetY, float offsetZ,
            float scale, bool reverseWinding)
        {
            var positions = new List<KernelVector3>
            {
                new KernelVector3(offsetX + scale, offsetY + scale, offsetZ + scale),
                new KernelVector3(offsetX - scale, offsetY - scale, offsetZ + scale),
                new KernelVector3(offsetX - scale, offsetY + scale, offsetZ - scale),
                new KernelVector3(offsetX + scale, offsetY - scale, offsetZ - scale)
            };
            var faces = new List<HalfEdgeFaceInput>();
            for (int i = 0; i < PositiveTetraFaces.Length; i++)
            {
                int[] face = PositiveTetraFaces[i];
                faces.Add(new HalfEdgeFaceInput(reverseWinding
                    ? new[] { face[0], face[2], face[1] }
                    : new[] { face[0], face[1], face[2] }));
            }
            return BuildMesh(positions, faces);
        }

        private static HalfEdgeMesh CreateTwoTetrahedra(float outerOffsetX, float outerScale,
            float innerOffsetX, float innerScale, bool reverseInner)
        {
            var positions = new List<KernelVector3>();
            AddTetraVertices(positions, outerOffsetX, 0f, 0f, outerScale);
            AddTetraVertices(positions, innerOffsetX, 0f, 0f, innerScale);
            var faces = new List<HalfEdgeFaceInput>();
            AddTetraFaces(faces, 0, false);
            AddTetraFaces(faces, 4, reverseInner);
            return BuildMesh(positions, faces);
        }

        private static HalfEdgeMesh CreateThreeNestedTetrahedra()
        {
            var positions = new List<KernelVector3>();
            AddTetraVertices(positions, 0f, 0f, 0f, 4f);
            AddTetraVertices(positions, 0f, 0f, 0f, 2f);
            AddTetraVertices(positions, 0f, 0f, 0f, 0.2f);
            var faces = new List<HalfEdgeFaceInput>();
            AddTetraFaces(faces, 0, false);
            AddTetraFaces(faces, 4, true);
            AddTetraFaces(faces, 8, false);
            return BuildMesh(positions, faces);
        }

        private static void AddTetraVertices(List<KernelVector3> positions,
            float offsetX, float offsetY, float offsetZ, float scale)
        {
            positions.Add(new KernelVector3(offsetX + scale, offsetY + scale, offsetZ + scale));
            positions.Add(new KernelVector3(offsetX - scale, offsetY - scale, offsetZ + scale));
            positions.Add(new KernelVector3(offsetX - scale, offsetY + scale, offsetZ - scale));
            positions.Add(new KernelVector3(offsetX + scale, offsetY - scale, offsetZ - scale));
        }

        private static void AddTetraFaces(List<HalfEdgeFaceInput> faces, int offset, bool reverse)
        {
            for (int i = 0; i < PositiveTetraFaces.Length; i++)
            {
                int[] face = PositiveTetraFaces[i];
                faces.Add(new HalfEdgeFaceInput(reverse
                    ? new[] { offset + face[0], offset + face[2], offset + face[1] }
                    : new[] { offset + face[0], offset + face[1], offset + face[2] }));
            }
        }

        private static HalfEdgeMesh CreateTetrahedronSharingBase(float apexZ)
        {
            var positions = new List<KernelVector3>
            {
                new KernelVector3(0f, 0f, 0f),
                new KernelVector3(1f, 0f, 0f),
                new KernelVector3(0f, 1f, 0f),
                new KernelVector3(0f, 0f, apexZ)
            };
            int[][] faceIndices =
            {
                new[] { 0, 1, 2 }, new[] { 0, 3, 1 },
                new[] { 1, 3, 2 }, new[] { 2, 3, 0 }
            };
            var centroid = new KernelVector3(0.25f, 0.25f, apexZ * 0.25f);
            var oriented = new List<HalfEdgeFaceInput>(faceIndices.Length);
            for (int i = 0; i < faceIndices.Length; i++)
            {
                int[] ids = faceIndices[i];
                KernelVector3 a = positions[ids[0]], b = positions[ids[1]], c = positions[ids[2]];
                KernelVector3 normal = KernelVector3.Cross(b - a, c - a);
                if (KernelVector3.Dot(normal, centroid - a) > 0f)
                    oriented.Add(new HalfEdgeFaceInput(new[] { ids[0], ids[2], ids[1] }));
                else
                    oriented.Add(new HalfEdgeFaceInput(new[] { ids[0], ids[1], ids[2] }));
            }
            return BuildMesh(positions, oriented);
        }

        private static HalfEdgeMesh BuildMesh(IList<KernelVector3> positions, IList<HalfEdgeFaceInput> faces)
        {
            HalfEdgeMesh mesh;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.TryBuild(positions, faces, out mesh, out report, out error))
                throw new InvalidOperationException("HalfEdgeMeshBuilder failed: " + error);
            if (mesh == null || report == null || !report.IsValid)
                throw new InvalidOperationException("Test fixture topology invalid: " + (report == null ? "null" : report.ToSummary()));
            return mesh;
        }
    }
}
