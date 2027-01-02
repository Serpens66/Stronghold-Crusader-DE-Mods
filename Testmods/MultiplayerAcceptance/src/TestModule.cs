using System;
using System.IO;
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("AttackHereAcceptance")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("PathfindingAcceptance")]

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            if (scenario.Steps.Exists(step => step.Do == "Paired.Effects"))
                EffectRepairProbe.Install(scenario.Role == "client");
            LobbySteps.Register();
            LobbySteps.RegisterExtendedDataRepeatChecks();
            LobbySteps.RegisterPacketRouteChecks();
            LobbySteps.RegisterStableAccessChecks();
            LobbySteps.RegisterStableAccessFaultChecks();
            LobbySteps.RegisterMountedKeepChecks();
            LobbySteps.RegisterStableAccessSaveChecks();
            LobbySteps.RegisterPendingRescueSaveChecks();
            LobbySteps.RegisterStableAccessPostConfirmationChecks();
            LobbySteps.RegisterCastlePlannerChecks();
            if (scenario.Series == "MP-player-costs") PurchaseProbe.Install(scenario.Role == "host");
            PairedResyncSteps.Register();
            PairedResyncSteps.RegisterRaid();
            PairedFastMovementSteps.Register();
            AutoSendDeliverySteps.Register();
            ObserveSteps.Register();
            AutoSendConfigurationSteps.Register();
            KnightRepairSteps.Register();
            if (scenario.Steps.Exists(step => step.Do == "KnightRepair.Arm"))
                KnightRepairSteps.Install();
            if (scenario.Steps.Exists(step => step.Do == "MoatRescue.ArmResync"))
                    SHCDESE.API.LowLevel.CrusaderLibrary.Instance.LibraryLoaded += LobbySteps.RegisterMoatResyncAtNativeStartup;
                if (scenario.Steps.Exists(step => step.Do.StartsWith("Paired.MarketRest4", StringComparison.Ordinal)))
                    PairedResyncSteps.ConfigureMarketRest4Startup();
                if (scenario.Steps.Exists(step => step.Do == "PooledWorkshop.Build"))
                    PairedPooledWorkshopSteps.Install();
                if (scenario.Steps.Exists(LobbySteps.WantsSiegeTentCandidates))
                    LobbySteps.PrepareSiegeTentCandidates();
            if (scenario.Steps.Exists(step => step.Do == "Paired.LargeRepair"))
                    LargeRepairProbe.Install(scenario.Role == "client", scenario.Series == "MP-resync-exit");
                if (scenario.Steps.Exists(step => step.Do == "Paired.ModDrift"))
                    ModDriftProbe.Install(scenario.Role == "client", scenario.Series == "MP-mixed-repair");
        }
    }
}
