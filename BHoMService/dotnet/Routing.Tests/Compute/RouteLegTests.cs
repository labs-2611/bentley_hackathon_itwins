using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Geometry;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Compute
{
    public class RouteLegTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void RouteLeg_StraightCorridor_RisersAndOneStraightRun()
        {
            PenaltyModel model = Model(Layout(true, Space(0, 0, 10, 1, Tier.Preferred, "0xa")));

            LegRoute leg = model.RouteLeg(Terminal("A", 0.5, 0.5, "0xa"), Terminal("B", 9.5, 0.5, "0xa"), true);

            Assert.Multiple(() =>
            {
                Assert.That(leg.Routed, Is.True);
                Assert.That(leg.Path.Select(Xyz), Is.EqualTo(new[] { (0.5, 0.5, 1.0), (0.5, 0.5, 3.15), (9.5, 0.5, 3.15), (9.5, 0.5, 1.0) }).Within(1e-9));
                Assert.That(leg.Elbows, Is.EqualTo(2), "One where each riser meets the run.");
                Assert.That(leg.Cost.Length, Is.EqualTo(9 + 2 * 2.15).Within(1e-9));
                Assert.That(leg.Cost.Elbow, Is.EqualTo(2 * 2).Within(1e-9));
                Assert.That(leg.Cost.Total, Is.EqualTo(9 + 2 * 2.15 + 4).Within(1e-9));
                Assert.That(leg.SearchCost.Total, Is.EqualTo(9).Within(1e-9), "The search costs only the run on the routing plane.");
                Assert.That(leg.GridPoints, Is.EqualTo(Enumerable.Range(0, 10)));
                Assert.That(leg.Crossings, Is.Empty);
            });
        }

        /***************************************************/

        [Test]
        public void RouteLeg_ProhibitedRoomInTheWay_DetoursWithTheFewestElbows()
        {
            PenaltyModel model = Model(Layout(true,
                Space(0, 0, 2, 4, Tier.Preferred, "0xa"),
                Space(2, 0, 4, 2, Tier.Prohibited, "0xb"),
                Space(2, 2, 4, 4, Tier.Preferred, "0xc"),
                Space(4, 0, 6, 4, Tier.Preferred, "0xd")));

            LegRoute leg = model.RouteLeg(Terminal("A", 0.5, 0.5, "0xa"), Terminal("B", 5.5, 0.5, "0xd"), true);

            // Up, across above the prohibited room, and down: 9 m with two turns on the grid, rather than 9 m with four.
            Assert.That(leg.Path.Select(Xyz), Is.EqualTo(new[]
            {
                (0.5, 0.5, 1.0), (0.5, 0.5, 3.15), (0.5, 2.5, 3.15), (5.5, 2.5, 3.15), (5.5, 0.5, 3.15), (5.5, 0.5, 1.0)
            }).Within(1e-9));
            Assert.That(leg.SearchCost.Total, Is.EqualTo(9 + 2 * 2).Within(1e-9));
            Assert.That(leg.Cost.Elbow, Is.EqualTo(4 * 2).Within(1e-9));
        }

        /***************************************************/

        [TestCase(2.0, 1, 8.0)]
        [TestCase(0.0, 0, 7.0)]
        public void RouteLeg_WallOrDoorway_TradesElbowsAgainstThePenetration(double elbow, int walls, double searchCost)
        {
            RoutingRequest request = Layout(true, Space(0, 0, 3, 3, Tier.Preferred, "0xa"), Space(3, 0, 6, 3, Tier.Preferred, "0xb")) with
            {
                Walls = new List<RoutingLinearElement> { Wall(3, 0, 3, 2, "0x21") }
            };
            request = request with { Penalties = request.Penalties with { Elbow = elbow } };

            LegRoute leg = Model(request).RouteLeg(Terminal("A", 1.5, 0.5, "0xa"), Terminal("B", 4.5, 0.5, "0xb"), true);

            // Straight through the wall: 3 m + 5. Through the doorway at y = 2.5: 7 m + two turns.
            Assert.That(leg.Crossings.Count(c => c.ElementId == "0x21"), Is.EqualTo(walls));
            Assert.That(leg.SearchCost.Total, Is.EqualTo(searchCost).Within(1e-9));
        }

        /***************************************************/

        [TestCase(3.0, 1)]
        [TestCase(30.0, 0)]
        public void RouteLeg_BeamWithAGapAtOneEnd_HigherPenaltyGoesRoundIt(double beamPenetration, int beams)
        {
            RoutingRequest request = Layout(true, Space(0, 0, 6, 4, Tier.Preferred, "0xa")) with
            {
                Beams = new List<RoutingLinearElement> { Beam(3, 0, 3, 3, 3.0, "0x31") }
            };
            request = request with { Penalties = request.Penalties with { BeamPenetration = beamPenetration } };

            LegRoute leg = Model(request).RouteLeg(Terminal("A", 1.5, 0.5, "0xa"), Terminal("B", 4.5, 0.5, "0xa"), true);

            // Under the beam: 3 m + the penalty. Round its end at y = 3.5: 9 m + two turns, 13.
            Assert.That(leg.Crossings.Count(c => c.ElementId == "0x31"), Is.EqualTo(beams));
            Assert.That(leg.SearchCost.Total, Is.EqualTo(System.Math.Min(3 + beamPenetration, 13)).Within(1e-9));
        }

        /***************************************************/

        [Test]
        public void RouteLeg_CorridorOrHighRoom_TakesTheLongerCorridor()
        {
            PenaltyModel model = Model(Layout(true,
                Space(0, 0, 1, 4, Tier.Preferred, "0xa"),
                Space(1, 0, 5, 1, Tier.Preferred, "0xb"),
                Space(1, 1, 5, 4, Tier.High, "0xc"),
                Space(5, 0, 6, 4, Tier.Preferred, "0xd")));

            LegRoute leg = model.RouteLeg(Terminal("A", 0.5, 1.5, "0xa"), Terminal("B", 5.5, 1.5, "0xd"), false);

            // 7 m along the corridor at 1.0 beats 5 m through the High room at 1.5.
            Assert.That(leg.SearchCost.Total, Is.EqualTo(7).Within(1e-9));
            Assert.That(leg.SearchCost.Room, Is.EqualTo(0));
            Assert.That(leg.Path.Where(p => p.X > 1 && p.X < 5).Select(p => p.Y), Is.All.EqualTo(0.5));
        }

        /***************************************************/

        [Test]
        public void RouteLeg_EndBehindAProhibitedRoom_FailsAsUnreachable()
        {
            PenaltyModel model = Model(Layout(true,
                Space(0, 0, 2, 2, Tier.Preferred, "0xa"),
                Space(2, 0, 4, 2, Tier.Prohibited, "0xb"),
                Space(4, 0, 6, 2, Tier.Preferred, "0xc")));

            LegRoute leg = model.RouteLeg(Terminal("A", 1, 1, "0xa"), Terminal("B", 5, 1, "0xc"), false);

            Assert.That(leg.Routed, Is.False);
            Assert.That(leg.Message, Is.EqualTo("B is unreachable from A."));
            Assert.That(leg.Path, Is.Empty);
        }

        /***************************************************/

        [Test]
        public void RouteLeg_StopInAnEnclosedProhibitedRoom_FailsWithTheReason()
        {
            PenaltyModel model = Model(Layout(true, Space(0, 0, 4, 4, Tier.Prohibited, "0xd")));

            LegRoute leg = model.RouteLeg(Terminal("S", 2.2, 2.2, "0xd"), Terminal("S", 2.2, 2.2, "0xd"), false);

            Assert.That(leg.Routed, Is.False);
            Assert.That(leg.Message, Does.Contain("no part of its boundary adjoins a routable Space"));
        }

        /***************************************************/

        [Test]
        public void RouteLeg_ArcRequestRiserToS1_AStarAndDijkstraAgree()
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));
            PenaltyModel model = BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 2), request);
            RoutingStop stop = request.Stops.Single(s => s.Name == "S1");

            LegRoute astar = model.RouteLeg(request.Origin, stop, true, RoutingAlgorithm.AStar);
            LegRoute dijkstra = model.RouteLeg(request.Origin, stop, true, RoutingAlgorithm.Dijkstra);

            Assert.Multiple(() =>
            {
                Assert.That(astar.Routed && dijkstra.Routed, Is.True);
                Assert.That(astar.SearchCost.Total, Is.EqualTo(dijkstra.SearchCost.Total).Within(1e-9));
                Assert.That(astar.OpenedSpaceIds, Is.EqualTo(new[] { stop.SpaceId }));
                Assert.That(Xyz(astar.Path.First()), Is.EqualTo(Xyz(request.Origin.Position)));
                Assert.That(Xyz(astar.Path.Last()), Is.EqualTo(Xyz(stop.Position)));
            });
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static PenaltyModel Model(RoutingRequest request)
        {
            return BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 1), request);
        }

        /***************************************************/

        private static (double, double, double) Xyz(Point point)
        {
            return (point.X, point.Y, point.Z);
        }

        /***************************************************/

        private static (double, double, double) Xyz(double[] position)
        {
            return (position[0], position[1], position[2]);
        }

        /***************************************************/
    }
}
