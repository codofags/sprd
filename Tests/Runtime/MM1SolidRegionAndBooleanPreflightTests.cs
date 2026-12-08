using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SporeShipCreator.Tests
{
    public sealed class MM1SolidRegionAndBooleanPreflightTests
    {
        private static readonly int[][] PositiveTetraFaces =
        {
            new[] { 0, 2, 1 }, new[] { 0, 1, 3 },
            new[] { 0, 3, 2 }, new[] { 1, 2, 3 }
        };

        [Test]
        public void SolidRegionCertificate_RequiresEveryExactAndNestingEvidence()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            SolidRegionCertificationReport report = SolidRegionCertificationValidator.Validate(
                mesh, CreateSingleShellExpectation(mesh, 1001UL));

            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Diagnostic);
            foreach (SolidRegionCertificationCheck check in Enum.GetValues(typeof(SolidRegionCertificationCheck)))
            {
                SolidRegionCertificationEvidence evidence;
                Assert.IsTrue(report.TryGet(check, out evidence), "Missing evidence: " + check);
                Assert.AreEqual(CertificationStatus.CertifiedValid, evidence.Status, evidence.Diagnostic);
            }
        }

        [Test]
        public void SolidRegionCertificate_MissingShellMapRemainsUnknown()
        {
            HalfEdgeMesh mesh = CreateTetrahedron(0f, 0f, 0f, 1f, false);
            SolidRegionCertificationReport report = SolidRegionCertificationValidator.Validate(mesh, null);
            Assert.AreEqual(CertificationStatus.Unknown, report.Status, report.Diagnostic);
            Assert.IsNotNull(report.ShellNesting);
            Assert.AreEqual(CertificationStatus.Unknown, report.ShellNesting.Status);
        }

        [Test]
        public void SolidRegionRelation_DisjointSeparatedSolidsProduceCompleteCrossShellMatrix()
        {
            SolidRegionCertificationReport a = Certify(CreateTetrahedron(-5f, 0f, 0f, 1f, false), 1101UL);
            SolidRegionCertificationReport b = Certify(CreateTetrahedron(5f, 0f, 0f, 1f, false), 1102UL);

            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(a, b);
            Assert.AreEqual(CertificationStatus.CertifiedValid, relation.ClassificationStatus, relation.Summary);
            Assert.AreEqual(BoundaryRelation.Disjoint, relation.BoundaryRelation);
            Assert.AreEqual(SolidRegionInteriorRelation.Disjoint, relation.InteriorRelation);
            Assert.AreEqual(MaterialRelation.Separated, relation.MaterialRelation);
            Assert.AreEqual(1, relation.CrossShellRelations.Count);
            Assert.AreEqual(ShellNestingPairRelation.Outside, relation.CrossShellRelations[0].AInsideB);
            Assert.AreEqual(ShellNestingPairRelation.Outside, relation.CrossShellRelations[0].BInsideA);
        }


        [Test]
        public void BooleanPreflight_DisjointSeparateSolidsHasTwoRootsAndExactShortcuts()
        {
            SolidRegionCertificationReport a = Certify(CreateTetrahedron(-5f, 0f, 0f, 1f, false), 1151UL);
            SolidRegionCertificationReport b = Certify(CreateTetrahedron(5f, 0f, 0f, 1f, false), 1152UL);
            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(a, b);

            BooleanOperationPreflightReport union = BooleanOperationPreflight.Evaluate(
                RegularizedBooleanOperation.Union, a, b, relation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, union.Status, union.Summary);
            Assert.AreEqual(BooleanPreflightPlanKind.ComposeDisjointShellForests, union.Plan);
            Assert.AreEqual(2, union.ShellForestPlan.Nodes.Count);
            for (int i = 0; i < union.ShellForestPlan.Nodes.Count; i++)
            {
                Assert.IsFalse(union.ShellForestPlan.Nodes[i].Parent.HasValue);
                Assert.AreEqual(0, union.ShellForestPlan.Nodes[i].Depth);
            }
            Assert.AreEqual(BooleanPreflightPlanKind.EmptyResult,
                BooleanOperationPreflight.Evaluate(RegularizedBooleanOperation.Intersection, a, b, relation).Plan);
            Assert.AreEqual(BooleanPreflightPlanKind.ReturnA,
                BooleanOperationPreflight.Evaluate(RegularizedBooleanOperation.DifferenceAminusB, a, b, relation).Plan);
        }

        [Test]
        public void SolidRegionRelation_PointContainmentBudgetExhaustionRemainsUnknown()
        {
            SolidRegionCertificationReport a = Certify(CreateTetrahedron(-5f, 0f, 0f, 1f, false), 1171UL);
            SolidRegionCertificationReport b = Certify(CreateTetrahedron(5f, 0f, 0f, 1f, false), 1172UL);
            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(
                a, b, maximumPointContainmentQueries: 1L);
            Assert.AreEqual(CertificationStatus.Unknown, relation.ClassificationStatus, relation.Summary);
            Assert.AreEqual(SolidRegionInteriorRelation.Unknown, relation.InteriorRelation);
        }

        [Test]
        public void SolidRegionRelation_DistinguishesStrictMaterialContainment()
        {
            SolidRegionCertificationReport outer = Certify(CreateTetrahedron(0f, 0f, 0f, 2f, false), 1201UL);
            SolidRegionCertificationReport inner = Certify(CreateTetrahedron(0f, 0f, 0f, 0.2f, false), 1202UL);

            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(outer, inner);
            Assert.AreEqual(CertificationStatus.CertifiedValid, relation.ClassificationStatus, relation.Summary);
            Assert.AreEqual(SolidRegionInteriorRelation.BContainedInA, relation.InteriorRelation);
            Assert.AreEqual(MaterialRelation.PositiveVolumeOverlap, relation.MaterialRelation);
            Assert.AreEqual(1, relation.CrossShellRelations.Count);
            Assert.AreEqual(ShellNestingPairRelation.Inside, relation.CrossShellRelations[0].BInsideA);
            Assert.AreEqual(ShellNestingPairRelation.Outside, relation.CrossShellRelations[0].AInsideB);
        }

        [Test]
        public void CrossShellMatrix_DetectsSolidPlacedInsideAnotherRegionsCavity()
        {
            HalfEdgeMesh hollowA = CreateHollowTetrahedron(3f, 1f);
            SolidRegionCertificationReport regionA = Certify(hollowA, CreateTwoShellExpectation(hollowA, 1301UL, 1302UL));
            SolidRegionCertificationReport regionB = Certify(CreateTetrahedron(0f, 0f, 0f, 0.2f, false), 1303UL);

            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(regionA, regionB);
            Assert.AreEqual(CertificationStatus.CertifiedValid, relation.ClassificationStatus, relation.Summary);
            Assert.AreEqual(SolidRegionInteriorRelation.Disjoint, relation.InteriorRelation,
                "B lies in A's cavity, so it is not in A's material.");
            Assert.AreEqual(2, relation.CrossShellRelations.Count);
            for (int i = 0; i < relation.CrossShellRelations.Count; i++)
            {
                Assert.AreEqual(ShellNestingPairRelation.Inside, relation.CrossShellRelations[i].BInsideA);
                Assert.AreEqual(ShellNestingPairRelation.Outside, relation.CrossShellRelations[i].AInsideB);
            }
        }

        [Test]
        public void BooleanPreflight_DisjointUnionComposesForestThroughCavityParent()
        {
            HalfEdgeMesh hollowA = CreateHollowTetrahedron(3f, 1f);
            SolidRegionCertificationReport regionA = Certify(hollowA, CreateTwoShellExpectation(hollowA, 1401UL, 1402UL));
            SolidRegionCertificationReport regionB = Certify(CreateTetrahedron(0f, 0f, 0f, 0.2f, false), 1403UL);
            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(regionA, regionB);

            BooleanOperationPreflightReport report = BooleanOperationPreflight.Evaluate(
                RegularizedBooleanOperation.Union, regionA, regionB, relation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Summary);
            Assert.AreEqual(BooleanPreflightPlanKind.ComposeDisjointShellForests, report.Plan);
            Assert.IsNotNull(report.ShellForestPlan);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.ShellForestPlan.Status, report.ShellForestPlan.Diagnostic);
            Assert.AreEqual(3, report.ShellForestPlan.Nodes.Count);

            BooleanShellForestNode bNode = null;
            for (int i = 0; i < report.ShellForestPlan.Nodes.Count; i++)
                if (report.ShellForestPlan.Nodes[i].Shell.RegionSide == BooleanRegionSide.B)
                    bNode = report.ShellForestPlan.Nodes[i];
            Assert.IsNotNull(bNode);
            Assert.AreEqual(2, bNode.Depth);
            Assert.IsTrue(bNode.Parent.HasValue);
            Assert.AreEqual(BooleanRegionSide.A, bNode.Parent.Value.RegionSide);
            Assert.AreEqual(new ShellId(1402UL), bNode.Parent.Value.ShellId,
                "The cavity shell, not the outer shell, is B's immediate parent.");
            Assert.AreEqual(1, bNode.ResultOrientationSign);
            Assert.AreEqual(1, bNode.ExpectedOrientationSign);
        }

        [Test]
        public void BooleanPreflight_SubtractingContainedSolidReversesBAndPreservesOrientationParity()
        {
            SolidRegionCertificationReport regionA = Certify(CreateTetrahedron(0f, 0f, 0f, 2f, false), 1501UL);
            SolidRegionCertificationReport regionB = Certify(CreateTetrahedron(0f, 0f, 0f, 0.2f, false), 1502UL);
            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(regionA, regionB);

            BooleanOperationPreflightReport report = BooleanOperationPreflight.Evaluate(
                RegularizedBooleanOperation.DifferenceAminusB, regionA, regionB, relation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Summary);
            Assert.AreEqual(BooleanPreflightPlanKind.ComposeSubtractionShellForest, report.Plan);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.ShellForestPlan.Status,
                report.ShellForestPlan.Diagnostic);
            Assert.AreEqual(2, report.ShellForestPlan.Nodes.Count);
            BooleanShellForestNode bNode = null;
            for (int i = 0; i < report.ShellForestPlan.Nodes.Count; i++)
                if (report.ShellForestPlan.Nodes[i].Shell.RegionSide == BooleanRegionSide.B)
                    bNode = report.ShellForestPlan.Nodes[i];
            Assert.IsNotNull(bNode);
            Assert.AreEqual(1, bNode.Depth);
            Assert.IsTrue(bNode.WindingReversedForOperation);
            Assert.AreEqual(-1, bNode.ResultOrientationSign);
            Assert.AreEqual(-1, bNode.ExpectedOrientationSign);
        }

        [Test]
        public void BooleanPreflight_ContainmentUsesExactCopyOrEmptyPlans()
        {
            SolidRegionCertificationReport smallA = Certify(CreateTetrahedron(0f, 0f, 0f, 0.2f, false), 1601UL);
            SolidRegionCertificationReport largeB = Certify(CreateTetrahedron(0f, 0f, 0f, 2f, false), 1602UL);
            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(smallA, largeB);

            Assert.AreEqual(SolidRegionInteriorRelation.AContainedInB, relation.InteriorRelation, relation.Summary);
            Assert.AreEqual(BooleanPreflightPlanKind.ReturnB,
                BooleanOperationPreflight.Evaluate(RegularizedBooleanOperation.Union, smallA, largeB, relation).Plan);
            Assert.AreEqual(BooleanPreflightPlanKind.ReturnA,
                BooleanOperationPreflight.Evaluate(RegularizedBooleanOperation.Intersection, smallA, largeB, relation).Plan);
            Assert.AreEqual(BooleanPreflightPlanKind.EmptyResult,
                BooleanOperationPreflight.Evaluate(RegularizedBooleanOperation.DifferenceAminusB, smallA, largeB, relation).Plan);
        }


        [Test]
        public void BooleanPreflight_MixedDisjointComponentsRequiresExactComponentSelection()
        {
            SolidRegionCertificationReport regionA = Certify(
                CreateTetrahedron(0f, 0f, 0f, 2f, false), 1251UL);
            HalfEdgeMesh twoComponentB = CreateTwoIndependentTetrahedra(0f, 0.2f, 10f, 0.2f);
            SolidRegionCertificationReport regionB = SolidRegionCertificationValidator.Validate(
                twoComponentB, CreateTwoIndependentShellExpectation(twoComponentB, 1252UL, 1253UL));

            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(regionA, regionB);
            Assert.AreEqual(CertificationStatus.CertifiedValid, relation.ClassificationStatus, relation.Summary);
            Assert.AreEqual(BoundaryRelation.Disjoint, relation.BoundaryRelation);
            Assert.AreEqual(SolidRegionInteriorRelation.Mixed, relation.InteriorRelation);
            Assert.AreEqual(2, relation.CrossShellRelations.Count);

            BooleanOperationPreflightReport report = BooleanOperationPreflight.Evaluate(
                RegularizedBooleanOperation.Union, regionA, regionB, relation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, report.Status, report.Summary);
            Assert.AreEqual(BooleanPreflightPlanKind.RequiresExactComponentSelection, report.Plan);
        }

        [Test]
        public void BooleanPreflight_TransversePositiveOverlapRequiresExactArrangement()
        {
            SolidRegionCertificationReport a = Certify(CreateTetrahedron(0f, 0f, 0f, 1f, false), 1701UL);
            SolidRegionCertificationReport b = Certify(CreateTetrahedron(0.8f, 0f, 0f, 1f, false), 1702UL);
            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(a, b);

            Assert.AreEqual(CertificationStatus.CertifiedValid, relation.ClassificationStatus, relation.Summary);
            Assert.AreEqual(SolidRegionInteriorRelation.PositiveVolumeOverlap, relation.InteriorRelation);
            BooleanOperationPreflightReport union = BooleanOperationPreflight.Evaluate(
                RegularizedBooleanOperation.Union, a, b, relation);
            Assert.AreEqual(CertificationStatus.CertifiedValid, union.Status, union.Summary);
            Assert.AreEqual(BooleanPreflightPlanKind.RequiresExactArrangement, union.Plan);
        }

        [Test]
        public void BooleanPreflight_PointOnlyContactRemainsUnknown()
        {
            HalfEdgeMesh aMesh = CreateTetrahedronFromPoints(
                new KernelVector3(0f, 0f, 0f), new KernelVector3(1f, 0f, 0f),
                new KernelVector3(0f, 1f, 0f), new KernelVector3(0f, 0f, 1f));
            HalfEdgeMesh bMesh = CreateTetrahedronFromPoints(
                new KernelVector3(0f, 0f, 0f), new KernelVector3(-1f, 0f, 0f),
                new KernelVector3(0f, -1f, 0f), new KernelVector3(0f, 0f, -1f));
            SolidRegionCertificationReport a = Certify(aMesh, 1801UL);
            SolidRegionCertificationReport b = Certify(bMesh, 1802UL);
            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(a, b);

            Assert.AreEqual(CertificationStatus.Unknown, relation.ClassificationStatus, relation.Summary);
            BooleanOperationPreflightReport report = BooleanOperationPreflight.Evaluate(
                RegularizedBooleanOperation.Union, a, b, relation);
            Assert.AreEqual(CertificationStatus.Unknown, report.Status, report.Summary);
            Assert.AreEqual(BooleanPreflightPlanKind.Unknown, report.Plan);
        }

        [Test]
        public void BooleanPreflight_RejectsRelationReportFromDifferentInputInstances()
        {
            SolidRegionCertificationReport a = Certify(CreateTetrahedron(-5f, 0f, 0f, 1f, false), 1901UL);
            SolidRegionCertificationReport b = Certify(CreateTetrahedron(5f, 0f, 0f, 1f, false), 1902UL);
            SolidRegionCertificationReport otherA = Certify(CreateTetrahedron(-7f, 0f, 0f, 1f, false), 1903UL);
            SolidRegionRelationReport relation = SolidRegionRelationClassifier.ClassifyPair(a, b);

            BooleanOperationPreflightReport report = BooleanOperationPreflight.Evaluate(
                RegularizedBooleanOperation.Union, otherA, b, relation);
            Assert.AreEqual(CertificationStatus.Unknown, report.Status, report.Summary);
            Assert.AreEqual(BooleanPreflightPlanKind.Unknown, report.Plan);
        }

        private static SolidRegionCertificationReport Certify(HalfEdgeMesh mesh, ulong shellId)
        {
            return SolidRegionCertificationValidator.Validate(mesh, CreateSingleShellExpectation(mesh, shellId));
        }

        private static SolidRegionCertificationReport Certify(HalfEdgeMesh mesh,
            ShellNestingExpectation expectation)
        {
            return SolidRegionCertificationValidator.Validate(mesh, expectation);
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

        private static ShellNestingExpectation CreateTwoIndependentShellExpectation(HalfEdgeMesh mesh,
            ulong firstShellId, ulong secondShellId)
        {
            var firstFaces = new List<TopologyId>(4);
            var secondFaces = new List<TopologyId>(4);
            for (int i = 0; i < 4; i++) firstFaces.Add(mesh.GetFace(i).Id);
            for (int i = 4; i < 8; i++) secondFaces.Add(mesh.GetFace(i).Id);
            return new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(firstShellId), firstFaces, null, 0),
                new ShellNestingBinding(new ShellId(secondShellId), secondFaces, null, 0)
            });
        }

        private static ShellNestingExpectation CreateTwoShellExpectation(HalfEdgeMesh mesh,
            ulong outerShellId, ulong innerShellId)
        {
            var outerFaces = new List<TopologyId>(4);
            var innerFaces = new List<TopologyId>(4);
            for (int i = 0; i < 4; i++) outerFaces.Add(mesh.GetFace(i).Id);
            for (int i = 4; i < 8; i++) innerFaces.Add(mesh.GetFace(i).Id);
            return new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(outerShellId), outerFaces, null, 0),
                new ShellNestingBinding(new ShellId(innerShellId), innerFaces, new ShellId(outerShellId), 0)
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

        private static HalfEdgeMesh CreateTwoIndependentTetrahedra(float firstOffsetX, float firstScale,
            float secondOffsetX, float secondScale)
        {
            var positions = new List<KernelVector3>();
            AddTetraVertices(positions, firstScale, firstOffsetX);
            AddTetraVertices(positions, secondScale, secondOffsetX);
            var faces = new List<HalfEdgeFaceInput>();
            AddTetraFaces(faces, 0, false);
            AddTetraFaces(faces, 4, false);
            return BuildMesh(positions, faces);
        }

        private static HalfEdgeMesh CreateHollowTetrahedron(float outerScale, float cavityScale)
        {
            var positions = new List<KernelVector3>();
            AddTetraVertices(positions, outerScale);
            AddTetraVertices(positions, cavityScale);
            var faces = new List<HalfEdgeFaceInput>();
            AddTetraFaces(faces, 0, false);
            AddTetraFaces(faces, 4, true);
            return BuildMesh(positions, faces);
        }

        private static void AddTetraVertices(List<KernelVector3> positions, float scale, float offsetX = 0f)
        {
            positions.Add(new KernelVector3(offsetX + scale, scale, scale));
            positions.Add(new KernelVector3(offsetX - scale, -scale, scale));
            positions.Add(new KernelVector3(offsetX - scale, scale, -scale));
            positions.Add(new KernelVector3(offsetX + scale, -scale, -scale));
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

        private static HalfEdgeMesh CreateTetrahedronFromPoints(KernelVector3 a, KernelVector3 b,
            KernelVector3 c, KernelVector3 d)
        {
            var positions = new List<KernelVector3> { a, b, c, d };
            KernelVector3 centroid = (a + b + c + d) * 0.25f;
            var faces = new List<HalfEdgeFaceInput>();
            for (int i = 0; i < PositiveTetraFaces.Length; i++)
            {
                int[] face = PositiveTetraFaces[i];
                KernelVector3 normal = KernelVector3.Cross(
                    positions[face[1]] - positions[face[0]], positions[face[2]] - positions[face[0]]);
                faces.Add(KernelVector3.Dot(normal, centroid - positions[face[0]]) > 0f
                    ? new HalfEdgeFaceInput(new[] { face[0], face[2], face[1] })
                    : new HalfEdgeFaceInput(new[] { face[0], face[1], face[2] }));
            }
            return BuildMesh(positions, faces);
        }

        private static HalfEdgeMesh BuildMesh(IList<KernelVector3> positions, IList<HalfEdgeFaceInput> faces)
        {
            HalfEdgeMesh mesh;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.TryBuild(positions, faces, out mesh, out report, out error))
                throw new InvalidOperationException("HalfEdgeMeshBuilder failed: " + error);
            if (mesh == null || report == null || !report.IsValid)
                throw new InvalidOperationException("Test mesh is invalid: " + (report == null ? "null" : report.ToSummary()));
            return mesh;
        }
    }
}
