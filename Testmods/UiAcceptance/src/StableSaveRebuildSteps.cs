using System;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using APIShared.WorldMutations;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private sealed unsafe class StableRebuildEvidence : IWorldMutationObserver, IWorldMutationInvocation,
            IAivBuildStepObserver, IAivBuildStepInvocation
        {
            private const string Registration = "cyclades-stable-rebuild";
            private const int RemovalOffset = 320, RebuildDeadline = 1800, SurvivalTicks = 240;
            private const eGoods Wood = eGoods.STORED_WOOD_PLANKS;
            private const eStructs Stable = eStructs.STRUCT_STABLES;
            private readonly int player;
            private long session;
            private int anchor, tile, oldId, markTick, removalTick, buildTick;
            private uint oldGlobal, newGlobal;
            private int woodCost, goldCost, woodBefore, goldBefore, keepPcl, stablePcl;
            private AivBuildStepState beforeState;
            private string digest, fault;
            private bool passed;

            internal StableRebuildEvidence(int player) { this.player = player; }
            internal bool Done => Volatile.Read(ref fault) != null || Volatile.Read(ref passed);
            internal void Check() => Runner.Require(Volatile.Read(ref passed), Volatile.Read(ref fault) ?? "the stall rebuild did not settle");

            internal void Register()
            {
                Runner.Require((WorldMutationEvents.AvailableSources & WorldMutationSource.BuildingRemoval) != 0,
                    "the terminal building-removal observer is unavailable");
                Runner.Require(WorldMutationEvents.TryRegister(UiAcceptancePlugin.Guid, Registration, this, out string reason,
                    sources: WorldMutationSource.BuildingRemoval, enabled: () => markTick != 0 && removalTick == 0 && !Done), reason);
                Runner.Require(ApiShared.ForMod(UiAcceptancePlugin.Guid).TryGetAivBuildStep(out var aiv, out var diagnostic), diagnostic?.Reason);
                Runner.Require(aiv.TryRegisterObserver(Registration, this, out diagnostic), diagnostic?.Reason);
            }

            internal void Bind(long session, int anchor, int tile, int originalId, uint originalGlobal, string digest)
            {
                this.session = session;
                this.anchor = anchor;
                this.tile = tile;
                this.digest = digest;
                oldId = originalId;
                oldGlobal = originalGlobal;
            }

            internal void OnTick(int tick)
            {
                if (Done || UiAcceptancePlugin.Missions.Current?.SessionId != session ||
                    !SimulationClock.TryGetElapsedTicks(anchor, tick, out int elapsed)) return;
                try
                {
                    if (elapsed == RemovalOffset) MarkForRemoval(tick);
                    if (newGlobal != 0 && SimulationClock.TryGetElapsedTicks(buildTick, tick, out int age) && age == SurvivalTicks)
                    {
                        var stable = ReadStall(GameTileManagerAPI.Instance.GetTileBuildingId(tile));
                        Runner.Require(stable->r_GlobalId == newGlobal && stable->r_AliveState == AliveState.IsAlive,
                            "the replacement stall did not survive the simulation");
                        AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=cyclades-stable-rebuilt " +
                            $"ai={player} tile={tile} oldGlobal={oldGlobal} newGlobal={newGlobal} markTick={markTick} removalTick={removalTick} " +
                            $"buildTick={buildTick} frame={StableFrame} entryState={beforeState} keepPcl={keepPcl} stablePcl={stablePcl} " +
                            $"paidWood={woodCost} paidGold={goldCost} digest={digest}");
                        Volatile.Write(ref passed, true);
                    }
                    else if (elapsed == RebuildDeadline && newGlobal == 0)
                        throw new StepFailure($"no paid replacement after scripted stall loss (mark={markTick}, removal={removalTick})");
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            private void MarkForRemoval(int tick)
            {
                var tiles = GameTileManagerAPI.Instance;
                var stall = ReadStall(oldId);
                Runner.Require(tiles.GetTileBuildingId(tile) == oldId && stall->r_GlobalId == oldGlobal &&
                    stall->r_AliveState == AliveState.IsAlive, "the exact loaded stall is no longer alive at the removal tick");
                var buildings = GameBuildingManagerAPI.Instance;
                var players = GamePlayerManagerAPI.Instance;
                woodCost = buildings.GetWoodCost(Stable);
                goldCost = buildings.GetGoldCost(Stable);
                Runner.Require(woodCost > 0 && goldCost > 0, "the configured stall must require wood and gold");
                int wood = players.GetGoodAmount(player, Wood);
                if (wood < woodCost)
                    Runner.Require(players.TryAddGood(player, Wood, woodCost - wood), "could not supply wood to the real stockpile");
                if (players.GetPlayerGold(player) < goldCost)
                    Runner.Require(players.SetPlayerGold(player, goldCost), "could not supply the AI's rebuilding gold");
                Runner.Require(buildings.DeleteBuildingSafe(oldId), "the game rejected scripted stall removal");
                markTick = tick;
                AcceptLog.Info($"AI_STABLE_REBUILD_MARK tick={tick} id={oldId}/{oldGlobal} requiredWood={woodCost} requiredGold={goldCost}");
            }

            IWorldMutationInvocation IWorldMutationObserver.TryBegin(WorldMutationContext context) =>
                context.SessionId == session && context.ObjectId == oldId ? this : null;

            void IWorldMutationObserver.OnBatchCompleted(WorldMutationBatchCompletion completion) { }

            void IWorldMutationInvocation.Complete(WorldMutationCompletion completion)
            {
                try
                {
                    Runner.Require(completion.TryGetRemovedActor(out var removed) && removed.GlobalId == oldGlobal &&
                        removed.Owner == player && removed.NativeType == (int)Stable &&
                        SimulationTickEvents.TryGetCurrentTick(out removalTick), "the terminal removal did not clear the exact loaded stall");
                    AcceptLog.Info($"AI_STABLE_REBUILD_REMOVED tick={removalTick} id={oldId}/{oldGlobal}");
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            IAivBuildStepInvocation IAivBuildStepObserver.TryBegin(AivBuildStepContext context)
            {
                if (Done || removalTick == 0 || newGlobal != 0 || context.PlayerId != player ||
                    context.FrameIndex != StableFrame || context.RestrictedMode != 0 || context.FreeOrForced != 0 ||
                    UiAcceptancePlugin.Missions.Current?.SessionId != session) return null;
                try
                {
                    var frame = ReadStableFrame(player);
                    Runner.Require(frame.BuildingType == eMappers.MAPPER_STABLES && frame.MapTileIdOrBufferIndex == tile &&
                        (frame.State == AivBuildStepState.Built || frame.State == AivBuildStepState.RetryPending),
                        "the ordinary AIV build did not target the missing stall frame");
                    RequireEmptyStableFootprint(GameTileManagerAPI.Instance);
                    (keepPcl, stablePcl) = ReadIsolatedStableComponents(player, tile);
                    beforeState = frame.State;
                    var players = GamePlayerManagerAPI.Instance;
                    woodBefore = players.GetGoodAmount(player, Wood);
                    goldBefore = players.GetPlayerGold(player);
                    Runner.Require(woodBefore >= woodCost && goldBefore >= goldCost, "the AI lacks the real stall construction costs");
                    return this;
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); return null; }
            }

            void IAivBuildStepInvocation.Complete(AivBuildStepCompletion completion)
            {
                try
                {
                    Runner.Require(completion.VanillaCompleted, "the ordinary AIV stall call did not complete");
                    if (completion.VanillaResult <= 0) return;
                    var stable = ReadStall(GameTileManagerAPI.Instance.GetTileBuildingId(tile));
                    var players = GamePlayerManagerAPI.Instance;
                    Runner.Require(stable->r_GlobalId != oldGlobal && ReadStableFrame(player).State == AivBuildStepState.Built &&
                        woodBefore - players.GetGoodAmount(player, Wood) == woodCost &&
                        goldBefore - players.GetPlayerGold(player) == goldCost &&
                        SimulationTickEvents.TryGetCurrentTick(out buildTick), "the replacement identity, native frame or payment was incorrect");
                    newGlobal = stable->r_GlobalId;
                    AcceptLog.Info($"AI_STABLE_REBUILD_PLACED tick={buildTick} old={oldGlobal} new={newGlobal} stock={woodBefore}/{goldBefore}");
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            private GameBuilding* ReadStall(int id)
            {
                Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* stable, out _) &&
                    stable->r_GlobalId != 0 && stable->r_PlayerIdOwner == player && stable->r_BuildingType == Stable &&
                    stable->r_TilePositionXBegin == StableX && stable->r_TilePositionYBegin == StableY,
                    "the observed building does not match the fixed stall");
                return stable;
            }
        }
    }
}
