using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Ship.Model
{
    public static class ParamSchemaRegistry
    {
        private static readonly ReadOnlyCollection<ParamSchema> schemas;
        private static readonly Dictionary<string, ParamSchema> byId;
        public static IReadOnlyList<ParamSchema> All => schemas;

        static ParamSchemaRegistry()
        {
            var list = new List<ParamSchema>
            {
                new ParamSchema("hull.v1", 1, new[]
                {
                    Required("length", ParamType.Float, 0.1, 500.0),
                    Required("profileSides", ParamType.Int, 4, 64),
                    Required("spineSegments", ParamType.Int, 2, 512),
                    OptionalEnum("capStart", "flat", "flat", "inset", "pointed"),
                    OptionalEnum("capEnd", "flat", "flat", "inset", "pointed"),
                    Optional("bevel", ParamType.Float, ParamValue.FromFloat(0), 0, 0.25),
                    Optional("twistDegrees", ParamType.Float, ParamValue.FromFloat(0), -3600, 3600),
                    Optional("spine", ParamType.Spline, ParamValue.FromSpline(new ParamSpline(new[] {
                        new ParamSplinePoint(new Vector3d(0, 0, -5)), new ParamSplinePoint(new Vector3d(0, 0, 5)) }))),
                    Optional("profileKeys", ParamType.ProfileList, ParamValue.FromProfileList(new ParamProfileList(new[] {
                        new ParamProfileKey(0, new Vector2d(1, 1)), new ParamProfileKey(1, new Vector2d(1, 1)) }))),
                    Optional("scaleCurve", ParamType.Curve, ParamValue.FromCurve(new ParamCurve(new[] {
                        new ParamCurveKey(0, 1), new ParamCurveKey(1, 1) }))),
                    Optional("twistCurve", ParamType.Curve, ParamValue.FromCurve(new ParamCurve(new[] {
                        new ParamCurveKey(0, 0), new ParamCurveKey(1, 0) })))
                }, declaredSockets: new[] { "hull_front", "hull_rear", "hull_top", "hull_left", "hull_right" },
                   declaredFaceTags: new[] { "top", "bottom", "side", "cap_start", "cap_end", "legacy_surface_frame", "cad_surface" }),
                new ParamSchema("hull.skeleton-root.v1", 1, new[]
                {
                    Required("archetype", ParamType.String, double.NegativeInfinity, double.PositiveInfinity),
                    Required("rootSpanId", ParamType.String, double.NegativeInfinity, double.PositiveInfinity),
                    Required("spanCount", ParamType.Int, 1, 512),
                    Required("junctionCount", ParamType.Int, 2, 512)
                }),
                new ParamSchema("module.nacelle.v1", 1, new[]
                {
                    Required("length", ParamType.Float, 0.1, 100),
                    Required("radius", ParamType.Float, 0.05, 25),
                    Optional("segments", ParamType.Int, ParamValue.FromInteger(16), 6, 128),
                    Optional("taper", ParamType.Float, ParamValue.FromFloat(0), -0.9, 0.9),
                    Optional("engineEnabled", ParamType.Bool, ParamValue.FromBoolean(true)),
                    Optional("crossSection", ParamType.Float2, ParamValue.FromVector2(new Vector2d(1, 1)))
                }, declaredSockets: new[] { "nacelle_front", "nacelle_rear", "nacelle_top" },
                   declaredFaceTags: new[] { "nacelle_body", "nacelle_front", "nacelle_rear", "engine_nozzle" }),
                new ParamSchema("module.parametric-part.v1", 1, new[]
                {
                    Required("moduleId", ParamType.String, double.NegativeInfinity, double.PositiveInfinity),
                    Optional("width", ParamType.Float, ParamValue.FromFloat(1), 0.01, 100),
                    Optional("height", ParamType.Float, ParamValue.FromFloat(1), 0.01, 100),
                    Optional("length", ParamType.Float, ParamValue.FromFloat(1), 0.01, 100),
                    Optional("curve", ParamType.Float, ParamValue.FromFloat(0), -2, 2),
                    Optional("taper", ParamType.Float, ParamValue.FromFloat(1), 0.05, 2),
                    Optional("roundness", ParamType.Float, ParamValue.FromFloat(1), 0, 1),
                    Optional("taperFront", ParamType.Float, ParamValue.FromFloat(1), 0.15, 2),
                    Optional("taperRear", ParamType.Float, ParamValue.FromFloat(1), 0.15, 2),
                    Optional("bulge", ParamType.Float, ParamValue.FromFloat(0), -0.45, 0.65),
                    Optional("partLocalOffset", ParamType.Float3, ParamValue.FromVector3(new Vector3d(0, 0, 0))),
                    Optional("partLocalRotation", ParamType.Float3, ParamValue.FromVector3(new Vector3d(0, 0, 0))),
                    OptionalEnum("attachmentMode", "Surface", "Surface"),
                    Optional("attachmentSlotId", ParamType.String, ParamValue.FromString("")),
                    Optional("attachmentPoint", ParamType.Float3, ParamValue.FromVector3(new Vector3d(0, 0, 0))),
                    Optional("attachmentNormal", ParamType.Float3, ParamValue.FromVector3(new Vector3d(0, 1, 0))),
                    Optional("attachmentLocalOffset", ParamType.Float3, ParamValue.FromVector3(new Vector3d(0, 0, 0))),
                    Optional("attachmentLocalRotation", ParamType.Float3, ParamValue.FromVector3(new Vector3d(0, 0, 0))),
                    Optional("attachmentFootprint", ParamType.Float2, ParamValue.FromVector2(new Vector2d(0.24, 0.24))),
                    Optional("attachmentEmbedDepth", ParamType.Float, ParamValue.FromFloat(0.02), 0, 0.1),
                    Optional("attachmentMirrorAcrossX", ParamType.Bool, ParamValue.FromBoolean(false)),
                    Optional("attachmentSymmetryPairId", ParamType.String, ParamValue.FromString("")),
                    Optional("attachmentUseHullSurfaceCoordinates", ParamType.Bool, ParamValue.FromBoolean(false)),
                    Optional("attachmentHullSurfaceUZ", ParamType.Float, ParamValue.FromFloat(0.5), 0, 1),
                    Optional("attachmentHullSurfaceTheta", ParamType.Float, ParamValue.FromFloat(0), -100000, 100000),
                    Optional("sourceSubSeed", ParamType.Int, ParamValue.FromInteger(0), -2147483648, 2147483647),
                    Optional("hasPaintSpec", ParamType.Bool, ParamValue.FromBoolean(false)),
                    Optional("paintEnabled", ParamType.Bool, ParamValue.FromBoolean(false)),
                    Optional("paintBaseColor", ParamType.Color, ParamValue.FromColor(new ParamColor(1, 1, 1, 1))),
                    Optional("paintCoatColor", ParamType.Color, ParamValue.FromColor(new ParamColor(0.12, 0.16, 0.20, 1))),
                    Optional("paintDetailColor", ParamType.Color, ParamValue.FromColor(new ParamColor(0.85, 0.68, 0.24, 1))),
                    OptionalEnum("paintFinish", "Enamel", "Enamel", "Metallic", "Matte", "Chrome"),
                    OptionalEnum("paintPattern", "Solid", "Solid", "Stripes", "Panels", "Camo", "Warning"),
                    Optional("paintCoatAmount", ParamType.Float, ParamValue.FromFloat(0.25), 0, 1)
                }, declaredFaceTags: new[] { "legacy_surface_frame", "cad_surface", "cad_root_mount" }),
                new ParamSchema("detail.inset.v1", 1, new[]
                {
                    Required("amount", ParamType.Float, 0.001, 2),
                    Optional("depth", ParamType.Float, ParamValue.FromFloat(0), -2, 2),
                    Optional("targetTag", ParamType.String, ParamValue.FromString("")),
                    Optional("segments", ParamType.Int, ParamValue.FromInteger(1), 1, 8)
                }, declaredFaceTags: new[] { "inset_inner", "inset_ring" }),
                new ParamSchema("paint.v1", 1, new[]
                {
                    Required("zone", ParamType.String, double.NegativeInfinity, double.PositiveInfinity),
                    Required("paletteKey", ParamType.String, double.NegativeInfinity, double.PositiveInfinity),
                    Optional("roughness", ParamType.Float, ParamValue.FromFloat(0.45), 0, 1),
                    Optional("metallic", ParamType.Float, ParamValue.FromFloat(0), 0, 1),
                    Optional("color", ParamType.Color, ParamValue.FromColor(new ParamColor(1, 1, 1, 1)))
                })
            };
            list.Sort((a, b) => StringComparer.Ordinal.Compare(a.SchemaId, b.SchemaId));
            byId = new Dictionary<string, ParamSchema>(StringComparer.Ordinal);
            foreach (ParamSchema schema in list) byId.Add(schema.SchemaId, schema);
            schemas = list.AsReadOnly();
        }

        public static ParamSchema Find(string schemaId)
            => schemaId != null && byId.TryGetValue(schemaId, out ParamSchema schema) ? schema : null;

        private static ParamDef Required(string name, ParamType type, double min, double max)
            => new ParamDef(name, type, min, max, ParamValue.Null, false, true);
        private static ParamDef Optional(string name, ParamType type, ParamValue value)
            => new ParamDef(name, type, double.NegativeInfinity, double.PositiveInfinity, value, true, false);
        private static ParamDef Optional(string name, ParamType type, ParamValue value, double min, double max)
            => new ParamDef(name, type, min, max, value, true, false);
        private static ParamDef OptionalEnum(string name, string defaultValue, params string[] allowed)
            => new ParamDef(name, ParamType.Enum, double.NegativeInfinity, double.PositiveInfinity,
                ParamValue.FromString(defaultValue), true, false, enumValues: allowed);
    }
}
