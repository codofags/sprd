using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SporeShipCreator
{
    public enum HullCapMode { Flat = 0, Pointed = 1, Inset = 2 }
    public enum SweepQuality { Preview = 0, Final = 1 }

    /// <summary>Immutable document payload for one parametric hull part. It contains parameters only, never mesh vertices.</summary>
    public sealed class HullPartDocument
    {
        public string Id { get; }
        public CatmullRomSpline Spine { get; }
        public SectionProfileTrack ProfileKeys { get; }
        public Float2Curve ScaleCurve { get; }
        public ScalarCurve TwistCurve { get; }
        public float3 InitialUp { get; }
        public HullCapMode StartCap { get; }
        public HullCapMode EndCap { get; }
        public float StartInset { get; }
        public float EndInset { get; }
        public float StartCapDepth { get; }
        public float EndCapDepth { get; }
        public int PreviewRings { get; }
        public int FinalRings { get; }
        public float MaxSegmentLength { get; }
        public float ChordError { get; }
        public int MaterialSlot { get; }
        public ulong InputHash { get; }

        public HullPartDocument(string id, CatmullRomSpline spine, SectionProfileTrack profileKeys,
            Float2Curve scaleCurve, ScalarCurve twistCurve, float3 initialUp,
            HullCapMode startCap = HullCapMode.Flat, HullCapMode endCap = HullCapMode.Flat,
            float startInset = 0.15f, float endInset = 0.15f,
            int previewRings = 24, int finalRings = 64,
            float maxSegmentLength = 0.5f, float chordError = 0.01f, int materialSlot = 0,
            float startCapDepth = 0.1f, float endCapDepth = 0.1f)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Hull part ID is required.", nameof(id));
            if (spine == null) throw new ArgumentNullException(nameof(spine));
            if (profileKeys == null) throw new ArgumentNullException(nameof(profileKeys));
            if (scaleCurve == null) throw new ArgumentNullException(nameof(scaleCurve));
            if (!SweepMath.IsFinite(initialUp) || math.lengthsq(initialUp) <= 1e-12f) throw new ArgumentException("Initial up must be finite and non-zero.", nameof(initialUp));
            if (!Enum.IsDefined(typeof(HullCapMode), startCap) || !Enum.IsDefined(typeof(HullCapMode), endCap)) throw new ArgumentOutOfRangeException(nameof(startCap));
            if (!SweepMath.IsFinite(startInset) || !SweepMath.IsFinite(endInset) || startInset < 0f || startInset >= 0.95f || endInset < 0f || endInset >= 0.95f) throw new ArgumentOutOfRangeException(nameof(startInset));
            if (previewRings < 2 || previewRings > 32 || finalRings < 2 || finalRings > 256 || finalRings < previewRings) throw new ArgumentOutOfRangeException(nameof(finalRings));
            if (!SweepMath.IsFinite(maxSegmentLength) || maxSegmentLength <= 0f || !SweepMath.IsFinite(chordError) || chordError <= 0f) throw new ArgumentOutOfRangeException(nameof(maxSegmentLength));
            if (materialSlot < 0) throw new ArgumentOutOfRangeException(nameof(materialSlot));
            if (!SweepMath.IsFinite(startCapDepth) || !SweepMath.IsFinite(endCapDepth) || startCapDepth < 0f || endCapDepth < 0f)
                throw new ArgumentOutOfRangeException(nameof(startCapDepth));
            if ((startCap == HullCapMode.Inset && startInset <= 1e-6f && startCapDepth <= 1e-6f) ||
                (endCap == HullCapMode.Inset && endInset <= 1e-6f && endCapDepth <= 1e-6f))
                throw new ArgumentException("Inset caps require a positive inset amount or a positive recess depth.");
            if ((startCap == HullCapMode.Pointed && startCapDepth <= 1e-6f) ||
                (endCap == HullCapMode.Pointed && endCapDepth <= 1e-6f))
                throw new ArgumentException("Pointed caps require a positive tip depth.");
            SectionProfileKey[] profileTrackKeys = profileKeys.CopyKeys();
            for (int k = 0; k < profileTrackKeys.Length; k++)
                for (int c = 0; c < profileTrackKeys[k].Profile.Count; c++)
                    if (profileTrackKeys[k].Profile.GetCorner(c).ZoneId < 0)
                        throw new ArgumentException("Profile zone IDs must be non-negative.", nameof(profileKeys));
            for (int k = 1; k < profileTrackKeys.Length; k++)
                for (int c = 0; c < profileTrackKeys[0].Profile.Count; c++)
                {
                    ProfileCorner firstCorner = profileTrackKeys[0].Profile.GetCorner(c);
                    ProfileCorner currentCorner = profileTrackKeys[k].Profile.GetCorner(c);
                    bool firstHasBevel = firstCorner.Bevel > 1e-6f;
                    bool currentHasBevel = currentCorner.Bevel > 1e-6f;
                    if (firstHasBevel && !firstCorner.Hard || currentHasBevel && !currentCorner.Hard)
                        throw new ArgumentException("Beveled profile corners must be marked hard.", nameof(profileKeys));
                    if (firstHasBevel != currentHasBevel)
                        throw new ArgumentException("Bevel presence must be consistent for each profile corner across all ProfileKeys.", nameof(profileKeys));
                }
            Id = id.Trim(); Spine = spine; ProfileKeys = profileKeys; ScaleCurve = scaleCurve; TwistCurve = twistCurve;
            InitialUp = math.normalize(initialUp); StartCap = startCap; EndCap = endCap; StartInset = startInset; EndInset = endInset;
            StartCapDepth = startCapDepth; EndCapDepth = endCapDepth;
            PreviewRings = previewRings; FinalRings = finalRings; MaxSegmentLength = maxSegmentLength; ChordError = chordError; MaterialSlot = materialSlot;
            ulong h = StableHash64.Add(StableHash64.Add(StableHash64.Begin, "hull-part-document.v1"), Id);
            h = StableHash64.Add(h, spine.ComputeStableHash()); h = StableHash64.Add(h, profileKeys.ComputeStableHash());
            h = StableHash64.Add(h, scaleCurve.ComputeStableHash()); h = StableHash64.Add(h, twistCurve == null ? 0UL : twistCurve.ComputeStableHash());
            h = StableHash64.Add(h, InitialUp); h = StableHash64.Add(h, (int)startCap); h = StableHash64.Add(h, (int)endCap);
            h = StableHash64.Add(h, startInset); h = StableHash64.Add(h, endInset);
            h = StableHash64.Add(h, startCapDepth); h = StableHash64.Add(h, endCapDepth); h = StableHash64.Add(h, previewRings);
            h = StableHash64.Add(h, finalRings); h = StableHash64.Add(h, maxSegmentLength); h = StableHash64.Add(h, chordError); h = StableHash64.Add(h, materialSlot);
            InputHash = h;
        }
    }

    public sealed class ParametricSweepOptions
    {
        public SweepQuality Quality = SweepQuality.Final;
        public int ArcSamplesPerSegment = 48;
        public bool UseAdaptiveSampling = true;
    }

    public readonly struct SweepFaceMetadata
    {
        public readonly string HullPartId;
        public readonly TopologyId FaceId;
        public readonly int RingIndex;
        public readonly int ProfileEdgeIndex;
        public readonly float TMin, TMax, UMin, UMax, VMin, VMax;
        public readonly int ZoneId;
        public readonly string SideTag;
        public readonly int SmoothingGroup;
        public readonly bool IsCap;
        public SweepFaceMetadata(string hullPartId, TopologyId faceId, int ringIndex, int profileEdgeIndex, float tMin, float tMax,
            float uMin, float uMax, float vMin, float vMax, int zoneId, string sideTag, int smoothingGroup, bool isCap)
        { HullPartId = hullPartId; FaceId = faceId; RingIndex = ringIndex; ProfileEdgeIndex = profileEdgeIndex; TMin = tMin; TMax = tMax; UMin = uMin; UMax = uMax; VMin = vMin; VMax = vMax; ZoneId = zoneId; SideTag = sideTag; SmoothingGroup = smoothingGroup; IsCap = isCap; }
    }

    public sealed class ParametricSweepResult
    {
        public HalfEdgeMesh Topology { get; }
        public IReadOnlyList<float2> ParametricCoordinates { get; }
        public IReadOnlyList<TopologyId> ParametricVertexIds { get; }
        private readonly float2[][] faceCornerParametricCoordinates;
        public IReadOnlyList<float2[]> FaceCornerParametricCoordinates
        {
            get
            {
                float2[][] copy = new float2[faceCornerParametricCoordinates.Length][];
                for (int i = 0; i < copy.Length; i++) copy[i] = (float2[])faceCornerParametricCoordinates[i].Clone();
                return Array.AsReadOnly(copy);
            }
        }
        public IReadOnlyList<SweepFaceMetadata> FaceMetadata { get; }
        public ulong InputHash { get; }
        public int RingCount { get; }
        internal ParametricSweepResult(HalfEdgeMesh topology, float2[] uv, SweepFaceMetadata[] metadata, ulong hash, int rings)
        {
            Topology = topology; ParametricCoordinates = Array.AsReadOnly(uv);
            TopologyId[] vertexIds = new TopologyId[topology.VertexCount];
            for (int i = 0; i < vertexIds.Length; i++) vertexIds[i] = topology.GetVertex(i).Id;
            ParametricVertexIds = Array.AsReadOnly(vertexIds);
            float2[][] faceCornerUv = new float2[topology.FaceCount][];
            for (int f = 0; f < topology.FaceCount; f++)
            {
                int[] loop = topology.GetFaceVertexIndices(f);
                faceCornerUv[f] = new float2[loop.Length];
                bool unwrapSeam = metadata[f].ProfileEdgeIndex >= 0 && metadata[f].VMax >= 0.999999f;
                for (int c = 0; c < loop.Length; c++)
                {
                    float2 value = uv[loop[c]];
                    if (unwrapSeam && value.y <= 1e-6f) value.y = 1f;
                    faceCornerUv[f][c] = value;
                }
            }
            faceCornerParametricCoordinates = faceCornerUv;
            FaceMetadata = Array.AsReadOnly(metadata); InputHash = hash; RingCount = rings;
        }
    }

    public readonly struct HullSurfaceFrame
    {
        public readonly float3 Position, Tangent, Normal, Binormal;
        public readonly float2 Radius;
        public readonly float T, Angle;
        public HullSurfaceFrame(float3 position, float3 tangent, float3 normal, float3 binormal, float2 radius, float t, float angle)
        { Position = position; Tangent = tangent; Normal = normal; Binormal = binormal; Radius = radius; T = t; Angle = angle; }
    }
    internal static class SweepMath
    {
        public static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        public static bool IsFinite(float2 value) => IsFinite(value.x) && IsFinite(value.y);
        public static bool IsFinite(float3 value) => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        public static float3 NormalizeSafe(float3 value, float3 fallback)
        {
            float lengthSq = math.lengthsq(value);
            if (!IsFinite(lengthSq) || lengthSq <= 1e-20f) return fallback;
            return value * math.rsqrt(lengthSq);
        }
    }

}
