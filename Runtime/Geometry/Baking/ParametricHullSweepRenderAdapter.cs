using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Thin Unity-facing bake bridge for document-driven hull sweeps.</summary>
    public static class ParametricHullSweepRenderAdapter
    {
        public static bool TryBuildRenderData(ParametricSweepResult sweep, out RenderMeshData renderData, out string error,
            Color32? defaultColor = null, float smoothAngleDegrees = 35f)
        {
            if (sweep == null) throw new ArgumentNullException(nameof(sweep));
            return HalfEdgeMeshBaker.TryBuildRenderData(sweep.Topology, out renderData, out error,
                defaultColor, 0f, smoothAngleDegrees, 0.5f, sweep.FaceCornerParametricCoordinates);
        }
    }
}
