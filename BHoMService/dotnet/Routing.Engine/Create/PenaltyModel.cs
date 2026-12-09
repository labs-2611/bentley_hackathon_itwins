using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using BH.Engine.Geometry;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;
using BH.oM.Routing;
using BH.Routing.Contract;

namespace BH.Engine.Routing
{
    public static partial class Create
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Works out the penalties on a grid's edges: each point's tier multiplier and, for each east and north edge, \n" +
            "the walls and beams whose plan centreline it crosses. Only walls and beams whose height range contains the routing height count, \n" +
            "so a doorway gap or a beam above the routing plane costs nothing.")]
        [Input("grid", "The routing grid.")]
        [Input("request", "The routing request: penalties, walls and beams.")]
        [Output("penalties", "The penalty model, or null when the grid or penalties are missing or a tier multiplier is below 1.")]
        public static PenaltyModel PenaltyModel(GridModel grid, RoutingRequest request)
        {
            TierMultipliers tiers = request?.Penalties?.TierMultipliers;
            if (grid == null || tiers == null)
            {
                BH.Engine.Base.Compute.RecordError("A penalty model needs a grid and the request's penalties.");
                return null;
            }

            if (tiers.Preferred < 1 || tiers.High < 1 || tiers.Low < 1)
            {
                BH.Engine.Base.Compute.RecordError("Tier multipliers must be at least 1, or the A* heuristic is no longer valid.");
                return null;
            }

            int count = grid.SpaceIndex.Length;
            PenaltyModel model = new PenaltyModel
            {
                Grid = grid,
                Penalties = request.Penalties,
                Multiplier = new double[count],
                EastCrossings = new List<Crossing>[count],
                NorthCrossings = new List<Crossing>[count]
            };

            for (int k = 0; k < count; k++)
                model.Multiplier[k] = grid.SpaceIndex[k] < 0 ? 1 : TierMultiplier(tiers, grid.Spaces[grid.SpaceIndex[k]].Tier);

            List<(PenetrationKind Kind, string Id, Line Centreline)> elements = request.Walls
                .Select(w => (PenetrationKind.Wall, w))
                .Concat(request.Beams.Select(b => (PenetrationKind.Beam, b)))
                .Where(e => e.Item2.ZMin <= grid.Z && grid.Z <= e.Item2.ZMax)
                .Select(e => (e.Item1, e.Item2.Id, new Line
                {
                    Start = new Point { X = e.Item2.Start[0], Y = e.Item2.Start[1], Z = grid.Z },
                    End = new Point { X = e.Item2.End[0], Y = e.Item2.End[1], Z = grid.Z }
                }))
                .ToList();

            for (int k = 0; k < count; k++)
            {
                Point here = grid.Position(k);
                Point east = k % grid.CountX + 1 < grid.CountX ? grid.Position(k + 1) : null;
                Point north = k / grid.CountX + 1 < grid.CountY ? grid.Position(k + grid.CountX) : null;
                foreach ((PenetrationKind kind, string id, Line centreline) in elements)
                {
                    if (east != null)
                        AddCrossing(model.EastCrossings, k, here, east, centreline, kind, id);
                    if (north != null)
                        AddCrossing(model.NorthCrossings, k, here, north, centreline, kind, id);
                }
            }

            return model;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static double TierMultiplier(TierMultipliers tiers, Tier tier)
        {
            switch (tier)
            {
                case Tier.Preferred:
                    return tiers.Preferred;
                case Tier.High:
                    return tiers.High;
                default:
                    return tiers.Low;
            }
        }

        /***************************************************/

        private static void AddCrossing(List<Crossing>[] crossings, int k, Point a, Point b, Line centreline, PenetrationKind kind, string elementId)
        {
            // Cheap plan bounding-box check first: most edges are nowhere near a given wall or beam.
            double tolerance = BH.oM.Geometry.Tolerance.Distance;
            if (Math.Max(a.X, b.X) < Math.Min(centreline.Start.X, centreline.End.X) - tolerance
                || Math.Min(a.X, b.X) > Math.Max(centreline.Start.X, centreline.End.X) + tolerance
                || Math.Max(a.Y, b.Y) < Math.Min(centreline.Start.Y, centreline.End.Y) - tolerance
                || Math.Min(a.Y, b.Y) > Math.Max(centreline.Start.Y, centreline.End.Y) + tolerance)
                return;

            Point crossing = new Line { Start = a, End = b }.LineIntersection(centreline);
            if (crossing == null)
                return;

            crossings[k] ??= new List<Crossing>();
            crossings[k].Add(new Crossing { Kind = kind, ElementId = elementId, Position = crossing });
        }

        /***************************************************/
    }
}
