using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace InGameTestFramework
{
    // User finding 13.12.2026 on test_pathfinding.map: the ~750 Macemen the map places together were sent as one
    // group onto a wall crest. With Pathfinding and improved manual commands every member went onto the crest when the
    // wall had stairs or a siege tower (Vanilla spreads them in front of it); with ladders only as many as fit went,
    // and the click lagged. These steps rebuild that world for the local player and measure per wall kind:
    //  - how many members get the order (requested target +0xE8 changed), how many have a route, where their
    //    destinations lie (crest, stairs, tower deck, ground) and where they stand later;
    //  - the cost of the click (Pathfinding admission and slot methods, native Pre->Post, tick and frame gaps) and of
    //    a short post window (landing replans, route fields), then tick/frame gaps only.
    // The same steps run with Pathfinding EnableMod=false as the Vanilla control (mode=vanilla).
    // The mod cases and pure Maceman controls assert destination distribution and actual ladder arrivals. The mixed
    // Vanilla cases and the timings are comparative. The tick hook only stamps the tick window, members are sampled
    // every `sample` ticks, and the method wrappers are removed after the post window.
    internal static partial class PathfindingHoverSteps
    {
        private static List<(int X, int Y)> massTiles = new List<(int X, int Y)>();
        private static (int X, int Y)[] massReferenceTiles;
        private static (int X, int Y) massAttackBuilding;
        private static int massRegion;
        private static string massMode = "";
        private static readonly List<(int Id, uint Global)> massLadders = new List<(int Id, uint Global)>();
        private static readonly Dictionary<string, ((int X, int Y) Target, MassMember[] Members)> massSlotSamples =
            new Dictionary<string, ((int X, int Y), MassMember[])>(StringComparer.Ordinal);

        // Per-member and per-command costs beyond PerfMethods: the native probe body, route-field expansion, the slot
        // search, the landing replan after a slotless climb and the per-member destination writes at dispatch.
        private static readonly string[] MassExtraMethods =
        {
            "FindWallApproach", "CaptureFootSlots", "TryStageAssassinFoot", "PrepareWallSlots",
            "ProbeNativePathWithLadderSegments", "AdvanceFastField", "CaptureGroundSlots", "TryApplyRouteGraphReplan",
            "TryApplySlotlessGroupDestination", "ApplyDefaultGroupDestination", "AdvanceWaitingMoves", "ReplanLadderApproach"
        };

        private static void RegisterManualMassSteps()
        {
            Runner.Register("PathfindingManualMass.Fixture", MassFixture);
            Runner.Register("PathfindingManualMass.Ladders", MassLadders);
            Runner.Register("PathfindingManualMass.Tower", MassTower);
            Runner.Register("PathfindingManualMass.Move", MassMove);
            Runner.Register("PathfindingManualMass.Melee", MassMelee);
            Runner.Register("PathfindingManualMass.AttackBuilding", MassAttackBuilding);
            Runner.Register("PathfindingManualMass.ClimberMoves", MassClimberMoves);
            Runner.Register("PathfindingManualMass.ClimbGroup", MassClimbGroup);
        }

        private static IEnumerable<Wait> MassClimbGroup(Step step)
        {
            bool native = FrameworkPlugin.LastContext?.IsEditor == true;
            var actors = new List<(int Id, uint Global)>();
            (int X, int Y) crest = (373, 400);
            (int X, int Y)[] dry;
            lock (WorldActions.Engine())
            {
                var ladder = ReadMassAuthoredLadders(native).First(l => l.FootComponent == massRegion &&
                    l.CrestComponent == RegressionRegion(crest));
                dry = GroupSquare(ladder.FootTile, 8).Where(tile => RegressionRegion(tile) == massRegion &&
                    IsFreeGround(tile.X, tile.Y)).OrderBy(tile => Chebyshev(tile, ladder.FootTile)).ToArray();
            }
            Runner.Require(dry.Length >= 14, "need ten free spawn tiles and an empty destination");
            var target = dry[dry.Length - 3];
            bool buildingAttack = step.Args?.Contains("building") == true;
            bool attack = buildingAttack || step.Args?.Contains("attack") == true;
            bool block = step.Args?.Contains("block") == true;
            bool assassin = step.Args?.Contains("assassin") == true;
            int blockedActor = 0;
            RouteTileRuleSet blocking = null;
            Action<int> setRule = null;
            var time = GameTimeManagerAPI.Instance;
            int defender = 0;
            uint identity = 0;
            try
            {
                for (int i = 0; i < 10; i++)
                {
                    int id = SpawnRegressionActor(owner, dry[i+1], assassin ? eChimps.CHIMP_TYPE_ARAB_ASSASIN : eChimps.CHIMP_TYPE_MACEMAN);
                    actors.Add((id, ReadRegressionActorIdentity(id)));
                }
                if (buildingAttack)
                {
                    lock (WorldActions.Engine())
                    {
                        var tiles = GameTileManagerAPI.Instance;
                        target = GroupSquare(target, 18).OrderBy(tile => Chebyshev(tile, target)).FirstOrDefault(site =>
                        {
                            int height = tiles.GetTileHeight(tiles.GetTileId(site.X, site.Y));
                            return GroupSquare(site, 3).All(tile => IsFreeGround(tile.X, tile.Y) &&
                                RegressionRegion(tile) == massRegion && tiles.GetTileHeight(tiles.GetTileId(tile.X, tile.Y)) == height &&
                                tiles.GetTilePropertyFlag(tiles.GetTileId(tile.X, tile.Y)) == TilePropertyFlag.IsLand);
                        });
                        Runner.Require(target != default, "no clear Hovel site for the climbing attack");
                        PlaceRegressionBuilding(target, eMappers.MAPPER_HOVEL);
                    }
                    yield return new Until("hostile Hovel", () =>
                    {
                        lock (WorldActions.Engine()) return RegressionBuildingGlobal(target) != 0;
                    });
                    lock (WorldActions.Engine())
                    {
                        defender = BuildingIdAtRegressionTile(target);
                        identity = RegressionBuildingGlobal(target);
                        GameBuildingManagerAPI.Instance.SetMaxHealth(defender, 30000);
                        GameBuildingManagerAPI.Instance.SetCurrentHealth(defender, 30000);
                        Runner.Require(ReadRegressionBuildingHealth(defender,identity) == 30000, "unexpected Hovel health");
                    }
                }
                foreach (Wait wait in SelectRegressionActors(actors.Select(a => a.Id).ToArray())) yield return wait;
                Director.instance.SetEngineFrameRate(20);
                foreach (Wait wait in RegressionClick(crest, () => CursorMatchesTile(crest), _ => { })) yield return wait;
                int start = FrameworkPlugin.Ticks;
                bool Active((int Id, uint Global) a) => assassin
                    ? ReqUnitState(a.Id) is >= ReqClimbHook and <= ReqClimbLast
                    : ReadLadderClimb(a.Id, a.Global, out bool observed, out _) && native == observed;
                yield return new Until("simultaneous climbers", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(FrameworkPlugin.Ticks - start < 800, "did not observe two simultaneous climbers");
                        return actors.Count(Active) >= 2;
                    }
                });
                string label = (native ? "native" : "slotless") + (assassin ? "-assassin" : "") + (block ? "-blocked" : "");
                if (attack)
                {
                    if (!buildingAttack)
                    {
                        defender = SpawnRegressionActor(enemy, target, eChimps.CHIMP_TYPE_SWORDSMAN);
                        identity = ReadRegressionActorIdentity(defender);
                    }
                    lock (WorldActions.Engine())
                    {
                        if (!buildingAttack) SetGroupDefenderHealth(defender, identity, 1000000);
                        foreach (var actor in actors) SetGroupDefenderHealth(actor.Id, actor.Global, 1000000);
                    }
                    using var ordersObserved = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                    {
                        if (args.TargetValue1 == defender && args.a6 != 1)
                            AcceptLog.Info($"CLIMB_TARGET phase={args.Phase} ownerTribe={args.TribeId} target={args.TargetValue1}/{args.TargetValue2} type={args.AICommand} extra={args.a6} result={args.ReturnValue}");
                    });
                    foreach (Wait wait in RegressionClick(target, () => buildingAttack
                            ? GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == defender
                            : GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender,
                        cursor => AcceptLog.Info($"CLIMB_ATTACK {label} cursor={cursor}"), buildingAttack ? 0 : defender)) yield return wait;
                    (int Id, uint Global)[] climbing;
                    lock (WorldActions.Engine()) climbing = actors.Where(Active).ToArray();
                    Runner.Require(climbing.Length >= 2, "attack missed simultaneous climbs");
                    if (buildingAttack && !native)
                    {
                        foreach (Wait w in GameSteps.Pause(new Step { Args = new[] { "on" } })) yield return w;
                        string path = PatrolSavePath();
                        Runner.Require(!File.Exists(path), "climb attack save already exists");
                        yield return new Until("safe to save pending attack", () => Director.instance.SafeToSave());
                        var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
                        int cx = -1, cy = -1;
                        GameMap.instance.getRotationCentre(ref cx, ref cy);
                        Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, cx, cy, false, false, false),
                            "could not save pending attack");
                        yield return new Until("pending attack saved", () => File.Exists(path) && new FileInfo(path).Length > 0);
                        long before = Interlocked.Read(ref FrameworkPlugin.StartedSession);
                        foreach (Wait w in GameSteps.QuitToMenu(new Step { Args = new[] { "menu" } })) yield return w;
                        if (step.Args.Contains("resave"))
                        {
                            int PendingAtArchiveTick()
                            {
                                var runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
                                var batch = runtime.GetType().GetField("restoredClimbingMoveLoad", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(runtime);
                                int staged = batch == null ? 0 : ((System.Collections.ICollection)Member(batch, "Orders")).Count;
                                int live = ((System.Collections.IDictionary)Member(runtime, "climbingMoveOrders")).Count;
                                bool known = APIShared.Simulation.SimulationClock.TryGetCurrentTick(FrameworkPlugin.LastContext, out int tick);
                                AcceptLog.Info($"CLIMB_PAUSED staged={staged} live={live} archive={FrameworkPlugin.AnchorTick} tick={tick}");
                                Runner.Require(known && tick == FrameworkPlugin.AnchorTick && GamePlayerManagerAPI.Instance.IsLocalPaused(),
                                    "simulation advanced before re-save");
                                Runner.Require(live == 0, "climbing orders already consumed at archive tick");
                                return staged;
                            }
                            foreach (Wait w in GameSteps.LoadSave(new Step { Args = new[] { path, "archive" } })) yield return w;
                            int count = PendingAtArchiveTick();
                            Runner.Require(count >= 2, "no loaded climbing group before re-save");
                            yield return new Until("safe to re-save", () => Director.instance.SafeToSave());
                            path = Path.Combine(Path.GetDirectoryName(path),
                                $"ProductionAcceptance-{AcceptLog.RunId}-{Guid.NewGuid().ToString("N").Substring(0, 8)}.sav");
                            Runner.Require(!File.Exists(path) && EngineInterface.SaveSaveGame(path, screen.x, screen.y, cx, cy, false, false, false)
                                && PendingAtArchiveTick() == count, "re-save failed or consumed orders");
                            yield return new Until("second file", () => File.Exists(path) && new FileInfo(path).Length > 0);
                            foreach (Wait w in GameSteps.QuitToMenu(new Step { Args = new[] { "menu" } })) yield return w;
                            foreach (Wait w in GameSteps.LoadSave(new Step { Args = new[] { path, "archive" } })) yield return w;
                            Runner.Require(PendingAtArchiveTick() == count, "orders missing after second load");
                            AcceptLog.Info($"CLIMB_RESAVE orders={count} target={identity}");
                            // Vanilla resets building health during startup ticks too. Match
                            // the normal LoadSave checkpoint before applying test durability.
                            int resumeTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                            foreach (Wait w in GameSteps.Pause(new Step { Args = new[] { "off" } })) yield return w;
                            yield return new Until("first simulation ticks after re-save",
                                () => Volatile.Read(ref FrameworkPlugin.Ticks) > resumeTick + 20);
                        }
                        else foreach (Wait w in GameSteps.LoadSave(new Step { Id = step.Id + "-reload", Args = new[] { path } })) yield return w;
                        lock (WorldActions.Engine())
                            Runner.Require(Interlocked.Read(ref FrameworkPlugin.StartedSession) != before &&
                                climbing.All(Active) && RegressionBuildingGlobal(target) == identity,
                                "loading did not restore the climbing group and its attack target");
                        // Vanilla restores unit/building maximum health from its definitions on load.
                        // Restore the same test durability so walkers cannot destroy the target before landing.
                        lock (WorldActions.Engine())
                        {
                            AcceptLog.Info($"CLIMB_RELOAD buildingHealth={ReadRegressionBuildingHealth(defender,identity)}");
                            GameBuildingManagerAPI.Instance.SetMaxHealth(defender, 30000);
                            GameBuildingManagerAPI.Instance.SetCurrentHealth(defender, 30000);
                        }
                        foreach (Wait w in GameSteps.Pause(new Step { Args = new[] { "off" } })) yield return w;
                    }
                    Director.instance.SetEngineFrameRate(120);
                    start = FrameworkPlugin.Ticks;
                    var confirmed = new HashSet<int>();
                    var snapshots = new Dictionary<int,string>();
                    var runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
                    var pending = (System.Collections.IDictionary)Member(runtime, "climbingMoveOrders");
                    yield return new Until("target identity after climb", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            if (buildingAttack)
                                Runner.Require(RegressionBuildingGlobal(target) == identity && ReadRegressionBuildingHealth(defender,identity) > 0,
                                    $"attack building lost before contact by all units, confirmed={confirmed.Count}");
                            foreach (var a in climbing)
                            {
                                string state = $"{Active(a)} pending={pending.Contains(a.Id)} tribe={RegressionTribe(a.Id)}";
                                if (snapshots.TryGetValue(a.Id, out var previous) && state == previous) continue;
                                snapshots[a.Id] = state;
                                AcceptLog.Info($"CLIMB_MEMBER {state} {DescribeRegressionActor(a.Id)} context={ReadRegressionOrder(a.Id,a.Global).ContextTarget}");
                            }
                            foreach (var a in actors)
                                if (!confirmed.Contains(a.Id) && !Active(a))
                                {
                                    var current = ReadRegressionOrder(a.Id,a.Global);
                                    if (buildingAttack
                                        ? RegressionBuildingGlobal(target) == identity && ClimbBuildingTarget(a.Id, defender) &&
                                            Chebyshev(current.Position, target) <= 5
                                        : current.AIOrder == (int)TribeAICommand.AttackUnit && current.ContextTarget == identity &&
                                            Chebyshev(current.Position, PathfindingShiftOrders.Tile(defender)) <= 3)
                                        confirmed.Add(a.Id);
                                }
                            if (FrameworkPlugin.Ticks - start >= 2400)
                                foreach (var missing in actors.Where(a => !confirmed.Contains(a.Id)))
                                    AcceptLog.Info($"CLIMB_MISSING actor={DescribeRegressionActor(missing.Id)} target={target} footprintMatches={buildingAttack && ClimbBuildingTarget(missing.Id, defender)}");
                            Runner.Require(FrameworkPlugin.Ticks - start < 2400,
                                $"attack confirmed={confirmed.Count}/{actors.Count}, missed climbers={climbing.Count(a => !confirmed.Contains(a.Id))}");
                            return confirmed.Count == actors.Count && (buildingAttack
                                ? ReadRegressionBuildingHealth(defender,identity) < 30000
                                : ReadRegressionUnitHealth(defender) < 1000000);
                        }
                    });
                    yield break;
                }
                (int,int,int,int) movingCursor = default;
                foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target),
                    cursor => { movingCursor = cursor; GameSteps.CaptureScreenshot(label + "-cursor"); })) yield return wait;
                yield return new Delay(100);
                GameSteps.CaptureScreenshot(label + "-markers");
                var goals = new Dictionary<int, (int X, int Y)>();
                lock (WorldActions.Engine())
                {
                    object commands = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
                    var orders = (System.Collections.IDictionary)Member(commands, "climbingMoveOrders");
                    var active = actors.Where(Active).ToArray();
                    Runner.Require(active.Length >= 2, "replacement missed simultaneous climbs");
                    foreach (var a in actors)
                    {
                        var order = orders[a.Id];
                        if (Active(a)) Runner.Require(order != null, $"no pending order for {a.Id}");
                        goals[a.Id] = order == null ? ReadGroupMarker(a.Id, a.Global) :
                            ((int)Member(order, "X"), (int)Member(order, "Y"));
                    }
                    AcceptLog.Info($"CLIMB_GROUP {label} active={active.Length} goals={string.Join(" ", goals.Values)}");
                    Runner.Require(goals.Values.Distinct().Count() == actors.Count &&
                        goals.Values.All(t => RegressionRegion(t) == massRegion), "duplicate or invalid group goals");
                }
                if (block)
                {
                    (int Id, uint Global) actor;
                    lock (WorldActions.Engine()) actor = actors.First(a => Active(a) && goals[a.Id] != target);
                    blockedActor = actor.Id;
                    var denied = goals[actor.Id];
                    int applied = 0;
                    setRule = tick =>
                    {
                        time.OnTick -= setRule;
                        bool success = ReadLadderClimb(actor.Id, actor.Global, out _, out _) &&
                            RouteTileRules.TryRegister(FrameworkPlugin.Guid, "climbing-group-slot-" + label, out blocking, out _) &&
                            blocking.Set(denied.X, denied.Y, RouteTileEffect.Forbidden, players: 1u << owner);
                        Volatile.Write(ref applied, success ? 1 : -1);
                    };
                    time.OnTick += setRule;
                    yield return new Until("block one assigned tile before landing", () => Volatile.Read(ref applied) != 0);
                    Runner.Require(Volatile.Read(ref applied) == 1, "failed to block one climber destination");
                }
                var arrivals = new HashSet<int>();
                Director.instance.SetEngineFrameRate(100);
                start = FrameworkPlugin.Ticks;
                yield return new Until("individual arrival after landing", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        foreach (var a in actors)
                        {
                            if (Active(a)) continue;
                            var observed = ReadRegressionOrder(a.Id,a.Global);
                            if (a.Id == blockedActor)
                            {
                                Runner.Require(observed.Position != goals[a.Id], "entered forbidden slot");
                                if (observed.Position == observed.Target && !goals.ContainsValue(observed.Position) &&
                                    Chebyshev(observed.Position,target) <= 5 && RegressionRegion(observed.Position) == massRegion)
                                    arrivals.Add(a.Id);
                            }
                            else if (observed.Position == goals[a.Id]) arrivals.Add(a.Id);
                        }
                        Runner.Require(FrameworkPlugin.Ticks - start < 2400, $"only {arrivals.Count} arrived");
                        return arrivals.Count == actors.Count;
                    }
                });
                yield return new Delay(100);
                GameSteps.CaptureScreenshot(label + "-arrivals");
                foreach (Wait wait in SelectRegressionActors(actors.Select(a => a.Id).Reverse().ToArray())) yield return wait;
                foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target),
                    cursor => Runner.Require(movingCursor.Equals(cursor), $"climb {movingCursor} vs ground {cursor}"))) yield return wait;
            }
            finally
            {
                Director.instance.SetEngineFrameRate(250);
                if (setRule != null) time.OnTick -= setRule;
                if (blocking != null)
                {
                    Action<int> clear = null;
                    clear = _ => { blocking.ClearAll(); time.OnTick -= clear; };
                    time.OnTick += clear;
                }
                if (!buildingAttack && defender != 0) RemoveRegressionActor(defender,identity);
                foreach (var a in actors) RemoveRegressionActor(a.Id,a.Global);
            }
        }

        private static unsafe bool ClimbBuildingTarget(int id, int building)
        {
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null) return false;
            uint tile = unit->r_AI_ContextTargetBuildingTileId;
            return tile > 0 && tile <= int.MaxValue && GameTileManagerAPI.Instance.GetTileBuildingId((int)tile) == building;
        }

        private static IEnumerable<Wait> MassClimberMoves(Step step)
        {
            bool native = FrameworkPlugin.LastContext?.IsEditor == true;
            (int X, int Y) crest = (373, 400), start, returnTile, revisedGround;
            int crestRegion;
            lock (WorldActions.Engine())
            {
                crestRegion = RegressionRegion(crest);
                var ladder = ReadMassAuthoredLadders(native).FirstOrDefault(candidate =>
                    candidate.FootComponent == massRegion && candidate.CrestComponent == crestRegion);
                Runner.Require(ladder?.Installed == true, "the authored layout needs a ladder from the starting side to the measured crest");
                var dry = GroupSquare(ladder.FootTile, 6).Where(tile => RegressionRegion(tile) == massRegion &&
                    IsFreeGround(tile.X, tile.Y)).OrderBy(tile => Chebyshev(tile, ladder.FootTile)).ToArray();
                Runner.Require(dry.Length >= 4, "the authored ladder needs two distinct free ground destinations");
                start = dry[1];
                returnTile = dry[dry.Length - 1];
                revisedGround = dry[dry.Length - 2];
            }
            int actor = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN);
            uint global = ReadRegressionActorIdentity(actor);
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { actor })) yield return wait;
                foreach (bool descend in new[] { false, true })
                {
                    if (descend)
                    {
                        foreach (Wait wait in RegressionClick(crest, () => CursorMatchesTile(crest), _ => { }))
                            yield return wait;
                        int climbStarted = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("the Maceman is back on the crest before testing descent", () =>
                        {
                            lock (WorldActions.Engine())
                            {
                                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < climbStarted + 2200,
                                    $"the Maceman did not reach the wall again: {DescribeRegressionActor(actor)}");
                                return RegressionRegion(ReadRegressionOrder(actor, global).Position) == crestRegion &&
                                    !ReadLadderClimb(actor, global, out _, out _);
                            }
                        });
                    }
                    var initial = descend ? returnTile : crest;
                    var replacement = descend ? revisedGround : returnTile;
                    Director.instance.SetEngineFrameRate(20);
                    foreach (Wait wait in RegressionClick(initial, () => CursorMatchesTile(initial), _ => { }))
                        yield return wait;
                    int ordered = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the authored ladder transition started", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < ordered + 1600,
                                $"the Maceman never started the expected ladder climb toward {initial}");
                            return ReadLadderClimb(actor, global, out bool observedNative, out _) && native == observedNative;
                        }
                    });
                    foreach (Wait wait in RegressionClick(replacement, () => CursorMatchesTile(replacement), _ => { }))
                        yield return wait;
                    lock (WorldActions.Engine())
                        Runner.Require(ReadLadderClimb(actor, global, out _, out _), "replacement click missed the active ladder transition");
                    Director.instance.SetEngineFrameRate(250);
                    int revised = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the Maceman lands and follows the revised order", () =>
                    {
                        var current = ReadRegressionOrder(actor, global);
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < revised + 2200,
                            $"replacement {replacement} was not reached: {DescribeRegressionActor(actor)}");
                        return current.Position == replacement && ReadGroupMarker(actor, global) == replacement;
                    });
                    AcceptLog.Info($"PATHFINDING_AUTHORED_CLIMBER_MOVE native={native} descend={descend} from={initial} replacement={replacement} arrived=True");
                }
            }
            finally
            {
                Director.instance.SetEngineFrameRate(250);
                RemoveRegressionActor(actor, global);
            }
        }

        // ---- World -------------------------------------------------------------------------------------

        // args: mode=mod|vanilla scan=x0,y0,x1,y1. Captures the tiles of the largest foreign Maceman tribe (the map's
        // group, owned by the absent map player after the slot remap), removes every foreign unit, the AI's military
        // (map spearmen push ladders) and foreign siege towers, then keeps the captured tiles of one path component.
        private static IEnumerable<Wait> MassFixture(Step step)
        {
            var args = PerfArgs(step);
            Runner.Require(args.TryGetValue("mode", out massMode) && (massMode == "mod" || massMode == "vanilla"),
                "PathfindingManualMass.Fixture needs mode=mod|vanilla");
            bool authored = args.ContainsKey("authored");
            bool editor = FrameworkPlugin.LastContext?.IsEditor == true;
            int[] scan = TestMapArg(step, "scan", 4);
            RequireCursorLayout();
            object settings = GameSteps.ResolveStatic("Pathfinding.PathfindingPlugin::processRoot.Settings");
            Runner.Require(settings != null, "Pathfinding settings are not available");
            string[] names = { "EnableMod", "EnableImprovedManualUnitCommands", "EnableFriendlyMoatTraversal", "EnablePathfindingCore", "EnableMoveFormationEnhancements" };
            var values = names.ToDictionary(name => name, name => settings.GetType().GetProperty(name)?.GetValue(settings, null));
            Runner.Require(Equals(values["EnableMod"], massMode == "mod"), $"Pathfinding EnableMod={values["EnableMod"]} does not match mode={massMode}");
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_SETTINGS mode={massMode} {string.Join(" ", values.Select(pair => $"{pair.Key}={pair.Value}"))}");
            if (editor)
            {
                RequireLocalEditor();
                EditorDirector.instance.SetEditorPlayerID(PerfInt(args, "player", 2));
                owner = EditorDirector.instance.ActivePlayerID;
                enemy = WallOwnerAt(373, 400);
                Runner.Require(owner == WorldActions.Local() && owner != enemy, "the authored Maceman group must be locally controlled opposite the target wall");
            }
            else PrepareRegressionWallReference();
            testMapScanBox = (scan[0], scan[1], scan[2], scan[3]);
            massLadders.Clear();
            massTiles = new List<(int X, int Y)>();
            massAttackBuilding = default;
            massRegion = 0;
            List<(int X, int Y)> captured;
            List<(int Id, uint Global)> removed, towers;
            lock (WorldActions.Engine())
            {
                var group = CaptureMassMacemen(editor);
                captured = group.Select(member => member.Tile).ToList();
                string summary;
                if (authored)
                {
                    var ladders = ReadMassAuthoredLadders(editor);
                    if (!editor)
                    {
                        var players = GamePlayerManagerAPI.Instance;
                        foreach (int ladderOwner in ladders.Select(ladder => ladder.Owner).Distinct())
                        {
                            Runner.Require(ladderOwner > 0 && ladderOwner != enemy, $"the authored ladder owner {ladderOwner} cannot join the local team");
                            players.SetPlayerTeam(ladderOwner, players.GetPlayerTeam(owner));
                            Runner.Require(players.IsPlayerAlliedTo(owner, ladderOwner), $"the local player is not allied to authored ladder owner {ladderOwner}");
                        }
                    }
                    massLadders.AddRange(ladders.Select(ladder => (ladder.Id, ladder.GlobalId)));
                    var preserved = new HashSet<int>(massLadders.Select(ladder => ladder.Id));
                    removed = ClearMassAuthoredWorld(group, preserved);
                    summary = $"preserved authored ladders=[{string.Join("; ", ladders)}]";
                }
                else removed = RemoveTestMapForeignUnits(out summary);
                if (args.TryGetValue("clearWall", out string isolatedTarget))
                {
                    Runner.Require(editor && !authored, "only clear test ladders in an unsaved editor fixture");
                    int region = RegressionRegion(MassTile(isolatedTarget));
                    Runner.Require(region > 0, "missing isolated test wall");
                    foreach (var ladder in SlotlessLadderState.Read(out _).Where(l => l.Installed && l.CrestComponent == region))
                    {
                        RemoveRegressionActor(ladder.Id, ladder.GlobalId);
                        removed.Add((ladder.Id, ladder.GlobalId));
                    }
                }
                towers = DeleteTestMapForeignTowers();
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_WORLD owner={owner} enemy={enemy} removedUnits={removed.Count} [{summary}] " +
                    $"deletedTowers=[{string.Join(",", towers.Select(t => $"{t.Id}/{t.Global}"))}]");
            }
            yield return new Until("foreign map units and foreign siege towers left the world", () =>
            {
                lock (WorldActions.Engine())
                    return removed.All(u => RegressionIdentityRemoved(u.Id, u.Global)) && towers.All(t => !IsTestMapBuildingLive(t.Id, t.Global));
            });
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the cleared map is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                var free = captured.Where(p => IsFreeGround(p.X, p.Y)).ToList();
                var regions = free.GroupBy(RegressionRegion).OrderByDescending(group => group.Count()).ToList();
                Runner.Require(regions.Count > 0 && regions[0].Key > 0, $"none of the {captured.Count} captured Maceman tiles is free ground");
                massRegion = regions[0].Key;
                massTiles = free.Where(p => RegressionRegion(p) == massRegion).ToList();
                // Native idle separation can shift individual authored units while a match starts.
                // Compare commands against the exact first run roster and coordinates each time.
                if (massReferenceTiles == null) massReferenceTiles = massTiles.ToArray();
                else
                {
                    Runner.Require(massReferenceTiles.All(p => IsFreeGround(p.X, p.Y) && RegressionRegion(p) == massRegion),
                        "the first run Maceman tiles are no longer free in this fixture");
                    massTiles = massReferenceTiles.ToList();
                }
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_FIXTURE mode={massMode} captured={captured.Count} free={free.Count} " +
                    $"region={massRegion} tiles={massTiles.Count} regions=[{string.Join(" ", regions.Select(g => $"{g.Key}:{g.Count()}"))}] " +
                    $"bbox=({massTiles.Min(p => p.X)},{massTiles.Min(p => p.Y)})-({massTiles.Max(p => p.X)},{massTiles.Max(p => p.Y)})");
            }
        }

        // The editor can command the authored group directly. In skirmish the same group occupies the unused map slot.
        private static unsafe List<(int Id, uint Global, (int X, int Y) Tile)> CaptureMassMacemen(bool editor)
        {
            var tribes = new Dictionary<int, List<(int Id, uint Global, (int X, int Y) Tile)>>();
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            int owners = 0;
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                if (unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId == 0 ||
                    unit->r_UnitChimp != eChimps.CHIMP_TYPE_MACEMAN) continue;
                int player = unit->r_ControllableForPlayerId;
                if (editor ? player != owner : player == 0 || player == owner || player == enemy) continue;
                owners |= 1 << player;
                if (!tribes.TryGetValue(unit->r_TribeId, out var list))
                    tribes.Add(unit->r_TribeId, list = new List<(int, uint, (int, int))>());
                list.Add((index + 1, unit->r_GlobalId, (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY)));
            }
            Runner.Require(tribes.Count > 0, "the map has no foreign Macemen (expected the map player's Maceman group)");
            var largest = tribes.OrderByDescending(pair => pair.Value.Count).First();
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_CAPTURE ownersMask={owners} tribes=[{string.Join(" ", tribes.OrderByDescending(p => p.Value.Count).Select(p => $"{p.Key}:{p.Value.Count}"))}] " +
                $"chosen={largest.Key} count={largest.Value.Count}");
            return largest.Value.OrderBy(member => member.Global).ToList();
        }

        private static List<SlotlessLadderState.Ladder> ReadMassAuthoredLadders(bool editor)
        {
            var ladders = new List<SlotlessLadderState.Ladder>();
            var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            for (int i = 1; i < records.Length; i++)
            {
                ref readonly var record = ref records[i];
                if (record.r_IsActive == 0 || record.r_ConnectionClass != PathConnectionClass.LadderClimb) continue;
                Runner.Require(editor && record.r_IsEnabledOrOpen != 0 && record.r_RegisteredUnitCount == 0,
                    $"authored ladder {i} must be an unoccupied native portal in the editor and converted before skirmish play");
                Runner.Require(SlotlessLadderState.TryGet(record.r_UnitId, record.r_SubjectGlobalId, out var ladder),
                    $"could not read authored editor ladder {i}");
                ladders.Add(ladder);
            }
            if (!editor)
            {
                ladders.AddRange(SlotlessLadderState.Read(out bool accepting).Where(ladder => ladder.Installed));
                Runner.Require(accepting, "the skirmish does not accept moves through the converted ladder records");
            }
            Runner.Require(ladders.Count > 0, "the fixture map has no authored ladders");
            return ladders.OrderBy(ladder => ladder.Id).ToList();
        }

        private static unsafe List<(int Id, uint Global)> ClearMassAuthoredWorld(
            List<(int Id, uint Global, (int X, int Y) Tile)> group, HashSet<int> preservedLadders)
        {
            var removed = group.Select(member => (member.Id, member.Global)).ToList();
            var respawned = new HashSet<int>(removed.Select(member => member.Id));
            var units = GameUnitManagerAPI.Instance.GetUnitArray();
            for (int index = 0; index < units.Length; index++)
            {
                GameUnit* unit = units.GetValuePointer(index);
                int id = index + 1;
                if (unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId == 0 ||
                    unit->r_ControllableForPlayerId == 0 || unit->r_ControllableForPlayerId == owner ||
                    unit->r_UnitChimp == eChimps.CHIMP_TYPE_LORD || unit->r_UnitChimp == eChimps.CHIMP_TYPE_PEASANT ||
                    preservedLadders.Contains(id) || respawned.Contains(id)) continue;
                removed.Add((id, unit->r_GlobalId));
            }
            foreach (var unit in removed) RemoveRegressionActor(unit.Id, unit.Global);
            return removed;
        }

        // args: crest=x,y ladders=wallX,wallY>footX,footY;... Own ladders on a hostile wall whose crest component the
        // Maceman tiles reach only by ladder. Slotless (mod) or native (vanilla): both must connect foot and crest.
        private static IEnumerable<Wait> MassLadders(Step step)
        {
            var args = PerfArgs(step);
            args.TryGetValue("crest", out string crestText);
            args.TryGetValue("ladders", out string ladderText);
            Runner.Require(crestText != null && ladderText != null, "PathfindingManualMass.Ladders needs crest=x,y and ladders=wx,wy>fx,fy;...");
            var crest = MassTile(crestText);
            var sites = ladderText.Split(';').Select(pair => pair.Split('>')).Select(parts => (Wall: MassTile(parts[0]), Foot: MassTile(parts[1]))).ToList();
            int crestRegion;
            lock (WorldActions.Engine())
            {
                Runner.Require(massTiles.Count > 0, "PathfindingManualMass.Fixture must run first");
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                crestRegion = RegressionRegion(crest);
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, crest.X, crest.Y) && crestRegion > 0 && crestRegion != massRegion,
                    $"ladder crest {crest} must be a hostile wall outside the Maceman component ({crestRegion}/{massRegion})");
                foreach (var site in sites)
                    Runner.Require(IsStressWall(GameTileManagerAPI.Instance, site.Wall.X, site.Wall.Y) && RegressionRegion(site.Wall) == crestRegion &&
                        IsFreeGround(site.Foot.X, site.Foot.Y) && RegressionRegion(site.Foot) == massRegion,
                        $"ladder site wall={site.Wall} foot={site.Foot} needs the crest component and a free foot in the Maceman component");
            }
            massLadders.Clear();
            foreach (var site in sites)
            {
                int id = SpawnRegressionActor(owner, site.Foot, eChimps.CHIMP_TYPE_LADDERMAN);
                yield return new Until("ladderman leaves native initialization", () => IsAlive(id));
                uint global = ReadRegressionActorIdentity(id);
                lock (WorldActions.Engine())
                {
                    int tribe = EnsureRegressionTribe(owner, id);
                    Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(tribe, GameTileManagerAPI.Instance.GetTileId(site.Wall.X, site.Wall.Y)),
                        $"native AttachLadderToWall rejected {site.Wall}");
                }
                massLadders.Add((id, global));
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks), checkedTick = start;
            bool installed = false;
            // SlotlessLadderState reads through reflection; sample every 10 ticks only.
            yield return new Until("every own ladder connects the Maceman component and the crest", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                Runner.Require(now < start + 3000, "the own ladders did not install within 3000 ticks: " +
                    string.Join(" | ", massLadders.Select(l => SlotlessLadderState.Describe(l.Id, l.Global))));
                if (now < checkedTick + 10) return installed;
                checkedTick = now;
                lock (WorldActions.Engine())
                    installed = massLadders.All(l => SlotlessLadderState.TryGet(l.Id, l.Global, out var ladder) && ladder.Installed &&
                        ladder.Connects(massRegion, crestRegion));
                return installed;
            });
            lock (WorldActions.Engine())
                foreach (var ladder in massLadders)
                    AcceptLog.Info($"PATHFINDING_MANUAL_MASS_LADDER mode={massMode} [{SlotlessLadderState.Describe(ladder.Id, ladder.Global)}] " +
                        $"nativeRecord={DescribeNativeLadderRecord(ladder.Id)} components={massRegion}/{crestRegion}");
        }

        // args: wall=x,y spawn=x,y crew=x,y|x,y|x,y|x,y. The own siege tower against a hostile wall, as
        // PathfindingTestMap.SiegeTower but bound to the Maceman component instead of the map fixture.
        private static IEnumerable<Wait> MassTower(Step step)
        {
            var wall = TestMapTile(step, "wall");
            var spawn = TestMapTile(step, "spawn");
            string crewArg = step.Args.FirstOrDefault(a => a.StartsWith("crew=", StringComparison.Ordinal));
            Runner.Require(crewArg != null, "PathfindingManualMass.Tower needs crew=x,y|x,y|x,y|x,y");
            var crewTiles = crewArg.Substring(5).Split('|').Select(MassTile).ToList();
            lock (WorldActions.Engine())
            {
                Runner.Require(massTiles.Count > 0 && groupTowerBuilding == 0, "the mass fixture is missing or a tower is already deployed");
                Runner.Require(IsStressWall(GameTileManagerAPI.Instance, wall.X, wall.Y), $"siege tower target {wall} is not a hostile wall tile");
                Runner.Require(GroupSquare(spawn, 1).All(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == massRegion),
                    $"no free 3x3 ground in the Maceman component for the siege tower at {spawn}");
                Runner.Require(crewTiles.Count == 4 && crewTiles.All(p => IsFreeGround(p.X, p.Y) && RegressionRegion(p) == massRegion),
                    "the four engineer tiles must be free ground in the Maceman component");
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
                Runner.Require(GameTribeManagerAPI.Instance.AttackWall(EnsureRegressionTribe(owner, towerUnit), GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y)),
                    "native AttackWall rejected the manned siege tower");
            start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the own siege tower deployed against the wall", () =>
            {
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 4000, "the siege tower did not deploy within 4000 ticks");
                lock (WorldActions.Engine()) return FindTestMapTower(wall);
            });
            int published = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("deployed tower geometry is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= published + 25);
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                int deck = RegressionRegion(groupTowerWall);
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_TOWER mode={massMode} building={groupTowerBuilding}/{groupTowerGlobal} unit={towerUnit}/{towerGlobal} " +
                    $"wall={wall} deck={groupTowerWall} components mass={massRegion} deck={deck}");
                Runner.Require(deck > 0 && deck == massRegion, $"the deployed tower deck is not joined to the Maceman component ({deck}/{massRegion})");
            }
        }

        // ---- Measurement -------------------------------------------------------------------------------

        private struct MassMember
        {
            internal bool Arrived;
            internal bool RallyCrossingLogged, RallyClimbed, IdleDisplacement, VisitedMarker;
            internal int Id;
            internal uint Global;
            internal (int X, int Y) Spawn, Requested, Marker;
            internal (int X, int Y)? NativeRallyRecovery;
        }

        // Surface classes of a tile: 0 crest (wall), 1 stairs, 2 siege tower deck, 3 other building, 4 ground.
        // TilePropertyFlag.Stairs includes IsWall, so classify stairs first.
        private static readonly string[] MassSurfaceNames = { "wall", "stairs", "tower", "building", "ground" };

        private static unsafe int MassSurface(int x, int y)
        {
            var tiles = GameTileManagerAPI.Instance;
            if (!tiles.IsTileInsideMapBounds(x, y)) return 4;
            int tile = tiles.GetTileId(x, y);
            TilePropertyFlag flags = tiles.GetTilePropertyFlag(tile);
            if ((flags & TilePropertyFlag.IsStairs) != 0) return 1;
            if ((flags & TilePropertyFlag.IsWall) != 0) return 0;
            int building = tiles.GetTileBuildingId(tile);
            if (building > 0)
            {
                if (!BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) || entry == null) return 3;
                if (entry->r_BuildingType == eStructs.STRUCT_SIEGE_TOWER) return 2;
                // The camp next to (385,363) owns 49 tiles, only five are actual building cells.
                if (entry->r_BuildingType != eStructs.STRUCT_CAMPGROUND ||
                    (flags & (TilePropertyFlag.IsBuilding | TilePropertyFlag.IsElevated | TilePropertyFlag.Unknown23)) != 0) return 3;
            }
            return 4;
        }

        // args: target=x,y|auto-stairs|tower|own-keep kind=stairs|tower|keep|ladder|inside
        // Optional parity=<name> pairs Vanilla and mod for the same all-Maceman selection.
        private static IEnumerable<Wait> MassMove(Step step)
        {
            var args = PerfArgs(step);
            args.TryGetValue("target", out string targetText);
            args.TryGetValue("kind", out string kind);
            Runner.Require(targetText != null && (kind == "stairs" || kind == "tower" || kind == "ladder" || kind == "inside" || kind == "keep"),
                "PathfindingManualMass.Move needs target=x,y|auto-stairs|tower|own-keep and kind=stairs|tower|keep|ladder|inside");
            bool assassins = args.ContainsKey("assassins");
            bool usesLadders = kind == "ladder" || kind == "inside";
            bool waitForAll = usesLadders && massMode == "mod";
            int rallyRegion = massRegion;
            bool expectFootOverflow = PerfInt(args, "footOverflow", 0) != 0;
            Runner.Require(!expectFootOverflow || kind == "ladder" && massMode == "mod",
                "Ladder-foot overflow is tested by a mod Move onto the crest.");
            args.TryGetValue("parity", out string parity);
            // knights=<n>: riders that cannot stand on a wall crest, so the member rule excludes them (mixed group,
            // as a player selecting more than the Macemen). With exclusions Pathfinding dispatches every member
            // itself (PrepareDefaultGroupDestinations); without them Vanilla 11B520 assigns the slots.
            int knights = PerfInt(args, "knights", 0);
            int count = PerfInt(args, "count", 750), hoverFrames = PerfInt(args, "hover", 60), clickTicks = PerfInt(args, "click", 120);
            int postTicks = PerfInt(args, "post", 600), observeTicks = PerfInt(args, "observe", 3000), sampleTicks = PerfInt(args, "sample", 500);
            string label = step.Id;
            (int X, int Y) target;
            int targetRegion, ladderCount = 0;
            List<(int X, int Y)> tiles, riderTiles;
            lock (WorldActions.Engine())
            {
                Runner.Require(massTiles.Count > 0, "PathfindingManualMass.Fixture must run first");
                Runner.Require(targetText != "tower" || groupTowerBuilding != 0, "the siege tower is not deployed");
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                target = targetText == "tower" ? groupTowerWall : targetText == "auto-stairs" ? FindMassStairsCrest() :
                    targetText == "own-keep" ? FindGroupKeepRoof(GamePlayerManagerAPI.Instance.GetPlayerKeepId(owner)) : MassTile(targetText);
                targetRegion = RegressionRegion(target);
                var tilesManager = GameTileManagerAPI.Instance;
                Runner.Require(targetRegion > 0 && (kind == "keep" ? MassSurface(target.X, target.Y) == 3 : kind == "inside" ?
                    IsFreeGround(target.X, target.Y) : IsStressWall(tilesManager, target.X, target.Y)),
                    $"target {target} does not match the requested {kind} surface");
                // Stairs and tower join crest and ground into one component; a ladder crest stays separate.
                Runner.Require(usesLadders ? targetRegion != massRegion : targetRegion == massRegion,
                    $"{kind} target {target} has component {targetRegion}, Maceman component {massRegion}");
                if (usesLadders)
                {
                    int hops = MassLadderHops(targetRegion);
                    int expectedHops = PerfInt(args, "hops", assassins ? -1 : kind == "inside" ? 2 : 1);
                    Runner.Require(hops == expectedHops, $"{kind} needs exactly {expectedHops} ladder transitions, fixture found {hops}");
                    if (expectFootOverflow && hops > 1)
                    {
                        rallyRegion = SlotlessLadderState.Read(out _).Where(l => l.Installed && l.CrestComponent == targetRegion)
                            .Select(l => (int)l.FootComponent).Distinct().Single();
                        Runner.Require(MassLadderHops(rallyRegion) == hops - 1, "missing intermediate approach");
                    }
                    ladderCount = massLadders.Count;
                }
                tiles = massTiles.Where(p => IsFreeGround(p.X, p.Y)).Take(count).ToList();
                var used = new HashSet<(int X, int Y)>(tiles);
                int x0 = massTiles.Min(p => p.X), y0 = massTiles.Min(p => p.Y), x1 = massTiles.Max(p => p.X), y1 = massTiles.Max(p => p.Y);
                riderTiles = new List<(int X, int Y)>();
                for (int y = y0 - 3; y <= y1 + 3 && riderTiles.Count < knights; y++)
                for (int x = x0 - 3; x <= x1 + 3 && riderTiles.Count < knights; x++)
                    if (!used.Contains((x, y)) && IsFreeGround(x, y) && RegressionRegion((x, y)) == massRegion) riderTiles.Add((x, y));
                Runner.Require(riderTiles.Count == knights, $"only {riderTiles.Count} of {knights} rider tiles near the Maceman group");
            }
            Runner.Require(tiles.Count == count, $"only {tiles.Count} of the requested {count} Maceman tiles are free");
            var actors = PerfSpawn(tiles, assassins ? eChimps.CHIMP_TYPE_ARAB_ASSASIN : eChimps.CHIMP_TYPE_MACEMAN);
            actors.AddRange(PerfSpawn(riderTiles, eChimps.CHIMP_TYPE_KNIGHT));
            tiles.AddRange(riderTiles);
            var members = new MassMember[actors.Count];
            int macemen = actors.Count - knights;
            int[] ladderPeak = new int[ladderCount];
            int[] ladderPortals = new int[ladderCount];
            MassMember[] assignedAtPost = null;
            int invalidAtDispatch = -1;
            MassMember[] footDestinations = null;
            HashSet<int> crestMembers = null;
            bool[] ladderAtPost = expectFootOverflow ? new bool[macemen] : null;
            // Separate the end state on the six-tile wall from tracking every intermediate
            // native unstack step. The latter is reported independently as a diagnostic.
            bool isolated = args.ContainsKey("wallCapacity");
            var wallCells = new HashSet<(int X, int Y)>();
            var entrances = new HashSet<(int X, int Y)>();
            if (expectFootOverflow)
            {
                lock (WorldActions.Engine())
                {
                    // Independent map measurement. Do not derive expected capacity from assigned markers.
                    var pending = new Stack<(int X, int Y)>();
                    var pathing = GamePathingManagerAPI.Instance;
                    pending.Push(target);
                    while (pending.Count != 0)
                    {
                        var cell = pending.Pop();
                        if (!wallCells.Add(cell)) continue;
                        foreach (var edge in MassStairEdges)
                        {
                            var next = (X: cell.X + edge.X, Y: cell.Y + edge.Y);
                            if (pathing.HasPathEdge(cell.X, cell.Y, edge.Outbound) &&
                                MassSurface(next.X, next.Y) <= 2 && RegressionRegion(next) == targetRegion &&
                                !wallCells.Contains(next)) pending.Push(next);
                        }
                    }
                    foreach (var ladder in SlotlessLadderState.Read(out _))
                        if (ladder.Installed && ladder.CrestComponent == targetRegion && ladder.FootComponent == rallyRegion)
                            entrances.Add(ladder.FootTile);
                    if (isolated && !assassins)
                        Runner.Require(entrances.Contains(MassTile(args["entry"])) && entrances.Count == PerfInt(args, "entries", 1),
                            $"{label}: unexpected ladder layout {string.Join(" ", entrances)}");
                    AcceptLog.Info($"MASS_WALL_CAPACITY case={label} cells={wallCells.Count} entries=[{string.Join(";", SlotlessLadderState.Read(out _).Where(l => l.CrestComponent == targetRegion))}]");
                    if (isolated) Runner.Require(wallCells.Count == PerfInt(args, "wallCapacity", -1),
                        $"{label}: map has {wallCells.Count} wall cells around {target}, check fixture");
                }
            }
            int reachedFoot = 0, expectedCrest = macemen, rallySettledAt = -1;
            (int MinX, int MinY, int MaxX, int MaxY) rallyArea = default;
            (int Ordered, int Routed, int RoutedInRegion, int Distinct, int RiderOrders, int[] RoutedSurfaces) orders = default;
            (int InRegion, int Dead, int[] Surfaces) final = default;
            var click = new PerfClick();
            var time = GameTimeManagerAPI.Instance;
            // This routing case crosses the hostile Lord's home area. Keep his melee out of the
            // measurement. Deaths from the actual route, including a fall, still fail the test.
            var testActors = new HashSet<int>(actors.Select(actor => actor.Id));
            var lords = new HashSet<int>(new[] { GamePlayerManagerAPI.Instance.GetLordUnitId(enemy),
                GamePlayerManagerAPI.Instance.GetLordUnitId(owner) }.Where(id => id > 0));
            bool loggedLordMelee = false;
            using var guardMelee = kind == "inside" ? UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
            {
                if (args.Phase != EventHookPhase.Pre ||
                    !(testActors.Contains(args.DamagedUnitId) && lords.Contains(args.AttackingUnitId) ||
                      testActors.Contains(args.AttackingUnitId) && lords.Contains(args.DamagedUnitId))) return;
                if (!loggedLordMelee)
                {
                    AcceptLog.Info($"PATHFINDING_MANUAL_MASS_LORD_MELEE case={label} actor={args.AttackingUnitId} defender={args.DamagedUnitId}");
                    loggedLordMelee = true;
                }
                args.SkipOriginalFunction = true;
            }) : null;
            SlotlessLadderState.Ladder loss = null;
            int affected = 0;
            if (args.ContainsKey("loseFirst"))
            {
                var approaches = SlotlessLadderState.Read(out _).Where(l => l.Installed && !l.Native &&
                    l.FootComponent == massRegion).OrderBy(l => l.Id).ToArray();
                Runner.Require(kind == "inside" && approaches.Length >= 2 &&
                    approaches[0].CrestComponent == approaches[1].CrestComponent,
                    "losing the first ladder requires a parallel slotless alternative");
                loss = approaches[0];
            }
            Action<int> onTick = _ =>
            {
                perfWindow?.Tick();
                if (loss != null && assignedAtPost != null && affected == 0)
                {
                    int assigned = 0;
                    foreach (var actor in assignedAtPost)
                    {
                        if (!SlotlessLadderState.TryGetApproach(actor.Id, actor.Global, out var route) ||
                            route.LadderGlobal != loss.GlobalId) continue;
                        if (route.Climbing) return;
                        assigned++;
                    }
                    if (assigned > 0)
                    {
                        affected = assigned;
                        DeleteWallActor(loss.Id, loss.GlobalId);
                        AcceptLog.Info($"MASS_LADDER_LOSS id={loss.Id}/{loss.GlobalId} affected={affected}");
                    }
                }
                if (ladderCount != 0) SampleMassLadderLoad(ladderPortals, ladderPeak);
                if (footDestinations != null) ObserveMassRallyRecovery(label, footDestinations, massRegion, targetRegion, rallyArea);
            };
            bool finished = false;
            try
            {
                var selection = actors.Select(actor => actor.Id).ToArray();
                if (args.ContainsKey("reverse")) Array.Reverse(selection);
                foreach (Wait wait in SelectRegressionActors(selection)) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                lock (WorldActions.Engine())
                {
                    for (int i = 0; i < actors.Count; i++)
                        members[i] = ReadMassMember(actors[i].Id, actors[i].Global, tiles[i]);
                    FindMassLadderPortals(ladderPortals);
                    SampleMassLadderLoad(ladderPortals, ladderPeak);
                }
                if (parity != null || usesLadders)
                {
                    click.CaptureOuterPost = () =>
                    {
                        assignedAtPost = new MassMember[macemen];
                        for (int i = 0; i < macemen; i++)
                        {
                            MassMember member = members[i];
                            assignedAtPost[i] = ReadMassMember(member.Id, member.Global, member.Spawn);
                            if (ladderAtPost != null)
                                ladderAtPost[i] = SlotlessLadderState.TryGetApproachGlobal(member.Id, member.Global, out _);
                        }
                        // The AI may build walls over a legal destination during the march.
                        // Test the placement against the topology at dispatch, before it changes.
                        if (waitForAll && !expectFootOverflow)
                            invalidAtDispatch = assignedAtPost.Count(member => !MassDestinationInRegion(member.Marker, targetRegion));
                        // The rally overlaps the start for this map. Capture from the first
                        // simulation tick, before the click timing window can hide an arrival.
                        if (expectFootOverflow)
                        {
                            footDestinations = assignedAtPost.Where(member => (MassDestinationInRegion(member.Marker, massRegion) ||
                                MassDestinationInRegion(member.Marker, rallyRegion)) &&
                                MassSurface(member.Marker.X, member.Marker.Y) == 4).ToArray();
                            const int rallyMargin = 3;
                            if (footDestinations.Length != 0)
                                rallyArea = (footDestinations.Min(member => member.Marker.X) - rallyMargin,
                                    footDestinations.Min(member => member.Marker.Y) - rallyMargin,
                                    footDestinations.Max(member => member.Marker.X) + rallyMargin,
                                    footDestinations.Max(member => member.Marker.Y) + rallyMargin);
                        }
                        SampleMassLadderLoad(ladderPortals, ladderPeak);
                    };
                }
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_SETUP case={label} mode={massMode} kind={kind} target={target} targetRegion={targetRegion} " +
                    $"massRegion={massRegion} members={actors.Count} knights={knights} tribe={tribe} ladders={massLadders.Count} tower={groupTowerBuilding}");
                BeginMassPerf();
                time.OnTick += onTick;
                foreach (Wait wait in PerfHoverAndClick(label, target, () => CursorMatchesTile(target), tribe, hoverFrames, clickTicks, click, formationHold: PerfInt(args, "formationHold", -1))) yield return wait;
                LogMassCost(label, click);
                if (args.ContainsKey("dispatchOnly"))
                {
                    Runner.Require(click.Delivered && assignedAtPost != null, "benchmark needs a real move");
                    AcceptLog.Info($"MASS_BENCH case={label} unique={assignedAtPost.Select(a => a.Marker).Distinct().Count()}");
                    finished = true;
                    yield break;
                }
                int clickTick = click.ClickTick;
                lock (WorldActions.Engine())
                {
                    orders = LogMassOrders(label, members, macemen, target, targetRegion);
                    if (expectFootOverflow)
                    {
                        Runner.Require(assignedAtPost != null, $"{label}: the destination assignment was not captured at dispatch");
                        var crest = assignedAtPost.Where(member => MassDestinationInRegion(member.Marker, targetRegion)).ToArray();
                        expectedCrest = Math.Min(macemen, wallCells.Count);
                        Runner.Require(crest.Length == expectedCrest && crest.All(m => wallCells.Contains(m.Marker)),
                            $"{label}: got {crest.Length} crest targets, expected {expectedCrest} on the measured deck");
                        if (isolated)
                        {
                            var entry = assassins ? target : MassTile(args["entry"]);
                            AcceptLog.Info($"MASS_WALL_ENTRANCE case={label} entry={entry} ground=[{string.Join(" ", footDestinations.Take(8).Select(m => $"{m.Marker}/{m.Requested}"))}]");
                            Runner.Require(footDestinations.Length == 0 || footDestinations.Any(m => assassins
                                ? wallCells.Any(cell => Chebyshev(m.Marker, cell) <= 2)
                                : entrances.Any(foot => Chebyshev(m.Marker, foot) <= 1)),
                                $"{label}: no ground destination at an installed entrance or climbing edge");
                        }
                        if (rallyRegion != massRegion)
                        {
                            int middle = footDestinations.Count(m => MassDestinationInRegion(m.Marker, rallyRegion));
                            AcceptLog.Info($"MASS_INTERMEDIATE case={label} middle={middle} start={footDestinations.Length-middle}");
                            Runner.Require(middle > 0 && footDestinations.Any(m => entrances.Any(foot => Chebyshev(m.Marker, foot) <= 1)),
                                "no rally beside final ladder");
                        }
                        crestMembers = new HashSet<int>(crest.Select(member => member.Id));
                        var queued = new HashSet<int>(assignedAtPost.Where((member, index) => ladderAtPost[index]).Select(member => member.Id));
                        AcceptLog.Info($"PATHFINDING_MANUAL_MASS_FOOT case={label} crest={expectedCrest} " +
                            $"ground={footDestinations.Length} queued={queued.Count}");
                        Runner.Require(expectedCrest > 0 && (isolated || footDestinations.Length > 0) &&
                            expectedCrest + footDestinations.Length == macemen &&
                            assignedAtPost.Select(member => member.Marker).Distinct().Count() == macemen &&
                            (assassins ? queued.Count == 0 : assignedAtPost.All(m => queued.Contains(m.Id) == !MassDestinationInRegion(m.Marker, massRegion))),
                            $"{label}: expected unique legal crest/ground markers and ladder approaches only for crest targets");
                    }
                }
                int nextSample = clickTick + sampleTicks;
                bool postClosed = false;
                yield return new Until("the observation window elapsed", () =>
                {
                    int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                    if (!postClosed && now >= clickTick + clickTicks + postTicks)
                    {
                        postClosed = true;
                        LogGroupPerfWindow(label, "post");
                        LogGroupPerfMethods(label, "post");
                        UnpatchMassMethods();
                    }
                    if (now >= nextSample)
                    {
                        nextSample += sampleTicks;
                        lock (WorldActions.Engine())
                        {
                            final = LogMassSample(label, "sample", now - clickTick, members, targetRegion);
                            if (expectFootOverflow) reachedFoot = CountMassRallyArrivals(footDestinations, massRegion);
                        }
                    }
                    if (now >= clickTick + observeTicks) return true;
                    if (!waitForAll || final.InRegion + final.Dead < expectedCrest) return false;
                    if (!expectFootOverflow) return true;
                    if (reachedFoot != footDestinations.Length) { rallySettledAt = -1; return false; }
                    if (rallySettledAt < 0) rallySettledAt = now;
                    return now - rallySettledAt >= sampleTicks;
                });
                if (!postClosed) { LogGroupPerfWindow(label, "post"); LogGroupPerfMethods(label, "post"); }
                else LogGroupPerfWindow(label, "settle");
                lock (WorldActions.Engine())
                {
                    final = LogMassSample(label, "final", Volatile.Read(ref FrameworkPlugin.Ticks) - clickTick, members, targetRegion);
                    if (expectFootOverflow)
                    {
                        if (isolated)
                        {
                            var upper = assignedAtPost.Where(member => crestMembers.Contains(member.Id)).ToArray();
                            var live = upper.Select(member => PathfindingShiftOrders.Tile(member.Id)).ToArray();
                            AcceptLog.Info($"MASS_WALL_FINAL case={label} inDeck={live.Count(wallCells.Contains)} unique={live.Distinct().Count()} exact={upper.Count(member => PathfindingShiftOrders.Tile(member.Id) == member.Marker)}");
                            if (assassins)
                            {
                                Runner.Require(upper.All(a => PathfindingShiftOrders.Tile(a.Id) == a.Marker),
                                    $"{label}: at least one attacker stopped off its assigned wall tile");
                                var ground = footDestinations.Select(a => PathfindingShiftOrders.Tile(a.Id)).ToArray();
                                AcceptLog.Info($"MASS_GROUND_FINAL case={label} count={ground.Length} unique={ground.Distinct().Count()} " +
                                    $"exact={footDestinations.Count(a => PathfindingShiftOrders.Tile(a.Id) == a.Marker)} " +
                                    $"visited={footDestinations.Count(a => a.VisitedMarker)} " +
                                    $"dry={ground.Count(a => MassSurface(a.X,a.Y) == 4 && RegressionRegion(a) == massRegion)}");
                                AcceptLog.Info($"MASS_GROUND_TRACE case={label} " + string.Join(" ", footDestinations.Select(a =>
                                {
                                    var order = ReadRegressionOrder(a.Id,a.Global);
                                    var liveMember = ReadMassMember(a.Id,a.Global,a.Spawn);
                                    return $"{a.Id}:{a.Marker}>{order.Position}/{liveMember.Requested}/{liveMember.Marker}/{order.AIOrder}";
                                })));
                                Runner.Require(ground.Distinct().Count() == ground.Length && footDestinations.All(a => a.VisitedMarker),
                                    $"{label}: duplicate final rally tile or a member never reached its own marker");
                            }
                            Runner.Require(live.All(wallCells.Contains), $"{label}: assigned upper member off the measured deck");
                        }
                        reachedFoot = CountMassRallyArrivals(footDestinations, massRegion);
                        var misses = footDestinations
                            .Select(member => (Member: member, Position: PathfindingShiftOrders.Tile(member.Id)))
                            .Where(entry => !ReachedMassRallySlot(entry.Member, entry.Position, RegressionRegion(entry.Member.Marker)))
                            .Select(entry =>
                            {
                                var live = ReadMassMember(entry.Member.Id, entry.Member.Global, entry.Member.Spawn);
                                return $"{live.Id} wanted={entry.Member.Marker} issued={entry.Member.Requested} at={entry.Position} region={RegressionRegion(entry.Position)} " +
                                    $"surface={MassSurface(entry.Position.X, entry.Position.Y)} current={live.Marker} target={live.Requested} recovery={entry.Member.NativeRallyRecovery} idleAtSlot={entry.Member.IdleDisplacement}";
                            });
                        AcceptLog.Info($"PATHFINDING_MANUAL_MASS_FOOT_FINAL case={label} arrived={reachedFoot}/{footDestinations.Length} " +
                            $"nativeRecovery={footDestinations.Count(member => member.NativeRallyRecovery.HasValue)} " +
                            $"witnessedIdleAtSlot={footDestinations.Count(member => member.IdleDisplacement)} " +
                            $"untracedDisplacements=[{string.Join(" | ", misses)}]");
                    }
                }
                finished = true;
            }
            finally
            {
                time.OnTick -= onTick;
                EndGroupPerf();
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_RESULT case={label} mode={massMode} kind={kind} finished={finished} delivered={click.Delivered} result={click.Result}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            }
            if (loss != null)
                Runner.Require(affected > 0 && RegressionLadderRemoved(loss.Id, loss.GlobalId),
                    "no active ladder was removed before the march");
            foreach (Wait wait in PerfRemove(actors)) yield return wait;
            if (ladderPeak.Length != 0)
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_LADDER_LOAD case={label} sampledPeak=[{string.Join(",", ladderPeak)}]");
            // Vanilla lets the mixed selection's leader determine admission and can redirect the whole group.
            if (massMode == "vanilla" && knights != 0) yield break;

            Runner.Require(click.Delivered, $"{label}: the group Move was not delivered (result={click.Result})");
            Runner.Require(final.Dead == 0, $"{label}: {final.Dead} members died or disappeared in the movement fixture");
            if (usesLadders)
            {
                int expected = waitForAll ? expectedCrest : Math.Min(macemen, ladderPeak.Length * SlotlessLadderState.ParticipantLimit);
                int crestArrivals = expectFootOverflow
                    ? members.Count(member => member.Arrived && crestMembers.Contains(member.Id))
                    : final.InRegion;
                Runner.Require((assassins || ladderPeak.Length != 0) && ladderPeak.All(load => load <= SlotlessLadderState.ParticipantLimit) &&
                    crestArrivals == expected && (kind == "inside" || final.Surfaces[0] > 0),
                    $"{label}: expected {expected} arrivals via the installed ladders, got {crestArrivals} " +
                    $"with {final.Surfaces[0]} on the crest and sampled loads [{string.Join(",", ladderPeak)}]");
                if (expectFootOverflow)
                {
                    if (isolated)
                        Runner.Require(final.InRegion == expectedCrest && final.Surfaces[0] + final.Surfaces[1] + final.Surfaces[2] == expectedCrest &&
                            final.Surfaces[4] == footDestinations.Length, $"{label}: wrong final wall/ground distribution");
                    int extraCrestArrivals = members.Count(member => member.Arrived && !crestMembers.Contains(member.Id));
                    int rallyClimbs = footDestinations.Count(member => member.RallyClimbed);
                    Runner.Require(reachedFoot == footDestinations.Length && extraCrestArrivals == 0 && rallyClimbs == 0,
                        $"{label}: {reachedFoot} of {footDestinations.Length} units reached their own ladder-foot rally area, " +
                        $"{extraCrestArrivals} entered the upper target component, {rallyClimbs} used a ladder despite a ground destination");
                }
                else if (waitForAll)
                {
                    Runner.Require(assignedAtPost != null, $"{label}: the destination assignment was not captured at dispatch");
                    Runner.Require(invalidAtDispatch == 0, $"{label}: {invalidAtDispatch} of {macemen} final markers were outside the clicked component at dispatch");
                    lock (WorldActions.Engine())
                    {
                        var changed = assignedAtPost.Where(member => !MassDestinationInRegion(member.Marker, targetRegion)).ToArray();
                        int failed = changed.Count(member => !members.Any(live => live.Id == member.Id && live.Global == member.Global && live.Arrived));
                        AcceptLog.Info($"MASS_REPLACEMENT case={label} invalidAtDispatch={invalidAtDispatch} invalidatedLater={changed.Length} failed={failed}");
                        Runner.Require(failed == 0, $"{label}: {failed} members lost their destination after a map change");
                    }
                }
                yield break;
            }

            if (parity != null) CompareMassSlots(label, parity, target, targetRegion, assignedAtPost, members);
            int transition = kind == "stairs" ? 1 : kind == "tower" ? 2 : 3;
            // Exact per-member Vanilla parity covers legal reused slots as well as distinct slots.
            Runner.Require(orders.RiderOrders == 0 && orders.Ordered == macemen && orders.Routed == macemen &&
                orders.RoutedInRegion == macemen && (parity != null || orders.Distinct == macemen),
                $"{label}: expected {macemen} reachable {(parity == null ? "distinct " : "")}assignments, got ordered={orders.Ordered} " +
                $"routed={orders.Routed} inComponent={orders.RoutedInRegion} distinct={orders.Distinct} riderOrders={orders.RiderOrders}");
            Runner.Require(orders.RoutedSurfaces[transition] > 0 && orders.RoutedSurfaces[4] > 0 && final.Surfaces[4] > knights &&
                (kind == "keep" ? final.Surfaces[3] > 0 : orders.RoutedSurfaces[0] > 0 && final.Surfaces[0] > 0),
                $"{label}: expected routes spread over crest, {MassSurfaceNames[transition]} and ground, " +
                $"got routed=[{MassJoin(orders.RoutedSurfaces)}] final=[{MassJoin(final.Surfaces)}]");
        }

        private static unsafe void ObserveMassRallyRecovery(string label, MassMember[] assignments, int region, int targetRegion,
            (int MinX, int MinY, int MaxX, int MaxY) area)
        {
            // Native idle unstack (LINEUP_MARKERS.md) sets AI state 0x65 and changes only the route target.
            // Vanilla may then unstack the same unit again. Follow that chain only from its own
            // marker or a witnessed recovery tile. The first recovery must be in the allotted
            // area. A chain of short native displacements may push the unit past its boundary.
            const int NativeIdleRecovery = 0x65;
            for (int i = 0; i < assignments.Length; i++)
            {
                ref MassMember member = ref assignments[i];
                if (!UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != member.Global)
                    continue;
                var position = ((int)unit->r_CurrentTilePositionX, (int)unit->r_CurrentTilePositionY);
                var target = ((int)unit->r_TargetTilePositionX2, (int)unit->r_TargetTilePositionY2);
                member.VisitedMarker |= position == member.Marker;
                bool firstSide = MassDestinationInRegion(member.Marker, region);
                int markerRegion = RegressionRegion(member.Marker);
                member.RallyClimbed |= firstSide && unit->r_InterestingTodo1 == (ushort)PathConnectionClass.LadderClimb;
                if (!member.RallyCrossingLogged && (member.RallyClimbed || MassDestinationInRegion(position, targetRegion)))
                {
                    member.RallyCrossingLogged = true;
                    AcceptLog.Info($"PATHFINDING_MANUAL_MASS_RALLY_CROSSING case={label} unit={member.Id}/{member.Global} " +
                        $"position={position} surface={MassSurface(position.Item1, position.Item2)} marker={member.Marker} " +
                        $"target={target} ai={unit->r_AIState} portal={unit->r_SelectedConnectionRecordId} transition={unit->r_InterestingTodo1}");
                }
                if (unit->r_AIState != NativeIdleRecovery ||
                    (unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY) != member.Marker) continue;
                // Record the actual visit before Vanilla disperses the group. A final radius
                // around the wall cannot prove or disprove an earlier visit to this unit's slot.
                if (Chebyshev(position, member.Marker) <= 2 && MassDestinationInRegion(position, markerRegion))
                    member.IdleDisplacement = true;
                bool nearProvenRally = Chebyshev(position, member.Marker) <= 2 ||
                    (member.NativeRallyRecovery is { } previous && Chebyshev(position, previous) <= 1);
                bool inside = target.Item1 >= area.MinX && target.Item1 <= area.MaxX &&
                    target.Item2 >= area.MinY && target.Item2 <= area.MaxY;
                bool continued = member.NativeRallyRecovery.HasValue && Chebyshev(position, target) <= 2;
                if (nearProvenRally && (inside || continued) && MassDestinationInRegion(position, markerRegion) &&
                    MassDestinationInRegion(target, markerRegion) && MassSurface(target.Item1, target.Item2) == 4)
                    member.NativeRallyRecovery = target;
            }
        }

        private static bool ReachedMassRallySlot(MassMember member, (int X, int Y) position, int region) =>
            (Chebyshev(position, member.Marker) <= 2 || member.NativeRallyRecovery is { } recovery &&
                Chebyshev(position, recovery) <= 1) &&
            MassDestinationInRegion(position, region) && MassSurface(position.X, position.Y) == 4;

        private static unsafe int CountMassRallyArrivals(MassMember[] assignments, int region)
        {
            int reached = 0;
            foreach (var member in assignments)
            {
                if (!UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) ||
                    !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != member.Global) continue;
                var position = ((int)unit->r_CurrentTilePositionX, (int)unit->r_CurrentTilePositionY);
                int markerRegion = RegressionRegion(member.Marker);
                bool arrived = ReachedMassRallySlot(member, position, markerRegion);
                // Require a stopped member on its own current ground target. A prior
                // visit during native idle recovery is recorded from the first tick.
                if (!MassDestinationInRegion(position, markerRegion) || MassSurface(position.Item1, position.Item2) != 4 ||
                    position != ((int)unit->r_TargetTilePositionX2, (int)unit->r_TargetTilePositionY2)) continue;
                arrived |= member.IdleDisplacement;
                if (arrived && !member.RallyCrossingLogged &&
                    (unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY) == member.Marker &&
                    unit->r_CurrentPathPlanIndex >= unit->r_PathPlanLength) reached++;
            }
            return reached;
        }

        private static IEnumerable<Wait> MassMelee(Step step)
        {
            var args = PerfArgs(step);
            int count = PerfInt(args, "count", 100);
            bool direct = PerfInt(args, "direct", 1) != 0;
            bool behind = args.TryGetValue("crest", out string crest);
            var center = behind ? MassTile(crest) : massTiles[massTiles.Count / 2];
            int region = RegressionRegion(center);
            if (behind) Runner.Require(region > 0 && region != massRegion, "target must be across the wall");
            var site = GroupSquare(center, 45).OrderBy(tile => Chebyshev(tile, center)).First(tile =>
                GroupSquare(tile, 3).All(c => IsFreeGround(c.X, c.Y) && RegressionRegion(c) == region));
            var spawn = behind ? massTiles.Take(count).ToArray() : GroupSquare(site, 65).Where(c => Chebyshev(c, site) >= 15 && IsFreeGround(c.X,c.Y) &&
                RegressionRegion(c) == massRegion).OrderBy(c => Chebyshev(c, site)).Take(count).ToArray();
            Runner.Require(spawn.Length == count, "not enough dry start positions");
            int victim = SpawnRegressionActor(enemy, site, eChimps.CHIMP_TYPE_SWORDSMAN);
            uint identity = ReadRegressionActorIdentity(victim);
            var actors = new List<(int Id, uint Global)>();
            var strikes = new HashSet<int>();
            try
            {
                foreach (var wait in HoldRegressionDefender(victim, site)) yield return wait;
                lock (WorldActions.Engine()) SetGroupDefenderHealth(victim, identity, 10000000);
                actors = PerfSpawn(spawn, behind ? eChimps.CHIMP_TYPE_ARAB_ASSASIN : eChimps.CHIMP_TYPE_MACEMAN);
                var ids = new HashSet<int>(actors.Select(a => a.Id));
                // Let the camera and the previous selection settle before starting SE's three-frame gesture.
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(site.X, site.Y));
                lock (WorldActions.Engine()) InputSteps.ClearMapHover();
                var ready = new RegressionTickWindow();
                yield return new Until("mass selection setup", () => ready.Ticks >= 12 && ready.Frames >= 4);
                var selection = actors.Select(a => a.Id).ToArray();
                if (args.ContainsKey("reverse")) Array.Reverse(selection);
                foreach (var wait in SelectRegressionActors(selection)) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                int hits = 0, accepted = 0, contacts = 0, unique = 0, min = 0, max = 0;
                using var damage = UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(e =>
                {
                    if (e.Phase != EventHookPhase.Post || e.DamagedUnitId != victim || !ids.Contains(e.AttackingUnitId)) return;
                    if (strikes.Add(e.AttackingUnitId)) Interlocked.Increment(ref hits);
                });
                long clicked = 0, delivered = 0;
                using var post = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(e =>
                {
                    if (e.Phase != EventHookPhase.Post || e.TribeId != tribe || e.AICommand != TribeAICommand.AttackUnit ||
                        e.TargetValue1 != victim || unchecked((uint)e.TargetValue2) != identity || accepted != 0) return;
                    delivered = System.Diagnostics.Stopwatch.GetTimestamp();
                    var loads = new Dictionary<(int X,int Y),int>();
                    foreach (var a in actors)
                    {
                        var order = ReadRegressionOrder(a.Id,a.Global);
                        var marker = ReadMassMember(a.Id,a.Global,default).Marker;
                        if (marker == default || Chebyshev(marker,site) > 40) continue;
                        if (order.AIOrder == (int)TribeAICommand.AttackUnit && order.ContextTarget == identity) contacts++;
                        loads.TryGetValue(marker, out int used);
                        loads[marker] = used + 1;
                        accepted++;
                    }
                    unique = loads.Count;
                    if (unique != 0) { min = loads.Values.Min(); max = loads.Values.Max(); }
                });
                GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(site.X, site.Y));
                lock (WorldActions.Engine()) InputSteps.HoverMapUnit(site.X,site.Y,victim);
                yield return new Until("target selected by cursor", () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == victim);
                clicked = System.Diagnostics.Stopwatch.GetTimestamp();
                foreach (var wait in InputSteps.ClickTile(site.X, site.Y, !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
                if (behind)
                {
                    yield return new Until("attack dispatched", () => delivered > clicked);
                    double ms = (delivered - clicked) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
                    AcceptLog.Info($"ASSASSIN_UNIT case={step.Id} clickMs={ms:F3} assigned={accepted} contacts={contacts} unique={unique}");
                    Runner.Require(accepted == count && contacts == count && unique > 1, "unit attack assignments missing");
                    if (args.ContainsKey("dispatchOnly")) yield break;
                }
                int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("melee contact", () => Volatile.Read(ref hits) >= (direct ? count : 1) ||
                    Volatile.Read(ref FrameworkPlugin.Ticks) - tick >= 3000);
                AcceptLog.Info($"MELEE case={step.Id} assigned={accepted} contacts={contacts} unique={unique} loads={min}-{max} attackers={hits}");
                Runner.Require(accepted == count && unique > 1 && (direct ? contacts == count && max-min <= 1 && hits == count :
                    contacts > 0 && contacts < count && unique == count && hits > 0), "unexpected melee distribution or hits");
            }
            finally
            {
                lock (WorldActions.Engine()) InputSteps.ClearMapHover();
                foreach (var a in actors) RemoveRegressionActor(a.Id,a.Global);
                RemoveRegressionActor(victim,identity);
            }
        }

        private static IEnumerable<Wait> MassAttackBuilding(Step step)
        {
            var args = PerfArgs(step);
            bool climb = args.ContainsKey("assassins");
            Runner.Require(args.TryGetValue("crest", out string crestText) && (climb ? massLadders.Count == 0 : massLadders.Count > 0) && massMode == "mod",
                "PathfindingManualMass.AttackBuilding needs the mod group and newly installed ladders to crest=x,y");
            var crest = MassTile(crestText);
            int count = PerfInt(args, "count", 750), hoverFrames = PerfInt(args, "hover", 60);
            int clickTicks = PerfInt(args, "click", 120), observeTicks = PerfInt(args, "observe", 6000);
            const short fixtureHealth = 20000;
            List<(int X, int Y)> start;
            int building, targetRegion;
            uint buildingGlobal;
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                targetRegion = RegressionRegion(crest);
                Runner.Require((climb ? targetRegion > 0 && targetRegion != massRegion : MassLadderHops(targetRegion) == 1), $"crest {crest} needs one newly installed ladder transition");
                if (massAttackBuilding == default)
                {
                    var tiles = GameTileManagerAPI.Instance;
                    massAttackBuilding = GroupSquare(crest, 38).OrderBy(tile => Chebyshev(tile, crest)).FirstOrDefault(site =>
                    {
                        if (!IsFreeGround(site.X, site.Y) || RegressionRegion(site) != targetRegion) return false;
                        int height = tiles.GetTileHeight(tiles.GetTileId(site.X, site.Y));
                        return GroupSquare(site, 3).All(tile => IsFreeGround(tile.X, tile.Y) &&
                            RegressionRegion(tile) == targetRegion && tiles.GetTileHeight(tiles.GetTileId(tile.X, tile.Y)) == height &&
                            tiles.GetTilePropertyFlag(tiles.GetTileId(tile.X, tile.Y)) == TilePropertyFlag.IsLand);
                    });
                    Runner.Require(massAttackBuilding != default, $"no clear Hovel site beyond the ladder to crest {crest} in {targetRegion}");
                    PlaceRegressionBuilding(massAttackBuilding, eMappers.MAPPER_HOVEL);
                }
            }
            yield return new Until("the Hovel has a published hostile building identity", () =>
            {
                lock (WorldActions.Engine()) return RegressionBuildingGlobal(massAttackBuilding) != 0;
            });
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                targetRegion = RegressionRegion(crest);
                building = BuildingIdAtRegressionTile(massAttackBuilding);
                buildingGlobal = RegressionBuildingGlobal(massAttackBuilding);
                Runner.Require(buildingGlobal != 0 && (climb ? targetRegion > 0 && targetRegion != massRegion : MassLadderHops(targetRegion) == 1) &&
                    GroupSquare(massAttackBuilding, 4).Any(tile => IsFreeGround(tile.X, tile.Y) &&
                        RegressionRegion(tile) == targetRegion),
                    $"the hostile Hovel at {massAttackBuilding} needs a free approach in the ladder destination component");
                var buildings = GameBuildingManagerAPI.Instance;
                buildings.SetMaxHealth(building, (ushort)fixtureHealth);
                buildings.SetCurrentHealth(building, fixtureHealth);
                Runner.Require(ReadRegressionBuildingHealth(building, buildingGlobal) == fixtureHealth, "could not reset the hostile Hovel's health");
                start = massTiles.Where(tile => IsFreeGround(tile.X, tile.Y) && RegressionRegion(tile) == massRegion).Take(count).ToList();
                Runner.Require(start.Count == count, $"found {start.Count} of {count} spawn tiles on the other side of the ladder");
            }

            var actors = PerfSpawn(start, climb ? eChimps.CHIMP_TYPE_ARAB_ASSASIN : eChimps.CHIMP_TYPE_MACEMAN);
            int assigned = 0, health = fixtureHealth, distinctPlaces = 0, imbalance = 0;
            var click = new PerfClick
            {
                CaptureOuterPost = () =>
                {
                    assigned = climb ? actors.Count(actor => ClimbBuildingTarget(actor.Id, building))
                        : actors.Count(actor =>
                        SlotlessLadderState.TryGetApproachGlobal(actor.Id, actor.Global, out _, includeNative: false));
                    var markers = actors.Select(actor => ReadMassMember(actor.Id, actor.Global, default).Marker).GroupBy(tile => tile).ToArray();
                    distinctPlaces = markers.Length;
                    imbalance = markers.Max(group => group.Count()) - markers.Min(group => group.Count());
                    AcceptLog.Info($"MASS_BUILDING_PLACES case={step.Id} unique={markers.Length} min={markers.Min(g => g.Count())} max={markers.Max(g => g.Count())}");
                }
            };
            var time = GameTimeManagerAPI.Instance;
            Action<int> onTick = _ => perfWindow?.Tick();
            try
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                BeginMassPerf(BuildingAttackPerfMethods);
                time.OnTick += onTick;
                foreach (Wait wait in PerfHoverAndClick(step.Id, massAttackBuilding,
                    () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building, RegressionTribe(actors[0].Id),
                    hoverFrames, clickTicks, click, building: building, buildingGlobal: buildingGlobal)) yield return wait;
                UnpatchMassMethods();
                if (args.ContainsKey("dispatchOnly"))
                {
                    Runner.Require(click.Delivered && assigned == count, "benchmark needs a complete building attack");
                    yield break;
                }
                yield return new Until("the selected group damaged the Hovel after crossing the ladder or the observation window ended", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        health = ReadRegressionBuildingHealth(building, buildingGlobal);
                        return health < fixtureHealth || Volatile.Read(ref FrameworkPlugin.Ticks) >= click.ClickTick + observeTicks;
                    }
                });
            }
            finally
            {
                time.OnTick -= onTick;
                EndGroupPerf();
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_BUILDING_ATTACK case={step.Id} building={building}/{buildingGlobal} " +
                    $"target={massAttackBuilding} region={targetRegion} members={actors.Count} delivered={click.Delivered} result={click.Result} " +
                    $"assignedAtPost={assigned} health={fixtureHealth}->{health}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
            }
            foreach (Wait wait in PerfRemove(actors)) yield return wait;
            if (args.ContainsKey("spread"))
                Runner.Require(distinctPlaces > 1 && distinctPlaces >= PerfInt(args, "minimum", 1), "building rally positions missing");
            if (args.ContainsKey("direct"))
                Runner.Require(distinctPlaces > 1 && imbalance <= 1, "building contacts are unbalanced");
            Runner.Require(click.Delivered && health > 0 && health < fixtureHealth && assigned >= PerfInt(args, "assigned", 1),
                $"expected a delivered ladder attack, assigned={assigned}/{actors.Count}, Hovel health={fixtureHealth}->{health}");
        }

        private static readonly string[] BuildingAttackPerfMethods =
        {
            "TryResolveManualBuildingAttackApproach", "ProbeNativePathWithLadderSegments", "TryResolveSlotlessBuildingAttack",
            "IsNativeBuildingRegionPairPossible", "TryFindFastRequiredRouteCore", "ObserveBuildingCandidateConsumer",
            "ObserveBuildingApproachBuilder"
        };

        private static int MassLadderHops(int targetRegion)
        {
            var ladders = new List<SlotlessLadderState.Ladder>(massLadders.Count);
            foreach (var identity in massLadders)
            {
                Runner.Require(SlotlessLadderState.TryGet(identity.Id, identity.Global, out var ladder) && ladder.Installed &&
                    GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(owner, ladder.Owner),
                    $"ladder {identity.Id}/{identity.Global} is missing, disabled or hostile");
                ladders.Add(ladder);
            }
            var visited = new HashSet<int> { massRegion };
            var remaining = new Queue<(int Region, int Hops)>();
            remaining.Enqueue((massRegion, 0));
            while (remaining.Count != 0)
            {
                var step = remaining.Dequeue();
                if (step.Region == targetRegion) return step.Hops;
                foreach (var ladder in ladders)
                {
                    int next = ladder.FootComponent == step.Region ? ladder.CrestComponent :
                        ladder.CrestComponent == step.Region ? ladder.FootComponent : 0;
                    if (next > 0 && visited.Add(next)) remaining.Enqueue((next, step.Hops + 1));
                }
            }
            return -1;
        }

        private static void CompareMassSlots(string label, string parity, (int X, int Y) target, int targetRegion,
            MassMember[] assigned, MassMember[] before)
        {
            Runner.Require(assigned != null && assigned.Length == before.Length, $"{label}: parity needs a complete all-Maceman dispatch snapshot");
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_SLOT_MAP case={label} mode={massMode} target={target} " +
                string.Join(" ", assigned.Select((member, index) => $"{index}:{member.Spawn.X},{member.Spawn.Y}>{member.Marker.X},{member.Marker.Y}")));
            string key = parity + ":" + massMode;
            massSlotSamples[key] = (target, assigned);
            if (!massSlotSamples.TryGetValue(parity + ":mod", out var mod) ||
                !massSlotSamples.TryGetValue(parity + ":vanilla", out var vanilla)) return;
            Runner.Require(mod.Target == vanilla.Target && mod.Members.Length == vanilla.Members.Length &&
                mod.Members.Select(member => member.Spawn).SequenceEqual(vanilla.Members.Select(member => member.Spawn)),
                $"{parity}: Vanilla and Pathfinding fixtures have different targets or ordered spawn positions");
            var mismatches = new List<string>();
            int compared = 0;
            lock (WorldActions.Engine())
            {
                for (int i = 0; i < vanilla.Members.Length; i++)
                {
                    var expected = vanilla.Members[i];
                    if (!MassDestinationInRegion(expected.Marker, targetRegion)) continue;
                    compared++;
                    var actual = mod.Members[i];
                    if (actual.Marker != expected.Marker) mismatches.Add($"#{i} {expected.Spawn}: {actual.Marker} vs {expected.Marker}");
                }
            }
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_SLOT_PARITY case={parity} compared={compared} mismatches={mismatches.Count}");
            Runner.Require(compared == vanilla.Members.Length && mismatches.Count == 0,
                $"{parity}: compared {compared}/{vanilla.Members.Length} legal Vanilla destinations, {mismatches.Count} mismatches [{string.Join("; ", mismatches.Take(8))}]");
        }

        private static bool MassDestinationInRegion((int X, int Y) tile, int region) =>
            GameTileManagerAPI.Instance.IsTileInsideMapBounds(tile.X, tile.Y) && RegressionRegion(tile) == region;

        private static void FindMassLadderPortals(int[] portals)
        {
            if (portals.Length == 0) return;
            var records = GamePathingManagerAPI.Instance.GetPathConnectionRecords();
            for (int portal = 1; portal < records.Length; portal++)
            {
                ref readonly var record = ref records[portal];
                if (record.r_IsActive == 0 || record.r_ConnectionClass != PathConnectionClass.LadderClimb) continue;
                for (int i = 0; i < portals.Length; i++)
                    if ((record.r_UnitId, record.r_SubjectGlobalId) == massLadders[i]) portals[i] = portal;
            }
        }

        private static void SampleMassLadderLoad(int[] portal, int[] peak)
        {
            for (int i = 0; i < peak.Length; i++)
            {
                var identity = massLadders[i];
                peak[i] = Math.Max(peak[i], SlotlessLadderState.CountReservations(identity.Id, identity.Global, portal[i]));
            }
        }

        private static unsafe MassMember ReadMassMember(int id, uint global, (int X, int Y) spawn)
        {
            var member = new MassMember { Id = id, Global = global, Spawn = spawn };
            if (UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global)
            {
                member.Requested = (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2);
                member.Marker = (unit->r_AttackMoveToTargetTileX, unit->r_AttackMoveToTargetTileY);
            }
            return member;
        }

        // Orders right after the click window: requested target (+0xE8, written by 196280 even when routing fails),
        // destination marker, route present, and the surface and component of each requested target.
        private static unsafe (int Ordered, int Routed, int RoutedInRegion, int Distinct, int RiderOrders, int[] RoutedSurfaces)
            LogMassOrders(string label, MassMember[] members, int macemen, (int X, int Y) target, int targetRegion)
        {
            int ordered = 0, routed = 0, atClicked = 0, inTargetRegion = 0, routedInRegion = 0, riderOrders = 0, dead = 0;
            var surfaces = new int[MassSurfaceNames.Length];
            var routedSurfaces = new int[MassSurfaceNames.Length];
            var distinct = new HashSet<(int X, int Y)>();
            for (int i = 0; i < members.Length; i++)
            {
                MassMember member = members[i];
                if (!UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) ||
                    unit->r_GlobalId != member.Global) { dead++; continue; }
                var requested = ((int)unit->r_TargetTilePositionX2, (int)unit->r_TargetTilePositionY2);
                var marker = ((int)unit->r_AttackMoveToTargetTileX, (int)unit->r_AttackMoveToTargetTileY);
                if (requested == member.Requested && marker == member.Marker) continue;
                ordered++;
                if (i >= macemen) riderOrders++;
                distinct.Add(requested);
                if (requested == target) atClicked++;
                bool inRegion = RegressionRegion(requested) == targetRegion;
                if (inRegion) inTargetRegion++;
                int surface = MassSurface(requested.Item1, requested.Item2);
                surfaces[surface]++;
                if (unit->r_PathPlanLength > 0)
                {
                    routed++;
                    routedSurfaces[surface]++;
                    if (inRegion) routedInRegion++;
                }
            }
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_ORDERS case={label} mode={massMode} members={members.Length} ordered={ordered} routed={routed} " +
                $"unchanged={members.Length - ordered - dead} dead={dead} distinctTargets={distinct.Count} atClicked={atClicked} inTargetRegion={inTargetRegion} " +
                $"routedInTargetRegion={routedInRegion} riderOrders={riderOrders} " +
                $"requested=[{MassJoin(surfaces)}] routedRequested=[{MassJoin(routedSurfaces)}]");
            return (ordered, routed, routedInRegion, distinct.Count, riderOrders, routedSurfaces);
        }

        private static unsafe (int InRegion, int Dead, int[] Surfaces) LogMassSample(
            string label, string phase, int tick, MassMember[] members, int targetRegion)
        {
            int moved = 0, routed = 0, inTargetRegion = 0, everArrived = 0, dead = 0;
            bool finalSample = phase == "final";
            var missing = finalSample ? new List<string>() : null;
            var surfaces = new int[MassSurfaceNames.Length];
            for (int i = 0; i < members.Length; i++)
            {
                ref MassMember member = ref members[i];
                if (!UnitAccess.TryGetById(member.Id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) ||
                    unit->r_GlobalId != member.Global) { dead++; continue; }
                int x = unit->r_CurrentTilePositionX, y = unit->r_CurrentTilePositionY;
                if ((x, y) != member.Spawn) moved++;
                if (unit->r_PathPlanLength > 0 && unit->r_CurrentPathPlanIndex < unit->r_PathPlanLength) routed++;
                if (RegressionRegion((x, y)) == targetRegion)
                {
                    inTargetRegion++;
                    member.Arrived = true;
                }
                if (member.Arrived) everArrived++;
                else if (missing?.Count < 16)
                {
                    var mark = ((int)unit->r_AttackMoveToTargetTileX, (int)unit->r_AttackMoveToTargetTileY);
                    string leg = SlotlessLadderState.TryGetApproach(member.Id, member.Global, out var a)
                        ? $"{a.LadderId}/{a.Entry}->{a.Target}" : "none";
                    missing.Add(DescribeRegressionActor(member.Id) + $" marker={mark} region={RegressionRegion(mark)} surface={MassSurface(mark.Item1, mark.Item2)} leg={leg}");
                }
                surfaces[MassSurface(x, y)]++;
            }
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_{phase.ToUpperInvariant()} case={label} mode={massMode} tick={tick} moved={moved} walking={routed} " +
                 $"inTargetRegion={inTargetRegion} everArrived={everArrived} dead={dead} position=[{MassJoin(surfaces)}]");
            if (missing?.Count > 0) AcceptLog.Info($"PATHFINDING_MANUAL_MASS_MISSING case={label}: {string.Join(" | ", missing)}");
            return (everArrived, dead, surfaces);
        }

        private static string MassJoin(int[] counts) =>
            string.Join(" ", counts.Select((value, index) => $"{MassSurfaceNames[index]}={value}"));

        // Per-member hot spots of the click (all wrapped callers summed).
        private static void LogMassCost(string label, PerfClick click)
        {
            var stats = click.Click;
            if (stats == null) return;
            string Part(string method) =>
                $"{method}Calls={PerfAll(stats, method).Calls} {method}Ms={PerfF(PerfSum(stats, method), "F3")} {method}MaxMs={PerfF(PerfMaxAll(stats, method), "F3")}";
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_COST case={label} mode={massMode} " +
                $"clickToPostMs={PerfF(click.PostStamp == 0 ? -1 : PerfMs(click.PostStamp - click.ClickStamp), "F3")} " +
                $"preToPostMs={PerfF(click.PreStamp == 0 || click.PostStamp == 0 ? -1 : PerfMs(click.PostStamp - click.PreStamp), "F3")} " +
                $"clickTickMaxMs={PerfF(click.ClickWindow.TickMax, "F3")} clickFrameMaxMs={PerfF(click.ClickWindow.FrameMax, "F3")} " +
                $"{Part("BeginManualGroupAdmission")} {Part("EvaluateMoveMembersByRule")} {Part("ProbeMoveMemberNative")} " +
                $"{Part("ProbeNativePathWithLadderSegments")} {Part("ClassifyMemberRoute")} {Part("ClassifyManualRoute")} {Part("AdvanceFastField")} " +
                $"{Part("TrySelectLadder")} {Part("PrepareDefaultGroupDestinations")} {Part("CaptureGroundSlots")} {Part("TryAcceptMemberSlot")} " +
                $"{Part("ApplyDefaultGroupDestination")} {Part("TryApplySlotlessGroupDestination")} {Part("TryApplyRouteGraphReplan")}");
        }

        // PerfMethods plus MassExtraMethods. Without a live Pathfinding command runtime (should not happen with
        // EnableMod=false, but the Vanilla control must not depend on it) only frames and ticks are measured.
        private static void BeginMassPerf(string[] extraMethods = null)
        {
            try { BeginGroupPerf(); }
            catch (StepFailure failure) when (massMode == "vanilla" && perfPatches == null && perfWindow == null)
            {
                lock (perfGate) { perfStats.Clear(); perfActive = true; }
                perfWindow = new PerfWindow();
                Application.onBeforeRender += PerfFrameHook;
                AcceptLog.Info($"PATHFINDING_MANUAL_MASS_PERF methods=unavailable reason={failure.Message}");
                return;
            }
            var prefix = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPrefix));
            var plain = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfix));
            var flag = AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PerfPostfixBool));
            extraMethods ??= MassExtraMethods;
            List<MethodInfo> extras = PerfResolveMethods(extraMethods);
            lock (WorldActions.Engine())
                foreach (MethodInfo method in extras)
                {
                    MethodInfo postfix = method.ReturnType == typeof(bool) ? flag : plain;
                    FrameworkPlugin.Harmony.Patch(method, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));
                    perfPatches.Add((method, prefix, postfix));
                }
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_PERF extra={extras.Count} missing=[{string.Join(",", extraMethods.Where(n => extras.All(m => m.Name != n)))}]");
        }

        // Ends the per-call wrappers (each call allocates its key) but keeps the frame and tick window.
        private static void UnpatchMassMethods()
        {
            var patches = perfPatches;
            perfPatches = null;
            lock (perfGate) { perfActive = false; perfStats.Clear(); }
            if (patches == null) return;
            lock (WorldActions.Engine())
                foreach (var patch in patches)
                {
                    FrameworkPlugin.Harmony.Unpatch(patch.Target, patch.Prefix);
                    FrameworkPlugin.Harmony.Unpatch(patch.Target, patch.Postfix);
                }
        }

        private static readonly (int X, int Y, PackedPathDirection Outbound, PackedPathDirection Inbound)[] MassStairEdges =
        {
            (0, -1, PackedPathDirection.North, PackedPathDirection.South),
            (1, -1, PackedPathDirection.NorthEast, PackedPathDirection.SouthWest),
            (1, 0, PackedPathDirection.East, PackedPathDirection.West),
            (1, 1, PackedPathDirection.SouthEast, PackedPathDirection.NorthWest),
            (0, 1, PackedPathDirection.South, PackedPathDirection.North),
            (-1, 1, PackedPathDirection.SouthWest, PackedPathDirection.NorthEast),
            (-1, 0, PackedPathDirection.West, PackedPathDirection.East),
            (-1, -1, PackedPathDirection.NorthWest, PackedPathDirection.SouthEast)
        };

        // The enclosure crest from run 043 was disconnected after tower removal. Take the nearest crest in the
        // fixture scan that has native walk edges through stairs to free ground and back (ties by y, then x).
        private static (int X, int Y) FindMassStairsCrest()
        {
            var tiles = GameTileManagerAPI.Instance;
            int cx = (massTiles.Min(p => p.X) + massTiles.Max(p => p.X)) / 2, cy = (massTiles.Min(p => p.Y) + massTiles.Max(p => p.Y)) / 2;
            (int X, int Y) best = default, foot = default;
            int bestDistance = int.MaxValue;
            for (int y = testMapScanBox.Y0; y <= testMapScanBox.Y1; y++)
            for (int x = testMapScanBox.X0; x <= testMapScanBox.X1; x++)
            {
                int distance = Math.Max(Math.Abs(x - cx), Math.Abs(y - cy));
                if (distance >= bestDistance || !IsStressWall(tiles, x, y) || RegressionRegion((x, y)) != massRegion ||
                    !TryFindMassStairFoot(tiles, (x, y), out var candidateFoot)) continue;
                best = (x, y);
                foot = candidateFoot;
                bestDistance = distance;
            }
            Runner.Require(bestDistance != int.MaxValue, $"no hostile wall crest has a usable stair transition in the Maceman component {massRegion}");
            AcceptLog.Info($"PATHFINDING_MANUAL_MASS_STAIRS crest={best} foot={foot} distance={bestDistance} groupCentre=({cx},{cy}) component={massRegion}");
            return best;
        }

        private static bool TryFindMassStairFoot(GameTileManagerAPI tiles, (int X, int Y) crest, out (int X, int Y) foot)
        {
            var pathing = GamePathingManagerAPI.Instance;
            var stairs = new Queue<(int X, int Y)>();
            var seen = new HashSet<(int X, int Y)> { crest };
            stairs.Enqueue(crest);
            while (stairs.Count != 0)
            {
                var from = stairs.Dequeue();
                foreach (var edge in MassStairEdges)
                {
                    var to = (X: from.X + edge.X, Y: from.Y + edge.Y);
                    if (!pathing.HasPathEdge(from.X, from.Y, edge.Outbound) || !tiles.IsTileInsideMapBounds(to.X, to.Y) ||
                        !pathing.HasPathEdge(to.X, to.Y, edge.Inbound) || RegressionRegion(to) != massRegion) continue;
                    if ((tiles.GetTilePropertyFlag(tiles.GetTileId(to.X, to.Y)) & TilePropertyFlag.IsStairs) != 0)
                    {
                        if (seen.Add(to)) stairs.Enqueue(to);
                    }
                    else if (from != crest && IsFreeGround(to.X, to.Y))
                    {
                        foot = to;
                        return true;
                    }
                }
            }
            foot = default;
            return false;
        }

        private static (int X, int Y) MassTile(string text)
        {
            int[] v = text.Split(',').Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
            Runner.Require(v.Length == 2, $"'{text}' is not a tile x,y");
            return (v[0], v[1]);
        }
    }
}
