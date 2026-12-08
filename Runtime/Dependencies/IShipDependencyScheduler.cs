namespace SporeShipCreator
{
    public interface IShipDependencyScheduler
    {
        DependencyInvalidation Invalidate(EditImpact impact, DocumentRevision revision);
        bool CanApplyResult(DocumentRevision resultRevision, DocumentRevision currentDocumentRevision);
        void CancelObsolete(DocumentRevision currentDocumentRevision);
    }
}
