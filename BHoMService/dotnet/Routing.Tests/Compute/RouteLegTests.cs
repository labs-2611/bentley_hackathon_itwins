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
