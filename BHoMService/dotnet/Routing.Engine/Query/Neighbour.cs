using System.ComponentModel;
using BH.oM.Base.Attributes;
using BH.oM.Routing;

namespace BH.Engine.Routing
{
    public static partial class Query
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        [Description("Index of a grid point's neighbour in one of the four grid directions.")]
        [Input("grid", "The routing grid.")]
        [Input("index", "Grid point index, i + j × CountX.")]
        [Input("direction", "0 east (+X), 1 west (-X), 2 north (+Y), 3 south (-Y).")]
        [Output("neighbour", "The neighbour's index, or -1 beyond the edge of the grid.")]
        public static int Neighbour(this GridModel grid, int index, int direction)
        {
            int i = index % grid.CountX + m_StepX[direction];
            int j = index / grid.CountX + m_StepY[direction];
            if (i < 0 || j < 0 || i >= grid.CountX || j >= grid.CountY)
                return -1;

            return i + j * grid.CountX;
        }

        /***************************************************/
        /**** Private Fields                            ****/
        /***************************************************/

        private static readonly int[] m_StepX = { 1, -1, 0, 0 };
        private static readonly int[] m_StepY = { 0, 0, 1, -1 };

        /***************************************************/
    }
}
