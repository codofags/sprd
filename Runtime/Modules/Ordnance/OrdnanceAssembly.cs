using System;
using System.Collections.Generic;
using UnityEngine;

namespace SporeShipCreator
{
    public enum OrdnanceVariant
    {
        TwinCannonPod,
        MissileRack,
        HeavyBomb,
        SensorPod
    }

    /// <summary>
    /// Optional wing-mounted payload. Its body extends away from the wing along local -Z;
    /// the barrel/missile axis follows local +Y, which is aligned to ship +Z by the wing socket.
    /// </summary>
    public sealed class OrdnanceAssembly : IShipModule
    {
        public const string WingCompatibilityKey = "socket.wing-ordnance.v1";
        private readonly OrdnanceVariant variant;
        private string nodeId;

        public string ModuleId { get { return "ordnance." + Token(variant) + ".v1"; } }
        public AssemblyNodeType NodeType { get { return AssemblyNodeType.Ordnance; } }
        public OrdnanceVariant Variant { get { return variant; } }

        public OrdnanceAssembly(OrdnanceVariant variant)
        {
            if (!Enum.IsDefined(typeof(OrdnanceVariant), variant))
                throw new ArgumentOutOfRangeException(nameof(variant));
            this.variant = variant;
        }

        internal OrdnanceAssembly BindToNode(string value)
        {
            if (string.IsNullOrEmpty(value)) throw new ArgumentException("Ordnance node ID is required.", nameof(value));
            nodeId = value;
            return this;
        }

        public static float GetLateralWidth(ShipParameters parameters, string moduleId)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            if (string.IsNullOrEmpty(moduleId) || moduleId == ShipGrammarResolver.NoneModuleId) return 0f;
            OrdnanceVariant resolved;
            if (moduleId.IndexOf("twin-cannon-pod", StringComparison.Ordinal) >= 0) resolved = OrdnanceVariant.TwinCannonPod;
            else if (moduleId.IndexOf("missile-rack", StringComparison.Ordinal) >= 0) resolved = OrdnanceVariant.MissileRack;
            else if (moduleId.IndexOf("heavy-bomb", StringComparison.Ordinal) >= 0) resolved = OrdnanceVariant.HeavyBomb;
            else if (moduleId.IndexOf("sensor-pod", StringComparison.Ordinal) >= 0) resolved = OrdnanceVariant.SensorPod;
            else return 0f;
            float width, depth, length;
            new OrdnanceAssembly(resolved).ResolveDimensions(parameters, out width, out depth, out length);
            return width;
        }

        public ModuleMountContract GetMountContract(ShipBuildContext context)
        {
            ShipParameters p = GetParameters(context);
            float width, bodyDepth, forwardLength;
            ResolveDimensions(context, p, out width, out bodyDepth, out forwardLength);
            ShipMountSlot root = new ShipMountSlot("ordnance-root", MountSlotType.WeaponRoot,
                WingCompatibilityKey,
                SocketFrame.FromForward(Vector3.zero, Vector3.forward, Vector3.up));
            return new ModuleMountContract(ModuleId, NodeType, root, null,
                CalculateLocalBounds(width, bodyDepth, forwardLength));
        }

        public ModuleValidationResult Validate(ShipBuildContext context)
        {
            List<string> errors = new List<string>();
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                errors.Add("Ordnance requires a valid ShipBuildContext and ShipDNA.");
            if (!Enum.IsDefined(typeof(OrdnanceVariant), variant)) errors.Add("Unknown ordnance variant.");
            return new ModuleValidationResult(errors);
        }

