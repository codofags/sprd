using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace SporeShipCreator
{
    /// <summary>Creates a scene object for one conformal, atlas-backed surface decal.</summary>
    public static class ShipDecalBuilder
    {
        public static GameObject Create(MeshFilter target, Transform projector,
            ShipMaterialSet materialSet, ShipDecalType decalType, Vector2 size, float depth,
            string objectName = null, float normalOffset = 0.0008f, bool flipU = true)
        {
            if (target == null) throw new ArgumentNullException(nameof(target));
            if (projector == null) throw new ArgumentNullException(nameof(projector));
            if (materialSet == null) throw new ArgumentNullException(nameof(materialSet));
            Material material = materialSet.Get(ShipMaterialRole.Decal);
            if (material == null) throw new InvalidOperationException("Material set has no Decal material.");

            Rect atlasRect = ShipDecalAtlas.GetTileRect(decalType);
            DecalProjectionResult projection = DecalProjector.Project(target, projector, size, depth,
                normalOffset, true, flipU, atlasRect);
            if (!projection.HasGeometry)
            {
                if (projection.Mesh != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(projection.Mesh);
                    else UnityEngine.Object.DestroyImmediate(projection.Mesh);
                }
                return null;
            }

            GameObject decal = new GameObject(string.IsNullOrEmpty(objectName)
                ? "ShipDecal_" + decalType
                : objectName);
            try
            {
                decal.transform.SetParent(target.transform, false);
                decal.transform.localPosition = Vector3.zero;
                decal.transform.localRotation = Quaternion.identity;
                decal.transform.localScale = Vector3.one;

                MeshFilter filter = decal.AddComponent<MeshFilter>();
                MeshRenderer renderer = decal.AddComponent<MeshRenderer>();
                GeneratedShipDecal owner = decal.AddComponent<GeneratedShipDecal>();
                decal.AddComponent<ShipRenderLayerMarker>();

                filter.sharedMesh = projection.Mesh;
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                owner.SetOwnedMesh(projection.Mesh);
                return decal;
            }
            catch
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(decal);
                else UnityEngine.Object.DestroyImmediate(decal);
                if (projection.Mesh != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(projection.Mesh);
                    else UnityEngine.Object.DestroyImmediate(projection.Mesh);
                }
                throw;
            }
        }
    }
}
