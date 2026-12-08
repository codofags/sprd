using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public sealed class ExactMeshClearanceReport
    {
        public CertificationStatus Status { get; private set; }
        public long TrianglePairsVisited { get; private set; }
        public long NarrowPhasePairsTested { get; private set; }
        public ExactRational RequiredClearanceSquared { get; private set; }
        public ExactRational WitnessDistanceSquared { get; private set; }
        public int WitnessFaceA { get; private set; }
        public int WitnessFaceB { get; private set; }
        public string Diagnostic { get; private set; }

        internal ExactMeshClearanceReport(CertificationStatus status, long visited, long narrow,
            ExactRational requiredSquared, ExactRational witnessSquared,
            int witnessFaceA, int witnessFaceB, string diagnostic)
        {
            Status = status;
            TrianglePairsVisited = visited;
            NarrowPhasePairsTested = narrow;
            RequiredClearanceSquared = requiredSquared;
            WitnessDistanceSquared = witnessSquared;
            WitnessFaceA = witnessFaceA;
            WitnessFaceB = witnessFaceB;
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    /// <summary>
    /// Exact clearance certificate for two represented piecewise-planar HalfEdgeMesh surfaces.
    /// Every finite binary32 vertex and required-clearance input is interpreted as an exact dyadic
    /// rational. AABB distance is used only as a rigorous lower bound; candidate pairs are resolved
    /// by exact triangle intersection and exact vertex-face / edge-edge feature distances.
    /// This validates the final represented meshes only; it does not transfer the result to an
    /// underlying analytic Sweep/CAD/Gregory surface without a separate Hausdorff error budget.
    /// </summary>
    public static class ExactMeshClearanceValidator
    {
        private struct ExactAabb
        {
            public ExactRational MinX, MinY, MinZ, MaxX, MaxY, MaxZ;
        }

        public static ExactMeshClearanceReport ValidatePair(HalfEdgeMesh meshA,
            ExactAffineTransform3 transformA, HalfEdgeMesh meshB, ExactAffineTransform3 transformB,
            ExactRational requiredClearance, long maximumTrianglePairs = 2000000L)
        {
            if (meshA == null || meshB == null) throw new ArgumentNullException(meshA == null ? nameof(meshA) : nameof(meshB));
            if (requiredClearance.Sign < 0) throw new ArgumentOutOfRangeException(nameof(requiredClearance));
            if (maximumTrianglePairs < 1L) throw new ArgumentOutOfRangeException(nameof(maximumTrianglePairs));
            if (transformA.Determinant.IsZero || transformB.Determinant.IsZero)
                return Unknown(ExactRational.Zero, 0L, 0L,
                    "A singular affine transform collapses a mesh; clearance cannot be certified.");

            var trianglesA = new List<ExactMeshTriangleCell>();
            var trianglesB = new List<ExactMeshTriangleCell>();
            string errorA = string.Empty, errorB = string.Empty;
            if (!ExactMeshPenetrationValidator.TryTriangulate(meshA, transformA, trianglesA, out errorA) ||
                !ExactMeshPenetrationValidator.TryTriangulate(meshB, transformB, trianglesB, out errorB))
                return Unknown(requiredClearance * requiredClearance, 0L, 0L,
                    "A mesh could not be converted to exact planar triangle cells: " +
                    (string.IsNullOrEmpty(errorA) ? errorB : errorA));
            if (trianglesA.Count == 0 || trianglesB.Count == 0)
                return Unknown(requiredClearance * requiredClearance, 0L, 0L,
                    "At least one mesh has no exact triangle cells.");

            ExactRational requiredSquared = requiredClearance * requiredClearance;
            long visited = 0L;
            long narrow = 0L;
            for (int i = 0; i < trianglesA.Count; i++)
            {
                ExactMeshTriangleCell a = trianglesA[i];
                ExactAabb boundsA = Bounds(a);
                for (int j = 0; j < trianglesB.Count; j++)
                {
                    if (visited >= maximumTrianglePairs)
                        return Unknown(requiredSquared, visited, narrow,
                            "Exact mesh clearance pair budget exhausted; not every triangle pair was covered.");
                    visited++;
                    ExactMeshTriangleCell b = trianglesB[j];
                    if (AabbDistanceSquared(boundsA, Bounds(b)) >= requiredSquared) continue;

                    narrow++;
                    ExactIntersectionResult intersection = ExactTriangleIntersection.Classify(
                        a.A, a.B, a.C, b.A, b.B, b.C);
                    ExactRational distanceSquared = intersection.IsEmpty
                        ? TriangleDistanceSquared(a.A, a.B, a.C, b.A, b.B, b.C)
                        : ExactRational.Zero;

                    if (distanceSquared < requiredSquared)
                        return new ExactMeshClearanceReport(CertificationStatus.CertifiedInvalid,
                            visited, narrow, requiredSquared, distanceSquared,
                            a.FaceIndex, b.FaceIndex,
                            "Exact final-mesh clearance violation: distanceSquared=" + distanceSquared +
                            " is strictly below requiredClearanceSquared=" + requiredSquared +
                            "; faceA=" + a.FaceIndex + ", faceB=" + b.FaceIndex + ".");
                }
            }

            return new ExactMeshClearanceReport(CertificationStatus.CertifiedValid,
                visited, narrow, requiredSquared, ExactRational.Zero, -1, -1,
                "Every triangle pair was covered. Pairs outside the candidate set have an exact AABB distance lower bound >= required clearance; every remaining pair passed exact triangle feature-distance evaluation. This is a final-mesh certificate only.");
        }

        private static ExactMeshClearanceReport Unknown(ExactRational requiredSquared,
            long visited, long narrow, string diagnostic)
        {
            return new ExactMeshClearanceReport(CertificationStatus.Unknown,
                visited, narrow, requiredSquared, ExactRational.Zero, -1, -1, diagnostic);
        }

        private static ExactAabb Bounds(ExactMeshTriangleCell triangle)
        {
            return new ExactAabb
            {
                MinX = Min(triangle.A.X, Min(triangle.B.X, triangle.C.X)),
                MinY = Min(triangle.A.Y, Min(triangle.B.Y, triangle.C.Y)),
                MinZ = Min(triangle.A.Z, Min(triangle.B.Z, triangle.C.Z)),
                MaxX = Max(triangle.A.X, Max(triangle.B.X, triangle.C.X)),
                MaxY = Max(triangle.A.Y, Max(triangle.B.Y, triangle.C.Y)),
                MaxZ = Max(triangle.A.Z, Max(triangle.B.Z, triangle.C.Z))
            };
        }

        private static ExactRational AabbDistanceSquared(ExactAabb a, ExactAabb b)
        {
            ExactRational dx = AxisGap(a.MinX, a.MaxX, b.MinX, b.MaxX);
            ExactRational dy = AxisGap(a.MinY, a.MaxY, b.MinY, b.MaxY);
            ExactRational dz = AxisGap(a.MinZ, a.MaxZ, b.MinZ, b.MaxZ);
            return dx * dx + dy * dy + dz * dz;
        }

        private static ExactRational AxisGap(ExactRational minA, ExactRational maxA,
            ExactRational minB, ExactRational maxB)
        {
            if (maxA < minB) return minB - maxA;
            if (maxB < minA) return minA - maxB;
            return ExactRational.Zero;
        }

        private static ExactRational TriangleDistanceSquared(ExactVector3 a0, ExactVector3 a1,
            ExactVector3 a2, ExactVector3 b0, ExactVector3 b1, ExactVector3 b2)
        {
            ExactRational best = PointTriangleDistanceSquared(a0, b0, b1, b2);
            best = Min(best, PointTriangleDistanceSquared(a1, b0, b1, b2));
            best = Min(best, PointTriangleDistanceSquared(a2, b0, b1, b2));
            best = Min(best, PointTriangleDistanceSquared(b0, a0, a1, a2));
            best = Min(best, PointTriangleDistanceSquared(b1, a0, a1, a2));
            best = Min(best, PointTriangleDistanceSquared(b2, a0, a1, a2));

            ExactVector3[] ea = { a0, a1, a2 };
            ExactVector3[] eb = { b0, b1, b2 };
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                best = Min(best, SegmentSegmentDistanceSquared(ea[i], ea[(i + 1) % 3],
                    eb[j], eb[(j + 1) % 3]));
            return best;
        }

        private static ExactRational PointTriangleDistanceSquared(ExactVector3 p,
            ExactVector3 a, ExactVector3 b, ExactVector3 c)
        {
            ExactVector3 ab = b - a;
            ExactVector3 ac = c - a;
            ExactVector3 normal = ExactVector3.Cross(ab, ac);
            ExactRational normalSquared = ExactVector3.Dot(normal, normal);
            ExactRational signed = ExactVector3.Dot(p - a, normal);
            ExactVector3 projection = p - normal * (signed / normalSquared);

            ExactRational side0 = ExactVector3.Dot(ExactVector3.Cross(b - a, projection - a), normal);
            ExactRational side1 = ExactVector3.Dot(ExactVector3.Cross(c - b, projection - b), normal);
            ExactRational side2 = ExactVector3.Dot(ExactVector3.Cross(a - c, projection - c), normal);
            if (side0.Sign >= 0 && side1.Sign >= 0 && side2.Sign >= 0)
                return signed * signed / normalSquared;

            ExactRational best = PointSegmentDistanceSquared(p, a, b);
            best = Min(best, PointSegmentDistanceSquared(p, b, c));
            best = Min(best, PointSegmentDistanceSquared(p, c, a));
            return best;
        }

        private static ExactRational PointSegmentDistanceSquared(ExactVector3 p,
            ExactVector3 a, ExactVector3 b)
        {
            ExactVector3 d = b - a;
            ExactRational lengthSquared = ExactVector3.Dot(d, d);
            if (lengthSquared.IsZero) return SquaredLength(p - a);
            ExactRational t = ExactVector3.Dot(p - a, d) / lengthSquared;
            if (t <= ExactRational.Zero) return SquaredLength(p - a);
            if (t >= ExactRational.One) return SquaredLength(p - b);
            return SquaredLength(p - (a + d * t));
        }

        private static ExactRational SegmentSegmentDistanceSquared(ExactVector3 a0,
            ExactVector3 a1, ExactVector3 b0, ExactVector3 b1)
        {
            ExactVector3 u = a1 - a0;
            ExactVector3 v = b1 - b0;
            ExactVector3 w = a0 - b0;
            ExactRational aa = ExactVector3.Dot(u, u);
            ExactRational bb = ExactVector3.Dot(u, v);
            ExactRational cc = ExactVector3.Dot(v, v);
            ExactRational dd = ExactVector3.Dot(u, w);
            ExactRational ee = ExactVector3.Dot(v, w);

            ExactRational best = PointSegmentDistanceSquared(a0, b0, b1);
            best = Min(best, PointSegmentDistanceSquared(a1, b0, b1));
            best = Min(best, PointSegmentDistanceSquared(b0, a0, a1));
            best = Min(best, PointSegmentDistanceSquared(b1, a0, a1));

            ExactRational denominator = aa * cc - bb * bb;
            if (!denominator.IsZero)
            {
                ExactRational s = (bb * ee - cc * dd) / denominator;
                ExactRational t = (aa * ee - bb * dd) / denominator;
                if (s >= ExactRational.Zero && s <= ExactRational.One &&
                    t >= ExactRational.Zero && t <= ExactRational.One)
                {
                    ExactVector3 pa = a0 + u * s;
                    ExactVector3 pb = b0 + v * t;
                    best = Min(best, SquaredLength(pa - pb));
                }
            }
            return best;
        }

        private static ExactRational SquaredLength(ExactVector3 value)
        { return ExactVector3.Dot(value, value); }

        private static ExactRational Min(ExactRational a, ExactRational b) { return a <= b ? a : b; }
        private static ExactRational Max(ExactRational a, ExactRational b) { return a >= b ? a : b; }
    }
}
