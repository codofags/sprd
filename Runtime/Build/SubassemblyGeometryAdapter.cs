using System;
using System.Collections.Generic;
using Ship.Model;

namespace SporeShipCreator
{
    public sealed class EvaluatedSubassemblyGeometryPart
    {
        public string NodeId { get; }
        public string InstancePath { get; }
        public SubassemblyId? DefinitionId { get; }
        public PartId PartId { get; }
        public RenderMeshData RenderData { get; }
        public HalfEdgeMesh Topology { get; }
        public AffineTransform3d WorldTransform { get; }
        public AffineTransform3d InstanceWorldTransform { get; }
        public AffineTransform3d DocumentWorldTransform { get; }
        public bool EngineEnabled { get; }
        public ParamBlock Parameters { get; }
        public Palette Palette { get; }
        public ulong Seed { get; }
        public IReadOnlyList<ShipMaterialRole> MaterialRoles { get; }
        public bool IsSymmetryInstance { get; }
        public bool ReverseWinding { get; }

        internal EvaluatedSubassemblyGeometryPart(string path, SubassemblyId? definitionId, PartId partId,
            RenderMeshData renderData, HalfEdgeMesh topology, AffineTransform3d instanceWorld,
            AffineTransform3d documentWorld, bool engineEnabled, ParamBlock parameters, Palette palette, ulong seed,
            IList<ShipMaterialRole> materialRoles, string symmetrySuffix = null, bool reverseWinding = false)
        {
            NodeId = FlattenedAssemblyGraph.MakeNodeId(path, partId) + (symmetrySuffix ?? string.Empty);
            InstancePath = path; DefinitionId = definitionId;
            PartId = partId; RenderData = renderData; Topology = topology;
            InstanceWorldTransform = instanceWorld; DocumentWorldTransform = documentWorld;
            WorldTransform = instanceWorld.Multiply(documentWorld); EngineEnabled = engineEnabled;
            Parameters = parameters; Palette = palette; Seed = seed;
            var roleCopy = materialRoles == null ? new List<ShipMaterialRole>() : new List<ShipMaterialRole>(materialRoles);
            while (roleCopy.Count < (renderData == null ? 0 : renderData.SubmeshCount)) roleCopy.Add(ShipMaterialRole.PrimaryArmor);
            MaterialRoles = roleCopy.AsReadOnly();
            IsSymmetryInstance = !string.IsNullOrEmpty(symmetrySuffix);
            ReverseWinding = reverseWinding;
        }
    }

    public sealed class SubassemblyGeometryBuildResult
    {
        private readonly IReadOnlyList<EvaluatedSubassemblyGeometryPart> parts;
        private readonly IReadOnlyList<string> issues;
        public bool Succeeded { get; }
        public IReadOnlyList<EvaluatedSubassemblyGeometryPart> Parts => parts;
        public IReadOnlyList<string> Issues => issues;
        public FlattenedAssemblyGraph Graph { get; }
        internal SubassemblyGeometryBuildResult(List<EvaluatedSubassemblyGeometryPart> parts, List<string> issues, FlattenedAssemblyGraph graph = null)
        { this.parts = parts.AsReadOnly(); this.issues = issues.AsReadOnly(); Graph = graph; Succeeded = issues.Count == 0 && graph != null && graph.Succeeded; }
    }

    /// <summary>Builds geometry for the host and every recursively evaluated instance using the existing document geometry adapter.</summary>
    public static class SubassemblyGeometryAdapter
    {
        public static SubassemblyGeometryBuildResult Build(SubassemblyAssemblyDocument assembly, ParametricSweepOptions options = null)
        {
            if (assembly == null) throw new ArgumentNullException(nameof(assembly));
            var output = new List<EvaluatedSubassemblyGeometryPart>();
            var issues = new List<string>();
            SubassemblyEvaluationResult evaluated = SubassemblyEvaluator.Evaluate(assembly);
            if (!evaluated.Succeeded)
            {
                foreach (SubassemblyEvaluationIssue issue in evaluated.Issues) issues.Add(issue.ToString());
                return new SubassemblyGeometryBuildResult(output, issues);
            }
            FlattenedAssemblyGraph graph = FlattenedAssemblyGraph.Build(assembly, evaluated);
            if (!graph.Succeeded)
            {
                foreach (string issue in graph.Issues) issues.Add("assembly graph: " + issue);
                return new SubassemblyGeometryBuildResult(output, issues, graph);
            }

            DocumentEvaluationResult host = DocumentEvaluator.Evaluate(assembly.HostDocument);
            if (!host.Succeeded)
            {
                issues.Add("host: " + host.Message);
                return new SubassemblyGeometryBuildResult(output, issues);
            }
            AppendDocument("$host", null, host.Ship, AffineTransform3d.FromLocal(Transform3d.Identity), options, output, issues);
            foreach (EvaluatedSubassemblyInstance instance in evaluated.Instances)
                AppendDocument(instance.InstancePath, instance.DefinitionId, instance.Ship,
                    instance.WorldTransform, options, output, issues);
            return new SubassemblyGeometryBuildResult(output, issues, graph);
        }

