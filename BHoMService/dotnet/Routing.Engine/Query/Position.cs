using System.ComponentModel;
using BH.oM.Base.Attributes;
using BH.oM.Geometry;
using BH.oM.Routing;

namespace BH.Engine.Routing
{
    public static partial class Query
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Position of a grid point, on the grid's routing plane.")]
        [Input("grid", "The routing grid.")]
        [Input("index", "Grid point index, i + j × CountX.")]
        [Output("position", "The point, in metres.")]
        public static Point Position(this GridModel grid, int index)
        {
            return new Point
            {
                X = grid.OriginX + (index % grid.CountX) * grid.Spacing,
                Y = grid.OriginY + (index / grid.CountX) * grid.Spacing,
                Z = grid.Z
            };
        }

        /***************************************************/
    }
}
