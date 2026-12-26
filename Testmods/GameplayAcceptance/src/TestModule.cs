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
            MissionReadinessSteps.Register();
            LocalAutosaveSteps.Register();
            LongMapSteps.Register();
            MarketSelectionSteps.Register();
            TowerWeaponSteps.Register();
            AreaQuarrySteps.Register();
            PitchDitchSteps.Register();
        }
    }
}
