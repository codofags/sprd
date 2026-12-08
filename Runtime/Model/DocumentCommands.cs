using System;
using System.Collections.Generic;

namespace Ship.Model
{
    public enum DocumentCommandErrorCode
    {
        None = 0, NullDocument, RevisionConflict, EmptyChangeSet, DuplicatePart, MissingPart,
        LockedPart, RootCannotBeRemoved, PartHasChildren, InvalidCommand, ValidationFailed
    }

    public sealed class DocumentCommandError
    {
        public DocumentCommandErrorCode Code { get; }
        public string Message { get; }
        public DocumentCommandError(DocumentCommandErrorCode code, string message)
        { Code = code; Message = message ?? string.Empty; }
        public override string ToString() => Code + ": " + Message;
    }

    public sealed class DocumentCommandResult
    {
        public bool Succeeded { get; }
        public ShipDocument Document { get; }
        public DocumentCommandError Error { get; }
        public DocumentValidationResult Validation { get; }
        private DocumentCommandResult(bool succeeded, ShipDocument document, DocumentCommandError error, DocumentValidationResult validation)
        { Succeeded = succeeded; Document = document; Error = error; Validation = validation; }
        internal static DocumentCommandResult Success(ShipDocument document) => new DocumentCommandResult(true, document, null, null);
        internal static DocumentCommandResult Failure(DocumentCommandError error, DocumentValidationResult validation = null) => new DocumentCommandResult(false, null, error, validation);
    }

    /// <summary>Atomic, revision-guarded set of authoring operations.</summary>
    public sealed class ChangeSet
    {
        private readonly List<IDocumentCommand> commands = new List<IDocumentCommand>();
        private Palette replacementPalette;
        private bool hasPaletteReplacement;
        public long ExpectedRevision { get; }
        public int Count => commands.Count + (hasPaletteReplacement ? 1 : 0);
        public ChangeSet(long expectedRevision)
        { if (expectedRevision < 0) throw new ArgumentOutOfRangeException(nameof(expectedRevision)); ExpectedRevision = expectedRevision; }
        public ChangeSet AddPart(Part part) { commands.Add(new AddPartCommand(part)); return this; }
        public ChangeSet RemovePart(PartId id) { commands.Add(new RemovePartCommand(id)); return this; }
        public ChangeSet SetParameter(PartId id, string name, ParamValue value) { commands.Add(new SetParameterCommand(id, name, value)); return this; }
        public ChangeSet SetTransform(PartId id, Transform3d transform) { commands.Add(new SetTransformCommand(id, transform)); return this; }
        public ChangeSet SetAttachment(PartId id, PartId? parentId, Attachment attachment) { commands.Add(new SetAttachmentCommand(id, parentId, attachment)); return this; }
        public ChangeSet SetSocketFrame(PartId id, string socketName, SocketFrame3d frame) { commands.Add(new SetSocketFrameCommand(id, socketName, frame)); return this; }
        public ChangeSet SetSocketMountSpec(PartId id, string socketName, SocketMountSpec spec) { commands.Add(new SetSocketMountSpecCommand(id, socketName, spec)); return this; }
        public ChangeSet AddSymmetryGroup(SymmetryGroup group) { commands.Add(new AddSymmetryGroupCommand(group)); return this; }
        public ChangeSet RemoveSymmetryGroup(SymmetryGroupId id) { commands.Add(new RemoveSymmetryGroupCommand(id)); return this; }
        public ChangeSet SetSymmetryMembership(PartId id, SymmetryGroupId? groupId, SymmetryRole role = SymmetryRole.Source)
        { commands.Add(new SetSymmetryMembershipCommand(id, groupId, role)); return this; }
        public ChangeSet SetPalette(Palette palette)
        { replacementPalette = palette ?? throw new ArgumentNullException(nameof(palette)); hasPaletteReplacement = true; return this; }

