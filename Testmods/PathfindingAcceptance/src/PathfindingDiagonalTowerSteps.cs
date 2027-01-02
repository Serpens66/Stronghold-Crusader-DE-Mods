using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    // Pathfinding prototype "diagonal siege tower docking" (EnableDiagonalSiegeTowerDocking, decision
    // 11.12.2026). A fixed wall of the DoNothing opponent on flat free ground east of the own Keep:
    // "diagonal" = native line (C-5,C+5)..(C+5,C-5), screen-horizontal; "axis" = (C-5,C)..(C+5,C).
    // The own manned tower comes from the south-east, so the front dock is (C+2,C+2) resp. (C,C+2).
    // "crenel" adds a crenel row on the tower side, cardinally supported by the wall: (C+k+1,C-k) resp. (C+k,C+1).
    internal static partial class PathfindingHoverSteps
    {
        private static (int X, int Y) diagonalTowerCentre;
        private static int diagonalTowerUnit, diagonalTowerBuilding, diagonalTowerOwner;
        private static (int X, int Y) diagonalTowerDock;
        private static List<(int X, int Y)> diagonalTowerCrenelRow = new List<(int X, int Y)>();
        // Units spawned by these steps; Cleanup removes them because native crenel placement refuses cells near
        // foreign troops (deck acceptance runs 002/003, CRENELATED_WALLS.md).
        private static readonly List<int> diagonalTowerActors = new List<int>();
        private static List<(int X, int Y)> diagonalTowerTouched = new List<(int X, int Y)>();
        private static List<(int X, int Y)> diagonalTowerReachable = new List<(int X, int Y)>();
        private static readonly int[] TowerEdgeDx = { 0, 1, 1, 1, 0, -1, -1, -1 };
        private static readonly int[] TowerEdgeDy = { -1, -1, 0, 1, 1, 1, 0, -1 };
        // Test areas already used in this match: native wall placement refuses cells near foreign units (run diag-tower/009).
        private static readonly List<(int X, int Y)> diagonalTowerUsedSites = new List<(int X, int Y)>();
        private static uint diagonalTowerSitesKeep;

        private static void RegisterDiagonalTowerSteps()
        {
            Runner.Register("PathfindingDiagonalTower.Deploy", DiagonalTowerDeploy);
            Runner.Register("PathfindingDiagonalTower.Views", DiagonalTowerViews);
            Runner.Register("PathfindingDiagonalTower.Disembark", DiagonalTowerDisembark);
            Runner.Register("PathfindingDiagonalTower.Remove", DiagonalTowerRemove);
            Runner.Register("PathfindingDiagonalTower.ClimbCrenels", DiagonalTowerClimbCrenels);
            Runner.Register("PathfindingDiagonalTower.Cleanup", DiagonalTowerCleanup);
            Runner.Register("PathfindingDiagonalTower.SaveReload", DiagonalTowerSaveReload);
            Runner.Register("PathfindingDiagonalTower.Kill", DiagonalTowerKill);
            RegisterDiagonalTowerMpSteps();
            RegisterDiagonalTowerAiSteps();
            Runner.Register("PathfindingDiagonalTower.ExpectCrenelHeights", DiagonalTowerExpectCrenelHeights);
            Runner.Register("PathfindingDiagonalTower.SaveFixture", DiagonalTowerSaveFixture);
            Runner.Register("PathfindingDiagonalTower.LoadFixture", DiagonalTowerLoadFixture);
        }

        // Saves the match with the docked tower, loads it again and requires the same tower tiles (3x3 plus deck)
        // and the same reachable wall tiles: the deck lives only in saved tile layers, its edges are rebuilt on load.
        private static IEnumerable<Wait> DiagonalTowerSaveReload(Step step)
        {
            int building = diagonalTowerBuilding;
            Runner.Require(building != 0, "SaveReload needs a docked tower");
            string path = System.IO.Path.Combine(ConfigSettings.GetSavesPath(),
                System.IO.Path.GetFileNameWithoutExtension(PatrolSavePath()) + "-tower-" + step.Id + ".sav");
            Runner.Require(!System.IO.File.Exists(path), "the tower fixture save already exists");
            List<(int X, int Y)> tilesBefore, reachableBefore;
            (int X, int Y) dock = diagonalTowerDock;
            var column = new List<int>();
            (int X, int Y) landing = default;
            if (step.Args != null && step.Args.Length > 0 && step.Arg(0) == "column")
            {
                List<(int X, int Y)> ground;
                lock (WorldActions.Engine())
                {
                    landing = diagonalTowerReachable.First();
                    ground = GroupSquare((diagonalTowerCentre.X + 6, diagonalTowerCentre.Y + 6), 3)
                        .Where(p => IsFreeGround(p.X, p.Y)).Take(3).ToList();
                    Runner.Require(ground.Count == 3, "column spawn area blocked");
                }
                foreach (var p in ground)
                {
                    int actor = SpawnRegressionActor(WorldActions.Local(), p, eChimps.CHIMP_TYPE_SPEARMAN);
                    column.Add(actor);
                    diagonalTowerActors.Add(actor);
                }
                int queued = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("wait with three spearmen for 1300 ticks", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= queued + 1300);
                lock (WorldActions.Engine())
                {
                    Runner.Require(column.All(i => IsAlive(i)), "column lost before crossing");
                    Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                    Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(
                        EnsureRegressionTribe(WorldActions.Local(), column[0]), landing.X, landing.Y), "leader order rejected");
                }
                yield return new Until("leader on deck", () =>
                {
                    lock (WorldActions.Engine())
                        return TowerTilesAround(building, dock).Contains(ReadDiagonalActorTile(column[0]));
                });
            }
            yield return new Until("game safe to save", () => Director.instance.SafeToSave());
            lock (WorldActions.Engine())
            {
                DescribeDiagonalDock(building);
                tilesBefore = TowerTilesAround(building, dock).OrderBy(t => t).ToList();
                reachableBefore = diagonalTowerReachable.OrderBy(t => t).ToList();
                if (column.Count > 0)
                {
                    Runner.Require(tilesBefore.Contains(ReadDiagonalActorTile(column[0])), "leader already left deck before save");
                    AcceptLog.Info($"COLUMN_SAVE leader={ReadDiagonalActorTile(column[0])} landing={landing} ids={string.Join(",", column)}");
                }
                var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
                int centreX = -1, centreY = -1;
                GameMap.instance.getRotationCentre(ref centreX, ref centreY);
                Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false),
                    "the game rejected the tower fixture save");
            }
            yield return new Until("tower fixture save written", () => System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 0);
            AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_SAVED path={path} building={building} towerTiles={tilesBefore.Count} reachable=[{string.Join(" ", reachableBefore)}]");
            try
            {
                long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
                // LoadSave starts from the main menu.
                foreach (Wait wait in GameSteps.QuitToMenu(new Step { Id = step.Id + "-menu", Args = new[] { "menu" } })) yield return wait;
                foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-native", Args = new[] { path } })) yield return wait;
                Runner.Require(Interlocked.Read(ref FrameworkPlugin.StartedSession) != session, "the reload did not start a new mission session");
                int loaded = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("reloaded world simulated", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= loaded + 25);
                lock (WorldActions.Engine())
                {
                    string footprint = DescribeDiagonalDock(building);
                    var tilesAfter = TowerTilesAround(building, dock).OrderBy(t => t).ToList();
                    var reachableAfter = diagonalTowerReachable.OrderBy(t => t).ToList();
                    AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_RELOADED building={building} {footprint}");
                    Runner.Require(tilesAfter.SequenceEqual(tilesBefore),
                        $"tower tiles changed by save/load: before=[{string.Join(" ", tilesBefore)}] after=[{string.Join(" ", tilesAfter)}]");
                    Runner.Require(reachableAfter.SequenceEqual(reachableBefore),
                        $"reachable wall tiles changed by save/load: before=[{string.Join(" ", reachableBefore)}] after=[{string.Join(" ", reachableAfter)}]");
                }
                if (column.Count > 0)
                {
                    foreach (int actor in column)
                    {
                        lock (WorldActions.Engine())
                        {
                            Runner.Require(IsAlive(actor), "missing reloaded spearman " + actor);
                            if (actor != column[0])
                                Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(
                                    EnsureRegressionTribe(WorldActions.Local(), actor), landing.X, landing.Y), "follower order rejected");
                        }
                        yield return new Until("reloaded spearman reaches wall " + actor, () => ReadDiagonalActorTile(actor) == landing);
                        AcceptLog.Info($"COLUMN_RELOADED id={actor} landing={landing}");
                    }
                }
            }
            finally
            {
                // Only the run's own fixture save; the loaded world no longer needs the file.
                try { System.IO.File.Delete(path); } catch (Exception error) { AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_SAVE_KEPT path={path} {error.Message}"); }
            }
        }

        // args: [diagonal|axis, dock|none, plain|crenel (default plain), wall|crenel = attacked tile (default wall),
        //        human|ai = tower owner (default human; ai = the DoNothing opponent attacks a wall of the local player)]
        private static IEnumerable<Wait> DiagonalTowerDeploy(Step step)
        {
            string shape = step.Arg(0);
            bool expectDock = step.Arg(1) == "dock";
            Runner.Require(shape == "diagonal" || shape == "axis", "Deploy expects diagonal|axis");
            bool crenels = step.Arg(2, "plain") == "crenel";
            bool attackCrenel = step.Arg(3, "wall") == "crenel";
            Runner.Require(crenels || !attackCrenel, "only a crenel layout has a crenel target");
            bool aiTower = step.Arg(4, "human") == "ai";
            int towerOwner, wallOwner;
            (int X, int Y) centre = default;
            List<(int X, int Y)> wall = null, crenelRow = new List<(int X, int Y)>();
            lock (WorldActions.Engine())
            {
                int local = WorldActions.Local(), opponent = local == 1 ? 2 : 1;
                towerOwner = aiTower ? opponent : local;
                wallOwner = aiTower ? local : opponent;
                Runner.Require(!aiTower || GamePlayerManagerAPI.Instance.IsAIPlayer(towerOwner), $"player {towerOwner} is no AI player");
                // Test areas are searched around the local Keep in both cases.
                BindDiagonalFixtureKeep(local);
                if (diagonalTowerSitesKeep != keepGlobal) { diagonalTowerUsedSites.Clear(); diagonalTowerSitesKeep = keepGlobal; }
            }
            // Native placement refused single cells on some areas that pass every read test (runs 002-007: not swamp,
            // not 0x8000, no units, Keeps far away); such an area is dropped and the next one is used.
            bool placed = false;
            for (int attempt = 1; attempt <= 5 && !placed; attempt++)
            {
                string refused;
                lock (WorldActions.Engine())
                {
                    // The first free, flat area found row by row in a +-90 square around the own Keep, outside every Keep.
                    centre = FindDiagonalTowerSite(keepTile.X - 90, keepTile.X + 90, keepTile.Y - 90, keepTile.Y + 90);
                    diagonalTowerUsedSites.Add(centre);
                    var c = centre;
                    wall = Enumerable.Range(-5, 11).Select(k => shape == "diagonal" ? (c.X + k, c.Y - k) : (c.X + k, c.Y)).ToList();
                    crenelRow = crenels
                        ? Enumerable.Range(-5, 11).Select(k => shape == "diagonal" ? (c.X + k + 1, c.Y - k) : (c.X + k, c.Y + 1)).ToList()
                        : new List<(int X, int Y)>();
                    refused = PlaceDiagonalTowerCells(wallOwner, wall, eMappers.MAPPER_WALL);
                }
                // Crenels need an intact cardinal wall neighbour (0x5C580); they follow once the simulation processed the walls.
                if (refused == null && crenels)
                {
                    int walled = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("wall row processed before crenels", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= walled + 20);
                    lock (WorldActions.Engine()) refused = PlaceDiagonalTowerCells(wallOwner, crenelRow, eMappers.MAPPER_CRENAL);
                }
                placed = refused == null;
                if (!placed) AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_SITE_REFUSED attempt={attempt} centre={centre} {refused}");
            }
            Runner.Require(placed, "five test areas refused native wall placement");
            int built = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("wall tiles observed by simulation", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= built + 20);
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(wall.Concat(crenelRow).All(p => IsStressWall(tiles, p.X, p.Y, wallOwner)), $"{shape} wall was not built completely: " +
                    string.Join(" ", wall.Concat(crenelRow).Where(p => !IsStressWall(tiles, p.X, p.Y, wallOwner))));
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
            }
            diagonalTowerCentre = centre;
            diagonalTowerCrenelRow = crenelRow;
            var spawn = (X: centre.X + 6, Y: centre.Y + 6);
            var crewTiles = new[] { (spawn.X + 3, spawn.Y), (spawn.X + 3, spawn.Y + 1), (spawn.X, spawn.Y + 3), (spawn.X + 1, spawn.Y + 3) };
            int towerUnit = SpawnRegressionActor(towerOwner, spawn, eChimps.CHIMP_TYPE_SIEGE_TOWER);
            int[] crew = crewTiles.Select(tile => SpawnRegressionActor(towerOwner, tile, eChimps.CHIMP_TYPE_ENGINEER)).ToArray();
            diagonalTowerUnit = towerUnit;
            diagonalTowerOwner = towerOwner;
            diagonalTowerActors.Add(towerUnit);
            diagonalTowerActors.AddRange(crew);
            yield return new Until("siege tower and engineers leave native initialization", () => IsAlive(towerUnit) && crew.All(IsAlive));
            uint towerGlobal = ReadRegressionActorIdentity(towerUnit);
            uint[] crewGlobals = crew.Select(ReadRegressionActorIdentity).ToArray();
            lock (WorldActions.Engine())
                foreach (int engineer in crew)
                    Runner.Require(GameTribeManagerAPI.Instance.ManSiegeEquipmentEx(EnsureRegressionTribe(towerOwner, engineer), towerUnit, unchecked((int)towerGlobal)),
                        $"native ManSiegeEquipment rejected engineer {engineer}");
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("four engineers mounted the siege tower", () =>
            {
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 1500, "the engineers did not mount the siege tower within 1500 ticks");
                return crew.Select((id, i) => IsGroupEngineerMounted(id, crewGlobals[i])).All(value => value);
            });
            bool accepted;
            var attacked = attackCrenel ? crenelRow[5] : centre;
            lock (WorldActions.Engine())
                accepted = GameTribeManagerAPI.Instance.AttackWall(EnsureRegressionTribe(towerOwner, towerUnit),
                    GameTileManagerAPI.Instance.GetTileId(attacked.X, attacked.Y));
            AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_ORDER shape={shape} crenels={crenels} centre={centre} attacked={attacked} " +
                $"accepted={accepted} tower={DescribeRegressionActor(towerUnit)}");
            start = Volatile.Read(ref FrameworkPlugin.Ticks);
            int lastLog = start, limit = expectDock ? 3000 : 1200;
            int building = 0;
            yield return new Until(expectDock ? "the siege tower docked at the wall" : "the siege tower stayed undocked", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                lock (WorldActions.Engine()) building = FindDiagonalDockedTower(towerOwner, centre);
                if (now - lastLog >= 300)
                {
                    lastLog = now;
                    AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_MOVE tick={now - start} tower={DescribeRegressionActor(towerUnit)}");
                }
                if (building != 0) return true;
                if (!expectDock && now >= start + limit) return true;
                Runner.Require(now < start + limit, $"the siege tower did not dock within {limit} ticks");
                return false;
            });
            diagonalTowerBuilding = building;
            lock (WorldActions.Engine())
            {
                string footprint = DescribeDiagonalDock(building);
                var tiles = GameTileManagerAPI.Instance;
                if (crenels)
                    AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_CRENELS shape={shape} row=[{string.Join(" ", crenelRow.Select(c => $"{c}:0x{(uint)tiles.GetTilePropertyFlag(tiles.GetTileId(c.X, c.Y)):X}"))}]");
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_RESULT shape={shape} crenels={crenels} expect={(expectDock ? "dock" : "none")} building={building} " +
                    $"{footprint} tower={DescribeRegressionActor(towerUnit)}");
                Runner.Require(expectDock == (building != 0), expectDock ? "no deployed siege tower building" : "the tower docked although no dock was expected");
                if (building != 0)
                {
                    // Like an axis dock, the tower reaches only tiles of the row it docked at: the attacked row, or for a
                    // wall behind crenels the wall row from its free back side.
                    var rows = new HashSet<(int, int)>(wall.Concat(crenelRow));
                    var outside = diagonalTowerReachable.Where(t => !rows.Contains(t)).ToList();
                    Runner.Require(outside.Count == 0, $"tower reaches wall tiles outside the test rows: {string.Join(" ", outside)}");
                    var dockRow = diagonalTowerReachable.Count == 0 ? null :
                        (crenelRow.Contains(diagonalTowerReachable[0]) ? crenelRow : wall);
                    Runner.Require(dockRow == null || diagonalTowerReachable.All(dockRow.Contains),
                        $"tower reaches both the crenel row and the wall row: {string.Join(" ", diagonalTowerReachable)}");
                }
            }
        }

        // args: [label] - centre the camera on the wall, four rotations, one screenshot each.
        private static IEnumerable<Wait> DiagonalTowerViews(Step step)
        {
            string label = step.Arg(0, "diagonal-tower");
            PerfectPixelWithZoom.instance.SetZoomImmediate(1f);
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(diagonalTowerCentre.X + 1, diagonalTowerCentre.Y + 1));
            yield return new Delay(500);
            for (int rotation = 0; rotation < 4; rotation++)
            {
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(diagonalTowerCentre.X + 1, diagonalTowerCentre.Y + 1));
                yield return new Delay(500);
                GameSteps.CaptureScreenshot($"{label}-r{rotation}");
                yield return new Delay(400);
                GameMap.instance.RotateMapRight();
                yield return new Delay(900);
            }
        }

        // A spearman behind the tower climbs it and must reach the attacked wall tile.
        private static IEnumerable<Wait> DiagonalTowerDisembark(Step step)
        {
            int towerOwner = diagonalTowerOwner != 0 ? diagonalTowerOwner : WorldActions.Local();
            (int X, int Y) target;
            (int X, int Y) source;
            lock (WorldActions.Engine())
            {
                Runner.Require(diagonalTowerBuilding != 0, "Disembark needs a docked tower");
                var tiles = GameTileManagerAPI.Instance;
                // The first touched wall tile without the high bit; none = nobody can leave the tower.
                target = diagonalTowerTouched.FirstOrDefault(t => ((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(t.X, t.Y)) & 0x400000) == 0);
                Runner.Require(target != default, "no touched wall tile is enterable (all touched tiles are high crenels)");
                source = GroupSquare((diagonalTowerCentre.X + 6, diagonalTowerCentre.Y + 6), 3).First(p => IsFreeGround(p.X, p.Y));
            }
            int published = Volatile.Read(ref FrameworkPlugin.Ticks);
            // Regions must include the dock edges before the native move order (run diag-tower/001 rejected it otherwise).
            yield return new Until("deck geometry published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= published + 25);
            lock (WorldActions.Engine()) Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
            int spear = SpawnRegressionActor(towerOwner, source, eChimps.CHIMP_TYPE_SPEARMAN);
            diagonalTowerActors.Add(spear);
            yield return new Until("spearman leaves native initialization", () => IsAlive(spear));
            bool accepted;
            lock (WorldActions.Engine())
                accepted = GameTribeManagerAPI.Instance.IssueMoveHereCommand(EnsureRegressionTribe(towerOwner, spear), target.X, target.Y);
            AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_DISEMBARK order accepted={accepted} target={target} spear={DescribeRegressionActor(spear)}");
            Runner.Require(accepted, "native move order onto the attacked wall tile was rejected");
            int start = Volatile.Read(ref FrameworkPlugin.Ticks), lastLog = start;
            yield return new Until("the spearman reached the wall over the tower", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                if (now - lastLog >= 300) { lastLog = now; AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_WALK tick={now - start} spear={DescribeRegressionActor(spear)}"); }
                Runner.Require(now < start + 2000, "the spearman did not reach the wall within 2000 ticks");
                return ReadDiagonalActorTile(spear) == target;
            });
            AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_DISEMBARK reached={target} spear={DescribeRegressionActor(spear)}");
        }

        // Swamp (0x20000000) is a native reason to refuse walls (CRENELATED_WALLS.md) that IsFreeGround does not test
        // (run 008). Bit 0x8000 is not one: most ground carries it and accepted walls (deck acceptance runs 005-007).
        private const uint RefusingGroundFlags = 0x20000000;
        private static (int X, int Y) FindDiagonalTowerSite(int minX, int maxX, int minY, int maxY)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                if (diagonalTowerUsedSites.Any(u => Math.Max(Math.Abs(u.X - x), Math.Abs(u.Y - y)) < 30)) continue;
                // Keep surroundings refuse foreign wall cells (run diag-tower/002, deck acceptance): stay clear of every Keep.
                if (DiagonalTowerKeeps().Any(k => Math.Max(Math.Abs(k.X - x), Math.Abs(k.Y - y)) < 35)) continue;
                int height = tiles.GetTileHeight(tiles.GetTileId(x, y));
                if (GroupSquare((x, y), 10).All(q => IsFreeGround(q.X, q.Y) &&
                        ((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(q.X, q.Y)) & RefusingGroundFlags) == 0 &&
                        tiles.GetTileHeight(tiles.GetTileId(q.X, q.Y)) == height))
                    return (x, y);
            }
            throw new StepFailure($"no free, flat, dry 21x21 area for the tower test in {minX}..{maxX}/{minY}..{maxY}");
        }

        // Native wall placement 0x6F230 charges stone (CRENELATED_WALLS.md) and runs synchronously, so every
        // cell is funded and checked on its own (run diag-tower/004 placed 5 of 11 cells after one top-up).
        private static string PlaceDiagonalTowerCells(int wallOwner, List<(int X, int Y)> cells, eMappers mapper)
        {
            var players = GamePlayerManagerAPI.Instance;
            var tiles = GameTileManagerAPI.Instance;
            const eGoods stone = eGoods.STORED_STONE_BLOCKS;
            string refused = null;
            WithLadderBarrierBuildRange(() =>
            {
                foreach (var p in cells)
                {
                    for (int i = 0; i < 4 && players.GetGoodAmount(wallOwner, stone) < 20; i++) players.TryAddGood(wallOwner, stone, 25);
                    int before = players.GetGoodAmount(wallOwner, stone);
                    GameBuildingManagerAPI.Instance.CreateWall(wallOwner, p.X, p.Y, p.X, p.Y, mapper);
                    if (IsStressWall(tiles, p.X, p.Y, wallOwner)) continue;
                    refused = $"native {mapper} placement refused cell {p} (stone {before} -> {players.GetGoodAmount(wallOwner, stone)}) " +
                        DescribeDiagonalCell(p);
                    return;
                }
            });
            return refused;
        }

        private static List<(int X, int Y)> DiagonalTowerKeeps()
        {
            var keeps = new List<(int X, int Y)>();
            var players = GamePlayerManagerAPI.Instance;
            for (int player = 1; player <= 8; player++)
            {
                var keep = players.GetPlayerKeepPosition(player);
                if (keep.X > 0 || keep.Y > 0) keeps.Add(((int)keep.X, (int)keep.Y));
            }
            return keeps;
        }

        private static string DescribeDiagonalCell((int X, int Y) p)
        {
            var tiles = GameTileManagerAPI.Instance;
            int tile = tiles.GetTileId(p.X, p.Y);
            var near = GroupSquare(p, 8).Select(q => (q, unit: tiles.GetTileUnitId(tiles.GetTileId(q.X, q.Y))))
                .Where(e => e.unit != 0).Select(e => $"{e.q}:{e.unit}").Take(12);
            string axis = string.Join(" ", new[] { (0, -1), (1, 0), (0, 1), (-1, 0) }.Select(d =>
                $"({p.X + d.Item1},{p.Y + d.Item2}):0x{(uint)tiles.GetTilePropertyFlag(tiles.GetTileId(p.X + d.Item1, p.Y + d.Item2)):X}"));
            return $"axisNeighbours=[{axis}] flags=0x{(uint)tiles.GetTilePropertyFlag(tile):X} unit={tiles.GetTileUnitId(tile)} building={tiles.GetTileBuildingId(tile)} " +
                $"height={tiles.GetTileHeight(tile)} free={IsFreeGround(p.X, p.Y)} unitsWithin8=[{string.Join(" ", near)}] " +
                $"keeps=[{string.Join(" ", DiagonalTowerKeeps().Select(k => $"{k}:{Math.Max(Math.Abs(k.X - p.X), Math.Abs(k.Y - p.Y))}"))}]";
        }

        // Iterators cannot be unsafe; BindFixtureKeep returns the Keep pointer.
        private static unsafe void BindDiagonalFixtureKeep(int player) => BindFixtureKeep(player);

        // The last deployed crenel row, attacked from its south-east front: a ladder and an Assassin must reach low
        // crenels of the row like at an axis row (BFQoL "Keep crenels crossable" decides which pieces are low).
        private static IEnumerable<Wait> DiagonalTowerClimbCrenels(Step step)
        {
            int player = WorldActions.Local();
            List<(int X, int Y)> low;
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(diagonalTowerCrenelRow.Count == 11, "ClimbCrenels needs a deployed crenel row");
                low = diagonalTowerCrenelRow.Skip(2).Take(7).Where(c =>
                    ((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(c.X, c.Y)) & 0x400000) == 0).ToList();
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_CLIMB lowCrenels=[{string.Join(" ", low)}]");
                Runner.Require(low.Count >= 2, "the crenel row has fewer than two low middle pieces");
            }
            var ladderCrenel = low[0];
            var assassinCrenel = low[low.Count - 1];
            int ladderman = SpawnRegressionActor(player, (ladderCrenel.X + 2, ladderCrenel.Y + 2), eChimps.CHIMP_TYPE_LADDERMAN);
            int spear = SpawnRegressionActor(player, (ladderCrenel.X + 3, ladderCrenel.Y + 3), eChimps.CHIMP_TYPE_SPEARMAN);
            int assassin = SpawnRegressionActor(player, (assassinCrenel.X + 2, assassinCrenel.Y + 2), eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            diagonalTowerActors.AddRange(new[] { ladderman, spear, assassin });
            yield return new Until("climbers leave native initialization", () => IsAlive(ladderman) && IsAlive(spear) && IsAlive(assassin));
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(EnsureRegressionTribe(player, ladderman),
                    tiles.GetTileId(ladderCrenel.X, ladderCrenel.Y)), "native AttachLadderToWall rejected the low diagonal crenel");
                Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(EnsureRegressionTribe(player, assassin), assassinCrenel.X, assassinCrenel.Y),
                    "native move order of the Assassin onto the low diagonal crenel was rejected");
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks), lastLog = start;
            yield return new Until("ladder raised at the diagonal crenel row", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                Runner.Require(now < start + 1500, "no ladder stood at the diagonal crenel row within 1500 ticks");
                lock (WorldActions.Engine())
                {
                    var tiles = GameTileManagerAPI.Instance;
                    // Ladder foot marker 0x800000 (0x1950B0) on a ground tile next to the crenel.
                    return GroupSquare(ladderCrenel, 1).Any(t => tiles.IsTileInsideMapBounds(t.X, t.Y) &&
                        ((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(t.X, t.Y)) & 0x800000) != 0);
                }
            });
            int published = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("ladder geometry published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= published + 25);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(EnsureRegressionTribe(player, spear), ladderCrenel.X, ladderCrenel.Y),
                    "native move order of the spearman onto the laddered diagonal crenel was rejected");
            }
            start = lastLog = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("spearman and Assassin stand on the low diagonal crenels", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                if (now - lastLog >= 300)
                {
                    lastLog = now;
                    AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_CLIMB tick={now - start} spear={DescribeRegressionActor(spear)} assassin={DescribeRegressionActor(assassin)}");
                }
                Runner.Require(now < start + 2500, "the climbers did not reach the low diagonal crenels within 2500 ticks");
                return ReadDiagonalActorTile(spear) == ladderCrenel && ReadDiagonalActorTile(assassin) == assassinCrenel;
            });
            AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_CLIMB reached ladder={ladderCrenel} assassin={assassinCrenel} " +
                $"spear={DescribeRegressionActor(spear)} assassinUnit={DescribeRegressionActor(assassin)}");
        }

        private static IEnumerable<Wait> DiagonalTowerCleanup(Step step)
        {
            int[] actors;
            lock (WorldActions.Engine())
            {
                actors = diagonalTowerActors.Where(IsAlive).ToArray();
                foreach (int id in actors)
                    Runner.Require(TryRemoveDiagonalTowerActor(id), $"test unit {id} could not be marked for deletion");
                diagonalTowerActors.Clear();
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("test units removed", () =>
            {
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 600, "test units still alive 600 ticks after deletion");
                lock (WorldActions.Engine()) return actors.All(id => !IsAlive(id));
            });
            AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_CLEANUP removed={actors.Length}");
        }

        private static unsafe bool TryRemoveDiagonalTowerActor(int id) =>
            APIShared.UnitAccess.TryGetById(id, out GameUnit* _, out _) && GameUnitManagerAPI.Instance.DeleteUnitSafe(id);

        private static unsafe (int X, int Y) ReadDiagonalActorTile(int id)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && UnitAccess.IsReallyAlive(unit)
                    ? (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) : (-1, -1);
        }

        private static unsafe int FindDiagonalDockedTower(int towerOwner, (int X, int Y) centre)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int y = centre.Y - 5; y <= centre.Y + 5; y++)
            for (int x = centre.X - 5; x <= centre.X + 5; x++)
            {
                int building = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
                if (building != 0 && BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) && entry != null &&
                    entry->r_BuildingType == eStructs.STRUCT_SIEGE_TOWER && entry->r_PlayerIdOwner == towerOwner &&
                    entry->r_AliveState == AliveState.IsAlive)
                    return building;
            }
            return 0;
        }

        private static unsafe string DescribeDiagonalDock(int building)
        {
            if (building == 0 || !BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) || entry == null) return "dock=none";
            int size = Math.Max(1, (int)entry->r_OccupyTileGridSize);
            var dock = (entry->r_TilePositionXBegin + size / 2, entry->r_TilePositionYBegin + size / 2);
            var tiles = GameTileManagerAPI.Instance;
            // Tower tiles = every tile whose building layer names the tower (3x3 square plus a diagonal deck).
            diagonalTowerDock = dock;
            var towerTiles = TowerTilesAround(building, dock);
            var touched = new List<(int, int)>();
            foreach (var t in towerTiles)
            foreach (var n in GroupSquare(t, 1))
                if (!touched.Contains(n) && tiles.IsTileInsideMapBounds(n.X, n.Y) &&
                    (tiles.GetTilePropertyFlag(tiles.GetTileId(n.X, n.Y)) & TilePropertyFlag.IsWall) != 0)
                    touched.Add(n);
            diagonalTowerTouched = touched;
            // 0x400000 = high crenel: 0xD86F0 builds no edge into it.
            int low = touched.Count(t => ((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(t.Item1, t.Item2)) & 0x400000) == 0);
            // Reachable = wall tiles a direction byte of a tower tile actually leads to (the native edge, not adjacency).
            var paths = GamePathingManagerAPI.Instance;
            var reachable = new List<(int X, int Y)>();
            foreach (var t in towerTiles)
            for (int d = 0; d < 8; d++)
            {
                var n = (X: t.X + TowerEdgeDx[d], Y: t.Y + TowerEdgeDy[d]);
                if (reachable.Contains(n) || !tiles.IsTileInsideMapBounds(n.X, n.Y) ||
                    (tiles.GetTilePropertyFlag(tiles.GetTileId(n.X, n.Y)) & TilePropertyFlag.IsWall) == 0) continue;
                if (paths.HasPathEdge(t.X, t.Y, (PackedPathDirection)d)) reachable.Add(n);
            }
            diagonalTowerReachable = reachable;
            return $"dock={dock} size={size} offset=({dock.Item1 - diagonalTowerCentre.X},{dock.Item2 - diagonalTowerCentre.Y}) " +
                $"towerTiles={towerTiles.Count} deck=[{string.Join(" ", towerTiles.Where(t => Math.Max(Math.Abs(t.X - dock.Item1), Math.Abs(t.Y - dock.Item2)) > 1))}] " +
                $"reachableWalls={reachable.Count} [{string.Join(" ", reachable)}] touchedWalls={touched.Count} enterable={low} [{string.Join(" ", touched.Select(t => $"{t}:0x{(uint)tiles.GetTilePropertyFlag(tiles.GetTileId(t.Item1, t.Item2)):X}"))}]";
        }

        private static List<(int X, int Y)> TowerTilesAround(int building, (int X, int Y) dock)
        {
            var tiles = GameTileManagerAPI.Instance;
            return GroupSquare(dock, 5).Where(t => tiles.IsTileInsideMapBounds(t.X, t.Y) &&
                tiles.GetTileBuildingId(tiles.GetTileId(t.X, t.Y)) == building).ToList();
        }

        private static string diagonalTowerFixtureSave;

        // args: [alternate|high]. alternate = BugfixesAndQoL's diagonal rule (FixDiagonalCrenelHeights or the
        // checkerboard): high exactly for odd x; high = Vanilla, every diagonal piece logically high (0x400000).
        private static IEnumerable<Wait> DiagonalTowerExpectCrenelHeights(Step step)
        {
            string expect = step.Arg(0);
            Runner.Require(expect == "alternate" || expect == "high", "ExpectCrenelHeights expects alternate|high");
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("crenel row drawn and normalized", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 20);
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(diagonalTowerCrenelRow.Count == 11, "ExpectCrenelHeights needs a deployed crenel row");
                var wrong = new List<string>();
                var row = new List<string>();
                foreach (var c in diagonalTowerCrenelRow)
                {
                    uint flags = (uint)tiles.GetTilePropertyFlag(tiles.GetTileId(c.X, c.Y));
                    bool high = (flags & 0x400000) != 0;
                    bool wanted = expect == "high" || (c.X & 1) != 0;
                    row.Add($"{c}:{(high ? "H" : "L")}");
                    if ((flags & 0x100) == 0) wrong.Add($"{c}:no-wall");
                    else if (high != wanted) wrong.Add($"{c}:{(high ? "high" : "low")}");
                }
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_CRENEL_HEIGHTS expect={expect} row=[{string.Join(" ", row)}]");
                Runner.Require(wrong.Count == 0, $"crenel heights differ from {expect}: {string.Join(" ", wrong)}");
            }
        }

        // Saves the running match (like an old save made without the fix); LoadFixture loads it from the menu.
        private static IEnumerable<Wait> DiagonalTowerSaveFixture(Step step)
        {
            string path = System.IO.Path.Combine(ConfigSettings.GetSavesPath(),
                System.IO.Path.GetFileNameWithoutExtension(PatrolSavePath()) + "-crenels-" + step.Id + ".sav");
            Runner.Require(!System.IO.File.Exists(path), "the crenel fixture save already exists");
            yield return new Until("game safe to save", () => Director.instance.SafeToSave());
            lock (WorldActions.Engine())
            {
                var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
                int centreX = -1, centreY = -1;
                GameMap.instance.getRotationCentre(ref centreX, ref centreY);
                Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false),
                    "the game rejected the crenel fixture save");
            }
            yield return new Until("crenel fixture save written", () => System.IO.File.Exists(path) && new System.IO.FileInfo(path).Length > 0);
            diagonalTowerFixtureSave = path;
            AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_FIXTURE_SAVED path={path}");
        }

        private static IEnumerable<Wait> DiagonalTowerLoadFixture(Step step)
        {
            string path = diagonalTowerFixtureSave;
            Runner.Require(path != null && System.IO.File.Exists(path), "no crenel fixture save");
            try
            {
                long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
                foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-native", Args = new[] { path } })) yield return wait;
                Runner.Require(Interlocked.Read(ref FrameworkPlugin.StartedSession) != session, "the load did not start a new mission session");
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_FIXTURE_LOADED path={path}");
            }
            finally
            {
                diagonalTowerFixtureSave = null;
                try { System.IO.File.Delete(path); } catch (Exception error) { AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_SAVE_KEPT path={path} {error.Message}"); }
            }
        }

        // Kills the docked tower unit through native melee damage (KillUnit) instead of deleting its building:
        // the death path must remove the deck tiles like the demolition path (0xB8310 -> 0x61FC0 -> 0x62F60).
        private static IEnumerable<Wait> DiagonalTowerKill(Step step)
        {
            int building = diagonalTowerBuilding, unit = diagonalTowerUnit;
            (int X, int Y) dock;
            lock (WorldActions.Engine())
            {
                Runner.Require(building != 0 && IsAlive(unit), "Kill needs a docked, living tower");
                dock = diagonalTowerDock;
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_KILL building={building} towerTiles={TowerTilesAround(building, dock).Count} tower={DescribeRegressionActor(unit)}");
                Runner.Require(WorldActions.TryKillUnit(unit), "the docked tower disappeared before it could be killed");
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("killed tower building and deck removed", () =>
            {
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 1200, "tower tiles still present 1200 ticks after the kill");
                lock (WorldActions.Engine()) return !IsAlive(unit) && TowerTilesAround(building, dock).Count == 0;
            });
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var flagged = GroupSquare(dock, 6).Where(t => tiles.IsTileInsideMapBounds(t.X, t.Y) &&
                    ((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(t.X, t.Y)) & 0x10000000) != 0).ToList();
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_KILLED building={building} remainingDockFlags=[{string.Join(" ", flagged)}]");
                Runner.Require(flagged.Count == 0, "dock flag 0x10000000 left on tiles after the tower died");
            }
            diagonalTowerBuilding = 0;
        }

        // Removes the docked tower building and requires that no tile around it still names it or keeps
        // the dock flag 0x10000000 (the deck tiles are mod-owned and must disappear with the square).
        private static IEnumerable<Wait> DiagonalTowerRemove(Step step)
        {
            int building = diagonalTowerBuilding;
            (int X, int Y) dock;
            lock (WorldActions.Engine())
            {
                Runner.Require(building != 0, "Remove needs a docked tower");
                dock = diagonalTowerDock;
                var before = TowerTilesAround(building, dock);
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_REMOVE building={building} towerTiles={before.Count}");
                Runner.Require(GameBuildingManagerAPI.Instance.DeleteBuildingSafe(building), "DeleteBuildingSafe rejected the tower building");
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("tower building and deck removed", () =>
            {
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 600, "tower tiles still present 600 ticks after deletion");
                lock (WorldActions.Engine()) return TowerTilesAround(building, dock).Count == 0;
            });
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var flagged = GroupSquare(dock, 6).Where(t => tiles.IsTileInsideMapBounds(t.X, t.Y) &&
                    ((uint)tiles.GetTilePropertyFlag(tiles.GetTileId(t.X, t.Y)) & 0x10000000) != 0).ToList();
                AcceptLog.Info($"PATHFINDING_DIAGONAL_TOWER_REMOVED building={building} remainingDockFlags=[{string.Join(" ", flagged)}]");
                Runner.Require(flagged.Count == 0, "dock flag 0x10000000 left on tiles after the tower was removed");
            }
            diagonalTowerBuilding = 0;
        }
    }
}
