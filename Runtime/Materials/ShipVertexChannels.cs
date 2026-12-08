using UnityEngine;

namespace SporeShipCreator
{
    /// <summary>Vertex color contract: R=edge wear, G=AO multiplier, B=painted mask, A=reserved.</summary>
    public static class ShipVertexChannels
    {
        public static readonly Color32 Neutral = new Color32(0, 255, 255, 255);

        public static Color32 Create(float edgeWear, float ao, float painted)
        {
            return new Color32(
                (byte)Mathf.RoundToInt(Mathf.Clamp01(edgeWear) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(ao) * 255f),
                (byte)Mathf.RoundToInt(Mathf.Clamp01(painted) * 255f),
                255);
        }

        public static Color32 Structure(float ao = 1f, float edgeWear = 0f)
        { return Create(edgeWear, ao, 0f); }

        public static Color32 Painted(float ao = 1f, float edgeWear = 0f)
        { return Create(edgeWear, ao, 1f); }
    }
}
