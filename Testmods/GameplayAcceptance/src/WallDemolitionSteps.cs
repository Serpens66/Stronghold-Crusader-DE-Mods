using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using SHCDESE.API;
using SHCDESE.Detours;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static class WallDemolitionSteps
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static Type Mod(string name) => GameSteps.FindType("BugfixesAndQoL.AreaDemolition." + name)
            ?? throw new StepFailure("Missing demolition type " + name);
        private static object Read(object obj, string name) => GameSteps.Read(obj.GetType(), obj, name, BindingFlags.Instance);
        private static object Call(object obj, string name, params object[] args) =>
            (obj.GetType().GetMethod(name, Instance) ?? throw new StepFailure("Missing " + name)).Invoke(obj, args);
        private static long Deadline() => Stopwatch.GetTimestamp() + Stopwatch.Frequency / 200;
        private static int Tick => Volatile.Read(ref FrameworkPlugin.Ticks);
        private static GameTileManagerAPI Tiles => GameTileManagerAPI.Instance;
        private static int Height(int id) => Tiles.GetHeightLayer()[id] - Tiles.GetDefaultHeightLayer()[id];
        private static int Damage(int id) => Tiles.GetDamageLayer()[id];
        private static bool Wall(int id) => (Tiles.GetTilePropertyFlag(id) & TilePropertyFlag.IsWall) != 0;
        private static string State(int[] ids) => string.Join(" ", ids.Select(id =>
            $"{id}:wall={Wall(id)},damage={Damage(id)},height={Height(id)},flags={Tiles.GetTilePropertyFlag(id)}"));

        private static (int X, int Y, int[] Ids) Build(int player)
        {
            var buildings = GameBuildingManagerAPI.Instance;
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(player);
            GamePlayerManagerAPI.Instance.TryAddGood(player, eGoods.STORED_STONE_BLOCKS, 25);
            for (int distance = 14; distance <= 36; distance += 2)
            foreach (int side in new[] { -1, 1 })
            for (int dx = -12; dx <= 12; dx += 6)
            {
                int x = (int)door.X + dx, y = (int)door.Y + side * distance;
                if (!Enumerable.Range(-1, 7).All(i => Tiles.IsTileInsideMapBounds(x+i, y) &&
                    Tiles.IsTileWalkableAndUnoccupied(Tiles.GetTileId(x+i, y)) && !Wall(Tiles.GetTileId(x+i, y)))) continue;
                int[] ids = Enumerable.Range(0, 5).Select(i => Tiles.GetTileId(x+i, y)).ToArray();
                if (ids.Select(id => Tiles.GetDefaultHeightLayer()[id]).Distinct().Count() != 1) continue;
                buildings.CreateWall(player, x, y, x+3, y, eMappers.MAPPER_WALL);
                if (!ids.Take(4).Any(Wall)) continue;
                buildings.CreateWall(player, x+4, y, x+4, y, eMappers.MAPPER_WOODWALL);
                Runner.Require(ids.All(Wall) && ids.All(id => Damage(id) == 0) &&
                    ids.Take(4).All(id => Height(id) == Height(ids[0]) && (Tiles.GetTilePropertyFlag(id) & TilePropertyFlag.IsLowWall) == 0) &&
                    (Tiles.GetTilePropertyFlag(ids[4]) & TilePropertyFlag.IsLowWall) != 0, "Invalid wall fixture " + State(ids));
                AcceptLog.Info($"SHIFT_WALL built tick={Tick} player={player} at={x},{y} " + State(ids));
                // Use the Extender's normal tile damage dispatch. No direct writes to the height or damage grids.
                int[] hits = { 0, 6, 14, 26, 0 };
                for (int i = 1; i <= 3; i++)
                    BulkBuildingDetours.c_game_buildingtile_take_damage_hook_impl(Tiles.GetTileManager(), ids[i], x+i, y, hits[i], 0, player, 0, 0);
                return (x, y, ids);
            }
            throw new StepFailure("No clear wall line near the keep");
        }

        internal static IEnumerable<Wait> Shift(Step step)
        {
            int player = WorldActions.Local();
            var feature = Mod("AreaDemolitionFeature");
            object runtime = GameSteps.Read(feature, null, "runtime", BindingFlags.Static);
            object network = GameSteps.Read(feature, null, "network", BindingFlags.Static);
            object native = Read(network, "native");
            Runner.Require((bool)Read(runtime, "LocalEnabled"), "Area demolition disabled");
            yield return new Until("demolition ready", () => (string)Read(network, "Status") == "Ready.");
            (int X, int Y, int[] Ids) site;
            lock (WorldActions.Engine()) site = Build(player);
            var ids = site.Ids;
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(site.X+2, site.Y));
            yield return new Delay(1200);
            GameSteps.CaptureScreenshot("shift-wall-before");
            yield return new Delay(600);
            int lowHeight;
            lock (WorldActions.Engine())
            {
                AcceptLog.Info($"SHIFT_WALL before tick={Tick} " + State(ids));
                lowHeight = Height(ids[4]);
                Runner.Require(ids.All(Wall) && Damage(ids[0]) == 0 && Damage(ids[4]) == 0 &&
                    ids.Take(4).Select(Damage).Distinct().Count() == 4 && ids.Take(4).Select(Height).Distinct().Count() == 4,
                    "Expected four surviving high walls with distinct damage and heights");
            }

            // Cover the very same visible rectangle first without Shift, then from a damaged high wall.
            var screen = Read(runtime, "screenSelection");
            var projection = Call(screen, "CaptureProjection");
            var area = Read(projection, "Viewport");
            object start = Call(native, "AtTile", site.X+2, site.Y, player);
            Runner.Require(start != null && (int)Read(start, "TileId") == ids[2], "Wrong start tile");
            ushort walls = (ushort)(1 << Convert.ToInt32(Enum.Parse(Mod("TargetGroup"), "Walls")));
            var spec = Activator.CreateInstance(Mod("SelectionSpec"), Instance, null, new object[] { walls, false, start }, null);
            var gesture = Activator.CreateInstance(Mod("SelectionGesture"), true);
            Call(gesture, "Begin", Read(area, "MinX"), Read(area, "MinY"), spec, Read(projection, "Flattened"));
            Call(gesture, "Move", Read(area, "MaxX"), Read(area, "MaxY"), true, 1f);
            foreach (bool shift in new[] { false, true })
            {
                if (shift) Runner.Require((bool)Call(gesture, "SetSameType", true), "Shift did not change selection");
                var selection = Read(gesture, "Selection");
                var preview = Call(native, "BeginPreviewPreparation", player, selection);
                object[] snapshot = { preview, 0L, false, null };
                yield return new Until("demolition snapshot", () => {
                    snapshot[1] = Deadline();
                    return (bool)Call(native, "TryStepPreviewPreparation", snapshot) && (bool)snapshot[2];
                });
                object[] capture = { Call(screen, "BeginGroundTileCapture", area, projection), 0L, null };
                yield return new Until("visible tile capture", () => {
                    capture[1] = Deadline();
                    return (bool)Call(screen, "StepGroundTileCapture", capture);
                });
                object[] ground = { Call(native, "BeginGroundPreparation", snapshot[3], capture[2], player, selection), 0L, false };
                yield return new Until("wall candidates", () => {
                    ground[1] = Deadline();
                    return (bool)Call(native, "TryStepGroundPreparation", ground) && (bool)ground[2];
                });
                object[] geometry = { Call(screen, "BeginHitGeometry", Read(snapshot[3], "HitCandidates"), projection, area), 0L, null };
                yield return new Until("screen rectangle", () => {
                    geometry[1] = Deadline();
                    return (bool)Call(screen, "StepHitGeometry", geometry);
                });
                var roots = (Array)Read(geometry[0], "SelectedRoots");
                var quote = Call(native, "BeginQuote", snapshot[3], roots, player, selection);
                object[] approved = { quote, 32, 0L, false, null };
                yield return new Until("approved walls", () => {
                    approved[2] = Deadline();
                    return (bool)Call(native, "TryStepQuote", approved) && (bool)approved[3];
                });
                var freeze = Mod("DemolitionPolicy").GetMethod("FreezeComponents", BindingFlags.Static | BindingFlags.NonPublic);
                var frozen = (Array)freeze.Invoke(null, new[] { Read(quote, "CompletedRoots") });
                int[] selected = frozen.Cast<object>().Select(t => (int)Read(t, "TileId")).OrderBy(id => id).ToArray();
                AcceptLog.Info($"SHIFT_WALL shift={shift} start={ids[2]} roots={roots.Length} approved={string.Join(",",selected)}");
                Runner.Require(selected.SequenceEqual(ids.Take(shift ? 4 : 5).OrderBy(id => id)), "Unexpected wall selection");
                if (!shift) continue;
                Runner.Require(Call(gesture, "Release", false).ToString() == "Area", "Expected an area drag");
                Call(network, "Submit", player, frozen);
            }
            yield return new Until("demolition applied", () => (string)Read(network, "Status") == "Demolition completed.");
            int finished = Tick;
            yield return new Until("post-demolition ticks", () => Tick >= finished + 20);
            lock (WorldActions.Engine())
            {
                AcceptLog.Info($"SHIFT_WALL after tick={Tick} " + State(ids));
                Runner.Require(ids.Take(4).All(id => !Wall(id) && Height(id) == 0) && Wall(ids[4]) &&
                    Height(ids[4]) == lowHeight && Damage(ids[4]) == 0, "Wrong surviving walls");
            }
            GameSteps.CaptureScreenshot("shift-wall-after");
            yield return new Delay(900);
        }
    }
}
