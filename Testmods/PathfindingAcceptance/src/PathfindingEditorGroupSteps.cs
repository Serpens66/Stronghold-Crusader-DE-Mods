using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    // G7 (Pathfinding/Anforderungen.md): map editor with a selection owned by an AI player. The blank editor map has
    // no Keeps or Lords, so this file builds the g15-g18 world without them: a hostile wall ring, the own moat island
    // and the editor player set to an AI slot. Interior stairs, Hovel and the own slotless ladder come from the
    // existing steps (PrepareLadderBuildingAttack, AttachLadder); the cases are PathfindingGroupRules.Move/AttackUnit,
    // which click through the real map input (scenario SP-pathfinding-editor-groups).
    internal static partial class PathfindingHoverSteps
    {
        private sealed class EditorGroupRestore
        {
            internal int ActivePlayer, AiOwner, WallOwner, AiOwnerTeam, WallOwnerTeam;
            internal Enums.AILords AiOwnerLord;
        }

        private static EditorGroupRestore editorGroupRestore;

        private static void RegisterEditorGroupSteps()
        {
            Runner.Register("PathfindingEditorGroups.Prepare", EditorGroupPrepare);
            Runner.Register("PathfindingEditorGroups.Island", EditorGroupIsland);
            Runner.Register("PathfindingEditorGroups.ExpectAiSelection", EditorGroupExpectAiSelection);
            Runner.Register("PathfindingEditorGroups.Restore", EditorGroupRestoreStep);
        }

        private static void RequireLocalEditor()
        {
            var context = FrameworkPlugin.LastContext;
            Runner.Require(context != null && context.IsEditor && !context.Mode.IsRealMultiplayer,
                $"the editor group fixture needs a local map editor mission, found {context?.Mode.ToDiagnosticString() ?? "<none>"}");
        }

        // The ring (13x13), the dry approach west of it and the island 22 tiles further west need one level land block.
        // The playable map is a diamond in the 800x800 grid, so the convex block is inside iff its four corners are;
        // tiles outside it have no valid tile ID (series 23: the height read of an outside centre threw).
        private static bool IsEditorGroupSite((int X, int Y) center, int half)
        {
            var tiles = GameTileManagerAPI.Instance;
            int minX = center.X - half - 32, maxX = center.X + half + 6, minY = center.Y - half - 6, maxY = center.Y + half + 6;
            if (!tiles.IsTileInsideMapBounds(minX, minY) || !tiles.IsTileInsideMapBounds(maxX, minY) ||
                !tiles.IsTileInsideMapBounds(minX, maxY) || !tiles.IsTileInsideMapBounds(maxX, maxY)) return false;
            int height = tiles.GetTileHeight(tiles.GetTileId(center.X, center.Y));
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                if (!IsFreeGround(x, y)) return false;
                int tile = tiles.GetTileId(x, y);
                if (tiles.GetTileHeight(tile) != height || tiles.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand) return false;
            }
            return true;
        }

        // args: [aiOwner=2] [wallOwner=3]. Fixes the editor player to the AI slot (lord SK_RAT, team 1) and the wall
        // owner to the hostile team 2, then builds the closed hostile ring on level ground near the map centre.
        private static IEnumerable<Wait> EditorGroupPrepare(Step step)
        {
            RequireLocalEditor();
            RequireCursorLayout();
            ReadEffectiveSettings(moats: true);
            int aiOwner = int.Parse(step.Arg(0, "2"), CultureInfo.InvariantCulture);
            int wallOwner = int.Parse(step.Arg(1, "3"), CultureInfo.InvariantCulture);
            var players = GamePlayerManagerAPI.Instance;
            Runner.Require(aiOwner != wallOwner && players.IsPlayerIdValid(aiOwner) && players.IsPlayerIdValid(wallOwner),
                $"invalid editor owners {aiOwner}/{wallOwner}");
            const int half = 6;
            lock (WorldActions.Engine())
            {
                var director = EditorDirector.instance;
                Runner.Require(director != null, "the editor director is missing");
                // Site first: a missing site must fail before any owner state of the editor changes.
                var tiles = GameTileManagerAPI.Instance;
                int size = tiles.GetCurrentMapSize();
                var middle = (X: GameTileManagerAPI.MAX_WIDTH / 2 + 10, Y: GameTileManagerAPI.MAX_HEIGHT / 2);
                var site = Enumerable.Range(0, 13).SelectMany(ring => Enumerable.Range(-ring, 2 * ring + 1)
                        .SelectMany(offset => new[]
                        {
                            (X: middle.X + offset * 8, Y: middle.Y - ring * 8), (X: middle.X + offset * 8, Y: middle.Y + ring * 8),
                            (X: middle.X - ring * 8, Y: middle.Y + offset * 8), (X: middle.X + ring * 8, Y: middle.Y + offset * 8)
                        }))
                    .FirstOrDefault(center => IsEditorGroupSite(center, half));
                Runner.Require(site != default, $"no level free editor site for ring, approach and island (map {size}, search centre {middle})");
                editorGroupRestore = new EditorGroupRestore
                {
                    ActivePlayer = director.ActivePlayerID, AiOwner = aiOwner, WallOwner = wallOwner,
                    AiOwnerLord = players.GetAILord(aiOwner),
                    AiOwnerTeam = players.GetPlayerTeam(aiOwner), WallOwnerTeam = players.GetPlayerTeam(wallOwner)
                };
                players.SetAILord(aiOwner, Enums.AILords.SK_RAT);
                players.SetPlayerTeam(aiOwner, 1);
                players.SetPlayerTeam(wallOwner, 2);
                director.SetEditorPlayerID(aiOwner);
                Runner.Require(players.IsAIPlayer(aiOwner) && !players.IsPlayerAlliedTo(aiOwner, wallOwner),
                    $"editor owners not fixed: ai={players.IsAIPlayer(aiOwner)} allied={players.IsPlayerAlliedTo(aiOwner, wallOwner)}");
                Runner.Require(director.ActivePlayerID == aiOwner && WorldActions.Local() == aiOwner,
                    $"the native editor player setter declined {aiOwner}: active={director.ActivePlayerID}");
                owner = aiOwner;
                enemy = wallOwner;
                regressionLadderId = 0;
                regressionLadderGlobalId = 0;
                ladderBarrier = null;
                wallCenter = site;
                west = wallCenter.X - half; east = wallCenter.X + half;
                north = wallCenter.Y - half; south = wallCenter.Y + half;
                // Not BuildWallRing: its stone precondition cannot hold in the editor (no stockpile, series 25: stone 0/0),
                // and none is needed there. CreateWall is c_game_build_wall 0x6F230, whose availability 0xCF640 returns 100
                // while the game type 0x3665F28 is 1 (GAMETYPE_BUILDER, editor), without reading stone (CRENELATED_WALLS.md). CheckWalls
                // below proves the result.
                WithLadderBarrierBuildRange(() =>
                {
                    var buildings = GameBuildingManagerAPI.Instance;
                    buildings.CreateWall(enemy, west, south, east, south, eMappers.MAPPER_WALL);
                    buildings.CreateWall(enemy, west, north, east, north, eMappers.MAPPER_WALL);
                    buildings.CreateWall(enemy, west, north, west, south, eMappers.MAPPER_WALL);
                    buildings.CreateWall(enemy, east, north, east, south, eMappers.MAPPER_WALL);
                    foreach (var point in RingTiles())
                        if (!IsStressWall(tiles, point.X, point.Y))
                            GameBuildingManagerAPI.Instance.CreateWall(enemy, point.X, point.Y, point.X, point.Y, eMappers.MAPPER_WALL);
                });
            }
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the hostile editor ring is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            CheckWalls(enemy);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                int inside = RegressionRegion(wallCenter), outside = RegressionRegion((west - 4, wallCenter.Y));
                Runner.Require(inside > 0 && outside > 0 && inside != outside, $"the editor ring did not separate ground components: {inside}/{outside}");
                AcceptLog.Info($"PATHFINDING_EDITOR_GROUPS_FIXTURE aiOwner={owner} lord={GamePlayerManagerAPI.Instance.GetAILord(owner)} " +
                    $"wallOwner={enemy} gameType={GamePlayerManagerAPI.Instance.GetCurrentGameTypeMode()} active={EditorDirector.instance.ActivePlayerID} center={wallCenter} ring={west},{north}..{east},{south} " +
                    $"components={inside}/{outside} map={GameTileManagerAPI.Instance.GetCurrentMapSize()}");
            }
        }

        // The own completed moat ring around a dry island 22 tiles west of the ladder approach (the island site of
        // PrepareLadderBarrier needs Keeps and Lords, which the blank editor map lacks).
        private static IEnumerable<Wait> EditorGroupIsland(Step step)
        {
            RequireLocalEditor();
            var fixture = new LadderBarrierFixture { Kind = "moat", Approach = (west - 4, wallCenter.Y + 1), Crest = (west, wallCenter.Y + 1) };
            ladderBarrier = null;
            lock (WorldActions.Engine())
            {
                var site = (X: west - 22, Y: wallCenter.Y + 1);
                var tiles = GameTileManagerAPI.Instance;
                int height = tiles.GetTileHeight(tiles.GetTileId(fixture.Approach.X, fixture.Approach.Y));
                Runner.Require(GroupSquare(site, 6).All(p => IsFreeGround(p.X, p.Y) &&
                        tiles.GetTileHeight(tiles.GetTileId(p.X, p.Y)) == height &&
                        tiles.GetTilePropertyFlag(tiles.GetTileId(p.X, p.Y)) == TilePropertyFlag.IsLand) &&
                    RegressionRegion(site) == RegressionRegion(fixture.Approach),
                    $"the editor island site {site} is not level free land of the approach component");
                WithLadderBarrierBuildRange(() => PlaceLadderBarrierMoat(fixture, site));
                AcceptLog.Info($"PATHFINDING_EDITOR_GROUPS_ISLAND owner={owner} site={site} approach={fixture.Approach}");
            }
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the own editor moat ring is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                VerifyLadderBarrierMoat(fixture.Start);
            }
            yield return new Until("portal records reflect the rebuilt editor components", () =>
                Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 23);
            lock (WorldActions.Engine())
            {
                VerifyLadderBarrier(fixture);
                ladderBarrier = fixture;
            }
        }

        // Ownership precondition of every G7 case, plus one probe Maceman of the AI owner that must stay unmarked (+0x428),
        // on its tile and without a new order (target tile, last tribe command) for 300 ticks: an AI routine ordering or
        // marking editor units would mix other causes into the G7 cases. Tribe and AI state are only logged: an idle
        // Maceman alternates natively between state 0 and the stationary idle animation 1 (handler 146A70 case 1 plays it
        // and returns to 0 via 181890; series 26 saw state 1), which is no AI activity.
        private static IEnumerable<Wait> EditorGroupExpectAiSelection(Step step)
        {
            RequireLocalEditor();
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(owner > 0 && editorGroupRestore != null && editorGroupRestore.AiOwner == owner,
                    "PathfindingEditorGroups.Prepare did not run in this editor session");
                Runner.Require(EditorDirector.instance.ActivePlayerID == owner && WorldActions.Local() == owner && players.IsAIPlayer(owner) &&
                    !players.IsPlayerAlliedTo(owner, enemy),
                    $"the editor selection is no longer AI-owned: active={EditorDirector.instance.ActivePlayerID} owner={owner} " +
                    $"ai={players.IsAIPlayer(owner)} allied={players.IsPlayerAlliedTo(owner, enemy)}");
            }
            if (step.Arg(0, "") == "no-probe")
            {
                AcceptLog.Info($"PATHFINDING_EDITOR_GROUPS_OWNER owner={owner} active={EditorDirector.instance.ActivePlayerID} ai=True");
                yield break;
            }
            (int X, int Y) tile;
            lock (WorldActions.Engine())
            {
                var pool = GroupStartPool("dry");
                Runner.Require(pool.Count > 0, "no free dry tile for the AI quiet probe");
                tile = pool[pool.Count - 1];
            }
            int probe = SpawnRegressionActor(owner, tile, eChimps.CHIMP_TYPE_MACEMAN);
            uint global = ReadRegressionActorIdentity(probe);
            var probeActors = new List<GroupActor> { new GroupActor { Id = probe, Global = global, Type = eChimps.CHIMP_TYPE_MACEMAN, Start = tile } };
            string state = "unread";
            try
            {
                yield return new Until("the AI quiet probe is live", () => IsAlive(probe));
                var before = ReadRegressionOrder(probe, global);
                int start = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("300 ticks with the AI quiet probe", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= start + 300);
                int tribe, mark, aiState;
                (int X, int Y) at;
                lock (WorldActions.Engine())
                {
                    tribe = RegressionTribe(probe);
                    mark = ReadEdgeGroupMark(probe, global);
                    aiState = ReadEdgeAiState(probe, global);
                    at = PathfindingShiftOrders.Tile(probe);
                }
                var after = ReadRegressionOrder(probe, global);
                state = $"tribe={tribe} mark={mark} aiState={aiState} at={at} start={tile} order={before}->{after}";
                Runner.Require(IsRegressionActorAlive(probe, global) && mark == 0 && at == tile &&
                    after.Target == before.Target && after.AIOrder == before.AIOrder,
                    $"precondition: a native AI routine changed the editor unit of the AI owner: {state}");
                AcceptLog.Info($"PATHFINDING_EDITOR_GROUPS_AI_QUIET owner={owner} active={EditorDirector.instance.ActivePlayerID} probe={probe}/{global} {state}");
            }
            finally
            {
                RemoveRegressionActor(probe, global);
            }
            foreach (Wait wait in RemoveGroupActors(probeActors)) yield return wait;
        }

        private static IEnumerable<Wait> EditorGroupRestoreStep(Step step)
        {
            var restore = editorGroupRestore;
            editorGroupRestore = null;
            if (restore == null) yield break;
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                players.SetAILord(restore.AiOwner, restore.AiOwnerLord);
                players.SetPlayerTeam(restore.AiOwner, restore.AiOwnerTeam);
                players.SetPlayerTeam(restore.WallOwner, restore.WallOwnerTeam);
                if (EditorDirector.instance != null && restore.ActivePlayer >= 1) EditorDirector.instance.SetEditorPlayerID(restore.ActivePlayer);
                AcceptLog.Info($"PATHFINDING_EDITOR_GROUPS_RESTORE active={EditorDirector.instance?.ActivePlayerID} " +
                    $"lord{restore.AiOwner}={players.GetAILord(restore.AiOwner)} teams={players.GetPlayerTeam(restore.AiOwner)}/{players.GetPlayerTeam(restore.WallOwner)}");
            }
        }
    }
}
