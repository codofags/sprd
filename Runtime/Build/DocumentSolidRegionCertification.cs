using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>
    /// Builds the explicit shell contract for a geometry builder whose documented output is exactly
    /// one connected, closed, outward-oriented shell. ShellId is owner-scoped: value 1 is stable only
    /// within the owning PartId and this builder contract. It is not inferred from ComponentIndex,
    /// face order, coordinates, or a geometry hash. The exact validator still proves that all faces
    /// really form that one component and that the expected genus/orientation are correct.
    /// </summary>
    public static class DocumentSolidRegionExpectationFactory
    {
        public static ShellNestingExpectation CreateGeneratedSingleShell(HalfEdgeMesh mesh, int genus)
        {
            if (mesh == null) return null;
            if (genus < 0) throw new ArgumentOutOfRangeException(nameof(genus));
            if (mesh.FaceCount == 0) return null;

            var faceIds = new List<TopologyId>(mesh.FaceCount);
            for (int i = 0; i < mesh.FaceCount; i++)
                faceIds.Add(mesh.GetFace(i).Id);

            return new ShellNestingExpectation(new[]
            {
                new ShellNestingBinding(new ShellId(1UL), faceIds, null, genus)
            });
        }

        public static bool TryCreateGeneratedSingleShell(HalfEdgeMesh mesh,
            MeshTopologyExpectation topologyExpectation, out ShellNestingExpectation expectation,
            out string diagnostic)
        {
            expectation = null;
            diagnostic = string.Empty;
            if (mesh == null)
            {
                diagnostic = "Generated topology is missing; shell identity cannot be assigned.";
                return false;
            }
            if (topologyExpectation == null || topologyExpectation.Genera.Count != 1 ||
                topologyExpectation.ShellOrientations.Count != 1 || topologyExpectation.ShellOrientations[0] != 1)
            {
                diagnostic = "The builder does not provide an explicit one-shell, outward-orientation topology contract.";
                return false;
            }
            if (mesh.FaceCount == 0)
            {
                diagnostic = "Generated topology has no faces.";
                return false;
            }

            expectation = CreateGeneratedSingleShell(mesh, topologyExpectation.Genera[0]);
            diagnostic = "Owner-scoped ShellId 1 was assigned under the builder's explicit one-shell contract; exact face membership, connectedness, genus, nesting and orientation remain subject to SolidRegionCertificationValidator.";
            return true;
        }
    }

    /// <summary>
    /// A transient certificate entry for one built document part. Reports are not persisted as
    /// permanent truths: they are rebuilt from source geometry on every DocumentGeometryAdapter.Build.
    /// Fingerprints permit callers to reject an entry after source revision, topology, transform or
    /// shell-map changes even when a cache or asynchronous consumer retains the old entry.
    /// </summary>
    public sealed class DocumentSolidRegionCertificationEntry
    {
        public PartId PartId { get; private set; }
        public string SourceLabel { get; private set; }
        public int SourceVersion { get; private set; }
        public long DocumentRevision { get; private set; }
        public string SourceDocumentFingerprint { get; private set; }
        public long TopologyRevision { get; private set; }
        public string TopologyFingerprint { get; private set; }
        public string WorldTransformFingerprint { get; private set; }
        public string ShellExpectationFingerprint { get; private set; }
        public SolidRegionCertificationReport Report { get; private set; }
        public CertificationStatus Status { get { return Report == null ? CertificationStatus.Unknown : Report.Status; } }
        public string Diagnostic { get; private set; }

        internal DocumentSolidRegionCertificationEntry(PartId partId, string sourceLabel,
            int sourceVersion, long documentRevision, string sourceDocumentFingerprint,
            HalfEdgeMesh mesh, AffineTransform3d worldTransform, ShellNestingExpectation expectation,
            SolidRegionCertificationReport report, string diagnostic)
        {
            PartId = partId;
            SourceLabel = sourceLabel ?? string.Empty;
            SourceVersion = sourceVersion;
            DocumentRevision = documentRevision;
            SourceDocumentFingerprint = sourceDocumentFingerprint ?? string.Empty;
            TopologyRevision = mesh == null ? 0L : mesh.Revision;
            TopologyFingerprint = DocumentGeometryFingerprint.SafeForMesh(mesh);
            WorldTransformFingerprint = DocumentGeometryFingerprint.SafeForTransform(worldTransform);
            ShellExpectationFingerprint = DocumentGeometryFingerprint.SafeForExpectation(expectation);
            Report = report;
            Diagnostic = report == null
                ? (string.IsNullOrEmpty(diagnostic) ? "SolidRegion certification did not produce a report." : diagnostic)
                : report.Diagnostic;
        }

        public bool IsFreshFor(int sourceVersion, long documentRevision, string sourceDocumentFingerprint,
            HalfEdgeMesh mesh, AffineTransform3d worldTransform, ShellNestingExpectation expectation)
        {
            if (sourceVersion != SourceVersion || documentRevision != DocumentRevision) return false;
            if (!string.Equals(SourceDocumentFingerprint, sourceDocumentFingerprint ?? string.Empty, StringComparison.Ordinal)) return false;
            if (mesh == null || mesh.Revision != TopologyRevision) return false;
            return string.Equals(TopologyFingerprint, DocumentGeometryFingerprint.SafeForMesh(mesh), StringComparison.Ordinal) &&
                string.Equals(WorldTransformFingerprint, DocumentGeometryFingerprint.SafeForTransform(worldTransform), StringComparison.Ordinal) &&
                string.Equals(ShellExpectationFingerprint, DocumentGeometryFingerprint.SafeForExpectation(expectation), StringComparison.Ordinal);
        }
    }

    /// <summary>Deterministic aggregate of per-owner SolidRegion reports.</summary>
    public sealed class DocumentSolidRegionCertificationSet
    {
        private readonly IReadOnlyList<DocumentSolidRegionCertificationEntry> entries;
        public IReadOnlyList<DocumentSolidRegionCertificationEntry> Entries { get { return entries; } }
        public CertificationStatus Status { get; private set; }
        public bool IsCertified { get { return Status == CertificationStatus.CertifiedValid; } }
        public int CertifiedCount { get; private set; }
        public int InvalidCount { get; private set; }
        public int UnknownCount { get; private set; }
        public string Diagnostic { get; private set; }

        internal DocumentSolidRegionCertificationSet(List<DocumentSolidRegionCertificationEntry> source)
        {
            var copy = source == null ? new List<DocumentSolidRegionCertificationEntry>() :
                new List<DocumentSolidRegionCertificationEntry>(source);
            copy.Sort((a, b) => a.PartId.CompareTo(b.PartId));
            entries = copy.AsReadOnly();
            if (copy.Count == 0) UnknownCount = 1;
            else
            {
                for (int i = 0; i < copy.Count; i++)
                {
                    if (copy[i].Status == CertificationStatus.CertifiedValid) CertifiedCount++;
                    else if (copy[i].Status == CertificationStatus.CertifiedInvalid) InvalidCount++;
                    else UnknownCount++;
                }
            }
            Status = InvalidCount > 0 ? CertificationStatus.CertifiedInvalid :
                (UnknownCount > 0 ? CertificationStatus.Unknown : CertificationStatus.CertifiedValid);
            Diagnostic = Status + ": regions=" + copy.Count + ", certified=" + CertifiedCount +
                ", invalid=" + InvalidCount + ", unknown=" + UnknownCount +
                (copy.Count == 0 ? "; no structural SolidRegion was supplied." : string.Empty);
        }
    }

    /// <summary>Domain-level status for document certification categories.</summary>
    public enum DocumentCertificationCategoryStatus
    {
        CertifiedValid = 0,
        CertifiedInvalid = 1,
        Unknown = 2,
        NotRequired = 3
    }

    /// <summary>
    /// Separates one-region geometry, assembly structure, inter-region relation and clearance.
    /// The legacy geometry certificate remains a separate required category until its outstanding
    /// continuous-surface/clearance obligations are resolved.
    /// </summary>
    public sealed class DocumentCertificationSummary
    {
        public DocumentCertificationCategoryStatus GeometryBuildStatus { get; private set; }
        public DocumentCertificationCategoryStatus SolidRegionsStatus { get; private set; }
        public DocumentCertificationCategoryStatus AssemblyStructureStatus { get; private set; }
        public DocumentCertificationCategoryStatus InterRegionRelationStatus { get; private set; }
        public DocumentCertificationCategoryStatus ClearanceStatus { get; private set; }
        public DocumentCertificationCategoryStatus LegacyGeometryStatus { get; private set; }
        public CertificationStatus Status { get; private set; }
        public string Diagnostic { get; private set; }
        public bool IsCertifiedForRelease { get { return Status == CertificationStatus.CertifiedValid; } }

        public DocumentCertificationSummary(DocumentCertificationCategoryStatus geometryBuild,
            DocumentCertificationCategoryStatus solidRegions,
            DocumentCertificationCategoryStatus assemblyStructure,
            DocumentCertificationCategoryStatus interRegionRelation,
            DocumentCertificationCategoryStatus clearance,
            DocumentCertificationCategoryStatus legacyGeometry)
        {
            GeometryBuildStatus = geometryBuild;
            SolidRegionsStatus = solidRegions;
            AssemblyStructureStatus = assemblyStructure;
            InterRegionRelationStatus = interRegionRelation;
            ClearanceStatus = clearance;
            LegacyGeometryStatus = legacyGeometry;

            bool invalid = IsInvalid(geometryBuild) || IsInvalid(solidRegions) || IsInvalid(assemblyStructure) ||
                IsInvalid(interRegionRelation) || IsInvalid(clearance) || IsInvalid(legacyGeometry);
            bool unknown = IsUnknown(geometryBuild) || IsUnknown(solidRegions) || IsUnknown(assemblyStructure) ||
                IsUnknown(interRegionRelation) || IsUnknown(clearance) || IsUnknown(legacyGeometry);
            Status = invalid ? CertificationStatus.CertifiedInvalid :
                (unknown ? CertificationStatus.Unknown : CertificationStatus.CertifiedValid);
            Diagnostic = "Document certification " + Status +
                ": GeometryBuild=" + geometryBuild +
                ", SolidRegions=" + solidRegions +
                ", AssemblyStructure=" + assemblyStructure +
                ", InterRegionRelation=" + interRegionRelation +
                ", Clearance=" + clearance +
                ", LegacyGeometry=" + legacyGeometry + "." +
                (clearance == DocumentCertificationCategoryStatus.Unknown
                    ? " Exact clearance is not certified here; Unity float/tolerance MeshClearanceReport remains diagnostic only."
                    : string.Empty);
        }

        internal static DocumentCertificationCategoryStatus From(CertificationStatus status)
        {
            if (status == CertificationStatus.CertifiedValid) return DocumentCertificationCategoryStatus.CertifiedValid;
            if (status == CertificationStatus.CertifiedInvalid) return DocumentCertificationCategoryStatus.CertifiedInvalid;
            return DocumentCertificationCategoryStatus.Unknown;
        }

        private static bool IsInvalid(DocumentCertificationCategoryStatus value)
        { return value == DocumentCertificationCategoryStatus.CertifiedInvalid; }
        private static bool IsUnknown(DocumentCertificationCategoryStatus value)
        { return value == DocumentCertificationCategoryStatus.Unknown; }
    }

    internal static class DocumentGeometryFingerprint
    {
        public static string SafeForMesh(HalfEdgeMesh mesh)
        {
            try { return ForMesh(mesh); }
            catch (Exception exception) { return "<unavailable:" + exception.GetType().FullName + ">"; }
        }

        public static string SafeForTransform(AffineTransform3d transform)
        {
            try { return ForTransform(transform); }
            catch (Exception exception) { return "<unavailable:" + exception.GetType().FullName + ">"; }
        }

        public static string SafeForExpectation(ShellNestingExpectation expectation)
        {
            try { return ForExpectation(expectation); }
            catch (Exception exception) { return "<unavailable:" + exception.GetType().FullName + ">"; }
        }

        public static string ForEvaluatedShip(EvaluatedShip ship)
        {
            if (ship == null) return "<missing>";
            var text = new StringBuilder(256 + ship.Parts.Count * 128);
            Append(text, "evaluated-document-v2");
            Append(text, ship.SourceVersion);
            Append(text, ship.SourceRevision);
            Append(text, ship.Seed);
            Append(text, ship.Archetype ?? string.Empty);
            AppendPalette(text, ship.Palette);
            AppendParamBlock(text, ship.GeneratorSettings == null ? null : ship.GeneratorSettings.Parameters);
            Append(text, ship.SymmetryGroups == null ? -1 : ship.SymmetryGroups.Count);
            if (ship.SymmetryGroups != null)
                for (int groupIndex = 0; groupIndex < ship.SymmetryGroups.Count; groupIndex++)
                {
                    SymmetryGroup group = ship.SymmetryGroups[groupIndex];
                    Append(text, group.Id.Hi); Append(text, group.Id.Lo);
                    Append(text, (int)group.Kind);
                    AppendDouble(text, group.MirrorNormal.X); AppendDouble(text, group.MirrorNormal.Y);
                    AppendDouble(text, group.MirrorNormal.Z);
                    AppendDouble(text, group.Axis.X); AppendDouble(text, group.Axis.Y); AppendDouble(text, group.Axis.Z);
                    Append(text, group.Count); Append(text, group.SourcePartIds.Count);
                    for (int sourceIndex = 0; sourceIndex < group.SourcePartIds.Count; sourceIndex++)
                    {
                        Append(text, group.SourcePartIds[sourceIndex].Hi);
                        Append(text, group.SourcePartIds[sourceIndex].Lo);
                    }
                }
            var parts = new List<EvaluatedPart>(ship.Parts);
            parts.Sort((a, b) => a.Source.Id.CompareTo(b.Source.Id));
            Append(text, parts.Count);
            for (int i = 0; i < parts.Count; i++)
            {
                EvaluatedPart part = parts[i];
                Part source = part.Source;
                Append(text, source.Id.Hi);
                Append(text, source.Id.Lo);
                Append(text, (int)source.Kind);
                Append(text, source.ParentId.HasValue ? source.ParentId.Value.Hi : 0UL);
                Append(text, source.ParentId.HasValue ? source.ParentId.Value.Lo : 0UL);
                Append(text, (int)source.Origin);
                Append(text, source.Locked ? 1 : 0);
                Append(text, (int)source.SymmetryRole);
                Append(text, source.SymmetryGroup.HasValue ? source.SymmetryGroup.Value.Hi : 0UL);
                Append(text, source.SymmetryGroup.HasValue ? source.SymmetryGroup.Value.Lo : 0UL);
                Append(text, source.SchemaVersion);
                Append(text, source.UserLabel ?? string.Empty);
                Append(text, source.ModuleVariantId ?? string.Empty);
                AppendTransform(text, source.LocalTransform);
                AppendAttachment(text, source.Attachment);
                Append(text, source.RootMountFrame.HasValue ? 1 : 0);
                if (source.RootMountFrame.HasValue) AppendSocketFrame(text, source.RootMountFrame.Value);
                AppendSocketMountSpec(text, source.RootMountSpec);
                Append(text, source.SocketFrames.Count);
                foreach (KeyValuePair<string, SocketFrame3d> socket in source.SocketFrames)
                {
                    Append(text, socket.Key);
                    AppendSocketFrame(text, socket.Value);
                }
                Append(text, source.SocketMountSpecs.Count);
                foreach (KeyValuePair<string, SocketMountSpec> mount in source.SocketMountSpecs)
                {
                    Append(text, mount.Key);
                    AppendSocketMountSpec(text, mount.Value);
                }
                AppendParamBlock(text, source.Params);
                AppendParamBlock(text, part.Parameters);
                Append(text, ForTransform(part.WorldTransform));
                Append(text, part.Depth);

                Append(text, source.Tags.Count);
                for (int tagIndex = 0; tagIndex < source.Tags.Count; tagIndex++) Append(text, source.Tags[tagIndex]);
                AppendFunctionalData(text, source.Functional);
            }
            AppendSkeletonGraph(text, ship.SkeletonGraph);
            return Hash(text.ToString());
        }

        private static void AppendTransform(StringBuilder target, Transform3d value)
        {
            AppendDouble(target, value.Position.X); AppendDouble(target, value.Position.Y); AppendDouble(target, value.Position.Z);
            AppendDouble(target, value.Rotation.X); AppendDouble(target, value.Rotation.Y);
            AppendDouble(target, value.Rotation.Z); AppendDouble(target, value.Rotation.W);
            AppendDouble(target, value.Scale.X); AppendDouble(target, value.Scale.Y); AppendDouble(target, value.Scale.Z);
        }

        private static void AppendAttachment(StringBuilder target, Attachment value)
        {
            Append(target, (int)value.Mode);
            AppendDouble(target, value.T); AppendDouble(target, value.AngleRad);
            AppendDouble(target, value.RadialOffset); Append(target, value.FaceTag ?? string.Empty);
            AppendDouble(target, value.U); AppendDouble(target, value.V);
            AppendDouble(target, value.NormalOffset); Append(target, value.SocketName ?? string.Empty);
            Append(target, (int)value.Alignment);
        }

        private static void AppendPalette(StringBuilder target, Palette palette)
        {
            Append(target, palette == null ? -1 : palette.Zones.Count);
            if (palette == null) return;
            foreach (KeyValuePair<string, ColorRgba> pair in palette.Zones)
            {
                Append(target, pair.Key);
                AppendDouble(target, pair.Value.R); AppendDouble(target, pair.Value.G);
                AppendDouble(target, pair.Value.B); AppendDouble(target, pair.Value.A);
            }
        }

        private static void AppendSocketFrame(StringBuilder target, SocketFrame3d frame)
        {
            AppendDouble(target, frame.Position.X); AppendDouble(target, frame.Position.Y); AppendDouble(target, frame.Position.Z);
            AppendDouble(target, frame.Rotation.X); AppendDouble(target, frame.Rotation.Y);
            AppendDouble(target, frame.Rotation.Z); AppendDouble(target, frame.Rotation.W);
        }

        private static void AppendSocketMountSpec(StringBuilder target, SocketMountSpec spec)
        {
            Append(target, spec == null ? 0 : 1);
            if (spec == null) return;
            Append(target, (int)spec.SlotType);
            Append(target, spec.CompatibilityKey ?? string.Empty);
            AppendDouble(target, spec.MinimumUniformScale);
            AppendDouble(target, spec.MaximumUniformScale);
            Append(target, spec.AllowedPartSchemaIds.Count);
            for (int i = 0; i < spec.AllowedPartSchemaIds.Count; i++)
                Append(target, spec.AllowedPartSchemaIds[i]);
        }

        private static void AppendFunctionalData(StringBuilder target, FunctionalData value)
        {
            Append(target, value == null ? 0 : 1);
            if (value == null) return;
            AppendDouble(target, value.Mass); AppendDouble(target, value.Thrust);
            AppendDouble(target, value.Energy); AppendDouble(target, value.HitPoints);
        }

        private static void AppendSkeletonGraph(StringBuilder target, ShipSkeletonGraph graph)
        {
            Append(target, graph == null ? 0 : 1);
            if (graph == null) return;
            Append(target, graph.RootSpanId);
            Append(target, graph.Junctions.Count);
            foreach (KeyValuePair<string, SkeletonJunction> pair in graph.Junctions)
            {
                Append(target, pair.Key);
                Append(target, (int)pair.Value.Kind);
            }
            Append(target, graph.Spans.Count);
            foreach (KeyValuePair<string, SkeletonSpan> pair in graph.Spans)
            {
                SkeletonSpan span = pair.Value;
                Append(target, span.Id); Append(target, span.FromJunctionId); Append(target, span.ToJunctionId);
                Append(target, span.Spine.Count);
                for (int i = 0; i < span.Spine.Count; i++)
                {
                    AppendDouble(target, span.Spine[i].X); AppendDouble(target, span.Spine[i].Y);
                    AppendDouble(target, span.Spine[i].Z);
                }
                AppendDouble(target, span.TaperPower);
                AppendDouble(target, span.UpHint.X); AppendDouble(target, span.UpHint.Y); AppendDouble(target, span.UpHint.Z);
                Append(target, (int)span.ProfileFamily);
                AppendProfileParams(target, span.Profile);
                Append(target, (int)span.Role); Append(target, (int)span.Symmetry); Append(target, (int)span.HardEdges);
                Append(target, span.ProfileOverrides.Count);
                for (int i = 0; i < span.ProfileOverrides.Count; i++)
                {
                    ProfileKey key = span.ProfileOverrides[i];
                    AppendDouble(target, key.T);
                    AppendProfileParams(target, key.Parameters);
                }
            }
        }

        private static void AppendProfileParams(StringBuilder target, ProfileParams profile)
        {
            Append(target, profile == null ? 0 : 1);
            if (profile == null) return;
            AppendDouble(target, profile.ChineHeight); AppendDouble(target, profile.ChineAngle);
            AppendDouble(target, profile.WidthRatio); AppendDouble(target, profile.BellyFlatness);
            AppendDouble(target, profile.LeadingEdgeSharpness); AppendDouble(target, profile.DeckCrown);
        }

        private static void AppendParamBlock(StringBuilder target, ParamBlock parameters)
        {
            if (parameters == null)
            {
                Append(target, -1);
                return;
            }

            // ParamBlock exposes sorted ordinal dictionaries. We still append names and full typed
            // payloads explicitly; GetHashCode is process-dependent for some CLR values and is not
            // suitable for a persisted/freshness fingerprint.
            Append(target, parameters.Values.Count);
            foreach (KeyValuePair<string, ParamValue> pair in parameters.Values)
            {
                Append(target, pair.Key);
                AppendParamValue(target, pair.Value);
            }

            IReadOnlyDictionary<string, byte[]> extensions = parameters.Extensions;
            Append(target, extensions.Count);
            foreach (KeyValuePair<string, byte[]> pair in extensions)
            {
                Append(target, pair.Key);
                byte[] payload = pair.Value ?? Array.Empty<byte>();
                Append(target, payload.Length);
                Append(target, Convert.ToBase64String(payload));
            }
        }

        private static void AppendParamValue(StringBuilder target, ParamValue value)
        {
            Append(target, (int)value.Kind);
            switch (value.Kind)
            {
                case ParamValueKind.Null:
                    break;
                case ParamValueKind.Float:
                    AppendDouble(target, value.AsFloat());
                    break;
                case ParamValueKind.Integer:
                    Append(target, value.AsInteger());
                    break;
                case ParamValueKind.Boolean:
                    Append(target, value.AsBoolean() ? 1 : 0);
                    break;
                case ParamValueKind.String:
                    Append(target, value.AsString() ?? string.Empty);
                    break;
                case ParamValueKind.Vector3:
                {
                    Vector3d v = value.AsVector3();
                    AppendDouble(target, v.X); AppendDouble(target, v.Y); AppendDouble(target, v.Z);
                    break;
                }
                case ParamValueKind.Vector2:
                {
                    Vector2d v = value.AsVector2();
                    AppendDouble(target, v.X); AppendDouble(target, v.Y);
                    break;
                }
                case ParamValueKind.Curve:
                {
                    ParamCurve curve = value.AsCurve();
                    Append(target, curve == null ? -1 : curve.Keys.Count);
                    if (curve != null)
                        for (int i = 0; i < curve.Keys.Count; i++)
                        {
                            ParamCurveKey key = curve.Keys[i];
                            AppendDouble(target, key.T); AppendDouble(target, key.Value);
                            AppendDouble(target, key.InTangent); AppendDouble(target, key.OutTangent);
                        }
                    break;
                }
                case ParamValueKind.Spline:
                {
                    ParamSpline spline = value.AsSpline();
                    Append(target, spline == null ? -1 : spline.Points.Count);
                    if (spline != null)
                        for (int i = 0; i < spline.Points.Count; i++)
                        {
                            ParamSplinePoint point = spline.Points[i];
                            AppendDouble(target, point.Position.X); AppendDouble(target, point.Position.Y);
                            AppendDouble(target, point.Position.Z); AppendDouble(target, point.Roll);
                        }
                    break;
                }
                case ParamValueKind.Color:
                {
                    ParamColor color = value.AsColor();
                    AppendDouble(target, color.R); AppendDouble(target, color.G);
                    AppendDouble(target, color.B); AppendDouble(target, color.A);
                    break;
                }
                case ParamValueKind.ProfileList:
                {
                    ParamProfileList profile = value.AsProfileList();
                    Append(target, profile == null ? -1 : profile.Keys.Count);
                    if (profile != null)
                        for (int i = 0; i < profile.Keys.Count; i++)
                        {
                            ParamProfileKey key = profile.Keys[i];
                            AppendDouble(target, key.T); AppendDouble(target, key.Size.X);
                            AppendDouble(target, key.Size.Y); AppendDouble(target, key.CornerRadius);
                        }
                    break;
                }
                default:
                    throw new ArgumentOutOfRangeException(nameof(value), value.Kind,
                        "Unknown ParamValueKind cannot be fingerprinted safely.");
            }
        }

        private static void AppendDouble(StringBuilder target, double value)
        {
            Append(target, BitConverter.DoubleToInt64Bits(value));
        }

        public static string ForMesh(HalfEdgeMesh mesh)
        {
            if (mesh == null) return "<missing>";
            var text = new StringBuilder(256 + mesh.VertexCount * 48 + mesh.FaceCount * 64);
            Append(text, "mesh-v1"); Append(text, mesh.Revision);
            Append(text, mesh.VertexCount); Append(text, mesh.HalfEdgeCount);
            Append(text, mesh.EdgeCount); Append(text, mesh.FaceCount);

            for (int i = 0; i < mesh.VertexCount; i++)
            {
                HalfEdgeVertexData vertex = mesh.GetVertex(i);
                Append(text, vertex.Id.Value);
                Append(text, BitConverter.SingleToInt32Bits(vertex.Position.X));
                Append(text, BitConverter.SingleToInt32Bits(vertex.Position.Y));
                Append(text, BitConverter.SingleToInt32Bits(vertex.Position.Z));
                Append(text, vertex.SeamGroup);
            }
            for (int i = 0; i < mesh.HalfEdgeCount; i++)
            {
                HalfEdgeData halfEdge = mesh.GetHalfEdge(i);
                Append(text, halfEdge.Id.Value);
                Append(text, mesh.GetVertex(halfEdge.OriginVertex).Id.Value);
                Append(text, halfEdge.Twin < 0 ? 0UL : mesh.GetHalfEdge(halfEdge.Twin).Id.Value);
                Append(text, halfEdge.Next < 0 ? 0UL : mesh.GetHalfEdge(halfEdge.Next).Id.Value);
                Append(text, halfEdge.Previous < 0 ? 0UL : mesh.GetHalfEdge(halfEdge.Previous).Id.Value);
                Append(text, halfEdge.Face < 0 ? 0UL : mesh.GetFace(halfEdge.Face).Id.Value);
                Append(text, halfEdge.Edge < 0 ? 0UL : mesh.GetEdge(halfEdge.Edge).Id.Value);
            }
            for (int i = 0; i < mesh.EdgeCount; i++)
            {
                HalfEdgeEdgeData edge = mesh.GetEdge(i);
                Append(text, edge.Id.Value);
                Append(text, edge.HalfEdgeA < 0 ? 0UL : mesh.GetHalfEdge(edge.HalfEdgeA).Id.Value);
                Append(text, edge.HalfEdgeB < 0 ? 0UL : mesh.GetHalfEdge(edge.HalfEdgeB).Id.Value);
                Append(text, BitConverter.SingleToInt32Bits(edge.CreaseWeight));
                Append(text, edge.IsSharp ? 1 : 0); Append(text, edge.IsBoundary ? 1 : 0);
                Append(text, edge.IsSeam ? 1 : 0); Append(text, edge.TagMask);
            }
            for (int i = 0; i < mesh.FaceCount; i++)
            {
                HalfEdgeFaceData face = mesh.GetFace(i);
                Append(text, face.Id.Value); Append(text, face.Degree);
                Append(text, face.MaterialSlot); Append(text, face.PanelId);
                Append(text, face.SmoothingGroup); Append(text, face.ZoneId);
                Append(text, face.PartRoleId); Append(text, face.TagMask);
                TopologyId[] vertices = mesh.GetFaceVertexIds(i);
                for (int v = 0; v < vertices.Length; v++) Append(text, vertices[v].Value);
            }
            return Hash(text.ToString());
        }

        public static string ForTransform(AffineTransform3d transform)
        {
            var text = new StringBuilder(256);
            Append(text, "affine64-v1");
            Append(text, BitConverter.DoubleToInt64Bits(transform.M00));
            Append(text, BitConverter.DoubleToInt64Bits(transform.M01));
            Append(text, BitConverter.DoubleToInt64Bits(transform.M02));
            Append(text, BitConverter.DoubleToInt64Bits(transform.M10));
            Append(text, BitConverter.DoubleToInt64Bits(transform.M11));
            Append(text, BitConverter.DoubleToInt64Bits(transform.M12));
            Append(text, BitConverter.DoubleToInt64Bits(transform.M20));
            Append(text, BitConverter.DoubleToInt64Bits(transform.M21));
            Append(text, BitConverter.DoubleToInt64Bits(transform.M22));
            Append(text, BitConverter.DoubleToInt64Bits(transform.Translation.X));
            Append(text, BitConverter.DoubleToInt64Bits(transform.Translation.Y));
            Append(text, BitConverter.DoubleToInt64Bits(transform.Translation.Z));
            return Hash(text.ToString());
        }

        public static string ForExpectation(ShellNestingExpectation expectation)
        {
            if (expectation == null) return "<missing>";
            var bindings = new List<ShellNestingBinding>(expectation.Bindings);
            bindings.Sort((a, b) => a.Id.CompareTo(b.Id));
            var text = new StringBuilder(128 + bindings.Count * 64);
            Append(text, "shell-map-v1"); Append(text, bindings.Count);
            for (int i = 0; i < bindings.Count; i++)
            {
                ShellNestingBinding binding = bindings[i];
                Append(text, binding.Id.Value);
                Append(text, binding.ExpectedParentShellId.HasValue ? binding.ExpectedParentShellId.Value.Value : 0UL);
                Append(text, binding.ExpectedGenus);
                Append(text, binding.FaceIds.Count);
                for (int f = 0; f < binding.FaceIds.Count; f++) Append(text, binding.FaceIds[f].Value);
            }
            return Hash(text.ToString());
        }

        private static string Hash(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text));
                var result = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++) result.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                return result.ToString();
            }
        }

        private static void Append(StringBuilder target, string value)
        {
            value = value ?? string.Empty;
            // Length-prefix strings so separators embedded in user labels, tags, parameter names
            // or payload text cannot create ambiguous concatenations before SHA-256.
            target.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(value).Append('|');
        }
        private static void Append(StringBuilder target, long value)
        { target.Append(value.ToString(CultureInfo.InvariantCulture)).Append('|'); }
        private static void Append(StringBuilder target, ulong value)
        { target.Append(value.ToString(CultureInfo.InvariantCulture)).Append('|'); }
        private static void Append(StringBuilder target, int value)
        { target.Append(value.ToString(CultureInfo.InvariantCulture)).Append('|'); }
        private static void Append(StringBuilder target, uint value)
        { target.Append(value.ToString(CultureInfo.InvariantCulture)).Append('|'); }
    }
}
