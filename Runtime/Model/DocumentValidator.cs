using System;
using System.Collections.Generic;
using System.Globalization;

namespace Ship.Model
{
    public enum DocumentIssueSeverity { Warning = 0, Error = 1 }

    public enum DocumentIssueCode
    {
        InvalidVersion, InvalidRoot, MissingRoot, RootHasParent, RootKind,
        MissingParent, ParentCycle, InvalidPartKind, InvalidTransform, NegativeScale,
        InvalidAttachment, AttachmentRange, MissingFaceTag, UnknownFaceTag,
        MissingSocket, UnknownSocket, InvalidFunctionalData, InvalidPalette,
        MissingSymmetryGroup, UnknownSymmetryPart, SymmetryMembershipMismatch,
        InvalidSymmetryGroup, InvalidSchema, InvalidParameters, UnsupportedPartSchema, InvalidSocketMountSpec,
        // Socket-frame validation issue codes. Appended to preserve existing enum numeric values.
        MissingSocketFrame, MissingRootMountFrame, InvalidSocketFrame, SocketAlreadyOccupied,
        SkeletonGraphInvalid
    }

    public sealed class DocumentIssue
    {
        public DocumentIssueSeverity Severity { get; }
        public DocumentIssueCode Code { get; }
        public string Path { get; }
        public string Message { get; }
        public DocumentIssue(DocumentIssueSeverity severity, DocumentIssueCode code, string path, string message)
        { Severity = severity; Code = code; Path = path ?? string.Empty; Message = message ?? string.Empty; }
        public override string ToString() => Severity + " " + Code + " at " + Path + ": " + Message;
    }

    public sealed class DocumentValidationResult
    {
        private readonly List<DocumentIssue> issues;
        public IReadOnlyList<DocumentIssue> Issues => issues.AsReadOnly();
        public bool IsValid
        {
            get { for (int i = 0; i < issues.Count; i++) if (issues[i].Severity == DocumentIssueSeverity.Error) return false; return true; }
        }
        internal DocumentValidationResult(List<DocumentIssue> issues) { this.issues = issues; }
        public string ToSummary()
        {
            int errors = 0, warnings = 0;
            foreach (DocumentIssue issue in issues) if (issue.Severity == DocumentIssueSeverity.Error) errors++; else warnings++;
            return "Document validation: " + (IsValid ? "valid" : "invalid") + "; errors=" + errors + "; warnings=" + warnings + ".";
        }
    }

    /// <summary>Pure validation of ShipDocument invariants. Does not mutate, normalize, clamp or repair the document.</summary>
    public static class DocumentValidator
    {
        public static DocumentValidationResult Validate(ShipDocument document)
        {
            var issues = new List<DocumentIssue>();
            if (document == null)
            {
                Add(issues, DocumentIssueCode.InvalidRoot, "document", "Document is null.");
                return new DocumentValidationResult(issues);
            }

            if (document.Version < 1) Add(issues, DocumentIssueCode.InvalidVersion, "version", "Version must be positive.");
            if (!document.RootPartId.IsValid) Add(issues, DocumentIssueCode.InvalidRoot, "rootPartId", "Root PartId is invalid.");
            Part root;
            if (!document.TryGetPart(document.RootPartId, out root))
                Add(issues, DocumentIssueCode.MissingRoot, "rootPartId", "Root part does not exist in Parts.");
            else
            {
                if (root.ParentId.HasValue) Add(issues, DocumentIssueCode.RootHasParent, PartPath(root.Id) + ".parentId", "Root part cannot have a parent.");
                if (root.Kind != PartKind.Hull) Add(issues, DocumentIssueCode.RootKind, PartPath(root.Id) + ".kind", "Root part must be Hull.");
            }

            if (document.SkeletonGraph != null)
            {
                if (!document.TryGetPart(document.RootPartId, out Part skeletonRoot) ||
                    skeletonRoot.Params.SchemaId != "hull.skeleton-root.v1")
                    Add(issues, DocumentIssueCode.UnsupportedPartSchema, "skeletonGraph",
                        "A document with SkeletonGraph must use the dedicated hull.skeleton-root.v1 root part; generic hull/catalog geometry is not a fallback.");
                if (document.Parts.Count != 1)
                    Add(issues, DocumentIssueCode.UnsupportedPartSchema, "skeletonGraph",
                        "The current SkeletonGraph whole-ship document must contain exactly one Hull root; child structures belong to the graph.");
                SkeletonGraphValidationResult graphValidation = SkeletonGraphValidator.Validate(document.SkeletonGraph);
                for (int graphIssue = 0; graphIssue < graphValidation.Issues.Count; graphIssue++)
                    Add(issues, DocumentIssueCode.SkeletonGraphInvalid,
                        "skeletonGraph." + graphValidation.Issues[graphIssue].Path,
                        graphValidation.Issues[graphIssue].Message);
            }
            ValidatePalette(document.Palette, issues);
            ValidateSymmetryGroups(document, issues);

            foreach (KeyValuePair<PartId, Part> pair in document.Parts)
            {
                Part part = pair.Value;
                string path = PartPath(pair.Key);
                if (part == null) { Add(issues, DocumentIssueCode.InvalidPartKind, path, "Part entry is null."); continue; }
                if (!Enum.IsDefined(typeof(PartKind), part.Kind)) Add(issues, DocumentIssueCode.InvalidPartKind, path + ".kind", "Unknown PartKind value.");
                if (!Enum.IsDefined(typeof(PartOrigin), part.Origin)) Add(issues, DocumentIssueCode.InvalidPartKind, path + ".origin", "Unknown PartOrigin value.");
                if (!Enum.IsDefined(typeof(SymmetryRole), part.SymmetryRole)) Add(issues, DocumentIssueCode.InvalidPartKind, path + ".symmetryRole", "Unknown SymmetryRole value.");
                ValidateTransform(part, path, issues);
                ValidateFunctional(part, path, issues);
                ValidateParent(document, part, path, issues);
                ValidateAttachment(document, part, path, issues);
                ValidateSocketFrames(part, path, issues);
                ValidatePartSchema(document, part, path, issues);
                ValidateSymmetryMembership(document, part, path, issues);
            }

            ValidateSocketOccupancy(document, issues);
            ValidateAcyclicParents(document, issues);
            return new DocumentValidationResult(issues);
        }

