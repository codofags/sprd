using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Unity-independent affine transform for canonical topology evaluation.</summary>
    public struct KernelAffineTransform3
    {
        public readonly float M00, M01, M02, M03;
        public readonly float M10, M11, M12, M13;
        public readonly float M20, M21, M22, M23;

        public KernelAffineTransform3(
            float m00, float m01, float m02, float m03,
            float m10, float m11, float m12, float m13,
            float m20, float m21, float m22, float m23)
        {
            M00 = m00; M01 = m01; M02 = m02; M03 = m03;
            M10 = m10; M11 = m11; M12 = m12; M13 = m13;
            M20 = m20; M21 = m21; M22 = m22; M23 = m23;
        }

        public bool IsFinite
        {
            get
            {
                return Finite(M00) && Finite(M01) && Finite(M02) && Finite(M03) &&
                       Finite(M10) && Finite(M11) && Finite(M12) && Finite(M13) &&
                       Finite(M20) && Finite(M21) && Finite(M22) && Finite(M23);
            }
        }

        /// <summary>Raw determinant for diagnostics. Validation uses the scale-normalized sign below.</summary>
        public float Determinant
        {
            get
            {
                return M00 * (M11 * M22 - M12 * M21) -
                       M01 * (M10 * M22 - M12 * M20) +
                       M02 * (M10 * M21 - M11 * M20);
            }
        }

        /// <summary>
        /// Returns the determinant sign after scale normalization. This avoids rejecting a valid
        /// uniformly-small affine transform merely because its unscaled determinant is tiny.
        /// A near rank-deficient linear transform is rejected relative to its largest coefficient.
        /// </summary>
        public int GetDeterminantSign()
        {
            double scale = Math.Max(Math.Abs((double)M00), Math.Max(Math.Abs((double)M01), Math.Abs((double)M02)));
            scale = Math.Max(scale, Math.Max(Math.Abs((double)M10), Math.Max(Math.Abs((double)M11), Math.Abs((double)M12))));
            scale = Math.Max(scale, Math.Max(Math.Abs((double)M20), Math.Max(Math.Abs((double)M21), Math.Abs((double)M22))));
            if (scale <= 0.0 || double.IsNaN(scale) || double.IsInfinity(scale)) return 0;

            double a = M00 / scale, b = M01 / scale, c = M02 / scale;
            double d = M10 / scale, e = M11 / scale, f = M12 / scale;
            double g = M20 / scale, h = M21 / scale, i = M22 / scale;
            double determinant = a * (e * i - f * h) - b * (d * i - f * g) + c * (d * h - e * g);
            if (double.IsNaN(determinant) || double.IsInfinity(determinant) || Math.Abs(determinant) <= 1e-12)
                return 0;
            return determinant < 0.0 ? -1 : 1;
        }

        public KernelVector3 TransformPoint(KernelVector3 point)
        {
            return new KernelVector3(
                M00 * point.X + M01 * point.Y + M02 * point.Z + M03,
                M10 * point.X + M11 * point.Y + M12 * point.Z + M13,
                M20 * point.X + M21 * point.Y + M22 * point.Z + M23);
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }

    /// <summary>
    /// Transforms a topology snapshot without triangulating it. Stable vertex/face/edge IDs,
    /// vertex seam groups and edge crease/sharp/seam/tag data are retained. A reflected transform
    /// reverses face loops so outward orientation remains consistent.
    /// </summary>
    public static class HalfEdgeTopologyTransform
    {
        public static HalfEdgeMesh Transform(HalfEdgeMesh source, KernelAffineTransform3 transform)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (!transform.IsFinite)
                throw new ArgumentException("Transform coefficients must be finite.", nameof(transform));
            int determinantSign = transform.GetDeterminantSign();
            if (determinantSign == 0)
                throw new ArgumentException("Transform must be invertible; singular or near-singular transforms collapse topology.", nameof(transform));

            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            for (int i = 0; i < vertices.Count; i++)
            {
                KernelVector3 transformed = transform.TransformPoint(vertices[i].Position);
                if (!transformed.IsFinite)
                    throw new InvalidOperationException("Transform produced a non-finite position at vertex " + i + ".");
                vertices[i].Position = transformed;
            }

            List<TopologyFaceRecord> faces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            if (determinantSign < 0)
                for (int i = 0; i < faces.Count; i++) Array.Reverse(faces[i].VertexIds);

            TopologyIdAllocator allocator = HalfEdgeMeshBuilder.CreateAllocatorAfter(source);
            HalfEdgeMesh result;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.TryBuildFromRecords(vertices, faces, source, allocator,
                HalfEdgeMeshBuilder.GetScaleAwareMinimumEdgeLength(vertices),
                out result, out report, out error))
                throw new InvalidOperationException("Topology transform failed: " + error);

            bool requireClosed = true;
            for (int i = 0; i < source.EdgeCount; i++)
                if (source.GetEdge(i).IsBoundary) { requireClosed = false; break; }
            report = HalfEdgeTopologyValidator.Validate(result, requireClosed);
            if (!report.IsValid)
                throw new InvalidOperationException("Transformed topology is invalid: " + report.ToSummary());
            return result;
        }

        /// <summary>
        /// Applies a deterministic per-vertex deformation. Faces that become non-planar are
        /// triangulated in canonical topology before validation; the first child retains the
        /// source FaceId and subsequent children receive fresh stable IDs. The returned maps
        /// allow face/corner sidecars to be duplicated without losing semantic ownership.
        /// </summary>
        public static HalfEdgeMesh MapPositions(HalfEdgeMesh source, Func<KernelVector3, KernelVector3> mapper)
        {
            Dictionary<TopologyId, List<TopologyId>> ignoredFaceMap;
            Dictionary<TopologyId, HashSet<TopologyId>> ignoredFaceVertices;
            return MapPositions(source, mapper, out ignoredFaceMap, out ignoredFaceVertices);
        }

        public static HalfEdgeMesh MapPositions(HalfEdgeMesh source, Func<KernelVector3, KernelVector3> mapper,
            out Dictionary<TopologyId, List<TopologyId>> sourceToResultFaceIds,
            out Dictionary<TopologyId, HashSet<TopologyId>> resultFaceVertices)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (mapper == null) throw new ArgumentNullException(nameof(mapper));

            List<TopologyVertexRecord> vertices = HalfEdgeMeshBuilder.ToVertexRecords(source);
            Dictionary<TopologyId, KernelVector3> originalPositions = new Dictionary<TopologyId, KernelVector3>(vertices.Count);
            Dictionary<TopologyId, KernelVector3> mappedPositions = new Dictionary<TopologyId, KernelVector3>(vertices.Count);
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < vertices.Count; i++)
            {
                KernelVector3 original = vertices[i].Position;
                originalPositions.Add(vertices[i].Id, original);
                KernelVector3 mapped = mapper(original);
                if (!mapped.IsFinite)
                    throw new InvalidOperationException("Position mapping produced a non-finite vertex at index " + i + ".");
                vertices[i].Position = mapped;
                mappedPositions.Add(vertices[i].Id, mapped);
                bounds = bounds.IsValid ? bounds.Encapsulate(mapped) : new KernelBounds3(mapped, mapped);
            }

            float modelScale = bounds.DiagonalLength;
            float planarTolerance = Math.Max(modelScale * 1e-5f, 1e-10f);
            float minimumFaceNormal = Math.Max(modelScale * modelScale * 2e-12f, 2e-24f);
            List<TopologyFaceRecord> sourceFaces = HalfEdgeMeshBuilder.ToFaceRecords(source);
            List<TopologyFaceRecord> resultFaces = new List<TopologyFaceRecord>(sourceFaces.Count);
            TopologyIdAllocator allocator = HalfEdgeMeshBuilder.CreateAllocatorAfter(source);
            sourceToResultFaceIds = new Dictionary<TopologyId, List<TopologyId>>(sourceFaces.Count);
            resultFaceVertices = new Dictionary<TopologyId, HashSet<TopologyId>>();

            for (int faceIndex = 0; faceIndex < sourceFaces.Count; faceIndex++)
            {
                TopologyFaceRecord face = sourceFaces[faceIndex];
                List<KernelVector3> points3D = new List<KernelVector3>(face.VertexIds.Length);
                for (int corner = 0; corner < face.VertexIds.Length; corner++)
                    points3D.Add(mappedPositions[face.VertexIds[corner]]);

                KernelVector3 normal = CalculateNewellNormal(points3D);
                float normalLength = normal.Magnitude;
                if (!Finite(normalLength) || normalLength <= minimumFaceNormal)
                    throw new InvalidOperationException("Position mapping collapsed face " + face.Id + " below the scale-aware minimum area.");
                KernelVector3 unitNormal = normal / normalLength;
                float maxDeviation = 0f;
                for (int corner = 1; corner < points3D.Count; corner++)
                    maxDeviation = Math.Max(maxDeviation, Math.Abs(KernelVector3.Dot(points3D[corner] - points3D[0], unitNormal)));

                List<TopologyId> childFaceIds = new List<TopologyId>();
                if (maxDeviation <= planarTolerance || face.VertexIds.Length == 3)
                {
                    resultFaces.Add(face);
                    childFaceIds.Add(face.Id);
                    resultFaceVertices.Add(face.Id, new HashSet<TopologyId>(face.VertexIds));
                }
                else
                {
                    // Triangulate the source planar contour, not its warped projection. The
                    // deformation may distort a projection while the original polygon still
                    // provides the deterministic, winding-preserving diagonal layout.
                    List<KernelVector3> sourcePoints3D = new List<KernelVector3>(face.VertexIds.Length);
                    for (int corner = 0; corner < face.VertexIds.Length; corner++)
                        sourcePoints3D.Add(originalPositions[face.VertexIds[corner]]);
                    KernelVector3 sourceNormal = CalculateNewellNormal(sourcePoints3D);
                    List<KernelVector2> projected = ProjectToDominantPlane(sourcePoints3D, sourceNormal);
                    double signedArea = CalculateSignedArea(projected);
                    List<int> triangles;
                    string triangulationError;
                    if (!SimplePolygonTriangulator.TryTriangulate(projected, signedArea > 0.0,
                        out triangles, out triangulationError))
                        throw new InvalidOperationException("Non-planar face " + face.Id + " could not be triangulated after deformation: " + triangulationError);

                    for (int triangleIndex = 0; triangleIndex < triangles.Count; triangleIndex += 3)
                    {
                        TopologyId childId = triangleIndex == 0 ? face.Id : allocator.Next();
                        TopologyId[] triangleVertices =
                        {
                            face.VertexIds[triangles[triangleIndex]],
                            face.VertexIds[triangles[triangleIndex + 1]],
                            face.VertexIds[triangles[triangleIndex + 2]]
                        };
                        resultFaces.Add(new TopologyFaceRecord(childId, triangleVertices,
                            face.MaterialSlot, face.PanelId, face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
                        childFaceIds.Add(childId);
                        resultFaceVertices.Add(childId, new HashSet<TopologyId>(triangleVertices));
                    }
                }
                sourceToResultFaceIds.Add(face.Id, childFaceIds);
            }

            HalfEdgeMesh result;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.TryBuildFromRecords(vertices, resultFaces, source, allocator,
                HalfEdgeMeshBuilder.GetScaleAwareMinimumEdgeLength(vertices),
                out result, out report, out error))
                throw new InvalidOperationException("Topology position mapping failed: " + error);

            bool requireClosed = true;
            for (int i = 0; i < source.EdgeCount; i++)
                if (source.GetEdge(i).IsBoundary) { requireClosed = false; break; }
            report = HalfEdgeTopologyValidator.Validate(result, requireClosed);
            if (!report.IsValid)
                throw new InvalidOperationException("Mapped topology is invalid: " + report.ToSummary());
            return result;
        }

        private static KernelVector3 CalculateNewellNormal(IList<KernelVector3> points)
        {
            KernelVector3 normal = KernelVector3.Zero;
            for (int i = 0; i < points.Count; i++)
            {
                KernelVector3 a = points[i];
                KernelVector3 b = points[(i + 1) % points.Count];
                normal += new KernelVector3((a.Y - b.Y) * (a.Z + b.Z),
                    (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
            }
            return normal;
        }

        private static List<KernelVector2> ProjectToDominantPlane(IList<KernelVector3> points, KernelVector3 normal)
        {
            float ax = Math.Abs(normal.X), ay = Math.Abs(normal.Y), az = Math.Abs(normal.Z);
            List<KernelVector2> projected = new List<KernelVector2>(points.Count);
            for (int i = 0; i < points.Count; i++)
            {
                KernelVector3 p = points[i];
                if (ax >= ay && ax >= az) projected.Add(new KernelVector2(p.Y, p.Z));
                else if (ay >= ax && ay >= az) projected.Add(new KernelVector2(p.X, p.Z));
                else projected.Add(new KernelVector2(p.X, p.Y));
            }
            return projected;
        }

        private static double CalculateSignedArea(IList<KernelVector2> points)
        {
            double area = 0.0;
            for (int i = 0; i < points.Count; i++)
            {
                KernelVector2 a = points[i];
                KernelVector2 b = points[(i + 1) % points.Count];
                area += (double)a.X * b.Y - (double)a.Y * b.X;
            }
            return area * 0.5;
        }

        private static bool Finite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
