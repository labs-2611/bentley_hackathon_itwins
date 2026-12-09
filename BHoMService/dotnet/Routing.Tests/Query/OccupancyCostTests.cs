using System.Linq;
using BH.Engine.Routing;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Query
{
    public class OccupancyCostTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void ToBHoMGraph_OccupiedRow_NoRunAlongItAndACrossingCostsTheCrossover()
        {
            RoutingRequest request = Layout(true, Space(0, 0, 5, 5, Tier.Preferred, "0xa"));
            PenaltyModel model = Model(request, 1);
            Occupancy occupancy = BH.Engine.Routing.Create.Occupancy(model.Grid, request);
            occupancy.Occupy(model.Grid, new LegRoute { Routed = true, GridPoints = Enumerable.Range(10, 5).ToList() });

            RoutingGraph graph = model.ToBHoMGraph(false, occupancy);

            Assert.Multiple(() =>
            {
                Assert.That(Cost(graph, 11, 12), Is.Null, "Along the occupied row.");
                Assert.That(Cost(graph, 7, 12).Reuse, Is.EqualTo(4), "Into the occupied row: the crossover.");
                Assert.That(Cost(graph, 7, 12).Total, Is.EqualTo(1 + 4));
                Assert.That(Cost(graph, 12, 17).Reuse, Is.EqualTo(0), "Out of it again: charged once.");
                Assert.That(Cost(graph, 6, 7).Reuse, Is.EqualTo(0), "Beside it, 1 m away: no adjacency at this spacing.");
            });
        }

        /***************************************************/

        [Test]
        public void ToBHoMGraph_RunBesideCloserThanTheSection_TakesTheAdjacencyMultiplier()
        {
            RoutingRequest request = Layout(true, Space(0, 0, 5, 1, Tier.Preferred, "0xa")) with
            {
                Section = new RoutingSection { Shape = SectionShape.Rectangular, Width = 0.4, Height = 0.3 }
            };
            PenaltyModel model = Model(request, 0.5);
            Occupancy occupancy = BH.Engine.Routing.Create.Occupancy(model.Grid, request);
            occupancy.Occupy(model.Grid, new LegRoute { Routed = true, GridPoints = Enumerable.Range(0, 10).ToList() });

            RoutingGraph graph = model.ToBHoMGraph(false, occupancy);

            // Lanes at y = 0.25 (occupied) and 0.75: 0.5 m apart, closer than 0.4 m + 0.15 m.
            Assert.That(occupancy.Reach, Is.EqualTo(0.55).Within(1e-9));
            Assert.That(Cost(graph, 12, 13).Reuse, Is.EqualTo((1.5 - 1) * 0.5).Within(1e-9));
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static PenaltyModel Model(RoutingRequest request, double spacing)
        {
            return BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, spacing), request);
        }

        /***************************************************/

        private static CostBreakdown Cost(RoutingGraph graph, int from, int to)
        {
            graph.Costs.TryGetValue((graph.Nodes[from].BHoM_Guid, graph.Nodes[to].BHoM_Guid), out CostBreakdown cost);
            return cost;
        }

        /***************************************************/
    }
}
