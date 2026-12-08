using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using SporeShipCreator;

namespace SporeShipCreator.EditorTools
{
    /// <summary>
    /// Diagnostic-only visualizer for MM3 exact planar arrangement/DCEL output.
    /// Screen-space fill is a display rasterization of already-certified contours; it is not
    /// used to construct geometry, classify points, or modify the exact arrangement.
    /// </summary>
    public sealed class MM3ExactGeometryPreviewWindow : EditorWindow
    {
        private enum Scenario
        {
            AnnulusWithoutCuts = 0,
            OuterToHoleBridge = 1,
            HoleToHoleBridge = 2,
            CrossingCuts = 3
        }

        private sealed class PreviewSnapshot
        {
            public ExactPlanarDcelBuildResult Build;
            public ExactPlanarDcelFaceExtractionResult Extraction;
            public int BoundarySegmentCount;
            public string ScenarioDescription;
        }

        private static readonly Color[] FragmentColors =
        {
            new Color(0.18f, 0.72f, 0.92f, 0.23f),
            new Color(0.98f, 0.62f, 0.20f, 0.23f),
            new Color(0.35f, 0.82f, 0.48f, 0.23f),
            new Color(0.72f, 0.48f, 0.92f, 0.23f),
            new Color(0.95f, 0.42f, 0.55f, 0.23f),
            new Color(0.45f, 0.78f, 0.72f, 0.23f)
        };

        private static readonly Color ConstraintColor = new Color(1.0f, 0.58f, 0.16f, 1.0f);
        private static readonly Color CanvasBackground = new Color(0.105f, 0.115f, 0.13f, 1.0f);

        private Scenario scenario = Scenario.OuterToHoleBridge;
        private PreviewSnapshot snapshot;
        private MM3ShipDocumentPreviewController shipDocumentPreview;
        private int selectedSurfaceIndex;
        private int selectedFaceIndex;
        private int cutStartEdgeIndex;
        private int cutEndEdgeIndex = 2;
        private bool applyNativeCut = true;
        private bool showNativeSurfaceOverlay = true;
        private ExactHalfEdgeFaceDomainBuildResult selectedDomainBuild;
        private ExactHalfEdgeFaceArrangementResult selectedFaceArrangement;
        private string nativeSurfaceDiagnostic = string.Empty;
        private string generatedShipName = "MM3.11 Interceptor";
        private int generatedShipSeed = 0;
        private SkeletonArchetype generatedShipArchetype = SkeletonArchetype.Interceptor;
        private string generatedShipPaletteId = "spore-organic";
        private string generatedShipDiagnostic = string.Empty;
        private string diagnostic = string.Empty;
        private bool showEdgeIds = true;
        private bool showVertexIds = true;
        private bool showConstraints = true;
        private bool showInSceneView;
        private float zoom = 1.0f;
        private double minX, maxX, minY, maxY;
        private double viewCenterX, viewCenterY;
        private float viewScale = 1.0f;

        [MenuItem("Spore Ship Creator/Geometry/MM3 Exact Geometry Preview")]
        public static void Open()
        {
            MM3ExactGeometryPreviewWindow window = GetWindow<MM3ExactGeometryPreviewWindow>();
            window.titleContent = new GUIContent("MM3 Geometry Preview");
            window.minSize = new Vector2(720.0f, 790.0f);
            window.Show();
        }

        private void OnEnable()
        {
            selectedDomainBuild = null;
            selectedFaceArrangement = null;
            nativeSurfaceDiagnostic = string.Empty;
            titleContent = new GUIContent("MM3 Geometry Preview");
            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;
            if (shipDocumentPreview == null) shipDocumentPreview = new MM3ShipDocumentPreviewController();
            RebuildPreview();
        }

        private void OnDisable()
        {
            SceneView.duringSceneGui -= OnSceneGUI;
            if (shipDocumentPreview != null)
            {
                shipDocumentPreview.Dispose();
                shipDocumentPreview = null;
            }
        }

        private void OnGUI()
        {
            DrawToolbar();
            DrawBuildStatus();
            DrawShipDocumentPreviewPanel();
            DrawNativeFaceArrangementPanel();

            Rect canvas = GUILayoutUtility.GetRect(520.0f, 430.0f, GUILayout.ExpandWidth(true));
            DrawCanvas(canvas);

            DrawMetrics();
        }

