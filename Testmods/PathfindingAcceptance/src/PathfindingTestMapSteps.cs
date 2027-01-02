using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;

namespace InGameTestFramework
{
    // Read-only layout survey of the user's test map test_pathfinding.map (Pathfinding G15-G18). The offline
    // map file shows the structures but not what the skirmish start makes of them: the slot remap (0x94350 ->
    // 0xCFE00, LORD_SLOT_REMAP.md) reassigns map owners to lobby players, and only the running game publishes
    // path components. The survey therefore logs, per start-position permutation, the ownership of walls, moat
    // records, buildings and units plus the native path component grid, so the acceptance cases can be placed on
    // the map's real structures instead of guessed coordinates.
    internal static partial class PathfindingHoverSteps
    {
        private static void RegisterTestMapSteps()
        {
            Runner.Register("PathfindingTestMap.Survey", TestMapSurvey);
            Runner.Register("PathfindingTestMap.Fixture", TestMapFixture);
            Runner.Register("PathfindingTestMap.Ladder", TestMapLadder);
            Runner.Register("PathfindingTestMap.SiegeTower", TestMapSiegeTower);
        }

        // args: bbox:x0,y0,x1,y1 (inclusive). Logs one tile grid and one component grid row per line.
        private static IEnumerable<Wait> TestMapSurvey(Step step)
        {
            string box = step.Args.FirstOrDefault(arg => arg.StartsWith("bbox:", StringComparison.Ordinal));
            Runner.Require(box != null, "PathfindingTestMap.Survey needs bbox:x0,y0,x1,y1");
            int[] v = box.Substring(5).Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            Runner.Require(v.Length == 4 && v[0] <= v[2] && v[1] <= v[3], $"invalid {box}");
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                LogTestMapSurvey(v[0], v[1], v[2], v[3]);
            }
            yield break;
        }

