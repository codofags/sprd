using System;
using System.Collections.Generic;
using Ship.Model;
using UnityEngine;

namespace SporeShipCreator
{
    public enum DocumentAssemblyIssueCode
    {
        MissingRoot = 0,
        UnsupportedAttachmentMode = 1,
        MissingSocketFrame = 2,
        MissingRootMountFrame = 3,
        InvalidSocketFrame = 4,
        AssemblyConnectionRejected = 5,
        UnsupportedPartKind = 6
    }

    public sealed class DocumentAssemblyIssue
    {
        public DocumentAssemblyIssueCode Code { get; }
        public string PartId { get; }
        public string Message { get; }

        public DocumentAssemblyIssue(DocumentAssemblyIssueCode code, string partId, string message)
        {
            Code = code;
            PartId = partId ?? string.Empty;
            Message = message ?? string.Empty;
        }

        public override string ToString() => Code + " [" + PartId + "]: " + Message;
    }

    /// <summary>
    /// A structural mount-graph projection of Ship.Model into the existing AssemblyBuilder.
    /// When a complete DocumentGeometryBuildResult is supplied, canonical local render bounds are
    /// attached to ModuleMountContract as conservative local envelopes. DocumentEvaluator remains
    /// authoritative for exact double-precision world transforms; AssemblyPlan TRS is not used to
    /// bake document geometry or replace exact affine envelope/collision validation.
    /// </summary>
    public sealed class DocumentAssemblyBuildResult
    {
        private readonly IReadOnlyList<DocumentAssemblyIssue> issues;
        public bool Succeeded { get; }
        public AssemblyPlan Plan { get; }
        public IReadOnlyList<DocumentAssemblyIssue> Issues => issues;
        public int ConnectedPartCount { get; }

        internal DocumentAssemblyBuildResult(AssemblyPlan plan, List<DocumentAssemblyIssue> issues,
            int connectedPartCount, bool succeeded)
        {
            Plan = plan;
            this.issues = issues.AsReadOnly();
            ConnectedPartCount = connectedPartCount;
            Succeeded = succeeded;
        }
    }

    /// <summary>
    /// Bridges immutable Ship.Model socket frames to the existing SocketFrame,
    /// ShipMountSlot, ModuleMountContract and AssemblyBuilder APIs. The adapter deliberately
    /// uses a neutral compatibility key because Ship.Model v1 does not yet store typed slot
    /// compatibility metadata; typed module restrictions are added by a later schema revision.
    /// </summary>
    public static class DocumentAssemblyAdapter
    {
        private const string LegacyDocumentCompatibilityKey = "ship.document.socket.v1";
        private const string RootMountSlotId = "document-root-mount";

        public static DocumentAssemblyBuildResult Build(EvaluatedShip ship)
        {
            return Build(ship, null);
        }

        /// <summary>
        /// Builds the socket graph and, when geometry is supplied, attaches canonical geometry-derived
        /// local envelopes to the existing ModuleMountContract. Geometry remains local-space; exact
        /// world transforms continue to come exclusively from DocumentEvaluator.
        /// </summary>
        public static DocumentAssemblyBuildResult Build(EvaluatedShip ship, DocumentGeometryBuildResult geometry)
        {
            if (ship == null) throw new ArgumentNullException(nameof(ship));
            var issues = new List<DocumentAssemblyIssue>();
            if (ship.Parts.Count == 0)
            {
                issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.MissingRoot, string.Empty,
                    "Evaluated document contains no parts."));
                return new DocumentAssemblyBuildResult(null, issues, 0, false);
            }

