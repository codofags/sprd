using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Per-surface wear, occlusion and paint data baked into vertex colors. PanelId remains separate metadata.</summary>
    [Serializable]
    public struct ShipSurfaceAttributes
    {
        [SerializeField] private float edgeWear;
        [SerializeField] private float ambientOcclusion;
        [SerializeField] private float paintedMask;
        [SerializeField] private int panelId;

        public float EdgeWear { get { return edgeWear; } }
        public float AmbientOcclusion { get { return ambientOcclusion; } }
        public float PaintedMask { get { return paintedMask; } }
        public int PanelId { get { return panelId; } }

        public ShipSurfaceAttributes(float edgeWear, float ambientOcclusion, float paintedMask, int panelId)
        {
            this.edgeWear = Mathf.Clamp01(edgeWear);
            this.ambientOcclusion = Mathf.Clamp01(ambientOcclusion);
            this.paintedMask = Mathf.Clamp01(paintedMask);
            this.panelId = Mathf.Max(0, panelId);
        }

        public Color32 ToVertexColor() { return ShipVertexChannels.Create(edgeWear, ambientOcclusion, paintedMask); }
    }
}
