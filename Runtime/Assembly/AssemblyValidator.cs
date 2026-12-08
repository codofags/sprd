using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Validates assembly contracts and conservative module-envelope intersections.
    /// Mesh-level triangle intersection is intentionally deferred until actual modules are built.
    /// </summary>
    public static class AssemblyValidator
    {
        private sealed class NodeRecord
        {
            public AssemblyNode Node;
            public Matrix4x4 LocalToRoot;
            public Bounds WorldBounds;
            public bool HasWorldBounds;
            public IReadOnlyList<Bounds> ClearanceVolumes;
            public IReadOnlyList<Matrix4x4> ClearanceVolumeLocalTransforms;
        }

        public static AssemblyValidationResult Validate(AssemblyPlan plan, float boundsEpsilon = 0.0001f,
            bool validateBoundsIntersections = true)
        {
            List<AssemblyValidationIssue> issues = new List<AssemblyValidationIssue>();
            if (plan == null || plan.Root == null)
            {
                issues.Add(new AssemblyValidationIssue(AssemblyValidationIssueCode.MissingRoot,
                    AssemblyIssueSeverity.Error, string.Empty, string.Empty, "Assembly plan has no root node."));
                return new AssemblyValidationResult(issues);
            }
            if (!AssemblyMath.IsFinite(boundsEpsilon) || boundsEpsilon < 0f)
                boundsEpsilon = 0.0001f;

            Dictionary<string, NodeRecord> records = new Dictionary<string, NodeRecord>(StringComparer.Ordinal);
            HashSet<string> childConnections = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> occupiedSlots = new HashSet<string>(StringComparer.Ordinal);
            ValidateNodeRecursive(plan.Root, string.Empty, Matrix4x4.identity, 0, records, issues);

            for (int i = 0; i < plan.Connections.Count; i++)
            {
                AssemblyConnection connection = plan.Connections[i];
                string occupancyKey = connection.ParentNodeId + "|" + connection.ParentSlotId;
                if (!occupiedSlots.Add(occupancyKey))
                    Add(issues, AssemblyValidationIssueCode.SlotAlreadyOccupied, connection.ParentNodeId,
                        connection.ChildNodeId, "More than one child uses parent slot '" + connection.ParentSlotId + "'.");
                if (!childConnections.Add(connection.ChildNodeId))
                    Add(issues, AssemblyValidationIssueCode.ConnectionMismatch, connection.ChildNodeId,
                        connection.ParentNodeId, "Child node has more than one parent connection.");

                NodeRecord parentRecord;
                NodeRecord childRecord;
                if (!records.TryGetValue(connection.ParentNodeId, out parentRecord) ||
                    !records.TryGetValue(connection.ChildNodeId, out childRecord))
                {
                    Add(issues, AssemblyValidationIssueCode.ConnectionMismatch, connection.ParentNodeId,
                        connection.ChildNodeId, "Connection references a node that is not present in the tree.");
                    continue;
                }
                if (childRecord.Node.ParentNodeId != connection.ParentNodeId)
                    Add(issues, AssemblyValidationIssueCode.InvalidParentReference, connection.ChildNodeId,
                        connection.ParentNodeId, "Connection parent does not match the child's ParentNodeId.");

                ShipMountSlot childMount = childRecord.Node.RootMount;
                if (connection.IsSurfaceAttachment)
                {
                    if (childRecord.Node.NodeType != AssemblyNodeType.Part || childMount == null ||
                        childMount.SlotId != connection.ChildMountSlotId)
                    {
                        Add(issues, AssemblyValidationIssueCode.MissingSlot, connection.ParentNodeId,
                            connection.ChildNodeId, "Surface connection does not reference a valid Part root mount.");
                        continue;
                    }
                    if (!ApproximatelySame(childRecord.Node.LocalTransform, connection.ChildLocalTransform, 0.0001f))
                        Add(issues, AssemblyValidationIssueCode.ConnectionMismatch, connection.ParentNodeId,
                            connection.ChildNodeId, "Surface-attached Part transform differs from its recorded placement.");
                    continue;
                }
                ShipMountSlot hostSlot = FindSlot(parentRecord.Node.MountSlots, connection.ParentSlotId);
                if (hostSlot == null || childMount == null || childMount.SlotId != connection.ChildMountSlotId)
                {
                    Add(issues, AssemblyValidationIssueCode.MissingSlot, connection.ParentNodeId,
                        connection.ChildNodeId, "Connection slot references are no longer present in the module contracts.");
                    continue;
                }
                string compatibilityError;
                if (!ModuleCompatibilityRules.CanConnect(hostSlot, childMount, childRecord.Node.ModuleId, out compatibilityError))
                    Add(issues, AssemblyValidationIssueCode.IncompatibleSlotType, connection.ParentNodeId,
                        connection.ChildNodeId, compatibilityError);

                Vector3 moduleScale = connection.ChildLocalTransform.Scale;
                bool partMayUseNonUniformScale = childRecord.Node.NodeType == AssemblyNodeType.Part &&
                    connection.PartTransformOverride != null;
                if (partMayUseNonUniformScale)
                {
                    if (!ScaleWithin(moduleScale.x, hostSlot.Constraints) ||
                        !ScaleWithin(moduleScale.y, hostSlot.Constraints) ||
                        !ScaleWithin(moduleScale.z, hostSlot.Constraints))
                        Add(issues, AssemblyValidationIssueCode.InvalidTransform, connection.ChildNodeId,
                            connection.ParentNodeId, "Part scale must be finite, positive and each axis must satisfy the host slot scale constraints.");
                }
                else if (Mathf.Abs(moduleScale.y - moduleScale.x) > 0.0001f ||
                         Mathf.Abs(moduleScale.z - moduleScale.x) > 0.0001f ||
                         !ScaleWithin(moduleScale.x, hostSlot.Constraints))
                    Add(issues, AssemblyValidationIssueCode.InvalidTransform, connection.ChildNodeId,
                        connection.ParentNodeId, "Child scale is non-uniform or violates the host slot scale constraints.");

                AssemblyTransform expectedTransform = SocketFrame.CalculateAttachment(hostSlot.Frame, childMount.Frame);
                if (connection.PartTransformOverride != null)
                {
                    PartTransformSpec part = connection.PartTransformOverride;
                    expectedTransform = new AssemblyTransform(
                        expectedTransform.Position + expectedTransform.Rotation * part.localOffset,
                        expectedTransform.Rotation * Quaternion.Euler(part.localRotationEuler),
                        Vector3.Scale(expectedTransform.Scale, part.scaleMultiplier));
                }
                if (!ApproximatelySame(expectedTransform, connection.ChildLocalTransform, 0.0001f) ||
                    !ApproximatelySame(childRecord.Node.LocalTransform, connection.ChildLocalTransform, 0.0001f))
                    Add(issues, AssemblyValidationIssueCode.ConnectionMismatch, connection.ParentNodeId,
                        connection.ChildNodeId, "Stored child transform does not match the transform calculated from the two mount frames.");

                if ((hostSlot.Bulkhead == null) != (childMount.Bulkhead == null))
                {
                    Add(issues, AssemblyValidationIssueCode.MissingBulkhead, connection.ParentNodeId,
                        connection.ChildNodeId, "One side of the connection is missing a BulkheadSpec.");
                }
                else if (hostSlot.Bulkhead != null)
                {
                    Vector3 childRightInHost = connection.ChildLocalTransform.Rotation * childMount.Frame.Right;
                    bool reflectX = Vector3.Dot(childRightInHost, hostSlot.Frame.Right) < 0f;
                    BulkheadMatchResult match;
                    string bulkheadError;
                    if (!BulkheadMatcher.TryMatch(hostSlot.Bulkhead, childMount.Bulkhead, reflectX, out match, out bulkheadError))
                        Add(issues, AssemblyValidationIssueCode.BulkheadMismatch, connection.ParentNodeId,
                            connection.ChildNodeId, bulkheadError);
                }
            }

            foreach (KeyValuePair<string, NodeRecord> pair in records)
            {
                NodeRecord record = pair.Value;
                if (record.Node.ParentNodeId.Length > 0 && !childConnections.Contains(record.Node.NodeId))
                    Add(issues, AssemblyValidationIssueCode.MissingParentConnection, record.Node.NodeId,
                        record.Node.ParentNodeId, "Non-root node has no matching assembly connection.");
            }

            if (validateBoundsIntersections)
                ValidateBoundsIntersections(records, plan, boundsEpsilon, issues);
            return new AssemblyValidationResult(issues);
        }

        private static void ValidateNodeRecursive(AssemblyNode node, string expectedParentId,
            Matrix4x4 parentToRoot, int depth, Dictionary<string, NodeRecord> records,
            List<AssemblyValidationIssue> issues)
        {
            if (node == null) return;
            if (depth > 32)
            {
                Add(issues, AssemblyValidationIssueCode.ExcessiveDepth, node.NodeId, expectedParentId,
                    "Assembly hierarchy exceeds 32 levels.");
                return;
            }
            if (node.ParentNodeId != (expectedParentId ?? string.Empty))
                Add(issues, AssemblyValidationIssueCode.InvalidParentReference, node.NodeId, expectedParentId,
                    "ParentNodeId does not match the containing tree node.");
            if (records.ContainsKey(node.NodeId))
            {
                Add(issues, AssemblyValidationIssueCode.DuplicateNodeId, node.NodeId, expectedParentId,
                    "Node ID is duplicated in the assembly tree.");
                return;
            }

            Matrix4x4 localToRoot = parentToRoot * node.LocalTransform.Matrix;
            NodeRecord record = new NodeRecord
            {
                Node = node,
                LocalToRoot = localToRoot,
                ClearanceVolumes = node.LocalClearanceVolumes,
                ClearanceVolumeLocalTransforms = node.LocalClearanceVolumeLocalTransforms
            };
            if (node.HasLocalBounds)
            {
                if (!AssemblyMath.IsValidBounds(node.LocalBounds))
                    Add(issues, AssemblyValidationIssueCode.InvalidBounds, node.NodeId, expectedParentId,
                        "Module declares invalid local bounds.");
                else
                {
                    record.HasWorldBounds = true;
                    record.WorldBounds = AssemblyMath.TransformBounds(node.LocalBounds, localToRoot);
                    // Keep broad-phase conservative even for contracts that provide oriented
                    // clearance sections separately from their aggregate LocalBounds.
                    for (int volumeIndex = 0; volumeIndex < record.ClearanceVolumes.Count; volumeIndex++)
                    {
                        Matrix4x4 sectionToRoot = localToRoot *
                            record.ClearanceVolumeLocalTransforms[volumeIndex];
                        record.WorldBounds.Encapsulate(AssemblyMath.TransformBounds(
                            record.ClearanceVolumes[volumeIndex], sectionToRoot));
                    }
                }
            }
            records.Add(node.NodeId, record);

            HashSet<string> slotIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < node.MountSlots.Count; i++)
            {
                ShipMountSlot slot = node.MountSlots[i];
                if (slot == null || !slotIds.Add(slot.SlotId))
                    Add(issues, AssemblyValidationIssueCode.DuplicateSlotId, node.NodeId, string.Empty,
                        "Module contains a null or duplicate output slot.");
            }
            for (int i = 0; i < node.Children.Count; i++)
                ValidateNodeRecursive(node.Children[i], node.NodeId, localToRoot, depth + 1, records, issues);
        }

        private static void ValidateBoundsIntersections(Dictionary<string, NodeRecord> records,
            AssemblyPlan plan, float epsilon, List<AssemblyValidationIssue> issues)
        {
            List<NodeRecord> bounded = new List<NodeRecord>();
            foreach (KeyValuePair<string, NodeRecord> pair in records)
                if (pair.Value.HasWorldBounds) bounded.Add(pair.Value);

            for (int i = 0; i < bounded.Count; i++)
            {
                for (int j = i + 1; j < bounded.Count; j++)
                {
                    NodeRecord a = bounded[i];
                    NodeRecord b = bounded[j];
                    Bounds broadIntersection;
                    if (!AssemblyMath.TryGetIntersection(a.WorldBounds, b.WorldBounds, out broadIntersection))
                        continue;

                    NodeRecord parent = null;
                    NodeRecord child = null;
                    NodeRecord commonParent = null;
                    if (b.Node.ParentNodeId == a.Node.NodeId) { parent = a; child = b; }
                    else if (a.Node.ParentNodeId == b.Node.NodeId) { parent = b; child = a; }
                    else if (!string.IsNullOrEmpty(a.Node.ParentNodeId) &&
                        string.Equals(a.Node.ParentNodeId, b.Node.ParentNodeId, StringComparison.Ordinal))
                        records.TryGetValue(a.Node.ParentNodeId, out commonParent);

                    bool clearanceOverlap = false;
                    bool hasPermissionFrameIntersection = false;
                    Bounds permissionFrameIntersection = new Bounds();
                    int firstASectionIndex = -1;
                    int firstBSectionIndex = -1;
                    Bounds firstPairIntersection = new Bounds();

                    // Root-space is the safe default for non-direct ancestor/descendant or
                    // cross-branch pairs. Identity would compare unrelated node-local frames and
                    // could silently skip a real overlap when their local AABBs do not intersect.
                    Matrix4x4 aToPermission = a.LocalToRoot;
                    Matrix4x4 bToPermission = b.LocalToRoot;
                    if (parent != null)
                    {
                        aToPermission = parent == a ? Matrix4x4.identity :
                            parent.LocalToRoot.inverse * a.LocalToRoot;
                        bToPermission = parent == b ? Matrix4x4.identity :
                            parent.LocalToRoot.inverse * b.LocalToRoot;
                    }
                    else if (commonParent != null)
                    {
                        aToPermission = commonParent.LocalToRoot.inverse * a.LocalToRoot;
                        bToPermission = commonParent.LocalToRoot.inverse * b.LocalToRoot;
                    }

                    for (int av = 0; av < a.ClearanceVolumes.Count; av++)
                    {
                        for (int bv = 0; bv < b.ClearanceVolumes.Count; bv++)
                        {
                            Bounds aSection = a.ClearanceVolumes[av];
                            Bounds bSection = b.ClearanceVolumes[bv];
                            Matrix4x4 aSectionToRoot = a.LocalToRoot *
                                a.ClearanceVolumeLocalTransforms[av];
                            Matrix4x4 bSectionToRoot = b.LocalToRoot *
                                b.ClearanceVolumeLocalTransforms[bv];
                            if (!AssemblyMath.IntersectsObb(aSection, aSectionToRoot,
                                bSection, bSectionToRoot, epsilon))
                                continue;

                            clearanceOverlap = true;
                            // Evaluate each oriented section in the exact coordinate frame in
                            // which the slot/sibling permission was authored.
                            Bounds aInPermissionFrame = AssemblyMath.TransformBounds(aSection,
                                aToPermission * a.ClearanceVolumeLocalTransforms[av]);
                            Bounds bInPermissionFrame = AssemblyMath.TransformBounds(bSection,
                                bToPermission * b.ClearanceVolumeLocalTransforms[bv]);
                            Bounds pairIntersection;
                            if (!AssemblyMath.TryGetIntersection(aInPermissionFrame, bInPermissionFrame,
                                out pairIntersection))
                                continue;
                            if (!hasPermissionFrameIntersection)
                            {
                                permissionFrameIntersection = pairIntersection;
                                firstPairIntersection = pairIntersection;
                                firstASectionIndex = av;
                                firstBSectionIndex = bv;
                                hasPermissionFrameIntersection = true;
                            }
                            else permissionFrameIntersection.Encapsulate(pairIntersection);
                        }
                    }

                    if (!clearanceOverlap || !hasPermissionFrameIntersection) continue;

                    bool allowed = false;
                    if (parent != null)
                    {
                        AssemblyConnection connection = FindConnection(plan.Connections,
                            parent.Node.NodeId, child.Node.NodeId);
                        ShipMountSlot slot = connection == null ? null :
                            FindSlot(parent.Node.MountSlots, connection.ParentSlotId);
                        if (connection != null && connection.IsSurfaceAttachment &&
                            connection.HasAllowedIntersectionBounds)
                        {
                            allowed = AssemblyMath.ContainsBounds(
                                connection.AllowedIntersectionBoundsInParent,
                                permissionFrameIntersection, epsilon);
                        }
                        else if (slot != null && slot.HasAllowedIntersectionBounds)
                        {
                            allowed = AssemblyMath.ContainsBounds(slot.AllowedIntersectionBounds,
                                permissionFrameIntersection, epsilon);
                        }
                    }
                    else if (commonParent != null)
                    {
                        for (int permissionIndex = 0;
                            permissionIndex < plan.SiblingOverlapPermissions.Count; permissionIndex++)
                        {
                            AssemblySiblingOverlapPermission permission =
                                plan.SiblingOverlapPermissions[permissionIndex];
                            if (!permission.Matches(commonParent.Node.NodeId,
                                a.Node.NodeId, b.Node.NodeId))
                                continue;
                            allowed = AssemblyMath.ContainsBounds(
                                permission.AllowedIntersectionBoundsInParent,
                                permissionFrameIntersection, epsilon);
                            break;
                        }
                    }

                    if (!allowed)
                    {
                        string permissionFrameName = parent != null ? parent.Node.NodeId :
                            (commonParent != null ? commonParent.Node.NodeId : "<root>");
                        string permissionDetails = "No matching parent-slot or sibling permission was found.";
                        if (parent != null)
                        {
                            AssemblyConnection diagnosticConnection = FindConnection(plan.Connections,
                                parent.Node.NodeId, child.Node.NodeId);
                            ShipMountSlot diagnosticSlot = diagnosticConnection == null ? null :
                                FindSlot(parent.Node.MountSlots, diagnosticConnection.ParentSlotId);
                            if (diagnosticConnection != null && diagnosticConnection.IsSurfaceAttachment)
                            {
                                permissionDetails = "SurfaceConnection=true; HasAllowedIntersectionBounds=" +
                                    diagnosticConnection.HasAllowedIntersectionBounds +
                                    "; AllowedIntersectionBoundsInParent=" +
                                    (diagnosticConnection.HasAllowedIntersectionBounds
                                        ? diagnosticConnection.AllowedIntersectionBoundsInParent.ToString() : "<not generated");
                            }
                            else if (diagnosticSlot != null)
                                permissionDetails = "ParentSlot=" + diagnosticSlot.SlotId +
                                    "; AllowedIntersectionBounds=" +
                                    (diagnosticSlot.HasAllowedIntersectionBounds
                                        ? diagnosticSlot.AllowedIntersectionBounds.ToString() : "<not declared");
                            else if (diagnosticConnection != null)
                                permissionDetails = "ConnectionFound=true; ParentSlotId=" +
                                    diagnosticConnection.ParentSlotId + "; IsSurfaceAttachment=false";
                        }
                        Add(issues, AssemblyValidationIssueCode.ForbiddenBoundsIntersection,
                            a.Node.NodeId, b.Node.NodeId,
                            "Transformed module clearance volumes overlap outside the explicitly allowed intersection zone. " +
                            "OBB-SAT matched section pair A[" + firstASectionIndex + "]=" +
                            (firstASectionIndex >= 0 ? a.ClearanceVolumes[firstASectionIndex].ToString() : "<none") +
                            " / B[" + firstBSectionIndex + "]=" +
                            (firstBSectionIndex >= 0 ? b.ClearanceVolumes[firstBSectionIndex].ToString() : "<none") +
                            "; first pair AABB intersection in permission frame=" + firstPairIntersection +
                            "; combined pair intersection=" + permissionFrameIntersection +
                            "; permission frame=" + permissionFrameName +
                            "; A.LocalToRoot=" + a.LocalToRoot + "; B.LocalToRoot=" + b.LocalToRoot +
                            "; " + permissionDetails + ". Inspect the corresponding triangle geometry.");
                    }
                }
            }
        }

        private static bool ApproximatelySame(AssemblyTransform a, AssemblyTransform b, float epsilon)
        {
            if (Vector3.Distance(a.Position, b.Position) > epsilon) return false;
            if (Vector3.Distance(a.Scale, b.Scale) > epsilon) return false;
            return 1f - Mathf.Abs(Quaternion.Dot(a.Rotation, b.Rotation)) <= epsilon;
        }

        private static AssemblyConnection FindConnection(IReadOnlyList<AssemblyConnection> connections,
            string parentId, string childId)
        {
            for (int i = 0; i < connections.Count; i++)
                if (connections[i].ParentNodeId == parentId && connections[i].ChildNodeId == childId)
                    return connections[i];
            return null;
        }

        private static bool ScaleWithin(float value, ModuleConstraints constraints)
        {
            return AssemblyMath.IsFinite(value) && value > 0f &&
                value >= constraints.MinimumUniformScale && value <= constraints.MaximumUniformScale;
        }

        private static ShipMountSlot FindSlot(IReadOnlyList<ShipMountSlot> slots, string slotId)
        {
            for (int i = 0; i < slots.Count; i++)
                if (slots[i] != null && slots[i].SlotId == slotId) return slots[i];
            return null;
        }

        private static void Add(List<AssemblyValidationIssue> issues, AssemblyValidationIssueCode code,
            string nodeId, string relatedNodeId, string message)
        {
            issues.Add(new AssemblyValidationIssue(code, AssemblyIssueSeverity.Error, nodeId, relatedNodeId, message));
        }
    }
}
