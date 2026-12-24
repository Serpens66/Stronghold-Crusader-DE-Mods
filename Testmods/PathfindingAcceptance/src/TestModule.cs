using System;
using System.IO;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("ImprovedHuntersAcceptance")]

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        private static bool largeScenario, splitScenario;
        public void Register(Scenario scenario, string directory)
        {
            Runner.Register("Variants.Defaults", _ => GameSteps.Do(VariantChecks.CheckVariantDefaults));
            Runner.Register("Variants.ConfigureOrders", _ => GameSteps.Do(VariantChecks.ConfigureOrders));
            PathfindingHoverSteps.Register();
            PathfindingHoverSteps.RegisterSpearmanProvenanceSteps();
            PathfindingHoverSteps.RegisterBaselineMovingTargetSteps();
            PathfindingIslandSteps.Register();
            GateAutomationSteps.Register();
            if (scenario.Steps.Exists(step => step.Do == PathfindingHoverSteps.ManualAssassinParkStep))
                    PathfindingHoverSteps.ConfigureManualAssassinStartup();
            if (scenario.Series == "MP-portal-resync")
                    PathfindingHoverSteps.RegisterPortalScenario(scenario.Role == "client");
                bool rulePilot = scenario.Series == "MP-rule-pilot" || scenario.Series == "MP-rule-obstacle" || scenario.Series == "MP-rule-anchor";
                if (scenario.Series == "MP-large-formation" || scenario.Series == "MP-split-formation" || rulePilot)
                {
                    Runner.Register("Formation.ExpectLarge", PathfindingHoverSteps.ExpectLarge);
                    Runner.Register("Formation.ArmRepair", PathfindingHoverSteps.ArmFormationRepair);
                    Runner.Register("Formation.CheckRepair", PathfindingHoverSteps.CheckFormationRepair);
                    Runner.Register("Formation.CheckReload", PathfindingHoverSteps.CheckFormationReload);
                    largeScenario = true;
                    splitScenario = scenario.Series == "MP-split-formation";
                }
            Runner.Register("Variants.Huts", VariantHuts.Run);
            FrameworkPlugin.MissionStarted += () => { if (largeScenario && !FrameworkPlugin.LastContext.IsSave && FrameworkPlugin.LastContext.Mode.IsRealMultiplayer) PathfindingHoverSteps.ArmLarge(splitScenario); };
            FrameworkPlugin.MissionEnded += () => { if (largeScenario) PathfindingHoverSteps.StopLarge(); PathfindingHoverSteps.ReleaseManualAssassinLord(); };
            InputSteps.CursorDescription = () => PathfindingHoverSteps.ReadCursorFeedback().ToString();
        }
    }
}
