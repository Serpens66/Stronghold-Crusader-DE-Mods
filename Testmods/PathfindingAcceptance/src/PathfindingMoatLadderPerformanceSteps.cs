using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static IEnumerable<Wait> MeasureMoatLadderAttack(Step step)
        {
            int count = step.Int(0);
            var fixture = ladderBarrier ?? throw new StepFailure("the closed friendly moat must be built before measurement");
            int startRegion = RegressionRegion(fixture.Start);
            var crest = (X: west, Y: wallCenter.Y);
            Runner.Require(fixture.Kind == "moat" && startRegion > 0 && startRegion != RegressionRegion(fixture.Approach) &&
                RegressionLadderConnects(crest, RegressionRegion(fixture.Approach), RegressionRegion(crest)),
                "the benchmark needs a moat crossing followed by a live ladder");
            var starts = (from y in Enumerable.Range(fixture.Start.Y - 2, 5)
                          from x in Enumerable.Range(fixture.Start.X - 2, 5)
                          where IsFreeGround(x, y) && RegressionRegion((x, y)) == startRegion
                          orderby Math.Abs(x - fixture.Start.X) + Math.Abs(y - fixture.Start.Y)
                          select (X: x, Y: y)).Take(count).ToArray();
            Runner.Require(count > 0 && starts.Length == count, $"the moat island fits only {starts.Length}/{count} actors");

            int building = BuildingIdAtRegressionTile(ladderAttackBuilding);
            uint buildingGlobal = RegressionBuildingGlobal(ladderAttackBuilding);
            int health = ReadRegressionBuildingHealth(building, buildingGlobal);
            Runner.Require(health > 0 && buildingGlobal != 0, "the isolated benchmark Hovel must be alive");
            var actors = new List<(int Id, uint Global)>(count);
            int assigned = 0, planned = 0;
            bool climbed = false;
            try
            {
                lock (WorldActions.Engine())
                {
                    var buildings = GameBuildingManagerAPI.Instance;
                    const short fixtureHealth = 2000;
                    buildings.SetMaxHealth(building, (ushort)fixtureHealth);
                    buildings.SetCurrentHealth(building, fixtureHealth);
                    health = ReadRegressionBuildingHealth(building, buildingGlobal);
                    Runner.Require(health == fixtureHealth, "could not reserve measurement health for the target building");
                    foreach (var start in starts)
                    {
                        int id = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN);
                        actors.Add((id, ReadRegressionActorIdentity(id)));
                    }
                }
                foreach (Wait wait in SelectRegressionActors(actors.Select(a => a.Id).ToArray())) yield return wait;
                var tiles = GameTileManagerAPI.Instance;
                var actorsInMoat = new HashSet<int>();
                lock (WorldActions.Engine())
                {
                    int tribe = RegressionTribe(actors[0].Id);
                    long started = Stopwatch.GetTimestamp();
                    bool returned = GameTribeManagerAPI.Instance.AttackBuildingEx(tribe, building, unchecked((int)buildingGlobal));
                    double elapsed = (Stopwatch.GetTimestamp() - started) * (1000.0 / Stopwatch.Frequency);
                    foreach (var actor in actors)
                    {
                        if (!HasMeasuredBuildingAssignment(actor.Id, actor.Global, building, out bool hasFirstLeg)) continue;
                        assigned++;
                        if (hasFirstLeg) planned++;
                    }
                    AcceptLog.Info(FormattableString.Invariant(
                        $"PATHFINDING_MOAT_LADDER_PERF selected={count} assigned={assigned} planned={planned} nativeReturn={returned} dispatchMs={elapsed:F3} first={DescribeRegressionActor(actors[0].Id)}"));
                    Runner.Require(returned && assigned > 0, "no actor received the combined attack");
                }
                yield return new Until("a measured attacker crosses the moat and climbs before the target takes damage", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        foreach (var actor in actors)
                        {
                            if (!IsRegressionActorAlive(actor.Id, actor.Global)) continue;
                            var tile = PathfindingShiftOrders.Tile(actor.Id);
                            if ((tiles.GetTilePropertyFlag(tiles.GetTileId(tile.X, tile.Y)) & TilePropertyFlag.IsMoat) != 0)
                                actorsInMoat.Add(actor.Id);
                            ReadRegressionLadderAttackState(actor.Id, actor.Global, out bool onLadder, out _, out _);
                            climbed |= onLadder && actorsInMoat.Contains(actor.Id);
                        }
                        return climbed && ReadRegressionBuildingHealth(building, buildingGlobal) < health;
                    }
                });
                Runner.Require(assigned == count && planned == count,
                    $"of {count} qualified Macemen, {assigned} received the exact target and {planned} had a published first leg");
                AcceptLog.Info($"PATHFINDING_MOAT_LADDER_PERF_CONTACT selected={count} assigned={assigned} enteredMoat={actorsInMoat.Count} " +
                    $"target={building}/{buildingGlobal} hp={health}->{ReadRegressionBuildingHealth(building, buildingGlobal)}");
            }
            finally
            {
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            }
            yield return new Until("the previous benchmark cohort released the moat island", () =>
                actors.All(actor => RegressionIdentityRemoved(actor.Id, actor.Global)) && starts.All(site => UnitIdAtRegressionTile(site) == 0));
        }

        private static unsafe bool HasMeasuredBuildingAssignment(int id, uint global, int building, out bool hasFirstLeg)
        {
            hasFirstLeg = false;
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global)
                return false;
            // The first leg is the confirmed approach to the fixture ladder (slotless: Pathfinding's private approach,
            // native portal id 0; vanilla ladder: the native registration), with a live native route.
            hasFirstLeg = SlotlessLadderState.TryGetApproach(id, global, out var approach) &&
                approach.LadderId == regressionLadderId && approach.LadderGlobal == regressionLadderGlobalId &&
                unit->r_CurrentPathPlanIndex < unit->r_PathPlanLength;
            uint footprint = unit->r_AI_ContextTargetBuildingTileId;
            return footprint > 0 && footprint <= int.MaxValue &&
                GameTileManagerAPI.Instance.GetTileBuildingId((int)footprint) == building;
        }
    }
}
