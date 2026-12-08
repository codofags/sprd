using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Marks a mesh as baked and records the bake schema version.</summary>
    [DisallowMultipleComponent]
    public sealed class ShipMeshBakeStamp : MonoBehaviour
    {
        [SerializeField] private int schemaVersion = 1;
        public int SchemaVersion { get { return schemaVersion; } }
        public void SetVersion(int version) { schemaVersion = version; }
    }
}
