using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using APIShared.Units;
using APIShared.WorldMutations;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private static MoatRescueProbe moatRescue;
        private const int SingleCellWidth = 1, CompleteMoatOperation = 2;
        private delegate long MoatBrush(IntPtr manager, int issuer, int packedTile, int y, int width, int flags, int operation, byte auxiliary);

        private static MoatBrush ResolveMoatBrush()
        {
            var owner = typeof(GameTileManagerAPI).Assembly.GetType("SHCDESE.Detours.BulkMapEditorDetours", true);
            var method = owner.GetMethod("c_game_editor_brush_set_tiletype_hook_impl", BindingFlags.Static | BindingFlags.Public,
                null, new[] { typeof(IntPtr), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(int), typeof(byte) }, null);
            Runner.Require(method?.ReturnType == typeof(long), "the installed Extender's single-cell brush signature is unavailable");
            return (MoatBrush)Delegate.CreateDelegate(typeof(MoatBrush), method);
        }

        private static void CompleteMoat(MoatBrush brush, int player, int tile, int y, int width = SingleCellWidth) =>
            brush(GameTileManagerAPI.Instance.GetTileManager(), player, tile, y, width, unchecked((int)TilePropertyFlag.IsMoat),
                CompleteMoatOperation, 0);

        private static void RegisterMoatRescueMp()
        {
            Runner.Register("MoatRescue.Arm", _ => ArmMoatRescue(false, false));
            Runner.Register("MoatRescue.ArmResync", step => ArmMoatRescue(true, step.Arg(0, "") == "transfer"));
            Runner.Register("MoatRescue.Observe", ObserveMoatRescue);
            RegisterPeasantMoat();
            RegisterMillerMoat();
        }

        private static IEnumerable<Wait> ArmMoatRescue(bool testRepair, bool forceTransfer)
        {
            int player = 0;
            yield return new Until("published Cyclades fixture", () => MatchIsolatedWallLobby(out player, out _));
            moatRescue = new MoatRescueProbe(player, testRepair, forceTransfer);
            moatRescue.Arm();
        }

        private static IEnumerable<Wait> ObserveMoatRescue(Step step)
        {
            var probe = moatRescue ?? throw new StepFailure("the moat rescue observer is unavailable");
            try { yield return new Until("the standing soldier's native escape and settled bank occupancy", () => probe.Done); }
            finally { probe.Disarm(); }
            probe.Check();
        }

        private sealed unsafe partial class MoatRescueProbe : IWorldMutationObserver, IWorldMutationInvocation,
            IUnitMoveObserver, IUnitMoveInvocation
        {
            private const string Registration = "standing-soldier-moat-mp";
            private const string RescueOwner = "BugfixesAndQoL_Serp";
            // Just north of the qualified AIV wall field and within the same AI keep's moat range.
            private const int X = IsolatedWallX, Y = IsolatedWallY - 1;
            private const eChimps Type = eChimps.CHIMP_TYPE_SPEARMAN;
            private readonly int player;
            private readonly bool testRepair;
            private int SpawnTick => testRepair ? 2001 : 120;
            private int BrushTick => testRepair ? 2005 : 124;
            private int FinalTick => testRepair ? 2280 : 400;
            private MoatBrush brush;
            private UnitRelocationPolicyRegistration relocation;
            private string fault;
            private bool active, completedBrush, passed;
            private int source, id, tribe, target, moveTick, calls, relocated;
            private uint global, tribeGlobal, hp;
            private long session, nativeResult;

            internal MoatRescueProbe(int player, bool testRepair, bool forceTransfer)
            {
                this.player = player;
                this.testRepair = testRepair;
                this.forceTransfer = forceTransfer;
            }
            internal bool Done => Volatile.Read(ref fault) != null || Volatile.Read(ref passed);
            private bool Active => Volatile.Read(ref active) && !Done;
            internal void Check() => Runner.Require(Volatile.Read(ref passed), Volatile.Read(ref fault) ?? "the moat probe was interrupted");
            internal void Disarm() { Volatile.Write(ref active, false); relocation.SetEnabled(false); }

            internal void Arm()
            {
                brush = ResolveMoatBrush();
                if (testRepair) PrepareRepair();
                Runner.Require((WorldMutationEvents.AvailableSources & WorldMutationSource.EditorTileType) != 0,
                    "the native brush observer is unavailable");
                Runner.Require(WorldMutationEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, this, out string reason,
                    sources: WorldMutationSource.EditorTileType, enabled: () => Active), reason);
                Runner.Require(UnitMoveEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, this, out reason, enabled: () => Active), reason);
                Runner.Require(UnitRelocationService.TryRegisterPolicy(UiAcceptancePlugin.Guid, Registration, Type, ObserveRelocation,
                    out relocation, out reason), reason);
                Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, OnTick, out reason), reason);
                relocation.SetEnabled(true);
                Volatile.Write(ref active, true);
            }

            private void OnTick(int tick)
            {
                if (!Active) return;
                try
                {
                    if (testRepair && tick == RepairInjectionTick) QueueRepair();
                    if (tick == SpawnTick) Spawn();
                    if (tick == BrushTick)
                    {
                        CompleteMoat(brush, player, source, Y);
                        if (!Done) Runner.Require(completedBrush && calls == 0, "the native brush did not complete before deferred recovery");
                    }
                    if (tick == FinalTick) Settle(tick);
                }
                catch (Exception error) { Volatile.Write(ref fault, $"tick {tick}: {error.Message}"); }
            }

            private void Spawn()
            {
                var mission = UiAcceptancePlugin.Missions.Current;
                Runner.Require(mission?.Mode.IsRealMultiplayer == true && GamePlayerManagerAPI.Instance.IsAIPlayer(player),
                    "the separate test soldier requires the qualified AI in real multiplayer");
                session = mission.SessionId;
                var tiles = GameTileManagerAPI.Instance;
                source = tiles.GetTileId(X, Y);
                Runner.Require(tiles.IsTileWalkableAndUnoccupied(source) && tiles.GetTileBuildingId(source) == 0 &&
                    !tiles.HasTilePropertyFlag(source, TilePropertyFlag.IsMoat | TilePropertyFlag.PlannedMoat),
                    "the moat source must begin as empty ordinary terrain");
                id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(player, player, X, Y, tiles.GetTileHeight(source), Type));
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    (UnitAccess.IsReallyAlive(unit) || unit->r_AliveState == AliveState.NeedsInit) &&
                    unit->r_GlobalId != 0 && unit->r_CurrentPositionTileId == source && tiles.GetTileUnitId(source) == id,
                    "the native spearman spawn was not registered on the moat source");
                var tribes = GameTribeManagerAPI.Instance;
                if (unit->r_TribeId > 0) tribes.UnassignUnit(unit->r_TribeId, id);
                tribe = checked((int)tribes.Create(player, false));
                Runner.Require(tribes.AssignUnit(tribe, id), "the soldier could not join its dedicated idle tribe");
                Runner.Require(tribes.TryGetTribeById(tribe, out GameTribe* group) && group != null && group->r_GlobalId != 0,
                    "the dedicated idle tribe could not be verified");
                global = unit->r_GlobalId;
                hp = unit->r_CurrentHealth;
                tribeGlobal = group->r_GlobalId;
            }

            private GameUnit* ReadActor()
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    unit->r_GlobalId == global && unit->r_UnitChimp == Type && unit->r_ControllableForPlayerId == player &&
                    unit->r_CurrentHealth == hp && unit->r_TribeId == tribe &&
                    GameTribeManagerAPI.Instance.TryGetTribeById(tribe, out GameTribe* group) && group->r_GlobalId == tribeGlobal,
                    "the rescued soldier did not retain its original identity, health and tribe");
                return unit;
            }

            private void RequireIdleSource(bool originalTarget = true)
            {
                var unit = ReadActor();
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(unit->r_CurrentPositionTileId == source && unit->r_CurrentTilePositionX == X &&
                    unit->r_CurrentTilePositionY == Y && unit->r_NextTilePositionX2 == X && unit->r_NextTilePositionY2 == Y &&
                    (!originalTarget || (unit->r_TargetTilePositionX2 == X && unit->r_TargetTilePositionY2 == Y)) &&
                    unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == 8 &&
                    unit->r_InterestingTodo4MaybeRandomPathing == 0 && tiles.GetTileUnitId(source) == id,
                    $"the soldier is not the sole idle occupant: current={unit->r_CurrentPositionTileId} source={source} " +
                    $"next=({unit->r_NextTilePositionX2},{unit->r_NextTilePositionY2}) head={tiles.GetTileUnitId(source)} " +
                    $"flags={unit->r_PathPlanStateBitFlags} substep={unit->r_MovementSubstep}");
            }

            IWorldMutationInvocation IWorldMutationObserver.TryBegin(WorldMutationContext context)
            {
                // This native entry puts the issuer at argument 1 and the width at argument 4.
                if (context.SessionId != session || context.TileId != source || context.GetArgument(4) != SingleCellWidth ||
                    !SimulationTickEvents.TryGetCurrentTick(out int tick) || tick != BrushTick) return null;
                try
                {
                    RequireIdleSource();
                    return this;
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); return null; }
            }

            void IWorldMutationObserver.OnBatchCompleted(WorldMutationBatchCompletion completion) { }

            void IWorldMutationInvocation.Complete(WorldMutationCompletion completion)
            {
                try
                {
                    var tiles = GameTileManagerAPI.Instance;
                    RequireIdleSource();
                    Runner.Require(completion.OriginalInvoked && completion.OriginalReturned &&
                        tiles.HasTilePropertyFlag(source, TilePropertyFlag.IsMoat) &&
                        !tiles.HasTilePropertyFlag(source, TilePropertyFlag.PlannedMoat) && tiles.GetTileHeight(source) == 0,
                        "the native width-one placement did not finish the moat under the standing soldier");
                    completedBrush = true;
                    AcceptLog.Info($"MP_MOAT_RESCUE_COMPLETED tick={BrushTick} tile={source} unit={id}/{global}");
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            IUnitMoveInvocation IUnitMoveObserver.TryBegin(UnitMoveContext context) =>
                context.SessionId == session && context.UnitId == id && context.OriginOwnerGuid == RescueOwner ? this : null;

            void IUnitMoveInvocation.Complete(UnitMoveCompletion completion)
            {
                try
                {
                    ++calls;
                    RequireOutsideRepair();
                    var tiles = GameTileManagerAPI.Instance;
                    target = tiles.GetTileId(completion.Context.X, completion.Context.Y);
                    nativeResult = completion.NativeResult;
                    Runner.Require(calls == 1 && completedBrush && completion.NativeInvoked && completion.NativeReturned &&
                        completion.IsCurrentWorld && (nativeResult == 1 || nativeResult == 0) && target != source &&
                        !tiles.HasTilePropertyFlag(target, TilePropertyFlag.IsMoat) &&
                        SimulationTickEvents.TryGetCurrentTick(out moveTick) && moveTick > BrushTick,
                        "the escape must be a single deferred native move to a land tile");
                    if (nativeResult == 0) RequireIdleSource(originalTarget: false);
                    AcceptLog.Info($"MP_MOAT_RESCUE_MOVE tick={moveTick} unit={id}/{global} bank={target} nativeResult={nativeResult}");
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            private bool ObserveRelocation(UnitRelocationContext context)
            {
                if (!Active || context.UnitId != id || context.GlobalId != global) return false;
                ++relocated;
                if (testRepair && APIShared.Multiplayer.MultiplayerResyncEvents.IsInProgress)
                    Volatile.Write(ref fault, "the soldier was relocated during native repair");
                if (context.OriginOwnerGuid != RescueOwner || calls != 1 || nativeResult != 0 ||
                    GameTileManagerAPI.Instance.GetTileId(context.TargetX, context.TargetY) != target)
                    Volatile.Write(ref fault, "an unexpected or duplicated move attempted to relocate the soldier");
                return false;
            }

            private void Settle(int tick)
            {
                if (testRepair) VerifyRepair();
                var unit = ReadActor();
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(completedBrush && calls == 1 && relocated == (nativeResult == 0 ? 1 : 0) &&
                    unit->r_CurrentPositionTileId == target && tiles.GetTileId(unit->r_NextTilePositionX2, unit->r_NextTilePositionY2) == target &&
                    unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == 8 &&
                    unit->r_InterestingTodo4MaybeRandomPathing == 0 && tiles.GetTileUnitId(target) == id &&
                    tiles.GetTileUnitId(source) == 0 && tiles.HasTilePropertyFlag(source, TilePropertyFlag.IsMoat),
                    $"the soldier did not settle on the bank: source={source} current={unit->r_CurrentPositionTileId} target={target} calls={calls} nativeResult={nativeResult} relocated={relocated}");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=standing-moat-rescue " +
                    $"source={source} bank={target} unit={id}/{global} tribe={tribe}/{tribeGlobal} hp={hp} brushTick={BrushTick} " +
                    $"moveTick={moveTick} nativeResult={nativeResult} moves={calls} relocations={relocated} sourceCount=0 bankCount=1");
                Volatile.Write(ref passed, true);
            }
        }
    }
}