        private void DrawShipDocumentPreviewPanel()
        {
            if (shipDocumentPreview == null) shipDocumentPreview = new MM3ShipDocumentPreviewController();

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("MM3.11 — native ShipDocument / real 3D geometry", EditorStyles.boldLabel);
            generatedShipName = EditorGUILayout.TextField("Ship name", generatedShipName);
            EditorGUILayout.BeginHorizontal();
            generatedShipArchetype = (SkeletonArchetype)EditorGUILayout.EnumPopup("Archetype", generatedShipArchetype);
            generatedShipSeed = EditorGUILayout.IntField("Seed", generatedShipSeed, GUILayout.Width(190.0f));
            EditorGUILayout.EndHorizontal();
            generatedShipPaletteId = EditorGUILayout.TextField("Palette ID", generatedShipPaletteId);

            EditorGUILayout.BeginHorizontal();
            bool previousGuiEnabled = GUI.enabled;
            GUI.enabled = previousGuiEnabled && !EditorApplication.isCompiling && !EditorApplication.isUpdating;
            if (GUILayout.Button("Generate native ShipDocument + 3D preview", GUILayout.Height(26.0f)))
            {
                bool generated = shipDocumentPreview.TryGenerate(generatedShipName, generatedShipSeed,
                    generatedShipArchetype, generatedShipPaletteId, out string error);
                generatedShipDiagnostic = generated ? shipDocumentPreview.Summary : error;
                if (generated)
                {
                    selectedSurfaceIndex = 0;
                    selectedFaceIndex = 0;
                    cutStartEdgeIndex = 0;
                    cutEndEdgeIndex = 2;
                    selectedFaceArrangement = null;
                    RefreshSelectedFaceDomain();
                    shipDocumentPreview.FrameSceneView();
                    shipDocumentPreview.SelectPreviewObject();
                    SceneView.RepaintAll();
                }
            }
            GUI.enabled = previousGuiEnabled;
            if (GUILayout.Button("Clear", GUILayout.Width(70.0f)))
            {
                shipDocumentPreview.Clear();
                generatedShipDiagnostic = string.Empty;
                selectedDomainBuild = null;
                selectedFaceArrangement = null;
                nativeSurfaceDiagnostic = string.Empty;
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();

            if (shipDocumentPreview.HasPreview)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField("Transient SceneView object — not saved into the scene or asset files.", EditorStyles.miniLabel);
                if (GUILayout.Button("Frame", GUILayout.Width(70.0f))) shipDocumentPreview.FrameSceneView();
                if (GUILayout.Button("Select", GUILayout.Width(70.0f))) shipDocumentPreview.SelectPreviewObject();
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.HelpBox(shipDocumentPreview.Summary, MessageType.Info);
            }
            else if (!string.IsNullOrEmpty(generatedShipDiagnostic))
            {
                EditorGUILayout.HelpBox(generatedShipDiagnostic, MessageType.Warning);
            }
            else
            {
                EditorGUILayout.HelpBox("Generates a native SkeletonGraph ShipDocument, runs DocumentGeometryAdapter and the document geometry/assembly gate, then displays its actual RenderMeshData as a temporary Unity Mesh.", MessageType.None);
            }
            EditorGUILayout.EndVertical();
        }

        private void DrawNativeFaceArrangementPanel()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("MM3.12 — select a real B-Rep face and run exact arrangement", EditorStyles.boldLabel);
            if (shipDocumentPreview == null || !shipDocumentPreview.HasPreview || shipDocumentPreview.SurfaceSources.Count == 0)
            {
                EditorGUILayout.HelpBox("Generate a native ShipDocument first. The selector will use its canonical HalfEdgeMesh faces.", MessageType.None);
                EditorGUILayout.EndVertical();
                return;
            }

            IReadOnlyList<MM3ShipDocumentPreviewController.SurfaceSource> sources = shipDocumentPreview.SurfaceSources;
            if (selectedSurfaceIndex < 0 || selectedSurfaceIndex >= sources.Count) selectedSurfaceIndex = 0;
            string[] partOptions = new string[sources.Count];
            for (int i = 0; i < sources.Count; i++)
                partOptions[i] = sources[i].DisplayName + " · Part " + sources[i].PartIdText + " · " + sources[i].Topology.FaceCount + " faces";

            EditorGUI.BeginChangeCheck();
            selectedSurfaceIndex = EditorGUILayout.Popup("Surface part", selectedSurfaceIndex, partOptions);
            MM3ShipDocumentPreviewController.SurfaceSource source = sources[selectedSurfaceIndex];
            string[] faceOptions = source.GetFaceOptions();
            if (faceOptions.Length == 0)
            {
                EditorGUI.EndChangeCheck();
                selectedDomainBuild = null;
                selectedFaceArrangement = null;
                nativeSurfaceDiagnostic = "Selected part has no B-Rep faces.";
                EditorGUILayout.HelpBox(nativeSurfaceDiagnostic, MessageType.Warning);
                EditorGUILayout.EndVertical();
                return;
            }
            if (selectedFaceIndex < 0 || selectedFaceIndex >= faceOptions.Length) selectedFaceIndex = 0;
            selectedFaceIndex = EditorGUILayout.Popup("B-Rep face", selectedFaceIndex, faceOptions);
            bool selectionChanged = EditorGUI.EndChangeCheck();
            if (selectionChanged)
            {
                cutStartEdgeIndex = 0;
                cutEndEdgeIndex = Math.Min(2, Math.Max(0, source.Topology.GetFace(selectedFaceIndex).Degree - 1));
                selectedFaceArrangement = null;
                RefreshSelectedFaceDomain();
            }

            showNativeSurfaceOverlay = EditorGUILayout.ToggleLeft("Show selected face / exact fragments in Scene View", showNativeSurfaceOverlay);
            if (selectedDomainBuild == null || !selectedDomainBuild.IsSuccess)
            {
                if (!string.IsNullOrEmpty(nativeSurfaceDiagnostic))
                    EditorGUILayout.HelpBox(nativeSurfaceDiagnostic, MessageType.Warning);
                else
                    EditorGUILayout.HelpBox("Select a face to construct its exact planar domain.", MessageType.None);
                EditorGUILayout.EndVertical();
                return;
            }

