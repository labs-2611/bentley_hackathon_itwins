using System.Collections.Generic;
using System.ComponentModel;

// C# mirror of contract/routing-response.schema.json. The schema is the source of truth and holds the field descriptions.
// SI units: coordinates and lengths in metres, costs in equivalent metres, times in seconds.
namespace BH.Routing.Contract
{
    [Description("ok: every leg routed. partial: some legs failed; the rest are returned. failed: nothing routed (see Error).")]
    public enum RunStatus { Ok, Partial, Failed }

    [Description("Whether one leg routed.")]
    public enum LegStatus { Ok, Failed }

    [Description("One end of a leg. Branch is a tree-mode leg that starts on an earlier leg.")]
    public enum TerminalKind { Origin, Return, Stop, Branch }

    [Description("Fitting type.")]
    public enum FittingKind { Elbow, Tee }

    [Description("What a penetration crosses.")]
    public enum PenetrationKind { Wall, Beam }

    [Description("The result of one routing run.")]
    public record RoutingResponse
    {
        public string SchemaVersion { get; init; } = "1.0";
        public string Units { get; init; } = "m";
        public RunStatus Status { get; init; }
        public string Error { get; init; }
        public List<string> StopOrder { get; init; } = new();
        public List<RoutingLeg> Legs { get; init; } = new();
        public List<RoutingSegment> Segments { get; init; } = new();
        public List<RoutingFitting> Fittings { get; init; } = new();
        public List<RoutingPenetration> Penetrations { get; init; } = new();
        public RoutingTotals Totals { get; init; }
        public List<RoutingResponseWarning> Warnings { get; init; } = new();
        public RoutingTimings Timings { get; init; }
    }

    [Description("One end of a leg. StopId is set only when Kind is Stop.")]
    public record TerminalRef
    {
        public TerminalKind Kind { get; init; }
        public string StopId { get; init; }
    }

    [Description("Equivalent metres: Total = Length + Room + Elbow + Wall + Beam + Reuse. Recomputed from the path, never from BHoM's ShortestPathResult.Cost.")]
    public record CostBreakdown
    {
        public double Total { get; init; }
        public double Length { get; init; }
        public double Room { get; init; }
        public double Elbow { get; init; }
        public double Wall { get; init; }
        public double Beam { get; init; }
        public double Reuse { get; init; }
    }

    [Description("Fitting and penetration counts. Crossings are crossings of earlier legs.")]
    public record RoutingCounts
    {
        public int Elbows { get; init; }
        public int WallPenetrations { get; init; }
        public int BeamPenetrations { get; init; }
        public int Crossings { get; init; }
    }

    [Description("One leg of the run, terminal to terminal. Path includes the vertical risers and is empty when the leg failed.")]
    public record RoutingLeg
    {
        public int Index { get; init; }
        public TerminalRef From { get; init; }
        public TerminalRef To { get; init; }
        public LegStatus Status { get; init; }
        public string Message { get; init; }
        public List<double[]> Path { get; init; } = new();
        public double Length { get; init; }
        public CostBreakdown Cost { get; init; }
        public RoutingCounts Counts { get; init; }
        public List<string> OpenedSpaceIds { get; init; } = new();
        public double SolveTime { get; init; }
    }

    [Description("A straight run after merging collinear grid steps. Each becomes one Pipe or Duct.")]
    public record RoutingSegment
    {
        public int LegIndex { get; init; }
        public OutputKind Kind { get; init; }
        public double[] Start { get; init; }
        public double[] End { get; init; }
        public double Length { get; init; }
        public RoutingSection Section { get; init; }
    }

    [Description("An elbow or tee on a leg.")]
    public record RoutingFitting
    {
        public int LegIndex { get; init; }
        public FittingKind Kind { get; init; }
        public double[] Position { get; init; }
    }

    [Description("A wall or beam crossing on a leg, with the element crossed.")]
    public record RoutingPenetration
    {
        public int LegIndex { get; init; }
        public PenetrationKind Kind { get; init; }
        public string ElementId { get; init; }
        public double[] Position { get; init; }
    }

    [Description("Sums over the legs that routed.")]
    public record RoutingTotals
    {
        public double Length { get; init; }
        public CostBreakdown Cost { get; init; }
        public RoutingCounts Counts { get; init; }
        public double SolveTime { get; init; }
    }

    [Description("A problem found while routing, e.g. stopInProhibitedSpace or legUnreachable.")]
    public record RoutingResponseWarning
    {
        public string Code { get; init; }
        public string Message { get; init; }
        public string StopId { get; init; }
        public int? LegIndex { get; init; }
        public string ElementId { get; init; }
    }

    [Description("Wall-clock times in seconds.")]
    public record RoutingTimings
    {
        public double CostMatrix { get; init; }
        public double Legs { get; init; }
        public double Total { get; init; }
    }
}
