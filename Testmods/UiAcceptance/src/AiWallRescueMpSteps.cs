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
        private static readonly AiWallRescueProbe WallRescue = new AiWallRescueProbe();

        private static void RegisterAiWallRescueMp()
        {
            Runner.Register("AiWallRescue.ReadClientSetting", _ => GameSteps.Do(ReadAiWallRescueClientSetting));
            Runner.Register("AiWallRescue.Arm", ArmAiWallRescue);
            Runner.Register("AiWallRescue.Observe", ObserveAiWallRescue);
        }

        private static void ReadAiWallRescueClientSetting()
        {
            Runner.Require(Runner.Active.Role == "client" && GameSteps.MenuReady(), "read the client setting in the main menu before joining");
            object settings = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLPlugin::skirmishGameOptionsAccess.settings");
            object value = GameSteps.Read(settings.GetType(), settings, "EnableTrappedUnitRescue", BindingFlags.Instance);
            Runner.Require(value is bool, "EnableTrappedUnitRescue does not expose a Boolean value");
            AcceptLog.Info("AI_WALL_RESCUE_LOCAL_SETTING EnableTrappedUnitRescue=" + value);
        }

        private static IEnumerable<Wait> ArmAiWallRescue(Step step)
        {
            int player = 0;
            yield return new Until("published Cyclades Wolf fixture", () => MatchPublishedAiWallQualification(out player));
            WallRescue.Arm(player);
        }

        private static IEnumerable<Wait> ObserveAiWallRescue(Step step)
        {
            try
            {
                Runner.Require(UiAcceptancePlugin.Missions.Current?.Mode.IsRealMultiplayer == true,
                    "the soldier rescue requires a real multiplayer mission");
                yield return new Until("the synchronized standing soldier's autonomous wall and rescue", () => WallRescue.Done);
            }
            finally { WallRescue.ReportAndDisarm(); }
            Runner.Require(WallRescue.Result != null, WallRescue.Failure ?? "the standing soldier rescue window did not complete");
        }

        private sealed unsafe class AiWallRescueProbe : IWorldMutationObserver, IWorldMutationInvocation
        {
            // Both peers observed this stock Cyclades/Wolf AIV wall in qualification run 056.
            private const int Wolf = 3, X = 436, Y = 441, Tile = 191955, Frame = 17;
            private const int SpawnTick = 1700, WallTick = 1704, EndTick = 1720, WallHeight = 98;
            private const ushort SettledSubstep = 8;
            private const eChimps UnitType = eChimps.CHIMP_TYPE_SPEARMAN;
            private const string BugfixesGuid = "BugfixesAndQoL_Serp", Registration = "ai-wall-rescue-mp";
            private const WorldMutationSource Sources = WorldMutationSource.AivBuildStep | WorldMutationSource.AiWall;
            private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            private UnitRelocationPolicyRegistration relocation;
            private object feature, runtime;
            private MethodInfo snapshotUnit, ownsWallPre;
            private WorldMutationContext wallFrame;
            private long session;
            private bool armed, nativeWall, completedWall;
            private int unitId, tribeId, lastTick, nativeHeight, postHeight, relocationCalls, relocationTick, movedX, movedY;
            private uint globalId, health, tribeGlobal;
            private ushort aiState;
            private string failure, result;

            internal string Failure => Volatile.Read(ref failure);
            internal string Result => Volatile.Read(ref result);
            internal bool Done => Failure != null || Result != null;

            internal void Arm(int player)
            {
                Runner.Require(player == Wolf && (WorldMutationEvents.AvailableSources & Sources) == Sources,
                    "the qualified Wolf slot or required observers are unavailable");
                Runner.Require(Chainloader.PluginInfos.TryGetValue("fixes", out PluginInfo fixes) &&
                    fixes.Instance.GetType().Assembly.ManifestModule.ModuleVersionId == SiegeDirectionFixesModule,
                    "expected reviewed Fixes 1.31.1");
                Runner.Require(fixes.Instance.Config.TryGetEntry<bool>("UnstuckUnitsOnAIBuiltWall", "Enabled", out var enabled) && enabled.Value &&
                    fixes.Instance.Config.TryGetEntry<bool>("UnstuckUnitsOnAIBuiltWall", "FilterOnlySiegeUnits", out var filter) &&
                    !filter.Value, "Fixes Pre must apply to the spearman in its baseline configuration");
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
                    if (tick == SpawnTick) Spawn();
                    if (tick > WallTick)
                        Runner.Require(completedWall, "fixture did not reproduce the autonomous wall at tick " + WallTick);
                    if (tick == EndTick) CheckResult();
                }
                catch (Exception error) { Volatile.Write(ref failure, "tick " + tick + ": " + error.Message); }
            }

            private void Spawn()
            {
                var mission = UiAcceptancePlugin.Missions.Current;
                Runner.Require(mission?.Mode.IsRealMultiplayer == true && GamePlayerManagerAPI.Instance.IsAIPlayer(Wolf),
                    "the synchronized fixture requires the qualified Wolf AI in real multiplayer");
                session = mission.SessionId;
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(tiles.GetTileId(X, Y) == Tile && tiles.GetTileUnitId(Tile) == 0 &&
                    tiles.IsTileWalkableAndUnoccupied(Tile) && !IsWall(), "the qualified wall source is no longer vacant ordinary ground");
                var units = GameUnitManagerAPI.Instance;
                var tribes = GameTribeManagerAPI.Instance;
                unitId = checked((int)units.CreateUnitLocal(Wolf, Wolf, X, Y, tiles.GetTileHeight(Tile), UnitType));
                Runner.Require(UnitAccess.TryGetById(unitId, out GameUnit* unit, out var lookup),
                    "the synchronized spearman spawn was unavailable: " + lookup);
                // Native creation links the tile before the ordinary unit loop finishes NeedsInit.
                Runner.Require((UnitAccess.IsReallyAlive(unit) ||
                    (unit->r_AliveState == AliveState.NeedsInit && unit->r_IsKilledByProjectile == 0)) &&
                    unit->r_GlobalId != 0 && unit->r_UnitChimp == UnitType && unit->r_ControllableForPlayerId == Wolf &&
                    unit->r_CurrentPositionTileId == Tile && unit->r_CurrentTilePositionX == X && unit->r_CurrentTilePositionY == Y &&
                    tiles.GetTileUnitId(Tile) == unitId && unit->r_InterestingTodo4MaybeRandomPathing == 0,
                    "invalid immediate spearman spawn: life=" + unit->r_AliveState + " unit=" + unitId + "/" + unit->r_GlobalId +
                    " tile=" + unit->r_CurrentPositionTileId + " tileHead=" + tiles.GetTileUnitId(Tile));
                if (unit->r_TribeId > 0) tribes.UnassignUnit(unit->r_TribeId, unitId);
                tribeId = checked((int)tribes.Create(Wolf, false));
                Runner.Require(tribes.AssignUnit(tribeId, unitId), "could not assign the spearman to a dedicated ordinary tribe");
                Runner.Require(tribes.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null && tribe->r_GlobalId != 0,
                    "the dedicated tribe identity is unavailable");
                globalId = unit->r_GlobalId;
                health = unit->r_CurrentHealth;
                tribeGlobal = tribe->r_GlobalId;
                AcceptLog.Info($"AI_WALL_RESCUE_SPAWN tick={SpawnTick} unit={unitId}/{globalId} life={unit->r_AliveState} " +
                    $"tile={Tile} sourceCount=1 tribe={tribeId}/{tribeGlobal} hp={health}");
            }

            public IWorldMutationInvocation TryBegin(WorldMutationContext context)
            {
                if (context.PlayerId != Wolf || context.SessionId != session ||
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
                    Runner.Require((bool)ownsWallPre.Invoke(feature, null), "the admitted rescue does not own Fixes Pre");
                    ushort standingState = VerifyStanding(Tile, compareState: false);
                    Runner.Require(!IsWall() && relocationCalls == 0, "the unit was already relocated or on a wall before the native build");
                    object snapshot = snapshotUnit.Invoke(runtime, new object[] { unitId, false, false, Wolf });
                    Runner.Require(snapshot != null, "the production classifier could not snapshot the spearman");
                    var type = snapshot.GetType();
                    var unsupported = (string)type.GetField("Unsupported", PrivateInstance).GetValue(snapshot);
                    Runner.Require(unsupported == null && (bool)type.GetField("CurrentWasOrdinary", PrivateInstance).GetValue(snapshot),
                        "the standing spearman is not eligible for rescue: " + unsupported);
                    aiState = standingState;
                    AcceptLog.Info($"AI_WALL_RESCUE_BEFORE tick={tick} frame={Frame} tile={Tile} unit={unitId}/{globalId} " +
                        $"hp={health} tribe={tribeId}/{tribeGlobal} state={aiState} idle=True sourceCount=1 fixesPreOwned=True");
                    return this;
                }
                catch (Exception error) { Volatile.Write(ref failure, "before wall original: " + error.Message); return null; }
            }

            public void Complete(WorldMutationCompletion outcome)
            {
                try
                {
                    Runner.Require(outcome.OriginalInvoked && outcome.OriginalReturned && IsWall(), "the ordinary native original did not build the wall");
                    VerifyStanding(Tile);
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
                        (tiles.GetWallOwnerLayer()[Tile] & 7) + 1 == Wolf, "autonomous Wolf wall did not survive its complete AIV batch");
                    postHeight = tiles.GetTileHeight(Tile);
                    Runner.Require(postHeight == WallHeight, "post-batch wall height differs from qualified height " + WallHeight);
                    completedWall = true;
                    AcceptLog.Info($"AI_WALL_RESCUE_WALL tick={WallTick} frame={Frame} tile={Tile} owner={Wolf} nativeHeight={nativeHeight} postHeight={postHeight}");
                }
                catch (Exception error) { Volatile.Write(ref failure, "after the AIV batch: " + error.Message); }
            }

            private bool ObserveRelocation(UnitRelocationContext context)
            {
                if (!Volatile.Read(ref armed) || context.UnitId != unitId || context.GlobalId != globalId) return false;
                relocationCalls++;
                if (!completedWall || context.Origin != UnitRelocationOrigin.ExplicitApiRequest || context.OriginOwnerGuid != BugfixesGuid ||
                    context.ControllingPlayerId != Wolf || !SimulationTickEvents.TryGetCurrentTick(out relocationTick))
                    Volatile.Write(ref failure, "the exact spearman received an unexpected relocation before or outside BugfixesAndQoL recovery");
                movedX = context.TargetX;
                movedY = context.TargetY;
                return false;
            }

            private void CheckResult()
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(relocationCalls == 1 && relocationTick >= WallTick && relocationTick < EndTick,
                    "expected exactly one BugfixesAndQoL rescue of the original spearman after the wall");
                int target = tiles.GetTileId(movedX, movedY);
                Runner.Require(target != Tile && tiles.IsValidTileId(target) && tiles.IsTileWalkableAndUnoccupied(target) &&
                    tiles.GetTileUnitId(Tile) == 0 && IsWall() && tiles.GetTileHeight(Tile) == WallHeight,
                    "the standing soldier's source wall or free destination did not retain the expected geometry and vacancy");
                VerifyStanding(target);
                Volatile.Write(ref result, $"wallTick={WallTick} rescueTick={relocationTick} settledTick={EndTick} player={Wolf} " +
                    $"frame={Frame} source={Tile} destination={target} x={movedX} y={movedY} hp={health} unit={unitId}/{globalId} " +
                    $"tribe={tribeId}/{tribeGlobal} state={aiState} sourceCount=0 destinationCount=1 nativeHeight={nativeHeight} postHeight={postHeight} rescues=1");
            }

            private ushort VerifyStanding(int expectedTile, bool compareState = true)
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(UnitAccess.TryGetById(unitId, out GameUnit* unit, out var lookup), "spearman slot became unavailable: " + lookup);
                Runner.Require(UnitAccess.IsReallyAlive(unit),
                    $"spearman is not fully alive: life={unit->r_AliveState} deathMarker={unit->r_IsKilledByProjectile}");
                Runner.Require(unit->r_GlobalId == globalId && unit->r_UnitChimp == UnitType && unit->r_ControllableForPlayerId == Wolf,
                    $"spearman identity changed: global={unit->r_GlobalId}/{globalId} type={unit->r_UnitChimp} owner={unit->r_ControllableForPlayerId}");
                Runner.Require(unit->r_CurrentHealth == health, $"spearman health changed: hp={unit->r_CurrentHealth}/{health}");
                Runner.Require(unit->r_TribeId == tribeId, $"spearman tribe slot changed: actual={unit->r_TribeId} expected={tribeId}");
                Runner.Require(GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null,
                    "the original spearman tribe became unavailable");
                Runner.Require(tribe->r_GlobalId == tribeGlobal, $"spearman tribe identity changed: global={tribe->r_GlobalId}/{tribeGlobal}");
                Runner.Require(unit->r_CurrentPositionTileId == expectedTile &&
                    tiles.GetTileId(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) == expectedTile,
                    $"spearman moved before the required observation: tile={unit->r_CurrentPositionTileId}/{expectedTile} " +
                    $"xy=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY})");
                Runner.Require(unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == SettledSubstep &&
                    unit->r_TargetTilePositionX2 == unit->r_CurrentTilePositionX && unit->r_TargetTilePositionY2 == unit->r_CurrentTilePositionY,
                    $"spearman is not idle: state={unit->r_AIState} pathFlags={unit->r_PathPlanStateBitFlags} substep={unit->r_MovementSubstep} " +
                    $"target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2})");
                // In the audited unit layout the field at 0x29E links the next unit on this tile.
                Runner.Require(tiles.GetTileUnitId(expectedTile) == unitId && unit->r_InterestingTodo4MaybeRandomPathing == 0,
                    $"spearman is not the sole tile occupant: tile={expectedTile} head={tiles.GetTileUnitId(expectedTile)} " +
                    $"next={unit->r_InterestingTodo4MaybeRandomPathing}");
                Runner.Require(!compareState || unit->r_AIState == aiState,
                    $"spearman AI state changed after the pre-wall idle baseline: state={unit->r_AIState}/{aiState}");
                return unit->r_AIState;
            }

            private static bool IsWall() => (GameTileManagerAPI.Instance.GetTilePropertyFlag(Tile) & TilePropertyFlag.IsWall) != 0;

            internal void ReportAndDisarm()
            {
                Volatile.Write(ref armed, false);
                relocation?.SetEnabled(false);
                AcceptLog.Info($"AI_WALL_RESCUE_WINDOW lastTick={Volatile.Read(ref lastTick)} unit={unitId}/{globalId} " +
                    $"nativeWall={nativeWall} completedWall={completedWall} relocationCalls={relocationCalls} failure={Failure ?? "none"}");
                if (Result != null) AcceptLog.Info("AI_WALL_RESCUE_RESULT " + Result);
            }
        }
    }
}
