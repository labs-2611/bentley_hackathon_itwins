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
            "linked to the grid nodes at the corners of its grid cell in its own Space (up to 4; the nearest node when the cell has none). \n" +
            "No link is diagonal: a link is one straight piece when the marker is in line with the node, otherwise an L of two axis-aligned pieces \n" +
            "through a bend node, offered x first and y first. In a turn-expanded graph a link reaches only the direction copy it arrives in, \n" +
            "and its bend costs the elbow penalty. Each piece costs its length × the Space's multiplier, plus any wall or beam it crosses. \n" +
            "Stop exception: a marker in a prohibited Space gets a spur, a single straight line of nodes at most one grid spacing apart, \n" +
            "along +x, -x, +y or -y to the first boundary edge that adjoins a routable Space with grid nodes, taking the shortest. \n" +
            "The spur is costed at the low multiplier, and its end links on to the nearest grid nodes in that neighbouring Space, never back along the spur, and with an elbow where a link turns off it. \n" +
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
            int heading = -1;
            if (grid.Spaces[space].Tier == Tier.Prohibited)
            {
                Point boundary = SpurEnd(grid, space, position, out linkSpace, out heading);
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

            // Link to the corners of the grid cell the junction is in: up to 4, and only one when it sits on a grid point.
            // So no link jumps over a grid point or runs beyond its cell. Fall back to the nearest node when the cell has none.
            List<int> candidates = Enumerable.Range(0, grid.IsNode.Length)
                .Where(k => grid.IsNode[k] && grid.SpaceIndex[k] == linkSpace)
                .ToList();
            double limit = grid.Spacing - BH.oM.Geometry.Tolerance.Distance;
            List<int> nearest = candidates
                .Where(k => Math.Abs(grid.Position(k).X - junction.Position.X) < limit && Math.Abs(grid.Position(k).Y - junction.Position.Y) < limit)
                .ToList();
            if (nearest.Count == 0)
                nearest = candidates.OrderBy(k => grid.Position(k).SquareDistance(junction.Position)).Take(1).ToList();

            Dictionary<(double, double), MEPNode> bends = new Dictionary<(double, double), MEPNode>();
            int links = nearest.Sum(k => graph.LinkToGridNode(junction, heading, k, isStart, bends));
            if (links == 0)
            {
                BH.Engine.Base.Compute.RecordError($"{terminal.Name}: Space '{grid.Spaces[linkSpace].Name}' has no grid nodes to link to.");
                return null;
            }

            return result;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        // Links the junction (the marker, or the end of its spur) to grid node k by axis-aligned pieces: one straight piece when they are in line,
        // otherwise an L through a bend node, x first and y first. Bend nodes are shared by the links of one junction.
        // After a spur (heading 0-3), the piece at the junction must not run back along the spur, and turning off it costs an elbow; -1 leaves it free.
        // Turn-expanded: a start link reaches only the copy of k it arrives in; an end link leaves every copy that can turn into it, an elbow when it turns.
        // Returns the number of links added.
        private static int LinkToGridNode(this RoutingGraph graph, MEPNode junction, int heading, int k, bool outward, Dictionary<(double, double), MEPNode> bends)
        {
            double tolerance = BH.oM.Geometry.Tolerance.Distance;
            Point j = junction.Position;
            Point g = graph.Model.Grid.Position(k);
            double multiplier = graph.Model.Multiplier[k];
            int states = graph.TurnExpanded ? 4 : 1;
            bool sameRow = Math.Abs(g.Y - j.Y) <= tolerance;
            bool sameColumn = Math.Abs(g.X - j.X) <= tolerance;

            // On the grid point: any heading, free.
            if (sameRow && sameColumn)
            {
                for (int d = 0; d < states; d++)
                    graph.Link(junction, graph.Nodes[k * states + d], multiplier, outward);
                return 1;
            }

            List<Point> corners = sameRow || sameColumn
                ? new List<Point> { null }
                : new List<Point> { new Point { X = g.X, Y = j.Y, Z = g.Z }, new Point { X = j.X, Y = g.Y, Z = g.Z } };

            int added = 0;
            foreach (Point corner in corners)
            {
                // Directions of travel from the junction towards the grid node: the piece at the junction, and the piece at the node.
                int first = Direction(j, corner ?? g);
                int last = Direction(corner ?? j, g);
                if (heading >= 0 && first == (heading ^ 1))
                    continue;
                int junctionElbow = heading >= 0 && first != heading ? 1 : 0;

                MEPNode terminalSide = junction;
                if (corner != null)
                {
                    (double, double) key = (Math.Round(corner.X, 9), Math.Round(corner.Y, 9));
                    if (!bends.TryGetValue(key, out terminalSide))
                    {
                        terminalSide = new MEPNode { Position = corner, Name = $"{junction.Name} bend" };
                        graph.Graph.Entities[terminalSide.BHoM_Guid] = terminalSide;
                        // Inward, the path turns at the bend on its way to the junction.
                        graph.Link(junction, terminalSide, multiplier, outward, junctionElbow + (outward ? 0 : 1));
                        bends[key] = terminalSide;
                    }
                }

                if (outward)
                {
                    int elbows = corner == null ? junctionElbow : 1;
                    graph.Link(terminalSide, graph.Nodes[k * states + (graph.TurnExpanded ? last : 0)], multiplier, true, elbows);
                }
                else
                {
                    // Leaving k heading back towards the junction, the reverse of last (d ^ 1 is the opposite direction). Arriving heading last would mean reversing.
                    for (int d = 0; d < states; d++)
                    {
                        if (graph.TurnExpanded && d == last)
                            continue;
                        int elbows = (graph.TurnExpanded && d != (last ^ 1) ? 1 : 0) + (corner == null ? junctionElbow : 0);
                        graph.Link(terminalSide, graph.Nodes[k * states + d], multiplier, false, elbows);
                    }
                }

                added++;
            }

            return added;
        }

        /***************************************************/

        // Links the terminal side to the grid side: outward (terminal side first) for a start, inward for an end.
        // Elbows are added only in a turn-expanded graph.
        private static void Link(this RoutingGraph graph, MEPNode terminalSide, MEPNode gridSide, double multiplier, bool outward, int elbows = 0)
        {
            (MEPNode from, MEPNode to) = outward ? (terminalSide, gridSide) : (gridSide, terminalSide);
            CostBreakdown cost = graph.Model.SegmentCost(from.Position, to.Position, multiplier);
            double elbow = graph.TurnExpanded ? elbows * graph.Model.Penalties.Elbow : 0;
            graph.AddRelation(from, to, cost with { Elbow = cost.Elbow + elbow, Total = cost.Total + elbow });
        }

        /***************************************************/

        // Grid direction of an axis-aligned move: 0 east (+X), 1 west (-X), 2 north (+Y), 3 south (-Y), as in Query.Neighbour.
        private static int Direction(Point from, Point to)
        {
            double dx = to.X - from.X;
            double dy = to.Y - from.Y;
            if (Math.Abs(dx) >= Math.Abs(dy))
                return dx > 0 ? 0 : 1;

            return dy > 0 ? 2 : 3;
        }

        /***************************************************/

        // Where a spur leaves a prohibited Space: straight from the marker along +x, -x, +y or -y to the first boundary edge it meets,
        // kept only when half a grid spacing beyond it lies in a routable Space with grid nodes. The shortest of the four.
        private static Point SpurEnd(GridModel grid, int space, Point position, out int outsideSpace, out int direction)
        {
            List<double[]> footprint = grid.Spaces[space].Footprint;
            List<Polyline> outlines = grid.Spaces.Select(s => s.Footprint.ToPolyline(grid.Z)).ToList();
            HashSet<int> spacesWithNodes = new HashSet<int>(Enumerable.Range(0, grid.IsNode.Length).Where(k => grid.IsNode[k]).Select(k => grid.SpaceIndex[k]));
            double reach = footprint.Max(p => p[0]) - footprint.Min(p => p[0]) + footprint.Max(p => p[1]) - footprint.Min(p => p[1]) + grid.Spacing;
            List<Line> edges = Enumerable.Range(0, footprint.Count)
                .Select(i => new Line
                {
                    Start = new Point { X = footprint[i][0], Y = footprint[i][1], Z = grid.Z },
                    End = new Point { X = footprint[(i + 1) % footprint.Count][0], Y = footprint[(i + 1) % footprint.Count][1], Z = grid.Z }
                })
                .Where(e => e.Length() >= BH.oM.Geometry.Tolerance.Distance)
                .ToList();

            Point best = null;
            double bestDistance = double.PositiveInfinity;
            outsideSpace = -1;
            direction = -1;
            Vector[] steps = { Vector.XAxis, -Vector.XAxis, Vector.YAxis, -Vector.YAxis };
            for (int d = 0; d < 4; d++)
            {
                Line ray = new Line { Start = position, End = position + steps[d] * reach };
                Point exit = null;
                double exitDistance = double.PositiveInfinity;
                foreach (Line edge in edges)
                {
                    Point hit = ray.LineIntersection(edge);
                    double distance = hit == null ? double.PositiveInfinity : hit.Distance(position);
                    if (distance > BH.oM.Geometry.Tolerance.Distance && distance < exitDistance)
                    {
                        exit = hit;
                        exitDistance = distance;
                    }
                }

                if (exit == null || exitDistance >= bestDistance)
                    continue;

                int outside = grid.Spaces.SpaceIndex(exit + steps[d] * (grid.Spacing / 2), outlines);
                if (outside < 0 || grid.Spaces[outside].Tier == Tier.Prohibited || !spacesWithNodes.Contains(outside))
                    continue;

                best = exit;
                bestDistance = exitDistance;
                outsideSpace = outside;
                direction = d;
            }

            return best;
        }

        /***************************************************/
    }
}
