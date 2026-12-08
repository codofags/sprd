using System;
using System.Collections.Generic;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Pair-specific clearance rule. Null tags mean any tag; kind order is symmetric.</summary>
    public sealed class ClearanceProfileRule
    {
        public PartKind KindA { get; }
        public PartKind KindB { get; }
        public string RequiredTagA { get; }
        public string RequiredTagB { get; }
        public float MinimumClearance { get; }

        public ClearanceProfileRule(PartKind kindA, PartKind kindB, float minimumClearance,
            string requiredTagA = null, string requiredTagB = null)
        {
            if (!Enum.IsDefined(typeof(PartKind), kindA) || !Enum.IsDefined(typeof(PartKind), kindB))
                throw new ArgumentOutOfRangeException("Part kinds must be defined.");
            if (float.IsNaN(minimumClearance) || float.IsInfinity(minimumClearance) || minimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(minimumClearance));
            KindA = kindA; KindB = kindB;
            RequiredTagA = NormalizeTag(requiredTagA); RequiredTagB = NormalizeTag(requiredTagB);
            MinimumClearance = minimumClearance;
        }
        internal static string NormalizeTag(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        internal bool Matches(FlattenedAssemblyNode a, FlattenedAssemblyNode b)
        {
            return (MatchesOrdered(a, b) || MatchesOrdered(b, a));
        }
        private bool MatchesOrdered(FlattenedAssemblyNode a, FlattenedAssemblyNode b)
        {
            return a.Kind == KindA && b.Kind == KindB && HasTag(a, RequiredTagA) && HasTag(b, RequiredTagB);
        }
        internal int Specificity => (RequiredTagA == null ? 0 : 1) + (RequiredTagB == null ? 0 : 1);
        internal static bool HasTag(FlattenedAssemblyNode node, string tag)
        {
            if (tag == null) return true;
            for (int i = 0; i < node.Tags.Count; i++)
                if (string.Equals(node.Tags[i], tag, StringComparison.Ordinal)) return true;
            return false;
        }
    }

    /// <summary>Permits physical contact only inside a bounded region expressed in the tagged owner's local space.</summary>
    public sealed class ClearanceContactContract
    {
        public string RequiredTagA { get; }
        public string RequiredTagB { get; }
        public string ZoneOwnerTag { get; }
        public Bounds LocalContactZone { get; }
        public ClearanceContactContract(string requiredTagA, string requiredTagB,
            string zoneOwnerTag, Bounds localContactZone)
        {
            RequiredTagA = ClearanceProfileRule.NormalizeTag(requiredTagA);
            RequiredTagB = ClearanceProfileRule.NormalizeTag(requiredTagB);
            ZoneOwnerTag = ClearanceProfileRule.NormalizeTag(zoneOwnerTag);
            if (RequiredTagA == null || RequiredTagB == null || ZoneOwnerTag == null)
                throw new ArgumentException("Contact contracts require both participant tags and a zone owner tag.");
            Vector3 center = localContactZone.center, size = localContactZone.size;
            if (!IsFinite(center) || !IsFinite(size) || size.x < 0f || size.y < 0f || size.z < 0f)
                throw new ArgumentOutOfRangeException(nameof(localContactZone), "Contact zone bounds must be finite and non-negative.");
            LocalContactZone = localContactZone;
        }
        private static bool IsFinite(Vector3 v) => !float.IsNaN(v.x) && !float.IsInfinity(v.x) &&
            !float.IsNaN(v.y) && !float.IsInfinity(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
    }

    /// <summary>Immutable policy set used to resolve pair clearance and local contact permissions.</summary>
    public sealed class ClearanceProfile
    {
        private readonly ClearanceProfileRule[] rules;
        private readonly ClearanceContactContract[] contacts;
        public float DefaultMinimumClearance { get; }
        public IReadOnlyList<ClearanceProfileRule> Rules => Array.AsReadOnly(rules);
        public IReadOnlyList<ClearanceContactContract> ContactContracts => Array.AsReadOnly(contacts);

        public ClearanceProfile(float defaultMinimumClearance,
            IEnumerable<ClearanceProfileRule> rules = null,
            IEnumerable<ClearanceContactContract> contacts = null)
        {
            if (float.IsNaN(defaultMinimumClearance) || float.IsInfinity(defaultMinimumClearance) || defaultMinimumClearance < 0f)
                throw new ArgumentOutOfRangeException(nameof(defaultMinimumClearance));
            DefaultMinimumClearance = defaultMinimumClearance;
            this.rules = rules == null ? new ClearanceProfileRule[0] : new List<ClearanceProfileRule>(rules).ToArray();
            this.contacts = contacts == null ? new ClearanceContactContract[0] : new List<ClearanceContactContract>(contacts).ToArray();
            for (int i = 0; i < this.rules.Length; i++)
                if (this.rules[i] == null) throw new ArgumentException("Clearance rules cannot contain null.", nameof(rules));
            for (int i = 0; i < this.contacts.Length; i++)
                if (this.contacts[i] == null) throw new ArgumentException("Contact contracts cannot contain null.", nameof(contacts));
        }

        public IDictionary<string, MeshClearancePairPolicy> Resolve(FlattenedAssemblyGraph graph)
        {
            if (graph == null) throw new ArgumentNullException(nameof(graph));
            var result = new Dictionary<string, MeshClearancePairPolicy>(StringComparer.Ordinal);
            IReadOnlyList<FlattenedAssemblyNode> nodes = graph.Nodes;
            for (int i = 0; i < nodes.Count; i++)
            for (int j = i + 1; j < nodes.Count; j++)
            {
                FlattenedAssemblyNode a = nodes[i], b = nodes[j];
                float clearance = ResolveClearance(a, b);
                Bounds? contactZone = ResolveContactZone(a, b);
                if (clearance != DefaultMinimumClearance || contactZone.HasValue)
                    result.Add(FlattenedAssemblyGraph.PairKey(a.NodeId, b.NodeId),
                        new MeshClearancePairPolicy(clearance, contactZone));
            }
            return result;
        }

        private float ResolveClearance(FlattenedAssemblyNode a, FlattenedAssemblyNode b)
        {
            ClearanceProfileRule selected = null;
            for (int i = 0; i < rules.Length; i++)
                if (rules[i].Matches(a, b) && (selected == null || rules[i].Specificity > selected.Specificity)) selected = rules[i];
            return selected == null ? DefaultMinimumClearance : selected.MinimumClearance;
        }

        private Bounds? ResolveContactZone(FlattenedAssemblyNode a, FlattenedAssemblyNode b)
        {
            for (int i = 0; i < contacts.Length; i++)
            {
                ClearanceContactContract contract = contacts[i];
                bool participants = (ClearanceProfileRule.HasTag(a, contract.RequiredTagA) && ClearanceProfileRule.HasTag(b, contract.RequiredTagB)) ||
                    (ClearanceProfileRule.HasTag(b, contract.RequiredTagA) && ClearanceProfileRule.HasTag(a, contract.RequiredTagB));
                if (!participants) continue;
                FlattenedAssemblyNode owner = ClearanceProfileRule.HasTag(a, contract.ZoneOwnerTag) ? a :
                    ClearanceProfileRule.HasTag(b, contract.ZoneOwnerTag) ? b : null;
                if (owner == null) continue;
                if (TryTransformBounds(contract.LocalContactZone, owner.WorldTransform, out Bounds world)) return world;
            }
            return null;
        }

        private static bool TryTransformBounds(Bounds local, AffineTransform3d affine, out Bounds world)
        {
            world = new Bounds();
            double[] m = { affine.M00, affine.M01, affine.M02, affine.M10, affine.M11, affine.M12,
                affine.M20, affine.M21, affine.M22, affine.Translation.X, affine.Translation.Y, affine.Translation.Z };
            for (int i = 0; i < m.Length; i++)
                if (double.IsNaN(m[i]) || double.IsInfinity(m[i]) || double.IsNaN((float)m[i]) || float.IsInfinity((float)m[i])) return false;
            bool initialized = false;
            Vector3 c = local.center, e = local.extents;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                double px = c.x + x * e.x, py = c.y + y * e.y, pz = c.z + z * e.z;
                Vector3 p = new Vector3((float)(affine.M00 * px + affine.M01 * py + affine.M02 * pz + affine.Translation.X),
                    (float)(affine.M10 * px + affine.M11 * py + affine.M12 * pz + affine.Translation.Y),
                    (float)(affine.M20 * px + affine.M21 * py + affine.M22 * pz + affine.Translation.Z));
                if (!initialized) { world = new Bounds(p, Vector3.zero); initialized = true; }
                else world.Encapsulate(p);
            }
            return initialized;
        }
    }
}
