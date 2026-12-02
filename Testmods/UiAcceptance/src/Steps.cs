namespace UiAcceptance
{
    internal static class Steps
    {
        internal static void RegisterAll()
        {
            GameSteps.Register();
            SpectatorSteps.Register();
            SpectatorPowerRegressionSteps.Register();
            InputSteps.Register();
            ModKeybindSteps.Register();
            ProbeSteps.Register();
            LobbySteps.Register();
            PairedResyncSteps.Register();
            RuntimeAiSteps.Register();
            RuntimeAiUiSteps.Register();
            RelaySteps.Register();
            AttackHereSteps.Register();
            HuntSteps.Register();
            ArcherStartSteps.Register();
            HuntAiCastleSteps.Register();
            HuntMpSteps.Register();
            TannerSteps.Register();
            MissionReadinessSteps.Register();
            WorkerProductionSteps.Register();
            LocalAutosaveSteps.Register();
            TrailRoundTripSteps.Register();
            LongMapSteps.Register();
            GateAutomationSteps.Register();
            ObserveSteps.Register();
            SkinVisualSteps.Register();
            LordVariantSteps.Register();
            LordVariantPerfSteps.Register();
            LordVariantWorldSteps.Register();
            LordVariantTeamColourSteps.Register();
        }
    }
}
