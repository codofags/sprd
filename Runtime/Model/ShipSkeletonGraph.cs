using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    public enum JunctionKind { Root = 0, Branch = 1, Terminal = 2 }
    public enum SpanRole { Body = 0, Wing = 1, Keel = 2, Nacelle = 3, Pylon = 4, Fin = 5, Bridge = 6 }
    public enum SpanSymmetryRole { Source = 0, Mirror = 1, Independent = 2 }
    public enum ProfileFamilyId { Keel = 0, Wide = 1, Blade = 2, Chine = 3, Pod = 4 }
    [Flags] public enum HardEdgeMask { None = 0, UpperChine = 1, LowerChine = 2, LeadingEdge = 4, TrailingEdge = 8, All = 15 }

    public sealed class SkeletonJunction
    {
        public string Id { get; }
        public JunctionKind Kind { get; }
        public SkeletonJunction(string id, JunctionKind kind)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Junction ID is required.", nameof(id));
            if (!Enum.IsDefined(typeof(JunctionKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
            Id = id; Kind = kind;
        }
    }

    public sealed class ProfileParams
    {
        public double ChineHeight { get; }
        public double ChineAngle { get; }
        public double WidthRatio { get; }
        public double BellyFlatness { get; }
        public double LeadingEdgeSharpness { get; }
        public double DeckCrown { get; }
        public ProfileParams(double chineHeight, double chineAngle, double widthRatio, double bellyFlatness,
            double leadingEdgeSharpness, double deckCrown)
        {
            RequireFinite(chineHeight, nameof(chineHeight)); RequireFinite(chineAngle, nameof(chineAngle));
            RequireFinite(widthRatio, nameof(widthRatio)); RequireFinite(bellyFlatness, nameof(bellyFlatness));
            RequireFinite(leadingEdgeSharpness, nameof(leadingEdgeSharpness)); RequireFinite(deckCrown, nameof(deckCrown));
            if (widthRatio <= 0d) throw new ArgumentOutOfRangeException(nameof(widthRatio));
            ChineHeight = chineHeight; ChineAngle = chineAngle; WidthRatio = widthRatio;
            BellyFlatness = bellyFlatness; LeadingEdgeSharpness = leadingEdgeSharpness; DeckCrown = deckCrown;
        }
        private static void RequireFinite(double v, string name)
        { if (double.IsNaN(v) || double.IsInfinity(v)) throw new ArgumentOutOfRangeException(name, "Profile values must be finite."); }
    }

    public sealed class ProfileKey
    {
        public double T { get; }
        public ProfileParams Parameters { get; }
        public ProfileKey(double t, ProfileParams parameters)
        {
            if (double.IsNaN(t) || double.IsInfinity(t) || t < 0d || t > 1d) throw new ArgumentOutOfRangeException(nameof(t));
            Parameters = parameters ?? throw new ArgumentNullException(nameof(parameters)); T = t;
        }
    }

    public sealed class SkeletonSpan
    {
        private readonly ReadOnlyCollection<Vector3d> spine;
        private readonly ReadOnlyCollection<ProfileKey> profileOverrides;
        public string Id { get; }
        public string FromJunctionId { get; }
        public string ToJunctionId { get; }
        public IReadOnlyList<Vector3d> Spine => spine;
        public double TaperPower { get; }
        public Vector3d UpHint { get; }
        public ProfileFamilyId ProfileFamily { get; }
        public ProfileParams Profile { get; }
        public IReadOnlyList<ProfileKey> ProfileOverrides => profileOverrides;
        public SpanRole Role { get; }
        public SpanSymmetryRole Symmetry { get; }
        public HardEdgeMask HardEdges { get; }

        public SkeletonSpan(string id, string fromJunctionId, string toJunctionId, IEnumerable<Vector3d> spine,
            double taperPower, Vector3d upHint, ProfileFamilyId profileFamily, ProfileParams profile,
            SpanRole role, SpanSymmetryRole symmetry, HardEdgeMask hardEdges, IEnumerable<ProfileKey> profileOverrides = null)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Span ID is required.", nameof(id));
            if (string.IsNullOrWhiteSpace(fromJunctionId) || string.IsNullOrWhiteSpace(toJunctionId) || fromJunctionId == toJunctionId)
                throw new ArgumentException("Span must connect two distinct junctions.");
            if (double.IsNaN(taperPower) || double.IsInfinity(taperPower) || taperPower <= 0d) throw new ArgumentOutOfRangeException(nameof(taperPower));
            if (!Enum.IsDefined(typeof(ProfileFamilyId), profileFamily) || !Enum.IsDefined(typeof(SpanRole), role) || !Enum.IsDefined(typeof(SpanSymmetryRole), symmetry))
                throw new ArgumentOutOfRangeException("Span enum value is invalid.");
            Id = id; FromJunctionId = fromJunctionId; ToJunctionId = toJunctionId; TaperPower = taperPower;
            UpHint = upHint; ProfileFamily = profileFamily; Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            Role = role; Symmetry = symmetry; HardEdges = hardEdges;
            var points = new List<Vector3d>(spine ?? throw new ArgumentNullException(nameof(spine)));
            if (points.Count < 2) throw new ArgumentException("A span spine requires at least two points.", nameof(spine));
            var keys = new List<ProfileKey>(profileOverrides ?? new ProfileKey[0]);
            keys.Sort((a, b) => a.T.CompareTo(b.T));
            for (int i = 1; i < keys.Count; i++) if (keys[i - 1].T >= keys[i].T) throw new ArgumentException("Profile override T values must be unique.");
            this.spine = points.AsReadOnly(); this.profileOverrides = keys.AsReadOnly();
        }
    }

    /// <summary>Immutable topology-first structural graph. Junction positions are derived from incident span endpoints.</summary>
    public sealed class ShipSkeletonGraph
    {
        private readonly ReadOnlyDictionary<string, SkeletonJunction> junctions;
        private readonly ReadOnlyDictionary<string, SkeletonSpan> spans;
        public string RootSpanId { get; }
        public IReadOnlyDictionary<string, SkeletonJunction> Junctions => junctions;
        public IReadOnlyDictionary<string, SkeletonSpan> Spans => spans;

        public ShipSkeletonGraph(string rootSpanId, IEnumerable<SkeletonJunction> junctions, IEnumerable<SkeletonSpan> spans)
        {
            if (string.IsNullOrWhiteSpace(rootSpanId)) throw new ArgumentException("RootSpanId is required.", nameof(rootSpanId));
            var j = new SortedDictionary<string, SkeletonJunction>(StringComparer.Ordinal);
            foreach (var item in junctions ?? throw new ArgumentNullException(nameof(junctions)))
            { if (item == null || j.ContainsKey(item.Id)) throw new ArgumentException("Null or duplicate junction."); j.Add(item.Id, item); }
            var s = new SortedDictionary<string, SkeletonSpan>(StringComparer.Ordinal);
            foreach (var item in spans ?? throw new ArgumentNullException(nameof(spans)))
            { if (item == null || s.ContainsKey(item.Id)) throw new ArgumentException("Null or duplicate span."); s.Add(item.Id, item); }
            if (!s.ContainsKey(rootSpanId)) throw new ArgumentException("RootSpanId does not exist.", nameof(rootSpanId));
            foreach (SkeletonSpan span in s.Values)
                if (!j.ContainsKey(span.FromJunctionId) || !j.ContainsKey(span.ToJunctionId))
                    throw new ArgumentException("Span '" + span.Id + "' references a missing junction.");
            if (j[s[rootSpanId].FromJunctionId].Kind != JunctionKind.Root && j[s[rootSpanId].ToJunctionId].Kind != JunctionKind.Root)
                throw new ArgumentException("Root span must touch a Root junction.");
            ValidateJunctionIncidence(j, s);
            ValidateJunctionPositions(j, s);
            ValidateConnected(j, s, rootSpanId);
            this.junctions = new ReadOnlyDictionary<string, SkeletonJunction>(j);
            this.spans = new ReadOnlyDictionary<string, SkeletonSpan>(s);
            RootSpanId = rootSpanId;
        }

        private static void ValidateJunctionIncidence(IDictionary<string, SkeletonJunction> junctions, IDictionary<string, SkeletonSpan> spans)
        {
            int rootCount = 0;
            foreach (SkeletonJunction junction in junctions.Values)
            {
                int degree = 0; foreach (SkeletonSpan span in spans.Values)
                    if (span.FromJunctionId == junction.Id || span.ToJunctionId == junction.Id) degree++;
                if (junction.Kind == JunctionKind.Root) { rootCount++; if (degree < 1) throw new ArgumentException("Root junction is isolated: " + junction.Id); }
                else if (junction.Kind == JunctionKind.Terminal && degree != 1) throw new ArgumentException("Terminal junction must have degree 1: " + junction.Id);
                else if (junction.Kind == JunctionKind.Branch && degree < 3) throw new ArgumentException("Branch junction must have degree >= 3: " + junction.Id);
            }
            if (rootCount != 1) throw new ArgumentException("Skeleton graph must contain exactly one Root junction.");
        }

        private static void ValidateJunctionPositions(IDictionary<string, SkeletonJunction> junctions, IDictionary<string, SkeletonSpan> spans)
        {
            var positions = new Dictionary<string, Vector3d>(StringComparer.Ordinal);
            foreach (SkeletonSpan span in spans.Values)
            {
                ValidateEndpoint(positions, span.FromJunctionId, span.Spine[0], span.Id);
                ValidateEndpoint(positions, span.ToJunctionId, span.Spine[span.Spine.Count - 1], span.Id);
            }
        }
        private static void ValidateEndpoint(IDictionary<string, Vector3d> positions, string junctionId, Vector3d point, string spanId)
        {
            if (!positions.TryGetValue(junctionId, out Vector3d existing)) { positions.Add(junctionId, point); return; }
            double dx = existing.X - point.X, dy = existing.Y - point.Y, dz = existing.Z - point.Z;
            if (dx * dx + dy * dy + dz * dz > 1e-12)
                throw new ArgumentException("Span '" + spanId + "' endpoint does not coincide with junction '" + junctionId + "'.");
        }

        private static void ValidateConnected(IDictionary<string, SkeletonJunction> junctions,
            IDictionary<string, SkeletonSpan> spans, string rootSpanId)
        {
            var reached = new HashSet<string>(StringComparer.Ordinal);
            var queue = new Queue<string>(); queue.Enqueue(spans[rootSpanId].FromJunctionId); queue.Enqueue(spans[rootSpanId].ToJunctionId);
            while (queue.Count > 0)
            {
                string junction = queue.Dequeue(); if (!reached.Add(junction)) continue;
                foreach (SkeletonSpan span in spans.Values)
                { if (span.FromJunctionId == junction && !reached.Contains(span.ToJunctionId)) queue.Enqueue(span.ToJunctionId);
                  if (span.ToJunctionId == junction && !reached.Contains(span.FromJunctionId)) queue.Enqueue(span.FromJunctionId); }
            }
            foreach (SkeletonSpan span in spans.Values)
                if (!reached.Contains(span.FromJunctionId) || !reached.Contains(span.ToJunctionId))
                    throw new ArgumentException("Skeleton graph contains a disconnected span: " + span.Id);
        }
    }
}
