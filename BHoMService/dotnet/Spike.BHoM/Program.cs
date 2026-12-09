using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using BH.oM.Analytical.Elements;
using BH.Spike.Routing;
using AQuery = BH.Engine.Analytical.Query;

// Spike C: BHoM from NuGet, headless and bundled.
//   Spike.BHoM.exe            self-test: 3x3 A* + Dijkstra, then an audit of where every BH.* assembly loaded from
//   Spike.BHoM.exe --bench    A* timings on a 60 x 38 m grid, 1 m and 2 m, plain and direction-expanded
//   Spike.BHoM.exe --serve    JSON-lines worker on stdin/stdout (Spike A)

// Load the bundled BHoM DLLs so RunExtensionMethod (used by A* for node positions) finds Analytical_Engine.
List<Assembly> loaded = BH.Engine.Base.Compute.LoadAllAssemblies(AppContext.BaseDirectory);
string mode = args.Length > 0 ? args[0] : "--selftest";

switch (mode)
{
    case "--serve":
        return Serve();
    case "--bench":
        return Bench(args.Skip(1).ToArray());
    default:
        return SelfTest(loaded);
}

static int SelfTest(List<Assembly> loaded)
{
    Console.WriteLine($"Base directory : {AppContext.BaseDirectory}");
    Console.WriteLine($"Runtime        : {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, " +
        $"runtime dir {System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory()}");
    Console.WriteLine($"LoadAllAssemblies returned {loaded.Count} assemblies");

    GridGraph grid = Create.PlainGridGraph(3, 3, 1);
    ShortestPathResult astar = AQuery.AStarShortestPath(grid.Graph, grid.Start, grid.End);
    ShortestPathResult dijkstra = AQuery.DijkstraShortestPath(grid.Graph, grid.Start, grid.End);
    Console.WriteLine($"3x3 A*       : nodes {astar?.Path?.Count}, length {astar?.Length}, cost {astar?.Cost}, curves {astar?.Curves?.Count}, " +
        $"path {string.Join(" > ", astar?.Path?.Select(p => p.Name) ?? new List<string>())}");
    Console.WriteLine($"3x3 Dijkstra : nodes {dijkstra?.Path?.Count}, length {dijkstra?.Length}, cost {dijkstra?.Cost}");

    List<Assembly> bh = AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => a.GetName().Name.StartsWith("BH") || a.GetName().Name.EndsWith("_oM") || a.GetName().Name.EndsWith("_Engine"))
        .OrderBy(a => a.GetName().Name)
        .ToList();
    string baseDir = Path.GetFullPath(AppContext.BaseDirectory);
    List<Assembly> outside = bh.Where(a => !Path.GetFullPath(a.Location).StartsWith(baseDir, StringComparison.OrdinalIgnoreCase)).ToList();
    Console.WriteLine($"BHoM assemblies loaded in process: {bh.Count}; outside base directory: {outside.Count}");
    foreach (Assembly a in outside)
        Console.WriteLine($"  OUTSIDE: {a.GetName().Name} -> {a.Location}");

    List<Assembly> programData = AppDomain.CurrentDomain.GetAssemblies()
        .Where(a => !a.IsDynamic && a.Location.Contains("ProgramData", StringComparison.OrdinalIgnoreCase))
        .ToList();
    Console.WriteLine($"Any assembly from ProgramData: {programData.Count}");

    bool pass = astar?.Path?.Count == 5 && Math.Abs(astar.Length - 4) < 1e-9 && dijkstra?.Path?.Count == 5 && outside.Count == 0 && programData.Count == 0;
    Console.WriteLine(pass ? "SELFTEST PASS" : "SELFTEST FAIL");
    return pass ? 0 : 1;
}

