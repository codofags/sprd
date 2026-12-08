using System;

namespace SporeShipCreator
{
    /// <summary>
    /// Stage 4 executor. It does not choose modules or calculate mount positions; it verifies
    /// that the selected component belongs to the frozen Stage-3 fit and invokes its geometry build.
    /// </summary>
    public static class ModuleGeometryBuilder
    {
        public static ModuleBuildResult Build(IShipModule module, ShipBuildContext context, string nodeId)
        {
            if (module == null) throw new ArgumentNullException(nameof(module));
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (string.IsNullOrEmpty(nodeId)) throw new ArgumentException("Node ID is required.", nameof(nodeId));

            if (context.FittingPlan != null && !context.FittingPlan.IsCandidate(nodeId, module.ModuleId))
                throw new InvalidOperationException("Stage-4 module '" + module.ModuleId +
                    "' is not part of the pre-filtered Stage-3 candidate set for node '" + nodeId + "'.");
            if (context.GetLayoutSlot(nodeId) != null && context.GetFittedParameters(nodeId) == null)
                throw new InvalidOperationException("Stage-4 layout node '" + nodeId +
                    "' has no frozen NodeFittedParameters from Stage 3.");

            // The geometry module receives only the effective DNA plus its frozen slot/fit
            // through ShipBuildContext. It cannot reselect a component or expand the slot budget.
            return module.Build(context);
        }
    }
}
