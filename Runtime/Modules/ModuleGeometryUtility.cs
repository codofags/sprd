using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Small shared utilities for CAD module geometry. Does not own module policy or sockets.</summary>
    internal static class ModuleGeometryUtility
    {
        public static Profile2D ScaleProfile(Profile2D source, float scaleX, float scaleY)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (scaleX <= 0f || scaleY <= 0f || !IsFinite(scaleX) || !IsFinite(scaleY))
                throw new ArgumentOutOfRangeException(nameof(scaleX));
            List<Vector2> points = new List<Vector2>(source.Count);
            for (int i = 0; i < source.Count; i++)
                points.Add(new Vector2(source.Points[i].x * scaleX, source.Points[i].y * scaleY));
            return Profile2D.Create(source.ProfileId, source.Kind, points);
        }

        public static Profile2D CreateProfile(string id, ProfileKind kind, IList<Vector2> points)
        {
            if (points == null) throw new ArgumentNullException(nameof(points));
            List<Vector2> copy = new List<Vector2>(points);
            if (Profile2D.CalculateSignedArea(copy) < 0f) copy.Reverse();
            return Profile2D.Create(id, kind, copy);
        }

        /// <summary>Builds a native topology-backed loft part; the Unity Mesh is created lazily by ModuleGeometryPart.</summary>
        public static ModuleGeometryPart BuildLoftPart(string partId, IList<float> positions,
            IList<Profile2D> profiles, bool closeStartCap, bool closeEndCap,
            IList<Material> materials = null, Matrix4x4? localTransform = null)
        {
            if (positions == null || profiles == null || positions.Count != profiles.Count || positions.Count < 2)
                throw new ArgumentException("Loft requires at least two matched positions and profiles.");
            List<CadLoftSection> sections = new List<CadLoftSection>(positions.Count);
            for (int i = 0; i < positions.Count; i++)
                sections.Add(new CadLoftSection(positions[i], profiles[i]));
            HalfEdgeMesh topology = CadLoft.BuildTopology(sections, new CadLoftOptions
            {
                closeEnds = true,
                closeStartCap = closeStartCap,
                closeEndCap = closeEndCap,
                subdivisionsPerSegment = 1
            });
            if (localTransform.HasValue)
                topology = UnityTopologyTransformAdapter.Transform(topology, localTransform.Value);
            return new ModuleGeometryPart(partId, topology, null, materials);
        }

        /// <summary>Builds a bevelled topology part with the same palette role as the former Mesh-name material resolver.</summary>
        public static ModuleGeometryPart BuildBeveledPrismPart(string partId, Profile2D profile,
            float depth, float bevelWidth, float bevelHeight, ShipBuildContext context,
            Matrix4x4? localTransform = null)
        {
            Material material = ShipMaterialLibrary.GetMaterialForPart(context, partId);
            return CadBevelBuilder.BuildBeveledPrismPart(partId, profile, depth, bevelWidth, bevelHeight,
                material == null ? null : new[] { material }, localTransform);
        }

        /// <summary>Builds a loft topology part with the same palette role as the former Mesh-name material resolver.</summary>
        public static ModuleGeometryPart BuildLoftPart(string partId, IList<float> positions,
            IList<Profile2D> profiles, bool closeStartCap, bool closeEndCap,
            ShipBuildContext context, Matrix4x4? localTransform = null)
        {
            Material material = ShipMaterialLibrary.GetMaterialForPart(context, partId);
            return BuildLoftPart(partId, positions, profiles, closeStartCap, closeEndCap,
                material == null ? null : new[] { material }, localTransform);
        }

        public static ModuleBuildResult CreateTopologyBuildResult(string moduleId,
            IList<ModuleGeometryPart> parts, Bounds localBounds, IList<string> diagnostics)
        {
            if (parts == null || parts.Count == 0)
                throw new ArgumentException("A topology module must return at least one geometry part.", nameof(parts));
            IList<Material> compatibilityMaterials = ShipMaterialLibrary.CreateTopologyCompatibilityAssignments(parts);
            return new ModuleBuildResult(moduleId, parts, null, compatibilityMaterials, localBounds, diagnostics);
        }

        /// <summary>Clones part wrappers with palette-resolved materials while retaining canonical topology payloads.</summary>
        public static List<ModuleGeometryPart> ResolvePartMaterials(IList<ModuleGeometryPart> source, ShipBuildContext context)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            List<ModuleGeometryPart> resolved = new List<ModuleGeometryPart>(source.Count);
            try
            {
                for (int i = 0; i < source.Count; i++)
                {
                    ModuleGeometryPart part = source[i];
                    if (part == null) throw new ArgumentException("Topology parts cannot contain null entries.", nameof(source));
                    Material material = ShipMaterialLibrary.GetMaterialForPart(context, part.PartId);
                    IList<Material> map = material == null ? (IList<Material>)new Material[0] : new[] { material };
                    resolved.Add(new ModuleGeometryPart(part.PartId, part.Topology,
                        new List<ITopologyAttributeLayer>(part.AttributeLayers), map));
                }
                return resolved;
            }
            catch
            {
                DisposeGeometryParts(resolved);
                throw;
            }
        }

        public static void DisposeGeometryParts(IList<ModuleGeometryPart> parts)
        {
            if (parts == null) return;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null) parts[i].Dispose();
        }

        /// <summary>Returns a transformed topology part while preserving its part identity and material map.</summary>
        public static ModuleGeometryPart TransformPart(ModuleGeometryPart source, Matrix4x4 transform)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            HalfEdgeMesh transformed = UnityTopologyTransformAdapter.Transform(source.Topology, transform);
            return new ModuleGeometryPart(source.PartId, transformed,
                new List<ITopologyAttributeLayer>(source.AttributeLayers),
                new List<Material>(source.Materials));
        }

        public static Matrix4x4 Translation(Vector3 offset)
        {
            return Matrix4x4.TRS(offset, Quaternion.identity, Vector3.one);
        }

        public static Matrix4x4 RotationTranslation(Quaternion rotation, Vector3 position)
        {
            return Matrix4x4.TRS(position, rotation, Vector3.one);
        }

        public static IList<Material> ResolvePartMaterialMapOrEmpty(ShipBuildContext context, string partId)
        {
            return context == null ? (IList<Material>)new Material[0] : ResolvePartMaterialMap(context, partId);
        }

        /// <summary>Returns a new topology part after a non-affine vertex deformation. The source remains owned by the caller.</summary>
        public static ModuleGeometryPart MapPartPositions(ModuleGeometryPart source, Func<Vector3, Vector3> mapper)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (mapper == null) throw new ArgumentNullException(nameof(mapper));
            Dictionary<TopologyId, List<TopologyId>> faceMap;
            Dictionary<TopologyId, HashSet<TopologyId>> resultFaceVertices;
            HalfEdgeMesh mapped = HalfEdgeTopologyTransform.MapPositions(source.Topology, point =>
            {
                Vector3 input = new Vector3(point.X, point.Y, point.Z);
                Vector3 output = mapper(input);
                if (!IsFinite(output.x) || !IsFinite(output.y) || !IsFinite(output.z))
                    throw new InvalidOperationException("Part position mapper produced a non-finite coordinate.");
                return new KernelVector3(output.x, output.y, output.z);
            }, out faceMap, out resultFaceVertices);
            bool faceIdsUnchanged = AreFaceIdsUnchanged(faceMap);
            List<ITopologyAttributeLayer> remappedLayers = new List<ITopologyAttributeLayer>(source.AttributeLayers.Count);
            for (int i = 0; i < source.AttributeLayers.Count; i++)
            {
                ITopologyAttributeLayer layer = source.AttributeLayers[i];
                if (layer.Domain == TopologyAttributeDomain.Face || layer.Domain == TopologyAttributeDomain.Corner)
                {
                    ITopologyAttributeLayerFaceRemappable remappable = layer as ITopologyAttributeLayerFaceRemappable;
                    if (remappable == null)
                    {
                        if (!faceIdsUnchanged)
                            throw new InvalidOperationException("Face/corner attribute layer '" + layer.Name + "' cannot remap keys after topology faces are split.");
                        remappedLayers.Add(layer);
                    }
                    else
                    {
                        remappedLayers.Add(remappable.RemapFaces(faceMap, resultFaceVertices));
                    }
                }
                else
                {
                    // Non-face domains use stable vertex/edge/half-edge IDs and remain valid after triangulation.
                    remappedLayers.Add(layer);
                }
            }
            return new ModuleGeometryPart(source.PartId, mapped, remappedLayers,
                new List<Material>(source.Materials));
        }

        private static bool AreFaceIdsUnchanged(IDictionary<TopologyId, List<TopologyId>> faceMap)
        {
            foreach (KeyValuePair<TopologyId, List<TopologyId>> pair in faceMap)
                if (pair.Value == null || pair.Value.Count != 1 || pair.Value[0] != pair.Key)
                    return false;
            return true;
        }

        /// <summary>Calculates module-local bounds directly from canonical topology vertices.</summary>
        public static Bounds CalculateTopologyBounds(IList<ModuleGeometryPart> parts)
        {
            if (parts == null || parts.Count == 0)
                throw new ArgumentException("At least one topology part is required to calculate bounds.", nameof(parts));
            bool hasVertex = false;
            Bounds bounds = new Bounds();
            for (int partIndex = 0; partIndex < parts.Count; partIndex++)
            {
                ModuleGeometryPart part = parts[partIndex];
                if (part == null) throw new ArgumentException("Topology part collection contains null.", nameof(parts));
                HalfEdgeMesh topology = part.Topology;
                for (int vertexIndex = 0; vertexIndex < topology.VertexCount; vertexIndex++)
                {
                    KernelVector3 value = topology.GetVertex(vertexIndex).Position;
                    Vector3 point = new Vector3(value.X, value.Y, value.Z);
                    if (!IsFinite(point.x) || !IsFinite(point.y) || !IsFinite(point.z))
                        throw new InvalidOperationException("Part '" + part.PartId + "' contains a non-finite vertex.");
                    if (!hasVertex) { bounds = new Bounds(point, Vector3.zero); hasVertex = true; }
                    else bounds.Encapsulate(point);
                }
            }
            if (!hasVertex) throw new InvalidOperationException("Topology parts contain no vertices.");
            return bounds;
        }

        public static IList<Material> ResolvePartMaterialMap(ShipBuildContext context, string partId)
        {
            Material material = ShipMaterialLibrary.GetMaterialForPart(context, partId);
            return material == null ? new Material[0] : new[] { material };
        }

        public static Bounds BoundsFromDimensions(float width, float height, float depth, Vector3 center)
        {
            if (!IsFinite(width) || !IsFinite(height) || !IsFinite(depth) ||
                width <= 0f || height <= 0f || depth <= 0f)
                throw new ArgumentOutOfRangeException(nameof(width), "Module bounds dimensions must be finite and positive.");
            return new Bounds(center, new Vector3(width, height, depth));
        }

        internal static void DestroyMeshes(IList<Mesh> meshes)
        {
            if (meshes == null) return;
            for (int i = 0; i < meshes.Count; i++)
            {
                Mesh mesh = meshes[i];
                if (mesh == null) continue;
                if (Application.isPlaying) UnityEngine.Object.Destroy(mesh);
                else UnityEngine.Object.DestroyImmediate(mesh);
            }
        }

        public static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
