using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using BH.Engine.Routing;
using BH.Routing.Contract;

namespace BH.Routing.Helper
{
    // The routing helper the Studio app's backend spawns.
    //   Routing.Helper --file <request.json>   routes one request and writes the response JSON to stdout
    //   Routing.Helper --serve                 JSON-lines worker: one request per line on stdin, one response per line on stdout
    // stdout is reserved for responses, so messages go to stderr.
    public static class Program
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        public static int Main(string[] args)
        {
            // Load the bundled BHoM assemblies, so the extension methods BHoM's A* calls by reflection are found.
            BH.Engine.Base.Compute.LoadAllAssemblies(AppContext.BaseDirectory);
            return Run(args, Console.In, Console.Out, Console.Error);
        }

        /***************************************************/

        // Exit codes: 0 routed (ok or partial), 1 failed, 2 bad arguments.
        public static int Run(string[] args, TextReader input, TextWriter output, TextWriter error)
        {
            string mode = args.Length > 0 ? args[0] : "";
            if (mode == "--file" && args.Length == 2)
                return File(args[1], output, error);
            if (mode == "--serve" && args.Length == 1)
                return Serve(input, output, error);

            error.WriteLine("Usage: Routing.Helper --file <request.json> | --serve");
            return 2;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static int File(string path, TextWriter output, TextWriter error)
        {
            if (!System.IO.File.Exists(path))
            {
                error.WriteLine($"Request file not found: {path}");
                return 2;
            }

            RoutingResponse response = Route(System.IO.File.ReadAllText(path));
            output.WriteLine(response.ToJson());
            if (response.Status == RunStatus.Failed)
                error.WriteLine($"Routing failed: {response.Error}");

            return response.Status == RunStatus.Failed ? 1 : 0;
        }

        /***************************************************/

        // In:  {"id": 1, "op": "route", "request": {…}} | {"id": 2, "op": "ping"} | {"id": 3, "op": "shutdown"}
        // Out: {"id": 1, "ok": true, "response": {…}} | {"id": 2, "ok": true, "helperDir": …, "bhomEngineFrom": …} | {"id": 3, "ok": true}
        // While a route runs, progress lines come before its reply: {"id": 1, "progress": {"stage": "matrix" | "legs", "done": 40, "total": 78}}.
        // ok is false, with an error, only when the line itself cannot be handled. A routing failure is a response with status "failed".
        private static int Serve(TextReader input, TextWriter output, TextWriter error)
        {
            error.WriteLine("Routing.Helper serving on stdin/stdout");
            string line;
            while ((line = input.ReadLine()) != null)
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;

                JsonObject reply = new JsonObject();
                bool shutdown = false;
                try
                {
                    JsonNode message = JsonNode.Parse(line);
                    reply["id"] = message?["id"]?.DeepClone();
                    string op = message?["op"]?.GetValue<string>() ?? "";
                    switch (op)
                    {
                        case "route":
                            JsonNode request = message["request"];
                            if (request == null)
                                throw new InvalidOperationException("A route message needs a request.");
                            JsonNode id = reply["id"];
                            RoutingResponse response = Route(request.ToJsonString(), (stage, done, total) => Write(output, new JsonObject
                            {
                                ["id"] = id?.DeepClone(),
                                ["progress"] = new JsonObject { ["stage"] = stage, ["done"] = done, ["total"] = total }
                            }));
                            reply["ok"] = true;
                            reply["response"] = JsonNode.Parse(response.ToJson());
                            break;
                        case "ping":
                            reply["ok"] = true;
                            reply["helperDir"] = AppContext.BaseDirectory;
                            reply["bhomEngineFrom"] = typeof(BH.Engine.Analytical.Query).Assembly.Location;
                            reply["routingEngineFrom"] = typeof(BH.Engine.Routing.Compute).Assembly.Location;
                            break;
                        case "shutdown":
                            reply["ok"] = true;
                            shutdown = true;
                            break;
                        default:
                            throw new InvalidOperationException($"Unknown op '{op}'. Expected route, ping or shutdown.");
                    }
                }
                catch (Exception e)
                {
                    reply["ok"] = false;
                    reply["error"] = e.Message;
                }

                Write(output, reply);
                if (shutdown)
                    return 0;
            }

            return 0;
        }

        /***************************************************/

        // One JSON object per line, flushed at once so the backend sees progress as it happens.
        private static void Write(TextWriter output, JsonObject message)
        {
            output.WriteLine(message.ToJsonString());
            output.Flush();
        }

        /***************************************************/

        // A request that cannot be read gives a failed response with BHoM's reason, rather than no response.
        private static RoutingResponse Route(string json, Action<string, int, int> progress = null)
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(json);
            if (request != null)
                return request.Route(progress);

            string reason = BH.Engine.Base.Query.CurrentEvents()
                .LastOrDefault(e => e.Type == BH.oM.Base.Debugging.EventType.Error)?
                .Message;
            return new RoutingResponse
            {
                Status = RunStatus.Failed,
                Error = $"The request could not be read: {reason ?? "invalid JSON"}",
                Totals = new RoutingTotals { Cost = new CostBreakdown(), Counts = new RoutingCounts() },
                Timings = new RoutingTimings()
            };
        }

        /***************************************************/
    }
}