        public ModuleBuildResult Build(ShipBuildContext context)
        {
            ModuleValidationResult validation = Validate(context);
            if (!validation.IsValid) throw new InvalidOperationException(string.Join("; ", validation.Errors));
            ShipParameters p = context.Blueprint.DNA.Parameters;
            float width, bodyDepth, forwardLength;
            ResolveDimensions(context, p, out width, out bodyDepth, out forwardLength);
            List<ModuleGeometryPart> parts = new List<ModuleGeometryPart>();

            try
            {
                float halfWidth = width * 0.5f;
                float halfLength = Mathf.Max(forwardLength * 0.46f, 0.10f);
                Profile2D housingProfile = ProfileLibrary.BeveledOctagon(halfWidth, halfLength,
                    Mathf.Min(halfWidth, halfLength) * 0.20f);
                float housingDepth = Mathf.Max(p.ArmorThickness * 1.8f, bodyDepth * 0.46f);
                string housingId = "Ordnance_Housing_" + Token(variant);
                parts.Add(ModuleGeometryUtility.BuildBeveledPrismPart(housingId, housingProfile,
                    housingDepth, Mathf.Min(halfWidth, halfLength) * 0.10f,
                    housingDepth * 0.15f, context,
                    Matrix4x4.Translate(new Vector3(0f, forwardLength * 0.35f, -housingDepth * 0.5f))));

                if (variant == OrdnanceVariant.TwinCannonPod)
                {
                    float barrelLength = forwardLength * 0.58f;
                    for (int i = 0; i < 2; i++)
                    {
                        string barrelId = "Ordnance_CannonBarrel_" + (i + 1);
                        parts.Add(BuildLongitudinalBarrel(barrelId,
                            Mathf.Max(p.ArmorThickness * 0.23f, width * 0.075f),
                            Mathf.Max(p.ArmorThickness * 0.19f, bodyDepth * 0.10f),
                            barrelLength, i == 0 ? -width * 0.19f : width * 0.19f, context));
                    }
                }
                else if (variant == OrdnanceVariant.MissileRack)
                {
                    float missileLength = forwardLength * 0.88f;
                    for (int i = 0; i < 2; i++)
                    {
                        string missileId = "Ordnance_Missile_" + (i + 1);
                        parts.Add(BuildMissile(missileId,
                            Mathf.Max(p.ArmorThickness * 0.42f, width * 0.10f),
                            Mathf.Max(p.ArmorThickness * 0.38f, bodyDepth * 0.16f),
                            missileLength, i == 0 ? -width * 0.22f : width * 0.22f, context));
                    }
                }
                else if (variant == OrdnanceVariant.HeavyBomb)
                {
                    parts.Add(BuildBomb(p, width, bodyDepth, forwardLength, context));
                    parts.Add(BuildBombFin(p, width, bodyDepth, forwardLength, context));
                }
                else
                {
                    float sensorDepth = Mathf.Max(p.ArmorThickness * 1.8f, bodyDepth * 0.30f);
                    Profile2D sensorProfile = ProfileLibrary.BeveledOctagon(width * 0.28f,
                        forwardLength * 0.18f, Mathf.Min(width, forwardLength) * 0.045f);
                    string sensorId = "Ordnance_SensorHead";
                    parts.Add(ModuleGeometryUtility.BuildBeveledPrismPart(sensorId,
                        sensorProfile, sensorDepth, Mathf.Min(width, forwardLength) * 0.035f,
                        sensorDepth * 0.16f, context,
                        Matrix4x4.Translate(new Vector3(0f, forwardLength * 0.45f,
                            -bodyDepth * 0.60f))));
                }

                Bounds bounds = CalculateLocalBounds(width, bodyDepth, forwardLength);
                return ModuleGeometryUtility.CreateTopologyBuildResult(ModuleId, parts, bounds,
                    new[]
                    {
                        "Ordnance is an independent AssemblyNode mounted to a WingAssembly hardpoint.",
                        "Cannon barrels, missile bodies, bomb and sensor housings are native Half-Edge CAD solids.",
                        "Longitudinal payload axes are aligned to module +Y by affine topology transforms; no negative Transform scale is used.",
                        "All painted-metal material assignments are resolved from stable topology part IDs."
                    });
            }
            catch
            {
                ModuleGeometryUtility.DisposeGeometryParts(parts);
                throw;
            }
        }

        private static ModuleGeometryPart BuildLongitudinalBarrel(string partId, float halfWidth, float halfDepth,
            float length, float xOffset, ShipBuildContext context)
        {
            Profile2D section = ProfileLibrary.BeveledOctagon(halfWidth, halfDepth,
                Mathf.Min(halfWidth, halfDepth) * 0.22f);
            Matrix4x4 transform = Matrix4x4.TRS(
                new Vector3(xOffset, length * 0.5f, -halfDepth),
                Quaternion.Euler(-90f, 0f, 0f), Vector3.one);
            return ModuleGeometryUtility.BuildBeveledPrismPart(partId, section, length,
                Mathf.Min(halfWidth, halfDepth) * 0.14f, length * 0.08f, context, transform);
        }

