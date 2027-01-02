using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Economy;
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
        private static MillerMoatProbe millerMoat;

        private static void RegisterMillerMoat()
        {
            Runner.Register("MillerMoat.Arm", _ => GameSteps.Do(() =>
            {
                var probe = new MillerMoatProbe();
                probe.Arm();
                millerMoat = probe;
            }));
            Runner.Register("MillerMoat.Observe", ObserveMillerMoat);
        }

        private static IEnumerable<Wait> ObserveMillerMoat(Step step)
        {
            var probe = millerMoat ?? throw new StepFailure("the miller removal observer is unavailable");
            try { yield return new Until("removal of the flour carrier and natural staffing of the same mill slot", () => probe.Done); }
            finally { probe.Disarm(); }
            probe.Check();
        }

        private sealed unsafe class MillerMoatProbe : IWorldMutationObserver, IWorldMutationInvocation
        {
            private const string Registration = "carrying-miller-moat-mp";
            private const int Owner = 1, SetupTick = 500, FindDeadline = 3200, ReplacementWindow = 3200, Width = 2;
            private const ushort DeliveringFlour = 8;
            private const eChimps Type = eChimps.CHIMP_TYPE_MILLER;
            private const eGoods Wheat = eGoods.STORED_RAW_WHEAT, Flour = eGoods.STORED_FLOUR;
            private readonly MoatBrush brush = ResolveMoatBrush();
            private readonly List<int> stockyards = new List<int>();
            private UnitRelocationPolicyRegistration relocation;
            private long session;
            private int mill, worker, workerSlot, currentTile, nextTile, cargo, paintTick, removedTick, relocations;
            private uint millGlobal, workerGlobal;
            private (int X, int Y) keep;
            private int keepRange, stockExtensions;
            private (int Wheat, int Flour) initialStock, stockAtPaint;
            private string fault;
            private bool active, passed, vacated;
            private bool Active => Volatile.Read(ref active) && !Done;
            internal bool Done => Volatile.Read(ref fault) != null || Volatile.Read(ref passed);
            internal void Check() => Runner.Require(Volatile.Read(ref passed), Volatile.Read(ref fault) ?? "the miller removal was interrupted");
            internal void Disarm() { Volatile.Write(ref active, false); relocation.SetEnabled(false); }

            internal void Arm()
            {
                Runner.Require((WorldMutationEvents.AvailableSources & WorldMutationSource.UnitRemoval) != 0,
                    "the terminal native unit-removal observer is unavailable");
                Runner.Require(WorldMutationEvents.TryRegister(FrameworkPlugin.Guid, Registration, this, out string reason,
                    sources: WorldMutationSource.UnitRemoval, enabled: () => Active && paintTick != 0), reason);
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
                    if (tick == SetupTick) Bind();
                    if (session == 0 || FrameworkPlugin.Missions.Current?.SessionId != session) return;
                    if (mill == 0)
                    {
                        Prepare(tick);
                        return;
                    }
                    if (paintTick == 0)
                    {
                        if (tick > SetupTick) FindCarryingWorker(tick);
                        if (tick == FindDeadline && paintTick == 0)
                            throw new StepFailure($"no real flour delivery crossed a clear moat footprint; initial={initialStock}, now={ReadStock()}");
                    }
                    else
                    {
                        ObserveCleanup(tick);
                        if (tick == paintTick + ReplacementWindow && !Done)
                            throw new StepFailure($"the exact mill slot did not receive a natural replacement; removedTick={removedTick} vacated={vacated}");
                    }
                }
                catch (Exception error) { Volatile.Write(ref fault, $"tick {tick}: {error.Message}"); }
            }

            private void Bind()
            {
                var mission = FrameworkPlugin.Missions.Current;
                Runner.Require(mission?.Mode.IsRealMultiplayer == true && (mission.LocalPlayerId == Owner) == mission.IsHost,
                    "the native mill fixture needs the fixed human host slot");
                session = mission.SessionId;
            }

            private void Prepare(int tick)
            {
                var tiles = GameTileManagerAPI.Instance;
                var buildings = GameBuildingManagerAPI.Instance;
                var players = GamePlayerManagerAPI.Instance;
                var pathing = GamePathingManagerAPI.Instance;
                keep = PairedResyncSteps.KeepPosition(Owner);
                keepRange = buildings.GetKeepProximityRange(tiles.GetCurrentMapSize());
                Runner.Require(AllyTransfers.TryGetCapacity(Owner, Wheat, out var wheatCapacity, out string why), why);
                Runner.Require(AllyTransfers.TryGetCapacity(Owner, Flour, out var flourCapacity, out why), why);
                if (wheatCapacity.FreeAmount < 2 || flourCapacity.FreeAmount < 2)
                {
                    Runner.Require(stockExtensions < 2, "the native stockpile still has no space for the fixture");
                    Runner.Require(WorkerProductionSteps.TryExtendStockpile(Owner, out int x, out int y, out int anchor, out _),
                        "the full stockpile has no legal native extension");
                    ++stockExtensions;
                    AcceptLog.Info($"MP_MILLER_MOAT_STOCK_EXTENDED tick={tick} anchor={anchor} at=({x},{y})");
                    return; // Newly created records are measured after their native initialization.
                }
                var yards = new List<int>();
                buildings.GetAllBuildings(yards, AliveState.IsAlive, eStructs.STRUCT_GOODS_YARD);
                foreach (int candidate in yards)
                    if (BuildingAccess.TryGetById(candidate, out GameBuilding* yard, out _) && yard->r_PlayerIdOwner == Owner)
                        stockyards.Add(candidate);
                stockyards.Sort();
                Runner.Require(stockyards.Count != 0, "the fixed human slot needs a physical stockpile");
                Runner.Require(BuildingAccess.TryGetById(stockyards[0], out GameBuilding* first, out _), "the first stockpile is unavailable");
                var origin = ((int)first->r_TilePositionXBegin, (int)first->r_TilePositionYBegin);
                int component = pathing.GetPathComponentIdByTileId(tiles.GetTileId(origin.Item1 + 6, origin.Item2));
                Runner.Require(component > 0, "the initial stockpile has no adjacent path component");
                var position = PairedResyncSteps.FindPadMatching(origin, point =>
                    Math.Max(Math.Abs(point.X - origin.Item1), Math.Abs(point.Y - origin.Item2)) >= 18 &&
                    InRange(point.X, point.Y) && PairedResyncSteps.IsClearPad(point, grass: false) &&
                    pathing.GetPathComponentIdByTileId(tiles.GetTileId(point.X, point.Y)) == component);
                Runner.Require(position.HasValue, "the fixed mill needs a clear route to the stockpile");
                var site = position.GetValueOrDefault();
                var mapper = eMappers.MAPPER_MILL;
                buildings.CreatePrefab(Owner, site.X, site.Y, mapper, BuildingScales.GetScale(mapper), WorldActions.AutomaticSpriteVariation, true);
                mill = tiles.GetTileBuildingId(tiles.GetTileId(site.X, site.Y));
                Runner.Require(BuildingAccess.TryGetById(mill, out GameBuilding* created, out _) &&
                    created->r_BuildingType == eStructs.STRUCT_MILL && created->r_PlayerIdOwner == Owner,
                    "the mill was not built by the normal native prefab path");
                millGlobal = created->r_GlobalId;
                if (players.GetGoodAmount(Owner, Wheat) == 0)
                    Runner.Require(players.TryAddGood(Owner, Wheat, 1), "the stockpile could not receive one real wheat input");
                initialStock = ReadStock();
                Runner.Require(initialStock.Wheat >= 1, "there is no physical wheat input");
                AcceptLog.Info($"MP_MILLER_MOAT_SETUP tick={tick} player={Owner} mill={mill}/{millGlobal} at=({site.X},{site.Y}) stock={initialStock}");
            }

            private bool InRange(int x, int y) => Math.Max(Math.Abs(x - keep.X), Math.Abs(y - keep.Y)) < keepRange;

            private (int Wheat, int Flour) ReadStock()
            {
                int wheat = 0, flour = 0;
                foreach (int id in stockyards)
                {
                    Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* stock, out _) && stock->r_AliveState == AliveState.IsAlive &&
                        stock->r_BuildingType == eStructs.STRUCT_GOODS_YARD && stock->r_PlayerIdOwner == Owner,
                        "the original physical stockpile changed");
                    wheat += checked((int)stock->r_RawWheatAmount);
                    flour += checked((int)stock->r_FlourAmount);
                }
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.GetGoodAmount(Owner, Wheat) == wheat && players.GetGoodAmount(Owner, Flour) == flour,
                    "the player and physical stockpile ledgers differ");
                return (wheat, flour);
            }

            private GameBuilding* ReadMill()
            {
                Runner.Require(BuildingAccess.TryGetById(mill, out GameBuilding* building, out _) && building->r_GlobalId == millGlobal &&
                    building->r_BuildingType == eStructs.STRUCT_MILL && building->r_PlayerIdOwner == Owner,
                    "the original mill changed");
                return building;
            }

            private static (int Id, uint Global) Employee(GameBuilding* building, int slot)
            {
                switch (slot)
                {
                    case 0: return (building->r_WorkerId_1, building->N0000176A);
                    case 1: return (building->r_WorkerId_2, building->N000017F1);
                    default: return (building->r_WorkerId_3, building->N0000176B);
                }
            }

            private bool BelongsToMill(GameUnit* unit, uint global) =>
                UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == global && unit->r_UnitChimp == Type &&
                unit->r_ControllableForPlayerId == Owner && unit->r_LinkedProductionBuildingId == mill &&
                unit->r_LinkedProductionBuildingGlobalId == millGlobal;

            private void FindCarryingWorker(int tick)
            {
                var building = ReadMill();
                for (int slot = 0; slot < 3; slot++)
                {
                    var employee = Employee(building, slot);
                    if (!UnitAccess.TryGetById(employee.Id, out GameUnit* unit, out _) || !BelongsToMill(unit, employee.Global) ||
                        unit->r_AIState != DeliveringFlour || unit->r_CarryGoodAmount <= 0 ||
                        (unit->r_PathPlanStateBitFlags != 2 && unit->r_PathPlanStateBitFlags != 4) || unit->r_MovementSubstep > 3) continue;
                    int x = Math.Max(unit->r_CurrentTilePositionX, unit->r_NextTilePositionX2);
                    int y = Math.Max(unit->r_CurrentTilePositionY, unit->r_NextTilePositionY2);
                    if (unit->r_CurrentPositionTileId == unit->r_NextPositionTileId2 || unit->r_InterestingTodo4MaybeRandomPathing != 0 ||
                        Math.Abs(unit->r_CurrentTilePositionX - unit->r_NextTilePositionX2) > 1 ||
                        Math.Abs(unit->r_CurrentTilePositionY - unit->r_NextTilePositionY2) > 1 ||
                        !CanPaint(x, y, employee.Id)) continue;
                    var tiles = GameTileManagerAPI.Instance;
                    stockAtPaint = ReadStock();
                    Runner.Require(stockAtPaint.Wheat < initialStock.Wheat && stockAtPaint.Flour == initialStock.Flour,
                        "the carrying miller has no recorded wheat debit or already delivered flour");
                    worker = employee.Id;
                    workerGlobal = employee.Global;
                    workerSlot = slot;
                    cargo = unit->r_CarryGoodAmount;
                    currentTile = (int)unit->r_CurrentPositionTileId;
                    nextTile = (int)unit->r_NextPositionTileId2;
                    paintTick = tick;
                    CompleteMoat(brush, Owner, tiles.GetTileId(x, y), y, Width);
                    Runner.Require(tiles.HasTilePropertyFlag(currentTile, TilePropertyFlag.IsMoat) &&
                        tiles.HasTilePropertyFlag(nextTile, TilePropertyFlag.IsMoat) && tiles.GetTileHeight(currentTile) == 0 &&
                        tiles.GetTileHeight(nextTile) == 0 && BelongsToMill(unit, workerGlobal) &&
                        unit->r_CurrentPositionTileId == currentTile && unit->r_CarryGoodAmount == cargo,
                        "the brush did not block both captured tiles while preserving the carrying miller");
                    AcceptLog.Info($"MP_MILLER_MOAT_BRUSH tick={tick} worker={worker}/{workerGlobal} mill={mill}/{millGlobal} " +
                        $"slot={workerSlot} current={currentTile} next={nextTile} flourCargo={cargo} stock={stockAtPaint}");
                    return;
                }
            }

            private bool CanPaint(int x, int y, int id)
            {
                var tiles = GameTileManagerAPI.Instance;
                for (int dy = -1; dy <= 0; dy++)
                    for (int dx = -1; dx <= 0; dx++)
                    {
                        int cx = x + dx, cy = y + dy;
                        if (!InRange(cx, cy) || !tiles.IsTileInsideMapBounds(cx, cy)) return false;
                        int tile = tiles.GetTileId(cx, cy), occupant = tiles.GetTileUnitId(tile);
                        if (tiles.GetTileHeight(tile) >= 13 || tiles.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand ||
                            tiles.GetTileVegetationId(tile) != 0 || tiles.GetTileBuildingId(tile) != 0 ||
                            (occupant != 0 && occupant != id)) return false;
                    }
                return true;
            }

            IWorldMutationInvocation IWorldMutationObserver.TryBegin(WorldMutationContext context)
            {
                if (context.SessionId != session || context.ObjectId != worker) return null;
                try
                {
                    if (!UnitAccess.TryGetById(worker, out GameUnit* unit, out _) || unit->r_GlobalId != workerGlobal) return null;
                    Runner.Require(unit->r_AliveState == AliveState.MarkedForDeletion && unit->r_CarryGoodAmount == cargo,
                        "the original miller did not enter terminal removal with its unchanged cargo");
                    return this;
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); return null; }
            }

            void IWorldMutationObserver.OnBatchCompleted(WorldMutationBatchCompletion completion) { }

            void IWorldMutationInvocation.Complete(WorldMutationCompletion completion)
            {
                try
                {
                    Runner.Require(removedTick == 0 && completion.TryGetRemovedActor(out var removed) && removed.GlobalId == workerGlobal &&
                        removed.Owner == Owner && removed.NativeType == (int)Type &&
                        SimulationTickEvents.TryGetCurrentTick(out removedTick) && removedTick > paintTick,
                        "the same carrying miller was not removed by the ordinary native route");
                    AcceptLog.Info($"MP_MILLER_MOAT_REMOVED tick={removedTick} worker={worker}/{workerGlobal} lostFlour={cargo}");
                }
                catch (Exception error) { Volatile.Write(ref fault, error.Message); }
            }

            private bool ObserveRelocation(UnitRelocationContext context)
            {
                if (Active && paintTick != 0 && context.UnitId == worker && context.GlobalId == workerGlobal) ++relocations;
                return false;
            }

            private void ObserveCleanup(int tick)
            {
                Runner.Require(ReadStock() == stockAtPaint, "the original load was delivered or its input returned to a stockpile");
                if (removedTick == 0) return;
                var tiles = GameTileManagerAPI.Instance;
                RequireOriginalAbsent(tiles.GetTileUnitId(currentTile));
                RequireOriginalAbsent(tiles.GetTileUnitId(nextTile));
                Runner.Require(relocations == 0, "the removed miller received a rescue relocation");
                var replacement = Employee(ReadMill(), workerSlot);
                vacated |= replacement.Id == 0 && replacement.Global == 0;
                if (!vacated || replacement.Global == workerGlobal || replacement.Global == 0 ||
                    !UnitAccess.TryGetById(replacement.Id, out GameUnit* unit, out _) || !BelongsToMill(unit, replacement.Global)) return;
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={session} tick={tick} label=carrying-miller-moat-removal " +
                    $"player={Owner} mill={mill}/{millGlobal} slot={workerSlot} original={worker}/{workerGlobal} replacement={replacement.Id}/{replacement.Global} " +
                    $"paintTick={paintTick} removalTick={removedTick} current={currentTile} next={nextTile} lostFlour={cargo} stock={stockAtPaint} relocations=0");
                Volatile.Write(ref passed, true);
            }

            private void RequireOriginalAbsent(int head)
            {
                var seen = new HashSet<int>();
                while (head != 0)
                {
                    Runner.Require(seen.Add(head), "the original occupancy chain contains a cycle");
                    Runner.Require(UnitAccess.TryGetById(head, out GameUnit* member, out _) &&
                        member->r_GlobalId != 0 && !(head == worker && member->r_GlobalId == workerGlobal),
                        "the original occupancy chain retains the removed worker or an empty slot");
                    head = member->r_InterestingTodo4MaybeRandomPathing;
                }
            }
        }
    }
}
