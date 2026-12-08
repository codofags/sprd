using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// One canonical geometry payload owned by a module. HalfEdgeMesh is authoritative;
    /// RenderMeshData and Unity Mesh are derived caches and may be recreated from it.
    /// </summary>
    public sealed class ModuleGeometryPart : IDisposable
    {
        private readonly ReadOnlyCollection<ITopologyAttributeLayer> attributeLayers;
        private readonly ReadOnlyCollection<Material> materials;
        private RenderMeshData renderData;
        private Mesh renderMesh;
        private readonly bool ownsSuppliedRenderMesh;
        private bool ownsGeneratedRenderMesh;
        private bool disposed;

        public string PartId { get; private set; }
        public HalfEdgeMesh Topology { get; private set; }
        public IReadOnlyList<ITopologyAttributeLayer> AttributeLayers { get { return attributeLayers; } }
        public IReadOnlyList<Material> Materials { get { return materials; } }
        public RenderMeshData RenderData { get { ThrowIfDisposed(); return renderData; } }
        public Mesh RenderMesh { get { ThrowIfDisposed(); return renderMesh; } }
        public bool OwnsRenderMesh { get { return renderMesh != null && (ownsSuppliedRenderMesh || ownsGeneratedRenderMesh); } }

        public ModuleGeometryPart(string partId, HalfEdgeMesh topology,
            IList<ITopologyAttributeLayer> attributeLayers, IList<Material> materials,
            RenderMeshData renderData = null, Mesh renderMesh = null, bool ownsRenderMesh = true)
        {
            if (string.IsNullOrWhiteSpace(partId)) throw new ArgumentException("Part ID is required.", nameof(partId));
            if (topology == null) throw new ArgumentNullException(nameof(topology));
            if (topology.VertexCount == 0 || topology.FaceCount == 0)
                throw new ArgumentException("A geometry part must contain vertices and polygon faces.", nameof(topology));
            TopologyValidationReport topologyReport = HalfEdgeTopologyValidator.Validate(topology);
            if (!topologyReport.IsValid)
                throw new ArgumentException("Geometry part topology is invalid: " + topologyReport.ToSummary(), nameof(topology));
            if (renderData != null && renderData.SourceTopologyRevision != topology.Revision)
                throw new ArgumentException("Render data was baked from a different topology revision.", nameof(renderData));
            if (renderMesh != null && renderData == null)
                throw new ArgumentException("A supplied Unity Mesh must be accompanied by its canonical RenderMeshData snapshot.", nameof(renderMesh));

            PartId = partId;
            Topology = topology;
            List<ITopologyAttributeLayer> layers = attributeLayers == null
                ? new List<ITopologyAttributeLayer>() : new List<ITopologyAttributeLayer>(attributeLayers);
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < layers.Count; i++)
            {
                if (layers[i] == null) throw new ArgumentException("Attribute sidecars cannot contain null entries.", nameof(attributeLayers));
                if (!names.Add(layers[i].Name)) throw new ArgumentException("Duplicate attribute sidecar name '" + layers[i].Name + "'.", nameof(attributeLayers));
                string layerError;
                if (!layers[i].ValidateAgainst(topology, out layerError))
                    throw new ArgumentException("Invalid attribute sidecar '" + layers[i].Name + "': " + layerError, nameof(attributeLayers));
            }
            this.attributeLayers = layers.AsReadOnly();
            List<Material> materialMap = materials == null ? new List<Material>() : new List<Material>(materials);
            if (materialMap.Count > 0)
            {
                for (int faceIndex = 0; faceIndex < topology.FaceCount; faceIndex++)
                {
                    int slot = topology.GetFace(faceIndex).MaterialSlot;
                    if (slot < 0 || slot >= materialMap.Count)
                        throw new ArgumentException("Face " + faceIndex + " references material slot " + slot +
                            " but the part material map contains " + materialMap.Count + " entries.", nameof(materials));
                }
            }
            this.materials = materialMap.AsReadOnly();
            this.renderData = renderData;
            this.renderMesh = renderMesh;
            this.ownsSuppliedRenderMesh = renderMesh != null && ownsRenderMesh;
        }

        /// <summary>Transfers the generated Unity Mesh to an external owner (for example a built GameObject hierarchy).</summary>
        public Mesh DetachRenderMesh()
        {
            ThrowIfDisposed();
            Mesh detached = renderMesh;
            renderMesh = null;
            ownsGeneratedRenderMesh = false;
            return detached;
        }

        /// <summary>Releases only the derived Unity Mesh cache. Canonical topology and packed render data remain available.</summary>
        public void ReleaseRenderMeshCache()
        {
            ThrowIfDisposed();
            if (renderMesh == null) return;
            if (OwnsRenderMesh)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(renderMesh);
                else UnityEngine.Object.DestroyImmediate(renderMesh);
            }
            renderMesh = null;
            ownsGeneratedRenderMesh = false;
        }

        public bool TryGetRenderData(out RenderMeshData data, out string error)
        {
            ThrowIfDisposed();
            if (renderData != null) { data = renderData; error = string.Empty; return true; }
            if (!HalfEdgeMeshBaker.TryBuildRenderData(Topology, out data, out error)) return false;
            renderData = data;
            return true;
        }

        public bool TryGetRenderMesh(out Mesh mesh, out string error)
        {
            ThrowIfDisposed();
            if (renderMesh != null) { mesh = renderMesh; error = string.Empty; return true; }
            RenderMeshData data;
            if (!TryGetRenderData(out data, out error)) { mesh = null; return false; }
            if (!UnityMeshDataWriter.TryCreateMesh(data, PartId, out mesh, out error)) return false;
            renderMesh = mesh;
            ownsGeneratedRenderMesh = true;
            return true;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (renderMesh != null)
            {
                if (OwnsRenderMesh)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(renderMesh);
                    else UnityEngine.Object.DestroyImmediate(renderMesh);
                }
                renderMesh = null;
                ownsGeneratedRenderMesh = false;
            }
            renderData = null;
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException("ModuleGeometryPart", "The module geometry part has been disposed.");
        }
    }
}
