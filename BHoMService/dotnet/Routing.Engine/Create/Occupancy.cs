using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;
using BH.oM.Routing;
using BH.Routing.Contract;

namespace BH.Engine.Routing
{
    public static partial class Create
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("An empty occupancy for the legs of one run on a grid. The origin's and return's Spaces are exempt from the rules, \n" +
            "and parallel runs are kept the section width plus the column clearance apart.")]
        [Input("grid", "The grid the legs are routed on.")]
        [Input("request", "The routing request: its origin, return, section and column clearance.")]
        [Output("occupancy", "The empty occupancy.")]
        public static Occupancy Occupancy(GridModel grid, RoutingRequest request)
        {
            HashSet<int> exempt = new HashSet<int>();
            foreach (RoutingTerminal terminal in new[] { request.Origin, request.Return }.Where(t => t != null))
            {
                int space = grid.Spaces.FindIndex(s => s.Id == terminal.SpaceId);
                if (space < 0)
                    space = grid.Spaces.SpaceIndex(new Point { X = terminal.Position[0], Y = terminal.Position[1], Z = grid.Z });
                if (space >= 0)
                    exempt.Add(space);
            }

            RoutingSection section = request.Section;
            double width = section == null ? 0 : (section.Shape == SectionShape.Round ? section.Diameter ?? 0 : section.Width ?? 0);

            return new Occupancy
            {
                ExemptSpaces = exempt,
                Reach = width + request.Grid.ColumnClearance
            };
        }

        /***************************************************/
    }
}
