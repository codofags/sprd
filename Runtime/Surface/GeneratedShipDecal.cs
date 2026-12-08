using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Owns and releases a runtime-generated conformal decal mesh.</summary>
    [DisallowMultipleComponent]
    public sealed class GeneratedShipDecal : MonoBehaviour
    {
        [SerializeField] private Mesh ownedMesh;

        public Mesh OwnedMesh { get { return ownedMesh; } }

        public void SetOwnedMesh(Mesh mesh)
        {
            ownedMesh = mesh;
        }

        private void OnDestroy()
        {
            if (ownedMesh == null) return;
            if (Application.isPlaying) Destroy(ownedMesh);
            else DestroyImmediate(ownedMesh);
            ownedMesh = null;
        }
    }
}
