using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using APIShared;
using APIShared.Automation;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.Units.AiMilitary;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace AiGroupAdmissionTest
{
    internal sealed partial class Fixture
    {
        internal const string EngageScenario = "ai-engage";
        internal const string EngageMeleeScenario = "ai-engage-melee";
        internal const string EngageBlockedScenario = "ai-engage-blocked";
        internal const string EngagePersistentScenario = "ai-engage-persistent";
        internal const string EngageFixedScenario = "ai-engage-fixed";
        internal const string EngageFixedSaveScenario = "ai-engage-fixed-save";
        internal const string RaidMigrationScenario = "ai-raid-migration";
        internal string EngageFixtureDirectory;
        internal bool EngageMeleeControl;
        internal bool EngageBlockedControl;
        internal bool EngagePersistentControl;
        internal bool EngageFixedControl;
        internal bool EngageFixedSaveControl;
        internal bool RaidMigrationControl;
        private int engageOwner, engagePhase;

        // Hash-bound diagnostics. The task layouts and the cache are read only.
        internal const string EngageImageHash = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int EngageAction = (int)AITribeObjectiveRole.Unknown19; // 3CDC0 supplies this action for SiegeShock.
        private const int UnitTasksCount = 0x2EB9668, UnitTasks = 0x2EB9670;
        private const int WallOwnerStride = 0x177BC, WallTargetOwner = 0x2EA70DC;
        private const int WallTasksCount = 0x2EA70E4, WallTasks = 0x2EA70EC;
        private const int BuildingTargetId = 0x622, BuildingTargetGlobal = 0x626;
        private const int MaxNativeTaskRows = 1000, TaskRowSize = 16, MaxLoggedRows = 12;
        private const int SampleInterval = 250, SampleCount = 20, MaxLogLines = 256;
        private IntPtr engageImage;
        private MissionContext engageMission;
        private long engageStrategicInvocation;
        private volatile bool engageActive;
        private IDisposable engageTargetObserver;
        private int engageDetailedLines, engageDispatches, engageAttackPosts, engageRouteReturns;
        private int engageTaskOwner, engageTaskTarget;
        private bool engageTracedPhase, engageSaturated;
        private volatile bool engagePhaseCurrent;
        private int engageLastSampleTick;
        private ushort engageFixtureGroupId;
        private uint engageFixtureGroupGlobal, engageFixtureAttempt;
#if ENGAGE_MELEE_OBSERVATION
        private int engageMeleeObservations, engageCorrelatedSearches, engageMatchedMeleeApproaches;
        private int engageProducerBuilding, engageProducerSender, engageProducerCommand, engageProducerTick;
        private uint engageProducerGlobal;
        private int engageWrapperBuilding, engageWrapperTick;
        private uint engageWrapperGlobal;
#endif
        private readonly List<int> engageMembers = new List<int>();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr GetModuleHandleW(string moduleName);

        internal void RegisterEngageObservers()
        {
            string image = Path.Combine(BepInEx.Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data",
                "Plugins", "x86_64", "CrusaderDE.dll");
            using (var input = File.OpenRead(image))
            using (var sha256 = SHA256.Create())
                Require(BitConverter.ToString(sha256.ComputeHash(input)).Replace("-", "") == EngageImageHash,
                    "Unsupported native image for Engage diagnostics.");
            engageImage = GetModuleHandleW("CrusaderDE.dll");
            Require(engageImage != IntPtr.Zero, "Engage native image is not loaded.");
            Require(AiStrategicOrderEvents.TryRegister(Plugin.Guid, EngageScenario, EngageBefore, EngageAfter, out string strategyError), strategyError);
            Require(AiGlobalTaskEvents.TryRegister(Plugin.Guid, EngageScenario, null, EngageTasksBuilt, out string taskError), taskError);
            Require(UnitMoveEvents.TryRegister(Plugin.Guid, EngageScenario, new EngageMoveObserver(this),
                out string routeError, enabled: () => engageActive), routeError);
            Require(SimulationTickEvents.TryRegister(Plugin.Guid, EngageScenario, EngageTick, out string tickError), tickError);
            engageTargetObserver = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(ObserveEngageTarget);
        }

        // The subscriptions/registrations stay rooted for the test process. Only observation is stopped.
        internal void StopEngageObservation()
        {
            engageActive = false;
            engageMission = null;
        }

        internal IEnumerable<AutomationStep> EngageSteps()
        {
#if !ENGAGE_MELEE_OBSERVATION
            if (EngageMeleeControl || EngageBlockedControl || RaidMigrationControl)
            {
                yield return new AutomationStep("engage-observer-required", TimeSpan.FromSeconds(10),
                    _ => throw new InvalidOperationException("This control requires EngageMeleeObservation and the matching SDK."));
                yield break;
            }
#else
            if (RaidMigrationControl)
            {
                yield return new AutomationStep("raid-migration", TimeSpan.FromSeconds(120), ObserveRaidMigration);
                yield break;
            }
#endif
            if (!EngageMeleeControl && !EngageBlockedControl)
            {
                yield return new AutomationStep("engage-wall-load", TimeSpan.FromSeconds(120), run => EngageLoad(run, "wall.sav", 4, 5));
                yield return new AutomationStep("engage-wall-observe", TimeSpan.FromSeconds(120), EngageObserve, true);
                yield return new AutomationStep("engage-menu", TimeSpan.FromSeconds(30), _ => ReturnToMainMenu());
            }
            yield return new AutomationStep("engage-building-load", TimeSpan.FromSeconds(120), run => EngageLoad(run, "building.sav", 4, 6));
#if ENGAGE_MELEE_OBSERVATION
            if (EngageFixedSaveControl)
            {
                yield return new AutomationStep("engage-save-before-reconsideration", TimeSpan.FromSeconds(30),
                    SaveEngageFailureWindow, true);
                yield return new AutomationStep("engage-reload-pending-target", TimeSpan.FromSeconds(90),
                    ReloadEngageFailureWindow);
            }
#endif
            yield return new AutomationStep("engage-building-observe", TimeSpan.FromSeconds(120), EngageObserve, true);
            yield return new AutomationStep("engage-verdict", TimeSpan.FromSeconds(10), Verdict, true);
        }

        private IEnumerable<AutomationWait> EngageLoad(AutomationRun run, string fileName, int attacker, int requiredPhase)
        {
            string save = Path.Combine(EngageFixtureDirectory, fileName);
            Require(File.Exists(save), "Missing staged Engage fixture " + save);
            if (EngageFixedControl)
                Require(BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("BugfixesAndQoL_Serp"),
                    "The fixed scenario requires the matching BugfixesAndQoL package.");
            engageOwner = attacker;
            engagePhase = requiredPhase;
            engageStrategicInvocation = 0;
            engageFixtureGroupId = 0;
            engageTaskOwner = engageTaskTarget = 0;
            engageDetailedLines = engageDispatches = engageAttackPosts = engageRouteReturns = 0;
            engageTracedPhase = engageSaturated = false;
            engagePhaseCurrent = false;
            engageLastSampleTick = -1;
#if ENGAGE_MELEE_OBSERVATION
            engageMeleeObservations = engageCorrelatedSearches = engageMatchedMeleeApproaches = 0;
            engageProducerBuilding = 0;
            engageWrapperBuilding = 0;
#endif
            foreach (var wait in run.LoadSave(save)) yield return wait;
            engageMission = run.CurrentMission;
            Require(engageMission.IsSave && !engageMission.IsEditor && !engageMission.Mode.IsRealMultiplayer,
                "The Engage fixture must be a single-player save.");
            yield return run.WaitForPlayState(engageMission);
            if (MainViewModel.Instance.Show_HUD_Briefing)
                MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            yield return AutomationWait.Until("Engage briefing closed", () => !MainViewModel.Instance.Show_HUD_Briefing);
            foreach (var wait in run.SetPause(engageMission, true)) yield return wait;
#if ENGAGE_MELEE_OBSERVATION
            Shared.NativePatchGuard.Recheck();
#endif
            run.InSimulation(engageMission, () =>
            {
                Require(TryReadEngageGroup(out var group, out int phase, out int victim, out uint attempt),
                    "No current, populated SiegeShock group for the configured AI attacker.");
                Require(phase == engagePhase, "The fixture loaded in siege phase " + phase + ", expected " + engagePhase + ".");
                engageFixtureGroupId = group.Id;
                engageFixtureGroupGlobal = group.Global;
                engageFixtureAttempt = attempt;
                if (EngageMeleeControl || EngageBlockedControl) PrepareEngageMeleeControl(group);
                engagePhaseCurrent = true;
                engageActive = true;
                engageTracedPhase = true;
                log("ENGAGE_FIXTURE owner=" + engageOwner + " victim=" + victim + " phase=" + phase +
                    " attempt=" + attempt + " group=" + group + " save=" + save);
                return true;
            });
#if ENGAGE_MELEE_OBSERVATION
            if (EngageBlockedControl)
            {
                if (EngageFixedSaveControl) Director.instance.SetEngineFrameRate(EngageSaveSpeed);
                foreach (var wait in run.SetPause(engageMission, false)) yield return wait;
                yield return AutomationWait.Until("blocked fixture path generation rebuilt", () => blockedWorldReady);
                foreach (var wait in run.SetPause(engageMission, true)) yield return wait;
                Require(blockedWorldFailure == null, blockedWorldFailure);
                if (EngageFixedSaveControl) yield break;
            }
#endif
            foreach (var wait in EnterMission(run)) yield return wait;
        }

        private IEnumerable<AutomationWait> EngageObserve(AutomationRun run)
        {
            foreach (var wait in run.SetPause(engageMission, false)) yield return wait;
            for (int sample = 0; sample < SampleCount; sample++)
            {
                yield return run.WaitForTicks(engageMission, SampleInterval);
                if (!engagePhaseCurrent) break;
#if ENGAGE_MELEE_OBSERVATION
                if (EngageBlockedControl && (blockedReplacementTick != 0 || persistentReuseTick != 0)) break;
#endif
            }
            foreach (var wait in run.SetPause(engageMission, true)) yield return wait;
            StopEngageObservation();
            log("ENGAGE_TRACE_SUMMARY phase=" + engagePhase + " dispatches=" + engageDispatches +
                " wrapperPost=" + engageAttackPosts + " nativeRouteReturns=" + engageRouteReturns +
                " captureLimitReached=" + engageSaturated);
            if (!engageTracedPhase || engageSaturated)
                Fail("Engage trace is incomplete for phase " + engagePhase + ".");
            if (engagePhase == 6 ? engageAttackPosts == 0 : engageDispatches == 0)
                Fail("The native strategic dispatch or building-command wrapper was not observed in phase " + engagePhase + ".");
#if ENGAGE_MELEE_OBSERVATION
            if (engagePhase == 6 && engageMeleeObservations == 0)
                Fail("No authoritative melee observation for the prepared phase 6 building order.");
            if (engagePhase == 6 && engageCorrelatedSearches == 0)
                Fail("No delayed phase 6 producer Chore matched the authoritative melee observation.");
            if (EngageMeleeControl && engageMatchedMeleeApproaches == 0)
                Fail("No matching native AttackPoint result in the melee positive control.");
            if (EngageFixedControl && (blockedFailureTick == 0 || blockedReplacementTick <= blockedFailureTick))
                Fail("Expected a successful native replacement while the original farm is still live and blocked.");
            if (EngageFixedSaveControl && (blockedReplacementTick != engageFirstReloadOrderTick ||
                blockedReplacementTick <= engageReloadTick || blockedReplacementTick - engageReloadTick > EngageReconsiderationTicks))
                Fail("Expected the first native building order within one review interval of reload to target the reachable replacement.");
            if (EngagePersistentControl && !EngageFixedControl && (blockedFailureTick == 0 || persistentReuseTick <= blockedFailureTick))
                Fail("Expected a failed melee search and a later native reuse of the still-live unreachable target.");
            if (EngageBlockedControl && !EngagePersistentControl && (blockedFailureTick == 0 || blockedReplacementTick <= blockedFailureTick))
                Fail("Expected the natural failed melee search followed by a different, successful native building order.");
#endif
        }

        private readonly struct EngageGroup
        {
            internal EngageGroup(ushort id, uint global, int buildingId, uint buildingGlobal)
            { Id = id; Global = global; BuildingId = buildingId; BuildingGlobal = buildingGlobal; }
            internal readonly ushort Id;
            internal readonly uint Global;
            internal readonly int BuildingId;
            internal readonly uint BuildingGlobal;
            public override string ToString() => Id + "/" + Global;
        }

        private unsafe bool TryReadEngageGroup(out EngageGroup group, out int phase, out int victim, out uint attempt)
        {
            group = default;
            phase = victim = 0;
            attempt = 0;
            var players = GamePlayerManagerAPI.Instance;
            var tribes = GameTribeManagerAPI.Instance;
            if (!players.IsAIPlayer(engageOwner) ||
                !players.TryGetPlayerResourcesById(engageOwner, out GamePlayerResources* resources) || resources == null ||
                !tribes.TryGetAITribeStorageRole(engageOwner, AITribeStorageRole16.SiegeShock, out ushort id, out uint global) ||
                !tribes.TryResolveAITribeStorageRole(engageOwner, AITribeStorageRole16.SiegeShock, out GameTribe* tribe) ||
                tribe == null || global == 0 || tribe->r_GlobalId != global || tribe->r_LeaderUnitId == 0) return false;
            if (resources->r_AISiegeState > int.MaxValue || resources->r_SiegeAttackTargetPlayerId > int.MaxValue)
                return false;
            phase = (int)resources->r_AISiegeState;
            victim = (int)resources->r_SiegeAttackTargetPlayerId;
            attempt = resources->r_AISiegeAttempts;
            if (engageFixtureGroupId != 0 && (id != engageFixtureGroupId ||
                global != engageFixtureGroupGlobal || attempt != engageFixtureAttempt)) return false;
            if (victim < 1 || victim > GamePlayerManagerAPI.MAX_PLAYERS || victim == engageOwner || !LordAlive(victim))
                return false;
            var row = (IntPtr)tribe;
            group = new EngageGroup(id, global, unchecked((ushort)Marshal.ReadInt16(row, BuildingTargetId)),
                unchecked((uint)Marshal.ReadInt32(row, BuildingTargetGlobal)));
            return true;
        }

        private void EngageTasksBuilt(AiGlobalTaskObservation args)
        {
            if (!engageActive || !args.OriginalCompleted) return;
            engageTaskOwner = args.OwnerPlayerId;
            engageTaskTarget = args.TargetPlayerId;
        }

        private void EngageBefore(AiStrategicOrderObservation args)
        {
            if (!engageActive || args.ActionCode != EngageAction || engageStrategicInvocation != 0 ||
                !TryReadEngageGroup(out var group, out int phase, out int victim, out uint attempt) ||
                args.TribeId != group.Id || (WallControls ? phase != 4 && phase != 5 : phase != engagePhase)) return;
            if (WallControls)
            {
                engagePhase = phase;
                ReadWallCandidates(phase);
            }
            engageStrategicInvocation = args.InvocationId;
            EmitEngage("DISPATCH_BEGIN invocation=" + args.InvocationId + " group=" + group + " phase=" + phase +
                " attempt=" + attempt + " taskBuilder=" + engageTaskOwner + "/" + engageTaskTarget +
                " unitRows=" + DescribeEngageRows(UnitTasksCount, UnitTasks) + " wallVictim=" +
                Marshal.ReadInt32(engageImage, WallTargetOwner + engageOwner * WallOwnerStride) +
                " victim=" + victim + " wallRows=" + DescribeEngageRows(WallTasksCount + engageOwner * WallOwnerStride,
                    WallTasks + engageOwner * WallOwnerStride));
            DescribeEngageMembers(group);
        }

        private void EngageAfter(AiStrategicOrderObservation args)
        {
            if (engageStrategicInvocation == 0 || args.InvocationId != engageStrategicInvocation) return;
            engageStrategicInvocation = 0;
            if (args.OriginalCompleted) engageDispatches++;
            EmitEngage("DISPATCH_END invocation=" + args.InvocationId + " completed=" + args.OriginalCompleted +
                " result=" + args.NativeResult);
        }

        private string DescribeEngageRows(int countOffset, int rowsOffset)
        {
            int count = Marshal.ReadInt32(engageImage, countOffset);
            if (count < 0 || count > MaxNativeTaskRows) return "invalid-count:" + count;
            var values = new List<string>();
            for (int index = 0; index < Math.Min(count, MaxLoggedRows); index++)
            {
                int offset = rowsOffset + index * TaskRowSize;
                values.Add(Marshal.ReadInt32(engageImage, offset) + "/" + Marshal.ReadInt32(engageImage, offset + 4) +
                    "/" + Marshal.ReadInt32(engageImage, offset + 8) + "/" + Marshal.ReadInt32(engageImage, offset + 12));
            }
            return count + ":[" + string.Join(",", values) + "]";
        }

        private void ObserveEngageTarget(TribeIssueOrderWithTargetEventArgs args)
        {
            if (!engageActive || args.AICommand != TribeAICommand.AttackBuilding ||
                !TryReadEngageGroup(out var group, out int phase, out int victim, out uint attempt) ||
                args.TribeId != group.Id || phase != engagePhase) return;
#if ENGAGE_MELEE_OBSERVATION
            if (EngageFixedControl && args.Phase == EventHookPhase.Pre && SimulationTickEvents.TryGetCurrentTick(out int tick))
            {
                if (EngageFixedSaveControl && engageReloadTick != 0 && engageFirstReloadOrderTick == 0)
                {
                    engageFirstReloadOrderTick = tick;
                    EmitEngage("PENDING_FIRST_ORDER afterReloadTicks=" + (tick - engageReloadTick) +
                        " target=" + args.TargetValue1 + "/" + unchecked((uint)args.TargetValue2));
                }
                engageWrapperBuilding = args.TargetValue1;
                engageWrapperGlobal = unchecked((uint)args.TargetValue2);
                engageWrapperTick = tick;
                CheckPersistentGateAccess();
            }
#endif
            if (args.Phase == EventHookPhase.Post) engageAttackPosts++;
            EmitEngage("BUILDING_WRAPPER phase=" + args.Phase + " group=" + group + " siegePhase=" + phase +
                " attempt=" + attempt + " victim=" + victim + " target=" + args.TargetValue1 + "/" +
                unchecked((uint)args.TargetValue2) + " reportedResult=" + args.ReturnValue +
                " cached=" + group.BuildingId + "/" + group.BuildingGlobal);
        }

#if ENGAGE_MELEE_OBSERVATION
        private int raidNegative, raidPositive;

        private IEnumerable<AutomationWait> ObserveRaidMigration(AutomationRun run)
        {
            Require(BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("BugfixesAndQoL_Serp"),
                "The raid migration test requires the matching BugfixesAndQoL package.");
            string path = Path.Combine(EngageFixtureDirectory, "raid.sav");
            foreach (var wait in run.LoadSave(path)) yield return wait;
            engageMission = run.CurrentMission;
            engageActive = true;
            foreach (var wait in EnterMission(run)) yield return wait;
            foreach (var wait in run.SetPause(engageMission, false)) yield return wait;
            for (int interval = 0; interval < 20; interval++)
            {
                yield return run.WaitForTicks(engageMission, SampleInterval);
                if (raidNegative > 0 && raidPositive > 0) break;
            }
            foreach (var wait in run.SetPause(engageMission, true)) yield return wait;
            StopEngageObservation();
            log("RAID_MIGRATION negative=" + raidNegative + " positive=" + raidPositive);
            Require(raidNegative > 0 && raidPositive > 0, "Expected both failed and successful raid approaches.");
        }

        internal void RecordEngageChore(int tribe, int building, uint global, int sender, int command, int tick)
        {
            engageProducerBuilding = building;
            engageProducerGlobal = global;
            engageProducerSender = sender;
            engageProducerCommand = command;
            engageProducerTick = tick;
            EmitEngage("BUILDING_PRODUCER rva=0x30E90 tribe=" + tribe + " target=" + building + "/" + global +
                " choreSender=" + sender + " choreId=" + command + " scheduledTick=" + tick);
        }

        internal unsafe void RecordEngageProducerInputs(int tribe, int leader, int aicIndex)
        {
            const int ScoringMode = 0x3665FBC, PrioritySelector = 0x856A6D2;
            if (!TryReadEngageGroup(out var group, out int phase, out int victim, out _) || phase != 6 ||
                tribe != group.Id ||
                !UnitAccess.TryGetById(leader, out GameUnit* unit, out _) ||
                !GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(victim, out GamePlayerResources* resources) ||
                resources == null || resources->r_TrackedBuildingCount > 100) return;
            var ids = new List<int>();
            for (int index = 0; index < resources->r_TrackedBuildingCount; index++) ids.Add(resources->r_BuildingIds[index]);
            if (EngagePersistentControl) CheckPersistentGateAccess();
            EmitEngage("BUILDING_INPUT leader=" + leader + "/" + unit->r_GlobalId + " at=" +
                unit->r_CurrentTilePositionX + "," + unit->r_CurrentTilePositionY + " aicIndex=" + aicIndex +
                " scoringMode=" + Marshal.ReadInt32(engageImage, ScoringMode) + " priority=" +
                (Marshal.ReadByte(engageImage, PrioritySelector) & 7) + " victim=" + victim +
                " previousCache=" + group.BuildingId + "/" + group.BuildingGlobal +
                (EngageBlockedControl ? " originalFarm=" + DescribeBlockedFarm() : "") +
                " candidateIds=" + string.Join(",", ids));
        }

        internal bool TryReadEngageBuilding(int tribeId, out int id, out uint global)
        {
            id = 0;
            global = 0;
            if (!engageActive || !TryReadEngageGroup(out var group, out int phase, out _, out _) ||
                tribeId != group.Id || phase != 6 || phase != engagePhase) return false;
            id = group.BuildingId;
            global = group.BuildingGlobal;
            return true;
        }

        internal bool WantsEngageMeleeObservation(int tribeId) =>
            engageActive && (RaidMigrationControl ? IsRaidMigrationGroup(tribeId, out _) :
                TryReadEngageGroup(out var group, out int phase, out _, out _) && tribeId == group.Id && phase == engagePhase);

        private static bool IsRaidMigrationGroup(int tribeId, out uint global)
        {
            return GameTribeManagerAPI.Instance.TryGetAITribeStorageRole(2, AITribeStorageRole16.HarassmentCombat0,
                out ushort id, out global) && id == tribeId && global != 0;
        }

        internal void ObserveEngageMelee(MeleeAttackPointObservation result)
        {
            if (!engageActive || result.SessionId != engageMission?.SessionId) return;
            if (RaidMigrationControl)
            {
                if (!IsRaidMigrationGroup(result.TribeId, out uint global) || global != result.TribeGlobalId) return;
                if (result.Result == MeleeAttackPointResult.NoAttackPoint) raidNegative++;
                if (result.Result == MeleeAttackPointResult.AttackPoint) raidPositive++;
                EmitEngage("RAID_OUTCOME invocation=" + result.InvocationId + " building=" + result.BuildingId + "/" +
                    result.BuildingGlobalId + " result=" + result.Result);
                return;
            }
            if (!TryReadEngageGroup(out var group, out int phase, out int victim, out uint attempt) ||
                phase != engagePhase || result.TribeId != group.Id || result.TribeGlobalId != group.Global) return;
            engageMeleeObservations++;
            bool confirmedProducer = result.BuildingId == engageProducerBuilding &&
                result.BuildingGlobalId == engageProducerGlobal && result.ChoreSender == engageProducerSender &&
                result.ChoreCommandId == engageProducerCommand && result.ChoreScheduledTick == engageProducerTick;
            bool fixedWrapper = EngageFixedControl && result.BuildingId == engageWrapperBuilding &&
                result.BuildingGlobalId == engageWrapperGlobal && result.ChoreSender.HasValue &&
                result.ChoreCommandId.HasValue && result.ChoreScheduledTick == engageWrapperTick;
            if (confirmedProducer || fixedWrapper) engageCorrelatedSearches++;
            if (confirmedProducer && result.Result == MeleeAttackPointResult.AttackPoint &&
                (!EngageMeleeControl || result.BuildingId == BlockedTarget && result.BuildingGlobalId == BlockedTargetGlobal))
                engageMatchedMeleeApproaches++;
            if (EngageBlockedControl && (confirmedProducer || fixedWrapper))
                RecordBlockedOutcome(result, group);
            EmitEngage("MELEE_OUTCOME invocation=" + result.InvocationId + " group=" + group + " phase=" + phase +
                " victim=" + victim + " attempt=" + attempt + " building=" + result.BuildingId + "/" +
                result.BuildingGlobalId + " result=" + result.Result + " choreSender=" + result.ChoreSender +
                " choreId=" + result.ChoreCommandId + " scheduledTick=" + result.ChoreScheduledTick +
                " matchedProducer=" + confirmedProducer + " fixedWrapper=" + fixedWrapper);
        }
#endif

        private unsafe bool ReadEngageSample()
        {
            if (!TryReadEngageGroup(out var group, out int phase, out int victim, out uint attempt) || phase != engagePhase)
                return false;
            engageTracedPhase = true;
            string building = "none";
            if (group.BuildingId != 0 && BuildingAccess.TryGetById(GameBuildingManagerAPI.Instance, group.BuildingId,
                out GameBuilding* target, out _) && target->r_GlobalId == group.BuildingGlobal)
                building = group.BuildingId + "/" + group.BuildingGlobal + " buildingState=" + target->r_AliveState +
                    " health=" + target->r_CurrentHealth + " fire=" + target->r_OnFireTicks;
            EmitEngage("SAMPLE group=" + group + " phase=" + phase + " victim=" + victim +
                " attempt=" + attempt + " cachedBuilding=" + building);
            DescribeEngageMembers(group);
            return true;
        }

        private void EngageTick(int tick)
        {
            if (WallControls && engageActive) SeedWallEnemy(tick);
#if ENGAGE_MELEE_OBSERVATION
            if (engageActive && EngageBlockedControl && !blockedWorldReady && tick >= BlockedPreparationTick)
                PrepareBlockedAtTick(tick);
            if (engageActive && EngageBlockedControl && blockedFailureTick != 0 && blockedReplacementTick == 0)
                TraceBlockedCache();
#endif
            if (!engageActive || !engagePhaseCurrent ||
                (engageLastSampleTick >= 0 && tick - engageLastSampleTick < SampleInterval)) return;
            engageLastSampleTick = tick;
            engagePhaseCurrent = ReadEngageSample();
        }

        private unsafe void DescribeEngageMembers(EngageGroup group)
        {
            engageMembers.Clear();
            if (!GameTribeManagerAPI.Instance.GetUnits(group.Id, engageMembers)) return;
            int limit = Math.Min(engageMembers.Count, MaxLoggedRows);
            var members = new List<string>(limit);
            for (int index = 0; index < limit; index++)
            {
                int unitId = engageMembers[index];
                if (!UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || unit->r_TribeId != group.Id) continue;
                members.Add(unitId + "/" + unit->r_GlobalId + " type=" + unit->r_UnitChimp +
                    " alive=" + unit->r_AliveState + " state=" + unit->r_AIState + " objective=" + unit->r_AIObjectiveRole2 +
                    " at=" + unit->r_CurrentTilePositionX + "," + unit->r_CurrentTilePositionY +
                    " destination=" + unit->r_TargetTilePositionX + "," + unit->r_TargetTilePositionY +
                    " attackTile=" + unit->r_AI_ContextTargetBuildingTileId);
            }
            EmitEngage("MEMBERS count=" + engageMembers.Count + " entries=[" + string.Join("; ", members) + "]");
        }

        // The copied save's natural group is all Grenadiers. Change its membership in this
        // opt-in fixture while paused so the original phase-6 controller issues a melee order.
        private unsafe void PrepareEngageMeleeControl(EngageGroup group)
        {
            var tribes = GameTribeManagerAPI.Instance;
            Require(tribes.TryGetTribeById(group.Id, out GameTribe* tribe) && tribe != null,
                "Melee control needs the original group.");
            Require(UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _) &&
                UnitAccess.IsReallyAlive(leader), "Melee control leader is unavailable.");
            var original = new List<int>();
            Require(tribes.GetUnits(group.Id, original) && original.Count > 0, "Melee control group is empty.");
            Require(group.BuildingId == 0, "Melee control must precede Vanilla's first building choice.");
            int oldX = leader->r_CurrentTilePositionX, oldY = leader->r_CurrentTilePositionY;
            var tiles = GameTileManagerAPI.Instance;
            var components = tiles.GetPathConnectionLayer();
            int source = tiles.GetTileId(oldX, oldY);
            Require(source > 0 && source < components.Length && components[source] > 0,
                "The original leader has no current approach component.");
            ushort component = components[source];
            var candidates = new List<(int Distance, int UnitId, int FormerGroup, uint Global)>();
            var unitRows = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            for (int spanIndex = 0; spanIndex < unitRows.Length; spanIndex++)
            {
                ref GameUnit unit = ref unitRows[spanIndex];
                if (unit.r_ControllableForPlayerId != engageOwner || unit.r_UnitChimp != eChimps.CHIMP_TYPE_ARAB_SWORDSMAN ||
                    unit.r_AliveState != AliveState.IsAlive || unit.r_GlobalId == 0 || unit.r_IsKilledByProjectile != 0) continue;
                int x = unit.r_CurrentTilePositionX, y = unit.r_CurrentTilePositionY;
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int tile = tiles.GetTileId(x, y);
                if (tile <= 0 || tile >= components.Length || components[tile] != component) continue;
                candidates.Add((Math.Max(Math.Abs(x - oldX), Math.Abs(y - oldY)), spanIndex + 1,
                    unit.r_TribeId, unit.r_GlobalId));
            }
            Require(candidates.Count >= 3, "The original approach component contains too few living AI swordsmen.");
            candidates.Sort((a, b) => a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance) : a.UnitId.CompareTo(b.UnitId));
            var newMembers = new List<int>();
            for (int index = 0; index < 3; index++)
            {
                var selected = candidates[index];
                int unitId = selected.UnitId;
                Require(UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) && unit->r_GlobalId == selected.Global &&
                    unit->r_TribeId == selected.FormerGroup, "Melee fixture member changed before assignment.");
                if (selected.FormerGroup != 0)
                    Require(tribes.UnassignUnit(selected.FormerGroup, unitId), "Melee fixture member could not leave its former group.");
                Require(tribes.AssignUnit(group.Id, unitId) && unit->r_TribeId == group.Id,
                    "Melee fixture assignment did not reach its original SiegeShock group.");
                newMembers.Add(unitId);
            }
            foreach (int unitId in original)
                Require(tribes.UnassignUnit(group.Id, unitId), "Could not remove the original test member " + unitId);
            var current = new List<int>();
            Require(tribes.GetUnits(group.Id, current) && current.Count == newMembers.Count &&
                current.TrueForAll(newMembers.Contains), "Unexpected composition in the melee control group.");
            EmitEngage("MELEE_CONTROL group=" + group + " newUnits=" + string.Join(",", newMembers) +
                " oldCount=" + original.Count + " component=" + component);
        }

        private void EmitEngage(string record)
        {
            if (engageDetailedLines < MaxLogLines)
            {
                engageDetailedLines++;
                log("ENGAGE_TRACE tick=" + Tick() + " " + record);
            }
            else engageSaturated = true;
        }

        private sealed class EngageMoveObserver : IUnitMoveObserver
        {
            private readonly Fixture fixture;
            internal EngageMoveObserver(Fixture fixture) { this.fixture = fixture; }

            public unsafe IUnitMoveInvocation TryBegin(UnitMoveContext context)
            {
                if (!fixture.engageActive || context.SessionId != fixture.engageMission?.SessionId ||
                    !UnitAccess.TryGetById(context.UnitId, out GameUnit* unit, out _) ||
                    unit->r_ControllableForPlayerId != fixture.engageOwner ||
                    !fixture.TryReadEngageGroup(out var group, out int phase, out _, out _) ||
                    phase != fixture.engagePhase || unit->r_TribeId != group.Id) return null;
                return new EngageMove(fixture, unit->r_GlobalId, fixture.engageStrategicInvocation);
            }
        }

        private sealed class EngageMove : IUnitMoveInvocation
        {
            private readonly Fixture fixture;
            private readonly uint global;
            private readonly long strategicInvocation;
            internal EngageMove(Fixture fixture, uint global, long strategicInvocation)
            { this.fixture = fixture; this.global = global; this.strategicInvocation = strategicInvocation; }

            public void Complete(UnitMoveCompletion completion)
            {
                if (completion.NativeReturned && completion.IsCurrentWorld) fixture.engageRouteReturns++;
                fixture.RecordWallControlMove(completion, strategicInvocation);
                fixture.EmitEngage("MOVE unit=" + completion.Context.UnitId + "/" + global + " invocation=" +
                    completion.Context.InvocationId + " strategicInvocation=" + strategicInvocation + " destination=" +
                    completion.Context.X + "," + completion.Context.Y + " nativeReturned=" + completion.NativeReturned +
                    " nativeResult=" + completion.NativeResult + " worldCurrent=" + completion.IsCurrentWorld);
            }
        }
    }
}
