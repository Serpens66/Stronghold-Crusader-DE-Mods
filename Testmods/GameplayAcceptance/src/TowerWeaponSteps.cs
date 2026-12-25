using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using APIShared.ModSettings;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    // Mangonel, Ballista and Brazier on towers whose roof has a unit on every tile. The scenario runs one mission
    // with the BugfixesAndQoL setting and one without it. Hover and click use the managed entry the game itself
    // calls in placement mode (EngineInterface.PlaceMapperItem). Native facts: TOWER_DEVICE_PLACEMENT.md.
    internal static unsafe partial class TowerWeaponSteps
    {
        private const int RoofFlag = 0x10000000;
        private const int BuildingWeapon = 0x64CCEA1, BuildingStride = 0x32C;
        // Placement ghosts of the current frame: count and records {1, file, .., tile (+0x10), flags (+0x14)}.
        private const int Ghosts = 0x3A11DC0, GhostCount = Ghosts + 0x622248, GhostRecords = Ghosts + 0x6206F0, GhostStride = 0x1C;
        private const int ValidGhost = 5, InvalidGhost = 0x100005;
        private const int MountedCrewState = 5;
        // The camera helper ignores the terrain height and shows its target too high on this map.
        private const int CameraShift = 13;
        private const string SettingName = "EnableTowerWeaponsOnOccupiedTowers", SettingKey = "bugfixes.tower-weapons-on-occupied-towers";

        private sealed class Tower
        {
            internal int Id, X, Y;
            internal (int X, int Y)[] Roof;
            internal readonly List<(int Id, uint Global, (int X, int Y) Tile)> Units = new List<(int, uint, (int, int))>();
        }

        private readonly struct Weapon
        {
            internal Weapon(eMappers mapper, eChimps type, int ghost, int slot) { Mapper = mapper; Type = type; Ghost = ghost; Slot = slot; }
            internal readonly eMappers Mapper;
            internal readonly eChimps Type;
            internal readonly int Ghost, Slot;
        }

        private static readonly Weapon Mangonel = new Weapon(eMappers.MAPPER_MANGONEL, eChimps.CHIMP_TYPE_MANGONEL, 0x53, 1);
        private static readonly Weapon Ballista = new Weapon(eMappers.MAPPER_BALLISTA, eChimps.CHIMP_TYPE_BALLISTA, 0x78, 2);

        internal static void Register()
        {
            Runner.Register("TowerWeapons.Place", Place);
            Runner.Register("TowerWeapons.CheckSetting", CheckSetting);
            Runner.Register("TowerWeapons.Arm", Arm);
            Runner.Register("TowerWeapons.PlacePaired", PlacePaired);
            Runner.Register("TowerWeapons.Play", Play);
            Runner.Register("TowerWeapons.Pictures", Pictures);
            Runner.Register("TowerWeapons.SaveReload", SaveReload);
            Runner.Register("TowerWeapons.AfterLoad", AfterLoad);
            Runner.Register("TowerWeapons.Editor", InEditor);
        }

        private static IEnumerable<Wait> Place(Step step)
        {
            bool enabled = step.Arg(0) == "on";
            Runner.Require(enabled || step.Arg(0) == "off", "expected on or off");
            int owner = WorldActions.Local();
            int enemy = Enumerable.Range(1, 8).First(player => player != owner && GamePlayerManagerAPI.Instance.IsAIPlayer(player));
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(owner);
            var keep = (X: (int)door.X, Y: (int)door.Y);
            Tower mangonelTower, ballistaTower, emptyMangonelTower, emptyBallistaTower, smallTower, enemyTower;
            lock (WorldActions.Engine())
            {
                GamePlayerManagerAPI.Instance.AddPlayerGold(owner, 20000);
                mangonelTower = Build(owner, eMappers.MAPPER_TOWER4, keep);
                ballistaTower = Build(owner, eMappers.MAPPER_TOWER5, keep);
                emptyMangonelTower = Build(owner, eMappers.MAPPER_TOWER4, keep);
                emptyBallistaTower = Build(owner, eMappers.MAPPER_TOWER5, keep);
                smallTower = Build(owner, eMappers.MAPPER_TOWER3, keep);
                enemyTower = Build(enemy, eMappers.MAPPER_TOWER5, keep);
                if (enabled)
                    foreach (Tower tower in new[] { emptyBallistaTower, ballistaTower }) BuildStairs(tower, owner);
            }
            foreach (Wait wait in Ticks(20)) yield return wait;
            var all = new[] { mangonelTower, ballistaTower, emptyMangonelTower, emptyBallistaTower, smallTower, enemyTower };
            lock (WorldActions.Engine())
            {
                foreach (Tower tower in all) FindRoof(tower);
                Fill(mangonelTower, owner, 2);
                Fill(ballistaTower, owner, 0);
            }
            var filled = new[] { mangonelTower, ballistaTower };
            yield return new Until("all roof units are initialized", () => filled.All(tower => tower.Units.All(Alive)));
            foreach (Wait wait in Ticks(20)) yield return wait;
            foreach (Tower tower in filled)
                Runner.Require(FreeRoofTiles(tower) == 0, $"tower {tower.Id} still has {FreeRoofTiles(tower)} free roof tiles");

            // Vanilla has no unit check for the Brazier, so both missions expect the same result.
            foreach (Wait wait in PlaceBrazier(mangonelTower, owner)) yield return wait;

            foreach (var (tower, empty, weapon) in new[] { (mangonelTower, emptyMangonelTower, Mangonel), (ballistaTower, emptyBallistaTower, Ballista) })
            {
                // An empty tower works in both missions: a refusal below comes from the units alone. Its weapon
                // also gives the Vanilla position, which must not depend on the units.
                foreach (Wait wait in Hover(empty, weapon, owner, ValidGhost)) yield return wait;
                var emptyBefore = Weapons(owner, weapon.Type);
                Click(weapon, empty.Roof[empty.Roof.Length / 2], owner);
                foreach (Wait wait in ExpectWeapon(empty, weapon, owner, emptyBefore)) yield return wait;
                var expected = WeaponOffset(empty, weapon, owner);

                foreach (Wait wait in Hover(tower, weapon, owner, enabled ? ValidGhost : InvalidGhost)) yield return wait;
                var before = Weapons(owner, weapon.Type);
                // Every roof tile is occupied, so a single click position is enough for each result.
                Click(weapon, tower.Roof[tower.Roof.Length / 2], owner);
                if (enabled)
                {
                    foreach (Wait wait in ExpectWeapon(tower, weapon, owner, before)) yield return wait;
                    var offset = WeaponOffset(tower, weapon, owner);
                    Runner.Require(offset == expected, $"{weapon.Type} stands at {offset} on the full tower and at {expected} on an empty one");
                    // The remaining Vanilla rule still applies: one weapon per tower.
                    foreach (Wait wait in Hover(tower, weapon, owner, InvalidGhost)) yield return wait;
                    foreach (Wait wait in ExpectRefused(tower, weapon, owner, weapon.Slot, "second weapon")) yield return wait;
                }
                else
                {
                    foreach (Wait wait in ExpectRefused(tower, weapon, owner, 0, "full roof in Vanilla")) yield return wait;
                }
                foreach (Wait wait in Ticks(60)) yield return wait;
                RequireUnits(tower);
                AcceptLog.Info($"TOWER_WEAPONS mode={step.Arg(0)} weapon={weapon.Type} tower={tower.Id} units={tower.Units.Count} result={(enabled ? "placed" : "refused")}");
            }

            // Vanilla rules the feature must not touch.
            foreach (Wait wait in Hover(smallTower, Ballista, owner, InvalidGhost)) yield return wait;
            foreach (Wait wait in ExpectRefused(smallTower, Ballista, owner, 0, "too small tower")) yield return wait;
            foreach (Wait wait in Hover(enemyTower, Ballista, owner, InvalidGhost)) yield return wait;
            foreach (Wait wait in ExpectRefused(enemyTower, Ballista, owner, 0, "enemy tower")) yield return wait;
            if (enabled)
            {
                foreach (Wait wait in Man(mangonelTower, Mangonel, owner, mangonelTower.Units.Take(2).ToArray(), "roof")) yield return wait;
                // The empty tower shows that the route itself works; the full one adds only the units.
                foreach (Tower tower in new[] { emptyBallistaTower, ballistaTower })
                {
                    (int Id, uint Global, (int X, int Y) Tile)[] crew;
                    lock (WorldActions.Engine()) crew = GroundCrew(tower, owner);
                    yield return new Until("Engineers are initialized on the ground", () => crew.All(Alive));
                    Runner.Require(crew.All(unit => BuildingUnder(unit.Id) != tower.Id), "the Engineers must start on the ground");
                    foreach (Wait wait in Man(tower, Ballista, owner, crew, "ground")) yield return wait;
                }
            }
            foreach (Tower tower in filled)
            {
                RequireUnits(tower);
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(tower.X + 3 - CameraShift, tower.Y + 3 + CameraShift));
                yield return new Delay(700);
                GameSteps.CaptureScreenshot($"tower-weapons-{step.Arg(0)}-{tower.Id}");
                yield return new Delay(500);
            }
            AcceptLog.Info("TOWER_WEAPONS_PASS mode=" + step.Arg(0));
        }

        // Finds the option through the settings search and toggles its real checkbox. Expects the opened settings tab.
        private static IEnumerable<Wait> CheckSetting(Step step)
        {
            var model = (PresetLobbyModSettingsViewModel)GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLPlugin::skirmishGameOptionsAccess.settings");
            var property = model.GetType().GetProperty(SettingName);
            string title = (string)model.GetType().GetProperty(SettingName + "Text").GetValue(model);
            try
            {
                Runner.Require(model.System_ApplyModSettingsSearchTarget(SettingKey, title), "settings search rejected " + SettingKey);
                Noesis.CheckBox box = null;
                yield return new Until("visible checkbox " + title, () => (box = FindCheckBox(title)) != null);
                yield return new Delay(400);
                GameSteps.CaptureScreenshot("tower-weapons-setting");
                yield return new Delay(500);
                Runner.Require(box.IsChecked == true && (bool)property.GetValue(model), "the option is not on by default");
                box.IsChecked = false;
                yield return new Delay(200);
                Runner.Require(!(bool)property.GetValue(model), "the checkbox does not reach the setting");
                box.IsChecked = true;
                yield return new Delay(200);
                Runner.Require((bool)property.GetValue(model), "the checkbox does not switch the setting back on");
                AcceptLog.Info("TOWER_WEAPONS_SETTING title=" + title);
            }
            finally
            {
                property.SetValue(model, true);
                model.System_ClearModSettingsSearchCommand.Execute(null);
            }
        }

        private static Noesis.CheckBox FindCheckBox(string title)
        {
            foreach (NoesisView view in UnityEngine.Object.FindObjectsOfType<NoesisView>())
            {
                if (view == null || view.Content == null) continue;
                var pending = new Queue<Noesis.DependencyObject>();
                pending.Enqueue(view.Content);
                while (pending.Count > 0)
                {
                    Noesis.DependencyObject node = pending.Dequeue();
                    if (node is Noesis.CheckBox box && box.IsVisible && box.Content is Noesis.TextBlock text && text.Text == title) return box;
                    for (int i = 0; i < Noesis.VisualTreeHelper.GetChildrenCount(node); i++) pending.Enqueue(Noesis.VisualTreeHelper.GetChild(node, i));
                }
            }
            return null;
        }

        // Building tiles in and around a possible tower site.
        private static Dictionary<(int X, int Y), int> Around(int x, int y) =>
            (from atX in Enumerable.Range(x - 12, 30) from atY in Enumerable.Range(y - 12, 30)
             where GameTileManagerAPI.Instance.IsTileInsideMapBounds(atX, atY) && BuildingAt((atX, atY)) != 0
             select (atX, atY)).ToDictionary(at => at, at => BuildingAt(at));

        private static Tower Build(int player, eMappers mapper, (int X, int Y) keep)
        {
            var buildings = GameBuildingManagerAPI.Instance;
            var own = new HashSet<int>();
            var ids = new List<int>();
            foreach (eStructs type in new[] { eStructs.STRUCT_TOWER3, eStructs.STRUCT_TOWER4, eStructs.STRUCT_TOWER5 })
            {
                ids.Clear();
                buildings.GetAllBuildings(ids, buildingType: type);
                own.UnionWith(ids);
            }
            for (int radius = 10; radius <= 40; radius += 2)
                for (int dx = -radius; dx <= radius; dx += 2)
                    for (int dy = -radius; dy <= radius; dy += Math.Abs(dx) == radius ? 2 : 2 * radius)
                    {
                        int x = keep.X + dx, y = keep.Y + dy;
                        if (!GameTileManagerAPI.Instance.IsTileInsideMapBounds(x, y) || BuildingAt((x, y)) != 0) continue;
                        // Keep away from the buildings of the map, so that no tower stands against or in front of the Keep.
                        var around = Around(x, y);
                        if (around.Any(entry => !own.Contains(entry.Value) && entry.Key.X >= x - 4 && entry.Key.X < x + 10 && entry.Key.Y >= y - 4 && entry.Key.Y < y + 10)) continue;
                        // The return value is no proof of a building; the tile owner is.
                        buildings.CreatePrefab(player, x, y, mapper, BuildingScales.GetScale(mapper), WorldActions.AutomaticSpriteVariation, true);
                        int id = BuildingAt((x, y));
                        if (id == 0 || !BuildingAccess.TryGetById(id, out GameBuilding* building, out _) || building->r_PlayerIdOwner != player) continue;
                        var after = Around(x, y);
                        Runner.Require(around.All(entry => after.TryGetValue(entry.Key, out int now) && now == entry.Value), $"tower {id} took tiles of another building");
                        AcceptLog.Info($"TOWER_WEAPONS_TOWER {mapper} player={player} id={id} at={x},{y}");
                        return new Tower { Id = id, X = building->r_TilePositionXBegin, Y = building->r_TilePositionYBegin };
                    }
            throw new StepFailure($"no site for {mapper} of player {player}");
        }

        // The usual way up: one wall tile at the tower and a stair in front of it. Without it no unit gets in from the ground.
        private static void BuildStairs(Tower tower, int owner)
        {
            const int length = 6;
            var tiles = GameTileManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            for (int i = 0; i < 10; i++) GamePlayerManagerAPI.Instance.TryAddGood(owner, eGoods.STORED_STONE_BLOCKS, 25);
            TilePropertyFlag Flags((int X, int Y) at) => tiles.GetTilePropertyFlag(tiles.GetTileId(at.X, at.Y));
            for (int along = 1; along <= 4; along++)
                foreach (var (x, y, dx, dy) in new[] { (tower.X + 6, tower.Y + along, 1, 0), (tower.X - 1, tower.Y + along, -1, 0),
                    (tower.X + along, tower.Y + 6, 0, 1), (tower.X + along, tower.Y - 1, 0, -1) })
                {
                    (int X, int Y) At(int distance) => (x + distance * dx, y + distance * dy);
                    if (BuildingAt((x - dx, y - dy)) != tower.Id || !Enumerable.Range(0, length + 2).Select(At).All(at =>
                        tiles.IsTileInsideMapBounds(at.X, at.Y) && BuildingAt(at) == 0 && tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(at.X, at.Y)))) continue;
                    buildings.CreateWall(owner, x, y, x, y, eMappers.MAPPER_WALL);
                    if ((Flags(At(0)) & TilePropertyFlag.IsWall) == 0) continue;
                    buildings.CreateWall(owner, At(1).X, At(1).Y, At(length).X, At(length).Y, eMappers.MAPPER_STAIR);
                    Runner.Require((Flags(At(1)) & TilePropertyFlag.IsStairs) != 0, $"no stair at {At(1)} next to tower {tower.Id}");
                    AcceptLog.Info($"TOWER_WEAPONS_STAIRS tower={tower.Id} wall={At(0)} end={At(length)}");
                    return;
                }
            throw new StepFailure("no free side for stairs at tower " + tower.Id);
        }

        private static void FindRoof(Tower tower)
        {
            var tiles = GameTileManagerAPI.Instance;
            var logic = tiles.GetLogicLayer();
            var roof = new List<(int, int)>();
            for (int y = tower.Y; y < tower.Y + 8; y++)
                for (int x = tower.X; x < tower.X + 8; x++)
                    if (BuildingAt((x, y)) == tower.Id && (logic[tiles.GetTileId(x, y)] & RoofFlag) != 0) roof.Add((x, y));
            tower.Roof = roof.ToArray();
            Runner.Require(roof.Count >= 16, $"tower {tower.Id} has only {roof.Count} roof tiles");
        }

        private static void Fill(Tower tower, int owner, int engineers)
        {
            var tiles = GameTileManagerAPI.Instance;
            foreach (var tile in tower.Roof)
            {
                eChimps type = tower.Units.Count < engineers ? eChimps.CHIMP_TYPE_ENGINEER : eChimps.CHIMP_TYPE_ARCHER;
                int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, tile.X, tile.Y,
                    tiles.GetTileHeight(tiles.GetTileId(tile.X, tile.Y)), type));
                uint global = GlobalId(id);
                Runner.Require(global != 0, "no unit at " + tile);
                tower.Units.Add((id, global, tile));
            }
        }

        private static IEnumerable<Wait> Hover(Tower tower, Weapon weapon, int owner, int expected)
        {
            Runner.Require(EngineInterface.StartMapperItem((int)weapon.Mapper) >= 0, "mapper refused: " + weapon.Mapper);
            foreach (var tile in tower.Roof)
            {
                int flags = 0;
                // A ghost that already exists for the tile keeps its old flags; only a new record counts.
                yield return new Until($"placement preview of {weapon.Type} at {tile}", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        IntPtr image = Image();
                        int first = Marshal.ReadInt32(image, GhostCount), tileId = GameTileManagerAPI.Instance.GetTileId(tile.X, tile.Y);
                        EngineInterface.PlaceMapperItem((int)weapon.Mapper, tile.X, tile.Y, 0, owner, InGame, true, 0);
                        int count = Marshal.ReadInt32(image, GhostCount);
                        for (int index = first; index < count; index++)
                        {
                            int record = GhostRecords + index * GhostStride;
                            if (Marshal.ReadInt32(image, record + 4) != weapon.Ghost || Marshal.ReadInt32(image, record + 0x10) != tileId) continue;
                            flags = Marshal.ReadInt32(image, record + 0x14);
                            return true;
                        }
                        return false;
                    }
                });
                Runner.Require(flags == expected, $"preview of {weapon.Type} on tower {tower.Id} at {tile} is 0x{flags:X}, expected 0x{expected:X}");
            }
        }

        private static bool InGame => !MainViewModel.Instance.IsMapEditorMode;

        private static void Click(Weapon weapon, (int X, int Y) tile, int owner)
        {
            Runner.Require(EngineInterface.StartMapperItem((int)weapon.Mapper) >= 0, "mapper refused: " + weapon.Mapper);
            EngineInterface.PlaceMapperItem((int)weapon.Mapper, tile.X, tile.Y, 0, owner, InGame, false, 1);
        }

        private static IEnumerable<Wait> ExpectWeapon(Tower tower, Weapon weapon, int owner, HashSet<int> before)
        {
            int id = 0;
            yield return new Until($"{weapon.Type} on tower {tower.Id}", () => (id = Weapons(owner, weapon.Type).FirstOrDefault(unit => !before.Contains(unit))) != 0);
            Runner.Require(BuildingUnder(id) == tower.Id, $"weapon {id} is at {TileOf(id)}, tower begins at {tower.X},{tower.Y}");
            Runner.Require(TowerWeapon(tower) == weapon.Slot, $"tower {tower.Id} records weapon {TowerWeapon(tower)}");
        }

        private static (int X, int Y) WeaponOffset(Tower tower, Weapon weapon, int owner)
        {
            var at = TileOf(Weapons(owner, weapon.Type).Single(id => BuildingUnder(id) == tower.Id));
            AcceptLog.Info($"TOWER_WEAPONS_POSITION weapon={weapon.Type} tower={tower.Id} offset={at.X - tower.X},{at.Y - tower.Y}");
            return (at.X - tower.X, at.Y - tower.Y);
        }

        private static void RequireUnits(Tower tower)
        {
            int lost = tower.Units.Count(unit => !Alive(unit) || BuildingUnder(unit.Id) != tower.Id);
            Runner.Require(lost == 0, $"{lost} of {tower.Units.Count} units left tower {tower.Id}");
            AcceptLog.Info($"TOWER_WEAPONS_UNITS tower={tower.Id} tiles=" + string.Join(" ", tower.Units.Select(unit => TileOf(unit.Id)).GroupBy(tile => tile)
                .Select(group => $"{group.Key.X},{group.Key.Y}:{group.Count()}")));
        }

        private static IEnumerable<Wait> ExpectRefused(Tower tower, Weapon weapon, int owner, int slot, string reason)
        {
            int before = Weapons(owner, weapon.Type).Count;
            Click(weapon, tower.Roof[tower.Roof.Length / 2], owner);
            foreach (Wait wait in Ticks(120)) yield return wait;
            Runner.Require(Weapons(owner, weapon.Type).Count == before && TowerWeapon(tower) == slot, "accepted: " + reason);
        }

        private static IEnumerable<Wait> PlaceBrazier(Tower tower, int owner)
        {
            var inner = tower.Roof.First(tile => Neighbours(tile).All(next => BuildingAt(next) == tower.Id));
            int before = Braziers(owner);
            Runner.Require(EngineInterface.StartMapperItem((int)eMappers.MAPPER_BRAZIER) >= 0, "Brazier mapper refused");
            EngineInterface.PlaceMapperItem((int)eMappers.MAPPER_BRAZIER, inner.X, inner.Y, 0, owner, true, false, 1);
            yield return new Until("Brazier on the full tower", () => Braziers(owner) == before + 1);
            AcceptLog.Info($"TOWER_WEAPONS_BRAZIER tower={tower.Id} at={inner}");
        }

        private static IEnumerable<Wait> Man(Tower tower, Weapon weapon, int owner, (int Id, uint Global, (int X, int Y) Tile)[] crew, string origin)
        {
            lock (WorldActions.Engine())
                OrderCrew(Weapons(owner, weapon.Type).Single(id => BuildingUnder(id) == tower.Id), crew, owner);
            yield return new Until($"two Engineers from the {origin} man the {weapon.Type} on tower {tower.Id}", () => crew.All(Mounted));
            Runner.Require(crew.All(unit => BuildingUnder(unit.Id) == tower.Id), "the crew is not on the tower");
            AcceptLog.Info($"TOWER_WEAPONS_CREW weapon={weapon.Type} tower={tower.Id} from={origin}");
        }

        private static void OrderCrew(int weapon, (int Id, uint Global, (int X, int Y) Tile)[] crew, int owner)
        {
            var tribes = GameTribeManagerAPI.Instance;
            int tribe = checked((int)tribes.Create(owner));
            foreach (var engineer in crew) Runner.Require(tribes.AssignUnit(tribe, engineer.Id), "engineer joined no tribe");
            Runner.Require(tribes.ManSiegeEquipmentEx(tribe, weapon, unchecked((int)GlobalId(weapon))), "order to man the weapon refused");
        }

        // Two Engineers on the nearest free ground tiles around the tower.
        private static (int Id, uint Global, (int X, int Y) Tile)[] GroundCrew(Tower tower, int owner)
        {
            var tiles = GameTileManagerAPI.Instance;
            var crew = new List<(int, uint, (int, int))>();
            for (int distance = 2; distance <= 10; distance++)
                for (int y = tower.Y - distance; y <= tower.Y + 5 + distance; y++)
                    for (int x = tower.X - distance; x <= tower.X + 5 + distance; x++)
                    {
                        bool edge = x == tower.X - distance || x == tower.X + 5 + distance || y == tower.Y - distance || y == tower.Y + 5 + distance;
                        if (!edge || !tiles.IsTileInsideMapBounds(x, y) || BuildingAt((x, y)) != 0) continue;
                        int tile = tiles.GetTileId(x, y);
                        if (!tiles.IsTileWalkableAndUnoccupied(tile)) continue;
                        int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, x, y, tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_ENGINEER));
                        Runner.Require(GlobalId(id) != 0, $"no Engineer at {x},{y}");
                        crew.Add((id, GlobalId(id), (x, y)));
                        if (crew.Count == 2) return crew.ToArray();
                    }
            throw new StepFailure("no free ground next to tower " + tower.Id);
        }

        private static IEnumerable<Wait> Ticks(int count)
        {
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until(count + " simulation ticks", () => Volatile.Read(ref FrameworkPlugin.Ticks) - start >= count);
        }

        private static IEnumerable<(int X, int Y)> Neighbours((int X, int Y) tile)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    if (dx != 0 || dy != 0) yield return (tile.X + dx, tile.Y + dy);
        }

        private static bool Alive((int Id, uint Global, (int X, int Y) Tile) unit)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(unit.Id, out GameUnit* entry, out _) && UnitAccess.IsReallyAlive(entry) && entry->r_GlobalId == unit.Global;
        }

        private static bool Mounted((int Id, uint Global, (int X, int Y) Tile) engineer)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(engineer.Id, out GameUnit* unit, out _) && unit->r_GlobalId == engineer.Global &&
                    unit->r_AIState == MountedCrewState;
        }

        private static uint GlobalId(int unitId)
        {
            lock (WorldActions.Engine())
                return unitId > 0 && UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ? unit->r_GlobalId : 0;
        }

        private static (int X, int Y) TileOf(int unitId)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ? (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) : (-1, -1);
        }

        private static int BuildingUnder(int unitId)
        {
            var tile = TileOf(unitId);
            return tile.X < 0 ? 0 : BuildingAt(tile);
        }

        private static int FreeRoofTiles(Tower tower)
        {
            var tiles = GameTileManagerAPI.Instance;
            lock (WorldActions.Engine()) return tower.Roof.Count(tile => tiles.GetTileUnitId(tiles.GetTileId(tile.X, tile.Y)) == 0);
        }

        private static HashSet<int> Weapons(int owner, eChimps type)
        {
            var found = new HashSet<int>();
            lock (WorldActions.Engine())
            {
                var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                for (int index = 0; index < units.Length; index++)
                    if (units[index].r_AliveState == AliveState.IsAlive && units[index].r_UnitChimp == type &&
                        units[index].r_ControllableForPlayerId == owner) found.Add(index + 1);
            }
            return found;
        }

        private static int Braziers(int owner)
        {
            int count = 0;
            lock (WorldActions.Engine())
                foreach (ref readonly GameProjectile projectile in GameProjectileManagerAPI.Instance.GetProjectilesAsSpan())
                    if (projectile.r_AliveState == AliveState.IsAlive && projectile.r_ProjectileType == ProjectileType.Brazier &&
                        projectile.r_PlayerSourceId == owner) count++;
            return count;
        }

        private static int TowerWeapon(Tower tower)
        {
            lock (WorldActions.Engine()) return Marshal.ReadByte(Image(), BuildingWeapon + tower.Id * BuildingStride);
        }

        private static int BuildingAt((int X, int Y) tile)
        {
            var tiles = GameTileManagerAPI.Instance;
            return tiles.GetTileBuildingId(tiles.GetTileId(tile.X, tile.Y));
        }

        private static IntPtr Image()
        {
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            Runner.Require(image != IntPtr.Zero, "CrusaderDE.dll is not loaded");
            return image;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);
    }
}
