using System.Collections.Generic;
using System.ComponentModel;
using BH.oM.Base;

namespace BH.oM.Routing
{
    [Description("Grid points and edges taken by the legs routed so far, so the next leg's graph can keep clear of them.")]
    public class Occupancy : IObject
    {
        /***************************************************/
        /**** Properties                                ****/
        /***************************************************/

        [Description("Indices of the grid points earlier legs pass through.")]
        public virtual HashSet<int> Points { get; set; } = new HashSet<int>();

        [Description("Grid edges earlier legs run along, as (lower index, higher index). Later legs may not run along them.")]
        public virtual HashSet<(int, int)> Edges { get; set; } = new HashSet<(int, int)>();

        [Description("Grid points closer to an occupied point than the section width plus clearance, and not occupied themselves.")]
        public virtual HashSet<int> Near { get; set; } = new HashSet<int>();

        [Description("Section width plus clearance, in metres: how close a parallel run may come before it is penalised.")]
        public virtual double Reach { get; set; }

        [Description("Indices of the Spaces where the rules do not apply: the origin's and the return's, which the first and last legs both have to reach.")]
        public virtual HashSet<int> ExemptSpaces { get; set; } = new HashSet<int>();

        /***************************************************/
    }
}
