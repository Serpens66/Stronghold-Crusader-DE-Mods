using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.WorldMutations;
using BepInEx;
using BepInEx.Bootstrap;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private static readonly AiWallRescueProbe WallRescue = new AiWallRescueProbe(false);
        private static readonly AiWallRescueProbe IsolatedWallRescue = new AiWallRescueProbe(true);
        private static readonly AiWallRescueProbe IsolatedWallControl = new AiWallRescueProbe(true, rescueEnabled: false);
        private static readonly AiWallRescueProbe MovingWallRescue = new AiWallRescueProbe(true, moving: true);
        private static readonly AiWallRescueProbe ParkedWallRescue = new AiWallRescueProbe(true, moving: true, parkedSave: true);
        private static readonly AiWallRescueProbe SiegeWallRescue = new AiWallRescueProbe(true, siege: true);
        private static readonly AiWallRescueProbe MovingSiegeWallRescue = new AiWallRescueProbe(true, moving: true, siege: true);

        private static void RegisterAiWallRescueMp()
        {
            RegisterMoatRescueMp();
            RegisterParkedResyncChecks();
            Runner.Register("AiWallRescue.ReadClientSetting", _ => GameSteps.Do(ReadAiWallRescueClientSetting));
            Runner.Register("AiWallRescue.Arm", _ => ArmAiWallRescue(WallRescue));
            Runner.Register("AiWallRescue.Observe", _ => ObserveAiWallRescue(WallRescue));
            Runner.Register("AiWallRescue.ArmIsolated", step => ArmAiWallRescue(IsolatedWallRescue, step.Arg(0, "with-fixes")));
            Runner.Register("AiWallRescue.ObserveIsolated", _ => ObserveAiWallRescue(IsolatedWallRescue));
            Runner.Register("AiWallRescue.ArmVanillaControl", _ => ArmAiWallRescue(IsolatedWallControl, "without-fixes"));
            Runner.Register("AiWallRescue.ObserveVanillaControl", _ => ObserveAiWallRescue(IsolatedWallControl));
            Runner.Register("AiWallRescue.ArmMoving", _ => ArmAiWallRescue(MovingWallRescue));
            Runner.Register("AiWallRescue.ObserveMoving", _ => ObserveAiWallRescue(MovingWallRescue));
            Runner.Register("AiWallRescue.ArmParkedSave", _ => ArmAiWallRescue(ParkedWallRescue));
            Runner.Register("AiWallRescue.ExpectParkedSave", _ => ExpectParkedSave());
            Runner.Register("AiWallRescue.ExpectParkedReload", _ => ObserveAiWallRescue(ParkedWallRescue));
            Runner.Register("AiWallRescue.ArmStandingSiege", _ => ArmAiWallRescue(SiegeWallRescue));
            Runner.Register("AiWallRescue.ObserveStandingSiege", _ => ObserveAiWallRescue(SiegeWallRescue));
            Runner.Register("AiWallRescue.ArmMovingSiege", _ => ArmAiWallRescue(MovingSiegeWallRescue));
            Runner.Register("AiWallRescue.ObserveMovingSiege", _ => ObserveAiWallRescue(MovingSiegeWallRescue));
        }

        private static void ReadAiWallRescueClientSetting()
        {
            Runner.Require(Runner.Active.Role == "client" && GameSteps.MenuReady(), "read the client setting in the main menu before joining");
            object settings = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLPlugin::skirmishGameOptionsAccess.settings");
            object value = GameSteps.Read(settings.GetType(), settings, "EnableTrappedUnitRescue", BindingFlags.Instance);
            Runner.Require(value is bool, "EnableTrappedUnitRescue does not expose a Boolean value");
            AcceptLog.Info("AI_WALL_RESCUE_LOCAL_SETTING EnableTrappedUnitRescue=" + value);
        }

        private static IEnumerable<Wait> ArmAiWallRescue(AiWallRescueProbe probe, string layout = "with-fixes")
        {
            Runner.Require(layout == "with-fixes" || layout == "without-fixes", "unknown wall rescue test layout: " + layout);
            int player = 0;
            yield return new Until("published Cyclades wall fixture", () => probe.Isolated
                ? MatchIsolatedWallLobby(out player, out _)
                : MatchPublishedAiWallQualification(out player));
            probe.Arm(player, layout == "without-fixes");
        }

        private static IEnumerable<Wait> ObserveAiWallRescue(AiWallRescueProbe probe)
        {
            try
            {
                Runner.Require(UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer == true,
                    "the wall rescue requires a real multiplayer mission");
                yield return new Until("the synchronized unit's autonomous wall outcome", () => probe.Done);
            }
            finally { probe.ReportAndDisarm(); }
            Runner.Require(probe.Result != null, probe.Failure ?? "the wall rescue window did not complete");
        }

        private sealed unsafe partial class AiWallRescueProbe : IWorldMutationObserver, IWorldMutationInvocation, IUnitMoveObserver, IUnitMoveInvocation
        {
            private const int Owner = 3, X = IsolatedWallX, Y = IsolatedWallY, Tile = IsolatedWallTile, WallHeight = 98;
            private const ushort SettledSubstep = 8;
            private readonly eChimps UnitType;
            private const string BugfixesGuid = "BugfixesAndQoL_Serp";
            private const WorldMutationSource Sources = WorldMutationSource.AivBuildStep | WorldMutationSource.AiWall;
            private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            private readonly int Frame, SpawnTick, WallTick, EndTick;
            private readonly string Registration;
            private readonly bool rescueEnabled, moving, parkedSave, siege, parkedResync;
            private UnitRelocationPolicyRegistration relocation;
            private object feature, runtime;
            private MethodInfo snapshotUnit, ownsWallPre;
            private WorldMutationContext wallFrame;
            private long session;
            private bool armed, nativeWall, completedWall, withoutFixes;
            private int unitId, tribeId, lastTick, nativeHeight, postHeight, relocationCalls, relocationTick, movedX, movedY;
            private uint globalId, health, tribeGlobal;
            private ushort aiState, targetX, targetY;
            private string failure, result;

            internal AiWallRescueProbe(bool isolated, bool rescueEnabled = true, bool moving = false, bool parkedSave = false,
                bool siege = false, bool parkedResync = false)
            {
                Isolated = isolated;
                this.rescueEnabled = rescueEnabled;
                this.moving = moving;
                this.parkedSave = parkedSave;
                this.parkedResync = parkedResync;
                this.siege = siege;
                UnitType = siege ? eChimps.CHIMP_TYPE_CATAPULT : eChimps.CHIMP_TYPE_SPEARMAN;
                // Stock Wolf run 056 and isolated DoNothing run 072 both built this tile naturally.
                Frame = isolated ? StableFrame : 17;
                SpawnTick = siege ? SiegeSpawnTick : isolated ? 450 : 1700;
                WallTick = isolated ? 454 : 1704;
                EndTick = moving ? (siege ? 900 : 750) : isolated ? 470 : 1720;
                Registration = siege ? (moving ? "ai-wall-moving-siege-rescue-mp" : "ai-wall-standing-siege-rescue-mp") :
                    parkedResync ? "ai-wall-parked-resync-mp" : parkedSave ? "ai-wall-parked-save-mp" : moving ? "ai-wall-moving-rescue-mp" :
                    rescueEnabled ? (isolated ? "ai-wall-rescue-isolated-mp" : "ai-wall-rescue-mp") : "ai-wall-vanilla-control-mp";
            }

            internal bool Isolated { get; }
            internal string Failure => Volatile.Read(ref failure);
            internal string Result => Volatile.Read(ref result);
            internal bool Done => Failure != null || Result != null;

            internal void Arm(int player, bool expectNoFixes)
            {
                Runner.Require(player == Owner && (WorldMutationEvents.AvailableSources & Sources) == Sources,
                    "the qualified AI slot or required observers are unavailable");
                withoutFixes = expectNoFixes;
                bool hasFixes = Chainloader.PluginInfos.TryGetValue("fixes", out PluginInfo fixes);
                if (withoutFixes)
                    Runner.Require(!hasFixes, "the Vanilla control requires Fixes to be absent on both peers");
                else
                {
                    Runner.Require(hasFixes && fixes.Instance.GetType().Assembly.ManifestModule.ModuleVersionId == SiegeDirectionFixesModule,
                        "expected reviewed Fixes 1.31.1");
                    Runner.Require(fixes.Instance.Config.TryGetEntry<bool>("UnstuckUnitsOnAIBuiltWall", "Enabled", out var enabled) && enabled.Value &&
                        fixes.Instance.Config.TryGetEntry<bool>("UnstuckUnitsOnAIBuiltWall", "FilterOnlySiegeUnits", out var filter) &&
                        (siege || !filter.Value), "Fixes Pre must apply to the tested unit in its baseline configuration");
                }
                Runner.Require(Chainloader.PluginInfos.TryGetValue(BugfixesGuid, out PluginInfo bugfixes), "BugfixesAndQoL is not loaded");
                Type type = bugfixes.Instance.GetType().Assembly.GetType("BugfixesAndQoL.TrappedUnitRescue.TrappedUnitRescueFeature", true);
                feature = type.GetField("processOwner", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                runtime = type.GetProperty("Runtime", PrivateInstance)?.GetValue(feature);
                snapshotUnit = runtime?.GetType().GetMethod("SnapshotUnit", PrivateInstance, null,
                    new[] { typeof(int), typeof(bool), typeof(bool), typeof(int) }, null);
                ownsWallPre = type.GetMethod("OwnsWallPre", PrivateInstance);
                Runner.Require(feature != null && snapshotUnit != null && ownsWallPre != null, "production rescue eligibility observers are unavailable");
                Runner.Require(UnitRelocationService.IsAvailable, "the shared relocation owner is unavailable");
                Runner.Require(UnitRelocationService.TryRegisterPolicy(UiAcceptancePlugin.Guid, Registration, UnitType, ObserveRelocation,
                    out relocation, out string relocationReason), relocationReason);
                Runner.Require(WorldMutationEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, this,
                    out string worldReason, sources: Sources, enabled: () => Volatile.Read(ref armed) && !Done), worldReason);
                if (moving) Runner.Require(UnitMoveEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, this,
                    out string moveReason, enabled: () => Volatile.Read(ref armed) && !Done), moveReason);
                if (parkedSave) ArmParkedSave();
                if (siege) ArmSiegeCrew();
                Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, OnTick, out string tickReason), tickReason);
                relocation.SetEnabled(true);
                Volatile.Write(ref armed, true);
            }

            private void OnTick(int tick)
            {
                if (!Volatile.Read(ref armed) || Done) return;
                Volatile.Write(ref lastTick, tick);
                try
                {
                    if (parkedResync && ObserveParkedResync(tick)) return;
                    if (parkedSave && !parkedResync && ObserveParkedReload(tick)) return;
                    if (tick == SpawnTick) Spawn();
                    if (siege) AdvanceSiegeCrew(tick);
                    if (moving && tick == (siege ? SiegeMoveTick : MoveTick)) StartMovement(tick);
                    if (siege && moving && tick >= SiegeMoveTick && tick <= WallTick) ObserveSiegeStep(tick);
                    if (tick > WallTick)
                        Runner.Require(completedWall, "fixture did not reproduce the autonomous wall at tick " + WallTick);
                    if (parkedSave) ObserveParkedSource(tick);
                    else if (tick == EndTick) CheckResult();
                }
                catch (Exception error) { Volatile.Write(ref failure, "tick " + tick + ": " + error.Message); }
            }

            private void Spawn()
            {
                var mission = UiAcceptancePlugin.Missions.Current;
                Runner.Require(mission?.Mode.IsRealMultiplayer == true && GamePlayerManagerAPI.Instance.IsAIPlayer(Owner),
                    "the synchronized fixture requires the qualified AI in real multiplayer");
                session = mission.SessionId;
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(tiles.GetTileId(X, Y) == Tile && tiles.GetTileUnitId(Tile) == 0 &&
                    tiles.IsTileWalkableAndUnoccupied(Tile) && !IsWall(), "the qualified wall source is no longer vacant ordinary ground");
                (unitId, globalId, health, tribeId, tribeGlobal) = SpawnNativeWallActor(UnitType, X, Y);
                if (siege) SpawnSiegeCrew();
                Runner.Require(UnitAccess.TryGetById(unitId, out GameUnit* unit, out var lookup),
                    "the synchronized wall actor was unavailable: " + lookup);
                AcceptLog.Info($"AI_WALL_RESCUE_SPAWN tick={SpawnTick} unit={unitId}/{globalId} life={unit->r_AliveState} " +
                    $"tile={Tile} sourceCount=1 tribe={tribeId}/{tribeGlobal} hp={health}");
            }

            private static (int Id, uint Global, uint Health, int Tribe, uint TribeGlobal) SpawnNativeWallActor(eChimps type, int x, int y)
            {
                var tiles = GameTileManagerAPI.Instance;
                int tile = tiles.GetTileId(x, y);
                int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(Owner, Owner, x, y, tiles.GetTileHeight(tile), type));
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out var lookup),
                    $"the synchronized {type} spawn was unavailable: {lookup}");
                // Native creation links the tile before the ordinary unit loop finishes NeedsInit.
                Runner.Require((UnitAccess.IsReallyAlive(unit) ||
                    (unit->r_AliveState == AliveState.NeedsInit && unit->r_IsKilledByProjectile == 0)) &&
                    unit->r_GlobalId != 0 && unit->r_UnitChimp == type && unit->r_ControllableForPlayerId == Owner &&
                    unit->r_CurrentPositionTileId == tile && unit->r_CurrentTilePositionX == x && unit->r_CurrentTilePositionY == y &&
                    tiles.GetTileUnitId(tile) == id && unit->r_InterestingTodo4MaybeRandomPathing == 0,
                    $"invalid immediate {type} spawn: life={unit->r_AliveState} unit={id}/{unit->r_GlobalId} " +
                    $"tile={unit->r_CurrentPositionTileId} tileHead={tiles.GetTileUnitId(tile)}");
                var tribes = GameTribeManagerAPI.Instance;
                if (unit->r_TribeId > 0) tribes.UnassignUnit(unit->r_TribeId, id);
                int tribeId = checked((int)tribes.Create(Owner, false));
                Runner.Require(tribes.AssignUnit(tribeId, id), $"could not assign {type} to a dedicated ordinary tribe");
                Runner.Require(tribes.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null && tribe->r_GlobalId != 0,
                    "the dedicated tribe identity is unavailable");
                return (id, unit->r_GlobalId, unit->r_CurrentHealth, tribeId, tribe->r_GlobalId);
            }

            public IWorldMutationInvocation TryBegin(WorldMutationContext context)
            {
                if (context.PlayerId != Owner || context.SessionId != session ||
                    !SimulationTickEvents.TryGetCurrentTick(out int tick) || tick != WallTick) return null;
                if (context.Source == WorldMutationSource.AivBuildStep)
                {
                    if (context.FrameIndex == Frame && context.GetArgument(3) == 0 && context.GetArgument(4) == 0) wallFrame = context;
                    return null;
                }
                if (context.X != X || context.Y != Y || context.Mapper != (int)eMappers.MAPPER_WALL ||
                    wallFrame == null || context.ParentInvocationId != wallFrame.InvocationId) return null;
                try
                {
                    Runner.Require((bool)ownsWallPre.Invoke(feature, null) == rescueEnabled,
                        "BugfixesAndQoL ground rescue admission differs from the requested case");
                    Runner.Require(!IsWall() && relocationCalls == 0, "the unit was already relocated or on a wall before the native build");
                    var state = moving ? VerifyMovingAtWall() : VerifyStanding(Tile, compareBaseline: false);
                    object snapshot = snapshotUnit.Invoke(runtime, new object[] { unitId, moving, false, Owner });
                    Runner.Require(snapshot != null, "the production classifier could not snapshot the wall actor");
                    var type = snapshot.GetType();
                    var unsupported = (string)type.GetField("Unsupported", PrivateInstance).GetValue(snapshot);
                    Runner.Require(unsupported == null && (bool)type.GetField("CurrentWasOrdinary", PrivateInstance).GetValue(snapshot),
                        "the wall actor is not eligible for rescue: " + unsupported);
                    if (siege) CheckSiegeSnapshot(snapshot);
                    (aiState, targetX, targetY) = state;
                    AcceptLog.Info($"AI_WALL_RESCUE_BEFORE tick={tick} frame={Frame} tile={Tile} unit={unitId}/{globalId} " +
                        $"hp={health} tribe={tribeId}/{tribeGlobal} state={aiState} target=({targetX},{targetY}) " +
                        $"idle={!moving} sourceCount=1 rescueEnabled={rescueEnabled} " + (withoutFixes ? "fixes=absent" : "fixesPreOwned=True"));
                    return this;
                }
                catch (Exception error) { Volatile.Write(ref failure, "before wall original: " + error.Message); return null; }
            }

            public void Complete(WorldMutationCompletion outcome)
            {
                try
                {
                    Runner.Require(outcome.OriginalInvoked && outcome.OriginalReturned && IsWall(), "the ordinary native original did not build the wall");
                    if (moving) VerifyMovingAtWall();
                    else VerifyStanding(Tile);
                    if (siege) CheckMountedCrew(Tile);
                    nativeHeight = GameTileManagerAPI.Instance.GetTileHeight(Tile);
                    nativeWall = true;
                }
                catch (Exception error) { Volatile.Write(ref failure, "after wall original: " + error.Message); }
            }

            public void OnBatchCompleted(WorldMutationBatchCompletion outcome)
            {
                if (wallFrame?.BatchId != outcome.BatchId) return;
                wallFrame = null;
                if (!nativeWall) return;
                try
                {
                    var tiles = GameTileManagerAPI.Instance;
                    Runner.Require(outcome.IsCurrentWorld && outcome.ReturnedNormally && !outcome.ContainsOriginalFailure && IsWall() &&
                        (tiles.GetWallOwnerLayer()[Tile] & 7) + 1 == Owner, "autonomous wall did not survive its complete AIV batch");
                    postHeight = tiles.GetTileHeight(Tile);
                    int expectedHeight = withoutFixes ? nativeHeight : WallHeight;
                    Runner.Require(postHeight == expectedHeight, "post-batch wall height differs from expected height " + expectedHeight);
                    VerifyIsolation("post");
                    completedWall = true;
                    AcceptLog.Info($"AI_WALL_RESCUE_WALL tick={WallTick} frame={Frame} tile={Tile} owner={Owner} nativeHeight={nativeHeight} postHeight={postHeight}");
                }
                catch (Exception error) { Volatile.Write(ref failure, "after the AIV batch: " + error.Message); }
            }

            private bool ObserveRelocation(UnitRelocationContext context)
            {
                if (!Volatile.Read(ref armed) || context.UnitId != unitId || context.GlobalId != globalId) return false;
                relocationCalls++;
                if (!completedWall || context.Origin != UnitRelocationOrigin.ExplicitApiRequest || context.OriginOwnerGuid != BugfixesGuid ||
                    context.ControllingPlayerId != Owner || !SimulationTickEvents.TryGetCurrentTick(out relocationTick))
                    Volatile.Write(ref failure, "the exact wall actor received an unexpected relocation before or outside BugfixesAndQoL recovery");
                movedX = context.TargetX;
                movedY = context.TargetY;
                return false;
            }

            private void CheckResult()
            {
                var tiles = GameTileManagerAPI.Instance;
                VerifyIsolation("settled");
                if (moving)
                {
                    CheckMovingResult();
                    return;
                }
                if (!rescueEnabled)
                {
                    Runner.Require(relocationCalls == 0 && IsWall() && tiles.GetTileHeight(Tile) == postHeight,
                        "the disabled rescue changed relocation or wall state");
                    VerifyStanding(Tile);
                    Volatile.Write(ref result, $"wallTick={WallTick} settledTick={EndTick} player={Owner} frame={Frame} " +
                        $"source={Tile} unit={unitId}/{globalId} tribe={tribeId}/{tribeGlobal} hp={health} state={aiState} " +
                        $"targetX={targetX} targetY={targetY} sourceCount=1 nativeHeight={nativeHeight} postHeight={postHeight} rescues=0 fixes=absent");
                    return;
                }
                Runner.Require(relocationCalls == 1 && relocationTick >= WallTick && relocationTick < EndTick,
                    "expected exactly one BugfixesAndQoL rescue of the original wall actor after the wall");
                int target = tiles.GetTileId(movedX, movedY);
                Runner.Require(target != Tile && tiles.IsValidTileId(target) && tiles.IsTileWalkableAndUnoccupied(target) &&
                    tiles.GetTileUnitId(Tile) == 0 && IsWall() && tiles.GetTileHeight(Tile) == postHeight,
                    "the standing actor's source wall or free destination did not retain the expected geometry and vacancy");
                VerifyStanding(target);
                if (siege) ReportSiege(target);
                Volatile.Write(ref result, $"wallTick={WallTick} rescueTick={relocationTick} settledTick={EndTick} player={Owner} " +
                    $"frame={Frame} source={Tile} destination={target} x={movedX} y={movedY} hp={health} unit={unitId}/{globalId} " +
                    $"tribe={tribeId}/{tribeGlobal} state={aiState} targetX={targetX} targetY={targetY} " +
                    $"sourceCount=0 destinationCount=1 nativeHeight={nativeHeight} postHeight={postHeight} rescues=1");
            }

            private GameUnit* ReadActor()
            {
                Runner.Require(UnitAccess.TryGetById(unitId, out GameUnit* unit, out var lookup), "wall actor slot became unavailable: " + lookup);
                Runner.Require(UnitAccess.IsReallyAlive(unit),
                    $"wall actor is not fully alive: life={unit->r_AliveState} deathMarker={unit->r_IsKilledByProjectile}");
                Runner.Require(unit->r_GlobalId == globalId && unit->r_UnitChimp == UnitType && unit->r_ControllableForPlayerId == Owner,
                    $"wall actor identity changed: global={unit->r_GlobalId}/{globalId} type={unit->r_UnitChimp} owner={unit->r_ControllableForPlayerId}");
                Runner.Require(unit->r_CurrentHealth == health, $"wall actor health changed: hp={unit->r_CurrentHealth}/{health}");
                Runner.Require(unit->r_TribeId == tribeId, $"wall actor tribe slot changed: actual={unit->r_TribeId} expected={tribeId}");
                Runner.Require(GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null,
                    "the original wall actor tribe became unavailable");
                Runner.Require(tribe->r_GlobalId == tribeGlobal, $"wall actor tribe identity changed: global={tribe->r_GlobalId}/{tribeGlobal}");
                return unit;
            }

            private (ushort State, ushort TargetX, ushort TargetY) VerifyStanding(int expectedTile, bool compareBaseline = true)
            {
                var tiles = GameTileManagerAPI.Instance;
                var unit = ReadActor();
                Runner.Require(unit->r_CurrentPositionTileId == expectedTile &&
                    tiles.GetTileId(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) == expectedTile,
                    $"wall actor moved before the required observation: tile={unit->r_CurrentPositionTileId}/{expectedTile} " +
                    $"xy=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY})");
                Runner.Require(unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == SettledSubstep,
                    $"wall actor is not idle: state={unit->r_AIState} pathFlags={unit->r_PathPlanStateBitFlags} substep={unit->r_MovementSubstep} " +
                    $"target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2})");
                // A local rescue updates Current/Next but leaves the original idle target intact.
                ushort expectedTargetX = compareBaseline ? targetX : unit->r_CurrentTilePositionX;
                ushort expectedTargetY = compareBaseline ? targetY : unit->r_CurrentTilePositionY;
                Runner.Require(siege && !compareBaseline ||
                    unit->r_TargetTilePositionX2 == expectedTargetX && unit->r_TargetTilePositionY2 == expectedTargetY,
                    $"wall actor target changed: target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2}) " +
                    $"expected=({expectedTargetX},{expectedTargetY})");
                // In the audited unit layout the field at 0x29E links the next unit on this tile.
                Runner.Require(tiles.GetTileUnitId(expectedTile) == unitId && unit->r_InterestingTodo4MaybeRandomPathing == 0,
                    $"wall actor is not the sole tile occupant: tile={expectedTile} head={tiles.GetTileUnitId(expectedTile)} " +
                    $"next={unit->r_InterestingTodo4MaybeRandomPathing}");
                Runner.Require(!compareBaseline || unit->r_AIState == aiState,
                    $"wall actor AI state changed after the pre-wall idle baseline: state={unit->r_AIState}/{aiState}");
                return (unit->r_AIState, unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2);
            }

            private static bool IsWall() => (GameTileManagerAPI.Instance.GetTilePropertyFlag(Tile) & TilePropertyFlag.IsWall) != 0;

            private void VerifyIsolation(string phase)
            {
                if (!Isolated) return;
                string masks = IsolatedWallProbe.ReadConnections(out byte combined);
                AcceptLog.Info($"AI_WALL_RESCUE_ISOLATION phase={phase} packed={masks}");
                Runner.Require(combined == 0, "the isolated rescue wall retains a packed connection at " + phase + ": " + masks);
            }

            internal void ReportAndDisarm()
            {
                Volatile.Write(ref armed, false);
                relocation?.SetEnabled(false);
                crewRelocation?.SetEnabled(false);
                parkedVeto?.Dispose();
                AcceptLog.Info($"AI_WALL_RESCUE_WINDOW lastTick={Volatile.Read(ref lastTick)} unit={unitId}/{globalId} " +
                    $"nativeWall={nativeWall} completedWall={completedWall} relocationCalls={relocationCalls} failure={Failure ?? "none"}");
                if (Result != null) AcceptLog.Info("AI_WALL_RESCUE_RESULT " + Result);
            }
        }
    }
}