        private static ModuleGeometryPart BuildMissile(string partId, float halfWidth, float halfDepth,
            float length, float xOffset, ShipBuildContext context)
        {
            Profile2D root = ProfileLibrary.BeveledOctagon(halfWidth, halfDepth,
                Mathf.Min(halfWidth, halfDepth) * 0.25f);
            Profile2D mid = ModuleGeometryUtility.ScaleProfile(root, 0.90f, 0.90f);
            Profile2D tip = ModuleGeometryUtility.ScaleProfile(root, 0.08f, 0.08f);
            Matrix4x4 transform = Matrix4x4.TRS(
                new Vector3(xOffset, length * 0.5f, -halfDepth),
                Quaternion.Euler(-90f, 0f, 0f), Vector3.one);
            return ModuleGeometryUtility.BuildLoftPart(partId,
                new[] { -length * 0.5f, 0f, length * 0.5f },
                new[] { root, mid, tip }, true, true, context, transform);
        }

        private static ModuleGeometryPart BuildBomb(ShipParameters p, float width, float bodyDepth,
            float length, ShipBuildContext context)
        {
            Profile2D baseProfile = ProfileLibrary.BeveledOctagon(width * 0.31f,
                bodyDepth * 0.28f, Mathf.Min(width, bodyDepth) * 0.055f);
            float depth = Mathf.Max(bodyDepth * 0.82f, p.ArmorThickness * 2f);
            return ModuleGeometryUtility.BuildLoftPart("Ordnance_HeavyBomb",
                new[] { -depth, -depth * 0.72f, -depth * 0.24f, 0f },
                new[]
                {
                    ModuleGeometryUtility.ScaleProfile(baseProfile, 0.60f, 0.60f),
                    ModuleGeometryUtility.ScaleProfile(baseProfile, 0.95f, 0.95f),
                    baseProfile,
                    ModuleGeometryUtility.ScaleProfile(baseProfile, 0.82f, 0.82f)
                }, true, true, context,
                Matrix4x4.Translate(new Vector3(0f, length * 0.20f, 0f)));
        }

        private static ModuleGeometryPart BuildBombFin(ShipParameters p, float width, float bodyDepth,
            float length, ShipBuildContext context)
        {
            float finWidth = Mathf.Max(p.ArmorThickness * 1.3f, width * 0.08f);
            float finHalfHeight = Mathf.Min(bodyDepth * 0.48f, length * 0.14f);
            float finRearHalfHeight = Mathf.Min(bodyDepth * 0.28f, length * 0.09f);
            Profile2D fin = ProfileLibrary.Wedge(finWidth * 2f, finHalfHeight, finRearHalfHeight);
            float finDepth = Mathf.Max(p.ArmorThickness, p.ArmorThickness * 1.6f);
            return ModuleGeometryUtility.BuildBeveledPrismPart("Ordnance_HeavyBombFin", fin,
                finDepth, finWidth * 0.12f, p.ArmorThickness * 0.12f, context,
                Matrix4x4.Translate(new Vector3(0f, length * 0.18f, -bodyDepth * 0.78f)));
        }

        private static Bounds CalculateLocalBounds(float width, float bodyDepth, float forwardLength)
        {
            // The housing spans slightly aft of the nominal hardpoint origin, while the
            // heavy-bomb fin projects below the main housing. Keep a conservative envelope
            // around every variant, shared by the mount contract and the built result.
            return new Bounds(
                new Vector3(0f, forwardLength * 0.40f, -bodyDepth * 0.60f),
                new Vector3(width * 1.10f, forwardLength * 1.12f, bodyDepth * 1.35f));
        }