        private static unsafe void LogTestMapSurvey(int x0, int y0, int x1, int y1)
        {
            var tiles = GameTileManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            var walls = tiles.GetWallOwnerLayer();
            var regions = tiles.GetPathConnectionLayer();
            int local = WorldActions.Local();
            AcceptLog.Info($"PATHFINDING_TESTMAP_SURVEY map={tiles.GetCurrentMapSize()} local={local} bbox=({x0},{y0})-({x1},{y1}) " +
                "legend: ' ' outside, '.' free land, ',' occupied land, '1'-'8' wall owner, 'a'-'i' moat record owner 0-8, " +
                "'~' moat without record, 'S' stairs, 'E' elevated, 'B' building, 'w' water");
            for (int player = 1; player <= 8; player++)
            {
                int keep = players.GetPlayerKeepId(player);
                int lord = players.GetLordUnitId(player);
                if (keep <= 0 && lord <= 0) continue;
                var door = players.GetPlayerKeepDoorPosition(player);
                AcceptLog.Info($"PATHFINDING_TESTMAP_PLAYER player={player} keep={keep} position={players.GetPlayerKeepPosition(player)} " +
                    $"door=({door.X},{door.Y}) lord={(lord > 0 ? DescribeRegressionActor(lord) : "none")} " +
                    $"allied={(player == local ? "self" : players.IsPlayerAlliedTo(local, player).ToString())}");
            }
            var regionSymbols = new Dictionary<int, char>();
            var regionCounts = new Dictionary<int, int>();
            const string symbols = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";
            var buildings = new SortedSet<int>();
            var units = new SortedSet<int>();
            var moatOwners = new SortedDictionary<string, int>();
            for (int y = y0; y <= y1; y++)
            {
                var layout = new StringBuilder(x1 - x0 + 1);
                var component = new StringBuilder(x1 - x0 + 1);
                for (int x = x0; x <= x1; x++)
                {
                    if (!tiles.IsTileInsideMapBounds(x, y))
                    {
                        layout.Append(' ');
                        component.Append(' ');
                        continue;
                    }
                    int tile = tiles.GetTileId(x, y);
                    TilePropertyFlag flags = tiles.GetTilePropertyFlag(tile);
                    int building = tiles.GetTileBuildingId(tile), unit = tiles.GetTileUnitId(tile);
                    if (building > 0) buildings.Add(building);
                    if (unit > 0) units.Add(unit);
                    char c;
                    if ((flags & TilePropertyFlag.IsMoat) != 0)
                    {
                        if (tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull)
                        {
                            int moatOwner = work.Pointer->r_OwnerPlayerId;
                            c = moatOwner >= 0 && moatOwner <= 8 ? (char)('a' + moatOwner) : '?';
                            string key = $"owner{moatOwner}/progress{work.Pointer->r_Progress}";
                            moatOwners[key] = moatOwners.TryGetValue(key, out int count) ? count + 1 : 1;
                        }
                        else
                        {
                            c = '~';
                            moatOwners["no-record"] = moatOwners.TryGetValue("no-record", out int count) ? count + 1 : 1;
                        }
                    }
                    else if ((flags & TilePropertyFlag.IsStairs) != 0) c = 'S';
                    else if ((flags & TilePropertyFlag.IsWall) != 0) c = (char)('1' + (walls[tile] & 7));
                    else if ((flags & TilePropertyFlag.IsElevated) != 0) c = 'E';
                    else if (building > 0 || (flags & TilePropertyFlag.IsBuilding) != 0) c = 'B';
                    else if ((flags & (TilePropertyFlag.Sea | TilePropertyFlag.River)) != 0) c = 'w';
                    else c = IsFreeGround(x, y) ? '.' : ',';
                    layout.Append(c);
                    int region = regions[tile];
                    if (region == 0) component.Append('#');
                    else
                    {
                        if (!regionSymbols.TryGetValue(region, out char symbol))
                        {
                            symbol = regionSymbols.Count < symbols.Length ? symbols[regionSymbols.Count] : '*';
                            regionSymbols[region] = symbol;
                        }
                        regionCounts[region] = regionCounts.TryGetValue(region, out int count) ? count + 1 : 1;
                        component.Append(symbol);
                    }
                }
                AcceptLog.Info($"PATHFINDING_TESTMAP_TILES y={y} x={x0} |{layout}|");
                AcceptLog.Info($"PATHFINDING_TESTMAP_REGIONS y={y} x={x0} |{component}|");
            }
            AcceptLog.Info("PATHFINDING_TESTMAP_REGION_LEGEND '#'=0 " +
                string.Join(" ", regionSymbols.Select(pair => $"{pair.Value}={pair.Key}({regionCounts[pair.Key]})")));
            AcceptLog.Info($"PATHFINDING_TESTMAP_MOATS {string.Join(" ", moatOwners.Select(pair => $"{pair.Key}:{pair.Value}"))}");
            foreach (int id in buildings)
                AcceptLog.Info(BuildingAccess.TryGetById(id, out GameBuilding* entry, out _) && entry != null
                    ? $"PATHFINDING_TESTMAP_BUILDING id={id}/{entry->r_GlobalId} type={entry->r_BuildingType} owner={entry->r_PlayerIdOwner} " +
                        $"alive={entry->r_AliveState} footprint=({entry->r_TilePositionXBegin},{entry->r_TilePositionYBegin})+{entry->r_OccupyTileGridSize}"
                    : $"PATHFINDING_TESTMAP_BUILDING id={id} unreadable");
            foreach (int id in units)
                AcceptLog.Info(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null
                    ? $"PATHFINDING_TESTMAP_UNIT owner={unit->r_ControllableForPlayerId} {DescribeRegressionActor(id)}"
                    : $"PATHFINDING_TESTMAP_UNIT id={id} unreadable");
        }

        // ---- Acceptance fixture on test_pathfinding.map (survey .work/a/grp-accept-run/020, 12.12.2026) ----
        // Human on keep place 2 (player 1), DoNothing on place 0 (player 2): the long double wall A (x373-374 at
        // y394-407) and all other map walls then belong to the AI. Its crest and the corridor west of it form one
        // path component that the east ground reaches only by ladder (the enclosure x380-384 is reachable over its
        // outer stairs and is not used as ladder target). The user's own objects (moat ring around the island,
        // docked siege tower, laddermen and troops) were placed for a map player without a keep place; the slot
        // remap leaves them with player 3, who takes no part in the match. The fixture therefore removes the foreign
        // units, deletes the foreign tower and hands the existing moat records to the local player (same tiles,
        // same completed state); everything else on the map stays unchanged.
        internal const string TestMapMoatKind = "testmap-moat";
        private static (int X, int Y) testMapCrest, testMapInside, testMapDefender, testMapDry, testMapCorridor, testMapLadderWall, testMapLadderFoot;
        private static (int X0, int Y0, int X1, int Y1) testMapMoatBox, testMapScanBox;

