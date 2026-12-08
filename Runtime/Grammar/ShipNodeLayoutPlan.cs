using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>
    /// Stage 1: immutable macro geometry. It deliberately contains no ModuleId and does not
    /// query ShipModuleRegistry. The family recipe contributes only its macro geometry and
    /// structural flags; component variants are resolved later.
    /// </summary>
    public sealed class HullMacroForm
    {
        public ShipFamily Family { get; private set; }
        public string SchemeId { get; private set; }
        public CoreArchitecture Architecture { get; private set; }
        public ShipParameters Parameters { get; private set; }
        public HullFormEnvelope Envelope { get; private set; }
        public bool IncludesWings { get; private set; }
        public bool IncludesSidePods { get; private set; }
        public ShipDNA SourceDNA { get; private set; }
        public bool IsPreconstrained { get; private set; }

        private HullMacroForm(ShipDNA dna, ShipFamilyScheme scheme, ShipParameters parameters, bool isPreconstrained)
        {
            SourceDNA = dna;
            Family = scheme.Family;
            SchemeId = scheme.SchemeId;
            Architecture = scheme.CoreArchitecture;
            IncludesWings = scheme.IncludeWings;
            IncludesSidePods = scheme.IncludeSidePods;
            Parameters = parameters;
            IsPreconstrained = isPreconstrained;
            Envelope = new HullFormEnvelope(parameters, scheme.CoreArchitecture);
        }

        internal ShipParameters Constrain(ShipLayoutDrivers drivers)
        {
            // A resolved Blueprint already stores the Stage-2 result. Re-applying normalized
            // variation would compound wing dimensions each time Resolve() is called.
            return IsPreconstrained ? Parameters : ShipLayoutBudget.ConstrainParameters(Parameters,
                Family, Architecture, IncludesWings, IncludesSidePods, drivers.ToHandles());
        }

        public static HullMacroForm Create(ShipDNA dna, ShipFamilyScheme scheme, bool sourceAlreadyResolved = false)
        {
            if (dna == null) throw new ArgumentNullException(nameof(dna));
            if (scheme == null) throw new ArgumentNullException(nameof(scheme));
            ShipParameters macroParameters = sourceAlreadyResolved
                ? dna.Parameters
                : scheme.Geometry.Apply(dna.Parameters);
            return new HullMacroForm(dna, scheme, macroParameters, sourceAlreadyResolved);
        }
    }

    /// <summary>Stage 2 inputs. Values are normalized controls only; no seed is stored here.</summary>
    [Serializable]
    public struct ShipLayoutDrivers
    {
        [Range(0f, 1f)] public float WingRailT;
        [Range(0f, 1f)] public float CockpitRailT;
        [Range(0f, 1f)] public float SidePodRailT;
        [Range(0f, 1f)] public float WingSweepRatio;
        [Range(0f, 1f)] public float DihedralT;

        public float DihedralDegrees { get { return Mathf.Lerp(-12f, 12f, Mathf.Clamp01(DihedralT)); } }

        public ShipLayoutDrivers(float wingRailT, float cockpitRailT, float sidePodRailT,
            float wingSweepRatio, float dihedralT)
        {
            WingRailT = Mathf.Clamp01(wingRailT);
            CockpitRailT = Mathf.Clamp01(cockpitRailT);
            SidePodRailT = Mathf.Clamp01(sidePodRailT);
            WingSweepRatio = Mathf.Clamp01(wingSweepRatio);
            DihedralT = Mathf.Clamp01(dihedralT);
        }

        public static ShipLayoutDrivers FromHandles(ShipLayoutSeedHandles handles)
        {
            return new ShipLayoutDrivers(handles.WingRailT, handles.CockpitRailT,
                handles.SidePodRailT, handles.WingSweepRatio, handles.DihedralT);
        }

        public ShipLayoutSeedHandles ToHandles()
        {
            return new ShipLayoutSeedHandles
            {
                WingRailT = WingRailT,
                CockpitRailT = CockpitRailT,
                SidePodRailT = SidePodRailT,
                WingSweepRatio = WingSweepRatio,
                DihedralT = DihedralT
            };
        }
    }

    /// <summary>
    /// One oriented section of a reserved layout envelope. Sections remain in Core space after
    /// Stage 2, including when their owning wing is mounted through a SidePod socket.
    /// </summary>
    public struct LayoutReservedVolume
    {
        public Vector3 Center { get; private set; }
        public Vector3 HalfExtents { get; private set; }
        public Quaternion Rotation { get; private set; }

        public LayoutReservedVolume(Vector3 center, Vector3 halfExtents, Quaternion rotation)
        {
            Center = center;
            HalfExtents = new Vector3(Mathf.Max(.0005f, Mathf.Abs(halfExtents.x)),
                Mathf.Max(.0005f, Mathf.Abs(halfExtents.y)), Mathf.Max(.0005f, Mathf.Abs(halfExtents.z)));
            Rotation = rotation.normalized;
        }

        public static LayoutReservedVolume FromBounds(Bounds bounds)
        {
            return new LayoutReservedVolume(bounds.center, bounds.extents, Quaternion.identity);
        }

        public Bounds AxisAlignedBounds
        {
            get
            {
                Vector3 x = Rotation * Vector3.right;
                Vector3 y = Rotation * Vector3.up;
                Vector3 z = Rotation * Vector3.forward;
                Vector3 extents = new Vector3(
                    Mathf.Abs(x.x) * HalfExtents.x + Mathf.Abs(y.x) * HalfExtents.y + Mathf.Abs(z.x) * HalfExtents.z,
                    Mathf.Abs(x.y) * HalfExtents.x + Mathf.Abs(y.y) * HalfExtents.y + Mathf.Abs(z.y) * HalfExtents.z,
                    Mathf.Abs(x.z) * HalfExtents.x + Mathf.Abs(y.z) * HalfExtents.y + Mathf.Abs(z.z) * HalfExtents.z);
                return new Bounds(Center, extents * 2f);
            }
        }

        public LayoutReservedVolume Transform(Vector3 position, Quaternion rotation)
        {
            return new LayoutReservedVolume(position + rotation * Center, HalfExtents,
                rotation * Rotation);
        }

        public bool Intersects(LayoutReservedVolume other, float tolerance = 0.0005f)
        {
            Vector3[] a = { Rotation * Vector3.right, Rotation * Vector3.up, Rotation * Vector3.forward };
            Vector3[] b = { other.Rotation * Vector3.right, other.Rotation * Vector3.up, other.Rotation * Vector3.forward };
            float[] ea = { HalfExtents.x + tolerance, HalfExtents.y + tolerance, HalfExtents.z + tolerance };
            float[] eb = { other.HalfExtents.x + tolerance, other.HalfExtents.y + tolerance, other.HalfExtents.z + tolerance };
            Vector3 delta = other.Center - Center;
            if (Separated(delta, a[0], a, b, ea, eb) ||
                Separated(delta, a[1], a, b, ea, eb) ||
                Separated(delta, a[2], a, b, ea, eb) ||
                Separated(delta, b[0], a, b, ea, eb) ||
                Separated(delta, b[1], a, b, ea, eb) ||
                Separated(delta, b[2], a, b, ea, eb)) return false;
            for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
            {
                Vector3 axis = Vector3.Cross(a[i], b[j]);
                if (axis.sqrMagnitude > 1e-8f && Separated(delta, axis.normalized, a, b, ea, eb))
                    return false;
            }
            return true;
        }

        private static bool Separated(Vector3 delta, Vector3 axis, Vector3[] a, Vector3[] b,
            float[] ea, float[] eb)
        {
            float distance = Mathf.Abs(Vector3.Dot(delta, axis));
            float ra = ea[0] * Mathf.Abs(Vector3.Dot(a[0], axis)) +
                ea[1] * Mathf.Abs(Vector3.Dot(a[1], axis)) + ea[2] * Mathf.Abs(Vector3.Dot(a[2], axis));
            float rb = eb[0] * Mathf.Abs(Vector3.Dot(b[0], axis)) +
                eb[1] * Mathf.Abs(Vector3.Dot(b[1], axis)) + eb[2] * Mathf.Abs(Vector3.Dot(b[2], axis));
            return distance > ra + rb;
        }
    }

    /// <summary>Frozen geometry envelope assigned to one layout slot before module selection.</summary>
    public sealed class NodeVolumeBudget
    {
        private readonly ReadOnlyCollection<LayoutReservedVolume> reservedVolumes;
        public float MaxWidth { get; private set; }
        public float MaxHeight { get; private set; }
        public float MaxLength { get; private set; }
        public Vector2 AllowedSweepRange { get; private set; }
        public Vector2 AllowedDihedralRange { get; private set; }
        public int AllowedOrdnanceCount { get; private set; }
        public string ExpectedBulkhead { get; private set; }
        public Bounds ReservedVolume { get; private set; }
        public IReadOnlyList<LayoutReservedVolume> ReservedVolumes { get { return reservedVolumes; } }
        public bool HasReservedVolume { get; private set; }

        public NodeVolumeBudget(float maxWidth, float maxHeight, float maxLength,
            Vector2 sweepRange, Vector2 dihedralRange, int ordnanceCount,
            string expectedBulkhead, Bounds reservedVolume, bool hasReservedVolume = true)
            : this(maxWidth, maxHeight, maxLength, sweepRange, dihedralRange, ordnanceCount,
                expectedBulkhead, hasReservedVolume
                    ? new List<LayoutReservedVolume> { LayoutReservedVolume.FromBounds(reservedVolume) }
                    : new List<LayoutReservedVolume>(), reservedVolume)
        {
        }

        public NodeVolumeBudget(float maxWidth, float maxHeight, float maxLength,
            Vector2 sweepRange, Vector2 dihedralRange, int ordnanceCount,
            string expectedBulkhead, IList<LayoutReservedVolume> sourceVolumes, Bounds aggregateFallback)
        {
            MaxWidth = Mathf.Max(0f, maxWidth);
            MaxHeight = Mathf.Max(0f, maxHeight);
            MaxLength = Mathf.Max(0f, maxLength);
            AllowedSweepRange = new Vector2(Mathf.Min(sweepRange.x, sweepRange.y), Mathf.Max(sweepRange.x, sweepRange.y));
            AllowedDihedralRange = new Vector2(Mathf.Min(dihedralRange.x, dihedralRange.y), Mathf.Max(dihedralRange.x, dihedralRange.y));
            AllowedOrdnanceCount = Mathf.Clamp(ordnanceCount, 0, 2);
            ExpectedBulkhead = expectedBulkhead ?? string.Empty;
            List<LayoutReservedVolume> values = sourceVolumes == null
                ? new List<LayoutReservedVolume>() : new List<LayoutReservedVolume>(sourceVolumes);
            reservedVolumes = values.AsReadOnly();
            HasReservedVolume = values.Count > 0;
            if (values.Count > 0)
            {
                Bounds aggregate = values[0].AxisAlignedBounds;
                for (int i = 1; i < values.Count; i++) aggregate.Encapsulate(values[i].AxisAlignedBounds);
                ReservedVolume = aggregate;
            }
            else ReservedVolume = aggregateFallback;
        }

        public bool FitsMinimum(Vector3 minimumDimensions)
        {
            const float tolerance = 0.0001f;
            return minimumDimensions.x <= MaxWidth + tolerance &&
                minimumDimensions.y <= MaxHeight + tolerance &&
                minimumDimensions.z <= MaxLength + tolerance;
        }
    }

    /// <summary>One pre-component structural socket and immutable geometry budget.</summary>
    public sealed class LayoutNodeSlot
    {
        public string NodeId { get; private set; }
        public string ParentNodeId { get; private set; }
        public ShipBlueprintNodeRole Role { get; private set; }
        public string ParentSocketId { get; private set; }
        public SocketFrame SocketFrame { get; private set; }
        public NodeVolumeBudget Budget { get; private set; }
        public Bounds MountEmbedZone { get; private set; }

        public LayoutNodeSlot(string nodeId, string parentNodeId, ShipBlueprintNodeRole role,
            string parentSocketId, SocketFrame socketFrame, NodeVolumeBudget budget, Bounds mountEmbedZone)
        {
            if (string.IsNullOrEmpty(nodeId)) throw new ArgumentException("Layout node ID is required.", nameof(nodeId));
            NodeId = nodeId;
            ParentNodeId = parentNodeId ?? string.Empty;
            Role = role;
            ParentSocketId = parentSocketId ?? string.Empty;
            SocketFrame = socketFrame;
            Budget = budget ?? throw new ArgumentNullException(nameof(budget));
            MountEmbedZone = mountEmbedZone;
        }
    }

    /// <summary>Immutable result of stage 2. It is complete before any module factory is queried.</summary>
    public sealed class ShipNodeLayoutPlan
    {
        private readonly ReadOnlyCollection<LayoutNodeSlot> slots;
        private readonly ReadOnlyCollection<string> errors;
        public HullMacroForm MacroForm { get; private set; }
        public ShipLayoutDrivers Drivers { get; private set; }
        public ShipParameters EffectiveParameters { get; private set; }
        public IReadOnlyList<LayoutNodeSlot> Slots { get { return slots; } }
        public IReadOnlyList<string> Errors { get { return errors; } }
        public bool IsValid { get { return errors.Count == 0; } }

        internal ShipNodeLayoutPlan(HullMacroForm macroForm, ShipLayoutDrivers drivers,
            ShipParameters effectiveParameters, IList<LayoutNodeSlot> sourceSlots, IList<string> sourceErrors)
        {
            MacroForm = macroForm;
            Drivers = drivers;
            EffectiveParameters = effectiveParameters;
            slots = (sourceSlots == null ? new List<LayoutNodeSlot>() : new List<LayoutNodeSlot>(sourceSlots)).AsReadOnly();
            errors = (sourceErrors == null ? new List<string>() : new List<string>(sourceErrors)).AsReadOnly();
        }

        public LayoutNodeSlot FindSlot(string nodeId)
        {
            for (int i = 0; i < slots.Count; i++)
                if (string.Equals(slots[i].NodeId, nodeId, StringComparison.Ordinal)) return slots[i];
            return null;
        }

        public bool AreUnrelatedBudgetsDisjoint(out string diagnostic)
        {
            for (int i = 0; i < slots.Count; i++)
            for (int j = i + 1; j < slots.Count; j++)
            {
                LayoutNodeSlot a = slots[i];
                LayoutNodeSlot b = slots[j];
                if (IsAncestor(a.NodeId, b.ParentNodeId) || IsAncestor(b.NodeId, a.ParentNodeId)) continue;
                if (!a.Budget.HasReservedVolume || !b.Budget.HasReservedVolume) continue;
                for (int av = 0; av < a.Budget.ReservedVolumes.Count; av++)
                for (int bv = 0; bv < b.Budget.ReservedVolumes.Count; bv++)
                {
                    if (!a.Budget.ReservedVolumes[av].Intersects(b.Budget.ReservedVolumes[bv])) continue;
                    diagnostic = "Unrelated layout budgets overlap: " + a.NodeId + " <-> " + b.NodeId +
                        " (section " + av + "/" + bv + ").";
                    return false;
                }
            }
            diagnostic = string.Empty;
            return true;
        }

        private bool IsAncestor(string nodeId, string candidateParent)
        {
            string current = candidateParent;
            while (!string.IsNullOrEmpty(current))
            {
                if (string.Equals(current, nodeId, StringComparison.Ordinal)) return true;
                LayoutNodeSlot parent = FindSlot(current);
                current = parent == null ? string.Empty : parent.ParentNodeId;
            }
            return false;
        }
    }

    /// <summary>Pure stage-2 planner. It has no reference to ShipModuleRegistry or ModuleId.</summary>
    public static class ShipNodeLayoutPlanner
    {
        private const float MinDihedral = -12f;
        private const float MaxDihedral = 12f;

        public static ShipNodeLayoutPlan Build(HullMacroForm macroForm, ShipLayoutDrivers drivers)
        {
            if (macroForm == null) throw new ArgumentNullException(nameof(macroForm));
            ShipParameters p = macroForm.Constrain(drivers);
            HullFormEnvelope envelope = new HullFormEnvelope(p, macroForm.Architecture);
            List<LayoutNodeSlot> slots = new List<LayoutNodeSlot>();
            List<string> errors = new List<string>();
            float halfL = p.HullLength * .5f;
            float halfW = p.HullWidth * .5f;
            float halfH = p.HullHeight * .5f;
            float flange = Mathf.Max(2f * p.ArmorThickness, .08f);
            float gap = Mathf.Max(.05f, .015f * p.HullLength);
            float embed = Mathf.Clamp(Mathf.Max(.025f, .35f * p.ArmorThickness), .025f, .04f);
            Vector2 sweepRange = ShipLayoutBudget.CalculateAnalyticWingSweepRange(p,
                macroForm.Architecture, macroForm.IncludesSidePods,
                macroForm.IncludesSidePods ? ShipLayoutBudget.GetSidePodRootStation(p, drivers.SidePodRailT) : 0f,
                ShipLayoutBudget.GetWingRootStation(p, macroForm.Architecture, macroForm.IncludesSidePods,
                    macroForm.IncludesSidePods ? ShipLayoutBudget.GetSidePodRootStation(p, drivers.SidePodRailT) : 0f,
                    drivers.WingRailT));
            Vector2 dihedralRange = new Vector2(MinDihedral, MaxDihedral);

            // Root Core is a structural slot too. Its volume encloses the complete hull and is
            // an ancestor of every attachment slot, so it is deliberately excluded from
            // sibling-disjoint comparisons while still participating in Stage-3 fitting.
            Bounds coreVolume = new Bounds(Vector3.zero,
                new Vector3(p.HullWidth * 1.35f, p.HullHeight * 1.55f, p.HullLength));
            Add(slots, "core", "ship", ShipBlueprintNodeRole.CoreChassis, "core-root",
                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up),
                new NodeVolumeBudget(coreVolume.size.x, coreVolume.size.y, coreVolume.size.z,
                    new Vector2(0f, 0f), dihedralRange, 0, string.Empty, coreVolume));

            if (macroForm.Family != ShipFamily.Orbital)
            {
                float noseLength = Mathf.Max(.80f, p.HullLength * .78f);
                // NoseAssembly's mount frame is at the front flange and its local -Z
                // geometry points outward after attachment. Reserve the external nose envelope.
                Bounds noseVolume = new Bounds(new Vector3(0f, 0f, halfL + noseLength * .5f),
                    new Vector3(p.HullWidth * .92f, p.HullHeight * .92f, noseLength));
                Add(slots, "nose", "core", ShipBlueprintNodeRole.Nose, "front-bulkhead",
                    SocketFrame.FromForward(new Vector3(0f, 0f, halfL), Vector3.forward, Vector3.up),
                    new NodeVolumeBudget(p.HullWidth * .92f, p.HullHeight * .92f, noseLength,
                        new Vector2(0f, 0f), dihedralRange, 0, "FrontBulkhead", noseVolume),
                    CreateFlangeEmbedZone(p, true));

                float cockpitHalfW = p.HullWidth * .295f;
                float cockpitLength = ShipLayoutBudget.GetCockpitLength(p);
                Vector3 cockpitDeck = ShipLayoutBudget.GetCockpitDeckSocket(p, macroForm.Architecture,
                    drivers.CockpitRailT, cockpitHalfW);
                float cockpitHeight = Mathf.Max(.20f, p.HullHeight * .50f);
                Bounds cockpitVolume = new Bounds(new Vector3(0f, cockpitDeck.y + cockpitHeight * .5f,
                    cockpitDeck.z), new Vector3(cockpitHalfW * 2f, cockpitHeight, cockpitLength));
                float cockpitCentreDeckY = envelope.GetDeckY(cockpitDeck.z, 0f);
                float cockpitAllowedMinY = cockpitDeck.y - .02f;
                float cockpitAllowedMaxY = Mathf.Max(cockpitAllowedMinY, cockpitCentreDeckY + .02f);
                Bounds cockpitMountZone = new Bounds(
                    new Vector3(0f, (cockpitAllowedMinY + cockpitAllowedMaxY) * .5f, cockpitDeck.z),
                    new Vector3(cockpitHalfW * 2f + .04f,
                        Mathf.Max(.001f, cockpitAllowedMaxY - cockpitAllowedMinY), cockpitLength + .04f));
                Add(slots, "cockpit", "core", ShipBlueprintNodeRole.Cockpit, "cockpit-deck",
                    SocketFrame.FromForward(cockpitDeck, Vector3.up, Vector3.forward),
                    new NodeVolumeBudget(cockpitHalfW * 2f, cockpitHeight, cockpitLength,
                        new Vector2(0f, 0f), dihedralRange, 0, string.Empty, cockpitVolume),
                    cockpitMountZone);

                float podZ = macroForm.IncludesSidePods
                    ? ShipLayoutBudget.GetSidePodRootStation(p, drivers.SidePodRailT)
                    : 0f;
                float podWidth = ShipLayoutBudget.GetMaximumSidePodHalfWidth(p) * 2f;
                float podHeight = ShipLayoutBudget.GetMaximumSidePodHalfHeight(p) * 2f;
                float podLength = ShipLayoutBudget.GetMaximumSidePodLength(p);
                float podHalf = podWidth * .5f;
                float minPodWall = 0f, maxPodWall = 0f;
                bool hasPodWall = true;
                if (macroForm.IncludesSidePods)
                    hasPodWall = ShipLayoutBudget.TryGetSideWallRange(p, macroForm.Architecture,
                        podZ, podZ + podLength, -podHeight * .5f, podHeight * .5f,
                        out minPodWall, out maxPodWall);
                if (!hasPodWall)
                {
                    errors.Add("Stage2: SidePod mount footprint is outside the HullFormEnvelope.");
                    // Fail closed. A failed wall sample must never be converted into a synthetic
                    // socket width; the plan reports the missing physical parent and adds no pod.
                    minPodWall = maxPodWall = 0f;
                }
                float wingY = macroForm.Architecture == CoreArchitecture.VerticalBWing ? p.HullHeight * .18f : 0f;
                bool shoulder = macroForm.IncludesSidePods && macroForm.IncludesWings &&
                    ShipLayoutBudget.GetSidePodWingLayoutMode(macroForm.Architecture, true) == SidePodWingLayoutMode.ShoulderPod;
                float requestedWingZ = ShipLayoutBudget.GetWingRootStation(p, macroForm.Architecture,
                    macroForm.IncludesSidePods, podZ, drivers.WingRailT);
                float wingZ = requestedWingZ;
                float wingRootHalfH = Mathf.Max(.025f, Mathf.Min(p.ArmorThickness, p.HullHeight * .05f));
                float minWingWall = 0f, maxWingWall = 0f;
                bool hasWingWall = true;
                if (macroForm.IncludesWings && shoulder)
                {
                    // The root is mounted on SidePod's outboard socket, not the Core sidewall.
                    // A verified SidePod-to-Core seat is the physical prerequisite; Stage 2 later
                    // transforms the full Wing envelope through that exact parent SocketFrame.
                    hasWingWall = hasPodWall;
                }
                else if (macroForm.IncludesWings)
                {
                    hasWingWall = TryResolveWingRootFootprint(p, macroForm.Architecture,
                        macroForm.IncludesSidePods, podZ, requestedWingZ, wingY,
                        out wingZ, out wingRootHalfH, out minWingWall, out maxWingWall);
                }
                if (!macroForm.IncludesWings)
                {
                    wingZ = requestedWingZ;
                    wingRootHalfH = Mathf.Max(.025f, p.ArmorThickness);
                    minWingWall = maxWingWall = 0f;
                }
                if (!hasWingWall)
                {
                    errors.Add(shoulder
                        ? "Stage2: shoulder Wing has no verified SidePod outer mount surface."
                        : "Stage2: Wing root footprint is outside the HullFormEnvelope after searching the valid Core rail.");
                    // Fail closed: retain finite diagnostic coordinates but do not fabricate a wall
                    // position or create a placeholder volume which can overlap unrelated slots.
                    wingZ = requestedWingZ;
                    wingRootHalfH = Mathf.Max(.025f, Mathf.Min(p.ArmorThickness, p.HullHeight * .05f));
                    minWingWall = 0f;
                    maxWingWall = 0f;
                }
                if (macroForm.IncludesSidePods && hasPodWall)
                {
                    for (int side = 0; side < 2; side++)
                    {
                        bool right = side == 0;
                        float sign = right ? 1f : -1f;
                        Vector3 sideSeat = new Vector3(sign * (minPodWall + podHalf - embed), 0f, podZ);
                        Bounds podVolume = new Bounds(new Vector3(sign * (minPodWall + podHalf - embed), 0f,
                            podZ + podLength * .5f), new Vector3(podWidth, podHeight, podLength));
                        float sidePodEmbed = Mathf.Clamp(Mathf.Max(.025f, p.ArmorThickness * .35f), .025f, .04f);
                        float seamMinX = minPodWall - sidePodEmbed - .01f;
                        float seamMaxX = maxPodWall + p.ArmorThickness * .40f;
                        float seamWidth = Mathf.Max(.07f, seamMaxX - seamMinX + .015f);
                        float seamHalfHeight = podHeight * .5f + .01f;
                        Bounds podMountZone = new Bounds(
                            new Vector3(sign * ((seamMinX + seamMaxX) * .5f), 0f, podZ + podLength * .5f),
                            new Vector3(seamWidth, seamHalfHeight * 2.2f, podLength + .05f));
                        Add(slots, right ? "right-side-pod" : "left-side-pod", "core",
                            ShipBlueprintNodeRole.SidePod, right ? "right-side-intake" : "left-side-intake",
                            SocketFrame.FromForward(sideSeat, right ? Vector3.right : Vector3.left, Vector3.up),
                            new NodeVolumeBudget(podWidth, podHeight, podLength,
                                new Vector2(0f, 0f), dihedralRange, 0, string.Empty, podVolume),
                            podMountZone);
                    }
                }

                if (macroForm.IncludesWings && hasWingWall && (!shoulder || hasPodWall))
                {
                    int ordnanceCount = ShipLayoutBudget.GetAllowedOrdnanceCount(p.WingSpan);
                    float sweepRun = Mathf.Max(Mathf.Abs(sweepRange.x), Mathf.Abs(sweepRange.y)) * p.WingSpan * .82f;
                    float wingLength = p.WingRootChord + sweepRun * 2f;
                    for (int side = 0; side < 2; side++)
                    {
                        bool right = side == 0;
                        float sign = right ? 1f : -1f;
                        Vector3 socket = shoulder
                            ? new Vector3(0f, 0f, podWidth * .5f - embed)
                            : new Vector3(sign * (minWingWall - embed), wingY, wingZ);
                        string wingParent = shoulder ? (right ? "right-side-pod" : "left-side-pod") : "core";
                        string parentSocket = shoulder ? "outer-wing-mount" : (right ? "right-wing-mount" : "left-wing-mount");
                        float halfSpan = p.WingSpan;
                        Vector3 wingOut = shoulder
                            ? Vector3.back
                            : Quaternion.AngleAxis(right ? drivers.DihedralDegrees : -drivers.DihedralDegrees,
                                Vector3.forward) * (right ? Vector3.right : Vector3.left);
                        SocketFrame wingSocketFrame = SocketFrame.FromForward(socket, wingOut, Vector3.up);
                        AssemblyTransform wingRootInParent = SocketFrame.CalculateAttachment(wingSocketFrame,
                            SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
                        AssemblyTransform podRootInCore = AssemblyTransform.Identity;
                        if (shoulder)
                        {
                            LayoutNodeSlot podSlot = FindSlot(slots, right ? "right-side-pod" : "left-side-pod");
                            if (podSlot != null)
                                podRootInCore = SocketFrame.CalculateAttachment(podSlot.SocketFrame,
                                    SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
                        }
                        AssemblyTransform wingRootInCore = shoulder
                            ? Compose(podRootInCore, wingRootInParent) : wingRootInParent;
                        List<LayoutReservedVolume> wingVolumes = BuildFullSweptWingVolumes(p, right,
                            shoulder, socket, sweepRange, dihedralRange, podRootInCore);
                        Bounds wingVolume = AggregateReservedBounds(wingVolumes);
                        Bounds wingMountZone;
                        if (shoulder)
                        {
                            // Parent-local seam contract on the outer SidePod socket.
                            wingMountZone = new Bounds(socket, new Vector3(
                                Mathf.Max(.35f, p.WingRootChord * 1.45f),
                                Mathf.Max(.16f, podHeight * .85f), embed + .05f));
                        }
                        else
                        {
                            float wingAllowedY = halfH *
                                (macroForm.Architecture == CoreArchitecture.VerticalBWing ? 1.75f : 1.15f) +
                                p.ArmorThickness + .05f;
                            float maximumWingSweepRun = Mathf.Max(Mathf.Abs(sweepRange.x), Mathf.Abs(sweepRange.y)) *
                                p.WingSpan * .82f;
                            float wingRootChordZone = p.WingRootChord * 1.42f + maximumWingSweepRun * 2f;
                            float swingMargin = (wingRootHalfH + .03f) *
                                Mathf.Sin(Mathf.Abs(drivers.DihedralDegrees) * Mathf.Deg2Rad);
                            float minX = minWingWall - embed - swingMargin;
                            float maxX = Mathf.Max(minX + .04f, maxWingWall + .02f);
                            Vector3 centre = new Vector3((minX + maxX) * .5f, wingY,
                                wingZ - p.WingRootChord * .5f);
                            if (!right) centre.x = -centre.x;
                            wingMountZone = new Bounds(centre,
                                new Vector3(maxX - minX, wingAllowedY * 2f, wingRootChordZone));
                        }
                        Add(slots, right ? "right-wing" : "left-wing", wingParent,
                            right ? ShipBlueprintNodeRole.RightWing : ShipBlueprintNodeRole.LeftWing,
                            parentSocket, wingSocketFrame,
                            new NodeVolumeBudget(halfSpan, wingRootHalfH * 2f, wingLength,
                                sweepRange, dihedralRange, ordnanceCount, "WingRoot", wingVolumes, wingVolume),
                            wingMountZone);

                        WingProfile canonicalProfile = WingProfile.Create(WingVariant.SweptDeltaFighter, p);
                        int hardpointCount = WingHardpointLayout.GetCount(halfSpan);
                        for (int weapon = 0; weapon < 2; weapon++)
                        {
                            bool allowed = weapon < hardpointCount;
                            float localU = allowed ? WingHardpointLayout.GetSpan(canonicalProfile, weapon) :
                                (weapon == 0 ? Mathf.Max(.32f * halfSpan, .45f) : .84f * halfSpan);
                            WingProfileStation station = canonicalProfile.Sample(localU);
                            float chord = station.LeadingEdge + station.Chord * WingHardpointLayout.GetChordFraction(weapon);
                            float pylonDepth = Mathf.Clamp(p.ArmorThickness * 1.1f, .04f, .12f);
                            float sideSign = right ? -1f : 1f;
                            float pylonTopY = station.CenterY - station.HalfThickness * .22f - pylonDepth * .72f;
                            Vector3 weaponLocalPosition = new Vector3(sideSign * chord,
                                pylonTopY - pylonDepth, -localU);
                            Vector3 payloadUpHint = right ? Vector3.right : Vector3.left;
                            SocketFrame weaponFrameLocal = SocketFrame.FromForward(weaponLocalPosition,
                                Vector3.down, payloadUpHint);
                            AssemblyTransform payloadRootLocal = SocketFrame.CalculateAttachment(weaponFrameLocal,
                                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
                            AssemblyTransform payloadRootCore = Compose(wingRootInCore, payloadRootLocal);
                            float payloadWidth = Mathf.Max(p.HullWidth * .20f, p.ArmorThickness * 4.5f);
                            float payloadDepth = Mathf.Max(p.ArmorThickness * 4.2f, p.HullHeight * .18f);
                            float payloadLength = Mathf.Min(Mathf.Max(p.HullLength * .20f, .85f),
                                1.35f * station.Chord);
                            bool payloadAllowed = weapon < ordnanceCount;
                            List<LayoutReservedVolume> payloadVolumes = payloadAllowed
                                ? BuildFullOrdnanceReservedVolumes(p, right, weapon, sweepRange,
                                    dihedralRange, socket, shoulder, podRootInCore,
                                    payloadWidth, payloadDepth)
                                : new List<LayoutReservedVolume>();
                            Bounds payloadAggregate = AggregateReservedBounds(payloadVolumes);
                            Add(slots, (right ? "right-wing" : "left-wing") +
                                (weapon == 0 ? ".weapon-inner" : ".weapon-outer"),
                                right ? "right-wing" : "left-wing", ShipBlueprintNodeRole.Ordnance,
                                weapon == 0 ? "weapon-inner" : "weapon-outer", weaponFrameLocal,
                                new NodeVolumeBudget(payloadWidth * 1.10f, payloadDepth * 1.35f,
                                    payloadLength * 1.12f,
                                    new Vector2(0f, 0f), dihedralRange,
                                    payloadAllowed ? 1 : 0, "WeaponRoot", payloadVolumes, payloadAggregate));
                        }
                    }
                }

                float engineLength = Mathf.Max(.65f, p.HullLength * .30f * p.EngineScale);
                // EngineAssembly is mounted on the aft bulkhead and extends aft (-Z),
                // outside the core hull. Its reservation must not consume the TailZone.
                Bounds engineVolume = new Bounds(new Vector3(0f, 0f, -halfL - engineLength * .5f),
                    new Vector3(p.HullWidth * .74f, p.HullHeight * .76f, engineLength));
                Add(slots, "engines", "core", ShipBlueprintNodeRole.EngineBlock, "rear-bulkhead",
                    SocketFrame.FromForward(new Vector3(0f, 0f, -halfL), Vector3.back, Vector3.up),
                    new NodeVolumeBudget(engineVolume.size.x, engineVolume.size.y, engineLength,
                        new Vector2(0f, 0f), dihedralRange, 0, "RearBulkhead", engineVolume),
                    CreateFlangeEmbedZone(p, false));

                // Details are a surface-attachment aggregator, not one solid volume. The
                // actual child CAD parts receive their own SurfaceAttachmentSpec contracts.
                Add(slots, "details", "core", ShipBlueprintNodeRole.Details, "hull-details-mount",
                    SocketFrame.FromForward(Vector3.zero, Vector3.up, Vector3.forward),
                    new NodeVolumeBudget(p.HullWidth, p.HullHeight, p.HullLength,
                        new Vector2(0f, 0f), dihedralRange, 0, string.Empty, new Bounds(), false));

                ShipTailZone tail = ShipLayoutBudget.GetTailZone(p);
                float tailHeight = Mathf.Max(.20f, p.HullHeight * .52f);
                Bounds tailVolume = new Bounds(new Vector3(0f, 0f, tail.AftZ + tail.Chord * .5f),
                    new Vector3(p.HullWidth * .78f, tailHeight, tail.Chord));
                Add(slots, "tail", "core", ShipBlueprintNodeRole.Tail, "tail-mount",
                    SocketFrame.FromForward(new Vector3(0f, 0f, tail.RootZ), Vector3.back, Vector3.up),
                    new NodeVolumeBudget(tailVolume.size.x, tailVolume.size.y, tailVolume.size.z,
                        new Vector2(0f, 0f), dihedralRange, 0, string.Empty, tailVolume),
                    new Bounds(new Vector3(0f, 0f, tail.AftZ + tail.Chord * .5f),
                        new Vector3(p.HullWidth, p.HullHeight * 1.10f, tail.Chord + .04f)));
            }
            ShipNodeLayoutPlan plan = new ShipNodeLayoutPlan(macroForm, drivers, p, slots, errors);
            string overlapDiagnostic;
            if (!plan.AreUnrelatedBudgetsDisjoint(out overlapDiagnostic))
            {
                errors.Add("Stage2 invariant failed: " + overlapDiagnostic);
                plan = new ShipNodeLayoutPlan(macroForm, drivers, p, slots, errors);
            }
            return plan;
        }

        private static LayoutNodeSlot FindSlot(IList<LayoutNodeSlot> slots, string id)
        {
            if (slots == null) return null;
            for (int i = 0; i < slots.Count; i++)
                if (string.Equals(slots[i].NodeId, id, StringComparison.Ordinal)) return slots[i];
            return null;
        }

        private static AssemblyTransform Compose(AssemblyTransform parent, AssemblyTransform child)
        {
            return new AssemblyTransform(parent.Position + parent.Rotation * Vector3.Scale(parent.Scale, child.Position),
                parent.Rotation * child.Rotation,
                Vector3.Scale(parent.Scale, child.Scale));
        }

        private static Bounds AggregateReservedBounds(IList<LayoutReservedVolume> volumes)
        {
            if (volumes == null || volumes.Count == 0) return new Bounds(Vector3.zero, Vector3.zero);
            Bounds bounds = volumes[0].AxisAlignedBounds;
            for (int i = 1; i < volumes.Count; i++) bounds.Encapsulate(volumes[i].AxisAlignedBounds);
            return bounds;
        }

        private static bool TryResolveWingRootFootprint(ShipParameters p, CoreArchitecture architecture,
            bool includeSidePods, float sidePodRoot, float requestedWingZ, float wingY,
            out float resolvedWingZ, out float resolvedHalfHeight, out float minWall, out float maxWall)
        {
            float rootChord = Mathf.Max(.35f, p.WingRootChord);
            float halfL = p.HullLength * .5f;
            float gap = Mathf.Max(.05f, .015f * p.HullLength);
            float flange = Mathf.Max(2f * p.ArmorThickness, .08f);
            float sweepRun = Mathf.Abs(p.WingSweep) * p.WingSpan * .82f;
            float minRail = -halfL + .08f + rootChord * .5f + sweepRun;
            bool tandem = includeSidePods && ShipLayoutBudget.GetSidePodWingLayoutMode(architecture, true) ==
                SidePodWingLayoutMode.TandemByZ;
            float maxRail = tandem ? sidePodRoot - gap - .035f * rootChord - sweepRun :
                halfL - flange - gap - rootChord * .5f - sweepRun;
            if (maxRail < minRail)
            {
                // The fitted parameter pass should normally remove this case. If a legacy or
                // manually-authored DNA arrives here, retry only the unswept physical rail;
                // the side-wall query below remains mandatory and can still reject the seat.
                minRail = -halfL + .08f + rootChord * .5f;
                maxRail = tandem
                    ? Mathf.Min(halfL - flange - gap - rootChord * .5f,
                        sidePodRoot - gap - .035f * rootChord - rootChord * .5f)
                    : halfL - flange - gap - rootChord * .5f;
            }
            float proposed = Mathf.Max(.045f, Mathf.Max(p.ArmorThickness * 1.25f,
                rootChord * .055f) * 1.72f * 1.28f);
            if (maxRail < minRail)
            {
                resolvedWingZ = (minRail + maxRail) * .5f;
                resolvedHalfHeight = proposed;
                minWall = maxWall = 0f;
                return false;
            }

            HullFormEnvelope envelope = new HullFormEnvelope(p, architecture);
            float first = Mathf.Clamp(requestedWingZ, minRail, maxRail);
            float step = Mathf.Max(.025f, p.HullLength / 120f);
            for (int candidate = 0; candidate <= 120; candidate++)
            {
                float offset = candidate * step;
                float[] candidates = { first - offset, first + offset };
                for (int candidateIndex = 0; candidateIndex < candidates.Length; candidateIndex++)
                {
                    float z = candidates[candidateIndex];
                    if (z < minRail - .0001f || z > maxRail + .0001f) continue;
                    float rootZ = z - rootChord * .5f;
                    float zMax = rootZ + rootChord * .65f;
                    for (int shrink = 0; shrink < 8; shrink++)
                    {
                        float h = Mathf.Max(.025f, proposed * (1f - shrink * .12f));
                        if (ShipLayoutBudget.TryGetSideWallRange(p, architecture, rootZ, zMax,
                            wingY - h, wingY + h, out minWall, out maxWall, 11, 5) &&
                            minWall > .025f && !float.IsInfinity(minWall) &&
                            !float.IsInfinity(maxWall) && !float.IsNaN(minWall) && !float.IsNaN(maxWall))
                        {
                            resolvedWingZ = z;
                            resolvedHalfHeight = h;
                            return true;
                        }
                    }
                }
                if (first - offset < minRail - .0001f && first + offset > maxRail + .0001f) break;
            }
            resolvedWingZ = first;
            resolvedHalfHeight = proposed;
            minWall = maxWall = 0f;
            return false;
        }

        private static List<LayoutReservedVolume> BuildFullSweptWingVolumes(ShipParameters source,
            bool right, bool shoulder, Vector3 socket, Vector2 sweepRange,
            Vector2 dihedralRange, AssemblyTransform podRootInCore)
        {
            // Merge same span sections across all authored wing variants and both ends of the
            // allowed sweep/dihedral ranges. Stage 2 needs a deterministic envelope, not a Seed
            // or registry query; merged bands retain the full planform without one giant AABB.
            float[] breaks = { 0f, .12f, .20f, .38f, .46f, .66f, .72f, .82f, 1f };
            WingVariant[] variants = (WingVariant[])Enum.GetValues(typeof(WingVariant));
            float[] sweeps = { sweepRange.x, sweepRange.y };
            float[] dihedrals = { dihedralRange.x, Mathf.Clamp(0f, dihedralRange.x, dihedralRange.y), dihedralRange.y };
            float sideSign = right ? -1f : 1f;
            float innerWidth = WingHardpointLayout.NominalInnerWidth;
            float outerWidth = WingHardpointLayout.NominalOuterWidth;
            List<LayoutReservedVolume> result = new List<LayoutReservedVolume>();

            for (int di = 0; di < dihedrals.Length; di++)
            {
                Vector3 endpointOut = shoulder ? Vector3.back :
                    Quaternion.AngleAxis(right ? dihedrals[di] : -dihedrals[di], Vector3.forward) *
                        (right ? Vector3.right : Vector3.left);
                SocketFrame endpointFrame = SocketFrame.FromForward(socket, endpointOut, Vector3.up);
                AssemblyTransform rootInParent = SocketFrame.CalculateAttachment(endpointFrame,
                    SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
                AssemblyTransform rootInCore = shoulder
                    ? Compose(podRootInCore, rootInParent) : rootInParent;
                Dictionary<string, Bounds> merged = new Dictionary<string, Bounds>(StringComparer.Ordinal);

                for (int variantIndex = 0; variantIndex < variants.Length; variantIndex++)
                for (int si = 0; si < sweeps.Length; si++)
                {
                    ShipParameterValues values = source.Values;
                    values.wingSweep = sweeps[si];
                    values.wingDihedral = Mathf.Tan(dihedrals[di] * Mathf.Deg2Rad);
                    WingProfile profile = WingProfile.Create(variants[variantIndex], new ShipParameters(values));
                    for (int band = 0; band < breaks.Length - 1; band++)
                    {
                        float u0 = breaks[band] * profile.Span;
                        float u1 = breaks[band + 1] * profile.Span;
                        WingProfileStation a = profile.Sample(u0);
                        WingProfileStation b = profile.Sample(u1);
                        float minChord = Mathf.Min(a.LeadingEdge, b.LeadingEdge);
                        float maxChord = Mathf.Max(a.LeadingEdge + a.Chord, b.LeadingEdge + b.Chord);
                        float minY = Mathf.Min(a.CenterY - a.HalfThickness, b.CenterY - b.HalfThickness) - .02f;
                        float maxY = Mathf.Max(a.CenterY + a.HalfThickness, b.CenterY + b.HalfThickness) +
                            profile.PanelLift + Mathf.Clamp(source.ArmorThickness * .22f, .006f, .018f) + .025f;
                        if (variants[variantIndex] == WingVariant.HeavyBoxThrusterWing &&
                            (u0 + u1) * .5f >= profile.Span * .66f)
                        {
                            float tipHalf = Mathf.Max(source.ArmorThickness * 1.10f,
                                Mathf.Max(a.HalfThickness, b.HalfThickness) * 1.12f);
                            minY = Mathf.Min(minY, Mathf.Min(a.CenterY, b.CenterY) - tipHalf - .025f);
                            maxY = Mathf.Max(maxY, Mathf.Max(a.CenterY, b.CenterY) + tipHalf + .025f);
                        }
                        AddMergedBounds(merged, "primary." + band, CreateWingLocalBounds(sideSign,
                            minChord, maxChord, minY, maxY, -u1, -u0));
                    }

                    int hardpoints = WingHardpointLayout.GetCount(profile.Span, innerWidth, outerWidth);
                    float pylonDepth = Mathf.Clamp(source.ArmorThickness * 1.1f, .04f, .12f);
                    for (int hp = 0; hp < hardpoints; hp++)
                    {
                        float u = WingHardpointLayout.GetSpan(profile, hp, innerWidth, outerWidth);
                        WingProfileStation st = profile.Sample(u);
                        float chord = st.LeadingEdge + st.Chord * WingHardpointLayout.GetChordFraction(hp);
                        float lowerY = st.CenterY - st.HalfThickness * .22f - pylonDepth * .72f;
                        Bounds pylon = new Bounds(new Vector3(sideSign * chord,
                            lowerY - pylonDepth * .5f, -u),
                            new Vector3(Mathf.Max(.15f, profile.RootChord * .105f),
                                pylonDepth, Mathf.Max(.075f, profile.Span * .044f)));
                        AddMergedBounds(merged, "pylon." + hp, pylon);
                    }

                    if (variants[variantIndex] == WingVariant.TwinXWing)
                    {
                        for (int vertical = -1; vertical <= 1; vertical += 2)
                        for (int segment = 0; segment < 2; segment++)
                        {
                            float t0 = segment == 0 ? 0f : .42f;
                            float t1 = segment == 0 ? .42f : 1f;
                            WingProfileStation a = GetAuxiliaryStation(profile, t0, vertical);
                            WingProfileStation b = GetAuxiliaryStation(profile, t1, vertical);
                            float minChord = Mathf.Min(a.LeadingEdge, b.LeadingEdge);
                            float maxChord = Mathf.Max(a.LeadingEdge + a.Chord, b.LeadingEdge + b.Chord);
                            float minY = Mathf.Min(a.CenterY - a.HalfThickness, b.CenterY - b.HalfThickness) - .006f;
                            float maxY = Mathf.Max(a.CenterY + a.HalfThickness, b.CenterY + b.HalfThickness) + .006f;
                            AddMergedBounds(merged, "twinx." + vertical + "." + segment,
                                CreateWingLocalBounds(sideSign, minChord, maxChord, minY, maxY,
                                    -b.Span, -a.Span));
                        }
                    }
                }

                foreach (KeyValuePair<string, Bounds> pair in merged)
                    result.Add(LayoutReservedVolume.FromBounds(pair.Value).Transform(
                        rootInCore.Position, rootInCore.Rotation));
            }
            return result;
        }

        private static List<LayoutReservedVolume> BuildFullOrdnanceReservedVolumes(ShipParameters source,
            bool right, int hardpointIndex, Vector2 sweepRange, Vector2 dihedralRange,
            Vector3 socket, bool shoulder, AssemblyTransform podRootInCore,
            float payloadWidth, float payloadDepth)
        {
            List<LayoutReservedVolume> result = new List<LayoutReservedVolume>();
            WingVariant[] variants = (WingVariant[])Enum.GetValues(typeof(WingVariant));
            float[] sweeps = { sweepRange.x, sweepRange.y };
            float[] dihedrals = { dihedralRange.x, Mathf.Clamp(0f, dihedralRange.x, dihedralRange.y), dihedralRange.y };
            float sideSign = right ? -1f : 1f;
            float payloadLengthLimit = Mathf.Max(source.HullLength * .20f, .85f);
            float pylonDepth = Mathf.Clamp(source.ArmorThickness * 1.1f, .04f, .12f);
            for (int di = 0; di < dihedrals.Length; di++)
            {
                Vector3 endpointOut = shoulder ? Vector3.back :
                    Quaternion.AngleAxis(right ? dihedrals[di] : -dihedrals[di], Vector3.forward) *
                        (right ? Vector3.right : Vector3.left);
                SocketFrame endpointFrame = SocketFrame.FromForward(socket, endpointOut, Vector3.up);
                AssemblyTransform rootInParent = SocketFrame.CalculateAttachment(endpointFrame,
                    SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
                AssemblyTransform rootInCore = shoulder ? Compose(podRootInCore, rootInParent) : rootInParent;
                for (int variantIndex = 0; variantIndex < variants.Length; variantIndex++)
                for (int si = 0; si < sweeps.Length; si++)
                {
                    ShipParameterValues values = source.Values;
                    values.wingSweep = sweeps[si];
                    values.wingDihedral = Mathf.Tan(dihedrals[di] * Mathf.Deg2Rad);
                    WingProfile profile = WingProfile.Create(variants[variantIndex], new ShipParameters(values));
                    if (hardpointIndex >= WingHardpointLayout.GetCount(profile.Span)) continue;
                    float u = WingHardpointLayout.GetSpan(profile, hardpointIndex);
                    WingProfileStation station = profile.Sample(u);
                    float chord = station.LeadingEdge + station.Chord * WingHardpointLayout.GetChordFraction(hardpointIndex);
                    float lowerY = station.CenterY - station.HalfThickness * .22f - pylonDepth * .72f;
                    Vector3 weaponPosition = new Vector3(sideSign * chord, lowerY - pylonDepth, -u);
                    Vector3 payloadUpHint = right ? Vector3.right : Vector3.left;
                    SocketFrame weaponFrame = SocketFrame.FromForward(weaponPosition, Vector3.down, payloadUpHint);
                    AssemblyTransform payloadLocal = SocketFrame.CalculateAttachment(weaponFrame,
                        SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
                    AssemblyTransform payloadCore = Compose(rootInCore, payloadLocal);
                    float forwardLength = Mathf.Min(payloadLengthLimit, 1.35f * station.Chord);
                    Vector3 localCentre = new Vector3(0f, forwardLength * .40f, -payloadDepth * .60f);
                    Vector3 centre = payloadCore.Position + payloadCore.Rotation * localCentre;
                    Vector3 half = new Vector3(payloadWidth * .55f, forwardLength * .56f, payloadDepth * .675f);
                    result.Add(new LayoutReservedVolume(centre, half, payloadCore.Rotation));
                }
            }
            return result;
        }

        private static WingProfileStation GetAuxiliaryStation(WingProfile profile, float t, int verticalSign)
        {
            float u = Mathf.Lerp(profile.Span * .20f, profile.Span * .82f, t);
            WingProfileStation baseStation = profile.Sample(u);
            float chord = baseStation.Chord * Mathf.Lerp(.50f, .36f, t);
            float lead = baseStation.LeadingEdge + baseStation.Chord * Mathf.Lerp(.20f, .45f, t);
            float spread = Mathf.Tan(profile.XWingSpreadDegrees * Mathf.Deg2Rad) *
                (u - profile.Span * .20f) * .42f;
            lead += verticalSign * spread;
            float half = baseStation.HalfThickness * .40f;
            float y = baseStation.CenterY + verticalSign * (baseStation.HalfThickness + half + .025f +
                profile.RootChord * .10f * t);
            return new WingProfileStation(u, lead, chord, half, y);
        }

        private static Bounds CreateWingLocalBounds(float sideSign, float minChord, float maxChord,
            float minY, float maxY, float z0, float z1)
        {
            float minX = sideSign > 0f ? minChord : -maxChord;
            float maxX = sideSign > 0f ? maxChord : -minChord;
            float minZ = Mathf.Min(z0, z1), maxZ = Mathf.Max(z0, z1);
            return new Bounds(new Vector3((minX + maxX) * .5f, (minY + maxY) * .5f,
                (minZ + maxZ) * .5f), new Vector3(Mathf.Max(.002f, maxX - minX + .025f),
                Mathf.Max(.002f, maxY - minY + .025f), Mathf.Max(.002f, maxZ - minZ + .025f)));
        }

        private static void AddMergedBounds(Dictionary<string, Bounds> values, string key, Bounds value)
        {
            Bounds existing;
            if (values.TryGetValue(key, out existing)) existing.Encapsulate(value);
            else existing = value;
            values[key] = existing;
        }

        private static Bounds CreateFlangeEmbedZone(ShipParameters p, bool front)
        {
            float depth = Mathf.Max(2f * p.ArmorThickness, .08f);
            float z = front ? p.HullLength * .5f - depth * .5f : -p.HullLength * .5f + depth * .5f;
            return new Bounds(new Vector3(0f, 0f, z),
                new Vector3(p.HullWidth * 1.2f, p.HullHeight * 1.2f, depth));
        }

        private static void Add(List<LayoutNodeSlot> slots, string nodeId, string parentId,
            ShipBlueprintNodeRole role, string parentSocket, SocketFrame frame,
            NodeVolumeBudget budget, Bounds mountEmbedZone = default(Bounds))
        {
            slots.Add(new LayoutNodeSlot(nodeId, parentId, role, parentSocket, frame, budget, mountEmbedZone));
        }
    }

    /// <summary>Immutable dimensions handed to a geometry module after component fitting.</summary>
    public sealed class NodeFittedParameters
    {
        public float Span { get; private set; }
        public float RootChord { get; private set; }
        public float TipChord { get; private set; }
        public float Sweep { get; private set; }
        public float DihedralDegrees { get; private set; }
        public float Length { get; private set; }
        public float OrdnanceLength { get; private set; }
        public float MaxWidth { get; private set; }
        public float MaxHeight { get; private set; }
        public float MaxLength { get; private set; }
        public NodeVolumeBudget Budget { get; private set; }

        internal NodeFittedParameters(ShipParameters source, NodeVolumeBudget budget)
        {
            Budget = budget;
            MaxWidth = budget.MaxWidth;
            MaxHeight = budget.MaxHeight;
            MaxLength = budget.MaxLength;
            Span = Mathf.Min(source.WingSpan, budget.MaxWidth);
            RootChord = Mathf.Min(source.WingRootChord, budget.MaxLength);
            TipChord = Mathf.Min(source.WingTipChord, RootChord * .82f);
            Sweep = Mathf.Clamp(source.WingSweep, budget.AllowedSweepRange.x, budget.AllowedSweepRange.y);
            DihedralDegrees = Mathf.Clamp(Mathf.Atan(source.WingDihedral) * Mathf.Rad2Deg,
                budget.AllowedDihedralRange.x, budget.AllowedDihedralRange.y);
            Length = Mathf.Min(source.HullLength, budget.MaxLength);
            OrdnanceLength = Mathf.Min(budget.MaxLength, 1.35f * Mathf.Max(.1f, source.WingRootChord));
        }

        public ShipParameters ApplyTo(ShipParameters source)
        {
            ShipParameterValues values = source.Values;
            values.wingSpan = Mathf.Max(.65f, Span);
            values.wingRootChord = Mathf.Max(.35f, RootChord);
            values.wingTipChord = Mathf.Max(.12f, TipChord);
            values.wingSweep = Sweep;
            values.wingDihedral = Mathf.Tan(DihedralDegrees * Mathf.Deg2Rad);
            return new ShipParameters(values);
        }
    }

    /// <summary>Stage 3 result: candidate modules are filtered before the seeded choice is made.</summary>
    public sealed class ComponentFittingPlan
    {
        private readonly Dictionary<string, string> selected = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, NodeFittedParameters> fitted = new Dictionary<string, NodeFittedParameters>(StringComparer.Ordinal);
        private readonly Dictionary<string, ReadOnlyCollection<string>> candidates = new Dictionary<string, ReadOnlyCollection<string>>(StringComparer.Ordinal);
        private readonly List<string> errors = new List<string>();
        public IReadOnlyList<string> Errors { get { return errors.AsReadOnly(); } }
        public bool IsValid { get; private set; }
        public IReadOnlyDictionary<string, string> SelectedModuleIds { get { return new ReadOnlyDictionary<string, string>(selected); } }

        internal ComponentFittingPlan(bool valid) { IsValid = valid; }
        internal void AddError(string value) { errors.Add(value); IsValid = false; }
        internal void Set(string nodeId, string selectedModuleId, IList<string> candidateIds, NodeFittedParameters parameters)
        {
            selected[nodeId] = selectedModuleId ?? ShipGrammarResolver.NoneModuleId;
            candidates[nodeId] = (candidateIds == null ? new List<string>() : new List<string>(candidateIds)).AsReadOnly();
            if (parameters != null) fitted[nodeId] = parameters;
        }
        internal bool TryGetSelectedModuleId(string nodeId, out string moduleId)
        {
            return selected.TryGetValue(nodeId ?? string.Empty, out moduleId);
        }
        public string GetSelectedModuleId(string nodeId, string fallback)
        {
            string value;
            return selected.TryGetValue(nodeId ?? string.Empty, out value) ? value : (fallback ?? ShipGrammarResolver.NoneModuleId);
        }
        public NodeFittedParameters GetFittedParameters(string nodeId)
        {
            NodeFittedParameters value;
            return fitted.TryGetValue(nodeId ?? string.Empty, out value) ? value : null;
        }
        public bool IsCandidate(string nodeId, string moduleId)
        {
            ReadOnlyCollection<string> list;
            if (!candidates.TryGetValue(nodeId ?? string.Empty, out list)) return true;
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], moduleId, StringComparison.Ordinal)) return true;
            return string.Equals(moduleId, ShipGrammarResolver.NoneModuleId, StringComparison.Ordinal);
        }
    }

    /// <summary>Pure component fitting. Module factories are queried only after stage 2 has frozen budgets.</summary>
    public static class ComponentFittingResolver
    {
        public static ComponentFittingPlan Resolve(ShipNodeLayoutPlan layout,
            ShipModuleRegistry registry, SeedContext seed)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            if (seed == null) throw new ArgumentNullException(nameof(seed));
            if (!layout.IsValid) return new ComponentFittingPlan(false);
            ComponentFittingPlan result = new ComponentFittingPlan(true);
            ShipFamilyScheme scheme = FamilyCatalog.FindScheme(layout.MacroForm.Family, layout.MacroForm.SchemeId);
            IReadOnlyList<ShipModuleDescriptor> descriptors = registry.GetDescriptors();
            for (int i = 0; i < layout.Slots.Count; i++)
            {
                LayoutNodeSlot slot = layout.Slots[i];
                List<string> candidates = new List<string>();
                IReadOnlyList<string> compatible = FamilyCatalog.GetCompatibleModuleIds(
                    layout.MacroForm.Family, slot.Role, slot.NodeId);
                AssemblyNodeType expectedNodeType;
                bool hasExpectedNodeType = TryGetExpectedNodeType(slot.Role, out expectedNodeType);
                for (int c = 0; c < compatible.Count; c++)
                {
                    string id = compatible[c];
                    if (string.IsNullOrEmpty(id) || id == ShipGrammarResolver.NoneModuleId) continue;
                    for (int d = 0; d < descriptors.Count; d++)
                    {
                        ShipModuleDescriptor descriptor = descriptors[d];
                        if (!string.Equals(descriptor.ModuleId, id, StringComparison.Ordinal)) continue;
                        if (!hasExpectedNodeType || descriptor.NodeType != expectedNodeType) break;
                        if (descriptor.FittingProfile != null &&
                            slot.Budget.FitsMinimum(descriptor.FittingProfile.MinimumDimensions) &&
                            (string.IsNullOrEmpty(slot.Budget.ExpectedBulkhead) ||
                             string.Equals(slot.Budget.ExpectedBulkhead, descriptor.FittingProfile.ExpectedBulkhead, StringComparison.Ordinal)))
                            candidates.Add(id);
                        break;
                    }
                }

                bool required = slot.Role == ShipBlueprintNodeRole.CoreChassis ||
                    slot.Role == ShipBlueprintNodeRole.Nose || slot.Role == ShipBlueprintNodeRole.Cockpit ||
                    slot.Role == ShipBlueprintNodeRole.EngineBlock || slot.Role == ShipBlueprintNodeRole.Tail ||
                    slot.Role == ShipBlueprintNodeRole.LeftWing || slot.Role == ShipBlueprintNodeRole.RightWing ||
                    slot.Role == ShipBlueprintNodeRole.Details;
                if (required && candidates.Count == 0)
                    result.AddError("No registered component fits mandatory layout slot '" + slot.NodeId +
                        "' within its NodeVolumeBudget / ExpectedBulkhead.");

                string preferred = GetPreferredModule(scheme, slot);
                bool optionalPod = slot.Role == ShipBlueprintNodeRole.SidePod;
                bool ordnanceDisabled = slot.Role == ShipBlueprintNodeRole.Ordnance &&
                    slot.Budget.AllowedOrdnanceCount == 0;
                string choice = ShipGrammarResolver.NoneModuleId;
                SeedContext nodeSeed = seed.CreateSubstream(slot.NodeId, "component-fitting");
                if (!ordnanceDisabled && candidates.Count > 0)
                {
                    if (optionalPod && nodeSeed.NextFloat() < .18f)
                        choice = ShipGrammarResolver.NoneModuleId;
                    else if (candidates.Contains(preferred))
                        choice = preferred;
                    else
                        choice = candidates[nodeSeed.NextInt(0, candidates.Count)];
                }
                if (slot.Role == ShipBlueprintNodeRole.Ordnance &&
                    slot.NodeId.EndsWith("weapon-outer", StringComparison.Ordinal))
                {
                    string wingPrefix = slot.NodeId.Substring(0, slot.NodeId.IndexOf(".weapon-outer", StringComparison.Ordinal));
                    string innerId;
                    if (!result.TryGetSelectedModuleId(wingPrefix + ".weapon-inner", out innerId) ||
                        innerId == ShipGrammarResolver.NoneModuleId)
                        choice = ShipGrammarResolver.NoneModuleId;
                }
                result.Set(slot.NodeId, choice, candidates,
                    new NodeFittedParameters(layout.EffectiveParameters, slot.Budget));
            }
            return result;
        }

        private static bool TryGetExpectedNodeType(ShipBlueprintNodeRole role, out AssemblyNodeType nodeType)
        {
            switch (role)
            {
                case ShipBlueprintNodeRole.CoreChassis: nodeType = AssemblyNodeType.CoreChassis; return true;
                case ShipBlueprintNodeRole.Details: nodeType = AssemblyNodeType.Details; return true;
                case ShipBlueprintNodeRole.Nose: nodeType = AssemblyNodeType.Nose; return true;
                case ShipBlueprintNodeRole.Cockpit: nodeType = AssemblyNodeType.Cockpit; return true;
                case ShipBlueprintNodeRole.LeftWing: nodeType = AssemblyNodeType.LeftWing; return true;
                case ShipBlueprintNodeRole.RightWing: nodeType = AssemblyNodeType.RightWing; return true;
                case ShipBlueprintNodeRole.SidePod: nodeType = AssemblyNodeType.SidePod; return true;
                case ShipBlueprintNodeRole.EngineBlock: nodeType = AssemblyNodeType.EngineBlock; return true;
                case ShipBlueprintNodeRole.Tail: nodeType = AssemblyNodeType.Tail; return true;
                case ShipBlueprintNodeRole.Ordnance: nodeType = AssemblyNodeType.Ordnance; return true;
                default: nodeType = AssemblyNodeType.Part; return false;
            }
        }

        private static string GetPreferredModule(ShipFamilyScheme scheme, LayoutNodeSlot slot)
        {
            if (scheme == null) return ShipGrammarResolver.NoneModuleId;
            bool right = slot.NodeId.IndexOf("right", StringComparison.OrdinalIgnoreCase) >= 0;
            switch (slot.Role)
            {
                case ShipBlueprintNodeRole.CoreChassis: return scheme.GetModuleId(slot.Role);
                case ShipBlueprintNodeRole.Details: return scheme.GetModuleId(slot.Role);
                case ShipBlueprintNodeRole.Nose: return scheme.GetModuleId(slot.Role);
                case ShipBlueprintNodeRole.Cockpit: return scheme.GetModuleId(slot.Role);
                case ShipBlueprintNodeRole.LeftWing:
                case ShipBlueprintNodeRole.RightWing: return scheme.GetModuleId(slot.Role, right ? WingSide.Right : WingSide.Left);
                case ShipBlueprintNodeRole.SidePod: return scheme.GetModuleId(slot.Role, podSide: right ? SidePodSide.Right : SidePodSide.Left);
                case ShipBlueprintNodeRole.EngineBlock: return scheme.GetModuleId(slot.Role);
                case ShipBlueprintNodeRole.Tail: return scheme.GetModuleId(slot.Role);
                case ShipBlueprintNodeRole.Ordnance:
                    return scheme.GetModuleId(slot.Role, outerHardpoint: slot.NodeId.EndsWith("weapon-outer", StringComparison.Ordinal));
                default: return ShipGrammarResolver.NoneModuleId;
            }
        }
    }
}
