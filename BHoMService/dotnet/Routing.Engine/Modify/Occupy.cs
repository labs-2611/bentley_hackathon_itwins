using System;
using System.ComponentModel;
using BH.Engine.Geometry;
using BH.oM.Base.Attributes;
using BH.oM.Routing;

namespace BH.Engine.Routing
{
    public static partial class Modify
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Marks a routed leg's grid points and edges as occupied, and the points beside them as near. \n" +
            "Changes the occupancy in place: it builds up over the legs of one run.")]
        [Input("occupancy", "The occupancy of the run so far.")]
        [Input("grid", "The grid the leg was routed on.")]
        [Input("leg", "The routed leg. A failed leg occupies nothing.")]
        public static void Occupy(this Occupancy occupancy, GridModel grid, LegRoute leg)
        {
            if (leg == null || !leg.Routed)
                return;

            for (int i = 0; i < leg.GridPoints.Count; i++)
            {
                int k = leg.GridPoints[i];
                occupancy.Points.Add(k);
                occupancy.Near.Remove(k);
                if (i > 0)
                {
                    int previous = leg.GridPoints[i - 1];
                    occupancy.Edges.Add((Math.Min(previous, k), Math.Max(previous, k)));
                }

                // Points closer than the reach: search the cells around, since the reach may exceed one spacing.
                int cells = (int)Math.Ceiling(occupancy.Reach / grid.Spacing);
                int ki = k % grid.CountX;
                int kj = k / grid.CountX;
                for (int j = Math.Max(0, kj - cells); j <= Math.Min(grid.CountY - 1, kj + cells); j++)
                {
                    for (int x = Math.Max(0, ki - cells); x <= Math.Min(grid.CountX - 1, ki + cells); x++)
                    {
                        int n = x + j * grid.CountX;
                        if (n != k && !occupancy.Points.Contains(n) && grid.Position(n).Distance(grid.Position(k)) < occupancy.Reach)
                            occupancy.Near.Add(n);
                    }
                }
            }
        }

        /***************************************************/
    }
}
