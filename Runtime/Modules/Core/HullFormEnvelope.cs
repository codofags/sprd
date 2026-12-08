using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Position and outward normal evaluated on the canonical Core surface.</summary>
    public struct HullFormSurfaceSample
    {
        public readonly Vector3 Position;
        public readonly Vector3 Normal;
        public readonly float NormalizedZ;
        public readonly float Theta;

        public HullFormSurfaceSample(Vector3 position, Vector3 normal, float normalizedZ, float theta)
        {
            Position = position;
            Normal = normal;
            NormalizedZ = normalizedZ;
            Theta = theta;
        }
    }

    /// <summary>Interpolated cross-section of the exact Core CAD loft envelope.</summary>
    public sealed class HullFormSectionSample
    {
        public float Z { get; private set; }
        public float HalfWidth { get; private set; }
        public float HalfHeight { get; private set; }
        public float CenterY { get; private set; }
        public float Squareness { get; private set; }
        public Profile2D Profile { get; private set; }

        internal HullFormSectionSample(float z, Profile2D profile, float squareness)
        {
            Z = z;
            Profile = profile ?? throw new ArgumentNullException(nameof(profile));
            Squareness = squareness;
            float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
            float maxX = 0f;
            for (int i = 0; i < profile.Count; i++)
            {
                Vector2 p = profile.Points[i];
                minY = Mathf.Min(minY, p.y);
                maxY = Mathf.Max(maxY, p.y);
                maxX = Mathf.Max(maxX, Mathf.Abs(p.x));
            }
            HalfWidth = maxX;
            HalfHeight = (maxY - minY) * 0.5f;
            CenterY = (maxY + minY) * 0.5f;
        }
    }

    /// <summary>
    /// Single source of truth for non-orbital Core CAD sections. The same immutable Profiles
    /// are supplied to CadLoft, front/rear bulkhead contracts and surface mounting queries.
    /// </summary>
    public sealed class HullFormEnvelope
    {
        private const string ProfileId = "profile.core-chassis.section.envelope.v1";
        private readonly ShipParameters parameters;
        private readonly CoreArchitecture architecture;
        private readonly List<CadLoftSection> stations;
        private readonly float[] stationSquareness;
        private readonly float orbitalRadius;
        private readonly float orbitalHalfThickness;

        public ShipParameters Parameters { get { return parameters; } }
        public CoreArchitecture Architecture { get { return architecture; } }
        public Profile2D FrontProfile
        {
            get
            {
                if (stations.Count == 0) throw new InvalidOperationException("OrbitalSaucer has no longitudinal front bulkhead.");
                return stations[stations.Count - 1].Profile;
            }
        }
        public Profile2D RearProfile
        {
            get
            {
                if (stations.Count == 0) throw new InvalidOperationException("OrbitalSaucer has no longitudinal rear bulkhead.");
                return stations[0].Profile;
            }
        }
        public IReadOnlyList<CadLoftSection> LoftSections { get { return stations.AsReadOnly(); } }

        public HullFormEnvelope(ShipParameters parameters, CoreArchitecture architecture)
        {
            this.parameters = parameters ?? throw new ArgumentNullException(nameof(parameters));
            if (!Enum.IsDefined(typeof(CoreArchitecture), architecture)) throw new ArgumentOutOfRangeException(nameof(architecture));
            this.architecture = architecture;
            stations = new List<CadLoftSection>();
            if (architecture == CoreArchitecture.OrbitalSaucer)
            {
                orbitalRadius = Mathf.Max(parameters.HullWidth * 0.88f, parameters.HullLength * 0.205f);
                orbitalHalfThickness = Mathf.Max(0.16f, parameters.HullHeight * 0.24f);
                stationSquareness = new[] { 2f, 2f };
                return;
            }
            BuildStations(stations, out stationSquareness);
            for (int i = 0; i < stations.Count; i++)
            {
                Profile2D profile = Canonicalize(stations[i].Profile);
                stations[i] = new CadLoftSection(stations[i].PositionZ, profile);
            }
        }

        public CadLoftOptions CreateLoftOptions()
        {
            if (architecture == CoreArchitecture.OrbitalSaucer)
                throw new InvalidOperationException("OrbitalSaucer is a radial revolve, not a longitudinal loft.");
            return architecture == CoreArchitecture.LegacyKestrel
                ? new CadLoftOptions { closeEnds = true, closeStartCap = true, closeEndCap = true, subdivisionsPerSegment = 1 }
                : new CadLoftOptions { closeEnds = true, closeStartCap = true, closeEndCap = true,
                    subdivisionsPerSegment = architecture == CoreArchitecture.CylindricalCorvette ? 3 : 2,
                    interpolation = CadLoftInterpolation.CatmullRom, splineTension = 0.44f,
                    allowProfileResampling = false };
        }

        public HullFormSectionSample SampleSection(float z)
        {
            if (architecture == CoreArchitecture.OrbitalSaucer)
            {
                float clampedZ = Mathf.Clamp(z, -orbitalRadius, orbitalRadius);
                float halfWidth = Mathf.Sqrt(Mathf.Max(0f, orbitalRadius * orbitalRadius - clampedZ * clampedZ));
                List<Vector2> points = new List<Vector2>(32);
                for (int i = 0; i < 32; i++)
                {
                    float angle = i * Mathf.PI * 2f / 32f;
                    float x = Mathf.Cos(angle) * halfWidth;
                    float y = Mathf.Sin(angle) * GetOrbitalTopHeight(Mathf.Sqrt(x * x + clampedZ * clampedZ));
                    points.Add(new Vector2(x, y));
                }
                return new HullFormSectionSample(clampedZ,
                    Profile2D.Create(ProfileId + ".orbital", ProfileKind.Custom, points), 2f);
            }

            z = Mathf.Clamp(z, stations[0].PositionZ, stations[stations.Count - 1].PositionZ);
            int next = 1;
            while (next < stations.Count - 1 && z > stations[next].PositionZ) next++;
            CadLoftSection a = stations[next - 1];
            CadLoftSection b = stations[next];
            float t = Mathf.InverseLerp(a.PositionZ, b.PositionZ, z);
            if (a.Profile.Count != b.Profile.Count)
                throw new InvalidOperationException("HullFormEnvelope station contours must have matching point counts.");
            List<Vector2> pointsInterpolated = new List<Vector2>(a.Profile.Count);
            CadLoftOptions loftOptions = CreateLoftOptions();
            CadLoftSection p0 = stations[Mathf.Max(0, next - 2)];
            CadLoftSection p3 = stations[Mathf.Min(stations.Count - 1, next + 1)];
            for (int i = 0; i < a.Profile.Count; i++)
            {
                Vector2 point = loftOptions.interpolation == CadLoftInterpolation.CatmullRom
                    ? EvaluateCatmullRom(p0.Profile.Points[i], a.Profile.Points[i], b.Profile.Points[i], p3.Profile.Points[i], t, loftOptions.splineTension)
                    : Vector2.LerpUnclamped(a.Profile.Points[i], b.Profile.Points[i], t);
                pointsInterpolated.Add(point);
            }
            Profile2D profile = Profile2D.Create(ProfileId + ".sample", ProfileKind.Custom, pointsInterpolated);
            float sq = Mathf.Lerp(stationSquareness[next - 1], stationSquareness[next], t);
            return new HullFormSectionSample(z, profile, sq);
        }

        /// <summary>
        /// Samples the envelope using normalized longitudinal coordinates. uZ=0 is the aft
        /// bulkhead and uZ=1 is the forward bulkhead. The physical-Z overload is retained
        /// because existing CAD/query callers are expressed in metres.
        /// </summary>
        public float NormalizedZToLocalZ(float uZ)
        {
            if (float.IsNaN(uZ) || float.IsInfinity(uZ)) throw new ArgumentOutOfRangeException(nameof(uZ));
            float extent = architecture == CoreArchitecture.OrbitalSaucer
                ? orbitalRadius : parameters.HullLength * 0.5f;
            return Mathf.Lerp(-extent, extent, Mathf.Clamp01(uZ));
        }

        public bool TryLocalZToNormalized(float z, out float uZ)
        {
            uZ = 0f;
            if (float.IsNaN(z) || float.IsInfinity(z)) return false;
            float extent = architecture == CoreArchitecture.OrbitalSaucer
                ? orbitalRadius : parameters.HullLength * 0.5f;
            if (z < -extent || z > extent) return false;
            uZ = Mathf.InverseLerp(-extent, extent, z);
            return true;
        }

        public HullFormSectionSample SampleSectionNormalized(float uZ)
        {
            if (float.IsNaN(uZ) || float.IsInfinity(uZ))
                throw new ArgumentOutOfRangeException(nameof(uZ));
            return SampleSection(NormalizedZToLocalZ(uZ));
        }

        /// <summary>
        /// Evaluates a point and outward normal on the real interpolated CAD contour. theta=0
        /// is +X, theta=PI/2 is +Y. The contour is ray-intersected rather than approximated by
        /// a bounding box, so the returned point follows the same 16/32-point section used by
        /// the Core loft. Normals use central differences of that same surface.
        /// </summary>
        public HullFormSurfaceSample EvaluateSurface(float uZ, float theta)
        {
            HullFormSurfaceSample result;
            if (!TryEvaluateSurface(uZ, theta, out result))
                throw new InvalidOperationException("The requested normalized location is outside the physical HullFormEnvelope surface.");
            return result;
        }

        public bool TryEvaluateSurface(float uZ, float theta, out HullFormSurfaceSample result)
        {
            result = default(HullFormSurfaceSample);
            if (float.IsNaN(uZ) || float.IsInfinity(uZ) || float.IsNaN(theta) || float.IsInfinity(theta) ||
                uZ < 0f || uZ > 1f) return false;

            Vector3 point;
            if (!TryEvaluateSurfacePoint(uZ, theta, out point)) return false;
            float du = Mathf.Clamp(0.002f / Mathf.Max(0.1f, parameters.HullLength), 0.0001f, 0.0015f);
            float u0 = Mathf.Max(0f, uZ - du);
            float u1 = Mathf.Min(1f, uZ + du);
            float dTheta = 0.0015f;
            Vector3 pU0, pU1, pT0, pT1;
            if (u1 - u0 < 1e-6f ||
                !TryEvaluateSurfacePoint(u0, theta, out pU0) ||
                !TryEvaluateSurfacePoint(u1, theta, out pU1) ||
                !TryEvaluateSurfacePoint(uZ, theta - dTheta, out pT0) ||
                !TryEvaluateSurfacePoint(uZ, theta + dTheta, out pT1)) return false;

            Vector3 tangentU = (pU1 - pU0) / Mathf.Max(1e-6f, u1 - u0);
            Vector3 tangentTheta = (pT1 - pT0) / (2f * dTheta);
            Vector3 normal = Vector3.Cross(tangentTheta, tangentU);
            if (normal.sqrMagnitude < 1e-10f || float.IsNaN(normal.x) || float.IsInfinity(normal.x))
                return false;
            normal.Normalize();

            HullFormSectionSample section = SampleSectionNormalized(uZ);
            Vector3 outward = new Vector3(point.x, point.y - section.CenterY, 0f);
            if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
            result = new HullFormSurfaceSample(point, normal, uZ, theta);
            return true;
        }

        private bool TryEvaluateSurfacePoint(float uZ, float theta, out Vector3 point)
        {
            point = Vector3.zero;
            if (uZ < 0f || uZ > 1f) return false;
            float z = NormalizedZToLocalZ(uZ);
            HullFormSectionSample section = SampleSection(z);
            Vector2 origin = new Vector2(0f, section.CenterY);
            Vector2 direction = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));
            float bestDistance = GetRayDistance(section.Profile, origin, direction, 0f);
            if (architecture == CoreArchitecture.TwinBoomHauler)
            {
                float boomCentre = GetTwinBoomCentreX(parameters);
                List<CadLoftSection> booms = GetTwinBoomSections(parameters);
                if (z >= booms[0].PositionZ && z <= booms[booms.Count - 1].PositionZ)
                {
                    Profile2D boom = SampleProfile(booms, z, CreateTwinBoomOptions());
                    bestDistance = Mathf.Max(bestDistance, GetRayDistance(boom, origin, direction, boomCentre));
                    bestDistance = Mathf.Max(bestDistance, GetRayDistance(boom, origin, direction, -boomCentre));
                }
                List<CadLoftSection> crossBridgeSections = GetTwinBoomCrossBridgeSections(parameters);
                if (z >= crossBridgeSections[0].PositionZ && z <= crossBridgeSections[crossBridgeSections.Count - 1].PositionZ)
                {
                    Profile2D crossBridge = SampleProfile(crossBridgeSections, z, CreateTwinBoomBridgeOptions());
                    bestDistance = Mathf.Max(bestDistance, GetRayDistance(crossBridge, origin, direction, 0f));
                }
            }
            if (bestDistance <= 1e-6f || float.IsInfinity(bestDistance) || float.IsNaN(bestDistance))
                return false;
            Vector2 crossSectionPoint = origin + direction * bestDistance;
            point = new Vector3(crossSectionPoint.x, crossSectionPoint.y, z);
            return true;
        }

        private static float GetRayDistance(Profile2D profile, Vector2 origin, Vector2 direction, float xOffset)
        {
            float bestDistance = float.NegativeInfinity;
            IReadOnlyList<Vector2> contour = profile.Points;
            for (int i = 0; i < contour.Count; i++)
            {
                Vector2 a = contour[i] + Vector2.right * xOffset;
                Vector2 b = contour[(i + 1) % contour.Count] + Vector2.right * xOffset;
                Vector2 edge = b - a;
                float denominator = Cross(direction, edge);
                if (Mathf.Abs(denominator) < 1e-8f) continue;
                Vector2 offset = a - origin;
                float rayDistance = Cross(offset, edge) / denominator;
                float edgeT = Cross(offset, direction) / denominator;
                if (rayDistance >= 0f && edgeT >= -1e-5f && edgeT <= 1.00001f)
                    bestDistance = Mathf.Max(bestDistance, rayDistance);
            }
            return bestDistance;
        }

        private static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        /// <summary>Right-side outer hull coordinate at the supplied longitudinal and vertical position.</summary>
        public float GetSideWallX(float z, float y)
        {
            if (architecture == CoreArchitecture.OrbitalSaucer)
            {
                if (Mathf.Abs(z) > orbitalRadius) return 0f;
                float allowedRadius = orbitalRadius;
                if (Mathf.Abs(y) > orbitalHalfThickness) return 0f;
                float low = 0f, high = orbitalRadius;
                for (int i = 0; i < 24; i++)
                {
                    float mid = (low + high) * 0.5f;
                    if (GetOrbitalTopHeight(mid) >= Mathf.Abs(y)) low = mid; else high = mid;
                }
                allowedRadius = low;
                return Mathf.Sqrt(Mathf.Max(0f, allowedRadius * allowedRadius - z * z));
            }
            if (z < stations[0].PositionZ || z > stations[stations.Count - 1].PositionZ) return 0f;
            float maxX = GetProfileRightmostAtY(SampleSection(z).Profile, y, 0f);
            if (architecture == CoreArchitecture.TwinBoomHauler)
            {
                float centre = GetTwinBoomCentreX(parameters);
                maxX = Mathf.Max(maxX, GetLongitudinalProfileRightmostAtY(GetTwinBoomSections(parameters), z,
                    CreateTwinBoomOptions(), y, centre));
                maxX = Mathf.Max(maxX, GetLongitudinalProfileRightmostAtY(GetTwinBoomCrossBridgeSections(parameters), z,
                    CreateTwinBoomBridgeOptions(), y, 0f));
            }
            return Mathf.Max(0f, maxX);
        }

        /// <summary>Upper hull skin coordinate at the supplied longitudinal and lateral position.</summary>
        public float GetDeckY(float z, float x)
        {
            if (architecture == CoreArchitecture.OrbitalSaucer)
            {
                float radialDistance = Mathf.Sqrt(x * x + z * z);
                return radialDistance > orbitalRadius ? float.NegativeInfinity : GetOrbitalTopHeight(radialDistance);
            }
            if (z < stations[0].PositionZ || z > stations[stations.Count - 1].PositionZ)
                return float.NegativeInfinity;
            float maxY = GetProfileTopAtX(SampleSection(z).Profile, x, 0f);
            if (architecture == CoreArchitecture.TwinBoomHauler)
            {
                float centre = GetTwinBoomCentreX(parameters);
                maxY = Mathf.Max(maxY, GetLongitudinalProfileTopAtX(GetTwinBoomSections(parameters), z,
                    CreateTwinBoomOptions(), x, centre));
                maxY = Mathf.Max(maxY, GetLongitudinalProfileTopAtX(GetTwinBoomCrossBridgeSections(parameters), z,
                    CreateTwinBoomBridgeOptions(), x, 0f));
            }
            return maxY;
        }

        public float GetMaximumHalfWidth()
        {
            if (architecture == CoreArchitecture.OrbitalSaucer) return orbitalRadius;
            float maximum = 0f;
            for (int segment = 0; segment < stations.Count - 1; segment++)
            {
                float minX, maxX, minY, maxY;
                GetInterpolatedSubsegmentBounds(segment, 0f, 1f, out minX, out maxX, out minY, out maxY);
                maximum = Mathf.Max(maximum, Mathf.Abs(minX), Mathf.Abs(maxX));
            }
            if (architecture == CoreArchitecture.TwinBoomHauler)
            {
                float centre = GetTwinBoomCentreX(parameters);
                List<CadLoftSection> booms = GetTwinBoomSections(parameters);
                for (int segment = 0; segment < booms.Count - 1; segment++)
                {
                    float minX, maxX, minY, maxY;
                    GetInterpolatedBounds(booms, CreateTwinBoomOptions(), segment, 0f, 1f, centre,
                        out minX, out maxX, out minY, out maxY);
                    maximum = Mathf.Max(maximum, Mathf.Abs(minX), Mathf.Abs(maxX));
                }
                List<CadLoftSection> crossBridge = GetTwinBoomCrossBridgeSections(parameters);
                for (int segment = 0; segment < crossBridge.Count - 1; segment++)
                {
                    float minX, maxX, minY, maxY;
                    GetInterpolatedBounds(crossBridge, CreateTwinBoomBridgeOptions(), segment, 0f, 1f, 0f,
                        out minX, out maxX, out minY, out maxY);
                    maximum = Mathf.Max(maximum, Mathf.Abs(minX), Mathf.Abs(maxX));
                }
            }
            return maximum;
        }

        public float GetMaximumHalfHeight()
        {
            if (architecture == CoreArchitecture.OrbitalSaucer) return orbitalHalfThickness;
            float maximum = 0f;
            for (int segment = 0; segment < stations.Count - 1; segment++)
            {
                float minX, maxX, minY, maxY;
                GetInterpolatedSubsegmentBounds(segment, 0f, 1f, out minX, out maxX, out minY, out maxY);
                maximum = Mathf.Max(maximum, Mathf.Abs(minY), Mathf.Abs(maxY));
            }
            if (architecture == CoreArchitecture.TwinBoomHauler)
            {
                List<CadLoftSection> booms = GetTwinBoomSections(parameters);
                for (int segment = 0; segment < booms.Count - 1; segment++)
                {
                    float minX, maxX, minY, maxY;
                    GetInterpolatedBounds(booms, CreateTwinBoomOptions(), segment, 0f, 1f, 0f,
                        out minX, out maxX, out minY, out maxY);
                    maximum = Mathf.Max(maximum, Mathf.Abs(minY), Mathf.Abs(maxY));
                }
                List<CadLoftSection> crossBridge = GetTwinBoomCrossBridgeSections(parameters);
                for (int segment = 0; segment < crossBridge.Count - 1; segment++)
                {
                    float minX, maxX, minY, maxY;
                    GetInterpolatedBounds(crossBridge, CreateTwinBoomBridgeOptions(), segment, 0f, 1f, 0f,
                        out minX, out maxX, out minY, out maxY);
                    maximum = Mathf.Max(maximum, Mathf.Abs(minY), Mathf.Abs(maxY));
                }
            }
            return maximum;
        }

        /// <summary>
        /// Produces segmented clearance bounds from exact extrema of the Catmull-Rom contour
        /// curves over each Z interval. For each corresponding contour vertex the loft is a
        /// cubic polynomial in station parameter; extrema are found from its derivative roots.
        /// The contour edges are linear between vertices, so vertex extrema bound the full profile.
        /// </summary>
        public List<Bounds> CreateClearanceVolumes(float lateralPadding, float verticalPadding,
            float longitudinalOverlap = 0.002f, int subdivisionsPerStation = 4)
        {
            if (architecture == CoreArchitecture.OrbitalSaucer)
                throw new InvalidOperationException("OrbitalSaucer clearance is defined by radial section volumes.");
            if (lateralPadding < 0f || verticalPadding < 0f || longitudinalOverlap < 0f)
                throw new ArgumentOutOfRangeException("Clearance padding cannot be negative.");
            subdivisionsPerStation = Mathf.Clamp(subdivisionsPerStation, 1, 16);
            List<Bounds> result = new List<Bounds>();
            AppendClearanceVolumes(result, stations, CreateLoftOptions(), 0f,
                lateralPadding, verticalPadding, longitudinalOverlap, subdivisionsPerStation);
            if (architecture == CoreArchitecture.TwinBoomHauler)
            {
                float centre = GetTwinBoomCentreX(parameters);
                List<CadLoftSection> booms = GetTwinBoomSections(parameters);
                AppendClearanceVolumes(result, booms, CreateTwinBoomOptions(), centre,
                    lateralPadding, verticalPadding, longitudinalOverlap, subdivisionsPerStation);
                AppendClearanceVolumes(result, booms, CreateTwinBoomOptions(), -centre,
                    lateralPadding, verticalPadding, longitudinalOverlap, subdivisionsPerStation);
                AppendClearanceVolumes(result, GetTwinBoomCrossBridgeSections(parameters), CreateTwinBoomBridgeOptions(), 0f,
                    lateralPadding, verticalPadding, longitudinalOverlap, subdivisionsPerStation);
            }
            return result;
        }

        public Bounds CalculateClearanceBounds(float lateralPadding, float verticalPadding,
            float longitudinalOverlap = 0.002f, int subdivisionsPerStation = 4)
        {
            List<Bounds> volumes = CreateClearanceVolumes(lateralPadding, verticalPadding,
                longitudinalOverlap, subdivisionsPerStation);
            Bounds bounds = volumes[0];
            for (int i = 1; i < volumes.Count; i++) bounds.Encapsulate(volumes[i]);
            return bounds;
        }

        private void GetInterpolatedSubsegmentBounds(int segment, float t0, float t1,
            out float minX, out float maxX, out float minY, out float maxY)
        {
            GetInterpolatedBounds(stations, CreateLoftOptions(), segment, t0, t1, 0f,
                out minX, out maxX, out minY, out maxY);
        }

        private static void GetInterpolatedBounds(IList<CadLoftSection> sections, CadLoftOptions options,
            int segment, float t0, float t1, float xOffset,
            out float minX, out float maxX, out float minY, out float maxY)
        {
            CadLoftSection p1 = sections[segment];
            CadLoftSection p2 = sections[segment + 1];
            CadLoftSection p0 = sections[Mathf.Max(0, segment - 1)];
            CadLoftSection p3 = sections[Mathf.Min(sections.Count - 1, segment + 2)];
            minX = minY = float.PositiveInfinity;
            maxX = maxY = float.NegativeInfinity;
            for (int point = 0; point < p1.Profile.Count; point++)
            {
                Vector2 a = p0.Profile.Points[point];
                Vector2 b = p1.Profile.Points[point];
                Vector2 c = p2.Profile.Points[point];
                Vector2 d = p3.Profile.Points[point];
                float low, high;
                GetCurveCoordinateRange(a.x, b.x, c.x, d.x, options, t0, t1, out low, out high);
                minX = Mathf.Min(minX, low + xOffset);
                maxX = Mathf.Max(maxX, high + xOffset);
                GetCurveCoordinateRange(a.y, b.y, c.y, d.y, options, t0, t1, out low, out high);
                minY = Mathf.Min(minY, low);
                maxY = Mathf.Max(maxY, high);
            }
        }

        private static void AppendClearanceVolumes(List<Bounds> result, IList<CadLoftSection> sections,
            CadLoftOptions options, float xOffset, float lateralPadding, float verticalPadding,
            float longitudinalOverlap, int subdivisionsPerStation)
        {
            for (int segment = 0; segment < sections.Count - 1; segment++)
            {
                float start = sections[segment].PositionZ;
                float end = sections[segment + 1].PositionZ;
                for (int sub = 0; sub < subdivisionsPerStation; sub++)
                {
                    float t0 = sub / (float)subdivisionsPerStation;
                    float t1 = (sub + 1) / (float)subdivisionsPerStation;
                    float minX, maxX, minY, maxY;
                    GetInterpolatedBounds(sections, options, segment, t0, t1, xOffset,
                        out minX, out maxX, out minY, out maxY);
                    float z0 = Mathf.Lerp(start, end, t0);
                    float z1 = Mathf.Lerp(start, end, t1);
                    result.Add(new Bounds(new Vector3((minX + maxX) * .5f, (minY + maxY) * .5f,
                        (z0 + z1) * .5f), new Vector3(maxX - minX + lateralPadding * 2f,
                        maxY - minY + verticalPadding * 2f, z1 - z0 + longitudinalOverlap)));
                }
            }
        }

        private static float GetProfileRightmostAtY(Profile2D profile, float y, float xOffset)
        {
            float maxX = float.NegativeInfinity;
            for (int i = 0; i < profile.Count; i++)
            {
                Vector2 a = profile.Points[i];
                Vector2 b = profile.Points[(i + 1) % profile.Count];
                if (Mathf.Abs(a.y - y) <= .00001f) maxX = Mathf.Max(maxX, a.x + xOffset);
                if ((a.y < y && b.y >= y) || (b.y < y && a.y >= y))
                {
                    float t = Mathf.Abs(b.y - a.y) < 1e-8f ? 0f : (y - a.y) / (b.y - a.y);
                    maxX = Mathf.Max(maxX, Mathf.LerpUnclamped(a.x, b.x, t) + xOffset);
                }
            }
            return maxX;
        }

        private static float GetProfileTopAtX(Profile2D profile, float x, float xOffset)
        {
            float maxY = float.NegativeInfinity;
            for (int i = 0; i < profile.Count; i++)
            {
                Vector2 a = profile.Points[i];
                Vector2 b = profile.Points[(i + 1) % profile.Count];
                float ax = a.x + xOffset, bx = b.x + xOffset;
                if (Mathf.Abs(ax - x) <= .00001f) maxY = Mathf.Max(maxY, a.y);
                if ((ax < x && bx >= x) || (bx < x && ax >= x))
                {
                    float t = Mathf.Abs(bx - ax) < 1e-8f ? 0f : (x - ax) / (bx - ax);
                    maxY = Mathf.Max(maxY, Mathf.LerpUnclamped(a.y, b.y, t));
                }
            }
            return maxY;
        }

        private static float GetLongitudinalProfileRightmostAtY(IList<CadLoftSection> sections, float z,
            CadLoftOptions options, float y, float xOffset)
        {
            if (z < sections[0].PositionZ || z > sections[sections.Count - 1].PositionZ)
                return float.NegativeInfinity;
            Profile2D profile = SampleProfile(sections, z, options);
            return GetProfileRightmostAtY(profile, y, xOffset);
        }

        private static float GetLongitudinalProfileTopAtX(IList<CadLoftSection> sections, float z,
            CadLoftOptions options, float x, float xOffset)
        {
            if (z < sections[0].PositionZ || z > sections[sections.Count - 1].PositionZ)
                return float.NegativeInfinity;
            Profile2D profile = SampleProfile(sections, z, options);
            return GetProfileTopAtX(profile, x, xOffset);
        }

        private static Profile2D SampleProfile(IList<CadLoftSection> sections, float z, CadLoftOptions options)
        {
            z = Mathf.Clamp(z, sections[0].PositionZ, sections[sections.Count - 1].PositionZ);
            int next = 1;
            while (next < sections.Count - 1 && z > sections[next].PositionZ) next++;
            CadLoftSection a = sections[next - 1];
            CadLoftSection b = sections[next];
            float t = Mathf.InverseLerp(a.PositionZ, b.PositionZ, z);
            CadLoftSection p0 = sections[Mathf.Max(0, next - 2)];
            CadLoftSection p3 = sections[Mathf.Min(sections.Count - 1, next + 1)];
            List<Vector2> points = new List<Vector2>(a.Profile.Count);
            for (int i = 0; i < a.Profile.Count; i++)
                points.Add(options.interpolation == CadLoftInterpolation.CatmullRom
                    ? EvaluateCatmullRom(p0.Profile.Points[i], a.Profile.Points[i], b.Profile.Points[i], p3.Profile.Points[i], t, options.splineTension)
                    : Vector2.LerpUnclamped(a.Profile.Points[i], b.Profile.Points[i], t));
            return Profile2D.Create(ProfileId + ".composite.sample", ProfileKind.Custom, points);
        }

        public static float GetTwinBoomCentreX(ShipParameters p) { return p.HullWidth * .54f; }

        public static CadLoftOptions CreateTwinBoomOptions()
        {
            return new CadLoftOptions { closeEnds = true,
                subdivisionsPerSegment = 2, interpolation = CadLoftInterpolation.CatmullRom };
        }

        public static CadLoftOptions CreateTwinBoomBridgeOptions()
        {
            return new CadLoftOptions { closeEnds = true, subdivisionsPerSegment = 2 };
        }

        public static List<CadLoftSection> GetTwinBoomSections(ShipParameters p)
        {
            float halfW = p.HullWidth * .20f;
            float halfH = p.HullHeight * .22f;
            Profile2D baseSection = MakeSuper(halfW, halfH, 3.8f, "profile.core.twin-boom.section");
            return new List<CadLoftSection>
            {
                new CadLoftSection(-p.HullLength * .43f, ScaleProfile(baseSection, .66f, .68f)),
                new CadLoftSection(-p.HullLength * .31f, baseSection),
                new CadLoftSection(p.HullLength * .18f, baseSection),
                new CadLoftSection(p.HullLength * .34f, ScaleProfile(baseSection, .70f, .72f))
            };
        }

        public static List<CadLoftSection> GetTwinBoomCrossBridgeSections(ShipParameters p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            float boomCentre = GetTwinBoomCentreX(p);
            float embed = Mathf.Clamp(p.ArmorThickness * .35f, .025f, .04f);
            // The transverse member reaches just inside both boom centreline envelopes and
            // overlaps the Core centre body. One closed CAD solid replaces two disconnected beams.
            float halfWidth = boomCentre + p.HullWidth * .20f * .08f + embed;
            float halfHeight = Mathf.Max(.055f, p.HullHeight * .12f);
            Profile2D section = Profile2D.Create("profile.core.twin-boom-full-width-bridge", ProfileKind.Custom,
                new List<Vector2>
                {
                    new Vector2(-halfWidth, -halfHeight * .72f),
                    new Vector2( halfWidth, -halfHeight * .72f),
                    new Vector2( halfWidth,  halfHeight * .55f),
                    new Vector2(-halfWidth,  halfHeight * .55f)
                });
            float z0 = -p.HullLength * .30f;
            float z1 =  p.HullLength * .20f;
            return new List<CadLoftSection>
            {
                new CadLoftSection(z0, ScaleProfile(section, .98f, .96f)),
                new CadLoftSection(z0 + Mathf.Max(.02f, p.HullLength * .015f), section),
                new CadLoftSection(z1 - Mathf.Max(.02f, p.HullLength * .015f), section),
                new CadLoftSection(z1, ScaleProfile(section, .98f, .96f))
            };
        }

        public static List<CadLoftSection> GetTwinBoomBridgeSections(ShipParameters p, int side)
        {
            float outerCoreHalf = p.HullWidth * .5f * .53f;
            float boomCenter = GetTwinBoomCentreX(p);
            float boomHalfWidth = p.HullWidth * .20f;
            float innerBoom = boomCenter - boomHalfWidth;
            float bridgeHalfWidth = Mathf.Max(.025f, (innerBoom - outerCoreHalf) * .5f + .02f);
            float bridgeCenter = (outerCoreHalf + innerBoom) * .5f;
            float halfHeight = Mathf.Max(.055f, p.HullHeight * .12f);
            float cx = side < 0 ? -bridgeCenter : bridgeCenter;
            Profile2D section = Profile2D.Create("profile.core.twin-boom-bridge", ProfileKind.Custom,
                new List<Vector2> {
                    new Vector2(cx-bridgeHalfWidth, -halfHeight*.72f), new Vector2(cx+bridgeHalfWidth, -halfHeight*.72f),
                    new Vector2(cx+bridgeHalfWidth*1.12f, halfHeight*.55f), new Vector2(cx-bridgeHalfWidth*1.12f, halfHeight*.55f)
                });
            return new List<CadLoftSection>
            {
                new CadLoftSection(-p.HullLength*.27f, section), new CadLoftSection(-p.HullLength*.04f, section),
                new CadLoftSection(p.HullLength*.20f, section), new CadLoftSection(p.HullLength*.34f, section)
            };
        }

        private static void GetCurveCoordinateRange(float p0, float p1, float p2, float p3,
            CadLoftOptions options, float t0, float t1, out float minimum, out float maximum)
        {
            float v0 = EvaluateCoordinate(p0, p1, p2, p3, options, t0);
            float v1 = EvaluateCoordinate(p0, p1, p2, p3, options, t1);
            minimum = Mathf.Min(v0, v1);
            maximum = Mathf.Max(v0, v1);
            if (options.interpolation == CadLoftInterpolation.Linear) return;

            float tangentScale = 0.5f * (1f - options.splineTension);
            float m1 = (p2 - p0) * tangentScale;
            float m2 = (p3 - p1) * tangentScale;
            float cubic = 2f * p1 - 2f * p2 + m1 + m2;
            float quadratic = -3f * p1 + 3f * p2 - 2f * m1 - m2;
            float linear = m1;
            float qa = 3f * cubic;
            float qb = 2f * quadratic;
            const float epsilon = 1e-8f;
            if (Mathf.Abs(qa) <= epsilon)
            {
                if (Mathf.Abs(qb) > epsilon)
                {
                    float root = -linear / qb;
                    IncludeRoot(root, p0, p1, p2, p3, options, t0, t1, ref minimum, ref maximum);
                }
                return;
            }
            float discriminant = qb * qb - 4f * qa * linear;
            if (discriminant < 0f) return;
            float sqrt = Mathf.Sqrt(Mathf.Max(0f, discriminant));
            float rootA = (-qb - sqrt) / (2f * qa);
            float rootB = (-qb + sqrt) / (2f * qa);
            IncludeRoot(rootA, p0, p1, p2, p3, options, t0, t1, ref minimum, ref maximum);
            if (!Mathf.Approximately(rootA, rootB))
                IncludeRoot(rootB, p0, p1, p2, p3, options, t0, t1, ref minimum, ref maximum);
        }

        private static void IncludeRoot(float root, float p0, float p1, float p2, float p3,
            CadLoftOptions options, float t0, float t1, ref float minimum, ref float maximum)
        {
            if (root <= t0 || root >= t1) return;
            float value = EvaluateCoordinate(p0, p1, p2, p3, options, root);
            minimum = Mathf.Min(minimum, value);
            maximum = Mathf.Max(maximum, value);
        }

        private static float EvaluateCoordinate(float p0, float p1, float p2, float p3,
            CadLoftOptions options, float t)
        {
            if (options.interpolation == CadLoftInterpolation.Linear) return Mathf.Lerp(p1, p2, t);
            float tangentScale = 0.5f * (1f - options.splineTension);
            float m1 = (p2 - p0) * tangentScale;
            float m2 = (p3 - p1) * tangentScale;
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * p1 + (t3 - 2f * t2 + t) * m1 +
                (-2f * t3 + 3f * t2) * p2 + (t3 - t2) * m2;
        }

        public static Profile2D CreateFrontProfile(ShipParameters p, CoreArchitecture architecture)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            switch (architecture)
            {
                case CoreArchitecture.CylindricalCorvette:
                    return Canonicalize(MakeSuper(p.HullWidth * 0.5f * 0.91f, p.HullHeight * 0.5f * 0.88f, 2.10f, ProfileId + ".front.cylinder"));
                case CoreArchitecture.StealthWedge:
                    return Canonicalize(CreateWedgeProfile(p, .94f, .82f));
                case CoreArchitecture.TwinBoomHauler:
                    return Canonicalize(Normalize(
                        ScaleProfile(CreateBaseProfile(p), .91f, .88f), ProfileId + ".front.twinboom16"));
                case CoreArchitecture.VerticalBWing:
                    return Canonicalize(MakeSuper(p.HullWidth * .5f * .78f, p.HullHeight * .5f * 1.10f, 3.0f, ProfileId + ".front.vertical"));
                default:
                    return Canonicalize(ScaleProfile(CreateBaseProfile(p), .91f, .88f));
            }
        }

        public static Profile2D CreateRearProfile(ShipParameters p, CoreArchitecture architecture)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
            switch (architecture)
            {
                case CoreArchitecture.CylindricalCorvette:
                    return Canonicalize(MakeSuper(p.HullWidth * .5f * .86f, p.HullHeight * .5f * .80f, 2.05f, ProfileId + ".rear.cylinder"));
                case CoreArchitecture.StealthWedge:
                    return Canonicalize(CreateWedgeProfile(p, 1.04f, .78f));
                case CoreArchitecture.TwinBoomHauler:
                    return Canonicalize(Normalize(
                        ScaleProfile(CreateBaseProfile(p), .86f, .80f), ProfileId + ".rear.twinboom16"));
                case CoreArchitecture.VerticalBWing:
                    return Canonicalize(MakeSuper(p.HullWidth * .5f * .78f, p.HullHeight * .5f * .96f, 2.8f, ProfileId + ".rear.vertical"));
                default:
                    return Canonicalize(ScaleProfile(CreateBaseProfile(p), .86f, .80f));
            }
        }

        private static Profile2D Canonicalize(Profile2D source)
        {
            List<Vector2> points = new List<Vector2>(source.Count);
            for (int i = 0; i < source.Count; i++) points.Add(source.Points[i]);
            if (Profile2D.CalculateSignedArea(points) < 0f) points.Reverse();
            int start = FindBottomCentreIndex(points);
            if (start != 0)
            {
                List<Vector2> rotated = new List<Vector2>(points.Count);
                for (int i = 0; i < points.Count; i++) rotated.Add(points[(start + i) % points.Count]);
                points = rotated;
            }
            return Profile2D.Create(ProfileId, ProfileKind.Custom, points);
        }

        private static int FindBottomCentreIndex(IList<Vector2> points)
        {
            float lowest = float.PositiveInfinity;
            for (int i = 0; i < points.Count; i++) lowest = Mathf.Min(lowest, points[i].y);
            float best = float.PositiveInfinity;
            int start = 0;
            float tolerance = Mathf.Max(0.0001f, Mathf.Abs(lowest) * 0.0001f);
            for (int i = 0; i < points.Count; i++)
            {
                if (points[i].y > lowest + tolerance) continue;
                float distance = Mathf.Abs(points[i].x);
                if (distance < best) { best = distance; start = i; }
            }
            return start;
        }

        private static Vector2 EvaluateCatmullRom(Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3,
            float t, float tension)
        {
            float tangentScale = 0.5f * (1f - tension);
            Vector2 m1 = (p2 - p0) * tangentScale;
            Vector2 m2 = (p3 - p1) * tangentScale;
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * p1 + (t3 - 2f * t2 + t) * m1 +
                (-2f * t3 + 3f * t2) * p2 + (t3 - t2) * m2;
        }

        private void BuildStations(List<CadLoftSection> target, out float[] squareness)
        {
            float length = parameters.HullLength;
            float hw = parameters.HullWidth * .5f;
            float hh = parameters.HullHeight * .5f;
            float[] squares;
            if (architecture == CoreArchitecture.LegacyKestrel)
            {
                Profile2D b = CreateBaseProfile(parameters);
                target.Add(new CadLoftSection(-length * .5f, ScaleProfile(b, .86f, .80f)));
                target.Add(new CadLoftSection(-length * .28f, ScaleProfile(b, .94f, .91f)));
                target.Add(new CadLoftSection(0f, ScaleProfile(b, 1f, .96f)));
                target.Add(new CadLoftSection(length * .34f, ScaleProfile(b, .91f, .88f)));
                target.Add(new CadLoftSection(length * .5f, CreateFrontProfile(parameters, architecture)));
                squareness = new[] { 2.8f, 2.8f, 2.8f, 2.8f, 2.8f };
                return;
            }
            target.Add(new CadLoftSection(-length * .5f, CreateRearProfile(parameters, architecture)));
            switch (architecture)
            {
                case CoreArchitecture.CylindricalCorvette:
                    target.Add(new CadLoftSection(-length * .27f, MakeSuper(hw * .98f, hh * .88f, 2.15f, ProfileId)));
                    target.Add(new CadLoftSection(-length * .02f, MakeSuper(hw * .91f, hh * .82f, 2.0f, ProfileId)));
                    target.Add(new CadLoftSection(length * .24f, MakeSuper(hw * .73f, hh * .72f, 2.0f, ProfileId)));
                    target.Add(new CadLoftSection(length * .39f, MakeSuper(hw * .52f, hh * .58f, 2.0f, ProfileId)));
                    squares = new[] { 2.05f, 2.15f, 2f, 2f, 2f, 2.1f };
                    break;
                case CoreArchitecture.TwinBoomHauler:
                    target.Add(new CadLoftSection(-length * .28f, MakeSuper(hw * .76f, hh * .84f, 3.4f, ProfileId)));
                    target.Add(new CadLoftSection(-length * .02f, MakeSuper(hw * .53f, hh * .72f, 4.2f, ProfileId)));
                    target.Add(new CadLoftSection(length * .24f, MakeSuper(hw * .64f, hh * .78f, 3.8f, ProfileId)));
                    target.Add(new CadLoftSection(length * .40f, MakeSuper(hw * .82f, hh * .84f, 3.2f, ProfileId)));
                    squares = new[] { 2.8f, 3.4f, 4.2f, 3.8f, 3.2f, 2.8f };
                    break;
                case CoreArchitecture.StealthWedge:
                    target.Add(new CadLoftSection(-length * .20f, MakeSuper(hw * 1.12f, hh * .78f, 4.6f, ProfileId)));
                    target.Add(new CadLoftSection(length * .04f, MakeSuper(hw * 1.04f, hh * .70f, 5.1f, ProfileId)));
                    target.Add(new CadLoftSection(length * .25f, MakeSuper(hw * .76f, hh * .66f, 5.4f, ProfileId)));
                    target.Add(new CadLoftSection(length * .40f, MakeSuper(hw * .48f, hh * .56f, 4.8f, ProfileId)));
                    squares = new[] { 2.8f, 4.6f, 5.1f, 5.4f, 4.8f, 2.8f };
                    break;
                case CoreArchitecture.VerticalBWing:
                    target.Add(new CadLoftSection(-length * .25f, MakeSuper(hw * .78f, hh * 1.18f, 3.0f, ProfileId)));
                    target.Add(new CadLoftSection(-length * .02f, MakeSuper(hw * .70f, hh * 1.42f, 3.2f, ProfileId)));
                    target.Add(new CadLoftSection(length * .23f, MakeSuper(hw * .62f, hh * 1.26f, 3.0f, ProfileId)));
                    target.Add(new CadLoftSection(length * .40f, MakeSuper(hw * .44f, hh * .96f, 2.8f, ProfileId)));
                    squares = new[] { 2.8f, 3f, 3.2f, 3f, 2.8f, 2.8f };
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(architecture));
            }
            target.Add(new CadLoftSection(length * .5f, CreateFrontProfile(parameters, architecture)));
            squareness = squares;
        }

        private static Profile2D CreateBaseProfile(ShipParameters p)
        {
            float halfWidth = p.HullWidth * .5f;
            float halfHeight = p.HullHeight * .5f;
            float chamfer = Mathf.Clamp(p.ArmorThickness * 1.25f, .025f, Mathf.Min(halfWidth, halfHeight) * .32f);
            return Profile2D.Create(ProfileId + ".legacy", ProfileKind.ChamferedTrapezoid, new List<Vector2>
            {
                new Vector2(-halfWidth + chamfer, -halfHeight), new Vector2(halfWidth - chamfer, -halfHeight),
                new Vector2(halfWidth, -halfHeight + chamfer), new Vector2(halfWidth * .73f, halfHeight - chamfer),
                new Vector2(halfWidth * .73f - chamfer, halfHeight), new Vector2(-halfWidth * .73f + chamfer, halfHeight),
                new Vector2(-halfWidth * .73f, halfHeight - chamfer), new Vector2(-halfWidth, -halfHeight + chamfer)
            });
        }

        private static Profile2D CreateWedgeProfile(ShipParameters p, float widthScale, float heightScale)
        {
            float w = p.HullWidth * .5f * widthScale;
            float h = p.HullHeight * .5f * heightScale;
            float bevel = Mathf.Max(.015f, Mathf.Min(w, h) * .12f);
            List<Vector2> points = new List<Vector2>
            {
                new Vector2(-w + bevel, -h), new Vector2(w - bevel, -h),
                new Vector2(w, -h * .48f), new Vector2(w * .56f, h * .22f),
                new Vector2(w * .26f, h), new Vector2(-w * .26f, h),
                new Vector2(-w * .56f, h * .22f), new Vector2(-w, -h * .48f)
            };
            Profile2D wedge = Profile2D.Create(ProfileId + ".wedge", ProfileKind.Wedge, points);
            return Normalize(wedge, ProfileId + ".wedge16");
        }

        private static Profile2D MakeSuper(float halfWidth, float halfHeight, float squareness, string id)
        {
            Profile2D raw = ProfileLibraryEx.SuperEllipse(halfWidth, halfHeight, squareness, 16, id + ".raw");
            return Normalize(raw, id);
        }

        private static Profile2D Normalize(Profile2D source, string id)
        {
            List<Vector2> points = new List<Vector2>(source.Count == 8 ? 16 : source.Count);
            if (source.Count == 8)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    Vector2 a = source.Points[i];
                    Vector2 b = source.Points[(i + 1) % source.Count];
                    points.Add(a);
                    points.Add((a + b) * .5f);
                }
            }
            else
            {
                for (int i = 0; i < source.Count; i++) points.Add(source.Points[i]);
            }
            if (Profile2D.CalculateSignedArea(points) < 0f) points.Reverse();
            int start = FindBottomCentreIndex(points);
            List<Vector2> rotated = new List<Vector2>(points.Count);
            for (int i = 0; i < points.Count; i++) rotated.Add(points[(start + i) % points.Count]);
            return Profile2D.Create(id, source.Kind, rotated);
        }

        private static Profile2D ScaleProfile(Profile2D source, float sx, float sy)
        {
            List<Vector2> points = new List<Vector2>(source.Count);
            for (int i = 0; i < source.Count; i++)
                points.Add(new Vector2(source.Points[i].x * sx, source.Points[i].y * sy));
            return Profile2D.Create(source.ProfileId, source.Kind, points);
        }

        private float GetOrbitalTopHeight(float radialDistance)
        {
            float t = Mathf.Clamp01(radialDistance / Mathf.Max(.001f, orbitalRadius));
            if (t <= .36f) return orbitalHalfThickness;
            if (t <= .56f) return Mathf.Lerp(orbitalHalfThickness, orbitalHalfThickness * .90f, (t - .36f) / .20f);
            if (t <= .78f) return Mathf.Lerp(orbitalHalfThickness * .90f, orbitalHalfThickness * .62f, (t - .56f) / .22f);
            if (t <= .94f) return Mathf.Lerp(orbitalHalfThickness * .62f, orbitalHalfThickness * .20f, (t - .78f) / .16f);
            return Mathf.Lerp(orbitalHalfThickness * .20f, orbitalHalfThickness * .04f, (t - .94f) / .06f);
        }
    }
}
