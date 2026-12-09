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
    public static partial class Query
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Walls and beams whose centreline a straight segment at the routing height crosses. \n" +
            "A crossing at the segment's start is left out, so a path whose segments meet on a centreline counts it once.")]
        [Input("model", "The penalty model, with its wall and beam centrelines.")]
        [Input("start", "Segment start, at the routing height.")]
        [Input("end", "Segment end, at the routing height.")]
        [Output("crossings", "The crossings, in no particular order; empty when there are none.")]
        public static List<Crossing> Crossings(this PenaltyModel model, Point start, Point end)
        {
            List<Crossing> crossings = new List<Crossing>();
            double tolerance = BH.oM.Geometry.Tolerance.Distance;
            Line segment = new Line { Start = start, End = end };
            foreach (Obstruction obstruction in model.Obstructions)
            {
                // Cheap plan bounding-box check first: most segments are nowhere near a given wall or beam.
                Line c = obstruction.Centreline;
                if (Math.Max(start.X, end.X) < Math.Min(c.Start.X, c.End.X) - tolerance
                    || Math.Min(start.X, end.X) > Math.Max(c.Start.X, c.End.X) + tolerance
                    || Math.Max(start.Y, end.Y) < Math.Min(c.Start.Y, c.End.Y) - tolerance
                    || Math.Min(start.Y, end.Y) > Math.Max(c.Start.Y, c.End.Y) + tolerance)
                    continue;

                Point crossing = segment.LineIntersection(c);
                if (crossing == null || crossing.Distance(start) <= tolerance)
                    continue;

                crossings.Add(new Crossing { Kind = obstruction.Kind, ElementId = obstruction.ElementId, Position = crossing });
            }

            return crossings;
        }

        /***************************************************/

        [Description("Cost of any straight segment at the routing height, such as a terminal link or a stop spur, split into its parts. \n" +
            "Length is the segment's length, Room is (multiplier - 1) × length, and Wall and Beam are the fixed penalties for each centreline crossed.")]
        [Input("model", "The penalty model.")]
        [Input("start", "Segment start, at the routing height.")]
        [Input("end", "Segment end, at the routing height.")]
        [Input("multiplier", "Tier multiplier of the Space the segment runs through, at least 1.")]
        [Output("cost", "The cost breakdown.")]
        public static CostBreakdown SegmentCost(this PenaltyModel model, Point start, Point end, double multiplier)
        {
            List<Crossing> crossings = model.Crossings(start, end);
            double length = start.Distance(end);
            double room = (multiplier - 1) * length;
            double wall = crossings.Count(c => c.Kind == PenetrationKind.Wall) * model.Penalties.WallPenetration;
            double beam = crossings.Count(c => c.Kind == PenetrationKind.Beam) * model.Penalties.BeamPenetration;

            return new CostBreakdown
            {
                Total = length + room + wall + beam,
                Length = length,
                Room = room,
                Wall = wall,
                Beam = beam
            };
        }

        /***************************************************/

        [Description("Tier multiplier for a Space tier. Prohibited takes the low multiplier, which applies only on a stop spur.")]
        [Input("penalties", "The request's penalties.")]
        [Input("tier", "The Space's tier.")]
        [Output("multiplier", "Edge weight per metre, at least 1.")]
        public static double Multiplier(this RoutingPenalties penalties, Tier tier)
        {
            switch (tier)
            {
                case Tier.Preferred:
                    return penalties.TierMultipliers.Preferred;
                case Tier.High:
                    return penalties.TierMultipliers.High;
                default:
                    return penalties.TierMultipliers.Low;
            }
        }

        /***************************************************/
    }
}
