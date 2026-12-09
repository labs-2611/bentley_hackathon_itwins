using System;
using System.Collections.Generic;
using System.Linq;
using BH.Engine.Routing;
using BH.oM.Routing;
using BH.Routing.Contract;
using NUnit.Framework;
using static BH.Tests.Engine.Routing.Layouts;

namespace BH.Tests.Engine.Routing.Compute
{
    public class TourOrderTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void TourOrder_ThreeStopsAlongACorridor_VisitsThemInOrder()
        {
            PenaltyModel model = Model(Layout(true, Space(0, 0, 10, 1, Tier.Preferred, "0xa")));
            List<RoutingStop> stops = new List<RoutingStop> { Stop("S1", 7.5), Stop("S2", 2.5), Stop("S3", 5.5) };

            CostMatrix matrix = model.CostMatrix(Terminal("O", 0.5, 0.5, "0xa"), stops, Terminal("R", 9.5, 0.5, "0xa"));
            List<int> order = matrix.TourOrder();

            Assert.That(order, Is.EqualTo(new[] { 1, 2, 0 }));
            Assert.That(matrix.TourCost(order), Is.EqualTo(9).Within(1e-9));
            Assert.That(matrix.Costs[1][2], Is.EqualTo(5).Within(1e-9));
        }

        /***************************************************/

        [Test]
        public void TourOrder_EveryStopHasASequence_FollowsIt()
        {
            CostMatrix matrix = Matrix(new[] { 0.0, 1, 2, 3, 4 });
            for (int i = 1; i <= 3; i++)
                matrix.Terminals[i] = ((RoutingStop)matrix.Terminals[i]) with { Sequence = 10 - i };

            Assert.That(matrix.TourOrder(), Is.EqualTo(new[] { 2, 1, 0 }));
        }

        /***************************************************/

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void TourOrder_SevenRandomStops_HeldKarpMatchesEveryPermutation(int seed)
        {
            CostMatrix matrix = RandomMatrix(7, seed);

            double best = Permutations(Enumerable.Range(0, 7).ToList()).Min(p => matrix.TourCost(p));

            Assert.That(matrix.TourCost(matrix.TourOrder()), Is.EqualTo(best).Within(1e-9));
        }

        /***************************************************/

        [Test]
        public void TourOrder_TwentyStopsOnALine_TwoOptFindsTheStraightTour()
        {
            List<double> x = new List<double> { 0 };
            x.AddRange(new[] { 13.0, 2, 19, 7, 11, 5, 17, 1, 9, 15, 3, 20, 8, 14, 6, 18, 4, 12, 10, 16 });
            x.Add(21);
            CostMatrix matrix = Matrix(x.ToArray());

            List<int> order = matrix.TourOrder();

            Assert.That(order.Select(i => x[i + 1]), Is.Ordered);
            Assert.That(matrix.TourCost(order), Is.EqualTo(21).Within(1e-9));
        }

        /***************************************************/

        [Test]
        public void TourOrder_UnreachableStop_StillOrdersTheOthers()
        {
            CostMatrix matrix = Matrix(new[] { 0.0, 3, 1, 2, 4 });
            for (int i = 0; i < 5; i++)
            {
                if (i != 2)
                    matrix.Costs[2][i] = matrix.Costs[i][2] = double.PositiveInfinity;
            }

            List<int> order = matrix.TourOrder();

            Assert.That(order, Is.EquivalentTo(new[] { 0, 1, 2 }));
            Assert.That(order.Where(i => i != 1), Is.EqualTo(new[] { 2, 0 }), "The reachable stops at x = 2 and x = 3 stay in order.");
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

        // Markers on a line at the given x, the first the origin and the last the return; costs are the distances.
        private static CostMatrix Matrix(double[] x)
        {
            List<RoutingTerminal> terminals = new List<RoutingTerminal> { new RoutingTerminal { Name = "O" } };
            terminals.AddRange(Enumerable.Range(1, x.Length - 2).Select(i => new RoutingStop { Name = $"S{i}", StopId = $"S{i}" }));
            terminals.Add(new RoutingTerminal { Name = "R" });

            return new CostMatrix
            {
                Terminals = terminals,
                Costs = x.Select(a => x.Select(b => Math.Abs(a - b)).ToArray()).ToArray()
            };
        }

        /***************************************************/

        // Random points in a 10 m square with Manhattan distances, as on a grid.
        private static CostMatrix RandomMatrix(int stops, int seed)
        {
            Random random = new Random(seed);
            double[][] p = Enumerable.Range(0, stops + 2).Select(i => new[] { random.NextDouble() * 10, random.NextDouble() * 10 }).ToArray();
            CostMatrix matrix = Matrix(new double[stops + 2]);
            matrix.Costs = p.Select(a => p.Select(b => Math.Abs(a[0] - b[0]) + Math.Abs(a[1] - b[1])).ToArray()).ToArray();
            return matrix;
        }

        /***************************************************/

        private static IEnumerable<List<int>> Permutations(List<int> items)
        {
            if (items.Count <= 1)
            {
                yield return items;
                yield break;
            }

            foreach (int first in items)
            {
                foreach (List<int> rest in Permutations(items.Where(i => i != first).ToList()))
                    yield return new List<int> { first }.Concat(rest).ToList();
            }
        }

        /***************************************************/
    }
}
