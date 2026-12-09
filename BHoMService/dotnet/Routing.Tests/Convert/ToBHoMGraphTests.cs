using System;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Analytical.Elements;
using BH.oM.Analytical.Graph;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;
using AQuery = BH.Engine.Analytical.Query;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.Tests.Engine.Routing.Convert
{
    public class ToBHoMGraphTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void ToBHoMGraph_Plain_OneNodePerPointAndARelationEachWay()
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 3, 1, Tier.Preferred)), false);

            Assert.That(graph.Graph.Entities, Has.Count.EqualTo(3));
            Assert.That(graph.Graph.Relations, Has.Count.EqualTo(4));
            Assert.That(graph.Graph.Relations.Select(r => r.Weight), Is.All.EqualTo(1));
        }

        /***************************************************/

        [Test]
        public void ToBHoMGraph_Plain_LeavesOutPointsThatAreNotNodes()
        {
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 2, 1, Tier.Preferred), Space(2, 0, 4, 1, Tier.Prohibited)), false);

            Assert.That(graph.Graph.Entities, Has.Count.EqualTo(2));
            Assert.That(graph.Graph.Relations, Has.Count.EqualTo(2));
            Assert.That(graph.Nodes.Skip(2), Is.All.Null);
        }

        /***************************************************/

        [Test]
        public void ToBHoMGraph_TurnExpanded_StraightCostsTheEdgeTurningAddsTheElbowReversingIsAbsent()
        {
            // 3 × 3 open room; centre point 4, arrived at heading east (state 4 × 4 + 0).
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 3, 3, Tier.Preferred)), true);
            MEPNode centreEast = graph.Nodes[4 * 4 + 0];

            Assert.Multiple(() =>
            {
                Assert.That(graph.Graph.Entities, Has.Count.EqualTo(36));
                Assert.That(graph.Graph.Relations, Has.Count.EqualTo(3 * 2 * 12), "Three arrival headings for each way along each of the 12 edges.");
                Assert.That(Weight(graph, centreEast, graph.Nodes[5 * 4 + 0]), Is.EqualTo(1), "Straight on, east.");
                Assert.That(Weight(graph, centreEast, graph.Nodes[7 * 4 + 2]), Is.EqualTo(3), "Turn north: 1 + elbow 2 / 1 m.");
                Assert.That(Weight(graph, centreEast, graph.Nodes[3 * 4 + 1]), Is.NaN, "No reversing west.");
                Assert.That(graph.Costs[(centreEast.BHoM_Guid, graph.Nodes[7 * 4 + 2].BHoM_Guid)].Elbow, Is.EqualTo(2));
            });
        }

        /***************************************************/

        [TestCase(false, 8.0, 0.0)]
        [TestCase(true, 10.0, 2.0)]
        public void AStarShortestPath_OpenRoomCornerToCorner_CostMatchesReference(bool turnExpanded, double total, double elbow)
        {
            // 5 × 5 open room: 8 m corner to corner; the turn-expanded graph takes the single-elbow L.
            RoutingGraph graph = Graph(Layout(true, Space(0, 0, 5, 5, Tier.Preferred)), turnExpanded);

            CostBreakdown cost = AStarCost(graph, 0, 24, out double reference);

            Assert.That(cost.Total, Is.EqualTo(total).Within(1e-9));
            Assert.That(cost.Elbow, Is.EqualTo(elbow).Within(1e-9));
            Assert.That(cost.Total, Is.EqualTo(reference).Within(1e-9));
        }

        /***************************************************/

        [TestCase(false)]
        [TestCase(true)]
        public void AStarShortestPath_ArcRequestAt2m_RecomputedCostIsTheReferenceOptimum(bool turnExpanded)
        {
            // From (7, 17) in Plant / riser to (57, 35) in the Meeting suite, across walls, beams and tiers.
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));
            GridModel grid = BH.Engine.Routing.Create.GridModel(request, 2);
            RoutingGraph graph = BH.Engine.Routing.Create.PenaltyModel(grid, request).ToBHoMGraph(turnExpanded);

            CostBreakdown cost = AStarCost(graph, 3 + 8 * 30, 28 + 17 * 30, out double reference);

            Assert.That(cost.Total, Is.EqualTo(reference).Within(1e-9));
            Assert.That(cost.Total, Is.EqualTo(cost.Length + cost.Room + cost.Elbow + cost.Wall + cost.Beam + cost.Reuse).Within(1e-9));
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static RoutingGraph Graph(RoutingRequest request, bool turnExpanded)
        {
            return BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 1), request).ToBHoMGraph(turnExpanded);
        }

        /***************************************************/

        private static double Weight(RoutingGraph graph, MEPNode from, MEPNode to)
        {
            IRelation relation = graph.Graph.Relations.FirstOrDefault(r => r.Source == from.BHoM_Guid && r.Target == to.BHoM_Guid);
            return relation?.Weight ?? double.NaN;
        }

        /***************************************************/

        // Runs BHoM A* between two grid points through zero-length virtual terminals joined to every state of each point.
        private static CostBreakdown AStarCost(RoutingGraph graph, int from, int to, out double reference)
        {
            MEPNode start = Terminal(graph, from, true);
            MEPNode end = Terminal(graph, to, false);

            ShortestPathResult result = AQuery.AStarShortestPath(graph.Graph, start, end);
            reference = BH.Engine.Routing.Compute.ReferenceShortestPathCost(graph.Graph, start, end);

            Assert.That(result?.Relations, Is.Not.Null.And.Not.Empty, "BHoM A* found no path.");
            return graph.PathCost(result.Relations);
        }

        /***************************************************/

        private static MEPNode Terminal(RoutingGraph graph, int k, bool outgoing)
        {
            int states = graph.TurnExpanded ? 4 : 1;
            MEPNode terminal = new MEPNode { Position = graph.Model.Grid.Position(k), Name = outgoing ? "start" : "end" };
            graph.Graph.Entities[terminal.BHoM_Guid] = terminal;
            for (int d = 0; d < states; d++)
            {
                Guid state = graph.Nodes[k * states + d].BHoM_Guid;
                (Guid source, Guid target) = outgoing ? (terminal.BHoM_Guid, state) : (state, terminal.BHoM_Guid);
                graph.Graph.Relations.Add(new Relation { Source = source, Target = target, Weight = 1 });
                graph.Costs[(source, target)] = new CostBreakdown();
            }

            return terminal;
        }

        /***************************************************/
    }
}
