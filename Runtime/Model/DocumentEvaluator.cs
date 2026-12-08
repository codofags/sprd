using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    public enum EvaluationIssueCode
    {
        DocumentInvalid = 0,
        TransformOverflow = 1,
        ParameterNormalizationFailed = 2,
        AttachmentResolutionFailed = 3
    }

    public sealed class EvaluationIssue
    {
        public EvaluationIssueCode Code { get; }
        public string Path { get; }
        public string Message { get; }

        public EvaluationIssue(EvaluationIssueCode code, string path, string message)
        {
            Code = code;
            Path = path ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public override string ToString() => Code + " at " + Path + ": " + Message;
    }

    /// <summary>Exact affine parent-to-world transform; unlike TRS, it preserves shear from nested non-uniform scales.</summary>
    public readonly struct AffineTransform3d
    {
        public readonly double M00, M01, M02, M10, M11, M12, M20, M21, M22;
        public readonly Vector3d Translation;

        internal AffineTransform3d(double m00, double m01, double m02, double m10, double m11, double m12,
            double m20, double m21, double m22, Vector3d translation)
        {
            M00 = m00; M01 = m01; M02 = m02;
            M10 = m10; M11 = m11; M12 = m12;
            M20 = m20; M21 = m21; M22 = m22;
            Translation = translation;
        }

        public Vector3d TransformPoint(Vector3d point)
        {
            Vector3d vector = TransformVector(point);
            return new Vector3d(vector.X + Translation.X, vector.Y + Translation.Y, vector.Z + Translation.Z);
        }

        public Vector3d TransformVector(Vector3d vector)
            => new Vector3d(M00 * vector.X + M01 * vector.Y + M02 * vector.Z,
                M10 * vector.X + M11 * vector.Y + M12 * vector.Z,
                M20 * vector.X + M21 * vector.Y + M22 * vector.Z);

        public static AffineTransform3d FromLocal(Transform3d value)
        {
            Quaterniond q = DocumentEvaluator.NormalizeRotation(value.Rotation);
            double xx = q.X * q.X, yy = q.Y * q.Y, zz = q.Z * q.Z;
            double xy = q.X * q.Y, xz = q.X * q.Z, yz = q.Y * q.Z;
            double wx = q.W * q.X, wy = q.W * q.Y, wz = q.W * q.Z;
            return new AffineTransform3d(
                (1d - 2d * (yy + zz)) * value.Scale.X, (2d * (xy - wz)) * value.Scale.Y, (2d * (xz + wy)) * value.Scale.Z,
                (2d * (xy + wz)) * value.Scale.X, (1d - 2d * (xx + zz)) * value.Scale.Y, (2d * (yz - wx)) * value.Scale.Z,
                (2d * (xz - wy)) * value.Scale.X, (2d * (yz + wx)) * value.Scale.Y, (1d - 2d * (xx + yy)) * value.Scale.Z,
                value.Position);
        }

        public AffineTransform3d Multiply(AffineTransform3d local)
        {
            Vector3d translation = TransformPoint(local.Translation);
            return new AffineTransform3d(
                M00 * local.M00 + M01 * local.M10 + M02 * local.M20,
                M00 * local.M01 + M01 * local.M11 + M02 * local.M21,
                M00 * local.M02 + M01 * local.M12 + M02 * local.M22,
                M10 * local.M00 + M11 * local.M10 + M12 * local.M20,
                M10 * local.M01 + M11 * local.M11 + M12 * local.M21,
                M10 * local.M02 + M11 * local.M12 + M12 * local.M22,
                M20 * local.M00 + M21 * local.M10 + M22 * local.M20,
                M20 * local.M01 + M21 * local.M11 + M22 * local.M21,
                M20 * local.M02 + M21 * local.M12 + M22 * local.M22,
                translation);
        }

        /// <summary>Creates a reflection across a plane through the document origin.</summary>
        public static AffineTransform3d ReflectionAcrossOrigin(Vector3d normal)
        {
            if (!Finite(normal.X) || !Finite(normal.Y) || !Finite(normal.Z))
                throw new ArgumentException("Reflection normal must be finite.", nameof(normal));
            double length = Math.Sqrt(normal.X * normal.X + normal.Y * normal.Y + normal.Z * normal.Z);
            if (length <= 1e-12) throw new ArgumentException("Reflection normal must be non-zero.", nameof(normal));
            double x = normal.X / length, y = normal.Y / length, z = normal.Z / length;
            return new AffineTransform3d(
                1d - 2d * x * x, -2d * x * y, -2d * x * z,
                -2d * y * x, 1d - 2d * y * y, -2d * y * z,
                -2d * z * x, -2d * z * y, 1d - 2d * z * z,
                new Vector3d(0d, 0d, 0d));
        }

        /// <summary>Creates a right-handed rotation about an axis through the document origin.</summary>
        public static AffineTransform3d RotationAroundOrigin(Vector3d axis, double angleRadians)
        {
            if (!Finite(axis.X) || !Finite(axis.Y) || !Finite(axis.Z) || !Finite(angleRadians))
                throw new ArgumentException("Rotation axis and angle must be finite.");
            double length = Math.Sqrt(axis.X * axis.X + axis.Y * axis.Y + axis.Z * axis.Z);
            if (length <= 1e-12) throw new ArgumentException("Rotation axis must be non-zero.", nameof(axis));
            double x = axis.X / length, y = axis.Y / length, z = axis.Z / length;
            double c = Math.Cos(angleRadians), s = Math.Sin(angleRadians), t = 1d - c;
            return new AffineTransform3d(
                t * x * x + c, t * x * y - s * z, t * x * z + s * y,
                t * x * y + s * z, t * y * y + c, t * y * z - s * x,
                t * x * z - s * y, t * y * z + s * x, t * z * z + c,
                new Vector3d(0d, 0d, 0d));
        }

        public double Determinant => M00 * (M11 * M22 - M12 * M21) -
            M01 * (M10 * M22 - M12 * M20) + M02 * (M10 * M21 - M11 * M20);

        internal bool IsFinite()
        {
            return Finite(M00) && Finite(M01) && Finite(M02) && Finite(M10) && Finite(M11) &&
                Finite(M12) && Finite(M20) && Finite(M21) && Finite(M22) &&
                Finite(Translation.X) && Finite(Translation.Y) && Finite(Translation.Z);
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }

    public sealed class EvaluatedPart
    {
        public Part Source { get; }
        public ParamBlock Parameters { get; }
        public AffineTransform3d WorldTransform { get; }
        public int Depth { get; }

        internal EvaluatedPart(Part source, ParamBlock parameters, AffineTransform3d worldTransform, int depth)
        {
            Source = source ?? throw new ArgumentNullException(nameof(source));
            Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
            WorldTransform = worldTransform;
            Depth = depth;
        }
    }

    /// <summary>
    /// Engine-independent evaluated representation. It contains resolved schema defaults and parent-first
    /// world transforms, but deliberately contains no meshes, vertices, GameObjects or generated topology.
    /// </summary>
    public sealed class EvaluatedShip
    {
        private readonly ReadOnlyCollection<EvaluatedPart> parts;
        private readonly ReadOnlyDictionary<PartId, EvaluatedPart> byId;

        public int SourceVersion { get; }
        public long SourceRevision { get; }
        public ulong Seed { get; }
        public string Archetype { get; }
        public Palette Palette { get; }
        public GeneratorSettings GeneratorSettings { get; }
        public ShipSkeletonGraph SkeletonGraph { get; }
        public IReadOnlyList<SymmetryGroup> SymmetryGroups { get; }
        public IReadOnlyList<EvaluatedPart> Parts => parts;

        internal EvaluatedShip(ShipDocument source, List<EvaluatedPart> evaluatedParts)
        {
            SourceVersion = source.Version;
            SourceRevision = source.Revision;
            Seed = source.Seed;
            Archetype = source.Archetype;
            Palette = source.Palette;
            GeneratorSettings = source.GeneratorSettings;
            SkeletonGraph = source.SkeletonGraph;
            SymmetryGroups = source.SymmetryGroups;
            parts = evaluatedParts.AsReadOnly();
            var index = new Dictionary<PartId, EvaluatedPart>();
            foreach (EvaluatedPart part in evaluatedParts) index.Add(part.Source.Id, part);
            byId = new ReadOnlyDictionary<PartId, EvaluatedPart>(index);
        }

        public bool TryGetPart(PartId id, out EvaluatedPart part) => byId.TryGetValue(id, out part);
    }

    public sealed class DocumentEvaluationResult
    {
        private readonly ReadOnlyCollection<EvaluationIssue> issues;
        public bool Succeeded { get; }
        public EvaluatedShip Ship { get; }
        public IReadOnlyList<EvaluationIssue> Issues => issues;
        public string Message { get; }

        internal DocumentEvaluationResult(EvaluatedShip ship, List<EvaluationIssue> issues)
        {
            Ship = ship;
            this.issues = issues.AsReadOnly();
            Succeeded = ship != null && issues.Count == 0;
            Message = Succeeded ? "Document evaluated successfully." : BuildMessage(issues);
        }

        private static string BuildMessage(IReadOnlyList<EvaluationIssue> issues)
        {
            if (issues.Count == 0) return "Document evaluation failed.";
            return "Document evaluation failed with " + issues.Count + " issue(s): " + issues[0];
        }
    }

    /// <summary>Deterministically evaluates an immutable authoring document into a parent-first intermediate representation.</summary>
    public static class DocumentEvaluator
    {
        private struct PendingPart
        {
            public Part Part;
            public AffineTransform3d ParentWorld;
            public Part ParentPart;
            public int Depth;
            public bool HasParent;
        }

        public static DocumentEvaluationResult Evaluate(ShipDocument document)
        {
            var issues = new List<EvaluationIssue>();
            DocumentValidationResult validation = DocumentValidator.Validate(document);
            if (!validation.IsValid)
            {
                foreach (DocumentIssue issue in validation.Issues)
                    if (issue.Severity == DocumentIssueSeverity.Error)
                        issues.Add(new EvaluationIssue(EvaluationIssueCode.DocumentInvalid, issue.Path, issue.Message));
                return new DocumentEvaluationResult(null, issues);
            }

            Part root;
            if (!document.TryGetPart(document.RootPartId, out root))
            {
                issues.Add(new EvaluationIssue(EvaluationIssueCode.DocumentInvalid, "rootPartId", "Root part is missing."));
                return new DocumentEvaluationResult(null, issues);
            }

            Dictionary<PartId, List<Part>> children = BuildChildren(document);
            var pending = new Stack<PendingPart>();
            pending.Push(new PendingPart { Part = root, ParentWorld = default(AffineTransform3d), Depth = 0, HasParent = false });
            var evaluated = new List<EvaluatedPart>(document.Parts.Count);

            while (pending.Count > 0)
            {
                PendingPart item = pending.Pop();
                Transform3d effectiveLocal = item.Part.LocalTransform;
                if (item.HasParent && item.Part.Attachment.Mode == AttachmentMode.OnSocket)
                {
                    if (!TryResolveSocketLocalTransform(item.ParentPart, item.Part, out effectiveLocal, out string attachmentError))
                    {
                        issues.Add(new EvaluationIssue(EvaluationIssueCode.AttachmentResolutionFailed,
                            "parts." + item.Part.Id + ".attachment", attachmentError));
                        return new DocumentEvaluationResult(null, issues);
                    }
                }
                AffineTransform3d local = AffineTransform3d.FromLocal(effectiveLocal);
                AffineTransform3d world = item.HasParent ? item.ParentWorld.Multiply(local) : local;

                if (!world.IsFinite())
                {
                    issues.Add(new EvaluationIssue(EvaluationIssueCode.TransformOverflow,
                        "parts." + item.Part.Id + ".worldTransform", "World transform overflowed or contains a non-finite value."));
                    return new DocumentEvaluationResult(null, issues);
                }

                ParamBlock authoredParameters = item.Part.Params;
                if (!string.IsNullOrEmpty(item.Part.ModuleVariantId))
                {
                    if (!ModuleVariantRegistry.TryCreateParameters(item.Part.ModuleVariantId, authoredParameters,
                        out ParamBlock variantParameters, out string variantError))
                    {
                        issues.Add(new EvaluationIssue(EvaluationIssueCode.ParameterNormalizationFailed,
                            "parts." + item.Part.Id + ".moduleVariantId", variantError));
                        return new DocumentEvaluationResult(null, issues);
                    }
                    authoredParameters = variantParameters;
                }
                ParamBlockValidationResult parameterResult = ParamBlockValidator.Validate(authoredParameters);
                if (!parameterResult.IsValid)
                {
                    issues.Add(new EvaluationIssue(EvaluationIssueCode.ParameterNormalizationFailed,
                        "parts." + item.Part.Id + ".params", "Parameters could not be normalized after document validation."));
                    return new DocumentEvaluationResult(null, issues);
                }

                var evaluatedPart = new EvaluatedPart(item.Part, parameterResult.NormalizedBlock, world, item.Depth);
                evaluated.Add(evaluatedPart);
                if (!children.TryGetValue(item.Part.Id, out List<Part> childParts)) continue;
                // Push in reverse ID order so the stack emits children in ascending, deterministic order.
                for (int i = childParts.Count - 1; i >= 0; i--)
                {
                    Part child = childParts[i];
                    pending.Push(new PendingPart { Part = child, ParentPart = item.Part, ParentWorld = world, Depth = item.Depth + 1, HasParent = true });
                }
            }

            if (evaluated.Count != document.Parts.Count)
            {
                issues.Add(new EvaluationIssue(EvaluationIssueCode.DocumentInvalid, "parts",
                    "Not all parts are reachable from the document root."));
                return new DocumentEvaluationResult(null, issues);
            }

            return new DocumentEvaluationResult(new EvaluatedShip(document, evaluated), issues);
        }

        private static bool TryResolveSocketLocalTransform(Part parent, Part child, out Transform3d resolved, out string error)
        {
            resolved = child.LocalTransform;
            error = string.Empty;
            if (parent == null || child == null) { error = "Socket attachment has no parent or child."; return false; }
            if (!parent.SocketFrames.TryGetValue(child.Attachment.SocketName ?? string.Empty, out SocketFrame3d hostFrame))
            { error = "Parent part does not provide socket frame '" + child.Attachment.SocketName + "'."; return false; }
            if (!child.RootMountFrame.HasValue)
            { error = "Child part does not provide a root mount frame."; return false; }

            Quaterniond hostRotation = NormalizeRotation(hostFrame.Rotation);
            Quaterniond childMountRotation = NormalizeRotation(child.RootMountFrame.Value.Rotation);
            Quaterniond halfTurn = new Quaterniond(0d, 1d, 0d, 0d);
            Quaterniond desiredMountRotation = Multiply(hostRotation, halfTurn);

            // Solve against the complete child-local transform, including scale and user offset,
            // so the authored root-mount frame still mates exactly after those adjustments.
            Transform3d offset = child.LocalTransform;
            Vector3d scaledMountPosition = new Vector3d(
                child.RootMountFrame.Value.Position.X * offset.Scale.X,
                child.RootMountFrame.Value.Position.Y * offset.Scale.Y,
                child.RootMountFrame.Value.Position.Z * offset.Scale.Z);
            Vector3d mountPositionInRoot = Add(offset.Position, Rotate(offset.Rotation, scaledMountPosition));
            Quaterniond mountRotationInRoot = Multiply(offset.Rotation, childMountRotation);
            Quaterniond childRootRotation = Multiply(desiredMountRotation, Inverse(mountRotationInRoot));
            Vector3d childRootPosition = Subtract(hostFrame.Position, Rotate(childRootRotation, mountPositionInRoot));

            Vector3d position = Add(childRootPosition, Rotate(childRootRotation, offset.Position));
            Quaterniond rotation = NormalizeRotation(Multiply(childRootRotation, offset.Rotation));
            resolved = new Transform3d(position, rotation, offset.Scale);
            if (!Finite(position) || !Finite(rotation) || !Finite(offset.Scale))
            { error = "Resolved socket transform contains a non-finite value."; return false; }
            return true;
        }

        private static Quaterniond Multiply(Quaterniond a, Quaterniond b)
            => new Quaterniond(a.W * b.X + a.X * b.W + a.Y * b.Z - a.Z * b.Y,
                a.W * b.Y - a.X * b.Z + a.Y * b.W + a.Z * b.X,
                a.W * b.Z + a.X * b.Y - a.Y * b.X + a.Z * b.W,
                a.W * b.W - a.X * b.X - a.Y * b.Y - a.Z * b.Z);

        private static Quaterniond Inverse(Quaterniond value)
        {
            Quaterniond q = NormalizeRotation(value);
            return new Quaterniond(-q.X, -q.Y, -q.Z, q.W);
        }

        private static Vector3d Rotate(Quaterniond rotation, Vector3d value)
        {
            Quaterniond q = NormalizeRotation(rotation);
            Vector3d u = new Vector3d(q.X, q.Y, q.Z);
            double dotUV = u.X * value.X + u.Y * value.Y + u.Z * value.Z;
            double dotUU = u.X * u.X + u.Y * u.Y + u.Z * u.Z;
            Vector3d cross = new Vector3d(u.Y * value.Z - u.Z * value.Y,
                u.Z * value.X - u.X * value.Z, u.X * value.Y - u.Y * value.X);
            return new Vector3d(2d * dotUV * u.X + (q.W * q.W - dotUU) * value.X + 2d * q.W * cross.X,
                2d * dotUV * u.Y + (q.W * q.W - dotUU) * value.Y + 2d * q.W * cross.Y,
                2d * dotUV * u.Z + (q.W * q.W - dotUU) * value.Z + 2d * q.W * cross.Z);
        }

        private static Vector3d Add(Vector3d a, Vector3d b) => new Vector3d(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        private static Vector3d Subtract(Vector3d a, Vector3d b) => new Vector3d(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        private static bool Finite(Vector3d value) => Finite(value.X) && Finite(value.Y) && Finite(value.Z);
        private static bool Finite(Quaterniond value) => Finite(value.X) && Finite(value.Y) && Finite(value.Z) && Finite(value.W);

        private static Dictionary<PartId, List<Part>> BuildChildren(ShipDocument document)
        {
            var children = new Dictionary<PartId, List<Part>>();
            foreach (Part part in document.Parts.Values)
            {
                if (!part.ParentId.HasValue) continue;
                if (!children.TryGetValue(part.ParentId.Value, out List<Part> list))
                {
                    list = new List<Part>();
                    children.Add(part.ParentId.Value, list);
                }
                list.Add(part);
            }
            foreach (List<Part> list in children.Values)
                list.Sort((a, b) => a.Id.CompareTo(b.Id));
            return children;
        }

        internal static Quaterniond NormalizeRotation(Quaterniond value)
        {
            // Scale first so large finite inputs cannot overflow the length calculation.
            double max = Math.Max(Math.Max(Math.Abs(value.X), Math.Abs(value.Y)),
                Math.Max(Math.Abs(value.Z), Math.Abs(value.W)));
            double x = value.X / max, y = value.Y / max, z = value.Z / max, w = value.W / max;
            double inverseLength = 1d / Math.Sqrt(x * x + y * y + z * z + w * w);
            return new Quaterniond(x * inverseLength, y * inverseLength, z * inverseLength, w * inverseLength);
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
