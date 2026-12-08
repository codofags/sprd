using System;
using System.Collections.Generic;
using Unity.Mathematics;

namespace SporeShipCreator
{
    /// <summary>Document-driven polygonal hull sweep. Output authoring data is HalfEdgeMesh, never Unity Mesh.</summary>
    public static class ParametricHullSweep
    {
        private readonly struct ProfileVertex
        {
            public readonly float2 P; public readonly int Zone; public readonly bool Hard; public readonly int Source;
            public ProfileVertex(float2 p, int zone, bool hard, int source) { P = p; Zone = zone; Hard = hard; Source = source; }
        }

        public static ParametricSweepResult Build(HullPartDocument document, ParametricSweepOptions options = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            options = options ?? new ParametricSweepOptions();
            if (!Enum.IsDefined(typeof(SweepQuality), options.Quality)) throw new ArgumentOutOfRangeException(nameof(options.Quality));
            if (options.ArcSamplesPerSegment < 4 || options.ArcSamplesPerSegment > 4096) throw new ArgumentOutOfRangeException(nameof(options.ArcSamplesPerSegment));
            int requested = options.Quality == SweepQuality.Preview ? document.PreviewRings : document.FinalRings;
            SplineArcLengthTable arc = document.Spine.BuildArcLengthTable(options.ArcSamplesPerSegment);
            List<float> stations = BuildStations(document, arc, requested, options);
            if (stations.Count < 2) throw new InvalidOperationException("Sweep sampling produced fewer than two stations.");

            ProfileVertex[][] profiles = new ProfileVertex[stations.Count][];
            float[] perimeters = new float[stations.Count];
            for (int r = 0; r < stations.Count; r++)
            {
                profiles[r] = EvaluateExpandedProfile(document.ProfileKeys, arc.ParameterAtNormalizedDistance(stations[r]));
                if (r > 0 && profiles[r].Length != profiles[0].Length) throw new InvalidOperationException("Bevel topology changed between profile stations.");
                perimeters[r] = Perimeter(profiles[r]);
            }
            int cornerCount = profiles[0].Length;
            if (cornerCount < 3) throw new InvalidOperationException("Expanded sweep profile has fewer than three corners.");

            RotationMinimizingFrame[] frames = BuildFramesAtStations(document, stations, options.ArcSamplesPerSegment);
            List<KernelVector3> positions = new List<KernelVector3>(stations.Count * cornerCount + cornerCount * 2);
            List<float2> uv = new List<float2>(stations.Count * cornerCount + cornerCount * 2);
            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>((stations.Count - 1) * cornerCount * 2 + cornerCount * 2);
            List<SweepFaceMetadata> metadata = new List<SweepFaceMetadata>(faces.Capacity);
            int[][] rings = new int[stations.Count][];

            for (int r = 0; r < stations.Count; r++)
            {
                rings[r] = new int[cornerCount];
                RotationMinimizingFrame frame = frames[r];
                float2 scale = document.ScaleCurve.Evaluate(frame.Parameter, CurveInterpolationMode.SmoothStep);
                float perimeter = perimeters[r];
                float cumulative = 0f;
                for (int c = 0; c < cornerCount; c++)
                {
                    ProfileVertex v = profiles[r][c];
                    float3 p = frame.Position + frame.Right * (v.P.x * scale.x) + frame.Up * (v.P.y * scale.y);
                    rings[r][c] = positions.Count;
                    positions.Add(new KernelVector3(p.x, p.y, p.z));
                    uv.Add(new float2(frame.NormalizedDistance, perimeter > 1e-8f ? cumulative / perimeter : 0f));
                    cumulative += math.distance(v.P, profiles[r][(c + 1) % cornerCount].P);
                }
            }

            for (int r = 0; r < stations.Count - 1; r++)
            {
                for (int c = 0; c < cornerCount; c++)
                {
                    int n = (c + 1) % cornerCount;
                    int a = rings[r][c], b = rings[r][n], cc = rings[r + 1][n], d = rings[r + 1][c];
                    int zone = profiles[r][c].Zone;
                    string tag = ResolveSideTag(profiles[r][c].P, profiles[r][n].P);
                    float v0 = uv[a].y, v1 = uv[b].y;
                    if (c == cornerCount - 1) v1 = 1f; // unwrap the longitudinal seam for face parameter bounds.
                    float vMin = math.min(v0, v1), vMax = math.max(v0, v1);
                    EmitSidePatch(positions, faces, metadata, document.MaterialSlot, a, b, cc, d,
                        new SweepFaceMetadata(document.Id, default(TopologyId), r, c, frames[r].Parameter, frames[r + 1].Parameter, stations[r], stations[r + 1], vMin, vMax, zone, tag, profiles[r][c].Hard ? 1 : 0, false));
                }
            }

            BuildCap(document, true, frames[0].Tangent, positions, uv, faces, metadata, rings[0], profiles[0], frames[0].Parameter, perimeters[0]);
            BuildCap(document, false, -frames[frames.Length - 1].Tangent, positions, uv, faces, metadata, rings[rings.Length - 1], profiles[profiles.Length - 1], frames[frames.Length - 1].Parameter, perimeters[perimeters.Length - 1]);

            HalfEdgeMesh topology; TopologyValidationReport report; string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out topology, out report, out error))
                throw new InvalidOperationException("Parametric hull sweep topology build failed: " + error + (report == null ? string.Empty : " " + report));
            // Persist hard profile corners and the longitudinal UV seam as edge attributes in one linear pass.
            Dictionary<long, int> edgeByVertexPair = new Dictionary<long, int>(topology.EdgeCount);
            for (int e = 0; e < topology.EdgeCount; e++)
            {
                HalfEdgeData h = topology.GetHalfEdge(topology.GetEdge(e).HalfEdgeA);
                int a = h.OriginVertex, b = topology.GetHalfEdge(h.Next).OriginVertex;
                edgeByVertexPair[MakeUndirectedIndexKey(a, b)] = e;
            }
            HalfEdgeEdgeData[] attributedEdges = topology.CopyEdges();
            bool changedEdgeAttributes = false;
            for (int r = 0; r < rings.Length - 1; r++)
                for (int c = 0; c < cornerCount; c++)
                {
                    bool hard = profiles[r][c].Hard, seam = c == 0;
                    if (!hard && !seam) continue;
                    int edgeIndex;
                    if (!edgeByVertexPair.TryGetValue(MakeUndirectedIndexKey(rings[r][c], rings[r + 1][c]), out edgeIndex))
                        throw new InvalidOperationException("Could not locate a longitudinal profile edge for hard/seam metadata.");
                    HalfEdgeEdgeData edge = attributedEdges[edgeIndex];
                    if (hard) { edge.IsSharp = true; edge.CreaseWeight = 1f; }
                    if (seam) { edge.IsSeam = true; edge.TagMask |= 0x100U; }
                    attributedEdges[edgeIndex] = edge; changedEdgeAttributes = true;
                }
            if (changedEdgeAttributes)
                topology = new HalfEdgeMesh(topology.CopyVertices(), topology.CopyHalfEdges(), attributedEdges, topology.CopyFaces(), checked(topology.Revision + 1L));
            TopologyValidationReport closedValidation = HalfEdgeTopologyValidator.Validate(topology, true);
            if (!closedValidation.IsValid) throw new InvalidOperationException("Parametric hull sweep is not a valid closed manifold: " + closedValidation.ToSummary());
            double signedVolume = ComputeSignedVolume(topology);
            KernelBounds3 hullBounds = default(KernelBounds3);
            for (int i = 0; i < topology.VertexCount; i++)
            {
                KernelVector3 p = topology.GetVertex(i).Position;
                hullBounds = hullBounds.IsValid ? hullBounds.Encapsulate(p) : new KernelBounds3(p, p);
            }
            double diagonal = hullBounds.DiagonalLength;
            double volumeTolerance = System.Math.Max(diagonal * diagonal * diagonal * 1e-12d, 1e-30d);
            if (signedVolume <= volumeTolerance) throw new InvalidOperationException("Parametric hull sweep winding is not globally outward or enclosed volume is degenerate (signed volume=" + signedVolume + ", tolerance=" + volumeTolerance + ").");
            SweepFaceMetadata[] boundMetadata = metadata.ToArray();
            if (boundMetadata.Length != topology.FaceCount) throw new InvalidOperationException("Sweep face metadata count does not match the generated topology.");
            for (int i = 0; i < boundMetadata.Length; i++)
            {
                SweepFaceMetadata m = boundMetadata[i];
                boundMetadata[i] = new SweepFaceMetadata(m.HullPartId, topology.GetFace(i).Id, m.RingIndex, m.ProfileEdgeIndex,
                    m.TMin, m.TMax, m.UMin, m.UMax, m.VMin, m.VMax, m.ZoneId, m.SideTag, m.SmoothingGroup, m.IsCap);
            }
            return new ParametricSweepResult(topology, uv.ToArray(), boundMetadata, document.InputHash, stations.Count);
        }

        public static HullSurfaceFrame EvaluateSurfaceFrame(HullPartDocument document, float t, float theta, int frameSamples = 128)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            t = CatmullRomSpline.ClampParameter(t);
            if (!SweepMath.IsFinite(theta)) throw new ArgumentOutOfRangeException(nameof(theta));
            if (frameSamples < 8 || frameSamples > 4096) throw new ArgumentOutOfRangeException(nameof(frameSamples));
            RotationMinimizingFrame[] frames = RotationMinimizingFrames.Build(document.Spine, frameSamples, document.InitialUp, null, 48);
            SplineArcLengthTable arc = document.Spine.BuildArcLengthTable(48);
            float normalizedDistance = ParameterToNormalizedDistance(t, arc.CopyParameters(), arc.CopyDistances());
            RotationMinimizingFrame frame = InterpolateFrame(frames, normalizedDistance);
            float twist = document.TwistCurve == null ? 0f : document.TwistCurve.Evaluate(t, CurveInterpolationMode.SmoothStep);
            frame = frame.WithTwist(twist);
            ProfileVertex[] profile = EvaluateExpandedProfile(document.ProfileKeys, t);
            float2 scale = document.ScaleCurve.Evaluate(t, CurveInterpolationMode.SmoothStep);
            float2 direction = new float2(math.cos(theta), math.sin(theta));
            if (!TryRayProfileIntersection(profile, direction, out float2 hit, out float2 normal))
                throw new InvalidOperationException("Surface ray does not intersect the hull profile.");
            float3 position = frame.Position + frame.Right * (hit.x * scale.x) + frame.Up * (hit.y * scale.y);
            float3 n3 = SweepMath.NormalizeSafe(frame.Right * (normal.x / scale.x) + frame.Up * (normal.y / scale.y), frame.Right);
            float3 tangent = SweepMath.NormalizeSafe(frame.Tangent, new float3(0, 0, 1));
            float3 binormal = SweepMath.NormalizeSafe(math.cross(tangent, n3), frame.Up);
            n3 = SweepMath.NormalizeSafe(math.cross(binormal, tangent), n3);
            return new HullSurfaceFrame(position, tangent, n3, binormal, scale, t, theta);
        }

        private static List<float> BuildStations(HullPartDocument d, SplineArcLengthTable arc, int requested, ParametricSweepOptions options)
        {
            SortedSet<float> values = new SortedSet<float>();
            for (int i = 0; i < requested; i++) values.Add(i / (float)(requested - 1));
            // Profile keys are authored in normalized spine parameter; convert to normalized arc distance.
            SectionProfileKey[] keys = d.ProfileKeys.CopyKeys();
            float[] parameters = arc.CopyParameters(); float[] distances = arc.CopyDistances();
            for (int k = 0; k < keys.Length; k++) values.Add(ParameterToNormalizedDistance(keys[k].T, parameters, distances));
            if (options.Quality == SweepQuality.Final && options.UseAdaptiveSampling)
            {
                List<float> baseValues = new List<float>(values);
                for (int i = 0; i < baseValues.Count - 1; i++) RefineInterval(d, arc, baseValues[i], baseValues[i + 1], 0, values);
            }
            int maximumStations = options.Quality == SweepQuality.Preview ? 32 : 256;
            if (values.Count > maximumStations) throw new InvalidOperationException("Adaptive sweep exceeded the configured " + maximumStations + " station quality limit; increase tolerance or reduce path complexity.");
            return new List<float>(values);
        }

        private static void RefineInterval(HullPartDocument d, SplineArcLengthTable arc, float a, float b, int depth, SortedSet<float> output)
        {
            if (depth >= 8) return;
            float mid = (a + b) * 0.5f;
            float ta = arc.ParameterAtNormalizedDistance(a), tb = arc.ParameterAtNormalizedDistance(b), tm = arc.ParameterAtNormalizedDistance(mid);
            float3 pa = d.Spine.Evaluate(ta), pb = d.Spine.Evaluate(tb), pm = d.Spine.Evaluate(tm);
            float chord = math.distance(pa, pb);
            float deviation = math.distance(pm, (pa + pb) * 0.5f);
            float twistA = d.TwistCurve == null ? 0f : d.TwistCurve.Evaluate(ta);
            float twistB = d.TwistCurve == null ? 0f : d.TwistCurve.Evaluate(tb);
            float2 scaleA = d.ScaleCurve.Evaluate(ta), scaleB = d.ScaleCurve.Evaluate(tb);
            float scaleDelta = math.max(math.abs(scaleB.x - scaleA.x), math.abs(scaleB.y - scaleA.y));
            SectionProfile profileA = EvaluateProfile(d.ProfileKeys, ta), profileB = EvaluateProfile(d.ProfileKeys, tb);
            float profileDelta = 0f;
            for (int i = 0; i < profileA.Count; i++) profileDelta = math.max(profileDelta, math.distance(profileA.GetCorner(i).Position, profileB.GetCorner(i).Position));
            bool split = chord > d.MaxSegmentLength || deviation > d.ChordError ||
                math.abs(twistB - twistA) > math.radians(12f) || scaleDelta > 0.08f || profileDelta > 0.08f;
            if (!split) return;
            output.Add(mid);
            RefineInterval(d, arc, a, mid, depth + 1, output);
            RefineInterval(d, arc, mid, b, depth + 1, output);
        }

        private static float ParameterToNormalizedDistance(float t, float[] parameters, float[] distances)
        {
            if (t <= 0f) return 0f; if (t >= 1f) return 1f;
            int lo = 0, hi = parameters.Length - 1;
            while (lo + 1 < hi) { int m = lo + ((hi - lo) >> 1); if (parameters[m] < t) lo = m; else hi = m; }
            float a = (t - parameters[lo]) / math.max(1e-8f, parameters[hi] - parameters[lo]);
            return math.lerp(distances[lo], distances[hi], a) / distances[distances.Length - 1];
        }

        private static RotationMinimizingFrame[] BuildFramesAtStations(HullPartDocument d, List<float> stations, int arcSamples)
        {
            int count = math.max(128, stations.Count * 2);
            RotationMinimizingFrame[] dense = RotationMinimizingFrames.Build(d.Spine, count, d.InitialUp, null, arcSamples);
            RotationMinimizingFrame[] result = new RotationMinimizingFrame[stations.Count];
            for (int i = 0; i < result.Length; i++)
            {
                RotationMinimizingFrame f = InterpolateFrame(dense, stations[i]);
                float twist = d.TwistCurve == null ? 0f : d.TwistCurve.Evaluate(f.Parameter, CurveInterpolationMode.SmoothStep);
                result[i] = f.WithTwist(twist);
            }
            return result;
        }

        private static RotationMinimizingFrame InterpolateFrame(RotationMinimizingFrame[] frames, float normalizedDistance)
        {
            float x = math.clamp(normalizedDistance, 0f, 1f) * (frames.Length - 1);
            int i = math.min((int)math.floor(x), frames.Length - 2); float a = x - i;
            RotationMinimizingFrame p = frames[i], q = frames[i + 1];
            float3 tangent = SweepMath.NormalizeSafe(math.lerp(p.Tangent, q.Tangent, a), p.Tangent);
            float3 right = math.lerp(p.Right, q.Right, a); right = SweepMath.NormalizeSafe(right - tangent * math.dot(right, tangent), p.Right);
            float3 up = SweepMath.NormalizeSafe(math.cross(tangent, right), p.Up);
            right = SweepMath.NormalizeSafe(math.cross(up, tangent), right);
            return new RotationMinimizingFrame(math.lerp(p.Position, q.Position, a), tangent, right, up,
                math.lerp(p.Parameter, q.Parameter, a), math.lerp(p.Distance, q.Distance, a), normalizedDistance);
        }

        private static SectionProfile EvaluateProfile(SectionProfileTrack track, float t)
        {
            SectionProfileKey[] keys = track.CopyKeys();
            if (t <= keys[0].T) return keys[0].Profile;
            if (t >= keys[keys.Length - 1].T) return keys[keys.Length - 1].Profile;
            int hi = 1; while (hi < keys.Length && keys[hi].T < t) hi++;
            SectionProfileKey a = keys[hi - 1], b = keys[hi]; float u = (t - a.T) / (b.T - a.T); u = u * u * (3f - 2f * u);
            ProfileCorner[] corners = new ProfileCorner[track.CornerCount];
            for (int i = 0; i < corners.Length; i++)
            {
                ProfileCorner ca = a.Profile.GetCorner(i), cb = b.Profile.GetCorner(i);
                corners[i] = new ProfileCorner(math.lerp(ca.Position, cb.Position, u), math.lerp(ca.Bevel, cb.Bevel, u), ca.Hard, ca.ZoneId);
            }
            return new SectionProfile("sweep.sample", corners);
        }

        private static ProfileVertex[] EvaluateExpandedProfile(SectionProfileTrack track, float t)
        {
            SectionProfile profile = EvaluateProfile(track, t); int count = 0;
            for (int i = 0; i < profile.Count; i++) count += profile.GetCorner(i).Bevel > 1e-6f ? 2 : 1;
            ProfileVertex[] result = new ProfileVertex[count]; int write = 0;
            for (int i = 0; i < profile.Count; i++)
            {
                ProfileCorner c = profile.GetCorner(i); ProfileCorner prev = profile.GetCorner((i - 1 + profile.Count) % profile.Count); ProfileCorner next = profile.GetCorner((i + 1) % profile.Count);
                if (c.Bevel <= 1e-6f) { result[write++] = new ProfileVertex(c.Position, c.ZoneId, c.Hard, i); continue; }
                float2 inDir = math.normalizesafe(c.Position - prev.Position), outDir = math.normalizesafe(next.Position - c.Position);
                float bevel = math.min(c.Bevel, 0.49f * math.min(math.distance(c.Position, prev.Position), math.distance(next.Position, c.Position)));
                result[write++] = new ProfileVertex(c.Position - inDir * bevel, c.ZoneId, true, i);
                result[write++] = new ProfileVertex(c.Position + outDir * bevel, c.ZoneId, true, i);
            }
            if (profile.IsCounterClockwise == false) Array.Reverse(result);
            return result;
        }

        private static float Perimeter(ProfileVertex[] profile)
        { float sum = 0f; for (int i = 0; i < profile.Length; i++) sum += math.distance(profile[i].P, profile[(i + 1) % profile.Length].P); return sum; }

        private static string ResolveSideTag(float2 a, float2 b)
        {
            float2 edge = b - a; float2 outward = math.normalizesafe(new float2(edge.y, -edge.x));
            if (math.abs(outward.y) > math.abs(outward.x)) return outward.y >= 0f ? "top" : "bottom";
            return outward.x >= 0f ? "starboard" : "port";
        }

        private static void EmitSidePatch(List<KernelVector3> p, List<HalfEdgeFaceInput> faces, List<SweepFaceMetadata> meta,
            int materialSlot, int a, int b, int c, int d, SweepFaceMetadata m)
        {
            // Side patches on curved spines may be non-planar. Author two deterministic triangles;
            // the half-edge validator remains strict and never receives a warped n-gon.
            faces.Add(new HalfEdgeFaceInput(new[] { a, b, c }, materialSlot, 0, m.SmoothingGroup, m.ZoneId, 0, TagFor(m.SideTag)));
            meta.Add(m);
            faces.Add(new HalfEdgeFaceInput(new[] { a, c, d }, materialSlot, 0, m.SmoothingGroup, m.ZoneId, 0, TagFor(m.SideTag)));
            meta.Add(m);
        }

        private static uint TagFor(string tag)
        { switch (tag) { case "top": return 1U; case "bottom": return 2U; case "port": return 4U; case "starboard": return 8U; case "cap_start": return 16U; case "cap_end": return 32U; default: return 0U; } }

        private static void BuildCap(HullPartDocument d, bool start, float3 inwardDirection,
            List<KernelVector3> positions, List<float2> uv, List<HalfEdgeFaceInput> faces, List<SweepFaceMetadata> meta, int[] ring, ProfileVertex[] profile, float t, float perimeter)
        {
            HullCapMode mode = start ? d.StartCap : d.EndCap;
            if (mode == HullCapMode.Pointed)
            {
                KernelVector3 center = KernelVector3.Zero;
                for (int i = 0; i < ring.Length; i++) center += positions[ring[i]];
                center = center / ring.Length;
                float tipDepth = start ? d.StartCapDepth : d.EndCapDepth;
                KernelVector3 tipOffset = new KernelVector3(-inwardDirection.x * tipDepth, -inwardDirection.y * tipDepth, -inwardDirection.z * tipDepth);
                int tip = positions.Count; positions.Add(center + tipOffset); uv.Add(new float2(start ? 0f : 1f, 0.5f));
                for (int i = 0; i < ring.Length; i++)
                {
                    int n = (i + 1) % ring.Length;
                    int[] tri = start ? new[] { tip, ring[n], ring[i] } : new[] { ring[i], ring[n], tip };
                    faces.Add(new HalfEdgeFaceInput(tri, d.MaterialSlot, 0, 1, profile[i].Zone, 0, TagFor(start ? "cap_start" : "cap_end")));
                    meta.Add(new SweepFaceMetadata(d.Id, default(TopologyId), start ? 0 : -1, i, t, t, start ? 0f : 1f, start ? 0f : 1f, 0f, 1f, profile[i].Zone, start ? "cap_start" : "cap_end", 1, true));
                }
                return;
            }
            if (mode == HullCapMode.Inset)
            {
                float inset = start ? d.StartInset : d.EndInset; int[] inner = new int[ring.Length];
                KernelVector3 center = KernelVector3.Zero; for (int i = 0; i < ring.Length; i++) center += positions[ring[i]]; center = center / ring.Length;
                float depth = start ? d.StartCapDepth : d.EndCapDepth;
                KernelVector3 depthOffset = new KernelVector3(inwardDirection.x * depth, inwardDirection.y * depth, inwardDirection.z * depth);
                for (int i = 0; i < ring.Length; i++)
                {
                    KernelVector3 q = center + (positions[ring[i]] - center) * (1f - inset) + depthOffset;
                    inner[i] = positions.Count; positions.Add(q); uv.Add(new float2(start ? 0f : 1f, perimeter > 1e-8f ? i / (float)ring.Length : 0f));
                }
                for (int i = 0; i < ring.Length; i++)
                {
                    int n = (i + 1) % ring.Length;
                    int[] quad = start ? new[] { ring[n], ring[i], inner[i], inner[n] } : new[] { ring[i], ring[n], inner[n], inner[i] };
                    // End-cap annuli are coplanar; preserve the quad polygon.
                    faces.Add(new HalfEdgeFaceInput(quad, d.MaterialSlot, 0, 1, profile[i].Zone, 0, TagFor(start ? "cap_start" : "cap_end")));
                    meta.Add(new SweepFaceMetadata(d.Id, default(TopologyId), start ? 0 : -1, i, t, t, start ? 0f : 1f, start ? 0f : 1f, 0f, 1f, profile[i].Zone, start ? "cap_start" : "cap_end", 1, true));
                }
                int[] cap = new int[inner.Length]; for (int i = 0; i < cap.Length; i++) cap[i] = start ? inner[inner.Length - 1 - i] : inner[i];
                faces.Add(new HalfEdgeFaceInput(cap, d.MaterialSlot, 0, 1, 0, 0, TagFor(start ? "cap_start" : "cap_end")));
                meta.Add(new SweepFaceMetadata(d.Id, default(TopologyId), start ? 0 : -1, -1, t, t, start ? 0f : 1f, start ? 0f : 1f, 0f, 1f, 0, start ? "cap_start" : "cap_end", 1, true));
                return;
            }
            int[] flat = new int[ring.Length]; for (int i = 0; i < ring.Length; i++) flat[i] = start ? ring[ring.Length - 1 - i] : ring[i];
            faces.Add(new HalfEdgeFaceInput(flat, d.MaterialSlot, 0, 1, 0, 0, TagFor(start ? "cap_start" : "cap_end")));
            meta.Add(new SweepFaceMetadata(d.Id, default(TopologyId), start ? 0 : -1, -1, t, t, start ? 0f : 1f, start ? 0f : 1f, 0f, 1f, 0, start ? "cap_start" : "cap_end", 1, true));
        }

        private static double ComputeSignedVolume(HalfEdgeMesh mesh)
        {
            double rx = 0d, ry = 0d, rz = 0d;
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                KernelVector3 p = mesh.GetVertex(i).Position;
                rx += p.X; ry += p.Y; rz += p.Z;
            }
            rx /= mesh.VertexCount; ry /= mesh.VertexCount; rz /= mesh.VertexCount;
            double volume6 = 0d;
            for (int f = 0; f < mesh.FaceCount; f++)
            {
                int[] loop = mesh.GetFaceVertexIndices(f);
                KernelVector3 a0 = mesh.GetVertex(loop[0]).Position;
                double ax = a0.X - rx, ay = a0.Y - ry, az = a0.Z - rz;
                for (int c = 1; c < loop.Length - 1; c++)
                {
                    KernelVector3 pb = mesh.GetVertex(loop[c]).Position, pc = mesh.GetVertex(loop[c + 1]).Position;
                    double bx = pb.X - rx, by = pb.Y - ry, bz = pb.Z - rz;
                    double cx = pc.X - rx, cy = pc.Y - ry, cz = pc.Z - rz;
                    volume6 += ax * (by * cz - bz * cy) + ay * (bz * cx - bx * cz) + az * (bx * cy - by * cx);
                }
            }
            return volume6 / 6d;
        }

        private static long MakeUndirectedIndexKey(int a, int b)
        {
            uint low = (uint)math.min(a, b), high = (uint)math.max(a, b);
            return ((long)low << 32) | high;
        }

        private static bool TryRayProfileIntersection(ProfileVertex[] profile, float2 direction, out float2 hit, out float2 normal)
        {
            hit = default(float2); normal = default(float2); float best = float.PositiveInfinity;
            float2 origin = PolygonCentroid(profile);
            for (int i = 0; i < profile.Length; i++)
            {
                float2 a = profile[i].P - origin, b = profile[(i + 1) % profile.Length].P - origin, edge = b - a;
                float denom = direction.x * edge.y - direction.y * edge.x;
                if (math.abs(denom) <= 1e-8f) continue;
                float rayT = (a.x * edge.y - a.y * edge.x) / denom;
                float edgeT = (a.x * direction.y - a.y * direction.x) / denom;
                if (rayT >= 0f && edgeT >= -1e-6f && edgeT <= 1f + 1e-6f && rayT < best)
                {
                    best = rayT; hit = origin + direction * rayT;
                    normal = math.normalizesafe(new float2(edge.y, -edge.x));
                }
            }
            return SweepMath.IsFinite(best);
        }

        private static float2 PolygonCentroid(ProfileVertex[] profile)
        {
            double twiceArea = 0d, cx = 0d, cy = 0d;
            for (int i = 0; i < profile.Length; i++)
            {
                float2 a = profile[i].P, b = profile[(i + 1) % profile.Length].P;
                double cross = (double)a.x * b.y - (double)b.x * a.y;
                twiceArea += cross; cx += (a.x + b.x) * cross; cy += (a.y + b.y) * cross;
            }
            if (Math.Abs(twiceArea) <= 1e-12d) throw new InvalidOperationException("Expanded profile has a degenerate area and no stable centroid.");
            double denominator = 3d * twiceArea;
            return new float2((float)(cx / denominator), (float)(cy / denominator));
        }

    }
}
