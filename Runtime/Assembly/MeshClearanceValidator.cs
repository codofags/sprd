using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>One triangle intersection or minimum-distance violation between two assembly modules.</summary>
    public sealed class MeshClearanceIssue
    {
        public string NodeA { get; private set; }
        public string NodeB { get; private set; }
        public string MeshA { get; private set; }
        public string MeshB { get; private set; }
        public int TriangleA { get; private set; }
        public int TriangleB { get; private set; }
        public Vector3 ApproximatePoint { get; private set; }
        public float MeasuredDistance { get; private set; }
        public float RequiredDistance { get; private set; }
        public bool IsIntersection { get { return MeasuredDistance <= 0f; } }

        internal MeshClearanceIssue(string nodeA, string nodeB, string meshA, string meshB,
            int triangleA, int triangleB, Vector3 point, float measuredDistance = 0f,
            float requiredDistance = 0f)
        {
            NodeA = nodeA;
            NodeB = nodeB;
            MeshA = meshA;
            MeshB = meshB;
            TriangleA = triangleA;
            TriangleB = triangleB;
            ApproximatePoint = point;
            MeasuredDistance = measuredDistance;
            RequiredDistance = requiredDistance;
        }

        public override string ToString()
        {
            string reason = IsIntersection ? "intersection" :
                "clearance " + MeasuredDistance.ToString("G6") + " < required " + RequiredDistance.ToString("G6");
            return NodeA + "/" + MeshA + "[tri " + TriangleA + "] <-> " +
                NodeB + "/" + MeshB + "[tri " + TriangleB + "] " + reason + " near " + ApproximatePoint;
        }
    }

    /// <summary>Result of broad-phase AABB and narrow-phase triangle intersection/distance checks.</summary>
    public sealed class MeshClearanceReport
    {
        private readonly List<MeshClearanceIssue> issues;
        public IReadOnlyList<MeshClearanceIssue> Issues { get { return issues.AsReadOnly(); } }
        public bool IsValid { get { return issues.Count == 0; } }
        public int ModulePairsTested { get; private set; }
        public int TrianglePairsTested { get; private set; }
        /// <summary>World-space module pairs surviving the X-axis sweep window before Y/Z AABB rejection.</summary>
        public int BroadPhasePairCandidates { get; private set; }

        internal MeshClearanceReport(IList<MeshClearanceIssue> source, int modulePairs, int trianglePairs,
            int broadPhasePairCandidates = 0)
        {
            issues = source == null ? new List<MeshClearanceIssue>() : new List<MeshClearanceIssue>(source);
            ModulePairsTested = modulePairs;
            TrianglePairsTested = trianglePairs;
            BroadPhasePairCandidates = broadPhasePairCandidates;
        }

        public string ToSummary()
        {
            return "Mesh clearance " + (IsValid ? "valid" : "failed") + ": " + ModulePairsTested +
                " module pairs, " + TrianglePairsTested + " triangle pairs tested, " +
                issues.Count + " violation(s).";
        }

        public string ToDetailedSummary()
        {
            if (issues.Count == 0) return ToSummary();
            List<string> lines = new List<string>(issues.Count + 1) { ToSummary() };
            for (int i = 0; i < issues.Count; i++) lines.Add(issues[i].ToString());
            return string.Join(Environment.NewLine, lines.ToArray());
        }
    }

    /// <summary>Mesh input in the owning assembly node's final world transform.</summary>
    public sealed class MeshClearanceMeshSource
    {
        public string NodeId { get; private set; }
        public Mesh Mesh { get; private set; }
        public Matrix4x4 LocalToWorld { get; private set; }

        public MeshClearanceMeshSource(string nodeId, Mesh mesh, Matrix4x4 localToWorld)
        {
            if (string.IsNullOrEmpty(nodeId)) throw new ArgumentException("A mesh source requires a node ID.", nameof(nodeId));
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            NodeId = nodeId;
            Mesh = mesh;
            LocalToWorld = localToWorld;
        }
    }


    /// <summary>Pair-specific clearance and an optional local contact zone already transformed to world space.</summary>
    public sealed class MeshClearancePairPolicy
    {
        public float MinimumClearance { get; }
        public Bounds? AllowedContactBounds { get; }
        public MeshClearancePairPolicy(float minimumClearance, Bounds? allowedContactBounds = null)
        {
            if (float.IsNaN(minimumClearance) || float.IsInfinity(minimumClearance) || minimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(minimumClearance));
            MinimumClearance = minimumClearance; AllowedContactBounds = allowedContactBounds;
        }
    }

    /// <summary>
    /// Validates real generated module meshes. Ordinary socket/bulkhead ancestor pairs remain
    /// governed by their mating contract. WeaponMount parent/child pairs are also checked because
    /// underwing payloads can collide with wing-owned structures; only contact with the explicit
    /// wing pylon mesh inside the declared mount zone is accepted. Unrelated pairs use triangle tests.
    /// </summary>
    public static class MeshClearanceValidator
    {
        public const float DefaultTolerance = 0.0001f;
        private const int MaximumIssuesPerModulePair = 4;

        private struct TriangleRef
        {
            public Vector3 A, B, C;
            public Bounds Bounds;
            public string NodeId;
            public string MeshName;
            public int TriangleIndex;
        }

        private sealed class ModuleTriangles
        {
            public string NodeId;
            public List<TriangleRef> Triangles = new List<TriangleRef>();
            public Bounds Bounds;
            public bool HasBounds;
        }

        public static MeshClearanceReport Validate(AssemblyPlan plan,
            IList<MeshClearanceMeshSource> sources, float tolerance = DefaultTolerance)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            if (!IsFinite(tolerance) || tolerance <= 0f)
                throw new ArgumentOutOfRangeException(nameof(tolerance));

            Dictionary<string, ModuleTriangles> modules = new Dictionary<string, ModuleTriangles>(StringComparer.Ordinal);
            for (int i = 0; i < sources.Count; i++)
            {
                MeshClearanceMeshSource source = sources[i];
                if (source == null || source.Mesh == null || string.IsNullOrEmpty(source.NodeId)) continue;
                ModuleTriangles module;
                if (!modules.TryGetValue(source.NodeId, out module))
                {
                    module = new ModuleTriangles { NodeId = source.NodeId };
                    modules.Add(source.NodeId, module);
                }
                AppendTriangles(module, source, tolerance);
            }

            List<ModuleTriangles> orderedModules = new List<ModuleTriangles>(modules.Values);
            orderedModules.Sort(delegate(ModuleTriangles a, ModuleTriangles b)
            {
                return string.CompareOrdinal(a.NodeId, b.NodeId);
            });

            Dictionary<string, Matrix4x4> nodeToRoot = new Dictionary<string, Matrix4x4>(StringComparer.Ordinal);
            BuildNodeMatrices(plan.Root, Matrix4x4.identity, nodeToRoot);
            List<MeshClearanceIssue> issues = new List<MeshClearanceIssue>();
            int modulePairsTested = 0;
            int trianglePairsTested = 0;
            for (int i = 0; i < orderedModules.Count; i++)
            {
                ModuleTriangles a = orderedModules[i];
                if (!a.HasBounds || a.Triangles.Count == 0) continue;
                for (int j = i + 1; j < orderedModules.Count; j++)
                {
                    ModuleTriangles b = orderedModules[j];
                    if (!b.HasBounds || b.Triangles.Count == 0) continue;
                    AssemblyConnection surfaceConnection = FindSurfaceConnection(plan, a.NodeId, b.NodeId);
                    string mountParentNodeId;
                    string mountChildNodeId;
                    ShipMountSlot weaponMountSlot;
                    bool weaponMountPair = TryFindDirectWeaponMount(plan, a.NodeId, b.NodeId,
                        out mountParentNodeId, out mountChildNodeId, out weaponMountSlot);
                    bool ancestorPair = IsAncestor(plan, a.NodeId, b.NodeId) || IsAncestor(plan, b.NodeId, a.NodeId);
                    // Keep ordinary mating pairs excluded, but explicitly validate wing-mounted
                    // ordnance against the wing. Otherwise the lower Twin-X blade is never tested
                    // against the payload because it is an ancestor pair in the assembly tree.
                    if (ancestorPair && surfaceConnection == null && !weaponMountPair) continue;
                    if (!BoundsOverlap(a.Bounds, b.Bounds, tolerance)) continue;
                    Bounds? allowedWorld = null;
                    string allowedContactNodeId = null;
                    const string allowedContactMeshPrefix = "Wing_Pylon_";
                    if (surfaceConnection != null && surfaceConnection.HasAllowedIntersectionBounds)
                    {
                        Matrix4x4 parentMatrix;
                        if (nodeToRoot.TryGetValue(surfaceConnection.ParentNodeId, out parentMatrix))
                            allowedWorld = AssemblyMath.TransformBounds(surfaceConnection.AllowedIntersectionBoundsInParent, parentMatrix);
                    }
                    else if (weaponMountPair && weaponMountSlot != null && weaponMountSlot.HasAllowedIntersectionBounds)
                    {
                        Matrix4x4 parentMatrix;
                        if (nodeToRoot.TryGetValue(mountParentNodeId, out parentMatrix))
                        {
                            allowedWorld = AssemblyMath.TransformBounds(
                                weaponMountSlot.AllowedIntersectionBounds, parentMatrix);
                            // Mount permission is intentionally narrower at mesh level than at
                            // envelope level: only physical contact with the pylon is accepted.
                            // An overlap with Wing_TwinX_Lower/Upper or Wing_MainShell remains fatal.
                            allowedContactNodeId = mountParentNodeId;
                        }
                    }
                    modulePairsTested++;
                    trianglePairsTested += CheckModulePair(a, b, tolerance, issues, allowedWorld,
                        allowedContactNodeId, weaponMountPair ? allowedContactMeshPrefix : null);
                }
            }
            return new MeshClearanceReport(issues, modulePairsTested, trianglePairsTested);
        }

        /// <summary>
        /// Validates meshes whose LocalToWorld matrices already contain their complete exact-affine
        /// placement. No AssemblyPlan hierarchy transform is applied. Exemptions must be explicit
        /// pair keys; all other pairs are checked by the same triangle narrow phase as Validate().
        /// </summary>
        public static MeshClearanceReport ValidateWorldSpace(IList<MeshClearanceMeshSource> sources,
            ISet<string> exemptPairKeys, float tolerance = DefaultTolerance)
        {
            return ValidateWorldSpace(sources, exemptPairKeys, 0f, tolerance);
        }

        /// <summary>
        /// Validates intersections and a positive surface-to-surface distance. A pair is invalid
        /// when its measured triangle distance is smaller than minimumClearance by more than tolerance.
        /// The broad phase expands by the requested clearance; the narrow phase computes exact
        /// Euclidean triangle distance from vertex/face and edge/edge feature pairs.
        /// </summary>
        public static MeshClearanceReport ValidateWorldSpace(IList<MeshClearanceMeshSource> sources,
            ISet<string> exemptPairKeys, float minimumClearance, float tolerance)
        {
            return ValidateWorldSpace(sources, exemptPairKeys, null, minimumClearance, tolerance);
        }

        public static MeshClearanceReport ValidateWorldSpace(IList<MeshClearanceMeshSource> sources,
            ISet<string> exemptPairKeys, IDictionary<string, MeshClearancePairPolicy> pairPolicies,
            float defaultMinimumClearance, float tolerance)
        {
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            if (!IsFinite(tolerance) || tolerance <= 0f) throw new ArgumentOutOfRangeException(nameof(tolerance));
            if (!IsFinite(defaultMinimumClearance) || defaultMinimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(defaultMinimumClearance));
            var modules = new Dictionary<string, ModuleTriangles>(StringComparer.Ordinal);
            for (int i = 0; i < sources.Count; i++)
            {
                MeshClearanceMeshSource source = sources[i];
                if (source == null || source.Mesh == null || string.IsNullOrEmpty(source.NodeId)) continue;
                if (!modules.TryGetValue(source.NodeId, out ModuleTriangles module))
                {
                    module = new ModuleTriangles { NodeId = source.NodeId };
                    modules.Add(source.NodeId, module);
                }
                AppendTriangles(module, source, tolerance);
            }
            var ordered = new List<ModuleTriangles>(modules.Values);
            ordered.RemoveAll(module => !module.HasBounds || module.Triangles.Count == 0);
            float maximumPairClearance = defaultMinimumClearance;
            if (pairPolicies != null)
                foreach (MeshClearancePairPolicy policy in pairPolicies.Values)
                    if (policy != null && policy.MinimumClearance > maximumPairClearance)
                        maximumPairClearance = policy.MinimumClearance;
            // Sweep-and-prune on world X. Sorting by min-X and terminating the inner scan
            // avoids visiting the full N*(N-1)/2 pair set for spatially separated assemblies.
            ordered.Sort((a, b) =>
            {
                int byMinX = a.Bounds.min.x.CompareTo(b.Bounds.min.x);
                return byMinX != 0 ? byMinX : string.CompareOrdinal(a.NodeId, b.NodeId);
            });
            var issues = new List<MeshClearanceIssue>();
            int modulePairs = 0, trianglePairs = 0, broadPhaseCandidates = 0;
            float maximumXMargin = tolerance + maximumPairClearance;
            for (int i = 0; i < ordered.Count; i++)
            {
                ModuleTriangles a = ordered[i];
                if (!a.HasBounds || a.Triangles.Count == 0) continue;
                for (int j = i + 1; j < ordered.Count; j++)
                {
                    ModuleTriangles b = ordered[j];
                    if (!b.HasBounds || b.Triangles.Count == 0) continue;
                    if (b.Bounds.min.x > a.Bounds.max.x + maximumXMargin) break;
                    broadPhaseCandidates++;
                    string pairKey = Ship.Model.FlattenedAssemblyGraph.PairKey(a.NodeId, b.NodeId);
                    if (exemptPairKeys != null && exemptPairKeys.Contains(pairKey)) continue;
                    MeshClearancePairPolicy policy = null;
                    if (pairPolicies != null) pairPolicies.TryGetValue(pairKey, out policy);
                    float pairClearance = policy == null ? defaultMinimumClearance : policy.MinimumClearance;
                    if (!BoundsOverlap(a.Bounds, b.Bounds, tolerance + pairClearance)) continue;
                    modulePairs++;
                    trianglePairs += CheckModulePair(a, b, tolerance, issues,
                        policy == null ? (Bounds?)null : policy.AllowedContactBounds, null, null, pairClearance);
                }
            }
            return new MeshClearanceReport(issues, modulePairs, trianglePairs, broadPhaseCandidates);
        }

        /// <summary>Public primitive for focused regression tests of triangle/triangle intersection.</summary>
        public static bool AreTrianglesIntersecting(Vector3 a0, Vector3 a1, Vector3 a2,
            Vector3 b0, Vector3 b1, Vector3 b2, float tolerance = DefaultTolerance)
        {
            if (!IsFinite(tolerance) || tolerance <= 0f) throw new ArgumentOutOfRangeException(nameof(tolerance));
            Bounds a = TriangleBounds(a0, a1, a2, tolerance);
            Bounds b = TriangleBounds(b0, b1, b2, tolerance);
            if (!a.Intersects(b)) return false;
            return TrianglesIntersect(a0, a1, a2, b0, b1, b2, tolerance);
        }

        /// <summary>Returns the Euclidean minimum distance between two non-degenerate triangles.</summary>
        public static float DistanceBetweenTriangles(Vector3 a0, Vector3 a1, Vector3 a2,
            Vector3 b0, Vector3 b1, Vector3 b2, float tolerance = DefaultTolerance)
        {
            if (!IsFinite(tolerance) || tolerance <= 0f) throw new ArgumentOutOfRangeException(nameof(tolerance));
            if (!IsFinite(a0) || !IsFinite(a1) || !IsFinite(a2) ||
                !IsFinite(b0) || !IsFinite(b1) || !IsFinite(b2))
                throw new ArgumentException("Triangle vertices must be finite.");
            if (TrianglesIntersect(a0, a1, a2, b0, b1, b2, tolerance)) return 0f;
            return Mathf.Sqrt(TriangleDistanceSquared(a0, a1, a2, b0, b1, b2));
        }

        private static float TriangleDistanceSquared(Vector3 a0, Vector3 a1, Vector3 a2,
            Vector3 b0, Vector3 b1, Vector3 b2)
        {
            float best = PointTriangleDistanceSquared(a0, b0, b1, b2);
            best = Mathf.Min(best, PointTriangleDistanceSquared(a1, b0, b1, b2));
            best = Mathf.Min(best, PointTriangleDistanceSquared(a2, b0, b1, b2));
            best = Mathf.Min(best, PointTriangleDistanceSquared(b0, a0, a1, a2));
            best = Mathf.Min(best, PointTriangleDistanceSquared(b1, a0, a1, a2));
            best = Mathf.Min(best, PointTriangleDistanceSquared(b2, a0, a1, a2));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a0, a1, b0, b1));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a0, a1, b1, b2));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a0, a1, b2, b0));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a1, a2, b0, b1));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a1, a2, b1, b2));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a1, a2, b2, b0));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a2, a0, b0, b1));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a2, a0, b1, b2));
            best = Mathf.Min(best, SegmentSegmentDistanceSquared(a2, a0, b2, b0));
            return best;
        }

        // Closest point on a triangle, from the Voronoi-region method (Ericson).
        private static float PointTriangleDistanceSquared(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return (p - a).sqrMagnitude;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return (p - b).sqrMagnitude;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float v = d1 / (d1 - d3);
                return (p - (a + v * ab)).sqrMagnitude;
            }
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return (p - c).sqrMagnitude;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float w = d2 / (d2 - d6);
                return (p - (a + w * ac)).sqrMagnitude;
            }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && (d4 - d3) >= 0f && (d5 - d6) >= 0f)
            {
                float w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                return (p - (b + w * (c - b))).sqrMagnitude;
            }
            float denominator = 1f / (va + vb + vc);
            float faceV = vb * denominator, faceW = vc * denominator;
            Vector3 closest = a + ab * faceV + ac * faceW;
            return (p - closest).sqrMagnitude;
        }

        private static float SegmentSegmentDistanceSquared(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            Vector3 d1 = q1 - p1, d2 = q2 - p2, r = p1 - p2;
            float a = Vector3.Dot(d1, d1), e = Vector3.Dot(d2, d2), f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-16f && e <= 1e-16f) return (p1 - p2).sqrMagnitude;
            if (a <= 1e-16f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-16f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2), denominator = a * e - b * b;
                    s = Mathf.Abs(denominator) > 1e-16f ? Mathf.Clamp01((b * f - c * e) / denominator) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            Vector3 c1 = p1 + d1 * s, c2 = p2 + d2 * t;
            return (c1 - c2).sqrMagnitude;
        }

        private static void AppendTriangles(ModuleTriangles module, MeshClearanceMeshSource source, float tolerance)
        {
            Mesh mesh = source.Mesh;
            Vector3[] vertices = mesh.vertices;
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
            {
                if (mesh.GetTopology(sub) != MeshTopology.Triangles) continue;
                int[] indices = mesh.GetIndices(sub);
                for (int i = 0; i + 2 < indices.Length; i += 3)
                {
                    int ia = indices[i], ib = indices[i + 1], ic = indices[i + 2];
                    if (ia < 0 || ib < 0 || ic < 0 || ia >= vertices.Length || ib >= vertices.Length || ic >= vertices.Length)
                        continue;
                    Vector3 a = source.LocalToWorld.MultiplyPoint3x4(vertices[ia]);
                    Vector3 b = source.LocalToWorld.MultiplyPoint3x4(vertices[ib]);
                    Vector3 c = source.LocalToWorld.MultiplyPoint3x4(vertices[ic]);
                    if (!IsFinite(a) || !IsFinite(b) || !IsFinite(c)) continue;
                    Vector3 cross = Vector3.Cross(b - a, c - a);
                    if (cross.sqrMagnitude <= 1e-18f) continue;
                    Bounds bounds = TriangleBounds(a, b, c, tolerance);
                    TriangleRef triangle = new TriangleRef
                    {
                        A = a, B = b, C = c, Bounds = bounds,
                        NodeId = source.NodeId, MeshName = mesh.name,
                        TriangleIndex = i / 3
                    };
                    module.Triangles.Add(triangle);
                    if (!module.HasBounds)
                    {
                        module.Bounds = bounds;
                        module.HasBounds = true;
                    }
                    else module.Bounds.Encapsulate(bounds);
                }
            }
        }

        private static int CheckModulePair(ModuleTriangles a, ModuleTriangles b, float tolerance,
            List<MeshClearanceIssue> issues, Bounds? allowedIntersection = null,
            string allowedContactNodeId = null, string allowedContactMeshPrefix = null,
            float minimumClearance = 0f)
        {
            a.Triangles.Sort(CompareTriangleMinX);
            b.Triangles.Sort(CompareTriangleMinX);
            int tested = 0;
            int issueCount = 0;
            int firstCandidate = 0;
            for (int i = 0; i < a.Triangles.Count; i++)
            {
                TriangleRef ta = a.Triangles[i];
                // Sweep the sorted X intervals instead of restarting at triangle zero for
                // every source triangle. This keeps the broad phase close to O(n log n + k).
                float broadPhaseMargin = tolerance + minimumClearance;
                while (firstCandidate < b.Triangles.Count &&
                    b.Triangles[firstCandidate].Bounds.max.x < ta.Bounds.min.x - broadPhaseMargin)
                    firstCandidate++;
                for (int j = firstCandidate; j < b.Triangles.Count; j++)
                {
                    TriangleRef tb = b.Triangles[j];
                    if (tb.Bounds.min.x > ta.Bounds.max.x + broadPhaseMargin) break;
                    if (!BoundsOverlap(ta.Bounds, tb.Bounds, broadPhaseMargin)) continue;
                    tested++;
                    bool intersects = TrianglesIntersect(ta.A, ta.B, ta.C, tb.A, tb.B, tb.C, tolerance);
                    float measuredDistance = 0f;
                    if (!intersects)
                    {
                        // Preserve the old intersection-only fast path when no positive gap is requested.
                        if (minimumClearance <= 0f) continue;
                        measuredDistance = Mathf.Sqrt(TriangleDistanceSquared(
                            ta.A, ta.B, ta.C, tb.A, tb.B, tb.C));
                        if (measuredDistance + tolerance >= minimumClearance) continue;
                    }
                    if (allowedIntersection.HasValue)
                    {
                        bool isPermittedContactMesh = string.IsNullOrEmpty(allowedContactMeshPrefix) ||
                            ((!string.IsNullOrEmpty(allowedContactNodeId) &&
                                string.Equals(ta.NodeId, allowedContactNodeId, StringComparison.Ordinal) &&
                                ta.MeshName.StartsWith(allowedContactMeshPrefix, StringComparison.Ordinal)) ||
                             (!string.IsNullOrEmpty(allowedContactNodeId) &&
                                string.Equals(tb.NodeId, allowedContactNodeId, StringComparison.Ordinal) &&
                                tb.MeshName.StartsWith(allowedContactMeshPrefix, StringComparison.Ordinal)));
                        Bounds overlapBounds;
                        if (isPermittedContactMesh &&
                            AssemblyMath.TryGetIntersection(ta.Bounds, tb.Bounds, out overlapBounds) &&
                            AssemblyMath.ContainsBounds(allowedIntersection.Value, overlapBounds, tolerance))
                            continue;
                    }
                    Vector3 point = ((ta.A + ta.B + ta.C) + (tb.A + tb.B + tb.C)) / 6f;
                    issues.Add(new MeshClearanceIssue(a.NodeId, b.NodeId, ta.MeshName, tb.MeshName,
                        ta.TriangleIndex, tb.TriangleIndex, point, measuredDistance, minimumClearance));
                    issueCount++;
                    if (issueCount >= MaximumIssuesPerModulePair) return tested;
                }
            }
            return tested;
        }

        private static bool TryFindDirectWeaponMount(AssemblyPlan plan, string firstId, string secondId,
            out string parentNodeId, out string childNodeId, out ShipMountSlot slot)
        {
            parentNodeId = null;
            childNodeId = null;
            slot = null;
            if (plan == null) return false;
            for (int i = 0; i < plan.Connections.Count; i++)
            {
                AssemblyConnection connection = plan.Connections[i];
                if (connection.IsSurfaceAttachment) continue;
                bool matches = (connection.ParentNodeId == firstId && connection.ChildNodeId == secondId) ||
                    (connection.ParentNodeId == secondId && connection.ChildNodeId == firstId);
                if (!matches) continue;

                AssemblyNode parent = plan.FindNode(connection.ParentNodeId);
                if (parent == null) return false;
                for (int slotIndex = 0; slotIndex < parent.MountSlots.Count; slotIndex++)
                {
                    ShipMountSlot candidate = parent.MountSlots[slotIndex];
                    if (candidate == null || candidate.SlotId != connection.ParentSlotId) continue;
                    if (candidate.Type != MountSlotType.WeaponMount) return false;
                    parentNodeId = connection.ParentNodeId;
                    childNodeId = connection.ChildNodeId;
                    slot = candidate;
                    return true;
                }
                return false;
            }
            return false;
        }

        private static AssemblyConnection FindSurfaceConnection(AssemblyPlan plan, string firstId, string secondId)
        {
            for (int i = 0; i < plan.Connections.Count; i++)
            {
                AssemblyConnection connection = plan.Connections[i];
                if (!connection.IsSurfaceAttachment) continue;
                if ((connection.ParentNodeId == firstId && connection.ChildNodeId == secondId) ||
                    (connection.ParentNodeId == secondId && connection.ChildNodeId == firstId))
                    return connection;
            }
            return null;
        }

        private static void BuildNodeMatrices(AssemblyNode node, Matrix4x4 parentToRoot,
            IDictionary<string, Matrix4x4> target)
        {
            if (node == null) return;
            Matrix4x4 localToRoot = parentToRoot * node.LocalTransform.Matrix;
            target[node.NodeId] = localToRoot;
            for (int i = 0; i < node.Children.Count; i++)
                BuildNodeMatrices(node.Children[i], localToRoot, target);
        }

        private static bool AreUnrelated(AssemblyPlan plan, string firstId, string secondId)
        {
            return !IsAncestor(plan, firstId, secondId) && !IsAncestor(plan, secondId, firstId);
        }

        private static bool IsAncestor(AssemblyPlan plan, string possibleAncestor, string nodeId)
        {
            AssemblyNode node = plan.FindNode(nodeId);
            while (node != null && !string.IsNullOrEmpty(node.ParentNodeId))
            {
                if (string.Equals(node.ParentNodeId, possibleAncestor, StringComparison.Ordinal)) return true;
                node = plan.FindNode(node.ParentNodeId);
            }
            return false;
        }

        private static bool TrianglesIntersect(Vector3 a0, Vector3 a1, Vector3 a2,
            Vector3 b0, Vector3 b1, Vector3 b2, float tolerance)
        {
            Vector3 na = Vector3.Cross(a1 - a0, a2 - a0);
            Vector3 nb = Vector3.Cross(b1 - b0, b2 - b0);
            float naLength = na.magnitude;
            float nbLength = nb.magnitude;
            if (naLength <= 1e-12f || nbLength <= 1e-12f) return false;
            Vector3 normalizedA = na / naLength;
            Vector3 normalizedB = nb / nbLength;
            float parallel = Vector3.Cross(normalizedA, normalizedB).sqrMagnitude;
            float planeDistance = Mathf.Abs(Vector3.Dot(normalizedA, b0 - a0));
            if (parallel <= 1e-8f && planeDistance <= tolerance)
                return CoplanarTrianglesOverlap(a0, a1, a2, b0, b1, b2, normalizedA, tolerance);

            Vector3 hit;
            return SegmentIntersectsTriangle(a0, a1, b0, b1, b2, tolerance, out hit) ||
                SegmentIntersectsTriangle(a1, a2, b0, b1, b2, tolerance, out hit) ||
                SegmentIntersectsTriangle(a2, a0, b0, b1, b2, tolerance, out hit) ||
                SegmentIntersectsTriangle(b0, b1, a0, a1, a2, tolerance, out hit) ||
                SegmentIntersectsTriangle(b1, b2, a0, a1, a2, tolerance, out hit) ||
                SegmentIntersectsTriangle(b2, b0, a0, a1, a2, tolerance, out hit);
        }

        private static bool SegmentIntersectsTriangle(Vector3 start, Vector3 end,
            Vector3 a, Vector3 b, Vector3 c, float tolerance, out Vector3 point)
        {
            point = Vector3.zero;
            Vector3 direction = end - start;
            Vector3 edge1 = b - a;
            Vector3 edge2 = c - a;
            Vector3 p = Vector3.Cross(direction, edge2);
            float determinant = Vector3.Dot(edge1, p);
            float determinantScale = edge1.magnitude * edge2.magnitude * direction.magnitude;
            if (determinantScale <= 1e-18f ||
                Mathf.Abs(determinant) <= 1e-8f * determinantScale) return false;
            float inverse = 1f / determinant;
            float barycentricTolerance = tolerance / Mathf.Max(Mathf.Max(edge1.magnitude, edge2.magnitude), tolerance);
            float segmentTolerance = tolerance / Mathf.Max(direction.magnitude, tolerance);
            Vector3 t = start - a;
            float u = Vector3.Dot(t, p) * inverse;
            if (u < -barycentricTolerance || u > 1f + barycentricTolerance) return false;
            Vector3 q = Vector3.Cross(t, edge1);
            float v = Vector3.Dot(direction, q) * inverse;
            if (v < -barycentricTolerance || u + v > 1f + barycentricTolerance) return false;
            float distance = Vector3.Dot(edge2, q) * inverse;
            if (distance < -segmentTolerance || distance > 1f + segmentTolerance) return false;
            point = start + direction * Mathf.Clamp01(distance);
            return true;
        }

        private static bool CoplanarTrianglesOverlap(Vector3 a0, Vector3 a1, Vector3 a2,
            Vector3 b0, Vector3 b1, Vector3 b2, Vector3 normal, float tolerance)
        {
            int dropAxis = DominantAxis(normal);
            Vector2[] a = { Project(a0, dropAxis), Project(a1, dropAxis), Project(a2, dropAxis) };
            Vector2[] b = { Project(b0, dropAxis), Project(b1, dropAxis), Project(b2, dropAxis) };
            Vector2 centroidA = (a[0] + a[1] + a[2]) / 3f;
            Vector2 centroidB = (b[0] + b[1] + b[2]) / 3f;
            if (PointInTriangle2D(centroidA, b[0], b[1], b[2], tolerance) ||
                PointInTriangle2D(centroidB, a[0], a[1], a[2], tolerance)) return true;
            // Centroid tests alone miss a thin triangle whose one vertex enters the other
            // triangle while both centroids remain outside. Test every vertex as well.
            for (int i = 0; i < 3; i++)
            {
                if (PointInTriangle2D(a[i], b[0], b[1], b[2], tolerance) ||
                    PointInTriangle2D(b[i], a[0], a[1], a[2], tolerance)) return true;
            }
            for (int i = 0; i < 3; i++)
            {
                Vector2 aStart = a[i], aEnd = a[(i + 1) % 3];
                for (int j = 0; j < 3; j++)
                    if (SegmentsIntersect2D(aStart, aEnd, b[j], b[(j + 1) % 3], tolerance)) return true;
            }
            return false;
        }

        private static bool PointInTriangle2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c, float epsilon)
        {
            // Cross products have squared-distance units. Convert the requested world-space
            // tolerance into an area tolerance using the longest triangle edge.
            float edgeScale = Mathf.Max((b - a).magnitude, Mathf.Max((c - b).magnitude, (a - c).magnitude));
            float areaTolerance = epsilon * Mathf.Max(edgeScale, epsilon);
            float d1 = Cross2(b - a, p - a);
            float d2 = Cross2(c - b, p - b);
            float d3 = Cross2(a - c, p - c);
            bool hasNegative = d1 < -areaTolerance || d2 < -areaTolerance || d3 < -areaTolerance;
            bool hasPositive = d1 > areaTolerance || d2 > areaTolerance || d3 > areaTolerance;
            return !(hasNegative && hasPositive);
        }

        private static bool SegmentsIntersect2D(Vector2 a0, Vector2 a1,
            Vector2 b0, Vector2 b1, float epsilon)
        {
            // AABB rejection first. epsilon is a world-space distance, so it is
            // converted to an area tolerance for orientation tests below.
            if (Mathf.Max(a0.x, a1.x) + epsilon < Mathf.Min(b0.x, b1.x) ||
                Mathf.Max(b0.x, b1.x) + epsilon < Mathf.Min(a0.x, a1.x) ||
                Mathf.Max(a0.y, a1.y) + epsilon < Mathf.Min(b0.y, b1.y) ||
                Mathf.Max(b0.y, b1.y) + epsilon < Mathf.Min(a0.y, a1.y))
                return false;

            Vector2 da = a1 - a0;
            Vector2 db = b1 - b0;
            float areaTolerance = epsilon * Mathf.Max(da.magnitude, db.magnitude, epsilon);
            float o1 = Cross2(da, b0 - a0);
            float o2 = Cross2(da, b1 - a0);
            float o3 = Cross2(db, a0 - b0);
            float o4 = Cross2(db, a1 - b0);

            bool oppositeA = (o1 > areaTolerance && o2 < -areaTolerance) ||
                             (o1 < -areaTolerance && o2 > areaTolerance);
            bool oppositeB = (o3 > areaTolerance && o4 < -areaTolerance) ||
                             (o3 < -areaTolerance && o4 > areaTolerance);
            if (oppositeA && oppositeB) return true;

            // Include endpoint contacts and collinear overlap. These are real
            // zero-clearance contacts and must not be silently treated as gaps.
            return Mathf.Abs(o1) <= areaTolerance && DistancePointToSegment2D(b0, a0, a1) <= epsilon ||
                   Mathf.Abs(o2) <= areaTolerance && DistancePointToSegment2D(b1, a0, a1) <= epsilon ||
                   Mathf.Abs(o3) <= areaTolerance && DistancePointToSegment2D(a0, b0, b1) <= epsilon ||
                   Mathf.Abs(o4) <= areaTolerance && DistancePointToSegment2D(a1, b0, b1) <= epsilon;
        }

        private static float DistancePointToSegment2D(Vector2 point, Vector2 start, Vector2 end)
        {
            Vector2 delta = end - start;
            float lengthSquared = delta.sqrMagnitude;
            if (lengthSquared <= 1e-16f) return Vector2.Distance(point, start);
            float t = Mathf.Clamp01(Vector2.Dot(point - start, delta) / lengthSquared);
            return Vector2.Distance(point, start + delta * t);
        }

        private static float Cross2(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }

        private static int DominantAxis(Vector3 value)
        {
            Vector3 absolute = new Vector3(Mathf.Abs(value.x), Mathf.Abs(value.y), Mathf.Abs(value.z));
            if (absolute.x >= absolute.y && absolute.x >= absolute.z) return 0;
            return absolute.y >= absolute.z ? 1 : 2;
        }

        private static Vector2 Project(Vector3 point, int dropAxis)
        {
            if (dropAxis == 0) return new Vector2(point.y, point.z);
            if (dropAxis == 1) return new Vector2(point.x, point.z);
            return new Vector2(point.x, point.y);
        }

        private static Bounds TriangleBounds(Vector3 a, Vector3 b, Vector3 c, float tolerance)
        {
            Vector3 min = Vector3.Min(a, Vector3.Min(b, c));
            Vector3 max = Vector3.Max(a, Vector3.Max(b, c));
            Bounds bounds = new Bounds((min + max) * 0.5f, max - min);
            bounds.Expand(tolerance * 2f);
            return bounds;
        }

        private static bool BoundsOverlap(Bounds a, Bounds b, float tolerance)
        {
            Vector3 amin = a.min - Vector3.one * tolerance;
            Vector3 amax = a.max + Vector3.one * tolerance;
            Vector3 bmin = b.min - Vector3.one * tolerance;
            Vector3 bmax = b.max + Vector3.one * tolerance;
            return amin.x <= bmax.x && amax.x >= bmin.x &&
                amin.y <= bmax.y && amax.y >= bmin.y &&
                amin.z <= bmax.z && amax.z >= bmin.z;
        }

        private static int CompareTriangleMinX(TriangleRef a, TriangleRef b)
        {
            return a.Bounds.min.x.CompareTo(b.Bounds.min.x);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
