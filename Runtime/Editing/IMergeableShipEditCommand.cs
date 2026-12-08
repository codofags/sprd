namespace SporeShipCreator
{
    /// <summary>Optional command capability for coalescing consecutive updates from one gesture.</summary>
    public interface IMergeableShipEditCommand
    {
        bool TryMergeWith(IShipEditCommand next);
    }
}
