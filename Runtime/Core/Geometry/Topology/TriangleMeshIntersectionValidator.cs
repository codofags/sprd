using System;
using System.Collections.Generic;
using System.Globalization;

namespace SporeShipCreator
{
    public sealed class TriangleMeshIntersectionIssue
    {
        public TopologyId FaceA { get; private set; }
        public TopologyId FaceB { get; private set; }
        public int TriangleA { get; private set; }
        public int TriangleB { get; private set; }
        public string DiagnosticDetails { get; private set; }

        internal TriangleMeshIntersectionIssue(TopologyId faceA, TopologyId faceB, int triangleA, int triangleB,
            string diagnosticDetails)
        {
            FaceA = faceA;
            FaceB = faceB;
            TriangleA = triangleA;
            TriangleB = triangleB;
            DiagnosticDetails = diagnosticDetails ?? string.Empty;
        }

        public override string ToString()
        {
            string headline = "Face " + FaceA + " triangle " + TriangleA + " intersects face " + FaceB + " triangle " + TriangleB + ".";
            return string.IsNullOrEmpty(DiagnosticDetails) ? headline : headline + " {" + DiagnosticDetails + "}";
        }
    }

    public sealed class TriangleMeshIntersectionReport
    {
        private readonly List<TriangleMeshIntersectionIssue> issues;
        public bool IsValid { get { return string.IsNullOrEmpty(BuildError) && issues.Count == 0; } }
        public int TriangleCount { get; private set; }
        public long CandidatePairCount { get; private set; }
        public int TestedPairCount { get; private set; }
        public IReadOnlyList<TriangleMeshIntersectionIssue> Issues { get { return issues.AsReadOnly(); } }
        public int IntersectionCount { get { return issues.Count; } }
        public float Tolerance { get; private set; }
        public bool IssueLimitReached { get; private set; }
        public string BuildError { get; private set; }

        internal TriangleMeshIntersectionReport(int triangleCount, long candidates, int tested,
            float tolerance, List<TriangleMeshIntersectionIssue> issues, bool issueLimitReached, string buildError = null)
        {
            TriangleCount = triangleCount;
            CandidatePairCount = candidates;
            TestedPairCount = tested;
            Tolerance = tolerance;
            this.issues = issues ?? new List<TriangleMeshIntersectionIssue>();
            IssueLimitReached = issueLimitReached;
            BuildError = buildError ?? string.Empty;
        }

        public string ToSummary()
        {
            if (!string.IsNullOrEmpty(BuildError)) return "Triangle intersection validation could not run: " + BuildError;
            if (IsValid)
                return "No triangle self-intersections; triangles=" + TriangleCount + ", AABB candidates=" + CandidatePairCount +
                    ", tested=" + TestedPairCount + ", tolerance=" + Tolerance + ".";
            string result = "Triangle self-intersections=" + IntersectionCount + "; triangles=" + TriangleCount +
                ", AABB candidates=" + CandidatePairCount + ", tested=" + TestedPairCount + ", tolerance=" + Tolerance + ": ";
            for (int i = 0; i < issues.Count; i++)
            {
                if (i > 0) result += " | ";
                result += issues[i].ToString();
            }
            if (IssueLimitReached) result += " | Additional intersections omitted at the diagnostic limit.";
            return result;
        }
    }

    /// <summary>
    /// Triangle-level self-intersection test for an editable Half-Edge mesh. Polygon faces are
    /// triangulated with the same simple-polygon triangulator used by the render baker. A sweep
    /// along X supplies the broad phase; a 3D separating-axis test supplies the narrow phase.
    /// Triangles sharing an edge are adjacent and excluded. Pairs sharing one vertex receive an
    /// additional edge/triangle or coplanar-area test, so a legitimate vertex-only contact is ignored
    /// while an intersection extending beyond that vertex is still reported.
    /// </summary>
    public static class TriangleMeshIntersectionValidator
    {
        /// <summary>
        /// v2.5 exact certification path. Unlike Validate(), this method does not use a geometric
        /// tolerance and returns UNKNOWN when exact planar triangulation or the pair budget cannot
        /// complete. Keep Validate() for fast construction-time diagnostics; release certification
        /// must consume this tri-state result.
        /// </summary>
        public static ExactMeshIntersectionReport ValidateCertified(HalfEdgeMesh mesh, long maximumPairTests = 2000000L)
        {
            return ExactMeshIntersectionValidator.Validate(mesh, maximumPairTests);
        }

