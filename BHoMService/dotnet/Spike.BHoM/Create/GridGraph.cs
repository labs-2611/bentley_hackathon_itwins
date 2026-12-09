using System;
using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Analytical.Graph;
using BH.oM.Base;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.Spike.Routing
{
    public static partial class Create
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Creates a plain 4-connected grid Graph of MEP Nodes over a rectangle, offset by half a spacing. \n" +
            "Every edge is added in both directions with a weight of 1.")]
        [Input("width", "Extent of the grid in X.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Input("depth", "Extent of the grid in Y.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Input("spacing", "Distance between grid points.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Input("z", "Elevation of the grid.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Output("grid", "The grid Graph plus the node lookup by column and row.")]
        public static GridGraph PlainGridGraph(double width, double depth, double spacing, double z = 0)
        {
            int nx = (int)Math.Floor(width / spacing);
            int ny = (int)Math.Floor(depth / spacing);
            MEPNode[,] nodes = new MEPNode[nx, ny];
            Graph graph = new Graph();

            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < ny; j++)
                {
                    nodes[i, j] = Node(i, j, spacing, z);
                    graph.Entities[nodes[i, j].BHoM_Guid] = nodes[i, j];
                }
            }

            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < ny; j++)
                {
                    if (i + 1 < nx)
                        AddBoth(graph, nodes[i, j], nodes[i + 1, j], 1.0);
                    if (j + 1 < ny)
                        AddBoth(graph, nodes[i, j], nodes[i, j + 1], 1.0);
                }
            }

            return new GridGraph
            {
                Graph = graph,
                Start = nodes[0, 0],
                End = nodes[nx - 1, ny - 1],
                PointCount = nx * ny
            };
        }

        /***************************************************/

        [Description("Creates a direction-expanded grid Graph: each grid point becomes one MEP Node per arrival direction (E, W, N, S). \n" +
            "Going straight costs the segment length; turning folds the elbow penalty into the weight (1 + elbowPenalty / spacing). \n" +
            "Reversing is not allowed. A virtual start and end node sit on the first and last grid points.")]
        [Input("width", "Extent of the grid in X.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Input("depth", "Extent of the grid in Y.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Input("spacing", "Distance between grid points.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Input("elbowPenalty", "Extra cost, in metres of straight run, added on any change of direction.")]
        [Input("z", "Elevation of the grid.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Output("grid", "The expanded Graph plus its virtual start and end nodes.")]
        public static GridGraph TurnExpandedGridGraph(double width, double depth, double spacing, double elbowPenalty, double z = 0)
        {
            int nx = (int)Math.Floor(width / spacing);
            int ny = (int)Math.Floor(depth / spacing);
            int[] dx = { 1, -1, 0, 0 };
            int[] dy = { 0, 0, 1, -1 };
            int[] opposite = { 1, 0, 3, 2 };
            MEPNode[,,] nodes = new MEPNode[nx, ny, 4];
            Graph graph = new Graph();

            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < ny; j++)
                {
                    for (int d = 0; d < 4; d++)
                    {
                        nodes[i, j, d] = Node(i, j, spacing, z);
                        graph.Entities[nodes[i, j, d].BHoM_Guid] = nodes[i, j, d];
                    }
                }
            }

            double turnWeight = 1.0 + elbowPenalty / spacing;
            for (int i = 0; i < nx; i++)
            {
                for (int j = 0; j < ny; j++)
                {
                    for (int d = 0; d < 4; d++)
                    {
                        for (int e = 0; e < 4; e++)
                        {
                            if (e == opposite[d])
                                continue;

                            int ni = i + dx[e];
                            int nj = j + dy[e];
                            if (ni < 0 || nj < 0 || ni >= nx || nj >= ny)
                                continue;

                            AddOne(graph, nodes[i, j, d], nodes[ni, nj, e], e == d ? 1.0 : turnWeight);
                        }
                    }
                }
            }

            // Virtual terminals: start leaves in any direction, end is reached from any direction.
            MEPNode start = Node(0, 0, spacing, z);
            MEPNode end = Node(nx - 1, ny - 1, spacing, z);
            graph.Entities[start.BHoM_Guid] = start;
            graph.Entities[end.BHoM_Guid] = end;
            for (int e = 0; e < 4; e++)
            {
                int ni = dx[e];
                int nj = dy[e];
                if (ni >= 0 && nj >= 0 && ni < nx && nj < ny)
                    AddOne(graph, start, nodes[ni, nj, e], 1.0);

                AddOne(graph, nodes[nx - 1, ny - 1, e], end, 1.0);
            }

            return new GridGraph
            {
                Graph = graph,
                Start = start,
                End = end,
                PointCount = nx * ny
            };
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static MEPNode Node(int i, int j, double spacing, double z)
        {
            return new MEPNode
            {
                Position = new Point
                {
                    X = (i + 0.5) * spacing,
                    Y = (j + 0.5) * spacing,
                    Z = z
                },
                Name = $"{i},{j}"
            };
        }

        /***************************************************/

        private static void AddBoth(Graph graph, IBHoMObject a, IBHoMObject b, double weight)
        {
            AddOne(graph, a, b, weight);
            AddOne(graph, b, a, weight);
        }

        /***************************************************/

        private static void AddOne(Graph graph, IBHoMObject a, IBHoMObject b, double weight)
        {
            graph.Relations.Add(new Relation
            {
                Source = a.BHoM_Guid,
                Target = b.BHoM_Guid,
                Weight = weight
            });
        }

        /***************************************************/
    }

    [Description("A grid Graph with the two nodes a search should run between.")]
    public class GridGraph
    {
        [Description("The BHoM Graph.")]
        public Graph Graph { get; set; }

        [Description("Node the search starts from.")]
        public IBHoMObject Start { get; set; }

        [Description("Node the search ends at.")]
        public IBHoMObject End { get; set; }

        [Description("Number of grid points before direction expansion.")]
        public int PointCount { get; set; }
    }
}
