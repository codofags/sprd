using NUnit.Framework;
using Ship.Model;

namespace SporeShipCreator.Tests
{
    /// <summary>
    /// Verifies the real native ShipDocument -> DocumentGeometryAdapter -> RenderMeshData path
    /// consumed by the MM3.11 Editor preview. Editor drawing and temporary GameObjects are not
    /// treated as authoritative geometry.
    /// </summary>
    public sealed class MM3_11_ShipDocumentGeometrySourceTests
    {
        [Test]
        public void InterceptorShipDocument_ProducesValidatedHalfEdgeAndRenderMeshPayload()
        {
            ShipDocumentGenerationResult result = ShipDocumentGenerator.Generate(
                "MM3.11 Source Adapter Test", 0, SkeletonArchetype.Interceptor, "spore-organic");

            Assert.IsNotNull(result, "ShipDocumentGenerator returned null.");
            Assert.IsTrue(result.Succeeded, result.Message);
            Assert.IsNotNull(result.Document);
            Assert.IsNotNull(result.Geometry);
            Assert.IsTrue(result.Geometry.Succeeded, "DocumentGeometryAdapter did not succeed.");
            Assert.IsNotNull(result.GeometryValidation);
            Assert.IsTrue(result.GeometryValidation.Succeeded,
                result.GeometryValidation == null ? "No geometry validation result." : result.GeometryValidation.ToSummary());

            // The native SkeletonGraph generation contract emits one root Hull record and routes
            // its assembled HalfEdge mesh through the module geometry adapter.
            Assert.AreEqual(0, result.Geometry.Hulls.Count);
            Assert.AreEqual(1, result.Geometry.Modules.Count);

            EvaluatedModuleGeometry module = result.Geometry.Modules[0];
            Assert.IsNotNull(module);
            Assert.IsNotNull(module.Topology);
            Assert.IsNotNull(module.RenderData);
            Assert.Greater(module.Topology.VertexCount, 0);
            Assert.Greater(module.Topology.EdgeCount, 0);
            Assert.Greater(module.Topology.FaceCount, 0);
            Assert.Greater(module.RenderData.VertexCount, 0);
            Assert.Greater(module.RenderData.IndexCount, 0);

            Assert.IsTrue(result.Document.TryGetPart(module.PartId, out Part sourcePart));
            Assert.IsNotNull(sourcePart);
            Assert.AreEqual(PartKind.Hull, sourcePart.Kind);

            TopologyValidationReport topology = HalfEdgeTopologyValidator.Validate(module.Topology, true);
            Assert.IsTrue(topology.IsValid, topology.ToSummary());
        }
    }
}
