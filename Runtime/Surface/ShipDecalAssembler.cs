using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Places deterministic conformal industrial markings on major upper ship surfaces.</summary>
    public static class ShipDecalAssembler
    {
        public static int Build(GameObject shipRoot, ShipBlueprintV6 blueprint)
        {
            if (shipRoot == null) throw new ArgumentNullException(nameof(shipRoot));
            if (blueprint == null || blueprint.DNA == null) throw new ArgumentNullException(nameof(blueprint));
            ShipMaterialSet materials = ShipMaterialLibrary.GetOrCreate(blueprint.DNA.PaletteId, blueprint.DNA.Seed);
            MeshFilter[] filters = shipRoot.GetComponentsInChildren<MeshFilter>(true);
            int created = 0;
            Transform decalRoot = shipRoot.transform.Find("Ship_Decals");
            if (decalRoot == null)
            {
                GameObject decalContainer = new GameObject("Ship_Decals");
                decalRoot = decalContainer.transform;
                decalRoot.SetParent(shipRoot.transform, false);
            }
            HashSet<string> placedGroups = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter filter = filters[i];
                if (filter == null || filter.sharedMesh == null || filter.GetComponent<GeneratedShipDecal>() != null) continue;
                string name = filter.name;
                string group;
                if (name.IndexOf("Wing_MainShell", StringComparison.OrdinalIgnoreCase) >= 0) group = "wing:" + (name.IndexOf("Right", StringComparison.OrdinalIgnoreCase) >= 0 ? "right" : "left");
                else if (name.IndexOf("CoreChassis_Hull", StringComparison.OrdinalIgnoreCase) >= 0) group = "hull";
                else if (name.IndexOf("SidePod_Shell", StringComparison.OrdinalIgnoreCase) >= 0) group = "pod:" + name;
                else if (name.IndexOf("Nose", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    name.IndexOf("Canopy", StringComparison.OrdinalIgnoreCase) < 0) group = "nose";
                else if (blueprint.DNA.AssemblyMode == ShipAssemblyMode.SporeFreeform &&
                    ((filter.transform.parent != null &&
                      (filter.transform.parent.name.IndexOf("body.", StringComparison.OrdinalIgnoreCase) >= 0 ||
                       filter.transform.parent.name.IndexOf("wing.", StringComparison.OrdinalIgnoreCase) >= 0)) ||
                     name.IndexOf("Body", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     name.IndexOf("Saucer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     name.IndexOf("Wing", StringComparison.OrdinalIgnoreCase) >= 0)) group = "freeform:" + name;
                else if (name.IndexOf("Core_OrbitalSaucer_PrimaryArmor", StringComparison.OrdinalIgnoreCase) >= 0) group = "orbital-saucer";
                else continue;
                if (!placedGroups.Add(group)) continue;

                MeshRenderer renderer = filter.GetComponent<MeshRenderer>();
                if (renderer == null || renderer.bounds.size.sqrMagnitude < 0.16f) continue;
                Bounds bounds = renderer.bounds;
                Vector3 origin = bounds.center + Vector3.up * (bounds.extents.y + 0.08f);
                SurfaceHit hit;
                if (!SurfaceQueryService.TryRaycast(filter, new Ray(origin, Vector3.down), out hit,
                    bounds.size.y + 0.5f, true)) continue;
                if (hit.Normal.y < 0.48f) continue;

                SeedContext random = SeedContext.FromSeed(blueprint.DNA.Seed).CreateSubstream("ship-decals", group);
                ShipDecalType type = ResolveType(group, random.NextInt(0, 12));
                Vector3 up = Vector3.ProjectOnPlane(Vector3.forward, hit.Normal);
                if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.right, hit.Normal);
                Quaternion rotation = Quaternion.LookRotation(-hit.Normal, up.normalized);
                GameObject projector = new GameObject("TempDecalProjector_" + group);
                try
                {
                    projector.transform.position = hit.Point + hit.Normal * 0.025f;
                    projector.transform.rotation = rotation;
                    float width = Mathf.Clamp(Mathf.Max(bounds.size.x, bounds.size.z) * 0.22f, 0.22f, 1.15f);
                    float height = Mathf.Clamp(Mathf.Min(bounds.size.x, bounds.size.z) * 0.20f, 0.12f, 0.62f);
                    GameObject decal = ShipDecalBuilder.Create(filter, projector.transform, materials, type,
                        new Vector2(width, height), Mathf.Max(0.10f, bounds.extents.y * 2f + 0.08f),
                        "ShipDecal_" + group.Replace(':', '_'), 0.0012f, true);
                    if (decal != null)
                    {
                        decal.transform.SetParent(decalRoot, true);
                        MeshRenderer decalRenderer = decal.GetComponent<MeshRenderer>();
                        if (decalRenderer != null)
                        {
                            decalRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                            decalRenderer.receiveShadows = false;
                        }
                        created++;
                    }
                }
                finally
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(projector);
                    else UnityEngine.Object.DestroyImmediate(projector);
                }
            }
            return created;
        }

        private static ShipDecalType ResolveType(string group, int index)
        {
            if (group.StartsWith("wing", StringComparison.Ordinal))
                return index % 3 == 0 ? ShipDecalType.FactionRoundel : index % 3 == 1 ? ShipDecalType.TacticalBars : ShipDecalType.SerialStencil;
            if (group == "hull") return ShipDecalType.MaintenanceStamp;
            if (group == "nose") return ShipDecalType.DirectionArrow;
            return index % 2 == 0 ? ShipDecalType.HazardStripes : ShipDecalType.ServiceMark;
        }
    }
}
