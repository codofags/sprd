namespace SporeShipCreator
{
    /// <summary>
    /// Controls whether the assembly is a mechanically constrained aerospace design or an
    /// expressive Spore-style sculpture. The default (zero) preserves existing v6 blueprints.
    /// </summary>
    public enum ShipAssemblyMode
    {
        AerospaceStrict = 0,
        SporeFreeform = 1
    }
}
