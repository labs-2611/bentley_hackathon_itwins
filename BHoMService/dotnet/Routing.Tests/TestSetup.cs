using System;
using System.IO;
using NUnit.Framework;

namespace BH.Tests.Engine.Routing
{
    [SetUpFixture]
    public class TestSetup
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        // BHoM's search finds node positions through RunExtensionMethod, which only sees loaded assemblies.
        // NUnit runs tests one at a time unless told otherwise; keep it so, as BHoM's search uses static fields.
        [OneTimeSetUp]
        public void LoadBHoMAssemblies()
        {
            BH.Engine.Base.Compute.LoadAllAssemblies(AppContext.BaseDirectory);
        }

        /***************************************************/
    }

    public static class TestData
    {
        /***************************************************/
        /**** Public Methods                            ****/
        /***************************************************/

        // Absolute path of a file under BHoMService, e.g. "test-data/arc-request.json".
        public static string File(string relativePath)
        {
            DirectoryInfo dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "contract")))
                dir = dir.Parent;

            Assert.That(dir, Is.Not.Null, "BHoMService folder (with contract/) not found above the test output folder.");
            return Path.Combine(dir.FullName, relativePath);
        }

        /***************************************************/

        public static string Read(string relativePath)
        {
            return System.IO.File.ReadAllText(File(relativePath));
        }

        /***************************************************/
    }
}
