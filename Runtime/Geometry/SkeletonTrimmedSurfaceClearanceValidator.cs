using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum TriangleMeshClearanceStatus
    {
        Clear = 0,
        Insufficient = 1,
        AtRisk = 2,
        ConnectedInterface = 3
    }

    /// <summary>
    /// Certified separation result for independent piecewise-planar HalfEdgeMesh surfaces, or an
    /// explicit connected-interface disposition. Connected-interface reports carry no numerical
    /// clearance bound because the two components form one designed structural joint.
    /// </summary>
    public sealed class TriangleMeshClearanceReport
    {
        public TriangleMeshClearanceStatus Status { get; }
        /// <summary>True only when an independent-surface clearance was numerically certified.</summary>
        public bool IsClear { get { return Status == TriangleMeshClearanceStatus.Clear; } }
        /// <summary>
        /// True when this pair has a valid disposition for assembly: either independent surfaces
        /// meet the clearance requirement or the pair is an intentional port connection whose
        /// validity is enforced by weld, manifold, seam, and assembled-mesh intersection gates.
        /// </summary>
        public bool IsSatisfied { get
        {
            return Status == TriangleMeshClearanceStatus.Clear ||
                Status == TriangleMeshClearanceStatus.ConnectedInterface;
        } }
        public float RequestedClearance { get; }
        public double CertifiedLowerBound { get; }
        public double MinimumMeasuredDistance { get; }
        public long CandidateTrianglePairs { get; }
        public int NarrowPhaseTrianglePairs { get; }
        public int TriangleCountA { get; }
        public int TriangleCountB { get; }
        public int ExcludedInterfaceTrianglesA { get; }
        public int ExcludedInterfaceTrianglesB { get; }
        public TopologyId WitnessFaceA { get; }
        public TopologyId WitnessFaceB { get; }
        public int WitnessTriangleA { get; }
        public int WitnessTriangleB { get; }
        public double NumericTolerance { get; }
        public string CertificateMethod { get; }
        public string Diagnostic { get; }

        internal TriangleMeshClearanceReport(TriangleMeshClearanceStatus status, float requestedClearance,
            double certifiedLowerBound, double minimumMeasuredDistance, long candidatePairs,
            int testedPairs, int triangleCountA, int triangleCountB,
            int excludedA, int excludedB, TopologyId witnessFaceA, TopologyId witnessFaceB,
            int witnessTriangleA, int witnessTriangleB, double numericTolerance,
            string diagnostic, string certificateMethod = null)
        {
            Status = status;
            RequestedClearance = requestedClearance;
            CertifiedLowerBound = certifiedLowerBound;
            MinimumMeasuredDistance = minimumMeasuredDistance;
            CandidateTrianglePairs = candidatePairs;
            NarrowPhaseTrianglePairs = testedPairs;
            TriangleCountA = triangleCountA;
            TriangleCountB = triangleCountB;
            ExcludedInterfaceTrianglesA = excludedA;
            ExcludedInterfaceTrianglesB = excludedB;
            WitnessFaceA = witnessFaceA;
            WitnessFaceB = witnessFaceB;
            WitnessTriangleA = witnessTriangleA;
            WitnessTriangleB = witnessTriangleB;
            NumericTolerance = numericTolerance;
            CertificateMethod = string.IsNullOrWhiteSpace(certificateMethod)
                ? "piecewise-planar-triangle-distance" : certificateMethod;
            Diagnostic = diagnostic ?? string.Empty;
        }

        public string ToSummary()
        {
            string measured = double.IsPositiveInfinity(MinimumMeasuredDistance)
                ? "not-needed" : double.IsNaN(MinimumMeasuredDistance)
                    ? "not-applicable" : MinimumMeasuredDistance.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            string lowerBound = double.IsNaN(CertifiedLowerBound)
                ? "not-applicable" : CertifiedLowerBound.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            return "status=" + Status + "; method=" + CertificateMethod +
                "; requested=" + RequestedClearance.ToString("R", System.Globalization.CultureInfo.InvariantCulture) +
                "; certifiedLowerBound=" + lowerBound +
                "; measuredCandidateMinimum=" + measured +
                "; triangles=" + TriangleCountA + "/" + TriangleCountB +
                "; excludedInterfaceTriangles=" + ExcludedInterfaceTrianglesA + "/" + ExcludedInterfaceTrianglesB +
                "; candidatePairs=" + CandidateTrianglePairs + "; narrowPhasePairs=" + NarrowPhaseTrianglePairs +
                (WitnessFaceA.IsValid ? "; witness=" + WitnessFaceA + "/" + WitnessTriangleA + " vs " + WitnessFaceB + "/" + WitnessTriangleB : string.Empty) +
                "; diagnostic=" + Diagnostic;
        }
    }

    /// <summary>
    /// Measures clearance between already-trimmed and boundary-conformed polygonal surfaces.
    /// Every candidate triangle pair is evaluated by exact feature-distance queries (vertex/face
    /// and edge/edge); an AABB BVH rejects only pairs whose box-distance lower bound is at least
    /// the requested clearance. No geometric relaxation or iterative parameter fitting occurs.
    ///
    /// Triangles incident to the supplied port-loop vertices are excluded on each side. Those
    /// triangles form the explicitly declared welded interface band; all remaining surface
    /// triangles participate. This is an exact certificate for the represented triangulated mesh,
    /// not for a hypothetical smooth surface between its stored vertices.
    /// </summary>
    public static class TriangleMeshClearanceValidator
    {
        private sealed class Triangle
        {
            public TopologyId FaceId;
            public int LocalIndex;
            public D3 A, B, C;
            public KernelBounds3 Bounds;
            public double CentroidX, CentroidY, CentroidZ;
        }

        private sealed class BvhNode
        {
            public KernelBounds3 Bounds;
            public BvhNode Left;
            public BvhNode Right;
            public int Start;
            public int Count;
            public bool IsLeaf { get { return Left == null && Right == null; } }
        }

        private sealed class IndexComparer : IComparer<int>
        {
            private readonly Triangle[] triangles;
            private readonly int axis;
            public IndexComparer(Triangle[] triangles, int axis) { this.triangles = triangles; this.axis = axis; }
            public int Compare(int x, int y)
            {
                Triangle a = triangles[x], b = triangles[y];
                double av = axis == 0 ? a.CentroidX : axis == 1 ? a.CentroidY : a.CentroidZ;
                double bv = axis == 0 ? b.CentroidX : axis == 1 ? b.CentroidY : b.CentroidZ;
                int compare = av.CompareTo(bv);
                return compare != 0 ? compare : x.CompareTo(y);
            }
        }

        private struct D3
        {
            public double X, Y, Z;
            public D3(double x, double y, double z) { X = x; Y = y; Z = z; }
            public static D3 From(KernelVector3 p) { return new D3(p.X, p.Y, p.Z); }
            public static D3 operator +(D3 a, D3 b) { return new D3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
            public static D3 operator -(D3 a, D3 b) { return new D3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
            public static D3 operator *(D3 a, double s) { return new D3(a.X * s, a.Y * s, a.Z * s); }
            public static D3 operator /(D3 a, double s) { return new D3(a.X / s, a.Y / s, a.Z / s); }
        }

        public static TriangleMeshClearanceReport Analyze(HalfEdgeMesh meshA, HalfEdgeMesh meshB,
            IEnumerable<TopologyId> interfaceVerticesA, IEnumerable<TopologyId> interfaceVerticesB,
            float minimumClearance = 0.05f)
        {
            if (meshA == null) throw new ArgumentNullException(nameof(meshA));
            if (meshB == null) throw new ArgumentNullException(nameof(meshB));
            if (!IsFinite(minimumClearance) || minimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(minimumClearance));

            HashSet<TopologyId> excludedA = ToSet(interfaceVerticesA);
            HashSet<TopologyId> excludedB = ToSet(interfaceVerticesB);
            List<Triangle> trianglesA = null, trianglesB = null;
            int excludedTrianglesA = 0, excludedTrianglesB = 0;
            string error = string.Empty;
            if (!TryBuildTriangles(meshA, excludedA, out trianglesA, out excludedTrianglesA, out error) ||
                !TryBuildTriangles(meshB, excludedB, out trianglesB, out excludedTrianglesB, out error))
            {
                return AtRisk(minimumClearance, error, trianglesA == null ? 0 : trianglesA.Count,
                    trianglesB == null ? 0 : trianglesB.Count, excludedTrianglesA, excludedTrianglesB);
            }
            if (trianglesA.Count == 0 || trianglesB.Count == 0)
                return AtRisk(minimumClearance,
                    "No testable triangles remain after removing the declared port-interface bands.",
                    trianglesA.Count, trianglesB.Count, excludedTrianglesA, excludedTrianglesB);

            KernelBounds3 allBounds = Union(GetBounds(trianglesA), GetBounds(trianglesB));
            double scale = Math.Max(allBounds.DiagonalLength, 1e-6d);
            double numericTolerance = Math.Max(scale * 1e-7d, 1e-8d);
            double searchDistance = minimumClearance + numericTolerance;
            double searchDistanceSquared = searchDistance * searchDistance;

            Triangle[] arrayA = trianglesA.ToArray();
            int[] indices = new int[arrayA.Length];
            for (int i = 0; i < indices.Length; i++) indices[i] = i;
            BvhNode root = BuildBvh(arrayA, indices, 0, indices.Length);

            long candidatePairs = 0L;
            int testedPairs = 0;
            double minimumMeasured = double.PositiveInfinity;
            Triangle witnessA = null, witnessB = null;
            D3 witnessPointA = default(D3), witnessPointB = default(D3);
            for (int i = 0; i < trianglesB.Count; i++)
                QueryCandidates(root, arrayA, indices, trianglesB[i], searchDistanceSquared,
                    ref candidatePairs, ref testedPairs, ref minimumMeasured, ref witnessA, ref witnessB,
                    ref witnessPointA, ref witnessPointB);

            if (double.IsPositiveInfinity(minimumMeasured) || minimumMeasured > minimumClearance + numericTolerance)
            {
                return new TriangleMeshClearanceReport(TriangleMeshClearanceStatus.Clear,
                    minimumClearance, minimumClearance, minimumMeasured, candidatePairs, testedPairs,
                    trianglesA.Count, trianglesB.Count, excludedTrianglesA, excludedTrianglesB,
                    default(TopologyId), default(TopologyId), -1, -1, numericTolerance,
                    "Every unexcluded triangle pair is either rejected by an AABB distance lower bound or measured above the requested surface clearance.");
            }

            TriangleMeshClearanceStatus status = minimumMeasured < minimumClearance - numericTolerance
                ? TriangleMeshClearanceStatus.Insufficient : TriangleMeshClearanceStatus.AtRisk;
            string diagnostic = status == TriangleMeshClearanceStatus.Insufficient
                ? "A concrete pair of trimmed piecewise-planar surface triangles violates the requested minimum clearance."
                : "The closest candidate is inside the numeric tolerance band; clearance cannot be certified either way.";
            return new TriangleMeshClearanceReport(status, minimumClearance, minimumMeasured,
                minimumMeasured, candidatePairs, testedPairs, trianglesA.Count, trianglesB.Count,
                excludedTrianglesA, excludedTrianglesB,
                witnessA == null ? default(TopologyId) : witnessA.FaceId,
                witnessB == null ? default(TopologyId) : witnessB.FaceId,
                witnessA == null ? -1 : witnessA.LocalIndex,
                witnessB == null ? -1 : witnessB.LocalIndex,
                numericTolerance, diagnostic + "; closestA=" + Format(witnessPointA) +
                    "; closestB=" + Format(witnessPointB) +
                    "; centroidA=" + Format(Centroid(witnessA)) +
                    "; centroidB=" + Format(Centroid(witnessB)));
        }

        internal static TriangleMeshClearanceReport CreateConnectedInterface(
            float requested, string diagnostic, TriangleMeshClearanceReport residualSurfaceClearance)
        {
            if (residualSurfaceClearance == null)
                throw new ArgumentNullException(nameof(residualSurfaceClearance));
            if (residualSurfaceClearance.Status != TriangleMeshClearanceStatus.Clear)
                throw new ArgumentException(
                    "A connected-interface disposition requires a successful clearance certificate for all non-interface surface triangles.",
                    nameof(residualSurfaceClearance));

            return new TriangleMeshClearanceReport(TriangleMeshClearanceStatus.ConnectedInterface,
                requested,
                residualSurfaceClearance.CertifiedLowerBound,
                residualSurfaceClearance.MinimumMeasuredDistance,
                residualSurfaceClearance.CandidateTrianglePairs,
                residualSurfaceClearance.NarrowPhaseTrianglePairs,
                residualSurfaceClearance.TriangleCountA,
                residualSurfaceClearance.TriangleCountB,
                residualSurfaceClearance.ExcludedInterfaceTrianglesA,
                residualSurfaceClearance.ExcludedInterfaceTrianglesB,
                residualSurfaceClearance.WitnessFaceA,
                residualSurfaceClearance.WitnessFaceB,
                residualSurfaceClearance.WitnessTriangleA,
                residualSurfaceClearance.WitnessTriangleB,
                residualSurfaceClearance.NumericTolerance,
                (diagnostic ?? string.Empty) + " Residual non-interface surfaces passed the requested clearance test: " +
                    residualSurfaceClearance.ToSummary(),
                "connected-interface+local-residual-surface-clearance");
        }

        internal static TriangleMeshClearanceReport CreateAtRisk(float requested, string diagnostic)
        {
            return AtRisk(requested, diagnostic, 0, 0, 0, 0);
        }

        private static TriangleMeshClearanceReport AtRisk(float requested, string diagnostic,
            int countA, int countB, int excludedA, int excludedB)
        {
            return new TriangleMeshClearanceReport(TriangleMeshClearanceStatus.AtRisk,
                requested, 0d, double.PositiveInfinity, 0L, 0, countA, countB,
                excludedA, excludedB, default(TopologyId), default(TopologyId), -1, -1,
                0d, diagnostic);
        }

        private static HashSet<TopologyId> ToSet(IEnumerable<TopologyId> source)
        {
            var result = new HashSet<TopologyId>();
            if (source != null) foreach (TopologyId id in source) if (id.IsValid) result.Add(id);
            return result;
        }

        private static bool TryBuildTriangles(HalfEdgeMesh mesh, HashSet<TopologyId> excludedVertices,
            out List<Triangle> triangles, out int excludedTriangleCount, out string error)
        {
            triangles = new List<Triangle>();
            excludedTriangleCount = 0;
            error = string.Empty;
            for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
            {
                int[] loop = mesh.GetFaceVertexIndices(faceIndex);
                if (loop == null || loop.Length < 3)
                { error = "Face " + faceIndex + " has fewer than three vertices."; return false; }
                bool interfaceFace = false;
                for (int i = 0; i < loop.Length; i++)
                    if (excludedVertices.Contains(mesh.GetVertex(loop[i]).Id)) { interfaceFace = true; break; }
                if (interfaceFace)
                {
                    excludedTriangleCount += loop.Length - 2;
                    continue;
                }

                KernelVector3 normal = mesh.GetFaceAreaNormal(faceIndex).Normalized;
                if (!normal.IsFinite || normal.SqrMagnitude < 0.99f)
                { error = "Face " + mesh.GetFace(faceIndex).Id + " has no stable normal."; return false; }
                int dropAxis = DominantAxis(normal);
                var projected = new List<KernelVector2>(loop.Length);
                KernelBounds3 faceBounds = default(KernelBounds3);
                for (int i = 0; i < loop.Length; i++)
                {
                    KernelVector3 point = mesh.GetVertex(loop[i]).Position;
                    if (!point.IsFinite) { error = "Face " + mesh.GetFace(faceIndex).Id + " contains a non-finite point."; return false; }
                    projected.Add(ProjectPoint(point, dropAxis));
                    faceBounds = faceBounds.IsValid ? faceBounds.Encapsulate(point) : new KernelBounds3(point, point);
                }
                double signedArea = SignedArea(projected);
                float faceScale = Math.Max(faceBounds.DiagonalLength, 1e-6f);
                float areaEpsilon = Math.Max(faceScale * faceScale * 1e-10f, 1e-20f);
                if (!SimplePolygonTriangulator.TryTriangulate(projected, signedArea > 0d,
                    out List<int> triangulated, out string triangulationError, areaEpsilon))
                { error = "Face " + mesh.GetFace(faceIndex).Id + " triangulation failed: " + triangulationError; return false; }

                for (int t = 0; t < triangulated.Count; t += 3)
                {
                    int ia = loop[triangulated[t]], ib = loop[triangulated[t + 1]], ic = loop[triangulated[t + 2]];
                    KernelVector3 pa = mesh.GetVertex(ia).Position;
                    KernelVector3 pb = mesh.GetVertex(ib).Position;
                    KernelVector3 pc = mesh.GetVertex(ic).Position;
                    D3 a = D3.From(pa), b = D3.From(pb), c = D3.From(pc);
                    D3 cross = Cross(b - a, c - a);
                    if (LengthSquared(cross) <= areaEpsilon * areaEpsilon)
                    { error = "Face " + mesh.GetFace(faceIndex).Id + " contains a degenerate clearance triangle."; return false; }
                    KernelBounds3 bounds = new KernelBounds3(
                        KernelVector3.Min(pa, KernelVector3.Min(pb, pc)),
                        KernelVector3.Max(pa, KernelVector3.Max(pb, pc)));
                    triangles.Add(new Triangle
                    {
                        FaceId = mesh.GetFace(faceIndex).Id,
                        LocalIndex = t / 3,
                        A = a, B = b, C = c,
                        Bounds = bounds,
                        CentroidX = (a.X + b.X + c.X) / 3d,
                        CentroidY = (a.Y + b.Y + c.Y) / 3d,
                        CentroidZ = (a.Z + b.Z + c.Z) / 3d
                    });
                }
            }
            return true;
        }

        private static BvhNode BuildBvh(Triangle[] triangles, int[] indices, int start, int count)
        {
            KernelBounds3 bounds = triangles[indices[start]].Bounds;
            for (int i = 1; i < count; i++) bounds = Union(bounds, triangles[indices[start + i]].Bounds);
            var node = new BvhNode { Bounds = bounds, Start = start, Count = count };
            if (count <= 8) return node;

            KernelVector3 size = bounds.Max - bounds.Min;
            int axis = size.X >= size.Y && size.X >= size.Z ? 0 : size.Y >= size.Z ? 1 : 2;
            Array.Sort(indices, start, count, new IndexComparer(triangles, axis));
            int leftCount = count / 2;
            node.Left = BuildBvh(triangles, indices, start, leftCount);
            node.Right = BuildBvh(triangles, indices, start + leftCount, count - leftCount);
            node.Count = 0;
            return node;
        }

        private static void QueryCandidates(BvhNode node, Triangle[] triangles, int[] triangleOrder, Triangle target,
            double maxDistanceSquared, ref long candidatePairs, ref int testedPairs,
            ref double minimumMeasured, ref Triangle witnessA, ref Triangle witnessB,
            ref D3 witnessPointA, ref D3 witnessPointB)
        {
            if (BoundsDistanceSquared(node.Bounds, target.Bounds) > maxDistanceSquared) return;
            if (node.IsLeaf)
            {
                for (int i = node.Start; i < node.Start + node.Count; i++)
                {
                    // BuildBvh sorts triangleOrder in-place to make each leaf spatially coherent.
                    // Leaf traversal must resolve the sorted order back to the source triangle;
                    // indexing triangles by the leaf's array position can silently omit candidates.
                    Triangle candidate = triangles[triangleOrder[i]];
                    if (BoundsDistanceSquared(candidate.Bounds, target.Bounds) > maxDistanceSquared) continue;
                    candidatePairs++;
                    testedPairs++;
                    double distance = TriangleDistance(candidate, target, out D3 pointA, out D3 pointB);
                    if (distance < minimumMeasured)
                    {
                        minimumMeasured = distance; witnessA = candidate; witnessB = target;
                        witnessPointA = pointA; witnessPointB = pointB;
                    }
                }
                return;
            }
            QueryCandidates(node.Left, triangles, triangleOrder, target, maxDistanceSquared,
                ref candidatePairs, ref testedPairs, ref minimumMeasured, ref witnessA, ref witnessB,
                ref witnessPointA, ref witnessPointB);
            QueryCandidates(node.Right, triangles, triangleOrder, target, maxDistanceSquared,
                ref candidatePairs, ref testedPairs, ref minimumMeasured, ref witnessA, ref witnessB,
                ref witnessPointA, ref witnessPointB);
        }

        private static double TriangleDistance(Triangle a, Triangle b, out D3 closestA, out D3 closestB)
        {
            double scale = Math.Max(1d, Math.Max(BoundsDiagonal(a.Bounds), BoundsDiagonal(b.Bounds)));
            if (TrianglesIntersectOrTouch(a, b, scale * 1e-10d))
            {
                closestA = Centroid(a);
                closestB = closestA;
                return 0d;
            }

            double best = double.PositiveInfinity;
            closestA = default(D3);
            closestB = default(D3);
            ConsiderPointTriangle(a.A, b, true, ref best, ref closestA, ref closestB);
            ConsiderPointTriangle(a.B, b, true, ref best, ref closestA, ref closestB);
            ConsiderPointTriangle(a.C, b, true, ref best, ref closestA, ref closestB);
            ConsiderPointTriangle(b.A, a, false, ref best, ref closestA, ref closestB);
            ConsiderPointTriangle(b.B, a, false, ref best, ref closestA, ref closestB);
            ConsiderPointTriangle(b.C, a, false, ref best, ref closestA, ref closestB);

            D3[] ea = { a.A, a.B, a.C };
            D3[] eb = { b.A, b.B, b.C };
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                ClosestSegmentPoints(ea[i], ea[(i + 1) % 3], eb[j], eb[(j + 1) % 3],
                    out D3 pa, out D3 pb);
                double distanceSquared = LengthSquared(pa - pb);
                if (distanceSquared < best)
                { best = distanceSquared; closestA = pa; closestB = pb; }
            }
            return Math.Sqrt(Math.Max(0d, best));
        }

        private static void ConsiderPointTriangle(D3 point, Triangle triangle, bool pointBelongsToA,
            ref double best, ref D3 closestA, ref D3 closestB)
        {
            ClosestPointOnTriangle(point, triangle.A, triangle.B, triangle.C, out D3 projected);
            double distanceSquared = LengthSquared(point - projected);
            if (distanceSquared >= best) return;
            best = distanceSquared;
            if (pointBelongsToA) { closestA = point; closestB = projected; }
            else { closestA = projected; closestB = point; }
        }

        private static D3 Centroid(Triangle triangle)
        {
            return (triangle.A + triangle.B + triangle.C) / 3d;
        }

        private static string Format(D3 p)
        {
            return "(" + p.X.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                p.Y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + "," +
                p.Z.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ")";
        }

        private static bool TrianglesIntersectOrTouch(Triangle a, Triangle b, double tolerance)
        {
            D3[] ea = { a.B - a.A, a.C - a.B, a.A - a.C };
            D3[] eb = { b.B - b.A, b.C - b.B, b.A - b.C };
            D3 na = Cross(ea[0], a.C - a.A);
            D3 nb = Cross(eb[0], b.C - b.A);
            var axes = new List<D3>(17) { na, nb };
            for (int i = 0; i < 3; i++)
            {
                axes.Add(Cross(na, ea[i]));
                axes.Add(Cross(nb, eb[i]));
                for (int j = 0; j < 3; j++) axes.Add(Cross(ea[i], eb[j]));
            }
            for (int axisIndex = 0; axisIndex < axes.Count; axisIndex++)
            {
                D3 axis = axes[axisIndex];
                double lengthSquared = LengthSquared(axis);
                if (lengthSquared <= 1e-28d) continue;
                double length = Math.Sqrt(lengthSquared);
                double a0 = Dot(a.A, axis), a1 = Dot(a.B, axis), a2 = Dot(a.C, axis);
                double b0 = Dot(b.A, axis), b1 = Dot(b.B, axis), b2 = Dot(b.C, axis);
                double minA = Math.Min(a0, Math.Min(a1, a2));
                double maxA = Math.Max(a0, Math.Max(a1, a2));
                double minB = Math.Min(b0, Math.Min(b1, b2));
                double maxB = Math.Max(b0, Math.Max(b1, b2));
                if (maxA < minB - tolerance * length || maxB < minA - tolerance * length) return false;
            }
            return true;
        }

        private static void ClosestPointOnTriangle(D3 p, D3 a, D3 b, D3 c, out D3 closest)
        {
            D3 ab = b - a, ac = c - a, ap = p - a;
            double d1 = Dot(ab, ap), d2 = Dot(ac, ap);
            if (d1 <= 0d && d2 <= 0d) { closest = a; return; }
            D3 bp = p - b;
            double d3 = Dot(ab, bp), d4 = Dot(ac, bp);
            if (d3 >= 0d && d4 <= d3) { closest = b; return; }
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0d && d1 >= 0d && d3 <= 0d)
            {
                double v = d1 / (d1 - d3);
                closest = a + ab * v;
                return;
            }
            D3 cp = p - c;
            double d5 = Dot(ab, cp), d6 = Dot(ac, cp);
            if (d6 >= 0d && d5 <= d6) { closest = c; return; }
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0d && d2 >= 0d && d6 <= 0d)
            {
                double w = d2 / (d2 - d6);
                closest = a + ac * w;
                return;
            }
            double va = d3 * d6 - d5 * d4;
            if (va <= 0d && (d4 - d3) >= 0d && (d5 - d6) >= 0d)
            {
                double w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                closest = b + (c - b) * w;
                return;
            }
            double denominator = 1d / (va + vb + vc);
            double vFace = vb * denominator;
            double wFace = vc * denominator;
            closest = a + ab * vFace + ac * wFace;
        }

        private static double SegmentSegmentDistanceSquared(D3 p1, D3 q1, D3 p2, D3 q2)
        {
            ClosestSegmentPoints(p1, q1, p2, q2, out D3 c1, out D3 c2);
            return LengthSquared(c1 - c2);
        }

        private static void ClosestSegmentPoints(D3 p1, D3 q1, D3 p2, D3 q2,
            out D3 c1, out D3 c2)
        {
            D3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            double a = Dot(d1, d1), e = Dot(d2, d2), f = Dot(d2, r);
            double s, t;
            if (a <= 1e-28d && e <= 1e-28d) { s = 0d; t = 0d; }
            else if (a <= 1e-28d) { s = 0d; t = Clamp01(f / e); }
            else
            {
                double c = Dot(d1, r);
                if (e <= 1e-28d) { t = 0d; s = Clamp01(-c / a); }
                else
                {
                    double b = Dot(d1, d2);
                    double denominator = a * e - b * b;
                    s = Math.Abs(denominator) > 1e-28d ? Clamp01((b * f - c * e) / denominator) : 0d;
                    t = (b * s + f) / e;
                    if (t < 0d) { t = 0d; s = Clamp01(-c / a); }
                    else if (t > 1d) { t = 1d; s = Clamp01((b - c) / a); }
                }
            }
            c1 = p1 + d1 * s;
            c2 = p2 + d2 * t;
        }

        private static double BoundsDistanceSquared(KernelBounds3 a, KernelBounds3 b)
        {
            double dx = a.Max.X < b.Min.X ? b.Min.X - a.Max.X : b.Max.X < a.Min.X ? a.Min.X - b.Max.X : 0d;
            double dy = a.Max.Y < b.Min.Y ? b.Min.Y - a.Max.Y : b.Max.Y < a.Min.Y ? a.Min.Y - b.Max.Y : 0d;
            double dz = a.Max.Z < b.Min.Z ? b.Min.Z - a.Max.Z : b.Max.Z < a.Min.Z ? a.Min.Z - b.Max.Z : 0d;
            return dx * dx + dy * dy + dz * dz;
        }

        private static KernelBounds3 GetBounds(IList<Triangle> triangles)
        {
            KernelBounds3 bounds = triangles[0].Bounds;
            for (int i = 1; i < triangles.Count; i++) bounds = KernelBounds3.Union(bounds, triangles[i].Bounds);
            return bounds;
        }

        private static KernelBounds3 Union(KernelBounds3 a, KernelBounds3 b)
        {
            return new KernelBounds3(KernelVector3.Min(a.Min, b.Min), KernelVector3.Max(a.Max, b.Max));
        }
        private static double BoundsDiagonal(KernelBounds3 bounds) { return bounds.DiagonalLength; }
        private static int DominantAxis(KernelVector3 normal)
        {
            float x = Math.Abs(normal.X), y = Math.Abs(normal.Y), z = Math.Abs(normal.Z);
            return x >= y && x >= z ? 0 : y >= x && y >= z ? 1 : 2;
        }
        private static KernelVector2 ProjectPoint(KernelVector3 p, int dropAxis)
        {
            if (dropAxis == 0) return new KernelVector2(p.Y, p.Z);
            if (dropAxis == 1) return new KernelVector2(p.X, p.Z);
            return new KernelVector2(p.X, p.Y);
        }
        private static double SignedArea(IReadOnlyList<KernelVector2> points)
        {
            double area = 0d;
            for (int i = 0; i < points.Count; i++)
            {
                KernelVector2 a = points[i], b = points[(i + 1) % points.Count];
                area += (double)a.X * b.Y - (double)a.Y * b.X;
            }
            return area * 0.5d;
        }
        private static D3 Cross(D3 a, D3 b) { return new D3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X); }
        private static double Dot(D3 a, D3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        private static double LengthSquared(D3 a) { return Dot(a, a); }
        private static double Clamp01(double value) { return value < 0d ? 0d : value > 1d ? 1d : value; }
        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    public sealed class SkeletonTrimmedSurfaceClearanceRecord
    {
        public string SpanId { get; }
        public TriangleMeshClearanceReport Report { get; }
        public SkeletonTrimmedSurfaceClearanceRecord(string spanId, TriangleMeshClearanceReport report)
        {
            SpanId = spanId ?? string.Empty;
            Report = report ?? throw new ArgumentNullException(nameof(report));
        }
    }
}
