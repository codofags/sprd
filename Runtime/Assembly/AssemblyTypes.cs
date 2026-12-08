using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    public enum AssemblyNodeType
    {
        Root,
        CoreChassis,
        Nose,
        Cockpit,
        LeftWing,
        RightWing,
        EngineBlock,
        SidePod,
        Tail,
        Ordnance,
        Details,
        Part
    }

    public enum MountSlotType
    {
        Root,
        FrontBulkhead,
        RearBulkhead,
        NoseRoot,
        EngineRoot,
        LeftWingMount,
        RightWingMount,
        WingRoot,
        CockpitDeck,
        CockpitRoot,
        DorsalSpine,
        Belly,
        SideIntake,
        SidePodRoot,
        TailMount,
        TailRoot,
        WeaponMount,
        WeaponRoot,
        Utility,
        DorsalFin
    }

    public enum AssemblyIssueSeverity { Warning, Error }

    public enum AssemblyValidationIssueCode
    {
        MissingRoot,
        DuplicateNodeId,
        InvalidParentReference,
        MissingParentConnection,
        DuplicateSlotId,
        MissingSlot,
        SlotAlreadyOccupied,
        IncompatibleSlotType,
        DisallowedModule,
        MissingBulkhead,
        BulkheadMismatch,
        InvalidTransform,
        InvalidBounds,
        ForbiddenBoundsIntersection,
        ConnectionMismatch,
        ExcessiveDepth
    }

    public sealed class AssemblyValidationIssue
    {
        public AssemblyValidationIssueCode Code { get; private set; }
        public AssemblyIssueSeverity Severity { get; private set; }
        public string NodeId { get; private set; }
        public string RelatedNodeId { get; private set; }
        public string Message { get; private set; }

        public AssemblyValidationIssue(AssemblyValidationIssueCode code, AssemblyIssueSeverity severity,
            string nodeId, string relatedNodeId, string message)
        {
            Code = code;
            Severity = severity;
            NodeId = nodeId ?? string.Empty;
            RelatedNodeId = relatedNodeId ?? string.Empty;
            Message = message ?? string.Empty;
        }
    }

    public sealed class AssemblyValidationResult
    {
        private readonly ReadOnlyCollection<AssemblyValidationIssue> issues;
        public IReadOnlyList<AssemblyValidationIssue> Issues { get { return issues; } }
        public bool IsValid
        {
            get
            {
                for (int i = 0; i < issues.Count; i++)
                    if (issues[i].Severity == AssemblyIssueSeverity.Error) return false;
                return true;
            }
        }

        public AssemblyValidationResult(IList<AssemblyValidationIssue> source)
        {
            List<AssemblyValidationIssue> copy = source == null
                ? new List<AssemblyValidationIssue>()
                : new List<AssemblyValidationIssue>(source);
            issues = copy.AsReadOnly();
        }

        public string ToSummary()
        {
            if (issues.Count == 0) return "Assembly validation passed.";
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            for (int i = 0; i < issues.Count; i++)
            {
                AssemblyValidationIssue issue = issues[i];
                builder.Append('[').Append(issue.Severity).Append(" ").Append(issue.Code).Append("] ")
                    .Append(issue.NodeId);
                if (!string.IsNullOrEmpty(issue.RelatedNodeId)) builder.Append(" -> ").Append(issue.RelatedNodeId);
                builder.Append(": ").Append(issue.Message);
                if (i + 1 < issues.Count) builder.AppendLine();
            }
            return builder.ToString();
        }
    }

    /// <summary>Local TRS of an assembly module relative to its parent module.</summary>
    [Serializable]
    public struct AssemblyTransform
    {
        [SerializeField] private Vector3 position;
        [SerializeField] private Quaternion rotation;
        [SerializeField] private Vector3 scale;

        public Vector3 Position { get { return position; } }
        public Quaternion Rotation { get { return rotation; } }
        public Vector3 Scale { get { return scale; } }
        public Matrix4x4 Matrix { get { return Matrix4x4.TRS(position, rotation, scale); } }

        public static AssemblyTransform Identity
        {
            get { return new AssemblyTransform(Vector3.zero, Quaternion.identity, Vector3.one); }
        }

        public AssemblyTransform(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (!AssemblyMath.IsFinite(position) || !AssemblyMath.IsFinite(scale) || !AssemblyMath.IsFinite(rotation))
                throw new ArgumentException("Assembly transform contains NaN or Infinity.");
            if (scale.x <= 0f || scale.y <= 0f || scale.z <= 0f)
                throw new ArgumentOutOfRangeException(nameof(scale), "Assembly scale components must be positive.");
            if (rotation.x * rotation.x + rotation.y * rotation.y + rotation.z * rotation.z + rotation.w * rotation.w < 0.000001f)
                throw new ArgumentException("Assembly rotation cannot be a zero quaternion.", nameof(rotation));
            this.position = position;
            this.rotation = rotation.normalized;
            this.scale = scale;
        }
    }

    internal static class AssemblyMath
    {
        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        public static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        public static bool IsFinite(Quaternion value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
        }

        public static bool IsValidBounds(Bounds bounds)
        {
            Vector3 center = bounds.center;
            Vector3 size = bounds.size;
            return IsFinite(center) && IsFinite(size) && size.x >= 0f && size.y >= 0f && size.z >= 0f;
        }

        public static Bounds TransformBounds(Bounds bounds, Matrix4x4 matrix)
        {
            Vector3 c = bounds.center;
            Vector3 e = bounds.extents;
            Vector3 first = matrix.MultiplyPoint3x4(c + new Vector3(-e.x, -e.y, -e.z));
            Bounds result = new Bounds(first, Vector3.zero);
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 p = matrix.MultiplyPoint3x4(c + Vector3.Scale(e, new Vector3(x, y, z)));
                result.Encapsulate(p);
            }
            return result;
        }

        public static bool TryGetIntersection(Bounds a, Bounds b, out Bounds intersection)
        {
            Vector3 min = Vector3.Max(a.min, b.min);
            Vector3 max = Vector3.Min(a.max, b.max);
            Vector3 size = max - min;
            if (size.x <= 0.00001f || size.y <= 0.00001f || size.z <= 0.00001f)
            {
                intersection = new Bounds();
                return false;
            }
            intersection = new Bounds((min + max) * 0.5f, size);
            return true;
        }


        /// <summary>
        /// Separating-axis test for two transformed local AABBs. The transformed boxes are
        /// parallelepipeds (not re-axis-aligned world AABBs); all 15 SAT axes are tested.
        /// This remains valid for composed affine transforms, including mild shear.
        /// </summary>
        public static bool IntersectsObb(Bounds a, Matrix4x4 aToRoot, Bounds b, Matrix4x4 bToRoot, float epsilon = 0.0001f)
        {
            Vector3[] ae = GetHalfEdges(a, aToRoot);
            Vector3[] be = GetHalfEdges(b, bToRoot);
            Vector3 delta = bToRoot.MultiplyPoint3x4(b.center) - aToRoot.MultiplyPoint3x4(a.center);
            Vector3[] axes = new Vector3[15];
            axes[0] = Vector3.Cross(ae[1], ae[2]);
            axes[1] = Vector3.Cross(ae[2], ae[0]);
            axes[2] = Vector3.Cross(ae[0], ae[1]);
            axes[3] = Vector3.Cross(be[1], be[2]);
            axes[4] = Vector3.Cross(be[2], be[0]);
            axes[5] = Vector3.Cross(be[0], be[1]);
            int k = 6;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++) axes[k++] = Vector3.Cross(ae[i], be[j]);
            for (int i = 0; i < axes.Length; i++)
            {
                Vector3 axis = axes[i];
                float sqr = axis.sqrMagnitude;
                if (sqr < 1e-12f) continue;
                axis /= Mathf.Sqrt(sqr);
                float ra = Mathf.Abs(Vector3.Dot(axis, ae[0])) + Mathf.Abs(Vector3.Dot(axis, ae[1])) + Mathf.Abs(Vector3.Dot(axis, ae[2]));
                float rb = Mathf.Abs(Vector3.Dot(axis, be[0])) + Mathf.Abs(Vector3.Dot(axis, be[1])) + Mathf.Abs(Vector3.Dot(axis, be[2]));
                if (Mathf.Abs(Vector3.Dot(axis, delta)) > ra + rb + Mathf.Max(0f, epsilon)) return false;
            }
            return true;
        }

        private static Vector3[] GetHalfEdges(Bounds bounds, Matrix4x4 matrix)
        {
            Vector3 e = bounds.extents;
            return new[]
            {
                matrix.MultiplyVector(new Vector3(e.x, 0f, 0f)),
                matrix.MultiplyVector(new Vector3(0f, e.y, 0f)),
                matrix.MultiplyVector(new Vector3(0f, 0f, e.z))
            };
        }

        public static bool ContainsBounds(Bounds outer, Bounds inner, float epsilon)
        {
            return inner.min.x >= outer.min.x - epsilon && inner.min.y >= outer.min.y - epsilon &&
                   inner.min.z >= outer.min.z - epsilon && inner.max.x <= outer.max.x + epsilon &&
                   inner.max.y <= outer.max.y + epsilon && inner.max.z <= outer.max.z + epsilon;
        }
    }
}
