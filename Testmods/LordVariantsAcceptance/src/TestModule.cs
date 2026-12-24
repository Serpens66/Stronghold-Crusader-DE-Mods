using System;
using System.IO;

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            LordVariantSteps.Register();
            LordVariantPerfSteps.Register();
            LordVariantWorldSteps.Register();
            LordVariantTeamColourSteps.Register();
            if (scenario.Steps.Exists(step => step.Do == LordVariantSteps.VerifyStep ||
                    step.Do == LordVariantPerfSteps.MeasureStep))
                    LordVariantSteps.ConfigureStartup(directory);
        }
    }
}
