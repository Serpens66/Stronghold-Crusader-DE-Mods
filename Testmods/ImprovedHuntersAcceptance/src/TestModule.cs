using System;
using System.IO;

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            HuntSteps.Register();
            HuntAiCastleSteps.Register();
            HuntMpSteps.Register();
        }
    }
}
