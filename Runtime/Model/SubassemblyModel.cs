using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    /// <summary>Stable identifier for a reusable subassembly definition.</summary>
    public readonly struct SubassemblyId : IEquatable<SubassemblyId>, IComparable<SubassemblyId>
    {
        public readonly string Value;
        public SubassemblyId(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("SubassemblyId is required.", nameof(value));
            Value = value.Trim();
        }
        public bool IsValid => !string.IsNullOrEmpty(Value);
        public bool Equals(SubassemblyId other) => string.Equals(Value, other.Value, StringComparison.Ordinal);
        public override bool Equals(object obj) => obj is SubassemblyId other && Equals(other);
        public override int GetHashCode() => Value == null ? 0 : StringComparer.Ordinal.GetHashCode(Value);
        public int CompareTo(SubassemblyId other) => StringComparer.Ordinal.Compare(Value, other.Value);
        public override string ToString() => Value ?? string.Empty;
        public static bool operator ==(SubassemblyId a, SubassemblyId b) => a.Equals(b);
        public static bool operator !=(SubassemblyId a, SubassemblyId b) => !a.Equals(b);
    }

    /// <summary>Maps a public subassembly socket to an internal part/socket endpoint.</summary>
    public sealed class ExposedSubassemblySocket
    {
        public string PublicName { get; }
        public PartId PartId { get; }
        public string InternalSocketName { get; }
        public SocketMountSpec MountSpec { get; }
        public ExposedSubassemblySocket(string publicName, PartId partId, string internalSocketName, SocketMountSpec mountSpec)
        {
            if (string.IsNullOrWhiteSpace(publicName)) throw new ArgumentException("Public socket name is required.", nameof(publicName));
            if (!partId.IsValid) throw new ArgumentException("A valid internal PartId is required.", nameof(partId));
            if (string.IsNullOrWhiteSpace(internalSocketName)) throw new ArgumentException("Internal socket name is required.", nameof(internalSocketName));
            if (mountSpec == null) throw new ArgumentNullException(nameof(mountSpec));
            PublicName = publicName.Trim(); PartId = partId; InternalSocketName = internalSocketName.Trim(); MountSpec = mountSpec;
        }
    }

    /// <summary>Reusable, independently authored assembly. Its ShipDocument is local to the definition.</summary>
    public sealed class SubassemblyDefinition
    {
        private readonly ReadOnlyDictionary<string, ExposedSubassemblySocket> exposedSockets;
        private readonly ReadOnlyCollection<SubassemblyInstance> nestedInstances;
        public IReadOnlyList<SubassemblyInstance> NestedInstances => nestedInstances;
        public SubassemblyId Id { get; }
        public int Version { get; }
        public string DisplayName { get; }
        public string Description { get; }
        public ShipDocument Document { get; }
        public IReadOnlyDictionary<string, ExposedSubassemblySocket> ExposedSockets => exposedSockets;

        public SubassemblyDefinition(SubassemblyId id, int version, string displayName, ShipDocument document,
            IEnumerable<ExposedSubassemblySocket> exposedSockets = null, string description = null, IEnumerable<SubassemblyInstance> nestedInstances = null)
        {
            if (!id.IsValid) throw new ArgumentException("Subassembly id is required.", nameof(id));
            if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
            if (string.IsNullOrWhiteSpace(displayName)) throw new ArgumentException("Display name is required.", nameof(displayName));
            Document = document ?? throw new ArgumentNullException(nameof(document));
            Id = id; Version = version; DisplayName = displayName.Trim(); Description = description ?? string.Empty;
            var copy = new SortedDictionary<string, ExposedSubassemblySocket>(StringComparer.Ordinal);
            if (exposedSockets != null)
                foreach (ExposedSubassemblySocket socket in exposedSockets)
                {
                    if (socket == null) throw new ArgumentException("Exposed socket cannot be null.", nameof(exposedSockets));
                    copy.Add(socket.PublicName, socket);
                }
            this.exposedSockets = new ReadOnlyDictionary<string, ExposedSubassemblySocket>(copy);
            var nested = new List<SubassemblyInstance>(); var nestedIds = new HashSet<string>(StringComparer.Ordinal);
            if (nestedInstances != null)
                foreach (SubassemblyInstance instance in nestedInstances)
                {
                    if (instance == null) throw new ArgumentException("Nested instance cannot be null.", nameof(nestedInstances));
                    if (!nestedIds.Add(instance.InstanceId)) throw new ArgumentException("Duplicate nested instance id '" + instance.InstanceId + "'.", nameof(nestedInstances));
                    nested.Add(instance);
                }
            nested.Sort((a, b) => StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId));
            this.nestedInstances = nested.AsReadOnly();
        }
    }

    /// <summary>Placement of a reusable definition under a host part. Evaluated recursively in M4.16.</summary>
    public sealed class SubassemblyInstance
    {
        public string InstanceId { get; }
        public SubassemblyId DefinitionId { get; }
        public PartId ParentPartId { get; }
        public Attachment Attachment { get; }
        public Transform3d LocalTransform { get; }
        public ParamBlock ParameterOverrides { get; }
        public string PublicSocketName { get; }

        public SubassemblyInstance(string instanceId, SubassemblyId definitionId, PartId parentPartId,
            Attachment attachment, Transform3d localTransform, ParamBlock parameterOverrides = null, string publicSocketName = null)
        {
            if (string.IsNullOrWhiteSpace(instanceId)) throw new ArgumentException("Instance id is required.", nameof(instanceId));
            if (instanceId.IndexOf('/') >= 0 || string.Equals(instanceId, "$host", StringComparison.Ordinal))
                throw new ArgumentException("Instance id cannot contain '/' or use the reserved '$host' segment.", nameof(instanceId));
            if (!definitionId.IsValid) throw new ArgumentException("Definition id is required.", nameof(definitionId));
            if (!parentPartId.IsValid) throw new ArgumentException("Parent PartId is required.", nameof(parentPartId));
            InstanceId = instanceId.Trim(); DefinitionId = definitionId; ParentPartId = parentPartId;
            Attachment = attachment; LocalTransform = localTransform; ParameterOverrides = parameterOverrides;
            PublicSocketName = string.IsNullOrWhiteSpace(publicSocketName) ? null : publicSocketName.Trim();
        }
    }

    /// <summary>Immutable reusable-definition library. Cyclic definition dependencies are rejected.</summary>
    public sealed class SubassemblyLibrary
    {
        private readonly ReadOnlyDictionary<SubassemblyId, SubassemblyDefinition> definitions;
        public IReadOnlyDictionary<SubassemblyId, SubassemblyDefinition> Definitions => definitions;
        public SubassemblyLibrary(IEnumerable<SubassemblyDefinition> items)
        {
            var copy = new SortedDictionary<SubassemblyId, SubassemblyDefinition>();
            if (items != null)
                foreach (SubassemblyDefinition item in items)
                {
                    if (item == null) throw new ArgumentException("Library cannot contain null definitions.", nameof(items));
                    if (copy.ContainsKey(item.Id)) throw new ArgumentException("Duplicate subassembly id '" + item.Id + "'.", nameof(items));
                    copy.Add(item.Id, item);
                }
            definitions = new ReadOnlyDictionary<SubassemblyId, SubassemblyDefinition>(copy);
        }
        public bool TryGet(SubassemblyId id, out SubassemblyDefinition definition) => definitions.TryGetValue(id, out definition);
    }

    /// <summary>Composition root joining a host ship document with reusable subassembly placements.</summary>
    public sealed class SubassemblyAssemblyDocument
    {
        private readonly ReadOnlyCollection<SubassemblyInstance> instances;
        public ShipDocument HostDocument { get; }
        public SubassemblyLibrary Library { get; }
        public IReadOnlyList<SubassemblyInstance> Instances => instances;
        public SubassemblyAssemblyDocument(ShipDocument hostDocument, SubassemblyLibrary library, IEnumerable<SubassemblyInstance> instances)
        {
            HostDocument = hostDocument ?? throw new ArgumentNullException(nameof(hostDocument));
            Library = library ?? throw new ArgumentNullException(nameof(library));
            var copy = new List<SubassemblyInstance>(); var ids = new HashSet<string>(StringComparer.Ordinal);
            if (instances != null)
                foreach (SubassemblyInstance instance in instances)
                {
                    if (instance == null) throw new ArgumentException("Instance cannot be null.", nameof(instances));
                    if (!ids.Add(instance.InstanceId)) throw new ArgumentException("Duplicate subassembly instance id '" + instance.InstanceId + "'.", nameof(instances));
                    copy.Add(instance);
                }
            copy.Sort((a, b) => StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId));
            this.instances = copy.AsReadOnly();
        }
    }

    public sealed class SubassemblyValidationIssue
    {
        public string Path { get; }
        public string Message { get; }
        public SubassemblyValidationIssue(string path, string message) { Path = path; Message = message; }
        public override string ToString() => Path + ": " + Message;
    }

    public sealed class SubassemblyValidationResult
    {
        private readonly ReadOnlyCollection<SubassemblyValidationIssue> issues;
        public bool IsValid => issues.Count == 0;
        public IReadOnlyList<SubassemblyValidationIssue> Issues => issues;
        internal SubassemblyValidationResult(List<SubassemblyValidationIssue> issues) { this.issues = issues.AsReadOnly(); }
    }

    public static class SubassemblyValidator
    {
        public static SubassemblyValidationResult Validate(SubassemblyAssemblyDocument assembly)
        {
            var issues = new List<SubassemblyValidationIssue>();
            if (assembly == null) { issues.Add(new SubassemblyValidationIssue("assembly", "Assembly document is null.")); return new SubassemblyValidationResult(issues); }
            DocumentValidationResult hostValidation = DocumentValidator.Validate(assembly.HostDocument);
            if (!hostValidation.IsValid) issues.Add(new SubassemblyValidationIssue("hostDocument", "Host ShipDocument is invalid."));
            foreach (SubassemblyDefinition definition in assembly.Library.Definitions.Values)
            {
                DocumentValidationResult validation = DocumentValidator.Validate(definition.Document);
                if (!validation.IsValid) issues.Add(new SubassemblyValidationIssue("library." + definition.Id, "Definition ShipDocument is invalid."));
                foreach (ExposedSubassemblySocket socket in definition.ExposedSockets.Values)
                {
                    if (!definition.Document.TryGetPart(socket.PartId, out Part part))
                    { issues.Add(new SubassemblyValidationIssue("library." + definition.Id + ".sockets." + socket.PublicName, "Exposed socket references a missing part.")); continue; }
                    if (!part.SocketFrames.ContainsKey(socket.InternalSocketName))
                        issues.Add(new SubassemblyValidationIssue("library." + definition.Id + ".sockets." + socket.PublicName, "Exposed socket references an undeclared internal socket."));
                    if (socket.MountSpec == null || string.IsNullOrWhiteSpace(socket.MountSpec.CompatibilityKey) ||
                        !Enum.IsDefined(typeof(SocketSlotType), socket.MountSpec.SlotType) ||
                        !Finite(socket.MountSpec.MinimumUniformScale) || !Finite(socket.MountSpec.MaximumUniformScale) ||
                        socket.MountSpec.MinimumUniformScale <= 0d || socket.MountSpec.MaximumUniformScale < socket.MountSpec.MinimumUniformScale)
                        issues.Add(new SubassemblyValidationIssue("library." + definition.Id + ".sockets." + socket.PublicName + ".mountSpec", "Exposed socket requires a valid slot type, compatibility key and positive ordered scale range."));
                }
            }
            var visitState = new Dictionary<SubassemblyId, byte>();
            foreach (SubassemblyId id in assembly.Library.Definitions.Keys)
                VisitDefinition(id, assembly.Library, visitState, issues, new HashSet<SubassemblyId>());

            var instanceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (SubassemblyInstance instance in assembly.Instances)
            {
                string path = "instances." + instance.InstanceId;
                if (!instanceIds.Add(instance.InstanceId)) issues.Add(new SubassemblyValidationIssue(path, "Duplicate instance id."));
                if (!assembly.HostDocument.TryGetPart(instance.ParentPartId, out Part parent))
                    issues.Add(new SubassemblyValidationIssue(path + ".parentPartId", "Host parent part does not exist."));
                if (!assembly.Library.TryGet(instance.DefinitionId, out SubassemblyDefinition definition))
                { issues.Add(new SubassemblyValidationIssue(path + ".definitionId", "Referenced subassembly definition does not exist.")); continue; }
                if (instance.PublicSocketName != null && !definition.ExposedSockets.ContainsKey(instance.PublicSocketName))
                    issues.Add(new SubassemblyValidationIssue(path + ".publicSocketName", "Definition does not expose socket '" + instance.PublicSocketName + "'."));
                Transform3d t = instance.LocalTransform;
                if (!Finite(t.Position.X) || !Finite(t.Position.Y) || !Finite(t.Position.Z) ||
                    !Finite(t.Rotation.X) || !Finite(t.Rotation.Y) || !Finite(t.Rotation.Z) || !Finite(t.Rotation.W) ||
                    (t.Rotation.X * t.Rotation.X + t.Rotation.Y * t.Rotation.Y + t.Rotation.Z * t.Rotation.Z + t.Rotation.W * t.Rotation.W) <= 1e-18 ||
                    !Finite(t.Scale.X) || !Finite(t.Scale.Y) || !Finite(t.Scale.Z) || t.Scale.X <= 0 || t.Scale.Y <= 0 || t.Scale.Z <= 0)
                    issues.Add(new SubassemblyValidationIssue(path + ".localTransform", "Transform must be finite and have strictly positive scale."));
                if (instance.ParameterOverrides != null && definition.Document.TryGetPart(definition.Document.RootPartId, out Part definitionRoot) &&
                    !string.Equals(instance.ParameterOverrides.SchemaId, definitionRoot.Params.SchemaId, StringComparison.Ordinal))
                    issues.Add(new SubassemblyValidationIssue(path + ".parameterOverrides", "Override schema must match the definition root schema."));
            }
            return new SubassemblyValidationResult(issues);
        }
        private static void VisitDefinition(SubassemblyId id, SubassemblyLibrary library,
            Dictionary<SubassemblyId, byte> states, List<SubassemblyValidationIssue> issues, HashSet<SubassemblyId> active)
        {
            if (states.TryGetValue(id, out byte state) && state == 2) return;
            if (!library.TryGet(id, out SubassemblyDefinition definition)) return;
            if (active.Contains(id)) { issues.Add(new SubassemblyValidationIssue("library." + id, "Cyclic nested subassembly dependency detected.")); return; }
            active.Add(id); states[id] = 1;
            foreach (SubassemblyInstance nested in definition.NestedInstances)
            {
                if (!definition.Document.TryGetPart(nested.ParentPartId, out Part parent))
                    issues.Add(new SubassemblyValidationIssue("library." + id + ".instances." + nested.InstanceId, "Nested instance parent part does not exist."));
                string nestedPath = "library." + id + ".instances." + nested.InstanceId;
                Transform3d transform = nested.LocalTransform;
                if (!Finite(transform.Position.X) || !Finite(transform.Position.Y) || !Finite(transform.Position.Z) ||
                    !Finite(transform.Rotation.X) || !Finite(transform.Rotation.Y) || !Finite(transform.Rotation.Z) || !Finite(transform.Rotation.W) ||
                    (transform.Rotation.X * transform.Rotation.X + transform.Rotation.Y * transform.Rotation.Y + transform.Rotation.Z * transform.Rotation.Z + transform.Rotation.W * transform.Rotation.W) <= 1e-18 ||
                    !Finite(transform.Scale.X) || !Finite(transform.Scale.Y) || !Finite(transform.Scale.Z) ||
                    transform.Scale.X <= 0d || transform.Scale.Y <= 0d || transform.Scale.Z <= 0d)
                    issues.Add(new SubassemblyValidationIssue(nestedPath + ".localTransform", "Transform must be finite and have strictly positive scale."));
                if (!library.TryGet(nested.DefinitionId, out SubassemblyDefinition child))
                    issues.Add(new SubassemblyValidationIssue(nestedPath, "Nested definition does not exist."));
                else
                {
                    if (nested.ParameterOverrides != null && child.Document.TryGetPart(child.Document.RootPartId, out Part childRoot) &&
                        !string.Equals(nested.ParameterOverrides.SchemaId, childRoot.Params.SchemaId, StringComparison.Ordinal))
                        issues.Add(new SubassemblyValidationIssue(nestedPath + ".parameterOverrides", "Override schema must match the nested definition root schema."));
                    VisitDefinition(child.Id, library, states, issues, active);
                }
            }
            active.Remove(id); states[id] = 2;
        }
        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
