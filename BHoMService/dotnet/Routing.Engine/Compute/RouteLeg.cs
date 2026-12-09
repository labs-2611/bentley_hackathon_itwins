using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using BH.Engine.Geometry;
using BH.oM.Analytical.Elements;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;
using BH.oM.Routing;
using BH.Routing.Contract;
using AQuery = BH.Engine.Analytical.Query;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.Engine.Routing
{
    public static partial class Compute
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Routes one leg from marker to marker. Builds the leg's BHoM Graph from the penalty model, adds both markers \n" +
            "(with a spur for a stop in a prohibited Space), and searches it with BHoM's A* or Dijkstra. \n" +
            "The cost is recomputed from the path, never taken from BHoM's ShortestPathResult.Cost. \n" +
            "BHoM's search keeps its state in static fields, so run one leg at a time.")]
        [Input("model", "The penalty model of the grid to route on.")]
        [Input("from", "The start marker.")]
        [Input("to", "The end marker.")]
        [Input("turnExpanded", "True to cost elbows, as for the final legs. False for the cost matrix.")]
        [Input("algorithm", "BHoM's A* or Dijkstra. Both find the optimum, since every weight is at least 1.")]
        [Input("occupancy", "Grid points and edges taken by earlier legs of the run, or null for none. The leg does not occupy them itself: see Modify.Occupy.")]
        [Output("leg", "The routed leg, or a failed leg with a message saying why.")]
        public static LegRoute RouteLeg(this PenaltyModel model, RoutingTerminal from, RoutingTerminal to, bool turnExpanded, RoutingAlgorithm algorithm = RoutingAlgorithm.AStar, Occupancy occupancy = null)
        {
            Stopwatch watch = Stopwatch.StartNew();
            RoutingGraph graph = model.ToBHoMGraph(turnExpanded, occupancy);
            TerminalNode start = graph.AddTerminal(from, true);
            TerminalNode end = start == null ? null : graph.AddTerminal(to, false);
            if (end == null)
                return Failed(LastError() ?? $"{from.Name} or {to.Name} cannot be linked to the grid.", watch);

            ShortestPathResult result = algorithm == RoutingAlgorithm.Dijkstra
                ? AQuery.DijkstraShortestPath(graph.Graph, start.Node, end.Node)
                : AQuery.AStarShortestPath(graph.Graph, start.Node, end.Node);

            // BHoM's search returns the path to the closest node it reached when the end is unreachable, so check where the path ends.
            if (result?.Path == null || result.Path.Count < 2 || result.Path.Last().BHoM_Guid != end.Node.BHoM_Guid)
                return Failed($"{to.Name} is unreachable from {from.Name}.", watch);

            LegRoute leg = graph.ToLegRoute(result, from, to);
            leg.Crossovers = Enumerable.Range(1, Math.Max(0, leg.GridPoints.Count - 1))
                .Count(i => occupancy.IsCrossover(model.Grid, leg.GridPoints[i - 1], leg.GridPoints[i]));
            leg.OpenedSpaceIds = new[] { start.OpenedSpaceId, end.OpenedSpaceId }.Where(id => id != null).Distinct().ToList();
            leg.SolveTime = watch.Elapsed.TotalSeconds;
            return leg;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static LegRoute ToLegRoute(this RoutingGraph graph, ShortestPathResult result, RoutingTerminal from, RoutingTerminal to)
        {
            PenaltyModel model = graph.Model;
            int states = graph.TurnExpanded ? 4 : 1;
            Dictionary<Guid, int> gridIndex = new Dictionary<Guid, int>();
            for (int i = 0; i < graph.Nodes.Length; i++)
            {
                if (graph.Nodes[i] != null)
                    gridIndex[graph.Nodes[i].BHoM_Guid] = i / states;
            }

            List<Point> plan = result.Path.Select(n => ((MEPNode)n).Position).ToList();
            List<int> gridPoints = result.Path
                .Where(n => gridIndex.ContainsKey(n.BHoM_Guid))
                .Select(n => gridIndex[n.BHoM_Guid])
                .ToList();

            List<Crossing> crossings = new List<Crossing>();
            for (int i = 0; i + 1 < plan.Count; i++)
                crossings.AddRange(model.Crossings(plan[i], plan[i + 1]).OrderBy(c => c.Position.Distance(plan[i])));

            List<Point> path = new List<Point>();
            path.Add(new Point { X = from.Position[0], Y = from.Position[1], Z = from.Position[2] });
            path.AddRange(plan);
            path.Add(new Point { X = to.Position[0], Y = to.Position[1], Z = to.Position[2] });
            path = path.Merged();

            CostBreakdown search = graph.PathCost(result.Relations);
            double length = 0;
            for (int i = 0; i + 1 < path.Count; i++)
                length += path[i].Distance(path[i + 1]);

            int elbows = Math.Max(0, path.Count - 2);
            double elbow = elbows * model.Penalties.Elbow;

            return new LegRoute
            {
                Routed = true,
                Path = path,
                GridPoints = gridPoints,
                SearchCost = search,
                Cost = new CostBreakdown
                {
                    Total = length + search.Room + elbow + search.Wall + search.Beam + search.Reuse,
                    Length = length,
                    Room = search.Room,
                    Elbow = elbow,
                    Wall = search.Wall,
                    Beam = search.Beam,
                    Reuse = search.Reuse
                },
                Elbows = elbows,
                Crossings = crossings
            };
        }

        /***************************************************/

        // Drops repeated points (a marker on a grid point, or at the routing height) and the middle point of any straight run.
        private static List<Point> Merged(this List<Point> points)
        {
            double tolerance = BH.oM.Geometry.Tolerance.Distance;
            List<Point> distinct = new List<Point>();
            foreach (Point p in points)
            {
                if (distinct.Count == 0 || distinct[distinct.Count - 1].Distance(p) > tolerance)
                    distinct.Add(p);
            }

            List<Point> merged = new List<Point>();
            foreach (Point p in distinct)
            {
                if (merged.Count >= 2)
                {
                    Vector a = (merged[merged.Count - 1] - merged[merged.Count - 2]).Normalise();
                    Vector b = (p - merged[merged.Count - 1]).Normalise();
                    if (a.CrossProduct(b).Length() < 1e-9 && a.DotProduct(b) > 0)
                        merged.RemoveAt(merged.Count - 1);
                }

                merged.Add(p);
            }

            return merged;
        }

        /***************************************************/

        private static LegRoute Failed(string message, Stopwatch watch)
        {
            return new LegRoute
            {
                Routed = false,
                Message = message,
                SolveTime = watch.Elapsed.TotalSeconds
            };
        }

        /***************************************************/

        private static string LastError()
        {
            return BH.Engine.Base.Query.CurrentEvents()
                .LastOrDefault(e => e.Type == BH.oM.Base.Debugging.EventType.Error)?
                .Message;
        }

        /***************************************************/
    }
}