            ExactHalfEdgeFaceDomain domain = selectedDomainBuild.Domain;
            EditorGUILayout.LabelField("Face identity", "Topology ID " + domain.FaceId + " · index " + domain.FaceIndex);
            EditorGUILayout.LabelField("Exact domain", domain.BoundaryVertexCount + " boundary vertices · dropped axis " + domain.Projection.DroppedAxis +
                " · source orientation " + domain.Region.SourceOrientationSign);
            if (GUILayout.Button("Frame selected native face in Scene View")) FrameSelectedNativeFace();
            EditorGUILayout.HelpBox("Only exactly coplanar faces are accepted. Nearly planar faces are reported, never flattened with a tolerance.", MessageType.Info);

            int degree = domain.BoundaryVertexCount;
            string[] edgeOptions = new string[degree];
            for (int i = 0; i < degree; i++)
                edgeOptions[i] = "Edge " + i + " · " + domain.BoundaryVertexIds[i] + " → " + domain.BoundaryVertexIds[(i + 1) % degree] + " (midpoint)";
            if (cutStartEdgeIndex < 0 || cutStartEdgeIndex >= degree) cutStartEdgeIndex = 0;
            if (cutEndEdgeIndex < 0 || cutEndEdgeIndex >= degree) cutEndEdgeIndex = Math.Min(2, degree - 1);

            applyNativeCut = EditorGUILayout.ToggleLeft("Add one exact boundary-to-boundary cut", applyNativeCut);
            using (new EditorGUI.DisabledScope(!applyNativeCut))
            {
                cutStartEdgeIndex = EditorGUILayout.Popup("Start boundary edge", cutStartEdgeIndex, edgeOptions);
                cutEndEdgeIndex = EditorGUILayout.Popup("End boundary edge", cutEndEdgeIndex, edgeOptions);
            }

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Build exact face fragments", GUILayout.Height(25.0f)))
                BuildSelectedFaceArrangement();
            if (GUILayout.Button("Clear fragments", GUILayout.Width(110.0f)))
            {
                selectedFaceArrangement = null;
                nativeSurfaceDiagnostic = string.Empty;
                SceneView.RepaintAll();
            }
            EditorGUILayout.EndHorizontal();

            if (selectedFaceArrangement != null)
            {
                if (selectedFaceArrangement.IsSuccess)
                {
                    ExactPlanarDcel dcel = selectedFaceArrangement.DcelBuild.Dcel;
                    ExactPlanarDcelFaceExtractionResult extraction = selectedFaceArrangement.Extraction;
                    EditorGUILayout.HelpBox("Exact arrangement PASS · " + extraction.Fragments.Count + " fragments · " +
                        extraction.Adjacency.Links.Count + " adjacency links · " + dcel.Vertices.Count + " DCEL vertices · " +
                        dcel.HalfEdges.Count + " half-edges", MessageType.Info);
                    for (int i = 0; i < extraction.Fragments.Count; i++)
                    {
                        ExactFaceFragment fragment = extraction.Fragments[i];
                        EditorGUILayout.LabelField("Fragment " + fragment.FragmentId,
                            "outer " + fragment.OuterBoundary.Count + " · holes " + fragment.HoleCount + " · exact area2 " + fragment.SignedArea2);
                    }
                }
                else
                {
                    EditorGUILayout.HelpBox(selectedFaceArrangement.Diagnostic, MessageType.Error);
                }
            }
            else
            {
                EditorGUILayout.HelpBox("No exact fragment arrangement has been built for the selected native face yet.", MessageType.None);
            }
            EditorGUILayout.EndVertical();
        }

        private void RefreshSelectedFaceDomain()
        {
            selectedDomainBuild = null;
            selectedFaceArrangement = null;
            nativeSurfaceDiagnostic = string.Empty;
            if (shipDocumentPreview == null || selectedSurfaceIndex < 0 ||
                selectedSurfaceIndex >= shipDocumentPreview.SurfaceSources.Count) return;

            MM3ShipDocumentPreviewController.SurfaceSource source = shipDocumentPreview.SurfaceSources[selectedSurfaceIndex];
            ExactHalfEdgeFaceDomainBuildResult result = ExactHalfEdgeFaceDomainBuilder.Build(source.Topology, selectedFaceIndex);
            selectedDomainBuild = result;
            if (!result.IsSuccess) nativeSurfaceDiagnostic = result.Status + " — " + result.Diagnostic;
            Repaint();
            SceneView.RepaintAll();
        }

        private void BuildSelectedFaceArrangement()
        {
            if (selectedDomainBuild == null || !selectedDomainBuild.IsSuccess) return;
            var constraints = new List<ExactSurfaceConstraint>();
            if (applyNativeCut)
            {
                ExactHalfEdgeFaceDomain domain = selectedDomainBuild.Domain;
                if (cutStartEdgeIndex == cutEndEdgeIndex)
                {
                    nativeSurfaceDiagnostic = "Cut start and end must lie on different source boundary edges.";
                    selectedFaceArrangement = null;
                    return;
                }
                try
                {
                    constraints.Add(new ExactSurfaceConstraint(domain.GetBoundaryEdgeMidpoint(cutStartEdgeIndex),
                        domain.GetBoundaryEdgeMidpoint(cutEndEdgeIndex), 31200));
                }
                catch (Exception exception)
                {
                    nativeSurfaceDiagnostic = "Could not create exact cut: " + exception.Message;
                    selectedFaceArrangement = null;
                    return;
                }
            }

            selectedFaceArrangement = ExactHalfEdgeFaceArrangementBuilder.Build(selectedDomainBuild.Domain, constraints);
            nativeSurfaceDiagnostic = selectedFaceArrangement.IsSuccess ? string.Empty : selectedFaceArrangement.Diagnostic;
            Repaint();
            SceneView.RepaintAll();
        }

