using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum ShipPartCategory
    {
        Bodies = 0, Cockpits = 1, Space = 2, AirAndFins = 3,
        Weaponry = 4, Effects = 5, Details = 6,
        RingsAndLobes = Space, Wings = AirAndFins, Engines = Effects, DetailsAndWeapons = Weaponry
    }
    internal enum ShipPartShape
    {
        Saucer, Capsule, TwinBoom, Wedge, Ovoid, Sphere, Cylinder,
        Halo, Mandible, Collar, TrussWing, CrescentWing, BridgeTower, LightPortal,
        ShockThruster, IonCluster, RadarDish, BranchedAntenna, CowlIntake, TwinTurret,
        Porthole, SensorPylon, MiniThruster, HardpointClamp, RadiatorFin, BowShield, CommsArray,
        CockpitDome, KeelLoft, ForebodyLoft, AftbodyLoft, NacelleLoft,
        DorsalHullLoft, VentralKeelLoft, TailBoomLoft
    }

    public sealed class ParametricPartDefinition
    {
        public string ModuleId { get; private set; }
        public string DisplayName { get; private set; }
        public ShipPartCategory Category { get; private set; }
        internal ShipPartShape Shape { get; private set; }
        public Vector3 DefaultDimensions { get; private set; }
        internal ParametricPartDefinition(string id, string name, ShipPartCategory category, ShipPartShape shape, Vector3 dimensions)
        { ModuleId = id; DisplayName = name; Category = category; Shape = shape; DefaultDimensions = dimensions; }
    }

    /// <summary>Stable catalogue of built-in freeform CAD parts. IDs are serialization-safe and versioned.</summary>
    public static class ParametricPartCatalog
    {
        private static readonly List<ParametricPartDefinition> all = new List<ParametricPartDefinition>
        {
            D("body.saucer.v1", "Saucer / UFO body", ShipPartCategory.Bodies, ShipPartShape.Saucer, new Vector3(2.8f, 0.42f, 2.8f)),
            D("body.capsule.stepped.v1", "Stepped capsule", ShipPartCategory.Bodies, ShipPartShape.Capsule, new Vector3(1.0f, 1.0f, 2.8f)),
            D("body.twin-boom.v1", "Twin-boom frame", ShipPartCategory.Bodies, ShipPartShape.TwinBoom, new Vector3(3.2f, 0.85f, 2.6f)),
            D("body.wedge.stealth.v1", "Stealth wedge", ShipPartCategory.Bodies, ShipPartShape.Wedge, new Vector3(2.8f, 0.42f, 2.2f)),
            D("body.ovoidspheric.v1", "Ovoid / onion hull", ShipPartCategory.Bodies, ShipPartShape.Ovoid, new Vector3(2.0f, 1.5f, 3.0f)),
            D("body.sphere.v1", "Spherical hull", ShipPartCategory.Bodies, ShipPartShape.Sphere, new Vector3(1.8f, 1.8f, 1.8f)),
            D("body.cylinder-capsule.v1", "Cylindrical capsule", ShipPartCategory.Bodies, ShipPartShape.Cylinder, new Vector3(1.4f, 1.4f, 3.0f)),
            D("body.keel-aerodynamic.v1", "Aerodynamic structural keel", ShipPartCategory.Bodies, ShipPartShape.KeelLoft, new Vector3(3.15f, 1.05f, 4.65f)),
            D("body.forebody-knife.v1", "Raked forebody", ShipPartCategory.Bodies, ShipPartShape.ForebodyLoft, new Vector3(1.95f, .78f, 2.75f)),
            D("body.aft-engine-block.v1", "Stepped aft engine block", ShipPartCategory.Bodies, ShipPartShape.AftbodyLoft, new Vector3(2.55f, 1.16f, 2.35f)),
            D("body.nacelle-streamlined.v1", "Streamlined side nacelle", ShipPartCategory.Bodies, ShipPartShape.NacelleLoft, new Vector3(1.08f, .82f, 3.35f)),
            D("body.dorsal-command.v1", "Dorsal command hull", ShipPartCategory.Bodies, ShipPartShape.DorsalHullLoft, new Vector3(1.45f, .96f, 1.72f)),
            D("body.ventral-keel.v1", "Ventral keel pod", ShipPartCategory.Bodies, ShipPartShape.VentralKeelLoft, new Vector3(1.85f, .66f, 2.55f)),
            D("body.tail-boom.v1", "Tapered tail boom", ShipPartCategory.Bodies, ShipPartShape.TailBoomLoft, new Vector3(.78f, .62f, 2.95f)),
            D("ring.warp-halo.v1", "Warp halo ring", ShipPartCategory.Space, ShipPartShape.Halo, new Vector3(2.2f, 0.22f, 2.2f)),
            D("lobe.curved-mandible.v1", "Curved mandible", ShipPartCategory.Space, ShipPartShape.Mandible, new Vector3(0.42f, 0.38f, 1.8f)),
            D("ring.collar-clamp.v1", "Collar clamp", ShipPartCategory.Space, ShipPartShape.Collar, new Vector3(0.85f, 0.85f, 0.22f)),
            D("wing.truss-shield.v1", "Truss shield wing", ShipPartCategory.AirAndFins, ShipPartShape.TrussWing, new Vector3(2.3f, 0.16f, 1.5f)),
            D("wing.curved-crescent.v1", "Curved crescent wing", ShipPartCategory.AirAndFins, ShipPartShape.CrescentWing, new Vector3(2.4f, 0.14f, 1.5f)),
            D("cockpit.bridge-tower.v1", "Bridge tower", ShipPartCategory.Cockpits, ShipPartShape.BridgeTower, new Vector3(0.72f, 0.9f, 1.1f)),
            D("cockpit.bubble-dome.v1", "Round cockpit dome", ShipPartCategory.Cockpits, ShipPartShape.CockpitDome, new Vector3(0.92f, 0.58f, 0.92f)),
            D("detail.light-portal.v1", "Light portal / porthole", ShipPartCategory.Details, ShipPartShape.LightPortal, new Vector3(0.52f, 0.52f, 0.18f)),
            D("engine.shock-thruster.v1", "Shock thruster", ShipPartCategory.Effects, ShipPartShape.ShockThruster, new Vector3(0.9f, 0.9f, 1.15f)),
            D("engine.ion-cluster.v1", "Ion cluster", ShipPartCategory.Effects, ShipPartShape.IonCluster, new Vector3(1.25f, 0.85f, 0.9f)),
            D("detail.dish-radar.v1", "Radar dish", ShipPartCategory.Details, ShipPartShape.RadarDish, new Vector3(0.9f, 0.3f, 0.9f)),
            D("detail.branched-antenna.v1", "Branched antenna", ShipPartCategory.Details, ShipPartShape.BranchedAntenna, new Vector3(0.65f, 1.25f, 0.65f)),
            D("detail.cowl-intake.v1", "Cowl intake", ShipPartCategory.Details, ShipPartShape.CowlIntake, new Vector3(0.8f, 0.5f, 0.9f)),
            D("detail.turret-twin.v1", "Twin turret", ShipPartCategory.Weaponry, ShipPartShape.TwinTurret, new Vector3(0.8f, 0.55f, 0.85f)),
            D("detail.porthole.v1", "Porthole", ShipPartCategory.Details, ShipPartShape.Porthole, new Vector3(0.32f, 0.32f, 0.12f)),
            D("detail.sensor-pylon.v1", "Sensor pylon", ShipPartCategory.Details, ShipPartShape.SensorPylon, new Vector3(0.24f, 0.52f, 0.48f)),
            D("engine.mini-thruster.v1", "Mini thruster", ShipPartCategory.Effects, ShipPartShape.MiniThruster, new Vector3(0.42f, 0.42f, 0.56f)),
            D("detail.hardpoint-clamp.v1", "Hardpoint clamp", ShipPartCategory.Weaponry, ShipPartShape.HardpointClamp, new Vector3(0.46f, 0.32f, 0.52f)),
            D("detail.radiator-fin.v1", "Radiator fin array", ShipPartCategory.Details, ShipPartShape.RadiatorFin, new Vector3(1.0f, 0.65f, 0.7f)),
            D("detail.bow-shield.v1", "Bow shield", ShipPartCategory.Details, ShipPartShape.BowShield, new Vector3(1.1f, 0.25f, 1.0f)),
            D("detail.comms-array.v1", "Communications array", ShipPartCategory.Details, ShipPartShape.CommsArray, new Vector3(0.9f, 1.1f, 0.9f))
        };

        public static IReadOnlyList<ParametricPartDefinition> All { get { return all.AsReadOnly(); } }
        public static ParametricPartDefinition Find(string id)
        { for (int i = 0; i < all.Count; i++) if (string.Equals(all[i].ModuleId, id, StringComparison.Ordinal)) return all[i]; return null; }
        public static IReadOnlyList<ParametricPartDefinition> GetByCategory(ShipPartCategory category)
        { List<ParametricPartDefinition> result = new List<ParametricPartDefinition>(); for (int i = 0; i < all.Count; i++) if (all[i].Category == category) result.Add(all[i]); return result.AsReadOnly(); }

        /// <summary>Returns the true contact-plane footprint for a part at the supplied dimension multipliers.</summary>
        public static Vector2 GetMountFootprint(string moduleId, Vector3 dimensionMultipliers)
        {
            ParametricPartDefinition definition = Find(moduleId);
            if (definition == null) return new Vector2(.24f, .24f);
            Vector3 d = Vector3.Scale(definition.DefaultDimensions, new Vector3(
                Mathf.Max(.05f, dimensionMultipliers.x), Mathf.Max(.05f, dimensionMultipliers.y),
                Mathf.Max(.05f, dimensionMultipliers.z)));
            float w = d.x * .5f;
            float h = d.y * .5f;
            float radius;
            float tube;
            switch (definition.Shape)
            {
                case ShipPartShape.Saucer:
                    // The revolved saucer is a disk in its local XY mount plane.
                    return ClampFootprint(d.x, d.x);
                case ShipPartShape.Halo:
                    radius = Mathf.Max(w, h) * .74f;
                    tube = Mathf.Max(.025f, h * .12f);
                    return ClampFootprint((radius + tube) * 2f, (radius + tube) * 2f);
                case ShipPartShape.Collar:
                    radius = Mathf.Max(w, h) * .72f;
                    tube = Mathf.Min(w, h) * .12f;
                    return ClampFootprint((radius + tube) * 2f, (radius + tube) * 2f);
                case ShipPartShape.LightPortal:
                    radius = w * .64f;
                    tube = Mathf.Min(w, h) * .12f;
                    return ClampFootprint((radius + tube) * 2f, (radius + tube) * 2f);
                case ShipPartShape.Porthole:
                    radius = w * .68f;
                    tube = Mathf.Min(w, h) * .13f;
                    return ClampFootprint((radius + tube) * 2f, (radius + tube) * 2f);
                case ShipPartShape.RadarDish:
                    radius = w * .48f;
                    return ClampFootprint(radius * 2f, radius * 2f);
                case ShipPartShape.CommsArray:
                    radius = w * .45f;
                    return ClampFootprint(radius * 2f, radius * 2f);
                case ShipPartShape.BridgeTower:
                    // Its root flange is narrower than the canopy above it.
                    return ClampFootprint(d.x * .78f, d.y);
                case ShipPartShape.CockpitDome:
                    // The dome sits on a circular XY root flange at local Z=0.
                    return ClampFootprint(d.x, d.x);
                case ShipPartShape.BranchedAntenna:
                    // Sweeps run along local Z. Only the narrow shaft root contacts the host;
                    // using the full antenna height as a tangent footprint inflated the surface
                    // permission patch by more than an order of magnitude.
                    return ClampFootprint(Mathf.Max(.06f, d.x * .16f),
                        Mathf.Max(.08f, d.y * .10f));
                case ShipPartShape.IonCluster:
                    // The cluster's local Z nozzles are exhaust depth, not a surface footprint.
                    // Only the wide, shallow structural saddle contacts the host.
                    return ClampFootprint(d.x * 1.08f, d.y * .38f * 1.12f);
                case ShipPartShape.KeelLoft:
                    return ClampFootprint(d.x * .58f, d.y * .22f);
                case ShipPartShape.ForebodyLoft:
                    return ClampFootprint(d.x * .62f, d.y * .24f);
                case ShipPartShape.AftbodyLoft:
                    return ClampFootprint(d.x * .68f, d.y * .26f);
                case ShipPartShape.NacelleLoft:
                    return ClampFootprint(d.x * .58f, d.y * .22f);
                case ShipPartShape.DorsalHullLoft:
                case ShipPartShape.VentralKeelLoft:
                    return ClampFootprint(d.x * .64f, d.y * .24f);
                case ShipPartShape.TailBoomLoft:
                    return ClampFootprint(d.x * .52f, d.y * .22f);
                default:
                    return ClampFootprint(d.x * 1.08f, d.y * 1.12f);
            }
        }

        private static Vector2 ClampFootprint(float x, float y)
        { return new Vector2(Mathf.Clamp(x, .06f, 20f), Mathf.Clamp(y, .06f, 20f)); }

        private static ParametricPartDefinition D(string id, string name, ShipPartCategory category, ShipPartShape shape, Vector3 dimensions)
        { return new ParametricPartDefinition(id, name, category, shape, dimensions); }
    }
}