        private static void ValidateParent(ShipDocument document, Part part, string path, List<DocumentIssue> issues)
        {
            if (part.Id.Equals(document.RootPartId)) return;
            if (!part.ParentId.HasValue)
            { Add(issues, DocumentIssueCode.MissingParent, path + ".parentId", "Non-root part must reference a parent."); return; }
            if (!document.Parts.ContainsKey(part.ParentId.Value))
                Add(issues, DocumentIssueCode.MissingParent, path + ".parentId", "Parent " + part.ParentId.Value + " does not exist.");
        }

        private static void ValidateAttachment(ShipDocument document, Part part, string path, List<DocumentIssue> issues)
        {
            Attachment a = part.Attachment;
            if (!Enum.IsDefined(typeof(AttachmentMode), a.Mode) || !Enum.IsDefined(typeof(Alignment), a.Alignment))
            { Add(issues, DocumentIssueCode.InvalidAttachment, path + ".attachment", "Unknown attachment mode or alignment."); return; }
            if (!Finite(a.T) || !Finite(a.AngleRad) || !Finite(a.RadialOffset) || !Finite(a.U) || !Finite(a.V) || !Finite(a.NormalOffset))
            { Add(issues, DocumentIssueCode.InvalidAttachment, path + ".attachment", "Attachment contains NaN or Infinity."); return; }
            if (a.Mode == AttachmentMode.None)
            {
                if (part.ParentId.HasValue) Add(issues, DocumentIssueCode.InvalidAttachment, path + ".attachment", "Only the root may use AttachmentMode.None.");
                return;
            }
            if (!part.ParentId.HasValue || !document.TryGetPart(part.ParentId.Value, out Part parent))
            { Add(issues, DocumentIssueCode.InvalidAttachment, path + ".attachment", "Attachment requires an existing parent."); return; }
            if (a.Mode == AttachmentMode.OnSpine)
            {
                if (parent.Kind != PartKind.Hull) Add(issues, DocumentIssueCode.InvalidAttachment, path + ".attachment", "OnSpine requires a Hull parent.");
                if (a.T < 0 || a.T > 1) Add(issues, DocumentIssueCode.AttachmentRange, path + ".attachment.t", "Spine parameter t must be in [0,1].");
            }
            else if (a.Mode == AttachmentMode.OnSurface)
            {
                if (string.IsNullOrWhiteSpace(a.FaceTag)) Add(issues, DocumentIssueCode.MissingFaceTag, path + ".attachment.faceTag", "OnSurface requires a semantic face tag.");
                else ValidateDeclaredName(parent, a.FaceTag, false, path + ".attachment.faceTag", issues);
                if (a.U < 0 || a.U > 1 || a.V < 0 || a.V > 1) Add(issues, DocumentIssueCode.AttachmentRange, path + ".attachment", "Surface coordinates u and v must be in [0,1].");
            }
            else if (a.Mode == AttachmentMode.OnSocket)
            {
                if (string.IsNullOrWhiteSpace(a.SocketName)) Add(issues, DocumentIssueCode.MissingSocket, path + ".attachment.socketName", "OnSocket requires a socket name.");
                else
                {
                    ValidateDeclaredName(parent, a.SocketName, true, path + ".attachment.socketName", issues);
                    if (!parent.SocketFrames.ContainsKey(a.SocketName))
                        Add(issues, DocumentIssueCode.MissingSocketFrame, path + ".attachment.socketName",
                            "Parent declares socket '" + a.SocketName + "' but does not provide its authored frame.");
                    if (!part.RootMountFrame.HasValue)
                        Add(issues, DocumentIssueCode.MissingRootMountFrame, path + ".rootMountFrame",
                            "A socket-attached part must provide its child-side root mount frame.");
                }
            }
        }

