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

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private static PeasantMoatProbe peasantMoat;

        private static void RegisterPeasantMoat()
        {
            Runner.Register("PeasantMoat.Arm", _ => GameSteps.Do(() =>
            {
                var probe = new PeasantMoatProbe();
                probe.Arm();
                peasantMoat = probe;
            }));
            Runner.Register("PeasantMoat.Observe", ObservePeasantMoat);
        }

        private static IEnumerable<Wait> ObservePeasantMoat(Step step)
        {
            var probe = peasantMoat ?? throw new StepFailure("the peasant removal observer is unavailable");
            try { yield return new Until("natural peasant marked and removed by the ordinary simulation", () => probe.Done); }
            finally { probe.Disarm(); }
            probe.Check();
        }

        private sealed unsafe class PeasantMoatProbe : IWorldMutationObserver, IWorldMutationInvocation
        {
            private const string Registration = "natural-peasant-moat-mp";
            private const int Owner = 1, SetupTick = 408, CensusPeriod = 12, AcquireDeadline = 1800, VerifyAge = 48;
            private const ushort UnassignedPeasantState = 8;
            private const eChimps Type = eChimps.CHIMP_TYPE_PEASANT;
            private readonly MoatBrush brush = ResolveMoatBrush();
            private UnitRelocationPolicyRegistration relocation;
            private object observer;
            private PropertyInfo removals, rescues;
            private string fault;
            private bool active, passed;
            private (int X, int Y) source;
            private int tile, id, brushTick, removedTick, recoveryRelocations;
            private uint global;
            private long session, previousRemovals, previousRescues;

            private bool Active => Volatile.Read(ref active) && !Done;
            internal bool Done => Volatile.Read(ref fault) != null || Volatile.Read(ref passed);
            internal void Check() => Runner.Require(Volatile.Read(ref passed), Volatile.Read(ref fault) ?? "the peasant probe was interrupted");
            internal void Disarm() { Volatile.Write(ref active, false); relocation.SetEnabled(false); }

            internal void Arm()
            {
                var feature = GameSteps.ResolveStatic("BugfixesAndQoL.TrappedUnitRescue.TrappedUnitRescueFeature::processOwner");
                observer = GameSteps.Read(feature.GetType(), feature, "GeneralObserver", BindingFlags.Instance);
                var observerType = observer?.GetType();
                removals = observerType?.GetProperty("RemovalCount", BindingFlags.Instance | BindingFlags.NonPublic);
                rescues = observerType?.GetProperty("RescueCount", BindingFlags.Instance | BindingFlags.NonPublic);
                Runner.Require(removals?.PropertyType == typeof(long) && rescues?.PropertyType == typeof(long),
                    "the production removal and rescue counts are unavailable");
                Runner.Require((WorldMutationEvents.AvailableSources & WorldMutationSource.UnitRemoval) != 0,
                    "the terminal native unit-removal observer is unavailable");
                Runner.Require(WorldMutationEvents.TryRegister(FrameworkPlugin.Guid, Registration, this, out string reason,
                    sources: WorldMutationSource.UnitRemoval, enabled: () => Active && brushTick != 0), reason);
                Runner.Require(UnitRelocationService.TryRegisterPolicy(FrameworkPlugin.Guid, Registration, Type, ObserveRelocation,
                    out relocation, out reason), reason);
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, Registration, OnTick, out reason), reason);
                relocation.SetEnabled(true);
                Volatile.Write(ref active, true);
            }

            private void OnTick(int tick)
            {
                if (!Active) return;
                try
                {
                    if (tick == SetupTick) Prepare();
                    if (session == 0 || FrameworkPlugin.Missions.Current?.SessionId != session) return;
                    if (brushTick == 0 && tick > SetupTick && tick % CensusPeriod == 0) TryPlacePeasant(tick);
                    if (brushTick == 0 && tick == AcquireDeadline) throw new StepFailure("no naturally settled, unassigned peasant was available");
                    if (brushTick != 0 && tick == brushTick + VerifyAge) Verify(tick);
                }
                catch (Exception error) { Volatile.Write(ref fault, $"tick {tick}: {error.Message}"); }
            }

            private void Prepare()
            {
                var mission = FrameworkPlugin.Missions.Current;
                Runner.Require(mission?.Mode.IsRealMultiplayer == true && !GamePlayerManagerAPI.Instance.IsAIPlayer(Owner) &&
                    (mission.LocalPlayerId == Owner) == mission.IsHost, "the native fixture needs the fixed human host slot");
                session = mission.SessionId;
                var keep = PairedResyncSteps.KeepPosition(Owner);
                var tiles = GameTileManagerAPI.Instance;
                var buildings = GameBuildingManagerAPI.Instance;
                int range = buildings.GetKeepProximityRange(tiles.GetCurrentMapSize());
                bool InRange((int X, int Y) point) => Math.Max(Math.Abs(point.X - keep.X), Math.Abs(point.Y - keep.Y)) < range;
                var house = PairedResyncSteps.FindPadMatching(keep, point => InRange(point) && PairedResyncSteps.IsClearPad(point, grass: false));
                Runner.Require(house.HasValue, "the native hovel footprint is unavailable");
                var home = house.GetValueOrDefault();
                var ground = PairedResyncSteps.FindPadMatching(keep, point => InRange(point) &&
                    Math.Max(Math.Abs(point.X - home.X), Math.Abs(point.Y - home.Y)) > 6 &&
                    PairedResyncSteps.IsClearPad(point, grass: false) && tiles.GetTileHeight(tiles.GetTileId(point.X, point.Y)) < 13);
                Runner.Require(ground.HasValue, "the ordinary moat fixture is unavailable within keep range");
                source = ground.GetValueOrDefault();
                tile = tiles.GetTileId(source.X, source.Y);
                var mapper = eMappers.MAPPER_HOVEL;
                buildings.CreatePrefab(Owner, home.X, home.Y, mapper, BuildingScales.GetScale(mapper), WorldActions.AutomaticSpriteVariation, true);
                int homeId = tiles.GetTileBuildingId(tiles.GetTileId(home.X, home.Y));
                Runner.Require(BuildingAccess.TryGetById(homeId, out GameBuilding* hovel, out _) &&
                    hovel->r_PlayerIdOwner == Owner && hovel->r_BuildingType == eStructs.STRUCT_HOVEL, "the natural population fixture hovel was not built");
                AcceptLog.Info($"MP_PEASANT_MOAT_SETUP tick={SetupTick} player={Owner} hovel={homeId}/{hovel->r_GlobalId} site=({source.X},{source.Y}) tile={tile}");
            }

            private static bool IsUnassignedPeasant(GameUnit* unit) =>
                UnitAccess.IsReallyAlive(unit) && unit->r_UnitChimp == Type && unit->r_ControllableForPlayerId == Owner &&
                unit->r_AIState == UnassignedPeasantState && unit->r_PathPlanStateBitFlags == 0 &&
                unit->r_MovementSubstep == 8 && unchecked((ushort)unit->N000001D8) == 0 &&
                unit->N0000011E == 0 && unit->N0000026E == 0;

            private void TryPlacePeasant(int tick)
            {
                foreach (int candidate in UnitAccess.GetAllReallyAliveUnits())
                {
                    if (!UnitAccess.TryGetById(candidate, out GameUnit* unit, out _) || !IsUnassignedPeasant(unit)) continue;
                    var tiles = GameTileManagerAPI.Instance;
                    if (!tiles.IsTileWalkableAndUnoccupied(tile) || tiles.GetTileBuildingId(tile) != 0 ||
                        tiles.GetTileVegetationId(tile) != 0 || tiles.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand) return;
                    Runner.Require(WorldMutationEvents.TryGetCurrentWorld(out long current, out long generation) && current == session,
                        "the native world changed before peasant positioning");
                    id = candidate;
                    global = unit->r_GlobalId;
                    var request = new UnitRelocationRequest(session, generation, id, global, Type, Owner, source.X, source.Y);
                    Runner.Require(UnitRelocationService.TryRelocate(FrameworkPlugin.Guid, request, out var result, out string why),
                        $"fixture positioning was refused: {result.Status} {why}");
                    Runner.Require(unit->r_GlobalId == global && IsUnassignedPeasant(unit) && unit->r_CurrentPositionTileId == tile &&
                        tiles.GetTileUnitId(tile) == id && unit->r_InterestingTodo4MaybeRandomPathing == 0,
                        "the natural peasant is not the sole idle occupant of the verified site");
                    previousRemovals = (long)removals.GetValue(observer);
                    previousRescues = (long)rescues.GetValue(observer);
                    brushTick = tick;
                    CompleteMoat(brush, Owner, tile, source.Y);
                    Runner.Require(tiles.HasTilePropertyFlag(tile, TilePropertyFlag.IsMoat) &&
                        !tiles.HasTilePropertyFlag(tile, TilePropertyFlag.PlannedMoat) && tiles.GetTileHeight(tile) == 0 &&
                        IsUnassignedPeasant(unit) && unit->r_GlobalId == global && tiles.GetTileUnitId(tile) == id,
                        "the native brush did not form a completed moat under the unchanged peasant");
                    AcceptLog.Info($"MP_PEASANT_MOAT_BRUSH tick={tick} player={Owner} tile={tile} peasant={id}/{global}");
                    return;
                }
            }

            IWorldMutationInvocation IWorldMutationObserver.TryBegin(WorldMutationContext context)
            {
                if (context.SessionId != session || context.ObjectId != id) return null;
                try
                {
                    Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit->r_GlobalId == global &&
                        unit->r_AliveState == AliveState.MarkedForDeletion && SimulationTickEvents.TryGetCurrentTick(out int mark) && mark > brushTick,
                        "the terminal removal did not receive the exact marked lifetime after the brush");
                    return this;
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); return null; }
            }

            void IWorldMutationObserver.OnBatchCompleted(WorldMutationBatchCompletion completion) { }

            void IWorldMutationInvocation.Complete(WorldMutationCompletion completion)
            {
                try
                {
                    Runner.Require(removedTick == 0 && completion.TryGetRemovedActor(out var removed) && removed.GlobalId == global &&
                        removed.Owner == Owner && removed.NativeType == (int)Type && SimulationTickEvents.TryGetCurrentTick(out removedTick),
                        "the native removal did not retire the marked original peasant exactly once");
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            private bool ObserveRelocation(UnitRelocationContext context)
            {
                if (brushTick != 0 && context.UnitId == id && context.GlobalId == global) ++recoveryRelocations;
                return false;
            }

            private void Verify(int tick)
            {
                Runner.Require(removedTick > brushTick && (!UnitAccess.TryGetById(id, out GameUnit* current, out _) || current->r_GlobalId != global) &&
                    GameTileManagerAPI.Instance.GetTileUnitId(tile) == 0 && recoveryRelocations == 0 &&
                    (long)removals.GetValue(observer) == previousRemovals + 1 && (long)rescues.GetValue(observer) == previousRescues,
                    "expected one production removal, natural terminal cleanup, clean occupancy and no recovery relocation");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=natural-peasant-moat-removal " +
                    $"player={Owner} unit={id}/{global} tile={tile} brushTick={brushTick} removalTick={removedTick} removals=1 relocations=0 occupancy=0");
                Volatile.Write(ref passed, true);
            }
        }
    }
}
