using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Compute
{
    public partial class RouteTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void Route_TwoStopsAlongACorridor_LoopInOrderWithConsistentTotals()
        {
            RoutingRequest request = Corridor(new RoutingSpace[0]) with
            {
                Return = Terminal("R", 12.5, 0.5, "0xr"),
                Stops = new List<RoutingStop> { Stop("S1", 9.5, 0.5, "0xa"), Stop("S2", 5.5, 1.5, "0xa") }
            };

            RoutingResponse response = request.Route();

            Assert.Multiple(() =>
            {
                Assert.That(response.Status, Is.EqualTo(RunStatus.Ok));
                Assert.That(response.StopOrder, Is.EqualTo(new[] { "S2", "S1" }));
                Assert.That(response.Legs.Select(l => (l.From.Kind, l.From.StopId, l.To.Kind, l.To.StopId)), Is.EqualTo(new[]
                {
                    (TerminalKind.Origin, (string)null, TerminalKind.Stop, "S2"),
                    (TerminalKind.Stop, "S2", TerminalKind.Stop, "S1"),
                    (TerminalKind.Stop, "S1", TerminalKind.Return, null)
                }));
                Assert.That(response.Legs.Select(l => l.Path.First()), Is.EqualTo(new[] { new[] { 0.5, 0.5, 1.0 }, new[] { 5.5, 1.5, 1.0 }, new[] { 9.5, 0.5, 1.0 } }));
                Assert.That(response.Legs.Select(l => l.Path.Last()), Is.EqualTo(new[] { new[] { 5.5, 1.5, 1.0 }, new[] { 9.5, 0.5, 1.0 }, new[] { 12.5, 0.5, 1.0 } }));
                Assert.That(response.Fittings, Has.Count.EqualTo(response.Totals.Counts.Elbows));
                Assert.That(response.Totals.Length, Is.EqualTo(response.Legs.Sum(l => l.Length)).Within(1e-9));
                Assert.That(response.Totals.Cost.Total, Is.EqualTo(response.Legs.Sum(l => l.Cost.Total)).Within(1e-9));
                Assert.That(response.Totals.Length, Is.EqualTo(6 + 5 + 3 + 6 * 2.15).Within(1e-9), "6, 5 and 3 m on the routing plane, and a riser at each end of each leg.");
                Assert.That(response.Warnings, Is.Empty);
            });
        }

        /***************************************************/

        [Test]
        public void Route_TwoStopsAndAReturn_ReportsProgressAfterEachSearchThenEachLeg()
        {
            RoutingRequest request = Corridor(new RoutingSpace[0]) with
            {
                Return = Terminal("R", 12.5, 0.5, "0xr"),
                Stops = new List<RoutingStop> { Stop("S1", 9.5, 0.5, "0xa"), Stop("S2", 5.5, 1.5, "0xa") }
            };
            List<(string, int, int)> calls = new List<(string, int, int)>();

            RoutingResponse response = request.Route((stage, done, total) => calls.Add((stage, done, total)));

            // Origin, two stops and a return: 4 × 3 / 2 = 6 searches for the matrix, then 3 legs.
            IEnumerable<(string, int, int)> expected = Enumerable.Range(1, 6).Select(i => ("matrix", i, 6))
                .Concat(Enumerable.Range(1, 3).Select(i => ("legs", i, 3)));
            Assert.That(response.Status, Is.EqualTo(RunStatus.Ok));
            Assert.That(calls, Is.EqualTo(expected));
        }

        /***************************************************/

        [TestCase(RoutingMode.Tree, 1, "Only loop mode")]
        [TestCase(RoutingMode.Loop, 0, "no stops")]
        public void Route_TreeModeOrNoStops_FailsWithAnError(RoutingMode mode, int stops, string error)
        {
            RoutingRequest request = Corridor(new RoutingSpace[0]) with
            {
                Mode = mode,
                Stops = Enumerable.Range(0, stops).Select(i => Stop("S1", 9.5, 0.5, "0xa")).ToList()
            };

            RoutingResponse response = request.Route();

            Assert.That(response.Status, Is.EqualTo(RunStatus.Failed));
            Assert.That(response.Error, Does.Contain(error));
            Assert.That(response.Legs, Is.Empty);
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        // A plant room at the west end of a 2 m wide corridor, and a return room at its east end, plus any other Spaces.
        private static RoutingRequest Corridor(params RoutingSpace[] others)
        {
            List<RoutingSpace> spaces = new List<RoutingSpace>
            {
                Space(0, 0, 2, 2, Tier.Preferred, "0xp"),
                Space(2, 0, 12, 2, Tier.Preferred, "0xa"),
                Space(12, 0, 14, 2, Tier.Preferred, "0xr")
            };
            spaces.AddRange(others);

            return Layout(true, spaces.ToArray()) with
            {
                Mode = RoutingMode.Loop,
                Section = new RoutingSection { Shape = SectionShape.Round, Diameter = 0.1 },
                Origin = Terminal("O", 0.5, 0.5, "0xp")
            };
        }

        /***************************************************/

        private static RoutingStop Stop(string name, double x, double y, string spaceId)
        {
            return new RoutingStop { Id = "0x60", Name = name, StopId = name, Position = new[] { x, y, 1.0 }, PositionSource = PositionSource.Port, SpaceId = spaceId };
        }

        /***************************************************/
    }
}