        private static void ValidateSocketFrames(Part part, string path, List<DocumentIssue> issues)
        {
            if (part.RootMountFrame.HasValue && !ValidFrame(part.RootMountFrame.Value))
                Add(issues, DocumentIssueCode.InvalidSocketFrame, path + ".rootMountFrame",
                    "Root mount frame must contain finite position and a non-zero finite rotation.");
            if (part.RootMountSpec != null)
            {
                if (!part.RootMountFrame.HasValue)
                    Add(issues, DocumentIssueCode.InvalidSocketMountSpec, path + ".rootMountSpec", "RootMountSpec requires RootMountFrame.");
                ValidateMountSpec(part.RootMountSpec, path + ".rootMountSpec", issues);
            }

            ParamSchema schema = ParamSchemaRegistry.Find(part.Params.SchemaId);
            foreach (KeyValuePair<string, SocketMountSpec> specPair in part.SocketMountSpecs)
            {
                if (!part.SocketFrames.ContainsKey(specPair.Key))
                    Add(issues, DocumentIssueCode.InvalidSocketMountSpec, path + ".socketMountSpecs." + specPair.Key, "Mount spec has no matching socket frame.");
                ValidateMountSpec(specPair.Value, path + ".socketMountSpecs." + specPair.Key, issues);
            }
            foreach (KeyValuePair<string, SocketFrame3d> pair in part.SocketFrames)
            {
                if (schema == null || !ContainsName(schema.DeclaredSockets, pair.Key))
                    Add(issues, DocumentIssueCode.UnknownSocket, path + ".socketFrames." + pair.Key,
                        "Socket frame name is not declared by the part schema.");
                if (!ValidFrame(pair.Value))
                    Add(issues, DocumentIssueCode.InvalidSocketFrame, path + ".socketFrames." + pair.Key,
                        "Socket frame must contain finite position and a non-zero finite rotation.");
            }
        }

        private static void ValidateSocketOccupancy(ShipDocument document, List<DocumentIssue> issues)
        {
            var occupied = new HashSet<string>(StringComparer.Ordinal);
            foreach (Part part in document.Parts.Values)
            {
                if (part.Attachment.Mode != AttachmentMode.OnSocket || !part.ParentId.HasValue ||
                    string.IsNullOrWhiteSpace(part.Attachment.SocketName)) continue;
                string key = part.ParentId.Value + "/" + part.Attachment.SocketName;
                if (!occupied.Add(key))
                    Add(issues, DocumentIssueCode.SocketAlreadyOccupied, PartPath(part.Id) + ".attachment.socketName",
                        "Socket '" + part.Attachment.SocketName + "' on parent " + part.ParentId.Value + " is already occupied.");
            }
        }

        private static bool ContainsName(IReadOnlyList<string> names, string name)
        {
            for (int i = 0; i < names.Count; i++)
                if (string.Equals(names[i], name, StringComparison.Ordinal)) return true;
            return false;
        }

