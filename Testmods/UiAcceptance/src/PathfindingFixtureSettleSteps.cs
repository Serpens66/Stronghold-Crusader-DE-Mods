using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace UiAcceptance
{
    // Fixture guards from the analysis of series 19 (12.12.2026). Helpers only; the calling steps keep
    // their names and arguments.
    internal static partial class PathfindingHoverSteps
    {
        // A mounted archer in a mixed test selection fires on its own at the parked hostile Lord when the
        // Lord is inside its native attack radius. The Lord then leaves its Hold tile and kills the rider.
        // Series 19 (command-regression-repeats, maceman-lead-ladder-move): first projectile of the
        // mission 0.4 s after the pair spawned, Lord 150000 -> 148695 HP, OnUnitKilledByMelee by the Lord
        // on the rider's tile. That duel is not the subject of an excluded-member test, so the Lord is
        // parked beyond the radius of every tile the rider will use before the rider exists. Chebyshev is
        // the smallest common tile metric, so the clearance also holds for the native distance.
        private static IEnumerable<Wait> KeepRegressionLordOutOfRange(eChimps riderType, params (int X, int Y)[] riderTiles)
        {
            int lord = GamePlayerManagerAPI.Instance.GetLordUnitId(enemy);
            int range = GameUnitManagerAPI.Instance.GetUnitAttackRange(riderType);
            Runner.Require(range > 0 && riderTiles.Length > 0, $"implausible native attack range {range} for {riderType}");
            int clearance = range + 6;
            bool Clear((int X, int Y) p) => riderTiles.All(t => Math.Max(Math.Abs(p.X - t.X), Math.Abs(p.Y - t.Y)) >= clearance);
            uint global;
            (int X, int Y) current, parked;
            lock (HuntSteps.Engine())
            {
                global = ReadRegressionActorIdentity(lord);
                current = PathfindingShiftOrders.Tile(lord);
                parked = current;
                if (!Clear(current))
                {
                    int component = RegressionRegion(current);
                    parked = Enumerable.Range(1, 96).SelectMany(radius => RegressionRing(current, radius))
                        .FirstOrDefault(p => Clear(p) && IsFreeGround(p.X, p.Y) && RegressionRegion(p) == component);
                    Runner.Require(parked != default,
                        $"no dry ground in the Lord's component {component} at least {clearance} tiles from the rider tiles");
                    MoveRegressionActor(lord, parked);
                }
                AcceptLog.Info($"PATHFINDING_REGRESSION_LORD_CLEARANCE rider={riderType} range={range} clearance={clearance} " +
                    $"riderTiles=[{string.Join(" ", riderTiles)}] lord={lord}/{global} from={current} to={parked}");
            }
            if (parked != current)
                yield return new Until("hostile Lord parked beyond the rider's native attack radius", () =>
                    IsRegressionActorAlive(lord, global) && PathfindingShiftOrders.Tile(lord) == parked);
        }

        // Tiles at exactly this Chebyshev radius, in a fixed order.
        private static IEnumerable<(int X, int Y)> RegressionRing((int X, int Y) center, int radius)
        {
            for (int dy = -radius; dy <= radius; dy++)
            for (int dx = -radius; dx <= radius; dx++)
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == radius)
                    yield return (center.X + dx, center.Y + dy);
        }

        // Native 0xF4540 copies the path components into the portal records once per simulation tick.
        // A region rebuild later in the same tick (0xE49D0, also reachable from the route repair in 0xE1640)
        // leaves the gate record on the old numbers until the next pass (knowledge/PORTAL_TABLE.md, "Region
        // rebuild outside the tick position"). Series 19 (gate-then-ladder): all five gate checks ran in the
        // same frame directly after the ladder climber's exit and route; the previous gate check had passed.
        // Give the record two refresh passes before the precondition; a lasting mismatch still fails there.
        private static IEnumerable<Wait> SettleLadderBarrierGate(LadderBarrierFixture fixture)
        {
            if (fixture.Gate == 0) yield break;
            int tick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("own gate record refreshed after the last topology change", () =>
            {
                lock (HuntSteps.Engine())
                    return LadderBarrierGateConnects(fixture) || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= tick + 2;
            });
        }

        private static unsafe bool LadderBarrierGateConnects(LadderBarrierFixture fixture)
        {
            int start = RegressionRegion(fixture.Start), approach = RegressionRegion(fixture.Approach);
            return GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByBuildingId(fixture.Gate, out PathConnectionRecord* gate) &&
                gate != null && gate->r_SubjectGlobalId == fixture.GateGlobal && gate->r_OwnerOrAccessPlayerId == owner &&
                gate->r_IsEnabledOrOpen != 0 &&
                (gate->r_PathComponentA == start && gate->r_PathComponentB == approach ||
                 gate->r_PathComponentB == start && gate->r_PathComponentA == approach);
        }

        // Every active record of the gate building plus the live components, for the failure message.
        private static unsafe string DescribeLadderBarrierGate(LadderBarrierFixture fixture)
        {
            var pathing = GamePathingManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            int Component(int tile)
            {
                var layer = tiles.GetPathConnectionLayer();
                return (uint)tile < (uint)layer.Length ? layer[tile] : -1;
            }
            var ids = new List<int>();
            pathing.GetActivePathConnectionRecordIds(ids);
            var records = new List<string>();
            foreach (int id in ids)
            {
                if (!pathing.TryGetPathConnectionRecordById(id, out PathConnectionRecord* r) || r == null || r->r_BuildingId != fixture.Gate)
                    continue;
                records.Add($"#{id}:class={r->r_ConnectionClass},global={r->r_SubjectGlobalId},owner={r->r_OwnerOrAccessPlayerId}," +
                    $"enabled={r->r_IsEnabledOrOpen},A={r->r_PathComponentA},B={r->r_PathComponentB},C={r->r_PathComponentC}," +
                    $"entry={r->r_EntryTileId}/{Component(r->r_EntryTileId)},exit={r->r_ExitTileId}/{Component(r->r_ExitTileId)}");
            }
            string building = BuildingAccess.TryGetById(fixture.Gate, out GameBuilding* g, out _) && g != null
                ? $"global={g->r_GlobalId},owner={g->r_PlayerIdOwner},gateState={g->r_GateState}" : "missing";
            return $"gate={fixture.Gate}/{fixture.GateGlobal} building=[{building}] owner={owner} " +
                $"start={RegressionRegion(fixture.Start)} approach={RegressionRegion(fixture.Approach)} " +
                $"tick={Volatile.Read(ref UiAcceptancePlugin.Ticks)} records=[{string.Join("; ", records)}]";
        }
    }
}
