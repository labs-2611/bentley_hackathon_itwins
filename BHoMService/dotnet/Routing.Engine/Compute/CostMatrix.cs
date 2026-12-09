using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using BH.oM.Base.Attributes;
using BH.oM.Routing;
using BH.Routing.Contract;

namespace BH.Engine.Routing
{
    public static partial class Compute
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Search cost between every pair of markers, from one leg search per pair on the plain grid (no elbows), \n" +
            "which is fast and close enough to choose the stop order. Costs are taken as symmetric, so each pair is searched once: \n" +
            "(k + 1)k / 2 searches for k stops without a return marker, (k + 2)(k + 1) / 2 with one.")]
        [Input("model", "The penalty model of the matrix grid.")]
        [Input("origin", "The origin marker.")]
        [Input("stops", "The stops, in request order.")]
        [Input("ret", "The return marker, or null to return to the origin.")]
        [Input("algorithm", "BHoM's A* or Dijkstra.")]
        [Input("progress", "Optional: called after each search with the number done and the total, e.g. for a progress bar.")]
        [Output("matrix", "The cost matrix: origin, stops, then return.")]
        public static CostMatrix CostMatrix(this PenaltyModel model, RoutingTerminal origin, List<RoutingStop> stops, RoutingTerminal ret = null, RoutingAlgorithm algorithm = RoutingAlgorithm.AStar, Action<int, int> progress = null)
        {
            Stopwatch watch = Stopwatch.StartNew();
            List<RoutingTerminal> terminals = new List<RoutingTerminal> { origin };
            terminals.AddRange(stops);
            terminals.Add(ret ?? origin);

            int n = terminals.Count;
            double[][] costs = Enumerable.Range(0, n).Select(i => new double[n]).ToArray();
            int searched = ret == null ? n - 1 : n;
            int total = searched * (searched - 1) / 2;
            int done = 0;
            for (int i = 0; i < searched; i++)
            {
                for (int j = i + 1; j < searched; j++)
                {
                    LegRoute leg = model.RouteLeg(terminals[i], terminals[j], false, algorithm);
                    costs[i][j] = costs[j][i] = leg.Routed ? leg.SearchCost.Total : double.PositiveInfinity;
                    progress?.Invoke(++done, total);
                }
            }

            // Without a return marker the return is the origin: copy its row rather than search again.
            if (ret == null)
            {
                for (int i = 0; i < n - 1; i++)
                    costs[i][n - 1] = costs[n - 1][i] = costs[i][0];
            }

            return new CostMatrix
            {
                Terminals = terminals,
                Costs = costs,
                SolveTime = watch.Elapsed.TotalSeconds
            };
        }

        /***************************************************/
    }
}
