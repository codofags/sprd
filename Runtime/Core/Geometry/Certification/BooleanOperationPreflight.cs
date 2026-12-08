using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum RegularizedBooleanOperation
    {
        Union = 0,
        Intersection = 1,
        DifferenceAminusB = 2
    }

    /// <summary>Certified route required before the future Boolean kernel may execute an operation.</summary>
    public enum BooleanPreflightPlanKind
    {
        ReturnA = 0,
        ReturnB = 1,
        EmptyResult = 2,
        ComposeDisjointShellForests = 3,
        ComposeSubtractionShellForest = 4,
        RequiresExactArrangement = 5,
        RequiresCoplanarStitching = 6,
        RejectedInput = 7,
        Unknown = 8,
        RequiresExactComponentSelection = 9
    }

    public enum BooleanRegionSide
    {
        A = 0,
        B = 1
    }

    /// <summary>Shell identity in a pair-operation scope; side is required because ShellId is record-scoped.</summary>
    public struct BooleanShellRef : IEquatable<BooleanShellRef>, IComparable<BooleanShellRef>
    {
        public BooleanRegionSide RegionSide { get; private set; }
        public ShellId ShellId { get; private set; }

        public BooleanShellRef(BooleanRegionSide side, ShellId shellId)
        {
            if (!shellId.IsValid) throw new ArgumentOutOfRangeException(nameof(shellId));
            RegionSide = side;
            ShellId = shellId;
        }

        public bool Equals(BooleanShellRef other)
        { return RegionSide == other.RegionSide && ShellId == other.ShellId; }
        public override bool Equals(object obj)
        { return obj is BooleanShellRef && Equals((BooleanShellRef)obj); }
        public override int GetHashCode()
        { unchecked { return ((int)RegionSide * 397) ^ ShellId.GetHashCode(); } }
        public int CompareTo(BooleanShellRef other)
        {
            int side = RegionSide.CompareTo(other.RegionSide);
            return side != 0 ? side : ShellId.CompareTo(other.ShellId);
        }
        public override string ToString() { return RegionSide + ":" + ShellId; }
        public static bool operator ==(BooleanShellRef left, BooleanShellRef right) { return left.Equals(right); }
        public static bool operator !=(BooleanShellRef left, BooleanShellRef right) { return !left.Equals(right); }
    }

    public sealed class BooleanShellForestNode
    {
        private readonly TopologyId[] faceIds;
        public BooleanShellRef Shell { get; private set; }
        public BooleanShellRef? Parent { get; private set; }
        public int Depth { get; private set; }
        public int Genus { get; private set; }
        public IReadOnlyList<TopologyId> FaceIds { get { return Array.AsReadOnly(faceIds); } }
        public int InputOrientationSign { get; private set; }
        public int ResultOrientationSign { get; private set; }
        public int ExpectedOrientationSign { get; private set; }
        public bool WindingReversedForOperation { get; private set; }

        internal BooleanShellForestNode(BooleanShellRef shell, BooleanShellRef? parent,
            int depth, ShellNestingShellResult sourceShell, bool reverse)
        {
            if (sourceShell == null) throw new ArgumentNullException(nameof(sourceShell));
            Shell = shell;
            Parent = parent;
            Depth = depth;
            Genus = sourceShell.Genus;
            faceIds = new TopologyId[sourceShell.FaceIds.Count];
            for (int i = 0; i < faceIds.Length; i++) faceIds[i] = sourceShell.FaceIds[i];
            InputOrientationSign = sourceShell.OrientationSign;
            WindingReversedForOperation = reverse;
            ResultOrientationSign = reverse ? -InputOrientationSign : InputOrientationSign;
            ExpectedOrientationSign = (depth & 1) == 0 ? 1 : -1;
        }
    }

    public sealed class BooleanShellForestPlan
    {
        private readonly List<BooleanShellForestNode> nodes;
        public CertificationStatus Status { get; private set; }
        public IReadOnlyList<BooleanShellForestNode> Nodes { get { return nodes.AsReadOnly(); } }
        public string Diagnostic { get; private set; }

        internal BooleanShellForestPlan(CertificationStatus status,
            List<BooleanShellForestNode> nodes, string diagnostic)
        {
            Status = status;
            this.nodes = nodes ?? new List<BooleanShellForestNode>();
            Diagnostic = diagnostic ?? string.Empty;
        }
    }

    public sealed class BooleanOperationPreflightReport
    {
        public RegularizedBooleanOperation Operation { get; private set; }
        public CertificationStatus Status { get; private set; }
        public BooleanPreflightPlanKind Plan { get; private set; }
        public SolidRegionRelationReport Relation { get; private set; }
        public BooleanShellForestPlan ShellForestPlan { get; private set; }
        public string Diagnostic { get; private set; }

        internal BooleanOperationPreflightReport(RegularizedBooleanOperation operation,
            CertificationStatus status, BooleanPreflightPlanKind plan,
            SolidRegionRelationReport relation, BooleanShellForestPlan shellForestPlan,
            string diagnostic)
        {
            Operation = operation;
            Status = status;
            Plan = plan;
            Relation = relation;
            ShellForestPlan = shellForestPlan;
            Diagnostic = diagnostic ?? string.Empty;
        }

        public string Summary
        {
            get
            {
                return Operation + ": " + Status + "; plan=" + Plan + "; " + Diagnostic +
                    (ShellForestPlan == null ? string.Empty : "; shellForest=" + ShellForestPlan.Status +
                    " (" + ShellForestPlan.Nodes.Count + " shells): " + ShellForestPlan.Diagnostic);
            }
        }
    }

    /// <summary>
    /// MM1.4 operation-decision layer. It does not construct Boolean geometry. It only selects a
    /// mathematically justified exact-copy, empty, shell-forest composition, arrangement, or stitching route.
    /// </summary>
    public static class BooleanOperationPreflight
    {
        private sealed class ShellNodeState
        {
            public BooleanShellRef Ref;
            public ShellNestingShellResult Shell;
            public HashSet<BooleanShellRef> Contains = new HashSet<BooleanShellRef>();
        }

        public static BooleanOperationPreflightReport Evaluate(RegularizedBooleanOperation operation,
            SolidRegionCertificationReport regionA, SolidRegionCertificationReport regionB,
            SolidRegionRelationReport relation)
        {
            if (regionA == null) throw new ArgumentNullException(nameof(regionA));
            if (regionB == null) throw new ArgumentNullException(nameof(regionB));
            if (relation == null) throw new ArgumentNullException(nameof(relation));
            if (operation != RegularizedBooleanOperation.Union &&
                operation != RegularizedBooleanOperation.Intersection &&
                operation != RegularizedBooleanOperation.DifferenceAminusB)
                throw new ArgumentOutOfRangeException(nameof(operation));

            if (!ReferenceEquals(relation.SourceCertificationA, regionA) ||
                !ReferenceEquals(relation.SourceCertificationB, regionB))
                return Make(operation, CertificationStatus.Unknown, BooleanPreflightPlanKind.Unknown,
                    relation, null, "The relation report was produced from different certification-report instances.");

            if (regionA.Status == CertificationStatus.CertifiedInvalid ||
                regionB.Status == CertificationStatus.CertifiedInvalid ||
                relation.ClassificationStatus == CertificationStatus.CertifiedInvalid)
                return Make(operation, CertificationStatus.CertifiedInvalid, BooleanPreflightPlanKind.RejectedInput,
                    relation, null, "A source SolidRegion or its relation is certified invalid.");

            if (regionA.Status != CertificationStatus.CertifiedValid ||
                regionB.Status != CertificationStatus.CertifiedValid ||
                relation.ClassificationStatus != CertificationStatus.CertifiedValid)
                return Make(operation, CertificationStatus.Unknown, BooleanPreflightPlanKind.Unknown,
                    relation, null, "Both SolidRegions and their complete pair relation must be certified before Boolean preflight.");

            if (relation.BoundaryRelation == BoundaryRelation.Disjoint)
                return EvaluateDisjoint(operation, regionA, regionB, relation);

            if (relation.BoundaryRelation == BoundaryRelation.Unknown)
                return Make(operation, CertificationStatus.Unknown, BooleanPreflightPlanKind.Unknown,
                    relation, null, "The boundary relation is unresolved.");

            if (relation.InteriorRelation == SolidRegionInteriorRelation.PositiveVolumeOverlap ||
                relation.InteriorRelation == SolidRegionInteriorRelation.Mixed)
                return Make(operation, CertificationStatus.CertifiedValid,
                    BooleanPreflightPlanKind.RequiresExactArrangement, relation, null,
                    "A positive-volume or mixed relation is certified. The operation requires exact boundary arrangement and fragment classification; no Boolean output is claimed here.");

            if (relation.InteriorRelation == SolidRegionInteriorRelation.BoundaryTouching &&
                relation.MaterialRelation == MaterialRelation.Touching &&
                IsPureOppositeOrientedAreaContact(relation.BoundaryContact))
            {
                if (operation == RegularizedBooleanOperation.Union)
                    return Make(operation, CertificationStatus.CertifiedValid,
                        BooleanPreflightPlanKind.RequiresCoplanarStitching, relation, null,
                        "Only opposite-oriented coplanar area contact is certified. Union requires exact planar patch arrangement, removal of the internal shared patch and boundary stitching.");
                if (operation == RegularizedBooleanOperation.Intersection)
                    return Make(operation, CertificationStatus.CertifiedValid,
                        BooleanPreflightPlanKind.EmptyResult, relation, null,
                        "The intersection has only a zero-volume shared boundary patch; regularization closes the interior to the empty set.");
                return Make(operation, CertificationStatus.CertifiedValid,
                    BooleanPreflightPlanKind.ReturnA, relation, null,
                    "The certified face-only touch does not remove any interior volume of A under regularized difference.");
            }

            return Make(operation, CertificationStatus.Unknown, BooleanPreflightPlanKind.Unknown,
                relation, null,
                "This contact class lacks a certified local material-cone or complete patch-arrangement proof. Point/edge contacts are not guessed.");
        }

        private static BooleanOperationPreflightReport EvaluateDisjoint(
            RegularizedBooleanOperation operation, SolidRegionCertificationReport regionA,
            SolidRegionCertificationReport regionB, SolidRegionRelationReport relation)
        {
            switch (relation.InteriorRelation)
            {
                case SolidRegionInteriorRelation.Disjoint:
                    if (operation == RegularizedBooleanOperation.Intersection)
                        return Make(operation, CertificationStatus.CertifiedValid,
                            BooleanPreflightPlanKind.EmptyResult, relation, null,
                            "Material interiors are disjoint and boundaries do not meet; regularized intersection is empty.");
                    if (operation == RegularizedBooleanOperation.DifferenceAminusB)
                        return Make(operation, CertificationStatus.CertifiedValid,
                            BooleanPreflightPlanKind.ReturnA, relation, null,
                            "B is disjoint from A material; regularized A minus B is A.");
                    return BuildForestPlan(operation, regionA, regionB, relation, false,
                        BooleanPreflightPlanKind.ComposeDisjointShellForests,
                        "The material regions are disjoint. Compose both shell trees using the exact cross-shell containment matrix; this correctly nests a solid placed inside another region's cavity.");

                case SolidRegionInteriorRelation.AContainedInB:
                    if (operation == RegularizedBooleanOperation.Union)
                        return Make(operation, CertificationStatus.CertifiedValid,
                            BooleanPreflightPlanKind.ReturnB, relation, null,
                            "A is contained in B; regularized union is B.");
                    if (operation == RegularizedBooleanOperation.Intersection)
                        return Make(operation, CertificationStatus.CertifiedValid,
                            BooleanPreflightPlanKind.ReturnA, relation, null,
                            "A is contained in B; regularized intersection is A.");
                    return Make(operation, CertificationStatus.CertifiedValid,
                        BooleanPreflightPlanKind.EmptyResult, relation, null,
                        "A is contained in B; regularized A minus B is empty.");

                case SolidRegionInteriorRelation.BContainedInA:
                    if (operation == RegularizedBooleanOperation.Union || operation == RegularizedBooleanOperation.Intersection)
                        return Make(operation, CertificationStatus.CertifiedValid,
                            operation == RegularizedBooleanOperation.Union
                                ? BooleanPreflightPlanKind.ReturnA : BooleanPreflightPlanKind.ReturnB,
                            relation, null,
                            operation == RegularizedBooleanOperation.Union
                                ? "B is contained in A; regularized union is A."
                                : "B is contained in A; regularized intersection is B.");
                    return BuildForestPlan(operation, regionA, regionB, relation, true,
                        BooleanPreflightPlanKind.ComposeSubtractionShellForest,
                        "B is strictly inside A material. Reverse B's shell orientations and compose both nesting trees using the exact cross-shell matrix to represent A minus B.");

                case SolidRegionInteriorRelation.PositiveVolumeOverlap:
                case SolidRegionInteriorRelation.Mixed:
                    return Make(operation, CertificationStatus.CertifiedValid,
                        BooleanPreflightPlanKind.RequiresExactComponentSelection, relation, null,
                        "Boundary surfaces are disjoint, but the cross-shell/material probe matrix shows a mixture of contained and separate components. The Boolean kernel must perform exact component selection from the certified nesting matrix; no transverse surface arrangement is inferred.");

                case SolidRegionInteriorRelation.Equal:
                    if (operation == RegularizedBooleanOperation.DifferenceAminusB)
                        return Make(operation, CertificationStatus.CertifiedValid,
                            BooleanPreflightPlanKind.EmptyResult, relation, null,
                            "The two regions are certified equal; A minus B is empty.");
                    return Make(operation, CertificationStatus.CertifiedValid,
                        BooleanPreflightPlanKind.ReturnA, relation, null,
                        "The two regions are certified equal; union and intersection are A.");

                default:
                    return Make(operation, CertificationStatus.Unknown, BooleanPreflightPlanKind.Unknown,
                        relation, null, "No exact operation route is available for the reported interior relation.");
            }
        }

        private static BooleanOperationPreflightReport BuildForestPlan(
            RegularizedBooleanOperation operation, SolidRegionCertificationReport regionA,
            SolidRegionCertificationReport regionB, SolidRegionRelationReport relation,
            bool reverseB, BooleanPreflightPlanKind planKind, string message)
        {
            BooleanShellForestPlan forest = BuildCombinedShellForest(relation, reverseB);
            if (forest.Status == CertificationStatus.CertifiedInvalid)
                return Make(operation, CertificationStatus.CertifiedInvalid,
                    BooleanPreflightPlanKind.RejectedInput, relation, forest,
                    "The certified relation does not produce a representable regular shell forest: " + forest.Diagnostic);
            if (forest.Status != CertificationStatus.CertifiedValid)
                return Make(operation, CertificationStatus.Unknown, BooleanPreflightPlanKind.Unknown,
                    relation, forest, "The combined shell forest could not be proven: " + forest.Diagnostic);
            return Make(operation, CertificationStatus.CertifiedValid, planKind,
                relation, forest, message);
        }

        private static BooleanShellForestPlan BuildCombinedShellForest(
            SolidRegionRelationReport relation, bool reverseB)
        {
            ShellNestingReport nestingA = relation.BoundaryContact == null ? null : relation.BoundaryContact.NestingReportA;
            ShellNestingReport nestingB = relation.BoundaryContact == null ? null : relation.BoundaryContact.NestingReportB;
            if (nestingA == null || nestingB == null ||
                nestingA.Status != CertificationStatus.CertifiedValid ||
                nestingB.Status != CertificationStatus.CertifiedValid)
                return new BooleanShellForestPlan(CertificationStatus.Unknown, null,
                    "Both certified input shell forests are required.");

            var nodes = new Dictionary<BooleanShellRef, ShellNodeState>();
            AddRegionNodes(nodes, nestingA, BooleanRegionSide.A);
            AddRegionNodes(nodes, nestingB, BooleanRegionSide.B);
            string ancestryError;
            if (!TryAddInternalAncestors(nodes, nestingA, BooleanRegionSide.A, out ancestryError) ||
                !TryAddInternalAncestors(nodes, nestingB, BooleanRegionSide.B, out ancestryError))
                return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                    "A certified source shell forest could not be expanded: " + ancestryError);

            if ((long)relation.CrossShellRelations.Count !=
                (long)nestingA.Shells.Count * (long)nestingB.Shells.Count)
                return new BooleanShellForestPlan(CertificationStatus.Unknown, null,
                    "The cross-shell containment matrix is incomplete.");

            for (int i = 0; i < relation.CrossShellRelations.Count; i++)
            {
                SolidRegionCrossShellRelationEvidence pair = relation.CrossShellRelations[i];
                if (pair.Status != CertificationStatus.CertifiedValid)
                    return new BooleanShellForestPlan(pair.Status, null,
                        "Cross-shell pair is not certified: " + pair.Diagnostic);
                BooleanShellRef a = new BooleanShellRef(BooleanRegionSide.A, pair.ShellA);
                BooleanShellRef b = new BooleanShellRef(BooleanRegionSide.B, pair.ShellB);
                if (!nodes.ContainsKey(a) || !nodes.ContainsKey(b))
                    return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                        "Cross-shell relation references a shell missing from the input forests.");
                if (pair.AInsideB == ShellNestingPairRelation.Inside &&
                    pair.BInsideA == ShellNestingPairRelation.Inside)
                    return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                        "Two closed disjoint shells cannot strictly contain one another.");
                if (pair.AInsideB == ShellNestingPairRelation.Unknown || pair.AInsideB == ShellNestingPairRelation.Boundary ||
                    pair.BInsideA == ShellNestingPairRelation.Unknown || pair.BInsideA == ShellNestingPairRelation.Boundary)
                    return new BooleanShellForestPlan(CertificationStatus.Unknown, null,
                        "The cross-shell relation contains a Boundary/Unknown result.");
                if (pair.AInsideB == ShellNestingPairRelation.Inside) nodes[a].Contains.Add(b);
                if (pair.BInsideA == ShellNestingPairRelation.Inside) nodes[b].Contains.Add(a);
            }

            // The combined containment relation must remain a strict partial order.
            foreach (KeyValuePair<BooleanShellRef, ShellNodeState> item in nodes)
            {
                foreach (BooleanShellRef parent in item.Value.Contains)
                {
                    if (parent == item.Key)
                        return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                            "A shell cannot contain itself in the combined forest.");
                    if (!nodes.ContainsKey(parent))
                        return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                            "Containment relation references an unknown shell " + parent + ".");
                }
            }

            foreach (KeyValuePair<BooleanShellRef, ShellNodeState> item in nodes)
            {
                foreach (BooleanShellRef parent in item.Value.Contains)
                {
                    foreach (BooleanShellRef ancestor in nodes[parent].Contains)
                    {
                        if (ancestor == item.Key || !item.Value.Contains.Contains(ancestor))
                            return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                                "Combined cross-region containment is cyclic or non-transitive: " +
                                item.Key + " inside " + parent + " inside " + ancestor + ".");
                    }
                }
            }

            var parents = new Dictionary<BooleanShellRef, BooleanShellRef?>();
            foreach (KeyValuePair<BooleanShellRef, ShellNodeState> item in nodes)
            {
                var immediate = new List<BooleanShellRef>();
                foreach (BooleanShellRef candidate in item.Value.Contains)
                {
                    bool hasCloserContainer = false;
                    foreach (BooleanShellRef intermediate in item.Value.Contains)
                    {
                        if (intermediate != candidate && nodes[intermediate].Contains.Contains(candidate))
                        { hasCloserContainer = true; break; }
                    }
                    if (!hasCloserContainer) immediate.Add(candidate);
                }
                if (immediate.Count > 1)
                    return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                        "A combined shell has more than one immediate parent: " + item.Key + ".");
                parents.Add(item.Key, immediate.Count == 0 ? (BooleanShellRef?)null : immediate[0]);
            }

            var output = new List<BooleanShellForestNode>(nodes.Count);
            foreach (KeyValuePair<BooleanShellRef, ShellNodeState> item in nodes)
            {
                int depth = 0;
                BooleanShellRef current = item.Key;
                var visited = new HashSet<BooleanShellRef>();
                while (parents[current].HasValue)
                {
                    if (!visited.Add(current))
                        return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                            "A cycle was found while assigning combined shell depth at " + current + ".");
                    current = parents[current].Value;
                    if (!parents.ContainsKey(current))
                        return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                            "A combined parent is missing from the forest.");
                    depth = checked(depth + 1);
                }
                if (!visited.Add(current))
                    return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                        "A cycle reaches the root at " + current + ".");

                bool reverse = reverseB && item.Key.RegionSide == BooleanRegionSide.B;
                var node = new BooleanShellForestNode(item.Key, parents[item.Key], depth,
                    item.Value.Shell, reverse);
                if (node.ResultOrientationSign != node.ExpectedOrientationSign)
                    return new BooleanShellForestPlan(CertificationStatus.CertifiedInvalid, null,
                        "Result winding parity mismatch for " + item.Key + ": result=" +
                        node.ResultOrientationSign + ", expected=" + node.ExpectedOrientationSign +
                        ", depth=" + node.Depth + ".");
                output.Add(node);
            }

            output.Sort((x, y) => x.Shell.CompareTo(y.Shell));
            return new BooleanShellForestPlan(CertificationStatus.CertifiedValid, output,
                "Complete strict containment matrix, transitive closure, unique immediate-parent forest, acyclicity and operation-specific material orientation parity are certified.");
        }

        private static void AddRegionNodes(Dictionary<BooleanShellRef, ShellNodeState> nodes,
            ShellNestingReport nesting, BooleanRegionSide side)
        {
            for (int i = 0; i < nesting.Shells.Count; i++)
            {
                ShellNestingShellResult shell = nesting.Shells[i];
                var reference = new BooleanShellRef(side, shell.Id);
                nodes.Add(reference, new ShellNodeState { Ref = reference, Shell = shell });
            }
        }

        private static bool TryAddInternalAncestors(Dictionary<BooleanShellRef, ShellNodeState> nodes,
            ShellNestingReport nesting, BooleanRegionSide side, out string diagnostic)
        {
            diagnostic = string.Empty;
            var byId = new Dictionary<ShellId, ShellNestingShellResult>();
            for (int i = 0; i < nesting.Shells.Count; i++) byId.Add(nesting.Shells[i].Id, nesting.Shells[i]);
            for (int i = 0; i < nesting.Shells.Count; i++)
            {
                ShellNestingShellResult shell = nesting.Shells[i];
                BooleanShellRef child = new BooleanShellRef(side, shell.Id);
                ShellId? parentId = shell.ParentShellId;
                var visited = new HashSet<ShellId>();
                while (parentId.HasValue)
                {
                    if (!visited.Add(parentId.Value))
                    {
                        diagnostic = "The certified source nesting report unexpectedly contains a parent cycle at " + parentId.Value + ".";
                        return false;
                    }
                    ShellNestingShellResult parentShell;
                    if (!byId.TryGetValue(parentId.Value, out parentShell))
                    {
                        diagnostic = "The certified source nesting report references missing parent " + parentId.Value + ".";
                        return false;
                    }
                    nodes[child].Contains.Add(new BooleanShellRef(side, parentShell.Id));
                    parentId = parentShell.ParentShellId;
                }
            }
            return true;
        }

        private static bool IsPureOppositeOrientedAreaContact(ContactRelationReport contact)
        {
            if (contact == null || contact.Patches.Count == 0) return false;
            for (int i = 0; i < contact.Patches.Count; i++)
            {
                BoundaryContactPatch patch = contact.Patches[i];
                if (patch.Classification == BoundaryContactClass.InteriorFaceSubdivisionWitness) continue;
                if (patch.Classification == BoundaryContactClass.FaceContact) continue;
                if (patch.Classification == BoundaryContactClass.CoincidentPatch &&
                    patch.OutwardNormalRelation == OutwardNormalRelation.Opposite) continue;
                return false;
            }
            return true;
        }

        private static BooleanOperationPreflightReport Make(RegularizedBooleanOperation operation,
            CertificationStatus status, BooleanPreflightPlanKind plan,
            SolidRegionRelationReport relation, BooleanShellForestPlan forest, string diagnostic)
        {
            return new BooleanOperationPreflightReport(operation, status, plan,
                relation, forest, diagnostic);
        }
    }
}
