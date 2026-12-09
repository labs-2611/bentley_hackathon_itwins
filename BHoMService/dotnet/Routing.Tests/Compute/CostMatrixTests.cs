using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Compute
{
    public class CostMatrixTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void CostMatrix_NoReturnMarker_ReturnsToTheOriginWithoutAnotherSearch()
        {
            PenaltyModel model = Model(Layout(true, Space(0, 0, 10, 1, Tier.Preferred, "0xa")));

            CostMatrix matrix = model.CostMatrix(Terminal("O", 0.5, 0.5, "0xa"), new List<RoutingStop> { Stop("S1", 7.5) });

            Assert.That(matrix.Terminals.Select(t => t.Name), Is.EqualTo(new[] { "O", "S1", "O" }));
            Assert.That(matrix.Costs[0][2], Is.EqualTo(0));
            Assert.That(matrix.Costs[1][2], Is.EqualTo(matrix.Costs[1][0]));
        }

        /***************************************************/

        [Test]
        public void CostMatrix_ArcRequestOn2mGrid_EveryStopReachableAndSymmetric()
        {
            RoutingRequest request = BH.Engine.Routing.Convert.ToRoutingRequest(TestData.Read("test-data/arc-request.json"));
            PenaltyModel model = BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, request.Grid.MatrixSpacing), request);

            CostMatrix matrix = model.CostMatrix(request.Origin, request.Stops, request.Return);

            Assert.Multiple(() =>
            {
                Assert.That(matrix.Costs.SelectMany(row => row), Is.All.LessThan(double.PositiveInfinity));
                for (int i = 0; i < matrix.Costs.Length; i++)
                {
                    for (int j = 0; j < matrix.Costs.Length; j++)
                        Assert.That(matrix.Costs[i][j], Is.EqualTo(matrix.Costs[j][i]));
                }

                Assert.That(matrix.Costs[0][1], Is.EqualTo(model.RouteLeg(request.Origin, request.Stops[0], false).SearchCost.Total).Within(1e-9));
            });
            TestContext.Out.WriteLine($"Matrix: {(matrix.Costs.Length - 1) * (matrix.Costs.Length - 2) / 2} searches in {matrix.SolveTime:F2} s");
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static PenaltyModel Model(RoutingRequest request)
        {
            return BH.Engine.Routing.Create.PenaltyModel(BH.Engine.Routing.Create.GridModel(request, 1), request);
        }

        /***************************************************/

        private static RoutingStop Stop(string name, double x)
        {
            return new RoutingStop { Id = "0x60", Name = name, StopId = name, Position = new[] { x, 0.5, 1.0 }, PositionSource = PositionSource.Port, SpaceId = "0xa" };
        }

        /***************************************************/
    }
}
