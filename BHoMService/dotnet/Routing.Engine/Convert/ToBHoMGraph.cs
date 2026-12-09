using System.ComponentModel;
using BH.oM.Analytical.Graph;
using BH.oM.Base;
using BH.oM.Base.Attributes;
using BH.oM.Routing;
using BH.Routing.Contract;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.Engine.Routing
{
    public static partial class Convert
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Builds the BHoM Graph for one search from a penalty model. Each Relation's Weight is its edge cost / length, at least 1. \n" +
            "Plain: one MEP Node per grid node and a Relation each way along every edge between nodes. \n" +
            "Turn-expanded: one MEP Node per grid node and arrival direction. Going straight costs the edge; \n" +
            "turning adds the elbow penalty; reversing is not allowed. BHoM's A* and Dijkstra then cost elbows without changes.")]
        [Input("model", "The penalty model of the grid.")]
        [Input("turnExpanded", "True to split nodes by arrival direction so elbows are costed, as for the final legs. False for the cost matrix.")]
        [Output("graph", "The Graph with its node lookup and the cost breakdown of every Relation.")]
        public static RoutingGraph ToBHoMGraph(this PenaltyModel model, bool turnExpanded)
        {
            GridModel grid = model.Grid;
            int states = turnExpanded ? 4 : 1;
            RoutingGraph result = new RoutingGraph
            {
                Graph = new Graph(),
                Model = model,
                TurnExpanded = turnExpanded,
                Nodes = new MEPNode[grid.IsNode.Length * states]
            };

            for (int k = 0; k < grid.IsNode.Length; k++)
            {
                if (!grid.IsNode[k])
                    continue;

                for (int d = 0; d < states; d++)
                {
                    MEPNode node = new MEPNode
                    {
                        Position = grid.Position(k),
                        Name = turnExpanded ? $"{k}{m_DirectionNames[d]}" : $"{k}"
                    };
                    result.Nodes[k * states + d] = node;
                    result.Graph.Entities[node.BHoM_Guid] = node;
                }
            }

            for (int k = 0; k < grid.IsNode.Length; k++)
            {
                if (!grid.IsNode[k])
                    continue;

                for (int e = 0; e < 4; e++)
                {
                    int n = grid.Neighbour(k, e);
                    if (n < 0 || !grid.IsNode[n])
                        continue;

                    CostBreakdown edge = model.EdgeCost(k, n);
                    if (!turnExpanded)
                    {
                        result.AddRelation(result.Nodes[k], result.Nodes[n], edge);
                        continue;
                    }

                    // From node k arrived at heading d, leave heading e and arrive at n heading e.
                    for (int d = 0; d < 4; d++)
                    {
                        if (e == m_Opposite[d])
                            continue;

                        CostBreakdown cost = e == d ? edge : edge with
                        {
                            Elbow = model.Penalties.Elbow,
                            Total = edge.Total + model.Penalties.Elbow
                        };
                        result.AddRelation(result.Nodes[k * 4 + d], result.Nodes[n * 4 + e], cost);
                    }
                }
            }

            return result;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static void AddRelation(this RoutingGraph graph, IBHoMObject source, IBHoMObject target, CostBreakdown cost)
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
        /**** Private Fields                            ****/
        /***************************************************/

        private static readonly string[] m_DirectionNames = { "E", "W", "N", "S" };
        private static readonly int[] m_Opposite = { 1, 0, 3, 2 };

        /***************************************************/
    }
}
