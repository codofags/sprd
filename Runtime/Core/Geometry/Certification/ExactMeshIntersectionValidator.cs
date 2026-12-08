using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public sealed class ExactMeshIntersectionIssue
    {
        public TopologyId FaceA { get; private set; }
        public TopologyId FaceB { get; private set; }
        public int TriangleA { get; private set; }
        public int TriangleB { get; private set; }
        public ExactIntersectionKind Intersection { get; private set; }
        public string Diagnostic { get; private set; }

        internal ExactMeshIntersectionIssue(TopologyId faceA, TopologyId faceB, int triangleA, int triangleB,
            ExactIntersectionKind intersection, string diagnostic)
        {
            FaceA = faceA; FaceB = faceB; TriangleA = triangleA; TriangleB = triangleB;
            Intersection = intersection; Diagnostic = diagnostic ?? string.Empty;
        }
    }

    public sealed class ExactMeshGeometryReport
    {
        public CertificationStatus Status { get; private set; }
        public int FaceCount { get; private set; }
        public int TriangleCount { get; private set; }
        public string Diagnostic { get; private set; }

        internal ExactMeshGeometryReport(CertificationStatus status, int faceCount, int triangleCount, string diagnostic)
        {
            Status = status; FaceCount = faceCount; TriangleCount = triangleCount;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    public sealed class ExactMeshIntersectionReport
    {
        private readonly List<ExactMeshIntersectionIssue> issues;
        public CertificationStatus Status { get; private set; }
        public int TriangleCount { get; private set; }
        public long CandidatePairCount { get; private set; }
        public long TestedPairCount { get; private set; }
        public bool ResourceLimitReached { get; private set; }
        public string Diagnostic { get; private set; }
        public IReadOnlyList<ExactMeshIntersectionIssue> Issues { get { return issues.AsReadOnly(); } }

        internal ExactMeshIntersectionReport(CertificationStatus status, int triangleCount, long candidates,
            long tested, bool resourceLimitReached, List<ExactMeshIntersectionIssue> issues, string diagnostic)
        {
            Status = status; TriangleCount = triangleCount; CandidatePairCount = candidates;
            TestedPairCount = tested; ResourceLimitReached = resourceLimitReached;
            this.issues = issues ?? new List<ExactMeshIntersectionIssue>();
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>
    /// Exact final-mesh self-intersection certification. Input float coordinates are exact dyadic
    /// values. N-gon faces are triangulated using exact planar predicates. The broad phase only
    /// rejects disjoint exact-coordinate AABBs; every surviving pair is classified by the exact
    /// closed-set triangle/segment/point kernel. An exhausted pair budget returns UNKNOWN.
    /// </summary>
    public static class ExactMeshIntersectionValidator
    {
        private sealed class TriangleRecord
        {
            public int FaceIndex;
            public int LocalIndex;
            public int A, B, C;
            public TopologyId FaceId;
            public KernelBounds3 Bounds;
            public KernelVector3 P0, P1, P2;
        }

        /// <summary>
        /// Certifies the geometric regularity of the final polygon mesh independently of
        /// inter-face self-intersection: finite coordinates, exact positive face area, exact
        /// planarity, simple boundaries and complete exact n-gon triangulation. A non-planar
        /// polygon or unresolved triangulation is UNKNOWN; proven degeneracy is INVALID.
        /// </summary>
        public static ExactMeshGeometryReport ValidateGeometry(HalfEdgeMesh mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (mesh.VertexCount == 0 || mesh.FaceCount == 0)
                return new ExactMeshGeometryReport(CertificationStatus.CertifiedInvalid,
                    mesh.FaceCount, 0, "A final mesh must contain at least one vertex and one face.");

            for (int vertexIndex = 0; vertexIndex < mesh.VertexCount; vertexIndex++)
            {
                if (!mesh.GetVertex(vertexIndex).Position.IsFinite)
                    return new ExactMeshGeometryReport(CertificationStatus.CertifiedInvalid,
                        mesh.FaceCount, 0, "Vertex " + vertexIndex + " contains a non-finite coordinate.");
            }

            var triangles = new List<TriangleRecord>();
            for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
            {
                string error;
                bool invalid;
                if (!TryTriangulateFace(mesh, faceIndex, triangles, out invalid, out error))
                {
                    CertificationStatus status = invalid
                        ? CertificationStatus.CertifiedInvalid : CertificationStatus.Unknown;
                    return new ExactMeshGeometryReport(status, mesh.FaceCount, triangles.Count,
                        "Face " + mesh.GetFace(faceIndex).Id + ": " + error);
                }
            }

            return new ExactMeshGeometryReport(CertificationStatus.CertifiedValid, mesh.FaceCount,
                triangles.Count, "Every face has finite coordinates, positive exact area, exact planarity, a simple boundary and a complete exact triangulation.");
        }

        public static ExactMeshIntersectionReport Validate(HalfEdgeMesh mesh, long maximumPairTests = 2000000L)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (maximumPairTests < 1L) throw new ArgumentOutOfRangeException(nameof(maximumPairTests));

            var triangles = new List<TriangleRecord>();
            for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
            {
                string error;
                bool invalid;
                if (!TryTriangulateFace(mesh, faceIndex, triangles, out invalid, out error))
                {
                    CertificationStatus status = invalid ? CertificationStatus.CertifiedInvalid : CertificationStatus.Unknown;
                    return new ExactMeshIntersectionReport(status, triangles.Count, 0L, 0L, false,
                        new List<ExactMeshIntersectionIssue>(), "Face " + mesh.GetFace(faceIndex).Id + ": " + error);
                }
            }

            triangles.Sort(delegate(TriangleRecord a, TriangleRecord b)
            {
                int c = a.Bounds.Min.X.CompareTo(b.Bounds.Min.X);
                if (c != 0) return c;
                c = a.FaceIndex.CompareTo(b.FaceIndex);
                return c != 0 ? c : a.LocalIndex.CompareTo(b.LocalIndex);
            });

            long candidates = 0L;
            long tested = 0L;
            var issues = new List<ExactMeshIntersectionIssue>();
            for (int i = 0; i < triangles.Count; i++)
            {
                TriangleRecord a = triangles[i];
                for (int j = i + 1; j < triangles.Count; j++)
                {
                    TriangleRecord b = triangles[j];
                    if (b.Bounds.Min.X > a.Bounds.Max.X) break;
                    if (a.FaceIndex == b.FaceIndex) continue;
                    if (!BoundsIntersect(a.Bounds, b.Bounds)) continue;
                    candidates++;
                    if (tested >= maximumPairTests)
                    {
                        return new ExactMeshIntersectionReport(CertificationStatus.Unknown, triangles.Count,
                            candidates, tested, true, issues, "Exact Triangle-Triangle pair budget exhausted; unresolved pairs remain.");
                    }
                    tested++;

                    ExactIntersectionResult intersection = ExactTriangleIntersection.Classify(
                        a.P0, a.P1, a.P2, b.P0, b.P1, b.P2);
                    int[] shared = GetSharedVertices(a, b);
                    if (!MatchesExpectedTopologicalIntersection(mesh, shared, intersection))
                    {
                        string detail = "sharedVertexCount=" + shared.Length +
                            "; exactIntersection=" + intersection.Kind +
                            "; faceA=" + a.FaceId + "; faceB=" + b.FaceId;
                        issues.Add(new ExactMeshIntersectionIssue(a.FaceId, b.FaceId, a.LocalIndex,
                            b.LocalIndex, intersection.Kind, detail));
                        return new ExactMeshIntersectionReport(CertificationStatus.CertifiedInvalid,
                            triangles.Count, candidates, tested, false, issues,
                            "A triangle pair violates its expected topological intersection: " + detail);
                    }
                }
            }

            return new ExactMeshIntersectionReport(CertificationStatus.CertifiedValid,
                triangles.Count, candidates, tested, false, issues,
                "All non-adjacent triangle pairs were exactly classified; shared topological simplices were verified.");
        }

        private static bool TryTriangulateFace(HalfEdgeMesh mesh, int faceIndex,
            List<TriangleRecord> output, out bool invalid, out string error)
        {
            invalid = false;
            error = string.Empty;
            int[] indices = mesh.GetFaceVertexIndices(faceIndex);
            if (indices == null || indices.Length < 3)
            {
                invalid = true;
                error = "Face has fewer than three vertices.";
                return false;
            }

            var points = new ExactVector3[indices.Length];
            var projected = new ExactVector2[indices.Length];
            for (int i = 0; i < indices.Length; i++)
            {
                if (indices[i] < 0 || indices[i] >= mesh.VertexCount)
                {
                    invalid = true; error = "Face contains an out-of-range vertex index."; return false;
                }
                KernelVector3 sourcePosition = mesh.GetVertex(indices[i]).Position;
                if (!sourcePosition.IsFinite)
                {
                    invalid = true; error = "Face contains a non-finite coordinate."; return false;
                }
                points[i] = ExactVector3.FromKernel(sourcePosition);
                for (int j = 0; j < i; j++)
                    if (indices[i] == indices[j])
                    { invalid = true; error = "Face repeats a topological vertex."; return false; }
            }

            ExactVector3 normal = FindExactNormal(points);
            if (normal.X.IsZero && normal.Y.IsZero && normal.Z.IsZero)
            {
                invalid = true; error = "Face has zero exact area."; return false;
            }
            for (int i = 1; i < points.Length; i++)
            {
                if (!ExactVector3.Dot(normal, points[i] - points[0]).IsZero)
                {
                    error = "Face is not exactly planar; exact polygon triangulation is not certified.";
                    return false;
                }
            }

            int droppedAxis = DominantAxis(normal);
            for (int i = 0; i < points.Length; i++) projected[i] = Project(points[i], droppedAxis);

            ExactRational signedArea2 = ExactRational.Zero;
            for (int i = 0; i < projected.Length; i++)
            {
                ExactVector2 p = projected[i], q = projected[(i + 1) % projected.Length];
                signedArea2 += p.X * q.Y - p.Y * q.X;
            }
            if (signedArea2.IsZero)
            {
                invalid = true; error = "Face projection has zero exact signed area."; return false;
            }

            if (!IsSimplePolygon(projected))
            {
                invalid = true; error = "Face boundary self-intersects or touches a non-adjacent edge."; return false;
            }

            int orientation = signedArea2.Sign;
            var active = new List<int>(indices.Length);
            for (int i = 0; i < indices.Length; i++) active.Add(i);
            var localTriangles = new List<int[]>();
            int guard = 0;
            while (active.Count > 3 && guard++ < indices.Length * indices.Length)
            {
                bool clipped = false;
                for (int i = 0; i < active.Count; i++)
                {
                    int previous = active[(i + active.Count - 1) % active.Count];
                    int current = active[i];
                    int next = active[(i + 1) % active.Count];
                    if (ExactTriangleIntersection.Orient2D(projected[previous], projected[current], projected[next]) * orientation <= 0)
                        continue;

                    bool containsOther = false;
                    for (int j = 0; j < active.Count; j++)
                    {
                        int candidate = active[j];
                        if (candidate == previous || candidate == current || candidate == next) continue;
                        if (PointInOrOnTriangle(projected[candidate], projected[previous], projected[current], projected[next], orientation))
                        { containsOther = true; break; }
                    }
                    if (containsOther) continue;

                    localTriangles.Add(new[] { previous, current, next });
                    active.RemoveAt(i);
                    clipped = true;
                    break;
                }
                if (!clipped)
                {
                    error = "Exact ear clipping could not complete; the face remains unresolved.";
                    return false;
                }
            }

            if (active.Count != 3 || ExactTriangleIntersection.Orient2D(
                projected[active[0]], projected[active[1]], projected[active[2]]) * orientation <= 0)
            {
                error = "Exact ear clipping ended with an unresolved degenerate remainder.";
                return false;
            }
            localTriangles.Add(new[] { active[0], active[1], active[2] });

            for (int i = 0; i < localTriangles.Count; i++)
            {
                int la = localTriangles[i][0], lb = localTriangles[i][1], lc = localTriangles[i][2];
                KernelVector3 a = mesh.GetVertex(indices[la]).Position;
                KernelVector3 b = mesh.GetVertex(indices[lb]).Position;
                KernelVector3 c = mesh.GetVertex(indices[lc]).Position;
                KernelBounds3 bounds = new KernelBounds3(
                    KernelVector3.Min(a, KernelVector3.Min(b, c)),
                    KernelVector3.Max(a, KernelVector3.Max(b, c)));
                output.Add(new TriangleRecord
                {
                    FaceIndex = faceIndex,
                    LocalIndex = i,
                    FaceId = mesh.GetFace(faceIndex).Id,
                    A = indices[la], B = indices[lb], C = indices[lc],
                    P0 = a, P1 = b, P2 = c,
                    Bounds = bounds
                });
            }
            return true;
        }

        private static ExactVector3 FindExactNormal(ExactVector3[] points)
        {
            ExactVector3 origin = points[0];
            for (int i = 1; i < points.Length - 1; i++)
                for (int j = i + 1; j < points.Length; j++)
                {
                    ExactVector3 cross = ExactVector3.Cross(points[i] - origin, points[j] - origin);
                    if (!cross.X.IsZero || !cross.Y.IsZero || !cross.Z.IsZero) return cross;
                }
            return new ExactVector3(ExactRational.Zero, ExactRational.Zero, ExactRational.Zero);
        }

        private static int DominantAxis(ExactVector3 normal)
        {
            ExactRational x = normal.X.Abs(), y = normal.Y.Abs(), z = normal.Z.Abs();
            if (x >= y && x >= z) return 0;
            return y >= z ? 1 : 2;
        }

        private static ExactVector2 Project(ExactVector3 p, int droppedAxis)
        {
            if (droppedAxis == 0) return new ExactVector2(p.Y, p.Z);
            if (droppedAxis == 1) return new ExactVector2(p.X, p.Z);
            return new ExactVector2(p.X, p.Y);
        }

        private static bool IsSimplePolygon(ExactVector2[] p)
        {
            int count = p.Length;
            for (int i = 0; i < count; i++)
            {
                int iNext = (i + 1) % count;
                if (p[i].Equals(p[iNext])) return false;
                ExactVector2 previous = p[(i + count - 1) % count];
                ExactVector2 current = p[i];
                ExactVector2 next = p[iNext];
                if (ExactTriangleIntersection.Orient2D(previous, current, next) == 0)
                {
                    ExactVector2 incoming = current - previous;
                    ExactVector2 outgoing = next - current;
                    ExactRational directionDot = incoming.X * outgoing.X + incoming.Y * outgoing.Y;
                    if (directionDot.Sign < 0) return false; // Adjacent edges reverse and overlap.
                }
                for (int j = i + 1; j < count; j++)
                {
                    int jNext = (j + 1) % count;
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
            if (o1 == 0 && OnSegment2D(a, b, c)) return true;
            if (o2 == 0 && OnSegment2D(a, b, d)) return true;
            if (o3 == 0 && OnSegment2D(c, d, a)) return true;
            if (o4 == 0 && OnSegment2D(c, d, b)) return true;
            return o1 * o2 < 0 && o3 * o4 < 0;
        }

        private static bool OnSegment2D(ExactVector2 a, ExactVector2 b, ExactVector2 p)
        {
            return p.X >= Min(a.X, b.X) && p.X <= Max(a.X, b.X) &&
                   p.Y >= Min(a.Y, b.Y) && p.Y <= Max(a.Y, b.Y);
        }

        private static bool PointInOrOnTriangle(ExactVector2 p, ExactVector2 a, ExactVector2 b,
            ExactVector2 c, int orientation)
        {
            int ab = ExactTriangleIntersection.Orient2D(a, b, p) * orientation;
            int bc = ExactTriangleIntersection.Orient2D(b, c, p) * orientation;
            int ca = ExactTriangleIntersection.Orient2D(c, a, p) * orientation;
            return ab >= 0 && bc >= 0 && ca >= 0;
        }

        private static int[] GetSharedVertices(TriangleRecord a, TriangleRecord b)
        {
            int[] av = { a.A, a.B, a.C };
            int[] bv = { b.A, b.B, b.C };
            var shared = new List<int>(3);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    if (av[i] == bv[j] && !shared.Contains(av[i])) shared.Add(av[i]);
            return shared.ToArray();
        }

        private static bool MatchesExpectedTopologicalIntersection(HalfEdgeMesh mesh, int[] shared,
            ExactIntersectionResult intersection)
        {
            if (shared.Length == 0) return intersection.Kind == ExactIntersectionKind.Empty;
            if (shared.Length == 1)
            {
                if (intersection.Kind != ExactIntersectionKind.Point || intersection.Points.Count != 1) return false;
                ExactVector3 expected = ExactVector3.FromKernel(mesh.GetVertex(shared[0]).Position);
                return intersection.Points[0].Equals(expected);
            }
            if (shared.Length == 2)
            {
                if (intersection.Kind != ExactIntersectionKind.Segment || intersection.Points.Count != 2) return false;
                ExactVector3 a = ExactVector3.FromKernel(mesh.GetVertex(shared[0]).Position);
                ExactVector3 b = ExactVector3.FromKernel(mesh.GetVertex(shared[1]).Position);
                bool direct = intersection.Points[0].Equals(a) && intersection.Points[1].Equals(b);
                bool reverse = intersection.Points[0].Equals(b) && intersection.Points[1].Equals(a);
                return direct || reverse;
            }
            return false;
        }

        private static bool BoundsIntersect(KernelBounds3 a, KernelBounds3 b)
        {
            return a.Min.X <= b.Max.X && a.Max.X >= b.Min.X &&
                   a.Min.Y <= b.Max.Y && a.Max.Y >= b.Min.Y &&
                   a.Min.Z <= b.Max.Z && a.Max.Z >= b.Min.Z;
        }

        private static ExactRational Min(ExactRational a, ExactRational b) { return a <= b ? a : b; }
        private static ExactRational Max(ExactRational a, ExactRational b) { return a >= b ? a : b; }
    }
}
