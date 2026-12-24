using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    // Two-PC check of diagonal siege tower docking (Pathfinding EnableDiagonalSiegeTowerDocking) and of the
    // diagonal crenel fix (BugfixesAndQoL FixDiagonalCrenelHeights). Both peers run the same fixture in the same
    // simulation ticks (APIShared SimulationTickEvents, local native calls only): the lower human player's manned
    // tower attacks a diagonal wall (optionally behind a crenel row) of the other human player; a spearman of the
    // tower owner then walks onto the wall over the deck. Every decision depends on synchronized state only, so
    // both logs must report the same ticks and tiles (PATHFINDING_DIAGONAL_TOWER_MP*), without a desync.
    internal static partial class PathfindingHoverSteps
    {
        private static DiagonalTowerMpProbe diagonalTowerMp;

        private static void RegisterDiagonalTowerMpSteps()
        {
            Runner.Register("DiagonalTowerMp.Arm", step => { diagonalTowerMp = new DiagonalTowerMpProbe(step.Arg(0, "plain") == "crenel"); diagonalTowerMp.Arm(); return Array.Empty<Wait>(); });
            Runner.Register("DiagonalTowerMp.Observe", DiagonalTowerMpObserve);
        }

        private static IEnumerable<Wait> DiagonalTowerMpObserve(Step step)
        {
            DiagonalTowerMpProbe probe = diagonalTowerMp;
            Runner.Require(probe != null, "DiagonalTowerMp.Arm must run first");
            try
            {
                Runner.Require(FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer == true, "the probe requires a real multiplayer mission");
                yield return new Until("synchronized diagonal tower fixture finished", () => probe.Done);
            }
            finally { probe.Disarm(); }
            Runner.Require(probe.Failure == null, probe.Failure ?? "");
            AcceptLog.Info("PATHFINDING_DIAGONAL_TOWER_MP_RESULT " + probe.Result);
        }

        private sealed class DiagonalTowerMpProbe
        {
            // Absolute mission ticks; identical on every peer. Crenels follow 20 ticks after the walls (the wall row
            // must be processed first), the tower 20 ticks later.
            private const int BuildTick = 300, Deadline = 6000;
            private readonly bool crenels;
            private readonly string registration;
            private volatile bool armed, done;
            private string failure, result;
            private int towerOwner, wallOwner, tower, spear, docked, building, ordered, attackTick, dockTick, orderTick, siteTries, builtTick;
            private int[] crew;
            private uint towerGlobal;
            private uint[] crewGlobals;
            private (int X, int Y) centre, target;
            private List<(int X, int Y)> wall, crenelRow;

            internal DiagonalTowerMpProbe(bool crenels)
            {
                this.crenels = crenels;
                registration = "diagonal-tower-mp-" + (crenels ? "crenel" : "plain");
            }

            internal bool Done => done;
            internal string Failure => Volatile.Read(ref failure);
            internal string Result => Volatile.Read(ref result);

            internal void Arm()
            {
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, registration, OnTick, out string reason), reason);
                armed = true;
            }

            internal void Disarm() => armed = false;

            private void Fail(string message) { Volatile.Write(ref failure, message); done = true; }

            private void OnTick(int tick)
            {
                if (!armed || done) return;
                try
                {
                    if (tick > Deadline) { Fail($"fixture incomplete at tick {tick} (docked={docked != 0}, ordered={ordered != 0})"); return; }
                    if (wall == null) { if (tick >= BuildTick) Build(tick); }
                    else if (crenels && crenelRow == null) { if (tick >= builtTick + 20) PlaceCrenels(tick); }
                    else if (tower == 0) { if (tick >= builtTick + 40) SpawnTower(tick); }
                    else if (attackTick == 0) { if (tick >= builtTick + 60) Man(tick); }
                    else if (attackTick != 0 && docked == 0) WatchDock(tick);
                    else if (docked != 0 && ordered == 0 && tick >= dockTick + 50) OrderSpear(tick);
                    else if (ordered != 0) WatchSpear(tick);
                }
                catch (Exception error) { Fail("tick " + tick + ": " + error.Message); }
            }

            private void Build(int tick)
            {
                var players = GamePlayerManagerAPI.Instance;
                var humans = Enumerable.Range(1, 8).Where(p => players.IsPlayerIdValid(p) && !players.IsAIPlayer(p) &&
                    (players.GetPlayerKeepPosition(p).X > 0 || players.GetPlayerKeepPosition(p).Y > 0)).ToList();
                Runner.Require(humans.Count >= 2, "the probe needs two human players with a Keep");
                towerOwner = humans[0];
                wallOwner = humans[1];
                BindDiagonalFixtureKeep(towerOwner);
                if (diagonalTowerSitesKeep != keepGlobal) { diagonalTowerUsedSites.Clear(); diagonalTowerSitesKeep = keepGlobal; }
                Runner.Require(++siteTries <= 5, "five test areas refused native wall placement");
                centre = FindDiagonalTowerSite(keepTile.X - 90, keepTile.X + 90, keepTile.Y - 90, keepTile.Y + 90);
                diagonalTowerUsedSites.Add(centre);
                var c = centre;
                var cells = Enumerable.Range(-5, 11).Select(k => (c.X + k, c.Y - k)).ToList();
                string refused = PlaceDiagonalTowerCells(wallOwner, cells, eMappers.MAPPER_WALL);
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_MP_BUILD tick={tick} towerOwner={towerOwner} wallOwner={wallOwner} centre={centre} refused={refused ?? "none"}");
                if (refused == null) { wall = cells; builtTick = tick; }
            }

            private void PlaceCrenels(int tick)
            {
                var c = centre;
                crenelRow = Enumerable.Range(-5, 11).Select(k => (c.X + k + 1, c.Y - k)).ToList();
                string refused = PlaceDiagonalTowerCells(wallOwner, crenelRow, eMappers.MAPPER_CRENAL);
                Runner.Require(refused == null, "crenel placement refused: " + refused);
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_MP_CRENELS tick={tick} row=[{string.Join(" ", crenelRow)}]");
            }

            private void SpawnTower(int tick)
            {
                var spawn = (X: centre.X + 6, Y: centre.Y + 6);
                tower = SpawnRegressionActor(towerOwner, spawn, eChimps.CHIMP_TYPE_SIEGE_TOWER);
                crew = new[] { (spawn.X + 3, spawn.Y), (spawn.X + 3, spawn.Y + 1), (spawn.X, spawn.Y + 3), (spawn.X + 1, spawn.Y + 3) }
                    .Select(t => SpawnRegressionActor(towerOwner, t, eChimps.CHIMP_TYPE_ENGINEER)).ToArray();
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_MP_SPAWN tick={tick} tower={tower} crew=[{string.Join(" ", crew)}]");
            }

            private void Man(int tick)
            {
                if (towerGlobal == 0)
                {
                    if (!IsAlive(tower) || !crew.All(IsAlive)) return;
                    towerGlobal = ReadRegressionActorIdentity(tower);
                    crewGlobals = crew.Select(ReadRegressionActorIdentity).ToArray();
                    foreach (int engineer in crew)
                        Runner.Require(GameTribeManagerAPI.Instance.ManSiegeEquipmentEx(EnsureRegressionTribe(towerOwner, engineer), tower, unchecked((int)towerGlobal)),
                            $"native ManSiegeEquipment rejected engineer {engineer}");
                    return;
                }
                if (!crew.Select((id, i) => IsGroupEngineerMounted(id, crewGlobals[i])).All(m => m)) return;
                target = crenels ? crenelRow[5] : centre;
                bool accepted = GameTribeManagerAPI.Instance.AttackWall(EnsureRegressionTribe(towerOwner, tower),
                    GameTileManagerAPI.Instance.GetTileId(target.X, target.Y));
                Runner.Require(accepted, "native AttackWall was rejected");
                attackTick = tick;
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_MP_ATTACK tick={tick} target={target}");
            }

            private void WatchDock(int tick)
            {
                building = FindDiagonalDockedTower(towerOwner, centre);
                if (building == 0) return;
                docked = building;
                dockTick = tick;
                string dock = DescribeDiagonalDock(building);
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_MP_DOCK tick={tick} building={building} {dock.Split(new[] { " touchedWalls=" }, StringSplitOptions.None)[0]}" +
                    $"{(crenels ? " crenels=" + CrenelHeights() : "")}");
                Runner.Require(diagonalTowerReachable.Count > 0, "no wall tile is reachable from the docked tower");
            }

            private void OrderSpear(int tick)
            {
                var tiles = GameTileManagerAPI.Instance;
                var enterable = diagonalTowerReachable.OrderBy(t => t.Y).ThenBy(t => t.X).First();
                if (spear == 0)
                {
                    var source = GroupSquare((centre.X + 6, centre.Y + 6), 3).Where(p => IsFreeGround(p.X, p.Y)).OrderBy(p => p.Y).ThenBy(p => p.X).First();
                    spear = SpawnRegressionActor(towerOwner, source, eChimps.CHIMP_TYPE_SPEARMAN);
                    return;
                }
                if (!IsAlive(spear)) return;
                target = enterable;
                Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(EnsureRegressionTribe(towerOwner, spear), target.X, target.Y),
                    "native move order onto the wall tile was rejected");
                ordered = spear;
                orderTick = tick;
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_MP_ORDER tick={tick} spear={spear} target={target}");
            }

            private void WatchSpear(int tick)
            {
                if (ReadDiagonalActorTile(spear) != target) return;
                Volatile.Write(ref result, $"crenels={crenels} towerOwner={towerOwner} wallOwner={wallOwner} centre={centre} attackTick={attackTick} " +
                    $"dockTick={dockTick} building={building} reachable=[{string.Join(" ", diagonalTowerReachable)}] orderTick={orderTick} arrivedTick={tick} target={target}" +
                    $"{(crenels ? " crenels=" + CrenelHeights() : "")}");
                done = true;
            }

            private string CrenelHeights()
            {
                var tiles = GameTileManagerAPI.Instance;
                return string.Concat(crenelRow.Select(c => ((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(c.X, c.Y)) & 0x400000) != 0 ? "H" : "L"));
            }
        }
    }
}
