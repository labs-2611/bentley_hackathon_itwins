using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Base;
using BH.oM.Geometry;
using BH.Routing.Contract;

namespace BH.oM.Routing
{
    [Description("Penalties on a GridModel's edges: the tier multiplier of each grid point, and the walls and beams each edge crosses. \n" +
        "Edge k → k + 1 is point k's east edge; edge k → k + CountX is its north edge.")]
    public class PenaltyModel : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Description("The grid the penalties apply to.")]
        public virtual GridModel Grid { get; set; }

        [Description("The request's penalties, in equivalent metres and dimensionless multipliers.")]
        public virtual RoutingPenalties Penalties { get; set; }

        [Description("Per grid point: the tier multiplier of its Space, at least 1. Prohibited Spaces take the low multiplier, \n" +
            "which applies only where the stop exception lets a route in. Points outside every Space take 1.")]
        public virtual double[] Multiplier { get; set; } = new double[0];

        [Description("Wall and beam centrelines at the routing height: only those whose height range contains it.")]
        public virtual List<Obstruction> Obstructions { get; set; } = new List<Obstruction>();

        [Description("Per grid point: walls and beams crossed by its east edge, or null when there are none.")]
        public virtual List<Crossing>[] EastCrossings { get; set; } = new List<Crossing>[0];

        [Description("Per grid point: walls and beams crossed by its north edge, or null when there are none.")]
        public virtual List<Crossing>[] NorthCrossings { get; set; } = new List<Crossing>[0];

        /***************************************************/
    }

    [Description("A wall or beam reduced to its plan centreline at the routing height.")]
    public class Obstruction : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Description("Whether it is a wall or a beam.")]
        public virtual PenetrationKind Kind { get; set; }

        [Description("Id64 of the wall or beam.")]
        public virtual string ElementId { get; set; }

        [Description("Plan centreline at the routing height.")]
        public virtual Line Centreline { get; set; }

        /***************************************************/
    }

    [Description("A route segment crossing a wall or beam centreline.")]
    public class Crossing : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Description("Whether a wall or a beam is crossed.")]
        public virtual PenetrationKind Kind { get; set; }

        [Description("Id64 of the wall or beam crossed.")]
        public virtual string ElementId { get; set; }

        [Description("Where the segment crosses the centreline, at the routing height.")]
        public virtual Point Position { get; set; }

        /***************************************************/
    }
}
