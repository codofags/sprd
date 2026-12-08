using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Deterministic tree builder. Each child is positioned by mating the host slot frame to the
    /// child module's root mount frame; callers do not supply hand-tuned placement transforms.
    /// </summary>
    public sealed class AssemblyBuilder
    {
        private sealed class NodeDraft
        {
            public string NodeId;
            public string ParentNodeId;
            public ModuleMountContract Contract;
            public AssemblyTransform LocalTransform;
            public List<NodeDraft> Children = new List<NodeDraft>();
            public HashSet<string> OccupiedSlots = new HashSet<string>(StringComparer.Ordinal);
        }

        private readonly Dictionary<string, NodeDraft> nodes = new Dictionary<string, NodeDraft>(StringComparer.Ordinal);
        private readonly List<AssemblyConnection> connections = new List<AssemblyConnection>();
        private readonly List<AssemblySiblingOverlapPermission> siblingOverlapPermissions =
            new List<AssemblySiblingOverlapPermission>();
        private NodeDraft root;

        public bool HasRoot { get { return root != null; } }

        public void SetRoot(string nodeId, ModuleMountContract rootContract)
        {
            if (root != null) throw new InvalidOperationException("Assembly root has already been assigned.");
            if (string.IsNullOrEmpty(nodeId)) throw new ArgumentException("Root node ID cannot be empty.", nameof(nodeId));
            if (rootContract == null) throw new ArgumentNullException(nameof(rootContract));
            if (rootContract.RootMount != null)
                throw new ArgumentException("Root module cannot require an external mounting slot.", nameof(rootContract));
            root = new NodeDraft
            {
                NodeId = nodeId,
                ParentNodeId = string.Empty,
                Contract = rootContract,
                LocalTransform = AssemblyTransform.Identity
            };
            nodes.Add(nodeId, root);
        }

        public bool TryAttach(string parentNodeId, string parentSlotId,
            string childNodeId, ModuleMountContract childContract, out string error)
        {
            return TryAttach(parentNodeId, parentSlotId, childNodeId, childContract, null, out error);
        }

        /// <summary>Attaches a freeform Part to a declared socket and applies its per-node TRS override.</summary>
        public bool TryAttach(string parentNodeId, string parentSlotId,
            string childNodeId, ModuleMountContract childContract, PartTransformSpec partTransform, out string error)
        {
            error = string.Empty;
            if (root == null)
            {
                error = "SetRoot must be called before attaching modules.";
                return false;
            }
            if (string.IsNullOrEmpty(parentNodeId) || !nodes.ContainsKey(parentNodeId))
            {
                error = "Parent node '" + parentNodeId + "' does not exist.";
                return false;
            }
            if (string.IsNullOrEmpty(parentSlotId))
            {
                error = "Parent slot ID cannot be empty.";
                return false;
            }
            if (string.IsNullOrEmpty(childNodeId))
            {
                error = "Child node ID cannot be empty.";
                return false;
            }
            if (nodes.ContainsKey(childNodeId))
            {
                error = "Duplicate assembly node ID '" + childNodeId + "'.";
                return false;
            }
            if (childContract == null || childContract.RootMount == null)
            {
                error = "Attached module must provide exactly one root mount contract.";
                return false;
            }
            if (childContract.NodeType == AssemblyNodeType.Root)
            {
                error = "A child module cannot use the Root node type.";
                return false;
            }

            NodeDraft parent = nodes[parentNodeId];
            ShipMountSlot hostSlot = FindSlot(parent.Contract.ProvidedSlots, parentSlotId);
            if (hostSlot == null)
            {
                error = "Parent node '" + parentNodeId + "' has no slot named '" + parentSlotId + "'.";
                return false;
            }
            if (parent.OccupiedSlots.Contains(parentSlotId))
            {
                error = "Parent slot '" + parentSlotId + "' is already occupied.";
                return false;
            }
            if (!ModuleCompatibilityRules.CanConnect(hostSlot, childContract.RootMount, childContract.ModuleId, out error))
                return false;

            AssemblyTransform childTransform;
            try
            {
                childTransform = SocketFrame.CalculateAttachment(hostSlot.Frame, childContract.RootMount.Frame);
            }
            catch (Exception exception)
            {
                error = "Could not calculate attachment transform: " + exception.Message;
                return false;
            }

            PartTransformSpec safePartTransform = null;
            if (partTransform != null)
            {
                try
                {
                    // Blueprint nodes are immutable snapshots. Never sanitize their serialized
                    // PartTransformSpec in place while resolving an assembly.
                    safePartTransform = partTransform.Clone();
                    safePartTransform.Sanitize();
                    if (hostSlot.Bulkhead != null &&
                        (safePartTransform.localOffset.sqrMagnitude > 1e-8f ||
                         safePartTransform.localRotationEuler.sqrMagnitude > 1e-8f ||
                         Vector3.Distance(safePartTransform.scaleMultiplier, Vector3.one) > 1e-5f))
                        throw new InvalidOperationException("Socket-attached Parts on a bulkhead interface cannot override the matched frame; use a Utility socket or adjust the part's geometry dimensions.");
                    Vector3 offset = childTransform.Rotation * safePartTransform.localOffset;
                    Quaternion rotation = childTransform.Rotation * Quaternion.Euler(safePartTransform.localRotationEuler);
                    Vector3 scale = Vector3.Scale(childTransform.Scale, safePartTransform.scaleMultiplier);
                    childTransform = new AssemblyTransform(childTransform.Position + offset, rotation, scale);
                }
                catch (Exception exception)
                {
                    error = "Part transform override is invalid: " + exception.Message;
                    return false;
                }
            }

            BulkheadMatchResult bulkheadMatch = null;
            BulkheadSpec hostBulkhead = hostSlot.Bulkhead;
            BulkheadSpec childBulkhead = childContract.RootMount.Bulkhead;
            if ((hostBulkhead == null) != (childBulkhead == null))
            {
                error = "Both sides of a connection must either declare a BulkheadSpec or omit it.";
                return false;
            }
            if (hostBulkhead != null)
            {
                Vector3 childRightInHost = childTransform.Rotation * childContract.RootMount.Frame.Right;
                bool reflectChildX = Vector3.Dot(childRightInHost, hostSlot.Frame.Right) < 0f;
                if (!BulkheadMatcher.TryMatch(hostBulkhead, childBulkhead, reflectChildX,
                    out bulkheadMatch, out error)) return false;
            }

            Vector3 attachmentScale = childTransform.Scale;
            if (!ScaleWithin(attachmentScale.x, hostSlot.Constraints) ||
                !ScaleWithin(attachmentScale.y, hostSlot.Constraints) ||
                !ScaleWithin(attachmentScale.z, hostSlot.Constraints))
            {
                error = "Calculated module scale violates slot constraints.";
                return false;
            }

            NodeDraft child = new NodeDraft
            {
                NodeId = childNodeId,
                ParentNodeId = parentNodeId,
                Contract = childContract,
                LocalTransform = childTransform
            };
            parent.Children.Add(child);
            parent.OccupiedSlots.Add(parentSlotId);
            nodes.Add(childNodeId, child);
            connections.Add(new AssemblyConnection(parentNodeId, parentSlotId, childNodeId,
                childContract.RootMount.SlotId, childTransform, bulkheadMatch,
                false, null, safePartTransform));
            return true;
        }

        /// <summary>
        /// Declares one intentional AABB envelope overlap between two already attached siblings.
        /// The permitted box is expressed in the common parent's local coordinate space.
        /// This is a narrow exception for known interlocking assemblies, not a substitute for
        /// triangle-level collision validation.
        /// </summary>
        /// <summary>Attaches a freeform part to an arbitrary point/normal in its parent's local surface frame.</summary>
        public bool TryAttachSurface(string parentNodeId, string childNodeId, ModuleMountContract childContract,
            SurfaceAttachmentSpec attachment, PartTransformSpec partTransform, out string error)
        {
            error = string.Empty;
            if (root == null) { error = "SetRoot must be called before attaching modules."; return false; }
            NodeDraft parent;
            if (!nodes.TryGetValue(parentNodeId ?? string.Empty, out parent))
            { error = "Surface attachment parent '" + parentNodeId + "' does not exist."; return false; }
            if (string.IsNullOrEmpty(childNodeId) || nodes.ContainsKey(childNodeId))
            { error = "Surface attachment child ID is empty or already exists."; return false; }
            if (childContract == null || childContract.RootMount == null || childContract.NodeType != AssemblyNodeType.Part)
            { error = "Surface-attached children must be Part modules with a root mount contract."; return false; }
            if (attachment == null) { error = "SurfaceAttachmentSpec is required."; return false; }
            if (attachment.mode != PartAttachmentMode.Surface)
            { error = "TryAttachSurface requires Surface attachment mode."; return false; }
            SurfaceAttachmentSpec safeAttachment = attachment.Clone();
            safeAttachment.Sanitize();
            PartTransformSpec safePartTransform = partTransform == null ? null : partTransform.Clone();
            if (safePartTransform != null) safePartTransform.Sanitize();
            Vector3 normal = safeAttachment.parentLocalNormal;
            if (!AssemblyMath.IsFinite(safeAttachment.parentLocalPoint) || !AssemblyMath.IsFinite(normal) || normal.sqrMagnitude < 1e-8f)
            { error = "Surface attachment point/normal is invalid."; return false; }
            if (!AssemblyMath.IsFinite(safeAttachment.localOffset) || !AssemblyMath.IsFinite(safeAttachment.localRotationEuler) ||
                !AssemblyMath.IsFinite(safeAttachment.embedDepth) || safeAttachment.embedDepth < 0f || safeAttachment.embedDepth > .1f)
            { error = "Surface attachment offset, rotation or embedDepth is invalid."; return false; }
            normal.Normalize();
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.forward, normal);
            AssemblyTransform childTransform;
            try
            {
                Vector3 offset = safeAttachment.localOffset + (safePartTransform == null ? Vector3.zero : safePartTransform.localOffset);
                Vector3 position = safeAttachment.parentLocalPoint - normal * safeAttachment.embedDepth + offset;
                SocketFrame hostFrame = SocketFrame.FromForward(position, normal, up);
                childTransform = SocketFrame.CalculateAttachment(hostFrame, childContract.RootMount.Frame);
                Vector3 scale = safePartTransform == null ? Vector3.one : safePartTransform.scaleMultiplier;
                if (scale.x <= 0f || scale.y <= 0f || scale.z <= 0f || !AssemblyMath.IsFinite(scale))
                    throw new ArgumentOutOfRangeException(nameof(partTransform), "Part scale multipliers must be finite and positive.");
                Quaternion localRotation = Quaternion.Euler(safeAttachment.localRotationEuler +
                    (safePartTransform == null ? Vector3.zero : safePartTransform.localRotationEuler));
                childTransform = new AssemblyTransform(childTransform.Position,
                    childTransform.Rotation * localRotation, Vector3.Scale(childTransform.Scale, scale));
            }
            catch (Exception exception) { error = "Could not solve surface attachment: " + exception.Message; return false; }
            NodeDraft child = new NodeDraft { NodeId = childNodeId, ParentNodeId = parentNodeId,
                Contract = childContract, LocalTransform = childTransform };
            parent.Children.Add(child);
            nodes.Add(childNodeId, child);
            Bounds? mountZone = null;
            if (parent.Contract.HasLocalBounds && childContract.HasLocalBounds)
            {
                // Only the thin root-mount collar is allowed to intersect the host envelope.
                // Compute the zone against the parent's actual clearance sections, not its
                // aggregate broad-phase LocalBounds (which may be a large saucer-like envelope).
                float baseThickness = Mathf.Clamp(safeAttachment.embedDepth + 0.025f, 0.025f, 0.075f);
                Bounds baseSlab = new Bounds(Vector3.zero,
                    new Vector3(safeAttachment.mountFootprint.x, safeAttachment.mountFootprint.y, baseThickness));
                Bounds baseInParent = AssemblyMath.TransformBounds(baseSlab, childTransform.Matrix);
                IReadOnlyList<Bounds> parentVolumes = parent.Contract.LocalClearanceVolumes;
                IReadOnlyList<Matrix4x4> parentVolumeTransforms =
                    parent.Contract.LocalClearanceVolumeLocalTransforms;
                bool hasMountIntersection = false;
                Bounds combinedMountIntersection = new Bounds();
                for (int volumeIndex = 0; volumeIndex < parentVolumes.Count; volumeIndex++)
                {
                    Bounds parentSection = parentVolumes[volumeIndex];
                    Matrix4x4 parentSectionToParent = parentVolumeTransforms[volumeIndex];
                    if (!AssemblyMath.IntersectsObb(parentSection, parentSectionToParent,
                        baseSlab, childTransform.Matrix))
                        continue;

                    Bounds parentSectionInParent = AssemblyMath.TransformBounds(
                        parentSection, parentSectionToParent);
                    Bounds intersection;
                    if (!AssemblyMath.TryGetIntersection(parentSectionInParent, baseInParent, out intersection))
                        continue;
                    if (!hasMountIntersection)
                    {
                        combinedMountIntersection = intersection;
                        hasMountIntersection = true;
                    }
                    else combinedMountIntersection.Encapsulate(intersection);
                }
                if (hasMountIntersection) mountZone = combinedMountIntersection;
            }
            connections.Add(new AssemblyConnection(parentNodeId, "surface:" + childNodeId,
                childNodeId, childContract.RootMount.SlotId, childTransform, null, true, mountZone, safePartTransform));
            return true;
        }

        public bool AllowSiblingOverlap(string parentNodeId, string firstChildNodeId,
            string secondChildNodeId, Bounds allowedIntersectionBoundsInParent, out string error)
        {
            error = string.Empty;
            NodeDraft parent;
            NodeDraft first;
            NodeDraft second;
            if (!nodes.TryGetValue(parentNodeId ?? string.Empty, out parent) ||
                !nodes.TryGetValue(firstChildNodeId ?? string.Empty, out first) ||
                !nodes.TryGetValue(secondChildNodeId ?? string.Empty, out second))
            {
                error = "Sibling overlap permission references a missing parent or child node.";
                return false;
            }
            if (!string.Equals(first.ParentNodeId, parentNodeId, StringComparison.Ordinal) ||
                !string.Equals(second.ParentNodeId, parentNodeId, StringComparison.Ordinal))
            {
                error = "Sibling overlap permission can only be declared for two immediate children of the same parent.";
                return false;
            }
            if (string.Equals(firstChildNodeId, secondChildNodeId, StringComparison.Ordinal))
            {
                error = "A node cannot be declared as overlapping itself.";
                return false;
            }
            if (!AssemblyMath.IsValidBounds(allowedIntersectionBoundsInParent) ||
                allowedIntersectionBoundsInParent.size.x <= 0f ||
                allowedIntersectionBoundsInParent.size.y <= 0f ||
                allowedIntersectionBoundsInParent.size.z <= 0f)
            {
                error = "Allowed sibling overlap bounds must be finite and have positive size.";
                return false;
            }
            for (int i = 0; i < siblingOverlapPermissions.Count; i++)
            {
                if (siblingOverlapPermissions[i].Matches(parentNodeId, firstChildNodeId, secondChildNodeId))
                {
                    error = "A sibling overlap permission for this pair already exists.";
                    return false;
                }
            }

            siblingOverlapPermissions.Add(new AssemblySiblingOverlapPermission(parentNodeId,
                firstChildNodeId, secondChildNodeId, allowedIntersectionBoundsInParent));
            return true;
        }

        public AssemblyPlan Build()
        {
            if (root == null) throw new InvalidOperationException("Assembly root has not been assigned.");
            AssemblyNode immutableRoot = BuildNode(root);
            return new AssemblyPlan(immutableRoot, connections, siblingOverlapPermissions);
        }

        private static AssemblyNode BuildNode(NodeDraft draft)
        {
            List<AssemblyNode> children = new List<AssemblyNode>(draft.Children.Count);
            for (int i = 0; i < draft.Children.Count; i++) children.Add(BuildNode(draft.Children[i]));
            return new AssemblyNode(draft.NodeId, draft.ParentNodeId, draft.Contract, draft.LocalTransform, children);
        }

        private static bool ScaleWithin(float value, ModuleConstraints constraints)
        {
            return AssemblyMath.IsFinite(value) && value > 0f &&
                value >= constraints.MinimumUniformScale && value <= constraints.MaximumUniformScale;
        }

        private static ShipMountSlot FindSlot(IReadOnlyList<ShipMountSlot> slots, string slotId)
        {
            for (int i = 0; i < slots.Count; i++)
                if (string.Equals(slots[i].SlotId, slotId, StringComparison.Ordinal)) return slots[i];
            return null;
        }
    }
}