            var evaluatedById = new Dictionary<PartId, EvaluatedPart>();
            for (int i = 0; i < ship.Parts.Count; i++) evaluatedById.Add(ship.Parts[i].Source.Id, ship.Parts[i]);
            if (!evaluatedById.TryGetValue(ship.Parts[0].Source.Id, out EvaluatedPart rootPart) ||
                rootPart.Source.ParentId.HasValue)
            {
                issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.MissingRoot, string.Empty,
                    "Parent-first evaluated parts must begin with the document root."));
                return new DocumentAssemblyBuildResult(null, issues, 0, false);
            }

            ModuleMountContract rootContract;
            if (!TryCreateContract(rootPart.Source, true, geometry, out rootContract, out DocumentAssemblyIssue rootIssue))
            {
                issues.Add(rootIssue);
                return new DocumentAssemblyBuildResult(null, issues, 0, false);
            }

            var builder = new AssemblyBuilder();
            string rootNodeId = rootPart.Source.Id.ToString();
            builder.SetRoot(rootNodeId, rootContract);
            var contracts = new Dictionary<PartId, ModuleMountContract> { { rootPart.Source.Id, rootContract } };
            int connected = 0;

            for (int i = 1; i < ship.Parts.Count; i++)
            {
                Part child = ship.Parts[i].Source;
                if (!child.ParentId.HasValue || !evaluatedById.ContainsKey(child.ParentId.Value))
                {
                    issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.MissingRoot,
                        child.Id.ToString(), "Part has no valid parent in the evaluated document."));
                    return new DocumentAssemblyBuildResult(null, issues, connected, false);
                }

                if (child.Kind == PartKind.DetailOp || child.Kind == PartKind.Paint)
                {
                    issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.UnsupportedPartKind,
                        child.Id.ToString(), "DetailOp and Paint are semantic operations, not assembly nodes; they are omitted from the mount graph."));
                    continue;
                }

                if (child.Attachment.Mode != AttachmentMode.OnSocket && child.Attachment.Mode != AttachmentMode.OnSurface)
                {
                    issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.UnsupportedAttachmentMode,
                        child.Id.ToString(), "Mount graph supports OnSocket and the explicit module.parametric-part.v1 Surface contract; found " + child.Attachment.Mode + "."));
                    return new DocumentAssemblyBuildResult(null, issues, connected, false);
                }

                if (!contracts.TryGetValue(child.ParentId.Value, out ModuleMountContract parentContract))
                {
                    issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.MissingSocketFrame,
                        child.Id.ToString(), "Parent assembly contract was not created."));
                    return new DocumentAssemblyBuildResult(null, issues, connected, false);
                }

                ModuleMountContract childContract;
                if (!TryCreateContract(child, false, geometry, out childContract, out DocumentAssemblyIssue childIssue))
                {
                    issues.Add(childIssue);
                    return new DocumentAssemblyBuildResult(null, issues, connected, false);
                }

                string error;
                string parentId = child.ParentId.Value.ToString();
                string childId = child.Id.ToString();
                bool attached;
                if (child.Attachment.Mode == AttachmentMode.OnSocket)
                {
                    Part parentSource = evaluatedById[child.ParentId.Value].Source;
                    if (parentSource.SocketMountSpecs.TryGetValue(child.Attachment.SocketName, out SocketMountSpec hostSpec) &&
                        hostSpec.AllowedPartSchemaIds.Count > 0)
                    {
                        bool schemaAllowed = false;
                        for (int allowedIndex = 0; allowedIndex < hostSpec.AllowedPartSchemaIds.Count; allowedIndex++)
                            if (string.Equals(hostSpec.AllowedPartSchemaIds[allowedIndex], child.Params.SchemaId, StringComparison.Ordinal))
                            { schemaAllowed = true; break; }
                        if (!schemaAllowed)
                        {
                            issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.AssemblyConnectionRejected,
                                child.Id.ToString(), "Socket '" + child.Attachment.SocketName + "' does not allow part schema '" + child.Params.SchemaId + "'."));
                            return new DocumentAssemblyBuildResult(null, issues, connected, false);
                        }
                    }
                    attached = builder.TryAttach(parentId, child.Attachment.SocketName, childId, childContract, out error);
                }
                else
                {
                    if (child.Params.SchemaId != ParametricPartDocumentParameters.SchemaId ||
                        child.Attachment.FaceTag != "legacy_surface_frame" &&
                        child.Attachment.FaceTag != "cad_surface")
                    {
                        issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.UnsupportedAttachmentMode,
                            child.Id.ToString(), "OnSurface requires the declared cad_surface or legacy_surface_frame contract on module.parametric-part.v1."));
                        return new DocumentAssemblyBuildResult(null, issues, connected, false);
                    }
                    if (!ParametricPartDocumentParameters.TryCalculateSurfaceLocalTransform(child.Params,
                        new Vector3((float)child.LocalTransform.Scale.X, (float)child.LocalTransform.Scale.Y,
                            (float)child.LocalTransform.Scale.Z), out AssemblyTransform canonicalTransform, out error))
                    {
                        issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.AssemblyConnectionRejected,
                            child.Id.ToString(), error));
                        return new DocumentAssemblyBuildResult(null, issues, connected, false);
                    }
                    if (!MatchesTransform(child.LocalTransform, canonicalTransform))
                    {
                        issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.AssemblyConnectionRejected,
                            child.Id.ToString(), "Part.LocalTransform is out of sync with its surface attachment parameters. Edit the mount parameters through ShipDocumentEditor so the canonical transform is updated atomically."));
                        return new DocumentAssemblyBuildResult(null, issues, connected, false);
                    }
                    SurfaceAttachmentSpec surface = CreateSurfaceAttachment(child);
                    PartTransformSpec transform = CreatePartTransform(child);
                    attached = builder.TryAttachSurface(parentId, childId, childContract, surface, transform, out error);
                    if (attached && !MatchesTransform(child.LocalTransform, canonicalTransform))
                    {
                        attached = false;
                        error = "Surface assembly transform did not match the canonical ShipDocument transform.";
                    }
                }
                if (!attached)
                {
                    issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.AssemblyConnectionRejected,
                        child.Id.ToString(), error));
                    return new DocumentAssemblyBuildResult(null, issues, connected, false);
                }

                contracts.Add(child.Id, childContract);
                connected++;
            }

            try
            {
                return new DocumentAssemblyBuildResult(builder.Build(), issues, connected, true);
            }
            catch (Exception exception)
            {
                issues.Add(new DocumentAssemblyIssue(DocumentAssemblyIssueCode.AssemblyConnectionRejected,
                    string.Empty, "Could not finalize assembly graph: " + exception.Message));
                return new DocumentAssemblyBuildResult(null, issues, connected, false);
            }
        }

        private static bool MatchesTransform(Transform3d actual, AssemblyTransform expected)
        {
            const double positionTolerance = 1e-5;
            const double scaleTolerance = 1e-5;
            double dx = actual.Position.X - expected.Position.x;
            double dy = actual.Position.Y - expected.Position.y;
            double dz = actual.Position.Z - expected.Position.z;
            if (dx * dx + dy * dy + dz * dz > positionTolerance * positionTolerance) return false;
            if (Math.Abs(actual.Scale.X - expected.Scale.x) > scaleTolerance ||
                Math.Abs(actual.Scale.Y - expected.Scale.y) > scaleTolerance ||
                Math.Abs(actual.Scale.Z - expected.Scale.z) > scaleTolerance) return false;
            double dot = actual.Rotation.X * expected.Rotation.x + actual.Rotation.Y * expected.Rotation.y +
                actual.Rotation.Z * expected.Rotation.z + actual.Rotation.W * expected.Rotation.w;
            return Math.Abs(1d - Math.Abs(dot)) <= 1e-5;
        }

        private static SurfaceAttachmentSpec CreateSurfaceAttachment(Part part)
        {
            ParamBlock p = part.Params;
            Vector3 point = ReadVector3(p, "attachmentPoint", Vector3.zero);
            Vector3 normal = ReadVector3(p, "attachmentNormal", Vector3.up);
            Vector3 offset = ReadVector3(p, "attachmentLocalOffset", Vector3.zero);
            Vector3 rotation = ReadVector3(p, "attachmentLocalRotation", Vector3.zero);
            Vector2 footprint = ReadVector2(p, "attachmentFootprint", new Vector2(.24f, .24f));
            return new SurfaceAttachmentSpec
            {
                mode = PartAttachmentMode.Surface,
                slotId = ReadString(p, "attachmentSlotId", string.Empty),
                parentLocalPoint = point,
                parentLocalNormal = normal,
                localOffset = offset,
                localRotationEuler = rotation,
                mountFootprint = footprint,
                embedDepth = ReadFloat(p, "attachmentEmbedDepth", .02f),
                mirrorAcrossX = ReadBool(p, "attachmentMirrorAcrossX", false),
                symmetryPairId = ReadString(p, "attachmentSymmetryPairId", string.Empty),
                useHullSurfaceCoordinates = ReadBool(p, "attachmentUseHullSurfaceCoordinates", false),
                hullSurfaceUZ = ReadFloat(p, "attachmentHullSurfaceUZ", .5f),
                hullSurfaceTheta = ReadFloat(p, "attachmentHullSurfaceTheta", 0f)
            };
        }

        private static PartTransformSpec CreatePartTransform(Part part)
        {
            ParamBlock p = part.Params;
            Vector3 scale = new Vector3((float)part.LocalTransform.Scale.X,
                (float)part.LocalTransform.Scale.Y, (float)part.LocalTransform.Scale.Z);
            return new PartTransformSpec
            {
                scaleMultiplier = scale,
                localOffset = ReadVector3(p, "partLocalOffset", Vector3.zero),
                localRotationEuler = ReadVector3(p, "partLocalRotation", Vector3.zero),
                width = ReadFloat(p, "width", 1f), height = ReadFloat(p, "height", 1f),
                length = ReadFloat(p, "length", 1f), curve = ReadFloat(p, "curve", 0f),
                taper = ReadFloat(p, "taper", 1f), roundness = ReadFloat(p, "roundness", 1f),
                taperFront = ReadFloat(p, "taperFront", 1f), taperRear = ReadFloat(p, "taperRear", 1f),
                bulge = ReadFloat(p, "bulge", 0f)
            };
        }

        private static float ReadFloat(ParamBlock p, string name, float fallback)
            => p.TryGetValue(name, out ParamValue value) && value.Kind == ParamValueKind.Float ? (float)value.AsFloat() : fallback;
        private static bool ReadBool(ParamBlock p, string name, bool fallback)
            => p.TryGetValue(name, out ParamValue value) && value.Kind == ParamValueKind.Boolean ? value.AsBoolean() : fallback;
        private static string ReadString(ParamBlock p, string name, string fallback)
            => p.TryGetValue(name, out ParamValue value) && value.Kind == ParamValueKind.String ? value.AsString() : fallback;
        private static Vector3 ReadVector3(ParamBlock p, string name, Vector3 fallback)
        {
            if (!p.TryGetValue(name, out ParamValue value) || value.Kind != ParamValueKind.Vector3) return fallback;
            Vector3d v = value.AsVector3(); return new Vector3((float)v.X, (float)v.Y, (float)v.Z);
        }
        private static Vector2 ReadVector2(ParamBlock p, string name, Vector2 fallback)
        {
            if (!p.TryGetValue(name, out ParamValue value) || value.Kind != ParamValueKind.Vector2) return fallback;
            Vector2d v = value.AsVector2(); return new Vector2((float)v.X, (float)v.Y);
        }

        private static bool TryCreateContract(Part part, bool isRoot, DocumentGeometryBuildResult geometry,
            out ModuleMountContract contract, out DocumentAssemblyIssue issue)
        {
            contract = null;
            issue = null;
            var providedSlots = new List<ShipMountSlot>();
            foreach (KeyValuePair<string, SocketFrame3d> pair in part.SocketFrames)
            {
                if (!TryConvertFrame(pair.Value, out SocketFrame frame))
                {
                    issue = new DocumentAssemblyIssue(DocumentAssemblyIssueCode.InvalidSocketFrame,
                        part.Id.ToString(), "Socket '" + pair.Key + "' cannot be represented by the existing Unity assembly frame.");
                    return false;
                }
                SocketMountSpec spec = part.SocketMountSpecs.TryGetValue(pair.Key, out SocketMountSpec declared)
                    ? declared : null;
                if (!TryResolveMountSpec(spec, out MountSlotType slotType, out string compatibilityKey,
                    out ModuleConstraints constraints, out string specError))
                {
                    issue = new DocumentAssemblyIssue(DocumentAssemblyIssueCode.InvalidSocketFrame,
                        part.Id.ToString(), "Socket '" + pair.Key + "' has invalid mount contract: " + specError);
                    return false;
                }
                providedSlots.Add(new ShipMountSlot(pair.Key, slotType, compatibilityKey, frame,
                    null, constraints));
            }

            ShipMountSlot rootMount = null;
            if (!isRoot)
            {
                if (!part.RootMountFrame.HasValue)
                {
                    issue = new DocumentAssemblyIssue(DocumentAssemblyIssueCode.MissingRootMountFrame,
                        part.Id.ToString(), "Attached part does not declare RootMountFrame.");
                    return false;
                }
                if (!TryConvertFrame(part.RootMountFrame.Value, out SocketFrame mountFrame))
                {
                    issue = new DocumentAssemblyIssue(DocumentAssemblyIssueCode.InvalidSocketFrame,
                        part.Id.ToString(), "RootMountFrame cannot be represented by the existing Unity assembly frame.");
                    return false;
                }
                if (!TryResolveMountSpec(part.RootMountSpec, out MountSlotType mountType,
                    out string mountCompatibility, out ModuleConstraints mountConstraints, out string mountError))
                {
                    issue = new DocumentAssemblyIssue(DocumentAssemblyIssueCode.InvalidSocketFrame,
                        part.Id.ToString(), "RootMountFrame has invalid mount contract: " + mountError);
                    return false;
                }
                rootMount = new ShipMountSlot(RootMountSlotId, mountType,
                    mountCompatibility, mountFrame, null, mountConstraints);
            }

            AssemblyNodeType nodeType = isRoot ? AssemblyNodeType.Root : AssemblyNodeType.Part;
            Bounds? localBounds = TryGetGeometryBounds(part.Id, geometry, out Bounds geometryBounds)
                ? geometryBounds : (Bounds?)null;
            IList<Bounds> clearanceVolumes = localBounds.HasValue
                ? new[] { localBounds.Value }
                : null;
            contract = new ModuleMountContract("document.part." + part.Id,
                nodeType, rootMount, providedSlots, localBounds, clearanceVolumes);
            return true;
        }


        private static bool TryResolveMountSpec(SocketMountSpec spec, out MountSlotType slotType,
            out string compatibilityKey, out ModuleConstraints constraints, out string error)
        {
            // Assign every out parameter on every exit path. SocketSlotType is an enum,
            // not a string; map by the shared symbolic names rather than parsing it as text.
            slotType = MountSlotType.Utility;
            compatibilityKey = string.Empty;
            constraints = null;
            error = string.Empty;
            if (spec == null)
            {
                compatibilityKey = LegacyDocumentCompatibilityKey;
                constraints = ModuleConstraints.Any;
                return true;
            }
            if (!Enum.IsDefined(typeof(SocketSlotType), spec.SlotType) ||
                !Enum.TryParse(spec.SlotType.ToString(), false, out slotType) ||
                !Enum.IsDefined(typeof(MountSlotType), slotType))
            {
                error = "Unknown MountSlotType mapping for SocketSlotType '" + spec.SlotType + "'.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(spec.CompatibilityKey))
            {
                error = "CompatibilityKey cannot be empty.";
                compatibilityKey = string.Empty; constraints = null; return false;
            }
            if (spec.MinimumUniformScale < float.Epsilon || spec.MinimumUniformScale > float.MaxValue || spec.MaximumUniformScale > float.MaxValue)
            {
                error = "Scale limits exceed Unity float range.";
                compatibilityKey = string.Empty; constraints = null; return false;
            }
            compatibilityKey = spec.CompatibilityKey;
            constraints = new ModuleConstraints(null, (float)spec.MinimumUniformScale, (float)spec.MaximumUniformScale);
            return true;
        }

        private static bool TryGetGeometryBounds(PartId partId, DocumentGeometryBuildResult geometry, out Bounds bounds)
        {
            bounds = new Bounds();
            if (geometry == null) return false;
            string id = partId.ToString();
            for (int i = 0; i < geometry.Hulls.Count; i++)
            {
                EvaluatedHullGeometry hull = geometry.Hulls[i];
                if (hull.PartId.ToString() == id && hull.RenderData != null && hull.RenderData.Bounds.IsValid)
                {
                    bounds = ToUnityBounds(hull.RenderData.Bounds);
                    return AssemblyMath.IsValidBounds(bounds);
                }
            }
            for (int i = 0; i < geometry.Modules.Count; i++)
            {
                EvaluatedModuleGeometry module = geometry.Modules[i];
                if (module.PartId.ToString() == id && module.RenderData != null && module.RenderData.Bounds.IsValid)
                {
                    bounds = ToUnityBounds(module.RenderData.Bounds);
                    return AssemblyMath.IsValidBounds(bounds);
                }
            }
            return false;
        }

        private static Bounds ToUnityBounds(KernelBounds3 source)
        {
            return new Bounds(
                new Vector3(source.Center.X, source.Center.Y, source.Center.Z),
                new Vector3(source.Size.X, source.Size.Y, source.Size.Z));
        }

        private static bool TryConvertFrame(SocketFrame3d source, out SocketFrame result)
        {
            result = default(SocketFrame);
            Vector3 position = new Vector3((float)source.Position.X, (float)source.Position.Y, (float)source.Position.Z);
            Quaternion rotation = new Quaternion((float)source.Rotation.X, (float)source.Rotation.Y,
                (float)source.Rotation.Z, (float)source.Rotation.W);
            if (!IsFinite(position) || !IsFinite(rotation)) return false;
            float magnitudeSquared = rotation.x * rotation.x + rotation.y * rotation.y +
                rotation.z * rotation.z + rotation.w * rotation.w;
            if (magnitudeSquared < 1e-8f || float.IsNaN(magnitudeSquared) || float.IsInfinity(magnitudeSquared)) return false;
            try
            {
                result = new SocketFrame(position, rotation);
                return true;
            }
            catch (ArgumentException) { return false; }
        }

        private static bool IsFinite(Vector3 value)
            => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);

        private static bool IsFinite(Quaternion value)
            => IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);

        private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
