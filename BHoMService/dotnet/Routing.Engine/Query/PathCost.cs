using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Analytical.Graph;
using BH.oM.Base.Attributes;
using BH.oM.Routing;
using BH.Routing.Contract;

namespace BH.Engine.Routing
{
    public static partial class Query
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Cost of a path through a RoutingGraph, summed part by part over its Relations. \n" +
            "Use this instead of BHoM's ShortestPathResult.Cost, which is wrong whenever edge weights differ.")]
        [Input("graph", "The RoutingGraph the path was found in.")]
        [Input("relations", "The path's Relations, e.g. ShortestPathResult.Relations.")]
        [Output("cost", "The summed cost breakdown, or null when a Relation is not in the graph.")]
        public static CostBreakdown PathCost(this RoutingGraph graph, IEnumerable<IRelation> relations)
        {
            CostBreakdown sum = new CostBreakdown();
            foreach (IRelation relation in relations)
            {
                if (!graph.Costs.TryGetValue((relation.Source, relation.Target), out CostBreakdown cost))
                {
                    BH.Engine.Base.Compute.RecordError("The path uses a Relation that is not in the routing graph.");
                    return null;
                }

                sum = new CostBreakdown
                {
                    Total = sum.Total + cost.Total,
                    Length = sum.Length + cost.Length,
                    Room = sum.Room + cost.Room,
                    Elbow = sum.Elbow + cost.Elbow,
                    Wall = sum.Wall + cost.Wall,
                    Beam = sum.Beam + cost.Beam,
                    Reuse = sum.Reuse + cost.Reuse
                };
            }

            return sum;
        }

        /***************************************************/
    }
}
