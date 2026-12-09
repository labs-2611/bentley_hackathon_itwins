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

        [Description("Creates the routing grid for a request: square points at the routing height over the grid extent, \n" +
            "offset by half a spacing when the request asks for it. Each point records the Space it lies in. \n" +
            "A point is a node unless it lies outside every Space, in a prohibited Space, or within a column footprint plus the column clearance. \n" +
            "Spaces are tested in plan only; columns count only when their height range contains the routing height.")]
        [Input("request", "The routing request: grid settings, Spaces and columns.")]
        [Input("spacing", "Grid spacing, e.g. the request's matrixSpacing or legSpacing.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Output("grid", "The routing grid, or null when the request has no grid extent or the spacing is not positive.")]
        public static GridModel GridModel(RoutingRequest request, double spacing)
        {
            if (request?.Grid?.Extent == null || spacing <= 0)
            {
                BH.Engine.Base.Compute.RecordError("A routing grid needs the request's grid extent and a positive spacing.");
                return null;
            }

            RoutingGrid settings = request.Grid;
            double z = settings.RoutingHeight;
            double offset = settings.OffsetHalfSpacing ? spacing / 2 : 0;
            double[] min = settings.Extent.Min;
            double[] max = settings.Extent.Max;

            List<Polyline> spaceOutlines = request.Spaces
                .Select(s => s.Footprint.ToPolyline(z))
                .ToList();
            List<Polyline> columnOutlines = request.Columns
                .Where(c => c.ZMin <= z && z <= c.ZMax)
                .Select(c => c.Footprint.ToPolyline(z))
                .ToList();

            GridModel grid = new GridModel
            {
                OriginX = min[0] + offset,
                OriginY = min[1] + offset,
                Spacing = spacing,
                Z = z,
                CountX = PointCount(max[0] - min[0], spacing, offset),
                CountY = PointCount(max[1] - min[1], spacing, offset),
                Spaces = request.Spaces
            };
            grid.SpaceIndex = new int[grid.CountX * grid.CountY];
            grid.IsNode = new bool[grid.CountX * grid.CountY];

            for (int k = 0; k < grid.SpaceIndex.Length; k++)
            {
                Point position = grid.Position(k);
                int space = SpaceAt(request.Spaces, spaceOutlines, position);
                grid.SpaceIndex[k] = space;
                grid.IsNode[k] = space >= 0
                    && request.Spaces[space].Tier != Tier.Prohibited
                    && !columnOutlines.Any(c => IsWithin(c, position, settings.ColumnClearance));
            }

            return grid;
        }

        /***************************************************/
        /**** Private Methods                           ****/
        /***************************************************/

        private static int PointCount(double length, double spacing, double offset)
        {
            // The small allowance keeps a point that lands on the far edge despite rounding.
            return length < offset ? 0 : (int)Math.Floor((length - offset) / spacing + 1e-9) + 1;
        }

        /***************************************************/

        private static int SpaceAt(List<RoutingSpace> spaces, List<Polyline> outlines, Point position)
        {
            List<Point> points = new List<Point> { position };

            // Strictly inside one Space: that Space.
            for (int s = 0; s < outlines.Count; s++)
            {
                if (outlines[s].IsContaining(points, false))
                    return s;
            }

            // On a shared edge: prefer a routable Space, so the edge between a corridor and a prohibited room stays usable.
            int onEdge = -1;
            for (int s = 0; s < outlines.Count; s++)
            {
                if (!outlines[s].IsContaining(points, true))
                    continue;
                if (spaces[s].Tier != Tier.Prohibited)
                    return s;
                if (onEdge < 0)
                    onEdge = s;
            }

            return onEdge;
        }

        /***************************************************/

        private static bool IsWithin(Polyline outline, Point position, double clearance)
        {
            return outline.IsContaining(new List<Point> { position }, true) || position.Distance(outline) <= clearance;
        }

        /***************************************************/
    }
}
