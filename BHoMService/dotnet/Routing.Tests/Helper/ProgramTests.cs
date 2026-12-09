using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using BH.Engine.Routing;
using BH.Routing.Contract;
using BH.Routing.Helper;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Helper
{
    public class ProgramTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void Run_FileArcRequest_WritesOneOkResponseLine()
        {
            StringWriter output = new StringWriter();

            int exit = Program.Run(new[] { "--file", TestData.File("test-data/arc-request.json") }, TextReader.Null, output, new StringWriter());

            string[] lines = output.ToString().Split('\n', System.StringSplitOptions.RemoveEmptyEntries);
            RoutingResponse response = BH.Engine.Routing.Convert.ToRoutingResponse(lines.Single());
            Assert.That(exit, Is.EqualTo(0));
            Assert.That(response.Status, Is.EqualTo(RunStatus.Ok));
            Assert.That(response.StopOrder, Has.Count.EqualTo(12));
        }

        /***************************************************/

        [Test]
        public void Run_FileWithUnitsOtherThanMetres_FailedResponseWithTheReason()
        {
            string path = Path.Combine(Path.GetTempPath(), $"routing-helper-{System.Guid.NewGuid()}.json");
            File.WriteAllText(path, SmallRequest().ToJson().Replace("\"units\":\"m\"", "\"units\":\"mm\""));
            StringWriter output = new StringWriter();
            StringWriter error = new StringWriter();

            int exit;
            try
            {
                exit = Program.Run(new[] { "--file", path }, TextReader.Null, output, error);
            }
            finally
            {
                File.Delete(path);
            }

            RoutingResponse response = BH.Engine.Routing.Convert.ToRoutingResponse(output.ToString().Trim());
            Assert.That(exit, Is.EqualTo(1));
            Assert.That(response.Status, Is.EqualTo(RunStatus.Failed));
            Assert.That(response.Error, Does.StartWith("The request could not be read:").And.Contains("units"));
            Assert.That(error.ToString(), Does.Contain("Routing failed"));
        }

        /***************************************************/

        [Test]
        public void Run_Serve_AnswersEachLineByIdUntilShutdown()
        {
            JsonNode request = JsonNode.Parse(SmallRequest().ToJson());
            string[] lines =
            {
                new JsonObject { ["id"] = 1, ["op"] = "ping" }.ToJsonString(),
                new JsonObject { ["id"] = 2, ["op"] = "route", ["request"] = request }.ToJsonString(),
                "not json",
                new JsonObject { ["id"] = 4, ["op"] = "fly" }.ToJsonString(),
                new JsonObject { ["id"] = 5, ["op"] = "shutdown" }.ToJsonString(),
                new JsonObject { ["id"] = 6, ["op"] = "ping" }.ToJsonString()
            };
            StringWriter output = new StringWriter();

            int exit = Program.Run(new[] { "--serve" }, new StringReader(string.Join("\n", lines)), output, new StringWriter());

            List<JsonNode> replies = output.ToString().Split('\n', System.StringSplitOptions.RemoveEmptyEntries)
                .Select(l => JsonNode.Parse(l))
                .Where(r => r["progress"] == null)
                .ToList();
            Assert.Multiple(() =>
            {
                Assert.That(exit, Is.EqualTo(0));
                Assert.That(replies.Select(r => r["id"]?.GetValue<int>()), Is.EqualTo(new int?[] { 1, 2, null, 4, 5 }), "Nothing is read after shutdown.");
                Assert.That(replies.Select(r => r["ok"].GetValue<bool>()), Is.EqualTo(new[] { true, true, false, false, true }));
                Assert.That(replies[0]["bhomEngineFrom"].GetValue<string>(), Does.EndWith("Analytical_Engine.dll"));
                Assert.That(replies[1]["response"]["status"].GetValue<string>(), Is.EqualTo("ok"));
                Assert.That(replies[3]["error"].GetValue<string>(), Does.Contain("Unknown op 'fly'"));
            });
        }

        /***************************************************/

        [Test]
        public void Run_ServeRoute_ProgressLinesBeforeTheReply()
        {
            string line = new JsonObject { ["id"] = 7, ["op"] = "route", ["request"] = JsonNode.Parse(SmallRequest().ToJson()) }.ToJsonString();
            StringWriter output = new StringWriter();

            Program.Run(new[] { "--serve" }, new StringReader(line), output, new StringWriter());

            List<JsonNode> lines = output.ToString().Split('\n', System.StringSplitOptions.RemoveEmptyEntries).Select(l => JsonNode.Parse(l)).ToList();
            // The origin and one stop: one matrix search, then two legs, out and back.
            Assert.That(lines.Select(l => l["id"].GetValue<int>()), Is.All.EqualTo(7));
            Assert.That(lines.Take(3).Select(l => l["progress"].ToJsonString()), Is.EqualTo(new[]
            {
                "{\"stage\":\"matrix\",\"done\":1,\"total\":1}",
                "{\"stage\":\"legs\",\"done\":1,\"total\":2}",
                "{\"stage\":\"legs\",\"done\":2,\"total\":2}"
            }));
            Assert.That(lines, Has.Count.EqualTo(4));
            Assert.That(lines[3]["ok"].GetValue<bool>(), Is.True);
            Assert.That(lines[3]["response"]["status"].GetValue<string>(), Is.EqualTo("ok"));
        }

        /***************************************************/

        [TestCase("")]
        [TestCase("--file")]
        [TestCase("--file no-such-request.json")]
        [TestCase("--serve extra")]
        public void Run_BadArguments_ExitCode2WithAMessage(string commandLine)
        {
            StringWriter error = new StringWriter();

            int exit = Program.Run(commandLine.Split(' ', System.StringSplitOptions.RemoveEmptyEntries), TextReader.Null, new StringWriter(), error);

            Assert.That(exit, Is.EqualTo(2));
            Assert.That(error.ToString(), Is.Not.Empty);
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        // One stop along a corridor from a plant room.
        private static RoutingRequest SmallRequest()
        {
            return Layout(true, Space(0, 0, 2, 2, Tier.Preferred, "0xp"), Space(2, 0, 12, 2, Tier.Preferred, "0xa")) with
            {
                System = "fire-protection",
                Section = new RoutingSection { Shape = SectionShape.Round, Diameter = 0.1 },
                Origin = Terminal("O", 0.5, 0.5, "0xp"),
                Stops = new List<RoutingStop> { new RoutingStop { Id = "0x60", Name = "S1", StopId = "S1", Position = new[] { 9.5, 0.5, 1.0 }, PositionSource = PositionSource.Port, SpaceId = "0xa" } }
            };
        }

        /***************************************************/
    }
}
