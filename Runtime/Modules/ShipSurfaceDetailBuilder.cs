using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Builds native topology CAD details for the v6 assemblies. Structural plates and fasteners
    /// are closed solids; perforated skins remain explicit open surface topology. All details are
    /// positioned from the same hull/wing dimensions as their parent modules.
    /// </summary>
    internal static class ShipSurfaceDetailBuilder
    {
        private const float MinimumPlateDepth = 0.006f;

        public static IList<ModuleGeometryPart> BuildCoreDetails(ShipParameters parameters)
        {
            return BuildCoreDetails(parameters, CoreArchitecture.LegacyKestrel, true, true,
                new ShipLayoutSeedHandles { CockpitRailT = 0.5f, SidePodRailT = 0.5f, WingRailT = 0.5f }, null);
        }

        public static IList<ModuleGeometryPart> BuildCoreDetails(ShipParameters parameters,
            CoreArchitecture architecture, bool includeWings)
        {
            return BuildCoreDetails(parameters, architecture, includeWings, true,
                new ShipLayoutSeedHandles { CockpitRailT = 0.5f, SidePodRailT = 0.5f, WingRailT = 0.5f }, null);
        }

        public static IList<ModuleGeometryPart> BuildCoreDetails(ShipParameters parameters,
            CoreArchitecture architecture, bool includeWings, ShipLayoutSeedHandles handles)
        {
            return BuildCoreDetails(parameters, architecture, includeWings, true, handles, null);
        }

        public static IList<ModuleGeometryPart> BuildCoreDetails(ShipParameters parameters,
            CoreArchitecture architecture, bool includeWings, bool includeSidePods, ShipLayoutSeedHandles handles,
            ShipBuildContext context = null)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (architecture == CoreArchitecture.OrbitalSaucer)
                return new List<ModuleGeometryPart>(); // Orbital surface parts are authored radially, not along a Z rail.
            IList<Bounds> keepOutZones = CoreKeepOutLayout.GetAll(parameters, architecture,
                includeWings, includeSidePods, handles);
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            List<ModuleGeometryPart> fasteners = new List<ModuleGeometryPart>();
            try
            {
                float halfWidth = parameters.HullWidth * 0.5f;
                float halfHeight = parameters.HullHeight * 0.5f;
                HullFormEnvelope hullEnvelope = new HullFormEnvelope(parameters, architecture);
                float length = parameters.HullLength;
                float depth = Mathf.Clamp(parameters.ArmorThickness * 0.24f, 0.009f, 0.026f);
                float bevel = Mathf.Min(halfWidth, length) * 0.012f;
                float spineThickness = Mathf.Max(0.035f, parameters.ArmorThickness * 0.72f);
                float spineHalfWidth = Mathf.Min(halfWidth * 0.17f, halfWidth * 0.73f * 0.72f);

                // Two segmented access covers follow the dorsal spine's upper envelope.
                float frontHatchZ = -length * 0.055f;
                float rearHatchZ = -length * 0.225f;
                float spineFrontTop = hullEnvelope.GetDeckY(frontHatchZ, 0f) + spineThickness;
                float spineRearTop = hullEnvelope.GetDeckY(rearHatchZ, 0f) + spineThickness;
                float frontHatchWidth = spineHalfWidth * 1.15f;
                float frontHatchLength = length * 0.105f;
                Vector3 frontHatchCenter = new Vector3(0f, spineFrontTop + depth * 0.5f - 0.001f, -length * 0.055f);
                Bounds frontHatchBounds = new Bounds(frontHatchCenter,
                    new Vector3(frontHatchWidth * 2f, depth + 0.012f, frontHatchLength * 2f));
                if (CoreKeepOutLayout.IsClear(frontHatchBounds, keepOutZones))
                {
                    parts.Add(BuildTopPlate("Core_Dorsal_ServiceHatch_Front",
                        frontHatchWidth, frontHatchLength, depth, bevel, frontHatchCenter, context));
                    AddTopFasteners(fasteners, "Core_Fastener_DorsalFront", frontHatchWidth,
                        frontHatchLength, depth, frontHatchCenter, 0.045f, context);
                }

                float rearHatchDepth = depth * 0.88f;
                float rearHatchWidth = spineHalfWidth * 1.05f;
                float rearHatchLength = length * 0.082f;
                Vector3 rearHatchCenter = new Vector3(0f, spineRearTop + depth * 0.44f - 0.001f, rearHatchZ);
                Bounds rearHatchBounds = new Bounds(rearHatchCenter,
                    new Vector3(rearHatchWidth * 2f, rearHatchDepth + 0.012f, rearHatchLength * 2f));
                if (CoreKeepOutLayout.IsClear(rearHatchBounds, keepOutZones))
                {
                    parts.Add(BuildTopPlate("Core_Dorsal_ServiceHatch_Rear",
                        rearHatchWidth, rearHatchLength, rearHatchDepth, bevel * 0.85f, rearHatchCenter, context));
                    AddTopFasteners(fasteners, "Core_Fastener_DorsalRear", rearHatchWidth,
                        rearHatchLength, rearHatchDepth, rearHatchCenter, 0.045f, context);
                }

                // Paired upper-deck armor panels, mirrored in ship space without negative scale.
                for (int side = -1; side <= 1; side += 2)
                {
                    float x = side * halfWidth * 0.39f;
                    float serviceWidth = halfWidth * 0.24f;
                    float serviceLength = length * 0.105f;
                    float serviceDepth = depth * 0.78f;
                    float serviceZ = -length * 0.315f;
                    float serviceDeckY = hullEnvelope.GetDeckY(serviceZ, x);
                    Vector3 serviceCenter = new Vector3(x, serviceDeckY + depth * 0.39f, serviceZ);
                    Bounds serviceBounds = new Bounds(serviceCenter,
                        new Vector3(serviceWidth * 2f, serviceDepth + 0.012f, serviceLength * 2f));
                    if (CoreKeepOutLayout.IsClear(serviceBounds, keepOutZones))
                    {
                        parts.Add(BuildTopPlate("Core_ArmorServicePanel_" + (side < 0 ? "Left" : "Right"),
                            serviceWidth, serviceLength, serviceDepth, bevel, serviceCenter, context));
                        AddTopFasteners(fasteners, "Core_Fastener_Service_" + (side < 0 ? "Left" : "Right"),
                            serviceWidth, serviceLength, serviceDepth, serviceCenter, 0.04f, context);
                    }

                    // Four recessed-looking dark louver blades per side. They are individual
                    // bevelled solids to retain real sidewalls and readable highlights.
                    for (int blade = 0; blade < 4; blade++)
                    {
                        float z = -length * 0.145f + blade * length * 0.028f;
                        float louverDeckY = hullEnvelope.GetDeckY(z, x);
                        Vector3 louverCenter = new Vector3(x, louverDeckY + depth * 0.17f, z);
                        float louverHalfWidth = halfWidth * 0.17f;
                        float louverHalfLength = length * 0.018f;
                        float louverDepth = depth * 0.34f;
                        Bounds louverBounds = new Bounds(louverCenter,
                            new Vector3(louverHalfWidth * 2f, louverDepth + 0.008f, louverHalfLength * 2f));
                        if (!CoreKeepOutLayout.IsClear(louverBounds, keepOutZones)) continue;
                        parts.Add(BuildTopPlate("Core_VentLouver_" + (side < 0 ? "Left" : "Right") + "_" + blade,
                            louverHalfWidth, louverHalfLength, louverDepth,
                            Mathf.Min(bevel, halfWidth * 0.012f), louverCenter, context));
                    }
                }

                if (fasteners.Count > 0)
                    parts.Add(CombineFastenerParts("Core_FastenerBank", fasteners, context));
                ModuleGeometryUtility.DisposeGeometryParts(fasteners);
                fasteners.Clear();
                return parts.AsReadOnly();
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
            finally
            {
                ModuleGeometryUtility.DisposeGeometryParts(fasteners);
            }
        }

        public static IList<ModuleGeometryPart> BuildWingDetails(WingProfile profile, WingSide side, float armorThickness, ShipBuildContext context = null)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!Enum.IsDefined(typeof(WingSide), side)) throw new ArgumentOutOfRangeException(nameof(side));
            if (!IsFinite(armorThickness) || armorThickness <= 0f)
                throw new ArgumentOutOfRangeException(nameof(armorThickness));

            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            List<ModuleGeometryPart> fasteners = new List<ModuleGeometryPart>();
            try
            {
                float depth = Mathf.Clamp(armorThickness * 0.22f, MinimumPlateDepth, 0.018f);
                float[] serviceSpans = { 0.28f, 0.68f };
                for (int i = 0; i < serviceSpans.Length; i++)
                {
                    float span = profile.Span * serviceSpans[i];
                    WingProfileStation station = profile.Sample(span);
                    float chordCenter = station.LeadingEdge + station.Chord * 0.79f;
                    float chordWidth = Mathf.Clamp(station.Chord * 0.16f, 0.055f, 0.34f);
                    float spanLength = Mathf.Clamp(profile.Span * 0.055f, 0.12f, 0.34f);
                    parts.Add(BuildWingPlate("Wing_ServicePanel_" + (i + 1) + "_" + side,
                        profile, side, span, chordCenter, chordWidth, spanLength,
                        depth, Mathf.Min(chordWidth, spanLength) * 0.10f, context));
                    AddWingFasteners(fasteners, "Wing_Fastener_Service_" + (i + 1) + "_" + side,
                        profile, side, span, chordCenter, chordWidth, spanLength, depth, context);
                }

                // Narrow vent blades sit aft of the energy pocket and follow local wing sweep.
                float ventSpan = profile.Span * 0.43f;
                WingProfileStation ventStation = profile.Sample(ventSpan);
                float bladeWidth = Mathf.Clamp(ventStation.Chord * 0.075f, 0.035f, 0.12f);
                float bladeSpan = Mathf.Clamp(profile.Span * 0.020f, 0.055f, 0.13f);
                for (int blade = 0; blade < 3; blade++)
                {
                    float span = ventSpan + (blade - 1) * bladeSpan * 1.45f;
                    WingProfileStation station = profile.Sample(span);
                    float chord = station.LeadingEdge + station.Chord * 0.86f;
                    parts.Add(BuildWingPlate("Wing_VentLouver_" + (blade + 1) + "_" + side,
                        profile, side, span, chord, bladeWidth, bladeSpan * 0.62f,
                        depth * 0.70f, Mathf.Min(bladeWidth, bladeSpan) * 0.075f, context));
                }

                if (fasteners.Count > 0)
                    parts.Add(CombineFastenerParts("Wing_FastenerBank_" + side, fasteners, context));
                ModuleGeometryUtility.DisposeGeometryParts(fasteners);
                fasteners.Clear();
                return parts.AsReadOnly();
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
            finally
            {
                ModuleGeometryUtility.DisposeGeometryParts(fasteners);
            }
        }

        /// <summary>
        /// Combines independently-authored fastener solids directly in Half-Edge space. This
        /// preserves the previous single-bank part/material role without creating intermediate
        /// Unity Mesh objects. Inputs must be generated fastener solids without sidecar layers.
        /// </summary>
        private static ModuleGeometryPart CombineFastenerParts(string partId,
            IList<ModuleGeometryPart> sourceParts, ShipBuildContext context)
        {
            if (sourceParts == null || sourceParts.Count == 0)
                throw new ArgumentException("At least one fastener part is required.", nameof(sourceParts));
            int totalVertices = 0;
            int totalFaces = 0;
            for (int i = 0; i < sourceParts.Count; i++)
            {
                ModuleGeometryPart source = sourceParts[i];
                if (source == null) throw new ArgumentException("Fastener part collection contains null.", nameof(sourceParts));
                if (source.AttributeLayers.Count != 0)
                    throw new InvalidOperationException("Fastener bank merge does not accept topology sidecars; preserve them as separate parts.");
                HalfEdgeMesh sourceTopology = source.Topology;
                for (int vertexIndex = 0; vertexIndex < sourceTopology.VertexCount; vertexIndex++)
                    if (sourceTopology.GetVertex(vertexIndex).SeamGroup != 0)
                        throw new InvalidOperationException("Fastener bank merge cannot discard vertex seam groups; preserve this part separately.");
                for (int edgeIndex = 0; edgeIndex < sourceTopology.EdgeCount; edgeIndex++)
                {
                    HalfEdgeEdgeData edge = sourceTopology.GetEdge(edgeIndex);
                    if (edge.CreaseWeight > 0f || edge.IsSharp || edge.IsSeam || edge.TagMask != 0U)
                        throw new InvalidOperationException("Fastener bank merge cannot discard edge metadata; preserve this part separately.");
                }
                if (source.Materials.Count > 1)
                    throw new InvalidOperationException("Fastener bank merge requires one common material slot per solid.");
                if (i > 0 && source.Materials.Count != sourceParts[0].Materials.Count)
                    throw new InvalidOperationException("Fastener bank solids have different material-map cardinality and cannot be merged.");
                if (i > 0 && source.Materials.Count == 1 &&
                    source.Materials[0] != sourceParts[0].Materials[0])
                    throw new InvalidOperationException("Fastener bank solids resolve to different materials and cannot be merged.");
                totalVertices += sourceTopology.VertexCount;
                totalFaces += sourceTopology.FaceCount;
            }

            List<KernelVector3> positions = new List<KernelVector3>(totalVertices);
            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>(totalFaces);
            int vertexOffset = 0;
            for (int partIndex = 0; partIndex < sourceParts.Count; partIndex++)
            {
                HalfEdgeMesh topology = sourceParts[partIndex].Topology;
                for (int vertexIndex = 0; vertexIndex < topology.VertexCount; vertexIndex++)
                    positions.Add(topology.GetVertex(vertexIndex).Position);
                for (int faceIndex = 0; faceIndex < topology.FaceCount; faceIndex++)
                {
                    HalfEdgeFaceData face = topology.GetFace(faceIndex);
                    List<int> indices = new List<int>(face.Degree);
                    int halfEdgeIndex = face.FirstHalfEdge;
                    for (int corner = 0; corner < face.Degree; corner++)
                    {
                        HalfEdgeData halfEdge = topology.GetHalfEdge(halfEdgeIndex);
                        indices.Add(vertexOffset + halfEdge.OriginVertex);
                        halfEdgeIndex = halfEdge.Next;
                    }
                    faces.Add(new HalfEdgeFaceInput(indices, face.MaterialSlot, face.PanelId,
                        face.SmoothingGroup, face.ZoneId, face.PartRoleId, face.TagMask));
                }
                vertexOffset += topology.VertexCount;
            }

            HalfEdgeMesh merged;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out merged, out report, out error))
                throw new InvalidOperationException("Native fastener bank topology failed: " + error +
                    (report == null ? string.Empty : " " + report.ToSummary()));
            report = HalfEdgeTopologyValidator.Validate(merged, true);
            if (!report.IsValid)
                throw new InvalidOperationException("Native fastener bank is not a collection of valid closed solids: " + report.ToSummary());
            return new ModuleGeometryPart(partId, merged, null,
                ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, partId));
        }

        private static void AddTopFasteners(List<ModuleGeometryPart> destination, string name, float width,
            float length, float plateDepth, Vector3 plateCenter, float radiusFactor, ShipBuildContext context)
        {
            float radius = Mathf.Clamp(Mathf.Min(width, length) * radiusFactor, 0.005f, 0.010f);
            float height = radius * 0.68f;
            float xOffset = width * 0.34f;
            float zOffset = length * 0.34f;
            float y = plateCenter.y + plateDepth * 0.5f + height * 0.5f + 0.0005f;
            AddFastener(destination, name + "_A", new Vector3(plateCenter.x - xOffset, y, plateCenter.z - zOffset), radius, height, Vector3.up, context);
            AddFastener(destination, name + "_B", new Vector3(plateCenter.x + xOffset, y, plateCenter.z - zOffset), radius, height, Vector3.up, context);
            AddFastener(destination, name + "_C", new Vector3(plateCenter.x + xOffset, y, plateCenter.z + zOffset), radius, height, Vector3.up, context);
            AddFastener(destination, name + "_D", new Vector3(plateCenter.x - xOffset, y, plateCenter.z + zOffset), radius, height, Vector3.up, context);
        }

        private static void AddWingFasteners(List<ModuleGeometryPart> destination, string name, WingProfile profile,
            WingSide side, float centerSpan, float centerChord, float chordWidth, float spanLength, float depth, ShipBuildContext context)
        {
            float radius = Mathf.Clamp(Mathf.Min(chordWidth, spanLength) * 0.055f, 0.0045f, 0.008f);
            float height = radius * 0.62f;
            float chordOffset = chordWidth * 0.31f;
            float spanOffset = spanLength * 0.31f;
            float surfaceOffset = profile.PanelLift + 0.008f + depth;
            float[,] offsets = { { -1f, -1f }, { 1f, -1f }, { 1f, 1f }, { -1f, 1f } };
            for (int i = 0; i < 4; i++)
            {
                float span = centerSpan + offsets[i, 1] * spanOffset;
                float chord = centerChord + offsets[i, 0] * chordOffset;
                Vector3 point = WingGeometryBuilder.MapSurfacePoint(profile, side, span, chord, surfaceOffset);
                Vector3 chordTangent = WingGeometryBuilder.MapSurfacePoint(profile, side, span, chord + 0.002f, surfaceOffset) -
                    WingGeometryBuilder.MapSurfacePoint(profile, side, span, chord - 0.002f, surfaceOffset);
                Vector3 spanTangent = WingGeometryBuilder.MapSurfacePoint(profile, side, span + 0.002f, chord, surfaceOffset) -
                    WingGeometryBuilder.MapSurfacePoint(profile, side, span - 0.002f, chord, surfaceOffset);
                Vector3 normal = Vector3.Cross(chordTangent, spanTangent);
                if (side == WingSide.Right) normal = -normal;
                normal = SafeNormalize(normal, Vector3.up);
                if (normal.y < 0f) normal = -normal;
                AddFastener(destination, name + "_" + i, point + normal * (height * 0.5f + 0.0005f), radius, height, normal, context);
            }
        }

        private static void AddFastener(List<ModuleGeometryPart> destination, string name, Vector3 center,
            float radius, float height, Vector3 normal, ShipBuildContext context)
        {
            Profile2D plan = ProfileLibrary.BeveledOctagon(radius, radius, radius * 0.32f);
            Quaternion rotation = Quaternion.FromToRotation(Vector3.forward, SafeNormalize(normal, Vector3.up));
            ModuleGeometryPart part = CadBevelBuilder.BuildBeveledPrismPart(name, plan, height,
                radius * 0.12f, height * 0.18f, ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, name),
                ModuleGeometryUtility.RotationTranslation(rotation, center));
            destination.Add(part);
        }

        private static Vector3 SafeNormalize(Vector3 value, Vector3 fallback)
        {
            double lengthSquared = (double)value.x * value.x + (double)value.y * value.y + (double)value.z * value.z;
            if (double.IsNaN(lengthSquared) || double.IsInfinity(lengthSquared) || lengthSquared <= 1e-24d)
                return fallback;
            double inverseLength = 1d / Math.Sqrt(lengthSquared);
            return new Vector3((float)(value.x * inverseLength), (float)(value.y * inverseLength), (float)(value.z * inverseLength));
        }


        private static ModuleGeometryPart BuildTopPlate(string name, float width, float length, float depth,
            float bevel, Vector3 center, ShipBuildContext context)
        {
            width = Mathf.Max(0.045f, width);
            length = Mathf.Max(0.045f, length);
            depth = Mathf.Max(MinimumPlateDepth, depth);
            float halfMin = Mathf.Min(width, length) * 0.5f;
            float bevelWidth = Mathf.Clamp(bevel, halfMin * 0.025f, halfMin * 0.16f);
            Profile2D plan = ProfileLibrary.BeveledOctagon(width * 0.5f, length * 0.5f,
                Mathf.Min(width, length) * 0.16f);
            Matrix4x4 transform = Matrix4x4.TRS(center, Quaternion.Euler(-90f, 0f, 0f), Vector3.one);
            return CadBevelBuilder.BuildBeveledPrismPart(name, plan, depth, bevelWidth,
                depth * 0.20f, ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, name), transform);
        }

        private static ModuleGeometryPart BuildWingPlate(string name, WingProfile profile, WingSide side,
            float centerSpan, float centerChord, float chordWidth, float spanLength,
            float depth, float bevel, ShipBuildContext context)
        {
            chordWidth = Mathf.Max(0.035f, chordWidth);
            spanLength = Mathf.Max(0.035f, spanLength);
            depth = Mathf.Max(MinimumPlateDepth, depth);
            float halfMin = Mathf.Min(chordWidth, spanLength) * 0.5f;
            Profile2D plan = ProfileLibrary.BeveledOctagon(chordWidth * 0.5f, spanLength * 0.5f,
                Mathf.Min(chordWidth, spanLength) * 0.15f);
            ModuleGeometryPart source = CadBevelBuilder.BuildBeveledPrismPart(name, plan, depth,
                Mathf.Clamp(bevel, halfMin * 0.025f, halfMin * 0.14f), depth * 0.18f,
                ModuleGeometryUtility.ResolvePartMaterialMapOrEmpty(context, name));
            try
            {
                ModuleGeometryPart mapped = ModuleGeometryUtility.MapPartPositions(source, p =>
                    WingGeometryBuilder.MapSurfacePoint(profile, side, centerSpan + p.y, centerChord + p.x,
                        profile.PanelLift + 0.008f + depth * 0.5f + p.z));
                source.Dispose();
                return mapped;
            }
            catch { source.Dispose(); throw; }
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
