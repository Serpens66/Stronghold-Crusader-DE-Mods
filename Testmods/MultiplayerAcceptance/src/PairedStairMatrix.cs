using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Post = SHCDESE.Interop.Enums.AIDefensivePositionClass;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private static StairMatrix matrix;

        private static void RegisterStairMatrix()
        {
            Runner.Register("StairMatrix.Arm", _ => GameSteps.Do(() =>
            {
                matrix = new StairMatrix();
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "stair-matrix",
                    matrix.Tick, out string why, 460), why);
            }));
            Runner.Register("StairMatrix.View", MatrixView);
        }

        private static IEnumerable<Wait> MatrixView(Step step)
        {
            yield return new Until("tower access", () => matrix.Done || matrix.Error != null);
            Runner.Require(matrix.Error == null, matrix.Error);
            GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(matrix.Towers[step.Int(0)]);
            yield return new Delay(800);
        }

        private sealed unsafe class StairMatrix
        {
            private const int Ai = 3, Closed = 5, Count = Closed + 1;
            private static GameTileManagerAPI Map => GameTileManagerAPI.Instance;
            private static GamePlayerManagerAPI Players => GamePlayerManagerAPI.Instance;
            private static GamePathingManagerAPI Path => GamePathingManagerAPI.Instance;
            private readonly CastleBattle world = new CastleBattle("engines");
            private readonly eMappers[] types = { eMappers.MAPPER_TOWER1, eMappers.MAPPER_TOWER2,
                eMappers.MAPPER_TOWER3, eMappers.MAPPER_TOWER4, eMappers.MAPPER_TOWER5, eMappers.MAPPER_TOWER4 };
            internal readonly int[] Towers = new int[Count];
            private readonly int[] x = new int[Count], y = new int[Count], roof = new int[Count], repaired = new int[Count];
            private readonly Dictionary<int,int> houses = new Dictionary<int,int>();
            internal bool Done;
            internal string Error;

            internal void Tick(int tick)
            {
                if (tick < 300 || Done || Error != null) return;
                try
                {
                    if (tick == 300) Prepare();
                    if (tick == 500) InitialAccess();
                    if (tick == 950) Demolish();
                    if (tick == 1300) Plan();
                    if (tick >= 1400 && tick % 100 == 0) Observe(tick);
                }
                catch (Exception e) { Error = tick + " " + e; AcceptLog.Info("STAIRMATRIX FAIL " + Error); }
            }

            private int Tile(int i, int dx, int dy) => Map.GetTileId(x[i]+dx, y[i]+dy);
            private int Size(int i) => BuildingScales.GetScale(types[i]);

            private bool Clear(int i, int tx, int ty, int home)
            {
                for (int j = 0; j < i; j++)
                    if (Math.Abs(tx-x[j]) < 22 && Math.Abs(ty-y[j]) < 22) return false;
                if (!Map.IsTileInsideMapBounds(tx,ty) || Path.GetPathComponentId(tx,ty) != home) return false;
                int h = Map.GetTileHeight(Map.GetTileId(tx,ty));
                for (int a = -8; a <= 13; a++)
                for (int b = -8; b <= 13; b++)
                {
                    if (!Map.IsTileInsideMapBounds(tx+a,ty+b)) return false;
                    int tile = Map.GetTileId(tx+a,ty+b);
                    if (Map.GetTileHeight(tile) != h || Map.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand ||
                        !Map.IsTileWalkableAndUnoccupied(tile) || Map.GetTileBuildingId(tile) != 0 ||
                        Map.GetTileVegetationId(tile) != 0 || Path.GetPathComponentIdByTileId(tile) != home) return false;
                }
                return true;
            }

            private void Prepare()
            {
                Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer && Players.IsAIPlayer(Ai), "AI in MP");
                var door = Players.GetPlayerKeepDoorPosition(Ai);
                int home = Path.GetPathComponentId(door.X,door.Y);
                Runner.Require(home > 0, "keep door");
                var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
                int old = range.GetValue();
                try
                {
                    range.SetValue(Map.GetCurrentMapSize());
                    for (int i = 0; i < Count; i++)
                    {
                        for (int r = 18; r <= 110 && x[i] == 0; r += 4)
                        for (int a = -r; a <= r && x[i] == 0; a += 4)
                        for (int b = -r; b <= r && x[i] == 0; b += Math.Abs(a) == r ? 4 : 2*r)
                            if (Clear(i,door.X+a,door.Y+b,home)) { x[i]=door.X+a; y[i]=door.Y+b; }
                        Runner.Require(x[i] > 0, "clear area " + i);
                        Towers[i] = world.Place(x[i],y[i],types[i]);
                        int s = Size(i);
                        roof[i] = Tile(i,s/2,s/2);
                        Runner.Require(Map.GetTileBuildingId(roof[i]) == Towers[i] &&
                            Map.HasTilePropertyFlag(roof[i],TilePropertyFlag.IsElevated), "roof " + i);
                        AcceptLog.Info($"STAIRMATRIX site={i} type={types[i]} xy={x[i]},{y[i]} size={s} tower={Towers[i]}");
                    }
                }
                finally { range.SetValue(old); }
            }

            private bool Connected(int i)
            {
                var door = Players.GetPlayerKeepDoorPosition(Ai);
                int home = Path.GetPathComponentId(door.X,door.Y), top = Path.GetPathComponentIdByTileId(roof[i]);
                Runner.Require(home > 0 && top > 0, "components " + i);
                return Path.ArePathComponentsConnected(Ai,home,top);
            }

            private void Supply()
            {
                for (int i = 0; i < 5; i++) Players.TryAddGood(Ai,eGoods.STORED_STONE_BLOCKS,25);
                Runner.Require(Players.TryGetPlayerResourcesById(Ai,out GamePlayerResources* p) &&
                    p->r_TotalGoodsStoneBlocks >= 4*Count,"stone");
            }

            private void InitialAccess()
            {
                Supply();
                var bm = GameBuildingManagerAPI.Instance;
                for (int i = 0; i < Count; i++)
                {
                    int a = x[i]+Size(i), b = y[i]+Size(i)/2;
                    bm.CreateWall(Ai,a,b,a,b,eMappers.MAPPER_WALL);
                    bm.CreateWall(Ai,a+1,b,a+6,b,eMappers.MAPPER_STAIR);
                }
            }

            private void Demolish()
            {
                for (int i = 0; i < Count; i++)
                {
                    Measure(i,out int walls,out int steps);
                    Runner.Require(Connected(i) && walls == 1 && steps == 5, $"initial {i} walls={walls} steps={steps}");
                    for (int a = 6; a >= 0; a--)
                    {
                        int tile = Tile(i,Size(i)+a,Size(i)/2);
                        if (!Map.HasTilePropertyFlag(tile,TilePropertyFlag.IsStairs) && a != 0) continue;
                        Runner.Require((Map.GetTilePlayerOwnerId(tile)&7)+1 == Ai && Map.GetTileUnitId(tile) == 0 &&
                            Map.GetTileBuildingId(tile) == 0, "occupied " + i);
                        SHCDESE.Detours.BulkBuildingDetours.c_game_bulldoze_wall_hook_impl(Map.GetTileManager(),Ai,tile);
                    }
                }
            }

            private void House(int i, int dx, int dy)
            {
                int id = world.Place(x[i]+dx,y[i]+dy,eMappers.MAPPER_HOVEL);
                for (int a = 0; a < 4; a++)
                for (int b = 0; b < 4; b++) houses.Add(Tile(i,dx+a,dy+b),id);
            }

            private void Plan()
            {
                Supply();
                var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
                int old = range.GetValue();
                try
                {
                    range.SetValue(Map.GetCurrentMapSize());
                    for (int i = 3; i < Count; i++)
                    {
                        House(i,-5,1);
                        House(i,1,-5);
                        House(i,1,7);
                        if (i == Closed) House(i,7,1);
                    }
                }
                finally { range.SetValue(old); }
                var slots = Players.GetAIDefensivePositionTileIds(Ai,Post.Crossbowman);
                slots.Clear();
                for (int i = 0; i < Count; i++)
                {
                    Measure(i,out int walls,out int steps);
                    Runner.Require(!Connected(i) && walls == 0 && steps == 0,"not isolated " + i);
                    slots[i] = (uint)roof[i];
                }
                Runner.Require(Players.SetAIDefensivePositionCount(Ai,Post.Crossbowman,Count),"posts");
                AcceptLog.Info($"STAIRMATRIX isolated={Count} blockedTiles={houses.Count}");
            }

            private void Measure(int i, out int walls, out int steps)
            {
                walls = steps = 0;
                for (int a = -7; a <= 12; a++)
                for (int b = -7; b <= 12; b++)
                {
                    int tile = Tile(i,a,b);
                    if (Map.GetTileBuildingId(tile) != 0) continue;
                    if (Map.HasTilePropertyFlag(tile,TilePropertyFlag.IsStairs)) steps++;
                    else if (Map.HasTilePropertyFlag(tile,TilePropertyFlag.IsWall)) walls++;
                }
            }

            private void Observe(int tick)
            {
                foreach (var pair in houses)
                    Runner.Require(Map.GetTileBuildingId(pair.Key) == pair.Value,"house changed " + pair.Key);
                for (int i = 0; i < Count; i++)
                {
                    Measure(i,out int walls,out int steps);
                    bool connected = Connected(i);
                    if (tick == 3000 || tick == 3900)
                        AcceptLog.Info($"STAIRMATRIX t={tick} site={i} walls={walls} steps={steps} path={connected}");
                    if (i == Closed)
                    {
                        Runner.Require(!connected && walls == 0 && steps == 0,"blocked site modified");
                        continue;
                    }
                    if (repaired[i] == 0 && connected && walls == 1 && steps == 5)
                    {
                        repaired[i] = tick;
                        AcceptLog.Info($"STAIRMATRIX restored={i} t={tick}");
                    }
                    if (tick >= 3000 || repaired[i] != 0)
                        Runner.Require(connected && walls == 1 && steps == 5,$"access {i} walls={walls} steps={steps} path={connected}");
                }
                if (tick == 3900)
                {
                    AcceptLog.Info("STAIRMATRIX PASS");
                    Done = true;
                }
            }
        }
    }
}
