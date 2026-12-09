using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.Routing.Contract;
using NUnit.Framework;

namespace BH.Tests.Engine.Routing.Compute
{
    // The test case: Arc Drawing - BHoM routing, read into test-data/arc-request.json. Routing it takes several seconds.
    public class ArcRequestSmokeTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void Route_ArcRequest_LoopVisitsEveryStopAndOpensNoRouteRoomsOnlyForTheirStops()
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));

            RoutingResponse response = request.Route();

            TestContext.Out.WriteLine(Summary(request, response));
            Dictionary<string, RoutingStop> stops = request.Stops.ToDictionary(s => s.StopId);
            Assert.Multiple(() =>
            {
                Assert.That(response.Status, Is.EqualTo(RunStatus.Ok), response.Error);
                Assert.That(response.StopOrder, Is.EquivalentTo(request.Stops.Select(s => s.StopId)));
                Assert.That(response.Legs, Has.Count.EqualTo(13));
                Assert.That(response.Legs.First().Path.First(), Is.EqualTo(request.Origin.Position), "Leaves the riser outlet.");
                Assert.That(response.Legs.Last().Path.Last(), Is.EqualTo(request.Origin.Position), "Returns to it.");

                // Clean lab, Secure archive and Open office are entered only on the legs to and from S1, S2 and S3.
                foreach (RoutingLeg leg in response.Legs)
                {
                    IEnumerable<string> ends = new[] { leg.From, leg.To }.Where(t => t.Kind == TerminalKind.Stop).Select(t => stops[t.StopId].SpaceId);
                    Assert.That(leg.OpenedSpaceIds, Is.SubsetOf(ends), $"Leg {leg.Index}");
                }

                List<string> warned = response.Warnings.Where(w => w.Code == "stopInProhibitedSpace").Select(w => stops[w.StopId].Name).ToList();
                Assert.That(warned, Is.EquivalentTo(new[] { "S1", "S2", "S3" }));

                // One pipe per straight run, adding up to the run's length.
                Assert.That(response.Segments, Has.Count.EqualTo(response.Legs.Sum(l => l.Path.Count - 1)));
                Assert.That(response.Segments.Sum(s => s.Length), Is.EqualTo(response.Totals.Length).Within(1e-6));
                Assert.That(response.Segments.Select(s => (s.Kind, s.Section.Diameter)), Is.All.EqualTo((OutputKind.Pipe, (double?)0.1)));
                Assert.That(response.Segments.Where(s => Enumerable.Range(0, 3).Count(i => System.Math.Abs(s.Start[i] - s.End[i]) > 1e-9) > 1), Is.Empty,
                    "No diagonals: every pipe runs along x, y or z.");
                Assert.That(response.Fittings, Has.Count.EqualTo(response.Totals.Counts.Elbows));
                Assert.That(response.Penetrations, Has.Count.EqualTo(response.Totals.Counts.WallPenetrations + response.Totals.Counts.BeamPenetrations));
            });
        }

        /***************************************************/

        // Every beam at x = 6 … 54 spans the floor's full depth. With the riser at x = 7 and stops out to x = 57, the loop crosses those
        // from x = 12 to 54 twice each (16), and S2's spur leaves Secure archive eastwards across the x = 30 beam (2 more): 18 is the layout's minimum.
        // So a higher beam penalty cannot lower the count here; the small layouts in RouteLegTests show it falling where a route round a beam exists.
        [Test]
        public void Route_ArcRequest_HigherBeamPenaltyNoMoreBeamCrossings()
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));
            RoutingRequest costlyBeams = request with { Penalties = request.Penalties with { BeamPenetration = 10 * request.Penalties.BeamPenetration } };

            RoutingResponse usual = request.Route();
            RoutingResponse costly = costlyBeams.Route();

            TestContext.Out.WriteLine($"Beam penalty {request.Penalties.BeamPenetration}: {usual.Totals.Counts.BeamPenetrations} beam crossings, {usual.Totals.Length:F2} m. " +
                $"Beam penalty {costlyBeams.Penalties.BeamPenetration}: {costly.Totals.Counts.BeamPenetrations} beam crossings, {costly.Totals.Length:F2} m.");
            Assert.That(costly.Status, Is.EqualTo(RunStatus.Ok));
            Assert.That(usual.Totals.Counts.BeamPenetrations, Is.EqualTo(18), "The layout's minimum.");
            Assert.That(costly.Totals.Counts.BeamPenetrations, Is.LessThanOrEqualTo(usual.Totals.Counts.BeamPenetrations));
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static string Summary(RoutingRequest request, RoutingResponse response)
        {
            Dictionary<string, string> names = request.Stops.ToDictionary(s => s.StopId, s => s.Name);
            string Name(TerminalRef t) => t.Kind == TerminalKind.Stop ? names[t.StopId] : t.Kind.ToString();
            IEnumerable<string> legs = response.Legs.Select(l =>
                $"  {l.Index,2} {Name(l.From),-6} -> {Name(l.To),-6} {l.Status,-6} length {l.Length,6:F2} cost {l.Cost.Total,7:F2} " +
                $"elbows {l.Counts.Elbows,2} walls {l.Counts.WallPenetrations} beams {l.Counts.BeamPenetrations} crossings {l.Counts.Crossings} " +
                $"opened [{string.Join(",", l.OpenedSpaceIds)}] {l.SolveTime:F2} s {l.Message}");

            return $"Status {response.Status}; order {string.Join(" ", response.StopOrder.Select(s => names[s]))}\n" +
                string.Join("\n", legs) + "\n" +
                $"Totals: length {response.Totals.Length:F2}, cost {response.Totals.Cost.Total:F2}, elbows {response.Totals.Counts.Elbows}, " +
                $"walls {response.Totals.Counts.WallPenetrations}, beams {response.Totals.Counts.BeamPenetrations}, crossings {response.Totals.Counts.Crossings}\n" +
                $"Timings: matrix {response.Timings.CostMatrix:F2} s, legs {response.Timings.Legs:F2} s, total {response.Timings.Total:F2} s\n" +
                string.Join("\n", response.Warnings.Select(w => $"  {w.Code}: {w.Message}"));
        }

        /***************************************************/
    }
}
