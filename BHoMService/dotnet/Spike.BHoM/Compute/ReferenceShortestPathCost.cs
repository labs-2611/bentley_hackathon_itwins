using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using BH.oM.Analytical.Graph;
using BH.oM.Base;
using BH.oM.Base.Attributes;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.Spike.Routing
{
    public static partial class Compute
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Heap-based Dijkstra over the same Graph, costing each Relation as straight length x Weight. \n" +
            "Used only to check whether BHoM's search returned an optimal path.")]
        [Input("graph", "Graph whose entities are MEP Nodes.")]
        [Input("start", "Start entity.")]
        [Input("end", "End entity.")]
        [Output("cost", "Optimal path cost, or infinity when the end is unreachable.")]
        public static double ReferenceShortestPathCost(Graph graph, IBHoMObject start, IBHoMObject end)
        {
            if (graph == null || start == null || end == null)
                return double.NaN;

            Dictionary<Guid, List<IRelation>> outgoing = graph.Relations
                .GroupBy(r => r.Source)
                .ToDictionary(g => g.Key, g => g.ToList());
            Dictionary<Guid, double> best = new Dictionary<Guid, double> { [start.BHoM_Guid] = 0 };
            PriorityQueue<Guid, double> queue = new PriorityQueue<Guid, double>();
            queue.Enqueue(start.BHoM_Guid, 0);

            while (queue.TryDequeue(out Guid current, out double cost))
            {
                if (cost > best[current])
                    continue;
                if (current == end.BHoM_Guid)
                    return cost;
                if (!outgoing.TryGetValue(current, out List<IRelation> relations))
                    continue;

                foreach (IRelation r in relations)
                {
                    double next = cost + graph.EdgeCost(r);
                    if (!best.TryGetValue(r.Target, out double known) || next < known)
                    {
                        best[r.Target] = next;
                        queue.Enqueue(r.Target, next);
                    }
                }
            }

            return double.PositiveInfinity;
        }

        /***************************************************/
    }

    public static partial class Query
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Cost of one Relation between two MEP Nodes: straight-line length x Weight, as BHoM A* intends.")]
        [Input("graph", "Graph containing the Relation.")]
        [Input("relation", "The Relation to cost.")]
        [Output("cost", "Length x Weight.")]
        public static double EdgeCost(this Graph graph, IRelation relation)
        {
            MEPNode a = graph.Entities[relation.Source] as MEPNode;
            MEPNode b = graph.Entities[relation.Target] as MEPNode;
            double dx = a.Position.X - b.Position.X;
            double dy = a.Position.Y - b.Position.Y;
            double dz = a.Position.Z - b.Position.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz) * relation.Weight;
        }

        /***************************************************/

        [Description("Number of changes of direction along a path of MEP Nodes. Repeated positions are skipped.")]
        [Input("path", "Ordered path entities.")]
        [Output("elbows", "Number of direction changes.")]
        public static int ElbowCount(this List<IBHoMObject> path)
        {
            if (path == null)
                return 0;

            List<BH.oM.Geometry.Point> points = new List<BH.oM.Geometry.Point>();
            foreach (MEPNode n in path.OfType<MEPNode>())
            {
                if (points.Count == 0 || Math.Abs(points[^1].X - n.Position.X) + Math.Abs(points[^1].Y - n.Position.Y) > 1e-9)
                    points.Add(n.Position);
            }

            int elbows = 0;
            for (int i = 2; i < points.Count; i++)
            {
                bool previousIsX = Math.Abs(points[i - 1].X - points[i - 2].X) > 1e-9;
                bool currentIsX = Math.Abs(points[i].X - points[i - 1].X) > 1e-9;
                if (previousIsX != currentIsX)
                    elbows++;
            }

            return elbows;
        }

        /***************************************************/
    }
}
