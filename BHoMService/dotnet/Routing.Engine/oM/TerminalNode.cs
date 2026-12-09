using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Base;
using BH.oM.Geometry;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.oM.Routing
{
    [Description("A marker added to a RoutingGraph as a search's start or end: its node, and the spur used when it sits in a prohibited Space.")]
    public class TerminalNode : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Description("The marker's node, at its plan position on the routing plane. The riser down to the marker is added to the output, not to the graph.")]
        public virtual MEPNode Node { get; set; }

        [Description("Id64 of the prohibited Space the marker sits in, entered only by the spur. Null when the marker is in a routable Space.")]
        public virtual string OpenedSpaceId { get; set; }

        [Description("Spur points after the marker, from inside the prohibited Space to its boundary, at most one grid spacing apart. Empty without a spur.")]
        public virtual List<Point> Spur { get; set; } = new List<Point>();

        /***************************************************/
    }
}
