using System;
using System.ComponentModel;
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

        [Description("Applies the occupancy rules to one grid edge's cost. The weight goes up, never down, so a later leg is not drawn onto an earlier duct: \n" +
            "running along an edge an earlier leg used is not allowed; entering a point an earlier leg passes through crosses it, \n" +
            "for the crossover penalty; running beside an earlier leg, closer than the section width plus clearance, multiplies the cost by the adjacency multiplier. \n" +
            "Edges touching the origin's or return's Space are exempt.")]
        [Input("occupancy", "The occupancy of the legs routed so far, or null for none.")]
        [Input("model", "The penalty model.")]
        [Input("from", "Grid index the edge leaves.")]
        [Input("to", "Grid index the edge reaches.")]
        [Input("cost", "The edge's cost without occupancy.")]
        [Output("cost", "The edge's cost with the crossover and adjacency penalties in Reuse, or null when the edge is not allowed.")]
        public static CostBreakdown OccupancyCost(this Occupancy occupancy, PenaltyModel model, int from, int to, CostBreakdown cost)
        {
            if (occupancy == null || occupancy.IsExempt(model.Grid, from, to))
                return cost;

            if (occupancy.Edges.Contains((Math.Min(from, to), Math.Max(from, to))))
                return null;

            double reuse = 0;
            if (occupancy.Points.Contains(to))
                reuse += model.Penalties.Crossover;
            else if (occupancy.Near.Contains(from) && occupancy.Near.Contains(to))
                reuse += (model.Penalties.AdjacencyMultiplier - 1) * (cost.Length + cost.Room);

            return reuse == 0 ? cost : cost with
            {
                Reuse = cost.Reuse + reuse,
                Total = cost.Total + reuse
            };
        }

        /***************************************************/

        [Description("Whether a grid step crosses an earlier leg: it enters a point an earlier leg passes through, away from the origin's and return's Spaces.")]
        [Input("occupancy", "The occupancy of the legs routed so far, or null for none.")]
        [Input("grid", "The grid.")]
        [Input("from", "Grid index the step leaves.")]
        [Input("to", "Grid index the step reaches.")]
        [Output("crossover", "True when the step is charged the crossover penalty.")]
        public static bool IsCrossover(this Occupancy occupancy, GridModel grid, int from, int to)
        {
            return occupancy != null
                && !occupancy.IsExempt(grid, from, to)
                && occupancy.Points.Contains(to)
                && !occupancy.Edges.Contains((Math.Min(from, to), Math.Max(from, to)));
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static bool IsExempt(this Occupancy occupancy, GridModel grid, int from, int to)
        {
            return occupancy.ExemptSpaces.Contains(grid.SpaceIndex[from]) || occupancy.ExemptSpaces.Contains(grid.SpaceIndex[to]);
        }

        /***************************************************/
    }
}
