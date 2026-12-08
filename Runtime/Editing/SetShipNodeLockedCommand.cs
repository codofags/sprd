using System;

namespace SporeShipCreator
{
    public sealed class SetShipNodeLockedCommand : IShipEditCommand
    {
        private readonly string nodeId;
        private readonly bool locked;
        private bool beforeLocked;
        private bool initialized;
        private string ownerDocumentId;
        private ShipDesignDocument ownerDocument;

        public string Name => "Set node lock";

        public SetShipNodeLockedCommand(string nodeId, bool locked)
        {
            if (string.IsNullOrWhiteSpace(nodeId)) throw new ArgumentException("Node ID cannot be empty.", nameof(nodeId));
            this.nodeId = nodeId;
            this.locked = locked;
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            return EditImpact.ForBlueprintNode(document, nodeId, Name,
                ShipDirtyKind.Authoring | ShipDirtyKind.Validation);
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
                beforeLocked = node.Locked;
                initialized = true;
            }
            document.ReplaceBlueprint(current.WithNodeLocked(nodeId, locked));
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
            document.ReplaceBlueprint(current.WithNodeLocked(nodeId, beforeLocked));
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
