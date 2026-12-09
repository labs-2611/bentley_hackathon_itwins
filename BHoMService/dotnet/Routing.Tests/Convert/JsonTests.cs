using System.Linq;
using System.Text.Json.Nodes;
using BH.Engine.Routing;
using BH.Routing.Contract;
using NUnit.Framework;

namespace BH.Tests.Engine.Routing.Convert
{
    public class JsonTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [TestCase("test-data/arc-request.json")]
        [TestCase("contract/routing-request.example.json")]
        public void ToRoutingRequest_ContractFile_RoundTripsUnchanged(string file)
        {
            string json = TestData.Read(file);

            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(json);

            Assert.That(request, Is.Not.Null);
            AssertSameJson(json, request.ToJson());
        }

        /***************************************************/

        [Test]
        public void ToRoutingResponse_ContractExample_RoundTripsUnchanged()
        {
            string json = TestData.Read("contract/routing-response.example.json");

            RoutingResponse response = BH.Engine.Routing.Convert.ToRoutingResponse(json);

            Assert.That(response, Is.Not.Null);
            AssertSameJson(json, response.ToJson());
        }

        /***************************************************/

        [Test]
        public void ToRoutingResponse_ContractExample_ReadsLegsAndCosts()
        {
            RoutingResponse response = BH.Engine.Routing.Convert.ToRoutingResponse(TestData.Read("contract/routing-response.example.json"));
            RoutingLeg first = response.Legs[0];
            CostBreakdown cost = first.Cost;

            Assert.Multiple(() =>
            {
                Assert.That(response.Status, Is.EqualTo(RunStatus.Ok));
                Assert.That(first.From.Kind, Is.EqualTo(TerminalKind.Origin));
                Assert.That(first.From.StopId, Is.Null);
                Assert.That(first.To.Kind, Is.EqualTo(TerminalKind.Stop));
                Assert.That(first.To.StopId, Is.EqualTo("S1"));
                Assert.That(response.Legs[^1].To.Kind, Is.EqualTo(TerminalKind.Return));
                Assert.That(cost.Total, Is.EqualTo(cost.Length + cost.Room + cost.Elbow + cost.Wall + cost.Beam + cost.Reuse).Within(1e-9));
                Assert.That(response.Segments.Select(s => s.Kind), Is.All.EqualTo(OutputKind.Pipe));
            });
        }

        /***************************************************/

        [Test]
        public void ToRoutingResponse_UnknownProperty_ReturnsNull()
        {
            JsonObject json = JsonNode.Parse(TestData.Read("contract/routing-response.example.json")).AsObject();
            json["totals"]["area"] = 1;

            Assert.That(BH.Engine.Routing.Convert.ToRoutingResponse(json.ToJsonString()), Is.Null);
        }

        /***************************************************/

        [Test]
        public void ToRoutingRequest_ArcRequest_ReadsTestCase()
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));

            Assert.Multiple(() =>
            {
                Assert.That(request.Algorithm, Is.EqualTo(RoutingAlgorithm.AStar));
                Assert.That(request.OutputKind, Is.EqualTo(OutputKind.Pipe));
                Assert.That(request.Section.Shape, Is.EqualTo(SectionShape.Round));
                Assert.That(request.Section.Diameter, Is.EqualTo(0.1));
                Assert.That(request.Grid.RoutingHeight, Is.EqualTo(3.15));
                Assert.That(request.Return, Is.Null, "The FP riser is both start and end, so there is no return.");
                Assert.That(request.Origin.Position, Is.EqualTo(new[] { 7.0, 18.0, 1.0 }));
                Assert.That(request.Stops, Has.Count.EqualTo(12));
                Assert.That(request.Stops[0].StopId, Is.EqualTo("routing-stop-44-mxg0am1y"));
                Assert.That(request.Stops[0].Name, Is.EqualTo("S1"));
                Assert.That(request.Stops.All(s => s.Sequence == null), Is.True);
                Assert.That(request.Spaces.Count(s => s.Tier == Tier.Prohibited), Is.EqualTo(3));
                Assert.That(request.Warnings.Select(w => w.Code), Is.All.EqualTo("stopInProhibitedSpace"));
            });
        }

        /***************************************************/

        [Test]
        public void ToRoutingRequest_UnknownProperty_ReturnsNull()
        {
            JsonObject json = JsonNode.Parse(TestData.Read("contract/routing-request.example.json")).AsObject();
            json["grid"]["spacing"] = 1;

            Assert.That(BH.Engine.Routing.Convert.ToRoutingRequest(json.ToJsonString()), Is.Null);
        }

        /***************************************************/

        [Test]
        public void ToRoutingRequest_UnitsNotMetres_ReturnsNull()
        {
            JsonObject json = JsonNode.Parse(TestData.Read("contract/routing-request.example.json")).AsObject();
            json["units"] = "mm";

            Assert.That(BH.Engine.Routing.Convert.ToRoutingRequest(json.ToJsonString()), Is.Null);
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static void AssertSameJson(string expected, string actual)
        {
            JsonNode expectedNode = JsonNode.Parse(expected);
            JsonNode actualNode = JsonNode.Parse(actual);
            Assert.That(JsonNode.DeepEquals(expectedNode, actualNode), Is.True,
                $"JSON changed in the round trip.\nExpected: {expectedNode.ToJsonString()}\nActual:   {actualNode.ToJsonString()}");
        }

        /***************************************************/
    }
}
