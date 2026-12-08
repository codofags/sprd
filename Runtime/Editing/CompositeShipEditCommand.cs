using System;
using System.Collections.Generic;

namespace SporeShipCreator
{
    internal sealed class CompositeShipEditCommand : IShipEditCommand
    {
        private readonly List<IShipEditCommand> commands;
        private readonly string name;
        public string Name => name;

        public CompositeShipEditCommand(string name, IList<IShipEditCommand> source)
        {
            this.name = string.IsNullOrWhiteSpace(name) ? "Edit ship" : name;
            commands = new List<IShipEditCommand>(source ?? throw new ArgumentNullException(nameof(source)));
            if (commands.Count == 0) throw new ArgumentException("A composite command must contain at least one command.", nameof(source));
        }

        public EditImpact DescribeImpact(ShipDesignDocument document)
        {
            List<string> ids = new List<string>();
            ShipDirtyKind kinds = ShipDirtyKind.None;
            for (int i = 0; i < commands.Count; i++)
            {
                EditImpact impact = commands[i].DescribeImpact(document);
                kinds |= impact.DirtyKinds;
                for (int j = 0; j < impact.ChangedEntityIds.Count; j++) ids.Add(impact.ChangedEntityIds[j]);
            }
            return new EditImpact(name, kinds, ids);
        }

        public void Apply(ShipDesignDocument document)
        {
            int appliedCount = 0;
            try
            {
                for (; appliedCount < commands.Count; appliedCount++) commands[appliedCount].Apply(document);
            }
            catch (Exception applyFailure)
            {
                Exception rollbackFailure = null;
                for (int i = appliedCount - 1; i >= 0; i--)
                {
                    try { commands[i].Revert(document); }
                    catch (Exception exception) { if (rollbackFailure == null) rollbackFailure = exception; }
                }
                if (rollbackFailure != null)
                    throw new AggregateException("Composite command apply failed and rollback was incomplete.", applyFailure, rollbackFailure);
                throw;
            }
        }

        public void Revert(ShipDesignDocument document)
        {
            List<int> reverted = new List<int>();
            try
            {
                for (int i = commands.Count - 1; i >= 0; i--)
                {
                    commands[i].Revert(document);
                    reverted.Add(i);
                }
            }
            catch (Exception revertFailure)
            {
                Exception restoreFailure = null;
                for (int i = reverted.Count - 1; i >= 0; i--)
                {
                    try { commands[reverted[i]].Apply(document); }
                    catch (Exception exception) { if (restoreFailure == null) restoreFailure = exception; }
                }
                if (restoreFailure != null)
                    throw new AggregateException("Composite command revert failed and restoring the applied state was incomplete.", revertFailure, restoreFailure);
                throw;
            }
        }
    }
}
