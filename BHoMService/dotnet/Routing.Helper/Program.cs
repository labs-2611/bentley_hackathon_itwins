using System;

namespace BH.Routing.Helper
{
    public static class Program
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        // Placeholder until the routing engine is in place: the --file CLI mode and the --serve JSON-lines worker come later in Phase 2.
        // stdout is reserved for responses, so messages go to stderr.
        public static int Main(string[] args)
        {
            Console.Error.WriteLine("Routing.Helper: no modes yet. --file <request.json> and --serve arrive later in Phase 2.");
            return 2;
        }

        /***************************************************/
    }
}
