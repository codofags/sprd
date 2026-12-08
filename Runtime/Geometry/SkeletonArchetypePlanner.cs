using System;
using System.Collections.Generic;
using Ship.Model;

namespace SporeShipCreator
{
    public enum SkeletonArchetype { Auto = -1, Interceptor = 0, Cruiser = 1, HeavyHauler = 2 }

    /// <summary>Builds deterministic, topology-first whole-ship skeletons. No legacy part catalog is consulted.</summary>
    public static class SkeletonArchetypePlanner
    {
        public static ShipSkeletonGraph Build(SkeletonArchetype archetype, int seed)
        {
            if (!Enum.IsDefined(typeof(SkeletonArchetype), archetype) || archetype == SkeletonArchetype.Auto)
                throw new ArgumentOutOfRangeException(nameof(archetype), "Auto must be resolved from the seed before graph planning.");

            switch (archetype)
            {
                case SkeletonArchetype.Interceptor:
                    return BuildInterceptorMultiStation(seed);
                case SkeletonArchetype.Cruiser:
                    return BuildCruiserMultiStation();
                case SkeletonArchetype.HeavyHauler:
                    return BuildHeavyHaulerMultiStation();
                default:
                    throw new ArgumentOutOfRangeException(nameof(archetype));
            }
        }

