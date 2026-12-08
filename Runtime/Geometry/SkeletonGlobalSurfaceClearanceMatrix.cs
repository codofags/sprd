using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum SkeletonSurfaceComponentKind
    {
        BranchPatch = 0,
        SweepSpan = 1
    }

    /// <summary>
    /// One immutable pre-weld surface component participating in the global surface matrix.
    /// Interface bands preserve the exact cyclic vertex sequence of a graph-port boundary loop
    /// (junctionId + spanId). The analyzer validates that sequence against a real mesh boundary.
    /// </summary>
    public sealed class SkeletonSurfaceClearanceComponent
    {
        private readonly Dictionary<string, TopologyId[]> interfaceBands =
            new Dictionary<string, TopologyId[]>(StringComparer.Ordinal);

        public string Id { get; private set; }
        public SkeletonSurfaceComponentKind Kind { get; private set; }
        public HalfEdgeMesh Mesh { get; private set; }
        public int InterfaceBandCount { get { return interfaceBands.Count; } }

        public SkeletonSurfaceClearanceComponent(string id, SkeletonSurfaceComponentKind kind, HalfEdgeMesh mesh)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A surface component ID is required.", nameof(id));
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            Id = id;
            Kind = kind;
            Mesh = mesh;
        }

        public void AddInterfaceBand(string connectionKey, IEnumerable<TopologyId> vertices)
        {
            if (string.IsNullOrWhiteSpace(connectionKey)) throw new ArgumentException("An interface connection key is required.", nameof(connectionKey));
            if (vertices == null) throw new ArgumentNullException(nameof(vertices));
            var unique = new HashSet<TopologyId>();
            var ordered = new List<TopologyId>();
            foreach (TopologyId id in vertices)
            {
                if (!id.IsValid) continue;
                if (!unique.Add(id))
                    throw new ArgumentException("An interface boundary loop cannot contain duplicate topology vertex IDs.", nameof(vertices));
                ordered.Add(id);
            }
            if (ordered.Count < 3) throw new ArgumentException("An interface band must contain at least three valid topology vertex IDs.", nameof(vertices));
            if (interfaceBands.ContainsKey(connectionKey))
                throw new InvalidOperationException("Duplicate interface band '" + connectionKey + "' on component '" + Id + "'.");
            // Preserve the cyclic boundary order. It is used to verify that this declaration is
            // exactly one mesh boundary loop rather than an arbitrary exclusion-vertex cloud.
            interfaceBands.Add(connectionKey, ordered.ToArray());
        }

        internal IEnumerable<string> GetInterfaceKeys() { return interfaceBands.Keys; }

        internal bool TryGetInterfaceBand(string connectionKey, out TopologyId[] vertices)
        {
            return interfaceBands.TryGetValue(connectionKey, out vertices);
        }
    }

    public sealed class SkeletonSurfaceClearanceMatrixPair
    {
        public string ComponentAId { get; private set; }
        public SkeletonSurfaceComponentKind ComponentAKind { get; private set; }
        public string ComponentBId { get; private set; }
        public SkeletonSurfaceComponentKind ComponentBKind { get; private set; }
        public int SharedInterfaceCount { get; private set; }
        public TriangleMeshClearanceReport Report { get; private set; }

        internal SkeletonSurfaceClearanceMatrixPair(SkeletonSurfaceClearanceComponent a,
            SkeletonSurfaceClearanceComponent b, int sharedInterfaceCount, TriangleMeshClearanceReport report)
        {
            ComponentAId = a.Id;
            ComponentAKind = a.Kind;
            ComponentBId = b.Id;
            ComponentBKind = b.Kind;
            SharedInterfaceCount = sharedInterfaceCount;
            Report = report ?? throw new ArgumentNullException(nameof(report));
        }

        public string ToSummary()
        {
            return ComponentAKind + ":" + ComponentAId + "<->" + ComponentBKind + ":" + ComponentBId +
                "; sharedInterfaces=" + SharedInterfaceCount + "; " + Report.ToSummary();
        }
    }

    public sealed class SkeletonSurfaceClearanceMatrixReport
    {
        private readonly List<SkeletonSurfaceClearanceMatrixPair> pairs;
        public int ComponentCount { get; private set; }
        public IReadOnlyList<SkeletonSurfaceClearanceMatrixPair> Pairs { get { return pairs.AsReadOnly(); } }
        public int ClearPairCount { get; private set; }
        public int ConnectedInterfacePairCount { get; private set; }
        public int InsufficientPairCount { get; private set; }
        public int AtRiskPairCount { get; private set; }
        /// <summary>True when every pair is either independently clearance-certified or a declared connection.</summary>
        public bool IsSatisfied { get
        {
            return ComponentCount >= 2 &&
                pairs.Count == ClearPairCount + ConnectedInterfacePairCount;
        } }
        /// <summary>True only when every pair has an independent numerical clearance certificate.</summary>
        public bool IsClear { get { return ComponentCount >= 2 && pairs.Count == ClearPairCount; } }

        internal SkeletonSurfaceClearanceMatrixReport(int componentCount, List<SkeletonSurfaceClearanceMatrixPair> pairs)
        {
            ComponentCount = componentCount;
            this.pairs = pairs ?? throw new ArgumentNullException(nameof(pairs));
            for (int i = 0; i < pairs.Count; i++)
            {
                switch (pairs[i].Report.Status)
                {
                    case TriangleMeshClearanceStatus.Clear: ClearPairCount++; break;
                    case TriangleMeshClearanceStatus.ConnectedInterface: ConnectedInterfacePairCount++; break;
                    case TriangleMeshClearanceStatus.Insufficient: InsufficientPairCount++; break;
                    default: AtRiskPairCount++; break;
                }
            }
        }

        public string ToSummary()
        {
            return "components=" + ComponentCount + "; pairs=" + pairs.Count + "; clear=" + ClearPairCount +
                "; connectedInterfaces=" + ConnectedInterfacePairCount +
                "; insufficient=" + InsufficientPairCount + "; atRisk=" + AtRiskPairCount;
        }
    }

    /// <summary>
    /// Enumerates every unordered pair of pre-weld surface components. Independent component pairs
    /// must satisfy the full requested clearance. A BranchPatch<->SweepSpan pair with one exact
    /// shared graph-port key excludes only faces incident to the exact boundary-loop vertex band,
    /// then runs the same numerical clearance proof on all remaining surface triangles. It receives
    /// ConnectedInterface only when that residual-surface proof passes; the joint itself remains
    /// subject to weld/manifold/seam/assembled-intersection gates.
    /// </summary>
    public static class SkeletonGlobalSurfaceClearanceMatrixAnalyzer
    {
        public static string PortConnectionKey(string junctionId, string spanId)
        {
            if (string.IsNullOrWhiteSpace(junctionId)) throw new ArgumentException("Junction ID is required.", nameof(junctionId));
            if (string.IsNullOrWhiteSpace(spanId)) throw new ArgumentException("Span ID is required.", nameof(spanId));
            return junctionId + "\u001f" + spanId;
        }

        public static SkeletonSurfaceClearanceMatrixReport Analyze(
            IList<SkeletonSurfaceClearanceComponent> components, float minimumClearance = 0.05f)
        {
            if (components == null) throw new ArgumentNullException(nameof(components));
            if (float.IsNaN(minimumClearance) || float.IsInfinity(minimumClearance) || minimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(minimumClearance));
            if (components.Count < 2) throw new ArgumentException("At least two surface components are required.", nameof(components));

            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] == null) throw new ArgumentException("Surface component " + i + " is null.", nameof(components));
                string identity = components[i].Kind + "\u001f" + components[i].Id;
                if (!ids.Add(identity)) throw new ArgumentException("Duplicate surface component identity '" + identity + "'.", nameof(components));
            }

            var pairs = new List<SkeletonSurfaceClearanceMatrixPair>(components.Count * (components.Count - 1) / 2);
            for (int aIndex = 0; aIndex < components.Count; aIndex++)
            {
                SkeletonSurfaceClearanceComponent a = components[aIndex];
                for (int bIndex = aIndex + 1; bIndex < components.Count; bIndex++)
                    pairs.Add(AnalyzePair(a, components[bIndex], minimumClearance));
            }
            return new SkeletonSurfaceClearanceMatrixReport(components.Count, pairs);
        }

        /// <summary>
        /// Checks a not-yet-registered candidate against every already registered independent
        /// component. Existing-existing pairs are not recomputed for every port correspondence.
        /// The same exact connection-key interface rules as the final matrix are applied.
        /// </summary>
        public static SkeletonSurfaceClearanceMatrixReport AnalyzeCandidateAgainstExisting(
            IList<SkeletonSurfaceClearanceComponent> existingComponents,
            SkeletonSurfaceClearanceComponent candidate, float minimumClearance = 0.05f)
        {
            if (existingComponents == null) throw new ArgumentNullException(nameof(existingComponents));
            if (candidate == null) throw new ArgumentNullException(nameof(candidate));
            if (float.IsNaN(minimumClearance) || float.IsInfinity(minimumClearance) || minimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(minimumClearance));
            if (existingComponents.Count == 0)
                throw new ArgumentException("At least one registered component is required.", nameof(existingComponents));

            var ids = new HashSet<string>(StringComparer.Ordinal);
            string candidateIdentity = candidate.Kind + "\u001f" + candidate.Id;
            ids.Add(candidateIdentity);
            for (int i = 0; i < existingComponents.Count; i++)
            {
                SkeletonSurfaceClearanceComponent existing = existingComponents[i];
                if (existing == null) throw new ArgumentException("Registered component " + i + " is null.", nameof(existingComponents));
                string identity = existing.Kind + "\u001f" + existing.Id;
                if (!ids.Add(identity)) throw new ArgumentException("Duplicate candidate/registered component identity '" + identity + "'.");
            }

            var pairs = new List<SkeletonSurfaceClearanceMatrixPair>(existingComponents.Count);
            for (int i = 0; i < existingComponents.Count; i++)
                pairs.Add(AnalyzePair(existingComponents[i], candidate, minimumClearance));
            return new SkeletonSurfaceClearanceMatrixReport(existingComponents.Count + 1, pairs);
        }

        private static SkeletonSurfaceClearanceMatrixPair AnalyzePair(
            SkeletonSurfaceClearanceComponent a, SkeletonSurfaceClearanceComponent b, float minimumClearance)
        {
            int sharedInterfaces = 0;
            string sharedKey = null;
            TopologyId[] interfaceVerticesA = null;
            TopologyId[] interfaceVerticesB = null;
            foreach (string key in a.GetInterfaceKeys())
            {
                if (!b.TryGetInterfaceBand(key, out TopologyId[] bandB)) continue;
                sharedInterfaces++;
                sharedKey = key;
                if (!a.TryGetInterfaceBand(key, out interfaceVerticesA)) interfaceVerticesA = null;
                interfaceVerticesB = bandB;
            }

            if (sharedInterfaces > 0)
            {
                bool isBranchSweepPair =
                    (a.Kind == SkeletonSurfaceComponentKind.BranchPatch && b.Kind == SkeletonSurfaceComponentKind.SweepSpan) ||
                    (b.Kind == SkeletonSurfaceComponentKind.BranchPatch && a.Kind == SkeletonSurfaceComponentKind.SweepSpan);
                if (!isBranchSweepPair || sharedInterfaces != 1)
                {
                    TriangleMeshClearanceReport invalidInterface = TriangleMeshClearanceValidator.CreateAtRisk(
                        minimumClearance,
                        "A shared port key was declared by an unsupported component-kind pair or more than one shared connection. Only one BranchPatch<->SweepSpan port interface is valid.");
                    return new SkeletonSurfaceClearanceMatrixPair(a, b, sharedInterfaces, invalidInterface);
                }

                if (string.IsNullOrEmpty(sharedKey) || interfaceVerticesA == null || interfaceVerticesB == null ||
                    interfaceVerticesA.Length < 3 || interfaceVerticesB.Length < 3)
                {
                    TriangleMeshClearanceReport missingBand = TriangleMeshClearanceValidator.CreateAtRisk(
                        minimumClearance,
                        "A declared BranchPatch<->SweepSpan connection is missing one or both exact port-boundary vertex bands.");
                    return new SkeletonSurfaceClearanceMatrixPair(a, b, sharedInterfaces, missingBand);
                }

                bool boundaryAValid = IsExactBoundaryLoop(a.Mesh, interfaceVerticesA, out string boundaryErrorA);
                bool boundaryBValid = IsExactBoundaryLoop(b.Mesh, interfaceVerticesB, out string boundaryErrorB);
                if (!boundaryAValid || !boundaryBValid)
                {
                    TriangleMeshClearanceReport invalidBand = TriangleMeshClearanceValidator.CreateAtRisk(
                        minimumClearance,
                        "A declared connection band must match exactly one complete boundary loop on each component. A=" +
                            boundaryErrorA + "; B=" + boundaryErrorB);
                    return new SkeletonSurfaceClearanceMatrixPair(a, b, sharedInterfaces, invalidBand);
                }

                // Exclude only faces incident to the exact boundary-loop vertices on both sides.
                // All remaining triangles on the same two connected components still participate
                // in the ordinary minimum-clearance proof. A close approach away from this local
                // topological port band therefore remains Insufficient/AtRisk and blocks assembly.
                TriangleMeshClearanceReport residualClearance = TriangleMeshClearanceValidator.Analyze(
                    a.Mesh, b.Mesh, interfaceVerticesA, interfaceVerticesB, minimumClearance);

                if (residualClearance.Status == TriangleMeshClearanceStatus.Clear)
                {
                    string diagnostic = "The components share exactly one declared graph-port connection. Only faces incident to the exact port-boundary vertex loops are excluded; all remaining surface triangles were clearance-checked. The local joint still requires boundary-loop welding, closed-manifold, seam-continuity, and assembled-mesh self-intersection gates.";
                    TriangleMeshClearanceReport connectedInterface = TriangleMeshClearanceValidator.CreateConnectedInterface(
                        minimumClearance, diagnostic, residualClearance);
                    return new SkeletonSurfaceClearanceMatrixPair(a, b, sharedInterfaces, connectedInterface);
                }

                // Preserve the numerical failure report and witnesses. The pair is graph-connected,
                // but a remote or non-interface portion of the surfaces failed its clearance gate.
                return new SkeletonSurfaceClearanceMatrixPair(a, b, sharedInterfaces, residualClearance);
            }

            TriangleMeshClearanceReport report = TriangleMeshClearanceValidator.Analyze(
                a.Mesh, b.Mesh, null, null, minimumClearance);
            return new SkeletonSurfaceClearanceMatrixPair(a, b, 0, report);
        }
        private static bool IsExactBoundaryLoop(HalfEdgeMesh mesh, TopologyId[] declaredVertices, out string diagnostic)
        {
            diagnostic = string.Empty;
            if (mesh == null || declaredVertices == null || declaredVertices.Length < 3)
            {
                diagnostic = "Mesh or declared vertex band is missing.";
                return false;
            }

            List<BoundaryLoop> loops = mesh.GetBoundaryLoops(out string loopError);
            if (loops == null)
            {
                diagnostic = "Boundary loops could not be read: " + loopError;
                return false;
            }

            var declared = new HashSet<TopologyId>(declaredVertices);
            if (declared.Count != declaredVertices.Length)
            {
                diagnostic = "Declared band contains duplicate vertex identities.";
                return false;
            }

            for (int i = 0; i < loops.Count; i++)
            {
                BoundaryLoop loop = loops[i];
                if (loop.VertexIds == null || loop.VertexIds.Count != declaredVertices.Length) continue;
                if (SameCyclicSequence(declaredVertices, loop.VertexIds)) return true;
            }

            diagnostic = "Declared band does not match any complete boundary loop in cyclic order (declared=" +
                declaredVertices.Length + "; loops=" + loops.Count + ").";
            return false;
        }

        private static bool SameCyclicSequence(IEnumerable<TopologyId> expected, IEnumerable<TopologyId> actual)
        {
            if (expected == null || actual == null) return false;
            var expectedList = new List<TopologyId>(expected);
            var actualList = new List<TopologyId>(actual);
            if (expectedList.Count != actualList.Count || expectedList.Count < 3) return false;
            int count = expectedList.Count;
            for (int offset = 0; offset < count; offset++)
            {
                bool forward = true;
                bool reverse = true;
                for (int i = 0; i < count; i++)
                {
                    if (!expectedList[i].Equals(actualList[(offset + i) % count])) forward = false;
                    int reverseIndex = (offset - i + count) % count;
                    if (!expectedList[i].Equals(actualList[reverseIndex])) reverse = false;
                    if (!forward && !reverse) break;
                }
                if (forward || reverse) return true;
            }
            return false;
        }

    }
}
