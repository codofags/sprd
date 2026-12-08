using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Ship.Model
{
    /// <summary>Versioned, deterministic binary persistence for authored subassembly libraries. No Unity objects are serialized.</summary>
    public static class SubassemblyLibrarySerializer
    {
        private const uint Magic = 0x4C415353; // SSAL, little-endian
        public const int CurrentFormatVersion = 3;
        private const int MaxPayloadBytes = 128 * 1024 * 1024;
        private const int MaxCollectionCount = 1_000_000;
        private const int MaxStringBytes = 4 * 1024 * 1024;

        public static void SaveFile(string path, SubassemblyAssemblyDocument assembly)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A file path is required.", nameof(path));
            File.WriteAllBytes(path, Serialize(assembly));
        }

        public static SubassemblyAssemblyDocument LoadFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("A file path is required.", nameof(path));
            return Deserialize(File.ReadAllBytes(path));
        }

        public static byte[] Serialize(SubassemblyAssemblyDocument assembly)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            SubassemblyValidationResult validation = SubassemblyValidator.Validate(assembly);
            if (!validation.IsValid) throw new InvalidDataException("Cannot serialize invalid subassembly assembly: " + string.Join("; ", validation.Issues.Select(x => x.ToString()).ToArray()));
            byte[] payload;
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                WriteDocument(writer, assembly.HostDocument);
                writer.Write(assembly.Library.Definitions.Count);
                foreach (SubassemblyDefinition definition in assembly.Library.Definitions.Values)
                {
                    WriteString(writer, definition.Id.Value); writer.Write(definition.Version);
                    WriteString(writer, definition.DisplayName); WriteString(writer, definition.Description);
                    WriteDocument(writer, definition.Document);
                    writer.Write(definition.ExposedSockets.Count);
                    foreach (ExposedSubassemblySocket socket in definition.ExposedSockets.Values)
                    {
                        WriteString(writer, socket.PublicName); WritePartId(writer, socket.PartId);
                        WriteString(writer, socket.InternalSocketName); WriteMountSpec(writer, socket.MountSpec);
                    }
                    writer.Write(definition.NestedInstances.Count);
                    foreach (SubassemblyInstance nested in definition.NestedInstances) WriteInstance(writer, nested);
                }
                writer.Write(assembly.Instances.Count);
                foreach (SubassemblyInstance instance in assembly.Instances) WriteInstance(writer, instance);
                writer.Flush(); payload = stream.ToArray();
            }
            if (payload.Length > MaxPayloadBytes) throw new InvalidDataException("Subassembly payload exceeds the configured size limit.");
            using (var output = new MemoryStream())
            using (var writer = new BinaryWriter(output, Encoding.UTF8, true))
            {
                writer.Write(Magic); writer.Write(CurrentFormatVersion); writer.Write(payload.Length);
                writer.Write(Crc32.Compute(payload)); writer.Write(payload); writer.Flush(); return output.ToArray();
            }
        }

        public static SubassemblyAssemblyDocument Deserialize(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length < 16) throw new InvalidDataException("Subassembly file is truncated.");
            using (var stream = new MemoryStream(bytes, false))
            using (var reader = new BinaryReader(stream, Encoding.UTF8, true))
            {
                if (reader.ReadUInt32() != Magic) throw new InvalidDataException("Invalid subassembly file signature.");
                int version = reader.ReadInt32();
                if (version < 1 || version > CurrentFormatVersion) throw new InvalidDataException("Unsupported subassembly format version " + version + ".");
                int length = reader.ReadInt32(); uint checksum = reader.ReadUInt32();
                if (length < 0 || length > MaxPayloadBytes || length != stream.Length - stream.Position) throw new InvalidDataException("Invalid subassembly payload length.");
                byte[] payload = reader.ReadBytes(length);
                if (payload.Length != length || Crc32.Compute(payload) != checksum) throw new InvalidDataException("Subassembly payload checksum mismatch.");
                using (var payloadStream = new MemoryStream(payload, false))
                using (var data = new BinaryReader(payloadStream, Encoding.UTF8, true))
                {
                    ShipDocument host = ReadDocument(data, version);
                    int definitionCount = ReadCount(data, "definitions");
                    var definitions = new List<SubassemblyDefinition>(definitionCount);
                    for (int i = 0; i < definitionCount; i++)
                    {
                        var id = new SubassemblyId(ReadString(data)); int definitionVersion = data.ReadInt32();
                        string name = ReadString(data), description = ReadString(data);
                        ShipDocument document = ReadDocument(data, version);
                        int socketCount = ReadCount(data, "exposed sockets");
                        var sockets = new List<ExposedSubassemblySocket>(socketCount);
                        for (int s = 0; s < socketCount; s++) sockets.Add(new ExposedSubassemblySocket(ReadString(data), ReadPartId(data), ReadString(data), ReadMountSpec(data)));
                        int nestedCount = ReadCount(data, "nested instances");
                        var nested = new List<SubassemblyInstance>(nestedCount);
                        for (int n = 0; n < nestedCount; n++) nested.Add(ReadInstance(data));
                        definitions.Add(new SubassemblyDefinition(id, definitionVersion, name, document, sockets, description, nested));
                    }
                    int instanceCount = ReadCount(data, "instances");
                    var instances = new List<SubassemblyInstance>(instanceCount);
                    for (int i = 0; i < instanceCount; i++) instances.Add(ReadInstance(data));
                    if (payloadStream.Position != payloadStream.Length) throw new InvalidDataException("Unexpected trailing bytes in subassembly payload.");
                    var result = new SubassemblyAssemblyDocument(host, new SubassemblyLibrary(definitions), instances);
                    SubassemblyValidationResult validation = SubassemblyValidator.Validate(result);
                    if (!validation.IsValid) throw new InvalidDataException("Loaded subassembly assembly failed validation: " + string.Join("; ", validation.Issues.Select(x => x.ToString()).ToArray()));
                    return result;
                }
            }
        }

        // Format v1 predates ModuleVariantId. Migration is lossless for v1 data; the field defaults to null.
        private static void WriteDocument(BinaryWriter w, ShipDocument d)
        {
            w.Write(d.Version); w.Write(d.Seed); WriteString(w, d.Archetype); WritePartId(w, d.RootPartId); w.Write(d.Revision);
            w.Write(d.Palette.Zones.Count); foreach (var p in d.Palette.Zones) { WriteString(w, p.Key); WriteColor(w, p.Value); }
            WriteParamBlock(w, d.GeneratorSettings.Parameters);
            w.Write(d.SymmetryGroups.Count);
            foreach (SymmetryGroup g in d.SymmetryGroups)
            {
                w.Write(g.Id.Hi); w.Write(g.Id.Lo); w.Write((int)g.Kind); WriteVector3(w, g.MirrorNormal); WriteVector3(w, g.Axis); w.Write(g.Count);
                w.Write(g.SourcePartIds.Count); foreach (PartId id in g.SourcePartIds) WritePartId(w, id);
            }
            w.Write(d.Parts.Count);
            foreach (Part p in d.Parts.Values)
            {
                WritePartId(w, p.Id); w.Write((int)p.Kind); w.Write(p.ParentId.HasValue); if (p.ParentId.HasValue) WritePartId(w, p.ParentId.Value);
                WriteAttachment(w, p.Attachment); WriteTransform(w, p.LocalTransform); WriteParamBlock(w, p.Params);
                w.Write((int)p.Origin); w.Write(p.Locked); w.Write(p.SymmetryGroup.HasValue);
                if (p.SymmetryGroup.HasValue) { w.Write(p.SymmetryGroup.Value.Hi); w.Write(p.SymmetryGroup.Value.Lo); }
                w.Write((int)p.SymmetryRole); w.Write(p.Tags.Count); foreach (string tag in p.Tags) WriteString(w, tag);
                w.Write(p.Functional != null); if (p.Functional != null) { w.Write(p.Functional.Mass); w.Write(p.Functional.Thrust); w.Write(p.Functional.Energy); w.Write(p.Functional.HitPoints); }
                w.Write(p.SchemaVersion); WriteNullableString(w, p.UserLabel); w.Write(p.RootMountFrame.HasValue); if (p.RootMountFrame.HasValue) WriteSocketFrame(w, p.RootMountFrame.Value);
                w.Write(p.SocketFrames.Count); foreach (var s in p.SocketFrames) { WriteString(w, s.Key); WriteSocketFrame(w, s.Value); }
                w.Write(p.RootMountSpec != null); if (p.RootMountSpec != null) WriteMountSpec(w, p.RootMountSpec);
                w.Write(p.SocketMountSpecs.Count); foreach (var s in p.SocketMountSpecs) { WriteString(w, s.Key); WriteMountSpec(w, s.Value); }
                WriteNullableString(w, p.ModuleVariantId);
            }
            WriteSkeletonGraph(w, d.SkeletonGraph);
        }

        private static ShipDocument ReadDocument(BinaryReader r, int format)
        {
            int version = r.ReadInt32(); ulong seed = r.ReadUInt64(); string archetype = ReadString(r); PartId root = ReadPartId(r); long revision = r.ReadInt64();
            int paletteCount = ReadCount(r, "palette zones"); var palette = new Dictionary<string, ColorRgba>(StringComparer.Ordinal);
            for (int i = 0; i < paletteCount; i++) palette.Add(ReadString(r), ReadColor(r));
            ParamBlock generator = ReadParamBlock(r);
            int groupCount = ReadCount(r, "symmetry groups"); var groups = new List<SymmetryGroup>(groupCount);
            for (int i = 0; i < groupCount; i++)
            {
                var id = new SymmetryGroupId(r.ReadUInt64(), r.ReadUInt64()); var kind = ReadEnum<SymmetryKind>(r.ReadInt32());
                Vector3d normal = ReadVector3(r), axis = ReadVector3(r); int count = r.ReadInt32();
                int sourceCount = ReadCount(r, "symmetry source parts"); var sources = new List<PartId>(sourceCount);
                for (int s = 0; s < sourceCount; s++) sources.Add(ReadPartId(r));
                groups.Add(new SymmetryGroup(id, kind, normal, axis, count, sources));
            }
            int partCount = ReadCount(r, "parts"); var parts = new List<Part>(partCount);
            for (int i = 0; i < partCount; i++)
            {
                PartId id = ReadPartId(r); PartKind kind = ReadEnum<PartKind>(r.ReadInt32()); PartId? parent = r.ReadBoolean() ? (PartId?)ReadPartId(r) : null;
                Attachment attachment = ReadAttachment(r); Transform3d transform = ReadTransform(r); ParamBlock parameters = ReadParamBlock(r);
                PartOrigin origin = ReadEnum<PartOrigin>(r.ReadInt32()); bool locked = r.ReadBoolean(); SymmetryGroupId? symmetry = r.ReadBoolean() ? (SymmetryGroupId?)new SymmetryGroupId(r.ReadUInt64(), r.ReadUInt64()) : null;
                SymmetryRole role = ReadEnum<SymmetryRole>(r.ReadInt32()); int tagCount = ReadCount(r, "part tags"); var tags = new List<string>(tagCount);
                for (int t = 0; t < tagCount; t++) tags.Add(ReadString(r));
                FunctionalData functional = r.ReadBoolean() ? new FunctionalData(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()) : null;
                int schemaVersion = r.ReadInt32(); string label = ReadNullableString(r); SocketFrame3d? rootFrame = r.ReadBoolean() ? (SocketFrame3d?)ReadSocketFrame(r) : null;
                int frameCount = ReadCount(r, "socket frames"); var frames = new List<KeyValuePair<string, SocketFrame3d>>(frameCount);
                for (int s = 0; s < frameCount; s++) frames.Add(new KeyValuePair<string, SocketFrame3d>(ReadString(r), ReadSocketFrame(r)));
                SocketMountSpec rootSpec = r.ReadBoolean() ? ReadMountSpec(r) : null;
                int specCount = ReadCount(r, "socket mount specs"); var specs = new List<KeyValuePair<string, SocketMountSpec>>(specCount);
                for (int s = 0; s < specCount; s++) specs.Add(new KeyValuePair<string, SocketMountSpec>(ReadString(r), ReadMountSpec(r)));
                string variant = format >= 2 ? ReadNullableString(r) : null;
                parts.Add(new Part(id, kind, parent, attachment, transform, parameters, origin, locked, symmetry, role, tags, functional,
                    schemaVersion, label, rootFrame, frames, rootSpec, specs, variant));
            }
            ShipSkeletonGraph skeleton = format >= 3 ? ReadSkeletonGraph(r) : null;
            return new ShipDocument(version, seed, archetype, new Palette(palette), root, parts, groups, new GeneratorSettings(generator), revision, skeleton);
        }

        private static void WriteSkeletonGraph(BinaryWriter w, ShipSkeletonGraph graph)
        {
            w.Write(graph != null); if (graph == null) return;
            WriteString(w, graph.RootSpanId); w.Write(graph.Junctions.Count);
            foreach (SkeletonJunction j in graph.Junctions.Values) { WriteString(w, j.Id); w.Write((int)j.Kind); }
            w.Write(graph.Spans.Count);
            foreach (SkeletonSpan span in graph.Spans.Values)
            {
                WriteString(w, span.Id); WriteString(w, span.FromJunctionId); WriteString(w, span.ToJunctionId);
                w.Write(span.Spine.Count); foreach (Vector3d point in span.Spine) WriteVector3(w, point);
                w.Write(span.TaperPower); WriteVector3(w, span.UpHint); w.Write((int)span.ProfileFamily); WriteProfile(w, span.Profile);
                w.Write((int)span.Role); w.Write((int)span.Symmetry); w.Write((int)span.HardEdges);
                w.Write(span.ProfileOverrides.Count); foreach (ProfileKey key in span.ProfileOverrides) { w.Write(key.T); WriteProfile(w, key.Parameters); }
            }
        }
        private static ShipSkeletonGraph ReadSkeletonGraph(BinaryReader r)
        {
            if (!r.ReadBoolean()) return null; string root = ReadString(r);
            int jc = ReadCount(r, "skeleton junctions"); var junctions = new List<SkeletonJunction>(jc);
            for (int i = 0; i < jc; i++) junctions.Add(new SkeletonJunction(ReadString(r), ReadEnum<JunctionKind>(r.ReadInt32())));
            int sc = ReadCount(r, "skeleton spans"); var spans = new List<SkeletonSpan>(sc);
            for (int i = 0; i < sc; i++)
            {
                string id = ReadString(r), from = ReadString(r), to = ReadString(r); int pc = ReadCount(r, "skeleton spine points");
                var points = new List<Vector3d>(pc); for (int p = 0; p < pc; p++) points.Add(ReadVector3(r));
                double taper = r.ReadDouble(); Vector3d up = ReadVector3(r); var family = ReadEnum<ProfileFamilyId>(r.ReadInt32());
                ProfileParams profile = ReadProfile(r); var role = ReadEnum<SpanRole>(r.ReadInt32()); var symmetry = ReadEnum<SpanSymmetryRole>(r.ReadInt32());
                var hard = (HardEdgeMask)r.ReadInt32(); int kc = ReadCount(r, "profile overrides"); var keys = new List<ProfileKey>(kc);
                for (int k = 0; k < kc; k++) keys.Add(new ProfileKey(r.ReadDouble(), ReadProfile(r)));
                spans.Add(new SkeletonSpan(id, from, to, points, taper, up, family, profile, role, symmetry, hard, keys));
            }
            return new ShipSkeletonGraph(root, junctions, spans);
        }
        private static void WriteProfile(BinaryWriter w, ProfileParams p)
        { w.Write(p.ChineHeight); w.Write(p.ChineAngle); w.Write(p.WidthRatio); w.Write(p.BellyFlatness); w.Write(p.LeadingEdgeSharpness); w.Write(p.DeckCrown); }
        private static ProfileParams ReadProfile(BinaryReader r)
        { return new ProfileParams(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()); }

        private static void WriteInstance(BinaryWriter w, SubassemblyInstance i)
        {
            WriteString(w, i.InstanceId); WriteString(w, i.DefinitionId.Value); WritePartId(w, i.ParentPartId); WriteAttachment(w, i.Attachment);
            WriteTransform(w, i.LocalTransform); w.Write(i.ParameterOverrides != null); if (i.ParameterOverrides != null) WriteParamBlock(w, i.ParameterOverrides);
            WriteNullableString(w, i.PublicSocketName);
        }
        private static SubassemblyInstance ReadInstance(BinaryReader r)
        {
            string id = ReadString(r); var definition = new SubassemblyId(ReadString(r)); PartId parent = ReadPartId(r); Attachment attachment = ReadAttachment(r);
            Transform3d transform = ReadTransform(r); ParamBlock overrides = r.ReadBoolean() ? ReadParamBlock(r) : null; string socket = ReadNullableString(r);
            return new SubassemblyInstance(id, definition, parent, attachment, transform, overrides, socket);
        }

        private static void WriteParamBlock(BinaryWriter w, ParamBlock p)
        {
            WriteString(w, p.SchemaId); w.Write(p.Values.Count);
            foreach (var pair in p.Values) { WriteString(w, pair.Key); WriteParamValue(w, pair.Value); }
            var extensions = p.Extensions; w.Write(extensions.Count);
            foreach (var pair in extensions) { WriteString(w, pair.Key); w.Write(pair.Value.Length); w.Write(pair.Value); }
        }
        private static ParamBlock ReadParamBlock(BinaryReader r)
        {
            string schema = ReadString(r); int valueCount = ReadCount(r, "parameter values"); var values = new Dictionary<string, ParamValue>(StringComparer.Ordinal);
            for (int i = 0; i < valueCount; i++) values.Add(ReadString(r), ReadParamValue(r));
            int extensionCount = ReadCount(r, "parameter extensions"); var extensions = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            for (int i = 0; i < extensionCount; i++) { string key = ReadString(r); int length = r.ReadInt32(); if (length < 0 || length > MaxPayloadBytes) throw new InvalidDataException("Extension payload length is invalid."); byte[] data = r.ReadBytes(length); if (data.Length != length) throw new EndOfStreamException(); extensions.Add(key, data); }
            return new ParamBlock(schema, values, extensions);
        }
        private static void WriteParamValue(BinaryWriter w, ParamValue v)
        {
            w.Write((int)v.Kind);
            switch (v.Kind)
            {
                case ParamValueKind.Float: w.Write(v.AsFloat()); break;
                case ParamValueKind.Integer: w.Write(v.AsInteger()); break;
                case ParamValueKind.Boolean: w.Write(v.AsBoolean()); break;
                case ParamValueKind.String: WriteString(w, v.AsString()); break;
                case ParamValueKind.Vector3: WriteVector3(w, v.AsVector3()); break;
                case ParamValueKind.Vector2: WriteVector2(w, v.AsVector2()); break;
                case ParamValueKind.Curve: w.Write(v.AsCurve().Keys.Count); foreach (var k in v.AsCurve().Keys) { w.Write(k.T); w.Write(k.Value); w.Write(k.InTangent); w.Write(k.OutTangent); } break;
                case ParamValueKind.Spline: w.Write(v.AsSpline().Points.Count); foreach (var p in v.AsSpline().Points) { WriteVector3(w, p.Position); w.Write(p.Roll); } break;
                case ParamValueKind.Color: WriteParamColor(w, v.AsColor()); break;
                case ParamValueKind.ProfileList: w.Write(v.AsProfileList().Keys.Count); foreach (var k in v.AsProfileList().Keys) { w.Write(k.T); WriteVector2(w, k.Size); w.Write(k.CornerRadius); } break;
                case ParamValueKind.Null: break;
                default: throw new InvalidDataException("Unsupported ParamValue kind " + v.Kind + ".");
            }
        }
        private static ParamValue ReadParamValue(BinaryReader r)
        {
            ParamValueKind kind = ReadEnum<ParamValueKind>(r.ReadInt32());
            switch (kind)
            {
                case ParamValueKind.Null: return ParamValue.Null;
                case ParamValueKind.Float: return ParamValue.FromFloat(r.ReadDouble());
                case ParamValueKind.Integer: return ParamValue.FromInteger(r.ReadInt64());
                case ParamValueKind.Boolean: return ParamValue.FromBoolean(r.ReadBoolean());
                case ParamValueKind.String: return ParamValue.FromString(ReadString(r));
                case ParamValueKind.Vector3: return ParamValue.FromVector3(ReadVector3(r));
                case ParamValueKind.Vector2: return ParamValue.FromVector2(ReadVector2(r));
                case ParamValueKind.Curve: { int n = ReadCount(r, "curve keys"); var a = new List<ParamCurveKey>(n); for (int i = 0; i < n; i++) a.Add(new ParamCurveKey(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble())); return ParamValue.FromCurve(new ParamCurve(a)); }
                case ParamValueKind.Spline: { int n = ReadCount(r, "spline points"); var a = new List<ParamSplinePoint>(n); for (int i = 0; i < n; i++) a.Add(new ParamSplinePoint(ReadVector3(r), r.ReadDouble())); return ParamValue.FromSpline(new ParamSpline(a)); }
                case ParamValueKind.Color: return ParamValue.FromColor(ReadParamColor(r));
                case ParamValueKind.ProfileList: { int n = ReadCount(r, "profile keys"); var a = new List<ParamProfileKey>(n); for (int i = 0; i < n; i++) a.Add(new ParamProfileKey(r.ReadDouble(), ReadVector2(r), r.ReadDouble())); return ParamValue.FromProfileList(new ParamProfileList(a)); }
                default: throw new InvalidDataException("Unknown ParamValue kind.");
            }
        }
        private static void WriteMountSpec(BinaryWriter w, SocketMountSpec s)
        { w.Write((int)s.SlotType); WriteString(w, s.CompatibilityKey); w.Write(s.MinimumUniformScale); w.Write(s.MaximumUniformScale); w.Write(s.AllowedPartSchemaIds.Count); foreach (string id in s.AllowedPartSchemaIds) WriteString(w, id); }
        private static SocketMountSpec ReadMountSpec(BinaryReader r)
        { SocketSlotType type = ReadEnum<SocketSlotType>(r.ReadInt32()); string key = ReadString(r); double min = r.ReadDouble(), max = r.ReadDouble(); int n = ReadCount(r, "allowed schemas"); var ids = new List<string>(n); for (int i = 0; i < n; i++) ids.Add(ReadString(r)); return new SocketMountSpec(type, key, ids, min, max); }
        private static void WriteAttachment(BinaryWriter w, Attachment a)
        { w.Write((int)a.Mode); w.Write(a.T); w.Write(a.AngleRad); w.Write(a.RadialOffset); WriteNullableString(w, a.FaceTag); w.Write(a.U); w.Write(a.V); w.Write(a.NormalOffset); WriteNullableString(w, a.SocketName); w.Write((int)a.Alignment); }
        private static Attachment ReadAttachment(BinaryReader r)
        { return new Attachment(ReadEnum<AttachmentMode>(r.ReadInt32()), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), ReadNullableString(r), r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), ReadNullableString(r), ReadEnum<Alignment>(r.ReadInt32())); }
        private static void WriteTransform(BinaryWriter w, Transform3d t) { WriteVector3(w, t.Position); w.Write(t.Rotation.X); w.Write(t.Rotation.Y); w.Write(t.Rotation.Z); w.Write(t.Rotation.W); WriteVector3(w, t.Scale); }
        private static Transform3d ReadTransform(BinaryReader r) { Vector3d p = ReadVector3(r); var q = new Quaterniond(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble()); return new Transform3d(p, q, ReadVector3(r)); }
        private static void WriteSocketFrame(BinaryWriter w, SocketFrame3d f) { WriteVector3(w, f.Position); w.Write(f.Rotation.X); w.Write(f.Rotation.Y); w.Write(f.Rotation.Z); w.Write(f.Rotation.W); }
        private static SocketFrame3d ReadSocketFrame(BinaryReader r) { Vector3d p = ReadVector3(r); return new SocketFrame3d(p, new Quaterniond(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble())); }
        private static void WritePartId(BinaryWriter w, PartId id) { w.Write(id.Hi); w.Write(id.Lo); }
        private static PartId ReadPartId(BinaryReader r) => new PartId(r.ReadUInt64(), r.ReadUInt64());
        private static void WriteVector3(BinaryWriter w, Vector3d v) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
        private static Vector3d ReadVector3(BinaryReader r) => new Vector3d(r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        private static void WriteVector2(BinaryWriter w, Vector2d v) { w.Write(v.X); w.Write(v.Y); }
        private static Vector2d ReadVector2(BinaryReader r) => new Vector2d(r.ReadDouble(), r.ReadDouble());
        private static void WriteColor(BinaryWriter w, ColorRgba c) { w.Write(c.R); w.Write(c.G); w.Write(c.B); w.Write(c.A); }
        private static ColorRgba ReadColor(BinaryReader r) => new ColorRgba(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        private static void WriteParamColor(BinaryWriter w, ParamColor c) { w.Write(c.R); w.Write(c.G); w.Write(c.B); w.Write(c.A); }
        private static ParamColor ReadParamColor(BinaryReader r) => new ParamColor(r.ReadDouble(), r.ReadDouble(), r.ReadDouble(), r.ReadDouble());
        private static void WriteNullableString(BinaryWriter w, string s) { w.Write(s != null); if (s != null) WriteString(w, s); }
        private static string ReadNullableString(BinaryReader r) => r.ReadBoolean() ? ReadString(r) : null;
        private static void WriteString(BinaryWriter w, string s) { byte[] b = Encoding.UTF8.GetBytes(s ?? string.Empty); if (b.Length > MaxStringBytes) throw new InvalidDataException("String exceeds size limit."); w.Write(b.Length); w.Write(b); }
        private static string ReadString(BinaryReader r) { int n = r.ReadInt32(); if (n < 0 || n > MaxStringBytes) throw new InvalidDataException("Invalid string length."); byte[] b = r.ReadBytes(n); if (b.Length != n) throw new EndOfStreamException(); return new UTF8Encoding(false, true).GetString(b); }
        private static int ReadCount(BinaryReader r, string label) { int n = r.ReadInt32(); if (n < 0 || n > MaxCollectionCount) throw new InvalidDataException("Invalid " + label + " count."); return n; }
        private static T ReadEnum<T>(int value) where T : struct { if (!Enum.IsDefined(typeof(T), value)) throw new InvalidDataException("Invalid " + typeof(T).Name + " value " + value + "."); return (T)Enum.ToObject(typeof(T), value); }

        private static class Crc32
        {
            private static readonly uint[] Table = BuildTable();
            public static uint Compute(byte[] bytes) { uint crc = 0xFFFFFFFFu; for (int i = 0; i < bytes.Length; i++) crc = Table[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8); return ~crc; }
            private static uint[] BuildTable() { var table = new uint[256]; for (uint i = 0; i < table.Length; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; table[i] = c; } return table; }
        }
    }
}
