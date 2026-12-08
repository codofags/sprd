using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Minimum immutable geometry required before a module may be fitted into a layout slot.</summary>
    public sealed class ModuleFittingProfile
    {
        public Vector3 MinimumDimensions { get; private set; }
        public string ExpectedBulkhead { get; private set; }

        public ModuleFittingProfile(Vector3 minimumDimensions, string expectedBulkhead)
        {
            if (minimumDimensions.x < 0f || minimumDimensions.y < 0f || minimumDimensions.z < 0f ||
                float.IsNaN(minimumDimensions.x) || float.IsNaN(minimumDimensions.y) || float.IsNaN(minimumDimensions.z) ||
                float.IsInfinity(minimumDimensions.x) || float.IsInfinity(minimumDimensions.y) || float.IsInfinity(minimumDimensions.z))
                throw new ArgumentOutOfRangeException(nameof(minimumDimensions));
            MinimumDimensions = minimumDimensions;
            ExpectedBulkhead = expectedBulkhead ?? string.Empty;
        }

        internal static ModuleFittingProfile ForModule(IShipModule module)
        {
            if (module == null) throw new ArgumentNullException(nameof(module));
            // Per-variant minimum installation envelopes. These are deliberately lower bounds,
            // not generated dimensions: Stage 3 may reject a module here, while final geometry,
            // assembly and triangle-clearance validators remain authoritative.
            NoseAssembly nose = module as NoseAssembly;
            if (nose != null)
            {
                switch (nose.Variant)
                {
                    case NoseVariant.Needle: return new ModuleFittingProfile(new Vector3(.12f, .10f, .35f), "FrontBulkhead");
                    case NoseVariant.ViperStealth: return new ModuleFittingProfile(new Vector3(.18f, .14f, .35f), "FrontBulkhead");
                    case NoseVariant.ForkedInterceptor: return new ModuleFittingProfile(new Vector3(.28f, .18f, .42f), "FrontBulkhead");
                    default: return new ModuleFittingProfile(new Vector3(.30f, .20f, .48f), "FrontBulkhead");
                }
            }
            CockpitAssembly cockpit = module as CockpitAssembly;
            if (cockpit != null)
            {
                switch (cockpit.Variant)
                {
                    case CockpitVariant.IntegratedKestrelDome: return new ModuleFittingProfile(new Vector3(.28f, .18f, .32f), string.Empty);
                    case CockpitVariant.ArmoredSlitVisor: return new ModuleFittingProfile(new Vector3(.26f, .16f, .30f), string.Empty);
                    default: return new ModuleFittingProfile(new Vector3(.34f, .22f, .40f), string.Empty);
                }
            }
            WingAssembly wing = module as WingAssembly;
            if (wing != null)
            {
                Vector3 minimum = wing.Variant == WingVariant.HeavyBoxThrusterWing
                    ? new Vector3(.34f, .14f, .20f)
                    : wing.Variant == WingVariant.TiePanelWing
                        ? new Vector3(.20f, .08f, .16f)
                        : new Vector3(.22f, .07f, .16f);
                return new ModuleFittingProfile(minimum, "WingRoot");
            }
            EngineAssembly engine = module as EngineAssembly;
            if (engine != null)
            {
                Vector3 minimum = engine.Variant == EngineVariant.SingleHeavyTurbine
                    ? new Vector3(.36f, .28f, .55f)
                    : engine.Variant == EngineVariant.QuadJetPack
                        ? new Vector3(.22f, .22f, .55f)
                        : new Vector3(.26f, .24f, .55f);
                return new ModuleFittingProfile(minimum, "RearBulkhead");
            }
            SidePodAssembly pod = module as SidePodAssembly;
            if (pod != null)
            {
                Vector3 minimum = pod.Variant == SidePodVariant.ArmoredFuelPod
                    ? new Vector3(.34f, .22f, .32f)
                    : new Vector3(.24f, .16f, .26f);
                return new ModuleFittingProfile(minimum, string.Empty);
            }
            TailAssembly tail = module as TailAssembly;
            if (tail != null)
            {
                Vector3 minimum = tail.Variant == TailVariant.DualStabilizer
                    ? new Vector3(.36f, .18f, .28f)
                    : new Vector3(.24f, .20f, .24f);
                return new ModuleFittingProfile(minimum, string.Empty);
            }
            OrdnanceAssembly ordnance = module as OrdnanceAssembly;
            if (ordnance != null)
                return new ModuleFittingProfile(new Vector3(.08f, .06f, .12f), "WeaponRoot");
            return ForNodeType(module.NodeType);
        }

        internal static ModuleFittingProfile ForNodeType(AssemblyNodeType nodeType)
        {
            // Conservative authored lower bounds in metres. The per-node budgets are the
            // authoritative upper bounds; final module validation and mesh clearance still run.
            switch (nodeType)
            {
                case AssemblyNodeType.Nose: return new ModuleFittingProfile(new Vector3(.10f, .10f, .12f), "FrontBulkhead");
                case AssemblyNodeType.Cockpit: return new ModuleFittingProfile(new Vector3(.12f, .10f, .12f), string.Empty);
                case AssemblyNodeType.LeftWing:
                case AssemblyNodeType.RightWing: return new ModuleFittingProfile(new Vector3(.20f, .05f, .12f), "WingRoot");
                case AssemblyNodeType.EngineBlock: return new ModuleFittingProfile(new Vector3(.12f, .12f, .14f), "RearBulkhead");
                case AssemblyNodeType.SidePod: return new ModuleFittingProfile(new Vector3(.10f, .10f, .12f), string.Empty);
                case AssemblyNodeType.Tail: return new ModuleFittingProfile(new Vector3(.10f, .05f, .10f), string.Empty);
                case AssemblyNodeType.Ordnance: return new ModuleFittingProfile(new Vector3(.05f, .05f, .06f), "WeaponRoot");
                default: return new ModuleFittingProfile(Vector3.zero, string.Empty);
            }
        }
    }

    /// <summary>Runtime factory registry for built-in and future user-provided ship modules.</summary>
    public sealed class ShipModuleRegistry
    {
        private sealed class Entry
        {
            public ShipModuleDescriptor Descriptor;
            public Func<IShipModule> Factory;
        }

        private readonly Dictionary<string, Entry> entries =
            new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly List<ShipModuleDescriptor> descriptors = new List<ShipModuleDescriptor>();
        private bool frozen;

        public int Count { get { return entries.Count; } }
        public bool IsReadOnly { get { return frozen; } }

        public void Register(string moduleId, AssemblyNodeType nodeType, Func<IShipModule> factory)
        {
            Register(moduleId, nodeType, factory, null);
        }

        public void Register(string moduleId, AssemblyNodeType nodeType, Func<IShipModule> factory,
            ModuleFittingProfile fittingProfile)
        {
            if (frozen) throw new InvalidOperationException("The module registry is frozen.");
            if (string.IsNullOrEmpty(moduleId)) throw new ArgumentException("Module ID is required.", nameof(moduleId));
            if (factory == null) throw new ArgumentNullException(nameof(factory));
            if (!Enum.IsDefined(typeof(AssemblyNodeType), nodeType) || nodeType == AssemblyNodeType.Root)
                throw new ArgumentOutOfRangeException(nameof(nodeType));
            if (entries.ContainsKey(moduleId))
                throw new InvalidOperationException("A module with ID '" + moduleId + "' is already registered.");

            IShipModule probe = factory();
            if (probe == null || probe.ModuleId != moduleId || probe.NodeType != nodeType)
                throw new InvalidOperationException("Module factory metadata does not match registered ID/type '" + moduleId + "'.");

            ShipModuleDescriptor descriptor = new ShipModuleDescriptor(moduleId, nodeType, fittingProfile);
            entries.Add(moduleId, new Entry { Descriptor = descriptor, Factory = factory });
            descriptors.Add(descriptor);
        }

        public bool TryCreate(string moduleId, out IShipModule module)
        {
            module = null;
            if (string.IsNullOrEmpty(moduleId)) return false;
            Entry entry;
            if (!entries.TryGetValue(moduleId, out entry)) return false;
            module = entry.Factory();
            if (module == null || module.ModuleId != moduleId || module.NodeType != entry.Descriptor.NodeType)
                throw new InvalidOperationException("Registered module factory became inconsistent for '" + moduleId + "'.");
            return true;
        }

        public IReadOnlyList<ShipModuleDescriptor> GetDescriptors()
        {
            return descriptors.AsReadOnly();
        }

        public IReadOnlyList<string> GetModuleIds(AssemblyNodeType nodeType)
        {
            List<string> result = new List<string>();
            for (int i = 0; i < descriptors.Count; i++)
                if (descriptors[i].NodeType == nodeType) result.Add(descriptors[i].ModuleId);
            return result.AsReadOnly();
        }

        public ShipModuleRegistry Freeze()
        {
            frozen = true;
            return this;
        }

        public static ShipModuleRegistry CreateBuiltIn()
        {
            ShipModuleRegistry registry = new ShipModuleRegistry();
            CoreArchitecture[] architectures = (CoreArchitecture[])Enum.GetValues(typeof(CoreArchitecture));
            for (int i = 0; i < architectures.Length; i++)
            {
                CoreArchitecture architecture = architectures[i];
                string moduleId = CoreChassisModule.GetModuleId(architecture);
                registry.Register(moduleId, AssemblyNodeType.CoreChassis,
                    () => new CoreChassisModule(architecture));
            }
            registry.Register(HullDetailsModule.DetailsModuleId, AssemblyNodeType.Details,
                () => new HullDetailsModule());

            IReadOnlyList<ParametricPartDefinition> freeformParts = ParametricPartCatalog.All;
            for (int i = 0; i < freeformParts.Count; i++)
            {
                ParametricPartDefinition definition = freeformParts[i];
                registry.Register(definition.ModuleId, AssemblyNodeType.Part,
                    () => new ParametricPartModule(definition));
            }

            NoseVariant[] noses = (NoseVariant[])Enum.GetValues(typeof(NoseVariant));
            for (int i = 0; i < noses.Length; i++)
            {
                NoseVariant v = noses[i];
                NoseAssembly probe = new NoseAssembly(v);
                registry.Register(probe.ModuleId, AssemblyNodeType.Nose, () => new NoseAssembly(v),
                    ModuleFittingProfile.ForModule(probe));
            }

            CockpitVariant[] cockpits = (CockpitVariant[])Enum.GetValues(typeof(CockpitVariant));
            for (int i = 0; i < cockpits.Length; i++)
            {
                CockpitVariant v = cockpits[i];
                CockpitAssembly probe = new CockpitAssembly(v);
                registry.Register(probe.ModuleId, AssemblyNodeType.Cockpit, () => new CockpitAssembly(v),
                    ModuleFittingProfile.ForModule(probe));
            }

            WingVariant[] wings = (WingVariant[])Enum.GetValues(typeof(WingVariant));
            for (int i = 0; i < wings.Length; i++)
            {
                WingVariant v = wings[i];
                WingSide left = WingSide.Left;
                WingSide right = WingSide.Right;
                WingAssembly leftProbe = new WingAssembly(v, left);
                WingAssembly rightProbe = new WingAssembly(v, right);
                registry.Register(leftProbe.ModuleId, AssemblyNodeType.LeftWing,
                    () => new WingAssembly(v, WingSide.Left, "left-wing"), ModuleFittingProfile.ForModule(leftProbe));
                registry.Register(rightProbe.ModuleId, AssemblyNodeType.RightWing,
                    () => new WingAssembly(v, WingSide.Right, "right-wing"), ModuleFittingProfile.ForModule(rightProbe));
            }

            EngineVariant[] engines = (EngineVariant[])Enum.GetValues(typeof(EngineVariant));
            for (int i = 0; i < engines.Length; i++)
            {
                EngineVariant v = engines[i];
                EngineAssembly probe = new EngineAssembly(v);
                registry.Register(probe.ModuleId, AssemblyNodeType.EngineBlock, () => new EngineAssembly(v),
                    ModuleFittingProfile.ForModule(probe));
            }

            SidePodVariant[] pods = (SidePodVariant[])Enum.GetValues(typeof(SidePodVariant));
            for (int i = 0; i < pods.Length; i++)
            {
                SidePodVariant v = pods[i];
                SidePodAssembly leftProbe = new SidePodAssembly(v, SidePodSide.Left);
                SidePodAssembly rightProbe = new SidePodAssembly(v, SidePodSide.Right);
                registry.Register(leftProbe.ModuleId, AssemblyNodeType.SidePod,
                    () => new SidePodAssembly(v, SidePodSide.Left), ModuleFittingProfile.ForModule(leftProbe));
                registry.Register(rightProbe.ModuleId, AssemblyNodeType.SidePod,
                    () => new SidePodAssembly(v, SidePodSide.Right), ModuleFittingProfile.ForModule(rightProbe));
            }

            TailVariant[] tails = (TailVariant[])Enum.GetValues(typeof(TailVariant));
            for (int i = 0; i < tails.Length; i++)
            {
                TailVariant v = tails[i];
                TailAssembly probe = new TailAssembly(v);
                registry.Register(probe.ModuleId, AssemblyNodeType.Tail, () => new TailAssembly(v),
                    ModuleFittingProfile.ForModule(probe));
            }

            OrdnanceVariant[] ordnance = (OrdnanceVariant[])Enum.GetValues(typeof(OrdnanceVariant));
            for (int i = 0; i < ordnance.Length; i++)
            {
                OrdnanceVariant v = ordnance[i];
                OrdnanceAssembly probe = new OrdnanceAssembly(v);
                registry.Register(probe.ModuleId, AssemblyNodeType.Ordnance, () => new OrdnanceAssembly(v),
                    ModuleFittingProfile.ForModule(probe));
            }

            return registry.Freeze();
        }
    }

    public sealed class ShipModuleDescriptor
    {
        public string ModuleId { get; private set; }
        public AssemblyNodeType NodeType { get; private set; }
        public ModuleFittingProfile FittingProfile { get; private set; }

        internal ShipModuleDescriptor(string moduleId, AssemblyNodeType nodeType, ModuleFittingProfile fittingProfile)
        {
            ModuleId = moduleId;
            NodeType = nodeType;
            FittingProfile = fittingProfile ?? ModuleFittingProfile.ForNodeType(nodeType);
        }
    }
}
