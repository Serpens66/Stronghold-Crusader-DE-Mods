using System;
using System.IO;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("MultiplayerAcceptance")]

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            Runner.Register("AiMarket.Finish", _ => GameSteps.Do(AiMarketProbe.Finish));
            Runner.Register("AiMarket.Start", _ => GameSteps.Do(AiMarketProbe.Start));
            TannerSteps.Register();
            WorkerProductionSteps.Register();
            if (scenario.Series == "SP-worker-production") WorkerProductionSteps.ArmFlourEffect();
        }
    }
}
