using System;
using System.Collections.Generic;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    public sealed class SubassemblyGeometryValidationResult
    {
        private readonly IReadOnlyList<string> issues;
        public bool Succeeded { get; }
        public float MinimumClearance { get; }
        public SubassemblyGeometryBuildResult Geometry { get; }
        public MeshClearanceReport MeshValidation { get; }
        public IReadOnlyList<string> Issues => issues;
        internal SubassemblyGeometryValidationResult(bool succeeded, float minimumClearance,
            SubassemblyGeometryBuildResult geometry, MeshClearanceReport meshValidation, List<string> issues)
        { Succeeded = succeeded; MinimumClearance = minimumClearance; Geometry = geometry; MeshValidation = meshValidation; this.issues = issues.AsReadOnly(); }
    }

    /// <summary>End-to-end validation for flattened recursive subassembly geometry.</summary>
    public static class SubassemblyGeometryValidator
    {
        public static SubassemblyGeometryValidationResult Validate(SubassemblyAssemblyDocument assembly,
            ParametricSweepOptions options = null, float tolerance = MeshClearanceValidator.DefaultTolerance)
        {
            return Validate(assembly, options, 0f, tolerance);
        }

        /// <summary>Validates recursive geometry using per-kind/tag clearances and bounded contact contracts.</summary>
        public static SubassemblyGeometryValidationResult Validate(SubassemblyAssemblyDocument assembly,
            ParametricSweepOptions options, ClearanceProfile profile, float tolerance = MeshClearanceValidator.DefaultTolerance)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (float.IsNaN(tolerance) || float.IsInfinity(tolerance) || tolerance <= 0f)
                throw new ArgumentOutOfRangeException(nameof(tolerance));
            return ValidateInternal(assembly, options, profile.DefaultMinimumClearance, tolerance, profile);
        }

        /// <summary>Validates recursive geometry with an optional minimum physical gap in world units.</summary>
        public static SubassemblyGeometryValidationResult Validate(SubassemblyAssemblyDocument assembly,
            ParametricSweepOptions options, float minimumClearance, float tolerance)
        {
            return ValidateInternal(assembly, options, minimumClearance, tolerance, null);
        }

        private static SubassemblyGeometryValidationResult ValidateInternal(SubassemblyAssemblyDocument assembly,
            ParametricSweepOptions options, float minimumClearance, float tolerance, ClearanceProfile profile)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            if (float.IsNaN(tolerance) || float.IsInfinity(tolerance) || tolerance <= 0f)
                throw new ArgumentOutOfRangeException(nameof(tolerance));
            if (float.IsNaN(minimumClearance) || float.IsInfinity(minimumClearance) || minimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(minimumClearance));
            var issues = new List<string>();
            SubassemblyGeometryBuildResult geometry = SubassemblyGeometryAdapter.Build(assembly, options);
            if (geometry == null || !geometry.Succeeded)
            {
                if (geometry != null) foreach (string issue in geometry.Issues) issues.Add(issue);
                if (issues.Count == 0) issues.Add("Subassembly geometry build failed without a diagnostic.");
                return new SubassemblyGeometryValidationResult(false, minimumClearance, geometry, null, issues);
            }

            var meshes = new List<Mesh>();
            try
            {
                var sources = new List<MeshClearanceMeshSource>(geometry.Parts.Count);
                foreach (EvaluatedSubassemblyGeometryPart part in geometry.Parts)
                {
                    if (!TryToMatrix(part.WorldTransform, out Matrix4x4 matrix))
                    {
                        issues.Add("World transform for node '" + part.NodeId + "' exceeds Unity float matrix range.");
                        return new SubassemblyGeometryValidationResult(false, minimumClearance, geometry, null, issues);
                    }
                    if (!UnityMeshDataWriter.TryCreateMesh(part.RenderData, "Subassembly_" + part.NodeId, out Mesh mesh, out string error))
                    {
                        issues.Add("Could not create collision mesh for '" + part.NodeId + "': " + error);
                        return new SubassemblyGeometryValidationResult(false, minimumClearance, geometry, null, issues);
                    }
                    meshes.Add(mesh);
                    sources.Add(new MeshClearanceMeshSource(part.NodeId, mesh, matrix));
                }

                ISet<string> exemptions = geometry.Graph.BuildSameDocumentAncestorPairKeys();
                if (profile == null)
                    foreach (string key in geometry.Graph.BuildPermittedMatingPairKeys()) exemptions.Add(key);
                MeshClearanceReport report = profile == null
                    ? MeshClearanceValidator.ValidateWorldSpace(sources, exemptions, minimumClearance, tolerance)
                    : MeshClearanceValidator.ValidateWorldSpace(sources, exemptions, profile.Resolve(geometry.Graph),
                        profile.DefaultMinimumClearance, tolerance);
                if (!report.IsValid)
                    foreach (MeshClearanceIssue collision in report.Issues) issues.Add(collision.ToString());
                return new SubassemblyGeometryValidationResult(report.IsValid, minimumClearance, geometry, report, issues);
            }
            finally
            {
                for (int i = 0; i < meshes.Count; i++)
                {
                    Mesh mesh = meshes[i];
                    if (mesh == null) continue;
                    if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
                    else UnityEngine.Object.DestroyImmediate(mesh);
                }
            }
        }

        private static bool TryToMatrix(AffineTransform3d value, out Matrix4x4 matrix)
        {
            matrix = Matrix4x4.identity;
            double[] values = { value.M00, value.M01, value.M02, value.M10, value.M11, value.M12,
                value.M20, value.M21, value.M22, value.Translation.X, value.Translation.Y, value.Translation.Z };
            for (int i = 0; i < values.Length; i++)
                if (double.IsNaN(values[i]) || double.IsInfinity(values[i]) ||
                    float.IsNaN((float)values[i]) || float.IsInfinity((float)values[i])) return false;
            matrix.m00 = (float)value.M00; matrix.m01 = (float)value.M01; matrix.m02 = (float)value.M02;
            matrix.m10 = (float)value.M10; matrix.m11 = (float)value.M11; matrix.m12 = (float)value.M12;
            matrix.m20 = (float)value.M20; matrix.m21 = (float)value.M21; matrix.m22 = (float)value.M22;
            matrix.m03 = (float)value.Translation.X; matrix.m13 = (float)value.Translation.Y;
            matrix.m23 = (float)value.Translation.Z;
            return true;
        }
    }
}