        public DocumentCommandResult Apply(ShipDocument source)
        {
            if (source == null) return Fail(DocumentCommandErrorCode.NullDocument, "Source document is null.");
            if (source.Revision != ExpectedRevision) return Fail(DocumentCommandErrorCode.RevisionConflict,
                "Expected revision " + ExpectedRevision + " but document is at revision " + source.Revision + ".");
            if (Count == 0) return Fail(DocumentCommandErrorCode.EmptyChangeSet, "ChangeSet contains no commands.");

            var parts = new SortedDictionary<PartId, Part>();
            foreach (KeyValuePair<PartId, Part> pair in source.Parts) parts.Add(pair.Key, pair.Value);
            var groups = new SortedDictionary<SymmetryGroupId, SymmetryGroup>();
            foreach (SymmetryGroup group in source.SymmetryGroups) groups.Add(group.Id, group);

            for (int i = 0; i < commands.Count; i++)
            {
                DocumentCommandError error = commands[i].Apply(source.RootPartId, parts, groups);
                if (error != null) return DocumentCommandResult.Failure(error);
            }

            ShipDocument candidate;
            try
            {
                candidate = new ShipDocument(source.Version, source.Seed, source.Archetype,
                    hasPaletteReplacement ? replacementPalette : source.Palette,
                    source.RootPartId, parts.Values, groups.Values, source.GeneratorSettings, checked(source.Revision + 1), source.SkeletonGraph);
            }
            catch (Exception ex)
            {
                return Fail(DocumentCommandErrorCode.InvalidCommand, "Could not construct candidate document: " + ex.Message);
            }

            DocumentValidationResult validation = DocumentValidator.Validate(candidate);
            if (!validation.IsValid)
                return DocumentCommandResult.Failure(new DocumentCommandError(DocumentCommandErrorCode.ValidationFailed,
                    "ChangeSet rejected because the resulting document is invalid. " + validation.ToSummary()), validation);
            return DocumentCommandResult.Success(candidate);
        }

        private static DocumentCommandResult Fail(DocumentCommandErrorCode code, string message) =>
            DocumentCommandResult.Failure(new DocumentCommandError(code, message));
    }

