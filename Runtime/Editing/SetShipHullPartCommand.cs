using System;

namespace SporeShipCreator
{
    /// <summary>
    /// Adds, replaces or removes one parameter-only hull part in the authoring document.
    /// Generated topology and Unity Mesh objects are deliberately not captured by this command.
    /// </summary>
    public sealed class SetShipHullPartCommand : IShipEditCommand, IMergeableShipEditCommand
    {
        private readonly string hullPartId;
        private ShipDesignHullPartRecord nextRecord;
        private ShipDesignHullPartRecord previousRecord;
        private bool initialized;
        private ShipDesignDocument ownerDocument;
        private string ownerDocumentId;

        public string Name => nextRecord == null ? "Remove hull part" : "Set hull part parameters";

        /// <param name="hullPartId">Stable hull-part identity.</param>
        /// <param name="replacement">Replacement parameter document, or null to remove the part.</param>
        public SetShipHullPartCommand(string hullPartId, HullPartDocument replacement)
        {
            if (string.IsNullOrWhiteSpace(hullPartId)) throw new ArgumentException("Hull part ID cannot be empty.", nameof(hullPartId));
            if (replacement != null && !string.Equals(replacement.Id, hullPartId, StringComparison.Ordinal))
                throw new ArgumentException("Replacement hull ID must match hullPartId.", nameof(replacement));
            this.hullPartId = hullPartId;
            nextRecord = replacement == null ? null : ShipDesignHullPartRecord.FromDocument(replacement);
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return new EditImpact(Name,
                ShipDirtyKind.Authoring | ShipDirtyKind.ShellGeometry | ShipDirtyKind.StructuralRegions |
                ShipDirtyKind.ComponentAttachments | ShipDirtyKind.PreviewMeshes | ShipDirtyKind.Metrics |
                ShipDirtyKind.Validation | ShipDirtyKind.Export,
                new[] { "hull/" + hullPartId });
        }

        public void Apply(ShipDesignDocument document)
        {
            EnsureDocument(document);
            document.EnsureMutationScopeActive();
            if (!initialized)
            {
                previousRecord = document.CopyHullPartRecord(hullPartId);
                initialized = true;
            }
            document.ReplaceHullPartRecord(hullPartId, nextRecord);
        }

        public bool TryMergeWith(IShipEditCommand next)
        {
            SetShipHullPartCommand other = next as SetShipHullPartCommand;
            if (other == null || !initialized || !other.initialized ||
                !string.Equals(hullPartId, other.hullPartId, StringComparison.Ordinal) ||
                !ReferenceEquals(ownerDocument, other.ownerDocument)) return false;
            nextRecord = other.nextRecord == null ? null : other.nextRecord.Clone();
            return true;
        }

        public void Revert(ShipDesignDocument document)
        {
            EnsureDocument(document);
            document.EnsureMutationScopeActive();
            if (!initialized) throw new InvalidOperationException("Hull-part command has not been applied.");
            document.ReplaceHullPartRecord(hullPartId, previousRecord);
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
