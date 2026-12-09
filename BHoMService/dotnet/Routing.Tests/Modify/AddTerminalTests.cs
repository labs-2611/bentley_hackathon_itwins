using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Analytical.Elements;
using BH.oM.Analytical.Graph;
using BH.oM.Geometry;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;
using AQuery = BH.Engine.Analytical.Query;

namespace BH.Tests.Engine.Routing.Modify
{
    public class AddTerminalTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [TestCase(false)]
        [TestCase(true)]
        public void AddTerminal_OpenRoom_LShapedLinksToTheCornersOfItsCell(bool turnExpanded)
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 5, 5, Tier.Preferred, "0xa")), turnExpanded);
            int before = graph.Graph.Relations.Count;

            TerminalNode terminal = graph.AddTerminal(Terminal("T", 2.3, 2.6, "0xa"), true);

            List<IRelation> links = graph.Graph.Relations.Skip(before).ToList();
            List<IRelation> toGrid = links.Where(r => GridIndex(graph, r.Target) >= 0).ToList();
            List<(double, double)> bends = links.Where(r => r.Source == terminal.Node.BHoM_Guid).Select(r => Xy(Position(graph, r.Target))).ToList();
            Assert.Multiple(() =>
            {
                // The marker's axis lines meet the cell's edges at four bend nodes, each leading on to the two corners on that edge.
                Assert.That(links, Has.Count.EqualTo(4 + 8));
                Assert.That(bends, Is.EquivalentTo(new[] { (1.5, 2.6), (2.5, 2.6), (2.3, 2.5), (2.3, 3.5) }), "Bends sit exactly on the cell edges and the marker's axis lines.");
                Assert.That(toGrid.Select(r => Xy(Position(graph, r.Target))).Distinct(), Is.EquivalentTo(new[] { (1.5, 2.5), (2.5, 2.5), (1.5, 3.5), (2.5, 3.5) }));
                Assert.That(links.Where(r => !IsAxisAligned(Position(graph, r.Source), Position(graph, r.Target))), Is.Empty, "No diagonal links.");
                Assert.That(toGrid.Select(r => graph.Costs[(r.Source, r.Target)].Elbow), Is.All.EqualTo(turnExpanded ? 2 : 0), "The bend is an elbow.");
                if (turnExpanded)
                    Assert.That(toGrid.Where(r => GridIndex(graph, r.Target) % 4 != Direction(Position(graph, r.Source), Position(graph, r.Target))), Is.Empty,
                        "Each link reaches only the direction copy it arrives in.");
                Assert.That(terminal.OpenedSpaceId, Is.Null);
                Assert.That(terminal.Spur, Is.Empty);
            });
        }

        /***************************************************/

        [Test]
        public void AddTerminal_OnAGridPoint_LinksOnlyToThatNode()
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 5, 5, Tier.Preferred, "0xa")), false);
            int before = graph.Graph.Relations.Count;

            graph.AddTerminal(Terminal("T", 2.5, 2.5, "0xa"), true);

            Assert.That(graph.Graph.Relations.Count - before, Is.EqualTo(1));
        }

        /***************************************************/

        [Test]
        public void AddTerminal_NearTheEdgeOfItsSpace_LinksOnlyWithinIt()
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 2, 2, Tier.Preferred, "0xa"), Space(2, 0, 4, 2, Tier.Preferred, "0xb")), false);
            int before = graph.Graph.Relations.Count;

            graph.AddTerminal(Terminal("T", 1.9, 1.0, "0xa"), false);

            List<IRelation> links = graph.Graph.Relations.Skip(before).ToList();
            Assert.That(links.Where(r => GridIndex(graph, r.Source) >= 0).Select(r => Position(graph, r.Source).X), Is.All.EqualTo(1.5),
                "The cell's corners at x = 2.5 are in the other Space.");
            Assert.That(links.SelectMany(r => new[] { Position(graph, r.Source).X, Position(graph, r.Target).X }), Is.All.LessThan(2));
        }

        /***************************************************/

        [TestCase(false)]
        [TestCase(true)]
        public void AStarShortestPath_TerminalToTerminal_RecomputedCostIsTheReferenceOptimum(bool turnExpanded)
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 5, 5, Tier.Preferred, "0xa")), turnExpanded);

            CostBreakdown cost = Route(graph, Terminal("A", 0.7, 0.6, "0xa"), Terminal("B", 4.2, 4.4, "0xa"), out double reference, out _, out _);

            // No diagonals, so in an open room the path is as long as the Manhattan distance.
            Assert.That(cost.Total, Is.EqualTo(reference).Within(1e-9));
            Assert.That(cost.Length, Is.EqualTo(3.5 + 3.8).Within(1e-9));
        }

        /***************************************************/

        [TestCase(true)]
        [TestCase(false)]
        public void AddTerminal_StopInProhibitedRoom_SpurToTheCorridorCountsTheWallOnce(bool stopIsStart)
        {
            RoutingGraph graph = Graph(SpurLayout(), true);
            RoutingTerminal stop = Terminal("S", 3.3, 3.7, "0xd");
            RoutingTerminal corridor = Terminal("C", 8.6, 1.0, "0xc");

            CostBreakdown cost = stopIsStart
                ? Route(graph, stop, corridor, out double reference, out TerminalNode spur, out _)
                : Route(graph, corridor, stop, out reference, out _, out spur);

            Assert.Multiple(() =>
            {
                Assert.That(spur.OpenedSpaceId, Is.EqualTo("0xd"));
                Assert.That(spur.Spur.Select(Xy), Is.EqualTo(new[] { (3.3, 2.85), (3.3, 2.0) }).Within(1e-9));
                Assert.That(cost.Wall, Is.EqualTo(5), "The room's wall, crossed once where the spur meets the boundary.");
                Assert.That(cost.Room, Is.EqualTo((4 - 1) * 1.7).Within(1e-9), "The spur at the low multiplier; the corridor is preferred.");
                Assert.That(cost.Total, Is.EqualTo(reference).Within(1e-9));
            });
        }

        /***************************************************/

        [Test]
        public void AddTerminal_SpurEndingInLineWithGridNodes_TurnsOffItWithAnElbow()
        {
            // Without the half-spacing offset the corridor's top row of nodes lies on the room's boundary, where the spur ends.
            RoutingGraph graph = Graph(SpurLayout(false), true);
            int before = graph.Graph.Relations.Count;

            TerminalNode terminal = graph.AddTerminal(Terminal("S", 3.3, 3.7, "0xd"), true);

            List<IRelation> links = graph.Graph.Relations.Skip(before).Where(r => GridIndex(graph, r.Target) >= 0).ToList();
            Assert.Multiple(() =>
            {
                Assert.That(Xy(terminal.Spur.Last()), Is.EqualTo((3.3, 2.0)).Within(1e-9));
                Assert.That(links.Select(r => Xy(Position(graph, r.Source))), Is.All.EqualTo((3.3, 2.0)), "Straight from the spur's end along the row, with no bend.");
                Assert.That(links.Select(r => Xy(Position(graph, r.Target))), Is.EquivalentTo(new[] { (3.0, 2.0), (4.0, 2.0) }));
                Assert.That(links.Select(r => graph.Costs[(r.Source, r.Target)].Elbow), Is.All.EqualTo(2), "Turning off the spur is an elbow.");
            });
        }

        /***************************************************/

        [Test]
        public void AddTerminal_StopNearTheOuterWall_SpurGoesToTheRoutableNeighbourInstead()
        {
            RoutingGraph graph = Graph(SpurLayout(), false);

            TerminalNode terminal = graph.AddTerminal(Terminal("S", 0.6, 5.0, "0xd"), true);

            Assert.That(Xy(terminal.Spur.Last()), Is.EqualTo((0.6, 2.0)).Within(1e-9));
        }

        /***************************************************/

        [Test]
        public void AddTerminal_ProhibitedRoomWithNoRoutableNeighbour_ReturnsNull()
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 4, 4, Tier.Prohibited, "0xd")), false);

            Assert.That(graph.AddTerminal(Terminal("S", 2.2, 2.2, "0xd"), true), Is.Null);
        }

        /***************************************************/

        [TestCase("S1", 21.0, 30.943372)]
        [TestCase("S2", 30.0, 19.102961)]
        [TestCase("S3", 9.888459, 26.0)]
        public void AddTerminal_ArcRequestStopsInNoRouteRooms_SpurToTheNearestPassageOrCorridor(string name, double x, double y)
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));
            RoutingGraph graph = BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 1), request).ToBHoMGraph(false);
            RoutingStop stop = request.Stops.Single(s => s.Name == name);

            CostBreakdown cost = Route(graph, stop, request.Origin, out double reference, out TerminalNode terminal, out _);

            Assert.Multiple(() =>
            {
                Assert.That(terminal.OpenedSpaceId, Is.EqualTo(stop.SpaceId));
                Assert.That(Xy(terminal.Spur.Last()), Is.EqualTo((x, y)).Within(1e-6));
                Assert.That(cost.Total, Is.EqualTo(reference).Within(1e-9));
            });
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        // A preferred corridor along the south of a prohibited room, with a wall between them. The room's west and north edges are the outer walls.
        private static RoutingRequest SpurLayout(bool offsetHalfSpacing = true)
        {
            return Layout(offsetHalfSpacing, Space(0, 0, 10, 2, Tier.Preferred, "0xc"), Space(0, 2, 10, 8, Tier.Prohibited, "0xd")) with
            {
                Walls = new List<RoutingLinearElement> { Wall(0, 2, 10, 2, "0x21") }
            };
        }

        /***************************************************/

        private static RoutingGraph Graph(RoutingRequest request, bool turnExpanded)
        {
            return BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 1), request).ToBHoMGraph(turnExpanded);
        }

        /***************************************************/

        private static CostBreakdown Route(RoutingGraph graph, RoutingTerminal from, RoutingTerminal to, out double reference, out TerminalNode start, out TerminalNode end)
        {
            start = graph.AddTerminal(from, true);
            end = graph.AddTerminal(to, false);

            ShortestPathResult result = AQuery.AStarShortestPath(graph.Graph, start.Node, end.Node);
            reference = BH.Engine.Routing.Compute.ReferenceShortestPathCost(graph.Graph, start.Node, end.Node);

            Assert.That(result?.Relations, Is.Not.Null.And.Not.Empty, "BHoM A* found no path.");
            List<Point> path = result.Path.Select(n => ((BH.oM.MEP.System.Node)n).Position).ToList();
            Assert.That(Enumerable.Range(1, path.Count - 1).Where(i => !IsAxisAligned(path[i - 1], path[i])), Is.Empty, "No diagonal pieces.");
            return graph.PathCost(result.Relations);
        }

        /***************************************************/

        private static (double, double) Xy(Point point)
        {
            return (point.X, point.Y);
        }

        /***************************************************/

        private static Point Position(RoutingGraph graph, System.Guid node)
        {
            return ((BH.oM.MEP.System.Node)graph.Graph.Entities[node]).Position;
        }

        /***************************************************/

        // Index into RoutingGraph.Nodes, or -1 for a marker, spur or bend node.
        private static int GridIndex(RoutingGraph graph, System.Guid node)
        {
            return System.Array.FindIndex(graph.Nodes, n => n != null && n.BHoM_Guid == node);
        }

        /***************************************************/

        private static bool IsAxisAligned(Point a, Point b)
        {
            return System.Math.Abs(a.X - b.X) < 1e-9 || System.Math.Abs(a.Y - b.Y) < 1e-9;
        }

        /***************************************************/

        // 0 east, 1 west, 2 north, 3 south, as RoutingGraph.Nodes orders the direction copies.
        private static int Direction(Point from, Point to)
        {
            if (System.Math.Abs(to.X - from.X) > System.Math.Abs(to.Y - from.Y))
                return to.X > from.X ? 0 : 1;
            return to.Y > from.Y ? 2 : 3;
        }

        /***************************************************/
    }
}
