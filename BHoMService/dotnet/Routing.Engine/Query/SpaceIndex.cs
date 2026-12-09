using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using BH.Engine.Geometry;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;
using BH.Routing.Contract;

namespace BH.Engine.Routing
{
    public static partial class Query
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Index of the Space a point lies in, tested in plan. A point strictly inside a Space belongs to it. \n" +
            "A point on a shared edge belongs to a routable Space in preference to a prohibited one, so the edge between a corridor and a prohibited room stays usable.")]
        [Input("spaces", "The request's Spaces.")]
        [Input("point", "The point, at the routing height.")]
        [Input("outlines", "Optional: the Spaces' footprints as closed Polylines at the point's height, in the same order, to avoid rebuilding them on every call.")]
        [Output("index", "Index into spaces, or -1 when the point is outside every Space.")]
        public static int SpaceIndex(this List<RoutingSpace> spaces, Point point, List<Polyline> outlines = null)
        {
            outlines ??= spaces.Select(s => s.Footprint.ToPolyline(point.Z)).ToList();
            List<Point> points = new List<Point> { point };

            for (int s = 0; s < outlines.Count; s++)
            {
                if (outlines[s].IsContaining(points, false))
                    return s;
            }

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
    }
}
