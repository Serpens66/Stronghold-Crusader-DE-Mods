using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    // Fixture guards from the analysis of series 19 (12.12.2026). Helpers only; the calling steps keep
    // their names and arguments.
    internal static partial class PathfindingHoverSteps
    {
        // A mounted archer in a mixed test selection fires on its own at the hostile Lord inside its native
        // attack radius (54 tiles in series 24); the Lord then leaves Hold and kills the rider. Series 19: first
        // projectile of the mission 0.4 s after the pair spawned, Lord 150000 -> 148695 HP, melee kill by the
        // Lord on the rider's tile. Parking the Lord does not hold: in series 24 he stood on his keep (303,160)
        // again instead of the parked (288,159) and did not reach a tile 60 tiles away within 40 s. The duel
        // is not the subject of an excluded-member test, so the rider type's target-acquisition radius is
        // narrowed for the step (Extender range override at the native ranged target selection 0x18EB20).
        // Move admission, ladder class and orders do not read this radius. Dispose restores the exact
        // previous override state (none, or another caller's value).
        private static IDisposable SuppressRegressionAutoFire(eChimps type) => new RegressionAutoFireSuppression(type);

        private sealed class RegressionAutoFireSuppression : IDisposable
        {
            private const int SuppressedRangeTiles = 1;
            private readonly eChimps type;
            private readonly int previous;
            private readonly bool hadOverride;
            private bool disposed;

            internal RegressionAutoFireSuppression(eChimps type)
            {
                this.type = type;
                var units = GameUnitManagerAPI.Instance;
                lock (WorldActions.Engine())
                {
                    previous = units.GetUnitAttackRange(type);
                    hadOverride = units.ResetUnitAttackRange(type);
                    units.SetUnitAttackRange(type, SuppressedRangeTiles);
                }
                AcceptLog.Info($"PATHFINDING_REGRESSION_RIDER_FIRE_SUPPRESSED type={type} range={previous}->{SuppressedRangeTiles} hadOverride={hadOverride}");
            }

            public void Dispose()
            {
                if (disposed) return;
                disposed = true;
                var units = GameUnitManagerAPI.Instance;
                lock (WorldActions.Engine())
                {
                    if (hadOverride) units.SetUnitAttackRange(type, previous);
                    else units.ResetUnitAttackRange(type);
                }
                AcceptLog.Info($"PATHFINDING_REGRESSION_RIDER_FIRE_RESTORED type={type} range={GameUnitManagerAPI.Instance.GetUnitAttackRange(type)} hadOverride={hadOverride}");
            }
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
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("own gate record refreshed after the last topology change", () =>
            {
                lock (WorldActions.Engine())
                    return LadderBarrierGateConnects(fixture) || Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 2;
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
                $"tick={Volatile.Read(ref FrameworkPlugin.Ticks)} records=[{string.Join("; ", records)}]";
        }
    }
}
