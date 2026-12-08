using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Resolved family recipe, immutable Blueprint, module instances and assembly contracts.</summary>
    public sealed class ShipGrammarResolution
    {
        private readonly ReadOnlyDictionary<string, IShipModule> modulesByNodeId;
        private readonly ReadOnlyCollection<string> errors;
        private readonly ReadOnlyCollection<string> warnings;

        public ShipBlueprintV6 Blueprint { get; private set; }
        public ShipFamilyScheme Scheme { get; private set; }
        public AssemblyPlan AssemblyPlan { get; private set; }
        public AssemblyValidationResult Validation { get; private set; }
        public ShipNodeLayoutPlan LayoutPlan { get; private set; }
        public ComponentFittingPlan FittingPlan { get; private set; }
        public IReadOnlyDictionary<string, IShipModule> ModulesByNodeId { get { return modulesByNodeId; } }
        public IReadOnlyList<string> Errors { get { return errors; } }
        public IReadOnlyList<string> Warnings { get { return warnings; } }
        public bool IsValid
        {
            get
            {
                return errors.Count == 0 && AssemblyPlan != null &&
                    Validation != null && Validation.IsValid;
            }
        }

        internal ShipGrammarResolution(ShipBlueprintV6 blueprint, ShipFamilyScheme scheme,
            AssemblyPlan assemblyPlan, AssemblyValidationResult validation,
            IDictionary<string, IShipModule> modules, IList<string> errors, IList<string> warnings)
            : this(blueprint, scheme, assemblyPlan, validation, modules, errors, warnings, null, null)
        {
        }

        internal ShipGrammarResolution(ShipBlueprintV6 blueprint, ShipFamilyScheme scheme,
            AssemblyPlan assemblyPlan, AssemblyValidationResult validation,
            IDictionary<string, IShipModule> modules, IList<string> errors, IList<string> warnings,
            ShipNodeLayoutPlan layoutPlan, ComponentFittingPlan fittingPlan)
        {
            Blueprint = blueprint;
            Scheme = scheme;
            AssemblyPlan = assemblyPlan;
            Validation = validation;
            LayoutPlan = layoutPlan;
            FittingPlan = fittingPlan;
            modulesByNodeId = new ReadOnlyDictionary<string, IShipModule>(
                modules == null ? new Dictionary<string, IShipModule>() :
                new Dictionary<string, IShipModule>(modules, StringComparer.Ordinal));
            this.errors = (errors == null ? new List<string>() : new List<string>(errors)).AsReadOnly();
            this.warnings = (warnings == null ? new List<string>() : new List<string>(warnings)).AsReadOnly();
        }

        public bool TryGetModule(string nodeId, out IShipModule module)
        {
            return modulesByNodeId.TryGetValue(nodeId ?? string.Empty, out module);
        }

        public string ToSummary()
        {
            System.Text.StringBuilder builder = new System.Text.StringBuilder();
            builder.Append(IsValid ? "Grammar resolution passed." : "Grammar resolution has errors.");
            if (Scheme != null) builder.AppendLine().Append("Scheme: ").Append(Scheme.SchemeId);
            if (AssemblyPlan != null)
                builder.AppendLine().Append("Assembly nodes: ").Append(CountNodes(AssemblyPlan.Root))
                    .Append(", connections: ").Append(AssemblyPlan.Connections.Count);
            for (int i = 0; i < errors.Count; i++)
                builder.AppendLine().Append("[ERROR] ").Append(errors[i]);
            for (int i = 0; i < warnings.Count; i++)
                builder.AppendLine().Append("[WARN] ").Append(warnings[i]);
            if (Validation != null && !Validation.IsValid)
                builder.AppendLine().Append(Validation.ToSummary());
            return builder.ToString();
        }

        private static int CountNodes(AssemblyNode node)
        {
            if (node == null) return 0;
            int count = 1;
            for (int i = 0; i < node.Children.Count; i++) count += CountNodes(node.Children[i]);
            return count;
        }
    }

    /// <summary>
    /// Resolves one of the authored family schemes into real IShipModule instances and a validated
    /// AssemblyPlan. The resolver is deterministic and does not use UnityEngine.Random.
    /// </summary>
    public sealed class ShipGrammarResolver
    {
        public const string NoneModuleId = "module.none.v1";
        private const string RootSchemePrefix = "ship.root.grammar.";

        private readonly ShipModuleRegistry registry;

        public ShipGrammarResolver() : this(ShipModuleRegistry.CreateBuiltIn()) { }

        public ShipGrammarResolver(ShipModuleRegistry registry)
        {
            this.registry = registry ?? throw new ArgumentNullException(nameof(registry));
        }

        public ShipModuleRegistry Registry { get { return registry; } }

        public ShipGrammarResolution Resolve(ShipDNA dna)
        {
            if (dna == null) throw new ArgumentNullException(nameof(dna));
            if (dna.AssemblyMode == ShipAssemblyMode.SporeFreeform)
                return ResolveInternal(ShipNodeGrowthGenerator.GenerateBlueprint(dna), null);
            return ResolveInternal(ShipBlueprintBuilder.CreateSkeleton(dna), null);
        }

        /// <summary>Resolves an explicit authored scheme from an un-resolved DNA input.</summary>
        public ShipGrammarResolution Resolve(ShipDNA dna, string schemeId)
        {
            if (dna == null) throw new ArgumentNullException(nameof(dna));
            if (dna.AssemblyMode == ShipAssemblyMode.SporeFreeform)
                throw new InvalidOperationException("Authored FamilyCatalog schemes are available only in AerospaceStrict mode.");
            if (string.IsNullOrEmpty(schemeId)) throw new ArgumentException("Scheme ID is required.", nameof(schemeId));
            return ResolveInternal(ShipBlueprintBuilder.CreateSkeleton(dna), schemeId);
        }

        /// <summary>
        /// Resolves an existing Blueprint. A stored scheme tag is retained. Existing non-empty
        /// module assignments are respected; clear a node's ModuleId before resolving to select
        /// its authored scheme default again.
        /// </summary>
        public ShipGrammarResolution Resolve(ShipBlueprintV6 source)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            return ResolveInternal(source, null);
        }

        /// <summary>
        /// Selects a new compatible module using only that node's stable substream. Other nodes,
        /// their module IDs and their sub-seeds remain unchanged.
        /// </summary>
        public ShipGrammarResolution RerollNode(ShipBlueprintV6 source, string nodeId)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            if (string.IsNullOrEmpty(nodeId)) throw new ArgumentException("Node ID is required.", nameof(nodeId));
            ShipBlueprintNode node = FindNode(source.Root, nodeId);
            if (node == null) throw new ArgumentException("Blueprint has no node named '" + nodeId + "'.", nameof(nodeId));
            if (node.Locked) throw new InvalidOperationException("Node '" + nodeId + "' is locked and cannot be rerolled.");
            if (node.Role == ShipBlueprintNodeRole.Root || node.Role == ShipBlueprintNodeRole.Details)
                throw new InvalidOperationException("Node '" + nodeId + "' is structural and cannot be rerolled independently.");

            if (source.DNA.AssemblyMode == ShipAssemblyMode.SporeFreeform)
            {
                if (node.Role != ShipBlueprintNodeRole.Part)
                    throw new InvalidOperationException("Only CAD Part nodes can be rerolled in SporeFreeform.");
                IReadOnlyList<ParametricPartDefinition> definitions = ParametricPartCatalog.GetByCategory(
                    ShipNodeGrowthGenerator.GetPartCategory(node.NodeKind));
                List<string> candidates = new List<string>();
                for (int i = 0; i < definitions.Count; i++)
                    if (!string.Equals(definitions[i].ModuleId, node.ModuleId, StringComparison.Ordinal))
                        candidates.Add(definitions[i].ModuleId);
                if (candidates.Count == 0)
                    throw new InvalidOperationException("No alternative CAD part exists for node kind " + node.NodeKind + ".");
                SeedContext freeformRandom = SeedContext.FromSeed(node.SubSeed)
                    .CreateSubstream(nodeId, "spore-node-reroll");
                string selectedPart = candidates[freeformRandom.NextInt(0, candidates.Count)];
                int nextPartSeed = unchecked((int)freeformRandom.NextUInt());
                ShipBlueprintV6 changed = source.WithNodeModule(nodeId, selectedPart)
                    .WithNodeSubSeed(nodeId, nextPartSeed);
                if (node.PartTransform != null && node.SurfaceAttachment != null)
                {
                    SurfaceAttachmentSpec attachment = node.SurfaceAttachment.Clone();
                    attachment.mountFootprint = ParametricPartCatalog.GetMountFootprint(selectedPart,
                        new Vector3(node.PartTransform.width, node.PartTransform.height, node.PartTransform.length));
                    changed = changed.WithNodePartPlacement(nodeId, node.PartTransform, attachment);
                }
                return Resolve(changed);
            }

            IReadOnlyList<string> compatible = FamilyCatalog.GetCompatibleModuleIds(
                source.DNA.Family, node.Role, node.NodeId);
            List<string> alternatives = new List<string>();
            for (int i = 0; i < compatible.Count; i++)
                if (!string.Equals(compatible[i], node.ModuleId, StringComparison.Ordinal))
                    alternatives.Add(compatible[i]);
            if (alternatives.Count == 0)
                throw new InvalidOperationException("Node '" + nodeId + "' has no alternative compatible module.");

            SeedContext random = SeedContext.FromSeed(node.SubSeed)
                .CreateSubstream(nodeId, "grammar-reroll");
            string selected = alternatives[random.NextInt(0, alternatives.Count)];
            int nextSubSeed = unchecked((int)random.NextUInt());
            ShipBlueprintV6 rerolled = source.WithNodeModule(nodeId, selected)
                .WithNodeSubSeed(nodeId, nextSubSeed);
            return Resolve(rerolled);
        }

        private ShipGrammarResolution ResolveInternal(ShipBlueprintV6 source, string forcedSchemeId)
        {
            if (source.DNA.AssemblyMode == ShipAssemblyMode.SporeFreeform)
                return ResolveSporeFreeform(source);
            List<string> errors = new List<string>();
            List<string> warnings = new List<string>();
            Dictionary<string, ShipBlueprintNode> previousNodes = new Dictionary<string, ShipBlueprintNode>(StringComparer.Ordinal);
            IndexNodes(source.Root, previousNodes);

            string storedSchemeId = TryGetSchemeId(source.Root.ModuleId);
            ShipFamilyScheme scheme = null;
            bool sourceAlreadyResolved = false;

            if (!string.IsNullOrEmpty(forcedSchemeId))
            {
                scheme = FamilyCatalog.FindScheme(source.DNA.Family, forcedSchemeId);
                if (scheme == null)
                    throw new ArgumentException("Scheme '" + forcedSchemeId + "' does not belong to family " + source.DNA.Family + ".", nameof(forcedSchemeId));
                if (!string.IsNullOrEmpty(storedSchemeId) && !string.Equals(storedSchemeId, forcedSchemeId, StringComparison.Ordinal))
                    throw new InvalidOperationException("A resolved Blueprint already contains family-scaled DNA. Select a scheme from the original ShipDNA, not from an already resolved Blueprint.");
                sourceAlreadyResolved = !string.IsNullOrEmpty(storedSchemeId);
            }
            else if (!string.IsNullOrEmpty(storedSchemeId))
            {
                scheme = FamilyCatalog.FindScheme(source.DNA.Family, storedSchemeId);
                if (scheme == null)
                    throw new InvalidOperationException("Stored grammar scheme '" + storedSchemeId + "' is not registered for family " + source.DNA.Family + ".");
                sourceAlreadyResolved = true;
            }
            else
            {
                FamilyDefinition definition = FamilyCatalog.GetDefinition(source.DNA.Family);
                SeedContext selector = SeedContext.FromSeed(source.DNA.Seed)
                    .CreateSubstream("ship", "grammar-scheme");
                int selectedIndex = selector.NextInt(0, definition.Schemes.Count);
                scheme = definition.Schemes[selectedIndex];
            }

            // Stage 1: freeze the macro hull from DNA + family scheme + architecture. No module
            // registry, ModuleId or component variant is consulted in this stage.
            HullMacroForm macroForm = HullMacroForm.Create(source.DNA, scheme, sourceAlreadyResolved);
            // Seed is converted to normalized controls before Stage 2. The planner itself is
            // seed-agnostic and receives only those 0..1 values.
            ShipLayoutSeedHandles seedHandles = SeedVariationProfile.CreateHandles(source.DNA.Seed, scheme.SchemeId);
            if (sourceAlreadyResolved)
            {
                // Persisted normalized rails are authoritative on re-resolve. The dihedral
                // driver is reconstructed from the already fitted parameter value as well.
                ShipParameterValues stored = source.DNA.Parameters.Values;
                if (stored.layoutRailsInitialized)
                {
                    seedHandles.WingRailT = stored.wingRailT;
                    seedHandles.CockpitRailT = stored.cockpitRailT;
                    seedHandles.SidePodRailT = stored.sidePodRailT;
                }
                float dihedralDegrees = Mathf.Atan(source.DNA.Parameters.WingDihedral) * Mathf.Rad2Deg;
                seedHandles.DihedralT = Mathf.InverseLerp(-12f, 12f, Mathf.Clamp(dihedralDegrees, -12f, 12f));
            }
            ShipLayoutDrivers layoutDrivers = ShipLayoutDrivers.FromHandles(seedHandles);

            // Stage 2: deterministic node-space allocation and frozen per-node volume budgets.
            ShipNodeLayoutPlan layoutPlan = ShipNodeLayoutPlanner.Build(macroForm, layoutDrivers);
            if (!layoutPlan.IsValid)
            {
                for (int i = 0; i < layoutPlan.Errors.Count; i++) errors.Add(layoutPlan.Errors[i]);
                // Stage 3 must never query or fit a component against an invalid Stage-2 plan.
                // Returning here also avoids running AssemblyValidator against a null AssemblyPlan,
                // which previously emitted a misleading secondary [MissingRoot] diagnostic.
                return new ShipGrammarResolution(source, scheme, null,
                    new AssemblyValidationResult(null), null, errors, warnings, layoutPlan, null);
            }

            ShipParameters effectiveParameters = layoutPlan.EffectiveParameters;
            string paletteId = string.IsNullOrEmpty(source.DNA.PaletteId)
                ? scheme.PaletteId
                : source.DNA.PaletteId;
            ShipDNA effectiveDNA = new ShipDNA(source.DNA.Seed, source.DNA.Family,
                effectiveParameters, paletteId, source.DNA.ShipName, source.DNA.AssemblyMode);

            // Stage 3: only now may the registry be queried. Candidate module descriptors are
            // filtered against the immutable budgets before a stable node substream picks one.
            ComponentFittingPlan fittingPlan = ComponentFittingResolver.Resolve(layoutPlan,
                registry, SeedContext.FromSeed(source.DNA.Seed));
            if (!fittingPlan.IsValid)
                for (int i = 0; i < fittingPlan.Errors.Count; i++) errors.Add(fittingPlan.Errors[i]);
            ShipBlueprintV6 resolvedBlueprint = BuildResolvedBlueprint(
                source, effectiveDNA, scheme, previousNodes, errors, sourceAlreadyResolved, fittingPlan);
            ShipBuildContext context = new ShipBuildContext(resolvedBlueprint, false, layoutPlan, fittingPlan);

            Dictionary<string, IShipModule> modules = new Dictionary<string, IShipModule>(StringComparer.Ordinal);
            Dictionary<string, ShipBlueprintNode> resolvedNodes = new Dictionary<string, ShipBlueprintNode>(StringComparer.Ordinal);
            IndexNodes(resolvedBlueprint.Root, resolvedNodes);
            foreach (KeyValuePair<string, ShipBlueprintNode> pair in resolvedNodes)
            {
                ShipBlueprintNode node = pair.Value;
                if (node.Role == ShipBlueprintNodeRole.Root ||
                    string.IsNullOrEmpty(node.ModuleId) || node.ModuleId == NoneModuleId)
                    continue;

                IShipModule module;
                if (!registry.TryCreate(node.ModuleId, out module))
                {
                    errors.Add("No registered IShipModule factory exists for node '" + node.NodeId +
                        "' with ModuleId '" + node.ModuleId + "'.");
                    continue;
                }

                AssemblyNodeType expectedType;
                if (!TryGetAssemblyNodeType(node.Role, out expectedType) || module.NodeType != expectedType)
                {
                    errors.Add("Module '" + node.ModuleId + "' has NodeType " + module.NodeType +
                        " but Blueprint node '" + node.NodeId + "' requires " + expectedType + ".");
                    continue;
                }

                if (fittingPlan != null && !fittingPlan.IsCandidate(node.NodeId, node.ModuleId))
                {
                    errors.Add("Selected module '" + node.ModuleId + "' for node '" + node.NodeId +
                        "' is outside the Stage-3 fitting candidate set for its frozen NodeVolumeBudget.");
                    continue;
                }

                if (node.Role != ShipBlueprintNodeRole.Part &&
                    !FamilyCatalog.IsCompatibleModule(effectiveDNA.Family, node.Role, node.NodeId, node.ModuleId))
                {
                    errors.Add("Module '" + node.ModuleId + "' is not part of the compatible option set for " +
                        effectiveDNA.Family + " node '" + node.NodeId + "'.");
                    continue;
                }

                if (module is ParametricPartModule) ((ParametricPartModule)module).ForNode(node.NodeId);
                if (module is OrdnanceAssembly) ((OrdnanceAssembly)module).BindToNode(node.NodeId);
                ModuleValidationResult moduleValidation;
                try { moduleValidation = module.Validate(context); }
                catch (Exception exception)
                {
                    errors.Add("Module validation threw for '" + node.NodeId + "': " + exception.Message);
                    continue;
                }
                if (!moduleValidation.IsValid)
                {
                    for (int i = 0; i < moduleValidation.Errors.Count; i++)
                        errors.Add(node.NodeId + ": " + moduleValidation.Errors[i]);
                    continue;
                }
                modules.Add(node.NodeId, module);
            }

            AssemblyPlan plan = null;
            AssemblyValidationResult assemblyValidation = AssemblyValidator.Validate(null);
            IShipModule coreModule;
            if (modules.TryGetValue("core", out coreModule))
            {
                try
                {
                    AssemblyBuilder builder = new AssemblyBuilder();
                    ModuleMountContract coreContract = coreModule.GetMountContract(context);
                    builder.SetRoot("core", coreContract);

                    Attach(builder, modules, context, "core", "front-bulkhead", "nose", errors);
                    Attach(builder, modules, context, "core", "cockpit-deck", "cockpit", errors);
                    // The blueprint's actual parent is authoritative. A seeded optional SidePod
                    // may be absent on one side; that wing must then use the Core wall socket,
                    // never remain nested under a non-existent module.
                    ShipBlueprintNode leftWingNode;
                    if (resolvedNodes.TryGetValue("left-wing", out leftWingNode))
                    {
                        if (string.Equals(leftWingNode.ParentNodeId, "core", StringComparison.Ordinal))
                            Attach(builder, modules, context, "core", "left-wing-mount", "left-wing", errors);
                        else if (string.Equals(leftWingNode.ParentNodeId, "left-side-pod", StringComparison.Ordinal))
                            Attach(builder, modules, context, "left-side-pod", "outer-wing-mount", "left-wing", errors);
                        else if (modules.ContainsKey("left-wing"))
                            errors.Add("Left wing has unsupported structural parent '" + leftWingNode.ParentNodeId + "'.");
                    }
                    ShipBlueprintNode rightWingNode;
                    if (resolvedNodes.TryGetValue("right-wing", out rightWingNode))
                    {
                        if (string.Equals(rightWingNode.ParentNodeId, "core", StringComparison.Ordinal))
                            Attach(builder, modules, context, "core", "right-wing-mount", "right-wing", errors);
                        else if (string.Equals(rightWingNode.ParentNodeId, "right-side-pod", StringComparison.Ordinal))
                            Attach(builder, modules, context, "right-side-pod", "outer-wing-mount", "right-wing", errors);
                        else if (modules.ContainsKey("right-wing"))
                            errors.Add("Right wing has unsupported structural parent '" + rightWingNode.ParentNodeId + "'.");
                    }
                    Attach(builder, modules, context, "core", "rear-bulkhead", "engines", errors);
                    Attach(builder, modules, context, "core", "left-side-intake", "left-side-pod", errors);
                    Attach(builder, modules, context, "core", "right-side-intake", "right-side-pod", errors);
                    Attach(builder, modules, context, "core", "tail-mount", "tail", errors);
                    Attach(builder, modules, context, "core", "hull-details-mount", "details", errors);

                    AttachOrdnance(builder, modules, context, "left-wing", "left-wing.weapon-inner", "weapon-inner", errors);
                    AttachOrdnance(builder, modules, context, "left-wing", "left-wing.weapon-outer", "weapon-outer", errors);
                    AttachOrdnance(builder, modules, context, "right-wing", "right-wing.weapon-inner", "weapon-inner", errors);
                    AttachOrdnance(builder, modules, context, "right-wing", "right-wing.weapon-outer", "weapon-outer", errors);
                    AttachSurfacePartsRecursive(resolvedBlueprint.Root, builder, modules, context, errors);

                    plan = builder.Build();
                    assemblyValidation = AssemblyValidator.Validate(plan);
                    if (!assemblyValidation.IsValid)
                        errors.Add("Assembly validation failed: " + assemblyValidation.ToSummary());
                }
                catch (Exception exception)
                {
                    errors.Add("Could not build the family AssemblyPlan: " + exception.Message);
                }
            }
            else
            {
                errors.Add("Resolved Blueprint has no valid CoreChassis module.");
            }

            if (string.IsNullOrEmpty(source.DNA.PaletteId))
                warnings.Add("Palette ID '" + paletteId + "' is assigned as family metadata; palette roles are resolved through ShipMaterialLibrary during build.");
            warnings.Add("Assembly resolution validates transformed section OBB clearance contracts. MeshClearanceValidator checks actual triangle intersections between unrelated modules, surface-attached parts and direct WeaponMount payload pairs after geometry generation.");
            warnings.Add("Intra-module wing overlay standoff is checked by geometry regression tests; post-build decals are outside the module-mesh clearance pass.");

            return new ShipGrammarResolution(resolvedBlueprint, scheme, plan, assemblyValidation,
                modules, errors, warnings, layoutPlan, fittingPlan);
        }

        private ShipGrammarResolution ResolveSporeFreeform(ShipBlueprintV6 source)
        {
            List<string> errors = new List<string>();
            List<string> warnings = new List<string>
            {
                "SporeFreeform: surface Stack & Intersect is legal; assembly collision envelopes are not used as build errors.",
                "Every generated module mesh is still validated for finite vertices, winding and manifold topology.",
                "MeshClearanceValidator runs diagnostically; real intersections are retained as an editable artistic choice in SporeFreeform."
            };
            if (source.Root.Children.Count != 1)
            {
                errors.Add("SporeFreeform Blueprint must have exactly one root body node.");
                return new ShipGrammarResolution(source, null, null, new AssemblyValidationResult(null),
                    null, errors, warnings);
            }

            ShipBuildContext context = new ShipBuildContext(source);
            Dictionary<string, IShipModule> modules = new Dictionary<string, IShipModule>(StringComparer.Ordinal);
            Dictionary<string, ShipBlueprintNode> indexed = new Dictionary<string, ShipBlueprintNode>(StringComparer.Ordinal);
            IndexNodes(source.Root, indexed);
            foreach (KeyValuePair<string, ShipBlueprintNode> pair in indexed)
            {
                ShipBlueprintNode node = pair.Value;
                if (node.Role == ShipBlueprintNodeRole.Root) continue;
                ParametricPartDefinition definition = ParametricPartCatalog.Find(node.ModuleId);
                if (definition == null)
                {
                    errors.Add("Node '" + node.NodeId + "' references unknown Spore CAD part '" + node.ModuleId + "'.");
                    continue;
                }
                ParametricPartModule module = new ParametricPartModule(definition).BindToNode(node.NodeId);
                ModuleValidationResult moduleValidation;
                try { moduleValidation = module.Validate(context); }
                catch (Exception exception)
                {
                    errors.Add("Spore node '" + node.NodeId + "' validation threw: " + exception.Message);
                    continue;
                }
                if (moduleValidation == null || !moduleValidation.IsValid)
                {
                    errors.Add("Spore node '" + node.NodeId + "': " +
                        (moduleValidation == null ? "null validation result" : string.Join("; ", moduleValidation.Errors)));
                    continue;
                }
                modules.Add(node.NodeId, module);
            }

            ShipBlueprintNode rootBody = source.Root.Children[0];
            IShipModule rootModule;
            if (!modules.TryGetValue(rootBody.NodeId, out rootModule))
                errors.Add("SporeFreeform root body module is not registered.");
            if (errors.Count > 0)
                return new ShipGrammarResolution(source, null, null, new AssemblyValidationResult(null),
                    modules, errors, warnings);

            AssemblyPlan plan = null;
            AssemblyValidationResult validation = new AssemblyValidationResult(null);
            try
            {
                ModuleMountContract sourceContract = rootModule.GetMountContract(context);
                ModuleMountContract rootContract = new ModuleMountContract(sourceContract.ModuleId,
                    AssemblyNodeType.Part, null, null, sourceContract.LocalBounds,
                    new List<Bounds>(sourceContract.LocalClearanceVolumes),
                    new List<Matrix4x4>(sourceContract.LocalClearanceVolumeLocalTransforms));
                AssemblyBuilder builder = new AssemblyBuilder();
                builder.SetRoot(rootBody.NodeId, rootContract);
                AttachFreeformChildren(rootBody, builder, modules, context, errors);
                if (errors.Count == 0)
                {
                    plan = builder.Build();
                    validation = AssemblyValidator.Validate(plan, 0.0001f, false);
                    if (!validation.IsValid) errors.Add("SporeFreeform assembly structure is invalid: " + validation.ToSummary());
                }
            }
            catch (Exception exception)
            {
                errors.Add("Could not grow SporeFreeform assembly: " + exception.Message);
            }
            return new ShipGrammarResolution(source, null, plan, validation, modules, errors, warnings);
        }

        private static void AttachFreeformChildren(ShipBlueprintNode parent,
            AssemblyBuilder builder, IDictionary<string, IShipModule> modules,
            ShipBuildContext context, List<string> errors)
        {
            for (int i = 0; i < parent.Children.Count; i++)
            {
                ShipBlueprintNode child = parent.Children[i];
                IShipModule module;
                if (!modules.TryGetValue(child.NodeId, out module))
                {
                    errors.Add("Spore node '" + child.NodeId + "' has no CAD module instance.");
                    continue;
                }
                if (child.SurfaceAttachment == null)
                {
                    errors.Add("Spore node '" + child.NodeId + "' has no typed-port surface attachment.");
                    continue;
                }
                string error;
                if (!builder.TryAttachSurface(parent.NodeId, child.NodeId,
                    module.GetMountContract(context), child.SurfaceAttachment,
                    child.PartTransform, out error))
                {
                    errors.Add("Could not attach Spore node '" + child.NodeId + "' to '" + parent.NodeId + "': " + error);
                    continue;
                }
                AttachFreeformChildren(child, builder, modules, context, errors);
            }
        }

        private static ShipBlueprintV6 BuildResolvedBlueprint(ShipBlueprintV6 source, ShipDNA dna,
            ShipFamilyScheme scheme, IDictionary<string, ShipBlueprintNode> previous, List<string> errors,
            bool sourceAlreadyResolved, ComponentFittingPlan fittingPlan)
        {
            SeedContext rootSeed = SeedContext.FromSeed(dna.Seed);
            ShipBlueprintNode core = BuildCoreNode(rootSeed, dna.Family, scheme, dna.Parameters,
                previous, errors, !sourceAlreadyResolved, fittingPlan);

            ShipBlueprintNode root = new ShipBlueprintNode("ship", string.Empty,
                ShipBlueprintNodeRole.Root, RootSchemePrefix + scheme.SchemeId,
                GetSubSeed(rootSeed, "ship"), GetLocked(previous, "ship"), new[] { core });
            return new ShipBlueprintV6(dna, root, source.SchemaVersion);
        }

        private static ShipBlueprintNode BuildCoreNode(SeedContext seed, ShipFamily family,
            ShipFamilyScheme scheme, ShipParameters parameters, IDictionary<string, ShipBlueprintNode> previous,
            List<string> errors, bool addAuthoredArchetypeParts, ComponentFittingPlan fittingPlan)
        {
            List<ShipBlueprintNode> children = new List<ShipBlueprintNode>();

            children.Add(CreateNode(seed, family, previous, errors, "nose", "core",
                ShipBlueprintNodeRole.Nose, fittingPlan.GetSelectedModuleId("nose", scheme.GetModuleId(ShipBlueprintNodeRole.Nose))));
            children.Add(CreateNode(seed, family, previous, errors, "cockpit", "core",
                ShipBlueprintNodeRole.Cockpit, fittingPlan.GetSelectedModuleId("cockpit", scheme.GetModuleId(ShipBlueprintNodeRole.Cockpit))));

            bool shoulderPods = ShipLayoutBudget.UsesShoulderPodLayout(scheme);
            string leftPodSelection = fittingPlan.GetSelectedModuleId("left-side-pod",
                scheme.GetModuleId(ShipBlueprintNodeRole.SidePod, podSide: SidePodSide.Left));
            string rightPodSelection = fittingPlan.GetSelectedModuleId("right-side-pod",
                scheme.GetModuleId(ShipBlueprintNodeRole.SidePod, podSide: SidePodSide.Right));
            // Resolve the pods first so each wing's parent reflects the module actually retained
            // by the Blueprint (including a user-locked module.none selection).
            ShipBlueprintNode leftPod = CreateNode(seed, family, previous, errors,
                "left-side-pod", "core", ShipBlueprintNodeRole.SidePod, leftPodSelection);
            ShipBlueprintNode rightPod = CreateNode(seed, family, previous, errors,
                "right-side-pod", "core", ShipBlueprintNodeRole.SidePod, rightPodSelection);
            bool leftPodInstalled = !string.IsNullOrEmpty(leftPod.ModuleId) && leftPod.ModuleId != NoneModuleId;
            bool rightPodInstalled = !string.IsNullOrEmpty(rightPod.ModuleId) && rightPod.ModuleId != NoneModuleId;
            string leftWingParent = shoulderPods && leftPodInstalled ? "left-side-pod" : "core";
            string rightWingParent = shoulderPods && rightPodInstalled ? "right-side-pod" : "core";
            ShipBlueprintNode leftWing = BuildWingNode(seed, family, scheme, previous, errors,
                WingSide.Left, parameters, leftWingParent, fittingPlan);
            ShipBlueprintNode rightWing = BuildWingNode(seed, family, scheme, previous, errors,
                WingSide.Right, parameters, rightWingParent, fittingPlan);
            if (string.Equals(leftWing.ParentNodeId, "core", StringComparison.Ordinal)) children.Add(leftWing);
            if (string.Equals(rightWing.ParentNodeId, "core", StringComparison.Ordinal)) children.Add(rightWing);

            children.Add(CreateNode(seed, family, previous, errors, "engines", "core",
                ShipBlueprintNodeRole.EngineBlock, fittingPlan.GetSelectedModuleId("engines",
                    scheme.GetModuleId(ShipBlueprintNodeRole.EngineBlock))));
            leftPod = leftPod.WithChildren(string.Equals(leftWing.ParentNodeId, "left-side-pod", StringComparison.Ordinal)
                ? new[] { leftWing } : null);
            rightPod = rightPod.WithChildren(string.Equals(rightWing.ParentNodeId, "right-side-pod", StringComparison.Ordinal)
                ? new[] { rightWing } : null);
            children.Add(leftPod);
            children.Add(rightPod);
            children.Add(CreateNode(seed, family, previous, errors, "tail", "core",
                ShipBlueprintNodeRole.Tail, fittingPlan.GetSelectedModuleId("tail", scheme.GetModuleId(ShipBlueprintNodeRole.Tail))));
            children.Add(CreateNode(seed, family, previous, errors, "details", "core",
                ShipBlueprintNodeRole.Details, fittingPlan.GetSelectedModuleId("details",
                    scheme.GetModuleId(ShipBlueprintNodeRole.Details))));
            ShipBlueprintNode oldCore;
            if (previous.TryGetValue("core", out oldCore))
                for (int i = 0; i < oldCore.Children.Count; i++)
                    if (oldCore.Children[i].Role == ShipBlueprintNodeRole.Part &&
                        !(family == ShipFamily.Orbital && oldCore.Children[i].NodeId.StartsWith("orbital.", StringComparison.Ordinal)))
                        children.Add(oldCore.Children[i]);
            if (addAuthoredArchetypeParts && family == ShipFamily.Orbital)
                AddOrbitalArchetypeParts(children, seed, parameters, previous, scheme.SchemeId, scheme.CoreArchitecture);
            return new ShipBlueprintNode("core", "ship", ShipBlueprintNodeRole.CoreChassis,
                fittingPlan.GetSelectedModuleId("core", scheme.GetModuleId(ShipBlueprintNodeRole.CoreChassis)),
                GetSubSeed(seed, "core"), GetLocked(previous, "core"), children);
        }

        private static void AddOrbitalArchetypeParts(List<ShipBlueprintNode> coreChildren,
            SeedContext seed, ShipParameters parameters, IDictionary<string, ShipBlueprintNode> previous,
            string schemeId, CoreArchitecture architecture)
        {
            float halfW = parameters.HullWidth * .5f;
            float halfH = parameters.HullHeight * .5f;
            float length = parameters.HullLength;
            float saucerRadius = Mathf.Max(parameters.HullWidth * .88f, parameters.HullLength * .205f);
            float saucerHalfThickness = Mathf.Max(.16f, parameters.HullHeight * .24f);
            float topDeckY = architecture == CoreArchitecture.OrbitalSaucer
                ? saucerHalfThickness : halfH * (architecture == CoreArchitecture.VerticalBWing ? 1.42f : .92f);
            float lateralAttach = architecture == CoreArchitecture.OrbitalSaucer ? saucerRadius * .93f : halfW * 1.12f;

            // A true saucer is the structural Core itself, not a large overlay Part that
            // intersects a conventional chassis. Other Orbital schemes retain their assigned
            // cylindrical, twin-boom, wedge or Kestrel core silhouettes.
            AddAuthoredPart(coreChildren, seed, previous, "orbital.bridge-tower", "cockpit.bridge-tower.v1",
                "core", new Vector3(0f, topDeckY - .006f, architecture == CoreArchitecture.OrbitalSaucer ? 0f : length * .02f),
                Vector3.up, false, new Vector3(.82f, .86f, .92f), parameters, architecture);

            float antennaZ = architecture == CoreArchitecture.OrbitalSaucer ? -saucerRadius * .72f : -length * .31f;
            float antennaRadial = Mathf.Abs(antennaZ);
            float antennaY = architecture == CoreArchitecture.OrbitalSaucer
                ? GetSaucerTopHeight(antennaRadial, saucerRadius, saucerHalfThickness) - .006f
                : topDeckY - .005f;
            Vector3 antennaNormal = architecture == CoreArchitecture.OrbitalSaucer
                ? GetSaucerTopNormal(new Vector2(0f, antennaZ), saucerRadius, saucerHalfThickness)
                : Vector3.up;
            AddAuthoredPart(coreChildren, seed, previous, "orbital.antenna", "detail.branched-antenna.v1",
                "core", new Vector3(0f, antennaY, antennaZ), antennaNormal, false,
                new Vector3(.62f, 1.22f, .72f), parameters, architecture);

            float portholeZ = architecture == CoreArchitecture.OrbitalSaucer ? saucerRadius * .18f : length * .03f;
            float portholeX = lateralAttach * .78f;
            float portholeY = architecture == CoreArchitecture.OrbitalSaucer
                ? GetSaucerTopHeight(new Vector2(portholeX, portholeZ).magnitude, saucerRadius, saucerHalfThickness) - .006f
                : topDeckY * .48f;
            Vector3 portholeNormal = architecture == CoreArchitecture.OrbitalSaucer
                ? GetSaucerTopNormal(new Vector2(portholeX, portholeZ), saucerRadius, saucerHalfThickness)
                : Vector3.up;
            AddAuthoredPartPair(coreChildren, seed, previous, "orbital.porthole", "detail.porthole.v1",
                "core", new Vector3(portholeX, portholeY, portholeZ), portholeNormal, new Vector3(1f, 1f, 1f), parameters, architecture);

            // Keep the warp halo behind the aft ion pods and the antenna's swept envelope.
            // Engine/collar placements retain their own aft datum; the halo must not cross them.
            float aftZ = architecture == CoreArchitecture.OrbitalSaucer ? -saucerRadius - .20f : -length * .52f;
            Vector3 warpHaloPoint = architecture == CoreArchitecture.OrbitalSaucer
                ? CoreChassisModule.GetOrbitalHaloCenter(parameters) : new Vector3(0f, 0f, aftZ);
            Vector3 haloDimensions = architecture == CoreArchitecture.OrbitalSaucer
                ? new Vector3(CoreChassisModule.GetOrbitalHaloWidthMultiplier(parameters), 1.08f, 1.12f)
                : new Vector3(.95f, 1.08f, 1.12f);
            AddAuthoredPart(coreChildren, seed, previous, "orbital.warp-halo", "ring.warp-halo.v1",
                "core", warpHaloPoint, Vector3.back, false, haloDimensions, parameters, architecture);

            // The pair of actual CAD support sweeps lives inside the Core mesh. The halo
            // is attached at the aft rim with 2 cm embed; no sensor-pylon stand-ins remain.


            if (schemeId == "orbital-saucer-guardian" || schemeId == "orbital-mandible-interceptor")
            {
                Vector3 mandibleNormal = new Vector3(.996f, 0f, .08f).normalized;
                Vector3 mandiblePoint = architecture == CoreArchitecture.OrbitalSaucer
                    ? new Vector3(saucerRadius * mandibleNormal.x, 0f, saucerRadius * mandibleNormal.z)
                    : new Vector3(halfW * 1.08f, 0f, length * .08f);
                AddAuthoredPartPair(coreChildren, seed, previous, "orbital.mandible", "lobe.curved-mandible.v1",
                    "core", mandiblePoint, mandibleNormal, new Vector3(1f, 1f, 1.08f), parameters, architecture);
            }

            if (schemeId == "orbital-ring-cruiser" || schemeId == "orbital-surveyor")
            {
                Vector3 trussNormal = new Vector3(.98f, 0f, -.20f).normalized;
                Vector3 trussPoint = architecture == CoreArchitecture.OrbitalSaucer
                    ? new Vector3(saucerRadius * trussNormal.x, 0f, saucerRadius * trussNormal.z)
                    : new Vector3(halfW * 1.02f, -topDeckY * .22f, -length * .16f);
                AddAuthoredPartPair(coreChildren, seed, previous, "orbital.truss", "wing.truss-shield.v1",
                    "core", trussPoint, trussNormal, new Vector3(.82f, .9f, 1.04f), parameters, architecture);
            }

            // Two compact aft engine pods replace the aircraft-style engine block on Orbital family schemes.
            float engineX = architecture == CoreArchitecture.OrbitalSaucer ? saucerRadius * .34f : halfW * .62f;
            float engineZ = architecture == CoreArchitecture.OrbitalSaucer
                ? -Mathf.Sqrt(Mathf.Max(.01f, saucerRadius * saucerRadius - engineX * engineX)) + .025f
                : aftZ + .28f;
            float engineY = architecture == CoreArchitecture.OrbitalSaucer
                ? GetSaucerTopHeight(new Vector2(engineX, engineZ).magnitude, saucerRadius, saucerHalfThickness) - .02f
                : 0f;
            Vector3 engineNormal = architecture == CoreArchitecture.OrbitalSaucer
                ? new Vector3(engineX, 0.10f, engineZ).normalized : Vector3.back;
            AddAuthoredPartPair(coreChildren, seed, previous, "orbital.ion-cluster", "engine.ion-cluster.v1",
                "core", new Vector3(engineX, engineY, engineZ), engineNormal, new Vector3(.56f, .66f, .72f), parameters, architecture);

            if (schemeId == "orbital-saucer-guardian" || schemeId == "orbital-ring-cruiser")
            {
                AddAuthoredPart(coreChildren, seed, previous, "orbital.collar", "ring.collar-clamp.v1",
                    "core", new Vector3(0f, 0f, aftZ - .12f), Vector3.back, false,
                    new Vector3(.72f, .72f, .72f), parameters, architecture);
            }
            else
            {
                AddAuthoredPart(coreChildren, seed, previous, "orbital.radar", "detail.dish-radar.v1",
                    "core", new Vector3(0f, topDeckY - .004f, architecture == CoreArchitecture.OrbitalSaucer ? -saucerRadius * .40f : -length * .22f),
                    Vector3.up, false, new Vector3(.78f, .72f, .78f), parameters, architecture);
            }

            float portalZ = architecture == CoreArchitecture.OrbitalSaucer ? -saucerRadius * .36f : -length * .18f;
            float portalX = lateralAttach * .86f;
            float portalY = architecture == CoreArchitecture.OrbitalSaucer
                ? GetSaucerTopHeight(new Vector2(portalX, portalZ).magnitude, saucerRadius, saucerHalfThickness) - .006f
                : topDeckY * .22f;
            Vector3 portalNormal = architecture == CoreArchitecture.OrbitalSaucer
                ? GetSaucerTopNormal(new Vector2(portalX, portalZ), saucerRadius, saucerHalfThickness)
                : Vector3.up;
            AddAuthoredPartPair(coreChildren, seed, previous, "orbital.light-portal", "detail.light-portal.v1",
                "core", new Vector3(portalX, portalY, portalZ), portalNormal, new Vector3(.72f, .72f, .72f), parameters, architecture);
        }

        private static Vector3 GetSaucerTopNormal(Vector2 radialPoint, float radius, float halfThickness)
        {
            float distance = radialPoint.magnitude;
            if (distance <= .0001f) return Vector3.up;
            float step = Mathf.Max(.001f, radius * .002f);
            float before = GetSaucerTopHeight(Mathf.Max(0f, distance - step), radius, halfThickness);
            float after = GetSaucerTopHeight(Mathf.Min(radius, distance + step), radius, halfThickness);
            float slope = (after - before) / (2f * step);
            Vector3 radial = new Vector3(radialPoint.x, 0f, radialPoint.y).normalized;
            return (-slope * radial + Vector3.up).normalized;
        }

        private static float GetSaucerTopHeight(float radialDistance, float radius, float halfThickness)
        {
            return CoreChassisModule.GetOrbitalSaucerTopHeight(radialDistance, radius, halfThickness);
        }

        private static Vector2 GetAuthoredMountFootprint(string moduleId, Vector3 dimensionMultipliers)
        {
            return ParametricPartCatalog.GetMountFootprint(moduleId, dimensionMultipliers);
        }

        private static void AddAuthoredPart(List<ShipBlueprintNode> target, SeedContext seed,
            IDictionary<string, ShipBlueprintNode> previous, string nodeId, string moduleId, string parentId,
            Vector3 point, Vector3 normal, bool mirror, Vector3 dimensions,
            ShipParameters parameters, CoreArchitecture architecture,
            IList<ShipBlueprintNode> children = null, Vector3 localRotationEuler = default(Vector3))
        {
            ShipBlueprintNode old;
            if (previous.TryGetValue(nodeId, out old))
            {
                // The aft halo is a separately mounted structural ring. Keep user-authored
                // settings, but always move its anchor with the current saucer radius and never
                // let its clear aperture shrink below the newly calculated structural budget.
                if (nodeId == "orbital.warp-halo" && architecture == CoreArchitecture.OrbitalSaucer)
                {
                    PartTransformSpec updatedTransform = old.PartTransform == null
                        ? new PartTransformSpec() : old.PartTransform.Clone();
                    updatedTransform.width = Mathf.Max(updatedTransform.width, dimensions.x);
                    SurfaceAttachmentSpec updatedAttachment = old.SurfaceAttachment == null
                        ? new SurfaceAttachmentSpec() : old.SurfaceAttachment.Clone();
                    updatedAttachment.parentLocalPoint = point;
                    updatedAttachment.parentLocalNormal = normal.normalized;
                    updatedAttachment.useHullSurfaceCoordinates = false;
                    updatedAttachment.hullSurfaceUZ = 0f;
                    updatedAttachment.hullSurfaceTheta = 0f;
                    target.Add(old.WithPartPlacement(updatedTransform, updatedAttachment));
                }
                else target.Add(old);
                return;
            }
            Vector2 footprint = GetAuthoredMountFootprint(moduleId, dimensions);
            SurfaceAttachmentSpec surface;
            HullFormEnvelope envelope = new HullFormEnvelope(parameters, architecture);
            if (!SurfaceMountSolver.TryCreateHullAttachment(envelope, point, out surface, .02f, footprint))
            {
                // Aft rings/collars may intentionally anchor to a non-hull structural datum.
                // They keep an explicit parent-local frame and are connected by real CAD trusses.
                surface = new SurfaceAttachmentSpec { mode = PartAttachmentMode.Surface,
                    parentLocalPoint = point, parentLocalNormal = normal.normalized, embedDepth = .02f,
                    mountFootprint = footprint };
            }
            surface.mirrorAcrossX = mirror;
            int subSeed = seed.CreateSubstream(nodeId, "part-node").SubSeed;
            PartTransformSpec transform = new PartTransformSpec { length = dimensions.z, width = dimensions.x,
                height = dimensions.y, scaleMultiplier = Vector3.one, localRotationEuler = localRotationEuler };
            target.Add(new ShipBlueprintNode(nodeId, parentId, ShipBlueprintNodeRole.Part,
                moduleId, subSeed, false, children, transform, surface));
        }

        private static void AddAuthoredPartPair(List<ShipBlueprintNode> target, SeedContext seed,
            IDictionary<string, ShipBlueprintNode> previous, string stem, string moduleId, string parentId,
            Vector3 rightPoint, Vector3 rightNormal, Vector3 dimensions,
            ShipParameters parameters, CoreArchitecture architecture,
            Vector3 localRotationEuler = default(Vector3))
        {
            string leftId = stem + ".left";
            string rightId = stem + ".right";
            ShipBlueprintNode oldLeft, oldRight;
            if (previous.TryGetValue(leftId, out oldLeft) && previous.TryGetValue(rightId, out oldRight))
            { target.Add(oldLeft); target.Add(oldRight); return; }
            string pairId = stem + ".sym";
            Vector2 footprint = GetAuthoredMountFootprint(moduleId, dimensions);
            SurfaceAttachmentSpec right;
            HullFormEnvelope envelope = new HullFormEnvelope(parameters, architecture);
            if (!SurfaceMountSolver.TryCreateHullAttachment(envelope, rightPoint, out right, .02f, footprint))
            {
                right = new SurfaceAttachmentSpec { mode = PartAttachmentMode.Surface,
                    parentLocalPoint = rightPoint, parentLocalNormal = rightNormal.normalized, embedDepth = .02f,
                    mountFootprint = footprint };
            }
            right.mirrorAcrossX = true;
            right.symmetryPairId = pairId;
            SurfaceAttachmentSpec left = right.MirroredX(); left.symmetryPairId = pairId;
            PartTransformSpec transform = new PartTransformSpec { length = dimensions.z, width = dimensions.x,
                height = dimensions.y, scaleMultiplier = Vector3.one, localRotationEuler = localRotationEuler };
            target.Add(new ShipBlueprintNode(rightId, parentId, ShipBlueprintNodeRole.Part, moduleId,
                seed.CreateSubstream(rightId, "part-node").SubSeed, false, null, transform, right));
            target.Add(new ShipBlueprintNode(leftId, parentId, ShipBlueprintNodeRole.Part, moduleId,
                seed.CreateSubstream(leftId, "part-node").SubSeed, false, null, transform.Clone(), left));
        }

        private static ShipBlueprintNode BuildWingNode(SeedContext seed, ShipFamily family,
            ShipFamilyScheme scheme, IDictionary<string, ShipBlueprintNode> previous,
            List<string> errors, WingSide side, ShipParameters parameters, string parentId,
            ComponentFittingPlan fittingPlan)
        {
            string nodeId = side == WingSide.Left ? "left-wing" : "right-wing";
            ShipBlueprintNodeRole role = side == WingSide.Left
                ? ShipBlueprintNodeRole.LeftWing : ShipBlueprintNodeRole.RightWing;
            string wingModule = fittingPlan.GetSelectedModuleId(nodeId, scheme.GetModuleId(role, side));
            if (!scheme.IncludeWings || string.Equals(wingModule, NoneModuleId, StringComparison.Ordinal))
                return CreateNode(seed, family, previous, errors, nodeId, "core", role, NoneModuleId);

            string innerOrdnance = fittingPlan.GetSelectedModuleId(nodeId + ".weapon-inner",
                scheme.GetModuleId(ShipBlueprintNodeRole.Ordnance, outerHardpoint: false));
            string outerOrdnance = fittingPlan.GetSelectedModuleId(nodeId + ".weapon-outer",
                scheme.GetModuleId(ShipBlueprintNodeRole.Ordnance, outerHardpoint: true));
            if (ShipLayoutBudget.GetOrdnancePylonCount(parameters, innerOrdnance, outerOrdnance) == 0)
            {
                innerOrdnance = NoneModuleId;
                outerOrdnance = NoneModuleId;
            }
            else if (ShipLayoutBudget.GetOrdnancePylonCount(parameters, innerOrdnance, outerOrdnance) < 2)
                outerOrdnance = NoneModuleId;
            List<ShipBlueprintNode> children = new List<ShipBlueprintNode>
            {
                CreateNode(seed, family, previous, errors, nodeId + ".weapon-inner", nodeId,
                    ShipBlueprintNodeRole.Ordnance, innerOrdnance),
                CreateNode(seed, family, previous, errors, nodeId + ".weapon-outer", nodeId,
                    ShipBlueprintNodeRole.Ordnance, outerOrdnance)
            };
            return CreateNode(seed, family, previous, errors, nodeId, parentId, role, wingModule, children);
        }

        private static ShipBlueprintNode CreateNode(SeedContext seed, ShipFamily family,
            IDictionary<string, ShipBlueprintNode> previous, List<string> errors,
            string nodeId, string parentId, ShipBlueprintNodeRole role, string defaultModuleId,
            IList<ShipBlueprintNode> children = null)
        {
            ShipBlueprintNode old;
            previous.TryGetValue(nodeId, out old);
            bool locked = old != null && old.Locked;
            int subSeed = old != null ? old.SubSeed : GetSubSeed(seed, nodeId);
            string selected = old != null && !string.IsNullOrEmpty(old.ModuleId)
                ? old.ModuleId
                : (defaultModuleId ?? string.Empty);

            if (locked && string.IsNullOrEmpty(selected))
                errors.Add("Node '" + nodeId + "' is locked but has no selected ModuleId.");

            if (!string.IsNullOrEmpty(selected) &&
                !FamilyCatalog.IsCompatibleModule(family, role, nodeId, selected))
            {
                errors.Add("Existing selection '" + selected + "' is not compatible with family " +
                    family + " node '" + nodeId + "'. Unlock or replace that module before resolving.");
            }

            List<ShipBlueprintNode> preservedChildren = children == null
                ? new List<ShipBlueprintNode>() : new List<ShipBlueprintNode>(children);
            if (old != null)
            {
                for (int i = 0; i < old.Children.Count; i++)
                    if (old.Children[i].Role == ShipBlueprintNodeRole.Part)
                        preservedChildren.Add(old.Children[i]);
            }
            return new ShipBlueprintNode(nodeId, parentId, role, selected, subSeed, locked, preservedChildren);
        }



        private static void Attach(AssemblyBuilder builder, IDictionary<string, IShipModule> modules,
            ShipBuildContext context, string parentNodeId, string parentSlotId, string childNodeId,
            List<string> errors)
        {
            IShipModule child;
            if (!modules.TryGetValue(childNodeId, out child)) return;
            try
            {
                string error;
                if (!builder.TryAttach(parentNodeId, parentSlotId, childNodeId,
                    child.GetMountContract(context), out error))
                    errors.Add("Cannot attach '" + childNodeId + "' to '" + parentNodeId + "/" +
                        parentSlotId + "': " + error);
            }
            catch (Exception exception)
            {
                errors.Add("Mount contract failed for '" + childNodeId + "': " + exception.Message);
            }
        }

        private static void AttachOrdnance(AssemblyBuilder builder, IDictionary<string, IShipModule> modules,
            ShipBuildContext context, string wingNodeId, string ordnanceNodeId, string slotId,
            List<string> errors)
        {
            IShipModule ordnance;
            if (!modules.TryGetValue(ordnanceNodeId, out ordnance)) return;
            if (!modules.ContainsKey(wingNodeId))
            {
                errors.Add("Ordnance node '" + ordnanceNodeId + "' requires its parent wing '" + wingNodeId + "'.");
                return;
            }
            Attach(builder, modules, context, wingNodeId, slotId, ordnanceNodeId, errors);
        }

        private static void AttachSurfacePartsRecursive(ShipBlueprintNode parentBlueprint,
            AssemblyBuilder builder, IDictionary<string, IShipModule> modules,
            ShipBuildContext context, List<string> errors)
        {
            if (parentBlueprint == null) return;
            for (int i = 0; i < parentBlueprint.Children.Count; i++)
            {
                ShipBlueprintNode child = parentBlueprint.Children[i];
                if (child.Role == ShipBlueprintNodeRole.Part)
                {
                    IShipModule module;
                    if (!modules.TryGetValue(child.NodeId, out module)) continue;
                    SurfaceAttachmentSpec surface = child.SurfaceAttachment == null
                        ? new SurfaceAttachmentSpec() : child.SurfaceAttachment.Clone();
                    if (child.SurfaceAttachment == null)
                    {
                        surface.parentLocalPoint = Vector3.zero;
                        surface.parentLocalNormal = Vector3.up;
                    }
                    // Normalized hull coordinates survive core dimension edits. The actual
                    // attachment point and normal are re-evaluated on the canonical envelope.
                    if (surface.useHullSurfaceCoordinates && parentBlueprint.Role == ShipBlueprintNodeRole.CoreChassis)
                    {
                        CoreArchitecture surfaceArchitecture = CoreChassisModule.GetArchitecture(parentBlueprint.ModuleId);
                        HullFormSurfaceSample surfaceSample = new HullFormEnvelope(
                            context.Blueprint.DNA.Parameters, surfaceArchitecture).EvaluateSurface(
                                surface.hullSurfaceUZ, surface.hullSurfaceTheta);
                        surface.parentLocalPoint = surfaceSample.Position;
                        surface.parentLocalNormal = surfaceSample.Normal;
                    }
                    string error;
                    bool attached;
                    if (surface.mode == PartAttachmentMode.Socket)
                    {
                        IShipModule parentModule;
                        if (!modules.TryGetValue(parentBlueprint.NodeId, out parentModule))
                        {
                            errors.Add("Cannot socket-attach '" + child.NodeId + "': parent module is unavailable.");
                            continue;
                        }
                        ModuleMountContract parentContract = parentModule.GetMountContract(context);
                        ShipMountSlot hostSlot = null;
                        for (int slotIndex = 0; slotIndex < parentContract.ProvidedSlots.Count; slotIndex++)
                            if (parentContract.ProvidedSlots[slotIndex].SlotId == surface.slotId) { hostSlot = parentContract.ProvidedSlots[slotIndex]; break; }
                        if (hostSlot == null)
                        {
                            errors.Add("Cannot socket-attach '" + child.NodeId + "': parent slot '" + surface.slotId + "' does not exist.");
                            continue;
                        }
                        ParametricPartModule partModule = module as ParametricPartModule;
                        if (partModule == null) { errors.Add("Socket-attached freeform node is not a ParametricPartModule."); continue; }
                        partModule.ForSocketMount(hostSlot);
                        attached = builder.TryAttach(parentBlueprint.NodeId, surface.slotId, child.NodeId,
                            partModule.GetMountContract(context), child.PartTransform, out error);
                    }
                    else
                    {
                        attached = builder.TryAttachSurface(parentBlueprint.NodeId, child.NodeId,
                            module.GetMountContract(context), surface, child.PartTransform, out error);
                    }
                    if (!attached)
                    {
                        errors.Add("Cannot attach freeform part '" + child.NodeId + "' to '" + parentBlueprint.NodeId + "': " + error);
                        continue;
                    }
                    AttachSurfacePartsRecursive(child, builder, modules, context, errors);
                }
                else
                {
                    // Standard grammar children have already been attached through their authored bulkhead/socket contracts.
                    AttachSurfacePartsRecursive(child, builder, modules, context, errors);
                }
            }
        }

        private static bool TryGetAssemblyNodeType(ShipBlueprintNodeRole role, out AssemblyNodeType nodeType)
        {
            switch (role)
            {
                case ShipBlueprintNodeRole.CoreChassis: nodeType = AssemblyNodeType.CoreChassis; return true;
                case ShipBlueprintNodeRole.Nose: nodeType = AssemblyNodeType.Nose; return true;
                case ShipBlueprintNodeRole.Cockpit: nodeType = AssemblyNodeType.Cockpit; return true;
                case ShipBlueprintNodeRole.LeftWing: nodeType = AssemblyNodeType.LeftWing; return true;
                case ShipBlueprintNodeRole.RightWing: nodeType = AssemblyNodeType.RightWing; return true;
                case ShipBlueprintNodeRole.EngineBlock: nodeType = AssemblyNodeType.EngineBlock; return true;
                case ShipBlueprintNodeRole.SidePod: nodeType = AssemblyNodeType.SidePod; return true;
                case ShipBlueprintNodeRole.Tail: nodeType = AssemblyNodeType.Tail; return true;
                case ShipBlueprintNodeRole.Ordnance: nodeType = AssemblyNodeType.Ordnance; return true;
                case ShipBlueprintNodeRole.Details: nodeType = AssemblyNodeType.Details; return true;
                case ShipBlueprintNodeRole.Part: nodeType = AssemblyNodeType.Part; return true;
                default: nodeType = AssemblyNodeType.Root; return false;
            }
        }

        private static int GetSubSeed(SeedContext rootSeed, string nodeId)
        {
            return rootSeed.CreateSubstream(nodeId, "module").SubSeed;
        }

        private static bool GetLocked(IDictionary<string, ShipBlueprintNode> previous, string nodeId)
        {
            ShipBlueprintNode node;
            return previous.TryGetValue(nodeId, out node) && node.Locked;
        }

        private static void IndexNodes(ShipBlueprintNode node, IDictionary<string, ShipBlueprintNode> target)
        {
            if (node == null) return;
            target[node.NodeId] = node;
            for (int i = 0; i < node.Children.Count; i++) IndexNodes(node.Children[i], target);
        }

        private static ShipBlueprintNode FindNode(ShipBlueprintNode node, string nodeId)
        {
            if (node == null) return null;
            if (node.NodeId == nodeId) return node;
            for (int i = 0; i < node.Children.Count; i++)
            {
                ShipBlueprintNode found = FindNode(node.Children[i], nodeId);
                if (found != null) return found;
            }
            return null;
        }

        private static string TryGetSchemeId(string rootModuleId)
        {
            if (string.IsNullOrEmpty(rootModuleId) ||
                !rootModuleId.StartsWith(RootSchemePrefix, StringComparison.Ordinal))
                return string.Empty;
            return rootModuleId.Substring(RootSchemePrefix.Length);
        }
    }
}
