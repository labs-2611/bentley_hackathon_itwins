using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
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
                NorthCrossings = new List<Crossing>[count],
                Obstructions = request.Walls
                    .Select(w => (PenetrationKind.Wall, w))
                    .Concat(request.Beams.Select(b => (PenetrationKind.Beam, b)))
                    .Where(e => e.Item2.ZMin <= grid.Z && grid.Z <= e.Item2.ZMax)
                    .Select(e => new Obstruction
                    {
                        Kind = e.Item1,
                        ElementId = e.Item2.Id,
                        Centreline = new Line
                        {
                            Start = new Point { X = e.Item2.Start[0], Y = e.Item2.Start[1], Z = grid.Z },
                            End = new Point { X = e.Item2.End[0], Y = e.Item2.End[1], Z = grid.Z }
                        }
                    })
                    .ToList()
            };

            for (int k = 0; k < count; k++)
            {
                model.Multiplier[k] = grid.SpaceIndex[k] < 0 ? 1 : request.Penalties.Multiplier(grid.Spaces[grid.SpaceIndex[k]].Tier);

                Point here = grid.Position(k);
                if (k % grid.CountX + 1 < grid.CountX)
                    model.EastCrossings[k] = NullIfEmpty(model.Crossings(here, grid.Position(k + 1)));
                if (k / grid.CountX + 1 < grid.CountY)
                    model.NorthCrossings[k] = NullIfEmpty(model.Crossings(here, grid.Position(k + grid.CountX)));
            }

            return model;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static List<Crossing> NullIfEmpty(List<Crossing> crossings)
        {
            return crossings.Count == 0 ? null : crossings;
        }

        /***************************************************/
    }
}
