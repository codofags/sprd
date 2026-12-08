using System;
using System.Collections.Generic;
using UnityEngine;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>Reusable IShipModule implementation for the versioned freeform CAD part catalogue.</summary>
    public sealed class ParametricPartModule : IShipModule
    {
        public const string SurfaceCompatibilityKey = "socket.freeform-surface-part.v1";
        private readonly ParametricPartDefinition definition;
        public string ModuleId { get { return definition.ModuleId; } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.Part; } }

        public ParametricPartModule(ParametricPartDefinition definition)
        { this.definition = definition ?? throw new ArgumentNullException(nameof(definition)); }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            PartTransformSpec spec = GetSpec(context);
            Vector3 d = Dimensions(spec);
            ShipMountSlot mount = socketOverride == null
                ? new ShipMountSlot("surface-part-root", MountSlotType.Utility, SurfaceCompatibilityKey,
                    SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up))
                : new ShipMountSlot("part-socket-root", socketOverride.Type, socketOverride.CompatibilityKey,
                    SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up), socketOverride.Bulkhead);

            // Use the same generated CAD components as Build() to derive narrow-phase sections.
            // The previous hand-authored single Bounds was especially inaccurate for antennas,
            // dishes and swept parts whose main axis differs from the nominal dimension fields.
            List<ModuleGeometryPart> temporaryParts = new List<ModuleGeometryPart>();
            try
            {
                BuildGeometry(temporaryParts, d, spec);
                List<Bounds> clearanceVolumes = CalculateClearanceVolumes(temporaryParts, d);
                Bounds aggregate = AggregateBounds(clearanceVolumes);
                return new ModuleMountContract(ModuleId, NodeType, mount, null,
                    aggregate, clearanceVolumes);
            }
            finally
            {
                ModuleGeometryUtility.DisposeGeometryParts(temporaryParts);
            }
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null) errors.Add("A valid build context is required.");
            else
            {
                ShipBlueprintNode node = context.GetNode(CurrentNodeId(context));
                if (node == null) errors.Add("Part node is missing from the Blueprint.");
                if (node != null && node.Role != ShipBlueprintNodeRole.Part) errors.Add("Parametric parts require Blueprint role Part.");
                if (node != null && node.PartTransform != null)
                {
                    PartTransformSpec p = node.PartTransform;
                    if (!FinitePositive(p.length) || !FinitePositive(p.width) || !FinitePositive(p.height) ||
                        !FinitePositive(p.scaleMultiplier.x) || !FinitePositive(p.scaleMultiplier.y) || !FinitePositive(p.scaleMultiplier.z) ||
                        !Finite(p.curve) || !Finite(p.taper) || p.taper < 0.05f || p.taper > 2f ||
                        !Finite(p.roundness) || p.roundness < 0f || p.roundness > 1f ||
                        !Finite(p.taperFront) || p.taperFront < 0.15f || p.taperFront > 2.5f ||
                        !Finite(p.taperRear) || p.taperRear < 0.15f || p.taperRear > 2.5f ||
                        !Finite(p.bulge) || p.bulge < -0.45f || p.bulge > 0.65f ||
                        !Finite(p.localOffset) || !Finite(p.localRotationEuler))
                        errors.Add("Part dimensions, transform, curve and taper must be finite and within their supported positive ranges.");
                }
            }
            return new ModuleValidationResult(errors);
        }

        // The build context carries a Blueprint-wide immutable tree; modules are resolved by node ID.
        private string currentNodeId;
        private ShipMountSlot socketOverride;
        internal ParametricPartModule ForNode(string nodeId) { currentNodeId = nodeId; return this; }
        /// <summary>Binds this reusable module instance to a Blueprint node (also useful for editor tooling and tests).</summary>
        public ParametricPartModule BindToNode(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId)) throw new ArgumentException("Node ID is required.", nameof(nodeId));
            currentNodeId = nodeId;
            return this;
        }
        internal ParametricPartModule ForSocketMount(ShipMountSlot hostSlot)
        {
            socketOverride = hostSlot;
            return this;
        }
        private string CurrentNodeId(ShipBuildContext context) { return currentNodeId ?? string.Empty; }

        private PartTransformSpec GetSpec(ShipBuildContext context)
        {
            ShipBlueprintNode node = context.GetNode(CurrentNodeId(context));
            PartTransformSpec spec = node == null || node.PartTransform == null
                ? new PartTransformSpec() : node.PartTransform.Clone();
            spec.Sanitize();
            return spec;
        }

        private List<Bounds> CalculateClearanceVolumes(IList<ModuleGeometryPart> parts, Vector3 d)
        {
            List<Bounds> volumes = new List<Bounds>();
            float w = d.x * 0.5f, h = d.y * 0.5f;
            for (int i = 0; i < parts.Count; i++)
            {
                ModuleGeometryPart part = parts[i];
                if (part == null) continue;
                if (definition.Shape == ShipPartShape.Halo && part.PartId == "Part_WarpHalo_AccentRing") continue;
                if (IsTorusShape(definition.Shape) && i == 0)
                {
                    float radius, tube;
                    GetTorusDimensions(definition.Shape, w, h, out radius, out tube);
                    AddTorusArcVolumes(volumes, radius, tube, 0f, 32);
                    if (definition.Shape == ShipPartShape.Halo)
                    {
                        AddTorusArcVolumes(volumes, radius, Mathf.Max(0.012f, h * 0.035f), -h * 0.15f, 32);
                        continue;
                    }
                }
                else AddTriangleSlicedPartVolumes(volumes, part);
            }
            if (volumes.Count == 0 && parts.Count > 0) volumes.Add(ModuleGeometryUtility.CalculateTopologyBounds(parts));
            if (volumes.Count == 0) volumes.Add(CalculateLocalBounds(d));
            return volumes;
        }

        private static bool IsTorusShape(ShipPartShape shape)
        {
            return shape == ShipPartShape.Halo || shape == ShipPartShape.Collar ||
                shape == ShipPartShape.LightPortal || shape == ShipPartShape.Porthole;
        }

        private static void GetTorusDimensions(ShipPartShape shape, float w, float h,
            out float radius, out float tube)
        {
            switch (shape)
            {
                case ShipPartShape.Halo:
                    radius = Mathf.Max(w, h) * 0.74f;
                    tube = Mathf.Max(0.025f, h * 0.12f);
                    break;
                case ShipPartShape.Collar:
                    radius = Mathf.Max(w, h) * 0.72f;
                    tube = Mathf.Min(w, h) * 0.12f;
                    break;
                case ShipPartShape.LightPortal:
                    radius = w * 0.64f;
                    tube = Mathf.Min(w, h) * 0.12f;
                    break;
                default: // Porthole
                    radius = w * 0.68f;
                    tube = Mathf.Min(w, h) * 0.13f;
                    break;
            }
        }

        private static void AddTorusArcVolumes(List<Bounds> target, float majorRadius,
            float tubeRadius, float centerZ, int segments)
        {
            float angleStep = Mathf.PI * 2f / Mathf.Max(8, segments);
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * angleStep;
                float a1 = (i + 1) * angleStep;
                float minX = float.PositiveInfinity;
                float maxX = float.NegativeInfinity;
                float minY = float.PositiveInfinity;
                float maxY = float.NegativeInfinity;

                IncludeTorusPoint(majorRadius, a0, ref minX, ref maxX, ref minY, ref maxY);
                IncludeTorusPoint(majorRadius, a1, ref minX, ref maxX, ref minY, ref maxY);
                int firstCardinal = Mathf.CeilToInt(a0 / (Mathf.PI * 0.5f));
                int lastCardinal = Mathf.FloorToInt(a1 / (Mathf.PI * 0.5f));
                for (int cardinal = firstCardinal; cardinal <= lastCardinal; cardinal++)
                    IncludeTorusPoint(majorRadius, cardinal * (Mathf.PI * 0.5f),
                        ref minX, ref maxX, ref minY, ref maxY);

                float diameter = tubeRadius * 2f;
                target.Add(new Bounds(
                    new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, centerZ),
                    new Vector3(Mathf.Max(0.001f, maxX - minX + diameter),
                        Mathf.Max(0.001f, maxY - minY + diameter),
                        Mathf.Max(0.001f, diameter))));
            }
        }

        private static void IncludeTorusPoint(float radius, float angle,
            ref float minX, ref float maxX, ref float minY, ref float maxY)
        {
            float x = Mathf.Cos(angle) * radius;
            float y = Mathf.Sin(angle) * radius;
            minX = Mathf.Min(minX, x);
            maxX = Mathf.Max(maxX, x);
            minY = Mathf.Min(minY, y);
            maxY = Mathf.Max(maxY, y);
        }

        /// <summary>
        /// Produces short axis-aligned bounds along the actual mesh triangles. Each triangle is
        /// inserted into every slice it crosses, so no triangle is dropped at a slice boundary.
        /// </summary>
        private static void AddTriangleSlicedPartVolumes(List<Bounds> target, ModuleGeometryPart part)
        {
            RenderMeshData data;
            string error;
            if (!part.TryGetRenderData(out data, out error))
                throw new InvalidOperationException("Cannot derive clearance for topology part '" + part.PartId + "': " + error);
            PackedGeometryVertex[] vertices = data.CopyVertices();
            int[] indices = data.CopyIndices();
            if (vertices.Length == 0 || indices.Length < 3)
                throw new InvalidOperationException("Topology part '" + part.PartId + "' has no triangle render data.");
            Vector3 min = vertices[0].Position, max = min;
            for (int i = 1; i < vertices.Length; i++) { min = Vector3.Min(min, vertices[i].Position); max = Vector3.Max(max, vertices[i].Position); }
            Bounds meshBounds = new Bounds((min + max) * 0.5f, max - min);
            Vector3 size = meshBounds.size;
            int axis = size.x >= size.y && size.x >= size.z ? 0 : (size.y >= size.z ? 1 : 2);
            float axisMin = GetAxis(meshBounds.min, axis);
            float axisSize = Mathf.Max(0.001f, GetAxis(size, axis));
            int sliceCount = Mathf.Clamp(Mathf.CeilToInt(axisSize / 0.18f), 3, 12);
            float sliceSize = axisSize / sliceCount;
            Bounds[] slices = new Bounds[sliceCount]; bool[] hasSlice = new bool[sliceCount];
            for (int t = 0; t + 2 < indices.Length; t += 3)
            {
                Vector3 a = vertices[indices[t]].Position, b = vertices[indices[t + 1]].Position, c = vertices[indices[t + 2]].Position;
                Vector3 triMin = Vector3.Min(a, Vector3.Min(b, c)), triMax = Vector3.Max(a, Vector3.Max(b, c));
                Bounds tri = new Bounds((triMin + triMax) * 0.5f, triMax - triMin);
                int first = Mathf.Clamp(Mathf.FloorToInt((GetAxis(triMin, axis) - axisMin) / sliceSize), 0, sliceCount - 1);
                int last = Mathf.Clamp(Mathf.FloorToInt((GetAxis(triMax, axis) - axisMin) / sliceSize), 0, sliceCount - 1);
                for (int slice = first; slice <= last; slice++)
                {
                    if (!hasSlice[slice]) { slices[slice] = tri; hasSlice[slice] = true; }
                    else slices[slice].Encapsulate(tri);
                }
            }
            int added = 0;
            for (int i = 0; i < slices.Length; i++)
            {
                if (!hasSlice[i]) continue;
                Vector3 sectionSize = slices[i].size;
                sectionSize.x = Mathf.Max(.001f, sectionSize.x); sectionSize.y = Mathf.Max(.001f, sectionSize.y); sectionSize.z = Mathf.Max(.001f, sectionSize.z);
                slices[i].size = sectionSize; target.Add(slices[i]); added++;
            }
            if (added == 0) target.Add(meshBounds);
        }

        private static float GetAxis(Vector3 value, int axis)
        {
            return axis == 0 ? value.x : (axis == 1 ? value.y : value.z);
        }

        private static Bounds AggregateBounds(IList<Bounds> volumes)
        {
            if (volumes == null || volumes.Count == 0) return new Bounds(Vector3.zero, Vector3.zero);
            Bounds aggregate = volumes[0];
            for (int i = 1; i < volumes.Count; i++) aggregate.Encapsulate(volumes[i]);
            return aggregate;
        }

        private Bounds CalculateLocalBounds(Vector3 d)
        {
            float w = d.x * .5f, h = d.y * .5f, l = d.z;
            switch (definition.Shape)
            {
                case ShipPartShape.KeelLoft:
                case ShipPartShape.ForebodyLoft:
                case ShipPartShape.AftbodyLoft:
                case ShipPartShape.NacelleLoft:
                case ShipPartShape.DorsalHullLoft:
                case ShipPartShape.VentralKeelLoft:
                case ShipPartShape.TailBoomLoft:
                    // Structural hull lofts are centred on local Z=0 with both end caps present.
                    return new Bounds(Vector3.zero, d);
                case ShipPartShape.Saucer:
                    // The corrected saucer is an XZ disk with its deck centred around local Y=0;
                    // the central bridge is allowed to rise above the deck on positive Y.
                    return new Bounds(new Vector3(0f, h * .12f, 0f),
                        new Vector3(d.x, Mathf.Max(.10f, h * 1.10f), d.x));
                case ShipPartShape.Halo:
                case ShipPartShape.Collar:
                case ShipPartShape.LightPortal:
                case ShipPartShape.Porthole:
                    float radius = definition.Shape == ShipPartShape.Halo ? Mathf.Max(w, l * .5f) * .74f : w * .72f;
                    float tube = Mathf.Max(.025f, h * .12f);
                    return new Bounds(Vector3.zero, new Vector3((radius + tube) * 2f, (radius + tube) * 2f, tube * 2f));
                case ShipPartShape.RadarDish:
                case ShipPartShape.CommsArray:
                    return new Bounds(new Vector3(0f, 0f, -h * .2f), new Vector3(d.x, d.x, Mathf.Max(.12f, d.y * .9f + l * .65f)));
                case ShipPartShape.ShockThruster:
                case ShipPartShape.MiniThruster:
                    return new Bounds(new Vector3(0f, 0f, -l * .5f), new Vector3(d.x, d.x, l));
                default:
                    return new Bounds(new Vector3(0f, 0f, -l * .5f), new Vector3(d.x, d.y, l));
            }
        }


        /// <summary>Builds the exact morphed CAD surface used by Build(), for deterministic attachment queries.</summary>
        internal static Mesh BuildSurfaceQueryMesh(string moduleId, PartTransformSpec sourceSpec)
        {
            ParametricPartDefinition definition = ParametricPartCatalog.Find(moduleId);
            if (definition == null) return null;
            ParametricPartModule builder = new ParametricPartModule(definition);
            PartTransformSpec spec = sourceSpec == null ? new PartTransformSpec() : sourceSpec.Clone();
            spec.Sanitize();
            Vector3 dimensions = builder.Dimensions(spec);
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            List<Mesh> detached = new List<Mesh>();
            try
            {
                builder.BuildGeometry(parts, dimensions, spec);
                if (parts.Count == 0) return null;
                for (int i = 0; i < parts.Count; i++)
                {
                    Mesh mesh; string error;
                    if (!parts[i].TryGetRenderMesh(out mesh, out error)) throw new InvalidOperationException(error);
                    detached.Add(parts[i].DetachRenderMesh());
                }
                if (detached.Count == 1) { Mesh only = detached[0]; detached.Clear(); return only; }
                CombineInstance[] combine = new CombineInstance[detached.Count];
                for (int i = 0; i < detached.Count; i++) combine[i] = new CombineInstance { mesh = detached[i], transform = Matrix4x4.identity };
                Mesh result = new Mesh { name = "SurfaceQuery_" + moduleId };
                result.CombineMeshes(combine, true, false);
                ModuleGeometryUtility.DestroyMeshes(detached); detached.Clear();
                return result;
            }
            catch (Exception exception)
            {
                ModuleGeometryUtility.DestroyMeshes(detached);
                throw new InvalidOperationException("CAD surface query for module '" + moduleId + "' failed: " + exception.Message, exception);
            }
            finally { ModuleGeometryUtility.DisposeGeometryParts(parts); }
        }

        /// <summary>
        /// Builds the same catalog CAD components as the Blueprint module path, directly from a ShipDocument
        /// parameter block. The returned components are owned by the caller and must be disposed.
        /// </summary>
        internal static List<ModuleGeometryPart> BuildDocumentGeometryParts(string moduleId, ParamBlock parameters)
        {
            ParametricPartDefinition definition = ParametricPartCatalog.Find(moduleId);
            if (definition == null) throw new InvalidOperationException("No exact CAD catalogue definition exists for ModuleId '" + moduleId + "'.");
            if (parameters == null || parameters.SchemaId != ParametricPartDocumentParameters.SchemaId)
                throw new InvalidOperationException("Expected ShipDocument schema '" + ParametricPartDocumentParameters.SchemaId + "'.");
            var spec = new PartTransformSpec();
            spec.width = ReadFloat(parameters, "width", 1f);
            spec.height = ReadFloat(parameters, "height", 1f);
            spec.length = ReadFloat(parameters, "length", 1f);
            spec.curve = ReadFloat(parameters, "curve", 0f);
            spec.taper = ReadFloat(parameters, "taper", 1f);
            spec.roundness = ReadFloat(parameters, "roundness", 1f);
            spec.taperFront = ReadFloat(parameters, "taperFront", 1f);
            spec.taperRear = ReadFloat(parameters, "taperRear", 1f);
            spec.bulge = ReadFloat(parameters, "bulge", 0f);
            var builder = new ParametricPartModule(definition);
            var components = new List<ModuleGeometryPart>();
            try
            {
                builder.BuildGeometry(components, builder.Dimensions(spec), spec);
                if (components.Count == 0) throw new InvalidOperationException("CAD generator produced no geometry components.");
                for (int i = 0; i < components.Count; i++)
                {
                    TopologyValidationReport componentReport = HalfEdgeTopologyValidator.Validate(components[i].Topology, true);
                    if (!componentReport.IsValid)
                        throw new InvalidOperationException("CAD component '" + components[i].PartId + "' is not a closed valid solid: " + componentReport.ToSummary());
                }
                return components;
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(components);
                throw;
            }
        }

        private static float ReadFloat(ParamBlock parameters, string name, float fallback)
        {
            return parameters.TryGetValue(name, out ParamValue value) && value.Kind == ParamValueKind.Float
                ? (float)value.AsFloat() : fallback;
        }

        private Vector3 Dimensions(PartTransformSpec spec)
        {
            Vector3 d = definition.DefaultDimensions;
            return new Vector3(Mathf.Max(0.02f, d.x * Mathf.Clamp(spec.width, 0.05f, 8f)),
                Mathf.Max(0.02f, d.y * Mathf.Clamp(spec.height, 0.05f, 8f)),
                Mathf.Max(0.02f, d.z * Mathf.Clamp(spec.length, 0.05f, 8f)));
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));
            PartTransformSpec spec = GetSpec(context);
            Vector3 d = Dimensions(spec);
            List<ModuleGeometryPart> rawParts = new List<ModuleGeometryPart>();
            List<ModuleGeometryPart> resolvedParts = null;
            try
            {
                BuildGeometry(rawParts, d, spec);
                if (rawParts.Count == 0) throw new InvalidOperationException("Part generator produced no topology parts for " + ModuleId + ".");
                resolvedParts = ModuleGeometryUtility.ResolvePartMaterials(rawParts, context);
                Bounds bounds = ModuleGeometryUtility.CalculateTopologyBounds(resolvedParts);
                ModuleBuildResult result = ModuleGeometryUtility.CreateTopologyBuildResult(ModuleId, resolvedParts, bounds,
                    new[] { "Freeform CAD part: " + definition.DisplayName + ".", "Part dimensions: " + d.x.ToString("0.###") + " × " + d.y.ToString("0.###") + " × " + d.z.ToString("0.###") + ".", "All components are authored as Half-Edge topology; Unity Mesh is baked only at assembly/render boundaries." });
                ModuleGeometryUtility.DisposeGeometryParts(rawParts);
                rawParts.Clear();
                resolvedParts = null; // Ownership transfers to ModuleBuildResult.
                return result;
            }
            catch (Exception exception)
            {
                ModuleGeometryUtility.DisposeGeometryParts(rawParts);
                if (resolvedParts != null) ModuleGeometryUtility.DisposeGeometryParts(resolvedParts);
                throw new InvalidOperationException("Parametric CAD module '" + ModuleId + "' failed topology validation: " + exception.Message, exception);
            }
        }

        private void BuildGeometry(List<ModuleGeometryPart> meshes, Vector3 d, PartTransformSpec spec)
        {
            float w = d.x * 0.5f, h = d.y * 0.5f, l = d.z;
            switch (definition.Shape)
            {
                case ShipPartShape.Saucer:
                {
                    // Radial section is deliberately thick around Y=0. Rotate once from the
                    // revolve builder's local Z axis into ship +Y; no second axis correction.
                    ModuleGeometryPart saucer = BuildRevolve("Part_Saucer_PrimaryArmor", new[]
                    {
                        new Vector2(0f, -h * .34f), new Vector2(w * .58f, -h * .32f),
                        new Vector2(w * .86f, -h * .22f), new Vector2(w, -h * .08f),
                        new Vector2(w * .96f, h * .08f), new Vector2(w * .78f, h * .19f),
                        new Vector2(w * .48f, h * .27f), new Vector2(0f, h * .34f)
                    }, 48);
                    saucer = RotateRevolveAxisToShipY(saucer);
                    meshes.Add(saucer);

                    ModuleGeometryPart outerMetalRim = BuildTorus("Part_Saucer_BareMetal_OuterRim",
                        w * .91f, Mathf.Max(.018f, h * .095f), -h * .09f, 48);
                    outerMetalRim = RotateRevolveAxisToShipY(outerMetalRim);
                    meshes.Add(outerMetalRim);

                    ModuleGeometryPart recessedDarkRing = BuildTorus("Part_Saucer_DarkMetal_Recess",
                        w * .72f, Mathf.Max(.012f, h * .055f), h * .055f, 48);
                    recessedDarkRing = RotateRevolveAxisToShipY(recessedDarkRing);
                    meshes.Add(recessedDarkRing);

                    ModuleGeometryPart upperAccentRing = BuildTorus("Part_Saucer_SecondaryArmor_UpperAccent",
                        w * .49f, Mathf.Max(.012f, h * .045f), -h * .235f, 48);
                    upperAccentRing = RotateRevolveAxisToShipY(upperAccentRing);
                    meshes.Add(upperAccentRing);

                    ModuleGeometryPart bridge = BuildBevel("Part_Saucer_Structure", w * .29f, h * .20f,
                        Mathf.Max(.06f, h * .82f), 0.035f);
                    bridge = RotateRevolveAxisToShipY(bridge);
                    bridge = TranslatePart(bridge, new Vector3(0f, h * .10f, 0f));
                    meshes.Add(bridge);
                    break;
                }
                case ShipPartShape.Capsule:
                    meshes.Add(BuildCapsule("Part_Capsule_PrimaryArmor", w, h, l, spec.taper));
                    meshes.Add(BuildBevel("Part_Capsule_Accent", w*.68f, h*.72f, l*.08f, 0.025f));
                    break;
                case ShipPartShape.TwinBoom:
                    meshes.Add(BuildBevel("Part_TwinBoom_Left_Structure", w*.26f, h*.32f, l, 0.035f, -w*.55f));
                    meshes.Add(BuildBevel("Part_TwinBoom_Right_Structure", w*.26f, h*.32f, l, 0.035f, w*.55f));
                    meshes.Add(BuildBevel("Part_TwinBoom_Bridge_PrimaryArmor", w*.52f, h*.16f, l*.58f, 0.025f));
                    break;
                case ShipPartShape.Wedge:
                    meshes.Add(BuildWedge("Part_Wedge_PrimaryArmor", w, h, l));
                    meshes.Add(BuildBevel("Part_Wedge_SecondaryArmor", w*.24f, h*.12f, l*.46f, 0.02f));
                    break;
                case ShipPartShape.Ovoid:
                    meshes.Add(BuildRevolve("Part_Ovoid_PrimaryArmor", new[]
                    {
                        new Vector2(0f, -l * .50f), new Vector2(w * .42f, -l * .45f),
                        new Vector2(w * .82f, -l * .24f), new Vector2(w, -l * .02f),
                        new Vector2(w * .90f, l * .22f), new Vector2(w * .62f, l * .42f),
                        new Vector2(0f, l * .50f)
                    }, 48));
                    break;
                case ShipPartShape.Sphere:
                {
                    List<Vector2> sphereProfile = new List<Vector2>(25);
                    for (int i = 0; i <= 24; i++)
                    {
                        float angle = Mathf.PI * i / 24f;
                        sphereProfile.Add(new Vector2(Mathf.Max(0f, w * Mathf.Sin(angle)), h * Mathf.Cos(angle)));
                    }
                    meshes.Add(BuildRevolve("Part_Sphere_PrimaryArmor", sphereProfile, 48));
                    break;
                }
                case ShipPartShape.Cylinder:
                    meshes.Add(BuildRevolve("Part_CylinderCapsule_PrimaryArmor", new[]
                    {
                        new Vector2(0f, -l * .5f), new Vector2(w * .62f, -l * .5f),
                        new Vector2(w, -l * .42f), new Vector2(w, -l * .10f),
                        new Vector2(w, l * .10f), new Vector2(w * .62f, l * .5f),
                        new Vector2(0f, l * .5f)
                    }, 48));
                    break;
                case ShipPartShape.KeelLoft:
                    meshes.Add(new ModuleGeometryPart("Part_MainKeel_PrimaryArmor", ShipHullLoftBuilder.BuildTopology("Part_MainKeel_PrimaryArmor", d, ShipHullLoftStyle.MainKeel), null, null));
                    break;
                case ShipPartShape.ForebodyLoft:
                    meshes.Add(new ModuleGeometryPart("Part_Forebody_PrimaryArmor", ShipHullLoftBuilder.BuildTopology("Part_Forebody_PrimaryArmor", d, ShipHullLoftStyle.Forebody), null, null));
                    break;
                case ShipPartShape.AftbodyLoft:
                    meshes.Add(new ModuleGeometryPart("Part_AftEngineBlock_PrimaryArmor", ShipHullLoftBuilder.BuildTopology("Part_AftEngineBlock_PrimaryArmor", d, ShipHullLoftStyle.AftEngineBlock), null, null));
                    break;
                case ShipPartShape.NacelleLoft:
                    meshes.Add(new ModuleGeometryPart("Part_SideNacelle_PrimaryArmor", ShipHullLoftBuilder.BuildTopology("Part_SideNacelle_PrimaryArmor", d, ShipHullLoftStyle.SideNacelle), null, null));
                    break;
                case ShipPartShape.DorsalHullLoft:
                    meshes.Add(new ModuleGeometryPart("Part_DorsalCommandHull_PrimaryArmor", ShipHullLoftBuilder.BuildTopology("Part_DorsalCommandHull_PrimaryArmor", d, ShipHullLoftStyle.DorsalCommandHull), null, null));
                    break;
                case ShipPartShape.VentralKeelLoft:
                    meshes.Add(new ModuleGeometryPart("Part_VentralKeel_PrimaryArmor", ShipHullLoftBuilder.BuildTopology("Part_VentralKeel_PrimaryArmor", d, ShipHullLoftStyle.VentralKeel), null, null));
                    break;
                case ShipPartShape.TailBoomLoft:
                    meshes.Add(new ModuleGeometryPart("Part_TailBoom_PrimaryArmor", ShipHullLoftBuilder.BuildTopology("Part_TailBoom_PrimaryArmor", d, ShipHullLoftStyle.TailBoom), null, null));
                    break;
                case ShipPartShape.Halo:
                    meshes.Add(BuildTorus("Part_WarpHalo_Structure", Mathf.Max(w,h)*.74f, Mathf.Max(.025f,h*.12f), 0f, 48));
                    meshes.Add(BuildTorus("Part_WarpHalo_AccentRing", Mathf.Max(w,h)*.74f, Mathf.Max(.012f,h*.035f), -h*.15f, 48));
                    break;
                case ShipPartShape.Mandible:
                    meshes.Add(BuildSweep("Part_Mandible_PrimaryArmor", w, h, l, spec.curve, true));
                    meshes.Add(BuildBevel("Part_Mandible_BareMetalTip", w*.16f, h*.16f, l*.10f, 0.012f, w*.52f));
                    break;
                case ShipPartShape.Collar:
                    meshes.Add(BuildTorus("Part_Collar_BareMetal", Mathf.Max(w,h)*.72f, Mathf.Min(w,h)*.12f, 0f, 48));
                    break;
                case ShipPartShape.TrussWing:
                    meshes.Add(BuildBevel("Part_TrussWing_SecondaryArmor", w, h*.17f, l, 0.025f));
                    meshes.Add(BuildSweep("Part_TrussWing_Structure", w*.10f, h*.10f, l*.95f, 0f, false));
                    meshes.Add(BuildSweep("Part_TrussWing_Diagonal_Structure", w*.055f, h*.055f, l*.85f, 0.55f, false));
                    break;
                case ShipPartShape.CrescentWing:
                    meshes.Add(BuildSweep("Part_CrescentWing_PrimaryArmor", w*.18f, h*.12f, l, spec.curve == 0f ? .55f : spec.curve, true));
                    break;
                case ShipPartShape.BridgeTower:
                {
                    meshes.Add(BuildBevel("Part_BridgeTower_Structure", w*.78f, h, l*.42f, .06f));
                    ModuleGeometryPart canopy = BuildBevel("Part_BridgeTower_CanopyGlass", w*.58f, h*.38f,
                        l*.36f, .045f, 0f, h*1.02f);
                    canopy = TranslatePart(canopy, new Vector3(0f, 0f, Mathf.Clamp(l * .085f, .06f, .12f)));
                    meshes.Add(canopy);
                    ModuleGeometryPart canopyFrame = BuildBevel("Part_BridgeTower_BareMetal_CanopyFrame",
                        w*.64f, h*.11f, l*.40f, .025f, 0f, h*.83f);
                    canopyFrame = TranslatePart(canopyFrame, new Vector3(0f, 0f, Mathf.Clamp(l * .065f, .06f, .10f)));
                    meshes.Add(canopyFrame);
                    break;
                }
                case ShipPartShape.CockpitDome:
                    // Closed revolved bubble with a circular root rim at local Z=0.
                    ModuleGeometryPart domeGlass = BuildRevolve("Part_CockpitDome_CanopyGlass", new[]
                    {
                        new Vector2(0f, -h * 1.05f),
                        new Vector2(w * .34f, -h * .98f),
                        new Vector2(w * .66f, -h * .78f),
                        new Vector2(w * .88f, -h * .48f),
                        new Vector2(w, 0f),
                        new Vector2(0f, 0f)
                    }, 48);
                    domeGlass = TranslatePart(domeGlass, new Vector3(0f, 0f, Mathf.Clamp(l * .07f, .06f, .10f)));
                    meshes.Add(domeGlass);
                    ModuleGeometryPart domeRim = BuildTorus("Part_CockpitDome_RootRim",
                        Mathf.Max(.03f, w * .92f), Mathf.Max(.012f, h * .045f),
                        -.012f, 48);
                    domeRim = TranslatePart(domeRim, new Vector3(0f, 0f, Mathf.Clamp(l * .07f, .06f, .10f)));
                    meshes.Add(domeRim);
                    break;
                case ShipPartShape.LightPortal:
                    meshes.Add(BuildTorus("Part_LightPortal_BareMetal", w*.64f, Mathf.Min(w,h)*.12f, 0f, 48));
                    meshes.Add(BuildRevolve("Part_LightPortal_MetalLens", new[] { new Vector2(0f,-.025f), new Vector2(w*.50f,-.02f), new Vector2(w*.50f,.02f), new Vector2(0f,.025f) }, 48));
                    break;
                case ShipPartShape.ShockThruster:
                    meshes.Add(BuildNozzle("Part_ShockThruster_BareMetal", w*.42f, l));
                    meshes.Add(BuildTorus("Part_ShockThruster_Accent", w*.45f, .035f, -l*.12f, 20));
                    meshes.Add(BuildTorus("Part_ShockThruster_MetalRing", w*.28f, .018f, -l*.82f, 20));
                    break;
                case ShipPartShape.IonCluster:
                    for (int i=-1;i<=1;i++) meshes.Add(BuildNozzle("Part_IonCluster_MetalNozzle" + i, w*.20f, l*.72f, i*w*.48f, 0f));
                    meshes.Add(BuildBevel("Part_IonCluster_Structure", w, h*.38f, l*.22f, .025f));
                    break;
                case ShipPartShape.RadarDish:
                    meshes.Add(BuildDish("Part_RadarDish_BareMetal", w*.48f, h*.40f));
                    meshes.Add(BuildBevel("Part_RadarDish_Structure", w*.12f, h*.20f, l*.45f, .02f));
                    break;
                case ShipPartShape.BranchedAntenna:
                    meshes.Add(BuildSweep("Part_BranchedAntenna_Structure", w*.065f, h*.065f, l*.88f, 0f, false));
                    meshes.Add(BuildSweep("Part_BranchedAntenna_BareMetal", w*.045f, h*.045f, l*.52f, -.45f, false));
                    meshes.Add(BuildBevel("Part_BranchedAntenna_MetalTip", w*.12f, h*.12f, .08f, .012f, 0f, h*.85f));
                    break;
                case ShipPartShape.CowlIntake:
                    meshes.Add(BuildBevel("Part_CowlIntake_Structure", w, h, l, .04f));
                    meshes.Add(BuildBevel("Part_CowlIntake_DarkMetal", w*.62f, h*.62f, l*.12f, .015f, 0f, h*.16f));
                    break;
                case ShipPartShape.TwinTurret:
                    meshes.Add(BuildBevel("Part_TwinTurret_Structure", w*.48f, h*.36f, l*.34f, .04f));
                    meshes.Add(BuildBevel("Part_TwinTurret_Barrel_Left", w*.11f, h*.10f, l*.82f, .018f, -w*.24f, h*.18f));
                    meshes.Add(BuildBevel("Part_TwinTurret_Barrel_Right", w*.11f, h*.10f, l*.82f, .018f, w*.24f, h*.18f));
                    break;
                case ShipPartShape.Porthole:
                    meshes.Add(BuildTorus("Part_Porthole_BareMetal", w*.68f, Math.Min(w,h)*.13f, 0f, 20));
                    meshes.Add(BuildRevolve("Part_Porthole_CanopyGlass", new[] { new Vector2(0f,-.018f), new Vector2(w*.50f,-.012f), new Vector2(w*.50f,.012f), new Vector2(0f,.018f) }, 20));
                    break;
                case ShipPartShape.SensorPylon:
                    meshes.Add(BuildBevel("Part_SensorPylon_Structure", w*.48f, h, l*.58f, .025f));
                    meshes.Add(BuildBevel("Part_SensorPylon_MetalCap", w*.28f, h*.18f, l*.18f, .012f, 0f, h*.88f));
                    break;
                case ShipPartShape.MiniThruster:
                    meshes.Add(BuildNozzle("Part_MiniThruster_BareMetal", w*.42f, l));
                    meshes.Add(BuildTorus("Part_MiniThruster_MetalRing", w*.24f, .014f, -l*.8f, 16));
                    break;
                case ShipPartShape.HardpointClamp:
                    meshes.Add(BuildBevel("Part_HardpointClamp_Structure", w, h, l*.28f, .025f));
                    meshes.Add(BuildTorus("Part_HardpointClamp_BareMetal", w*.42f, .025f, -l*.4f, 16));
                    break;
                case ShipPartShape.RadiatorFin:
                    for (int i=-2;i<=2;i++) meshes.Add(BuildBevel("Part_RadiatorFin_DarkMetal_" + (i + 2), w*.12f, h*.42f, l, .015f, i*w*.28f));
                    meshes.Add(BuildBevel("Part_RadiatorFin_Structure", w, h*.16f, l*.18f, .02f));
                    break;
                case ShipPartShape.BowShield:
                    meshes.Add(BuildWedge("Part_BowShield_SecondaryArmor", w, h, l));
                    meshes.Add(BuildBevel("Part_BowShield_Accent", w*.72f, h*.12f, l*.12f, .018f, 0f, h*.48f));
                    break;
                case ShipPartShape.CommsArray:
                    meshes.Add(BuildDish("Part_CommsArray_BareMetal", w*.45f, h*.42f));
                    meshes.Add(BuildSweep("Part_CommsArray_Structure", w*.05f, h*.05f, l*.65f, .25f, false));
                    meshes.Add(BuildBevel("Part_CommsArray_MetalCap", w*.13f, h*.13f, .08f, .01f, 0f, h*.72f));
                    break;
            }
            ApplyMorph(meshes, d, spec);
        }

        private static void ApplyMorph(IList<ModuleGeometryPart> parts, Vector3 dimensions, PartTransformSpec spec)
        {
            if (parts == null || spec == null || parts.Count == 0) return;
            float taper = Mathf.Clamp(spec.taper, 0.05f, 2f);
            float front = Mathf.Clamp(spec.taperFront * taper, 0.15f, 2.5f);
            float rear = Mathf.Clamp(spec.taperRear * taper, 0.15f, 2.5f);
            float exponent = Mathf.Lerp(8f, 2f, Mathf.Clamp01(spec.roundness));
            Bounds moduleBounds = ModuleGeometryUtility.CalculateTopologyBounds(parts);
            Vector3 center = moduleBounds.center;
            Vector3 extents = moduleBounds.extents;
            float halfX = Mathf.Max(0.001f, Mathf.Max(dimensions.x * 0.5f, extents.x));
            float halfY = Mathf.Max(0.001f, Mathf.Max(dimensions.y * 0.5f, extents.y));
            float zRange = Mathf.Max(0.001f, moduleBounds.max.z - moduleBounds.min.z);
            for (int index = 0; index < parts.Count; index++)
            {
                ModuleGeometryPart source = parts[index];
                ModuleGeometryPart mapped = ModuleGeometryUtility.MapPartPositions(source, v =>
                {
                    float t = Mathf.Clamp01((moduleBounds.max.z - v.z) / zRange);
                    float longitudinal = Mathf.Lerp(front, rear, t) * (1f + spec.bulge * Mathf.Sin(Mathf.PI * t));
                    longitudinal = Mathf.Clamp(longitudinal, 0.12f, 2.8f);
                    float nx = (v.x - center.x) / halfX;
                    float ny = (v.y - center.y) / halfY;
                    float norm = Mathf.Sqrt(nx * nx + ny * ny);
                    if (norm > 1e-6f)
                    {
                        float superRadius = Mathf.Pow(Mathf.Pow(Mathf.Abs(nx), exponent) + Mathf.Pow(Mathf.Abs(ny), exponent), 1f / exponent);
                        float factor = Mathf.Clamp(norm / Mathf.Max(superRadius, 1e-6f), 0.72f, 1.42f);
                        v.x = center.x + (v.x - center.x) * factor;
                        v.y = center.y + (v.y - center.y) * factor;
                    }
                    v.x = center.x + (v.x - center.x) * longitudinal;
                    v.y = center.y + (v.y - center.y) * longitudinal;
                    float sweep = Mathf.Sin(Mathf.PI * t) * spec.curve * dimensions.z * 0.12f;
                    float lateral = Mathf.Clamp((v.x - center.x) / halfX, -1f, 1f);
                    v.x += lateral * sweep;
                    return v;
                });
                parts[index] = mapped;
                source.Dispose();
            }
        }

        private static ModuleGeometryPart RotateRevolveAxisToShipY(ModuleGeometryPart part)
        {
            ModuleGeometryPart transformed = ModuleGeometryUtility.TransformPart(part,
                Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f)));
            part.Dispose();
            return transformed;
        }

        private static ModuleGeometryPart TranslatePart(ModuleGeometryPart part, Vector3 offset)
        {
            ModuleGeometryPart transformed = ModuleGeometryUtility.TransformPart(part, Matrix4x4.Translate(offset));
            part.Dispose();
            return transformed;
        }

        private static ModuleGeometryPart BuildBevel(string name, float halfW, float halfH, float depth, float bevel, float x = 0f, float y = 0f)
        {
            float safeDepth = Mathf.Max(.025f, depth);
            Profile2D profile = ProfileLibraryEx.RoundedBox(Mathf.Max(.025f, halfW), Mathf.Max(.025f, halfH),
                Mathf.Max(.008f, Mathf.Min(halfW, halfH) * .16f), 2, "profile.part." + name);
            return CadBevelBuilder.BuildBeveledPrismPart(name, profile, safeDepth,
                Mathf.Min(bevel, Mathf.Min(halfW, halfH) * .08f),
                Mathf.Min(bevel, Mathf.Max(.004f, depth * .16f)), null,
                Matrix4x4.Translate(new Vector3(x, y, -safeDepth * .5f)));
        }

        private static ModuleGeometryPart BuildRevolve(string name, IList<Vector2> radialZ, int segments)
        {
            return CadRevolveBuilder.BuildPart(name, new List<Vector2>(radialZ), segments, 360f);
        }

        private static ModuleGeometryPart BuildTorus(string name, float radius, float tube, float zOffset, int segments)
        {
            List<Vector2> section = new List<Vector2>(16);
            for (int i = 0; i < 16; i++)
            {
                float angle = i * Mathf.PI * 2f / 16f;
                section.Add(new Vector2(Mathf.Max(.001f, radius + Mathf.Cos(angle) * tube), zOffset + Mathf.Sin(angle) * tube));
            }
            if (Profile2D.CalculateSignedArea(section) < 0f) section.Reverse();
            return CadRevolveBuilder.BuildPart(name, section, segments, 360f);
        }

        private static ModuleGeometryPart BuildCapsule(string name, float halfW, float halfH, float length, float taper)
        {
            Profile2D p0 = ProfileLibraryEx.SuperEllipse(halfW * .7f, halfH * .72f, 3.0f, 16, "profile.part.capsule");
            Profile2D p1 = ProfileLibraryEx.SuperEllipse(halfW, halfH, 3.8f, 16, "profile.part.capsule");
            Profile2D p2 = ProfileLibraryEx.SuperEllipse(halfW * .72f * taper, halfH * .68f, 2.4f, 16, "profile.part.capsule");
            return CadLoft.BuildPart(name, new[] { new CadLoftSection(-length * .5f, p0),
                new CadLoftSection(-length * .02f, p1), new CadLoftSection(length * .5f - .01f, p2) },
                new CadLoftOptions { interpolation = CadLoftInterpolation.CatmullRom, subdivisionsPerSegment = 3 });
        }

        private static ModuleGeometryPart BuildWedge(string name, float halfW, float halfH, float length)
        {
            Profile2D rear = ProfileLibraryEx.SteppedHullSection(halfW, halfH * .8f, .08f, .26f, .24f, .10f, "profile.part.wedge");
            Profile2D mid = ProfileLibraryEx.SteppedHullSection(halfW * .72f, halfH * .62f, .05f, .24f, .22f, .08f, "profile.part.wedge");
            Profile2D nose = ProfileLibraryEx.SuperEllipse(halfW * .18f, halfH * .35f, 2.4f, 20, "profile.part.wedge");
            return CadLoft.BuildPart(name, new[] { new CadLoftSection(-length * .5f, rear),
                new CadLoftSection(-length * .05f, mid), new CadLoftSection(length * .5f - .01f, nose) },
                new CadLoftOptions { interpolation = CadLoftInterpolation.CatmullRom, subdivisionsPerSegment = 3,
                    allowProfileResampling = true, resampledPointCount = 24 });
        }

        private static ModuleGeometryPart BuildSweep(string name, float halfW, float halfH, float length, float curve, bool sideBias)
        {
            Profile2D section = ProfileLibraryEx.RoundedBox(Mathf.Max(.02f, halfW), Mathf.Max(.02f, halfH),
                Mathf.Max(.006f, Mathf.Min(halfW, halfH) * .22f), 2, "profile.part.sweep." + name);
            float bend = curve * length * .28f;
            List<Vector3> path = sideBias
                ? new List<Vector3> { new Vector3(-bend, -halfH, -.01f), new Vector3(-bend * .15f, 0f, -length * .34f), new Vector3(bend * .55f, halfH * .45f, -length * .72f), new Vector3(bend, halfH, -length) }
                : new List<Vector3> { new Vector3(0f, 0f, -.01f), new Vector3(bend * .25f, halfH * .35f, -length * .34f), new Vector3(bend * .72f, halfH * .65f, -length * .72f), new Vector3(bend, halfH, -length) };
            List<CadSweepStation> stations = CadPathSweep.SampleCatmullRom(path, 3,
                t => new Vector2(Mathf.Lerp(1f, .25f, t), Mathf.Lerp(1f, .3f, t)));
            return CadPathSweep.BuildPart(name, section, stations, Vector3.up, true, true);
        }

        private static ModuleGeometryPart BuildNozzle(string name, float radius, float length, float x = 0f, float y = 0f)
        {
            List<Vector2> contour = new List<Vector2> { new Vector2(0f, 0f), new Vector2(radius * .72f, 0f),
                new Vector2(radius, -length * .12f), new Vector2(radius * .92f, -length * .72f),
                new Vector2(radius * .72f, -length), new Vector2(0f, -length) };
            return CadRevolveBuilder.BuildPart(name, contour, 20, 360f, null,
                Matrix4x4.Translate(new Vector3(x, y, 0f)));
        }

        private static ModuleGeometryPart BuildDish(string name, float radius, float depth)
        {
            List<Vector2> contour = new List<Vector2> { new Vector2(.001f, -depth), new Vector2(radius * .45f, -depth * .55f),
                new Vector2(radius, -depth * .08f), new Vector2(radius * .92f, 0f), new Vector2(radius * .25f, -depth * .25f) };
            return CadRevolveBuilder.BuildPart(name, contour, 24, 300f);
        }

        private static bool FinitePositive(float v) { return Finite(v) && v > 0f; }
        private static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
        private static bool Finite(Vector3 v) { return Finite(v.x) && Finite(v.y) && Finite(v.z); }
    }
}
