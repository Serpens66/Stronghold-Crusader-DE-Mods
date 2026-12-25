using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using APIShared.Simulation;
using CrusaderDE;
using HarmonyLib;
using SHCDESE.API;
using APIShared;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    // What a player does with a tower weapon after placing it on a full roof: pay, man, shoot, replace, save and load,
    // walk off and lose the tower. Weapons on empty towers run through the same steps as the Vanilla comparison.
    internal static unsafe partial class TowerWeaponSteps
    {
        private const int WeaponCost = 50;

        private sealed class Placed
        {
            internal Tower Tower;
            internal Weapon Weapon;
            internal bool Full;
            internal int Id, Shots;
            internal uint Global;
            internal (int Id, uint Global, (int X, int Y) Tile)[] Crew;
        }

        private static Placed[] played;
        private static Tower spare;
        private static bool playTicks;

        private static IEnumerable<Wait> Play(Step step)
        {
            int owner = WorldActions.Local();
            int enemy = Enumerable.Range(1, 8).First(player => player != owner && GamePlayerManagerAPI.Instance.IsAIPlayer(player));
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(owner);
            var keep = (X: (int)door.X, Y: (int)door.Y);
            played = null;
            var all = new List<Placed>();
            lock (WorldActions.Engine())
            {
                foreach (bool full in new[] { true, false })
                    foreach (Weapon weapon in new[] { Ballista, Mangonel })
                        all.Add(new Placed { Full = full, Weapon = weapon,
                            Tower = Build(owner, weapon.Mapper == Mangonel.Mapper ? eMappers.MAPPER_TOWER4 : eMappers.MAPPER_TOWER5, keep) });
                spare = Build(owner, eMappers.MAPPER_TOWER5, keep);
                BuildStairs(all[0].Tower, owner);
            }
            foreach (Wait wait in Ticks(20)) yield return wait;
            lock (WorldActions.Engine())
            {
                foreach (Tower tower in all.Select(entry => entry.Tower).Append(spare)) FindRoof(tower);
                // Engineers do not fight, so every shot below comes from a tower weapon.
                foreach (Tower tower in all.Where(entry => entry.Full).Select(entry => entry.Tower).Append(spare)) Fill(tower, owner, int.MaxValue);
            }
            foreach (Wait wait in Ticks(20)) yield return wait;

            foreach (Placed entry in all)
            {
                Runner.Require(GamePlayerManagerAPI.Instance.SetPlayerGold(owner, 0), "gold not set");
                foreach (Wait wait in ExpectRefused(entry.Tower, entry.Weapon, owner, 0, "weapon without gold")) yield return wait;
                foreach (Wait wait in PlaceAndPay(entry, owner)) yield return wait;
            }
            lock (WorldActions.Engine())
                foreach (Placed entry in all) entry.Crew = entry.Full ? entry.Tower.Units.Take(2).ToArray() : RoofCrew(entry.Tower, owner);
            foreach (Wait wait in Ticks(20)) yield return wait;
            foreach (Placed entry in all)
                foreach (Wait wait in Man(entry.Tower, entry.Weapon, owner, entry.Crew, "roof")) yield return wait;

            // Full towers next to the Vanilla control, before anyone but the crew stands on the control roofs.
            foreach (Placed entry in all)
            {
                // A little behind the tower, so that the roof is in the picture as well.
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(entry.Tower.X - 3, entry.Tower.Y - 3));
                yield return new Delay(500);
                GameSteps.CaptureScreenshot($"{entry.Weapon.Type}-{(entry.Full ? "full" : "control")}");
                yield return new Delay(200);
            }
            // The Vanilla way to a full tower with a weapon: build first, then let the units climb up.
            lock (WorldActions.Engine()) foreach (Placed entry in all.Where(entry => !entry.Full)) Refill(entry.Tower, owner);
            foreach (Wait wait in Ticks(20)) yield return wait;
            played = all.ToArray();
            foreach (Wait wait in Shoot(owner, enemy)) yield return wait;

            // Losing the weapon frees the tower again while its roof stays full.
            foreach (Placed entry in all.Where(entry => entry.Full))
            {
                int lost = entry.Id;
                lock (WorldActions.Engine()) GameUnitManagerAPI.Instance.KillUnit(lost);
                yield return new Until("tower free after the weapon is lost", () => TowerWeapon(entry.Tower) == 0 && !Weapons(owner, entry.Weapon.Type).Contains(lost));
                foreach (Wait wait in Ticks(120)) yield return wait;
                int dead;
                lock (WorldActions.Engine())
                {
                    dead = entry.Tower.Units.RemoveAll(unit => !Alive(unit));
                    Runner.Require(dead == 2, $"{dead} units died with the weapon instead of its crew of two");
                    Refill(entry.Tower, owner);
                }
                foreach (Wait wait in Ticks(20)) yield return wait;
                Runner.Require(FreeRoofTiles(entry.Tower) == 0, "the roof is not full again");
                foreach (Wait wait in Hover(entry.Tower, entry.Weapon, owner, ValidGhost)) yield return wait;
                foreach (Wait wait in PlaceAndPay(entry, owner, mouse: true)) yield return wait;
                entry.Crew = entry.Tower.Units.Take(2).ToArray();
                foreach (Wait wait in Man(entry.Tower, entry.Weapon, owner, entry.Crew, "roof")) yield return wait;
                RequireUnits(entry.Tower);
                AcceptLog.Info($"TOWER_WEAPONS_REPLACED weapon={entry.Weapon.Type} tower={entry.Tower.Id} lostWithWeapon={dead}");
            }
            foreach (Wait wait in Shoot(owner, enemy)) yield return wait;
            AcceptLog.Info("TOWER_WEAPONS_PASS mode=play");
        }

        // Saves the match, loads it from the main menu and continues with the same towers.
        private static IEnumerable<Wait> SaveReload(Step step)
        {
            Runner.Require(played != null, "SaveReload follows TowerWeapons.Play");
            string path = Path.Combine(ConfigSettings.GetSavesPath(), "SerpAcceptance-" + AcceptLog.RunId + "-tower-weapons.sav");
            Runner.Require(!File.Exists(path), "scenario save already exists");
            string before;
            yield return new Until("game safe to save", () => Director.instance.SafeToSave());
            lock (WorldActions.Engine())
            {
                before = Describe();
                var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
                int centreX = -1, centreY = -1;
                GameMap.instance.getRotationCentre(ref centreX, ref centreY);
                Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false), "the game rejected the save");
            }
            try
            {
                yield return new Until("save written", () => File.Exists(path) && new FileInfo(path).Length > 0);
                foreach (Wait wait in GameSteps.QuitToMenu(new Step { Id = step.Id + "-menu", Args = new[] { "menu" } })) yield return wait;
                foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-load", Args = new[] { path } })) yield return wait;
                foreach (Wait wait in Ticks(5)) yield return wait;
                string after;
                lock (WorldActions.Engine()) after = Describe();
                AcceptLog.Info("TOWER_WEAPONS_SAVED " + before);
                AcceptLog.Info("TOWER_WEAPONS_LOADED " + after);
                Runner.Require(after == before, "towers, weapons, crews or units changed by saving and loading");
            }
            finally { File.Delete(path); }
        }

        private static IEnumerable<Wait> AfterLoad(Step step)
        {
            int owner = WorldActions.Local();
            int enemy = Enumerable.Range(1, 8).First(player => player != owner && GamePlayerManagerAPI.Instance.IsAIPlayer(player));
            foreach (Wait wait in Shoot(owner, enemy)) yield return wait;
            // A tower that was already full before saving.
            Runner.Require(FreeRoofTiles(spare) == 0, "the spare tower is not full");
            foreach (Wait wait in Hover(spare, Ballista, owner, ValidGhost)) yield return wait;
            foreach (Wait wait in PlaceAndPay(new Placed { Tower = spare, Weapon = Ballista, Full = true }, owner)) yield return wait;
            RequireUnits(spare);

            // The weapon does not trap the units: four of them leave the roof over the stair.
            Placed ballista = played[0];
            var walkers = ballista.Tower.Units.Skip(2).Take(4).ToArray();
            lock (WorldActions.Engine())
            {
                var ground = GroundTile(ballista.Tower);
                var tribes = GameTribeManagerAPI.Instance;
                int tribe = checked((int)tribes.Create(owner));
                foreach (var unit in walkers) Runner.Require(tribes.AssignUnit(tribe, unit.Id), "unit joined no tribe");
                Runner.Require(tribes.MoveTo(tribe, ground.X, ground.Y), "order to leave the tower refused");
            }
            yield return new Until("four units leave the full tower", () => walkers.All(unit => Alive(unit) && BuildingUnder(unit.Id) == 0));
            Runner.Require(ballista.Crew.All(Mounted), "the crew left its weapon");
            AcceptLog.Info("TOWER_WEAPONS_LEFT units=" + walkers.Length);

            // Losing the tower removes the weapon, on a full roof as on an empty one.
            foreach (Placed entry in played)
            {
                lock (WorldActions.Engine()) GameBuildingManagerAPI.Instance.Kill(entry.Tower.Id, enemy);
                yield return new Until($"weapon {entry.Id} is gone with tower {entry.Tower.Id}", () => GlobalId(entry.Id) != entry.Global || !Weapons(owner, entry.Weapon.Type).Contains(entry.Id));
                foreach (Wait wait in Ticks(200)) yield return wait;
                AcceptLog.Info($"TOWER_WEAPONS_DESTROYED full={entry.Full} weapon={entry.Weapon.Type} tower={entry.Tower.Id} " +
                    $"unitsAlive={entry.Tower.Units.Count(Alive)}/{entry.Tower.Units.Count} crewAlive={entry.Crew.Count(Alive)}");
            }
            foreach (Wait wait in Ticks(500)) yield return wait;
            RequireExplainedLosses();
            AcceptLog.Info("TOWER_WEAPONS_PASS mode=loaded");
        }

        // args: on|off. The editor calls the same input function without the skirmish flag.
        private static IEnumerable<Wait> InEditor(Step step)
        {
            bool enabled = step.Arg(0) == "on";
            const int owner = 1;
            Runner.Require(FrameworkPlugin.LastContext.IsEditor && MainViewModel.Instance.IsMapEditorMode, "needs the map editor");
            var entries = new List<Placed>();
            lock (WorldActions.Engine())
                foreach (Weapon weapon in new[] { Ballista, Mangonel })
                    foreach (bool full in new[] { false, true })
                        entries.Add(new Placed { Full = full, Weapon = weapon,
                            Tower = Build(owner, weapon.Mapper == Mangonel.Mapper ? eMappers.MAPPER_TOWER4 : eMappers.MAPPER_TOWER5, (400, 400)) });
            foreach (Wait wait in Ticks(20)) yield return wait;
            lock (WorldActions.Engine())
                foreach (Placed entry in entries)
                {
                    FindRoof(entry.Tower);
                    if (entry.Full) Fill(entry.Tower, owner, 0);
                }
            foreach (Wait wait in Ticks(20)) yield return wait;
            foreach (Placed entry in entries)
            {
                bool allowed = enabled || !entry.Full;
                Runner.Require(!entry.Full || FreeRoofTiles(entry.Tower) == 0, "the editor tower is not full");
                foreach (Wait wait in Hover(entry.Tower, entry.Weapon, owner, allowed ? ValidGhost : InvalidGhost)) yield return wait;
                if (allowed)
                {
                    var before = Weapons(owner, entry.Weapon.Type);
                    Click(entry.Weapon, entry.Tower.Roof[entry.Tower.Roof.Length / 2], owner);
                    foreach (Wait wait in ExpectWeapon(entry.Tower, entry.Weapon, owner, before)) yield return wait;
                }
                else foreach (Wait wait in ExpectRefused(entry.Tower, entry.Weapon, owner, 0, "full roof with the mod switched off")) yield return wait;
                if (entry.Full) RequireUnits(entry.Tower);
                AcceptLog.Info($"TOWER_WEAPONS_EDITOR mode={step.Arg(0)} weapon={entry.Weapon.Type} full={entry.Full} result={(allowed ? "placed" : "refused")}");
            }
            AcceptLog.Info("TOWER_WEAPONS_PASS mode=editor-" + step.Arg(0));
        }

        private static IEnumerable<Wait> PlaceAndPay(Placed entry, int owner, bool mouse = false)
        {
            var players = GamePlayerManagerAPI.Instance;
            WatchTicks();
            HashSet<int> before;
            lock (WorldActions.Engine())
            {
                before = Weapons(owner, entry.Weapon.Type);
                Runner.Require(players.SetPlayerGold(owner, 1000), "gold not set");
                payment = new Payment { Owner = owner, Type = entry.Weapon.Type, Before = before, Gold = 1000 };
                if (!mouse) Click(entry.Weapon, entry.Tower.Roof[entry.Tower.Roof.Length / 2], owner);
            }
            if (mouse) foreach (Wait wait in MouseClick(entry, owner)) yield return wait;
            yield return new Until("payment for " + entry.Weapon.Type, () => Volatile.Read(ref payment.Weapon) != 0);
            entry.Id = payment.Weapon;
            int paid = payment.Paid;
            entry.Global = GlobalId(entry.Id);
            foreach (Wait wait in ExpectWeapon(entry.Tower, entry.Weapon, owner, before)) yield return wait;
            Runner.Require(Weapons(owner, entry.Weapon.Type).Count == before.Count + 1, "more than one weapon from one click");
            AcceptLog.Info($"TOWER_WEAPONS_PAID weapon={entry.Weapon.Type} full={entry.Full} gold={paid}");
            Runner.Require(paid == WeaponCost, $"paid {paid} instead of {WeaponCost} gold");
        }

        private static IEnumerable<Wait> Shoot(int owner, int enemy)
        {
            WatchTicks();
            foreach (Placed entry in played) Volatile.Write(ref entry.Shots, 0);
            var targets = new List<(int Id, uint Global, (int X, int Y) Tile)>();
            var orders = new List<int>();
            lock (WorldActions.Engine())
                foreach (Placed entry in played)
                {
                    var near = Targets(entry.Tower, enemy).ToArray();
                    targets.AddRange(near);
                    // The Mangonel handler has no range check of its own, so all four weapons get the same order.
                    var tribes = GameTribeManagerAPI.Instance;
                    int tribe = checked((int)tribes.Create(owner));
                    Runner.Require(tribes.AssignUnit(tribe, entry.Id), "weapon joined no tribe");
                    orders.Add(tribe);
                    Runner.Require(tribes.AttackTile(tribe, near[0].Tile.X, near[0].Tile.Y), "attack order refused");
                }
            for (int waited = 0; waited < 3000 && played.Any(entry => Volatile.Read(ref entry.Shots) == 0); waited += 100)
                foreach (Wait wait in Ticks(100)) yield return wait;
            AcceptLog.Info("TOWER_WEAPONS_SHOTS " + string.Join(" ", played.Select(entry => $"{entry.Weapon.Type}/full={entry.Full}:{Volatile.Read(ref entry.Shots)}")));
            Runner.Require(played.All(entry => Volatile.Read(ref entry.Shots) > 0), "a tower weapon does not shoot");
            lock (WorldActions.Engine())
                foreach (int tribe in orders) Runner.Require(GameTribeManagerAPI.Instance.Stop(tribe), "stop order refused");
            for (int quiet = 0; quiet < 3;)
            {
                foreach (Wait wait in Ticks(100)) yield return wait;
                lock (WorldActions.Engine()) quiet = StonesInFlight() ? 0 : quiet + 1;
            }
            RequireExplainedLosses();
            lock (WorldActions.Engine())
                foreach (Tower tower in played.Select(entry => entry.Tower).Append(spare))
                {
                    tower.Units.RemoveAll(unit => !Alive(unit));
                    Refill(tower, owner);
                }
            foreach (Wait wait in Ticks(20)) yield return wait;
            lock (WorldActions.Engine())
                foreach (var target in targets) if (Alive(target)) GameUnitManagerAPI.Instance.KillUnit(target.Id);
            foreach (Wait wait in Ticks(100)) yield return wait;
        }

        private static (int X, int Y)? cursor;
        private static int cursorPasses;
        private static bool cursorPatched;

        // Vanilla reads the build tile from the real mouse in every frame. The test cursor replaces it right before the
        // pass that hovers and places, so everything after the mouse position is the player's own path.
        private static void MoveCursor((int X, int Y) tile)
        {
            if (!cursorPatched)
            {
                FrameworkPlugin.Harmony.Patch(AccessTools.Method(typeof(EditorDirector), nameof(EditorDirector.preDLLCallActions)),
                    prefix: new HarmonyMethod(typeof(TowerWeaponSteps), nameof(UseTestCursor)));
                cursorPatched = true;
            }
            cursorPasses = 0;
            cursor = tile;
        }

        private static void UseTestCursor(ref float ___mouseTileX, ref float ___mouseTileY, ref bool ___overNoesisUI)
        {
            if (!(cursor is { } tile)) return;
            GameMap.instance.mapGameTileToTilemapCoord(tile.X, tile.Y, out int x, out int y);
            ___mouseTileX = x;
            ___mouseTileY = y;
            ___overNoesisUI = false;
            Interlocked.Increment(ref cursorPasses);
        }

        // The way a player builds: pick the weapon in the build menu, move the cursor over the units and click.
        private static IEnumerable<Wait> MouseClick(Placed entry, int owner)
        {
            var tile = entry.Tower.Roof[entry.Tower.Roof.Length / 2];
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(tile.X, tile.Y));
            yield return new Delay(300);
            EditorDirector.instance.placeBuilding((Enums.eMappers)(int)entry.Weapon.Mapper);
            Runner.Require(MainControls.instance.CurrentAction == 5 && MainControls.instance.CurrentSubAction == (int)entry.Weapon.Mapper, "the build menu did not pick the weapon");
            try
            {
                lock (WorldActions.Engine()) MoveCursor(tile);
                yield return new Until("cursor over the roof", () => Volatile.Read(ref cursorPasses) > 5);
                foreach (Wait wait in InputSteps.ClickTile(tile.X, tile.Y)) yield return wait;
                AcceptLog.Info($"TOWER_WEAPONS_MOUSE weapon={entry.Weapon.Type} tile={tile}");
            }
            finally
            {
                lock (WorldActions.Engine()) cursor = null;
                EditorDirector.instance.CancelPlacement();
            }
        }

        private sealed class Payment
        {
            internal int Owner, Gold, Paid, Seen, Weapon;
            internal eChimps Type;
            internal HashSet<int> Before;
        }

        private static Payment payment;

        private static void WatchTicks()
        {
            if (playTicks) return;
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "tower-weapons-play", tick => { WatchPayment(); CountShots(); WatchRoofs(tick); }, out string reason, 910), reason);
            playTicks = true;
        }

        // Sums every loss of gold until some ticks after the weapon appears: the price is paid before the new unit is
        // active, and a second payment would show up as well. Taxes are gains and do not count.
        private static void WatchPayment()
        {
            Payment current = payment;
            if (current == null || current.Weapon != 0) return;
            int gold = GamePlayerManagerAPI.Instance.GetPlayerGold(current.Owner);
            int weapon = Weapons(current.Owner, current.Type).FirstOrDefault(id => !current.Before.Contains(id));
            current.Paid += Math.Max(0, current.Gold - gold);
            current.Gold = gold;
            if (weapon != 0 && ++current.Seen > 10) Volatile.Write(ref current.Weapon, weapon);
        }

        private static bool StonesInFlight()
        {
            foreach (ref readonly GameProjectile projectile in GameProjectileManagerAPI.Instance.GetProjectilesAsSpan())
                if (projectile.r_AliveState == AliveState.IsAlive && projectile.r_ProjectileType == ProjectileType.MangongelRocks) return true;
            return false;
        }

        private static readonly List<string> unexplained = new List<string>();

        // In Vanilla a Mangonel can kill units on its own roof and on adjacent towers with the stones it launches, no
        // matter whether the weapon or the units came first. Nobody else may die, apart from the crew that goes down with its weapon.
        private static void RequireExplainedLosses()
        {
            lock (WorldActions.Engine()) Runner.Require(unexplained.Count == 0, "unexplained roof losses: " + string.Join("; ", unexplained));
        }

        private static readonly Dictionary<uint, string> roofStates = new Dictionary<uint, string>();

        // Reports the last state of a roof unit in the tick it dies, with every projectile close to it.
        private static void WatchRoofs(int tick)
        {
            var weapons = played;
            if (weapons == null) return;
            foreach (var place in weapons.Select(entry => (entry.Tower, entry.Full, entry.Crew)).Append((spare, true, null)))
                foreach (var unit in place.Item1.Units.ToArray())
                {
                    UnitAccess.TryGetById(unit.Id, out GameUnit* entry, out _);
                    bool alive = Alive(unit);
                    if (alive)
                    {
                        roofStates[unit.Global] = $"state={entry->r_AIState} health={entry->r_CurrentHealth} tile={TileOf(unit.Id)}";
                        continue;
                    }
                    if (!roofStates.TryGetValue(unit.Global, out string last)) continue;
                    roofStates.Remove(unit.Global);
                    if (place.Item3?.Any(member => member.Global == unit.Global) == true) continue;
                    bool ownStone = false;
                    var near = new List<string>();
                    foreach (ref readonly GameProjectile projectile in GameProjectileManagerAPI.Instance.GetProjectilesAsSpan())
                        if (projectile.r_AliveState == AliveState.IsAlive && Math.Abs(projectile.r_CurrentTileX - unit.Tile.X) <= 5 && Math.Abs(projectile.r_CurrentTileY - unit.Tile.Y) <= 5)
                        {
                            ownStone |= projectile.r_ProjectileType == ProjectileType.MangongelRocks && projectile.r_PlayerSourceId == WorldActions.Local();
                            near.Add($"{projectile.r_ProjectileType}@({projectile.r_CurrentTileX},{projectile.r_CurrentTileY})/source={projectile.r_SourceUnitId}");
                        }
                    if (!ownStone) unexplained.Add($"unit {unit.Id} on tower {place.Item1.Id}");
                    AcceptLog.Info($"TOWER_WEAPONS_LOST tick={tick} tower={place.Item1.Id} placedOnFull={place.Item2} unit={unit.Id} last=[{last}] " +
                        $"now=[state={(entry == null ? -1 : (int)entry->r_AIState)} health={(entry == null ? 0 : entry->r_CurrentHealth)} sameUnit={GlobalId(unit.Id) == unit.Global}] ownStone={ownStone} near={string.Join(" ", near)}");
                }
        }

        private static void CountShots()
        {
            var weapons = played;
            if (weapons == null) return;
            foreach (ref readonly GameProjectile projectile in GameProjectileManagerAPI.Instance.GetProjectilesAsSpan())
            {
                if (projectile.r_AliveState != AliveState.IsAlive) continue;
                foreach (Placed entry in weapons)
                    if (entry.Id != 0 && projectile.r_SourceUnitId == entry.Id) Interlocked.Increment(ref entry.Shots);
            }
        }

        // A few enemies on open ground in front of the tower, inside the range of both weapons.
        private static IEnumerable<(int Id, uint Global, (int X, int Y) Tile)> Targets(Tower tower, int enemy)
        {
            var tiles = GameTileManagerAPI.Instance;
            var found = new List<(int, uint, (int, int))>();
            for (int distance = 14; distance <= 20 && found.Count < 4; distance++)
                for (int along = -6; along <= 12 && found.Count < 4; along += 2)
                    foreach (var at in new[] { (X: tower.X + 5 + distance, Y: tower.Y + along), (X: tower.X - distance, Y: tower.Y + along),
                        (X: tower.X + along, Y: tower.Y + 5 + distance), (X: tower.X + along, Y: tower.Y - distance) })
                    {
                        if (found.Count == 4 || !tiles.IsTileInsideMapBounds(at.X, at.Y) || BuildingAt(at) != 0 || !ClearShot(tower, at)) continue;
                        int tile = tiles.GetTileId(at.X, at.Y);
                        if (!tiles.IsTileWalkableAndUnoccupied(tile)) continue;
                        int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(enemy, enemy, at.X, at.Y, tiles.GetTileHeight(tile), eChimps.CHIMP_TYPE_SPEARMAN));
                        found.Add((id, GlobalId(id), at));
                    }
            Runner.Require(found.Count == 4, "no room for targets near tower " + tower.Id);
            return found;
        }

        // Stones that pass or miss over another own tower kill the units on it.
        private static bool ClearShot(Tower from, (int X, int Y) target)
        {
            int middleX = from.X + 2, middleY = from.Y + 2;
            return played.Select(entry => entry.Tower).Append(spare).Where(tower => tower.Id != from.Id).All(tower =>
            {
                bool Overlaps(int left, int top, int right, int bottom) =>
                    tower.X <= right && tower.X + 5 >= left && tower.Y <= bottom && tower.Y + 5 >= top;
                bool alongX = target.X < from.X || target.X > from.X + 5;
                bool path = alongX
                    ? Overlaps(target.X < from.X ? target.X : from.X + 6, Math.Min(middleY, target.Y) - 1, target.X < from.X ? from.X - 1 : target.X, Math.Max(middleY, target.Y) + 1)
                    : Overlaps(Math.Min(middleX, target.X) - 1, target.Y < from.Y ? target.Y : from.Y + 6, Math.Max(middleX, target.X) + 1, target.Y < from.Y ? from.Y - 1 : target.Y);
                return !path && !Overlaps(target.X - 5, target.Y - 5, target.X + 5, target.Y + 5);
            });
        }

        private static (int Id, uint Global, (int X, int Y) Tile)[] RoofCrew(Tower tower, int owner)
        {
            var tiles = GameTileManagerAPI.Instance;
            return tower.Roof.Where(tile => tiles.GetTileUnitId(tiles.GetTileId(tile.X, tile.Y)) == 0).Take(2).Select(tile =>
            {
                int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, tile.X, tile.Y,
                    tiles.GetTileHeight(tiles.GetTileId(tile.X, tile.Y)), eChimps.CHIMP_TYPE_ENGINEER));
                return (id, GlobalId(id), tile);
            }).ToArray();
        }

        private static void Refill(Tower tower, int owner)
        {
            var tiles = GameTileManagerAPI.Instance;
            foreach (var tile in tower.Roof.Where(tile => tiles.GetTileUnitId(tiles.GetTileId(tile.X, tile.Y)) == 0).ToArray())
            {
                int id = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, tile.X, tile.Y,
                    tiles.GetTileHeight(tiles.GetTileId(tile.X, tile.Y)), eChimps.CHIMP_TYPE_ENGINEER));
                tower.Units.Add((id, GlobalId(id), tile));
            }
        }

        private static (int X, int Y) GroundTile(Tower tower)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int distance = 9; distance <= 16; distance++)
                for (int y = tower.Y - distance; y <= tower.Y + 5 + distance; y++)
                {
                    int x = tower.X - distance;
                    if (tiles.IsTileInsideMapBounds(x, y) && BuildingAt((x, y)) == 0 && tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(x, y))) return (x, y);
                }
            throw new StepFailure("no ground tile near tower " + tower.Id);
        }

        private static string Describe() => string.Join(" | ", played.Select(entry =>
            $"tower={entry.Tower.Id} slot={TowerWeapon(entry.Tower)} weapon={entry.Id}/{GlobalId(entry.Id)}@{TileOf(entry.Id)} crew={entry.Crew.Count(Mounted)} units=" +
            string.Join(",", entry.Tower.Units.Select(unit => $"{unit.Id}/{GlobalId(unit.Id)}@{TileOf(unit.Id)}")))) +
            $" | spare={spare.Id} slot={TowerWeapon(spare)} units=" + string.Join(",", spare.Units.Select(unit => $"{unit.Id}/{GlobalId(unit.Id)}@{TileOf(unit.Id)}"));
    }
}
