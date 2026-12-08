using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>
    /// Persistent B-Rep identity for one connected boundary shell, scoped by its owning geometry record.
    /// This is distinct from TopologyId and from any mesh-local component index. The geometry record
    /// persists the ID allocator so deletion or topology edits cannot silently recycle shell identities.
    /// </summary>
    [Serializable]
    public struct ShellId : IEquatable<ShellId>, IComparable<ShellId>
    {
        private readonly ulong value;
        public ulong Value { get { return value; } }
        public bool IsValid { get { return value != 0UL; } }

        public ShellId(ulong value)
        {
            if (value == 0UL) throw new ArgumentOutOfRangeException(nameof(value), "ShellId zero is reserved as invalid.");
            this.value = value;
        }

        public bool Equals(ShellId other) { return value == other.value; }
        public override bool Equals(object obj) { return obj is ShellId && Equals((ShellId)obj); }
        public override int GetHashCode() { return value.GetHashCode(); }
        public int CompareTo(ShellId other) { return value.CompareTo(other.value); }
        public override string ToString() { return IsValid ? "Shell#" + value : "Shell#INVALID"; }
        public static bool operator ==(ShellId a, ShellId b) { return a.Equals(b); }
        public static bool operator !=(ShellId a, ShellId b) { return !a.Equals(b); }
    }

    /// <summary>Monotonic allocator for ShellIds persisted by one geometry-record identity scope.</summary>
    public sealed class ShellIdAllocator
    {
        private ulong nextValue;
        /// <summary>Zero means the unsigned 64-bit identity space is exhausted.</summary>
        public ulong NextValue { get { return nextValue; } }

        public ShellIdAllocator(ulong firstValue = 1UL)
        {
            if (firstValue == 0UL) throw new ArgumentOutOfRangeException(nameof(firstValue), "Zero is the exhausted sentinel, not a valid starting ShellId.");
            nextValue = firstValue;
        }

        private ShellIdAllocator(ulong nextValue, bool allowExhausted)
        {
            if (nextValue == 0UL && !allowExhausted) throw new ArgumentOutOfRangeException(nameof(nextValue));
            this.nextValue = nextValue;
        }

        public static ShellIdAllocator Restore(ulong nextValue)
        { return new ShellIdAllocator(nextValue, true); }

        public ShellId Next()
        {
            if (nextValue == 0UL) throw new InvalidOperationException("ShellId identity space is exhausted.");
            ulong allocated = nextValue;
            nextValue = allocated == ulong.MaxValue ? 0UL : allocated + 1UL;
            return new ShellId(allocated);
        }

        public void ReserveAbove(ShellId id)
        {
            if (!id.IsValid) throw new ArgumentOutOfRangeException(nameof(id));
            if (nextValue == 0UL || id.Value < nextValue) return;
            nextValue = id.Value == ulong.MaxValue ? 0UL : id.Value + 1UL;
        }
    }

    /// <summary>Authoritative face membership and expected immediate parent for one persistent shell.</summary>
    public sealed class ShellNestingBinding
    {
        private readonly TopologyId[] faceIds;
        public ShellId Id { get; private set; }
        public IReadOnlyList<TopologyId> FaceIds { get { return Array.AsReadOnly(faceIds); } }
        public ShellId? ExpectedParentShellId { get; private set; }
        public int ExpectedGenus { get; private set; }

        public ShellNestingBinding(ShellId id, IList<TopologyId> faceIds,
            ShellId? expectedParentShellId, int expectedGenus)
        {
            if (!id.IsValid) throw new ArgumentOutOfRangeException(nameof(id));
            if (faceIds == null) throw new ArgumentNullException(nameof(faceIds));
            if (faceIds.Count == 0) throw new ArgumentException("A shell binding must contain at least one face ID.", nameof(faceIds));
            if (expectedParentShellId.HasValue && !expectedParentShellId.Value.IsValid)
                throw new ArgumentOutOfRangeException(nameof(expectedParentShellId));
            if (expectedGenus < 0) throw new ArgumentOutOfRangeException(nameof(expectedGenus));

            this.faceIds = new TopologyId[faceIds.Count];
            var unique = new HashSet<TopologyId>();
            for (int i = 0; i < faceIds.Count; i++)
            {
                if (!faceIds[i].IsValid) throw new ArgumentException("Face IDs must be valid.", nameof(faceIds));
                if (!unique.Add(faceIds[i])) throw new ArgumentException("A face ID occurs more than once in one shell binding.", nameof(faceIds));
                this.faceIds[i] = faceIds[i];
            }
            Array.Sort(this.faceIds);
            Id = id;
            ExpectedParentShellId = expectedParentShellId;
            ExpectedGenus = expectedGenus;
        }
    }

    /// <summary>
    /// Immutable, document-authored shell forest. It does not infer identity from geometry, face order,
    /// component index, coordinates, or hashes. A split/merge must be resolved by the document layer.
    /// </summary>
    public sealed class ShellNestingExpectation
    {
        private readonly ShellNestingBinding[] bindings;
        private readonly Dictionary<ShellId, ShellNestingBinding> byId;
        public IReadOnlyList<ShellNestingBinding> Bindings { get { return Array.AsReadOnly(bindings); } }

        public ShellNestingExpectation(IList<ShellNestingBinding> bindings)
        {
            if (bindings == null) throw new ArgumentNullException(nameof(bindings));
            if (bindings.Count == 0) throw new ArgumentException("At least one shell binding is required.", nameof(bindings));
            this.bindings = new ShellNestingBinding[bindings.Count];
            byId = new Dictionary<ShellId, ShellNestingBinding>();
            for (int i = 0; i < bindings.Count; i++)
            {
                ShellNestingBinding binding = bindings[i];
                if (binding == null) throw new ArgumentException("Shell binding cannot be null.", nameof(bindings));
                if (byId.ContainsKey(binding.Id)) throw new ArgumentException("Duplicate ShellId " + binding.Id + ".", nameof(bindings));
                this.bindings[i] = binding;
                byId.Add(binding.Id, binding);
            }
        }

        public bool TryGetBinding(ShellId id, out ShellNestingBinding binding)
        { return byId.TryGetValue(id, out binding); }

        internal bool TryGetExpectedDepth(ShellId id, out int depth, out string diagnostic)
        {
            depth = 0;
            diagnostic = string.Empty;
            ShellNestingBinding current;
            if (!byId.TryGetValue(id, out current))
            { diagnostic = "ShellId " + id + " is missing from the authoritative shell map."; return false; }

            var visited = new HashSet<ShellId>();
            while (current.ExpectedParentShellId.HasValue)
            {
                if (!visited.Add(current.Id))
                { diagnostic = "The expected parent mapping contains a cycle at " + current.Id + "."; return false; }
                ShellId parentId = current.ExpectedParentShellId.Value;
                if (parentId == current.Id)
                { diagnostic = "A shell cannot be its own parent: " + current.Id + "."; return false; }
                if (!byId.TryGetValue(parentId, out current))
                { diagnostic = "Expected parent " + parentId + " is not present in the shell map."; return false; }
                depth = checked(depth + 1);
            }
            if (!visited.Add(current.Id))
            { diagnostic = "The expected parent mapping contains a cycle at " + current.Id + "."; return false; }
            return true;
        }

        internal bool TryBuildTopologyExpectation(out MeshTopologyExpectation topologyExpectation, out string diagnostic)
        {
            topologyExpectation = null;
            diagnostic = string.Empty;
            int[] genera = new int[bindings.Length];
            int[] orientations = new int[bindings.Length];
            for (int i = 0; i < bindings.Length; i++)
            {
                int depth;
                if (!TryGetExpectedDepth(bindings[i].Id, out depth, out diagnostic)) return false;
                genera[i] = bindings[i].ExpectedGenus;
                orientations[i] = (depth & 1) == 0 ? 1 : -1;
            }
            topologyExpectation = new MeshTopologyExpectation(genera, orientations);
            return true;
        }

        internal bool TryResolveFaceIndices(HalfEdgeMesh mesh,
            out Dictionary<ShellId, HashSet<int>> faceIndicesByShell, out string diagnostic)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            faceIndicesByShell = new Dictionary<ShellId, HashSet<int>>();
            diagnostic = string.Empty;
            var assigned = new Dictionary<TopologyId, ShellId>();
            for (int i = 0; i < bindings.Length; i++)
            {
                ShellNestingBinding binding = bindings[i];
                var indices = new HashSet<int>();
                for (int f = 0; f < binding.FaceIds.Count; f++)
                {
                    TopologyId faceId = binding.FaceIds[f];
                    if (assigned.ContainsKey(faceId))
                    { diagnostic = "Face " + faceId + " is assigned to more than one ShellId."; return false; }
                    int faceIndex;
                    if (!mesh.TryGetFaceIndex(faceId, out faceIndex))
                    { diagnostic = "Authoritative face mapping references missing FaceTopologyId " + faceId + "."; return false; }
                    assigned.Add(faceId, binding.Id);
                    indices.Add(faceIndex);
                }
                faceIndicesByShell.Add(binding.Id, indices);
            }

            if (assigned.Count != mesh.FaceCount)
            {
                diagnostic = "Shell face mapping does not cover the complete mesh face set: mapped=" +
                    assigned.Count + "; meshFaces=" + mesh.FaceCount + ".";
                return false;
            }
            for (int i = 0; i < mesh.FaceCount; i++)
            {
                TopologyId faceId = mesh.GetFace(i).Id;
                if (!assigned.ContainsKey(faceId))
                { diagnostic = "Face " + faceId + " has no ShellId owner."; return false; }
            }
            return true;
        }
    }

    public enum ShellPointContainmentKind
    {
        OutsideShell = 0,
        InsideShell = 1,
        Boundary = 2,
        Unknown = 3
    }

    public sealed class ShellPointContainmentReport
    {
        public CertificationStatus Status { get; private set; }
        public ShellPointContainmentKind Kind { get; private set; }
        public int WindingNumber { get; private set; }
        public long DirectionIndex { get; private set; }
        public string Diagnostic { get; private set; }

        internal ShellPointContainmentReport(CertificationStatus status, ShellPointContainmentKind kind,
            int windingNumber, long directionIndex, string diagnostic)
        {
            Status = status; Kind = kind; WindingNumber = windingNumber;
            DirectionIndex = directionIndex; Diagnostic = diagnostic ?? string.Empty;
        }
    }

    public enum ShellNestingPairRelation
    {
        Inside = 0,
        Outside = 1,
        Boundary = 2,
        Unknown = 3
    }

    public sealed class ShellNestingPairEvidence
    {
        public ShellId ShellA { get; private set; }
        public ShellId ShellB { get; private set; }
        public ShellNestingPairRelation AInsideB { get; private set; }
        public ShellNestingPairRelation BInsideA { get; private set; }
        public int WindingAInsideB { get; private set; }
        public int WindingBInsideA { get; private set; }
        public long RayDirectionAInsideB { get; private set; }
        public long RayDirectionBInsideA { get; private set; }

        internal ShellNestingPairEvidence(ShellId shellA, ShellId shellB,
            ShellPointContainmentReport aAgainstB, ShellPointContainmentReport bAgainstA)
        {
            ShellA = shellA; ShellB = shellB;
            AInsideB = ToRelation(aAgainstB);
            BInsideA = ToRelation(bAgainstA);
            WindingAInsideB = aAgainstB == null ? 0 : aAgainstB.WindingNumber;
            WindingBInsideA = bAgainstA == null ? 0 : bAgainstA.WindingNumber;
            RayDirectionAInsideB = aAgainstB == null ? -1 : aAgainstB.DirectionIndex;
            RayDirectionBInsideA = bAgainstA == null ? -1 : bAgainstA.DirectionIndex;
        }

        private static ShellNestingPairRelation ToRelation(ShellPointContainmentReport report)
        {
            if (report == null || report.Status != CertificationStatus.CertifiedValid) return ShellNestingPairRelation.Unknown;
            if (report.Kind == ShellPointContainmentKind.InsideShell) return ShellNestingPairRelation.Inside;
            if (report.Kind == ShellPointContainmentKind.OutsideShell) return ShellNestingPairRelation.Outside;
            if (report.Kind == ShellPointContainmentKind.Boundary) return ShellNestingPairRelation.Boundary;
            return ShellNestingPairRelation.Unknown;
        }
    }

    public sealed class ShellNestingShellResult
    {
        private readonly TopologyId[] faceIds;
        public ShellId Id { get; private set; }
        public IReadOnlyList<TopologyId> FaceIds { get { return Array.AsReadOnly(faceIds); } }
        public ShellId? ParentShellId { get; private set; }
        public int Depth { get; private set; }
        public int Genus { get; private set; }
        public ExactRational SignedVolumeSix { get; private set; }
        public int OrientationSign { get; private set; }
        public int ExpectedOrientationSign { get; private set; }
        public TopologyId ControlVertexId { get; private set; }

        internal ShellNestingShellResult(ShellId id, MeshShellTopologySignature signature,
            ShellId? parent, int depth)
        {
            Id = id; faceIds = new TopologyId[signature.FaceIds.Count];
            for (int i = 0; i < faceIds.Length; i++) faceIds[i] = signature.FaceIds[i];
            ParentShellId = parent; Depth = depth; Genus = signature.Genus;
            SignedVolumeSix = signature.SignedVolumeSix; OrientationSign = signature.OrientationSign;
            ExpectedOrientationSign = (depth & 1) == 0 ? 1 : -1;
            ControlVertexId = signature.ControlVertexId;
        }
    }

    public sealed class ShellNestingReport
    {
        private readonly List<ShellNestingShellResult> shells;
        private readonly List<ShellNestingPairEvidence> pairRelations;
        private readonly List<string> diagnostics;
        public CertificationStatus Status { get; private set; }
        public IReadOnlyList<ShellNestingShellResult> Shells { get { return shells.AsReadOnly(); } }
        public IReadOnlyList<ShellNestingPairEvidence> PairRelations { get { return pairRelations.AsReadOnly(); } }
        public IReadOnlyList<string> Diagnostics { get { return diagnostics.AsReadOnly(); } }
        public string Summary { get; private set; }

        internal ShellNestingReport(CertificationStatus status, List<ShellNestingShellResult> shells,
            List<ShellNestingPairEvidence> pairs, List<string> diagnostics)
        {
            Status = status; this.shells = shells ?? new List<ShellNestingShellResult>();
            pairRelations = pairs ?? new List<ShellNestingPairEvidence>();
            this.diagnostics = diagnostics ?? new List<string>();
            Summary = status + ": shells=" + this.shells.Count + "; pairRelations=" + pairRelations.Count +
                (this.diagnostics.Count == 0 ? string.Empty : "; " + string.Join(" | ", this.diagnostics.ToArray()));
        }

        public bool TryGetShell(ShellId id, out ShellNestingShellResult result)
        {
            for (int i = 0; i < shells.Count; i++)
                if (shells[i].Id == id) { result = shells[i]; return true; }
            result = null; return false;
        }
    }

    internal sealed class ShellNestingPreparedData
    {
        public ExactMeshTopologyReport Topology;
        public Dictionary<ShellId, MeshShellTopologySignature> SignaturesByShell;
        public Dictionary<ShellId, List<ExactMeshTriangleCell>> TrianglesByShell;
    }

    /// <summary>
    /// Certifies shell identity, connected-face membership, pairwise containment and the immediate-parent
    /// forest. All point classifications reuse the existing exact ray/winding implementation.
    /// </summary>
    public static class ShellNestingValidator
    {
        public static ShellNestingReport Validate(HalfEdgeMesh mesh, ShellNestingExpectation expectation)
        { return Validate(mesh, ExactAffineTransform3.Identity, expectation, 2000000L); }

        public static ShellNestingReport Validate(HalfEdgeMesh mesh, ExactAffineTransform3 transform,
            ShellNestingExpectation expectation, long maximumSelfIntersectionPairs = 2000000L)
        {
            if (maximumSelfIntersectionPairs < 1L)
                throw new ArgumentOutOfRangeException(nameof(maximumSelfIntersectionPairs));
            var shellResults = new List<ShellNestingShellResult>();
            var pairEvidence = new List<ShellNestingPairEvidence>();
            var diagnostics = new List<string>();
            ShellNestingPreparedData prepared;
            CertificationStatus prepareStatus;
            string prepareDiagnostic;
            if (!TryPrepare(mesh, transform, expectation, out prepared, out prepareStatus,
                out prepareDiagnostic, maximumSelfIntersectionPairs))
            {
                diagnostics.Add(prepareDiagnostic);
                return new ShellNestingReport(prepareStatus, shellResults, pairEvidence, diagnostics);
            }

            int count = expectation.Bindings.Count;
            var contains = new Dictionary<ShellId, HashSet<ShellId>>();
            for (int i = 0; i < count; i++) contains.Add(expectation.Bindings[i].Id, new HashSet<ShellId>());

            for (int i = 0; i < count; i++)
            {
                ShellNestingBinding bindingA = expectation.Bindings[i];
                MeshShellTopologySignature signatureA = prepared.SignaturesByShell[bindingA.Id];
                ExactVector3 pointA = transform.TransformPoint(ExactVector3.FromKernel(
                    mesh.GetVertex(signatureA.ControlVertexIndex).Position));
                for (int j = i + 1; j < count; j++)
                {
                    ShellNestingBinding bindingB = expectation.Bindings[j];
                    MeshShellTopologySignature signatureB = prepared.SignaturesByShell[bindingB.Id];
                    ExactVector3 pointB = transform.TransformPoint(ExactVector3.FromKernel(
                        mesh.GetVertex(signatureB.ControlVertexIndex).Position));

                    ShellPointContainmentReport aAgainstB = ExactMeshPenetrationValidator.ClassifyPointAgainstPreparedShell(
                        pointA, prepared.TrianglesByShell[bindingB.Id], signatureB.OrientationSign, transform.Determinant.Sign);
                    ShellPointContainmentReport bAgainstA = ExactMeshPenetrationValidator.ClassifyPointAgainstPreparedShell(
                        pointB, prepared.TrianglesByShell[bindingA.Id], signatureA.OrientationSign, transform.Determinant.Sign);
                    var evidence = new ShellNestingPairEvidence(bindingA.Id, bindingB.Id, aAgainstB, bAgainstA);
                    pairEvidence.Add(evidence);

                    if (aAgainstB.Status == CertificationStatus.CertifiedInvalid ||
                        bAgainstA.Status == CertificationStatus.CertifiedInvalid)
                    {
                        diagnostics.Add("Exact shell-relative winding contradiction for " + bindingA.Id + " / " + bindingB.Id +
                            ": " + aAgainstB.Diagnostic + " | " + bAgainstA.Diagnostic);
                        return new ShellNestingReport(CertificationStatus.CertifiedInvalid, shellResults, pairEvidence, diagnostics);
                    }
                    if (aAgainstB.Status != CertificationStatus.CertifiedValid ||
                        bAgainstA.Status != CertificationStatus.CertifiedValid)
                    {
                        diagnostics.Add("Pairwise shell relation is unresolved for " + bindingA.Id + " / " + bindingB.Id +
                            ": " + aAgainstB.Diagnostic + " | " + bAgainstA.Diagnostic);
                        return new ShellNestingReport(CertificationStatus.Unknown, shellResults, pairEvidence, diagnostics);
                    }

                    bool aInsideB = aAgainstB.Kind == ShellPointContainmentKind.InsideShell;
                    bool bInsideA = bAgainstA.Kind == ShellPointContainmentKind.InsideShell;
                    if (aInsideB && bInsideA)
                    {
                        diagnostics.Add("Mutual shell containment is impossible for disjoint closed boundaries: " + bindingA.Id + " / " + bindingB.Id + ".");
                        return new ShellNestingReport(CertificationStatus.CertifiedInvalid, shellResults, pairEvidence, diagnostics);
                    }
                    if (aInsideB) contains[bindingA.Id].Add(bindingB.Id);
                    if (bInsideA) contains[bindingB.Id].Add(bindingA.Id);
                }
            }

            // Check transitivity before deriving immediate parents.
            for (int i = 0; i < count; i++)
            {
                ShellId a = expectation.Bindings[i].Id;
                foreach (ShellId b in contains[a])
                {
                    foreach (ShellId c in contains[b])
                    {
                        if (a == c || !contains[a].Contains(c))
                        {
                            diagnostics.Add("Pairwise containment matrix is cyclic or non-transitive: " + a + " inside " + b + " inside " + c + ".");
                            return new ShellNestingReport(CertificationStatus.CertifiedInvalid, shellResults, pairEvidence, diagnostics);
                        }
                    }
                }
            }

            var actualParents = new Dictionary<ShellId, ShellId?>();
            for (int i = 0; i < count; i++)
            {
                ShellId shell = expectation.Bindings[i].Id;
                var immediate = new List<ShellId>();
                foreach (ShellId candidateParent in contains[shell])
                {
                    bool hasCloserContainer = false;
                    foreach (ShellId intermediate in contains[shell])
                    {
                        if (intermediate != candidateParent && contains[intermediate].Contains(candidateParent))
                        { hasCloserContainer = true; break; }
                    }
                    if (!hasCloserContainer) immediate.Add(candidateParent);
                }
                if (immediate.Count > 1)
                {
                    diagnostics.Add("Shell " + shell + " has more than one immediate containing parent.");
                    return new ShellNestingReport(CertificationStatus.CertifiedInvalid, shellResults, pairEvidence, diagnostics);
                }
                actualParents.Add(shell, immediate.Count == 0 ? (ShellId?)null : immediate[0]);
            }

            for (int i = 0; i < count; i++)
            {
                ShellNestingBinding binding = expectation.Bindings[i];
                ShellId id = binding.Id;
                ShellId? parent = actualParents[id];
                int depth = 0;
                var chain = new HashSet<ShellId>();
                ShellId current = id;
                while (actualParents[current].HasValue)
                {
                    if (!chain.Add(current))
                    {
                        diagnostics.Add("Derived parent forest contains a cycle at " + current + ".");
                        return new ShellNestingReport(CertificationStatus.CertifiedInvalid, shellResults, pairEvidence, diagnostics);
                    }
                    current = actualParents[current].Value;
                    depth = checked(depth + 1);
                }
                if (chain.Contains(current))
                {
                    diagnostics.Add("Derived parent forest contains a cycle at " + current + ".");
                    return new ShellNestingReport(CertificationStatus.CertifiedInvalid, shellResults, pairEvidence, diagnostics);
                }

                int expectedDepth;
                string expectedDepthDiagnostic;
                if (!expectation.TryGetExpectedDepth(id, out expectedDepth, out expectedDepthDiagnostic))
                {
                    diagnostics.Add(expectedDepthDiagnostic);
                    return new ShellNestingReport(CertificationStatus.CertifiedInvalid, shellResults, pairEvidence, diagnostics);
                }
                MeshShellTopologySignature signature = prepared.SignaturesByShell[id];
                int expectedOrientation = (depth & 1) == 0 ? 1 : -1;
                if (binding.ExpectedParentShellId != parent || expectedDepth != depth ||
                    binding.ExpectedGenus != signature.Genus || signature.OrientationSign != expectedOrientation)
                {
                    diagnostics.Add("Shell contract mismatch for " + id + ": expectedParent=" +
                        (binding.ExpectedParentShellId.HasValue ? binding.ExpectedParentShellId.Value.ToString() : "<root>") +
                        ", actualParent=" + (parent.HasValue ? parent.Value.ToString() : "<root>") +
                        ", expectedDepth=" + expectedDepth + ", actualDepth=" + depth +
                        ", genus=" + signature.Genus + "/" + binding.ExpectedGenus +
                        ", orientation=" + signature.OrientationSign + "/" + expectedOrientation + ".");
                    return new ShellNestingReport(CertificationStatus.CertifiedInvalid, shellResults, pairEvidence, diagnostics);
                }
                shellResults.Add(new ShellNestingShellResult(id, signature, parent, depth));
            }

            diagnostics.Add("Persistent ShellId bindings, exact connected-shell topology, strict boundary separation, complete pairwise containment matrix and immediate-parent forest are certified.");
            return new ShellNestingReport(CertificationStatus.CertifiedValid, shellResults, pairEvidence, diagnostics);
        }

        internal static bool TryPrepare(HalfEdgeMesh mesh, ExactAffineTransform3 transform,
            ShellNestingExpectation expectation, out ShellNestingPreparedData prepared,
            out CertificationStatus status, out string diagnostic,
            long maximumSelfIntersectionPairs = 2000000L)
        {
            if (maximumSelfIntersectionPairs < 1L)
                throw new ArgumentOutOfRangeException(nameof(maximumSelfIntersectionPairs));
            prepared = null;
            status = CertificationStatus.Unknown;
            diagnostic = string.Empty;
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            if (expectation == null) { diagnostic = "Authoritative ShellId ↔ FaceIds map is missing."; return false; }
            if (transform.Determinant.IsZero)
            {
                status = CertificationStatus.CertifiedInvalid;
                diagnostic = "A singular affine transform collapses the SolidRegion.";
                return false;
            }

            MeshTopologyExpectation topologyExpectation;
            if (!expectation.TryBuildTopologyExpectation(out topologyExpectation, out diagnostic))
            { status = CertificationStatus.CertifiedInvalid; return false; }

            Dictionary<ShellId, HashSet<int>> faceIndicesByShell;
            if (!expectation.TryResolveFaceIndices(mesh, out faceIndicesByShell, out diagnostic))
            { status = CertificationStatus.Unknown; return false; }

            TopologyValidationReport halfEdge = HalfEdgeTopologyValidator.Validate(mesh, requireClosed: false);
            if (!halfEdge.IsValid)
            {
                status = CertificationStatus.CertifiedInvalid;
                diagnostic = "Half-edge structural validation failed: " + halfEdge.ToSummary();
                return false;
            }

            ExactMeshTopologyReport topology = ExactMeshTopologyValidator.Validate(mesh, topologyExpectation);
            if (topology.Status != CertificationStatus.CertifiedValid)
            {
                status = topology.Status;
                diagnostic = "Exact shell topology failed: " + topology.Summary;
                return false;
            }

            var signatures = new Dictionary<ShellId, MeshShellTopologySignature>();
            for (int i = 0; i < expectation.Bindings.Count; i++)
            {
                ShellNestingBinding binding = expectation.Bindings[i];
                MeshShellTopologySignature match = null;
                for (int s = 0; s < topology.Shells.Count; s++)
                {
                    if (SameFaceSet(binding.FaceIds, topology.Shells[s].FaceIds))
                    { match = topology.Shells[s]; break; }
                }
                if (match == null)
                {
                    status = CertificationStatus.CertifiedInvalid;
                    diagnostic = "The face set bound to " + binding.Id + " is not exactly one connected shell component.";
                    return false;
                }
                signatures.Add(binding.Id, match);
            }
            if (signatures.Count != topology.Shells.Count)
            {
                status = CertificationStatus.CertifiedInvalid;
                diagnostic = "The authoritative ShellId count does not match the exact connected-component count.";
                return false;
            }

            ExactMeshIntersectionReport selfIntersection = TriangleMeshIntersectionValidator.ValidateCertified(
                mesh, maximumSelfIntersectionPairs);
            if (selfIntersection.Status != CertificationStatus.CertifiedValid)
            {
                status = selfIntersection.Status;
                diagnostic = "Exact self-intersection / inter-shell boundary separation gate failed: " +
                    selfIntersection.Status + "; " + selfIntersection.Diagnostic;
                return false;
            }

            var allTriangles = new List<ExactMeshTriangleCell>();
            string triangulationError;
            if (!ExactMeshPenetrationValidator.TryTriangulate(mesh, transform, allTriangles, out triangulationError))
            {
                status = CertificationStatus.Unknown;
                diagnostic = "Exact shell triangulation is unresolved: " + triangulationError;
                return false;
            }

            var trianglesByShell = new Dictionary<ShellId, List<ExactMeshTriangleCell>>();
            for (int i = 0; i < expectation.Bindings.Count; i++)
                trianglesByShell.Add(expectation.Bindings[i].Id, new List<ExactMeshTriangleCell>());
            for (int i = 0; i < allTriangles.Count; i++)
            {
                ExactMeshTriangleCell triangle = allTriangles[i];
                ShellId owner = default(ShellId);
                bool found = false;
                foreach (KeyValuePair<ShellId, HashSet<int>> entry in faceIndicesByShell)
                {
                    if (entry.Value.Contains(triangle.FaceIndex))
                    { owner = entry.Key; found = true; break; }
                }
                if (!found)
                {
                    status = CertificationStatus.CertifiedInvalid;
                    diagnostic = "Triangulated face index " + triangle.FaceIndex + " has no ShellId owner.";
                    return false;
                }
                trianglesByShell[owner].Add(triangle);
            }
            foreach (KeyValuePair<ShellId, List<ExactMeshTriangleCell>> entry in trianglesByShell)
            {
                if (entry.Value.Count == 0)
                {
                    status = CertificationStatus.Unknown;
                    diagnostic = "Shell " + entry.Key + " has no certified triangle witnesses.";
                    return false;
                }
            }

            prepared = new ShellNestingPreparedData
            {
                Topology = topology,
                SignaturesByShell = signatures,
                TrianglesByShell = trianglesByShell
            };
            status = CertificationStatus.CertifiedValid;
            diagnostic = "Shell map, exact topology, self-intersection gate and exact triangulation are prepared.";
            return true;
        }

        private static bool SameFaceSet(IReadOnlyList<TopologyId> expected, IReadOnlyList<TopologyId> actual)
        {
            if (expected.Count != actual.Count) return false;
            var values = new HashSet<TopologyId>();
            for (int i = 0; i < expected.Count; i++) values.Add(expected[i]);
            for (int i = 0; i < actual.Count; i++) if (!values.Remove(actual[i])) return false;
            return values.Count == 0;
        }
    }
}
