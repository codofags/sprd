using UnityEngine;

namespace SporeShipCreator
{
    public sealed class DecalProjectionResult
    {
        public Mesh Mesh { get; private set; }
        public int SourceTrianglesVisited { get; private set; }
        public int ProjectedTriangles { get; private set; }
        public int RejectedBackfaces { get; private set; }

        public bool HasGeometry { get { return Mesh != null && Mesh.vertexCount >= 3 && ProjectedTriangles > 0; } }

        public DecalProjectionResult(Mesh mesh, int visited, int projected, int rejectedBackfaces)
        {
            Mesh = mesh;
            SourceTrianglesVisited = visited;
            ProjectedTriangles = projected;
            RejectedBackfaces = rejectedBackfaces;
        }
    }
}
