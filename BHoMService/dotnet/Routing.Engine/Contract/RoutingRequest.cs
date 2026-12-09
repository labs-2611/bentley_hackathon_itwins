using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json.Serialization;

// C# mirror of contract/routing-request.schema.json, as studio-app/common/RoutingContract.ts mirrors it in TypeScript.
// The schema is the source of truth and holds the field descriptions. SI units: metres, equivalent metres.
// Points are [x, y] or [x, y, z] arrays and footprints are lists of [x, y], as in the JSON.
namespace BH.Routing.Contract
{
    [Description("Output object kind: BH.oM.MEP.System.Pipe or Duct.")]
    public enum OutputKind { Pipe, Duct }

    [Description("loop: origin, every stop, back to the return. tree: branches from the origin.")]
    public enum RoutingMode { Loop, Tree }

    [Description("BHoM search used for each leg.")]
    public enum RoutingAlgorithm
    {
        [JsonStringEnumMemberName("astar")] AStar,
        Dijkstra
    }

    [Description("Routing tier of a Space. Prohibited Spaces are excluded, apart from the stop exception.")]
    public enum Tier { Preferred, High, Low, Prohibited }

    [Description("Where a terminal's position came from: the port's Placement origin, the equipment's inlet/outlet property, or its bounding-box centre.")]
    public enum PositionSource { Port, Property, Bbox }

    [Description("Cross-section shape.")]
    public enum SectionShape { Round, Rectangular }

    [Description("One routing run: the floor layout read from the iModel, the terminals to connect and the user's settings.")]
    public record RoutingRequest
    {
        public string SchemaVersion { get; init; } = "1.0";
        public string Units { get; init; } = "m";
        public RequestSource Source { get; init; }
        public string System { get; init; }
        public OutputKind OutputKind { get; init; }
        public RoutingMode Mode { get; init; }
        public RoutingAlgorithm Algorithm { get; init; }
        public RoutingGrid Grid { get; init; }
        public RoutingPenalties Penalties { get; init; }
        public RoutingSection Section { get; init; }
        public List<RoutingSpace> Spaces { get; init; } = new();
        public List<RoutingLinearElement> Walls { get; init; } = new();
        public List<RoutingLinearElement> Beams { get; init; } = new();
        public List<RoutingColumn> Columns { get; init; } = new();
        public RoutingTerminal Origin { get; init; }
        [Description("Where a loop ends. Optional: null means the origin.")]
        public RoutingTerminal Return { get; init; }
        public List<RoutingStop> Stops { get; init; } = new();
        [Description("Problems the reader found. Optional.")]
        public List<RoutingWarning> Warnings { get; init; }
    }

    [Description("Where the layout was read from. Informational only.")]
    public record RequestSource
    {
        public string Name { get; init; }
        public string IModelKey { get; init; }
        public string ChangesetId { get; init; }
    }

    [Description("Plan extent of the floor, as [x, y] corners in metres.")]
    public record Extent
    {
        public double[] Min { get; init; }
        public double[] Max { get; init; }
    }

    [Description("Grid settings, in metres.")]
    public record RoutingGrid
    {
        public Extent Extent { get; init; }
        public double RoutingHeight { get; init; }
        public double MatrixSpacing { get; init; }
        public double LegSpacing { get; init; }
        public bool OffsetHalfSpacing { get; init; }
        public double ColumnClearance { get; init; }
    }

    [Description("Edge weight per metre for each routable tier. Each is at least 1 so the A* heuristic stays valid.")]
    public record TierMultipliers
    {
        public double Preferred { get; init; }
        public double High { get; init; }
        public double Low { get; init; }
    }

    [Description("The user's penalties. Fixed penalties are in equivalent metres; multipliers are dimensionless.")]
    public record RoutingPenalties
    {
        public TierMultipliers TierMultipliers { get; init; }
        public double WallPenetration { get; init; }
        public double BeamPenetration { get; init; }
        public double Elbow { get; init; }
        public double Crossover { get; init; }
        public double AdjacencyMultiplier { get; init; }
    }

    [Description("Pipe or duct cross-section, in metres: Diameter when round, Width and Height when rectangular.")]
    public record RoutingSection
    {
        public SectionShape Shape { get; init; }
        public double? Diameter { get; init; }
        public double? Width { get; init; }
        public double? Height { get; init; }
    }

    [Description("A Space with its routing tier and plan footprint (counter-clockwise, first point not repeated).")]
    public record RoutingSpace
    {
        public string Id { get; init; }
        public string Name { get; init; }
        public string SpaceKey { get; init; }
        public Tier Tier { get; init; }
        public List<double[]> Footprint { get; init; }
        public double ZMin { get; init; }
        public double ZMax { get; init; }
    }

    [Description("A wall or beam, reduced to its centreline in plan, with its width (thickness) in metres.")]
    public record RoutingLinearElement
    {
        public string Id { get; init; }
        public double[] Start { get; init; }
        public double[] End { get; init; }
        public double Width { get; init; }
        public double ZMin { get; init; }
        public double ZMax { get; init; }
    }

    [Description("A column footprint, which is no-go for routing.")]
    public record RoutingColumn
    {
        public string Id { get; init; }
        public string Label { get; init; }
        public List<double[]> Footprint { get; init; }
        public double ZMin { get; init; }
        public double ZMax { get; init; }
    }

    [Description("A marker: the equipment element and the port where the run connects to it.")]
    public record RoutingTerminal
    {
        public string Id { get; init; }
        public string PortId { get; init; }
        public string Name { get; init; }
        public double[] Position { get; init; }
        public PositionSource PositionSource { get; init; }
        public string SpaceId { get; init; }
    }

    [Description("A required stop. StopId is arc.routingStopId; Name is the label, e.g. S1.")]
    public record RoutingStop : RoutingTerminal
    {
        public string StopId { get; init; }
        public int? Sequence { get; init; }
    }

    [Description("A problem the reader found.")]
    public record RoutingWarning
    {
        public string Code { get; init; }
        public string Message { get; init; }
        public string ElementId { get; init; }
    }
}