    internal interface IDocumentCommand
    {
        DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts,
            SortedDictionary<SymmetryGroupId, SymmetryGroup> groups);
    }

    internal abstract class DocumentCommandBase : IDocumentCommand
    {
        public abstract DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts,
            SortedDictionary<SymmetryGroupId, SymmetryGroup> groups);
        protected static DocumentCommandError Error(DocumentCommandErrorCode code, string message) => new DocumentCommandError(code, message);
        protected static bool TryEditable(PartId id, SortedDictionary<PartId, Part> parts, out Part part, out DocumentCommandError error)
        {
            if (!parts.TryGetValue(id, out part)) { error = Error(DocumentCommandErrorCode.MissingPart, "Part " + id + " does not exist."); return false; }
            if (part.Locked) { error = Error(DocumentCommandErrorCode.LockedPart, "Part " + id + " is locked."); return false; }
            error = null; return true;
        }
        protected static Part Copy(Part p, PartId? parent = null, bool replaceParent = false, Attachment? attachment = null,
            Transform3d? transform = null, ParamBlock parameters = null, SymmetryGroupId? symmetryGroup = null,
            bool replaceSymmetry = false, SymmetryRole? role = null)
        {
            return new Part(p.Id, p.Kind, replaceParent ? parent : p.ParentId, attachment ?? p.Attachment,
                transform ?? p.LocalTransform, parameters ?? p.Params, p.Origin, p.Locked,
                replaceSymmetry ? symmetryGroup : p.SymmetryGroup, role ?? p.SymmetryRole,
                p.Tags, p.Functional, p.SchemaVersion, p.UserLabel, p.RootMountFrame, p.SocketFrames, p.RootMountSpec, p.SocketMountSpecs, p.ModuleVariantId);
        }
    }

    internal sealed class AddPartCommand : DocumentCommandBase
    {
        private readonly Part part;
        public AddPartCommand(Part part) { this.part = part; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        {
            if (part == null) return Error(DocumentCommandErrorCode.InvalidCommand, "AddPart requires a non-null Part.");
            if (parts.ContainsKey(part.Id)) return Error(DocumentCommandErrorCode.DuplicatePart, "Part " + part.Id + " already exists.");
            parts.Add(part.Id, part); return null;
        }
    }

    internal sealed class RemovePartCommand : DocumentCommandBase
    {
        private readonly PartId id;
        public RemovePartCommand(PartId id) { this.id = id; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        {
            if (id == rootId) return Error(DocumentCommandErrorCode.RootCannotBeRemoved, "The document root cannot be removed.");
            if (!TryEditable(id, parts, out Part part, out DocumentCommandError error)) return error;
            foreach (Part candidate in parts.Values) if (candidate.ParentId.HasValue && candidate.ParentId.Value == id)
                return Error(DocumentCommandErrorCode.PartHasChildren, "Part " + id + " still has child " + candidate.Id + ". Remove or reparent children first.");
            parts.Remove(id);
            if (part.SymmetryGroup.HasValue && groups.TryGetValue(part.SymmetryGroup.Value, out SymmetryGroup group))
            {
                var remaining = new List<PartId>(group.SourcePartIds); remaining.Remove(id);
                if (remaining.Count == 0) groups.Remove(group.Id);
                else groups[group.Id] = new SymmetryGroup(group.Id, group.Kind, group.MirrorNormal, group.Axis, group.Count, remaining);
            }
            return null;
        }
    }

    internal sealed class SetParameterCommand : DocumentCommandBase
    {
        private readonly PartId id; private readonly string name; private readonly ParamValue value;
        public SetParameterCommand(PartId id, string name, ParamValue value) { this.id = id; this.name = name; this.value = value; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        {
            if (string.IsNullOrWhiteSpace(name)) return Error(DocumentCommandErrorCode.InvalidCommand, "Parameter name is required.");
            if (!TryEditable(id, parts, out Part part, out DocumentCommandError error)) return error;
            var values = new Dictionary<string, ParamValue>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, ParamValue> pair in part.Params.Values) values.Add(pair.Key, pair.Value);
            values[name] = value;
            parts[id] = Copy(part, parameters: new ParamBlock(part.Params.SchemaId, values, CopyExtensions(part.Params)));
            return null;
        }
        private static Dictionary<string, byte[]> CopyExtensions(ParamBlock block)
        { var result = new Dictionary<string, byte[]>(StringComparer.Ordinal); foreach (KeyValuePair<string, byte[]> pair in block.Extensions) result.Add(pair.Key, pair.Value); return result; }
    }

    internal sealed class SetTransformCommand : DocumentCommandBase
    {
        private readonly PartId id; private readonly Transform3d transform;
        public SetTransformCommand(PartId id, Transform3d transform) { this.id = id; this.transform = transform; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        { if (!TryEditable(id, parts, out Part part, out DocumentCommandError error)) return error; parts[id] = Copy(part, transform: transform); return null; }
    }

    internal sealed class SetAttachmentCommand : DocumentCommandBase
    {
        private readonly PartId id; private readonly PartId? parent; private readonly Attachment attachment;
        public SetAttachmentCommand(PartId id, PartId? parent, Attachment attachment) { this.id = id; this.parent = parent; this.attachment = attachment; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        { if (!TryEditable(id, parts, out Part part, out DocumentCommandError error)) return error; parts[id] = Copy(part, parent, true, attachment); return null; }
    }


    internal sealed class SetSocketFrameCommand : DocumentCommandBase
    {
        private readonly PartId id; private readonly string name; private readonly SocketFrame3d frame;
        public SetSocketFrameCommand(PartId id, string name, SocketFrame3d frame) { this.id = id; this.name = name; this.frame = frame; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        {
            if (string.IsNullOrWhiteSpace(name)) return Error(DocumentCommandErrorCode.InvalidCommand, "Socket name is required.");
            if (!TryEditable(id, parts, out Part part, out DocumentCommandError error)) return error;
            var frames = new List<KeyValuePair<string, SocketFrame3d>>(part.SocketFrames);
            bool replaced = false;
            for (int i = 0; i < frames.Count; i++) if (string.Equals(frames[i].Key, name, StringComparison.Ordinal))
            { frames[i] = new KeyValuePair<string, SocketFrame3d>(name, frame); replaced = true; break; }
            if (!replaced) frames.Add(new KeyValuePair<string, SocketFrame3d>(name, frame));
            parts[id] = new Part(part.Id, part.Kind, part.ParentId, part.Attachment, part.LocalTransform, part.Params,
                part.Origin, part.Locked, part.SymmetryGroup, part.SymmetryRole, part.Tags, part.Functional, part.SchemaVersion,
                part.UserLabel, part.RootMountFrame, frames, part.RootMountSpec, part.SocketMountSpecs, part.ModuleVariantId);
            return null;
        }
    }

    internal sealed class SetSocketMountSpecCommand : DocumentCommandBase
    {
        private readonly PartId id; private readonly string name; private readonly SocketMountSpec spec;
        public SetSocketMountSpecCommand(PartId id, string name, SocketMountSpec spec) { this.id = id; this.name = name; this.spec = spec; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        {
            if (string.IsNullOrWhiteSpace(name) || spec == null) return Error(DocumentCommandErrorCode.InvalidCommand, "Socket name and mount spec are required.");
            if (!TryEditable(id, parts, out Part part, out DocumentCommandError error)) return error;
            if (!part.SocketFrames.ContainsKey(name)) return Error(DocumentCommandErrorCode.InvalidCommand, "A mount spec requires an existing socket frame named '" + name + "'.");
            var specs = new List<KeyValuePair<string, SocketMountSpec>>(part.SocketMountSpecs);
            bool replaced = false;
            for (int i = 0; i < specs.Count; i++) if (string.Equals(specs[i].Key, name, StringComparison.Ordinal))
            { specs[i] = new KeyValuePair<string, SocketMountSpec>(name, spec); replaced = true; break; }
            if (!replaced) specs.Add(new KeyValuePair<string, SocketMountSpec>(name, spec));
            parts[id] = new Part(part.Id, part.Kind, part.ParentId, part.Attachment, part.LocalTransform, part.Params,
                part.Origin, part.Locked, part.SymmetryGroup, part.SymmetryRole, part.Tags, part.Functional, part.SchemaVersion,
                part.UserLabel, part.RootMountFrame, part.SocketFrames, part.RootMountSpec, specs, part.ModuleVariantId);
            return null;
        }
    }

    internal sealed class AddSymmetryGroupCommand : DocumentCommandBase
    {
        private readonly SymmetryGroup group;
        public AddSymmetryGroupCommand(SymmetryGroup group) { this.group = group; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        { if (group == null) return Error(DocumentCommandErrorCode.InvalidCommand, "Symmetry group is null."); if (groups.ContainsKey(group.Id)) return Error(DocumentCommandErrorCode.InvalidCommand, "Symmetry group already exists."); groups.Add(group.Id, group); return null; }
    }

    internal sealed class SetSymmetryMembershipCommand : DocumentCommandBase
    {
        private readonly PartId id; private readonly SymmetryGroupId? groupId; private readonly SymmetryRole role;
        public SetSymmetryMembershipCommand(PartId id, SymmetryGroupId? groupId, SymmetryRole role)
        { this.id = id; this.groupId = groupId; this.role = role; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        {
            if (!Enum.IsDefined(typeof(SymmetryRole), role)) return Error(DocumentCommandErrorCode.InvalidCommand, "Unknown symmetry role.");
            if (!TryEditable(id, parts, out Part part, out DocumentCommandError error)) return error;
            if (groupId.HasValue && !groups.ContainsKey(groupId.Value))
                return Error(DocumentCommandErrorCode.InvalidCommand, "Symmetry group " + groupId.Value + " does not exist.");

            SymmetryGroup previous = null;
            bool hasPrevious = part.SymmetryGroup.HasValue && groups.TryGetValue(part.SymmetryGroup.Value, out previous);
            bool sameGroup = hasPrevious && groupId.HasValue && previous.Id == groupId.Value;
            if (hasPrevious && part.SymmetryRole == SymmetryRole.Source && !(sameGroup && role == SymmetryRole.Source))
            {
                var remaining = new List<PartId>(previous.SourcePartIds);
                remaining.Remove(id);
                if (remaining.Count == 0)
                {
                    if (sameGroup) return Error(DocumentCommandErrorCode.InvalidCommand, "A symmetry group must retain at least one source part.");
                    groups.Remove(previous.Id);
                }
                else groups[previous.Id] = new SymmetryGroup(previous.Id, previous.Kind, previous.MirrorNormal, previous.Axis, previous.Count, remaining);
            }

            if (groupId.HasValue)
            {
                SymmetryGroup target = groups[groupId.Value];
                var members = new List<PartId>(target.SourcePartIds);
                if (role == SymmetryRole.Source && !members.Contains(id)) members.Add(id);
                if (role != SymmetryRole.Source) members.Remove(id);
                if (members.Count == 0) return Error(DocumentCommandErrorCode.InvalidCommand, "A symmetry group must contain at least one source part.");
                groups[target.Id] = new SymmetryGroup(target.Id, target.Kind, target.MirrorNormal, target.Axis, target.Count, members);
            }
            parts[id] = Copy(part, replaceSymmetry: true, symmetryGroup: groupId, role: role);
            return null;
        }
    }

    internal sealed class RemoveSymmetryGroupCommand : DocumentCommandBase
    {
        private readonly SymmetryGroupId id;
        public RemoveSymmetryGroupCommand(SymmetryGroupId id) { this.id = id; }
        public override DocumentCommandError Apply(PartId rootId, SortedDictionary<PartId, Part> parts, SortedDictionary<SymmetryGroupId, SymmetryGroup> groups)
        {
            if (!groups.ContainsKey(id)) return Error(DocumentCommandErrorCode.InvalidCommand, "Symmetry group does not exist.");
            var members = new List<PartId>();
            foreach (Part part in parts.Values) if (part.SymmetryGroup.HasValue && part.SymmetryGroup.Value == id)
            { if (part.Locked) return Error(DocumentCommandErrorCode.LockedPart, "Cannot detach locked part " + part.Id + " from symmetry group."); members.Add(part.Id); }
            foreach (PartId memberId in members) parts[memberId] = Copy(parts[memberId], replaceSymmetry: true, symmetryGroup: null, role: SymmetryRole.Source);
            groups.Remove(id); return null;
        }
    }
}