        private void ResolveDimensions(ShipBuildContext context, ShipParameters p,
            out float width, out float bodyDepth, out float forwardLength)
        {
            ResolveDimensions(p, out width, out bodyDepth, out forwardLength);
            if (context != null && !string.IsNullOrEmpty(nodeId))
            {
                NodeFittedParameters fitted = context.GetFittedParameters(nodeId);
                if (fitted != null)
                {
                    width = Mathf.Min(width, fitted.MaxWidth);
                    bodyDepth = Mathf.Min(bodyDepth, fitted.MaxHeight);
                    forwardLength = Mathf.Min(forwardLength,
                        Mathf.Min(fitted.MaxLength, fitted.OrdnanceLength));
                }
            }
            if (context == null || string.IsNullOrEmpty(nodeId)) return;
            ShipBlueprintNode payloadNode = context.GetNode(nodeId);
            if (payloadNode == null || string.IsNullOrEmpty(payloadNode.ParentNodeId)) return;
            ShipBlueprintNode wingNode = context.GetNode(payloadNode.ParentNodeId);
            if (wingNode == null || (wingNode.Role != ShipBlueprintNodeRole.LeftWing &&
                wingNode.Role != ShipBlueprintNodeRole.RightWing)) return;
            WingVariant wingVariant;
            if (!WingAssembly.TryGetVariant(wingNode.ModuleId, out wingVariant)) return;
            WingSide wingSide = wingNode.Role == ShipBlueprintNodeRole.RightWing ? WingSide.Right : WingSide.Left;
            WingAssembly wing = new WingAssembly(wingVariant, wingSide, wingNode.NodeId);
            WingProfile profile = wing.GetProfile(context);
            float innerWidth = GetLateralWidth(p, GetChildModuleId(context, wingNode.NodeId + ".weapon-inner"));
            float outerWidth = GetLateralWidth(p, GetChildModuleId(context, wingNode.NodeId + ".weapon-outer"));
            if (innerWidth <= 0f) innerWidth = WingHardpointLayout.NominalInnerWidth;
            if (outerWidth <= 0f) outerWidth = WingHardpointLayout.NominalOuterWidth;
            int index = nodeId.EndsWith("weapon-outer", StringComparison.Ordinal) ? 1 : 0;
            int count = WingHardpointLayout.GetCount(profile.Span, innerWidth, outerWidth);
            if (index < count)
            {
                float spanPosition = WingHardpointLayout.GetSpan(profile, index, innerWidth, outerWidth);
                forwardLength = Mathf.Min(forwardLength, 1.35f * profile.Sample(spanPosition).Chord);
            }
        }

        private static string GetChildModuleId(ShipBuildContext context, string nodeId)
        {
            ShipBlueprintNode child = context.GetNode(nodeId);
            return child == null ? ShipGrammarResolver.NoneModuleId : child.ModuleId;
        }

        private void ResolveDimensions(ShipParameters p, out float width, out float bodyDepth, out float forwardLength)
        {
            switch (variant)
            {
                case OrdnanceVariant.TwinCannonPod:
                    width = Mathf.Max(p.HullWidth * 0.16f, p.ArmorThickness * 4f);
                    bodyDepth = Mathf.Max(p.ArmorThickness * 2.8f, p.HullHeight * 0.13f);
                    forwardLength = Mathf.Max(p.HullLength * 0.15f, 0.65f);
                    break;
                case OrdnanceVariant.MissileRack:
                    width = Mathf.Max(p.HullWidth * 0.20f, p.ArmorThickness * 4.5f);
                    bodyDepth = Mathf.Max(p.ArmorThickness * 3.0f, p.HullHeight * 0.15f);
                    forwardLength = Mathf.Max(p.HullLength * 0.17f, 0.75f);
                    break;
                case OrdnanceVariant.HeavyBomb:
                    width = Mathf.Max(p.HullWidth * 0.18f, p.ArmorThickness * 4.2f);
                    bodyDepth = Mathf.Max(p.ArmorThickness * 4.2f, p.HullHeight * 0.18f);
                    forwardLength = Mathf.Max(p.HullLength * 0.20f, 0.85f);
                    break;
                case OrdnanceVariant.SensorPod:
                    width = Mathf.Max(p.HullWidth * 0.12f, p.ArmorThickness * 3.5f);
                    bodyDepth = Mathf.Max(p.ArmorThickness * 2.3f, p.HullHeight * 0.11f);
                    forwardLength = Mathf.Max(p.HullLength * 0.12f, 0.55f);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(variant));
            }
        }

        private static ShipParameters GetParameters(ShipBuildContext context)
        {
            if (context == null || context.Blueprint == null || context.Blueprint.DNA == null)
                throw new ArgumentNullException(nameof(context));
            return context.Blueprint.DNA.Parameters;
        }

        private static string Token(OrdnanceVariant value)
        {
            switch (value)
            {
                case OrdnanceVariant.TwinCannonPod: return "twin-cannon-pod";
                case OrdnanceVariant.MissileRack: return "missile-rack";
                case OrdnanceVariant.HeavyBomb: return "heavy-bomb";
                case OrdnanceVariant.SensorPod: return "sensor-pod";
                default: return "unknown";
            }
        }
    }
}
