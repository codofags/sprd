using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Immutable v6 generation snapshot used by the active SporeFreeform and saved family/scheme documents.</summary>
    [Serializable]
    public sealed class ShipBlueprintV6
    {
        [SerializeField] private ShipDNA dna;
        [SerializeField] private ShipBlueprintNode root;
        [SerializeField] private int schemaVersion;

        public const int CurrentSchemaVersion = 3;
        public ShipDNA DNA => dna;
        public ShipBlueprintNode Root => root;
        public int SchemaVersion => schemaVersion;

        public ShipBlueprintV6(ShipDNA dna, ShipBlueprintNode root, int schemaVersion = CurrentSchemaVersion)
        {
            this.dna = dna ?? throw new ArgumentNullException(nameof(dna));
            this.root = root ?? throw new ArgumentNullException(nameof(root));
            this.schemaVersion = schemaVersion > 0 ? schemaVersion : CurrentSchemaVersion;
            ValidateTree(this.root, string.Empty, 0, new HashSet<string>());
            if (this.root.Role != ShipBlueprintNodeRole.Root)
                throw new ArgumentException("Blueprint root must have role Root.", nameof(root));
        }

        private static void ValidateTree(ShipBlueprintNode node, string expectedParentId, int depth,
            HashSet<string> ids)
        {
            if (node == null) throw new ArgumentException("Blueprint tree contains a null node.");
            if (depth > 32) throw new ArgumentException("Blueprint tree exceeds the maximum supported depth.");
            if (string.IsNullOrEmpty(node.NodeId)) throw new ArgumentException("Blueprint node ID cannot be empty.");
            if (node.ParentNodeId != (expectedParentId ?? string.Empty))
                throw new ArgumentException("Invalid parent ID for node '" + node.NodeId + "'.");
            if (!Enum.IsDefined(typeof(ShipBlueprintNodeRole), node.Role))
                throw new ArgumentException("Unknown node role for node '" + node.NodeId + "'.");
            if (!ids.Add(node.NodeId))
                throw new ArgumentException("Duplicate node ID '" + node.NodeId + "'.");
            if (node.Children.Count > 1024)
                throw new ArgumentException("Node '" + node.NodeId + "' has too many children.");
            for (int i = 0; i < node.Children.Count; i++)
                ValidateTree(node.Children[i], node.NodeId, depth + 1, ids);
        }

        /// <summary>Stable content fingerprint used by determinism tests and cache invalidation.</summary>
        public uint ComputeFingerprint()
        {
            uint hash = 2166136261u;
            hash = Add(hash, schemaVersion);
            hash = Add(hash, dna.Seed);
            hash = Add(hash, dna.GeneratorVersion);
            hash = Add(hash, SeedContext.AlgorithmVersion);
            hash = Add(hash, (int)dna.Family);
            hash = Add(hash, SeedContext.StableHash(dna.PaletteId));
            hash = Add(hash, SeedContext.StableHash(dna.ShipName));
            hash = Add(hash, (int)dna.AssemblyMode);

            ShipParameterValues p = dna.Parameters.Values;
            hash = AddFloat(hash, p.hullLength);
            hash = AddFloat(hash, p.hullWidth);
            hash = AddFloat(hash, p.hullHeight);
            hash = AddFloat(hash, p.armorThickness);
            hash = AddFloat(hash, p.wingSpan);
            hash = AddFloat(hash, p.wingRootChord);
            hash = AddFloat(hash, p.wingTipChord);
            hash = AddFloat(hash, p.wingSweep);
            hash = AddFloat(hash, p.wingDihedral);
            hash = AddFloat(hash, p.cockpitScale);
            hash = AddFloat(hash, p.engineScale);
            hash = AddFloat(hash, p.detailDensity);
            hash = AddFloat(hash, p.asymmetry);
            hash = AddFloat(hash, p.wingRailT);
            hash = AddFloat(hash, p.cockpitRailT);
            hash = AddFloat(hash, p.sidePodRailT);
            hash = Add(hash, p.layoutRailsInitialized ? 1 : 0);
            hash = AddNode(hash, root);
            return hash;
        }

        /// <summary>Returns a copy with replacement immutable DNA while preserving the assembly tree and node sub-seeds.</summary>
        public ShipBlueprintV6 WithDNA(ShipDNA replacementDNA)
        {
            if (replacementDNA == null) throw new ArgumentNullException(nameof(replacementDNA));
            return new ShipBlueprintV6(replacementDNA, root, schemaVersion);
        }

        /// <summary>Returns a copy with one node's lock flag changed; all sub-seeds stay intact.</summary>
        public ShipBlueprintV6 WithNodeLocked(string nodeId, bool locked)
        {
            bool found = false;
            ShipBlueprintNode updatedRoot = RewriteNode(root, nodeId, node =>
            {
                found = true;
                return node.WithLocked(locked);
            });
            if (!found) throw new ArgumentException("No assembly node with ID '" + nodeId + "'.", nameof(nodeId));
            return new ShipBlueprintV6(dna, updatedRoot, schemaVersion);
        }

        /// <summary>Returns a copy with a selected module implementation assigned to a node.</summary>
        public ShipBlueprintV6 WithNodeModule(string nodeId, string moduleId)
        {
            bool found = false;
            ShipBlueprintNode updatedRoot = RewriteNode(root, nodeId, node =>
            {
                found = true;
                return node.WithModuleId(moduleId);
            });
            if (!found) throw new ArgumentException("No assembly node with ID '" + nodeId + "'.", nameof(nodeId));
            return new ShipBlueprintV6(dna, updatedRoot, schemaVersion);
        }

        /// <summary>Returns a copy with only one node's isolated random seed changed.</summary>
        public ShipBlueprintV6 WithNodePartPlacement(string nodeId, PartTransformSpec transform, SurfaceAttachmentSpec attachment)
        {
            bool found = false;
            ShipBlueprintNode updatedRoot = RewriteNode(root, nodeId, node =>
            {
                found = true;
                return node.WithPartPlacement(transform, attachment);
            });
            if (!found) throw new ArgumentException("No Blueprint node with ID '" + nodeId + "'.", nameof(nodeId));
            return new ShipBlueprintV6(dna, updatedRoot, CurrentSchemaVersion);
        }


        public ShipBlueprintV6 WithNodePaintSpec(string nodeId, PartPaintSpec paintSpec)
        {
            bool found = false;
            ShipBlueprintNode updatedRoot = RewriteNode(root, nodeId, node =>
            {
                found = true;
                return node.WithPaintSpec(paintSpec);
            });
            if (!found) throw new ArgumentException("No Blueprint node with ID '" + nodeId + "'.", nameof(nodeId));
            return new ShipBlueprintV6(dna, updatedRoot, schemaVersion);
        }

        public ShipBlueprintV6 WithNodeSubSeed(string nodeId, int subSeed)
        {
            bool found = false;
            ShipBlueprintNode updatedRoot = RewriteNode(root, nodeId, node =>
            {
                found = true;
                return node.WithSubSeed(subSeed);
            });
            if (!found) throw new ArgumentException("No assembly node with ID '" + nodeId + "'.", nameof(nodeId));
            return new ShipBlueprintV6(dna, updatedRoot, schemaVersion);
        }

        public ShipBlueprintV6 WithAddedChild(string parentNodeId, ShipBlueprintNode child)
        {
            if (child == null) throw new ArgumentNullException(nameof(child));
            ShipBlueprintNode parent = FindNode(Root, parentNodeId);
            if (parent == null) throw new ArgumentException("Unknown parent node '" + parentNodeId + "'.", nameof(parentNodeId));
            if (child.ParentNodeId != parentNodeId) throw new ArgumentException("New child ParentNodeId must match the selected parent.", nameof(child));
            ShipBlueprintNode updated = RewriteNode(root, parentNodeId, node =>
            {
                List<ShipBlueprintNode> children = new List<ShipBlueprintNode>(node.Children);
                children.Add(child);
                return node.WithChildren(children);
            });
            return new ShipBlueprintV6(dna, updated, CurrentSchemaVersion);
        }

        public ShipBlueprintV6 WithoutNode(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId) || nodeId == Root.NodeId)
                throw new ArgumentException("A non-root node ID is required.", nameof(nodeId));
            bool removed = false;
            ShipBlueprintNode updated = RemoveNodeRecursive(root, nodeId, ref removed);
            if (!removed) throw new ArgumentException("Unknown Blueprint node '" + nodeId + "'.", nameof(nodeId));
            return new ShipBlueprintV6(dna, updated, CurrentSchemaVersion);
        }

        public ShipBlueprintNode FindNode(string nodeId) { return FindNode(root, nodeId); }

        private static ShipBlueprintNode FindNode(ShipBlueprintNode node, string nodeId)
        {
            if (node == null) return null;
            if (string.Equals(node.NodeId, nodeId, StringComparison.Ordinal)) return node;
            for (int i = 0; i < node.Children.Count; i++)
            {
                ShipBlueprintNode found = FindNode(node.Children[i], nodeId);
                if (found != null) return found;
            }
            return null;
        }

        private static ShipBlueprintNode RemoveNodeRecursive(ShipBlueprintNode node, string nodeId, ref bool removed)
        {
            List<ShipBlueprintNode> children = new List<ShipBlueprintNode>();
            bool changed = false;
            for (int i = 0; i < node.Children.Count; i++)
            {
                ShipBlueprintNode child = node.Children[i];
                if (string.Equals(child.NodeId, nodeId, StringComparison.Ordinal)) { removed = true; changed = true; continue; }
                ShipBlueprintNode next = RemoveNodeRecursive(child, nodeId, ref removed);
                if (!ReferenceEquals(child, next)) changed = true;
                children.Add(next);
            }
            return changed ? node.WithChildren(children) : node;
        }

        private static ShipBlueprintNode RewriteNode(ShipBlueprintNode node,
            Func<ShipBlueprintNode, bool> predicate, Func<ShipBlueprintNode, ShipBlueprintNode> update)
        {
            if (predicate(node)) return update(node);
            bool changed = false;
            List<ShipBlueprintNode> children = new List<ShipBlueprintNode>(node.Children.Count);
            for (int i = 0; i < node.Children.Count; i++)
            {
                ShipBlueprintNode child = node.Children[i];
                ShipBlueprintNode rewritten = RewriteNode(child, predicate, update);
                if (!ReferenceEquals(child, rewritten)) changed = true;
                children.Add(rewritten);
            }
            return changed ? node.WithChildren(children) : node;
        }

        private static ShipBlueprintNode RewriteNode(ShipBlueprintNode node, string targetId,
            Func<ShipBlueprintNode, ShipBlueprintNode> update)
        {
            return RewriteNode(node,
                candidate => string.Equals(candidate.NodeId, targetId, StringComparison.Ordinal),
                update);
        }

        private static uint AddNode(uint hash, ShipBlueprintNode node)
        {
            hash = Add(hash, SeedContext.StableHash(node.NodeId));
            hash = Add(hash, SeedContext.StableHash(node.ParentNodeId));
            hash = Add(hash, (int)node.Role);
            hash = Add(hash, SeedContext.StableHash(node.ModuleId));
            hash = Add(hash, node.SubSeed);
            hash = Add(hash, node.Locked ? 1 : 0);
            hash = Add(hash, (int)node.NodeKind);
            hash = Add(hash, (int)node.Port);
            if (node.PaintSpec != null && node.PaintSpec.enabled)
            {
                hash = Add(hash, 1);
                hash = Add(hash, (int)node.PaintSpec.finish);
                hash = Add(hash, (int)node.PaintSpec.pattern);
                hash = AddColor(hash, node.PaintSpec.baseColor);
                hash = AddColor(hash, node.PaintSpec.coatColor);
                hash = AddColor(hash, node.PaintSpec.detailColor);
                hash = AddFloat(hash, node.PaintSpec.coatAmount);
            }
            else hash = Add(hash, 0);
            if (node.PartTransform != null)
            {
                hash = AddFloat(hash, node.PartTransform.scaleMultiplier.x); hash = AddFloat(hash, node.PartTransform.scaleMultiplier.y); hash = AddFloat(hash, node.PartTransform.scaleMultiplier.z);
                hash = AddFloat(hash, node.PartTransform.length); hash = AddFloat(hash, node.PartTransform.width); hash = AddFloat(hash, node.PartTransform.height);
                hash = AddFloat(hash, node.PartTransform.curve); hash = AddFloat(hash, node.PartTransform.taper);
                hash = AddFloat(hash, node.PartTransform.roundness);
                hash = AddFloat(hash, node.PartTransform.taperFront);
                hash = AddFloat(hash, node.PartTransform.taperRear);
                hash = AddFloat(hash, node.PartTransform.bulge);
                hash = AddFloat(hash, node.PartTransform.localOffset.x); hash = AddFloat(hash, node.PartTransform.localOffset.y); hash = AddFloat(hash, node.PartTransform.localOffset.z);
                hash = AddFloat(hash, node.PartTransform.localRotationEuler.x); hash = AddFloat(hash, node.PartTransform.localRotationEuler.y); hash = AddFloat(hash, node.PartTransform.localRotationEuler.z);
            }
            if (node.SurfaceAttachment != null)
            {
                hash = Add(hash, (int)node.SurfaceAttachment.mode); hash = Add(hash, SeedContext.StableHash(node.SurfaceAttachment.slotId));
                hash = AddFloat(hash, node.SurfaceAttachment.parentLocalPoint.x); hash = AddFloat(hash, node.SurfaceAttachment.parentLocalPoint.y); hash = AddFloat(hash, node.SurfaceAttachment.parentLocalPoint.z);
                hash = AddFloat(hash, node.SurfaceAttachment.parentLocalNormal.x); hash = AddFloat(hash, node.SurfaceAttachment.parentLocalNormal.y); hash = AddFloat(hash, node.SurfaceAttachment.parentLocalNormal.z);
                hash = AddFloat(hash, node.SurfaceAttachment.localOffset.x); hash = AddFloat(hash, node.SurfaceAttachment.localOffset.y); hash = AddFloat(hash, node.SurfaceAttachment.localOffset.z);
                hash = AddFloat(hash, node.SurfaceAttachment.localRotationEuler.x); hash = AddFloat(hash, node.SurfaceAttachment.localRotationEuler.y); hash = AddFloat(hash, node.SurfaceAttachment.localRotationEuler.z);
                hash = AddFloat(hash, node.SurfaceAttachment.mountFootprint.x); hash = AddFloat(hash, node.SurfaceAttachment.mountFootprint.y);
                hash = AddFloat(hash, node.SurfaceAttachment.embedDepth); hash = Add(hash, node.SurfaceAttachment.mirrorAcrossX ? 1 : 0);
                hash = Add(hash, SeedContext.StableHash(node.SurfaceAttachment.symmetryPairId));
                hash = Add(hash, node.SurfaceAttachment.useHullSurfaceCoordinates ? 1 : 0);
                hash = AddFloat(hash, node.SurfaceAttachment.hullSurfaceUZ);
                hash = AddFloat(hash, node.SurfaceAttachment.hullSurfaceTheta);
            }
            for (int i = 0; i < node.Children.Count; i++)
                hash = AddNode(hash, node.Children[i]);
            return hash;
        }

        private static uint AddColor(uint hash, Color value)
        {
            hash = AddFloat(hash, value.r); hash = AddFloat(hash, value.g);
            hash = AddFloat(hash, value.b); return AddFloat(hash, value.a);
        }

        private static uint AddFloat(uint hash, float value)
        {
            return Add(hash, BitConverter.ToInt32(BitConverter.GetBytes(value), 0));
        }

        private static uint Add(uint hash, int value)
        {
            unchecked
            {
                uint v = (uint)value;
                for (int i = 0; i < 4; i++)
                {
                    hash ^= (byte)(v & 0xFFu);
                    hash *= 16777619u;
                    v >>= 8;
                }
                return hash;
            }
        }

        private static uint Add(uint hash, uint value)
        {
            return Add(hash, unchecked((int)value));
        }
    }
}
