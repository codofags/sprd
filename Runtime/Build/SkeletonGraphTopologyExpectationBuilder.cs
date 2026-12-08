using System;
using Ship.Model;

namespace SporeShipCreator
{
    /// <summary>
    /// Derives a B-Rep shell signature for the current SkeletonGraph assembly contract.
    /// This is intentionally stricter than the abstract graph thickening theorem: the runtime
    /// assembler creates a multi-port ball patch for Branch vertices, but closes each non-Branch
    /// span endpoint independently. Therefore every Root/Terminal vertex must have degree one.
    /// </summary>
    public static class SkeletonGraphTopologyExpectationBuilder
    {
        public static bool TryCreate(ShipSkeletonGraph graph,
            out MeshTopologyExpectation expectation, out string diagnostic)
        {
            expectation = null;
            diagnostic = string.Empty;
            if (graph == null)
            {
                diagnostic = "SkeletonGraph is missing.";
                return false;
            }

            foreach (var entry in graph.Junctions)
            {
                int degree = 0;
                foreach (SkeletonSpan span in graph.Spans.Values)
                    if (span.FromJunctionId == entry.Key || span.ToJunctionId == entry.Key) degree++;

                if (entry.Value.Kind == JunctionKind.Branch)
                {
                    if (degree < 3)
                    {
                        diagnostic = "Branch junction '" + entry.Key + "' has degree " + degree +
                            ", but a multi-port ball patch requires degree >= 3.";
                        return false;
                    }
                }
                else if (degree != 1)
                {
                    diagnostic = "Non-Branch junction '" + entry.Key + "' has degree " + degree +
                        "; the current assembler only certifies one independently capped span endpoint (degree 1).";
                    return false;
                }
            }

            // ShipSkeletonGraph validates connectivity and endpoint incidence in its constructor.
            // The documented assembly contract supplies one ball patch per Branch, one capped
            // endpoint ball for each Root/Terminal and one tube per span, so beta_1 = E - V + 1.
            expectation = RegularNeighborhoodTopology.ForConnectedGraph(
                graph.Junctions.Count, graph.Spans.Count);
            diagnostic = "Certified regular-neighborhood topology contract: one Branch ball patch per Branch, " +
                "one capped span endpoint per Root/Terminal, and one tube per span; genus=E-V+1.";
            return true;
        }
    }
}
