using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Analytical.Elements;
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

        [TestCase(false, 4)]
        [TestCase(true, 16)]
        public void AddTerminal_OpenRoom_LinksToTheCornersOfItsCell(bool turnExpanded, int relations)
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 5, 5, Tier.Preferred, "0xa")), turnExpanded);
            int before = graph.Graph.Relations.Count;

            TerminalNode terminal = graph.AddTerminal(Terminal("T", 2.3, 2.6, "0xa"), true);

            List<(double, double)> targets = graph.Graph.Relations.Skip(before)
                .Select(r => graph.Graph.Entities[r.Target])
                .Cast<BH.oM.MEP.System.Node>()
                .Select(n => (n.Position.X, n.Position.Y))
                .Distinct()
                .ToList();
            Assert.That(graph.Graph.Relations.Count - before, Is.EqualTo(relations));
            Assert.That(targets, Is.EquivalentTo(new[] { (1.5, 2.5), (2.5, 2.5), (1.5, 3.5), (2.5, 3.5) }));
            Assert.That(terminal.OpenedSpaceId, Is.Null);
            Assert.That(terminal.Spur, Is.Empty);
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

            List<double> sourceX = graph.Graph.Relations.Skip(before)
                .Select(r => ((BH.oM.MEP.System.Node)graph.Graph.Entities[r.Source]).Position.X)
                .ToList();
            Assert.That(sourceX, Is.EqualTo(new[] { 1.5, 1.5 }), "The cell's corners at x = 2.5 are in the other Space.");
        }

        /***************************************************/

        [TestCase(false)]
        [TestCase(true)]
        public void AStarShortestPath_TerminalToTerminal_RecomputedCostIsTheReferenceOptimum(bool turnExpanded)
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 5, 5, Tier.Preferred, "0xa")), turnExpanded);

            CostBreakdown cost = Route(graph, Terminal("A", 0.7, 0.6, "0xa"), Terminal("B", 4.2, 4.4, "0xa"), out double reference, out _, out _);

            Assert.That(cost.Total, Is.EqualTo(reference).Within(1e-9));
            // Terminal links run straight to the nearest grid nodes, so they may be diagonal: the bound is the straight distance.
            Assert.That(cost.Length, Is.GreaterThanOrEqualTo(System.Math.Sqrt(3.5 * 3.5 + 3.8 * 3.8)));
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
        private static RoutingRequest SpurLayout()
        {
            return Layout(true, Space(0, 0, 10, 2, Tier.Preferred, "0xc"), Space(0, 2, 10, 8, Tier.Prohibited, "0xd")) with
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
            return graph.PathCost(result.Relations);
        }

        /***************************************************/

        private static (double, double) Xy(Point point)
        {
            return (point.X, point.Y);
        }

        /***************************************************/
    }
}
