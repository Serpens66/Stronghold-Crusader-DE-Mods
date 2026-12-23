using System;
using System.IO;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("PathfindingAcceptance")]

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            AttackHereSteps.Register();
            if (scenario.Steps.Exists(AttackHereSteps.RequiresStopQueue))
                    AttackHereStopQueue.ConfigureStartup();
        }
    }
}
