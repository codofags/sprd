using System;
using System.Collections.Generic;
using UnityEngine;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>
    /// Builds the versioned module.nacelle.v1 authoring schema with the existing CAD loft kernel.
    /// This is a schema adapter only: topology construction and render baking remain on CadLoft/HalfEdgeMeshBaker.
    /// Local geometry is kept separate from the exact evaluated affine transform.
    /// </summary>
    public static class DocumentNacelleGeometryBuilder
    {
        public static bool TryBuild(EvaluatedPart part, out HalfEdgeMesh topology,
            out RenderMeshData renderData, out bool engineEnabled, out string error)
        {
            topology = null;
            renderData = null;
            engineEnabled = false;
            error = string.Empty;
            if (part == null) throw new ArgumentNullException(nameof(part));
            if (part.Source.Kind != PartKind.Module || part.Parameters.SchemaId != "module.nacelle.v1")
            {
                error = "Expected a Module part using module.nacelle.v1.";
                return false;
            }

            ParamBlock parameters = part.Parameters;
            double length, radius, taper;
            long segments;
            if (!TryFloat(parameters, "length", out length) || !TryFloat(parameters, "radius", out radius) ||
                !TryInteger(parameters, "segments", out segments))
            {
                error = "Nacelle requires finite length, radius and integer segments parameters.";
                return false;
            }
            if (!Finite(length) || !Finite(radius) || length <= 0d || length > 100d ||
                radius <= 0d || radius > 25d || segments < 6 || segments > 128)
            {
                error = "Nacelle dimensions or segment count are outside module.nacelle.v1 limits.";
                return false;
            }
            if (!TryFloat(parameters, "taper", out taper)) taper = 0d;
            if (!Finite(taper) || taper < -0.9d || taper > 0.9d)
            {
                error = "Nacelle taper must be finite and in [-0.9, 0.9].";
                return false;
            }

            Vector2d crossSection = new Vector2d(1d, 1d);
            if (parameters.TryGetValue("crossSection", out ParamValue crossValue))
            {
                if (crossValue.Kind != ParamValueKind.Vector2)
                {
                    error = "crossSection must be a Float2 value.";
                    return false;
                }
                crossSection = crossValue.AsVector2();
            }
            if (!Finite(crossSection.X) || !Finite(crossSection.Y) || crossSection.X <= 0d || crossSection.Y <= 0d ||
                crossSection.X > 10d || crossSection.Y > 10d)
            {
                error = "Nacelle crossSection multipliers must be finite and in (0, 10].";
                return false;
            }
            if (parameters.TryGetValue("engineEnabled", out ParamValue engineValue))
            {
                if (engineValue.Kind != ParamValueKind.Boolean)
                {
                    error = "engineEnabled must be a Boolean value.";
                    return false;
                }
                engineEnabled = engineValue.AsBoolean();
            }

            try
            {
                float halfX = (float)(radius * crossSection.X);
                float halfY = (float)(radius * crossSection.Y);
                float halfLength = (float)(length * 0.5d);
                int count = (int)segments;
                // +Z is the nacelle front; taper > 0 narrows the front and widens the rear.
                float rearScale = (float)(1d + taper);
                float frontScale = (float)(1d - taper);
                float[] stations = { -halfLength, -halfLength * 0.28f, halfLength * 0.28f, halfLength };
                float[] scales = { rearScale, 1.035f, 1.035f, frontScale };
                // Every station uses the same authored contour topology: same profile kind,
                // vertex count, angular order and correspondence. Only its coordinates scale.
                // Keep one owner-scoped ProfileId so CadLoft recognizes these as morph-compatible
                // sections instead of unrelated contours with different topology identities.
                string profileTopologyId = "document.nacelle." + part.Source.Id + ".profile";
                var sections = new List<CadLoftSection>(stations.Length);
                for (int s = 0; s < stations.Length; s++)
                {
                    var points = new List<Vector2>(count);
                    for (int i = 0; i < count; i++)
                    {
                        double angle = Math.PI * 2d * i / count;
                        points.Add(new Vector2(
                            (float)(Math.Cos(angle) * halfX * scales[s]),
                            (float)(Math.Sin(angle) * halfY * scales[s])));
                    }
                    Profile2D profile = Profile2D.Create(
                        profileTopologyId, ProfileKind.Custom, points);
                    sections.Add(new CadLoftSection(stations[s], profile));
                }

                topology = CadLoft.BuildTopology(sections, new CadLoftOptions
                {
                    closeEnds = true,
                    closeStartCap = true,
                    closeEndCap = true,
                    subdivisionsPerSegment = 2,
                    sectionEpsilon = MeshGeometryTolerance.Position,
                    interpolation = CadLoftInterpolation.Linear,
                    allowProfileResampling = false
                });
                TopologyValidationReport validation = HalfEdgeTopologyValidator.Validate(topology, true);
                if (!validation.IsValid)
                {
                    error = "Nacelle CAD loft failed closed-manifold validation: " + validation.ToSummary();
                    topology = null;
                    return false;
                }
                if (!HalfEdgeMeshBaker.TryBuildRenderData(topology, out renderData, out error))
                {
                    topology = null;
                    renderData = null;
                    error = "Nacelle render bake failed: " + error;
                    return false;
                }
                return true;
            }
            catch (Exception exception)
            {
                topology = null;
                renderData = null;
                error = exception.Message;
                return false;
            }
        }

        private static bool TryFloat(ParamBlock block, string key, out double value)
        {
            value = 0d;
            if (!block.Values.TryGetValue(key, out ParamValue parameter) || parameter.Kind != ParamValueKind.Float)
                return false;
            value = parameter.AsFloat();
            return true;
        }

        private static bool TryInteger(ParamBlock block, string key, out long value)
        {
            value = 0;
            if (!block.Values.TryGetValue(key, out ParamValue parameter) || parameter.Kind != ParamValueKind.Integer)
                return false;
            value = parameter.AsInteger();
            return true;
        }

        private static bool Finite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
