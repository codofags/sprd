using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Native ShipDocument provenance for generated prefabs; no Blueprint compatibility payload is required.</summary>
    [DisallowMultipleComponent]
    public sealed class ShipDocumentPrefabMetadata : MonoBehaviour
    {
        [SerializeField] private TextAsset sourceDocument;
        [SerializeField] private string packageVersion;
        [SerializeField] private long documentRevision;
        [SerializeField] private string documentSeed;

        public TextAsset SourceDocument => sourceDocument;
        public string PackageVersion => packageVersion ?? string.Empty;
        public long DocumentRevision => documentRevision;
        public string DocumentSeed => documentSeed ?? string.Empty;

        public void Set(TextAsset source, string version, long revision, string seed)
        {
            sourceDocument = source;
            packageVersion = version ?? string.Empty;
            documentRevision = revision;
            documentSeed = seed ?? string.Empty;
        }
    }
}
