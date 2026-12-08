using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Canonical topology-first wing generator. Half-Edge geometry is the only authoring output;
    /// render meshes are produced by ModuleGeometryPart at the assembly boundary.
    /// </summary>
    public static class WingGeometryBuilder
    {
        private const string AirfoilProfileId = "profile.wing.airfoil.v1";
        private const int RegularSpanSteps = 72;
        private const int RegularChordSteps = 48;

        /// <summary>Returns every wing-authored solid and overlay as canonical Half-Edge geometry.</summary>
        internal static IList<ModuleGeometryPart> BuildTopologyParts(WingProfile profile, WingSide side,
            float armorThickness, float innerPayloadWidth, float outerPayloadWidth)
        {
            ValidateInputs(profile, side, armorThickness);
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            try
            {
                parts.AddRange(BuildStructuralTopologyParts(profile, side, armorThickness));

                parts.Add(new ModuleGeometryPart("Wing_ArmorPanel_" + profile.Variant + "_" + side,
                    BuildRegularMappedSurfaceTopology(profile, side, profile.Planform, profile.EnergyWindow,
                        profile.PanelLift, "Wing_ArmorPanel_"), null, null));
                parts.Add(new ModuleGeometryPart("Wing_EnergyInset_" + profile.Variant + "_" + side,
                    BuildEnergyInsetTopology(profile, side), null, null));

                float accentLift = Mathf.Max(0.030f, profile.PanelLift + 0.012f);
                parts.Add(new ModuleGeometryPart("Wing_ArmorAccent_Red_" + profile.Variant + "_" + side,
                    BuildRegularMappedSurfaceTopology(profile, side, profile.AccentPanel, null,
                        accentLift, "Wing_ArmorAccent_Red_"), null, null));

                float goldLift = Mathf.Max(0.026f, profile.PanelLift + 0.008f);
                parts.Add(new ModuleGeometryPart("Wing_ArmorAccent_GoldRoot_" + profile.Variant + "_" + side,
                    BuildRegularMappedSurfaceTopology(profile, side, profile.GoldRootPanel, null,
                        goldLift, "Wing_ArmorAccent_GoldRoot_"), null, null));

                float u0 = profile.Span * 0.08f;
                float u1 = profile.Span * 0.96f;
                Profile2D leadingStrip = WingProfile.BuildLongitudinalPanel(profile.Stations, u0, u1,
                    0.035f, 0.105f, "profile.wing.leading-strip.v2");
                float leadingLift = Mathf.Max(0.034f, profile.PanelLift + 0.014f);
                parts.Add(new ModuleGeometryPart("Wing_LeadingEdgeAccent_" + profile.Variant + "_" + side,
                    BuildRegularMappedSurfaceTopology(profile, side, leadingStrip, null,
                        leadingLift, "Wing_LeadingEdgeAccent_"), null, null));

                AddUnderwingPylons(parts, profile, side, armorThickness, innerPayloadWidth, outerPayloadWidth);
                return parts.AsReadOnly();
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
        }

        /// <summary>Structural subset retained for callers that need only shell and variant solids.</summary>
        internal static IList<ModuleGeometryPart> BuildStructuralTopologyParts(WingProfile profile, WingSide side, float armorThickness)
        {
            ValidateInputs(profile, side, armorThickness);
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();
            try
            {
                HalfEdgeMesh shell = BuildMainShellTopology(profile, side);
                ValidateClosedTopology(shell, "Wing main shell");
                parts.Add(new ModuleGeometryPart("Wing_MainShell_" + profile.Variant + "_" + side, shell, null, null));
                if (profile.Variant == WingVariant.TwinXWing)
                {
                    HalfEdgeMesh upper = BuildAuxiliaryBladeTopology(profile, side, 1f);
                    HalfEdgeMesh lower = BuildAuxiliaryBladeTopology(profile, side, -1f);
                    ValidateClosedTopology(upper, "Wing upper auxiliary blade");
                    ValidateClosedTopology(lower, "Wing lower auxiliary blade");
                    parts.Add(new ModuleGeometryPart("Wing_TwinX_Upper_" + side, upper, null, null));
                    parts.Add(new ModuleGeometryPart("Wing_TwinX_Lower_" + side, lower, null, null));
                }
                else if (profile.Variant == WingVariant.HeavyBoxThrusterWing)
                {
                    HalfEdgeMesh tip = BuildTipThrusterTopology(profile, side, armorThickness);
                    ValidateClosedTopology(tip, "Wing tip thruster");
                    parts.Add(new ModuleGeometryPart("Wing_TipBoxThruster_" + side, tip, null, null));
                }
                return parts.AsReadOnly();
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
        }

        public static Vector3 MapSurfacePoint(WingProfile profile, WingSide side,
            float span, float chord, float verticalOffset = 0f)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            WingProfileStation station = profile.Sample(span);
            float t = Mathf.Clamp01((chord - station.LeadingEdge) / station.Chord);
            float upper = EvaluateAirfoilTop(t) * station.HalfThickness;
            float sideSign = side == WingSide.Right ? -1f : 1f;
            return new Vector3(sideSign * chord, station.CenterY + upper + verticalOffset, -span);
        }

        private static void AddUnderwingPylons(List<ModuleGeometryPart> destination, WingProfile profile,
            WingSide side, float armorThickness, float innerPayloadWidth, float outerPayloadWidth)
        {
            float sideSign = side == WingSide.Right ? -1f : 1f;
            float pylonDepth = Mathf.Clamp(armorThickness * 1.1f, 0.04f, 0.12f);
            float pylonChordLength = Mathf.Max(0.15f, profile.RootChord * 0.105f);
            float pylonSpanWidth = Mathf.Max(0.075f, profile.Span * 0.022f);
            int pylonCount = WingHardpointLayout.GetCount(profile.Span, innerPayloadWidth, outerPayloadWidth);
            for (int i = 0; i < pylonCount; i++)
            {
                float u = WingHardpointLayout.GetSpan(profile, i, innerPayloadWidth, outerPayloadWidth);
                WingProfileStation station = profile.Sample(u);
                float chordFraction = WingHardpointLayout.GetChordFraction(i);
                float chord = station.LeadingEdge + station.Chord * chordFraction;
                float x = sideSign * chord;
                float lowerY = station.CenterY - station.HalfThickness * 0.22f - pylonDepth * 0.72f;
                float halfX = Mathf.Max(0.025f, pylonChordLength * 0.5f);
                float halfY = Mathf.Max(0.015f, pylonDepth * 0.5f);
                float halfZ = Mathf.Max(0.025f, pylonSpanWidth);
                float minHalf = Mathf.Min(halfX, halfY);
                Profile2D section = ProfileLibrary.BeveledOctagon(halfX, halfY, minHalf * 0.24f);
                string partId = "Wing_Pylon_" + (i + 1) + "_" + profile.Variant + "_" + side;
                ModuleGeometryPart pylon = CadBevelBuilder.BuildBeveledPrismPart(partId, section,
                    halfZ * 2f, minHalf * 0.14f, halfZ * 0.16f, null,
                    ModuleGeometryUtility.Translation(new Vector3(x, lowerY - pylonDepth * 0.5f, -u)));
                destination.Add(pylon);
            }
        }

        private static HalfEdgeMesh BuildRegularMappedSurfaceTopology(WingProfile profile, WingSide side,
            Profile2D region, Profile2D exclusion, float lift, string partPrefix)
        {
            if (region == null || region.Count < 3) throw new ArgumentException("Wing overlay region is invalid.", nameof(region));
            int spanSteps = RegularSpanSteps;
            int chordSteps = RegularChordSteps;
            Vector2[,] grid = new Vector2[spanSteps + 1, chordSteps + 1];
            for (int i = 0; i <= spanSteps; i++)
            for (int j = 0; j <= chordSteps; j++)
            {
                float u = profile.Span * i / spanSteps;
                WingProfileStation station = profile.Sample(u);
                grid[i, j] = new Vector2(u, station.LeadingEdge + station.Chord * (j / (float)chordSteps));
            }

            // Compact the selected raster region: unused grid vertices are not added to Half-Edge storage.
            // The shared index map still guarantees adjacent selected cells share stable grid vertices.
            int[,] vertexMap = new int[spanSteps + 1, chordSteps + 1];
            for (int i = 0; i <= spanSteps; i++)
                for (int j = 0; j <= chordSteps; j++) vertexMap[i, j] = -1;
            List<KernelVector3> positions = new List<KernelVector3>();
            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>();
            for (int i = 0; i < spanSteps; i++)
            for (int j = 0; j < chordSteps; j++)
            {
                Vector2 a = grid[i, j];
                Vector2 b = grid[i + 1, j];
                Vector2 c = grid[i + 1, j + 1];
                Vector2 d = grid[i, j + 1];
                Vector2 center = (a + b + c + d) * 0.25f;
                bool inside = PointInsidePolygon(region, center) && PointInsidePolygon(region, a) &&
                    PointInsidePolygon(region, b) && PointInsidePolygon(region, c) && PointInsidePolygon(region, d);
                if (!inside || (exclusion != null && PointInsidePolygon(exclusion, center))) continue;
                int ia = GetOrAddGridVertex(positions, vertexMap, grid, i, j, profile, side, lift);
                int ib = GetOrAddGridVertex(positions, vertexMap, grid, i + 1, j, profile, side, lift);
                int ic = GetOrAddGridVertex(positions, vertexMap, grid, i + 1, j + 1, profile, side, lift);
                int id = GetOrAddGridVertex(positions, vertexMap, grid, i, j + 1, profile, side, lift);
                AddQuadAsTriangles(positions, faces, new[] { ia, ib, ic, id }, Vector3.up);
            }
            if (faces.Count == 0)
                throw new InvalidOperationException("Regular wing panel grid produced no cells for " + region.ProfileId + ".");
            return BuildTopology(positions, faces, "Wing overlay " + partPrefix + profile.Variant + " " + side, false);
        }

        private static int GetOrAddGridVertex(List<KernelVector3> positions, int[,] vertexMap, Vector2[,] grid,
            int spanIndex, int chordIndex, WingProfile profile, WingSide side, float lift)
        {
            int index = vertexMap[spanIndex, chordIndex];
            if (index >= 0) return index;
            Vector2 uv = grid[spanIndex, chordIndex];
            index = positions.Count;
            positions.Add(ToKernel(MapSurfacePoint(profile, side, uv.x, uv.y, lift)));
            vertexMap[spanIndex, chordIndex] = index;
            return index;
        }

        private static HalfEdgeMesh BuildEnergyInsetTopology(WingProfile profile, WingSide side)
        {
            int spanSteps = RegularSpanSteps;
            int chordSteps = RegularChordSteps;
            Vector2[,] grid = new Vector2[spanSteps + 1, chordSteps + 1];
            for (int i = 0; i <= spanSteps; i++)
            for (int j = 0; j <= chordSteps; j++)
            {
                float u = profile.Span * i / spanSteps;
                WingProfileStation station = profile.Sample(u);
                grid[i, j] = new Vector2(u, station.LeadingEdge + station.Chord * (j / (float)chordSteps));
            }
            bool[,] cells = new bool[spanSteps, chordSteps];
            for (int i = 0; i < spanSteps; i++)
            for (int j = 0; j < chordSteps; j++)
            {
                Vector2 center = (grid[i, j] + grid[i + 1, j] + grid[i + 1, j + 1] + grid[i, j + 1]) * 0.25f;
                cells[i, j] = PointInsidePolygon(profile.EnergyWindow, center);
            }

            List<KernelVector3> positions = new List<KernelVector3>();
            List<HalfEdgeFaceInput> faces = new List<HalfEdgeFaceInput>();
            int[,] bottomVertices = CreateUnassignedGrid(spanSteps + 1, chordSteps + 1);
            int[,] topVertices = CreateUnassignedGrid(spanSteps + 1, chordSteps + 1);
            int added = 0;
            for (int i = 0; i < spanSteps; i++)
            for (int j = 0; j < chordSteps; j++)
            {
                if (!cells[i, j]) continue;
                int b00 = GetOrAddInsetVertex(positions, bottomVertices, grid, i, j, profile, side, true);
                int b10 = GetOrAddInsetVertex(positions, bottomVertices, grid, i + 1, j, profile, side, true);
                int b11 = GetOrAddInsetVertex(positions, bottomVertices, grid, i + 1, j + 1, profile, side, true);
                int b01 = GetOrAddInsetVertex(positions, bottomVertices, grid, i, j + 1, profile, side, true);
                AddQuadAsTriangles(positions, faces, new[] { b00, b10, b11, b01 }, Vector3.down);

                bool leadingBoundary = j == 0 || !cells[i, j - 1];
                bool tipBoundary = i == spanSteps - 1 || !cells[i + 1, j];
                bool trailingBoundary = j == chordSteps - 1 || !cells[i, j + 1];
                bool rootBoundary = i == 0 || !cells[i - 1, j];
                if (leadingBoundary)
                {
                    int t00 = GetOrAddInsetVertex(positions, topVertices, grid, i, j, profile, side, false);
                    int t10 = GetOrAddInsetVertex(positions, topVertices, grid, i + 1, j, profile, side, false);
                    Vector3 spanDirection = (ToUnity(positions[b10]) - ToUnity(positions[b00])).normalized;
                    Vector3 normal = Vector3.Cross(Vector3.up, spanDirection).normalized * (side == WingSide.Right ? -1f : 1f);
                    AddQuadAsTriangles(positions, faces, new[] { t00, b00, b10, t10 }, normal);
                }
                if (tipBoundary)
                {
                    int t10 = GetOrAddInsetVertex(positions, topVertices, grid, i + 1, j, profile, side, false);
                    int t11 = GetOrAddInsetVertex(positions, topVertices, grid, i + 1, j + 1, profile, side, false);
                    Vector3 chordDirection = (ToUnity(positions[b01]) - ToUnity(positions[b00])).normalized;
                    Vector3 normal = Vector3.Cross(Vector3.up, chordDirection).normalized * (side == WingSide.Right ? -1f : 1f);
                    AddQuadAsTriangles(positions, faces, new[] { t10, b10, b11, t11 }, normal);
                }
                if (trailingBoundary)
                {
                    int t11 = GetOrAddInsetVertex(positions, topVertices, grid, i + 1, j + 1, profile, side, false);
                    int t01 = GetOrAddInsetVertex(positions, topVertices, grid, i, j + 1, profile, side, false);
                    Vector3 spanDirection = (ToUnity(positions[b10]) - ToUnity(positions[b00])).normalized;
                    Vector3 normal = -Vector3.Cross(Vector3.up, spanDirection).normalized * (side == WingSide.Right ? -1f : 1f);
                    AddQuadAsTriangles(positions, faces, new[] { t11, b11, b01, t01 }, normal);
                }
                if (rootBoundary)
                {
                    int t01 = GetOrAddInsetVertex(positions, topVertices, grid, i, j + 1, profile, side, false);
                    int t00 = GetOrAddInsetVertex(positions, topVertices, grid, i, j, profile, side, false);
                    Vector3 chordDirection = (ToUnity(positions[b01]) - ToUnity(positions[b00])).normalized;
                    Vector3 normal = -Vector3.Cross(Vector3.up, chordDirection).normalized * (side == WingSide.Right ? -1f : 1f);
                    AddQuadAsTriangles(positions, faces, new[] { t01, b01, b00, t00 }, normal);
                }
                added++;
            }
            if (added == 0) throw new InvalidOperationException("Energy inset raster produced no cells for " + profile.EnergyWindow.ProfileId + ".");
            return BuildTopology(positions, faces, "Wing energy inset " + profile.Variant + " " + side, false);
        }

        private static int[,] CreateUnassignedGrid(int width, int height)
        {
            int[,] result = new int[width, height];
            for (int i = 0; i < width; i++)
                for (int j = 0; j < height; j++) result[i, j] = -1;
            return result;
        }

        private static int GetOrAddInsetVertex(List<KernelVector3> positions, int[,] vertexMap, Vector2[,] grid,
            int spanIndex, int chordIndex, WingProfile profile, WingSide side, bool bottom)
        {
            int index = vertexMap[spanIndex, chordIndex];
            if (index >= 0) return index;
            Vector2 uv = grid[spanIndex, chordIndex];
            float offset = bottom ? profile.PanelLift - profile.RecessDepth : profile.PanelLift - 0.001f;
            index = positions.Count;
            positions.Add(ToKernel(MapSurfacePoint(profile, side, uv.x, uv.y, offset)));
            vertexMap[spanIndex, chordIndex] = index;
            return index;
        }

        private static void AddQuadAsTriangles(IList<KernelVector3> positions, IList<HalfEdgeFaceInput> faces,
            int[] quad, Vector3 desiredNormal)
        {
            faces.Add(CreateOrientedFace(positions, new[] { quad[0], quad[1], quad[2] }, desiredNormal));
            faces.Add(CreateOrientedFace(positions, new[] { quad[0], quad[2], quad[3] }, desiredNormal));
        }

        private static HalfEdgeFaceInput CreateOrientedFace(IList<KernelVector3> positions, int[] indices, Vector3 desiredNormal)
        {
            Vector3 normal = Vector3.zero;
            for (int i = 0; i < indices.Length; i++)
            {
                Vector3 a = ToUnity(positions[indices[i]]);
                Vector3 b = ToUnity(positions[indices[(i + 1) % indices.Length]]);
                normal.x += (a.y - b.y) * (a.z + b.z);
                normal.y += (a.z - b.z) * (a.x + b.x);
                normal.z += (a.x - b.x) * (a.y + b.y);
            }
            if (normal.sqrMagnitude < 1e-12f) throw new InvalidOperationException("Wing topology generated a degenerate polygon face.");
            if (Vector3.Dot(normal, desiredNormal) < 0f) Array.Reverse(indices);
            return new HalfEdgeFaceInput(indices);
        }

        private static HalfEdgeMesh BuildTopology(IList<KernelVector3> positions, IList<HalfEdgeFaceInput> faces,
            string description, bool closed)
        {
            HalfEdgeMesh mesh;
            TopologyValidationReport report;
            string error;
            if (!HalfEdgeMeshBuilder.FromPolygons(positions, faces, out mesh, out report, out error))
                throw new InvalidOperationException(description + " topology build failed: " + error +
                    (report == null ? string.Empty : " " + report.ToSummary()));
            report = HalfEdgeTopologyValidator.Validate(mesh, closed);
            if (!report.IsValid) throw new InvalidOperationException(description + " topology is invalid: " + report.ToSummary());
            return mesh;
        }

        private static HalfEdgeMesh BuildMainShellTopology(WingProfile profile, WingSide side)
        {
            List<CadLoftSection> sections = new List<CadLoftSection>(profile.Stations.Count);
            for (int i = profile.Stations.Count - 1; i >= 0; i--)
            {
                WingProfileStation station = profile.Stations[i];
                sections.Add(new CadLoftSection(-station.Span, CreateAirfoilSection(station, side)));
            }
            return CadLoft.BuildTopology(sections, new CadLoftOptions
            {
                closeEnds = true, closeStartCap = true, closeEndCap = true, subdivisionsPerSegment = 1
            });
        }

        private static HalfEdgeMesh BuildAuxiliaryBladeTopology(WingProfile profile, WingSide side, float verticalSign)
        {
            float start = profile.Span * 0.20f;
            float end = profile.Span * 0.82f;
            float[] fractions = { 0f, 0.42f, 1f };
            List<CadLoftSection> sections = new List<CadLoftSection>(fractions.Length);
            for (int i = fractions.Length - 1; i >= 0; i--)
            {
                float t = fractions[i];
                float u = Mathf.Lerp(start, end, t);
                WingProfileStation baseStation = profile.Sample(u);
                float chord = baseStation.Chord * Mathf.Lerp(0.50f, 0.36f, t);
                float lead = baseStation.LeadingEdge + baseStation.Chord * Mathf.Lerp(0.20f, 0.45f, t);
                lead += verticalSign * Mathf.Tan(profile.XWingSpreadDegrees * Mathf.Deg2Rad) * (u - start) * 0.42f;
                float half = baseStation.HalfThickness * 0.40f;
                float separation = baseStation.HalfThickness + half + 0.025f + profile.RootChord * 0.10f * t;
                WingProfileStation aux = new WingProfileStation(u, lead, chord, half, baseStation.CenterY + verticalSign * separation);
                sections.Add(new CadLoftSection(-u, CreateAirfoilSection(aux, side)));
            }
            return CadLoft.BuildTopology(sections, new CadLoftOptions { closeEnds = true, subdivisionsPerSegment = 1 });
        }

        private static HalfEdgeMesh BuildTipThrusterTopology(WingProfile profile, WingSide side, float armorThickness)
        {
            float[] fractions = { 0.66f, 0.82f, 0.97f };
            List<CadLoftSection> sections = new List<CadLoftSection>(fractions.Length);
            for (int i = fractions.Length - 1; i >= 0; i--)
            {
                float u = profile.Span * fractions[i];
                WingProfileStation station = profile.Sample(u);
                float centerX = station.LeadingEdge + station.Chord * 0.70f;
                float halfX = Mathf.Max(0.10f, station.Chord * 0.18f);
                float halfY = Mathf.Max(armorThickness * 1.10f, station.HalfThickness * 1.12f);
                float chamfer = Mathf.Min(halfX, halfY) * 0.30f;
                List<Vector2> points = new List<Vector2>
                {
                    new Vector2(centerX-halfX+chamfer, station.CenterY-halfY), new Vector2(centerX+halfX-chamfer, station.CenterY-halfY),
                    new Vector2(centerX+halfX, station.CenterY-halfY+chamfer), new Vector2(centerX+halfX, station.CenterY+halfY-chamfer),
                    new Vector2(centerX+halfX-chamfer, station.CenterY+halfY), new Vector2(centerX-halfX+chamfer, station.CenterY+halfY),
                    new Vector2(centerX-halfX, station.CenterY+halfY-chamfer), new Vector2(centerX-halfX, station.CenterY-halfY+chamfer)
                };
                float sign = side == WingSide.Right ? -1f : 1f;
                for (int j = 0; j < points.Count; j++) points[j] = new Vector2(points[j].x * sign, points[j].y);
                if (Profile2D.CalculateSignedArea(points) < 0f) points.Reverse();
                sections.Add(new CadLoftSection(-u, Profile2D.Create("profile.wing.tip-thruster.oct8.v1", ProfileKind.BeveledOctagon, points)));
            }
            return CadLoft.BuildTopology(sections, new CadLoftOptions { closeEnds = true, subdivisionsPerSegment = 1 });
        }

        private static Profile2D CreateAirfoilSection(WingProfileStation station, WingSide side)
        {
            float sideSign = side == WingSide.Right ? -1f : 1f;
            List<Vector2> points = new List<Vector2>(6)
            {
                new Vector2(station.LeadingEdge, station.CenterY),
                new Vector2(station.LeadingEdge + station.Chord * 0.22f, station.CenterY + station.HalfThickness),
                new Vector2(station.LeadingEdge + station.Chord * 0.72f, station.CenterY + station.HalfThickness * 0.38f),
                new Vector2(station.LeadingEdge + station.Chord, station.CenterY),
                new Vector2(station.LeadingEdge + station.Chord * 0.72f, station.CenterY - station.HalfThickness * 0.38f),
                new Vector2(station.LeadingEdge + station.Chord * 0.22f, station.CenterY - station.HalfThickness)
            };
            for (int i = 0; i < points.Count; i++) points[i] = new Vector2(points[i].x * sideSign, points[i].y);
            if (Profile2D.CalculateSignedArea(points) < 0f) points.Reverse();
            return Profile2D.Create(AirfoilProfileId, ProfileKind.AirfoilSection, points);
        }

        private static bool PointInsidePolygon(Profile2D polygon, Vector2 point)
        {
            if (polygon == null || polygon.Count < 3) return false;
            bool inside = false;
            IReadOnlyList<Vector2> points = polygon.Points;
            for (int i = 0, j = points.Count - 1; i < points.Count; j = i++)
            {
                Vector2 a = points[i];
                Vector2 b = points[j];
                bool crosses = ((a.y > point.y) != (b.y > point.y)) &&
                    (point.x < (b.x - a.x) * (point.y - a.y) /
                        ((b.y - a.y) + Mathf.Sign(b.y - a.y) * 1e-9f) + a.x);
                if (crosses) inside = !inside;
            }
            return inside;
        }

        private static void ValidateInputs(WingProfile profile, WingSide side, float armorThickness)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!Enum.IsDefined(typeof(WingSide), side)) throw new ArgumentOutOfRangeException(nameof(side));
            if (float.IsNaN(armorThickness) || float.IsInfinity(armorThickness) || armorThickness <= 0f)
                throw new ArgumentOutOfRangeException(nameof(armorThickness));
        }

        private static void ValidateClosedTopology(HalfEdgeMesh topology, string description)
        {
            TopologyValidationReport report = HalfEdgeTopologyValidator.Validate(topology, true);
            if (!report.IsValid) throw new InvalidOperationException(description + " is not a valid closed CAD solid: " + report.ToSummary());
            for (int i = 0; i < topology.EdgeCount; i++)
                if (topology.GetEdge(i).IsBoundary)
                    throw new InvalidOperationException(description + " contains an unintended boundary edge.");
        }

        private static KernelVector3 ToKernel(Vector3 value) { return new KernelVector3(value.x, value.y, value.z); }
        private static Vector3 ToUnity(KernelVector3 value) { return new Vector3(value.X, value.Y, value.Z); }

        private static float EvaluateAirfoilTop(float t)
        {
            t = Mathf.Clamp01(t);
            if (t <= 0.22f) return Mathf.Lerp(0f, 1f, t / 0.22f);
            if (t <= 0.72f) return Mathf.Lerp(1f, 0.38f, (t - 0.22f) / 0.50f);
            return Mathf.Lerp(0.38f, 0f, (t - 0.72f) / 0.28f);
        }
    }
}
