using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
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

        [Description("Cost of the grid edge between two neighbouring points, in equivalent metres, split into its parts. \n" +
            "Room is the extra from the higher tier multiplier of the two points: (multiplier - 1) × length. \n" +
            "Wall and Beam are the fixed penalties for each centreline crossed. Elbow and Reuse are left at 0 for the graph builder to add.")]
        [Input("model", "The penalty model.")]
        [Input("from", "Grid point index at one end.")]
        [Input("to", "Grid point index at the other end: an east, west, north or south neighbour.")]
        [Output("cost", "The cost breakdown, or null when the points are not neighbours.")]
        public static CostBreakdown EdgeCost(this PenaltyModel model, int from, int to)
        {
            List<Crossing> crossings = model.Crossings(from, to);
            if (crossings == null)
                return null;

            double length = model.Grid.Spacing;
            double room = (Math.Max(model.Multiplier[from], model.Multiplier[to]) - 1) * length;
            double wall = crossings.Count(c => c.Kind == PenetrationKind.Wall) * model.Penalties.WallPenetration;
            double beam = crossings.Count(c => c.Kind == PenetrationKind.Beam) * model.Penalties.BeamPenetration;

            return new CostBreakdown
            {
                Total = length + room + wall + beam,
                Length = length,
                Room = room,
                Wall = wall,
                Beam = beam
            };
        }

        /***************************************************/

        [Description("Walls and beams crossed by the grid edge between two neighbouring points.")]
        [Input("model", "The penalty model.")]
        [Input("from", "Grid point index at one end.")]
        [Input("to", "Grid point index at the other end: an east, west, north or south neighbour.")]
        [Output("crossings", "The crossings, empty when there are none, or null when the points are not neighbours.")]
        public static List<Crossing> Crossings(this PenaltyModel model, int from, int to)
        {
            int low = Math.Min(from, to);
            int high = Math.Max(from, to);
            int countX = model.Grid.CountX;

            List<Crossing> crossings;
            if (high - low == countX)
                crossings = model.NorthCrossings[low];
            else if (high - low == 1 && high % countX != 0)
                crossings = model.EastCrossings[low];
            else
            {
                BH.Engine.Base.Compute.RecordError($"Grid points {from} and {to} are not neighbours.");
                return null;
            }

            return crossings ?? new List<Crossing>();
        }

        /***************************************************/

        [Description("Edge weight for BHoM's search, which costs an edge as length × weight. \n" +
            "Folding every penalty into the weight keeps it at least 1, so the straight-line A* heuristic stays valid.")]
        [Input("cost", "Cost breakdown of one edge.")]
        [Output("weight", "Total / Length.")]
        public static double Weight(this CostBreakdown cost)
        {
            return cost.Length > 0 ? cost.Total / cost.Length : 1;
        }

        /***************************************************/
    }
}