static int Bench(string[] args)
{
    double elbow = 2.0;
    string[] only = args;
    var cases = new List<(string Name, Func<GridGraph> Build)>
    {
        ("plain-2m", () => Create.PlainGridGraph(60, 38, 2)),
        ("plain-1m", () => Create.PlainGridGraph(60, 38, 1)),
        ("expanded-2m", () => Create.TurnExpandedGridGraph(60, 38, 2, elbow)),
        ("expanded-1m", () => Create.TurnExpandedGridGraph(60, 38, 1, elbow)),
        ("random-1m", () => RandomWeights(Create.PlainGridGraph(60, 38, 1), 1)),
        ("random-expanded-2m", () => RandomWeights(Create.TurnExpandedGridGraph(60, 38, 2, elbow), 2)),
    };

    // Warm-up so JIT and reflection caches are not counted in the first case.
    GridGraph warm = Create.PlainGridGraph(3, 3, 1);
    AQuery.AStarShortestPath(warm.Graph, warm.Start, warm.End);

    Console.WriteLine("case,points,nodes,relations,buildMs,astarMs,pathNodes,length,bhomCost,trueCost,optimalCost,elbows,visited");
    foreach ((string name, Func<GridGraph> build) in cases)
    {
        if (only.Length > 0 && !only.Contains(name))
            continue;

        Stopwatch sw = Stopwatch.StartNew();
        GridGraph g = build();
        long buildMs = sw.ElapsedMilliseconds;
        sw.Restart();
        ShortestPathResult r = AQuery.AStarShortestPath(g.Graph, g.Start, g.End);
        long searchMs = sw.ElapsedMilliseconds;
        double trueCost = r?.Relations?.Sum(x => g.Graph.EdgeCost(x)) ?? double.NaN;
        double optimal = Compute.ReferenceShortestPathCost(g.Graph, g.Start, g.End);
        Console.WriteLine($"{name},{g.PointCount},{g.Graph.Entities.Count},{g.Graph.Relations.Count},{buildMs},{searchMs}," +
            $"{r?.Path?.Count},{r?.Length:F2},{r?.Cost:F2},{trueCost:F2},{optimal:F2},{r?.Path.ElbowCount()},{r?.EntitiesVisited?.Count}");
    }

    return 0;
}

// Multiplies every weight by a random factor in [1, 4] so optimality is tested on uneven costs.
static GridGraph RandomWeights(GridGraph grid, int seed)
{
    Random random = new Random(seed);
    foreach (BH.oM.Analytical.Graph.Relation r in grid.Graph.Relations.OfType<BH.oM.Analytical.Graph.Relation>())
        r.Weight *= 1 + 3 * random.NextDouble();

    return grid;
}

static int Serve()
{
    // One JSON object per line in, one per line out. Logs go to stderr so stdout stays clean.
    Console.Error.WriteLine("Spike.BHoM serving on stdin/stdout");
    string line;
    while ((line = Console.In.ReadLine()) != null)
    {
        if (string.IsNullOrWhiteSpace(line))
            continue;

        JsonObject response = new JsonObject();
        try
        {
            JsonNode request = JsonNode.Parse(line);
            response["id"] = request?["id"]?.DeepClone();
            string op = request?["op"]?.GetValue<string>() ?? "";
            if (op == "shutdown")
            {
                response["ok"] = true;
                Console.Out.WriteLine(response.ToJsonString());
                Console.Out.Flush();
                return 0;
            }

            int size = request?["size"]?.GetValue<int>() ?? 3;
            Stopwatch sw = Stopwatch.StartNew();
            GridGraph grid = Create.PlainGridGraph(size, size, 1);
            ShortestPathResult r = AQuery.AStarShortestPath(grid.Graph, grid.Start, grid.End);
            response["ok"] = r?.Path != null;
            response["op"] = op;
            response["algorithm"] = "BH.Engine.Analytical.Query.AStarShortestPath";
            response["pathNodes"] = r?.Path?.Count ?? 0;
            response["length"] = r?.Length ?? double.NaN;
            response["cost"] = r?.Cost ?? double.NaN;
            response["path"] = new JsonArray(r?.Path?.Select(p => (JsonNode)p.Name).ToArray() ?? Array.Empty<JsonNode>());
            response["elapsedMs"] = sw.ElapsedMilliseconds;
            response["helperDir"] = AppContext.BaseDirectory;
            response["bhomEngineFrom"] = typeof(AQuery).Assembly.Location;
        }
        catch (Exception e)
        {
            response["ok"] = false;
            response["error"] = e.Message;
        }

        Console.Out.WriteLine(response.ToJsonString());
        Console.Out.Flush();
    }

    return 0;
}