        private void DrawToolbar()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            scenario = (Scenario)EditorGUILayout.EnumPopup("Scenario", scenario);
            if (GUILayout.Button("Rebuild", GUILayout.Width(90.0f))) RebuildPreview();
            if (EditorGUI.EndChangeCheck()) RebuildPreview();
            EditorGUILayout.EndHorizontal();

            EditorGUILayout.BeginHorizontal();
            bool previousConstraints = showConstraints;
            bool previousEdgeIds = showEdgeIds;
            bool previousVertexIds = showVertexIds;
            bool previousSceneView = showInSceneView;
            showConstraints = EditorGUILayout.ToggleLeft("Constraints", showConstraints, GUILayout.Width(105.0f));
            showEdgeIds = EditorGUILayout.ToggleLeft("Edge IDs", showEdgeIds, GUILayout.Width(85.0f));
            showVertexIds = EditorGUILayout.ToggleLeft("Vertex IDs", showVertexIds, GUILayout.Width(95.0f));
            bool nextSceneView = EditorGUILayout.ToggleLeft("Scene View overlay", showInSceneView, GUILayout.Width(145.0f));
            if (nextSceneView != showInSceneView) showInSceneView = nextSceneView;
            if (previousConstraints != showConstraints || previousEdgeIds != showEdgeIds ||
                previousVertexIds != showVertexIds || previousSceneView != showInSceneView)
                SceneView.RepaintAll();
            GUILayout.FlexibleSpace();
            zoom = EditorGUILayout.Slider(zoom, 0.65f, 1.8f, GUILayout.Width(170.0f));
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
        }

        private void DrawBuildStatus()
        {
            if (snapshot == null)
            {
                EditorGUILayout.HelpBox(string.IsNullOrEmpty(diagnostic) ? "Preview has not been built." : diagnostic,
                    MessageType.Error);
                return;
            }

            EditorGUILayout.HelpBox(snapshot.ScenarioDescription + "\nThe exact DCEL and fragments were built successfully. " +
                "Canvas fill is display-only; geometric results remain the exact source data.", MessageType.Info);
        }

        private void RebuildPreview()
        {
            snapshot = null;
            diagnostic = string.Empty;

            try
            {
                List<ExactVector2> outer;
                var holeLoops = new List<List<ExactVector2>>();
                var constraints = new List<ExactSurfaceConstraint>();
                int faceId = 3100 + (int)scenario;
                string description;

                switch (scenario)
                {
                    case Scenario.AnnulusWithoutCuts:
                        outer = Square(0, 10);
                        holeLoops.Add(new List<ExactVector2> { P(3, 3), P(3, 7), P(7, 7), P(7, 3) });
                        description = "Annulus: one material face, one inner loop, no constraints.";
                        break;

                    case Scenario.OuterToHoleBridge:
                        outer = Square(0, 10);
                        holeLoops.Add(new List<ExactVector2> { P(4, 4), P(6, 4), P(6, 6), P(4, 6) });
                        constraints.Add(new ExactSurfaceConstraint(P(0, 5), P(4, 5), 901));
                        description = "Outer-to-hole bridge: the constraint remains visible in the arrangement but is removed from the physical fragment boundary.";
                        break;

                    case Scenario.HoleToHoleBridge:
                        outer = Square(0, 14);
                        holeLoops.Add(new List<ExactVector2> { P(3, 3), P(3, 6), P(5, 6), P(5, 3) });
                        holeLoops.Add(new List<ExactVector2> { P(8, 3), P(8, 6), P(10, 6), P(10, 3) });
                        constraints.Add(new ExactSurfaceConstraint(P(5, 4), P(8, 4), 902));
                        description = "Hole-to-hole bridge: two inner loops remain distinct while the connecting constraint is retained as arrangement topology.";
                        break;

                    default:
                        outer = Square(0, 10);
                        constraints.Add(new ExactSurfaceConstraint(P(0, 5), P(10, 5), 903));
                        constraints.Add(new ExactSurfaceConstraint(P(5, 0), P(5, 10), 904));
                        description = "Crossing cuts: four material fragments and four shared-boundary adjacency links.";
                        break;
                }

                var holesForBuilder = new List<IList<ExactVector2>>();
                for (int i = 0; i < holeLoops.Count; i++) holesForBuilder.Add(holeLoops[i]);

                ExactPlanarRegionBuildResult regionBuild = ExactPlanarRegionBuilder.Build(outer, holesForBuilder);
                if (regionBuild.Status != ExactRegionBuildStatus.Success || regionBuild.Region == null)
                {
                    diagnostic = "Region build failed: " + regionBuild.Status + " — " + regionBuild.Diagnostic;
                    Repaint();
                    return;
                }

                int boundaryCount = regionBuild.Region.OuterBoundary.Count;
                for (int i = 0; i < regionBuild.Region.HoleCount; i++)
                    boundaryCount += regionBuild.Region.GetHole(i).Count;

                ExactPlanarDcelBuildResult dcelBuild = ExactPlanarDcelBuilder.BuildRegion(faceId,
                    regionBuild.Region, constraints);
                if (!dcelBuild.IsSuccess)
                {
                    diagnostic = "DCEL build failed: " + dcelBuild.Status + " — " + dcelBuild.Diagnostic;
                    Repaint();
                    return;
                }

                ExactPlanarDcelFaceExtractionResult extraction = ExactPlanarDcelFaceExtractor.Extract(
                    dcelBuild.Dcel, regionBuild.Region);
                if (!extraction.IsSuccess)
                {
                    diagnostic = "Face extraction failed: " + extraction.Status + " — " + extraction.Diagnostic;
                    Repaint();
                    return;
                }

                snapshot = new PreviewSnapshot
                {
                    Build = dcelBuild,
                    Extraction = extraction,
                    BoundarySegmentCount = boundaryCount,
                    ScenarioDescription = description
                };
                CalculateBounds();
                diagnostic = string.Empty;
            }
            catch (Exception exception)
            {
                diagnostic = "Preview build threw " + exception.GetType().Name + ": " + exception.Message;
                snapshot = null;
            }

            Repaint();
            SceneView.RepaintAll();
        }

        private void CalculateBounds()
        {
            minX = double.PositiveInfinity;
            maxX = double.NegativeInfinity;
            minY = double.PositiveInfinity;
            maxY = double.NegativeInfinity;

            IReadOnlyList<ExactPlanarDcelVertex> vertices = snapshot.Build.Dcel.Vertices;
            for (int i = 0; i < vertices.Count; i++)
            {
                double x = vertices[i].Position.X.ToDouble();
                double y = vertices[i].Position.Y.ToDouble();
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                minY = Math.Min(minY, y);
                maxY = Math.Max(maxY, y);
            }

            if (double.IsInfinity(minX) || double.IsInfinity(minY))
            {
                minX = minY = 0.0;
                maxX = maxY = 1.0;
            }

            double rangeX = Math.Max(1.0, maxX - minX);
            double rangeY = Math.Max(1.0, maxY - minY);
            viewCenterX = (minX + maxX) * 0.5;
            viewCenterY = (minY + maxY) * 0.5;
            viewScale = 1.0f; // Recomputed against the actual canvas in DrawCanvas.
        }

        private void DrawCanvas(Rect rect)
        {
            EditorGUI.DrawRect(rect, CanvasBackground);
            if (snapshot == null)
            {
                GUI.Label(rect, "No valid preview", CenteredLabelStyle());
                return;
            }

            float margin = 42.0f;
            double rangeX = Math.Max(1.0, maxX - minX);
            double rangeY = Math.Max(1.0, maxY - minY);
            float fitScale = (float)Math.Min((rect.width - margin * 2.0f) / rangeX,
                (rect.height - margin * 2.0f) / rangeY);
            viewScale = Math.Max(1.0f, fitScale) * zoom;

            Handles.BeginGUI();
            DrawFragmentFills(rect);
            DrawArrangementEdges(rect);
            DrawFragmentOutlines(rect);
            DrawVerticesAndLabels(rect);
            Handles.EndGUI();

            GUI.Label(new Rect(rect.x + 8.0f, rect.y + 6.0f, 260.0f, 18.0f),
                "Exact planar preview · XY projection", EditorStyles.miniLabel);
            GUI.Label(new Rect(rect.xMax - 190.0f, rect.y + 6.0f, 182.0f, 18.0f),
                "Fill = display rasterization only", EditorStyles.miniLabel);
        }

        private void DrawFragmentFills(Rect rect)
        {
            IReadOnlyList<ExactFaceFragment> fragments = snapshot.Extraction.Fragments;
            for (int f = 0; f < fragments.Count; f++)
            {
                ExactFaceFragment fragment = fragments[f];
                List<IReadOnlyList<ExactVector2>> loops = GetFragmentLoops(fragment);
                Color fill = FragmentColors[f % FragmentColors.Length];

                // A scanline/even-odd raster is used solely for EditorWindow display.
                // It does not create or feed any geometric data back into the exact pipeline.
                for (float screenY = rect.yMin + 1.0f; screenY < rect.yMax - 1.0f; screenY += 2.0f)
                {
                    double worldY = viewCenterY - (screenY - rect.center.y) / viewScale;
                    var intersections = new List<double>(16);
                    for (int l = 0; l < loops.Count; l++)
                        AddScanlineIntersections(loops[l], worldY, intersections);
                    intersections.Sort();
                    for (int i = 0; i + 1 < intersections.Count; i += 2)
                    {
                        Vector2 a = WorldToCanvas(intersections[i], worldY, rect);
                        Vector2 b = WorldToCanvas(intersections[i + 1], worldY, rect);
                        float left = Mathf.Max(rect.xMin, Mathf.Min(a.x, b.x));
                        float right = Mathf.Min(rect.xMax, Mathf.Max(a.x, b.x));
                        if (right > left)
                            EditorGUI.DrawRect(new Rect(left, screenY - 1.0f, right - left, 2.0f), fill);
                    }
                }
            }
        }

        private static void AddScanlineIntersections(IReadOnlyList<ExactVector2> loop, double y,
            List<double> intersections)
        {
            for (int i = 0; i < loop.Count; i++)
            {
                ExactVector2 a = loop[i];
                ExactVector2 b = loop[(i + 1) % loop.Count];
                double ax = a.X.ToDouble();
                double ay = a.Y.ToDouble();
                double bx = b.X.ToDouble();
                double by = b.Y.ToDouble();
                bool crosses = (ay <= y && by > y) || (by <= y && ay > y);
                if (!crosses) continue;
                double x = ax + (y - ay) * (bx - ax) / (by - ay);
                intersections.Add(x);
            }
        }

        private void DrawArrangementEdges(Rect rect)
        {
            IReadOnlyList<ExactPlanarArrangementEdge> edges = snapshot.Build.Arrangement.Edges;
            for (int i = 0; i < edges.Count; i++)
            {
                ExactPlanarArrangementEdge edge = edges[i];
                bool constraint = IsConstraintEdge(edge);
                if (constraint && !showConstraints) continue;

                Vector2 start = WorldToCanvas(edge.Segment.Start, rect);
                Vector2 end = WorldToCanvas(edge.Segment.End, rect);
                if (constraint)
                {
                    Handles.color = ConstraintColor;
                    Handles.DrawDottedLine(start, end, 4.0f);
                }
                else
                {
                    Handles.color = new Color(0.55f, 0.60f, 0.67f, 0.85f);
                    Handles.DrawAAPolyLine(1.1f, start, end);
                }

                if (showEdgeIds)
                {
                    Vector2 midpoint = (start + end) * 0.5f;
                    Handles.color = constraint ? ConstraintColor : new Color(0.85f, 0.88f, 0.92f, 0.85f);
                    Handles.Label(midpoint + new Vector2(3.0f, -3.0f), "e" + i, SmallLabelStyle());
                }
            }
        }

        private void DrawFragmentOutlines(Rect rect)
        {
            IReadOnlyList<ExactFaceFragment> fragments = snapshot.Extraction.Fragments;
            for (int i = 0; i < fragments.Count; i++)
            {
                Color color = FragmentLineColor(i);
                DrawCanvasLoop(fragments[i].OuterBoundary, rect, color, 2.7f, false);
                for (int h = 0; h < fragments[i].HoleCount; h++)
                    DrawCanvasLoop(fragments[i].GetHole(h), rect, Color.Lerp(color, Color.white, 0.35f), 2.0f, true);

                Vector2 label = LoopAverage(fragments[i].OuterBoundary, rect);
                Handles.color = Color.white;
                Handles.Label(label, "F" + fragments[i].FragmentId, FaceLabelStyle());
            }
        }

        private void DrawCanvasLoop(IReadOnlyList<ExactVector2> loop, Rect rect, Color color,
            float width, bool dotted)
        {
            if (loop == null || loop.Count < 2) return;
            Handles.color = color;
            for (int i = 0; i < loop.Count; i++)
            {
                Vector2 a = WorldToCanvas(loop[i], rect);
                Vector2 b = WorldToCanvas(loop[(i + 1) % loop.Count], rect);
                if (dotted) Handles.DrawDottedLine(a, b, 3.0f);
                else Handles.DrawAAPolyLine(width, a, b);
            }
        }

        private void DrawVerticesAndLabels(Rect rect)
        {
            IReadOnlyList<ExactPlanarDcelVertex> vertices = snapshot.Build.Dcel.Vertices;
            for (int i = 0; i < vertices.Count; i++)
            {
                Vector2 point = WorldToCanvas(vertices[i].Position, rect);
                EditorGUI.DrawRect(new Rect(point.x - 2.5f, point.y - 2.5f, 5.0f, 5.0f),
                    new Color(0.96f, 0.97f, 1.0f, 1.0f));
                if (showVertexIds)
                {
                    Handles.color = Color.white;
                    Handles.Label(point + new Vector2(4.0f, 4.0f), "v" + i, SmallLabelStyle());
                }
            }
        }

        private void DrawMetrics()
        {
            if (snapshot == null) return;

            ExactPlanarDcel dcel = snapshot.Build.Dcel;
            ExactPlanarDcelFaceExtractionResult extraction = snapshot.Extraction;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField("Exact topology", EditorStyles.boldLabel);
            EditorGUILayout.LabelField("Source face", dcel.SourceFaceId.ToString());
            EditorGUILayout.LabelField("DCEL", dcel.Vertices.Count + " vertices · " +
                dcel.HalfEdges.Count + " half-edges · " + dcel.BoundaryWalks.Count + " boundary walks · " +
                dcel.ConnectedComponentCount + " connected components");
            EditorGUILayout.LabelField("Extraction", extraction.Faces.Count + " faces · " +
                extraction.Fragments.Count + " fragments · " + extraction.Adjacency.Links.Count + " adjacency links");

            for (int i = 0; i < extraction.Fragments.Count; i++)
            {
                ExactFaceFragment fragment = extraction.Fragments[i];
                EditorGUILayout.LabelField("F" + fragment.FragmentId,
                    "outer " + fragment.OuterBoundary.Count + " pts · holes " + fragment.HoleCount +
                    " · exact signed area2 " + fragment.SignedArea2);
            }

            EditorGUILayout.LabelField("Arrangement", snapshot.Build.Arrangement.Vertices.Count + " vertices · " +
                snapshot.Build.Arrangement.Edges.Count + " atomic edges · " +
                snapshot.BoundarySegmentCount + " original boundary segments");

            if (GUILayout.Button("Frame current result in Scene View")) FrameSceneView();
            EditorGUILayout.EndVertical();
        }

        private void OnSceneGUI(SceneView sceneView)
        {
            if (showInSceneView && snapshot != null)
            {
            IReadOnlyList<ExactFaceFragment> fragments = snapshot.Extraction.Fragments;
            for (int i = 0; i < fragments.Count; i++)
            {
                Color line = FragmentLineColor(i);
                DrawSceneLoop(fragments[i].OuterBoundary, line, 3.0f, false);
                for (int h = 0; h < fragments[i].HoleCount; h++)
                    DrawSceneLoop(fragments[i].GetHole(h), Color.Lerp(line, Color.white, 0.35f), 2.0f, true);
            }

            if (showConstraints)
            {
                IReadOnlyList<ExactPlanarArrangementEdge> edges = snapshot.Build.Arrangement.Edges;
                for (int i = 0; i < edges.Count; i++)
                {
                    if (!IsConstraintEdge(edges[i])) continue;
                    Handles.color = ConstraintColor;
                    Handles.DrawDottedLine(ToScenePoint(edges[i].Segment.Start),
                        ToScenePoint(edges[i].Segment.End), 5.0f);
                }
            }

            if (showVertexIds)
            {
                IReadOnlyList<ExactPlanarDcelVertex> vertices = snapshot.Build.Dcel.Vertices;
                for (int i = 0; i < vertices.Count; i++)
                {
                    Vector3 point = ToScenePoint(vertices[i].Position);
                    Handles.color = Color.white;
                    Handles.DotHandleCap(0, point, Quaternion.identity, 0.08f, EventType.Repaint);
                    Handles.Label(point, "v" + i, EditorStyles.miniLabel);
                }
            }
            }

            DrawNativeFaceOverlay();
        }

        private void FrameSelectedNativeFace()
        {
            if (selectedDomainBuild == null || !selectedDomainBuild.IsSuccess || shipDocumentPreview == null ||
                selectedSurfaceIndex < 0 || selectedSurfaceIndex >= shipDocumentPreview.SurfaceSources.Count) return;
            MM3ShipDocumentPreviewController.SurfaceSource source = shipDocumentPreview.SurfaceSources[selectedSurfaceIndex];
            int[] vertexIndices = source.Topology.GetFaceVertexIndices(selectedDomainBuild.Domain.FaceIndex);
            Bounds bounds = new Bounds();
            for (int i = 0; i < vertexIndices.Length; i++)
            {
                Vector3 point = source.ToPreviewWorldPoint(ExactVector3.FromKernel(source.Topology.GetVertex(vertexIndices[i]).Position));
                if (i == 0) bounds = new Bounds(point, Vector3.zero);
                else bounds.Encapsulate(point);
            }
            SceneView scene = SceneView.lastActiveSceneView;
            if (scene == null) return;
            scene.pivot = bounds.center;
            scene.size = Mathf.Max(0.5f, bounds.extents.magnitude * 4.0f);
            scene.orthographic = false;
            scene.Repaint();
            Repaint();
        }

        private void DrawNativeFaceOverlay()
        {
            if (!showNativeSurfaceOverlay || selectedDomainBuild == null || !selectedDomainBuild.IsSuccess ||
                shipDocumentPreview == null || selectedSurfaceIndex < 0 ||
                selectedSurfaceIndex >= shipDocumentPreview.SurfaceSources.Count) return;

            MM3ShipDocumentPreviewController.SurfaceSource source = shipDocumentPreview.SurfaceSources[selectedSurfaceIndex];
            ExactHalfEdgeFaceDomain domain = selectedDomainBuild.Domain;
            int[] vertexIndices = source.Topology.GetFaceVertexIndices(domain.FaceIndex);
            var facePoints = new Vector3[vertexIndices.Length + 1];
            for (int i = 0; i < vertexIndices.Length; i++)
            {
                ExactVector3 local = ExactVector3.FromKernel(source.Topology.GetVertex(vertexIndices[i]).Position);
                facePoints[i] = source.ToPreviewWorldPoint(local);
            }
            facePoints[facePoints.Length - 1] = facePoints[0];
            Handles.color = new Color(0.18f, 0.92f, 0.72f, 1.0f);
            Handles.DrawAAPolyLine(4.0f, facePoints);
            Handles.Label(facePoints[0], "Selected B-Rep face " + domain.FaceId, EditorStyles.boldLabel);

            if (selectedFaceArrangement == null || !selectedFaceArrangement.IsSuccess) return;
            IReadOnlyList<ExactFaceFragment> fragments = selectedFaceArrangement.Extraction.Fragments;
            for (int i = 0; i < fragments.Count; i++)
            {
                Color color = FragmentLineColor(i);
                DrawNativeLoop(source, domain.Projection, fragments[i].OuterBoundary, color, 3.0f, false);
                for (int h = 0; h < fragments[i].HoleCount; h++)
                    DrawNativeLoop(source, domain.Projection, fragments[i].GetHole(h), Color.Lerp(color, Color.white, 0.35f), 2.0f, true);
                if (fragments[i].OuterBoundary.Count > 0)
                {
                    Vector3 label = source.ToPreviewWorldPoint(domain.Unproject(fragments[i].OuterBoundary[0]));
                    Handles.color = Color.white;
                    Handles.Label(label, "Native fragment " + fragments[i].FragmentId, EditorStyles.miniBoldLabel);
                }
            }

            int sourceBoundaryCount = domain.BoundaryVertexCount;
            IReadOnlyList<ExactPlanarArrangementEdge> arrangementEdges = selectedFaceArrangement.DcelBuild.Arrangement.Edges;
            for (int i = 0; i < arrangementEdges.Count; i++)
            {
                bool isConstraint = false;
                IReadOnlyList<int> indices = arrangementEdges[i].SourceSegmentIndices;
                for (int j = 0; j < indices.Count; j++)
                    if (indices[j] >= sourceBoundaryCount) { isConstraint = true; break; }
                if (!isConstraint) continue;
                Handles.color = ConstraintColor;
                Vector3 a = source.ToPreviewWorldPoint(domain.Unproject(arrangementEdges[i].Segment.Start));
                Vector3 b = source.ToPreviewWorldPoint(domain.Unproject(arrangementEdges[i].Segment.End));
                Handles.DrawDottedLine(a, b, 0.10f);
            }
        }

        private static void DrawNativeLoop(MM3ShipDocumentPreviewController.SurfaceSource source,
            ExactCoplanarProjection projection, IReadOnlyList<ExactVector2> loop, Color color, float width, bool dotted)
        {
            if (loop == null || loop.Count < 2) return;
            Handles.color = color;
            for (int i = 0; i < loop.Count; i++)
            {
                Vector3 a = source.ToPreviewWorldPoint(projection.Unproject(loop[i]));
                Vector3 b = source.ToPreviewWorldPoint(projection.Unproject(loop[(i + 1) % loop.Count]));
                if (dotted) Handles.DrawDottedLine(a, b, 0.10f);
                else Handles.DrawAAPolyLine(width, a, b);
            }
        }

        private void FrameSceneView()
        {
            SceneView scene = SceneView.lastActiveSceneView;
            if (scene == null || snapshot == null) return;

            scene.pivot = new Vector3((float)viewCenterX, (float)viewCenterY, 0.0f);
            scene.size = Mathf.Max(4.0f, (float)Math.Max(maxX - minX, maxY - minY) * 1.55f);
            scene.orthographic = true;
            scene.rotation = Quaternion.identity;
            scene.Repaint();
            showInSceneView = true;
            Repaint();
        }

        private void DrawSceneLoop(IReadOnlyList<ExactVector2> loop, Color color, float width, bool dotted)
        {
            if (loop == null || loop.Count < 2) return;
            Handles.color = color;
            for (int i = 0; i < loop.Count; i++)
            {
                Vector3 a = ToScenePoint(loop[i]);
                Vector3 b = ToScenePoint(loop[(i + 1) % loop.Count]);
                if (dotted) Handles.DrawDottedLine(a, b, 0.08f);
                else Handles.DrawAAPolyLine(width, a, b);
            }
        }

        private bool IsConstraintEdge(ExactPlanarArrangementEdge edge)
        {
            IReadOnlyList<int> sources = edge.SourceSegmentIndices;
            for (int i = 0; i < sources.Count; i++)
                if (sources[i] >= snapshot.BoundarySegmentCount) return true;
            return false;
        }

        private Vector2 WorldToCanvas(ExactVector2 point, Rect rect)
        {
            return WorldToCanvas(point.X.ToDouble(), point.Y.ToDouble(), rect);
        }

        private Vector2 WorldToCanvas(double x, double y, Rect rect)
        {
            return new Vector2(
                rect.center.x + (float)(x - viewCenterX) * viewScale,
                rect.center.y - (float)(y - viewCenterY) * viewScale);
        }

        private Vector3 ToScenePoint(ExactVector2 point)
        {
            return new Vector3((float)point.X.ToDouble(), (float)point.Y.ToDouble(), 0.0f);
        }

        private Vector2 LoopAverage(IReadOnlyList<ExactVector2> loop, Rect rect)
        {
            double x = 0.0;
            double y = 0.0;
            for (int i = 0; i < loop.Count; i++)
            {
                x += loop[i].X.ToDouble();
                y += loop[i].Y.ToDouble();
            }
            if (loop.Count > 0) { x /= loop.Count; y /= loop.Count; }
            return WorldToCanvas(x, y, rect);
        }

        private static List<IReadOnlyList<ExactVector2>> GetFragmentLoops(ExactFaceFragment fragment)
        {
            var loops = new List<IReadOnlyList<ExactVector2>>(fragment.HoleCount + 1);
            loops.Add(fragment.OuterBoundary);
            for (int i = 0; i < fragment.HoleCount; i++) loops.Add(fragment.GetHole(i));
            return loops;
        }

        private static Color FragmentLineColor(int index)
        {
            Color c = FragmentColors[index % FragmentColors.Length];
            return new Color(c.r, c.g, c.b, 1.0f);
        }

        private static GUIStyle CenteredLabelStyle()
        {
            return new GUIStyle(EditorStyles.boldLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                normal = { textColor = Color.white }
            };
        }

        private static GUIStyle SmallLabelStyle()
        {
            return new GUIStyle(EditorStyles.miniLabel)
            {
                fontSize = 9,
                normal = { textColor = new Color(0.94f, 0.95f, 0.98f, 1.0f) }
            };
        }

        private static GUIStyle FaceLabelStyle()
        {
            return new GUIStyle(EditorStyles.boldLabel)
            {
                fontSize = 12,
                normal = { textColor = Color.white }
            };
        }

        private static List<ExactVector2> Square(long min, long max)
        {
            return new List<ExactVector2> { P(min, min), P(max, min), P(max, max), P(min, max) };
        }

        private static ExactRational R(long value) { return new ExactRational(value); }
        private static ExactVector2 P(long x, long y) { return new ExactVector2(R(x), R(y)); }
    }
}
