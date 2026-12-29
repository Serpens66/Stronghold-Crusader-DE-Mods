using System;
using System.IO;

namespace InGameTestFramework
{
    public sealed class TestModule : ITestModule
    {
        public void Register(Scenario scenario, string directory)
        {
            Runner.Register("Events.Calendar", CalendarChecks.ObserveCalendar);
            Runner.Register("Workload.Minute", CalendarChecks.WorkloadMinute);
            AssassinClimbMpSteps.Register();
            ArcherStartSteps.Register();
            HorseLinkSteps.Register();
            SiegeAmmoMpSteps.Register();
            if (scenario.Steps.Exists(step => step.Do == "SiegeAmmo.Arm"))
                SHCDESE.API.LowLevel.CrusaderLibrary.Instance.LibraryLoaded += _ => SiegeAmmoMpSteps.EnableEffects();
            MissionReadinessSteps.Register();
            LocalAutosaveSteps.Register();
            LongMapSteps.Register();
            MarketSelectionSteps.Register();
            TowerWeaponSteps.Register();
            Runner.Register("WallDemolition.Shift", WallDemolitionSteps.Shift);
            AreaQuarrySteps.Register();
            PitchDitchSteps.Register();
        }
    }
}