        private sealed class TriangleRecord
        {
            public TopologyId FaceId;
            public int FaceIndex;
            public int LocalTriangle;
            public int A, B, C;
            public KernelVector3 P0, P1, P2;
            public KernelVector3 E0, E1, E2;
            public KernelVector3 Normal;
            public KernelBounds3 Bounds;
        }

        public static TriangleMeshIntersectionReport Validate(HalfEdgeMesh mesh, float tolerance = 0f, int maximumIssues = 32)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (!IsFinite(tolerance) || tolerance < 0f) throw new ArgumentOutOfRangeException(nameof(tolerance));
            if (maximumIssues < 1) throw new ArgumentOutOfRangeException(nameof(maximumIssues));

            KernelBounds3 bounds = GetBounds(mesh);
            float effectiveTolerance = tolerance > 0f ? tolerance : Math.Max(bounds.DiagonalLength * 1e-7f, 1e-8f);
            List<TriangleRecord> triangles;
            string triangulationError;
            if (!TryBuildTriangles(mesh, effectiveTolerance, out triangles, out triangulationError))
                return new TriangleMeshIntersectionReport(0, 0, 0, effectiveTolerance,
                    new List<TriangleMeshIntersectionIssue>(), false, triangulationError);

            triangles.Sort((a, b) =>
            {
                int compare = a.Bounds.Min.X.CompareTo(b.Bounds.Min.X);
                if (compare != 0) return compare;
                compare = a.FaceIndex.CompareTo(b.FaceIndex);
                return compare != 0 ? compare : a.LocalTriangle.CompareTo(b.LocalTriangle);
            });

            long candidates = 0L;
            int tested = 0;
            bool limitReached = false;
            var issues = new List<TriangleMeshIntersectionIssue>();
            for (int i = 0; i < triangles.Count; i++)
            {
                TriangleRecord a = triangles[i];
                for (int j = i + 1; j < triangles.Count; j++)
                {
                    TriangleRecord b = triangles[j];
                    if (b.Bounds.Min.X > a.Bounds.Max.X + effectiveTolerance) break;
                    if (a.FaceIndex == b.FaceIndex) continue;
                    if (!a.Bounds.Intersects(Expand(b.Bounds, effectiveTolerance))) continue;
                    candidates++;
                    int sharedVertex = GetSharedVertex(a, b);
                    int sharedCount = CountSharedVertices(a, b);
                    bool intersects;
                    if (sharedCount >= 2)
                    {
                        // Two non-coplanar triangles sharing an edge meet only along that edge.
                        // Coplanar neighbors can still fold onto the same side and overlap in area,
                        // so do not blanket-exclude them from the self-intersection gate.
                        bool coplanar = AreCoplanarWithinTolerance(a, b, effectiveTolerance);
                        if (coplanar)
                        {
                            tested++;
                            // If the two third vertices lie on opposite sides of their common
                            // edge, the triangles occupy opposite half-planes and can meet only
                            // along that edge. This explicit topological/geometric test avoids
                            // false positive area overlap from a normalized 2D SAT axis whose
                            // float projection gives the shared edge a tiny non-zero thickness.
                            intersects = !SharedEdgeThirdVerticesAreClearlyOnOppositeSides(
                                a, b, effectiveTolerance) &&
                                CoplanarTrianglesOverlapArea(a, b, effectiveTolerance);
                        }
                        else intersects = false;
                    }
                    else if (sharedCount == 1)
                    {
                        tested++;
                        intersects = TrianglesIntersectBeyondSharedVertex(a, b, sharedVertex, effectiveTolerance);
                    }
                    else
                    {
                        tested++;
                        intersects = TrianglesIntersect(a, b, effectiveTolerance);
                    }
                    if (!intersects) continue;

                    string diagnosticDetails = BuildPairDiagnostic(mesh, a, b, sharedCount, effectiveTolerance);
                    issues.Add(new TriangleMeshIntersectionIssue(a.FaceId, b.FaceId, a.LocalTriangle, b.LocalTriangle,
                        diagnosticDetails));
                    if (issues.Count >= maximumIssues) { limitReached = true; break; }
                }
                if (limitReached) break;
            }

            return new TriangleMeshIntersectionReport(triangles.Count, candidates, tested,
                effectiveTolerance, issues, limitReached);
        }

