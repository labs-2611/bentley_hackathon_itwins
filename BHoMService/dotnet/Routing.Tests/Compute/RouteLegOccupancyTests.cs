using System;
using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Compute
{
    public class RouteLegOccupancyTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void RouteLeg_CrossingAnEarlierLeg_CountsOneCrossover()
        {
            RoutingRequest request = Layout(true, Space(0, 0, 5, 5, Tier.Preferred, "0xa"));
            PenaltyModel model = Model(request, 1);
            Occupancy occupancy = BH.Engine.Routing.Create.Occupancy(model.Grid, request);
            occupancy.Occupy(model.Grid, model.RouteLeg(Terminal("A", 0.5, 2.5, "0xa"), Terminal("B", 4.5, 2.5, "0xa"), true));

            LegRoute leg = model.RouteLeg(Terminal("C", 2.5, 0.5, "0xa"), Terminal("D", 2.5, 4.5, "0xa"), true, RoutingAlgorithm.AStar, occupancy);

            Assert.That(leg.Crossovers, Is.EqualTo(1));
            Assert.That(leg.SearchCost.Reuse, Is.EqualTo(4));
            Assert.That(leg.SearchCost.Total, Is.EqualTo(4 + 4));
        }

        /***************************************************/

        [Test]
        public void RouteLeg_ReturnLeg_RunsBesideTheOutboundLegAndBackIntoThePlantRoom()
        {
            RoutingRequest request = Layout(true, Space(0, 0, 1, 1, Tier.Preferred, "0xp"), Space(1, 0, 10, 2, Tier.Preferred, "0xa")) with
            {
                Origin = Terminal("O", 0.5, 0.5, "0xp")
            };
            PenaltyModel model = Model(request, 1);
            RoutingTerminal stop = Terminal("S", 9.5, 0.5, "0xa");
            Occupancy occupancy = BH.Engine.Routing.Create.Occupancy(model.Grid, request);
            LegRoute outbound = model.RouteLeg(request.Origin, stop, true, RoutingAlgorithm.AStar, occupancy);
            occupancy.Occupy(model.Grid, outbound);

            LegRoute back = model.RouteLeg(stop, request.Origin, true, RoutingAlgorithm.AStar, occupancy);

            // The plant room's only grid point is reached from (1.5, 0.5), which the outbound leg passes through:
            // the edge into the plant room is exempt, and stepping down onto (1.5, 0.5) from the other lane is one crossover.
            List<(int, int)> outboundEdges = Edges(outbound);
            Assert.Multiple(() =>
            {
                Assert.That(back.Routed, Is.True);
                Assert.That(Edges(back).Where(e => e.Item1 != 0), Is.All.Matches<(int, int)>(e => !outboundEdges.Contains(e)));
                Assert.That(back.Path.Count(p => Math.Abs(p.Y - 1.5) < 1e-9), Is.EqualTo(2), "One run along the other lane.");
                Assert.That(back.Crossovers, Is.EqualTo(1));
            });

            occupancy.ExemptSpaces.Clear();
            Assert.That(model.RouteLeg(stop, request.Origin, true, RoutingAlgorithm.AStar, occupancy).Routed, Is.False, "Without the exemption the plant room is shut off.");
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static PenaltyModel Model(RoutingRequest request, double spacing)
        {
            return BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, spacing), request);
        }

        /***************************************************/

        private static List<(int, int)> Edges(LegRoute leg)
        {
            return Enumerable.Range(1, leg.GridPoints.Count - 1)
                .Select(i => (Math.Min(leg.GridPoints[i - 1], leg.GridPoints[i]), Math.Max(leg.GridPoints[i - 1], leg.GridPoints[i])))
                .ToList();
        }

        /***************************************************/
    }
}
