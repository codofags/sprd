using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Facade for the single SporeFreeform generation path.
    /// Order is fixed: hull architecture -> real surface frames -> functional attachments -> details.
    /// The eight-node baseline is made from meaningful hull/equipment nodes, never filler decorations.
    /// </summary>
    public sealed class ShipNodeGrowthGenerator
    {
        public const int MinimumPartNodeCount = 8;
        public const int MinimumStructuralHullNodeCount = 3;

        private sealed class GrowthNode
        {
            public string Id;
            public string ParentId;
            public string ModuleId;
            public int SubSeed;
            public ShipNodeKind Kind;
            public NodePort Port = NodePort.Surface;
            public PartTransformSpec Morph;
            public SurfaceAttachmentSpec Attachment;
            public PartPaintSpec Paint;
            public List<GrowthNode> Children = new List<GrowthNode>();
        }

        public ShipBlueprintV6 Generate(string shipName, int seed,
            ShipNodeGrowthPreset preset = ShipNodeGrowthPreset.Auto,
            ShipParameters parameters = null, string paletteId = "", int growthDepth = 4)
        {
            return ShipNodeGrowthBlueprintAdapter.ToBlueprint(GenerateGrowthPlan(shipName, seed, preset, parameters, paletteId, growthDepth));
        }

        /// <summary>Returns the shared deterministic growth plan without creating any Blueprint objects.</summary>
        public ShipNodeGrowthPlan GenerateGrowthPlan(string shipName, int seed,
            ShipNodeGrowthPreset preset = ShipNodeGrowthPreset.Auto,
            ShipParameters parameters = null, string paletteId = "", int growthDepth = 4)
        {
            if (string.IsNullOrWhiteSpace(shipName)) shipName = "Unnamed Spore Vessel";
            if (!Enum.IsDefined(typeof(ShipNodeGrowthPreset), preset)) preset = ShipNodeGrowthPreset.Auto;

            uint nameHash = SeedContext.StableHash(shipName.Trim());
            int nameSeed = unchecked(seed ^ (int)nameHash);
            SeedContext rootRandom = SeedContext.FromSeed(nameSeed).CreateSubstream("ship", "node-growth-root");
            if (preset == ShipNodeGrowthPreset.Auto)
                preset = (ShipNodeGrowthPreset)rootRandom.NextInt(1, 7);

            int resolvedDepth = Mathf.Clamp(growthDepth, 1, 8);
            string rootModule = SelectRootModule(preset, rootRandom);
            GrowthNode rootBody = CreateNode("body.root", "ship", rootModule,
                ShipNodeKind.Body, rootRandom.CreateSubstream("body.root", "main-keel"));

            // STAGE A: construct only the large structural masses. No cockpit, engines, wings,
            // weapons or detail modules are considered while this graph is being planned.
            ShipHullArchitecturePlan hullPlan = ShipHullArchitecturePlanner.Build(
                rootModule, preset, nameSeed, resolvedDepth, rootBody.Id);
            Dictionary<string, GrowthNode> nodes = new Dictionary<string, GrowthNode>(StringComparer.Ordinal);
            nodes.Add(rootBody.Id, rootBody);
            ApplyHullArchitecture(hullPlan, rootBody, nodes, rootRandom);

            int structuralCount = CountStructuralHullNodes(rootBody);
            if (structuralCount < MinimumStructuralHullNodeCount)
                throw new InvalidOperationException("Hull architecture invariant failed: generated " +
                    structuralCount + " structural hull masses; minimum is " + MinimumStructuralHullNodeCount + ".");

            // STAGE B: add only primary functional systems to already-planned hull hosts.
            ShipComponentAttachmentPlan componentPlan = ShipComponentAttachmentPlanner.Build(
                hullPlan, preset, nameSeed);
            ApplyPlacements(componentPlan.Placements, nodes, rootRandom);

            // STAGE C: secondary equipment and small details are planned only after the primary
            // bridge, propulsion and wing nodes exist in the graph.
            ShipDetailAttachmentPlan detailPlan = ShipDetailAttachmentPlanner.Build(
                hullPlan, preset, resolvedDepth);
            ApplyPlacements(detailPlan.Placements, nodes, rootRandom);

            ValidateSymmetryGroups(rootBody);

            int generatedPartCount = CountPartNodes(rootBody);
            if (generatedPartCount < MinimumPartNodeCount)
                throw new InvalidOperationException("Ship architecture invariant failed: generated " + generatedPartCount +
                    " meaningful Part nodes; minimum is " + MinimumPartNodeCount +
                    ". Structural nodes are never replaced with random filler details.");

            ShipParameters resolvedParameters = parameters ?? ShipParameters.Defaults();
            string resolvedPalette = string.IsNullOrEmpty(paletteId) ? "explorer-white-blue" : paletteId;
            return new ShipNodeGrowthPlan(shipName.Trim(), seed, nameSeed, preset,
                resolvedParameters, resolvedPalette, resolvedDepth, ToPlan(rootBody));
        }

        public static ShipNodeGrowthPlan CreatePlan(string shipName, int seed,
            ShipNodeGrowthPreset preset = ShipNodeGrowthPreset.Auto,
            ShipParameters parameters = null, string paletteId = "", int growthDepth = 4)
        {
            return new ShipNodeGrowthGenerator().GenerateGrowthPlan(
                shipName, seed, preset, parameters, paletteId, growthDepth);
        }

        public static ShipBlueprintV6 GenerateBlueprint(string shipName, int seed,
            ShipNodeGrowthPreset preset = ShipNodeGrowthPreset.Auto,
            ShipParameters parameters = null, string paletteId = "", int growthDepth = 4)
        {
            return new ShipNodeGrowthGenerator().Generate(shipName, seed, preset, parameters, paletteId, growthDepth);
        }

        public static ShipBlueprintV6 GenerateBlueprint(ShipDNA dna,
            ShipNodeGrowthPreset preset = ShipNodeGrowthPreset.Auto, int growthDepth = 4)
        {
            if (dna == null) throw new ArgumentNullException(nameof(dna));
            return new ShipNodeGrowthGenerator().Generate(
                string.IsNullOrWhiteSpace(dna.ShipName) ? "Spore Vessel" : dna.ShipName,
                dna.Seed, preset, dna.Parameters, dna.PaletteId, growthDepth);
        }

        public static ShipPartCategory GetPartCategory(ShipNodeKind kind)
        {
            switch (kind)
            {
                case ShipNodeKind.Body:
                case ShipNodeKind.SecondaryHull: return ShipPartCategory.Bodies;
                case ShipNodeKind.Cockpit: return ShipPartCategory.Cockpits;
                case ShipNodeKind.WingFin: return ShipPartCategory.AirAndFins;
                case ShipNodeKind.Thruster:
                case ShipNodeKind.Effect: return ShipPartCategory.Effects;
                case ShipNodeKind.Weapon: return ShipPartCategory.Weaponry;
                case ShipNodeKind.SpaceModule: return ShipPartCategory.Space;
                default: return ShipPartCategory.Details;
            }
        }

        private static void ApplyHullArchitecture(ShipHullArchitecturePlan plan, GrowthNode root,
            IDictionary<string, GrowthNode> nodes, SeedContext random)
        {
            for (int i = 0; i < plan.Placements.Count; i++)
            {
                ShipHullStructurePlacement placement = plan.Placements[i];
                GrowthNode parent;
                if (!nodes.TryGetValue(placement.ParentNodeId, out parent))
                    throw new InvalidOperationException("Hull graph is not topologically ordered: missing parent '" +
                        placement.ParentNodeId + "' for '" + placement.Stem + "'.");
                ApplyPlacement(parent, placement.Stem, placement.ModuleId, ShipNodeKind.SecondaryHull,
                    placement.ParentPort, placement.MirroredPair, placement.Scale,
                    placement.ParentLocalOffset, placement.LocalRotationEuler, string.Empty,
                    random, nodes);
            }
        }

        private static void ApplyPlacements(IReadOnlyList<ShipComponentPlacement> placements,
            IDictionary<string, GrowthNode> nodes, SeedContext random)
        {
            if (placements == null) return;
            HashSet<string> processedPairs = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < placements.Count; i++)
            {
                ShipComponentPlacement placement = placements[i];
                if (!string.IsNullOrEmpty(placement.SymmetryPairId))
                {
                    if (!processedPairs.Add(placement.SymmetryPairId)) continue;
                    List<ShipComponentPlacement> pair = new List<ShipComponentPlacement>(2);
                    for (int j = i; j < placements.Count; j++)
                        if (string.Equals(placements[j].SymmetryPairId, placement.SymmetryPairId, StringComparison.Ordinal))
                            pair.Add(placements[j]);
                    if (pair.Count != 2)
                        throw new InvalidOperationException("Symmetry pair '" + placement.SymmetryPairId +
                            "' must contain exactly two planned placements; found " + pair.Count + ".");
                    ApplyLinkedPair(pair[0], pair[1], nodes, random);
                    continue;
                }

                GrowthNode parent;
                if (!nodes.TryGetValue(placement.ParentNodeId, out parent))
                    throw new InvalidOperationException("Component plan references a missing hull/component host '" +
                        placement.ParentNodeId + "' for '" + placement.Stem + "'. Hull architecture must be complete first.");
                ApplyPlacement(parent, placement.Stem, placement.ModuleId, placement.Kind,
                    placement.ParentPort, placement.MirroredPair, placement.Scale,
                    placement.ParentLocalOffset, placement.LocalRotationEuler,
                    placement.SymmetryPairId, random, nodes);
            }
        }

        /// <summary>
        /// Materializes a cross-parent symmetry pair from one shared geometry profile and one
        /// shared module sub-seed. Each side resolves its own CAD surface frame, but morphology
        /// and module-internal seeded detail cannot drift independently between the two sides.
        /// </summary>
        private static void ApplyLinkedPair(ShipComponentPlacement first, ShipComponentPlacement second,
            IDictionary<string, GrowthNode> nodes, SeedContext random)
        {
            if (first == null || second == null) throw new ArgumentNullException("Symmetry pair placements cannot be null.");
            if (!string.Equals(first.ModuleId, second.ModuleId, StringComparison.Ordinal) || first.Kind != second.Kind ||
                Mathf.Abs(first.Scale - second.Scale) > 0.0001f)
                throw new InvalidOperationException("Symmetry pair '" + first.SymmetryPairId +
                    "' has incompatible module, kind or scale settings.");
            if (string.Equals(first.ParentNodeId, second.ParentNodeId, StringComparison.Ordinal) &&
                string.Equals(first.Stem, second.Stem, StringComparison.Ordinal))
                throw new InvalidOperationException("Symmetry pair '" + first.SymmetryPairId +
                    "' would create duplicate child node IDs under the same parent.");

            GrowthNode firstParent;
            GrowthNode secondParent;
            if (!nodes.TryGetValue(first.ParentNodeId, out firstParent))
                throw new InvalidOperationException("Symmetry pair '" + first.SymmetryPairId +
                    "' references missing first host '" + first.ParentNodeId + "'.");
            if (!nodes.TryGetValue(second.ParentNodeId, out secondParent))
                throw new InvalidOperationException("Symmetry pair '" + first.SymmetryPairId +
                    "' references missing second host '" + second.ParentNodeId + "'.");

            SeedContext sharedRandom = random.CreateSubstream("symmetry-pair", first.SymmetryPairId)
                .CreateSubstream(first.ModuleId, first.Kind.ToString());
            GrowthNode template = CreateNode("symmetry-template." + first.SymmetryPairId,
                "symmetry-template", first.ModuleId, first.Kind, sharedRandom);
            template.Morph.width *= first.Scale;
            template.Morph.height *= first.Scale;
            template.Morph.length *= first.Scale;

            GrowthNode firstNode = CreateLinkedPairChild(firstParent, first, template);
            GrowthNode secondNode = CreateLinkedPairChild(secondParent, second, template);
            nodes.Add(firstNode.Id, firstNode);
            nodes.Add(secondNode.Id, secondNode);
        }

        private static GrowthNode CreateLinkedPairChild(GrowthNode parent,
            ShipComponentPlacement placement, GrowthNode sharedTemplate)
        {
            string id = parent.Id + "." + placement.Stem;
            GrowthNode child = new GrowthNode
            {
                Id = id,
                ParentId = parent.Id,
                ModuleId = placement.ModuleId,
                SubSeed = sharedTemplate.SubSeed,
                Kind = placement.Kind,
                Port = placement.ParentPort,
                Morph = sharedTemplate.Morph.Clone(),
                Paint = sharedTemplate.Paint == null ? null : sharedTemplate.Paint.Clone()
            };

            NodePortFrame frame = GetPortFrame(parent.ModuleId, placement.ParentPort,
                placement.ParentLocalOffset, parent.Morph);
            child.Morph.localRotationEuler = placement.Kind == ShipNodeKind.SecondaryHull ||
                placement.Kind == ShipNodeKind.Cockpit
                ? ResolveAxisAlignedMountRotation(frame, placement.LocalRotationEuler)
                : placement.LocalRotationEuler;
            child.Attachment = CreateAttachment(placement.ModuleId, frame, child.Morph, id);
            child.Attachment.symmetryPairId = placement.SymmetryPairId;
            child.Attachment.mirrorAcrossX = true;
            parent.Children.Add(child);
            return child;
        }

        private static void ApplyPlacement(GrowthNode parent, string stem, string moduleId,
            ShipNodeKind kind, NodePort port, bool mirroredPair, float scale,
            Vector3 offset, Vector3 rotation, string symmetryPairId,
            SeedContext random, IDictionary<string, GrowthNode> nodes)
        {
            if (mirroredPair)
            {
                int firstChild = parent.Children.Count;
                AddPair(parent, stem, moduleId, kind, port, random, scale, offset, rotation);
                for (int i = firstChild; i < parent.Children.Count; i++)
                    nodes[parent.Children[i].Id] = parent.Children[i];
                return;
            }

            GrowthNode child = AddChild(parent, stem, moduleId, kind, port,
                random, scale, offset, rotation);
            if (!string.IsNullOrEmpty(symmetryPairId) && child.Attachment != null)
                child.Attachment.symmetryPairId = symmetryPairId;
            nodes.Add(child.Id, child);
        }

        private static string SelectRootModule(ShipNodeGrowthPreset preset, SeedContext random)
        {
            switch (preset)
            {
                case ShipNodeGrowthPreset.Saucer: return "body.saucer.v1";
                case ShipNodeGrowthPreset.Cruiser: return "body.keel-aerodynamic.v1";
                case ShipNodeGrowthPreset.OrbitalRing: return "body.saucer.v1";
                case ShipNodeGrowthPreset.Catamaran: return "body.twin-boom.v1";
                case ShipNodeGrowthPreset.Interceptor: return "body.wedge.stealth.v1";
                case ShipNodeGrowthPreset.AsymmetricScout: return "body.ovoidspheric.v1";
                default:
                    string[] roots = { "body.saucer.v1", "body.keel-aerodynamic.v1", "body.ovoidspheric.v1",
                        "body.twin-boom.v1", "body.wedge.stealth.v1", "body.cylinder-capsule.v1" };
                    return roots[random.NextInt(0, roots.Length)];
            }
        }

        private static int CountPartNodes(GrowthNode node)
        {
            if (node == null) return 0;
            int count = 1;
            for (int i = 0; i < node.Children.Count; i++) count += CountPartNodes(node.Children[i]);
            return count;
        }

        private static int CountStructuralHullNodes(GrowthNode node)
        {
            if (node == null) return 0;
            int count = node.Kind == ShipNodeKind.Body || node.Kind == ShipNodeKind.SecondaryHull ? 1 : 0;
            for (int i = 0; i < node.Children.Count; i++) count += CountStructuralHullNodes(node.Children[i]);
            return count;
        }

        private static void AddPair(GrowthNode parent, string stem, string moduleId,
            ShipNodeKind kind, NodePort positivePort, SeedContext rootRandom, float scale,
            Vector3 extraOffset = default(Vector3), Vector3 localRotationEuler = default(Vector3))
        {
            string rightId = parent.Id + "." + stem + ".right";
            string leftId = parent.Id + "." + stem + ".left";
            GrowthNode right = CreateNode(rightId, parent.Id, moduleId, kind,
                rootRandom.CreateSubstream(rightId, "ship-graph-node"));
            GrowthNode left = CreateNode(leftId, parent.Id, moduleId, kind,
                rootRandom.CreateSubstream(leftId, "ship-graph-node"));
            right.Morph.width *= scale; right.Morph.height *= scale; right.Morph.length *= scale;
            // A mirrored structural/equipment pair must share one fitted geometry profile AND
            // one module-internal seed. Copying dimensions alone is insufficient: module builders
            // use node.SubSeed for ribs, panel breaks and local detail placement.
            left.Morph = right.Morph.Clone();
            left.SubSeed = right.SubSeed;
            left.Paint = right.Paint == null ? null : right.Paint.Clone();
            NodePortFrame frame = GetPortFrame(parent.ModuleId, positivePort, extraOffset, parent.Morph);
            right.Port = positivePort;
            if (kind == ShipNodeKind.SecondaryHull)
                right.Morph.localRotationEuler = ResolveAxisAlignedMountRotation(frame, localRotationEuler);
            else
                right.Morph.localRotationEuler = localRotationEuler;
            right.Attachment = CreateAttachment(moduleId, frame, right.Morph, rightId);

            NodePortFrame mirrored;
            try
            {
                mirrored = GetMirroredPortFrame(parent.ModuleId, positivePort,
                    extraOffset, parent.Morph, frame);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    "Failed to resolve mirrored node-growth placement '" + stem +
                    "' on parent node '" + parent.Id + "' (host='" + parent.ModuleId +
                    "', child='" + moduleId + "', port='" + positivePort +
                    "', offset=" + extraOffset + ", parentCurve=" +
                    (parent.Morph == null ? "<null>" : parent.Morph.curve.ToString("F5")) +
                    "). The parent CAD surface must be bilaterally symmetric around local X=0. " +
                    exception.Message, exception);
            }
            left.Port = positivePort == NodePort.Left ? NodePort.Right :
                (positivePort == NodePort.Right ? NodePort.Left : positivePort);
            if (kind == ShipNodeKind.SecondaryHull)
                left.Morph.localRotationEuler = ResolveAxisAlignedMountRotation(mirrored, localRotationEuler);
            else
                left.Morph.localRotationEuler = localRotationEuler;
            left.Attachment = CreateAttachment(moduleId, mirrored, left.Morph, leftId);
            left.Attachment.mirrorAcrossX = true;
            left.Attachment.symmetryPairId = parent.Id + ".sym." + stem;
            right.Attachment.mirrorAcrossX = true;
            right.Attachment.symmetryPairId = parent.Id + ".sym." + stem;
            parent.Children.Add(right);
            parent.Children.Add(left);
        }

        private static GrowthNode AddChild(GrowthNode parent, string stem, string moduleId,
            ShipNodeKind kind, NodePort port, SeedContext random, float scale,
            Vector3 extraOffset = default(Vector3), Vector3 localRotationEuler = default(Vector3))
        {
            string id = parent.Id + "." + stem;
            GrowthNode child = CreateNode(id, parent.Id, moduleId, kind,
                random.CreateSubstream(id, "ship-graph-node"));
            child.Morph.width *= scale;
            child.Morph.height *= scale;
            child.Morph.length *= scale;
            NodePortFrame frame = GetPortFrame(parent.ModuleId, port, extraOffset, parent.Morph);
            child.Morph.localRotationEuler = kind == ShipNodeKind.SecondaryHull || kind == ShipNodeKind.Cockpit
                ? ResolveAxisAlignedMountRotation(frame, localRotationEuler)
                : localRotationEuler;
            child.Port = port;
            child.Attachment = CreateAttachment(moduleId, frame, child.Morph, id);
            parent.Children.Add(child);
            return child;
        }

        private static GrowthNode CreateNode(string id, string parentId, string moduleId,
            ShipNodeKind kind, SeedContext random)
        {
            PartTransformSpec morph = new PartTransformSpec
            {
                scaleMultiplier = Vector3.one,
                width = random.Range(.92f, 1.08f),
                height = random.Range(.92f, 1.08f),
                length = random.Range(.92f, 1.08f),
                roundness = random.Range(.72f, 1f),
                taper = 1f,
                taperFront = random.Range(.88f, 1.12f),
                taperRear = random.Range(.88f, 1.12f),
                bulge = random.Range(-.04f, .09f),
                curve = random.Range(-.08f, .08f)
            };
            PartPaintSpec paint = new PartPaintSpec
            {
                enabled = false,
                baseColor = Color.white,
                coatColor = Color.white,
                detailColor = Color.white,
                finish = PartPaintFinish.Enamel,
                pattern = PartPaintPattern.Solid,
                coatAmount = 0f
            };
            return new GrowthNode
            {
                Id = id,
                ParentId = parentId,
                ModuleId = moduleId,
                SubSeed = unchecked((int)random.NextUInt()),
                Kind = kind,
                Morph = morph,
                Paint = paint
            };
        }

        private static SurfaceAttachmentSpec CreateAttachment(string moduleId,
            NodePortFrame frame, PartTransformSpec morph, string nodeId)
        {
            Vector2 footprint = ParametricPartCatalog.GetMountFootprint(moduleId,
                new Vector3(morph.width, morph.height, morph.length));
            if (RequiresNegativeZOutward(moduleId))
            {
                SocketFrame physicalFrame = SocketFrame.FromForward(Vector3.zero, frame.Normal, frame.Up);
                SocketFrame legacyVisualFrame = SocketFrame.FromForward(Vector3.zero, -frame.Normal, frame.Up);
                SocketFrame childMount = SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up);
                Quaternion physicalRotation = SocketFrame.CalculateAttachment(physicalFrame, childMount).Rotation;
                Quaternion legacyRotation = SocketFrame.CalculateAttachment(legacyVisualFrame, childMount).Rotation;
                Quaternion localCorrection = Quaternion.Inverse(physicalRotation) * legacyRotation;
                Quaternion existingLocal = Quaternion.Euler(morph.localRotationEuler);
                morph.localRotationEuler = (localCorrection * existingLocal).eulerAngles;
            }
            return new SurfaceAttachmentSpec
            {
                mode = PartAttachmentMode.Surface,
                parentLocalPoint = frame.Position,
                parentLocalNormal = frame.Normal,
                localOffset = Vector3.zero,
                mountFootprint = footprint,
                embedDepth = .03f,
                symmetryPairId = string.Empty
            };
        }

        private static NodePortFrame GetMirroredPortFrame(string moduleId, NodePort port,
            Vector3 offset, PartTransformSpec parentMorph, NodePortFrame primaryFrame)
        {
            NodePort mirroredPort = port == NodePort.Right ? NodePort.Left :
                (port == NodePort.Left ? NodePort.Right : port);
            Vector3 mirroredOffset = new Vector3(-offset.x, offset.y, offset.z);
            NodePortFrame mirroredFrame;
            if (!TryGetMeshSurfaceFrame(moduleId, mirroredPort, parentMorph, mirroredOffset, out mirroredFrame))
                throw new InvalidOperationException("Mirrored pair could not resolve its own CAD surface frame: host='" +
                    moduleId + "', port='" + mirroredPort + "', offset=" + mirroredOffset +
                    ". A reflected approximation is not permitted for physical socket placement.");
            Vector3 expectedPosition = new Vector3(-primaryFrame.Position.x,
                primaryFrame.Position.y, primaryFrame.Position.z);
            if (Vector3.Distance(mirroredFrame.Position, expectedPosition) > 0.025f)
                throw new InvalidOperationException("Mirrored CAD socket positions are not symmetric within 0.025 m: " +
                    moduleId + ", primary=" + primaryFrame.Position + ", mirrored=" + mirroredFrame.Position + ".");

            Vector3 expectedNormal = new Vector3(-primaryFrame.Normal.x,
                primaryFrame.Normal.y, primaryFrame.Normal.z).normalized;
            if (Vector3.Dot(expectedNormal, mirroredFrame.Normal.normalized) < 0.98f)
                throw new InvalidOperationException("Mirrored CAD socket normals are not reflected consistently: " +
                    moduleId + ", expected=" + expectedNormal + ", actual=" + mirroredFrame.Normal + ".");

            Vector3 expectedUp = new Vector3(-primaryFrame.Up.x,
                primaryFrame.Up.y, primaryFrame.Up.z).normalized;
            if (Vector3.Dot(expectedUp, mirroredFrame.Up.normalized) < 0.98f)
                throw new InvalidOperationException("Mirrored CAD socket up-vectors are not reflected consistently: " +
                    moduleId + ", expected=" + expectedUp + ", actual=" + mirroredFrame.Up + ".");
            return mirroredFrame;
        }

        private static NodePortFrame GetPortFrame(string moduleId, NodePort port,
            Vector3 offset, PartTransformSpec parentMorph)
        {
            NodePortFrame surfaceFrame;
            if (!TryGetMeshSurfaceFrame(moduleId, port, parentMorph, offset, out surfaceFrame))
                throw new InvalidOperationException("Hull graph could not find a real CAD surface for host '" +
                    moduleId + "' at port '" + port + "' after applying tangential placement offset " + offset +
                    ". No bounds-based or free-air fallback is permitted.");
            // The queried point remains on the actual CAD surface. Offset is applied to the
            // ray in the tangent plane; its normal component is deliberately not added to the
            // mount point. embedDepth is the only control for penetration into the host.
            return surfaceFrame;
        }

        /// <summary>
        /// Surface mounting normally turns the child root +Z toward the host. Structural hulls and
        /// upright cockpits need their authored local axes to remain aligned with the parent's ship
        /// frame instead. Compute the exact inverse mount rotation from the real queried surface
        /// frame rather than hard-coding +/-90/180 degree guesses for each port.
        /// </summary>
        private static Vector3 ResolveAxisAlignedMountRotation(NodePortFrame frame, Vector3 authoredEuler)
        {
            SocketFrame host = SocketFrame.FromForward(Vector3.zero, frame.Normal, frame.Up);
            SocketFrame childMount = SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up);
            Quaternion mountRotation = SocketFrame.CalculateAttachment(host, childMount).Rotation;
            Quaternion desiredRotation = Quaternion.Euler(authoredEuler);
            return (Quaternion.Inverse(mountRotation) * desiredRotation).eulerAngles;
        }

        private static bool RequiresNegativeZOutward(string moduleId)
        {
            if (string.IsNullOrEmpty(moduleId)) return false;
            return moduleId.StartsWith("engine.", StringComparison.Ordinal) ||
                moduleId.StartsWith("wing.", StringComparison.Ordinal) ||
                moduleId == "detail.branched-antenna.v1" ||
                moduleId == "detail.dish-radar.v1" ||
                moduleId == "detail.comms-array.v1" ||
                moduleId == "lobe.curved-mandible.v1";
        }

        private static bool TryGetMeshSurfaceFrame(string moduleId, NodePort port,
            PartTransformSpec parentMorph, Vector3 requestedOffset, out NodePortFrame frame)
        {
            frame = default(NodePortFrame);
            Mesh mesh = ParametricPartModule.BuildSurfaceQueryMesh(moduleId, parentMorph);
            if (mesh == null) return false;
            GameObject queryObject = new GameObject("__SporeSurfaceQuery");
            try
            {
                MeshFilter filter = queryObject.AddComponent<MeshFilter>();
                filter.sharedMesh = mesh;
                Bounds bounds = mesh.bounds;
                Vector3 direction;
                switch (port)
                {
                    case NodePort.Front: direction = Vector3.forward; break;
                    case NodePort.Rear: direction = Vector3.back; break;
                    case NodePort.Top: direction = Vector3.up; break;
                    case NodePort.Bottom: direction = Vector3.down; break;
                    case NodePort.Left: direction = Vector3.left; break;
                    case NodePort.Right: direction = Vector3.right; break;
                    default: direction = Vector3.up; break;
                }
                float reach = bounds.extents.magnitude + 1f;
                Vector3 tangentOffset = Vector3.ProjectOnPlane(requestedOffset, direction);
                Vector3 origin = bounds.center + direction * reach + tangentOffset;
                SurfaceHit hit;
                if (!SurfaceQueryService.TryRaycast(filter, new Ray(origin, -direction), out hit, reach * 2f, true))
                    return false;
                Vector3 referenceUp = port == NodePort.Top || port == NodePort.Bottom
                    ? Vector3.forward : Vector3.up;
                Vector3 up = Vector3.ProjectOnPlane(referenceUp, hit.Normal);
                if (up.sqrMagnitude < 1e-6f)
                    up = Vector3.ProjectOnPlane(Vector3.forward, hit.Normal);
                frame = new NodePortFrame(hit.Point, hit.Normal, up.normalized);
                return true;
            }
            finally
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(queryObject);
                else UnityEngine.Object.DestroyImmediate(queryObject);
                if (mesh != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
                    else UnityEngine.Object.DestroyImmediate(mesh);
                }
            }
        }

        private static void ValidateSymmetryGroups(GrowthNode root)
        {
            Dictionary<string, List<GrowthNode>> groups = new Dictionary<string, List<GrowthNode>>(StringComparer.Ordinal);
            CollectSymmetryGroups(root, groups);
            foreach (KeyValuePair<string, List<GrowthNode>> pair in groups)
            {
                if (pair.Value.Count != 2)
                    throw new InvalidOperationException("Generated symmetry group '" + pair.Key +
                        "' must contain exactly two nodes; found " + pair.Value.Count + ".");
                GrowthNode a = pair.Value[0];
                GrowthNode b = pair.Value[1];
                if (!string.Equals(a.ModuleId, b.ModuleId, StringComparison.Ordinal) || a.Kind != b.Kind ||
                    a.SubSeed != b.SubSeed || !SameGeometryMorph(a.Morph, b.Morph))
                    throw new InvalidOperationException("Generated symmetry group '" + pair.Key +
                        "' diverged in module identity, module seed or fitted geometry: '" + a.Id + "' vs '" + b.Id + "'.");
            }
        }

        private static void CollectSymmetryGroups(GrowthNode node,
            IDictionary<string, List<GrowthNode>> groups)
        {
            if (node == null) return;
            if (node.Attachment != null && !string.IsNullOrEmpty(node.Attachment.symmetryPairId))
            {
                List<GrowthNode> group;
                if (!groups.TryGetValue(node.Attachment.symmetryPairId, out group))
                {
                    group = new List<GrowthNode>(2);
                    groups.Add(node.Attachment.symmetryPairId, group);
                }
                group.Add(node);
            }
            for (int i = 0; i < node.Children.Count; i++) CollectSymmetryGroups(node.Children[i], groups);
        }

        private static bool SameGeometryMorph(PartTransformSpec a, PartTransformSpec b)
        {
            if (a == null || b == null) return a == b;
            const float epsilon = 0.0001f;
            return Mathf.Abs(a.width - b.width) <= epsilon && Mathf.Abs(a.height - b.height) <= epsilon &&
                Mathf.Abs(a.length - b.length) <= epsilon && Mathf.Abs(a.curve - b.curve) <= epsilon &&
                Mathf.Abs(a.taper - b.taper) <= epsilon && Mathf.Abs(a.roundness - b.roundness) <= epsilon &&
                Mathf.Abs(a.taperFront - b.taperFront) <= epsilon && Mathf.Abs(a.taperRear - b.taperRear) <= epsilon &&
                Mathf.Abs(a.bulge - b.bulge) <= epsilon &&
                Vector3.Distance(a.scaleMultiplier, b.scaleMultiplier) <= epsilon;
        }

        private static ShipNodeGrowthPlanNode ToPlan(GrowthNode node)
        {
            var children = new List<ShipNodeGrowthPlanNode>(node.Children.Count);
            for (int i = 0; i < node.Children.Count; i++) children.Add(ToPlan(node.Children[i]));
            return new ShipNodeGrowthPlanNode(node.Id, node.ParentId, node.ModuleId,
                node.SubSeed, node.Kind, node.Port, node.Morph, node.Attachment, node.Paint, false, children);
        }
    }
}
