using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Base;
using BH.oM.Quantities.Attributes;
using BH.Routing.Contract;

namespace BH.oM.Routing
{
    [Description("A square routing grid in plan at one elevation, stored as compact arrays rather than a BHoM Graph. \n" +
        "Point (i, j) sits at (OriginX + i × Spacing, OriginY + j × Spacing, Z) and has index i + j × CountX.")]
    public class GridModel : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Length]
        [Description("X of grid point (0, 0), in metres.")]
        public virtual double OriginX { get; set; }

        [Length]
        [Description("Y of grid point (0, 0), in metres.")]
        public virtual double OriginY { get; set; }

        [Length]
        [Description("Distance between neighbouring grid points, in metres.")]
        public virtual double Spacing { get; set; }

        [Length]
        [Description("Elevation of the routing plane, in metres.")]
        public virtual double Z { get; set; }

        [Description("Number of grid points along X.")]
        public virtual int CountX { get; set; }

        [Description("Number of grid points along Y.")]
        public virtual int CountY { get; set; }

        [Description("The request's Spaces, in request order. SpaceIndex points into this list.")]
        public virtual List<RoutingSpace> Spaces { get; set; } = new List<RoutingSpace>();

        [Description("Per grid point: index into Spaces of the Space the point lies in, or -1 when it lies outside every Space.")]
        public virtual int[] SpaceIndex { get; set; } = new int[0];

        [Description("Per grid point: whether routing may use it. False outside every Space, in a prohibited Space, \n" +
            "and within a column's footprint plus the column clearance.")]
        public virtual bool[] IsNode { get; set; } = new bool[0];

        /***************************************************/
    }
}
