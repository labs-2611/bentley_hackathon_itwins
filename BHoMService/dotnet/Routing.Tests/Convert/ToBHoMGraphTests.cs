using System.Linq;
using BH.Engine.Routing;
using BH.oM.Analytical.Graph;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;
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
    }
}
