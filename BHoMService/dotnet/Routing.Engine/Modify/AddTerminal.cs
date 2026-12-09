using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using BH.Engine.Geometry;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;
using BH.oM.Routing;
using BH.Routing.Contract;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.Engine.Routing
{
    public static partial class Modify
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Adds a marker to a RoutingGraph as the start or end of a search. The marker gets its own node at its plan position on the routing plane, \n" +
            "linked to the grid nodes at the corners of its grid cell in its own Space (up to 4; the nearest node when the cell has none), and to every direction copy of them in a turn-expanded graph. \n" +
            "Each link costs its length × the Space's multiplier, plus any wall or beam it crosses. \n" +
            "Stop exception: a marker in a prohibited Space gets a spur, a single straight line of nodes at most one grid spacing apart, \n" +
            "from the marker to the closest point (BHoM ClosestPoint) on the parts of the Space's boundary that adjoin a routable Space with grid nodes. \n" +
            "The spur is costed at the low multiplier, and its end links to the nearest grid nodes in that neighbouring Space. \n" +
            "Changes the graph in place: a RoutingGraph is built for one search, so it is not copied.")]
        [Input("graph", "The routing graph of one search.")]
        [Input("terminal", "The marker: origin, return or stop.")]
        [Input("isStart", "True for the search's start: links leave the marker. False for its end: links reach the marker.")]
        [Output("terminal", "The marker's node, with the opened Space and spur when there is one, or null when it cannot be linked to the grid.")]
        public static TerminalNode AddTerminal(this RoutingGraph graph, RoutingTerminal terminal, bool isStart)
        {
            PenaltyModel model = graph.Model;
            GridModel grid = model.Grid;
            Point position = new Point { X = terminal.Position[0], Y = terminal.Position[1], Z = grid.Z };
            int space = grid.Spaces.FindIndex(s => s.Id == terminal.SpaceId);
            if (space < 0)
                space = grid.Spaces.SpaceIndex(position);
            if (space < 0)
            {
                BH.Engine.Base.Compute.RecordError($"{terminal.Name} is outside every Space.");
                return null;
            }

            MEPNode node = new MEPNode { Position = position, Name = terminal.Name };
            graph.Graph.Entities[node.BHoM_Guid] = node;
            TerminalNode result = new TerminalNode { Node = node };

            MEPNode junction = node;
            int linkSpace = space;
            if (grid.Spaces[space].Tier == Tier.Prohibited)
            {
                Point boundary = SpurEnd(grid, space, position, out linkSpace);
                if (boundary == null)
                {
                    BH.Engine.Base.Compute.RecordError($"{terminal.Name} is in prohibited Space '{grid.Spaces[space].Name}', and no part of its boundary adjoins a routable Space with grid nodes.");
                    return null;
                }

                double low = model.Penalties.Multiplier(Tier.Prohibited);
                int steps = (int)Math.Ceiling(position.Distance(boundary) / grid.Spacing - 1e-9);
                for (int s = 1; s <= steps; s++)
                {
                    Point p = position + (boundary - position) * ((double)s / steps);
                    MEPNode spurNode = new MEPNode { Position = p, Name = $"{terminal.Name} spur {s}" };
                    graph.Graph.Entities[spurNode.BHoM_Guid] = spurNode;
                    graph.Link(junction, spurNode, low, isStart);
                    result.Spur.Add(p);
                    junction = spurNode;
                }

                result.OpenedSpaceId = grid.Spaces[space].Id;
            }

            // Link to the corners of the grid cell the marker is in: up to 4, and only one when it sits on a grid point.
            // So no link jumps over a grid point or cuts across a cell. Fall back to the nearest node when the cell has none.
            List<int> candidates = Enumerable.Range(0, grid.IsNode.Length)
                .Where(k => grid.IsNode[k] && grid.SpaceIndex[k] == linkSpace)
                .ToList();
            double limit = grid.Spacing - BH.oM.Geometry.Tolerance.Distance;
            List<int> nearest = candidates
                .Where(k => Math.Abs(grid.Position(k).X - junction.Position.X) < limit && Math.Abs(grid.Position(k).Y - junction.Position.Y) < limit)
                .ToList();
            if (nearest.Count == 0)
                nearest = candidates.OrderBy(k => grid.Position(k).SquareDistance(junction.Position)).Take(1).ToList();
            if (nearest.Count == 0)
            {
                BH.Engine.Base.Compute.RecordError($"{terminal.Name}: Space '{grid.Spaces[linkSpace].Name}' has no grid nodes to link to.");
                return null;
            }

            int states = graph.TurnExpanded ? 4 : 1;
            foreach (int k in nearest)
            {
                for (int d = 0; d < states; d++)
                    graph.Link(junction, graph.Nodes[k * states + d], model.Multiplier[k], isStart);
            }

            return result;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        // Links the terminal side to the grid side: outward (terminal side first) for a start, inward for an end.
        private static void Link(this RoutingGraph graph, MEPNode terminalSide, MEPNode gridSide, double multiplier, bool outward)
        {
            (MEPNode from, MEPNode to) = outward ? (terminalSide, gridSide) : (gridSide, terminalSide);
            graph.AddRelation(from, to, graph.Model.SegmentCost(from.Position, to.Position, multiplier));
        }

        /***************************************************/

        // Closest point on the boundary parts of a prohibited Space that adjoin a routable Space with grid nodes.
        private static Point SpurEnd(GridModel grid, int space, Point position, out int outsideSpace)
        {
            List<double[]> footprint = grid.Spaces[space].Footprint;
            List<Polyline> outlines = grid.Spaces.Select(s => s.Footprint.ToPolyline(grid.Z)).ToList();
            HashSet<int> spacesWithNodes = new HashSet<int>(Enumerable.Range(0, grid.IsNode.Length).Where(k => grid.IsNode[k]).Select(k => grid.SpaceIndex[k]));

            Point best = null;
            double bestDistance = double.PositiveInfinity;
            outsideSpace = -1;
            for (int i = 0; i < footprint.Count; i++)
            {
                double[] a = footprint[i];
                double[] b = footprint[(i + 1) % footprint.Count];
                double length = Math.Sqrt((b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1]));
                if (length < BH.oM.Geometry.Tolerance.Distance)
                    continue;

                Line edge = new Line
                {
                    Start = new Point { X = a[0], Y = a[1], Z = grid.Z },
                    End = new Point { X = b[0], Y = b[1], Z = grid.Z }
                };
                Point closest = edge.ClosestPoint(position);

                // Footprints are counter-clockwise, so the outward normal of edge a → b is (dy, -dx). Probe half a grid spacing out.
                double probeDistance = grid.Spacing / 2 / length;
                Point probe = new Point
                {
                    X = closest.X + (b[1] - a[1]) * probeDistance,
                    Y = closest.Y - (b[0] - a[0]) * probeDistance,
                    Z = grid.Z
                };
                int outside = grid.Spaces.SpaceIndex(probe, outlines);
                if (outside < 0 || grid.Spaces[outside].Tier == Tier.Prohibited || !spacesWithNodes.Contains(outside))
                    continue;

                double distance = closest.Distance(position);
                if (distance < bestDistance)
                {
                    best = closest;
                    bestDistance = distance;
                    outsideSpace = outside;
                }
            }

            return best;
        }

        /***************************************************/
    }
}
