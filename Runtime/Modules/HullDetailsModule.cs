using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Surface-attached CAD detail layer. It deliberately has no collision bounds: its topology parts
    /// are shallow overlays and service conduits attached to the CoreChassis skin, not a separate hull volume.
    /// </summary>
    public sealed class HullDetailsModule : IShipModule
    {
        public const string DetailsModuleId = "details.hull-surface.cad.v1";
        public const string CoreCompatibilityKey = "socket.core-hull-details.v1";

        public string ModuleId { get { return DetailsModuleId; } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.Details; } }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            GetParameters(context);
            ShipMountSlot root = new ShipMountSlot("hull-details-root", MountSlotType.Utility,
                CoreCompatibilityKey,
                SocketFrame.FromForward(Vector3.zero, Vector3.down, Vector3.forward));
            return new ModuleMountContract(ModuleId, NodeType, root, null);
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null ||
                context.Blueprint.DNA.Parameters == null)
                errors.Add("Hull details require a valid ShipBuildContext and ShipDNA.");
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));
            ShipParameters parameters = context.Blueprint.DNA.Parameters;
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            try
            {
                float halfWidth = parameters.HullWidth * 0.5f;
                float length = parameters.HullLength;
                CoreArchitecture coreArchitecture = ResolveCoreArchitecture(context.Blueprint);
                if (coreArchitecture == CoreArchitecture.OrbitalSaucer)
                {
                    return new ModuleBuildResult(ModuleId, parts, null, new List<Material>(), null,
                        new[] { "OrbitalSaucer uses radial surface-authored detail parts; longitudinal HullDetails overlays are intentionally omitted." });
                }

                HullFormEnvelope hullEnvelope = new HullFormEnvelope(parameters, coreArchitecture);
                float plateDepth = Mathf.Clamp(parameters.ArmorThickness * 0.16f, 0.006f, 0.014f);
                bool includeWings = HasInstalledWings(context.Blueprint);
                ShipLayoutSeedHandles layoutHandles = ShipLayoutBudget.GetHandlesForBlueprint(context.Blueprint);
                bool includeSidePods = HasInstalledNode(context.Blueprint, "left-side-pod") ||
                    HasInstalledNode(context.Blueprint, "right-side-pod");
                bool includeTail = HasInstalledNode(context.Blueprint, "tail");
                IList<Bounds> keepOutZones = CoreKeepOutLayout.GetAll(parameters, coreArchitecture,
                    includeWings, includeSidePods, includeTail, layoutHandles);

                // Service panels are allocated from the two actual free longitudinal intervals
                // around the resolved CockpitZone. Their station follows CockpitRailT.
                float panelHalfWidth = Mathf.Max(0.025f, Mathf.Min(halfWidth * 0.045f, 0.10f));
                float panelHalfLength = Mathf.Clamp(length * 0.06f, 0.25f, 0.55f);
                Bounds cockpitZone = CoreKeepOutLayout.GetCockpitZone(parameters, coreArchitecture,
                    layoutHandles.CockpitRailT);
                Bounds rearFlange = CoreKeepOutLayout.GetRearFlangeZone(parameters);
                Bounds frontFlange = CoreKeepOutLayout.GetFrontFlangeZone(parameters);
                float detailMargin = Mathf.Max(0.045f, parameters.ArmorThickness * 0.75f);
                float[] intervalMin = { rearFlange.max.z + detailMargin, cockpitZone.max.z + detailMargin };
                float[] intervalMax = { cockpitZone.min.z - detailMargin, frontFlange.min.z - detailMargin };
                float maxDeckHalfWidth = hullEnvelope.GetMaximumHalfWidth();
                for (int interval = 0; interval < intervalMin.Length; interval++)
                {
                    float usableMin = intervalMin[interval] + panelHalfLength;
                    float usableMax = intervalMax[interval] - panelHalfLength;
                    if (usableMax <= usableMin) continue;
                    float panelZ = Mathf.Lerp(usableMin, usableMax, 0.5f);
                    for (int side = -1; side <= 1; side += 2)
                    {
                        bool placed = false;
                        float[] lateralFractions = { 0.38f, 0.30f, 0.22f, 0.14f, 0.06f };
                        for (int lateral = 0; lateral < lateralFractions.Length && !placed; lateral++)
                        {
                            float centerX = side * maxDeckHalfWidth * lateralFractions[lateral];
                            Vector3 center;
                            if (!TryGetPanelCenter(hullEnvelope, centerX, panelZ,
                                panelHalfWidth, panelHalfLength, plateDepth, out center)) continue;
                            Bounds candidate = new Bounds(center,
                                new Vector3(panelHalfWidth * 2f, plateDepth + 0.01f, panelHalfLength * 2f));
                            if (!CoreKeepOutLayout.IsClear(candidate, keepOutZones)) continue;

                            IList<ModuleGeometryPart> panelParts = BuildPerforatedPanel(
                                side < 0 ? "Hull_PerforatedServicePanel_Left_" + interval : "Hull_PerforatedServicePanel_Right_" + interval,
                                panelHalfWidth, panelHalfLength, plateDepth, center, context);
                            try
                            {
                                if (!ConformPanelPartsToDeck(panelParts, hullEnvelope, center.y - plateDepth * 0.5f - 0.001f))
                                {
                                    ModuleGeometryUtility.DisposeGeometryParts(panelParts);
                                    continue;
                                }
                                for (int i = 0; i < panelParts.Count; i++) parts.Add(panelParts[i]);
                                placed = true;
                            }
                            catch
                            {
                                ModuleGeometryUtility.DisposeGeometryParts(panelParts);
                                throw;
                            }
                        }
                    }
                }

                // Reactor collars are placed only along the clear forward dorsal spine segment.
                float spineStart = cockpitZone.max.z + 0.045f;
                float spineEnd = frontFlange.min.z - 0.045f;
                float collarRadius = Mathf.Clamp(halfWidth * 0.12f, 0.085f, 0.17f);
                float collarThickness = Mathf.Clamp(parameters.ArmorThickness * 0.24f, 0.012f, 0.022f);
                float collarWidth = Mathf.Clamp(length * 0.012f, 0.045f, 0.085f);
                if (spineEnd - spineStart > collarWidth * 3f)
                {
                    float[] collarPositions = { Mathf.Lerp(spineStart, spineEnd, 0.22f),
                        Mathf.Lerp(spineStart, spineEnd, 0.78f) };
                    for (int i = 0; i < collarPositions.Length; i++)
                    {
                        float collarDeckY = hullEnvelope.GetDeckY(collarPositions[i], 0f);
                        Bounds candidate = new Bounds(new Vector3(0f, collarDeckY + collarRadius + 0.003f, collarPositions[i]),
                            new Vector3(collarRadius * 2f, collarRadius * 2f, collarWidth));
                        if (!CoreKeepOutLayout.IsClear(candidate, keepOutZones)) continue;
                        parts.Add(BuildCollar("Hull_ReactorCollar_" + (i + 1), collarRadius,
                            collarThickness, collarWidth, candidate.center, context));
                    }
                }

                // Twin coolant conduits use the native rotation-minimizing Sweep builder.
                Profile2D tubeProfile = ProfileLibraryEx.RoundedBox(0.014f, 0.012f, 0.006f, 2,
                    "profile.hull-coolant-conduit");
                if (spineEnd - spineStart > 0.16f)
                {
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float x = side * maxDeckHalfWidth * 0.24f;
                        List<Vector3> path = new List<Vector3>
                        {
                            new Vector3(x * 0.98f, hullEnvelope.GetDeckY(Mathf.Lerp(spineStart, spineEnd, 0.04f), x * 0.98f) + 0.006f, Mathf.Lerp(spineStart, spineEnd, 0.04f)),
                            new Vector3(x, hullEnvelope.GetDeckY(Mathf.Lerp(spineStart, spineEnd, 0.36f), x) + 0.012f, Mathf.Lerp(spineStart, spineEnd, 0.36f)),
                            new Vector3(x * 0.94f, hullEnvelope.GetDeckY(Mathf.Lerp(spineStart, spineEnd, 0.70f), x * 0.94f) + 0.010f, Mathf.Lerp(spineStart, spineEnd, 0.70f)),
                            new Vector3(x * 0.88f, hullEnvelope.GetDeckY(Mathf.Lerp(spineStart, spineEnd, 0.96f), x * 0.88f) + 0.004f, Mathf.Lerp(spineStart, spineEnd, 0.96f))
                        };
                        bool pathOnDeck = true;
                        for (int pointIndex = 0; pointIndex < path.Count; pointIndex++)
                            if (!IsFinite(path[pointIndex])) pathOnDeck = false;
                        if (!pathOnDeck) continue;
                        Bounds candidate = new Bounds((path[0] + path[3]) * 0.5f,
                            new Vector3(0.08f, 0.06f, spineEnd - spineStart));
                        if (!CoreKeepOutLayout.IsClear(candidate, keepOutZones)) continue;
                        List<CadSweepStation> stations = CadPathSweep.SampleCatmullRom(path, 3,
                            t => Vector2.one, t => 0f);
                        string partId = side < 0 ? "Hull_CoolantConduit_Left" : "Hull_CoolantConduit_Right";
                        parts.Add(CadPathSweep.BuildPart(partId, tubeProfile, stations, Vector3.up, true, true,
                            ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, partId)));
                    }
                }

                IList<Material> compatibilityMaterials = ShipMaterialLibrary.CreateTopologyCompatibilityAssignments(parts);
                return new ModuleBuildResult(ModuleId, parts, null, compatibilityMaterials, null,
                    new[]
                    {
                        "Hull details are a separate Details assembly node mounted to the CoreChassis utility frame.",
                        "Perforated service plates are native topology surfaces built from validated multiple-hole PolygonRegion2D triangulation.",
                        "Dorsal collars use native CAD revolution and coolant conduits use rotation-minimizing native CAD path sweeps.",
                        "Surface conformance is applied directly to Half-Edge positions; no runtime Mesh vertex mutation is used.",
                        "All independent detail envelopes are filtered against CoreKeepOutLayout cockpit, flange, side-intake, wing-root and tail zones."
                    });
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
        }


        private static CoreArchitecture ResolveCoreArchitecture(ShipBlueprintV6 blueprint)
        {
            if (blueprint == null || blueprint.Root == null) return CoreArchitecture.LegacyKestrel;
            Stack<ShipBlueprintNode> pending = new Stack<ShipBlueprintNode>();
            pending.Push(blueprint.Root);
            while (pending.Count > 0)
            {
                ShipBlueprintNode node = pending.Pop();
                if (node.Role == ShipBlueprintNodeRole.CoreChassis)
                    return CoreChassisModule.GetArchitecture(node.ModuleId);
                for (int i = 0; i < node.Children.Count; i++) pending.Push(node.Children[i]);
            }
            return CoreArchitecture.LegacyKestrel;
        }

        private static bool HasInstalledWings(ShipBlueprintV6 blueprint)
        {
            return HasInstalledNode(blueprint, "left-wing") || HasInstalledNode(blueprint, "right-wing");
        }

        private static bool HasInstalledNode(ShipBlueprintV6 blueprint, string nodeId)
        {
            if (blueprint == null || blueprint.Root == null) return false;
            Stack<ShipBlueprintNode> pending = new Stack<ShipBlueprintNode>();
            pending.Push(blueprint.Root);
            while (pending.Count > 0)
            {
                ShipBlueprintNode node = pending.Pop();
                if (string.Equals(node.NodeId, nodeId, StringComparison.Ordinal))
                    return !string.IsNullOrEmpty(node.ModuleId) && node.ModuleId != ShipGrammarResolver.NoneModuleId;
                for (int i = 0; i < node.Children.Count; i++) pending.Push(node.Children[i]);
            }
            return false;
        }

        private static bool TryGetPanelCenter(HullFormEnvelope envelope, float centerX, float centerZ,
            float halfWidth, float halfLength, float depth, out Vector3 center)
        {
            center = Vector3.zero;
            float minDeck = float.PositiveInfinity;
            float[] xs = { centerX - halfWidth, centerX, centerX + halfWidth };
            float[] zs = { centerZ - halfLength, centerZ, centerZ + halfLength };
            for (int zi = 0; zi < zs.Length; zi++)
            {
                for (int xi = 0; xi < xs.Length; xi++)
                {
                    float deck = envelope.GetDeckY(zs[zi], xs[xi]);
                    if (float.IsNaN(deck) || float.IsInfinity(deck)) return false;
                    minDeck = Mathf.Min(minDeck, deck);
                }
            }
            center = new Vector3(centerX, minDeck + depth * 0.5f + 0.001f, centerZ);
            return true;
        }

        /// <summary>Conforms panel topology to the actual interpolated Core deck without baking a Unity Mesh.</summary>
        private static bool ConformPanelPartsToDeck(IList<ModuleGeometryPart> panelParts,
            HullFormEnvelope envelope, float referenceDeckY)
        {
            if (panelParts == null || envelope == null) return false;
            for (int partIndex = 0; partIndex < panelParts.Count; partIndex++)
            {
                ModuleGeometryPart part = panelParts[partIndex];
                if (part == null) return false;
                for (int vertexIndex = 0; vertexIndex < part.Topology.VertexCount; vertexIndex++)
                {
                    KernelVector3 p = part.Topology.GetVertex(vertexIndex).Position;
                    float deck = envelope.GetDeckY(p.Z, p.X);
                    if (!IsFinite(deck)) return false;
                }
            }

            for (int partIndex = 0; partIndex < panelParts.Count; partIndex++)
            {
                ModuleGeometryPart source = panelParts[partIndex];
                ModuleGeometryPart mapped = ModuleGeometryUtility.MapPartPositions(source, p =>
                {
                    float deck = envelope.GetDeckY(p.z, p.x);
                    return new Vector3(p.x, p.y + deck - referenceDeckY, p.z);
                });
                source.Dispose();
                panelParts[partIndex] = mapped;
            }
            return true;
        }

        private static IList<ModuleGeometryPart> BuildPerforatedPanel(string name, float halfWidth, float halfLength,
            float depth, Vector3 center, ShipBuildContext context)
        {
            List<ModuleGeometryPart> result = new List<ModuleGeometryPart>(2);
            ModuleGeometryPart basePlate = null;
            ModuleGeometryPart perforatedSurface = null;
            try
            {
                Profile2D outline = ProfileLibraryEx.RoundedBox(halfWidth, halfLength,
                    Mathf.Min(halfWidth, halfLength) * 0.12f, 5, "profile." + name + ".outline");
                float slotHalfWidth = halfWidth * 0.12f;
                float slotHalfLength = halfLength * 0.075f;
                float[] slotOffsets = { -0.58f, -0.19f, 0.19f, 0.58f };
                List<Profile2D> cutters = new List<Profile2D>(slotOffsets.Length);
                for (int i = 0; i < slotOffsets.Length; i++)
                {
                    Profile2D slot = ProfileLibraryEx.RoundedBox(slotHalfWidth, slotHalfLength,
                        Mathf.Min(slotHalfWidth, slotHalfLength) * 0.45f, 3,
                        "profile." + name + ".slot." + i);
                    cutters.Add(TranslateProfile(slot, new Vector2(0f, slotOffsets[i] * halfLength),
                        "profile." + name + ".slot." + i + ".placed"));
                }

                PolygonRegion2D region;
                string error;
                if (!PolygonBoolean2D.TryDifference(outline, cutters, out region, out error))
                    throw new InvalidOperationException(name + " cutout layout is invalid: " + error);
                PolygonTriangulation2D triangulation;
                if (!PolygonRegionTriangulator.TryTriangulate(region, out triangulation, out error))
                    throw new InvalidOperationException(name + " triangulation failed: " + error);

                string baseId = name + "_DarkRecessBed";
                Matrix4x4 baseTransform = Matrix4x4.TRS(center, Quaternion.Euler(-90f, 0f, 0f), Vector3.one);
                basePlate = CadBevelBuilder.BuildBeveledPrismPart(baseId, outline,
                    depth, Mathf.Min(halfWidth, halfLength) * 0.035f, depth * 0.20f,
                    ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, baseId), baseTransform);

                string surfaceId = name + "_CutoutArmor";
                perforatedSurface = BuildPerforatedSurface(surfaceId, triangulation,
                    center.x, center.y + depth * 0.5f + 0.0015f, center.z, context);
                result.Add(basePlate); basePlate = null;
                result.Add(perforatedSurface); perforatedSurface = null;
                return result;
            }
            catch
            {
                if (basePlate != null) basePlate.Dispose();
                if (perforatedSurface != null) perforatedSurface.Dispose();
                ModuleGeometryUtility.DisposeGeometryParts(result);
                throw;
            }
        }

        private static ModuleGeometryPart BuildPerforatedSurface(string partId, PolygonTriangulation2D triangulation,
            float centerX, float y, float centerZ, ShipBuildContext context)
        {
            List<KernelVector3> positions = new List<KernelVector3>(triangulation.Vertices.Length);
            for (int i = 0; i < triangulation.Vertices.Length; i++)
            {
                Vector2 point = triangulation.Vertices[i];
                positions.Add(new KernelVector3(centerX + point.x, y, centerZ + point.y));
            }
            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>(triangulation.Triangles.Length / 3);
            for (int i = 0; i < triangulation.Triangles.Length; i += 3)
            {
                int a = triangulation.Triangles[i];
                int b = triangulation.Triangles[i + 1];
                int c = triangulation.Triangles[i + 2];
                Vector2 pa = triangulation.Vertices[a];
                Vector2 pb = triangulation.Vertices[b];
                Vector2 pc = triangulation.Vertices[c];
                float signedArea2 = (pb.x - pa.x) * (pc.y - pa.y) - (pb.y - pa.y) * (pc.x - pa.x);
                if (signedArea2 > 0f) { int swap = b; b = c; c = swap; } // XZ embedding: CCW maps to -Y.
                faces.Add(new HalfEdgeFaceInput(new[] { a, b, c }, 0, 0, 0));
            }

            HalfEdgeMesh topology;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out topology, out report, out error))
                throw new InvalidOperationException(partId + " topology build failed: " + error +
                    (report == null ? string.Empty : " " + report.ToSummary()));
            report = HalfEdgeTopologyValidator.Validate(topology, false);
            if (!report.IsValid)
                throw new InvalidOperationException(partId + " surface topology is invalid: " + report.ToSummary());
            return new ModuleGeometryPart(partId, topology, null,
                ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, partId));
        }

        private static ModuleGeometryPart BuildCollar(string name, float radius, float radialThickness,
            float axialWidth, Vector3 center, ShipBuildContext context)
        {
            float inner = Mathf.Max(0.025f, radius - radialThickness * 0.5f);
            float outer = radius + radialThickness * 0.5f;
            float halfWidth = axialWidth * 0.5f;
            List<Vector2> contour = new List<Vector2>
            {
                new Vector2(inner, -halfWidth), new Vector2(outer, -halfWidth),
                new Vector2(outer, halfWidth), new Vector2(inner, halfWidth)
            };
            return CadRevolveBuilder.BuildPart(name, contour, 20, 360f,
                ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, name), Matrix4x4.Translate(center));
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static Profile2D TranslateProfile(Profile2D source, Vector2 offset, string id)
        {
            List<Vector2> points = new List<Vector2>(source.Count);
            for (int i = 0; i < source.Count; i++) points.Add(source.Points[i] + offset);
            return Profile2D.Create(id, source.Kind, points);
        }


        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null ||
                context.Blueprint.DNA.Parameters == null)
                throw new ArgumentNullException(nameof(context), "A valid ShipBuildContext and ShipDNA are required.");
            return context.Blueprint.DNA.Parameters;
        }

    }
}
