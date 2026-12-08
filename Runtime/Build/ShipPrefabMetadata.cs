using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Serialized provenance attached to exported ship prefabs.</summary>
    [DisallowMultipleComponent]
    public sealed class ShipPrefabMetadata : MonoBehaviour
    {
        public const string CurrentPackageVersion = "6.0.0-preview.151";
        [SerializeField] private string blueprintJson;
        [SerializeField] private string packageVersion = CurrentPackageVersion;
        public string BlueprintJson { get { return blueprintJson; } }
        public string PackageVersion { get { return packageVersion; } }
        public void Set(string json, string version) { blueprintJson = json; packageVersion = version; }
    }
}
