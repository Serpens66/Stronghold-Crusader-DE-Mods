using System;
using System.IO;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("PathfindingAcceptance")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("RuntimeAiAcceptance")]

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            Runner.Register("Spectator.OverviewRows", OverviewChecks.OverviewRows);
            SpectatorSteps.Register();
            SpectatorPowerRegressionSteps.Register();
        }
    }
}