        private static void AppendDocument(string path, SubassemblyId? definitionId, EvaluatedShip ship,
            AffineTransform3d instanceWorld, ParametricSweepOptions options,
            List<EvaluatedSubassemblyGeometryPart> output, List<string> issues)
        {
            DocumentGeometryBuildResult built = DocumentGeometryAdapter.Build(ship, options);
            if (!built.Succeeded)
            {
                foreach (DocumentGeometryIssue issue in built.Issues) issues.Add(path + ": " + issue);
                return;
            }
            int expectedGeometryParts = 0;
            foreach (EvaluatedPart part in ship.Parts)
                if (part.Source.Kind == PartKind.Hull || part.Source.Kind == PartKind.Module) expectedGeometryParts++;
            if (built.Hulls.Count + built.Modules.Count != expectedGeometryParts)
            {
                issues.Add(path + ": Geometry adapter did not build every Hull/Module part (expected " + expectedGeometryParts + ", built " + (built.Hulls.Count + built.Modules.Count) + ").");
                return;
            }
            var geometryByPart = new Dictionary<PartId, EvaluatedSubassemblyGeometryPart>();
            var evaluatedByPart = new Dictionary<PartId, EvaluatedPart>();
            foreach (EvaluatedPart evaluatedPart in ship.Parts) evaluatedByPart.Add(evaluatedPart.Source.Id, evaluatedPart);

            foreach (EvaluatedHullGeometry hull in built.Hulls)
            {
                List<ShipMaterialRole> roles = DefaultRoles(hull.RenderData);
                EvaluatedPart source = evaluatedByPart[hull.PartId];
                var item = new EvaluatedSubassemblyGeometryPart(path, definitionId, hull.PartId,
                    hull.RenderData, hull.Sweep.Topology, instanceWorld, hull.WorldTransform, false,
                    source.Parameters, ship.Palette, ship.Seed, roles);
                output.Add(item);
                geometryByPart.Add(hull.PartId, item);
            }
            foreach (EvaluatedModuleGeometry module in built.Modules)
            {
                EvaluatedPart source = evaluatedByPart[module.PartId];
                var item = new EvaluatedSubassemblyGeometryPart(path, definitionId, module.PartId,
                    module.RenderData, module.Topology, instanceWorld, module.WorldTransform, module.EngineEnabled,
                    source.Parameters, ship.Palette, ship.Seed, new List<ShipMaterialRole>(module.MaterialRoles));
                output.Add(item);
                geometryByPart.Add(module.PartId, item);
            }

            // Symmetry is a presentation/evaluation projection: authored source parts remain immutable,
            // while reflected/rotated instances participate in preview and the same mesh-clearance pass.
            // Symmetry planes and axes are interpreted through the document origin (the v1 model has no centre field).
            foreach (SymmetryGroup group in ship.SymmetryGroups)
            {
                for (int sourceIndex = 0; sourceIndex < group.SourcePartIds.Count; sourceIndex++)
                {
                    PartId sourceId = group.SourcePartIds[sourceIndex];
                    if (!geometryByPart.TryGetValue(sourceId, out EvaluatedSubassemblyGeometryPart sourceGeometry))
                    {
                        issues.Add(path + ": symmetry group '" + group.Id + "' references source part '" + sourceId +
                            "' that has no geometry builder output.");
                        continue;
                    }

                    if (group.Kind == SymmetryKind.Mirror)
                    {
                        try
                        {
                            AffineTransform3d mirror = AffineTransform3d.ReflectionAcrossOrigin(group.MirrorNormal);
                            AffineTransform3d mirroredDocumentWorld = mirror.Multiply(sourceGeometry.DocumentWorldTransform);
                            output.Add(CreateSymmetryInstance(sourceGeometry, mirroredDocumentWorld,
                                "|sym:" + group.Id + ":mirror", true));
                        }
                        catch (Exception exception) { issues.Add(path + ": mirror symmetry '" + group.Id + "' failed: " + exception.Message); }
                    }
                    else if (group.Kind == SymmetryKind.Radial)
                    {
                        if (group.Count > 256)
                        {
                            issues.Add(path + ": radial symmetry '" + group.Id + "' exceeds the supported instance limit of 256.");
                            continue;
                        }
                        for (int copyIndex = 1; copyIndex < group.Count; copyIndex++)
                        {
                            try
                            {
                                double angle = Math.PI * 2d * copyIndex / group.Count;
                                AffineTransform3d rotation = AffineTransform3d.RotationAroundOrigin(group.Axis, angle);
                                AffineTransform3d rotatedDocumentWorld = rotation.Multiply(sourceGeometry.DocumentWorldTransform);
                                output.Add(CreateSymmetryInstance(sourceGeometry, rotatedDocumentWorld,
                                    "|sym:" + group.Id + ":radial:" + copyIndex, false));
                            }
                            catch (Exception exception)
                            {
                                issues.Add(path + ": radial symmetry '" + group.Id + "' copy " + copyIndex + " failed: " + exception.Message);
                                break;
                            }
                        }
                    }
                    else issues.Add(path + ": unsupported symmetry kind " + group.Kind + " in group '" + group.Id + "'.");
                }
            }
        }

        private static EvaluatedSubassemblyGeometryPart CreateSymmetryInstance(
            EvaluatedSubassemblyGeometryPart source, AffineTransform3d world, string suffix, bool reverseWinding)
        {
            return new EvaluatedSubassemblyGeometryPart(source.InstancePath, source.DefinitionId, source.PartId,
                source.RenderData, source.Topology, source.InstanceWorldTransform, world, source.EngineEnabled,
                source.Parameters, source.Palette, source.Seed, new List<ShipMaterialRole>(source.MaterialRoles), suffix, reverseWinding);
        }

        private static List<ShipMaterialRole> DefaultRoles(RenderMeshData renderData)
        {
            var roles = new List<ShipMaterialRole>(renderData == null ? 0 : renderData.SubmeshCount);
            for (int i = 0; i < (renderData == null ? 0 : renderData.SubmeshCount); i++) roles.Add(ShipMaterialRole.PrimaryArmor);
            return roles;
        }
    }
}
