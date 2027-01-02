using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using APIShared;
using APIShared.Automation;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace RandomEventsFortificationTest
{
    [BepInPlugin(Guid, "Random Events Fortification Test", "0.1.0")]
    [BepInDependency("APIShared_Serp", "0.89.0")]
    [BepInDependency("RandomEvents_Serp")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private const string Guid = "RandomEventsFortificationTest_Serp";

        private void Awake()
        {
            string path = Path.Combine(Paths.ConfigPath, "SerpAutomation", Guid + ".run");
            if (!File.Exists(path)) return;
            string[] lines = File.ReadAllLines(path);
            if (lines.Length != 2 || (lines[1] != "closed-wall" && lines[1] != "open-keep" &&
                lines[1] != "limits" && lines[1] != "limits-extreme") ||
                !System.Guid.TryParseExact(lines[0], "N", out var runId))
                return;
            File.Delete(path);
            string scenario = lines[1];
            var log = Logger;
            var api = ApiShared.ForMod(Guid);
            api.WhenReady(_ => api.Ui.TryPost(() => api.Automation.Start(runId, new Fixture(log).Steps(scenario), log, quitWhenDone: true)));
        }
    }

    internal sealed class Fixture
    {
        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly ManualLogSource log;
        private object runtime;
        private object state;
        private int player, keepX, keepY, radius, signpostX, signpostY;
        private ushort outside;

        internal Fixture(ManualLogSource log) => this.log = log;

        private bool extreme;
        internal IEnumerable<AutomationStep> Steps(string scenario)
        {
            extreme = scenario == "limits-extreme";
            yield return new AutomationStep("prepare fixed skirmish", TimeSpan.FromSeconds(150), Start);
            if (scenario == "limits" || extreme)
            {
                yield return new AutomationStep("check spawn limits", TimeSpan.FromSeconds(60), CheckLimits, missionBound: true);
                yield break;
            }
            if (scenario == "open-keep")
            {
                yield return new AutomationStep("confirm Vanilla march with open Keep", TimeSpan.FromSeconds(60), ObserveOpen, missionBound: true);
                yield break;
            }
            yield return new AutomationStep("close and confirm wall ring", TimeSpan.FromSeconds(35), Enclose, missionBound: true);
            yield return new AutomationStep("spawn events and observe arrivals", TimeSpan.FromSeconds(90), Observe, missionBound: true);
        }

        private IEnumerable<AutomationWait> Start(AutomationRun run)
        {
            var plugin = Chainloader.PluginInfos["RandomEvents_Serp"].Instance;
            object settings = plugin.GetType().GetProperty("Settings").GetValue(plugin);
            settings.GetType().GetProperty("EnableMod").SetValue(settings, true);
            foreach (var chance in settings.GetType().GetProperties().Where(property =>
                property.CanWrite && property.PropertyType == typeof(int) && property.Name.EndsWith("Chance", StringComparison.Ordinal)))
                chance.SetValue(settings, 0);
            runtime = plugin.GetType().GetField("runtime", Members).GetValue(plugin);
            var ai = new SkirmishAiSlot("DoNothing") { Placement = new SkirmishSlotPlacement(1, 2) };
            foreach (var wait in run.StartSkirmish(new SkirmishStartOptions("4spielerkarte.map", new[] { ai })
            {
                Human = new SkirmishSlotPlacement(0, 1),
                PeaceTimeMinutes = 0, GameSpeed = 80, StartingGoods = SkirmishStartingGoods.High,
                AutosaveMinutes = 0, PrebuiltCastles = false, AutoTrade = false, ExtremeTroops = extreme
            }))
                yield return wait;
            var mission = run.CurrentMission;
            yield return run.WaitForPlayState(mission);
            if (MainViewModel.Instance.Show_HUD_Briefing)
                MainViewModel.Instance.ButtonBriefingResumeCommand.Execute(null);
            foreach (var wait in run.SetPause(mission, false)) yield return wait;
            yield return AutomationWait.Until("initialized RandomEvents state", () => run.InSimulation(mission, Ready));
            yield return run.WaitForTicks(mission, 150);
            run.InSimulation(mission, EnsureLord);
            yield return AutomationWait.Until("living fixture lord", () => run.InSimulation(mission, () => HasLord(out _)));
        }

        private bool Ready()
        {
            state = runtime.GetType().GetField("state", Members).GetValue(runtime);
            player = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            return state != null && player == 1;
        }

        private bool SelectSignpost(out object target, out string reason)
        {
            object registry = runtime.GetType().GetField("signpostRegistry", Members).GetValue(runtime);
            object[] args = { player, null, null };
            bool selected = (bool)registry.GetType().GetMethod("TryGetClosestSignpostToPlayer").Invoke(registry, args);
            target = args[1];
            reason = (string)args[2];
            return selected;
        }

        private bool HasLord(out string reason)
        {
            var resolver = runtime.GetType().Assembly.GetType("RandomEvents.RandomEventsParticipantResolver");
            object[] args = { player, null };
            bool alive = (bool)resolver.GetMethod("TryGetLivingLord", Members).Invoke(null, args);
            reason = (string)args[1];
            return alive;
        }

        private unsafe bool EnsureLord()
        {
            if (HasLord(out _)) return true;
            var players = GamePlayerManagerAPI.Instance;
            Require(players.GetLordUnitId(player) == 0, "test player already has a registered but invalid Lord");
            int keepId = players.GetPlayerKeepId(player);
            Require(BuildingAccess.TryGetById(keepId, out GameBuilding* keep, out _), "cannot place test lord without a Keep");
            int x = keep->r_TilePositionXBegin;
            int y = keep->r_TilePositionYBegin;
            var tiles = GameTileManagerAPI.Instance;
            var candidates = from dy in Enumerable.Range(-7, 15)
                             from dx in Enumerable.Range(-7, 15)
                             orderby dx * dx + dy * dy
                             select (X: x + dx, Y: y + dy);
            var point = candidates.First(p => Component(p.X, p.Y) != 0 &&
                tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(p.X, p.Y)));
            int unitId = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(player, player,
                point.X, point.Y, tiles.GetTileHeight(tiles.GetTileId(point.X, point.Y)), eChimps.CHIMP_TYPE_LORD));
            Require(UnitAccess.TryGetById(unitId, out GameUnit* lord, out _) &&
                lord->r_UnitChimp == eChimps.CHIMP_TYPE_LORD && lord->r_ControllableForPlayerId == player && lord->r_GlobalId != 0,
                "test Lord creation failed");
            players.SetLordUnitId(player, unitId);
            players.SetLordUnitGlobalId(player, checked((int)lord->r_GlobalId));
            log.LogInfo($"Registered test Lord {unitId}/{lord->r_GlobalId} at {point.X},{point.Y}");
            return true;
        }

        private IEnumerable<AutomationWait> Enclose(AutomationRun run)
        {
            var mission = run.CurrentMission;
            run.InSimulation(mission, PrepareGeometry);
            run.InSimulation(mission, BuildRing);
            yield return run.WaitForTicks(mission, 20);
            run.InSimulation(mission, () =>
            {
                var tiles = GameTileManagerAPI.Instance;
                var invalid = Ring(radius).Distinct().Where(p =>
                    (tiles.GetTilePropertyFlag(tiles.GetTileId(p.X, p.Y)) & TilePropertyFlag.IsWall) == 0 ||
                    (tiles.GetWallOwnerLayer()[tiles.GetTileId(p.X, p.Y)] & 7) + 1 != player).ToArray();
                Require(invalid.Length == 0, $"the ring contains {invalid.Length} invalid walls: " +
                    string.Join(", ", invalid.Take(8).Select(p => $"{p.X}/{p.Y}: " +
                        $"{tiles.GetTilePropertyFlag(tiles.GetTileId(p.X, p.Y))}" +
                        $"/P{tiles.GetTilePlayerOwnerId(tiles.GetTileId(p.X, p.Y))}")));
                outside = Component(signpostX, signpostY);
                ushort inside = Component(keepX, keepY + radius - 1);
                Require(outside != 0 && inside != 0 && outside != inside,
                    "the wall ring did not disconnect the outer and inner ground");
                return true;
            });
        }

        private IEnumerable<AutomationWait> ObserveOpen(AutomationRun run)
        {
            var mission = run.CurrentMission;
            run.InSimulation(mission, PrepareGeometry);
            yield return run.WaitForTicks(mission, 8);
            var ids = run.InSimulation(mission, () =>
            {
                var before = new HashSet<uint>(Snapshot().Select(unit => unit.Id));
                Fire("Archers");
                var spawned = Snapshot().Where(unit => !before.Contains(unit.Id)).ToList();
                Require(spawned.Any(unit => unit.Kind == eChimps.CHIMP_TYPE_ARCHER && unit.Owner == player) &&
                    spawned.Any(unit => unit.Kind == eChimps.CHIMP_TYPE_MONK && unit.Owner == player),
                    "the open Keep did not receive archers and monk");
                Require(spawned.All(unit => Distance(unit.X, unit.Y) >= 5), "an open-case unit began inside the future wall");
                return new HashSet<uint>(spawned.Select(unit => unit.Id));
            });
            var arrived = new HashSet<eChimps>();
            yield return AutomationWait.Until("archer and monk approach the open Keep", () => run.InSimulation(mission, () =>
            {
                foreach (var unit in Snapshot())
                {
                    if (ids.Contains(unit.Id) && Distance(unit.X, unit.Y) <= -5 && arrived.Add(unit.Kind))
                        log.LogInfo($"OPEN_KEEP_ARRIVAL {unit.Kind} owner={unit.Owner} unit={unit.Id} at {unit.X},{unit.Y}");
                }
                return arrived.Count == 2;
            }));
        }

        private unsafe bool PrepareGeometry()
        {
            player = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            int keepId = GamePlayerManagerAPI.Instance.GetPlayerKeepId(player);
            Require(BuildingAccess.TryGetById(keepId, out GameBuilding* keep, out _), "missing test Keep");
            keepX = keep->r_TilePositionXBegin;
            keepY = keep->r_TilePositionYBegin;
            var tiles = GameTileManagerAPI.Instance;
            ushort connected = 0;
            for (int candidate = 9; candidate <= 23; candidate++)
            {
                ushort region = Component(keepX, keepY + candidate);
                if (region != 0 && Ring(candidate).All(p => Component(p.X, p.Y) == region &&
                    tiles.IsTileWalkableAndUnoccupied(tiles.GetTileId(p.X, p.Y))))
                {
                    radius = candidate;
                    connected = region;
                    break;
                }
            }
            Require(radius > 0, $"no connected buildable ring around ({keepX},{keepY})");
            PlaceSignpost(connected);
            log.LogInfo($"Fixture: player={player} Keep=({keepX},{keepY}) radius={radius} source=({signpostX},{signpostY})");
            return true;
        }

        private bool BuildRing()
        {
            var players = GamePlayerManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            foreach (var p in Ring(radius).Distinct())
            {
                if (players.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS) < 8)
                    players.TryAddGood(player, eGoods.STORED_STONE_BLOCKS, 8);
                Require(players.GetGoodAmount(player, eGoods.STORED_STONE_BLOCKS) > 0,
                    $"no stone available to build wall at {p.X},{p.Y}");
                buildings.CreateWall(player, p.X, p.Y, p.X, p.Y, eMappers.MAPPER_WALL);
            }
            return true;
        }

        private void PlaceSignpost(ushort region)
        {
            object placement = runtime.GetType().GetField("signpostPlacement", Members).GetValue(runtime);
            object registry = runtime.GetType().GetField("signpostRegistry", Members).GetValue(runtime);
            var spawn = placement.GetType().GetMethod("SpawnSignpost", Members);
            var footprint = placement.GetType().GetMethod("IsFreeWalkableFootprint", Members);
            var candidates = from dy in Enumerable.Range(-8, 17)
                             from dx in Enumerable.Range(radius + 12, 22)
                             orderby Math.Abs(dy), dx, dy
                             select (X: keepX + dx, Y: keepY + dy);
            foreach (var p in candidates)
            {
                if (Component(p.X, p.Y) != region || Component(p.X - 1, p.Y) != region ||
                    !(bool)footprint.Invoke(null, new object[] { p.X, p.Y }))
                    continue;
                int id = (int)spawn.Invoke(placement, new object[] { p.X, p.Y });
                if (id <= 0) continue;
                if (!(bool)registry.GetType().GetMethod("TryRegister").Invoke(registry, new object[] { id, 0 }))
                {
                    GameBuildingManagerAPI.Instance.DeleteBuildingSafe(id);
                    continue;
                }
                registry.GetType().GetMethod("SetEligibleSignposts").Invoke(registry, new object[] { new[] { id } });
                Require(SelectSignpost(out object target, out string reason) &&
                    (int)target.GetType().GetProperty("BuildingId").GetValue(target) == id,
                    $"fixture signpost {id} unavailable: {reason}");
                signpostX = p.X - 1;
                signpostY = p.Y;
                return;
            }
            throw new InvalidOperationException("could not register a signpost on the same ground as the planned walls");
        }

        private IEnumerable<AutomationWait> Observe(AutomationRun run)
        {
            var mission = run.CurrentMission;
            var spawned = run.InSimulation(mission, () =>
            {
                Require(HasLord(out string reason), $"no living lord: {reason}");
                object registry = runtime.GetType().GetField("signpostRegistry", Members).GetValue(runtime);
                object[] args = { player, null, null, 0, 0, null };
                bool targeted = (bool)registry.GetType().GetMethod("TryBeginTargetedEvent").Invoke(registry, args);
                (args[1] as IDisposable)?.Dispose();
                Require(targeted, $"no archer source: {args[5]}");
                log.LogInfo($"Validated archer source: {args[3]},{args[4]}, outer region={outside}");
                var before = new HashSet<uint>(Snapshot().Select(unit => unit.Id));
                Fire("Archers");
                Fire("Bandits");
                return Snapshot().Where(unit => !before.Contains(unit.Id)).ToList();
            });
            Require(spawned.Any(unit => unit.Kind == eChimps.CHIMP_TYPE_ARCHER && unit.Owner == player) &&
                spawned.Any(unit => unit.Kind == eChimps.CHIMP_TYPE_MONK && unit.Owner == player) &&
                spawned.Any(unit => unit.Kind == eChimps.CHIMP_TYPE_MACEMAN && unit.Owner != player),
                "the blocked Keep did not receive archers, monk and bandits");
            Require(spawned.All(unit => Distance(unit.X, unit.Y) >= 5), "an event unit began at the wall");

            var ids = new HashSet<uint>(spawned.Select(unit => unit.Id));
            var arrived = new HashSet<eChimps>();
            yield return AutomationWait.Until("archer, monk and bandit arrive outside the ring", () => run.InSimulation(mission, () =>
            {
                foreach (var unit in Snapshot())
                {
                    if (ids.Contains(unit.Id) && Distance(unit.X, unit.Y) <= 3 &&
                        Component(unit.X, unit.Y) == outside && arrived.Add(unit.Kind))
                        log.LogInfo($"ARRIVAL {unit.Kind} owner={unit.Owner} unit={unit.Id} at {unit.X},{unit.Y}");
                }
                return arrived.Count == 3;
            }));
        }

        private IEnumerable<AutomationWait> CheckLimits(AutomationRun run)
        {
            var mission = run.CurrentMission;
            // Guarantee an eligible bandit target on the signpost's path component.
            foreach (var wait in Enclose(run)) yield return wait;
            run.InSimulation(mission, ExerciseLimits);
            yield return run.WaitForTicks(mission, 30);
        }

        private unsafe bool ExerciseLimits()
        {
            Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out GamePlayerResources* resources)
                && resources != null, "missing player resources");
            int capacity = extreme ? 9999 : 2999;
            int quota = (capacity + 1 - 100) / 2 - 40;
            var units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            int FreeGroups()
            {
                int count = 0;
                foreach (ref var tribe in GameTribeManagerAPI.Instance.GetTribeAsSpan())
                    if (tribe.r_AliveState == AliveState.None) count++;
                return count;
            }
            int groups = FreeGroups();
            // Simulate an exhausted pool only inside this locked callback. Never
            // advance the simulation with synthetic states or touch occupied slots.
            var masked = new List<int>();
            try
            {
                for (int i = 0; i < capacity; i++)
                {
                    if (units[i].r_AliveState != AliveState.None) continue;
                    masked.Add(i);
                    units[i].r_AliveState = AliveState.MarkedForDeletion;
                }
                foreach (string name in new[] { "Fair", "Archers", "Bandits", "LionAttack", "Rabbits" })
                    Fire(name, false);
                Require(FreeGroups() == groups, "empty tribes after rejected events");
                // Release low IDs first. Only the still-masked slots are restored below.
                masked.Reverse();
                void Release(int count)
                {
                    var pool = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                    while (count-- > 0)
                    {
                        int index = masked[masked.Count - 1];
                        masked.RemoveAt(masked.Count - 1);
                        pool[index].r_AliveState = AliveState.None;
                    }
                }
                int FreeUnits()
                {
                    var pool = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                    int count = 0;
                    for (int i = 0; i < capacity; i++)
                        if (pool[i].r_AliveState == AliveState.None) count++;
                    return count;
                }
                Release(4);
                Fire("Fair", false);
                Release(1);
                Fire("Fair");
                Require(FreeUnits() == 0, "fair must occupy all five slots");
                Release(3);
                Fire("LionAttack", false);
                Release(1);
                Fire("LionAttack");
                Require(FreeUnits() <= 1 && FreeGroups() == groups - 1, "expected one complete lion group");
                Release(2 - FreeUnits());
                Fire("Bandits");
                Require(FreeUnits() == 0, "bandits must fill the remaining two slots");
                groups = FreeGroups();
            }
            finally
            {
                foreach (int i in masked) units[i].r_AliveState = AliveState.None;
            }
            uint original = resources->r_SoldiersAmount;
            int pending = 0;
            foreach (ref var unit in units)
                if (unit.r_AliveState == AliveState.NeedsInit && unit.r_ControllableForPlayerId == player) pending++;
            var before = new HashSet<uint>(Snapshot().Select(u => u.Id));
            try
            {
                resources->r_SoldiersAmount = checked((uint)(quota - pending - resources->r_UnitsTransitioningIntoSoldiers));
                Fire("Archers", false);
                resources->r_SoldiersAmount--;
                Fire("Archers", false);
                Require(FreeGroups() == groups && Snapshot().All(u => before.Contains(u.Id)), "spawn at full quota");
                resources->r_SoldiersAmount -= 2;
                Fire("Archers");
                var arrivals = Snapshot().Where(u => !before.Contains(u.Id) && u.Owner == player).ToList();
                Require(arrivals.Count(u => u.Kind == eChimps.CHIMP_TYPE_ARCHER) == 2 &&
                    arrivals.Count(u => u.Kind == eChimps.CHIMP_TYPE_MONK) == 1 && groups - FreeGroups() == 2,
                    $"expected two archers and one monk, got {arrivals.Count} units and {groups - FreeGroups()} tribes");
                Fire("Archers", false);
            }
            finally { resources->r_SoldiersAmount = original; }
            log.LogInfo($"EVENT_LIMITS capacity={capacity} quota={quota} blocked=5 archers=2 monks=1 tribes=2");
            return true;
        }

        private void Fire(string name, bool expected = true)
        {
            var type = runtime.GetType();
            var definitions = type.Assembly.GetType("RandomEvents.RandomEventDefinitions");
            var kind = Enum.Parse(type.Assembly.GetType("RandomEvents.RandomEventKind"), name);
            object definition = definitions.GetMethod("Get").Invoke(null, new[] { kind });
            var startField = state.GetType().GetField("StartAbsoluteMonth", Members);
            object original = startField.GetValue(state);
            var clock = GameTimeManagerAPI.Instance;
            startField.SetValue(state, checked((int)(clock.GetCurrentYear() * 12 + clock.GetCurrentMonth()) - 3));
            try
            {
                Require((bool)type.GetMethod("DispatchDirectEventCore", Members).Invoke(runtime, new[] { definition, (object)40, player }) == expected,
                    name + " dispatch expected " + expected);
            }
            finally { startField.SetValue(state, original); }
        }

        private static List<(uint Id, eChimps Kind, int Owner, int X, int Y)> Snapshot()
        {
            var result = new List<(uint, eChimps, int, int, int)>();
            foreach (ref GameUnit unit in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                if (unit.r_GlobalId != 0 &&
                    (unit.r_AliveState == AliveState.NeedsInit || unit.r_AliveState == AliveState.IsAlive) &&
                    (unit.r_UnitChimp == eChimps.CHIMP_TYPE_ARCHER || unit.r_UnitChimp == eChimps.CHIMP_TYPE_MONK ||
                     unit.r_UnitChimp == eChimps.CHIMP_TYPE_MACEMAN))
                    result.Add((unit.r_GlobalId, unit.r_UnitChimp, unit.r_ControllableForPlayerId,
                        unit.r_CurrentTilePositionX, unit.r_CurrentTilePositionY));
            return result;
        }

        private IEnumerable<(int X, int Y)> Ring(int size)
        {
            for (int delta = -size; delta <= size; delta++)
            {
                yield return (keepX + delta, keepY - size);
                yield return (keepX + delta, keepY + size);
                yield return (keepX - size, keepY + delta);
                yield return (keepX + size, keepY + delta);
            }
        }

        private int Distance(int x, int y) => Math.Max(Math.Abs(x - keepX), Math.Abs(y - keepY)) - radius;

        private static ushort Component(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            return tiles.IsTileInsideMapBounds(x, y)
                ? (ushort)GamePathingManagerAPI.Instance.GetPathComponentId(x, y)
                : (ushort)0;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
