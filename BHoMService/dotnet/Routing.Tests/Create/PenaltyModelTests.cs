using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Create
{
    public class PenaltyModelTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void EdgeCost_ThroughWallIntoHighSpace_AddsWallAndRoomParts()
        {
            // Points at x = 0.5, 1.5 | 2.5, 3.5; the wall is at x = 2 between a Preferred and a High Space.
            PenaltyModel model = Model(Two(Tier.Preferred, Tier.High), Wall(2, 0, 2, 1, "0x21"));

            CostBreakdown cost = model.EdgeCost(1, 2);
            List<Crossing> crossings = model.Crossings(2, 1);

            Assert.Multiple(() =>
            {
                Assert.That(cost.Length, Is.EqualTo(1));
                Assert.That(cost.Room, Is.EqualTo(0.5));
                Assert.That(cost.Wall, Is.EqualTo(5));
                Assert.That(cost.Beam, Is.EqualTo(0));
                Assert.That(cost.Total, Is.EqualTo(6.5));
                Assert.That(cost.Weight(), Is.EqualTo(6.5));
                Assert.That(crossings.Select(c => (c.Kind, c.ElementId, c.Position.X, c.Position.Y, c.Position.Z)),
                    Is.EqualTo(new[] { (PenetrationKind.Wall, "0x21", 2.0, 0.5, 3.15) }));
                Assert.That(model.EdgeCost(0, 1).Total, Is.EqualTo(1), "Inside the Preferred Space with nothing crossed.");
            });
        }

        /***************************************************/

        [Test]
        public void EdgeCost_ThroughDoorwayGap_IsFree()
        {
            PenaltyModel model = Model(Two(Tier.Preferred, Tier.Preferred), Wall(2, 0, 2, 0.2), Wall(2, 0.8, 2, 1));

            Assert.That(model.EdgeCost(1, 2).Total, Is.EqualTo(1));
        }

        /***************************************************/

        [TestCase(3.0, 3)]
        [TestCase(3.3, 0)]
        public void EdgeCost_Beam_CountsOnlyWhenItSpansTheRoutingHeight(double beamZMin, double beamCost)
        {
            RoutingRequest request = Two(Tier.Preferred, Tier.Preferred) with
            {
                Beams = new List<RoutingLinearElement> { Beam(2, 0, 2, 1, beamZMin) }
            };
            PenaltyModel model = BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 1), request);

            Assert.That(model.EdgeCost(1, 2).Beam, Is.EqualTo(beamCost));
        }

        /***************************************************/

        [Test]
        public void EdgeCost_BetweenTiers_TakesTheHigherMultiplier()
        {
            PenaltyModel model = Model(Two(Tier.High, Tier.Low));

            Assert.That(model.EdgeCost(1, 2).Room, Is.EqualTo(3));
            Assert.That(model.EdgeCost(0, 1).Room, Is.EqualTo(0.5));
        }

        /***************************************************/

        [Test]
        public void EdgeCost_NotNeighbours_ReturnsNull()
        {
            PenaltyModel model = Model(Two(Tier.Preferred, Tier.Preferred));

            Assert.That(model.EdgeCost(0, 2), Is.Null);
            Assert.That(model.EdgeCost(3, 4), Is.Null, "Point 3 is the end of the only row.");
        }

        /***************************************************/

        [Test]
        public void PenaltyModel_TierMultiplierBelowOne_ReturnsNull()
        {
            RoutingRequest request = Two(Tier.Preferred, Tier.High);
            request = request with { Penalties = request.Penalties with { TierMultipliers = request.Penalties.TierMultipliers with { High = 0.5 } } };

            Assert.That(BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 1), request), Is.Null);
        }

        /***************************************************/

        [Test]
        public void PenaltyModel_ArcRequest_EveryWeightAtLeastOneAndCorridorCrossesNineBeams()
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));
            GridModel grid = BH.Engine.Routing.Create.GridModel(request, 1);
            PenaltyModel model = BH.Engine.Routing.Create.PenaltyModel(grid, request);

            List<double> weights = Enumerable.Range(0, grid.IsNode.Length)
                .SelectMany(k => new[] { k + 1, k + grid.CountX }.Where(n => n < grid.IsNode.Length && (n == k + grid.CountX || n % grid.CountX != 0)).Select(n => (k, n)))
                .Where(e => grid.IsNode[e.Item1] && grid.IsNode[e.Item2])
                .Select(e => model.EdgeCost(e.Item1, e.Item2).Weight())
                .ToList();

            // South cross corridor row at y = 13.5, from x = 0.5 to 59.5: beams at x = 6 … 54, no walls.
            int row = 13 * grid.CountX;
            List<CostBreakdown> corridor = Enumerable.Range(row, grid.CountX - 1).Select(k => model.EdgeCost(k, k + 1)).ToList();

            Assert.Multiple(() =>
            {
                Assert.That(weights, Is.All.GreaterThanOrEqualTo(1));
                Assert.That(corridor.Sum(c => c.Beam), Is.EqualTo(9 * 3));
                Assert.That(corridor.Sum(c => c.Wall), Is.EqualTo(0));
                Assert.That(corridor.Sum(c => c.Total), Is.EqualTo(59 + 9 * 3));
            });
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static RoutingRequest Two(Tier west, Tier east)
        {
            return Layout(true, Space(0, 0, 2, 1, west), Space(2, 0, 4, 1, east));
        }

        /***************************************************/

        private static PenaltyModel Model(RoutingRequest request, params RoutingLinearElement[] walls)
        {
            request = request with { Walls = walls.ToList() };
            return BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 1), request);
        }

        /***************************************************/
    }
}