        private static void ValidateMountSpec(SocketMountSpec spec, string path, List<DocumentIssue> issues)
        {
            if (spec == null || !Enum.IsDefined(typeof(SocketSlotType), spec.SlotType) || string.IsNullOrWhiteSpace(spec.CompatibilityKey))
            {
                Add(issues, DocumentIssueCode.InvalidSocketMountSpec, path, "SlotType and CompatibilityKey must be non-empty.");
                return;
            }
            if (!Finite(spec.MinimumUniformScale) || !Finite(spec.MaximumUniformScale) ||
                spec.MinimumUniformScale <= 0d || spec.MaximumUniformScale < spec.MinimumUniformScale)
                Add(issues, DocumentIssueCode.InvalidSocketMountSpec, path, "Scale limits must be finite, positive and ordered.");
        }

        private static bool ValidFrame(SocketFrame3d frame)
        {
            Quaterniond q = frame.Rotation;
            double qLength = q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W;
            return FiniteVector(frame.Position) && Finite(q.X) && Finite(q.Y) && Finite(q.Z) && Finite(q.W) && qLength > 1e-24;
        }

        private static void ValidateDeclaredName(Part parent, string name, bool socket, string path, List<DocumentIssue> issues)
        {
            ParamSchema schema = ParamSchemaRegistry.Find(parent.Params.SchemaId);
            if (schema == null) { Add(issues, DocumentIssueCode.InvalidSchema, path, "Parent schema '" + parent.Params.SchemaId + "' is not registered; semantic attachment cannot be verified."); return; }
            IReadOnlyList<string> names = socket ? schema.DeclaredSockets : schema.DeclaredFaceTags;
            for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], name, StringComparison.Ordinal)) return;
            Add(issues, socket ? DocumentIssueCode.UnknownSocket : DocumentIssueCode.UnknownFaceTag, path,
                "'" + name + "' is not declared by parent schema '" + schema.SchemaId + "'.");
        }

        private static void ValidatePartSchema(ShipDocument document, Part part, string path, List<DocumentIssue> issues)
        {
            if (!string.IsNullOrEmpty(part.ModuleVariantId))
            {
                if (part.Kind != PartKind.Module)
                    Add(issues, DocumentIssueCode.UnsupportedPartSchema, path + ".moduleVariantId", "Only Module parts may declare a module variant.");
                ModuleVariantDefinition variant = ModuleVariantRegistry.Find(part.ModuleVariantId);
                if (variant == null)
                    Add(issues, DocumentIssueCode.InvalidSchema, path + ".moduleVariantId", "Unknown module variant '" + part.ModuleVariantId + "'.");
                else if (!string.Equals(variant.SchemaId, part.Params.SchemaId, StringComparison.Ordinal))
                    Add(issues, DocumentIssueCode.UnsupportedPartSchema, path + ".moduleVariantId", "Module variant schema '" + variant.SchemaId + "' does not match part schema '" + part.Params.SchemaId + "'.");
            }
            ParamSchema schema = ParamSchemaRegistry.Find(part.Params.SchemaId);
            if (schema == null)
            {
                Add(issues, DocumentIssueCode.InvalidSchema, path + ".params.schemaId", "Unknown schema '" + part.Params.SchemaId + "'.");
                return;
            }
            bool isRootParametricHull = part.Id.Equals(document.RootPartId) &&
                part.Kind == PartKind.Hull && part.Params.SchemaId == "module.parametric-part.v1" &&
                part.Params.TryGetValue("moduleId", out ParamValue rootModuleId) &&
                rootModuleId.Kind == ParamValueKind.String && !string.IsNullOrWhiteSpace(rootModuleId.AsString());
            bool isRootSkeletonHull = part.Id.Equals(document.RootPartId) && part.Kind == PartKind.Hull &&
                part.Params.SchemaId == "hull.skeleton-root.v1" && document.SkeletonGraph != null;
            bool kindMatches = (part.Kind == PartKind.Hull && (schema.SchemaId == "hull.v1" || isRootParametricHull || isRootSkeletonHull)) ||
                (part.Kind == PartKind.Module && (schema.SchemaId == "module.nacelle.v1" || schema.SchemaId == "module.parametric-part.v1")) ||
                (part.Kind == PartKind.DetailOp && schema.SchemaId == "detail.inset.v1") ||
                (part.Kind == PartKind.Paint && schema.SchemaId == "paint.v1");
            if (!kindMatches) Add(issues, DocumentIssueCode.UnsupportedPartSchema, path + ".params.schemaId", "Schema '" + schema.SchemaId + "' is not compatible with part kind '" + part.Kind + "'.");
            ParamBlock parametersToValidate = part.Params;
            if (!string.IsNullOrEmpty(part.ModuleVariantId))
            {
                ModuleVariantDefinition variant = ModuleVariantRegistry.Find(part.ModuleVariantId);
                if (variant != null && string.Equals(variant.SchemaId, part.Params.SchemaId, StringComparison.Ordinal))
                {
                    try { parametersToValidate = variant.ApplyTo(part.Params); }
                    catch (ArgumentException exception)
                    { Add(issues, DocumentIssueCode.InvalidParameters, path + ".params", exception.Message); }
                }
            }
            ParamBlockValidationResult validation = ParamBlockValidator.Validate(parametersToValidate);
            foreach (ParamValidationIssue issue in validation.Issues)
                Add(issues, DocumentIssueCode.InvalidParameters, path + ".params." + issue.ParameterName, issue.Message);
        }

        private static void ValidateTransform(Part part, string path, List<DocumentIssue> issues)
        {
            Transform3d t = part.LocalTransform;
            if (!Finite(t.Position.X) || !Finite(t.Position.Y) || !Finite(t.Position.Z) ||
                !Finite(t.Rotation.X) || !Finite(t.Rotation.Y) || !Finite(t.Rotation.Z) || !Finite(t.Rotation.W) ||
                !Finite(t.Scale.X) || !Finite(t.Scale.Y) || !Finite(t.Scale.Z))
            { Add(issues, DocumentIssueCode.InvalidTransform, path + ".localTransform", "Transform contains NaN or Infinity."); return; }
            if (t.Scale.X <= 0 || t.Scale.Y <= 0 || t.Scale.Z <= 0)
                Add(issues, DocumentIssueCode.NegativeScale, path + ".localTransform.scale", "Scale components must be strictly positive; mirrored geometry must use symmetry, not negative scale.");
            double q = t.Rotation.X * t.Rotation.X + t.Rotation.Y * t.Rotation.Y + t.Rotation.Z * t.Rotation.Z + t.Rotation.W * t.Rotation.W;
            if (q <= 1e-24) Add(issues, DocumentIssueCode.InvalidTransform, path + ".localTransform.rotation", "Rotation quaternion must have non-zero length.");
        }

        private static void ValidateFunctional(Part part, string path, List<DocumentIssue> issues)
        {
            FunctionalData f = part.Functional;
            if (f == null) return;
            if (!Finite(f.Mass) || !Finite(f.Thrust) || !Finite(f.Energy) || !Finite(f.HitPoints) ||
                f.Mass < 0 || f.Thrust < 0 || f.Energy < 0 || f.HitPoints < 0)
                Add(issues, DocumentIssueCode.InvalidFunctionalData, path + ".functional", "Functional values must be finite and non-negative.");
        }

        private static void ValidatePalette(Palette palette, List<DocumentIssue> issues)
        {
            if (palette == null) { Add(issues, DocumentIssueCode.InvalidPalette, "palette", "Palette cannot be null."); return; }
            foreach (KeyValuePair<string, ColorRgba> pair in palette.Zones)
            {
                ColorRgba c = pair.Value;
                if (!Unit(c.R) || !Unit(c.G) || !Unit(c.B) || !Unit(c.A))
                    Add(issues, DocumentIssueCode.InvalidPalette, "palette." + pair.Key, "RGBA channels must be finite and in [0,1].");
            }
        }

        private static void ValidateSymmetryGroups(ShipDocument document, List<DocumentIssue> issues)
        {
            var groupIds = new HashSet<SymmetryGroupId>();
            foreach (SymmetryGroup group in document.SymmetryGroups)
            {
                if (group.Id.Hi == 0UL && group.Id.Lo == 0UL)
                    Add(issues, DocumentIssueCode.InvalidSymmetryGroup, "symmetryGroups." + group.Id, "Symmetry group ID cannot be zero.");
                if (!groupIds.Add(group.Id)) Add(issues, DocumentIssueCode.InvalidSymmetryGroup, "symmetryGroups." + group.Id, "Duplicate symmetry group ID.");
                if (!Enum.IsDefined(typeof(SymmetryKind), group.Kind)) Add(issues, DocumentIssueCode.InvalidSymmetryGroup, "symmetryGroups." + group.Id, "Unknown symmetry kind.");
                if (group.SourcePartIds.Count == 0) Add(issues, DocumentIssueCode.InvalidSymmetryGroup, "symmetryGroups." + group.Id, "Symmetry group must contain at least one source part.");
                if (group.Kind == SymmetryKind.Mirror && (!FiniteVector(group.MirrorNormal) || LengthSquared(group.MirrorNormal) <= 1e-24))
                    Add(issues, DocumentIssueCode.InvalidSymmetryGroup, "symmetryGroups." + group.Id + ".mirrorNormal", "Mirror normal must be finite and non-zero.");
                if (group.Kind == SymmetryKind.Radial && (!FiniteVector(group.Axis) || LengthSquared(group.Axis) <= 1e-24 || group.Count < 2))
                    Add(issues, DocumentIssueCode.InvalidSymmetryGroup, "symmetryGroups." + group.Id, "Radial symmetry requires a finite non-zero axis and count >= 2.");
                foreach (PartId id in group.SourcePartIds)
                {
                    if (!document.TryGetPart(id, out Part member)) Add(issues, DocumentIssueCode.UnknownSymmetryPart, "symmetryGroups." + group.Id, "Source part " + id + " does not exist.");
                    else if (!member.SymmetryGroup.HasValue || member.SymmetryGroup.Value != group.Id || member.SymmetryRole != SymmetryRole.Source)
                        Add(issues, DocumentIssueCode.SymmetryMembershipMismatch, PartPath(id) + ".symmetryGroup", "Group source membership does not match the Part declaration.");
                }
            }
        }

        private static void ValidateSymmetryMembership(ShipDocument document, Part part, string path, List<DocumentIssue> issues)
        {
            if (!part.SymmetryGroup.HasValue)
            {
                if (part.SymmetryRole != SymmetryRole.Source) Add(issues, DocumentIssueCode.MissingSymmetryGroup, path + ".symmetryGroup", "Virtual symmetry role requires a group ID.");
                return;
            }
            bool found = false;
            foreach (SymmetryGroup group in document.SymmetryGroups) if (group.Id == part.SymmetryGroup.Value) { found = true; break; }
            if (!found) Add(issues, DocumentIssueCode.MissingSymmetryGroup, path + ".symmetryGroup", "Referenced symmetry group does not exist.");
            if (part.SymmetryRole == SymmetryRole.Source && found)
            {
                bool listed = false;
                foreach (SymmetryGroup group in document.SymmetryGroups)
                    if (group.Id == part.SymmetryGroup.Value)
                        foreach (PartId id in group.SourcePartIds) if (id == part.Id) listed = true;
                if (!listed) Add(issues, DocumentIssueCode.SymmetryMembershipMismatch, path + ".symmetryGroup", "Source part is not listed by its symmetry group.");
            }
        }

        private static void ValidateAcyclicParents(ShipDocument document, List<DocumentIssue> issues)
        {
            // Parent links form a directed graph with at most one outgoing edge per node.
            // Use an iterative walk so a malicious/deep document cannot exhaust the call stack.
            var state = new Dictionary<PartId, byte>(); // 1 = visiting, 2 = complete
            foreach (PartId start in document.Parts.Keys)
            {
                byte startState;
                if (state.TryGetValue(start, out startState) && startState == 2) continue;

                var path = new List<PartId>();
                PartId cursor = start;
                while (true)
                {
                    byte currentState;
                    if (state.TryGetValue(cursor, out currentState))
                    {
                        if (currentState == 1)
                            Add(issues, DocumentIssueCode.ParentCycle, PartPath(cursor) + ".parentId", "Parent graph contains a cycle.");
                        break;
                    }

                    state[cursor] = 1;
                    path.Add(cursor);
                    Part part;
                    if (!document.TryGetPart(cursor, out part) || part == null || !part.ParentId.HasValue ||
                        !document.Parts.ContainsKey(part.ParentId.Value))
                        break;
                    cursor = part.ParentId.Value;
                }

                for (int i = 0; i < path.Count; i++) state[path[i]] = 2;
            }
        }

        private static void Add(List<DocumentIssue> issues, DocumentIssueCode code, string path, string message)
            => issues.Add(new DocumentIssue(DocumentIssueSeverity.Error, code, path, message));
        private static string PartPath(PartId id) => "parts[" + id + "]";
        private static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);
        private static bool Unit(double x) => Finite(x) && x >= 0 && x <= 1;
        private static bool FiniteVector(Vector3d v) => Finite(v.X) && Finite(v.Y) && Finite(v.Z);
        private static double LengthSquared(Vector3d v) => v.X * v.X + v.Y * v.Y + v.Z * v.Z;
    }
}
