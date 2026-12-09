using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;

namespace BH.Engine.Routing
{
    public static partial class Convert
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Converts a contract footprint (plan points, first point not repeated) into a closed BHoM Polyline at one elevation.")]
        [Input("footprint", "Plan polygon as [x, y] pairs in metres, first point not repeated.")]
        [Input("z", "Elevation to place the Polyline at, in metres.", typeof(BH.oM.Quantities.Attributes.Length))]
        [Output("polyline", "Closed Polyline: the first point is repeated at the end.")]
        public static Polyline ToPolyline(this List<double[]> footprint, double z)
        {
            if (footprint == null || footprint.Count < 3)
            {
                BH.Engine.Base.Compute.RecordError("A footprint needs at least three points.");
                return null;
            }

            List<Point> points = footprint
                .Select(p => new Point { X = p[0], Y = p[1], Z = z })
                .ToList();
            points.Add(points[0]);

            return new Polyline { ControlPoints = points };
        }

        /***************************************************/
    }
}
