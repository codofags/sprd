using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    /// <summary>Immutable authoring part. Contains parameters and semantic references only, never geometry objects.</summary>
    public sealed class Part
    {
        private readonly ReadOnlyCollection<string> tags;
        private readonly ReadOnlyDictionary<string, SocketFrame3d> socketFrames;
        private readonly ReadOnlyDictionary<string, SocketMountSpec> socketMountSpecs;

        public PartId Id { get; }
        public PartKind Kind { get; }
        public PartId? ParentId { get; }
        public Attachment Attachment { get; }
        public Transform3d LocalTransform { get; }
        public ParamBlock Params { get; }
        public PartOrigin Origin { get; }
        public bool Locked { get; }
        public SymmetryGroupId? SymmetryGroup { get; }
        public SymmetryRole SymmetryRole { get; }
        public IReadOnlyList<string> Tags => tags;
        public FunctionalData Functional { get; }
        public int SchemaVersion { get; }
        public string UserLabel { get; }
        /// <summary>Optional registry-backed module variant identifier; null keeps legacy schema-only behavior.</summary>
        public string ModuleVariantId { get; }
        /// <summary>Optional frame on this part used when another part mounts to it.</summary>
        public IReadOnlyDictionary<string, SocketFrame3d> SocketFrames => socketFrames;
        /// <summary>Optional child-side mating frame; +Z points from the child toward its parent.</summary>
        public SocketFrame3d? RootMountFrame { get; }
        /// <summary>Typed host-side compatibility declarations keyed by the same names as SocketFrames.</summary>
        public IReadOnlyDictionary<string, SocketMountSpec> SocketMountSpecs => socketMountSpecs;
        /// <summary>Typed child-side compatibility declaration for RootMountFrame.</summary>
        public SocketMountSpec RootMountSpec { get; }

        public Part(PartId id, PartKind kind, PartId? parentId, Attachment attachment, Transform3d localTransform,
            ParamBlock parameters, PartOrigin origin = PartOrigin.User, bool locked = false,
            SymmetryGroupId? symmetryGroup = null, SymmetryRole symmetryRole = SymmetryRole.Source,
            IEnumerable<string> tags = null, FunctionalData functional = null, int schemaVersion = 1, string userLabel = null,
            SocketFrame3d? rootMountFrame = null, IEnumerable<KeyValuePair<string, SocketFrame3d>> socketFrames = null,
            SocketMountSpec rootMountSpec = null, IEnumerable<KeyValuePair<string, SocketMountSpec>> socketMountSpecs = null,
            string moduleVariantId = null)
        {
            if (!id.IsValid) throw new ArgumentException("PartId is required.", nameof(id));
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (schemaVersion < 1) throw new ArgumentOutOfRangeException(nameof(schemaVersion));
            Id = id; Kind = kind; ParentId = parentId; Attachment = attachment; LocalTransform = localTransform;
            Params = parameters; Origin = origin; Locked = locked; SymmetryGroup = symmetryGroup;
            SymmetryRole = symmetryRole; Functional = functional; SchemaVersion = schemaVersion; UserLabel = userLabel;
            RootMountFrame = rootMountFrame; RootMountSpec = rootMountSpec;
            ModuleVariantId = string.IsNullOrWhiteSpace(moduleVariantId) ? null : moduleVariantId.Trim();
            var socketCopy = new SortedDictionary<string, SocketFrame3d>(StringComparer.Ordinal);
            if (socketFrames != null)
                foreach (KeyValuePair<string, SocketFrame3d> pair in socketFrames)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key)) throw new ArgumentException("Socket names cannot be empty.", nameof(socketFrames));
                    socketCopy.Add(pair.Key, pair.Value);
                }
            this.socketFrames = new ReadOnlyDictionary<string, SocketFrame3d>(socketCopy);
            var specCopy = new SortedDictionary<string, SocketMountSpec>(StringComparer.Ordinal);
            if (socketMountSpecs != null)
                foreach (KeyValuePair<string, SocketMountSpec> pair in socketMountSpecs)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null) throw new ArgumentException("Socket mount specs require a name and non-null value.", nameof(socketMountSpecs));
                    specCopy.Add(pair.Key, pair.Value);
                }
            this.socketMountSpecs = new ReadOnlyDictionary<string, SocketMountSpec>(specCopy);
            var tagCopy = new List<string>();
            if (tags != null)
                foreach (string tag in tags)
                {
                    if (string.IsNullOrWhiteSpace(tag)) throw new ArgumentException("Tags cannot be empty.", nameof(tags));
                    if (!tagCopy.Contains(tag)) tagCopy.Add(tag);
                }
            tagCopy.Sort(StringComparer.Ordinal);
            this.tags = tagCopy.AsReadOnly();
        }
    }

    /// <summary>Optional physical/gameplay metadata. Values are stored, never calculated here.</summary>
    public sealed class FunctionalData
    {
        public double Mass { get; }
        public double Thrust { get; }
        public double Energy { get; }
        public double HitPoints { get; }
        public FunctionalData(double mass = 0d, double thrust = 0d, double energy = 0d, double hitPoints = 0d)
        { Mass = mass; Thrust = thrust; Energy = energy; HitPoints = hitPoints; }
    }
}
