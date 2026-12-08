using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    public enum ShipEditTransactionState
    {
        Open = 0,
        Committed = 1,
        Cancelled = 2,
        Faulted = 3
    }

    /// <summary>
    /// One user gesture, potentially containing many live updates, becomes one Undo entry.
    /// Commands are applied immediately for live preview and reverted in reverse order on cancel.
    /// </summary>
    public sealed class ShipEditTransaction : IDisposable
    {
        private readonly ShipDesignDocument document;
        private readonly ShipEditCommandHistory history;
        private readonly List<IShipEditCommand> applied = new List<IShipEditCommand>();
        private readonly DocumentRevision startingRevision;
        private IDisposable transactionLease;
        private bool disposed;

        public string Name { get; }
        public ShipEditTransactionState State { get; private set; }
        public DocumentRevision StartingRevision => startingRevision;
        public int AppliedCommandCount => applied.Count;

        public ShipEditTransaction(ShipDesignDocument document, ShipEditCommandHistory history, string name)
        {
            this.document = document ?? throw new ArgumentNullException(nameof(document));
            this.history = history ?? throw new ArgumentNullException(nameof(history));
            this.history.EnsureOwner(document);
            Name = string.IsNullOrWhiteSpace(name) ? "Edit ship" : name;
            transactionLease = document.BeginEditTransaction();
            startingRevision = document.Revision;
            State = ShipEditTransactionState.Open;
        }

        public void Execute(IShipEditCommand command)
        {
            EnsureOpen();
            if (command == null) throw new ArgumentNullException(nameof(command));
            try
            {
                using (document.BeginMutationScope()) command.Apply(document);
                bool merged = applied.Count > 0 && applied[applied.Count - 1] is IMergeableShipEditCommand mergeable &&
                    mergeable.TryMergeWith(command);
                if (!merged) applied.Add(command);
                history.NotifyMutation(document, command);
            }
            catch (Exception commandFailure)
            {
                State = ShipEditTransactionState.Faulted;
                try { RollbackApplied(); }
                catch (Exception rollbackFailure)
                {
                    ReleaseLease();
                    throw new AggregateException("Edit command failed and transaction rollback also failed.", commandFailure, rollbackFailure);
                }
                ReleaseLease();
                throw;
            }
        }

        public bool Commit()
        {
            EnsureOpen();
            if (applied.Count == 0)
            {
                State = ShipEditTransactionState.Cancelled;
                ReleaseLease();
                return false;
            }
            history.PushApplied(document, new CompositeShipEditCommand(Name, applied));
            State = ShipEditTransactionState.Committed;
            ReleaseLease();
            return true;
        }

        public void Cancel()
        {
            EnsureOpen();
            try
            {
                RollbackApplied();
                State = ShipEditTransactionState.Cancelled;
            }
            catch
            {
                State = ShipEditTransactionState.Faulted;
                throw;
            }
            finally { ReleaseLease(); }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (State == ShipEditTransactionState.Open)
            {
                try
                {
                    RollbackApplied();
                    State = ShipEditTransactionState.Cancelled;
                }
                catch
                {
                    State = ShipEditTransactionState.Faulted;
                    throw;
                }
                finally { ReleaseLease(); }
            }
        }

        private void ReleaseLease()
        {
            if (transactionLease == null) return;
            transactionLease.Dispose();
            transactionLease = null;
        }

        private void RollbackApplied()
        {
            Exception firstFailure = null;
            CompositeShipEditCommand impactCommand = applied.Count == 0
                ? null : new CompositeShipEditCommand(Name, applied);
            for (int i = applied.Count - 1; i >= 0; i--)
            {
                try { using (document.BeginMutationScope()) applied[i].Revert(document); }
                catch (Exception exception) { if (firstFailure == null) firstFailure = exception; }
            }
            applied.Clear();
            if (impactCommand != null)
            {
                try { history.NotifyMutation(document, impactCommand); }
                catch (Exception exception) { if (firstFailure == null) firstFailure = exception; }
            }
            if (firstFailure != null)
                throw new InvalidOperationException("Transaction rollback or invalidation failed; document may require reload from its last saved state.", firstFailure);
        }

        private void EnsureOpen()
        {
            if (disposed) throw new ObjectDisposedException(nameof(ShipEditTransaction));
            if (State != ShipEditTransactionState.Open)
                throw new InvalidOperationException("Transaction is not open. Current state: " + State + ".");
        }
    }
}
