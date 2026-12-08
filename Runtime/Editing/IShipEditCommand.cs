namespace SporeShipCreator
{
    /// <summary>Authoring-only command. Implementations must update the document atomically.</summary>
    public interface IShipEditCommand
    {
        string Name { get; }
        EditImpact DescribeImpact(ShipDesignDocument document);
        void Apply(ShipDesignDocument document);
        void Revert(ShipDesignDocument document);
    }
}