        private static int[] TestMapArg(Step step, string key, int count)
        {
            string arg = step.Args.FirstOrDefault(a => a.StartsWith(key + "=", StringComparison.Ordinal));
            Runner.Require(arg != null, $"{step.Id} needs {key}=<{count} comma separated values>");
            int[] values = arg.Substring(key.Length + 1).Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            Runner.Require(values.Length == count, $"{step.Id}: {arg} needs {count} values");
            return values;
        }

        private static (int X, int Y) TestMapTile(Step step, string key)
        {
            int[] values = TestMapArg(step, key, 2);
            return (values[0], values[1]);
        }

        private static bool IsTestMapFixture => ladderBarrier != null && ladderBarrier.Kind == TestMapMoatKind;

        // args: corridor=x0,y0,x1,y1 (walls bounding the ground behind the target wall) crest=x,y inside=x,y defender=x,y
        //       corridor-start=x,y island=x,y moat=x0,y0,x1,y1 dry=x,y scan=x0,y0,x1,y1
        private static IEnumerable<Wait> TestMapFixture(Step step)
        {
            RequireCursorLayout();
            ReadEffectiveSettings(moats: !step.Args.Contains("moats=off"), core: !step.Args.Contains("core=off"));
            PrepareRegressionWallReference();
            int[] corridor = TestMapArg(step, "corridor", 4), moat = TestMapArg(step, "moat", 4), scan = TestMapArg(step, "scan", 4);
            var island = TestMapTile(step, "island");
            testMapCrest = TestMapTile(step, "crest");
            testMapInside = TestMapTile(step, "inside");
            testMapDefender = TestMapTile(step, "defender");
            testMapCorridor = TestMapTile(step, "corridor-start");
            testMapDry = TestMapTile(step, "dry");
            testMapMoatBox = (moat[0], moat[1], moat[2], moat[3]);
            testMapScanBox = (scan[0], scan[1], scan[2], scan[3]);
            testMapLadderWall = testMapLadderFoot = default;
            ladderBarrier = null;
            List<(int Id, uint Global)> units, towers;
            lock (WorldActions.Engine())
            {
                Runner.Require(!GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(owner, enemy), "the AI must be hostile to the local player");
                units = RemoveTestMapForeignUnits(out string unitSummary);
                towers = DeleteTestMapForeignTowers();
                int claimed = ClaimTestMapMoat(out int moatTiles, out string previous);
                AcceptLog.Info($"PATHFINDING_TESTMAP_WORLD owner={owner} enemy={enemy} removedUnits={units.Count} [{unitSummary}] " +
                    $"deletedTowers=[{string.Join(",", towers.Select(t => $"{t.Id}/{t.Global}"))}] moatTiles={moatTiles} claimed={claimed} previousMoatOwners=[{previous}]");
            }
            yield return new Until("foreign map units and the foreign siege tower left the world", () =>
            {
                lock (WorldActions.Engine())
                    return units.All(u => RegressionIdentityRemoved(u.Id, u.Global)) && towers.All(t => !IsTestMapBuildingLive(t.Id, t.Global));
            });
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the cleared map is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                VerifyTestMapMoat();
                var tiles = GameTileManagerAPI.Instance;
                int islandRegion = RegressionRegion(island), dry = RegressionRegion(testMapDry), crest = RegressionRegion(testMapCrest);
                int inside = RegressionRegion(testMapInside), corridorStart = RegressionRegion(testMapCorridor), defender = RegressionRegion(testMapDefender);
                string components = $"island={islandRegion} dry={dry} crest={crest} inside={inside} corridorStart={corridorStart} defender={defender}";
                Runner.Require(IsStressWall(tiles, testMapCrest.X, testMapCrest.Y), $"crest target {testMapCrest} is not a wall tile of the AI");
                Runner.Require(islandRegion > 0 && dry > 0 && islandRegion != dry, $"the moat ring does not separate the island from the dry ground: {components}");
                Runner.Require(crest > 0 && crest != dry && crest != islandRegion, $"the target wall crest must be reachable only by ladder: {components}");
                Runner.Require(inside == crest && corridorStart == crest && defender == crest, $"the ground behind the wall must share the crest component: {components}");
                Runner.Require(IsFreeGround(island.X, island.Y) && IsFreeGround(testMapInside.X, testMapInside.Y) && IsFreeGround(testMapDefender.X, testMapDefender.Y),
                    "island, corridor target or defender tile is occupied");
                west = corridor[0]; north = corridor[1]; east = corridor[2]; south = corridor[3];
                wallCenter = testMapCrest;
                ladderBarrier = new LadderBarrierFixture
                {
                    Kind = TestMapMoatKind, Start = island, Companion = (island.X + 1, island.Y), Approach = testMapDry, Crest = testMapCrest
                };
                AcceptLog.Info($"PATHFINDING_TESTMAP_FIXTURE island={island} crest={testMapCrest} inside={testMapInside} defender={testMapDefender} " +
                    $"corridorStart={testMapCorridor} dry={testMapDry} corridor=({west},{north})-({east},{south}) {components}");
            }
        }

        // Every living unit of a third party (the map's player 3) and every military unit of the AI. Lords and the
        // AI's peasants stay so the match keeps both players; animals (owner 0) stay.
        private static unsafe List<(int Id, uint Global)> RemoveTestMapForeignUnits(out string summary)
        {
            var removed = new List<(int Id, uint Global)>();
            var counts = new SortedDictionary<string, int>();
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                if (unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId == 0) continue;
                int player = unit->r_ControllableForPlayerId;
                if (player == 0 || player == owner || unit->r_UnitChimp == eChimps.CHIMP_TYPE_LORD ||
                    player == enemy && unit->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT) continue;
                removed.Add((index + 1, unit->r_GlobalId));
                string key = $"p{player}:{unit->r_UnitChimp}";
                counts[key] = counts.TryGetValue(key, out int count) ? count + 1 : 1;
            }
            foreach (var unit in removed) RemoveRegressionActor(unit.Id, unit.Global);
            summary = string.Join(" ", counts.Select(pair => $"{pair.Key}x{pair.Value}"));
            return removed;
        }

        private static unsafe List<(int Id, uint Global)> DeleteTestMapForeignTowers()
        {
            var tiles = GameTileManagerAPI.Instance;
            var found = new Dictionary<int, uint>();
            for (int y = testMapScanBox.Y0; y <= testMapScanBox.Y1; y++)
            for (int x = testMapScanBox.X0; x <= testMapScanBox.X1; x++)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int id = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
                if (id <= 0 || found.ContainsKey(id) || !BuildingAccess.TryGetById(id, out GameBuilding* entry, out _) || entry == null ||
                    entry->r_BuildingType != eStructs.STRUCT_SIEGE_TOWER || entry->r_PlayerIdOwner == owner || entry->r_AliveState != AliveState.IsAlive) continue;
                found[id] = entry->r_GlobalId;
            }
            foreach (int id in found.Keys) GameBuildingManagerAPI.Instance.DeleteBuildingSafe(id);
            return found.Select(pair => (pair.Key, pair.Value)).ToList();
        }

        private static unsafe bool IsTestMapBuildingLive(int id, uint global) =>
            BuildingAccess.TryGetById(id, out GameBuilding* entry, out _) && entry != null && entry->r_GlobalId == global &&
            entry->r_AliveState == AliveState.IsAlive;

        // Hands the map's completed moat records inside the box to the local player. Pathfinding reads the owner
        // from the same native record byte (MoatWorkTask +0x0C, UnitCommandPathRuntime.MoatOwnerOffset).
        private static unsafe int ClaimTestMapMoat(out int moatTiles, out string previousOwners)
        {
            var tiles = GameTileManagerAPI.Instance;
            var previous = new SortedDictionary<string, int>();
            int claimed = 0;
            moatTiles = 0;
            for (int y = testMapMoatBox.Y0; y <= testMapMoatBox.Y1; y++)
            for (int x = testMapMoatBox.X0; x <= testMapMoatBox.X1; x++)
            {
                if (!IsGroupMoatTile(x, y)) continue;
                moatTiles++;
                string key = "no-record";
                if (tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull)
                {
                    key = $"owner{work.Pointer->r_OwnerPlayerId}/progress{work.Pointer->r_Progress}";
                    if (work.Pointer->r_OwnerPlayerId != owner)
                    {
                        work.Pointer->r_OwnerPlayerId = checked((byte)owner);
                        claimed++;
                    }
                }
                previous[key] = previous.TryGetValue(key, out int count) ? count + 1 : 1;
            }
            previousOwners = string.Join(" ", previous.Select(pair => $"{pair.Key}:{pair.Value}"));
            return claimed;
        }

        private static unsafe void VerifyTestMapMoat()
        {
            var tiles = GameTileManagerAPI.Instance;
            var wrong = new List<string>();
            int count = 0;
            for (int y = testMapMoatBox.Y0; y <= testMapMoatBox.Y1; y++)
            for (int x = testMapMoatBox.X0; x <= testMapMoatBox.X1; x++)
            {
                if (!IsGroupMoatTile(x, y)) continue;
                count++;
                bool record = tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull;
                if (!record || work.Pointer->r_OwnerPlayerId != owner)
                    wrong.Add($"({x},{y})/{(record ? $"owner{work.Pointer->r_OwnerPlayerId}" : "no-record")}");
            }
            Runner.Require(count > 0 && wrong.Count == 0, $"the island moat ring has {count} tiles, {wrong.Count} not owned by player {owner}: " +
                string.Join(", ", wrong.Take(12)));
        }

        // args: slot=1|2 wall=x,y foot=x,y. Slot 1 is the fixture's first ladder (regressionLadderId), slot 2 the second.
        private static IEnumerable<Wait> TestMapLadder(Step step)
        {
            int slot = TestMapArg(step, "slot", 1)[0];
            var wall = TestMapTile(step, "wall");
            var foot = TestMapTile(step, "foot");
            int outside, crest;
            lock (WorldActions.Engine())
            {
                Runner.Require(IsTestMapFixture, "PathfindingTestMap.Fixture must run first");
                Runner.Require(slot == 1 && regressionLadderId == 0 || slot == 2 && regressionLadderId != 0 && groupLadderId == 0,
                    $"ladder slot {slot} is not the next free slot");
                outside = RegressionRegion(foot);
                crest = RegressionRegion(wall);
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, wall.X, wall.Y) && IsFreeGround(foot.X, foot.Y) &&
                    outside > 0 && outside == RegressionRegion(testMapDry) && crest == RegressionRegion(testMapCrest),
                    $"ladder site wall={wall} foot={foot} needs a hostile target wall and a free foot on the dry ground ({outside}/{crest})");
            }
            int id = SpawnRegressionActor(owner, foot, eChimps.CHIMP_TYPE_LADDERMAN);
            yield return new Until("ladderman leaves native initialization", () => IsAlive(id));
            uint global = WallUnitGlobalId(id);
            if (slot == 1) { regressionLadderId = id; regressionLadderGlobalId = global; testMapLadderWall = wall; testMapLadderFoot = foot; }
            else { groupLadderId = id; groupLadderGlobal = global; }
            lock (WorldActions.Engine())
            {
                int tribe = EnsureRegressionTribe(owner, id);
                Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(tribe, GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y)),
                    $"native AttachLadderToWall rejected {wall}");
            }
            yield return new Until("the own slotless ladder connects the dry ground to the wall crest", () =>
                SlotlessLadderConnects(id, global, wall, outside, crest, owner));
            lock (WorldActions.Engine())
                AcceptLog.Info($"PATHFINDING_TESTMAP_LADDER slot={slot} unit={id}/{global} wall={wall} foot={foot} components={outside}/{crest} " +
                    $"slotless=[{SlotlessLadderState.Describe(id, global)}] nativeRecord={DescribeNativeLadderRecord(id)}");
        }

        // args: wall=x,y spawn=x,y crew=x,y|x,y|x,y|x,y. Places the own siege tower where the map's foreign tower stood.
        private static IEnumerable<Wait> TestMapSiegeTower(Step step)
        {
            var wall = TestMapTile(step, "wall");
            var spawn = TestMapTile(step, "spawn");
            string crewArg = step.Args.FirstOrDefault(a => a.StartsWith("crew=", StringComparison.Ordinal));
            Runner.Require(crewArg != null, "PathfindingTestMap.SiegeTower needs crew=x,y|x,y|x,y|x,y");
            var crewTiles = crewArg.Substring(5).Split('|').Select(p => p.Split(',').Select(v => int.Parse(v, CultureInfo.InvariantCulture)).ToArray())
                .Select(v => (X: v[0], Y: v[1])).ToList();
            lock (WorldActions.Engine())
            {
                Runner.Require(IsTestMapFixture && groupTowerBuilding == 0, "the map fixture is missing or a tower is already deployed");
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, wall.X, wall.Y), $"siege tower target {wall} is not a hostile wall tile");
                int dry = RegressionRegion(testMapDry);
                Runner.Require(GroupSquare(spawn, 1).All(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == dry),
                    $"no free 3x3 dry ground for the siege tower at {spawn}");
                Runner.Require(crewTiles.Count == 4 && crewTiles.All(p => IsFreeGround(p.X, p.Y) && RegressionRegion(p) == dry),
                    "the four engineer tiles must be free dry ground");
            }
            int towerUnit = SpawnRegressionActor(owner, spawn, eChimps.CHIMP_TYPE_SIEGE_TOWER);
            int[] crew = crewTiles.Select(tile => SpawnRegressionActor(owner, tile, eChimps.CHIMP_TYPE_ENGINEER)).ToArray();
            yield return new Until("siege tower and engineers leave native initialization", () => IsAlive(towerUnit) && crew.All(IsAlive));
            uint towerGlobal = ReadRegressionActorIdentity(towerUnit);
            uint[] crewGlobals = crew.Select(ReadRegressionActorIdentity).ToArray();
            lock (WorldActions.Engine())
                foreach (int engineer in crew)
                    Runner.Require(GameTribeManagerAPI.Instance.ManSiegeEquipmentEx(EnsureRegressionTribe(owner, engineer), towerUnit, unchecked((int)towerGlobal)),
                        $"native ManSiegeEquipment rejected engineer {engineer}");
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("four engineers mounted the siege tower", () =>
            {
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 1500, "the engineers did not mount the siege tower within 1500 ticks");
                return crew.Select((id, i) => IsGroupEngineerMounted(id, crewGlobals[i])).All(value => value);
            });
            lock (WorldActions.Engine())
            {
                int tribe = EnsureRegressionTribe(owner, towerUnit);
                Runner.Require(GameTribeManagerAPI.Instance.AttackWall(tribe, GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y)),
                    "native AttackWall rejected the manned siege tower");
            }
            start = Volatile.Read(ref FrameworkPlugin.Ticks);
            int lastLog = start;
            yield return new Until("the own siege tower deployed against the map wall", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                if (now - lastLog >= 300)
                {
                    lastLog = now;
                    AcceptLog.Info($"PATHFINDING_TESTMAP_TOWER_MOVE tick={now - start} tower={DescribeRegressionActor(towerUnit)}");
                }
                Runner.Require(now < start + 4000, "the siege tower did not deploy within 4000 ticks");
                lock (WorldActions.Engine()) return FindTestMapTower(wall);
            });
            int published = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("deployed tower geometry is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= published + 25);
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                int dry = RegressionRegion(testMapDry), deck = RegressionRegion(groupTowerWall), crest = RegressionRegion(testMapCrest);
                // G16: the tower must not break the ladders that already stand on the map's other wall.
                bool first = SlotlessLadderConnects(regressionLadderId, regressionLadderGlobalId, testMapLadderWall, RegressionRegion(testMapLadderFoot), crest, owner);
                AcceptLog.Info($"PATHFINDING_TESTMAP_TOWER building={groupTowerBuilding}/{groupTowerGlobal} unit={towerUnit}/{towerGlobal} wall={wall} " +
                    $"deck={groupTowerWall} components dry={dry} deck={deck} crest={crest} firstLadder={first} " +
                    $"ladders=[{SlotlessLadderState.Describe(regressionLadderId, regressionLadderGlobalId)}] second=[{SlotlessLadderState.Describe(groupLadderId, groupLadderGlobal)}]");
                Runner.Require(deck > 0 && deck == dry, $"the deployed tower deck is not joined to the dry ground ({deck}/{dry})");
                VerifyGroupLadders();
                Runner.Require(first, "G16: the first own ladder no longer connects after the tower deployed");
            }
        }

        private static unsafe bool FindTestMapTower((int X, int Y) wall)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int y = wall.Y - 4; y <= wall.Y + 4; y++)
            for (int x = wall.X - 5; x < wall.X; x++)
            {
                int building = tiles.GetTileBuildingId(tiles.GetTileId(x, y));
                if (building == 0 || !BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) || entry == null ||
                    entry->r_BuildingType != eStructs.STRUCT_SIEGE_TOWER || entry->r_PlayerIdOwner != owner ||
                    entry->r_AliveState != AliveState.IsAlive) continue;
                groupTowerBuilding = building;
                groupTowerGlobal = entry->r_GlobalId;
                groupTowerWall = (wall.X, entry->r_TilePositionYBegin + Math.Max(1, (int)entry->r_OccupyTileGridSize) / 2);
                return IsStressWall(tiles, groupTowerWall.X, groupTowerWall.Y);
            }
            return false;
        }

        // Start areas for PathfindingGroupRules.Move/AttackUnit and PathfindingGroupPatrol.Patrol on the map fixture.
        private static bool TryTestMapStartArea(string kind, out (int X, int Y) center, out IEnumerable<(int X, int Y)> area)
        {
            center = default;
            area = null;
            if (!IsTestMapFixture) return false;
            switch (kind)
            {
                case "testmap-dry":
                    center = testMapDry;
                    area = GroupSquare(center, 4);
                    return true;
                case "testmap-corridor":
                    center = testMapCorridor;
                    area = GroupSquare(center, 3).Where(p => p.X > west && p.X < east && p.Y > north && p.Y < south);
                    return true;
                default:
                    return false;
            }
        }

        // Targets on the map fixture: the hostile wall crest, the ground behind it, and the own moat island.
        private static GroupTarget ResolveTestMapTarget(string kind)
        {
            if (!kind.StartsWith("testmap-", StringComparison.Ordinal)) return null;
            Runner.Require(IsTestMapFixture, "PathfindingTestMap.Fixture must run first");
            (int X, int Y) tile;
            bool wall = false;
            switch (kind)
            {
                case "testmap-crest": tile = testMapCrest; wall = true; break;
                case "testmap-inside": tile = testMapInside; break;
                case "testmap-island": tile = ladderBarrier.Start; break;
                default: throw new StepFailure($"unknown map target {kind}");
            }
            int region = RegressionRegion(tile);
            Func<int, int, bool> surface = wall
                ? (Func<int, int, bool>)((x, y) => IsStressWall(GameTileManagerAPI.Instance, x, y) && RegressionRegion((x, y)) == region)
                : (x, y) => RegressionRegion((x, y)) == region && !IsGroupMoatTile(x, y) &&
                    (GameTileManagerAPI.Instance.GetTilePropertyFlag(GameTileManagerAPI.Instance.GetTileId(x, y)) & TilePropertyFlag.IsWall) == 0;
            Runner.Require(region > 0 && surface(tile.X, tile.Y) && (wall || IsFreeGround(tile.X, tile.Y)), $"map target {kind} {tile} is not usable");
            return new GroupTarget
            {
                Kind = kind, Tile = tile, Surface = surface,
                Arrived = id => IsTestMapActorOn(id, surface),
                Hover = wall
                    ? (Func<bool>)(() => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0)
                    : () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                        GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0
            };
        }

        private static unsafe bool IsTestMapActorOn(int id, Func<int, int, bool> surface)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    surface(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
        }

        // G17 defender for PathfindingGroupRules.AttackUnit on the map fixture: ground behind the wall, reached only
        // over the first own ladder (an own tower at the enclosure does not join this component).
        private static bool TryTestMapDefender(out (int X, int Y) tile)
        {
            tile = default;
            if (!IsTestMapFixture) return false;
            tile = testMapDefender;
            int crest = RegressionRegion(testMapCrest);
            Runner.Require(RegressionRegion(tile) == crest && IsFreeGround(tile.X, tile.Y), $"defender tile {tile} is occupied or not behind the wall");
            Runner.Require(RegressionRegion(testMapDry) != crest, "the dry ground reaches the target component without a ladder");
            Runner.Require(SlotlessLadderConnects(regressionLadderId, regressionLadderGlobalId, testMapLadderWall, RegressionRegion(testMapLadderFoot), crest, owner),
                "the first own ladder must connect the dry ground and the crest");
            return true;
        }
    }
}
