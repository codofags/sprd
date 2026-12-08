using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    /// <summary>Bounded command history. Commands retain authoring deltas, never Unity Mesh snapshots.</summary>
    public sealed class ShipEditCommandHistory
    {
        private readonly ShipDesignDocument ownerDocument;
        private readonly string documentId;
        private readonly int capacity;
        private readonly List<IShipEditCommand> commands = new List<IShipEditCommand>();
        private int cursor;

        public IShipDependencyScheduler DependencyScheduler { get; }
        public EditImpact LastImpact { get; private set; }
        public DependencyInvalidation LastInvalidation { get; private set; }
        public int Count => commands.Count;
        public int Cursor => cursor;
        public bool CanUndo => cursor > 0;
        public bool CanRedo => cursor < commands.Count;

        public ShipEditCommandHistory(ShipDesignDocument document, int capacity = 256,
            IShipDependencyScheduler dependencyScheduler = null)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
            ownerDocument = document;
            documentId = document.DocumentId;
            this.capacity = capacity;
            DependencyScheduler = dependencyScheduler ??
                new ShipDependencyScheduler(ShipDependencyGraph.CreateForDocument(document));
        }

        /// <summary>
        /// Propagates an already-applied authoring mutation to the dependency scheduler.
        /// Transactions call this during live edits; history calls it after Undo/Redo.
        /// </summary>
        internal void NotifyMutation(ShipDesignDocument document, IShipEditCommand command)
        {
            EnsureOwner(document);
            if (command == null) throw new ArgumentNullException(nameof(command));
            EditImpact impact = command.DescribeImpact(document);
            if (DependencyScheduler is ShipDependencyScheduler concreteScheduler)
            {
                for (int i = 0; i < impact.ChangedEntityIds.Count; i++)
                {
                    const string hullPrefix = "hull/";
                    string entityId = impact.ChangedEntityIds[i];
                    if (entityId.StartsWith(hullPrefix, StringComparison.Ordinal))
                        concreteScheduler.RegisterHullPart(entityId.Substring(hullPrefix.Length));
                }
            }
            LastImpact = impact;
            LastInvalidation = DependencyScheduler.Invalidate(impact, document.Revision);
        }

        internal void PushApplied(ShipDesignDocument document, IShipEditCommand command)
        {
            EnsureOwner(document);
            if (command == null) throw new ArgumentNullException(nameof(command));
            if (cursor < commands.Count) commands.RemoveRange(cursor, commands.Count - cursor);
            commands.Add(command);
            cursor = commands.Count;
            if (commands.Count > capacity)
            {
                int overflow = commands.Count - capacity;
                commands.RemoveRange(0, overflow);
                cursor -= overflow;
            }
        }

        public bool Undo(ShipDesignDocument document)
        {
            EnsureOwner(document);
            document.EnsureNoActiveEditTransaction();
            if (!CanUndo) return false;
            IShipEditCommand command = commands[cursor - 1];
            using (document.BeginMutationScope()) command.Revert(document);
            cursor--;
            NotifyMutation(document, command);
            return true;
        }

        public bool Redo(ShipDesignDocument document)
        {
            EnsureOwner(document);
            document.EnsureNoActiveEditTransaction();
            if (!CanRedo) return false;
            IShipEditCommand command = commands[cursor];
            using (document.BeginMutationScope()) command.Apply(document);
            cursor++;
            NotifyMutation(document, command);
            return true;
        }

        public void Clear(ShipDesignDocument document)
        {
            EnsureOwner(document);
            document.EnsureNoActiveEditTransaction();
            commands.Clear();
            cursor = 0;
        }

        internal void EnsureOwner(ShipDesignDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            if (!ReferenceEquals(ownerDocument, document) ||
                !string.Equals(documentId, document.DocumentId, StringComparison.Ordinal))
                throw new InvalidOperationException("Command history belongs to a different design document instance.");
        }
    }
}
