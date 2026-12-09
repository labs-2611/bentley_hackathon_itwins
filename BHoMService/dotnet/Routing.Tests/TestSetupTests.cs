using System;
using System.IO;
using System.Linq;
using NUnit.Framework;

namespace BH.Tests.Engine.Routing
{
    public class TestSetupTests
    {
        /***************************************************/
        /**** Test Methods                              ****/
        /***************************************************/

        [Test]
        public void LoadBHoMAssemblies_TestOutput_LoadsAnalyticalEngine()
        {
            // A* reaches node positions through Analytical_Engine by reflection, so it must be loaded up front.
            bool loaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Analytical_Engine");

            Assert.That(loaded, Is.True);
        }

        /***************************************************/

        [TestCase("test-data/arc-request.json")]
        [TestCase("contract/routing-request.example.json")]
        [TestCase("contract/routing-response.example.json")]
        public void File_ContractAndTestData_Exist(string relativePath)
        {
            Assert.That(File.Exists(TestData.File(relativePath)), Is.True, relativePath);
        }

        /***************************************************/
    }
}
