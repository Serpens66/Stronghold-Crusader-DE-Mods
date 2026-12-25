using System;
using System.IO;

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            Runner.Register("ModSettings.CheckTableReplacement", _ => GameSteps.Do(TableChecks.CheckTableReplacement));
            Runner.Register("Input.VerifyKeyReleaseVeto", KeyRelease.VerifyKeyReleaseVeto);
            ModKeybindSteps.Register();
            EditorBrushSteps.Register();
            BuildPreviewSteps.Register();
            Runner.Register("Hud.FilterForeign", ForeignHudSteps.Check);
        }
    }
}
