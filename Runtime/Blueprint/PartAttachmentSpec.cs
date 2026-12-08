using System;
using UnityEngine;

namespace SporeShipCreator
{
    public enum PartAttachmentMode { Socket = 0, Surface = 1 }

    [Serializable]
    public sealed class PartTransformSpec
    {
        public Vector3 scaleMultiplier = Vector3.one;
        public Vector3 localOffset = Vector3.zero;
        public Vector3 localRotationEuler = Vector3.zero;
        [Min(0.01f)] public float length = 1f;
        [Min(0.01f)] public float width = 1f;
        [Min(0.01f)] public float height = 1f;
        [Range(-2f, 2f)] public float curve;
        [Range(0.05f, 2f)] public float taper = 1f; // legacy uniform taper control
        [Range(0f, 1f)] public float roundness = 1f;
        [Range(0.15f, 2f)] public float taperFront = 1f;
        [Range(0.15f, 2f)] public float taperRear = 1f;
        [Range(-0.45f, 0.65f)] public float bulge;

        public PartTransformSpec Clone()
        {
            return new PartTransformSpec { scaleMultiplier = scaleMultiplier, localOffset = localOffset,
                localRotationEuler = localRotationEuler, length = length, width = width, height = height,
                curve = curve, taper = taper, roundness = roundness, taperFront = taperFront,
                taperRear = taperRear, bulge = bulge };
        }

        public void Sanitize()
        {
            scaleMultiplier = new Vector3(ClampFinite(scaleMultiplier.x, 1f, .01f, 20f),
                ClampFinite(scaleMultiplier.y, 1f, .01f, 20f), ClampFinite(scaleMultiplier.z, 1f, .01f, 20f));
            localOffset = Finite(localOffset) ? localOffset : Vector3.zero;
            localRotationEuler = Finite(localRotationEuler) ? localRotationEuler : Vector3.zero;
            length = ClampFinite(length, 1f, 0.01f, 100f);
            width = ClampFinite(width, 1f, 0.01f, 100f);
            height = ClampFinite(height, 1f, 0.01f, 100f);
            curve = ClampFinite(curve, 0f, -2f, 2f);
            taper = ClampFinite(taper, 1f, 0.05f, 2f);
            roundness = ClampFinite(roundness, 1f, 0f, 1f);
            taperFront = ClampFinite(taperFront, 1f, 0.15f, 2f);
            taperRear = ClampFinite(taperRear, 1f, 0.15f, 2f);
            bulge = ClampFinite(bulge, 0f, -0.45f, 0.65f);
        }

