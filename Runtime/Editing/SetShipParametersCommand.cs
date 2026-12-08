using System;

namespace SporeShipCreator
{
    /// <summary>Transactional edit of the existing v6 DNA parameter payload.</summary>
    public sealed class SetShipParametersCommand : IShipEditCommand
    {
        private readonly ShipParameterValues nextValues;
        private ShipParameterValues previousValues;
        private bool initialized;
        private string ownerDocumentId;
        private ShipDesignDocument ownerDocument;

        public string Name => "Edit ship parameters";

        public SetShipParametersCommand(ShipParameterValues values)
        {
            nextValues = ShipParameters.Sanitize(values);
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return new EditImpact(Name, ShipDirtyKind.Authoring | ShipDirtyKind.DerivedParameters |
                ShipDirtyKind.ShellGeometry | ShipDirtyKind.StructuralRegions |
                ShipDirtyKind.ComponentAttachments | ShipDirtyKind.PreviewMeshes |
                ShipDirtyKind.Metrics | ShipDirtyKind.Validation | ShipDirtyKind.Export,
                new[] { "design/dna", "design/parameters" });
        }

        public void Apply(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.EnsureMutationScopeActive();
            EnsureDocument(document);
            ShipBlueprintV6 current = document.CopyBlueprint();
            if (!initialized)
            {
                previousValues = current.DNA.Parameters.Values;
                initialized = true;
            }
            ShipDNA oldDNA = current.DNA;
            ShipDNA nextDNA = new ShipDNA(oldDNA.Seed, oldDNA.GeneratorVersion, oldDNA.Family,
                new ShipParameters(nextValues), oldDNA.PaletteId, oldDNA.ShipName, oldDNA.AssemblyMode);
            document.ReplaceBlueprint(current.WithDNA(nextDNA));
        }

        public void Revert(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            document.EnsureMutationScopeActive();
            EnsureDocument(document);
            if (!initialized) throw new InvalidOperationException("Command has not been applied.");
            ShipBlueprintV6 current = document.CopyBlueprint();
            ShipDNA oldDNA = current.DNA;
            ShipDNA restoredDNA = new ShipDNA(oldDNA.Seed, oldDNA.GeneratorVersion, oldDNA.Family,
                new ShipParameters(previousValues), oldDNA.PaletteId, oldDNA.ShipName, oldDNA.AssemblyMode);
            document.ReplaceBlueprint(current.WithDNA(restoredDNA));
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
