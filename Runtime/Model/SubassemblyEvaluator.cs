using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Ship.Model
{
    public enum SubassemblyEvaluationIssueCode
    {
        InvalidAssembly = 0,
        MissingParent = 1,
        MissingSocket = 2,
        MissingExposedSocket = 3,
        TransformInvalid = 4,
        RecursionLimit = 5,
        DocumentEvaluationFailed = 6
    }

    public sealed class SubassemblyEvaluationIssue
    {
        public SubassemblyEvaluationIssueCode Code { get; }
        public string Path { get; }
        public string Message { get; }
        public SubassemblyEvaluationIssue(SubassemblyEvaluationIssueCode code, string path, string message)
        { Code = code; Path = path ?? string.Empty; Message = message ?? string.Empty; }
        public override string ToString() => Code + " at " + Path + ": " + Message;
    }

    /// <summary>A part evaluated in the coordinate system of the complete host assembly.</summary>
    public sealed class EvaluatedSubassemblyPart
    {
        public string InstancePath { get; }
        public SubassemblyId? DefinitionId { get; }
        public EvaluatedPart Part { get; }
        public AffineTransform3d WorldTransform { get; }
        internal EvaluatedSubassemblyPart(string path, SubassemblyId? definitionId, EvaluatedPart part, AffineTransform3d world)
        { InstancePath = path; DefinitionId = definitionId; Part = part; WorldTransform = world; }
    }

    public sealed class EvaluatedSubassemblyInstance
    {
        public string InstancePath { get; }
        public SubassemblyId DefinitionId { get; }
        public SubassemblyDefinition Definition { get; }
        public EvaluatedShip Ship { get; }
        public AffineTransform3d WorldTransform { get; }
        public string ParentInstancePath { get; }
        public PartId ParentPartId { get; }
        public PartId RootPartId { get; }
        public Attachment Attachment { get; }
        internal EvaluatedSubassemblyInstance(string path, string parentInstancePath, SubassemblyInstance instance,
            SubassemblyDefinition definition, EvaluatedShip ship, AffineTransform3d world)
        {
            InstancePath = path; ParentInstancePath = parentInstancePath; DefinitionId = definition.Id;
            Definition = definition; Ship = ship; WorldTransform = world; ParentPartId = instance.ParentPartId;
            RootPartId = definition.Document.RootPartId; Attachment = instance.Attachment;
        }
    }

    public sealed class SubassemblyEvaluationResult
    {
        private readonly ReadOnlyCollection<SubassemblyEvaluationIssue> issues;
        private readonly ReadOnlyCollection<EvaluatedSubassemblyPart> parts;
        private readonly ReadOnlyCollection<EvaluatedSubassemblyInstance> instances;
        public bool Succeeded { get; }
        public IReadOnlyList<SubassemblyEvaluationIssue> Issues => issues;
        public IReadOnlyList<EvaluatedSubassemblyPart> Parts => parts;
        public IReadOnlyList<EvaluatedSubassemblyInstance> Instances => instances;
        internal SubassemblyEvaluationResult(List<EvaluatedSubassemblyPart> parts, List<EvaluatedSubassemblyInstance> instances, List<SubassemblyEvaluationIssue> issues)
        { this.parts = parts.AsReadOnly(); this.instances = instances.AsReadOnly(); this.issues = issues.AsReadOnly(); Succeeded = issues.Count == 0; }
    }

    /// <summary>
    /// Recursively evaluates reusable subassemblies. Each definition is evaluated by the existing
    /// DocumentEvaluator; this class only composes instance transforms and preserves instance paths.
    /// Socket attachment aligns the selected exposed child socket to the named host socket.
    /// </summary>
    public static class SubassemblyEvaluator
    {
        private const int MaximumDepth = 64;

        public static SubassemblyEvaluationResult Evaluate(SubassemblyAssemblyDocument assembly)
        {
            var parts = new List<EvaluatedSubassemblyPart>();
            var instances = new List<EvaluatedSubassemblyInstance>();
            var issues = new List<SubassemblyEvaluationIssue>();
            SubassemblyValidationResult validation = SubassemblyValidator.Validate(assembly);
            if (!validation.IsValid)
            {
                foreach (SubassemblyValidationIssue issue in validation.Issues)
                    issues.Add(new SubassemblyEvaluationIssue(SubassemblyEvaluationIssueCode.InvalidAssembly, issue.Path, issue.Message));
                return new SubassemblyEvaluationResult(parts, instances, issues);
            }

            DocumentEvaluationResult host = DocumentEvaluator.Evaluate(assembly.HostDocument);
            if (!host.Succeeded)
            {
                issues.Add(new SubassemblyEvaluationIssue(SubassemblyEvaluationIssueCode.DocumentEvaluationFailed, "host", host.Message));
                return new SubassemblyEvaluationResult(parts, instances, issues);
            }
            foreach (EvaluatedPart part in host.Ship.Parts)
                parts.Add(new EvaluatedSubassemblyPart("$host", null, part, part.WorldTransform));

            foreach (SubassemblyInstance instance in assembly.Instances)
            {
                if (!host.Ship.TryGetPart(instance.ParentPartId, out EvaluatedPart parent))
                {
                    issues.Add(new SubassemblyEvaluationIssue(SubassemblyEvaluationIssueCode.MissingParent, "instances." + instance.InstanceId, "Host parent part was not evaluated."));
                    continue;
                }
                SubassemblyDefinition definition;
                assembly.Library.TryGet(instance.DefinitionId, out definition);
                AffineTransform3d instanceWorld;
                string error;
                if (!TryResolveInstanceWorld(parent, instance, definition, out instanceWorld, out error))
                {
                    issues.Add(new SubassemblyEvaluationIssue(error.StartsWith("exposed:", StringComparison.Ordinal) ? SubassemblyEvaluationIssueCode.MissingExposedSocket : SubassemblyEvaluationIssueCode.MissingSocket,
                        "instances." + instance.InstanceId, error));
                    continue;
                }
                EvaluateDefinition(definition, instance, instanceWorld, instance.InstanceId, assembly.Library, 1, parts, instances, issues);
            }
            return new SubassemblyEvaluationResult(parts, instances, issues);
        }

        private static void EvaluateDefinition(SubassemblyDefinition definition, SubassemblyInstance instance,
            AffineTransform3d instanceWorld, string path, SubassemblyLibrary library, int depth,
            List<EvaluatedSubassemblyPart> outputParts, List<EvaluatedSubassemblyInstance> outputInstances,
            List<SubassemblyEvaluationIssue> issues)
        {
            if (depth > MaximumDepth)
            {
                issues.Add(new SubassemblyEvaluationIssue(SubassemblyEvaluationIssueCode.RecursionLimit, path, "Nested subassembly depth exceeds " + MaximumDepth + "."));
                return;
            }
            ShipDocument effectiveDocument = ApplyRootOverrides(definition.Document, instance.ParameterOverrides);
            DocumentEvaluationResult evaluated = DocumentEvaluator.Evaluate(effectiveDocument);
            if (!evaluated.Succeeded)
            {
                issues.Add(new SubassemblyEvaluationIssue(SubassemblyEvaluationIssueCode.DocumentEvaluationFailed, path, evaluated.Message));
                return;
            }
            outputInstances.Add(new EvaluatedSubassemblyInstance(path, ParentPath(path), instance, definition, evaluated.Ship, instanceWorld));
            foreach (EvaluatedPart part in evaluated.Ship.Parts)
            {
                AffineTransform3d world = instanceWorld.Multiply(part.WorldTransform);
                outputParts.Add(new EvaluatedSubassemblyPart(path, definition.Id, part, world));
            }

            foreach (SubassemblyInstance nested in definition.NestedInstances)
            {
                if (!evaluated.Ship.TryGetPart(nested.ParentPartId, out EvaluatedPart parent))
                {
                    issues.Add(new SubassemblyEvaluationIssue(SubassemblyEvaluationIssueCode.MissingParent, path + "/" + nested.InstanceId, "Nested parent part was not evaluated."));
                    continue;
                }
                SubassemblyDefinition child;
                library.TryGet(nested.DefinitionId, out child);
                AffineTransform3d parentWorld = instanceWorld.Multiply(parent.WorldTransform);
                if (!TryResolveInstanceWorld(parent, nested, child, out AffineTransform3d nestedWorld, out string error, parentWorld))
                {
                    issues.Add(new SubassemblyEvaluationIssue(error.StartsWith("exposed:", StringComparison.Ordinal) ? SubassemblyEvaluationIssueCode.MissingExposedSocket : SubassemblyEvaluationIssueCode.MissingSocket,
                        path + "/" + nested.InstanceId, error));
                    continue;
                }
                EvaluateDefinition(child, nested, nestedWorld, path + "/" + nested.InstanceId, library, depth + 1, outputParts, outputInstances, issues);
            }
        }

        private static bool TryResolveInstanceWorld(EvaluatedPart parent, SubassemblyInstance instance,
            SubassemblyDefinition child, out AffineTransform3d world, out string error, AffineTransform3d? parentWorldOverride = null)
        {
            world = default(AffineTransform3d); error = string.Empty;
            AffineTransform3d parentWorld = parentWorldOverride ?? parent.WorldTransform;
            AffineTransform3d localOffset = AffineTransform3d.FromLocal(instance.LocalTransform);
            if (instance.Attachment.Mode == AttachmentMode.None)
            {
                world = parentWorld.Multiply(localOffset);
                return world.IsFinite();
            }
            if (instance.Attachment.Mode != AttachmentMode.OnSocket)
            { error = "Attachment mode " + instance.Attachment.Mode + " is not supported for subassembly instances in M4.16."; return false; }
            if (string.IsNullOrEmpty(instance.Attachment.SocketName) || !parent.Source.SocketFrames.TryGetValue(instance.Attachment.SocketName, out SocketFrame3d hostFrame))
            { error = "Host part does not provide socket frame '" + instance.Attachment.SocketName + "'."; return false; }
            if (string.IsNullOrEmpty(instance.PublicSocketName) || !child.ExposedSockets.TryGetValue(instance.PublicSocketName, out ExposedSubassemblySocket exposed))
            { error = "exposed: Child definition does not expose requested public socket '" + instance.PublicSocketName + "'."; return false; }
            if (!parent.Source.SocketMountSpecs.TryGetValue(instance.Attachment.SocketName, out SocketMountSpec hostSpec) ||
                hostSpec.SlotType != exposed.MountSpec.SlotType ||
                !string.Equals(hostSpec.CompatibilityKey, exposed.MountSpec.CompatibilityKey, StringComparison.Ordinal))
            { error = "Host and exposed child socket have incompatible typed mount contracts."; return false; }
            string childRootSchema = child.Document.Parts[child.Document.RootPartId].Params.SchemaId;
            if ((exposed.MountSpec.AllowedPartSchemaIds.Count > 0 && !exposed.MountSpec.AllowedPartSchemaIds.Contains(childRootSchema)) ||
                (hostSpec.AllowedPartSchemaIds.Count > 0 && !hostSpec.AllowedPartSchemaIds.Contains(childRootSchema)))
            { error = "Child root schema is not allowed by the host or exposed socket contract."; return false; }
            double sx = instance.LocalTransform.Scale.X, sy = instance.LocalTransform.Scale.Y, sz = instance.LocalTransform.Scale.Z;
            double minimumScale = Math.Max(exposed.MountSpec.MinimumUniformScale, hostSpec.MinimumUniformScale);
            double maximumScale = Math.Min(exposed.MountSpec.MaximumUniformScale, hostSpec.MaximumUniformScale);
            if (Math.Abs(sx - sy) > 1e-6 || Math.Abs(sx - sz) > 1e-6 || sx < minimumScale || sx > maximumScale)
            { error = "Host/exposed socket uniform scale constraints are not satisfied."; return false; }
            if (!child.Document.TryGetPart(exposed.PartId, out Part exposedPart) || !exposedPart.SocketFrames.TryGetValue(exposed.InternalSocketName, out SocketFrame3d childFrame))
            { error = "exposed: Public socket does not resolve to an internal socket frame."; return false; }
            DocumentEvaluationResult childEval = DocumentEvaluator.Evaluate(ApplyRootOverrides(child.Document, instance.ParameterOverrides));
            if (!childEval.Succeeded || !childEval.Ship.TryGetPart(exposed.PartId, out EvaluatedPart evaluatedSocketPart))
            { error = "exposed: Could not evaluate the child public socket frame."; return false; }

            AffineTransform3d hostSocket = parentWorld.Multiply(FrameTransform(hostFrame));
            AffineTransform3d childSocket = evaluatedSocketPart.WorldTransform.Multiply(FrameTransform(childFrame)).Multiply(localOffset);
            AffineTransform3d halfTurn = AffineTransform3d.FromLocal(new Transform3d(new Vector3d(0, 0, 0), new Quaterniond(0, 1, 0, 0), new Vector3d(1, 1, 1)));
            if (!TryInverse(childSocket, out AffineTransform3d inverse)) { error = "exposed: Child public socket transform is singular."; return false; }
            world = hostSocket.Multiply(halfTurn).Multiply(inverse);
            if (!world.IsFinite()) { error = "Resolved socket transform is not finite."; return false; }
            return true;
        }


        private static string ParentPath(string path)
        {
            int separator = path == null ? -1 : path.LastIndexOf('/');
            return separator < 0 ? "$host" : path.Substring(0, separator);
        }

        private static ShipDocument ApplyRootOverrides(ShipDocument source, ParamBlock overrides)
        {
            if (overrides == null) return source;
            if (!source.TryGetPart(source.RootPartId, out Part root) ||
                !string.Equals(root.Params.SchemaId, overrides.SchemaId, StringComparison.Ordinal))
                return source;
            var values = new Dictionary<string, ParamValue>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, ParamValue> pair in root.Params.Values) values[pair.Key] = pair.Value;
            foreach (KeyValuePair<string, ParamValue> pair in overrides.Values) values[pair.Key] = pair.Value;
            var extensions = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, byte[]> pair in root.Params.Extensions) extensions[pair.Key] = pair.Value;
            var merged = new ParamBlock(root.Params.SchemaId, values, extensions);
            var replacement = new Part(root.Id, root.Kind, root.ParentId, root.Attachment, root.LocalTransform,
                merged, root.Origin, root.Locked, root.SymmetryGroup, root.SymmetryRole, root.Tags,
                root.Functional, root.SchemaVersion, root.UserLabel, root.RootMountFrame,
                root.SocketFrames, root.RootMountSpec, root.SocketMountSpecs, root.ModuleVariantId);
            var parts = new List<Part>(source.Parts.Count);
            foreach (Part part in source.Parts.Values) parts.Add(part.Id == root.Id ? replacement : part);
            return new ShipDocument(source.Version, source.Seed, source.Archetype, source.Palette,
                source.RootPartId, parts, source.SymmetryGroups, source.GeneratorSettings, source.Revision, source.SkeletonGraph);
        }

        private static AffineTransform3d FrameTransform(SocketFrame3d frame)
            => AffineTransform3d.FromLocal(new Transform3d(frame.Position, frame.Rotation, new Vector3d(1, 1, 1)));

        private static bool TryInverse(AffineTransform3d a, out AffineTransform3d inverse)
        {
            double c00 = a.M11 * a.M22 - a.M12 * a.M21;
            double c01 = a.M02 * a.M21 - a.M01 * a.M22;
            double c02 = a.M01 * a.M12 - a.M02 * a.M11;
            double c10 = a.M12 * a.M20 - a.M10 * a.M22;
            double c11 = a.M00 * a.M22 - a.M02 * a.M20;
            double c12 = a.M02 * a.M10 - a.M00 * a.M12;
            double c20 = a.M10 * a.M21 - a.M11 * a.M20;
            double c21 = a.M01 * a.M20 - a.M00 * a.M21;
            double c22 = a.M00 * a.M11 - a.M01 * a.M10;
            double determinant = a.M00 * c00 + a.M01 * c10 + a.M02 * c20;
            if (double.IsNaN(determinant) || double.IsInfinity(determinant) || Math.Abs(determinant) < 1e-15)
            { inverse = default(AffineTransform3d); return false; }
            double d = 1d / determinant;
            double m00 = c00 * d, m01 = c01 * d, m02 = c02 * d;
            double m10 = c10 * d, m11 = c11 * d, m12 = c12 * d;
            double m20 = c20 * d, m21 = c21 * d, m22 = c22 * d;
            Vector3d t = new Vector3d(-(m00 * a.Translation.X + m01 * a.Translation.Y + m02 * a.Translation.Z),
                -(m10 * a.Translation.X + m11 * a.Translation.Y + m12 * a.Translation.Z),
                -(m20 * a.Translation.X + m21 * a.Translation.Y + m22 * a.Translation.Z));
            inverse = new AffineTransform3d(m00, m01, m02, m10, m11, m12, m20, m21, m22, t);
            return inverse.IsFinite();
        }
    }
}
