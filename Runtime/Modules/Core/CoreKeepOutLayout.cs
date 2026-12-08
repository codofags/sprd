using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Shared keep-out volumes expressed in CoreChassis local coordinates. These describe
    /// occupied attachment regions, not permissions to intersect them. Surface-detail builders
    /// must place their geometry outside these volumes with a positive clearance.
    /// </summary>
    public static class CoreKeepOutLayout
    {
        public const float DefaultClearance = 0.035f;

        public static Bounds GetCockpitZone(ShipParameters p)
        {
            return GetCockpitZone(p, CoreArchitecture.LegacyKestrel);
        }

        public static Bounds GetCockpitZone(ShipParameters p, CoreArchitecture architecture)
        {
            return GetCockpitZone(p, architecture, 0.5f);
        }

        public static Bounds GetCockpitZone(ShipParameters p, CoreArchitecture architecture, float cockpitRailT)
        {
            RequireParameters(p);
            Vector3 deck = GetCockpitDeckPosition(p, architecture, cockpitRailT);
            // Enclose the largest supported CockpitAssembly variant, including its root coaming.
            float width = p.HullWidth * 0.59f;
            float length = p.HullLength * 0.26f;
            float height = p.HullHeight * 0.48f + Mathf.Max(p.ArmorThickness * 1.25f, p.HullHeight * 0.025f);
            return new Bounds(new Vector3(0f, deck.y + height * 0.5f, deck.z),
                new Vector3(width, height, length));
        }

        public static Vector3 GetCockpitDeckPosition(ShipParameters p, CoreArchitecture architecture)
        {
            return GetCockpitDeckPosition(p, architecture, 0.5f);
        }

        public static Vector3 GetCockpitDeckPosition(ShipParameters p,
            CoreArchitecture architecture, float cockpitRailT)
        {
            return GetCockpitDeckPosition(p, architecture, cockpitRailT, p == null ? 0f : p.HullWidth * .26f);
        }

        public static Vector3 GetCockpitDeckPosition(ShipParameters p,
            CoreArchitecture architecture, float cockpitRailT, float cockpitFootHalfWidth)
        {
            RequireParameters(p);
            return ShipLayoutBudget.GetCockpitDeckSocket(p, architecture,
                cockpitRailT, cockpitFootHalfWidth);
        }

        public static Bounds GetFrontFlangeZone(ShipParameters p)
        {
            RequireParameters(p);
            float depth = Mathf.Max(p.ArmorThickness * 2f, 0.08f);
            return new Bounds(new Vector3(0f, 0f, p.HullLength * 0.5f - depth * 0.5f),
                new Vector3(p.HullWidth * 1.2f, p.HullHeight * 1.2f, depth));
        }

        public static Bounds GetRearFlangeZone(ShipParameters p)
        {
            RequireParameters(p);
            float depth = Mathf.Max(p.ArmorThickness * 2f, 0.08f);
            return new Bounds(new Vector3(0f, 0f, -p.HullLength * 0.5f + depth * 0.5f),
                new Vector3(p.HullWidth * 1.2f, p.HullHeight * 1.2f, depth));
        }

        public static Bounds GetTailMountZone(ShipParameters p)
        {
            RequireParameters(p);
            ShipTailZone tail = ShipLayoutBudget.GetTailZone(p);
            return new Bounds(new Vector3(0f, 0f, (tail.AftZ + tail.RootZ) * 0.5f),
                new Vector3(p.HullWidth, p.HullHeight * 1.1f, tail.Chord + .04f));
        }

        public static Bounds GetWingRootZone(ShipParameters p, bool right)
        {
            return GetWingRootZone(p, right, CoreArchitecture.LegacyKestrel);
        }

        public static Bounds GetWingRootZone(ShipParameters p, bool right, CoreArchitecture architecture)
        {
            return GetWingRootZone(p, right, architecture, true, 0.5f, 0.5f);
        }

        public static Bounds GetWingRootZone(ShipParameters p, bool right, CoreArchitecture architecture,
            bool includeSidePods, float sidePodRailT, float wingRailT)
        {
            RequireParameters(p);
            float wingY = architecture == CoreArchitecture.VerticalBWing ? p.HullHeight * .18f : 0f;
            float podZ = includeSidePods ? ShipLayoutBudget.GetSidePodRootStation(p, sidePodRailT) : 0f;
            float wingZ = ShipLayoutBudget.GetWingRootStation(p, architecture,
                includeSidePods, podZ, wingRailT);
            float rootZ = wingZ - p.WingRootChord * .5f;
            float embed = Mathf.Clamp(p.ArmorThickness * .35f,
                SidePodAssembly.CoreClearanceMinimum, .04f);
            float rootHalf = Mathf.Max(p.ArmorThickness * 1.25f, p.WingRootChord * .055f) * 1.72f * 1.28f;
            float minWall, maxWall;
            bool hasWall = ShipLayoutBudget.TryGetSideWallRange(p, architecture, rootZ,
                rootZ + p.WingRootChord * .65f, wingY - rootHalf, wingY + rootHalf,
                out minWall, out maxWall);
            if (!hasWall || minWall <= embed)
                throw new InvalidOperationException("Wing keep-out zone does not lie on a physical Core wall.");
            float socketX = minWall - embed;
            float socketDepth = Mathf.Max(p.ArmorThickness * 2f, .08f);
            float chordZone = p.WingRootChord * 1.42f + Mathf.Abs(p.WingSweep) * p.WingSpan * 1.64f +
                p.HullLength * .07f;
            float vertical = p.HullHeight * .5f + p.ArmorThickness + p.HullHeight * .18f + .05f;
            float contactSpan = Mathf.Max(.12f, socketDepth * 2f + .10f);
            Vector3 center = new Vector3((right ? 1f : -1f) * socketX,
                wingY, rootZ + p.WingRootChord * .25f);
            return new Bounds(center, new Vector3(Mathf.Max(contactSpan, maxWall - minWall + .04f), vertical * 2f, chordZone));
        }

        public static Bounds GetSidePodZone(ShipParameters p, bool right)
        {
            return GetSidePodZone(p, right, CoreArchitecture.LegacyKestrel, true);
        }

        public static Bounds GetSidePodZone(ShipParameters p, bool right,
            CoreArchitecture architecture, bool includeWings)
        {
            return GetSidePodZone(p, right, architecture, includeWings, 0.5f);
        }

        public static Bounds GetSidePodZone(ShipParameters p, bool right,
            CoreArchitecture architecture, bool includeWings, float sidePodRailT)
        {
            RequireParameters(p);
            float length = SidePodAssembly.GetMaximumLongitudinalLength(p);
            float maxPodHalfWidth = SidePodAssembly.GetMaximumLateralHalfExtent(p);
            float maxPodGeometryHalfWidth = maxPodHalfWidth - 0.01f;
            float maxPodHalfHeight = SidePodAssembly.GetMaximumVerticalHalfExtent(p);
            float podZ = ShipLayoutBudget.GetSidePodRootStation(p, sidePodRailT);
            float embed = Mathf.Clamp(p.ArmorThickness * .35f,
                SidePodAssembly.CoreClearanceMinimum, .04f);
            float minWall, maxWall;
            if (!ShipLayoutBudget.TryGetSideWallRange(p, architecture, podZ, podZ + length,
                -maxPodHalfHeight, maxPodHalfHeight, out minWall, out maxWall))
                throw new InvalidOperationException("SidePod keep-out zone does not intersect a physical Core wall.");
            // Centre on the visible mesh, not its extra 1 cm clearance padding.
            float centreX = minWall + maxPodGeometryHalfWidth - embed;
            // World envelope: X is the nacelle lateral half-width, Y its height,
            // Z is its forward-extending [root, root+length] longitudinal span.
            return new Bounds(new Vector3((right ? 1f : -1f) * centreX,
                    0f, podZ + length * .5f),
                new Vector3(maxPodHalfWidth * 2f, maxPodHalfHeight * 2f,
                    length + 0.03f));
        }

        public static IList<Bounds> GetAll(ShipParameters p)
        {
            return GetAll(p, CoreArchitecture.LegacyKestrel);
        }

        public static IList<Bounds> GetAll(ShipParameters p, CoreArchitecture architecture)
        {
            return GetAll(p, architecture, true);
        }

        public static IList<Bounds> GetAll(ShipParameters p, CoreArchitecture architecture, bool includeWings)
        {
            return GetAll(p, architecture, includeWings, 0.5f);
        }

        public static IList<Bounds> GetAll(ShipParameters p, CoreArchitecture architecture,
            bool includeWings, float cockpitRailT)
        {
            return GetAll(p, architecture, includeWings, new ShipLayoutSeedHandles
            { CockpitRailT = cockpitRailT, SidePodRailT = 0.5f, WingRailT = 0.5f });
        }

        public static IList<Bounds> GetAll(ShipParameters p, CoreArchitecture architecture,
            bool includeWings, ShipLayoutSeedHandles handles)
        {
            return GetAll(p, architecture, includeWings, true, handles);
        }

        public static IList<Bounds> GetAll(ShipParameters p, CoreArchitecture architecture,
            bool includeWings, bool includeSidePods, ShipLayoutSeedHandles handles)
        {
            return GetAll(p, architecture, includeWings, includeSidePods, true, handles);
        }

        public static IList<Bounds> GetAll(ShipParameters p, CoreArchitecture architecture,
            bool includeWings, bool includeSidePods, bool includeTail, ShipLayoutSeedHandles handles)
        {
            RequireParameters(p);
            if (architecture == CoreArchitecture.OrbitalSaucer)
            {
                // The disk has no fore/aft bulkheads, wing-root rail or TailZone. Only the
                // centre bridge occupies the dorsal keep-out layer; radial attachments are
                // authored as explicit surface parts and validated through their own sockets.
                return new List<Bounds>
                {
                    GetCockpitZone(p, architecture, handles.CockpitRailT)
                }.AsReadOnly();
            }
            List<Bounds> zones = new List<Bounds>
            {
                GetCockpitZone(p, architecture, handles.CockpitRailT), GetFrontFlangeZone(p),
                GetRearFlangeZone(p)
            };
            if (includeTail) zones.Add(GetTailMountZone(p));
            if (includeSidePods)
            {
                zones.Add(GetSidePodZone(p, true, architecture, includeWings, handles.SidePodRailT));
                zones.Add(GetSidePodZone(p, false, architecture, includeWings, handles.SidePodRailT));
            }
            if (includeWings)
            {
                zones.Add(GetWingRootZone(p, true, architecture, includeSidePods, handles.SidePodRailT, handles.WingRailT));
                zones.Add(GetWingRootZone(p, false, architecture, includeSidePods, handles.SidePodRailT, handles.WingRailT));
            }
            return zones.AsReadOnly();
        }

        public static bool IsClear(Bounds candidate, IList<Bounds> keepOutZones, float clearance = DefaultClearance)
        {
            if (keepOutZones == null) throw new ArgumentNullException(nameof(keepOutZones));
            if (clearance < 0f || float.IsNaN(clearance) || float.IsInfinity(clearance))
                throw new ArgumentOutOfRangeException(nameof(clearance));
            candidate.Expand(clearance * 2f);
            for (int i = 0; i < keepOutZones.Count; i++)
                if (candidate.Intersects(keepOutZones[i])) return false;
            return true;
        }

        private static void RequireParameters(ShipParameters p)
        {
            if (p == null) throw new ArgumentNullException(nameof(p));
        }
    }
}
