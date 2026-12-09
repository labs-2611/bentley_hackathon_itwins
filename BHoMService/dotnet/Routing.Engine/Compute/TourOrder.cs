using System;
using System.Collections.Generic;
using System.ComponentModel;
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

        [Description("Order to visit the stops on the open tour origin → every stop → return, using the cost matrix. \n" +
            "Stops are taken in Sequence order when every stop has one. Otherwise the order is exact (Held–Karp) for up to 15 stops, \n" +
            "or nearest neighbour improved by 2-opt beyond that. An unreachable pair counts as a very long leg, so the reachable stops are still ordered well.")]
        [Input("matrix", "The cost matrix: origin, stops, then return.")]
        [Output("order", "Stop indices, in request order numbering from 0, in visiting order.")]
        public static List<int> TourOrder(this CostMatrix matrix)
        {
            List<RoutingStop> stops = matrix.Terminals.Skip(1).Take(matrix.Terminals.Count - 2).Cast<RoutingStop>().ToList();
            if (stops.Count > 0 && stops.All(s => s.Sequence.HasValue))
                return Enumerable.Range(0, stops.Count).OrderBy(i => stops[i].Sequence.Value).ToList();

            double[][] c = matrix.Costs
                .Select(row => row.Select(x => double.IsPositiveInfinity(x) ? m_Unreachable : x).ToArray())
                .ToArray();

            List<int> order = stops.Count <= m_ExactLimit ? HeldKarp(c, stops.Count) : TwoOpt(c, NearestNeighbour(c, stops.Count));
            return order.Select(t => t - 1).ToList();
        }

        /***************************************************/

        [Description("Cost of visiting the stops in the given order, from the origin to the return.")]
        [Input("matrix", "The cost matrix: origin, stops, then return.")]
        [Input("order", "Stop indices, numbering from 0, in visiting order.")]
        [Output("cost", "Sum of the matrix costs along the tour.")]
        public static double TourCost(this CostMatrix matrix, List<int> order)
        {
            return PathCost(matrix.Costs, order.Select(i => i + 1).ToList());
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        // Exact open tour. Terminal t = 1..k is a stop; 0 is the origin and k + 1 the return. dp[mask, j]: cheapest from the origin through the stops in mask, ending at stop j.
        private static List<int> HeldKarp(double[][] c, int k)
        {
            if (k == 0)
                return new List<int>();

            int full = (1 << k) - 1;
            double[,] dp = new double[1 << k, k];
            int[,] parent = new int[1 << k, k];
            for (int mask = 0; mask <= full; mask++)
            {
                for (int j = 0; j < k; j++)
                    dp[mask, j] = double.PositiveInfinity;
            }

            for (int j = 0; j < k; j++)
            {
                dp[1 << j, j] = c[0][j + 1];
                parent[1 << j, j] = -1;
            }

            for (int mask = 1; mask <= full; mask++)
            {
                for (int j = 0; j < k; j++)
                {
                    if ((mask & (1 << j)) == 0 || double.IsPositiveInfinity(dp[mask, j]))
                        continue;

                    for (int next = 0; next < k; next++)
                    {
                        if ((mask & (1 << next)) != 0)
                            continue;

                        int to = mask | (1 << next);
                        double cost = dp[mask, j] + c[j + 1][next + 1];
                        if (cost < dp[to, next])
                        {
                            dp[to, next] = cost;
                            parent[to, next] = j;
                        }
                    }
                }
            }

            int last = Enumerable.Range(0, k).OrderBy(j => dp[full, j] + c[j + 1][k + 1]).First();
            List<int> order = new List<int>();
            for (int mask = full, j = last; j >= 0;)
            {
                order.Add(j + 1);
                int previous = parent[mask, j];
                mask &= ~(1 << j);
                j = previous;
            }

            order.Reverse();
            return order;
        }

        /***************************************************/

        private static List<int> NearestNeighbour(double[][] c, int k)
        {
            List<int> order = new List<int>();
            HashSet<int> left = new HashSet<int>(Enumerable.Range(1, k));
            int current = 0;
            while (left.Count > 0)
            {
                int next = left.OrderBy(t => c[current][t]).ThenBy(t => t).First();
                order.Add(next);
                left.Remove(next);
                current = next;
            }

            return order;
        }

        /***************************************************/

        // Reverses any run of stops that shortens the tour, until none does. The origin and return stay fixed at the ends.
        private static List<int> TwoOpt(double[][] c, List<int> order)
        {
            List<int> tour = new List<int> { 0 };
            tour.AddRange(order);
            tour.Add(c.Length - 1);

            bool improved = true;
            while (improved)
            {
                improved = false;
                for (int i = 1; i < tour.Count - 2; i++)
                {
                    for (int j = i + 1; j < tour.Count - 1; j++)
                    {
                        double before = c[tour[i - 1]][tour[i]] + c[tour[j]][tour[j + 1]];
                        double after = c[tour[i - 1]][tour[j]] + c[tour[i]][tour[j + 1]];
                        if (after < before - 1e-9)
                        {
                            tour.Reverse(i, j - i + 1);
                            improved = true;
                        }
                    }
                }
            }

            return tour.Skip(1).Take(tour.Count - 2).ToList();
        }

        /***************************************************/

        private static double PathCost(double[][] c, List<int> stops)
        {
            int previous = 0;
            double cost = 0;
            foreach (int t in stops)
            {
                cost += c[previous][t];
                previous = t;
            }

            return cost + c[previous][c.Length - 1];
        }

        /***************************************************/
        /**** Private Fields                            ****/
        /***************************************************/

        private const int m_ExactLimit = 15;
        private const double m_Unreachable = 1e6;

        /***************************************************/
    }
}