        // Read-only diagnostics: this method does not participate in the intersection decision.
        // It records the exact triangle data after a pair has already been classified as intersecting.
        private static string BuildPairDiagnostic(HalfEdgeMesh mesh, TriangleRecord a, TriangleRecord b,
            int sharedCount, float tolerance)
        {
            TopologyId[] idsA = { mesh.GetVertex(a.A).Id, mesh.GetVertex(a.B).Id, mesh.GetVertex(a.C).Id };
            TopologyId[] idsB = { mesh.GetVertex(b.A).Id, mesh.GetVertex(b.B).Id, mesh.GetVertex(b.C).Id };
            KernelVector3[] pointsA = { a.P0, a.P1, a.P2 };
            KernelVector3[] pointsB = { b.P0, b.P1, b.P2 };
            var shared = new List<TopologyId>(3);
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    if (idsA[i] == idsB[j])
                    {
                        shared.Add(idsA[i]);
                        break;
                    }
                }
            }

            float normalDot = Math.Abs(KernelVector3.Dot(a.Normal, b.Normal));
            float bToA = MaxAbsolutePlaneDistance(a.Normal, a.P0, b.P0, b.P1, b.P2);
            float aToB = MaxAbsolutePlaneDistance(b.Normal, b.P0, a.P0, a.P1, a.P2);
            bool coplanar = AreCoplanarWithinTolerance(a, b, tolerance);
            string relation = sharedCount >= 2 ? "shared-edge" : sharedCount == 1 ? "shared-vertex" : "disconnected";
            float areaA = KernelVector3.Cross(a.P1 - a.P0, a.P2 - a.P0).Magnitude * 0.5f;
            float areaB = KernelVector3.Cross(b.P1 - b.P0, b.P2 - b.P0).Magnitude * 0.5f;

            return "relation=" + relation +
                "; sharedCount=" + sharedCount +
                "; sharedIds=[" + string.Join(",", shared) + "]" +
                "; absNormalDot=" + F(normalDot) +
                "; dihedralDeg=" + F((float)(Math.Acos(Math.Max(-1d, Math.Min(1d, normalDot))) * (180d / Math.PI))) +
                "; planeResidualBtoA=" + F(bToA) +
                "; planeResidualAtoB=" + F(aToB) +
                "; tolerance=" + F(tolerance) +
                "; coplanarWithinTolerance=" + coplanar +
                "; A(area=" + F(areaA) + ", normal=" + V(a.Normal) + ", vertices=" + Triangle(idsA, pointsA) + ")" +
                "; B(area=" + F(areaB) + ", normal=" + V(b.Normal) + ", vertices=" + Triangle(idsB, pointsB) + ")";
        }

        private static string Triangle(TopologyId[] ids, KernelVector3[] points)
        {
            return "[" + ids[0] + ":" + V(points[0]) + ";" +
                ids[1] + ":" + V(points[1]) + ";" +
                ids[2] + ":" + V(points[2]) + "]";
        }

        private static string V(KernelVector3 value)
        {
            return "(" + F(value.X) + "," + F(value.Y) + "," + F(value.Z) + ")";
        }

        private static string F(float value)
        {
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static bool TryBuildTriangles(HalfEdgeMesh mesh, float tolerance,
            out List<TriangleRecord> result, out string error)
        {
            result = new List<TriangleRecord>();
            error = string.Empty;
            for (int faceIndex = 0; faceIndex < mesh.FaceCount; faceIndex++)
            {
                int[] loop = mesh.GetFaceVertexIndices(faceIndex);
                if (loop == null || loop.Length < 3)
                { error = "Face " + faceIndex + " has fewer than three corners."; return false; }
                KernelVector3 normal = mesh.GetFaceAreaNormal(faceIndex).Normalized;
                if (!normal.IsFinite || normal.SqrMagnitude < 0.99f)
                { error = "Face " + faceIndex + " has no stable normal for triangulation."; return false; }

                List<KernelVector2> projected = ProjectFace(mesh, loop, normal);
                double signedArea = SignedArea(projected);
                float faceScale = GetFaceScale(mesh, loop);
                float areaEpsilon = Math.Max(faceScale * faceScale * 1e-10f, tolerance * tolerance * 0.01f);
                List<int> indices;
                string triangulationError;
                if (!SimplePolygonTriangulator.TryTriangulate(projected, signedArea > 0d,
                    out indices, out triangulationError, areaEpsilon))
                { error = "Face " + mesh.GetFace(faceIndex).Id + " triangulation failed: " + triangulationError; return false; }

                for (int t = 0; t < indices.Count; t += 3)
                {
                    int a = loop[indices[t]], b = loop[indices[t + 1]], c = loop[indices[t + 2]];
                    KernelVector3 p0 = mesh.GetVertex(a).Position;
                    KernelVector3 p1 = mesh.GetVertex(b).Position;
                    KernelVector3 p2 = mesh.GetVertex(c).Position;
                    KernelVector3 cross = KernelVector3.Cross(p1 - p0, p2 - p0);
                    if (!cross.IsFinite || cross.Magnitude <= areaEpsilon)
                    { error = "Face " + mesh.GetFace(faceIndex).Id + " contains a degenerate triangle."; return false; }
                    KernelBounds3 triangleBounds = new KernelBounds3(KernelVector3.Min(p0, KernelVector3.Min(p1, p2)),
                        KernelVector3.Max(p0, KernelVector3.Max(p1, p2)));
                    result.Add(new TriangleRecord
                    {
                        FaceId = mesh.GetFace(faceIndex).Id,
                        FaceIndex = faceIndex,
                        LocalTriangle = t / 3,
                        A = a, B = b, C = c,
                        P0 = p0, P1 = p1, P2 = p2,
                        E0 = p1 - p0, E1 = p2 - p1, E2 = p0 - p2,
                        Normal = cross.Normalized,
                        Bounds = triangleBounds
                    });
                }
            }
            if (result.Count == 0) { error = "Mesh contains no triangles."; return false; }
            return true;
        }

        private static bool TrianglesIntersect(TriangleRecord a, TriangleRecord b, float tolerance)
        {
            bool coplanar = AreCoplanarWithinTolerance(a, b, tolerance);
            var axes = new List<KernelVector3>(17)
            {
                a.Normal, b.Normal
            };
            KernelVector3[] edgesA = { a.E0, a.E1, a.E2 };
            KernelVector3[] edgesB = { b.E0, b.E1, b.E2 };
            for (int i = 0; i < 3; i++)
            {
                axes.Add(KernelVector3.Cross(a.Normal, edgesA[i]));
                axes.Add(KernelVector3.Cross(b.Normal, edgesB[i]));
                for (int j = 0; j < 3; j++) axes.Add(KernelVector3.Cross(edgesA[i], edgesB[j]));
            }

            for (int axisIndex = 0; axisIndex < axes.Count; axisIndex++)
            {
                KernelVector3 axis = axes[axisIndex];
                float magnitude = axis.Magnitude;
                if (!IsFinite(magnitude) || magnitude <= 1e-10f) continue;
                axis /= magnitude;
                if (coplanar && (Math.Abs(KernelVector3.Dot(axis, a.Normal)) >= 0.99999f)) continue;

                float minA, maxA, minB, maxB;
                Project(a, axis, out minA, out maxA);
                Project(b, axis, out minB, out maxB);
                float overlap = Math.Min(maxA, maxB) - Math.Max(minA, minB);
                // A negative overlap beyond tolerance is a separating axis. Zero-width projection
                // is normal for a triangle on its own plane, so it cannot by itself reject a pair.
                if (overlap < -tolerance) return false;
            }
            return true;
        }

        private static void Project(TriangleRecord triangle, KernelVector3 axis, out float minimum, out float maximum)
        {
            float a = KernelVector3.Dot(triangle.P0, axis);
            float b = KernelVector3.Dot(triangle.P1, axis);
            float c = KernelVector3.Dot(triangle.P2, axis);
            minimum = Math.Min(a, Math.Min(b, c));
            maximum = Math.Max(a, Math.Max(b, c));
        }

        /// <summary>
        /// Returns true only when the two triangle planes are parallel within the existing
        /// angular threshold and every vertex of each triangle lies within the configured
        /// distance tolerance of the opposite plane. Comparing only P0 is insufficient because
        /// adjacent triangles commonly use the same vertex as P0, making that distance exactly
        /// zero even when their planes form a measurable dihedral angle.
        /// </summary>
        private static bool AreCoplanarWithinTolerance(TriangleRecord a, TriangleRecord b, float tolerance)
        {
            if (Math.Abs(KernelVector3.Dot(a.Normal, b.Normal)) < 0.99999f) return false;

            float bToA = MaxAbsolutePlaneDistance(a.Normal, a.P0, b.P0, b.P1, b.P2);
            if (bToA > tolerance) return false;

            float aToB = MaxAbsolutePlaneDistance(b.Normal, b.P0, a.P0, a.P1, a.P2);
            return aToB <= tolerance;
        }

        private static float MaxAbsolutePlaneDistance(KernelVector3 planeNormal, KernelVector3 planePoint,
            KernelVector3 p0, KernelVector3 p1, KernelVector3 p2)
        {
            float d0 = Math.Abs(KernelVector3.Dot(planeNormal, p0 - planePoint));
            float d1 = Math.Abs(KernelVector3.Dot(planeNormal, p1 - planePoint));
            float d2 = Math.Abs(KernelVector3.Dot(planeNormal, p2 - planePoint));
            return Math.Max(d0, Math.Max(d1, d2));
        }

        private static int CountSharedVertices(TriangleRecord a, TriangleRecord b)
        {
            int count = 0;
            if (a.A == b.A || a.A == b.B || a.A == b.C) count++;
            if (a.B == b.A || a.B == b.B || a.B == b.C) count++;
            if (a.C == b.A || a.C == b.B || a.C == b.C) count++;
            return count;
        }

        private static int GetSharedVertex(TriangleRecord a, TriangleRecord b)
        {
            if (a.A == b.A || a.A == b.B || a.A == b.C) return a.A;
            if (a.B == b.A || a.B == b.B || a.B == b.C) return a.B;
            if (a.C == b.A || a.C == b.B || a.C == b.C) return a.C;
            return -1;
        }

        private static bool TrianglesIntersectBeyondSharedVertex(TriangleRecord a, TriangleRecord b,
            int sharedVertex, float tolerance)
        {
            bool coplanar = AreCoplanarWithinTolerance(a, b, tolerance);
            KernelVector3 shared = sharedVertex == a.A ? a.P0 : sharedVertex == a.B ? a.P1 : a.P2;
            if (coplanar) return CoplanarTrianglesOverlapArea(a, b, tolerance) ||
                CoplanarEdgesOverlapBeyondSharedPoint(a, b, shared, tolerance);

            KernelVector3[] aPoints = { a.P0, a.P1, a.P2 };
            KernelVector3[] bPoints = { b.P0, b.P1, b.P2 };
            for (int i = 0; i < 3; i++)
            {
                if ((aPoints[i] - shared).SqrMagnitude > tolerance * tolerance &&
                    PointInsideTriangle(aPoints[i], b, tolerance)) return true;
                if ((bPoints[i] - shared).SqrMagnitude > tolerance * tolerance &&
                    PointInsideTriangle(bPoints[i], a, tolerance)) return true;
            }

            // The two triangle planes necessarily meet at the shared vertex. Testing either
            // incident edge with Moller-Trumbore is ill-conditioned: its mathematically exact
            // hit is the shared endpoint, but float rounding can move the reported hit several
            // thousandths of a small junction unit down the segment. Test the opposite edges
            // instead; any non-degenerate intersection interval must enter/exit through one of
            // those edges or place a non-shared vertex inside the other triangle.
            int sharedCornerA = FindCornerIndex(a, sharedVertex);
            int sharedCornerB = FindCornerIndex(b, sharedVertex);
            int aOpposite0 = (sharedCornerA + 1) % 3;
            int aOpposite1 = (sharedCornerA + 2) % 3;
            int bOpposite0 = (sharedCornerB + 1) % 3;
            int bOpposite1 = (sharedCornerB + 2) % 3;
            KernelVector3 hit;
            if (SegmentIntersectsTriangle(aPoints[aOpposite0], aPoints[aOpposite1], b, tolerance, out hit))
                return true;
            if (SegmentIntersectsTriangle(bPoints[bOpposite0], bPoints[bOpposite1], a, tolerance, out hit))
                return true;

            // Preserve detection of a genuine coincident edge that is represented by two
            // different half-edge IDs but emanates from the shared geometric vertex.
            for (int ai = 0; ai < 3; ai++)
            {
                if (ai == sharedCornerA) continue;
                for (int bi = 0; bi < 3; bi++)
                {
                    if (bi == sharedCornerB) continue;
                    if (CollinearRaysOverlapBeyondSharedPoint(shared, aPoints[ai], bPoints[bi], tolerance))
                        return true;
                }
            }
            return false;
        }

        private static int FindCornerIndex(TriangleRecord triangle, int vertexIndex)
        {
            if (triangle.A == vertexIndex) return 0;
            if (triangle.B == vertexIndex) return 1;
            if (triangle.C == vertexIndex) return 2;
            return -1;
        }

        private static bool CollinearRaysOverlapBeyondSharedPoint(KernelVector3 origin,
            KernelVector3 endpointA, KernelVector3 endpointB, float tolerance)
        {
            KernelVector3 a = endpointA - origin;
            KernelVector3 b = endpointB - origin;
            float lengthA = a.Magnitude;
            float lengthB = b.Magnitude;
            if (lengthA <= tolerance || lengthB <= tolerance) return false;
            if (KernelVector3.Dot(a, b) <= 0f) return false;

            float perpendicularDistance = KernelVector3.Cross(a, b).Magnitude / Math.Min(lengthA, lengthB);
            if (perpendicularDistance > tolerance) return false;
            KernelVector3 directionA = a / lengthA;
            float projectedLengthB = KernelVector3.Dot(b, directionA);
            return Math.Min(lengthA, projectedLengthB) > tolerance;
        }

        /// <summary>
        /// For two triangles sharing an edge, determine whether their non-shared vertices
        /// lie strictly on opposite sides of that edge, measured in triangle A's plane.
        /// Coordinates originate as float mesh positions, but the orientation calculation
        /// is performed in double precision to avoid losing the sign near a small junction.
        /// Returns false for ambiguous/near-degenerate configurations so the existing SAT
        /// overlap test remains the conservative fallback.
        /// </summary>
        private static bool SharedEdgeThirdVerticesAreClearlyOnOppositeSides(
            TriangleRecord a, TriangleRecord b, float tolerance)
        {
            int[] aIndices = { a.A, a.B, a.C };
            int[] bIndices = { b.A, b.B, b.C };
            int shared0 = -1;
            int shared1 = -1;
            int thirdA = -1;
            int thirdB = -1;

            for (int i = 0; i < 3; i++)
            {
                bool found = false;
                for (int j = 0; j < 3; j++)
                {
                    if (aIndices[i] != bIndices[j]) continue;
                    if (shared0 < 0) shared0 = aIndices[i];
                    else if (shared0 != aIndices[i]) shared1 = aIndices[i];
                    found = true;
                    break;
                }
                if (!found) thirdA = aIndices[i];
            }

            for (int i = 0; i < 3; i++)
            {
                if (bIndices[i] != shared0 && bIndices[i] != shared1)
                {
                    thirdB = bIndices[i];
                    break;
                }
            }

            if (shared0 < 0 || shared1 < 0 || thirdA < 0 || thirdB < 0) return false;

            KernelVector3 p = GetPosition(a, shared0);
            KernelVector3 q = GetPosition(a, shared1);
            KernelVector3 ra = GetPosition(a, thirdA);
            KernelVector3 rb = GetPosition(b, thirdB);

            double ex = (double)q.X - p.X;
            double ey = (double)q.Y - p.Y;
            double ez = (double)q.Z - p.Z;
            double edgeLength = Math.Sqrt(ex * ex + ey * ey + ez * ez);
            if (edgeLength <= tolerance) return false;

            double ax = (double)ra.X - p.X;
            double ay = (double)ra.Y - p.Y;
            double az = (double)ra.Z - p.Z;
            double bx = (double)rb.X - p.X;
            double by = (double)rb.Y - p.Y;
            double bz = (double)rb.Z - p.Z;

            double crossAx = ey * az - ez * ay;
            double crossAy = ez * ax - ex * az;
            double crossAz = ex * ay - ey * ax;
            double crossBx = ey * bz - ez * by;
            double crossBy = ez * bx - ex * bz;
            double crossBz = ex * by - ey * bx;

            double sideA = crossAx * a.Normal.X + crossAy * a.Normal.Y + crossAz * a.Normal.Z;
            double sideB = crossBx * a.Normal.X + crossBy * a.Normal.Y + crossBz * a.Normal.Z;
            double sideTolerance = (double)tolerance * edgeLength;

            return (sideA > sideTolerance && sideB < -sideTolerance) ||
                   (sideA < -sideTolerance && sideB > sideTolerance);
        }

        private static KernelVector3 GetPosition(TriangleRecord triangle, int vertexIndex)
        {
            if (triangle.A == vertexIndex) return triangle.P0;
            if (triangle.B == vertexIndex) return triangle.P1;
            return triangle.P2;
        }

        private static bool CoplanarTrianglesOverlapArea(TriangleRecord a, TriangleRecord b, float tolerance)
        {
            int dropAxis = DominantAxis(a.Normal);
            KernelVector2[] pa = { ProjectPoint(a.P0, dropAxis), ProjectPoint(a.P1, dropAxis), ProjectPoint(a.P2, dropAxis) };
            KernelVector2[] pb = { ProjectPoint(b.P0, dropAxis), ProjectPoint(b.P1, dropAxis), ProjectPoint(b.P2, dropAxis) };
            for (int source = 0; source < 2; source++)
            {
                KernelVector2[] points = source == 0 ? pa : pb;
                for (int edge = 0; edge < 3; edge++)
                {
                    KernelVector2 direction = points[(edge + 1) % 3] - points[edge];
                    float length = direction.Magnitude;
                    if (length <= 1e-12f) continue;
                    KernelVector2 axis = new KernelVector2(-direction.Y / length, direction.X / length);
                    float minA, maxA, minB, maxB;
                    Project(pa, axis, out minA, out maxA);
                    Project(pb, axis, out minB, out maxB);
                    float projectedTolerance = tolerance * Math.Max(Math.Abs(axis.X), Math.Abs(axis.Y));
                    float overlap = Math.Min(maxA, maxB) - Math.Max(minA, minB);
                    if (overlap <= projectedTolerance) return false;
                }
            }
            return true;
        }

        private static bool CoplanarEdgesOverlapBeyondSharedPoint(TriangleRecord a, TriangleRecord b,
            KernelVector3 shared, float tolerance)
        {
            int dropAxis = DominantAxis(a.Normal);
            KernelVector2[] pa = { ProjectPoint(a.P0, dropAxis), ProjectPoint(a.P1, dropAxis), ProjectPoint(a.P2, dropAxis) };
            KernelVector2[] pb = { ProjectPoint(b.P0, dropAxis), ProjectPoint(b.P1, dropAxis), ProjectPoint(b.P2, dropAxis) };
            KernelVector2 shared2 = ProjectPoint(shared, dropAxis);
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                if (SegmentsOverlapBeyondPoint(pa[i], pa[(i + 1) % 3], pb[j], pb[(j + 1) % 3], shared2, tolerance))
                    return true;
            return false;
        }

        private static bool SegmentsOverlapBeyondPoint(KernelVector2 a0, KernelVector2 a1,
            KernelVector2 b0, KernelVector2 b1, KernelVector2 shared, float tolerance)
        {
            KernelVector2 r = a1 - a0;
            KernelVector2 s = b1 - b0;
            float denominator = KernelVector2.Cross(r, s);
            KernelVector2 offset = b0 - a0;
            float scale = Math.Max(r.Magnitude, s.Magnitude);
            float epsilon = Math.Max(tolerance / Math.Max(scale, 1e-6f), 1e-7f);
            if (Math.Abs(denominator) > epsilon * Math.Max(scale, 1e-6f))
            {
                float t = KernelVector2.Cross(offset, s) / denominator;
                float u = KernelVector2.Cross(offset, r) / denominator;
                if (t < -epsilon || t > 1f + epsilon || u < -epsilon || u > 1f + epsilon) return false;
                KernelVector2 hit = a0 + r * Math.Max(0f, Math.Min(1f, t));
                return (hit - shared).SqrMagnitude > tolerance * tolerance;
            }

            if (Math.Abs(KernelVector2.Cross(offset, r)) > epsilon * Math.Max(r.Magnitude, 1e-6f)) return false;
            float rr = KernelVector2.Dot(r, r);
            if (rr <= tolerance * tolerance) return false;
            float t0 = KernelVector2.Dot(b0 - a0, r) / rr;
            float t1 = KernelVector2.Dot(b1 - a0, r) / rr;
            float overlapStart = Math.Max(0f, Math.Min(t0, t1));
            float overlapEnd = Math.Min(1f, Math.Max(t0, t1));
            if ((overlapEnd - overlapStart) * r.Magnitude <= tolerance) return false;
            KernelVector2 midpoint = a0 + r * ((overlapStart + overlapEnd) * 0.5f);
            return (midpoint - shared).SqrMagnitude > tolerance * tolerance;
        }

        private static bool PointInsideTriangle(KernelVector3 point, TriangleRecord triangle, float tolerance)
        {
            float planeDistance = Math.Abs(KernelVector3.Dot(triangle.Normal, point - triangle.P0));
            if (planeDistance > tolerance) return false;
            KernelVector3 v0 = triangle.P1 - triangle.P0;
            KernelVector3 v1 = triangle.P2 - triangle.P0;
            KernelVector3 v2 = point - triangle.P0;
            float d00 = KernelVector3.Dot(v0, v0);
            float d01 = KernelVector3.Dot(v0, v1);
            float d11 = KernelVector3.Dot(v1, v1);
            float d20 = KernelVector3.Dot(v2, v0);
            float d21 = KernelVector3.Dot(v2, v1);
            float denominator = d00 * d11 - d01 * d01;
            if (Math.Abs(denominator) <= 1e-20f) return false;
            float v = (d11 * d20 - d01 * d21) / denominator;
            float w = (d00 * d21 - d01 * d20) / denominator;
            float u = 1f - v - w;
            float barycentricTolerance = Math.Max(tolerance / Math.Max(v0.Magnitude, v1.Magnitude), 1e-7f);
            return u >= -barycentricTolerance && v >= -barycentricTolerance && w >= -barycentricTolerance;
        }

        private static bool SegmentIntersectsTriangle(KernelVector3 start, KernelVector3 end,
            TriangleRecord triangle, float tolerance, out KernelVector3 hit)
        {
            hit = KernelVector3.Zero;
            KernelVector3 direction = end - start;
            KernelVector3 edge1 = triangle.P1 - triangle.P0;
            KernelVector3 edge2 = triangle.P2 - triangle.P0;
            KernelVector3 p = KernelVector3.Cross(direction, edge2);
            float determinant = KernelVector3.Dot(edge1, p);
            float scale = Math.Max(direction.Magnitude * edge1.Magnitude * edge2.Magnitude, 1e-20f);
            float determinantTolerance = Math.Max(scale * 1e-7f, tolerance * tolerance * 1e-3f);
            if (Math.Abs(determinant) <= determinantTolerance) return false;
            float inverse = 1f / determinant;
            KernelVector3 t = start - triangle.P0;
            float u = KernelVector3.Dot(t, p) * inverse;
            float barycentricTolerance = Math.Max(tolerance / Math.Max(edge1.Magnitude, edge2.Magnitude), 1e-7f);
            if (u < -barycentricTolerance || u > 1f + barycentricTolerance) return false;
            KernelVector3 q = KernelVector3.Cross(t, edge1);
            float v = KernelVector3.Dot(direction, q) * inverse;
            if (v < -barycentricTolerance || u + v > 1f + barycentricTolerance) return false;
            float along = KernelVector3.Dot(edge2, q) * inverse;
            if (along < -barycentricTolerance || along > 1f + barycentricTolerance) return false;
            hit = start + direction * Math.Max(0f, Math.Min(1f, along));
            return hit.IsFinite;
        }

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

        private static void Project(KernelVector2[] points, KernelVector2 axis, out float minimum, out float maximum)
        {
            float p0 = KernelVector2.Dot(points[0], axis);
            float p1 = KernelVector2.Dot(points[1], axis);
            float p2 = KernelVector2.Dot(points[2], axis);
            minimum = Math.Min(p0, Math.Min(p1, p2));
            maximum = Math.Max(p0, Math.Max(p1, p2));
        }

        private static List<KernelVector2> ProjectFace(HalfEdgeMesh mesh, int[] loop, KernelVector3 normal)
        {
            float ax = Math.Abs(normal.X), ay = Math.Abs(normal.Y), az = Math.Abs(normal.Z);
            var result = new List<KernelVector2>(loop.Length);
            for (int i = 0; i < loop.Length; i++)
            {
                KernelVector3 p = mesh.GetVertex(loop[i]).Position;
                if (ax >= ay && ax >= az) result.Add(new KernelVector2(p.Y, p.Z));
                else if (ay >= ax && ay >= az) result.Add(new KernelVector2(p.X, p.Z));
                else result.Add(new KernelVector2(p.X, p.Y));
            }
            return result;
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

        private static float GetFaceScale(HalfEdgeMesh mesh, int[] loop)
        {
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < loop.Length; i++)
            {
                KernelVector3 p = mesh.GetVertex(loop[i]).Position;
                bounds = bounds.IsValid ? bounds.Encapsulate(p) : new KernelBounds3(p, p);
            }
            return Math.Max(bounds.DiagonalLength, 1e-6f);
        }

        private static KernelBounds3 GetBounds(HalfEdgeMesh mesh)
        {
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                KernelVector3 p = mesh.GetVertex(i).Position;
                if (!p.IsFinite) continue;
                bounds = bounds.IsValid ? bounds.Encapsulate(p) : new KernelBounds3(p, p);
            }
            return bounds;
        }

        private static KernelBounds3 Expand(KernelBounds3 bounds, float amount)
        {
            KernelVector3 delta = new KernelVector3(amount, amount, amount);
            return new KernelBounds3(bounds.Min - delta, bounds.Max + delta);
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
