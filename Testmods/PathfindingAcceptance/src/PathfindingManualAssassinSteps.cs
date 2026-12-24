using APIShared;
using APIShared.Units;
using R3;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    // User report 13.12.2026 on test_pathfinding.map (improved manual commands and Assassin pathfinding on):
    // A) a mixed group (Assassins, Macemen, Swordsman) east of the double wall attacks a unit on the AI's Keep:
    //    the Assassins must take the order and attack (ANG-02/GRP-01), the others keep their order.
    // B) the two Assassins of that group attack the same unit: their route must follow the travel time including
    //    climbing (ASS-01) like a Move to the same Keep roof, without needless climbs up and down.
    // The map's own units belong to the absent map player 3 and are removed by PathfindingTestMap.Fixture; the steps
    // spawn the local player's units on the same tiles (survey grp-accept-run/020: tribe 493).
    internal static partial class PathfindingHoverSteps
    {
        private const int AssassinAscentState = 126, AssassinDescentState = 128;
        private static readonly Dictionary<string, List<ManualAssassinTrace>> manualAssassinRuns =
            new Dictionary<string, List<ManualAssassinTrace>>(StringComparer.Ordinal);

        internal const string ManualAssassinParkStep = "PathfindingManualAssassin.ParkLord";
        private static UnitRelocationPolicyRegistration parkedLordPolicy;
        private static int parkedLordId;
        private static uint parkedLordGlobal;
        private static string parkedLordPolicyError;

        internal static void ConfigureManualAssassinStartup() => CrusaderLibrary.Instance.LibraryLoaded += RegisterParkedLordPolicy;

        private static void RegisterParkedLordPolicy(CrusaderLibraryLoadContext context)
        {
            UnitRelocationService.TryRegisterPolicy(FrameworkPlugin.Guid, "manual-assassin-parked-lord", eChimps.CHIMP_TYPE_LORD,
                request => request.Origin == UnitRelocationOrigin.Native && request.UnitId == parkedLordId &&
                    request.GlobalId == parkedLordGlobal, out parkedLordPolicy, out parkedLordPolicyError);
        }

        internal static void ReleaseManualAssassinLord() => parkedLordPolicy?.SetEnabled(false);

        private sealed class ManualAssassinTrace
        {
            internal GroupActor Actor;
            internal int Ascents, Descents, ArrivalTick = -1, LastState = -1;
            internal readonly List<string> Climbs = new List<string>();
        }

        private static void RegisterManualAssassinSteps()
        {
            Runner.Register("PathfindingManualAssassin.KeepOrder", ManualAssassinKeepOrder);
            Runner.Register("PathfindingManualAssassin.Compare", ManualAssassinCompare);
            Runner.Register(ManualAssassinParkStep, ManualAssassinParkLord);
        }

        // units=x,y:TYPE+x,y:TYPE|x,y:TYPE ('|' separates members that must take the order from excluded ones)
        private static List<((int X, int Y) Tile, eChimps Type, bool Capable)> ParseManualAssassinUnits(string text)
        {
            var result = new List<((int X, int Y), eChimps, bool)>();
            string[] halves = text.Split('|');
            Runner.Require(halves.Length <= 2, $"units {text} has more than one '|' separator");
            for (int half = 0; half < halves.Length; half++)
            foreach (string part in halves[half].Split(new[] { '+' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] pieces = part.Split(':');
                string[] xy = pieces[0].Split(',');
                eChimps type = default;
                bool parsed = pieces.Length == 2 && xy.Length == 2 && Enum.TryParse("CHIMP_TYPE_" + pieces[1], false, out type);
                Runner.Require(parsed && Enum.IsDefined(typeof(eChimps), type), $"unit spec {part} is not x,y:TYPE");
                result.Add(((int.Parse(xy[0], CultureInfo.InvariantCulture), int.Parse(xy[1], CultureInfo.InvariantCulture)), type, half == 0));
            }
            Runner.Require(result.Any(unit => unit.Item3), $"units {text} has no member that must take the order");
            return result;
        }

        private static string ManualAssassinOption(Step step, string key, string fallback = null)
        {
            string value = step.Args.Where(arg => arg.StartsWith(key + "=", StringComparison.Ordinal))
                .Select(arg => arg.Substring(key.Length + 1)).FirstOrDefault();
            return value ?? fallback ?? throw new StepFailure($"{step.Do} needs {key}=");
        }

        // The AI's Keep roof: a free elevated Keep tile with a path component, nearest to the footprint centre.
        private static unsafe (int Keep, uint Global, (int X, int Y) Target) FindManualAssassinKeepTarget()
        {
            int keep = GamePlayerManagerAPI.Instance.GetPlayerKeepId(enemy);
            Runner.Require(BuildingAccess.TryGetById(keep, out GameBuilding* entry, out _) && entry != null &&
                entry->r_PlayerIdOwner == enemy && entry->r_GlobalId != 0 && entry->r_AliveState == AliveState.IsAlive,
                $"the AI Keep {keep} is not a live building of player {enemy}");
            var tiles = GameTileManagerAPI.Instance;
            int x0 = entry->r_TilePositionXBegin, y0 = entry->r_TilePositionYBegin, size = (int)entry->r_OccupyTileGridSize;
            var center = (X: x0 + size / 2, Y: y0 + size / 2);
            var roof = GroupSquare(center, size).Where(p =>
            {
                int tile = tiles.GetTileId(p.X, p.Y);
                return tiles.GetTileBuildingId(tile) == keep && RegressionRegion(p) > 0 && UnitIdAtRegressionTile(p) == 0 &&
                    (tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsElevated) != 0;
            }).OrderBy(p => Math.Max(Math.Abs(p.X - center.X), Math.Abs(p.Y - center.Y)))
                .ThenBy(p => Math.Abs(p.X - center.X) + Math.Abs(p.Y - center.Y)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
            Runner.Require(roof.Count > 0, $"the AI Keep {keep} exposes no free elevated tile with a path component");
            var target = roof[0];
            AcceptLog.Info($"PATHFINDING_MANUAL_ASSASSIN_KEEP keep={keep}/{entry->r_GlobalId} type={entry->r_BuildingType} " +
                $"footprint=({x0},{y0})+{size} roofTiles={roof.Count} target={target}/{RegressionRegion(target)}");
            return (keep, entry->r_GlobalId, target);
        }

        // Free ground next to the AI's Keepdoor in the Keep's component, where the defender starts its walk onto the roof.
        private static (int X, int Y) FindManualAssassinStaging((int X, int Y) roof)
        {
            var door = GamePlayerManagerAPI.Instance.GetPlayerKeepDoorPosition(enemy);
            int region = RegressionRegion(roof);
            var staging = GroupSquare((door.X, door.Y), 5).Where(p => IsFreeGround(p.X, p.Y) && RegressionRegion(p) == region)
                .OrderBy(p => Math.Max(Math.Abs(p.X - door.X), Math.Abs(p.Y - door.Y))).ThenBy(p => p.Y).ThenBy(p => p.X).FirstOrDefault();
            Runner.Require(staging != default, $"no free ground of the Keep component {region} next to the Keepdoor {door}");
            return staging;
        }

        // Native roof arrival: on the tile, on the Keep building, with the roof's standing addition.
        private static unsafe bool IsManualAssassinOnRoof(int id, uint global, int keep, (int X, int Y) tile)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != global)
                    throw new StepFailure($"the defender {id}/{global} died or changed identity: {DescribeRegressionActor(id)}");
                var tiles = GameTileManagerAPI.Instance;
                return (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) == tile && unit->N0000006A > 0 &&
                    unit->r_PathPlanStateBitFlags == 0 &&
                    tiles.GetTileBuildingId(tiles.GetTileId(tile.X, tile.Y)) == keep;
            }
        }

        // The AI can recall its Lord even in Hold stance. Isolate him north of the Keep inside a closed wall
        // so his orders and melee cannot interfere with the test route or its target.
        private static IEnumerable<Wait> ManualAssassinParkLord(Step step)
        {
            int lord = GamePlayerManagerAPI.Instance.GetLordUnitId(enemy);
            uint global;
            (int X, int Y) safe, roof;
            const int ringRadius = 2;
            Runner.Require(parkedLordPolicy != null && UnitRelocationService.IsAvailable,
                $"the shared Lord parking policy is unavailable: {parkedLordPolicyError}");
            lock (WorldActions.Engine())
            {
                Runner.Require(IsTestMapFixture, "PathfindingTestMap.Fixture must run first");
                global = ReadRegressionActorIdentity(lord);
                int keep;
                (keep, _, roof) = FindManualAssassinKeepTarget();
                int keepRegion = RegressionRegion(roof);
                var tiles = GameTileManagerAPI.Instance;
                var anchor = (X: roof.X + 4, Y: roof.Y - 16);
                safe = GroupSquare(roof, 22).Where(p => Math.Max(Math.Abs(p.X - roof.X), Math.Abs(p.Y - roof.Y)) >= 12 &&
                        p.Y <= roof.Y - 12 && IsFreeGround(p.X, p.Y) && RegressionRegion(p) == keepRegion &&
                        GroupSquare(p, ringRadius).All(tile =>
                            IsFreeGround(tile.X, tile.Y) && tiles.GetTilePropertyFlag(tiles.GetTileId(tile.X, tile.Y)) == TilePropertyFlag.Free))
                    .OrderBy(p => Math.Abs(p.X - anchor.X) + Math.Abs(p.Y - anchor.Y)).ThenBy(p => p.Y).ThenBy(p => p.X).FirstOrDefault();
                Runner.Require(safe != default, $"no clear wall-ring site north of Keep {keep} to isolate the Lord");
                int tribe = EnsureRegressionTribe(enemy, lord);
                var tribes = GameTribeManagerAPI.Instance;
                Runner.Require(tribes.SetStance(tribe, TribeStance.Hold) && tribes.SetAttackNearestUnit(tribe, false),
                    "could not hold the AI Lord away from the Keep");
                MoveRegressionActor(lord, safe);
                AcceptLog.Info($"PATHFINDING_MANUAL_ASSASSIN_LORD actor={DescribeRegressionActor(lord)} safe={safe}");
            }
            yield return new Until("the AI Lord reached his parking tile north of the Keep", () =>
                IsRegressionActorAlive(lord, global) && PathfindingShiftOrders.Tile(lord) == safe);
            lock (WorldActions.Engine())
            {
                // The native Lord update can teleport him home when the return route fails.
                parkedLordId = lord;
                parkedLordGlobal = global;
                parkedLordPolicy.SetEnabled(true);
                ReqWalls(enemy, GroupSquare(safe, ringRadius).Where(tile => PerfChebyshev(tile, safe) == ringRadius));
            }
            yield return new Until("the closed wall isolated the AI Lord from the Keep", () =>
            {
                lock (WorldActions.Engine())
                    return IsRegressionActorAlive(lord, global) && PerfChebyshev(PathfindingShiftOrders.Tile(lord), safe) <= 1 &&
                        RegressionRegion(safe) != RegressionRegion(roof);
            });
        }

        // On the simulation tick: climb transitions (Assassin states 126 ascent, 128 descent) and the first tick on the
        // Keep roof within two tiles of the target (DBC60's contact distance).
        private static unsafe void ObserveManualAssassins(List<ManualAssassinTrace> traces, int keep, (int X, int Y) target, int startTick)
        {
            try
            {
                var tiles = GameTileManagerAPI.Instance;
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                foreach (var trace in traces)
                {
                    if (!UnitAccess.TryGetById(trace.Actor.Id, out GameUnit* unit, out _) || !UnitAccess.IsReallyAlive(unit) ||
                        unit->r_GlobalId != trace.Actor.Global) continue;
                    int state = unit->r_AIState;
                    var position = (X: (int)unit->r_CurrentTilePositionX, Y: (int)unit->r_CurrentTilePositionY);
                    if (state != trace.LastState && (state == AssassinAscentState || state == AssassinDescentState))
                    {
                        if (state == AssassinAscentState) trace.Ascents++; else trace.Descents++;
                        lock (trace.Climbs) trace.Climbs.Add($"{(state == AssassinAscentState ? "up" : "down")}@{position}+{now - startTick}");
                    }
                    trace.LastState = state;
                    int tile = tiles.GetTileId(position.X, position.Y);
                    if (trace.ArrivalTick < 0 && tiles.GetTileBuildingId(tile) == keep && unit->r_HeightElevation == tiles.GetTileHeight(tile) &&
                        Math.Max(Math.Abs(position.X - target.X), Math.Abs(position.Y - target.Y)) <= 2)
                        trace.ArrivalTick = now - startTick;
                }
            }
            catch (Exception error) { AcceptLog.Warn("PATHFINDING_MANUAL_ASSASSIN_OBSERVE_ERROR " + error.Message); }
        }

        private static string DescribeManualAssassinTraces(IEnumerable<ManualAssassinTrace> traces) => string.Join("; ", traces.Select(trace =>
        {
            string climbs;
            lock (trace.Climbs) climbs = string.Join(" ", trace.Climbs);
            return $"{trace.Actor.Id}/{trace.Actor.Global} {trace.Actor.Type} start={trace.Actor.Start} up={trace.Ascents} down={trace.Descents} " +
                $"arrival={trace.ArrivalTick} climbs=[{climbs}] now={DescribeRegressionActor(trace.Actor.Id)}";
        }));

        // args: mode=attack|move units=<spec> [record=<name>] [deadline=<ticks>] [excluded-first]
        // (excluded-first spawns the excluded members first: the native roster follows the unit IDs, so one of them leads)
        // attack clicks a held hostile Swordsman on the AI's Keep roof; move clicks a free roof tile two tiles from it.
        private static IEnumerable<Wait> ManualAssassinKeepOrder(Step step)
        {
            string mode = ManualAssassinOption(step, "mode");
            Runner.Require(mode == "attack" || mode == "move", $"unknown mode {mode}");
            var specs = ParseManualAssassinUnits(ManualAssassinOption(step, "units"));
            string record = ManualAssassinOption(step, "record", "");
            int deadline = int.Parse(ManualAssassinOption(step, "deadline", "12000"), CultureInfo.InvariantCulture);
            string label = $"{step.Id}:{mode}";
            int keep;
            (int X, int Y) defenderTile, moveTile = default;
            var rallies = new List<(int X, int Y)>();
            lock (WorldActions.Engine())
            {
                Runner.Require(IsTestMapFixture, "PathfindingTestMap.Fixture must run first");
                (keep, _, defenderTile) = FindManualAssassinKeepTarget();
                int keepRegion = RegressionRegion(defenderTile);
                int lord = GamePlayerManagerAPI.Instance.GetLordUnitId(enemy);
                var lordTile = PathfindingShiftOrders.Tile(lord);
                Runner.Require(PerfChebyshev(lordTile, defenderTile) >= 10 && RegressionRegion(lordTile) != keepRegion,
                    $"the AI Lord at {lordTile} can interfere with the Keep fixture");
                foreach (var spec in specs)
                {
                    Runner.Require(IsFreeGround(spec.Tile.X, spec.Tile.Y), $"start tile {spec.Tile} of {spec.Type} is not free ground");
                    int region = RegressionRegion(spec.Tile);
                    // Precondition of both reports: the group stands outside the Keep's component (no ground route).
                    Runner.Require(region > 0 && region != keepRegion, $"start tile {spec.Tile} must lie outside the Keep component {keepRegion} ({region})");
                }
                if (mode == "move")
                {
                    var tiles = GameTileManagerAPI.Instance;
                    moveTile = GroupSquare(defenderTile, 2).Where(p => Math.Max(Math.Abs(p.X - defenderTile.X), Math.Abs(p.Y - defenderTile.Y)) == 2 &&
                        tiles.GetTileBuildingId(tiles.GetTileId(p.X, p.Y)) == keep && RegressionRegion(p) == keepRegion && UnitIdAtRegressionTile(p) == 0)
                        .OrderBy(p => p.Y).ThenBy(p => p.X).FirstOrDefault();
                    Runner.Require(moveTile != default, $"no free Keep roof tile two tiles from {defenderTile}");
                }
                // Excluded members first walk to their own rally tile; that order must survive the click.
                var start = specs[0].Tile;
                var rallyAnchor = (X: start.X + 24, Y: start.Y);
                rallies = GroupSquare(rallyAnchor, 2).Where(p => IsFreeGround(p.X, p.Y) && RegressionRegion(p) == RegressionRegion(start))
                    .OrderBy(p => Math.Abs(p.X - rallyAnchor.X) + Math.Abs(p.Y - rallyAnchor.Y)).ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
                Runner.Require(rallies.Count >= specs.Count(spec => !spec.Capable), "not enough free rally tiles for the excluded members");
            }
            // Attack only: a hostile unit on the roof would fight passing Assassins and distort the Move's travel time;
            // the Move uses the same defender tile as its reference.
            int defender = 0;
            uint defenderGlobal = 0;
            if (mode == "attack")
            {
                // Run 042: a unit created directly on the roof keeps standing addition 0, is drawn inside the Keep and
                // the hover never resolved it. It walks up through the Keepdoor so native movement sets its roof height.
                (int X, int Y) staging;
                lock (WorldActions.Engine()) staging = FindManualAssassinStaging(defenderTile);
                defender = SpawnRegressionActor(enemy, staging, eChimps.CHIMP_TYPE_SWORDSMAN);
                defenderGlobal = ReadRegressionActorIdentity(defender);
                int walker = defender;
                uint walkerGlobal = defenderGlobal;
                yield return new Until("defender leaves native initialization", () => IsAlive(walker));
                lock (WorldActions.Engine())
                {
                    EnsureRegressionTribe(enemy, walker);
                    MoveRegressionActor(walker, defenderTile);
                }
                yield return new Until("defender walked onto its Keep roof tile with the native roof height", () =>
                    IsManualAssassinOnRoof(walker, walkerGlobal, keep, defenderTile));
            }
            var actors = new List<GroupActor>();
            foreach (var spec in step.Args.Contains("excluded-first") ? specs.OrderBy(spec => spec.Capable ? 1 : 0).ToList() : specs)
            {
                int id = SpawnRegressionActor(owner, spec.Tile, spec.Type);
                actors.Add(new GroupActor { Id = id, Global = ReadRegressionActorIdentity(id), Type = spec.Type, Capable = spec.Capable, Start = spec.Tile });
            }
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            for (int i = 0; i < excluded.Count; i++) excluded[i].Rally = rallies[i];
            var traces = capable.Select(actor => new ManualAssassinTrace { Actor = actor }).ToList();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            var dispatchProblems = new List<string>();
            long result = 0;
            int delivered = 0, clickTick = 0;
            bool capturedAttackPre = false;
            uint health = 0, endHealth = 0;
            bool finished = false;
            Action<int> observe = _ => ObserveManualAssassins(traces, keep, defenderTile, Volatile.Read(ref clickTick));
            var time = GameTimeManagerAPI.Instance;
            try
            {
                if (defender != 0)
                {
                    foreach (Wait wait in HoldRegressionDefender(defender, defenderTile)) yield return wait;
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(GameTribeManagerAPI.Instance.SetAttackNearestUnit(RegressionTribe(defender), false),
                            "could not disable automatic attacks for the roof defender");
                        SetGroupDefenderHealth(defender, defenderGlobal, 100000);
                    }
                    health = ReadRegressionUnitHealth(defender);
                }
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                if (excluded.Count > 0)
                {
                    lock (WorldActions.Engine())
                        foreach (var actor in excluded) MoveRegressionActor(actor.Id, actor.Rally);
                    yield return new Until("excluded members hold their own live Move before the order", () =>
                        excluded.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                    foreach (var actor in excluded) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                }
                AcceptLog.Info($"PATHFINDING_MANUAL_ASSASSIN_SETUP case={label} keep={keep} defender={defender}/{defenderGlobal}@{defenderTile} " +
                    $"move={moveTile} hp={health} tribe={tribe} leader={GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)} members={DescribeGroupActors(actors)}");
                Volatile.Write(ref clickTick, Volatile.Read(ref FrameworkPlugin.Ticks));
                time.OnTick += observe;
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.TribeId != tribe || args.AICommand != TribeAICommand.AttackUnit ||
                        args.TargetValue1 != defender || args.TargetValue2 != unchecked((int)defenderGlobal)) return;
                    if (args.Phase == EventHookPhase.Pre)
                    {
                        // Compare across the dispatch. Subsequent ticks may advance or replan the original Move.
                        if (args.a6 == 1 || !IsManualAssassinOnRoof(defender, defenderGlobal, keep, defenderTile))
                            dispatchProblems.Add($"expected a player AttackUnit on the stationary roof defender at {defenderTile} (a6={args.a6})");
                        foreach (var actor in excluded)
                            actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                        capturedAttackPre = true;
                        return;
                    }
                    if (args.Phase != EventHookPhase.Post) return;
                    if (!capturedAttackPre) dispatchProblems.Add("missing AttackUnit Pre snapshot");
                    else foreach (var actor in excluded)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (actor.Before.Target != actor.Rally || actor.Before.PlanIndex >= actor.Before.PlanLength)
                            dispatchProblems.Add($"excluded {actor.Id} had no live prior Move to {actor.Rally} during dispatch: {actor.Before}");
                        else if (after != actor.Before)
                            dispatchProblems.Add($"excluded {actor.Id} order changed during dispatch: {actor.Before} -> {after}");
                    }
                    result = args.ReturnValue;
                    Interlocked.Exchange(ref delivered, 1);
                }))
                {
                    if (mode == "attack")
                        foreach (Wait wait in RegressionClick(defenderTile, () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender,
                            actual => cursor = actual, defender)) yield return wait;
                    else
                        foreach (Wait wait in RegressionClick(moveTile, () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == keep,
                            actual => cursor = actual)) yield return wait;
                    Volatile.Write(ref clickTick, Volatile.Read(ref FrameworkPlugin.Ticks));
                    int settle = clickTick;
                    yield return new Until("member orders settled after the click", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= settle + 8);
                    int expectedOrder = mode == "attack" ? (int)TribeAICommand.AttackUnit : -1;
                    var ordered = capable.Where(actor => mode == "attack"
                        ? ReadRegressionOrder(actor.Id, actor.Global).AIOrder == expectedOrder
                        : ReadRegressionOrder(actor.Id, actor.Global).Target != actor.Start).ToList();
                    int lastLog = clickTick;
                    yield return new Until("every member that must take the order reached the Keep roof (attack: and hit the defender)", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_MANUAL_ASSASSIN_PROGRESS case={label} tick={now - clickTick} defenderHp={ReadRegressionUnitHealth(defender)} " +
                                DescribeManualAssassinTraces(traces));
                        }
                        if (mode == "attack" && Volatile.Read(ref delivered) == 0 && now >= clickTick + 60) return true;
                        bool arrived = traces.All(trace => trace.ArrivalTick >= 0);
                        return arrived && (mode == "move" || ReadRegressionUnitHealth(defender) < health) || now >= clickTick + deadline;
                    });
                    endHealth = ReadRegressionUnitHealth(defender);
                    if (mode == "attack")
                    {
                        if (!(cursor.File == 0x6B && cursor.Image == 0x20 && cursor.Command == 9 && cursor.Detail > 0))
                            problems.Add($"cursor {cursor} offers no attack on the defender");
                        if (delivered == 0 || result != 1) problems.Add($"AttackUnit delivered={delivered} result={result}");
                        if (Volatile.Read(ref delivered) != 0) problems.AddRange(dispatchProblems);
                        if (endHealth >= health) problems.Add($"defender health unchanged {health}->{endHealth}");
                    }
                    if (ordered.Count != capable.Count) problems.Add($"members with the {mode} order {ordered.Count}/{capable.Count}");
                    var missing = traces.Where(trace => trace.ArrivalTick < 0).Select(trace => trace.Actor.Id).ToList();
                    if (missing.Count > 0) problems.Add($"members without arrival on the Keep roof: [{string.Join(",", missing)}]");
                    if (mode == "move") foreach (var actor in excluded)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || after.ContextTarget != actor.Before.ContextTarget)
                            problems.Add($"excluded {actor.Id} order changed {actor.Before} -> {after}");
                    }
                    if (record.Length > 0) manualAssassinRuns[record] = traces;
                    finished = true;
                }
            }
            finally
            {
                time.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_MANUAL_ASSASSIN_RESULT case={label} record={record} finished={finished} pass={finished && problems.Count == 0} " +
                    $"cursor={cursor} defender={defender}/{defenderGlobal} hp={health}->{endHealth} result={result} problems=[{string.Join("; ", problems)}] " +
                    $"traces={DescribeManualAssassinTraces(traces)} members={DescribeGroupActors(actors)}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
                if (defender != 0) RemoveRegressionActor(defender, defenderGlobal);
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
            yield return new Until("the defender retired and released its tile", () =>
            {
                lock (WorldActions.Engine()) return defender == 0 || RegressionIdentityRemoved(defender, defenderGlobal) && UnitIdAtRegressionTile(defenderTile) == 0;
            });
            Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
        }

        // args: attack=<record> move=<record>. The attack route of each Assassin must not climb more often than its Move
        // to the same Keep roof and must arrive no later than the Move plus 15 % and 60 ticks (both routes end within two
        // tiles of the same target; ASS-01: the route follows travel time including climbing).
        private static IEnumerable<Wait> ManualAssassinCompare(Step step)
        {
            string attackName = ManualAssassinOption(step, "attack"), moveName = ManualAssassinOption(step, "move");
            manualAssassinRuns.TryGetValue(attackName, out var attack);
            manualAssassinRuns.TryGetValue(moveName, out var move);
            Runner.Require(attack != null && move != null && attack.Count == move.Count, $"records {attackName}/{moveName} are missing or differ in size");
            var problems = new List<string>();
            for (int i = 0; i < attack.Count; i++)
            {
                var a = attack[i];
                var m = move[i];
                if (a.Actor.Start != m.Actor.Start) problems.Add($"member {i} started at {a.Actor.Start} and {m.Actor.Start}");
                if (a.Ascents > m.Ascents || a.Descents > m.Descents)
                    problems.Add($"member {i} climbed up/down {a.Ascents}/{a.Descents} for the attack, {m.Ascents}/{m.Descents} for the Move");
                if (a.ArrivalTick < 0 || m.ArrivalTick < 0 || a.ArrivalTick > m.ArrivalTick * 115 / 100 + 60)
                    problems.Add($"member {i} arrived after {a.ArrivalTick} ticks for the attack, {m.ArrivalTick} for the Move");
            }
            AcceptLog.Info($"PATHFINDING_MANUAL_ASSASSIN_COMPARE attack={attackName} move={moveName} pass={problems.Count == 0} " +
                $"problems=[{string.Join("; ", problems)}] attackTraces={DescribeManualAssassinTraces(attack)} moveTraces={DescribeManualAssassinTraces(move)}");
            Runner.Require(problems.Count == 0, string.Join("; ", problems));
            yield break;
        }
    }
}
