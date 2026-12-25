using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using APIShared;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    // Compares a quarry of the area construction of BugfixesAndQoL with one built by a normal click. The order goes to the
    // place where the released mouse button leaves it, so the build itself runs on the mod's own path.
    internal static unsafe class AreaQuarrySteps
    {
        private const int Size = 6;
        private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        internal static void Register()
        {
            Runner.Register("AreaQuarry.Pictures", Pictures);
            Runner.Register("AreaQuarry.Signpost", Signpost);
        }

        // RandomEvents builds its signposts itself. Its own method builds one here, a signpost of the map is the reference if there is one.
        private static IEnumerable<Wait> Signpost(Step step)
        {
            const int size = 2;
            var plugin = BepInEx.Bootstrap.Chainloader.PluginInfos["RandomEvents_Serp"].Instance;
            object runtime = plugin.GetType().GetField("runtime", Any).GetValue(plugin);
            object placement = runtime.GetType().GetField("signpostPlacement", Any).GetValue(runtime);
            MethodInfo spawn = placement.GetType().GetMethod("SpawnSignpost", Any), free = placement.GetType().GetMethod("IsFreeWalkableFootprint", Any);
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(WorldActions.Local());
            var posts = new List<(string Name, int Id)>();
            lock (WorldActions.Engine())
            {
                var ids = new List<int>();
                GameBuildingManagerAPI.Instance.GetAllBuildings(ids, buildingType: eStructs.STRUCT_SIGNPOST);
                if (ids.Count != 0) posts.Add(("map", ids[0]));
                for (int radius = 12; radius < 60 && posts.All(post => post.Name != "mod"); radius += 2)
                    foreach (var (dx, dy) in new[] { (radius, 0), (-radius, 0), (0, radius), (0, -radius) })
                    {
                        object[] at = { (int)door.X + dx, (int)door.Y + dy };
                        if (!(bool)free.Invoke(null, at)) continue;
                        int id = (int)spawn.Invoke(placement, at);
                        if (id <= 0) continue;
                        posts.Add(("mod", id));
                        break;
                    }
            }
            Runner.Require(posts.Any(post => post.Name == "mod"), "RandomEvents built no signpost");
            foreach (Wait wait in Ticks(60)) yield return wait;
            var wrong = new List<string>();
            var drawn = new Dictionary<string, string>();
            for (int turn = 0; turn < 4; turn++)
            {
                foreach (var (name, id) in posts)
                {
                    (int X, int Y, int Variation, string Images) seen;
                    lock (WorldActions.Engine()) seen = DescribeSignpost(name, id, turn, size);
                    if (!drawn.ContainsKey(name)) drawn[name] = seen.Images;
                    if (seen.Images != drawn[name] || seen.Variation != WorldActions.AutomaticSpriteVariation)
                        wrong.Add($"{name} turn {turn}: variation {seen.Variation}, images {seen.Images}");
                    GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(seen.X + 1, seen.Y + 1));
                    yield return new Delay(800);
                    GameSteps.CaptureScreenshot($"signpost-{name}-turn{turn}");
                    yield return new Delay(300);
                }
                GameMap.instance.RotateMapRight();
                yield return new Delay(1000);
            }
            Runner.Require(wrong.Count == 0, string.Join("; ", wrong));
        }

        private static (int X, int Y, int Variation, string Images) DescribeSignpost(string name, int id, int turn, int size)
        {
            Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* building, out _), "no signpost " + id);
            var tiles = GameTileManagerAPI.Instance;
            int x = building->r_TilePositionXBegin, y = building->r_TilePositionYBegin;
            var images = tiles.GetGfxLayer();
            var values = new List<int>();
            for (int dy = 0; dy < size; dy++)
                for (int dx = 0; dx < size; dx++) values.Add(images[tiles.GetTileId(x + dx, y + dy)] & 0xFFFF);
            string shown = values.Min() + ".." + values.Max();
            AcceptLog.Info($"AREA_QUARRY_SIGNPOST {name} turn={turn} camera={GameMap.instance.CurrentRotation()} id={id} at={x},{y} variation={building->r_SpriteVariationIndex} images={shown}");
            return (x, y, building->r_SpriteVariationIndex, shown);
        }

        private static IEnumerable<Wait> Pictures(Step step)
        {
            int owner = WorldActions.Local();
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(owner);
            List<(int X, int Y)> sites;
            lock (WorldActions.Engine())
            {
                GamePlayerManagerAPI.Instance.AddPlayerGold(owner, 20000);
                for (int i = 0; i < 8; i++) GamePlayerManagerAPI.Instance.TryAddGood(owner, eGoods.STORED_WOOD_PLANKS, 25);
                sites = StoneSites((int)door.X, (int)door.Y);
            }
            AcceptLog.Info($"AREA_QUARRY_SITES count={sites.Count}");

            int area = 0, clicked = 0;
            foreach (var site in sites)
            {
                lock (WorldActions.Engine())
                    if (Occupied(site)) continue;
                if (area == 0)
                {
                    SubmitArea(owner, site);
                    foreach (Wait wait in Ticks(20)) yield return wait;
                    lock (WorldActions.Engine()) area = Quarry(owner, 0);
                }
                else
                {
                    Runner.Require(EngineInterface.StartMapperItem((int)eMappers.MAPPER_QUARRY) >= 0, "quarry refused");
                    EngineInterface.PlaceMapperItem((int)eMappers.MAPPER_QUARRY, site.X, site.Y, 0, owner, true, false, 1);
                    foreach (Wait wait in Ticks(20)) yield return wait;
                    EngineInterface.StartMapperItem(0);
                    lock (WorldActions.Engine()) clicked = Quarry(owner, area);
                    if (clicked != 0) break;
                }
            }
            Runner.Require(area != 0, "the area construction built no quarry");
            Runner.Require(clicked != 0, "the normal click built no quarry");
            foreach (Wait wait in Ticks(60)) yield return wait;

            var variation = new Dictionary<string, int>();
            for (int turn = 0; turn < 4; turn++)
            {
                foreach (var (name, id) in new[] { ("area", area), ("clicked", clicked) })
                {
                    int x, y;
                    lock (WorldActions.Engine())
                    {
                        var at = Describe(name, id, turn);
                        (x, y, variation[name]) = at;
                    }
                    GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x + Size / 2, y + Size / 2));
                    yield return new Delay(800);
                    GameSteps.CaptureScreenshot($"quarry-{name}-turn{turn}");
                    yield return new Delay(300);
                }
                GameMap.instance.RotateMapRight();
                yield return new Delay(1000);
            }
            Runner.Require(variation["area"] == variation["clicked"],
                $"the area quarry uses sprite variation {variation["area"]}, a clicked one {variation["clicked"]}");
        }

        private static (int X, int Y, int Variation) Describe(string name, int id, int turn)
        {
            Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* building, out _), "no quarry " + id);
            var tiles = GameTileManagerAPI.Instance;
            int x = building->r_TilePositionXBegin, y = building->r_TilePositionYBegin;
            var images = tiles.GetGfxLayer();
            var drawn = new List<int>();
            for (int dy = 0; dy < Size; dy++)
                for (int dx = 0; dx < Size; dx++) drawn.Add(images[tiles.GetTileId(x + dx, y + dy)] & 0xFFFF);
            int pile = building->r_StoneQuarry_StockPileBuildingId, pileVariation = -1;
            if (BuildingAccess.TryGetById(pile, out GameBuilding* linked, out _)) pileVariation = linked->r_SpriteVariationIndex;
            AcceptLog.Info($"AREA_QUARRY {name} turn={turn} camera={GameMap.instance.CurrentRotation()} id={id} at={x},{y} " +
                $"variation={building->r_SpriteVariationIndex} pile={pileVariation} images={drawn.Min()}..{drawn.Max()}");
            return (x, y, building->r_SpriteVariationIndex);
        }

        private static void SubmitArea(int owner, (int X, int Y) site)
        {
            object runtime = GameSteps.ResolveStatic("BugfixesAndQoL.AreaConstruction.AreaConstructionFeature::runtime");
            Type tile = GameSteps.FindType("BugfixesAndQoL.AreaConstruction.Tile");
            Type order = GameSteps.FindType("BugfixesAndQoL.AreaConstruction.QuarryOrder");
            MethodInfo fill = GameSteps.FindType("BugfixesAndQoL.AreaConstruction.QuarryLayout").GetMethod("Fill", Any);
            object New(Type type, params object[] args) => Activator.CreateInstance(type, Any & ~BindingFlags.Static, null, args, CultureInfo.InvariantCulture);
            var list = typeof(List<>).MakeGenericType(tile);
            var dragged = (IList)Activator.CreateInstance(list);
            var block = (IList)Activator.CreateInstance(list);
            Runner.Require((bool)fill.Invoke(null, new[] { dragged, block, New(tile, site.X, site.Y), New(tile, site.X + Size, site.Y) }), "no quarry block at " + site);
            Array reserved = Array.CreateInstance(tile, block.Count), build = Array.CreateInstance(tile, 1);
            block.CopyTo(reserved, 0);
            build.SetValue(New(tile, site.X, site.Y), 0);
            lock (WorldActions.Engine())
                runtime.GetType().GetField("quarryOrder", Any).SetValue(runtime,
                    New(order, FrameworkPlugin.Missions.Current.SessionId, owner, reserved, build));
        }

        // Cursor tiles with the eight natural stone tiles that the game requires below the 6x6 footprint, nearest first.
        private static List<(int X, int Y)> StoneSites(int nearX, int nearY)
        {
            var tiles = GameTileManagerAPI.Instance;
            bool Stone(int x, int y) => tiles.IsTileInsideMapBounds(x, y) && (tiles.GetTilePropertyFlag(tiles.GetTileId(x, y)) & TilePropertyFlag.HasStone) != 0;
            var found = new List<(int X, int Y)>();
            for (int y = 10; y < 790; y++)
                for (int x = 10; x < 790; x++)
                {
                    if (!Stone(x, y)) continue;
                    int count = 0;
                    for (int dy = -3; dy < 3; dy++)
                        for (int dx = -3; dx < 3; dx++) if (Stone(x + dx, y + dy)) count++;
                    if (count >= 8) found.Add((x, y));
                }
            return found.OrderBy(at => Math.Abs(at.X - nearX) + Math.Abs(at.Y - nearY)).Where((at, index) => index % 7 == 0).Take(60).ToList();
        }

        private static bool Occupied((int X, int Y) site)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int dy = -5; dy < 5; dy++)
                for (int dx = -5; dx < 5; dx++)
                    if (!tiles.IsTileInsideMapBounds(site.X + dx, site.Y + dy) || tiles.GetTileBuildingId(tiles.GetTileId(site.X + dx, site.Y + dy)) != 0) return true;
            return false;
        }

        private static int Quarry(int owner, int except)
        {
            var ids = new List<int>();
            GameBuildingManagerAPI.Instance.GetAllBuildings(ids, buildingType: eStructs.STRUCT_QUARRY);
            foreach (int id in ids)
                if (id != except && BuildingAccess.TryGetById(id, out GameBuilding* building, out _) && building->r_PlayerIdOwner == owner) return id;
            return 0;
        }

        private static IEnumerable<Wait> Ticks(int count)
        {
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until(count + " simulation ticks", () => Volatile.Read(ref FrameworkPlugin.Ticks) - start >= count);
        }
    }
}
