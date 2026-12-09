using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using BH.Engine.Geometry;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;
using BH.oM.Routing;
using BH.Routing.Contract;

namespace BH.Engine.Routing
{
    public static partial class Compute
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Routes a request in loop mode: origin → every stop → return. \n" +
            "Orders the stops on a cost matrix over the plain matrix-spacing grid, then routes each leg in that order on the turn-expanded leg-spacing grid, \n" +
            "keeping clear of the legs before it. A leg that fails is reported and the rest are still routed. \n" +
            "Each straight run of a leg, risers included, becomes one Pipe or Duct segment of the request's output kind and section. \n" +
            "Costs are recomputed from each path, never taken from BHoM's ShortestPathResult.Cost.")]
        [Input("request", "The routing request.")]
        [Input("progress", "Optional: called with the stage (\"matrix\" or \"legs\"), the steps done and the stage's total, \n" +
            "after each cost-matrix search and each leg, e.g. for a progress bar.")]
        [Output("response", "The routing response: ok, partial (some legs failed) or failed (with an error).")]
        public static RoutingResponse Route(this RoutingRequest request, Action<string, int, int> progress = null)
        {
            Stopwatch watch = Stopwatch.StartNew();
            if (request?.Origin == null || request.Grid == null || request.Penalties == null)
                return Failure("The request needs an origin, a grid and penalties.", watch);
            if (request.Mode != RoutingMode.Loop)
                return Failure("Only loop mode is available. Tree mode comes later.", watch);
            if (request.Stops == null || request.Stops.Count == 0)
                return Failure("The request has no stops.", watch);

            PenaltyModel matrixModel = Create.PenaltyModel(Create.GridModel(request, request.Grid.MatrixSpacing), request);
            PenaltyModel legModel = matrixModel == null ? null : Create.PenaltyModel(Create.GridModel(request, request.Grid.LegSpacing), request);
            if (legModel == null)
                return Failure(LastError() ?? "The routing grid could not be built.", watch);

            CostMatrix matrix = matrixModel.CostMatrix(request.Origin, request.Stops, request.Return, request.Algorithm, (done, total) => progress?.Invoke("matrix", done, total));
            List<RoutingStop> order = matrix.TourOrder().Select(i => request.Stops[i]).ToList();

            List<RoutingTerminal> terminals = new List<RoutingTerminal> { request.Origin };
            terminals.AddRange(order);
            terminals.Add(request.Return ?? request.Origin);

            Occupancy occupancy = Create.Occupancy(legModel.Grid, request);
            List<RoutingLeg> legs = new List<RoutingLeg>();
            List<RoutingSegment> segments = new List<RoutingSegment>();
            List<RoutingFitting> fittings = new List<RoutingFitting>();
            List<RoutingPenetration> penetrations = new List<RoutingPenetration>();
            // The reader's warnings pass through, except stopInProhibitedSpace: the router reports those itself, naming the legs that use the spur.
            List<RoutingResponseWarning> warnings = (request.Warnings ?? new List<RoutingWarning>())
                .Where(w => w.Code != "stopInProhibitedSpace")
                .Select(w => new RoutingResponseWarning { Code = w.Code, Message = w.Message, ElementId = w.ElementId })
                .ToList();
            for (int i = 0; i + 1 < terminals.Count; i++)
            {
                LegRoute route = legModel.RouteLeg(terminals[i], terminals[i + 1], true, request.Algorithm, occupancy);
                occupancy.Occupy(legModel.Grid, route);
                legs.Add(route.ToRoutingLeg(i, Reference(terminals[i], TerminalKind.Origin), Reference(terminals[i + 1], TerminalKind.Return)));
                progress?.Invoke("legs", i + 1, terminals.Count - 1);
                if (!route.Routed)
                {
                    warnings.Add(new RoutingResponseWarning { Code = "legUnreachable", Message = $"Leg {i}: {route.Message}", LegIndex = i, StopId = (terminals[i + 1] as RoutingStop)?.StopId });
                    continue;
                }

                segments.AddRange(route.ToSegments(i, request.OutputKind, request.Section));
                fittings.AddRange(route.Path.Skip(1).Take(route.Path.Count - 2).Select(p => new RoutingFitting { LegIndex = i, Kind = FittingKind.Elbow, Position = p.ToArray() }));
                penetrations.AddRange(route.Crossings.Select(c => new RoutingPenetration { LegIndex = i, Kind = c.Kind, ElementId = c.ElementId, Position = c.Position.ToArray() }));
            }

            warnings.AddRange(ProhibitedStopWarnings(request, order, legs));
            List<RoutingLeg> routed = legs.Where(l => l.Status == LegStatus.Ok).ToList();
            RunStatus status = routed.Count == legs.Count ? RunStatus.Ok : (routed.Count == 0 ? RunStatus.Failed : RunStatus.Partial);

            return new RoutingResponse
            {
                Status = status,
                Error = status == RunStatus.Failed ? "No leg could be routed." : null,
                StopOrder = order.Select(s => s.StopId).ToList(),
                Legs = legs,
                Segments = segments,
                Fittings = fittings,
                Penetrations = penetrations,
                Totals = new RoutingTotals
                {
                    Length = routed.Sum(l => l.Length),
                    Cost = routed.Select(l => l.Cost).Aggregate(new CostBreakdown(), Add),
                    Counts = new RoutingCounts
                    {
                        Elbows = routed.Sum(l => l.Counts.Elbows),
                        WallPenetrations = routed.Sum(l => l.Counts.WallPenetrations),
                        BeamPenetrations = routed.Sum(l => l.Counts.BeamPenetrations),
                        Crossings = routed.Sum(l => l.Counts.Crossings)
                    },
                    SolveTime = routed.Sum(l => l.SolveTime)
                },
                Warnings = warnings,
                Timings = new RoutingTimings
                {
                    CostMatrix = matrix.SolveTime,
                    Legs = legs.Sum(l => l.SolveTime),
                    Total = watch.Elapsed.TotalSeconds
                }
            };
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static RoutingLeg ToRoutingLeg(this LegRoute route, int index, TerminalRef from, TerminalRef to)
        {
            return new RoutingLeg
            {
                Index = index,
                From = from,
                To = to,
                Status = route.Routed ? LegStatus.Ok : LegStatus.Failed,
                Message = route.Message,
                Path = route.Path.Select(p => p.ToArray()).ToList(),
                Length = route.Cost?.Length ?? 0,
                Cost = route.Cost ?? new CostBreakdown(),
                Counts = new RoutingCounts
                {
                    Elbows = route.Elbows,
                    WallPenetrations = route.Crossings.Count(c => c.Kind == PenetrationKind.Wall),
                    BeamPenetrations = route.Crossings.Count(c => c.Kind == PenetrationKind.Beam),
                    Crossings = route.Crossovers
                },
                OpenedSpaceIds = route.OpenedSpaceIds,
                SolveTime = route.SolveTime
            };
        }

        /***************************************************/

        // One Pipe or Duct per straight run of the leg's path, risers included. The path's collinear points are already merged.
        private static IEnumerable<RoutingSegment> ToSegments(this LegRoute route, int index, OutputKind kind, RoutingSection section)
        {
            for (int i = 0; i + 1 < route.Path.Count; i++)
            {
                yield return new RoutingSegment
                {
                    LegIndex = index,
                    Kind = kind,
                    Start = route.Path[i].ToArray(),
                    End = route.Path[i + 1].ToArray(),
                    Length = route.Path[i].Distance(route.Path[i + 1]),
                    Section = section
                };
            }
        }

        /***************************************************/

        // A leg's start that is not a stop is the origin; its end that is not a stop is the return.
        private static TerminalRef Reference(RoutingTerminal terminal, TerminalKind otherwise)
        {
            if (terminal is RoutingStop stop)
                return new TerminalRef { Kind = TerminalKind.Stop, StopId = stop.StopId };

            return new TerminalRef { Kind = otherwise };
        }

        /***************************************************/

        // One warning per stop in a prohibited Space, naming the legs that reach it by its spur.
        private static IEnumerable<RoutingResponseWarning> ProhibitedStopWarnings(RoutingRequest request, List<RoutingStop> order, List<RoutingLeg> legs)
        {
            foreach (RoutingStop stop in order)
            {
                RoutingSpace space = request.Spaces.FirstOrDefault(s => s.Id == stop.SpaceId);
                if (space == null || space.Tier != Tier.Prohibited)
                    continue;

                List<int> spurLegs = legs.Where(l => l.OpenedSpaceIds.Contains(space.Id)).Select(l => l.Index).ToList();
                string reached = spurLegs.Count == 0 ? "no leg reached it" : $"leg{(spurLegs.Count > 1 ? "s" : "")} {string.Join(" and ", spurLegs)} reach it by a spur from the nearest routable Space";
                yield return new RoutingResponseWarning
                {
                    Code = "stopInProhibitedSpace",
                    Message = $"{stop.Name} is in '{space.Name}', where routing is prohibited: {reached}.",
                    StopId = stop.StopId,
                    ElementId = space.Id
                };
            }
        }

        /***************************************************/

        private static CostBreakdown Add(CostBreakdown a, CostBreakdown b)
        {
            return new CostBreakdown
            {
                Total = a.Total + b.Total,
                Length = a.Length + b.Length,
                Room = a.Room + b.Room,
                Elbow = a.Elbow + b.Elbow,
                Wall = a.Wall + b.Wall,
                Beam = a.Beam + b.Beam,
                Reuse = a.Reuse + b.Reuse
            };
        }

        /***************************************************/

        // Rounded to the micrometre, so the JSON shows 3.15 rather than 3.1500000000000004.
        private static double[] ToArray(this Point point)
        {
            return new[] { Math.Round(point.X, 6), Math.Round(point.Y, 6), Math.Round(point.Z, 6) };
        }

        /***************************************************/

        private static RoutingResponse Failure(string error, Stopwatch watch)
        {
            return new RoutingResponse
            {
                Status = RunStatus.Failed,
                Error = error,
                Totals = new RoutingTotals { Cost = new CostBreakdown(), Counts = new RoutingCounts() },
                Timings = new RoutingTimings { Total = watch.Elapsed.TotalSeconds }
            };
        }

        /***************************************************/
    }
}
