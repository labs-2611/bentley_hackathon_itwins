using System;
using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Analytical.Graph;
using BH.oM.Base;
using BH.Routing.Contract;
using MEPNode = BH.oM.MEP.System.Node;

namespace BH.oM.Routing
{
    [Description("A BHoM Graph built from a PenaltyModel for one search, with the lookups needed to read the result back. \n" +
        "Plain: one MEP Node per grid node. Turn-expanded: one MEP Node per grid node and arrival direction, so elbows can be costed.")]
    public class RoutingGraph : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Description("The BHoM Graph that BHoM's A* or Dijkstra searches.")]
        public virtual Graph Graph { get; set; }

        [Description("The penalties the Graph's weights come from.")]
        public virtual PenaltyModel Model { get; set; }

        [Description("Whether each grid node is split by arrival direction.")]
        public virtual bool TurnExpanded { get; set; }

        [Description("MEP Node per grid point (plain: index k) or per grid point and arrival direction \n" +
            "(turn-expanded: index 4k + d, d = 0 east, 1 west, 2 north, 3 south). Null where the point is not a node.")]
        public virtual MEPNode[] Nodes { get; set; } = new MEPNode[0];

        [Description("Cost breakdown of each Relation, keyed by (Source, Target). Its Total equals the Relation's length × Weight, \n" +
            "so a path's cost is recomputed from its Relations rather than taken from BHoM's ShortestPathResult.Cost.")]
        public virtual Dictionary<(Guid, Guid), CostBreakdown> Costs { get; set; } = new Dictionary<(Guid, Guid), CostBreakdown>();

        /***************************************************/
    }
}
