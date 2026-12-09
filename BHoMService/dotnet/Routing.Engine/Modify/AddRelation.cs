using System.ComponentModel;
using BH.oM.Analytical.Graph;
using BH.oM.Base;
using BH.oM.Base.Attributes;
using BH.oM.Routing;
using BH.Routing.Contract;

namespace BH.Engine.Routing
{
    public static partial class Modify
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Adds one directed Relation to a RoutingGraph, with Weight = cost / length, and records its cost breakdown. \n" +
            "Changes the graph in place: a RoutingGraph is built for one search, so it is not copied.")]
        [Input("graph", "The routing graph to add to.")]
        [Input("source", "Entity the Relation leaves.")]
        [Input("target", "Entity the Relation reaches.")]
        [Input("cost", "Cost breakdown of the Relation. Its Total must equal the straight distance between the two entities × the Weight.")]
        public static void AddRelation(this RoutingGraph graph, IBHoMObject source, IBHoMObject target, CostBreakdown cost)
        {
            graph.Graph.Relations.Add(new Relation
            {
                Source = source.BHoM_Guid,
                Target = target.BHoM_Guid,
                Weight = cost.Weight()
            });
            graph.Costs[(source.BHoM_Guid, target.BHoM_Guid)] = cost;
        }

        /***************************************************/
    }
}
