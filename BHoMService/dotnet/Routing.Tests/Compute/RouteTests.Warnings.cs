using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Compute
{
    // Warnings and partial runs. The Corridor and Stop helpers are in RouteTests.cs.
    public partial class RouteTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void Route_StopInAProhibitedLab_ReachedBySpurOnBothLegsWithAWarning()
        {
            RoutingRequest request = Corridor(Space(4, 2, 8, 6, Tier.Prohibited, "0xl")) with
            {
                Stops = new List<RoutingStop> { Stop("S1", 6, 4, "0xl") }
            };

            RoutingResponse response = request.Route();

            Assert.Multiple(() =>
            {
                Assert.That(response.Status, Is.EqualTo(RunStatus.Ok));
                Assert.That(response.Legs.Select(l => l.OpenedSpaceIds), Is.All.EqualTo(new[] { "0xl" }));
                Assert.That(response.Warnings.Select(w => (w.Code, w.StopId, w.ElementId)), Is.EqualTo(new[] { ("stopInProhibitedSpace", "S1", "0xl") }));
                Assert.That(response.Warnings[0].Message, Does.Contain("legs 0 and 1 reach it by a spur"));
            });
        }

        /***************************************************/

        [Test]
        public void Route_StopInAnIsolatedRoom_PartialWithTheOtherLegRouted()
        {
            RoutingRequest request = Corridor(Space(20, 0, 22, 2, Tier.Preferred, "0xi")) with
            {
                Stops = new List<RoutingStop> { Stop("S1", 9.5, 0.5, "0xa"), Stop("S2", 21, 1, "0xi") }
            };

            RoutingResponse response = request.Route();

            Assert.Multiple(() =>
            {
                Assert.That(response.Status, Is.EqualTo(RunStatus.Partial));
                Assert.That(response.Legs.Count(l => l.Status == LegStatus.Ok), Is.EqualTo(1));
                Assert.That(response.Legs.Where(l => l.Status == LegStatus.Failed).Select(l => l.Path), Is.All.Empty);
                Assert.That(response.Warnings.Where(w => w.Code == "legUnreachable"), Has.Exactly(2).Items);
                Assert.That(response.Totals.Length, Is.EqualTo(response.Legs.Single(l => l.Status == LegStatus.Ok).Length));
            });
        }

        /***************************************************/
    }
}
