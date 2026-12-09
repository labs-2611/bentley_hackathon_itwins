using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Geometry;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;

namespace BH.Tests.Engine.Routing.Create
{
    public class GridModelTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void GridModel_HalfSpacingOffset_PointsSitInsideTheSpace()
        {
            RoutingRequest request = Layout(true, Space(0, 0, 4, 2, Tier.Preferred));

            GridModel grid = BH.Engine.Routing.Create.GridModel(request, 1);

            Assert.Multiple(() =>
            {
                Assert.That((grid.CountX, grid.CountY), Is.EqualTo((4, 2)));
                Assert.That(Xy(grid.Position(0)), Is.EqualTo((0.5, 0.5)));
                Assert.That(Xy(grid.Position(7)), Is.EqualTo((3.5, 1.5)));
                Assert.That(grid.Position(0).Z, Is.EqualTo(3.15));
                Assert.That(grid.IsNode, Is.All.True);
                Assert.That(grid.SpaceIndex, Is.All.EqualTo(0));
            });
        }

        /***************************************************/

        [Test]
        public void GridModel_NoOffset_PointsIncludeTheEdges()
        {
            RoutingRequest request = Layout(false, Space(0, 0, 4, 2, Tier.Preferred));

            GridModel grid = BH.Engine.Routing.Create.GridModel(request, 1);

            Assert.That((grid.CountX, grid.CountY), Is.EqualTo((5, 3)));
            Assert.That(Xy(grid.Position(14)), Is.EqualTo((4.0, 2.0)));
            Assert.That(grid.IsNode, Is.All.True);
        }

        /***************************************************/

        [Test]
        public void GridModel_ProhibitedSpace_PointsAreNotNodesButKeepTheirSpace()
        {
            RoutingRequest request = Layout(true, Space(0, 0, 2, 2, Tier.Preferred), Space(2, 0, 4, 2, Tier.Prohibited));

            GridModel grid = BH.Engine.Routing.Create.GridModel(request, 1);

            Assert.That(Nodes(grid).Select(k => Xy(grid.Position(k)).Item1), Is.All.LessThan(2));
            Assert.That(grid.SpaceIndex, Is.EqualTo(new[] { 0, 0, 1, 1, 0, 0, 1, 1 }));
        }

        /***************************************************/

        [Test]
        public void GridModel_PointOnEdgeOfProhibitedSpace_BelongsToTheRoutableSpace()
        {
            RoutingRequest request = Layout(false, Space(2, 0, 4, 2, Tier.Prohibited), Space(0, 0, 2, 2, Tier.Preferred));

            GridModel grid = BH.Engine.Routing.Create.GridModel(request, 1);
            int onEdge = 2 + 1 * grid.CountX;

            Assert.That(Xy(grid.Position(onEdge)), Is.EqualTo((2.0, 1.0)));
            Assert.That(grid.SpaceIndex[onEdge], Is.EqualTo(1));
            Assert.That(grid.IsNode[onEdge], Is.True);
        }

        /***************************************************/

        [TestCase(0.0, 0)]
        [TestCase(0.15, 4)]
        public void GridModel_Column_RemovesPointsWithinFootprintPlusClearance(double clearance, int removed)
        {
            // 0.35 m column centred at (2, 1); the four nearest 0.5 m grid points are 0.106 m from its corners.
            RoutingRequest request = Layout(true, Space(0, 0, 4, 2, Tier.Preferred)) with
            {
                Columns = new List<RoutingColumn> { Column(2, 1, 0.35, 0, 3.6) }
            };
            request = request with { Grid = request.Grid with { ColumnClearance = clearance } };

            GridModel grid = BH.Engine.Routing.Create.GridModel(request, 0.5);

            Assert.That(grid.IsNode.Count(n => !n), Is.EqualTo(removed));
        }

        /***************************************************/

        [Test]
        public void GridModel_ColumnBelowRoutingHeight_IsIgnored()
        {
            RoutingRequest request = Layout(true, Space(0, 0, 4, 2, Tier.Preferred)) with
            {
                Columns = new List<RoutingColumn> { Column(2, 1, 0.35, 0, 3.0) }
            };

            GridModel grid = BH.Engine.Routing.Create.GridModel(request, 0.5);

            Assert.That(grid.IsNode, Is.All.True);
        }

        /***************************************************/

        [TestCase(1.0, 60, 38, 1822)]
        [TestCase(2.0, 30, 19, 471)]
        public void GridModel_ArcRequest_ExcludesTheThreeProhibitedSpaces(double spacing, int countX, int countY, int nodes)
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));

            GridModel grid = BH.Engine.Routing.Create.GridModel(request, spacing);

            Assert.Multiple(() =>
            {
                Assert.That((grid.CountX, grid.CountY), Is.EqualTo((countX, countY)));
                Assert.That(grid.SpaceIndex, Is.All.GreaterThanOrEqualTo(0), "The Spaces tile the floor.");
                Assert.That(grid.IsNode.Count(n => n), Is.EqualTo(nodes));
                Assert.That(Nodes(grid).Select(k => grid.Spaces[grid.SpaceIndex[k]].Tier), Has.None.EqualTo(Tier.Prohibited));
            });
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static RoutingRequest Layout(bool offsetHalfSpacing, params RoutingSpace[] spaces)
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
                Spaces = spaces.ToList()
            };
        }

        /***************************************************/

        private static RoutingSpace Space(double x0, double y0, double x1, double y1, Tier tier)
        {
            return new RoutingSpace
            {
                Id = "0x1",
                Name = tier.ToString(),
                Tier = tier,
                Footprint = Rectangle(x0, y0, x1, y1),
                ZMin = 0,
                ZMax = 3.6
            };
        }

        /***************************************************/

        private static RoutingColumn Column(double x, double y, double size, double zMin, double zMax)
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

        private static List<double[]> Rectangle(double x0, double y0, double x1, double y1)
        {
            return new List<double[]> { new[] { x0, y0 }, new[] { x1, y0 }, new[] { x1, y1 }, new[] { x0, y1 } };
        }

        /***************************************************/

        private static IEnumerable<int> Nodes(GridModel grid)
        {
            return Enumerable.Range(0, grid.IsNode.Length).Where(k => grid.IsNode[k]);
        }

        /***************************************************/

        private static (double, double) Xy(Point point)
        {
            return (point.X, point.Y);
        }

        /***************************************************/
    }
}