        private static float ClampFinite(float value, float fallback, float min, float max)
        { return float.IsNaN(value) || float.IsInfinity(value) ? fallback : Mathf.Clamp(value, min, max); }
        private static bool Finite(Vector3 value)
        { return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z); }
        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }


    public enum PartPaintFinish { Enamel = 0, Metallic = 1, Matte = 2, Chrome = 3 }
    public enum PartPaintPattern { Solid = 0, Stripes = 1, Panels = 2, Camo = 3, Warning = 4 }

    [Serializable]
    public sealed class PartPaintSpec
    {
        public bool enabled;
        public Color baseColor = Color.white;
        public Color coatColor = new Color(0.12f, 0.16f, 0.20f, 1f);
        public Color detailColor = new Color(0.85f, 0.68f, 0.24f, 1f);
        public PartPaintFinish finish = PartPaintFinish.Enamel;
        public PartPaintPattern pattern = PartPaintPattern.Solid;
        [Range(0f, 1f)] public float coatAmount = 0.25f;

        public PartPaintSpec Clone()
        {
            return new PartPaintSpec { enabled = enabled, baseColor = baseColor, coatColor = coatColor,
                detailColor = detailColor, finish = finish, pattern = pattern, coatAmount = coatAmount };
        }

        public void Sanitize()
        {
            if (!Enum.IsDefined(typeof(PartPaintFinish), finish)) finish = PartPaintFinish.Enamel;
            if (!Enum.IsDefined(typeof(PartPaintPattern), pattern)) pattern = PartPaintPattern.Solid;
            if (!Finite(baseColor)) baseColor = Color.white;
            if (!Finite(coatColor)) coatColor = new Color(.12f, .16f, .20f, 1f);
            if (!Finite(detailColor)) detailColor = new Color(.85f, .68f, .24f, 1f);
            coatAmount = float.IsNaN(coatAmount) || float.IsInfinity(coatAmount) ? .25f : Mathf.Clamp01(coatAmount);
        }

        private static bool Finite(Color c)
        {
            return Finite(c.r) && Finite(c.g) && Finite(c.b) && Finite(c.a);
        }
        private static bool Finite(float v) { return !float.IsNaN(v) && !float.IsInfinity(v); }
    }

    [Serializable]
    public sealed class SurfaceAttachmentSpec
    {
        public PartAttachmentMode mode = PartAttachmentMode.Surface;
        public string slotId = string.Empty;
        public Vector3 parentLocalPoint;
        public Vector3 parentLocalNormal = Vector3.up;
        public Vector3 localOffset;
        public Vector3 localRotationEuler;
        // Small root-contact footprint in the child mount plane (local XY).
        // It limits the only parent/child intersection region for surface mounts.
        public Vector2 mountFootprint = new Vector2(0.24f, 0.24f);
        [Range(0f, 0.1f)] public float embedDepth = 0.02f;
        public bool mirrorAcrossX;
        public string symmetryPairId = string.Empty;
        // Optional canonical HullFormEnvelope coordinates. Older v1/v2 JSON does not contain
        // these fields and therefore retains its stored parentLocalPoint/normal unchanged.
        public bool useHullSurfaceCoordinates;
        [Range(0f, 1f)] public float hullSurfaceUZ = 0.5f;
        public float hullSurfaceTheta;

        public SurfaceAttachmentSpec Clone()
        {
            return new SurfaceAttachmentSpec { mode = mode, slotId = slotId,
                parentLocalPoint = parentLocalPoint, parentLocalNormal = parentLocalNormal,
                localOffset = localOffset, localRotationEuler = localRotationEuler, mountFootprint = mountFootprint,
                embedDepth = embedDepth, mirrorAcrossX = mirrorAcrossX, symmetryPairId = symmetryPairId,
                useHullSurfaceCoordinates = useHullSurfaceCoordinates, hullSurfaceUZ = hullSurfaceUZ,
                hullSurfaceTheta = hullSurfaceTheta };
        }

        public void Sanitize()
        {
            if (!FinitePositive(mountFootprint.x)) mountFootprint.x = 0.24f;
            if (!FinitePositive(mountFootprint.y)) mountFootprint.y = 0.24f;
            mountFootprint.x = Mathf.Clamp(mountFootprint.x, 0.02f, 20f);
            mountFootprint.y = Mathf.Clamp(mountFootprint.y, 0.02f, 20f);
            if (float.IsNaN(embedDepth) || float.IsInfinity(embedDepth)) embedDepth = 0.02f;
            embedDepth = Mathf.Clamp(embedDepth, 0f, 0.1f);
            if (float.IsNaN(hullSurfaceUZ) || float.IsInfinity(hullSurfaceUZ)) hullSurfaceUZ = 0.5f;
            hullSurfaceUZ = Mathf.Clamp01(hullSurfaceUZ);
            if (float.IsNaN(hullSurfaceTheta) || float.IsInfinity(hullSurfaceTheta)) hullSurfaceTheta = 0f;
            hullSurfaceTheta = Mathf.Repeat(hullSurfaceTheta, Mathf.PI * 2f);
        }

        private static bool FinitePositive(float value)
        { return !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f; }

        public SurfaceAttachmentSpec MirroredX()
        {
            SurfaceAttachmentSpec copy = Clone();
            copy.parentLocalPoint.x = -copy.parentLocalPoint.x;
            copy.parentLocalNormal.x = -copy.parentLocalNormal.x;
            if (copy.useHullSurfaceCoordinates)
                copy.hullSurfaceTheta = Mathf.Repeat(Mathf.PI - copy.hullSurfaceTheta, Mathf.PI * 2f);
            copy.localOffset.x = -copy.localOffset.x;
            copy.localRotationEuler = new Vector3(copy.localRotationEuler.x,
                -copy.localRotationEuler.y, -copy.localRotationEuler.z);
            return copy;
        }
    }
}
