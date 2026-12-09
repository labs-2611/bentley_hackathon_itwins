using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using BH.oM.Analytical.Graph;
using BH.oM.Base;
using BH.oM.Base.Attributes;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.Engine.Routing
{
    public static partial class Compute
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Heap-based Dijkstra over a Graph of MEP Nodes, costing each Relation as straight length × Weight. \n" +
            "Used to check that BHoM's search returned an optimal path. Carried over from the Phase 0 spike.")]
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
                    double next = cost + RelationCost(graph, r);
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
        /**** Private Methods                           ****/
        /***************************************************/

        private static double RelationCost(Graph graph, IRelation relation)
        {
            MEPNode a = (MEPNode)graph.Entities[relation.Source];
            MEPNode b = (MEPNode)graph.Entities[relation.Target];
            double dx = a.Position.X - b.Position.X;
            double dy = a.Position.Y - b.Position.Y;
            double dz = a.Position.Z - b.Position.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz) * relation.Weight;
        }

        /***************************************************/
    }
}
