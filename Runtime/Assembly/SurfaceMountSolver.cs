using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Converts mesh ray hits into stable parent-local surface attachment records and socket frames.</summary>
    public static class SurfaceMountSolver
    {
        public static bool TryCreateAttachment(MeshFilter surface, Transform parentNodeTransform, Ray worldRay,
            out SurfaceAttachmentSpec attachment, float maxDistance = 10000f, float embedDepth = 0.02f,
            Vector2? mountFootprint = null)
        {
            attachment = null;
            if (surface == null || parentNodeTransform == null) return false;
            SurfaceHit hit;
            if (!SurfaceQueryService.TryRaycast(surface, worldRay, out hit, maxDistance, true)) return false;
            Vector3 localPoint = parentNodeTransform.InverseTransformPoint(hit.Point);
            Vector3 localNormal = parentNodeTransform.localToWorldMatrix.transpose.MultiplyVector(hit.Normal).normalized;
            if (localNormal.sqrMagnitude < 1e-8f) return false;
            attachment = new SurfaceAttachmentSpec
            {
                mode = PartAttachmentMode.Surface,
                parentLocalPoint = localPoint,
                parentLocalNormal = localNormal,
                embedDepth = Mathf.Clamp(embedDepth, 0f, 0.1f),
                mountFootprint = mountFootprint ?? new Vector2(0.24f, 0.24f)
            };
            return true;
        }

        public static bool TryCreateHullAttachment(HullFormEnvelope envelope, Vector3 parentLocalPoint,
            out SurfaceAttachmentSpec attachment, float embedDepth = 0.02f, Vector2? mountFootprint = null)
        {
            attachment = null;
            if (envelope == null) return false;
            float uZ;
            if (!envelope.TryLocalZToNormalized(parentLocalPoint.z, out uZ)) return false;
            HullFormSectionSample section = envelope.SampleSectionNormalized(uZ);
            Vector2 offset = new Vector2(parentLocalPoint.x, parentLocalPoint.y - section.CenterY);
            if (offset.sqrMagnitude < 1e-8f) return false;
            float theta = Mathf.Atan2(offset.y, offset.x);
            HullFormSurfaceSample sample;
            if (!envelope.TryEvaluateSurface(uZ, theta, out sample)) return false;
            // Store the measured local point for immediate use and normalized coordinates for
            // future re-projection when the Core dimensions or section profile changes.
            attachment = new SurfaceAttachmentSpec
            {
                mode = PartAttachmentMode.Surface,
                parentLocalPoint = sample.Position,
                parentLocalNormal = sample.Normal,
                embedDepth = Mathf.Clamp(embedDepth, 0f, .1f),
                mountFootprint = mountFootprint ?? new Vector2(.24f, .24f),
                useHullSurfaceCoordinates = true,
                hullSurfaceUZ = uZ,
                hullSurfaceTheta = theta
            };
            return true;
        }

        public static SocketFrame CreateHostFrame(SurfaceAttachmentSpec attachment)
        {
            if (attachment == null) throw new System.ArgumentNullException(nameof(attachment));
            Vector3 normal = attachment.parentLocalNormal.normalized;
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.forward, normal);
            Vector3 point = attachment.parentLocalPoint - normal * Mathf.Clamp(attachment.embedDepth, 0f, 0.1f) + attachment.localOffset;
            return SocketFrame.FromForward(point, normal, up);
        }

        public static SurfaceAttachmentSpec MirrorAcrossX(SurfaceAttachmentSpec source)
        {
            return source == null ? null : source.MirroredX();
        }
    }
}
