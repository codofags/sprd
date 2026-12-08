using UnityEngine;

namespace SporeShipCreator
{
    public static class ShipMaterialFactory
    {
        public static Shader FindV6HullShader()
        {
            return Shader.Find("Spore/ShipHull");
        }
    }
}
