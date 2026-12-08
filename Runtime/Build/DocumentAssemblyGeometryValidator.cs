using System;
using System.Collections.Generic;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    public enum DocumentAssemblyGeometryIssueCode
    {
        GeometryBuildFailed = 0,
        UnsupportedGeometryPart = 1,
        AssemblyBuildFailed = 2,
        StructuralValidationFailed = 3,
        InvalidGeometryBounds = 4,
        WorldTransformOutOfRange = 5,
        RenderMeshCreationFailed = 6,
        MeshIntersection = 7
    }

    public sealed class DocumentAssemblyGeometryIssue
    {
        public DocumentAssemblyGeometryIssueCode Code { get; }
        public string PartId { get; }
        public string RelatedPartId { get; }
        public string Message { get; }

        internal DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode code,
            string partId, string relatedPartId, string message)
        {
            Code = code;
            PartId = partId ?? string.Empty;
            RelatedPartId = relatedPartId ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public override string ToString()
        {
            string relation = string.IsNullOrEmpty(RelatedPartId) ? string.Empty : " -> " + RelatedPartId;
            return Code + " [" + PartId + relation + "]: " + Message;
        }
    }

    /// <summary>
    /// Geometry-derived local and world envelopes. LocalBounds is the canonical render payload's
    /// local AABB; WorldBounds is computed from all eight corners using EvaluatedPart.WorldTransform
    /// in double precision before conversion to Unity's float Bounds container.
    /// </summary>
    public sealed class DocumentGeometryEnvelope
    {
        public PartId PartId { get; }
        public Bounds LocalBounds { get; }
        public Bounds WorldBounds { get; }
        public AffineTransform3d WorldTransform { get; }

        internal DocumentGeometryEnvelope(PartId partId, Bounds localBounds,
            Bounds worldBounds, AffineTransform3d worldTransform)
        {
            PartId = partId;
            LocalBounds = localBounds;
            WorldBounds = worldBounds;
            WorldTransform = worldTransform;
        }
    }

    /// <summary>A conservative broad-phase overlap between unrelated assembly branches.</summary>
    public sealed class DocumentEnvelopePair
    {
        public PartId PartA { get; }
        public PartId PartB { get; }
        public Bounds Intersection { get; }

        internal DocumentEnvelopePair(PartId partA, PartId partB, Bounds intersection)
        { PartA = partA; PartB = partB; Intersection = intersection; }
    }

    public sealed class DocumentAssemblyGeometryValidationResult
    {
        private readonly IReadOnlyList<DocumentGeometryEnvelope> envelopes;
        private readonly IReadOnlyList<DocumentEnvelopePair> broadPhaseCandidates;
        private readonly IReadOnlyList<DocumentAssemblyGeometryIssue> issues;

        public bool Succeeded { get; }
        public DocumentGeometryBuildResult Geometry { get; }
        public DocumentAssemblyBuildResult Assembly { get; }
        public AssemblyValidationResult StructuralValidation { get; }
        public MeshClearanceReport MeshValidation { get; }
        public DocumentCertificationSummary CertificationSummary { get; }
        public bool IsCertifiedForRelease
        { get { return CertificationSummary != null && CertificationSummary.IsCertifiedForRelease; } }
        public IReadOnlyList<DocumentGeometryEnvelope> Envelopes => envelopes;
        public IReadOnlyList<DocumentEnvelopePair> BroadPhaseCandidates => broadPhaseCandidates;
        public IReadOnlyList<DocumentAssemblyGeometryIssue> Issues => issues;

        internal DocumentAssemblyGeometryValidationResult(bool succeeded,
            DocumentGeometryBuildResult geometry, DocumentAssemblyBuildResult assembly,
            AssemblyValidationResult structuralValidation, MeshClearanceReport meshValidation,
            List<DocumentGeometryEnvelope> envelopes, List<DocumentEnvelopePair> candidates,
            List<DocumentAssemblyGeometryIssue> issues)
        {
            Succeeded = succeeded;
            Geometry = geometry;
            Assembly = assembly;
            StructuralValidation = structuralValidation;
            MeshValidation = meshValidation;
            this.envelopes = envelopes.AsReadOnly();
            broadPhaseCandidates = candidates.AsReadOnly();
            this.issues = issues.AsReadOnly();
            CertificationSummary = BuildCertificationSummary(succeeded, geometry, structuralValidation, this.issues.Count);
        }

        private static DocumentCertificationSummary BuildCertificationSummary(bool assemblyValidationSucceeded,
            DocumentGeometryBuildResult geometry, AssemblyValidationResult structural, int assemblyIssueCount)
        {
            DocumentCertificationCategoryStatus build = !assemblyValidationSucceeded || assemblyIssueCount != 0 ||
                geometry == null || !geometry.Succeeded || geometry.Issues.Count != 0
                ? DocumentCertificationCategoryStatus.Unknown
                : DocumentCertificationCategoryStatus.CertifiedValid;
            DocumentCertificationCategoryStatus regions = geometry == null
                ? DocumentCertificationCategoryStatus.Unknown
                : DocumentCertificationSummary.From(geometry.SolidRegionsStatus);
            DocumentCertificationCategoryStatus structure = structural == null
                ? DocumentCertificationCategoryStatus.Unknown
                : (structural.IsValid ? DocumentCertificationCategoryStatus.CertifiedValid :
                    DocumentCertificationCategoryStatus.CertifiedInvalid);
            // A single SolidRegion needs no inter-region relation proof. With multiple structural
            // regions, the current Unity float/tolerance assembly diagnostic is not an exact
            // pairwise material-relation certificate, so this category must remain UNKNOWN.
            int regionCount = geometry == null ? 0 : geometry.SolidRegionCertificationEntries.Count;
            DocumentCertificationCategoryStatus interRegion = regionCount == 1
                ? DocumentCertificationCategoryStatus.NotRequired
                : DocumentCertificationCategoryStatus.Unknown;
            // MeshClearanceValidator operates on Unity float meshes with a scale tolerance. It is
            // retained as a runtime diagnostic, not promoted to an exact SolidRegion clearance proof.
            // Exact clearance remains UNKNOWN until an exact report with the required source/error
            // provenance is wired into this document-level pipeline.
            DocumentCertificationCategoryStatus clearance = DocumentCertificationCategoryStatus.Unknown;
            DocumentCertificationCategoryStatus legacy = geometry == null || geometry.Certification == null
                ? DocumentCertificationCategoryStatus.Unknown
                : DocumentCertificationSummary.From(geometry.Certification.Status);
            return new DocumentCertificationSummary(build, regions, structure, interRegion, clearance, legacy);
        }

        public string ToSummary()
        {
            return "Document assembly geometry " + (Succeeded ? "valid" : "failed") + ": " +
                Envelopes.Count + " part envelope(s), " + BroadPhaseCandidates.Count +
                " broad-phase candidate pair(s), " +
                (MeshValidation == null ? 0 : MeshValidation.TrianglePairsTested) +
                " triangle pair(s) tested, " + Issues.Count + " issue(s).";
        }
    }

    /// <summary>
    /// M4.12 end-to-end geometry validation for Ship.Model documents. It reuses the existing
    /// DocumentGeometryAdapter, DocumentAssemblyAdapter, AssemblyValidator and MeshClearanceValidator.
    /// It does not decompose exact document transforms into TRS. AABB overlaps are broad-phase
    /// candidates only; only the existing triangle narrow-phase can report a mesh intersection.
    /// Direct ancestor/descendant pairs are excluded from collision checks because their socket
    /// mating interface is governed by the attachment contract.
    /// </summary>
    public static class DocumentAssemblyGeometryValidator
    {
        public static DocumentAssemblyGeometryValidationResult Validate(EvaluatedShip ship,
            ParametricSweepOptions sweepOptions = null, float tolerance = MeshClearanceValidator.DefaultTolerance)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
            if (!IsFinite(tolerance) || tolerance <= 0f)
                throw new ArgumentOutOfRangeException(nameof(tolerance));

            var issues = new List<DocumentAssemblyGeometryIssue>();
            var envelopes = new List<DocumentGeometryEnvelope>();
            var candidates = new List<DocumentEnvelopePair>();
            DocumentGeometryBuildResult geometry = DocumentGeometryAdapter.Build(ship, sweepOptions);
            if (geometry == null || !geometry.Succeeded)
            {
                string message = geometry == null || geometry.Issues.Count == 0
                    ? "Document geometry generation failed."
                    : geometry.Issues[0].ToString();
                issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.GeometryBuildFailed,
                    string.Empty, string.Empty, message));
                return Result(false, geometry, null, null, null, envelopes, candidates, issues);
            }

            int expectedGeometryParts = 0;
            for (int i = 0; i < ship.Parts.Count; i++)
            {
                PartKind kind = ship.Parts[i].Source.Kind;
                if (kind == PartKind.Hull || kind == PartKind.Module) expectedGeometryParts++;
            }
            int actualGeometryParts = geometry.Hulls.Count + geometry.Modules.Count;
            if (actualGeometryParts != expectedGeometryParts)
            {
                issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.UnsupportedGeometryPart,
                    string.Empty, string.Empty, "Only " + actualGeometryParts + " of " + expectedGeometryParts +
                    " geometric document parts have a supported geometry builder. Validation fails closed."));
                return Result(false, geometry, null, null, null, envelopes, candidates, issues);
            }

            DocumentAssemblyBuildResult assembly = DocumentAssemblyAdapter.Build(ship, geometry);
            if (assembly == null || !assembly.Succeeded || assembly.Plan == null)
            {
                string message = assembly == null || assembly.Issues.Count == 0
                    ? "Document assembly graph could not be built."
                    : assembly.Issues[0].ToString();
                issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.AssemblyBuildFailed,
                    string.Empty, string.Empty, message));
                return Result(false, geometry, assembly, null, null, envelopes, candidates, issues);
            }

            // Validate contracts/connections, but deliberately do not run the legacy TRS bounds pass:
            // exact affine world transforms (including shear) are authoritative in Ship.Model.
            AssemblyValidationResult structural = AssemblyValidator.Validate(assembly.Plan,
                Mathf.Max(tolerance, 0.0001f), false);
            if (structural == null || !structural.IsValid)
            {
                issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.StructuralValidationFailed,
                    string.Empty, string.Empty, structural == null ? "AssemblyValidator returned no result." : structural.ToSummary()));
                return Result(false, geometry, assembly, structural, null, envelopes, candidates, issues);
            }

            var geometryById = new Dictionary<PartId, RenderMeshData>();
            var evaluatedById = new Dictionary<PartId, EvaluatedPart>();
            for (int i = 0; i < ship.Parts.Count; i++) evaluatedById.Add(ship.Parts[i].Source.Id, ship.Parts[i]);
            for (int i = 0; i < geometry.Hulls.Count; i++) geometryById.Add(geometry.Hulls[i].PartId, geometry.Hulls[i].RenderData);
            for (int i = 0; i < geometry.Modules.Count; i++) geometryById.Add(geometry.Modules[i].PartId, geometry.Modules[i].RenderData);

            foreach (KeyValuePair<PartId, RenderMeshData> pair in geometryById)
            {
                if (pair.Value == null || !pair.Value.Bounds.IsValid)
                {
                    issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.InvalidGeometryBounds,
                        pair.Key.ToString(), string.Empty, "Canonical render payload has no valid local geometry bounds."));
                    return Result(false, geometry, assembly, structural, null, envelopes, candidates, issues);
                }
                if (!evaluatedById.TryGetValue(pair.Key, out EvaluatedPart evaluated))
                {
                    issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.InvalidGeometryBounds,
                        pair.Key.ToString(), string.Empty, "Geometry payload does not map to an evaluated document part."));
                    return Result(false, geometry, assembly, structural, null, envelopes, candidates, issues);
                }
                Bounds local = ToUnityBounds(pair.Value.Bounds);
                if (!AssemblyMath.IsValidBounds(local) || !TryTransformBounds(pair.Value.Bounds, evaluated.WorldTransform,
                    out Bounds world))
                {
                    issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.WorldTransformOutOfRange,
                        pair.Key.ToString(), string.Empty, "Geometry envelope or exact affine world transform cannot be represented safely by Unity bounds."));
                    return Result(false, geometry, assembly, structural, null, envelopes, candidates, issues);
                }
                envelopes.Add(new DocumentGeometryEnvelope(pair.Key, local, world, evaluated.WorldTransform));
            }
            envelopes.Sort((a, b) => a.PartId.CompareTo(b.PartId));

            var partById = new Dictionary<PartId, Part>();
            for (int i = 0; i < ship.Parts.Count; i++) partById.Add(ship.Parts[i].Source.Id, ship.Parts[i].Source);
            for (int i = 0; i < envelopes.Count; i++)
            {
                for (int j = i + 1; j < envelopes.Count; j++)
                {
                    Part a = partById[envelopes[i].PartId];
                    Part b = partById[envelopes[j].PartId];
                    if (IsAncestor(a, b, partById) || IsAncestor(b, a, partById)) continue;
                    Bounds intersection;
                    if (AssemblyMath.TryGetIntersection(envelopes[i].WorldBounds, envelopes[j].WorldBounds, out intersection))
                        candidates.Add(new DocumentEnvelopePair(a.Id, b.Id, intersection));
                }
            }

            var temporaryMeshes = new List<Mesh>();
            try
            {
                var meshSources = new List<MeshClearanceMeshSource>(geometryById.Count);
                foreach (KeyValuePair<PartId, RenderMeshData> pair in geometryById)
                {
                    EvaluatedPart evaluated = evaluatedById[pair.Key];
                    Matrix4x4 localToWorld;
                    if (!TryToMatrix(evaluated.WorldTransform, out localToWorld))
                    {
                        issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.WorldTransformOutOfRange,
                            pair.Key.ToString(), string.Empty, "Exact affine transform exceeds Unity Mesh validation's float matrix range."));
                        return Result(false, geometry, assembly, structural, null, envelopes, candidates, issues);
                    }
                    Mesh mesh;
                    string meshError;
                    if (!UnityMeshDataWriter.TryCreateMesh(pair.Value, "DocumentPart_" + pair.Key, out mesh, out meshError))
                    {
                        issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.RenderMeshCreationFailed,
                            pair.Key.ToString(), string.Empty, meshError));
                        return Result(false, geometry, assembly, structural, null, envelopes, candidates, issues);
                    }
                    temporaryMeshes.Add(mesh);
                    meshSources.Add(new MeshClearanceMeshSource(pair.Key.ToString(), mesh, localToWorld));
                }

                MeshClearanceReport meshValidation = MeshClearanceValidator.Validate(assembly.Plan, meshSources, tolerance);
                if (!meshValidation.IsValid)
                {
                    for (int i = 0; i < meshValidation.Issues.Count; i++)
                    {
                        MeshClearanceIssue collision = meshValidation.Issues[i];
                        issues.Add(new DocumentAssemblyGeometryIssue(DocumentAssemblyGeometryIssueCode.MeshIntersection,
                            collision.NodeA, collision.NodeB, collision.ToString()));
                    }
                }
                return Result(meshValidation.IsValid, geometry, assembly, structural, meshValidation,
                    envelopes, candidates, issues);
            }
            finally
            {
                for (int i = 0; i < temporaryMeshes.Count; i++)
                {
                    Mesh mesh = temporaryMeshes[i];
                    if (mesh == null) continue;
                    if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
                    else UnityEngine.Object.DestroyImmediate(mesh);
                }
            }
        }

        private static DocumentAssemblyGeometryValidationResult Result(bool succeeded,
            DocumentGeometryBuildResult geometry, DocumentAssemblyBuildResult assembly,
            AssemblyValidationResult structural, MeshClearanceReport mesh,
            List<DocumentGeometryEnvelope> envelopes, List<DocumentEnvelopePair> candidates,
            List<DocumentAssemblyGeometryIssue> issues)
        {
            return new DocumentAssemblyGeometryValidationResult(succeeded, geometry, assembly,
                structural, mesh, envelopes, candidates, issues);
        }

        private static bool TryTransformBounds(KernelBounds3 source, AffineTransform3d transform, out Bounds result)
        {
            result = new Bounds();
            if (!source.IsValid) return false;
            bool hasPoint = false;
            for (int mask = 0; mask < 8; mask++)
            {
                double x = (mask & 1) == 0 ? source.Min.X : source.Max.X;
                double y = (mask & 2) == 0 ? source.Min.Y : source.Max.Y;
                double z = (mask & 4) == 0 ? source.Min.Z : source.Max.Z;
                Vector3d point = transform.TransformPoint(new Vector3d(x, y, z));
                if (!TryFloat(point.X, out float px) || !TryFloat(point.Y, out float py) || !TryFloat(point.Z, out float pz))
                    return false;
                Vector3 converted = new Vector3(px, py, pz);
                if (!hasPoint) { result = new Bounds(converted, Vector3.zero); hasPoint = true; }
                else result.Encapsulate(converted);
            }
            return hasPoint && AssemblyMath.IsValidBounds(result);
        }

        private static Bounds ToUnityBounds(KernelBounds3 source)
        {
            return new Bounds(new Vector3(source.Center.X, source.Center.Y, source.Center.Z),
                new Vector3(source.Size.X, source.Size.Y, source.Size.Z));
        }

        private static bool TryToMatrix(AffineTransform3d value, out Matrix4x4 matrix)
        {
            matrix = Matrix4x4.identity;
            double[] values = { value.M00, value.M01, value.M02, value.M10, value.M11, value.M12,
                value.M20, value.M21, value.M22, value.Translation.X, value.Translation.Y, value.Translation.Z };
            for (int i = 0; i < values.Length; i++)
                if (!TryFloat(values[i], out _)) return false;
            matrix.m00 = (float)value.M00; matrix.m01 = (float)value.M01; matrix.m02 = (float)value.M02;
            matrix.m10 = (float)value.M10; matrix.m11 = (float)value.M11; matrix.m12 = (float)value.M12;
            matrix.m20 = (float)value.M20; matrix.m21 = (float)value.M21; matrix.m22 = (float)value.M22;
            matrix.m03 = (float)value.Translation.X; matrix.m13 = (float)value.Translation.Y;
            matrix.m23 = (float)value.Translation.Z;
            return true;
        }

        private static bool IsAncestor(Part possibleAncestor, Part descendant,
            Dictionary<PartId, Part> parts)
        {
            PartId? parent = descendant.ParentId;
            int guard = 0;
            while (parent.HasValue && guard++ <= parts.Count)
            {
                if (parent.Value.Equals(possibleAncestor.Id)) return true;
                if (!parts.TryGetValue(parent.Value, out Part parentPart)) return false;
                parent = parentPart.ParentId;
            }
            return false;
        }

        private static bool TryFloat(double value, out float converted)
        {
            converted = (float)value;
            return !double.IsNaN(value) && !double.IsInfinity(value) &&
                !float.IsNaN(converted) && !float.IsInfinity(converted);
        }

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
