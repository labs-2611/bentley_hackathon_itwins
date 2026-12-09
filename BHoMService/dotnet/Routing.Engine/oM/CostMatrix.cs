using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Base;
using BH.Routing.Contract;

namespace BH.oM.Routing
{
    [Description("Search cost between every pair of markers on the plain grid, used to choose the stop order.")]
    public class CostMatrix : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Description("The markers: the origin first, then the stops in request order, then the return (the origin again when the request has none).")]
        public virtual List<RoutingTerminal> Terminals { get; set; } = new List<RoutingTerminal>();

        [Description("Search cost in equivalent metres from Terminals[i] to Terminals[j], symmetric, with risers and elbows left out. \n" +
            "PositiveInfinity when the leg cannot be routed.")]
        public virtual double[][] Costs { get; set; } = new double[0][];

        [Description("Seconds spent on the searches.")]
        public virtual double SolveTime { get; set; }

        /***************************************************/
    }
}
