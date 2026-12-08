using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Immutable mounting and envelope contract declared by one module implementation.</summary>
    public sealed class ModuleMountContract
    {
        private readonly ReadOnlyCollection<ShipMountSlot> providedSlots;
        private readonly ReadOnlyCollection<Bounds> localClearanceVolumes;
        private readonly ReadOnlyCollection<Matrix4x4> localClearanceVolumeLocalTransforms;

        public string ModuleId { get; private set; }
        public AssemblyNodeType NodeType { get; private set; }
        public ShipMountSlot RootMount { get; private set; }
        public IReadOnlyList<ShipMountSlot> ProvidedSlots { get { return providedSlots; } }
        public bool HasLocalBounds { get; private set; }
        public Bounds LocalBounds { get; private set; }
        public IReadOnlyList<Bounds> LocalClearanceVolumes { get { return localClearanceVolumes; } }
        /// <summary>Per-volume transforms from each clearance box's local frame into this module's local frame.</summary>
        public IReadOnlyList<Matrix4x4> LocalClearanceVolumeLocalTransforms
        {
            get { return localClearanceVolumeLocalTransforms; }
        }

        // Keep the original five-parameter CLR constructor for binary/source compatibility.
        public ModuleMountContract(string moduleId, AssemblyNodeType nodeType,
            ShipMountSlot rootMount, IList<ShipMountSlot> providedSlots, Bounds? localBounds = null)
            : this(moduleId, nodeType, rootMount, providedSlots, localBounds, null, null)
        {
        }

        public ModuleMountContract(string moduleId, AssemblyNodeType nodeType,
            ShipMountSlot rootMount, IList<ShipMountSlot> providedSlots,
            Bounds? localBounds, IList<Bounds> localClearanceVolumes)
            : this(moduleId, nodeType, rootMount, providedSlots, localBounds,
                localClearanceVolumes, null)
        {
        }

        /// <summary>
        /// Creates a contract with optional oriented local clearance boxes. When transforms are
        /// omitted, every volume uses identity and legacy Bounds-only contracts retain their
        /// original behavior.
        /// </summary>
        public ModuleMountContract(string moduleId, AssemblyNodeType nodeType,
            ShipMountSlot rootMount, IList<ShipMountSlot> providedSlots,
            Bounds? localBounds, IList<Bounds> localClearanceVolumes,
            IList<Matrix4x4> localClearanceVolumeLocalTransforms)
        {
            if (string.IsNullOrEmpty(moduleId)) throw new ArgumentException("Module ID cannot be empty.", nameof(moduleId));
            if (!Enum.IsDefined(typeof(AssemblyNodeType), nodeType)) throw new ArgumentOutOfRangeException(nameof(nodeType));
            List<ShipMountSlot> slots = providedSlots == null
                ? new List<ShipMountSlot>()
                : new List<ShipMountSlot>(providedSlots);
            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i] == null) throw new ArgumentException("Module provided slots cannot contain null entries.", nameof(providedSlots));
                if (!ids.Add(slots[i].SlotId)) throw new ArgumentException("Duplicate provided slot ID '" + slots[i].SlotId + "'.", nameof(providedSlots));
            }
            if (rootMount != null && ids.Contains(rootMount.SlotId))
                throw new ArgumentException("A module root mount cannot also be exposed as an output slot.", nameof(rootMount));

            ModuleId = moduleId;
            NodeType = nodeType;
            RootMount = rootMount;
            this.providedSlots = slots.AsReadOnly();

            if (localBounds.HasValue)
            {
                if (!AssemblyMath.IsValidBounds(localBounds.Value))
                    throw new ArgumentException("Module local bounds are invalid.", nameof(localBounds));
                HasLocalBounds = true;
                LocalBounds = localBounds.Value;
            }
            else
            {
                HasLocalBounds = false;
                LocalBounds = new Bounds();
            }

            List<Bounds> clearance = localClearanceVolumes == null
                ? new List<Bounds>()
                : new List<Bounds>(localClearanceVolumes);
            if (clearance.Count == 0 && HasLocalBounds) clearance.Add(LocalBounds);

            List<Matrix4x4> transforms = localClearanceVolumeLocalTransforms == null
                ? new List<Matrix4x4>()
                : new List<Matrix4x4>(localClearanceVolumeLocalTransforms);
            if (transforms.Count == 0 && clearance.Count > 0)
            {
                for (int i = 0; i < clearance.Count; i++) transforms.Add(Matrix4x4.identity);
            }
            if (transforms.Count != clearance.Count)
                throw new ArgumentException("Each local clearance volume must have exactly one local transform.", nameof(localClearanceVolumeLocalTransforms));

            for (int i = 0; i < clearance.Count; i++)
            {
                if (!AssemblyMath.IsValidBounds(clearance[i]))
                    throw new ArgumentException("Module clearance volume at index " + i + " is invalid.", nameof(localClearanceVolumes));
                if (!IsFiniteMatrix(transforms[i]))
                    throw new ArgumentException("Module clearance volume transform at index " + i + " is invalid.", nameof(localClearanceVolumeLocalTransforms));
            }

            if (clearance.Count > 0)
            {
                Bounds aggregate = AssemblyMath.TransformBounds(clearance[0], transforms[0]);
                for (int i = 1; i < clearance.Count; i++)
                    aggregate.Encapsulate(AssemblyMath.TransformBounds(clearance[i], transforms[i]));
                if (!HasLocalBounds)
                {
                    HasLocalBounds = true;
                    LocalBounds = aggregate;
                }
            }
            this.localClearanceVolumes = clearance.AsReadOnly();
            this.localClearanceVolumeLocalTransforms = transforms.AsReadOnly();
        }

        private static bool IsFiniteMatrix(Matrix4x4 value)
        {
            for (int row = 0; row < 4; row++)
            for (int column = 0; column < 4; column++)
                if (float.IsNaN(value[row, column]) || float.IsInfinity(value[row, column]))
                    return false;
            return true;
        }
    }

    /// <summary>Shared immutable context passed to module validation and build operations.</summary>
    public sealed class ShipBuildContext
    {
        public ShipBlueprintV6 Blueprint { get; private set; }
        public bool IsPreview { get; private set; }
        public ShipNodeLayoutPlan LayoutPlan { get; private set; }
        public ComponentFittingPlan FittingPlan { get; private set; }

        public ShipBuildContext(ShipBlueprintV6 blueprint, bool isPreview = false)
            : this(blueprint, isPreview, null, null)
        {
        }

        public ShipBuildContext(ShipBlueprintV6 blueprint, bool isPreview,
            ShipNodeLayoutPlan layoutPlan, ComponentFittingPlan fittingPlan)
        {
            Blueprint = blueprint ?? throw new ArgumentNullException(nameof(blueprint));
            IsPreview = isPreview;
            LayoutPlan = layoutPlan;
            FittingPlan = fittingPlan;
        }

        public LayoutNodeSlot GetLayoutSlot(string nodeId)
        {
            return LayoutPlan == null ? null : LayoutPlan.FindSlot(nodeId);
        }

        public NodeFittedParameters GetFittedParameters(string nodeId)
        {
            return FittingPlan == null ? null : FittingPlan.GetFittedParameters(nodeId);
        }

        public SeedContext GetRandomStream(string nodeId, string purposeId)
        {
            if (string.IsNullOrEmpty(nodeId))
                throw new ArgumentException("A stable Blueprint node ID is required.", nameof(nodeId));
            ShipBlueprintNode node = FindNode(Blueprint.Root, nodeId);
            int nodeSeed = node == null ? Blueprint.DNA.Seed : node.SubSeed;
            return SeedContext.FromSeed(nodeSeed).CreateSubstream(nodeId, purposeId);
        }

        public ShipBlueprintNode GetNode(string nodeId) { return FindNode(Blueprint.Root, nodeId); }

        private static ShipBlueprintNode FindNode(ShipBlueprintNode current, string nodeId)
        {
            if (current == null) return null;
            if (string.Equals(current.NodeId, nodeId, StringComparison.Ordinal)) return current;
            for (int i = 0; i < current.Children.Count; i++)
            {
                ShipBlueprintNode result = FindNode(current.Children[i], nodeId);
                if (result != null) return result;
            }
            return null;
        }
    }

    public sealed class ModuleValidationResult
    {
        private readonly ReadOnlyCollection<string> errors;
        public IReadOnlyList<string> Errors { get { return errors; } }
        public bool IsValid { get { return errors.Count == 0; } }

        public ModuleValidationResult(IList<string> errors = null)
        {
            this.errors = (errors == null ? new List<string>() : new List<string>(errors)).AsReadOnly();
        }

        public static ModuleValidationResult Valid { get { return new ModuleValidationResult(); } }
    }

    public sealed class ModuleBuildResult : IDisposable
    {
        private ReadOnlyCollection<Mesh> meshes;
        private readonly ReadOnlyCollection<Mesh> legacyMeshes;
        private readonly ReadOnlyCollection<Material> materials;
        private readonly ReadOnlyCollection<string> diagnostics;
        private readonly ReadOnlyCollection<ModuleGeometryPart> geometryParts;
        private bool disposed;

        public string ModuleId { get; private set; }
        /// <summary>Compatibility view consumed by existing assembly/render code. Meshes are derived caches for topology-backed parts.</summary>
        public IReadOnlyList<Mesh> Meshes { get { ThrowIfDisposed(); return GetCompatibilityMeshes(); } }
        public int MeshCount => geometryParts.Count + legacyMeshes.Count;
        internal Mesh GetLegacyMesh(int index)
        {
            ThrowIfDisposed();
            return legacyMeshes[index];
        }
        public IReadOnlyList<Material> Materials { get { return materials; } }
        public IReadOnlyList<string> Diagnostics { get { return diagnostics; } }
        public IReadOnlyList<ModuleGeometryPart> GeometryParts { get { return geometryParts; } }
        public bool HasTopology { get { return geometryParts.Count > 0; } }
        public bool HasLocalBounds { get; private set; }
        public Bounds LocalBounds { get; private set; }

        // Legacy constructor retained for source/binary compatibility during migration.
        public ModuleBuildResult(string moduleId, IList<Mesh> meshes, IList<Material> materials,
            Bounds? localBounds = null, IList<string> diagnostics = null)
            : this(moduleId, null, meshes, materials, localBounds, diagnostics)
        {
        }

        /// <summary>Canonical constructor. Unity Mesh compatibility objects are created lazily only when legacy callers request Meshes.</summary>
        public ModuleBuildResult(string moduleId, IList<ModuleGeometryPart> geometryParts,
            IList<Mesh> legacyMeshes, IList<Material> materials,
            Bounds? localBounds = null, IList<string> diagnostics = null)
        {
            if (string.IsNullOrEmpty(moduleId)) throw new ArgumentException("Module ID cannot be empty.", nameof(moduleId));
            ModuleId = moduleId;
            List<ModuleGeometryPart> parts = geometryParts == null ? new List<ModuleGeometryPart>() : new List<ModuleGeometryPart>(geometryParts);
            HashSet<string> partIds = new HashSet<string>(StringComparer.Ordinal);
            HashSet<ModuleGeometryPart> partInstances = new HashSet<ModuleGeometryPart>();
            for (int i = 0; i < parts.Count; i++)
            {
                if (parts[i] == null) throw new ArgumentException("Geometry parts cannot contain null entries.", nameof(geometryParts));
                if (!partIds.Add(parts[i].PartId))
                    throw new ArgumentException("Duplicate geometry PartId '" + parts[i].PartId + "' in module '" + moduleId + "'.", nameof(geometryParts));
                if (!partInstances.Add(parts[i]))
                    throw new ArgumentException("The same ModuleGeometryPart instance cannot be owned more than once.", nameof(geometryParts));
            }
            this.geometryParts = parts.AsReadOnly();
            // Topology-backed Mesh objects are a lazy compatibility view. The canonical assembly
            // path consumes GeometryParts directly and must not allocate throwaway Unity Meshes.
            List<Mesh> legacy = legacyMeshes == null ? new List<Mesh>() : new List<Mesh>(legacyMeshes);
            this.legacyMeshes = legacy.AsReadOnly();
            this.meshes = null;
            this.materials = (materials == null ? new List<Material>() : new List<Material>(materials)).AsReadOnly();
            this.diagnostics = (diagnostics == null ? new List<string>() : new List<string>(diagnostics)).AsReadOnly();
            if (localBounds.HasValue)
            {
                if (!AssemblyMath.IsValidBounds(localBounds.Value)) throw new ArgumentException("Module build bounds are invalid.", nameof(localBounds));
                HasLocalBounds = true; LocalBounds = localBounds.Value;
            }
            else { HasLocalBounds = false; LocalBounds = new Bounds(); }
        }


        private IReadOnlyList<Mesh> GetCompatibilityMeshes()
        {
            if (meshes != null) return meshes;
            List<Mesh> resolved = new List<Mesh>(geometryParts.Count + legacyMeshes.Count);
            for (int i = 0; i < geometryParts.Count; i++)
            {
                Mesh renderMesh; string error;
                if (!geometryParts[i].TryGetRenderMesh(out renderMesh, out error))
                    throw new InvalidOperationException("Module '" + ModuleId + "', part '" + geometryParts[i].PartId + "' could not produce render cache: " + error);
                resolved.Add(renderMesh);
            }
            for (int i = 0; i < legacyMeshes.Count; i++) resolved.Add(legacyMeshes[i]);
            meshes = resolved.AsReadOnly();
            return meshes;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            for (int i = 0; i < geometryParts.Count; i++) geometryParts[i].Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (disposed) throw new ObjectDisposedException("ModuleBuildResult");
        }
    }

    /// <summary>Runtime module contract. Concrete geometry modules are introduced in PHASE 4+.</summary>
    public interface IShipModule
    {
        string ModuleId { get; }
        AssemblyNodeType NodeType { get; }
        ModuleMountContract GetMountContract(ShipBuildContext context);
        ModuleValidationResult Validate(ShipBuildContext context);
        ModuleBuildResult Build(ShipBuildContext context);
    }
}
