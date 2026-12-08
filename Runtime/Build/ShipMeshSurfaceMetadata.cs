using System;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Optional per-vertex source attributes. Arrays must match Mesh.vertexCount.</summary>
    [DisallowMultipleComponent]
    public sealed class ShipMeshSurfaceMetadata : MonoBehaviour
    {
        [SerializeField] private int[] panelIds = new int[0];
        [SerializeField] private ShipSurfaceAttributes[] attributes = new ShipSurfaceAttributes[0];
        public int[] PanelIds { get { return panelIds; } }
        public ShipSurfaceAttributes[] Attributes { get { return attributes; } }

        public void SetData(int[] ids, ShipSurfaceAttributes[] values)
        {
            panelIds = ids == null ? new int[0] : (int[])ids.Clone();
            attributes = values == null ? new ShipSurfaceAttributes[0] : (ShipSurfaceAttributes[])values.Clone();
        }
    }

}