        /// <summary>
        /// Cruiser uses separate physical attachment stations for the swept wings and aft nacelles.
        /// The lower keel leaves the aft station downward and aft. No wing or nacelle span is rooted
        /// at the tail endpoint, so those parts do not have to cross the central body to reach it.
        /// </summary>
        private static ShipSkeletonGraph BuildCruiserMultiStation()
        {
            const double length = 10.0;
            const double width = 6.2;
            const double wingStationZ = -1.50;
            const double nacelleStationZ = -3.90;
            const double tailStationZ = -5.60;

            var junctions = new List<SkeletonJunction>
            {
                new SkeletonJunction("root", JunctionKind.Root),
                new SkeletonJunction("wing.hub", JunctionKind.Branch),
                new SkeletonJunction("nacelle.hub", JunctionKind.Branch)
            };
            var spans = new List<SkeletonSpan>();
            var bodyProfile = Profile(1.0, 0.08, 0.55);

            AddSpan(spans, "body.front", "root", "wing.hub", new[]
            {
                new Vector3d(0, 0, length * 0.58),
                new Vector3d(0, 0, length * 0.25),
                new Vector3d(0, 0, wingStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            AddSpan(spans, "body.mid", "wing.hub", "nacelle.hub", new[]
            {
                new Vector3d(0, 0, wingStationZ),
                new Vector3d(0, 0, nacelleStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            junctions.Add(new SkeletonJunction("body.tail.tip", JunctionKind.Terminal));
            AddSpan(spans, "body.aft", "nacelle.hub", "body.tail.tip", new[]
            {
                new Vector3d(0, 0, nacelleStationZ),
                new Vector3d(0, 0, tailStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            AddStationBranchPair(junctions, spans, "wing.outer", width,
                -0.45, -2.00, 0.10,
                ProfileFamilyId.Wide, Profile(0.9, 0.12, 0.48), SpanRole.Wing,
                "wing.hub", wingStationZ);

            AddAftFacingBranchPair(junctions, spans, "nacelle", "nacelle.hub",
                width * 0.42, 1.15, nacelleStationZ, tailStationZ,
                ProfileFamilyId.Pod, Profile(0.72, 0.02, 0.5), SpanRole.Nacelle);

            AddSingleAtStation(junctions, spans, "keel.lower", "nacelle.hub",
                0.0, -1.35, -4.60, nacelleStationZ,
                ProfileFamilyId.Chine, Profile(0.52, 0.2, 0.42), SpanRole.Keel);

            return new ShipSkeletonGraph("body.front", junctions, spans);
        }

        /// <summary>
        /// HeavyHauler separates wing, boom and engine attachments along the trunk. The wide wings
        /// are attached forward, booms at mid-body, and engines/keel at the aft station.
        /// </summary>
        private static ShipSkeletonGraph BuildHeavyHaulerMultiStation()
        {
            const double length = 8.5;
            const double width = 8.0;
            const double wingStationZ = -0.40;
            const double boomStationZ = -2.10;
            const double engineStationZ = -3.80;
            const double tailStationZ = -5.30;

            var junctions = new List<SkeletonJunction>
            {
                new SkeletonJunction("root", JunctionKind.Root),
                new SkeletonJunction("wing.hub", JunctionKind.Branch),
                new SkeletonJunction("boom.hub", JunctionKind.Branch),
                new SkeletonJunction("engine.hub", JunctionKind.Branch)
            };
            var spans = new List<SkeletonSpan>();
            var bodyProfile = Profile(1.35, 0.08, 0.55);

            AddSpan(spans, "body.front", "root", "wing.hub", new[]
            {
                new Vector3d(0, 0, length * 0.58),
                new Vector3d(0, 0, length * 0.22),
                new Vector3d(0, 0, wingStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            AddSpan(spans, "body.mid.front", "wing.hub", "boom.hub", new[]
            {
                new Vector3d(0, 0, wingStationZ),
                new Vector3d(0, 0, boomStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            AddSpan(spans, "body.mid.aft", "boom.hub", "engine.hub", new[]
            {
                new Vector3d(0, 0, boomStationZ),
                new Vector3d(0, 0, engineStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            junctions.Add(new SkeletonJunction("body.tail.tip", JunctionKind.Terminal));
            AddSpan(spans, "body.aft", "engine.hub", "body.tail.tip", new[]
            {
                new Vector3d(0, 0, engineStationZ),
                new Vector3d(0, 0, tailStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            AddStationBranchPair(junctions, spans, "wing.load", width,
                0.35, -1.40, 0.10,
                ProfileFamilyId.Wide, Profile(1.25, 0.05, 0.58), SpanRole.Wing,
                "wing.hub", wingStationZ);

            AddStationBranchPair(junctions, spans, "boom", width * 0.62,
                -2.55, -3.15, 0.0,
                ProfileFamilyId.Chine, Profile(0.82, 0.08, 0.48), SpanRole.Pylon,
                "boom.hub", boomStationZ);

            AddAftFacingBranchPair(junctions, spans, "engine.heavy", "engine.hub",
                width * 0.36, 1.30, engineStationZ, tailStationZ,
                ProfileFamilyId.Pod, Profile(1.05, 0.02, 0.56), SpanRole.Nacelle);

            AddSingleAtStation(junctions, spans, "keel.lower", "engine.hub",
                0.0, -2.61, -4.50, engineStationZ,
                ProfileFamilyId.Chine, Profile(0.8, 0.18, 0.5), SpanRole.Keel);

            return new ShipSkeletonGraph("body.front", junctions, spans);
        }

        private static void AddAftFacingBranchPair(List<SkeletonJunction> junctions,
            List<SkeletonSpan> spans, string prefix, string fromJunctionId,
            double outboardRun, double bendRadius, double stationZ, double tipZ,
            ProfileFamilyId family, ProfileParams profile, SpanRole role)
        {
            AddAftFacingBranch(junctions, spans, prefix + ".L", fromJunctionId, -1.0,
                outboardRun, bendRadius, stationZ, tipZ, SpanSymmetryRole.Source, family, profile, role);
            AddAftFacingBranch(junctions, spans, prefix + ".R", fromJunctionId, 1.0,
                outboardRun, bendRadius, stationZ, tipZ, SpanSymmetryRole.Mirror, family, profile, role);
        }

        private static void AddAftFacingBranch(List<SkeletonJunction> junctions,
            List<SkeletonSpan> spans, string id, string fromJunctionId, double sideSign,
            double outboardRun, double bendRadius, double stationZ, double tipZ,
            SpanSymmetryRole symmetry, ProfileFamilyId family, ProfileParams profile, SpanRole role)
        {
            if (outboardRun <= 0.0 || bendRadius <= 0.0 || tipZ >= stationZ - bendRadius)
                throw new ArgumentOutOfRangeException(nameof(outboardRun),
                    "Aft-facing branch dimensions must be positive and leave an aft straight runout.");

            string terminal = id + ".tip";
            double[] arcAngles = { Math.PI / 8.0, Math.PI / 4.0, 3.0 * Math.PI / 8.0, Math.PI / 2.0 };
            var spine = new List<Vector3d>(7)
            {
                new Vector3d(0.0, 0.0, stationZ),
                new Vector3d(sideSign * outboardRun, 0.0, stationZ)
            };

            for (int i = 0; i < arcAngles.Length; i++)
            {
                double angle = arcAngles[i];
                double x = sideSign * (outboardRun + bendRadius * Math.Sin(angle));
                double z = stationZ - bendRadius * (1.0 - Math.Cos(angle));
                spine.Add(new Vector3d(x, 0.0, z));
            }

            double aftX = sideSign * (outboardRun + bendRadius);
            spine.Add(new Vector3d(aftX, 0.0, tipZ));
            junctions.Add(new SkeletonJunction(terminal, JunctionKind.Terminal));
            AddSpan(spans, id, fromJunctionId, terminal, spine,
                1.0, family, profile, role, symmetry, HardEdgeMask.All);
        }

        private static void AddSingleAtStation(List<SkeletonJunction> junctions,
            List<SkeletonSpan> spans, string id, string fromJunctionId,
            double x, double y, double endZ, double stationZ,
            ProfileFamilyId family, ProfileParams profile, SpanRole role)
        {
            string terminal = id + ".tip";
            junctions.Add(new SkeletonJunction(terminal, JunctionKind.Terminal));
            AddSpan(spans, id, fromJunctionId, terminal, new[]
            {
                new Vector3d(0, 0, stationZ),
                new Vector3d(x * 0.35, y * 0.55, stationZ + (endZ - stationZ) * 0.45),
                new Vector3d(x, y, endZ)
            }, 1.0, family, profile, role, SpanSymmetryRole.Independent, HardEdgeMask.All);
        }

        /// <summary>
        /// Interceptor trunk stations are separated by physical attachment location: wings join
        /// the forward/mid body station, while nacelles join the aft station. The body is split
        /// into two spans so every structural segment is generated exactly once and each branch
        /// leaves the hull at its actual mounting station.
        /// </summary>
        private static ShipSkeletonGraph BuildInterceptorMultiStation(int seed)
        {
            const double length = 7.0;
            const double width = 4.2;
            const double wingStationZ = -0.84;
            const double nacelleStationZ = -3.10;
            const double tailStationZ = -5.30;

            var junctions = new List<SkeletonJunction>
            {
                new SkeletonJunction("root", JunctionKind.Root),
                new SkeletonJunction("wing.hub", JunctionKind.Branch),
                new SkeletonJunction("nacelle.hub", JunctionKind.Branch)
            };
            var spans = new List<SkeletonSpan>();
            double variation = SeedUnit(seed, 0) * 0.12 - 0.06;
            double wingHalfSpan = width * (0.5 + variation);
            var bodyProfile = Profile(1.0, 0.08, 0.55);

            AddSpan(spans, "body.front", "root", "wing.hub", new[]
            {
                new Vector3d(0, 0, length * 0.58),
                new Vector3d(0, 0, length * 0.22),
                new Vector3d(0, 0, wingStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            // A single straight trunk segment joins the two branch stations. Keeping only its
            // endpoint controls gives both stations enough adjacent runout for their spherical
            // connector radii; the Catmull-Rom adapter handles the two-point span deterministically.
            AddSpan(spans, "body.mid", "wing.hub", "nacelle.hub", new[]
            {
                new Vector3d(0, 0, wingStationZ),
                new Vector3d(0, 0, nacelleStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            // Continue the trunk aft of the nacelle station. This keeps the tail as part of the
            // structural graph instead of using the old tail point as the nacelle attachment.
            junctions.Add(new SkeletonJunction("body.tail.tip", JunctionKind.Terminal));
            AddSpan(spans, "body.aft", "nacelle.hub", "body.tail.tip", new[]
            {
                new Vector3d(0, 0, nacelleStationZ),
                new Vector3d(0, 0, tailStationZ)
            }, 1.0, ProfileFamilyId.Keel, bodyProfile, SpanRole.Body,
                SpanSymmetryRole.Independent, HardEdgeMask.All);

            AddStationBranchPair(junctions, spans, "wing", wingHalfSpan,
                wingStationZ, -length * 0.02, 0.10,
                ProfileFamilyId.Blade, Profile(0.72, 0.16, 0.42), SpanRole.Wing,
                "wing.hub", wingStationZ);

            // Nacelles are side-mounted at the aft body station and extend outboard, then aft.
            // The previous graph reversed this direction: it started at the tail center and swept
            // forward through the body wall, producing the measured nacelle.L/body.mid collision.
            // The old two-point 90-degree elbow produced a very small Catmull-Rom bend radius
            // (about 0.0815 units after port trimming) against a Pod half-width of 0.42048.
            // Use a radius-controlled quarter turn with a straight outboard run. The control-point
            // spacing is chosen so the trimmed Catmull-Rom centerline keeps a conservative bend
            // radius above the full-scale profile half-width.
            const double nacelleOutboardRun = 1.40;
            const double nacelleBendRadius = 1.20;
            AddAftFacingNacellePair(junctions, spans, nacelleOutboardRun, nacelleBendRadius,
                nacelleStationZ, tailStationZ,
                ProfileFamilyId.Pod, Profile(0.48, 0.02, 0.5));

            return new ShipSkeletonGraph("body.front", junctions, spans);
        }

        private static void AddAftFacingNacellePair(List<SkeletonJunction> junctions,
            List<SkeletonSpan> spans, double outboardRun, double bendRadius,
            double stationZ, double tipZ, ProfileFamilyId family, ProfileParams profile)
        {
            AddAftFacingNacelle(junctions, spans, "nacelle.L", -1.0,
                outboardRun, bendRadius, stationZ, tipZ, SpanSymmetryRole.Source, family, profile);
            AddAftFacingNacelle(junctions, spans, "nacelle.R", 1.0,
                outboardRun, bendRadius, stationZ, tipZ, SpanSymmetryRole.Mirror, family, profile);
        }

        private static void AddAftFacingNacelle(List<SkeletonJunction> junctions,
            List<SkeletonSpan> spans, string id, double sideSign,
            double outboardRun, double bendRadius, double stationZ, double tipZ,
            SpanSymmetryRole symmetry, ProfileFamilyId family, ProfileParams profile)
        {
            if (outboardRun <= 0.0 || bendRadius <= 0.0 || tipZ >= stationZ - bendRadius)
                throw new ArgumentOutOfRangeException(nameof(outboardRun), "Nacelle elbow dimensions must be positive and leave an aft runout.");

            string terminal = id + ".tip";
            double[] arcAngles = { Math.PI / 8.0, Math.PI / 4.0, 3.0 * Math.PI / 8.0, Math.PI / 2.0 };
            var spine = new List<Vector3d>(7)
            {
                new Vector3d(0.0, 0.0, stationZ),
                new Vector3d(sideSign * outboardRun, 0.0, stationZ)
            };

            // Quarter-circle runout: tangent starts outboard (+/-X), rotates smoothly toward aft
            // (-Z), then continues along a straight aft engine axis. Keeping these samples evenly
            // distributed avoids the tight control-point kink of the old L-shaped spine.
            for (int i = 0; i < arcAngles.Length; i++)
            {
                double angle = arcAngles[i];
                double x = sideSign * (outboardRun + bendRadius * Math.Sin(angle));
                double z = stationZ - bendRadius * (1.0 - Math.Cos(angle));
                spine.Add(new Vector3d(x, 0.0, z));
            }

            double aftX = sideSign * (outboardRun + bendRadius);
            spine.Add(new Vector3d(aftX, 0.0, tipZ));
            junctions.Add(new SkeletonJunction(terminal, JunctionKind.Terminal));
            AddSpan(spans, id, "nacelle.hub", terminal, spine,
                1.0, family, profile, SpanRole.Nacelle, symmetry, HardEdgeMask.All);
        }

        private static void AddStationBranchPair(List<SkeletonJunction> junctions,
            List<SkeletonSpan> spans, string id, double halfSpan, double middleZ,
            double endZ, double sweep, ProfileFamilyId family, ProfileParams profile,
            SpanRole role, string fromJunctionId, double stationZ)
        {
            AddStationBranch(junctions, spans, id + ".L", -halfSpan, middleZ, endZ,
                sweep, family, profile, role, fromJunctionId, stationZ, SpanSymmetryRole.Source);
            AddStationBranch(junctions, spans, id + ".R", halfSpan, middleZ, endZ,
                sweep, family, profile, role, fromJunctionId, stationZ, SpanSymmetryRole.Mirror);
        }

        private static void AddStationBranch(List<SkeletonJunction> junctions,
            List<SkeletonSpan> spans, string id, double x, double middleZ, double endZ,
            double sweep, ProfileFamilyId family, ProfileParams profile, SpanRole role,
            string fromJunctionId, double stationZ, SpanSymmetryRole symmetry)
        {
            string terminal = id + ".tip";
            junctions.Add(new SkeletonJunction(terminal, JunctionKind.Terminal));
            // The axial sweep offset is shared by both sides. Only X is reflected.
            // Multiplying the Z offset by the side sign made the left/right control points
            // differ by 2*sweep (0.20 units for the current Interceptor), violating exact
            // reflection symmetry and producing asymmetric wing spines.
            AddSpan(spans, id, fromJunctionId, terminal, new[]
            {
                new Vector3d(0, 0, stationZ),
                new Vector3d(x * 0.52, 0, middleZ + sweep),
                new Vector3d(x, 0, endZ)
            }, 1.0, family, profile, role, symmetry, HardEdgeMask.All);
        }

        private static void AddMirrorPair(List<SkeletonJunction> j, List<SkeletonSpan> s, string id, double x,
            double z, double endZ, double hubZ, ProfileFamilyId family, ProfileParams profile, SpanRole role, double sweep)
        {
            AddBranch(j, s, id + ".L", -x, z, endZ, hubZ, family, profile, role, sweep, SpanSymmetryRole.Source);
            AddBranch(j, s, id + ".R", x, z, endZ, hubZ, family, profile, role, sweep, SpanSymmetryRole.Mirror);
        }

        private static void AddSingle(List<SkeletonJunction> j, List<SkeletonSpan> s, string id, double x,
            double y, double endZ, double hubZ, ProfileFamilyId family, ProfileParams profile, SpanRole role)
        {
            string terminal = id + ".tip";
            j.Add(new SkeletonJunction(terminal, JunctionKind.Terminal));
            AddSpan(s, id, "hub", terminal, new[] { new Vector3d(0, 0, hubZ), new Vector3d(x * 0.35, y * 0.55, hubZ + (endZ - hubZ) * 0.45), new Vector3d(x, y, endZ) },
                1.0, family, profile, role, SpanSymmetryRole.Independent, HardEdgeMask.All);
        }

        private static void AddBranch(List<SkeletonJunction> j, List<SkeletonSpan> s, string id, double x,
            double z, double endZ, double hubZ, ProfileFamilyId family, ProfileParams profile, SpanRole role, double sweep, SpanSymmetryRole symmetry)
        {
            string terminal = id + ".tip";
            j.Add(new SkeletonJunction(terminal, JunctionKind.Terminal));
            double sign = Math.Sign(x);
            // The planner inputs z/endZ are absolute ship-space coordinates. Adding hubZ here
            // translated the middle point a second time and made several branches fold backwards.
            AddSpan(s, id, "hub", terminal, new[] { new Vector3d(0, 0, hubZ),
                new Vector3d(x * 0.52, 0, z + sweep * sign), new Vector3d(x, 0, endZ) },
                1.0, family, profile, role, symmetry, HardEdgeMask.All);
        }

        private static void AddSpan(List<SkeletonSpan> spans, string id, string from, string to,
            IEnumerable<Vector3d> spine, double taper, ProfileFamilyId family, ProfileParams profile,
            SpanRole role, SpanSymmetryRole symmetry, HardEdgeMask hardEdges)
        {
            spans.Add(new SkeletonSpan(id, from, to, spine, taper, new Vector3d(0, 1, 0), family,
                profile, role, symmetry, hardEdges));
        }

        private static ProfileParams Profile(double width, double chine, double crown)
            => new ProfileParams(chine, 38, width, 0.35, 0.5, crown);

        private static double SeedUnit(int seed, int stream)
        {
            unchecked { uint x = (uint)seed ^ (uint)(stream * 0x9E3779B9); x ^= x >> 16; x *= 0x7FEB352D; x ^= x >> 15; x *= 0x846CA68B; x ^= x >> 16; return x / (double)uint.MaxValue; }
        }
    }
}
