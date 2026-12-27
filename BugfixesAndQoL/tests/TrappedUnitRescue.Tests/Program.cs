global using BugfixesAndQoL.TrappedUnitRescue;
using System;
using TrappedUnitRescueTest.Tests;
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "--fixes")
            {
                FixesHarassmentOrderFixture.VerifyLoadedGenerator(args[1]);
                return 0;
            }
            if(args.Length!=1)throw new ArgumentException("Pass the explicitly selected absolute APIShared plugin package directory.");
            BugfixesAndQoL.TrappedUnitRescue.Tests.MountedScannerGatedFixture.Run(args[0]);
            FixesHarassmentOrderFixture.Run();
            FixesCaptureTribeFixture.Run();
            Console.WriteLine("PASS: production native worker guard checks="+TrappedUnitRescueTest.WorkerGuardFixture.Run());
            RescueNativeIntegrityFixture.Run();
            CandidateOwnerGateFixture.Run();
            CandidateQueueFixture.Run();
            CivilianRemovalPolicyFixture.Run();
            CommandJourneyFixture.Run();
            CompactArchiveFixture.Run();
            DiscoveryFixture.Run();
            FixesManagedContractFixture.Run();
            GeneralObserverFixture.Run();
            IdleEscapeFixture.Run();
            LocalFieldFixture.Run();
            MutationFootprintsFixture.Run();
            NativeMutationFootprintsFixture.Run();
            NativeVegetationAccessFixture.Run();
            PendingRescueFixture.Run();
            ReplanCoordinatorFixture.Run();
            RescueGeometryPersistenceFixture.Run();
            RescueGeometryWitnessFixture.Run();
            RescueOrderFixture.Run();
            RescuePolicyFixture.Run();
            RescueReplanIntentFixture.Run();
            StartedStepFixture.Run();
            WorkerRecoveryServiceFixture.Run();
            WorkerResumeLedgerFixture.Run();
            WorkerResumeSupervisorFixture.Run();
            WorkerTravelFixture.Run();
            Console.WriteLine("PASS: actual BugfixesAndQoL rescue production sources; linked existing pure fixtures; no game hooks.");
            return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}

namespace BugfixesAndQoL
{
    internal static class BugfixesAndQoLPlugin
    {
        internal const string PluginGuid = "BugfixesAndQoL_Serp";
    }
}
