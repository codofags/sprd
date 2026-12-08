using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactHalfEdgeFaceDomainStatus
    {
        Success = 0,
        InvalidInput = 1,
        DegenerateFace = 2,
        NonPlanarFace = 3,
        InvalidBoundary = 4
    }

    /// <summary>
    /// Exact planar parameter domain backed by one canonical HalfEdgeMesh face.
    /// The domain retains the source face/vertex topology IDs and an exact reversible
    /// dominant-axis projection. No vertex is flattened, snapped, or displaced.
    /// </summary>
    public sealed class ExactHalfEdgeFaceDomain
    {
        private readonly TopologyId[] boundaryVertexIds;
        private readonly ExactVector2[] boundaryPoints;

        public int FaceIndex { get; private set; }
        public TopologyId FaceId { get; private set; }
        public ExactCoplanarProjection Projection { get; private set; }
        public ExactPlanarRegion Region { get; private set; }
        public int BoundaryVertexCount { get { return boundaryPoints.Length; } }
        public IReadOnlyList<TopologyId> BoundaryVertexIds { get { return Array.AsReadOnly(boundaryVertexIds); } }
        public IReadOnlyList<ExactVector2> BoundaryPoints { get { return Array.AsReadOnly(boundaryPoints); } }

        internal ExactHalfEdgeFaceDomain(int faceIndex, TopologyId faceId,
            ExactCoplanarProjection projection, ExactPlanarRegion region,
            TopologyId[] vertexIds, ExactVector2[] points)
        {
            FaceIndex = faceIndex;
            FaceId = faceId;
            Projection = projection ?? throw new ArgumentNullException(nameof(projection));
            Region = region ?? throw new ArgumentNullException(nameof(region));
            boundaryVertexIds = (TopologyId[])vertexIds.Clone();
            boundaryPoints = (ExactVector2[])points.Clone();
        }

        public ExactVector3 Unproject(ExactVector2 point)
        {
            return Projection.Unproject(point);
        }

        /// <summary>Returns the exact midpoint of one original boundary edge.</summary>
        public ExactVector2 GetBoundaryEdgeMidpoint(int edgeIndex)
        {
            if (edgeIndex < 0 || edgeIndex >= boundaryPoints.Length)
                throw new ArgumentOutOfRangeException(nameof(edgeIndex));
            ExactVector2 a = boundaryPoints[edgeIndex];
            ExactVector2 b = boundaryPoints[(edgeIndex + 1) % boundaryPoints.Length];
            return (a + b) * (ExactRational.One / new ExactRational(2));
        }
    }

    public sealed class ExactHalfEdgeFaceDomainBuildResult
    {
        public ExactHalfEdgeFaceDomainStatus Status { get; private set; }
        public string Diagnostic { get; private set; }
        public ExactHalfEdgeFaceDomain Domain { get; private set; }
        public bool IsSuccess { get { return Status == ExactHalfEdgeFaceDomainStatus.Success && Domain != null; } }

        internal ExactHalfEdgeFaceDomainBuildResult(ExactHalfEdgeFaceDomainStatus status,
            string diagnostic, ExactHalfEdgeFaceDomain domain)
        {
            Status = status;
            Diagnostic = diagnostic ?? string.Empty;
            Domain = domain;
        }
    }

    /// <summary>
    /// Converts one actual HalfEdgeMesh polygon face to an exact planar region.
    /// A face must be exactly coplanar in its stored binary32 coordinates. Faces which are only
    /// approximately planar under render-bake tolerances are deliberately rejected here.
    /// </summary>
    public static class ExactHalfEdgeFaceDomainBuilder
    {
        public static ExactHalfEdgeFaceDomainBuildResult Build(HalfEdgeMesh mesh, int faceIndex)
        {
            if (mesh == null)
                return Fail(ExactHalfEdgeFaceDomainStatus.InvalidInput, "HalfEdgeMesh is required.");
            if (faceIndex < 0 || faceIndex >= mesh.FaceCount)
                return Fail(ExactHalfEdgeFaceDomainStatus.InvalidInput,
                    "Face index " + faceIndex + " is outside [0," + mesh.FaceCount + ").");

            HalfEdgeFaceData face = mesh.GetFace(faceIndex);
            if (!face.Id.IsValid)
                return Fail(ExactHalfEdgeFaceDomainStatus.InvalidInput, "Selected face has an invalid stable TopologyId.");
            int[] vertexIndices;
            TopologyId[] vertexIds;
            try
            {
                vertexIndices = mesh.GetFaceVertexIndices(faceIndex);
                vertexIds = mesh.GetFaceVertexIds(faceIndex);
            }
            catch (Exception exception)
            {
                return Fail(ExactHalfEdgeFaceDomainStatus.InvalidInput,
                    "Face boundary traversal failed: " + exception.Message);
            }

            if (face.Degree < 3 || vertexIndices == null || vertexIds == null ||
                vertexIndices.Length != face.Degree || vertexIds.Length != face.Degree)
                return Fail(ExactHalfEdgeFaceDomainStatus.DegenerateFace,
                    "Face must have one closed boundary with at least three vertices.");

            var exact3 = new ExactVector3[vertexIndices.Length];
            var exact2 = new ExactVector2[vertexIndices.Length];
            for (int i = 0; i < vertexIndices.Length; i++)
            {
                if (vertexIndices[i] < 0 || vertexIndices[i] >= mesh.VertexCount || !vertexIds[i].IsValid)
                    return Fail(ExactHalfEdgeFaceDomainStatus.InvalidInput,
                        "Face boundary contains an invalid vertex reference at corner " + i + ".");
                KernelVector3 sourcePosition = mesh.GetVertex(vertexIndices[i]).Position;
                if (!sourcePosition.IsFinite)
                    return Fail(ExactHalfEdgeFaceDomainStatus.InvalidInput, "Face vertex " + vertexIds[i] + " contains non-finite coordinates.");
                exact3[i] = ExactVector3.FromKernel(sourcePosition);
                for (int j = 0; j < i; j++)
                    if (vertexIds[i] == vertexIds[j])
                        return Fail(ExactHalfEdgeFaceDomainStatus.DegenerateFace,
                            "Face boundary repeats topology vertex " + vertexIds[i] + ".");
            }

            ExactCoplanarProjection projection = null;
            for (int i = 0; i < exact3.Length - 2 && projection == null; i++)
            {
                for (int j = i + 1; j < exact3.Length - 1 && projection == null; j++)
                {
                    for (int k = j + 1; k < exact3.Length; k++)
                    {
                        ExactVector3 cross = ExactVector3.Cross(exact3[j] - exact3[i], exact3[k] - exact3[i]);
                        if (cross.X.IsZero && cross.Y.IsZero && cross.Z.IsZero) continue;
                        ExactCoplanarProjection.TryCreate(exact3[i], exact3[j], exact3[k], out projection);
                        if (projection != null) break;
                    }
                }
            }

            if (projection == null)
                return Fail(ExactHalfEdgeFaceDomainStatus.DegenerateFace,
                    "All face vertices are collinear in exact binary32 geometry.");

            for (int i = 0; i < exact3.Length; i++)
            {
                if (!projection.TryProject(exact3[i], out exact2[i]))
                    return Fail(ExactHalfEdgeFaceDomainStatus.NonPlanarFace,
                        "Face " + face.Id + " is not exactly coplanar at boundary vertex " + vertexIds[i] + ". No epsilon projection or snapping is applied.");
                if (!projection.Unproject(exact2[i]).Equals(exact3[i]))
                    return Fail(ExactHalfEdgeFaceDomainStatus.NonPlanarFace,
                        "Exact projection round-trip failed at boundary vertex " + vertexIds[i] + ".");
            }

            ExactPlanarRegionBuildResult regionBuild = ExactPlanarRegionBuilder.Build(
                new List<ExactVector2>(exact2), new List<IList<ExactVector2>>());
            if (regionBuild.Status != ExactRegionBuildStatus.Success || regionBuild.Region == null)
                return Fail(ExactHalfEdgeFaceDomainStatus.InvalidBoundary,
                    "Projected face boundary is not a valid simple planar region: " +
                    regionBuild.Status + " — " + regionBuild.Diagnostic);

            try { ExactPlanarRegionCertifier.Certify(faceIndex, regionBuild.Region); }
            catch (InvalidOperationException exception)
            {
                return Fail(ExactHalfEdgeFaceDomainStatus.InvalidBoundary,
                    "Exact planar region certification failed: " + exception.Message);
            }

            return new ExactHalfEdgeFaceDomainBuildResult(ExactHalfEdgeFaceDomainStatus.Success,
                string.Empty, new ExactHalfEdgeFaceDomain(faceIndex, face.Id, projection,
                    regionBuild.Region, vertexIds, exact2));
        }

        private static ExactHalfEdgeFaceDomainBuildResult Fail(ExactHalfEdgeFaceDomainStatus status, string diagnostic)
        {
            return new ExactHalfEdgeFaceDomainBuildResult(status, diagnostic, null);
        }
    }

    public sealed class ExactHalfEdgeFaceArrangementResult
    {
        public ExactPlanarDcelBuildResult DcelBuild { get; private set; }
        public ExactPlanarDcelFaceExtractionResult Extraction { get; private set; }
        public string Diagnostic { get; private set; }
        public bool IsSuccess { get { return DcelBuild != null && DcelBuild.IsSuccess && Extraction != null && Extraction.IsSuccess; } }

        internal ExactHalfEdgeFaceArrangementResult(ExactPlanarDcelBuildResult dcelBuild,
            ExactPlanarDcelFaceExtractionResult extraction, string diagnostic)
        {
            DcelBuild = dcelBuild;
            Extraction = extraction;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>Runs the already-existing exact DCEL/extraction pipeline against a selected real B-Rep face.</summary>
    public static class ExactHalfEdgeFaceArrangementBuilder
    {
        public static ExactHalfEdgeFaceArrangementResult Build(ExactHalfEdgeFaceDomain domain,
            IList<ExactSurfaceConstraint> constraints)
        {
            if (domain == null || constraints == null)
                return new ExactHalfEdgeFaceArrangementResult(null, null,
                    "A selected exact face domain and a non-null constraint list are required.");

            ExactPlanarDcelBuildResult dcel = ExactPlanarDcelBuilder.BuildRegion(
                domain.FaceIndex, domain.Region, constraints);
            if (!dcel.IsSuccess)
                return new ExactHalfEdgeFaceArrangementResult(dcel, null,
                    "Exact DCEL build failed: " + dcel.Status + " — " + dcel.Diagnostic);

            ExactPlanarDcelFaceExtractionResult extraction = ExactPlanarDcelFaceExtractor.Extract(
                dcel.Dcel, domain.Region);
            if (!extraction.IsSuccess)
                return new ExactHalfEdgeFaceArrangementResult(dcel, extraction,
                    "Exact face extraction failed: " + extraction.Status + " — " + extraction.Diagnostic);

            return new ExactHalfEdgeFaceArrangementResult(dcel, extraction, string.Empty);
        }
    }
}
