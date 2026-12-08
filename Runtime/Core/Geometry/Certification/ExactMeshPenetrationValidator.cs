using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ExactPointContainmentKind
    {
        OutsideMaterial = 0,
        InsideMaterial = 1,
        Boundary = 2,
        Unknown = 3
    }

    public sealed class ExactPointContainmentReport
    {
        public CertificationStatus Status { get; private set; }
        public ExactPointContainmentKind Kind { get; private set; }
        public int WindingNumber { get; private set; }
        public long DirectionIndex { get; private set; }
        public string Diagnostic { get; private set; }

        internal ExactPointContainmentReport(CertificationStatus status, ExactPointContainmentKind kind,
            int winding, long directionIndex, string diagnostic)
        {
            Status = status; Kind = kind; WindingNumber = winding;
            DirectionIndex = directionIndex; Diagnostic = diagnostic ?? string.Empty;
        }
    }

    public sealed class ExactMeshPenetrationReport
    {
        public CertificationStatus Status { get; private set; }
        public long TestedTrianglePairs { get; private set; }
        public int TestedShellControlPoints { get; private set; }
        public string Diagnostic { get; private set; }

        internal ExactMeshPenetrationReport(CertificationStatus status, long pairs, int controlPoints, string diagnostic)
        {
            Status = status; TestedTrianglePairs = pairs; TestedShellControlPoints = controlPoints;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    internal sealed class ExactMeshTriangleCell
    {
        public int FaceIndex;
        public int LocalTriangleIndex;
        public int VertexA, VertexB, VertexC;
        public ExactVector3 A, B, C;
        public ExactVector3 Normal;
        public ExactRational MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
    }

    /// <summary>
    /// Exact final-mesh containment and pairwise penetration test. Faces are triangulated with exact
    /// rational predicates. A rational ray family d(k)=(1,k,k^2+1) is searched until every face-plane
    /// and edge degeneracy is avoided. Each forbidden condition is a non-zero polynomial of degree
    /// at most two, so at most 8*T integer indices are forbidden for T triangles; 8*T+1 candidates
    /// therefore guarantee a generic direction. All winding crossings are then counted exactly.
    /// </summary>
    public static class ExactMeshPenetrationValidator
    {
        private struct Aabb
        {
            public ExactRational MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        }

        /// <summary>
        /// Classifies a point against exactly one authoritative shell. Unlike ClassifyPoint(), this
        /// method does not sum the winding of every shell in the SolidRegion; cavity membership is
        /// therefore preserved as a per-boundary relation. The complete shell map and all exact
        /// topology/self-intersection preconditions are validated before the selected shell is used.
        /// </summary>
        public static ShellPointContainmentReport ClassifyPointAgainstShell(HalfEdgeMesh mesh,
            ExactAffineTransform3 transform, ExactVector3 point, ShellId targetShellId,
            ShellNestingExpectation shellMap)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (shellMap == null) throw new ArgumentNullException(nameof(shellMap));
            ShellNestingPreparedData prepared;
            CertificationStatus prepareStatus;
            string diagnostic;
            if (!ShellNestingValidator.TryPrepare(mesh, transform, shellMap, out prepared,
                out prepareStatus, out diagnostic))
            {
                return new ShellPointContainmentReport(prepareStatus,
                    ShellPointContainmentKind.Unknown, 0, -1, diagnostic);
            }

            List<ExactMeshTriangleCell> triangles;
            MeshShellTopologySignature signature;
            if (!prepared.TrianglesByShell.TryGetValue(targetShellId, out triangles) ||
                !prepared.SignaturesByShell.TryGetValue(targetShellId, out signature))
                return new ShellPointContainmentReport(CertificationStatus.CertifiedInvalid,
                    ShellPointContainmentKind.Unknown, 0, -1,
                    "The requested ShellId is not present in the authoritative shell map.");

            return ClassifyPointAgainstPreparedShell(point, triangles, signature.OrientationSign,
                transform.Determinant.Sign);
        }

        internal static ShellPointContainmentReport ClassifyPointAgainstPreparedShell(ExactVector3 point,
            List<ExactMeshTriangleCell> triangles, int expectedOrientationSign, int transformDeterminantSign)
        {
            if (triangles == null || triangles.Count == 0)
                return new ShellPointContainmentReport(CertificationStatus.Unknown,
                    ShellPointContainmentKind.Unknown, 0, -1, "The selected shell has no certified triangle cells.");
            if (expectedOrientationSign != -1 && expectedOrientationSign != 1)
                return new ShellPointContainmentReport(CertificationStatus.Unknown,
                    ShellPointContainmentKind.Unknown, 0, -1, "The selected shell orientation is unresolved.");
            if (transformDeterminantSign != -1 && transformDeterminantSign != 1)
                return new ShellPointContainmentReport(CertificationStatus.CertifiedInvalid,
                    ShellPointContainmentKind.Unknown, 0, -1, "A singular affine transform cannot classify a shell.");

            for (int i = 0; i < triangles.Count; i++)
            {
                bool onBoundary;
                if (PointInOrOnTriangle(point, triangles[i], out onBoundary))
                    return new ShellPointContainmentReport(CertificationStatus.Unknown,
                        ShellPointContainmentKind.Boundary, 0, -1,
                        "The query point lies on the target shell boundary; strict inside/outside classification is undefined.");
            }

            long maximumCandidate;
            try { maximumCandidate = checked(8L * triangles.Count + 1L); }
            catch (OverflowException)
            {
                return new ShellPointContainmentReport(CertificationStatus.Unknown,
                    ShellPointContainmentKind.Unknown, 0, -1, "The deterministic ray candidate bound overflowed.");
            }

            for (long k = 0; k < maximumCandidate; k++)
            {
                ExactVector3 direction = new ExactVector3(ExactRational.One,
                    new ExactRational(k), new ExactRational(k) * new ExactRational(k) + ExactRational.One);
                int winding;
                bool generic;
                if (!TryCountOrientedRayCrossings(point, direction, triangles, out winding, out generic) || !generic)
                    continue;

                winding *= transformDeterminantSign;
                if (winding == 0)
                    return new ShellPointContainmentReport(CertificationStatus.CertifiedValid,
                        ShellPointContainmentKind.OutsideShell, winding, k,
                        "Exact oriented ray count is zero relative to the selected shell.");
                if (winding == expectedOrientationSign)
                    return new ShellPointContainmentReport(CertificationStatus.CertifiedValid,
                        ShellPointContainmentKind.InsideShell, winding, k,
                        "Exact oriented ray count matches the selected shell's certified orientation.");
                return new ShellPointContainmentReport(CertificationStatus.CertifiedInvalid,
                    ShellPointContainmentKind.Unknown, winding, k,
                    "The exact shell-relative winding is neither zero nor the expected orientation sign.");
            }

            return new ShellPointContainmentReport(CertificationStatus.Unknown,
                ShellPointContainmentKind.Unknown, 0, -1,
                "The deterministic exact generic-ray candidate bound was exhausted.");
        }

        public static ExactPointContainmentReport ClassifyPoint(HalfEdgeMesh mesh, ExactVector3 point,
            MeshTopologyExpectation expectation)
        {
            return ClassifyPoint(mesh, ExactAffineTransform3.Identity, point, expectation);
        }

        public static ExactPointContainmentReport ClassifyPoint(HalfEdgeMesh mesh, ExactAffineTransform3 transform,
            ExactVector3 point, MeshTopologyExpectation expectation)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (transform.Determinant.IsZero)
                return new ExactPointContainmentReport(CertificationStatus.CertifiedInvalid,
                    ExactPointContainmentKind.Unknown, 0, -1, "An exact affine transform with zero determinant collapses the solid.");
            if (expectation == null)
                return UnknownPoint("An authoritative B-Rep component/genus/orientation expectation is required.");

            ExactMeshTopologyReport topology;
            List<ExactMeshTriangleCell> triangles;
            string error;
            if (!TryPrepare(mesh, transform, expectation, out topology, out triangles, out error))
                return topology != null && topology.Status == CertificationStatus.CertifiedInvalid
                    ? new ExactPointContainmentReport(CertificationStatus.CertifiedInvalid,
                        ExactPointContainmentKind.Unknown, 0, -1, error)
                    : UnknownPoint(error);

            return ClassifyPointAgainstPreparedMaterial(point, triangles, transform.Determinant.Sign);
        }

        /// <summary>
        /// Proves two solids penetration-free. First every pair of boundary triangles is exactly
        /// classified and must be disjoint; then each connected shell receives one control-point
        /// containment test in the opposite solid, in both directions. Clearance is a separate gate.
        /// </summary>
        public static ExactMeshPenetrationReport ValidatePair(HalfEdgeMesh meshA, MeshTopologyExpectation expectationA,
            HalfEdgeMesh meshB, MeshTopologyExpectation expectationB, long maximumPairTests = 2000000L)
        {
            return ValidatePair(meshA, ExactAffineTransform3.Identity, expectationA,
                meshB, ExactAffineTransform3.Identity, expectationB, maximumPairTests);
        }

        public static ExactMeshPenetrationReport ValidatePair(HalfEdgeMesh meshA, ExactAffineTransform3 transformA,
            MeshTopologyExpectation expectationA, HalfEdgeMesh meshB, ExactAffineTransform3 transformB,
            MeshTopologyExpectation expectationB, long maximumPairTests = 2000000L)
        {
            if (meshA == null || meshB == null) throw new ArgumentNullException(meshA == null ? nameof(meshA) : nameof(meshB));
            if (maximumPairTests < 1L) throw new ArgumentOutOfRangeException(nameof(maximumPairTests));
            if (transformA.Determinant.IsZero || transformB.Determinant.IsZero)
                return new ExactMeshPenetrationReport(CertificationStatus.CertifiedInvalid, 0L, 0,
                    "A singular exact affine transform collapses one of the solids.");

            // First certify boundary separation independently of the B-Rep shell expectation.
            // An exact cross-boundary intersection is already a decisive violation even when the
            // expected genus/orientation contract has not yet been supplied by the document layer.
            var trianglesA = new List<ExactMeshTriangleCell>();
            var trianglesB = new List<ExactMeshTriangleCell>();
            string errorA = string.Empty, errorB = string.Empty;
            if (!TryTriangulate(meshA, transformA, trianglesA, out errorA) ||
                !TryTriangulate(meshB, transformB, trianglesB, out errorB))
                return new ExactMeshPenetrationReport(CertificationStatus.Unknown, 0L, 0,
                    "Cross-solid boundary could not be converted into exact planar triangle cells: " +
                    (string.IsNullOrEmpty(errorA) ? errorB : errorA));

            if (trianglesA.Count == 0 || trianglesB.Count == 0)
                return new ExactMeshPenetrationReport(CertificationStatus.Unknown, 0L, 0,
                    "A cross-solid boundary has no certified triangle cells.");

            long tested = 0L;
            for (int i = 0; i < trianglesA.Count; i++)
            {
                ExactMeshTriangleCell a = trianglesA[i];
                Aabb boundsA = Bounds(a);
                for (int j = 0; j < trianglesB.Count; j++)
                {
                    ExactMeshTriangleCell b = trianglesB[j];
                    if (!BoundsIntersect(boundsA, Bounds(b))) continue;
                    if (tested >= maximumPairTests)
                        return new ExactMeshPenetrationReport(CertificationStatus.Unknown, tested, 0,
                            "Exact cross-solid Triangle-Triangle pair budget exhausted; unresolved boundary pairs remain.");
                    tested++;
                    ExactIntersectionResult intersection = ExactTriangleIntersection.Classify(
                        a.A, a.B, a.C, b.A, b.B, b.C);
                    if (!intersection.IsEmpty)
                        return new ExactMeshPenetrationReport(CertificationStatus.CertifiedInvalid, tested, 0,
                            "A cross-solid boundary triangle pair intersects exactly: A.face=" + a.FaceIndex +
                            ", B.face=" + b.FaceIndex + ", kind=" + intersection.Kind + ".");
                }
            }

            ExactMeshTopologyReport topologyA = ExactMeshTopologyValidator.Validate(meshA, expectationA);
            ExactMeshTopologyReport topologyB = ExactMeshTopologyValidator.Validate(meshB, expectationB);
            if (topologyA.Status == CertificationStatus.CertifiedInvalid ||
                topologyB.Status == CertificationStatus.CertifiedInvalid)
                return new ExactMeshPenetrationReport(CertificationStatus.CertifiedInvalid, tested, 0,
                    "A cross-solid penetration precondition failed by a certified topology contradiction: " +
                    topologyA.Summary + " | " + topologyB.Summary);
            if (topologyA.Status != CertificationStatus.CertifiedValid ||
                topologyB.Status != CertificationStatus.CertifiedValid)
                return new ExactMeshPenetrationReport(CertificationStatus.Unknown, tested, 0,
                    "Boundaries are disjoint, but a B-Rep shell expectation is missing or unresolved; bidirectional containment remains UNKNOWN.");

            ExactMeshIntersectionReport selfA = TriangleMeshIntersectionValidator.ValidateCertified(meshA);
            ExactMeshIntersectionReport selfB = TriangleMeshIntersectionValidator.ValidateCertified(meshB);
            if (selfA.Status == CertificationStatus.CertifiedInvalid || selfB.Status == CertificationStatus.CertifiedInvalid)
                return new ExactMeshPenetrationReport(CertificationStatus.CertifiedInvalid, tested, 0,
                    "A source solid has an exactly detected self-intersection: " + selfA.Diagnostic + " | " + selfB.Diagnostic);
            if (selfA.Status != CertificationStatus.CertifiedValid || selfB.Status != CertificationStatus.CertifiedValid)
                return new ExactMeshPenetrationReport(CertificationStatus.Unknown, tested, 0,
                    "Cross-boundary pairs are disjoint, but a full exact self-intersection precondition is unresolved.");

            // The topology validator's deterministic control vertex is used only after the
            // full shell contract and self-intersection-free preconditions are satisfied.
            int controls = 0;
            ExactMeshPenetrationReport directionAB = TestShellControls(meshA, transformA, topologyA,
                meshB, transformB, expectationB, ref controls, tested);
            if (directionAB.Status != CertificationStatus.CertifiedValid) return directionAB;
            ExactMeshPenetrationReport directionBA = TestShellControls(meshB, transformB, topologyB,
                meshA, transformA, expectationA, ref controls, tested);
            if (directionBA.Status != CertificationStatus.CertifiedValid) return directionBA;

            return new ExactMeshPenetrationReport(CertificationStatus.CertifiedValid, tested, controls,
                "Cross-solid boundaries are exactly disjoint and every connected shell control point is outside the opposite solid's material in both directions. Full bidirectional containment gate passed.");
        }

        private static ExactMeshPenetrationReport TestShellControls(HalfEdgeMesh source,
            ExactAffineTransform3 sourceTransform, ExactMeshTopologyReport sourceTopology,
            HalfEdgeMesh target, ExactAffineTransform3 targetTransform,
            MeshTopologyExpectation targetExpectation, ref int controls, long testedPairs)
        {
            for (int i = 0; i < sourceTopology.Shells.Count; i++)
            {
                int vertex = sourceTopology.Shells[i].ControlVertexIndex;
                if (vertex < 0 || vertex >= source.VertexCount)
                    return new ExactMeshPenetrationReport(CertificationStatus.Unknown, testedPairs, controls,
                        "A connected shell has no valid representative control vertex.");
                ExactVector3 point = sourceTransform.TransformPoint(
                    ExactVector3.FromKernel(source.GetVertex(vertex).Position));
                ExactPointContainmentReport containment = ClassifyPoint(target, targetTransform, point, targetExpectation);
                controls++;
                if (containment.Status == CertificationStatus.CertifiedInvalid ||
                    containment.Kind == ExactPointContainmentKind.InsideMaterial)
                    return new ExactMeshPenetrationReport(CertificationStatus.CertifiedInvalid, testedPairs, controls,
                        "A shell control point lies in the opposite solid's material: " + containment.Diagnostic);
                if (containment.Status != CertificationStatus.CertifiedValid ||
                    containment.Kind != ExactPointContainmentKind.OutsideMaterial)
                    return new ExactMeshPenetrationReport(CertificationStatus.Unknown, testedPairs, controls,
                        "Bidirectional shell containment is unresolved: " + containment.Diagnostic);
            }
            return new ExactMeshPenetrationReport(CertificationStatus.CertifiedValid, testedPairs, controls,
                "All connected shell control points were classified outside the target solid.");
        }

        /// <summary>
        /// Reuses an already prepared exact target solid for multiple point-in-material queries.
        /// This is the same exact predicate used by ClassifyPoint; topology and triangle preparation
        /// are separated only to avoid repeating them for every shell control point.
        /// </summary>
        internal static ExactPointContainmentReport ClassifyPointAgainstPreparedMaterial(
            ExactVector3 point, List<ExactMeshTriangleCell> triangles, int transformDeterminantSign)
        {
            if (triangles == null || triangles.Count == 0)
                return new ExactPointContainmentReport(CertificationStatus.Unknown,
                    ExactPointContainmentKind.Unknown, 0, -1, "The prepared target solid has no exact triangle cells.");
            if (transformDeterminantSign != -1 && transformDeterminantSign != 1)
                return new ExactPointContainmentReport(CertificationStatus.CertifiedInvalid,
                    ExactPointContainmentKind.Unknown, 0, -1, "The target transform determinant sign is not ±1.");

            for (int i = 0; i < triangles.Count; i++)
            {
                bool onBoundary;
                if (PointInOrOnTriangle(point, triangles[i], out onBoundary))
                    return new ExactPointContainmentReport(CertificationStatus.Unknown,
                        ExactPointContainmentKind.Boundary, 0, -1,
                        "The query point lies on a target boundary triangle; strict containment is undefined at boundary points.");
            }

            long maximumCandidate;
            try { maximumCandidate = checked(8L * triangles.Count + 1L); }
            catch (OverflowException)
            {
                return new ExactPointContainmentReport(CertificationStatus.Unknown,
                    ExactPointContainmentKind.Unknown, 0, -1,
                    "The deterministic exact generic-ray candidate bound overflowed.");
            }

            for (long k = 0; k < maximumCandidate; k++)
            {
                ExactVector3 direction = new ExactVector3(ExactRational.One,
                    new ExactRational(k), new ExactRational(k) * new ExactRational(k) + ExactRational.One);
                int winding;
                bool generic;
                if (!TryCountOrientedRayCrossings(point, direction, triangles, out winding, out generic))
                    continue;
                if (!generic) continue;

                // A reflection reverses the oriented surface winding. Normalize by det sign so
                // positive material winding remains +1 in world space as well.
                winding *= transformDeterminantSign;
                if (winding == 0)
                    return new ExactPointContainmentReport(CertificationStatus.CertifiedValid,
                        ExactPointContainmentKind.OutsideMaterial, winding, k,
                        "Exact oriented ray count gives winding zero (outside material, including valid void regions).");
                if (winding == 1)
                    return new ExactPointContainmentReport(CertificationStatus.CertifiedValid,
                        ExactPointContainmentKind.InsideMaterial, winding, k,
                        "Exact oriented ray count gives winding one (inside material).");
                return new ExactPointContainmentReport(CertificationStatus.CertifiedInvalid,
                    ExactPointContainmentKind.Unknown, winding, k,
                    "The exact oriented winding is not 0 or 1; the target does not represent a regular positively oriented solid at this point.");
            }

            return new ExactPointContainmentReport(CertificationStatus.Unknown,
                ExactPointContainmentKind.Unknown, 0, -1,
                "The deterministic exact generic-ray candidate bound was exhausted.");
        }

        internal static bool TryPrepare(HalfEdgeMesh mesh, ExactAffineTransform3 transform,
            MeshTopologyExpectation expectation, out ExactMeshTopologyReport topology,
            out List<ExactMeshTriangleCell> triangles, out string error)
        {
            topology = ExactMeshTopologyValidator.Validate(mesh, expectation);
            triangles = new List<ExactMeshTriangleCell>();
            error = string.Empty;
            if (topology.Status != CertificationStatus.CertifiedValid)
            {
                error = "Topology status " + topology.Status + ": " + topology.Summary;
                return false;
            }
            ExactMeshIntersectionReport selfIntersection = TriangleMeshIntersectionValidator.ValidateCertified(mesh);
            if (selfIntersection.Status != CertificationStatus.CertifiedValid)
            {
                error = "Target mesh self-intersection/face triangulation status " + selfIntersection.Status +
                    ": " + selfIntersection.Diagnostic;
                return false;
            }
            if (!TryTriangulate(mesh, transform, triangles, out error)) return false;
            if (triangles.Count == 0)
            {
                error = "The solid has no triangles.";
                return false;
            }
            return true;
        }

        internal static bool TryTriangulate(HalfEdgeMesh mesh, ExactAffineTransform3 transform,
            List<ExactMeshTriangleCell> output, out string error)
        {
            return TryTriangulate(mesh, transform, null, output, out error);
        }

        internal static bool TryTriangulate(HalfEdgeMesh mesh, ExactAffineTransform3 transform,
            HashSet<int> includedFaceIndices, List<ExactMeshTriangleCell> output, out string error)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (output == null) throw new ArgumentNullException(nameof(output));
            error = string.Empty;
            for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
            {
                if (includedFaceIndices != null && !includedFaceIndices.Contains(faceIndex)) continue;
                int[] indices = mesh.GetFaceVertexIndices(faceIndex);
                if (indices == null || indices.Length < 3)
                { error = "Face " + faceIndex + " has fewer than three vertices."; return false; }
                var points = new ExactVector3[indices.Length];
                var projected = new ExactVector2[indices.Length];
                for (int i = 0; i < indices.Length; i++)
                {
                    if (indices[i] < 0 || indices[i] >= mesh.VertexCount)
                    { error = "Face " + faceIndex + " has an invalid vertex index."; return false; }
                    KernelVector3 position = mesh.GetVertex(indices[i]).Position;
                    if (!position.IsFinite)
                    { error = "Face " + faceIndex + " has a non-finite coordinate."; return false; }
                    points[i] = transform.TransformPoint(ExactVector3.FromKernel(position));
                    for (int j = 0; j < i; j++)
                        if (indices[i] == indices[j])
                        { error = "Face " + faceIndex + " repeats a topological vertex."; return false; }
                }

                ExactVector3 normal = FindNormal(points);
                if (IsZero(normal)) { error = "Face " + faceIndex + " has zero area."; return false; }
                for (int i = 1; i < points.Length; i++)
                    if (!ExactVector3.Dot(normal, points[i] - points[0]).IsZero)
                    { error = "Face " + faceIndex + " is not exactly planar."; return false; }

                int drop = DominantAxis(normal);
                for (int i = 0; i < points.Length; i++) projected[i] = Project(points[i], drop);
                ExactRational area2 = ExactRational.Zero;
                for (int i = 0; i < projected.Length; i++)
                {
                    ExactVector2 a = projected[i], b = projected[(i + 1) % projected.Length];
                    area2 += a.X * b.Y - a.Y * b.X;
                }
                if (area2.IsZero || !IsSimplePolygon(projected))
                { error = "Face " + faceIndex + " is degenerate or has a non-simple boundary."; return false; }

                int orientation = area2.Sign;
                var active = new List<int>(indices.Length);
                for (int i = 0; i < indices.Length; i++) active.Add(i);
                var ears = new List<int[]>();
                int guard = 0;
                while (active.Count > 3 && guard++ < indices.Length * indices.Length)
                {
                    bool clipped = false;
                    for (int i = 0; i < active.Count; i++)
                    {
                        int prev = active[(i + active.Count - 1) % active.Count];
                        int curr = active[i];
                        int next = active[(i + 1) % active.Count];
                        if (ExactTriangleIntersection.Orient2D(projected[prev], projected[curr], projected[next]) * orientation <= 0)
                            continue;
                        bool contains = false;
                        for (int j = 0; j < active.Count; j++)
                        {
                            int p = active[j];
                            if (p == prev || p == curr || p == next) continue;
                            if (PointInTriangle2D(projected[p], projected[prev], projected[curr], projected[next], orientation))
                            { contains = true; break; }
                        }
                        if (contains) continue;
                        ears.Add(new[] { prev, curr, next });
                        active.RemoveAt(i); clipped = true; break;
                    }
                    if (!clipped) { error = "Exact ear clipping failed for face " + faceIndex + "."; return false; }
                }
                if (active.Count != 3 || ExactTriangleIntersection.Orient2D(
                    projected[active[0]], projected[active[1]], projected[active[2]]) * orientation <= 0)
                { error = "Face " + faceIndex + " ended with a degenerate triangle."; return false; }
                ears.Add(new[] { active[0], active[1], active[2] });

                for (int i = 0; i < ears.Count; i++)
                {
                    int ia = ears[i][0], ib = ears[i][1], ic = ears[i][2];
                    ExactVector3 a = points[ia], b = points[ib], c = points[ic];
                    ExactVector3 triNormal = ExactVector3.Cross(b - a, c - a);
                    output.Add(new ExactMeshTriangleCell
                    {
                        FaceIndex = faceIndex,
                        LocalTriangleIndex = i,
                        VertexA = indices[ia], VertexB = indices[ib], VertexC = indices[ic],
                        A = a, B = b, C = c, Normal = triNormal,
                        MinX = Min(a.X, Min(b.X, c.X)), MinY = Min(a.Y, Min(b.Y, c.Y)), MinZ = Min(a.Z, Min(b.Z, c.Z)),
                        MaxX = Max(a.X, Max(b.X, c.X)), MaxY = Max(a.Y, Max(b.Y, c.Y)), MaxZ = Max(a.Z, Max(b.Z, c.Z))
                    });
                }
            }
            return true;
        }

        internal static bool TryCountOrientedRayCrossings(ExactVector3 point, ExactVector3 direction,
            List<ExactMeshTriangleCell> triangles, out int winding, out bool generic)
        {
            winding = 0; generic = true;
            for (int i = 0; i < triangles.Count; i++)
            {
                ExactMeshTriangleCell triangle = triangles[i];
                ExactRational numerator = ExactVector3.Dot(triangle.Normal, triangle.A - point);
                ExactRational denominator = ExactVector3.Dot(triangle.Normal, direction);
                if (denominator.IsZero)
                {
                    if (numerator.IsZero) { generic = false; return false; }
                    continue;
                }
                ExactRational t = numerator / denominator;
                if (t.Sign <= 0) continue;
                ExactVector3 hit = point + direction * t;
                ExactRational h0 = HalfSpaceValue(hit, triangle.A, triangle.B - triangle.A, triangle.Normal);
                ExactRational h1 = HalfSpaceValue(hit, triangle.B, triangle.C - triangle.B, triangle.Normal);
                ExactRational h2 = HalfSpaceValue(hit, triangle.C, triangle.A - triangle.C, triangle.Normal);
                if (h0.Sign < 0 || h1.Sign < 0 || h2.Sign < 0) continue;
                if (h0.IsZero || h1.IsZero || h2.IsZero)
                { generic = false; return false; }
                winding = checked(winding + denominator.Sign);
            }
            return true;
        }

        internal static bool PointInOrOnTriangle(ExactVector3 point, ExactMeshTriangleCell triangle, out bool onBoundary)
        {
            onBoundary = false;
            if (!ExactVector3.Dot(triangle.Normal, point - triangle.A).IsZero) return false;
            ExactRational h0 = HalfSpaceValue(point, triangle.A, triangle.B - triangle.A, triangle.Normal);
            ExactRational h1 = HalfSpaceValue(point, triangle.B, triangle.C - triangle.B, triangle.Normal);
            ExactRational h2 = HalfSpaceValue(point, triangle.C, triangle.A - triangle.C, triangle.Normal);
            if (h0.Sign < 0 || h1.Sign < 0 || h2.Sign < 0) return false;
            onBoundary = true;
            return true;
        }

        private static ExactRational HalfSpaceValue(ExactVector3 p, ExactVector3 edgeStart,
            ExactVector3 edge, ExactVector3 normal)
        { return ExactVector3.Dot(ExactVector3.Cross(edge, p - edgeStart), normal); }

        private static bool IsSimplePolygon(ExactVector2[] p)
        {
            for (int i = 0; i < p.Length; i++)
            {
                int iNext = (i + 1) % p.Length;
                if (p[i].Equals(p[iNext])) return false;
                ExactVector2 incoming = p[i] - p[(i + p.Length - 1) % p.Length];
                ExactVector2 outgoing = p[iNext] - p[i];
                if (ExactTriangleIntersection.Orient2D(p[(i + p.Length - 1) % p.Length], p[i], p[iNext]) == 0 &&
                    incoming.X * outgoing.X + incoming.Y * outgoing.Y < ExactRational.Zero) return false;
                for (int j = i + 1; j < p.Length; j++)
                {
                    int jNext = (j + 1) % p.Length;
                    if (i == j || iNext == j || jNext == i) continue;
                    if (SegmentsIntersect2D(p[i], p[iNext], p[j], p[jNext])) return false;
                }
            }
            return true;
        }

        private static bool SegmentsIntersect2D(ExactVector2 a, ExactVector2 b, ExactVector2 c, ExactVector2 d)
        {
            int o1 = ExactTriangleIntersection.Orient2D(a, b, c);
            int o2 = ExactTriangleIntersection.Orient2D(a, b, d);
            int o3 = ExactTriangleIntersection.Orient2D(c, d, a);
            int o4 = ExactTriangleIntersection.Orient2D(c, d, b);
            if (o1 == 0 && OnSegment(a, b, c)) return true;
            if (o2 == 0 && OnSegment(a, b, d)) return true;
            if (o3 == 0 && OnSegment(c, d, a)) return true;
            if (o4 == 0 && OnSegment(c, d, b)) return true;
            return o1 * o2 < 0 && o3 * o4 < 0;
        }

        private static bool OnSegment(ExactVector2 a, ExactVector2 b, ExactVector2 p)
        { return p.X >= Min(a.X, b.X) && p.X <= Max(a.X, b.X) && p.Y >= Min(a.Y, b.Y) && p.Y <= Max(a.Y, b.Y); }

        private static bool PointInTriangle2D(ExactVector2 p, ExactVector2 a, ExactVector2 b, ExactVector2 c, int sign)
        {
            return ExactTriangleIntersection.Orient2D(a, b, p) * sign >= 0 &&
                ExactTriangleIntersection.Orient2D(b, c, p) * sign >= 0 &&
                ExactTriangleIntersection.Orient2D(c, a, p) * sign >= 0;
        }

        private static ExactVector3 FindNormal(ExactVector3[] points)
        {
            for (int i = 1; i < points.Length - 1; i++)
                for (int j = i + 1; j < points.Length; j++)
                {
                    ExactVector3 normal = ExactVector3.Cross(points[i] - points[0], points[j] - points[0]);
                    if (!IsZero(normal)) return normal;
                }
            return new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero);
        }

        private static bool IsZero(ExactVector3 value)
        { return value.X.IsZero && value.Y.IsZero && value.Z.IsZero; }

        private static int DominantAxis(ExactVector3 normal)
        {
            ExactRational x = normal.X.Abs(), y = normal.Y.Abs(), z = normal.Z.Abs();
            return x >= y && x >= z ? 0 : (y >= z ? 1 : 2);
        }

        private static ExactVector2 Project(ExactVector3 p, int axis)
        { return axis == 0 ? new ExactVector2(p.Y, p.Z) : (axis == 1 ? new ExactVector2(p.X, p.Z) : new ExactVector2(p.X, p.Y)); }

        private static Aabb Bounds(ExactMeshTriangleCell t)
        { return new Aabb { MinX = t.MinX, MinY = t.MinY, MinZ = t.MinZ, MaxX = t.MaxX, MaxY = t.MaxY, MaxZ = t.MaxZ }; }

        private static bool BoundsIntersect(Aabb a, Aabb b)
        {
            return a.MinX <= b.MaxX && a.MaxX >= b.MinX && a.MinY <= b.MaxY && a.MaxY >= b.MinY &&
                a.MinZ <= b.MaxZ && a.MaxZ >= b.MinZ;
        }

        private static ExactPointContainmentReport UnknownPoint(string diagnostic)
        { return new ExactPointContainmentReport(CertificationStatus.Unknown, ExactPointContainmentKind.Unknown, 0, -1, diagnostic); }

        private static ExactRational Min(ExactRational a, ExactRational b) { return a <= b ? a : b; }
        private static ExactRational Max(ExactRational a, ExactRational b) { return a >= b ? a : b; }
    }
}
