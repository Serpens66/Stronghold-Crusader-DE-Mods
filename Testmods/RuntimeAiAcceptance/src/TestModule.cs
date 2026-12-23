using System;
using System.IO;

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            RuntimeAiSteps.Register();
            RuntimeAiUiSteps.Register();
        }
    }
}
