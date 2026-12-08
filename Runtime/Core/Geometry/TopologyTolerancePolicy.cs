using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Scale-relative numeric tolerances shared by topology construction and validation.</summary>
    public struct TopologyTolerancePolicy
    {
        public readonly float CharacteristicLength;
        public readonly float Position;
        public readonly float Weld;
        public readonly float MinimumEdgeLength;
        public readonly float MinimumFaceArea;
        public readonly float Planarity;
        public readonly float PolygonArea;

        private TopologyTolerancePolicy(float characteristicLength)
        {
            CharacteristicLength = characteristicLength;
            Position = Math.Max(characteristicLength * 1e-6f, 1e-12f);
            Weld = Math.Max(characteristicLength * 1e-4f, 1e-10f);
            MinimumEdgeLength = Math.Max(characteristicLength * 1e-7f, 1e-12f);
            MinimumFaceArea = Math.Max(characteristicLength * characteristicLength * 1e-12f, 1e-24f);
            Planarity = Math.Max(characteristicLength * 1e-5f, 1e-10f);
            PolygonArea = Math.Max(characteristicLength * characteristicLength * 1e-10f, 1e-24f);
        }

        public static TopologyTolerancePolicy FromBounds(KernelBounds3 bounds)
        {
            if (!bounds.IsValid) throw new ArgumentException("Cannot derive topology tolerances from invalid bounds.", nameof(bounds));
            float diagonal = bounds.DiagonalLength;
            if (!IsFinite(diagonal) || diagonal <= 1e-20f)
                throw new ArgumentException("Cannot derive topology tolerances from degenerate bounds.", nameof(bounds));
            return new TopologyTolerancePolicy(diagonal);
        }

        public static TopologyTolerancePolicy FromPositions(IList<KernelVector3> positions)
        {
            if (positions == null || positions.Count == 0) throw new ArgumentException("At least one position is required.", nameof(positions));
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < positions.Count; i++)
            {
                if (!positions[i].IsFinite) throw new ArgumentException("Position " + i + " is not finite.", nameof(positions));
                bounds = bounds.IsValid ? bounds.Encapsulate(positions[i]) : new KernelBounds3(positions[i], positions[i]);
            }
            return FromBounds(bounds);
        }

        public static TopologyTolerancePolicy FromMesh(HalfEdgeMesh mesh)
        {
            if (mesh == null) throw new ArgumentNullException(nameof(mesh));
            KernelBounds3 bounds = default(KernelBounds3);
            for (int i = 0; i < mesh.VertexCount; i++)
            {
                KernelVector3 position = mesh.GetVertex(i).Position;
                bounds = bounds.IsValid ? bounds.Encapsulate(position) : new KernelBounds3(position, position);
            }
            return FromBounds(bounds);
        }

        private static bool IsFinite(float value) { return !float.IsNaN(value) && !float.IsInfinity(value); }
    }
}
