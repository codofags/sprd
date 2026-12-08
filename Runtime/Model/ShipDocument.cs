using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    /// <summary>
    /// Immutable, declarative ship authoring document. This assembly intentionally has no Unity references
    /// and stores no Mesh, Transform, Material, GameObject, vertex, face or evaluation-cache data.
    /// </summary>
    public sealed class ShipDocument
    {
        private readonly ReadOnlyDictionary<PartId, Part> parts;
        private readonly ReadOnlyCollection<SymmetryGroup> symmetryGroups;

        public int Version { get; }
        public ulong Seed { get; }
        public string Archetype { get; }
        public Palette Palette { get; }
        public PartId RootPartId { get; }
        public IReadOnlyDictionary<PartId, Part> Parts => parts;
        public IReadOnlyList<SymmetryGroup> SymmetryGroups => symmetryGroups;
        public GeneratorSettings GeneratorSettings { get; }
        public ShipSkeletonGraph SkeletonGraph { get; }
        public long Revision { get; }

        public ShipDocument(int version, ulong seed, string archetype, Palette palette, PartId rootPartId,
            IEnumerable<Part> parts, IEnumerable<SymmetryGroup> symmetryGroups = null,
            GeneratorSettings generatorSettings = null, long revision = 0, ShipSkeletonGraph skeletonGraph = null)
        {
            if (version < 1) throw new ArgumentOutOfRangeException(nameof(version));
            if (revision < 0) throw new ArgumentOutOfRangeException(nameof(revision));
            Version = version;
            Seed = seed;
            Archetype = archetype ?? string.Empty;
            Palette = palette ?? Palette.Empty;
            RootPartId = rootPartId;
            Revision = revision;
            GeneratorSettings = generatorSettings ?? GeneratorSettings.Empty;
            SkeletonGraph = skeletonGraph;

            var partCopy = new SortedDictionary<PartId, Part>();
            if (parts != null)
                foreach (Part part in parts)
                {
                    if (part == null) throw new ArgumentException("Document cannot contain a null Part.", nameof(parts));
                    if (partCopy.ContainsKey(part.Id)) throw new ArgumentException("Duplicate PartId: " + part.Id, nameof(parts));
                    partCopy.Add(part.Id, part);
                }
            this.parts = new ReadOnlyDictionary<PartId, Part>(partCopy);

            var groupCopy = new List<SymmetryGroup>();
            if (symmetryGroups != null)
                foreach (SymmetryGroup group in symmetryGroups)
                {
                    if (group == null) throw new ArgumentException("Document cannot contain a null SymmetryGroup.", nameof(symmetryGroups));
                    groupCopy.Add(group);
                }
            groupCopy.Sort((a, b) => a.Id.CompareTo(b.Id));
            this.symmetryGroups = groupCopy.AsReadOnly();
        }

        public bool TryGetPart(PartId id, out Part part) => parts.TryGetValue(id, out part);

        /// <summary>Creates an equivalent immutable snapshot with a new monotonic revision.</summary>
        internal ShipDocument WithRevision(long revision)
        {
            return new ShipDocument(Version, Seed, Archetype, Palette, RootPartId, parts.Values,
                symmetryGroups, GeneratorSettings, revision, SkeletonGraph);
        }
    }

    public readonly struct ColorRgba : IEquatable<ColorRgba>
    {
        public readonly double R, G, B, A;
        public ColorRgba(double r, double g, double b, double a = 1d) { R = r; G = g; B = b; A = a; }
        public bool Equals(ColorRgba other) => R.Equals(other.R) && G.Equals(other.G) && B.Equals(other.B) && A.Equals(other.A);
        public override bool Equals(object obj) => obj is ColorRgba other && Equals(other);
        public override int GetHashCode() { unchecked { return (((R.GetHashCode() * 397) ^ G.GetHashCode()) * 397 ^ B.GetHashCode()) * 397 ^ A.GetHashCode(); } }
    }

    public sealed class Palette
    {
        private readonly ReadOnlyDictionary<string, ColorRgba> zones;
        public IReadOnlyDictionary<string, ColorRgba> Zones => zones;
        public static Palette Empty => new Palette(null);
        public Palette(IDictionary<string, ColorRgba> zones)
        {
            var copy = new SortedDictionary<string, ColorRgba>(StringComparer.Ordinal);
            if (zones != null)
                foreach (KeyValuePair<string, ColorRgba> pair in zones)
                {
                    if (string.IsNullOrWhiteSpace(pair.Key)) throw new ArgumentException("Palette zone cannot be empty.", nameof(zones));
                    copy.Add(pair.Key, pair.Value);
                }
            this.zones = new ReadOnlyDictionary<string, ColorRgba>(copy);
        }
    }

    /// <summary>Generation inputs retained with the authoring document; interpretation belongs to generation/evaluation.</summary>
    public sealed class GeneratorSettings
    {
        public ParamBlock Parameters { get; }
        public static GeneratorSettings Empty => new GeneratorSettings(new ParamBlock("generator.v1"));
        public GeneratorSettings(ParamBlock parameters)
        { Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters)); }
    }

    public sealed class SymmetryGroup
    {
        private readonly ReadOnlyCollection<PartId> sourcePartIds;
        public SymmetryGroupId Id { get; }
        public SymmetryKind Kind { get; }
        public Vector3d MirrorNormal { get; }
        public Vector3d Axis { get; }
        public int Count { get; }
        public IReadOnlyList<PartId> SourcePartIds => sourcePartIds;

        public SymmetryGroup(SymmetryGroupId id, SymmetryKind kind, Vector3d mirrorNormal, Vector3d axis,
            int count, IEnumerable<PartId> sourcePartIds)
        {
            Id = id; Kind = kind; MirrorNormal = mirrorNormal; Axis = axis; Count = count;
            var copy = new List<PartId>();
            if (sourcePartIds != null)
                foreach (PartId partId in sourcePartIds)
                {
                    if (!partId.IsValid) throw new ArgumentException("Symmetry source PartId is invalid.", nameof(sourcePartIds));
                    if (!copy.Contains(partId)) copy.Add(partId);
                }
            copy.Sort();
            this.sourcePartIds = copy.AsReadOnly();
        }
    }
}
