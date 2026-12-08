using System;
using System.Collections.Generic;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Creates native ShipDocument parameter blocks for exact versioned CAD catalogue entries.</summary>
    public static class ParametricPartDocumentParameters
    {
        public const string SchemaId = "module.parametric-part.v1";

        public static ParamBlock CreateDefault(string moduleId)
        {
            if (ParametricPartCatalog.Find(moduleId) == null)
                throw new ArgumentException("Unknown ParametricPartCatalog ModuleId '" + moduleId + "'.", nameof(moduleId));
            var values = new Dictionary<string, ParamValue>(StringComparer.Ordinal)
            {
                ["moduleId"] = ParamValue.FromString(moduleId),
                ["width"] = ParamValue.FromFloat(1), ["height"] = ParamValue.FromFloat(1), ["length"] = ParamValue.FromFloat(1),
                ["curve"] = ParamValue.FromFloat(0), ["taper"] = ParamValue.FromFloat(1),
                ["roundness"] = ParamValue.FromFloat(1), ["taperFront"] = ParamValue.FromFloat(1),
                ["taperRear"] = ParamValue.FromFloat(1), ["bulge"] = ParamValue.FromFloat(0),
                ["partLocalOffset"] = ParamValue.FromVector3(new Vector3d(0, 0, 0)),
                ["partLocalRotation"] = ParamValue.FromVector3(new Vector3d(0, 0, 0)),
                ["attachmentMode"] = ParamValue.FromString("Surface"), ["attachmentSlotId"] = ParamValue.FromString(string.Empty),
                ["attachmentPoint"] = ParamValue.FromVector3(new Vector3d(0, 0, 0)),
                ["attachmentNormal"] = ParamValue.FromVector3(new Vector3d(0, 1, 0)),
                ["attachmentLocalOffset"] = ParamValue.FromVector3(new Vector3d(0, 0, 0)),
                ["attachmentLocalRotation"] = ParamValue.FromVector3(new Vector3d(0, 0, 0)),
                ["attachmentFootprint"] = ParamValue.FromVector2(new Vector2d(0.24, 0.24)),
                ["attachmentEmbedDepth"] = ParamValue.FromFloat(0.02),
                ["attachmentMirrorAcrossX"] = ParamValue.FromBoolean(false),
                ["attachmentSymmetryPairId"] = ParamValue.FromString(string.Empty),
                ["attachmentUseHullSurfaceCoordinates"] = ParamValue.FromBoolean(false),
                ["attachmentHullSurfaceUZ"] = ParamValue.FromFloat(0.5),
                ["attachmentHullSurfaceTheta"] = ParamValue.FromFloat(0),
                ["sourceSubSeed"] = ParamValue.FromInteger(0),
                ["hasPaintSpec"] = ParamValue.FromBoolean(false), ["paintEnabled"] = ParamValue.FromBoolean(false),
                ["paintBaseColor"] = ParamValue.FromColor(new ParamColor(1, 1, 1, 1)),
                ["paintCoatColor"] = ParamValue.FromColor(new ParamColor(0.12, 0.16, 0.20, 1)),
                ["paintDetailColor"] = ParamValue.FromColor(new ParamColor(0.85, 0.68, 0.24, 1)),
                ["paintFinish"] = ParamValue.FromString("Enamel"), ["paintPattern"] = ParamValue.FromString("Solid"),
                ["paintCoatAmount"] = ParamValue.FromFloat(0.25)
            };
            return new ParamBlock(SchemaId, values);
        }

        /// <summary>
        /// Resolves the canonical local TRS for a surface-mounted catalog part. This is intentionally
        /// shared by the native editor, Blueprint importer and assembly adapter so parameter edits
        /// cannot make preview transforms diverge from the assembly graph.
        /// </summary>
        public static bool TryCalculateSurfaceLocalTransform(ParamBlock parameters, Vector3 scale,
            out AssemblyTransform transform, out string error)
        {
            transform = AssemblyTransform.Identity;
            error = string.Empty;
            if (parameters == null || parameters.SchemaId != SchemaId)
            { error = "Expected " + SchemaId + " parameters."; return false; }
            if (!TryReadVector3(parameters, "attachmentPoint", out Vector3 point) ||
                !TryReadVector3(parameters, "attachmentNormal", out Vector3 normal) ||
                !TryReadVector3(parameters, "attachmentLocalOffset", out Vector3 attachmentOffset) ||
                !TryReadVector3(parameters, "attachmentLocalRotation", out Vector3 attachmentRotation) ||
                !TryReadVector3(parameters, "partLocalOffset", out Vector3 partOffset) ||
                !TryReadVector3(parameters, "partLocalRotation", out Vector3 partRotation) ||
                !TryReadFloat(parameters, "attachmentEmbedDepth", out float embedDepth))
            { error = "Surface attachment parameters are missing or have invalid types."; return false; }
            if (normal.sqrMagnitude < 1e-8f || !Finite(point) || !Finite(normal) ||
                !Finite(attachmentOffset) || !Finite(attachmentRotation) || !Finite(partOffset) ||
                !Finite(partRotation) || !Finite(embedDepth) || embedDepth < 0f || embedDepth > .1f ||
                !Finite(scale) || scale.x <= 0f || scale.y <= 0f || scale.z <= 0f)
            { error = "Surface attachment has non-finite values, a zero normal, invalid embed depth or non-positive scale."; return false; }
            if (parameters.TryGetValue("attachmentMode", out ParamValue mode) &&
                mode.Kind == ParamValueKind.String && !string.Equals(mode.AsString(), "Surface", StringComparison.Ordinal))
            { error = "Only the explicit Surface attachment mode is currently supported for parametric CAD parts."; return false; }

            normal.Normalize();
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.forward, normal);
            if (up.sqrMagnitude < 1e-6f)
            { error = "Could not derive a stable up vector for the surface frame."; return false; }
            up.Normalize();
            Vector3 position = point - normal * embedDepth + attachmentOffset + partOffset;
            try
            {
                SocketFrame host = SocketFrame.FromForward(position, normal, up);
                AssemblyTransform baseTransform = SocketFrame.CalculateAttachment(host,
                    new SocketFrame(Vector3.zero, Quaternion.identity));
                Quaternion rotation = baseTransform.Rotation * Quaternion.Euler(attachmentRotation + partRotation);
                transform = new AssemblyTransform(baseTransform.Position, rotation, scale);
                return true;
            }
            catch (Exception exception)
            {
                error = "Could not calculate the canonical surface transform: " + exception.Message;
                return false;
            }
        }

        private static bool TryReadVector3(ParamBlock parameters, string name, out Vector3 value)
        {
            value = Vector3.zero;
            if (!parameters.TryGetValue(name, out ParamValue parameter) || parameter.Kind != ParamValueKind.Vector3) return false;
            Vector3d v = parameter.AsVector3();
            value = new Vector3((float)v.X, (float)v.Y, (float)v.Z);
            return Finite(value);
        }

        private static bool TryReadFloat(ParamBlock parameters, string name, out float value)
        {
            value = 0f;
            if (!parameters.TryGetValue(name, out ParamValue parameter) || parameter.Kind != ParamValueKind.Float) return false;
            value = (float)parameter.AsFloat();
            return Finite(value);
        }

        private static bool Finite(Vector3 value)
            => Finite(value.x) && Finite(value.y) && Finite(value.z);
        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    }
}
