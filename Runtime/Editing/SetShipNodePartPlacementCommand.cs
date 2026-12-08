using System;

namespace SporeShipCreator
{
    public sealed class SetShipNodePartPlacementCommand : IShipEditCommand
    {
        private readonly string nodeId;
        private readonly PartTransformSpec nextTransform;
        private readonly SurfaceAttachmentSpec nextAttachment;
        private PartTransformSpec previousTransform;
        private SurfaceAttachmentSpec previousAttachment;
        private bool initialized;
        private string ownerDocumentId;
        private ShipDesignDocument ownerDocument;

        public string Name => "Move or resize component";

        public SetShipNodePartPlacementCommand(string nodeId, PartTransformSpec transform,
            SurfaceAttachmentSpec attachment)
        {
            if (string.IsNullOrWhiteSpace(nodeId)) throw new ArgumentException("Node ID cannot be empty.", nameof(nodeId));
            this.nodeId = nodeId;
            nextTransform = transform == null ? null : transform.Clone();
            nextAttachment = attachment == null ? null : attachment.Clone();
            if (nextTransform != null) nextTransform.Sanitize();
            if (nextAttachment != null) nextAttachment.Sanitize();
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            return EditImpact.ForBlueprintNode(document, nodeId, Name,
                ShipDirtyKind.Authoring | ShipDirtyKind.DerivedParameters | ShipDirtyKind.ShellGeometry |
                ShipDirtyKind.StructuralRegions | ShipDirtyKind.ComponentAttachments | ShipDirtyKind.PreviewMeshes |
                ShipDirtyKind.Metrics | ShipDirtyKind.Validation | ShipDirtyKind.Export);
        }

        public void Apply(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.EnsureMutationScopeActive();
            EnsureDocument(document);
            ShipBlueprintV6 current = document.CopyBlueprint();
            ShipBlueprintNode node = current.FindNode(nodeId);
            if (node == null) throw new InvalidOperationException("Unknown Blueprint node '" + nodeId + "'.");
            if (!initialized)
            {
                previousTransform = node.PartTransform == null ? null : node.PartTransform.Clone();
                previousAttachment = node.SurfaceAttachment == null ? null : node.SurfaceAttachment.Clone();
                initialized = true;
            }
            document.ReplaceBlueprint(current.WithNodePartPlacement(nodeId, nextTransform, nextAttachment));
        }

        public void Revert(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.EnsureMutationScopeActive();
            EnsureDocument(document);
            if (!initialized) throw new InvalidOperationException("Command has not been applied.");
            ShipBlueprintV6 current = document.CopyBlueprint();
            if (current.FindNode(nodeId) == null)
                throw new InvalidOperationException("Cannot revert: Blueprint node '" + nodeId + "' no longer exists.");
            document.ReplaceBlueprint(current.WithNodePartPlacement(nodeId, previousTransform, previousAttachment));
        }

        private void EnsureDocument(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (ownerDocument == null)
            {
                ownerDocument = document;
                ownerDocumentId = document.DocumentId;
            }
            else if (!ReferenceEquals(ownerDocument, document) ||
                     !string.Equals(ownerDocumentId, document.DocumentId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("An edit command cannot be replayed against another design document instance.");
            }
        }
    }
}
