using System;
using System.Collections.Generic;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Shared conversion boundary from deterministic CAD-plan data into native ShipDocument Parts.
    /// Used by native procedural generation and the explicit legacy Blueprint importer; it has no
    /// dependency on Blueprint documents and never invents module or attachment semantics.
    /// </summary>
    public static class ParametricPartDocumentFactory
    {
        public static bool TryCreateMountedPart(string nodeId, string parentNodeId, string moduleId,
            int subSeed, bool locked, string sourceRole, ShipNodeKind nodeKind, NodePort port,
            PartTransformSpec sourceTransform, SurfaceAttachmentSpec sourceAttachment,
            PartPaintSpec paintSpec, PartId parentId, ParametricPartDefinition definition,
            PartOrigin origin, string provenanceTag, out Part part, out string error)
        {
            part = null;
            error = string.Empty;
            if (definition == null || !string.Equals(definition.ModuleId, moduleId, StringComparison.Ordinal))
            {
                error = "Exact ParametricPartCatalog definition does not match source ModuleId '" +
                    (moduleId ?? string.Empty) + "'.";
                return false;
            }

            PartTransformSpec transform = sourceTransform == null ? new PartTransformSpec() : sourceTransform.Clone();
            SurfaceAttachmentSpec attachment = sourceAttachment == null ? null : sourceAttachment.Clone();
            if (!ValidateTransformSpec(transform, out error)) return false;
            if (!ValidateSurfaceAttachment(attachment, out error)) return false;

            ParamBlock parameters = CreateParameters(moduleId, subSeed, paintSpec, transform, attachment);
            if (!ParametricPartDocumentParameters.TryCalculateSurfaceLocalTransform(parameters,
                transform.scaleMultiplier, out AssemblyTransform childTransform, out error)) return false;

            double theta = attachment.useHullSurfaceCoordinates
                ? Mathf.Repeat(attachment.hullSurfaceTheta, Mathf.PI * 2f) : 0d;
            double u = attachment.useHullSurfaceCoordinates ? Mathf.Clamp01(attachment.hullSurfaceUZ) : 0.5d;
            double v = attachment.useHullSurfaceCoordinates ? theta / (Math.PI * 2d) : 0.5d;
            var modelAttachment = new Attachment(AttachmentMode.OnSurface, faceTag: "cad_surface",
                u: u, v: v, normalOffset: attachment.embedDepth, alignment: Alignment.ToNormal);
            var childMountFrame = new SocketFrame3d(new Vector3d(0, 0, 0), Quaterniond.Identity);
            string prefix = string.IsNullOrWhiteSpace(provenanceTag) ? "generated" : provenanceTag.Trim();
            var tags = new List<string>
            {
                prefix, prefix + "-node:" + nodeId, prefix + "-parent-node:" + (parentNodeId ?? string.Empty),
                "source-role:" + (sourceRole ?? string.Empty), "source-kind:" + nodeKind,
                "source-port:" + port, "source-module:" + moduleId,
                "source-subseed:" + subSeed.ToString(System.Globalization.CultureInfo.InvariantCulture)
            };
            if (string.Equals(prefix, "legacy-blueprint", StringComparison.Ordinal))
            {
                // Keep the established importer provenance contract stable for existing projects.
                tags.Add("legacy-node:" + nodeId);
                tags.Add("legacy-parent-node:" + (parentNodeId ?? string.Empty));
                tags.Add("legacy-role:" + (sourceRole ?? string.Empty));
                tags.Add("legacy-kind:" + nodeKind);
                tags.Add("legacy-port:" + port);
                tags.Add("legacy-module:" + moduleId);
                tags.Add("legacy-subseed:" + subSeed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            part = new Part(StablePartId(nodeId), PartKind.Module, parentId, modelAttachment,
                new Transform3d(new Vector3d(childTransform.Position.x, childTransform.Position.y, childTransform.Position.z),
                    new Quaterniond(childTransform.Rotation.x, childTransform.Rotation.y,
                        childTransform.Rotation.z, childTransform.Rotation.w),
                    new Vector3d(transform.scaleMultiplier.x, transform.scaleMultiplier.y, transform.scaleMultiplier.z)),
                parameters, origin, locked, tags: tags, userLabel: definition.DisplayName,
                rootMountFrame: childMountFrame);
            return true;
        }

        public static bool ValidateTransformSpec(PartTransformSpec value, out string error)
        {
            error = string.Empty;
            if (value == null) { error = "PartTransformSpec is missing."; return false; }
            if (!Finite(value.scaleMultiplier) || value.scaleMultiplier.x < 0.01f || value.scaleMultiplier.y < 0.01f || value.scaleMultiplier.z < 0.01f ||
                value.scaleMultiplier.x > 20f || value.scaleMultiplier.y > 20f || value.scaleMultiplier.z > 20f ||
                !Finite(value.localOffset) || !Finite(value.localRotationEuler) ||
                !Finite(value.length) || value.length < 0.01f || value.length > 100f ||
                !Finite(value.width) || value.width < 0.01f || value.width > 100f ||
                !Finite(value.height) || value.height < 0.01f || value.height > 100f ||
                !Finite(value.curve) || value.curve < -2f || value.curve > 2f ||
                !Finite(value.taper) || value.taper < 0.05f || value.taper > 2f ||
                !Finite(value.roundness) || value.roundness < 0f || value.roundness > 1f ||
                !Finite(value.taperFront) || value.taperFront < 0.15f || value.taperFront > 2f ||
                !Finite(value.taperRear) || value.taperRear < 0.15f || value.taperRear > 2f ||
                !Finite(value.bulge) || value.bulge < -0.45f || value.bulge > 0.65f)
            {
                error = "PartTransformSpec contains non-finite values or values outside the exact generator ranges.";
                return false;
            }
            return true;
        }

        public static bool ValidateSurfaceAttachment(SurfaceAttachmentSpec value, out string error)
        {
            error = string.Empty;
            if (value == null) { error = "A typed SurfaceAttachmentSpec is required; no attachment default was invented."; return false; }
            if (value.mode != PartAttachmentMode.Surface)
            { error = "Only explicit Surface mounts are supported; socket IDs require the source parent's exact socket contract."; return false; }
            if (!Finite(value.parentLocalPoint) || !Finite(value.parentLocalNormal) || value.parentLocalNormal.sqrMagnitude < 1e-8f ||
                !Finite(value.localOffset) || !Finite(value.localRotationEuler) ||
                !Finite(value.mountFootprint.x) || !Finite(value.mountFootprint.y) || value.mountFootprint.x <= 0 || value.mountFootprint.y <= 0 ||
                !Finite(value.embedDepth) || value.embedDepth < 0 || value.embedDepth > 0.1f ||
                !Finite(value.hullSurfaceUZ) || value.hullSurfaceUZ < 0 || value.hullSurfaceUZ > 1 || !Finite(value.hullSurfaceTheta))
            {
                error = "SurfaceAttachmentSpec contains non-finite, zero-normal or out-of-range values.";
                return false;
            }
            return true;
        }

        public static ParamBlock CreateParameters(string moduleId, int subSeed, PartPaintSpec paint,
            PartTransformSpec transform, SurfaceAttachmentSpec attachment)
        {
            if (transform == null) throw new ArgumentNullException(nameof(transform));
            if (attachment == null) throw new ArgumentNullException(nameof(attachment));
            ParamBlock defaults = ParametricPartDocumentParameters.CreateDefault(moduleId);
            var values = new Dictionary<string, ParamValue>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, ParamValue> pair in defaults.Values) values.Add(pair.Key, pair.Value);
            values = new Dictionary<string, ParamValue>(values, StringComparer.Ordinal)
            {
                ["width"] = ParamValue.FromFloat(transform.width), ["height"] = ParamValue.FromFloat(transform.height),
                ["length"] = ParamValue.FromFloat(transform.length), ["curve"] = ParamValue.FromFloat(transform.curve),
                ["taper"] = ParamValue.FromFloat(transform.taper), ["roundness"] = ParamValue.FromFloat(transform.roundness),
                ["taperFront"] = ParamValue.FromFloat(transform.taperFront), ["taperRear"] = ParamValue.FromFloat(transform.taperRear),
                ["bulge"] = ParamValue.FromFloat(transform.bulge),
                ["partLocalOffset"] = ToParamVector(transform.localOffset),
                ["partLocalRotation"] = ToParamVector(transform.localRotationEuler),
                ["attachmentMode"] = ParamValue.FromString("Surface"),
                ["attachmentSlotId"] = ParamValue.FromString(attachment.slotId ?? string.Empty),
                ["attachmentPoint"] = ToParamVector(attachment.parentLocalPoint),
                ["attachmentNormal"] = ToParamVector(attachment.parentLocalNormal),
                ["attachmentLocalOffset"] = ToParamVector(attachment.localOffset),
                ["attachmentLocalRotation"] = ToParamVector(attachment.localRotationEuler),
                ["attachmentFootprint"] = ParamValue.FromVector2(new Vector2d(attachment.mountFootprint.x, attachment.mountFootprint.y)),
                ["attachmentEmbedDepth"] = ParamValue.FromFloat(attachment.embedDepth),
                ["attachmentMirrorAcrossX"] = ParamValue.FromBoolean(attachment.mirrorAcrossX),
                ["attachmentSymmetryPairId"] = ParamValue.FromString(attachment.symmetryPairId ?? string.Empty),
                ["attachmentUseHullSurfaceCoordinates"] = ParamValue.FromBoolean(attachment.useHullSurfaceCoordinates),
                ["attachmentHullSurfaceUZ"] = ParamValue.FromFloat(attachment.hullSurfaceUZ),
                ["attachmentHullSurfaceTheta"] = ParamValue.FromFloat(attachment.hullSurfaceTheta),
                ["sourceSubSeed"] = ParamValue.FromInteger(subSeed)
            };
            if (paint != null)
            {
                values["hasPaintSpec"] = ParamValue.FromBoolean(true);
                values["paintEnabled"] = ParamValue.FromBoolean(paint.enabled);
                values["paintBaseColor"] = ParamValue.FromColor(ToParamColor(paint.baseColor));
                values["paintCoatColor"] = ParamValue.FromColor(ToParamColor(paint.coatColor));
                values["paintDetailColor"] = ParamValue.FromColor(ToParamColor(paint.detailColor));
                values["paintFinish"] = ParamValue.FromString(paint.finish.ToString());
                values["paintPattern"] = ParamValue.FromString(paint.pattern.ToString());
                values["paintCoatAmount"] = ParamValue.FromFloat(paint.coatAmount);
            }
            return new ParamBlock(ParametricPartDocumentParameters.SchemaId, values);
        }

        public static PartId StablePartId(string sourceNodeId)
        {
            ulong a = 14695981039346656037UL;
            ulong b = 7809847782465536322UL;
            string value = sourceNodeId ?? string.Empty;
            for (int i = 0; i < value.Length; i++)
            {
                ulong c = value[i];
                a = (a ^ c) * 1099511628211UL;
                b = (b ^ (c + 0x9e3779b97f4a7c15UL)) * 14029467366897019727UL;
            }
            if (a == 0UL && b == 0UL) b = 1UL;
            return new PartId(a, b);
        }

        public static ParamValue ToParamVector(Vector3 value)
            => ParamValue.FromVector3(new Vector3d(value.x, value.y, value.z));

        public static ParamColor ToParamColor(Color value)
            => new ParamColor(value.r, value.g, value.b, value.a);

        private static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
        private static bool Finite(Vector2 value) => Finite(value.x) && Finite(value.y);
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
