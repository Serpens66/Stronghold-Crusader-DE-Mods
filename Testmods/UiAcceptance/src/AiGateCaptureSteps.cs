using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Pathfinding;
using APIShared.Multiplayer;
using APIShared.Simulation;
using CrusaderDE;
using R3;
using RedBird.Core.Memory;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        internal static IEnumerable<Wait> ConfigureAiGateCapture(Step step)
        {
            yield return new Until("host lobby with two humans", () => LobbyReady() &&
                Lobby.currentLobby.isHost && HumanMembers() == 2);
            var room = Lobby.currentLobby;
            Runner.Require(room.CountAIPlayers() == 0, "AI gate fixture needs an empty AI roster");
            const int stockSaladin = (int)AILords.SK_SALADIN - 1;
            Lobby.SkirmishAIAddClick(stockSaladin.ToString(CultureInfo.InvariantCulture));
            yield return new Until("stock Saladin joined", () => room.CountAIPlayers() == 1);
            Runner.Require(Lobby.AIVs[2]?.lordType == stockSaladin, "Saladin must occupy the third player slot");
            Lobby.AIVs[2].rotation = -101;
            AutoSendDeliverySteps.AllyHumansAgainstAi();

            Lobby.ButtonClicked("Setup");
            yield return new Delay(250);
            var draft = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPTEMPsetupData", BindingFlags.Instance);
            Runner.Require(draft != null && MainViewModel.Instance.Show_MPPeacetime, "the test needs advanced lobby options");
            if (draft.advopt_pre_build != 0) Lobby.ButtonClicked("Settings_PreBuild");
            FRONT_Multiplayer_Setup.Instance.RefMP_Settings_Peacetime_Slider.Value = 0;
            draft.advanced_skirmish_options = 1;
            draft.autosave = 0;
            Lobby.ButtonClicked("ApplySettings");
            var committed = (EngineInterface.MultiplayerSetupData)GameSteps.Read(typeof(FRONT_Multiplayer), Lobby,
                "MPsetupData", BindingFlags.Instance);
            Runner.Require(committed?.advopt_pre_build == 0 && committed.peacetime == 0 && committed.autosave == 0,
                "the lobby did not retain the fixture start settings");
        }
    }

    internal static partial class PathfindingHoverSteps
    {
        private static AiGateCaptureTrial aiGateCapture;

        internal static void RegisterAiGateCapture()
        {
            Runner.Register("AiGateCapture.Configure", LobbySteps.ConfigureAiGateCapture);
            Runner.Register("AiGateCapture.Arm", ArmAiGateCapture);
            Runner.Register("AiGateCapture.Expect", ExpectAiGateCapture);
        }

        private static IEnumerable<Wait> ArmAiGateCapture(Step step)
        {
            Runner.Require(aiGateCapture == null && UiAcceptancePlugin.Missions.Current == null,
                "arm the AI gate fixture before the match");
            var trial = new AiGateCaptureTrial(step.Int(0, 240), step.Int(1, 3), step.Int(2, 1),
                step.Int(3, 0));
            trial.Arm();
            aiGateCapture = trial;
            yield break;
        }

        private static IEnumerable<Wait> ExpectAiGateCapture(Step step)
        {
            var trial = aiGateCapture ?? throw new StepFailure("AI gate fixture must be armed");
            try
            {
                yield return new Until("AI capture, Fixes follow-up and ground passage", () =>
                {
                    string error = Volatile.Read(ref trial.Error);
                    Runner.Require(error == null, error);
                    return Volatile.Read(ref trial.Finished) != 0;
                });
            }
            finally { trial.Dispose(); }
        }

        private sealed unsafe class AiGateCaptureTrial : IDisposable
        {
            private const AITribeStorageRole16 SiegeRole = AITribeStorageRole16.SiegeAssassins;
            private readonly ReqGate arena = new ReqGate();
            private const int DriftTick = 420;
            // FBCB9319 B7401 reads this building-pass counter. B7453..B74A0
            // compares its remainder against the gate's DWORD at +0x104 plus five.
            private const int GatePassTickRva = 0x3A0FA28;
            private const string CadenceImage = "fbcb93195fc7efca9bdac5204852efdd76f9818f59a6711750d77c9cef2831e2";
            private int* gatePassTick;
            private readonly int baseTick, ai, defender, guardRelease;
            private readonly bool repairWindow;
            private ResyncState<long> drift;
            private int repairStarts, repairCompletions, repairTick, postAtRepair;
            private bool captureAwaitingPost;
            private IDisposable captures, moves, attacks;
            private int captureUnit, priorLeader, guard, passageUnit, siegeTribe, nextGate;
            private int captureTick = -1, postTick = -1, followUpCount, leaderBefore, leaderAfter;
            private uint captureGlobal, passageGlobal, followUpEnemyGlobal, targetGlobal;
            private int followUpEnemy, moveAttempts;
            private (int X, int Y) targetTile, followUp;
            private bool onGate;
            private string followUpFailure;
            private IDisposable holdGateOpen;
            internal int Finished;
            internal string Error;

            internal AiGateCaptureTrial(int tick, int attacker, int owner, int repairReleaseTick)
            {
                baseTick = tick;
                ai = attacker;
                defender = owner;
                repairWindow = repairReleaseTick != 0;
                guardRelease = repairWindow ? repairReleaseTick : tick + 61;
                Runner.Require(!repairWindow || baseTick + 40 < DriftTick && guardRelease > DriftTick + 60,
                    "the gate and checkpoint probe must be prepared before the repair window");
            }

            internal void Arm()
            {
                Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, "ai-gate-capture", Tick,
                    out string reason, 900), reason);
                string nativeDll = Path.Combine(BepInEx.Paths.GameRootPath, "Stronghold Crusader Definitive Edition_Data",
                    "Plugins", "x86_64", "CrusaderDE.dll");
                Runner.Require(string.Equals(Shared.DebugLogHelper.GetFileSha256(nativeDll), CadenceImage, StringComparison.OrdinalIgnoreCase),
                    "the exact gate cadence requires the audited native image");
                void BindCounter(CrusaderLibraryLoadContext context)
                {
                    if (context.ModuleHandle != IntPtr.Zero && context.Memory.Length > GatePassTickRva + sizeof(int))
                        gatePassTick = (int*)(context.ModuleHandle + GatePassTickRva);
                }
                CrusaderLibrary.Instance.LibraryLoaded += BindCounter;
                CrusaderLibrary.Instance.LibraryLoaded -= BindCounter;
                Runner.Require(gatePassTick != null, "the native gate-pass counter must already be loaded");
                if (repairWindow)
                {
                    drift = ResyncState.Counter(19);
                    Runner.Require(MultiplayerResync.TryRegister(UiAcceptancePlugin.Guid, "ai-gate-window-drift", 1,
                        drift, out _, out reason), reason);
                    Runner.Require(MultiplayerResync.TryRegisterRebuild(UiAcceptancePlugin.Guid, "ai-gate-window-observe",
                        BeginRepair, () => repairCompletions++, out reason), reason);
                }
                captures = BuildingR3EventHooks.OnBuildingCapture.Observable.Subscribe(e =>
                {
                    if (e.BuildingId != arena.Fixture.Gate || e.CapturingPlayerId != ai) return;
                    if (e.CapturingUnitId != captureUnit)
                    {
                        Volatile.Write(ref Error, $"capture event names unit {e.CapturingUnitId}, expected {captureUnit}");
                        return;
                    }
                    int tick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                    if (e.Phase == EventHookPhase.Pre && captureTick < 0)
                    {
                        captureTick = tick;
                        try { BindSiegeTribe(); }
                        catch (Exception error) { Volatile.Write(ref Error, error.Message); }
                    }
                    if (e.Phase == EventHookPhase.Post && postTick < 0)
                    {
                        postTick = tick;
                        leaderAfter = GameTribeManagerAPI.Instance.GetLeaderUnitId(siegeTribe);
                        GameTribeManagerAPI.Instance.TryGetAITribeStorageRole(ai, SiegeRole, out ushort stored, out uint storedGlobal);
                        AcceptLog.Info($"AI_GATE_POST_ROLE tribe={siegeTribe} stored={stored}/{storedGlobal} " +
                            $"actorTribe={RegressionTribe(captureUnit)} priorTribe={RegressionTribe(priorLeader)}");
                        Observe(tick, "ai-gate-capture", $"gate={arena.Fixture.Gate}/{arena.Fixture.GateGlobal} owner={defender} " +
                            $"capturer={ReqGateCapturer(arena)} pre={captureTick} post={postTick} tribe={siegeTribe} " +
                            $"leaderBefore={leaderBefore} leaderAfter={leaderAfter}");
                    }
                });
                holdGateOpen = KeepReqGateOpen(arena);
                moves = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(e =>
                {
                    if (siegeTribe == 0 || e.TribeId != siegeTribe || e.Phase != EventHookPhase.Post || !InCaptureWindow()) return;
                    moveAttempts++;
                    if (e.ReturnValue == 0) return;
                    followUp = (e.TileX, e.TileY);
                    followUpCount++;
                });
                attacks = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(e =>
                {
                    if (siegeTribe == 0 || e.TribeId != siegeTribe || e.Phase != EventHookPhase.Post ||
                        e.AICommand != TribeAICommand.AttackUnit || e.ReturnValue == 0 || !InCaptureWindow()) return;
                    followUpEnemy = e.TargetValue1;
                    followUpEnemyGlobal = unchecked((uint)e.TargetValue2);
                    followUpCount++;
                });
            }

            private void BeginRepair()
            {
                repairStarts++;
                repairTick = GameTimeManagerAPI.Instance.GetElapsedMapTicks();
                postAtRepair = postTick;
                captureAwaitingPost = captureTick >= 0 && postTick < 0 && ReqGateCapturer(arena) == ai;
                Observe(repairTick, "ai-gate-repair-start", $"pre={captureTick} post={postAtRepair} pending={captureAwaitingPost}");
            }

            private bool InCaptureWindow() => captureTick >= 0 &&
                GameTimeManagerAPI.Instance.GetElapsedMapTicks() - captureTick <= 10;

            private void Tick(int tick)
            {
                if (Volatile.Read(ref Error) != null || Volatile.Read(ref Finished) != 0 ||
                    UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer != true || tick < baseTick) return;
                int captureAge = tick - guardRelease + 61;
                try
                {
                    if (tick == baseTick) BuildGates();
                    if (tick == baseTick + 15) BuildLadderBarrierGateEnclosure(arena.Fixture, defender);
                    if (tick == baseTick + 40)
                        Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                    if (repairWindow && tick == DriftTick && Runner.Active.Role == "client") drift.Value = 23;
                    switch (captureAge)
                    {
                        case 48:
                            ReadReqGateGeometry(arena);
                            Runner.Require(RegressionRegion(arena.Outside) > 0 && RegressionRegion(arena.Inside) > 0 &&
                                RegressionRegion(arena.Outside) != RegressionRegion(arena.Inside),
                                "the gate enclosure must divide two valid ground components");
                            guard = SpawnRegressionActor(defender, GateAutomationSteps.FreeRoofTile(arena.Fixture.Gate),
                                eChimps.CHIMP_TYPE_MACEMAN, onBuilding: arena.Fixture.Gate);
                            priorLeader = SpawnRegressionActor(ai, arena.P(-(arena.EntryDepth + 4), 1),
                                eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                            break;
                        case 52:
                            ReqTribe(defender, new[] { guard }, hold: true);
                            break;
                        case 56:
                            captureUnit = SpawnRegressionActor(ai, GateAutomationSteps.FreeRoofTile(arena.Fixture.Gate),
                                eChimps.CHIMP_TYPE_ARAB_ASSASIN, onBuilding: arena.Fixture.Gate);
                            captureGlobal = ReadRegressionActorIdentity(captureUnit);
                            break;
                        case 60: VerifyCaptureCandidates(); break;
                        case 61:
                            AlignCapturePass(tick);
                            if (APIShared.UnitAccess.TryGetById(guard, out _, out _))
                                GameUnitManagerAPI.Instance.KillUnit(guard);
                            else
                                throw new StepFailure("The gate guard disappeared before the test could remove it.");
                            break;
                        case 110:
                            passageUnit = SpawnRegressionActor(ai, arena.Outside, eChimps.CHIMP_TYPE_MACEMAN);
                            passageGlobal = ReadRegressionActorIdentity(passageUnit);
                            break;
                        case 115: VerifyFollowUpAndMove(tick); break;
                    }
                    if (captureAge > 115) ObservePassage(tick, captureAge);
                }
                catch (Exception error) { Volatile.Write(ref Error, error.Message); }
            }

            private void BuildGates()
            {
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.IsAIPlayer(ai) && !players.IsAIPlayer(defender) &&
                    !players.IsPlayerAlliedTo(ai, defender), "the fixture needs an AI opposing the human gate owner");
                Runner.Require(players.TryGetPlayerResourcesById(ai, out GamePlayerResources* resources) &&
                    (AILords)(resources->r_AILordMinusOne - 1) == AILords.SK_SALADIN, "the fixture needs stock Saladin");
                // Keep the stock AI player, but isolate this test-created siege tribe from its
                // autonomous controller, which otherwise retires it during a non-siege phase.
                // Fixes' capture subscriber and siege search remain active.
                var detours = GameSteps.FindType("Fixes.Detours.FixesAIDetours");
                var generalAi = (NativeFlagArray)GameSteps.Read(detours, null, "disableGeneralAIFlagArray", BindingFlags.Static);
                var siegeAi = (NativeFlagArray)GameSteps.Read(detours, null, "disableSiegeAIFlagArray", BindingFlags.Static);
                var smarterSiege = (NativeFlagArray)GameSteps.Read(detours, null, "smarterSiegeAssassinsFlagArray", BindingFlags.Static);
                Runner.Require(generalAi != null && siegeAi != null && smarterSiege != null && smarterSiege[ai],
                    "Fixes must expose its stock AI scheduling controls and an active capture search");
                generalAi[ai] = true;
                siegeAi[ai] = true;
                var site = ReqSite(12, player: defender);
                arena.Fixture.Approach = (site.X - 16, site.Y);
                WithLadderBarrierBuildRange(() => PlaceLadderBarrierGate(arena.Fixture, site, defender));
                var next = new LadderBarrierFixture { Kind = "gate" };
                var target = ReqSite(7, c => Chebyshev(site, c) > 55 ? "outside the siege target radius" : null, player: defender);
                WithLadderBarrierBuildRange(() => PlaceLadderBarrierGate(next, target, defender));
                nextGate = next.Gate;
                targetGlobal = next.GateGlobal;
            }

            private void AlignCapturePass(int tick)
            {
                Runner.Require(BuildingAccess.TryGetById(arena.Fixture.Gate, out GameBuilding* gate, out _) &&
                    gate->r_GlobalId == arena.Fixture.GateGlobal, "the capture cadence needs the same live fixture gate");
                int salt = *(int*)&gate->r_RandomShort;
                int pass = *gatePassTick;
                Runner.Require(salt >= 0 && salt <= int.MaxValue - 15 && pass >= 0,
                    "the gate salt and building-pass counter must fit the retiming contract");
                // Leave a fixed interval from the AI actors' native initialization to
                // capture. Only the test gate's cadence changes.
                int targetPhase = (pass % 10 + 5) % 10;
                int offset = (targetPhase - (salt + 5) % 10 + 10) % 10;
                if (gate->r_RandomShort + offset > ushort.MaxValue) offset -= 10;
                gate->r_RandomShort = checked((ushort)(gate->r_RandomShort + offset));
                Observe(tick, "ai-gate-cadence", $"native={pass} targetPhase={targetPhase}");
            }

            private void VerifyCaptureCandidates()
            {
                Runner.Require(ReqGateCapturer(arena) == 0 && captureTick == -1 &&
                    UnitAccess.TryGetById(guard, out GameUnit* guardUnit, out _) && UnitAccess.IsReallyAlive(guardUnit) &&
                    RegressionBuildingAtUnit(guardUnit) == arena.Fixture.Gate && guardUnit->r_SelectionAllowed != 0,
                    "an eligible living defender must still block the gate before the capture is released");
                Runner.Require(UnitAccess.TryGetById(captureUnit, out GameUnit* assassin, out _) && UnitAccess.IsReallyAlive(assassin) &&
                    assassin->r_GlobalId == captureGlobal && assassin->r_SelectionAllowed != 0 &&
                    RegressionBuildingAtUnit(assassin) == arena.Fixture.Gate, "AI Assassin must qualify on the gate roof");

            }

            private void BindSiegeTribe()
            {
                // Place the fixture tribe at the native capture boundary. Nothing refreshes
                // the membership or leader between Pre and the delayed production Post.
                var tribes = GameTribeManagerAPI.Instance;
                siegeTribe = ReqTribe(ai, new[] { priorLeader, captureUnit }, hold: true);
                GameTribe* group = null;
                Runner.Require(tribes.SetAITribeStorageRole(ai, SiegeRole, siegeTribe) &&
                    tribes.TryResolveAITribeStorageRole(ai, SiegeRole, out group) && group->r_PlayerIdOwner == ai,
                    "the siege tribe must occupy the verified AI role slot");
                group->r_LeaderUnitId = checked((ushort)priorLeader);
                leaderBefore = group->r_LeaderUnitId;
                AcceptLog.Info($"AI_GATE_FIXTURE gate={arena.Fixture.Gate}/{arena.Fixture.GateGlobal} next={nextGate}/{targetTile} " +
                    $"ai={ai} tribe={siegeTribe}/{group->r_GlobalId} assassin={captureUnit}/{captureGlobal} " +
                    $"outside={arena.Outside} inside={arena.Inside}");
            }

            private static int RegressionBuildingAtUnit(GameUnit* unit) =>
                GameTileManagerAPI.Instance.GetTileBuildingId((int)unit->r_CurrentPositionTileId);

            private void VerifyFollowUpAndMove(int tick)
            {
                Runner.Require(captureTick >= guardRelease && postTick > captureTick && ReqGateCapturer(arena) == ai,
                    $"expected native AI capture and delayed notification, capturer={ReqGateCapturer(arena)} pre={captureTick} post={postTick}");
                if (repairWindow)
                {
                    Runner.Require(repairStarts == 1 && repairCompletions == 1 && drift.Value == 19,
                        $"expected one completed APIShared repair, starts={repairStarts} completions={repairCompletions} probe={drift.Value}");
                    Runner.Require(captureAwaitingPost && repairTick >= captureTick && repairTick <= postTick,
                        $"repair missed the pending callback window: capture={captureTick} repair={repairTick} postAtRepair={postAtRepair} post={postTick}");
                    Observe(tick, "ai-gate-repair", $"capture={captureTick} repair={repairTick} post={postTick} probe={drift.Value}");
                }
                int leader = leaderAfter;
                bool unitTarget = followUpEnemy > 0 && UnitAccess.TryGetById(followUpEnemy, out GameUnit* target, out _) &&
                    UnitAccess.IsReallyAlive(target) && target->r_GlobalId == followUpEnemyGlobal &&
                    !GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(ai, target->r_ControllableForPlayerId);
                Runner.Require(BuildingAccess.TryGetById(nextGate, out GameBuilding* nextBuilding, out _) &&
                    nextBuilding->r_GlobalId == targetGlobal, "the native next gate must still be present");
                targetTile = (nextBuilding->r_EnterCenterTilePositionX, nextBuilding->r_EnterCenterTilePositionY);
                bool gateTarget = moveAttempts > 0 && followUp == targetTile;
                if (leaderBefore != priorLeader || leader != captureUnit || followUpCount != 1 || !(gateTarget || unitTarget))
                    followUpFailure = $"expected the capturer as leader and one accepted siege order, leader={leader} captureUnit={captureUnit} " +
                        $"moves={moveAttempts} orders={followUpCount} target={followUp} enemy={followUpEnemy}/{followUpEnemyGlobal} " +
                        $"expectedGate={nextGate}/{targetTile} assassinOrder={ReadRegressionOrder(captureUnit, captureGlobal)}";
                Runner.Require(ReqGateOpen(arena), "the captured gate must expose its live open portal before passage");
                Observe(tick, "ai-gate-follow-up", $"leader={leader} target={followUp.X},{followUp.Y} " +
                    $"enemy={followUpEnemy}/{followUpEnemyGlobal} count={followUpCount}");
                Runner.Require(UnitAccess.TryGetById(passageUnit, out GameUnit* unit, out _) &&
                    unit->r_GlobalId == passageGlobal && (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) == arena.Outside,
                    "the same ground actor must still be outside before its movement order");
                MoveRegressionActor(passageUnit, arena.Inside);
            }

            private void ObservePassage(int tick, int age)
            {
                Runner.Require(UnitAccess.TryGetById(passageUnit, out GameUnit* unit, out _) &&
                    unit->r_GlobalId == passageGlobal && UnitAccess.IsReallyAlive(unit), "the AI ground passage probe was lost");
                var now = ((int)unit->r_CurrentTilePositionX, (int)unit->r_CurrentTilePositionY);
                if (!onGate && RegressionBuildingAtUnit(unit) == arena.Fixture.Gate)
                {
                    Runner.Require(ReqGateCapturer(arena) == ai, "probe entered after the AI lost capture");
                    Observe(tick, "ai-gate-footprint", $"unit={passageUnit}/{passageGlobal} tile={now.Item1},{now.Item2}");
                    onGate = true;
                }
                if (onGate && Chebyshev(now, arena.Inside) <= 1)
                {
                    Observe(tick, "ai-gate-exit", $"unit={passageUnit}/{passageGlobal} tile={now.Item1},{now.Item2}");
                    Runner.Require(followUpFailure == null, followUpFailure);
                    Volatile.Write(ref Finished, 1);
                    return;
                }
                Runner.Require(age < 515, $"ground probe never crossed the gate (onGate={onGate}, position={now}, goal={arena.Inside})");
            }

            private static void Observe(int tick, string label, string value) =>
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={UiAcceptancePlugin.Missions.Current.SessionId} " +
                    $"tick={tick} label={label} {value}");

            public void Dispose()
            {
                captures?.Dispose();
                moves?.Dispose();
                attacks?.Dispose();
                holdGateOpen?.Dispose();
            }
        }
    }
}
