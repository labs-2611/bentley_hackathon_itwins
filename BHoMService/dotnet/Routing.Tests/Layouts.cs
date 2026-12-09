using System.Collections.Generic;
using System.Linq;
using BH.Routing.Contract;

namespace BH.Tests.Engine.Routing
{
    // Small hand-checkable layouts for the tests. Everything in metres, routed at 3.15 m with the test case's default penalties.
    public static class Layouts
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        public static RoutingRequest Layout(bool offsetHalfSpacing, params RoutingSpace[] spaces)
        {
            double maxX = spaces.Max(s => s.Footprint.Max(p => p[0]));
            double maxY = spaces.Max(s => s.Footprint.Max(p => p[1]));
            return new RoutingRequest
            {
                Grid = new RoutingGrid
                {
                    Extent = new Extent { Min = new[] { 0.0, 0.0 }, Max = new[] { maxX, maxY } },
                    RoutingHeight = 3.15,
                    MatrixSpacing = 2,
                    LegSpacing = 1,
                    OffsetHalfSpacing = offsetHalfSpacing,
                    ColumnClearance = 0.15
                },
                Penalties = new RoutingPenalties
                {
                    TierMultipliers = new TierMultipliers { Preferred = 1, High = 1.5, Low = 4 },
                    WallPenetration = 5,
                    BeamPenetration = 3,
                    Elbow = 2,
                    Crossover = 4,
                    AdjacencyMultiplier = 1.5
                },
                Spaces = spaces.ToList()
            };
        }

        /***************************************************/

        public static RoutingSpace Space(double x0, double y0, double x1, double y1, Tier tier, string id = "0x1")
        {
            return new RoutingSpace
            {
                Id = id,
                Name = tier.ToString(),
                Tier = tier,
                Footprint = Rectangle(x0, y0, x1, y1),
                ZMin = 0,
                ZMax = 3.6
            };
        }

        /***************************************************/

        public static RoutingColumn Column(double x, double y, double size, double zMin, double zMax)
        {
            double h = size / 2;
            return new RoutingColumn
            {
                Id = "0x99",
                Footprint = Rectangle(x - h, y - h, x + h, y + h),
                ZMin = zMin,
                ZMax = zMax
            };
        }

        /***************************************************/

        public static RoutingLinearElement Wall(double x0, double y0, double x1, double y1, string id = "0x20")
        {
            return Linear(x0, y0, x1, y1, 0.2, 0, 3.6, id);
        }

        /***************************************************/

        public static RoutingLinearElement Beam(double x0, double y0, double x1, double y1, double zMin = 3.0, string id = "0x30")
        {
            return Linear(x0, y0, x1, y1, 0.3, zMin, 3.6, id);
        }

        /***************************************************/

        // A marker 1 m above the floor, like the test case's ports.
        public static RoutingTerminal Terminal(string name, double x, double y, string spaceId, double z = 1.0)
        {
            return new RoutingTerminal { Id = "0x50", Name = name, Position = new[] { x, y, z }, PositionSource = PositionSource.Port, SpaceId = spaceId };
        }

        /***************************************************/

        public static List<double[]> Rectangle(double x0, double y0, double x1, double y1)
        {
            return new List<double[]> { new[] { x0, y0 }, new[] { x1, y0 }, new[] { x1, y1 }, new[] { x0, y1 } };
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static RoutingLinearElement Linear(double x0, double y0, double x1, double y1, double width, double zMin, double zMax, string id)
        {
            return new RoutingLinearElement
            {
                Id = id,
                Start = new[] { x0, y0 },
                End = new[] { x1, y1 },
                Width = width,
                ZMin = zMin,
                ZMax = zMax
            };
        }

        /***************************************************/
    }
}
