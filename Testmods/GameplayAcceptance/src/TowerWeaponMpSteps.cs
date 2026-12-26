using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using APIShared;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    // Paired part: both peers build one full Ballista tower and one full Mangonel tower for each human on agreed
    // simulation ticks. Each human then hovers and clicks on their own towers only, so the other peer sees the weapon
    // through the network alone. The Ballista comes before saving, the Mangonel after loading the shared save.
    internal static unsafe partial class TowerWeaponSteps
    {
        private const int ObservedTicks = 1500, ObservedInterval = 500;
        private static Paired paired;
        private static bool pairedTicks;

        // args: on|off, map tick of the fixture. Before the mission starts.
        private static IEnumerable<Wait> Arm(Step step)
        {
            Runner.Require(FrameworkPlugin.Missions.Current == null, "arm the towers before the paired mission starts");
            if (!pairedTicks)
            {
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "tower-weapons-mp",
                    tick => Volatile.Read(ref paired)?.Tick(tick), out string reason, 900), reason);
                pairedTicks = true;
            }
            Volatile.Write(ref paired, new Paired(step.Arg(0) == "on", step.Int(1)));
            yield break;
        }

        // arg: ballista (fresh mission) or mangonel (after loading the save of that mission).
        private static IEnumerable<Wait> PlacePaired(Step step)
        {
            var world = paired;
            int stage = step.Arg(0) == "mangonel" ? 1 : 0;
            Runner.Require(world != null && FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer == true, "needs an armed real multiplayer mission");
            yield return new Until(stage == 0 ? "full towers of both players" : "loaded towers of both players", () => world.Ready > stage || world.Failure != null);
            Runner.Require(world.Failure == null, world.Failure);
            // The first ticks after loading run before the game assigns the local player again.
            yield return new Until("local player assigned", () => APIShared.PlayerPerspectiveAPI.GetControlledPlayerId() >= 1);
            int owner = WorldActions.Local();
            Side side = world.Sides.Single(entry => entry.Owner == owner);
            if (!world.Enabled)
            {
                foreach (Post post in side.Posts)
                {
                    foreach (Wait wait in Hover(post.Tower, post.Weapon, owner, InvalidGhost)) yield return wait;
                    foreach (Wait wait in ExpectRefused(post.Tower, post.Weapon, owner, 0, "full roof with the host option off")) yield return wait;
                    RequireUnits(post.Tower);
                }
                AcceptLog.Info("TOWER_WEAPONS_MP_PASS mode=off player=" + owner);
                yield break;
            }
            Post own = side.Posts[stage];
            foreach (Wait wait in Hover(own.Tower, own.Weapon, owner, ValidGhost)) yield return wait;
            Click(own.Weapon, own.Tower.Roof[own.Tower.Roof.Length / 2], owner);
            yield return new Until("both weapons manned and observed on this peer", () => world.Finished > stage || world.Failure != null);
            Runner.Require(world.Failure == null, world.Failure);
            AcceptLog.Info($"TOWER_WEAPONS_MP_PASS mode=on stage={stage} player={owner}");
        }

        // Pictures of the towers of both players on each peer. A tower built and armed with normal clicks shows how it has to look.
        // arg: label. The first call builds the comparison towers.
        private static IEnumerable<Wait> Pictures(Step step)
        {
            var world = paired;
            int owner = WorldActions.Local();
            var known = new HashSet<int>(world.Sides.SelectMany(side => side.Posts).Select(post => post.Tower.Id));
            int Clicked(int player)
            {
                lock (WorldActions.Engine()) return ClickedTower(player, known);
            }
            if (Clicked(owner) == 0)
            {
                foreach (Wait wait in ClickTower(owner, known)) yield return wait;
                var tower = new Tower { Id = Clicked(owner) };
                lock (WorldActions.Engine())
                {
                    var site = SiteOf(tower.Id);
                    tower.X = site.X;
                    tower.Y = site.Y;
                }
                foreach (Wait wait in Ticks(40)) yield return wait;
                lock (WorldActions.Engine())
                {
                    FindRoof(tower);
                    Click(Ballista, tower.Roof[tower.Roof.Length / 2], owner);
                }
            }
            yield return new Until("comparison towers of both players with their weapon", () => world.Sides.All(side =>
            {
                int id = Clicked(side.Owner);
                return id != 0 && TowerWeapon(new Tower { Id = id }) == Ballista.Slot;
            }));
            foreach (Wait wait in Ticks(100)) yield return wait;
            foreach (Side side in world.Sides)
            {
                foreach (var (name, id) in new[] { ("clicked", Clicked(side.Owner)), ("full-tower5", side.Posts[0].Tower.Id), ("full-tower4", side.Posts[1].Tower.Id) })
                {
                    (int X, int Y, int Variation) site;
                    lock (WorldActions.Engine())
                    {
                        site = SiteOf(id);
                        AcceptLog.Info($"TOWER_WEAPONS_PICTURE {step.Arg(0)} viewer={owner} owner={side.Owner} {name} tower={id} at={site.X},{site.Y} variation={site.Variation}");
                        // The clicked tower is the reference for the picture, whatever value the game gives it.
                        Runner.Require(name == "clicked" || site.Variation == WorldActions.AutomaticSpriteVariation, "the tower does not use the automatic picture");
                    }
                    GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(site.X + 2, site.Y + 2));
                    yield return new Delay(800);
                    GameSteps.CaptureScreenshot($"{step.Arg(0)}-viewer{owner}-owner{side.Owner}-{name}");
                    yield return new Delay(300);
                }
            }
        }

        private static (int X, int Y, int Variation) SiteOf(int id)
        {
            Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* building, out _), "no tower " + id);
            return (building->r_TilePositionXBegin, building->r_TilePositionYBegin, building->r_SpriteVariationIndex);
        }

        private static int ClickedTower(int player, HashSet<int> known)
        {
            var buildings = GameBuildingManagerAPI.Instance.GetBuildingsArray();
            for (int index = 0; index < buildings.Length; index++)
            {
                GameBuilding* building = buildings.GetValuePointer(index);
                if (building->r_AliveState == AliveState.IsAlive && building->r_BuildingType == eStructs.STRUCT_TOWER5 &&
                    building->r_PlayerIdOwner == player && !known.Contains(index + 1)) return index + 1;
            }
            return 0;
        }

        private static IEnumerable<Wait> ClickTower(int owner, HashSet<int> known)
        {
            var tiles = GameTileManagerAPI.Instance;
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(owner);
            for (int radius = 12; radius <= 40; radius += 4)
                foreach (var (dx, dy) in new[] { (radius, 0), (-radius, 0), (0, radius), (0, -radius), (radius, radius), (-radius, -radius), (radius, -radius), (-radius, radius) })
                {
                    int x = (int)door.X + dx, y = (int)door.Y + dy;
                    bool free;
                    lock (WorldActions.Engine())
                    {
                        free = Enumerable.Range(-7, 15).All(ax => Enumerable.Range(-7, 15).All(ay => tiles.IsTileInsideMapBounds(x + ax, y + ay) &&
                            BuildingAt((x + ax, y + ay)) == 0 && tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(x + ax, y + ay))));
                        if (free)
                        {
                            Runner.Require(EngineInterface.StartMapperItem((int)eMappers.MAPPER_TOWER5) >= 0, "tower refused");
                            EngineInterface.PlaceMapperItem((int)eMappers.MAPPER_TOWER5, x, y, 0, owner, InGame, false, 1);
                        }
                    }
                    if (!free) continue;
                    foreach (Wait wait in Ticks(60)) yield return wait;
                    lock (WorldActions.Engine()) if (ClickedTower(owner, known) != 0) yield break;
                }
            throw new StepFailure("no site for a clicked tower of player " + owner);
        }

        private sealed class Post
        {
            internal Weapon Weapon;
            internal Tower Tower;
            internal int Id;
            internal (int Id, uint Global, (int X, int Y) Tile)[] Crew;
        }

        private sealed class Side
        {
            internal int Owner;
            internal Post[] Posts;
        }

        private sealed class Paired
        {
            private readonly int start;
            private long session;
            private int ready, finished, stage, mannedTick;
            private string failure, saved;
            internal readonly bool Enabled;
            internal Side[] Sides;
            internal int Ready => Volatile.Read(ref ready);
            internal int Finished => Volatile.Read(ref finished);
            internal string Failure => Volatile.Read(ref failure);

            internal Paired(bool enabled, int start) { Enabled = enabled; this.start = start; }

            // Runs on the simulation thread of both peers; every decision follows synchronized state.
            internal void Tick(int tick)
            {
                var mission = FrameworkPlugin.Missions.Current;
                if (mission?.Mode.IsRealMultiplayer != true || tick < start || Failure != null) return;
                try
                {
                    if (Sides == null)
                    {
                        Runner.Require(tick == start, "the fixture missed its tick");
                        session = mission.SessionId;
                        Build();
                    }
                    else if (mission.SessionId != session)
                    {
                        if (!mission.IsSave || Finished != 1) return;
                        session = mission.SessionId;
                        string loaded = State();
                        AcceptLog.Info($"TOWER_WEAPONS_MP_STATE phase=loaded tick={tick} {loaded}");
                        Runner.Require(loaded == saved, "towers, weapons, crews or units changed by the shared save");
                        stage = 1;
                        Volatile.Write(ref ready, 2);
                    }
                    else if (tick == start + 20) Fill();
                    else if (tick == start + 60) CheckFull(tick);
                    else if (Enabled && Ready > stage && Finished == stage) Follow(tick);
                }
                catch (Exception error) { Volatile.Write(ref failure, error.Message); }
            }

            private void Build()
            {
                var players = GamePlayerManagerAPI.Instance;
                Sides = Enumerable.Range(1, 8).Where(player => players.GetPlayerKeepId(player) > 0 && !players.IsAIPlayer(player))
                    .Select(player => new Side { Owner = player }).ToArray();
                Runner.Require(Sides.Length == 2, $"{Sides.Length} human keeps");
                foreach (Side side in Sides)
                {
                    var door = players.GetPlayerKeepDoorPosition(side.Owner);
                    players.AddPlayerGold(side.Owner, 20000);
                    side.Posts = new[] { Ballista, Mangonel }.Select(weapon => new Post { Weapon = weapon, Tower = TowerWeaponSteps.Build(side.Owner,
                        weapon.Mapper == Mangonel.Mapper ? eMappers.MAPPER_TOWER4 : eMappers.MAPPER_TOWER5, ((int)door.X, (int)door.Y)) }).ToArray();
                    foreach (Post post in side.Posts) BuildStairs(post.Tower, side.Owner);
                }
            }

            private void Fill()
            {
                foreach (Side side in Sides)
                    foreach (Post post in side.Posts)
                    {
                        FindRoof(post.Tower);
                        TowerWeaponSteps.Fill(post.Tower, side.Owner, 0);
                        post.Crew = GroundCrew(post.Tower, side.Owner);
                    }
            }

            private void CheckFull(int tick)
            {
                foreach (Post post in Sides.SelectMany(side => side.Posts))
                {
                    Runner.Require(FreeRoofTiles(post.Tower) == 0, $"tower {post.Tower.Id} still has free roof tiles");
                    RequireUnits(post.Tower);
                }
                AcceptLog.Info($"TOWER_WEAPONS_MP_STATE phase=full tick={tick} {State()}");
                Volatile.Write(ref ready, 1);
            }

            private void Follow(int tick)
            {
                foreach (Side side in Sides)
                {
                    Post post = side.Posts[stage];
                    if (post.Id != 0) continue;
                    post.Id = Weapons(side.Owner, post.Weapon.Type).SingleOrDefault(id => BuildingUnder(id) == post.Tower.Id);
                    if (post.Id == 0) continue;
                    Runner.Require(TowerWeapon(post.Tower) == post.Weapon.Slot, "the tower does not record its weapon");
                    AcceptLog.Info($"TOWER_WEAPONS_MP_WEAPON tick={tick} owner={side.Owner} type={post.Weapon.Type} unit={post.Id}/{GlobalId(post.Id)} tile={TileOf(post.Id)}");
                    // The same tick on both peers: the weapon appears through a synchronized command.
                    OrderCrew(post.Id, post.Crew, side.Owner);
                }
                if (mannedTick == 0)
                {
                    if (!Sides.All(side => side.Posts[stage].Id != 0 && side.Posts[stage].Crew.All(Mounted))) return;
                    mannedTick = tick;
                }
                if ((tick - mannedTick) % ObservedInterval != 0) return;
                foreach (Post post in Sides.SelectMany(side => side.Posts)) RequireUnits(post.Tower);
                saved = State();
                AcceptLog.Info($"TOWER_WEAPONS_MP_STATE phase=manned{stage} tick={tick} {saved} gold=" +
                    string.Join(",", Sides.Select(side => GamePlayerManagerAPI.Instance.GetPlayerGold(side.Owner))));
                if (tick - mannedTick < ObservedTicks) return;
                mannedTick = 0;
                Volatile.Write(ref finished, stage + 1);
            }

            // Identical lines on both peers prove the same units, tiles and weapons.
            private string State() => string.Join(" ", Sides.SelectMany(side => side.Posts.Select(post =>
                $"owner={side.Owner} tower={post.Tower.Id} slot={TowerWeapon(post.Tower)} weapon={post.Id}/{GlobalId(post.Id)} mounted={post.Crew.Count(Mounted)} units=" +
                string.Join(",", post.Tower.Units.Concat(post.Crew).Select(unit => $"{unit.Id}/{GlobalId(unit.Id)}@{TileOf(unit.Id)}")))));
        }
    }
}
