using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Base;
using BH.oM.Geometry;
using BH.Routing.Contract;

namespace BH.oM.Routing
{
    [Description("One leg routed from marker to marker: its polyline, cost and crossings, or why it failed.")]
    public class LegRoute : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Description("True when a path reached the end marker.")]
        public virtual bool Routed { get; set; }

        [Description("Why the leg failed. Null when it routed.")]
        public virtual string Message { get; set; }

        [Description("Polyline from marker to marker, with the vertical risers between each marker and the routing plane, and collinear points merged. Empty when the leg failed.")]
        public virtual List<Point> Path { get; set; } = new List<Point>();

        [Description("Grid point indices the leg passes through, in order. The marker links and spurs are not grid points, so they are left out.")]
        public virtual List<int> GridPoints { get; set; } = new List<int>();

        [Description("The leg's cost, recomputed from the path: Length includes the risers, and Elbow is the elbow penalty for every bend in Path, risers included.")]
        public virtual CostBreakdown Cost { get; set; }

        [Description("The search's own cost, summed over the Relations of the path. Its Elbow counts only turns on the grid, and Length leaves out the risers. Use it to compare against another search.")]
        public virtual CostBreakdown SearchCost { get; set; }

        [Description("Bends in Path, risers included. Each is an elbow fitting.")]
        public virtual int Elbows { get; set; }

        [Description("Times the leg crosses an earlier leg of the run, each charged the crossover penalty.")]
        public virtual int Crossovers { get; set; }

        [Description("Walls and beams the leg crosses, in path order.")]
        public virtual List<Crossing> Crossings { get; set; } = new List<Crossing>();

        [Description("Id64s of the prohibited Spaces entered by a stop spur on this leg.")]
        public virtual List<string> OpenedSpaceIds { get; set; } = new List<string>();

        [Description("Seconds to build the leg's graph and search it.")]
        public virtual double SolveTime { get; set; }

        /***************************************************/
    }
}
