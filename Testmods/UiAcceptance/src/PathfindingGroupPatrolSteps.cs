using APIShared;
using APIShared.Patching;
using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using System.Threading;

namespace UiAcceptance
{
    // GRP-04 acceptance (Pathfinding/Anforderungen.md, user decision 12.12.2026): a player's patrol order
    // moves the members GRP-01 excludes into one new tribe that inherits the previous order fields, deselects
    // them, and lets the remaining tribe patrol natively. Native facts used here (MOVE_COMMAND_RELEASE.md,
    // 2026-12-12): 11B520 with a new patrol order writes mode +0x582, point 0 = leader tile, point 1 = click
    // tile, index 1 and count 2; 11A980 advances the index only when 1178D0 sees every living member idle and
    // then issues the leg 11B520(point, patrol 0, new order 0). One index change is therefore one patrol leg.
    // Reuses the hostile ring, own moat island and first own ladder of the group-rule fixtures.
    internal static partial class PathfindingHoverSteps
    {
        // Raw tribe-record order fields that the split copies (PatrolOrderTransfer.OrderFields, 11DB40).
        // Kept as an independent list: the test compares the copy byte for byte against the source record.
        private static readonly (int Offset, int Length)[] PatrolOrderFields =
        {
            (0x63A, 2), (0x63C, 2), (0x640, 4), (0x644, 4), (0x630, 4), (0x5DC, 2), (0x5DE, 2),
            (0x582, 2), (0x634, 2), (0x42, 2), (0x50, 2), (0x5B4, 40)
        };

        private const string PatrolSplitUnavailable = "PATROL_SPLIT_UNAVAILABLE";
        private static KeptPatrol patrolKept;
        private static string patrolSavePath;

        private sealed class PatrolTribeState
        {
            internal int Id, Owner, Members, Leader, Index, Count;
            internal uint Global;
            internal short Mode;
            internal TribeStance Stance;
            internal (int X, int Y)[] Points;
            internal byte[] Order;

            internal bool SameOrder(PatrolTribeState other) => other != null && Order.SequenceEqual(other.Order);
            internal bool SameRoute(PatrolTribeState other) => other != null && Mode == other.Mode && Count == other.Count &&
                Stance == other.Stance && Points.Take(Count).SequenceEqual(other.Points.Take(other.Count));

            public override string ToString() =>
                $"{Id}/{Global} owner={Owner} members={Members} leader={Leader} mode={Mode} index={Index}/{Count} stance={Stance} " +
                $"points=[{string.Join(" ", Points.Take(Math.Max(Count, 0)))}] order={BitConverter.ToString(Order).Replace("-", "")}";
        }

        // One observed player patrol order and the native progression after it.
        private sealed class PatrolPhase
        {
            internal string Label;
            internal int Tribe;
            internal uint TribeGlobal;
            internal Func<int, int, bool>[] Surfaces = new Func<int, int, bool>[2];
            internal (int X, int Y)[] Points = new (int X, int Y)[2];
            internal bool Armed, Ordered;
            internal int ArmTick, PreTick, PostTick;
            internal long Result;
            internal PatrolTribeState Before, After, Split;
            internal int SplitTribe;
            internal uint SplitGlobal;
            internal readonly List<(int Tick, int Player, long Tribe)> Created = new List<(int, int, long)>();
            internal int LastIndex = -1, LastSplitIndex = -1;
            internal readonly List<(int Tick, int From, int To)> Changes = new List<(int, int, int)>();
            internal readonly List<(int Tick, int From, int To)> SplitChanges = new List<(int, int, int)>();
            internal readonly List<(int Tick, int Leg, int Destination, string Missing)> Arrivals = new List<(int, int, int, string)>();
            internal readonly List<(int Tick, int Tribe, (int X, int Y) Tile, long Result, bool Held, bool PreSkipped)> Legs =
                new List<(int, int, (int, int), long, bool, bool)>();
            internal bool[,] Visited;
            internal bool ShiftHeld;
            internal int MaxCohortsWhileHeld = -1, HeldLegs;
            internal string BusyAtFirstLeg;
            internal bool AnyExcludedBusyAtFirstLeg;
        }

        private sealed class KeptPatrol
        {
            internal List<GroupActor> Actors;
            internal List<GroupActor> Capable, Excluded;
            internal string Previous;
            internal int Tribe, SplitTribe;
            internal uint TribeGlobal, SplitGlobal;
            internal Func<int, int, bool>[] Surfaces;
            internal (int X, int Y)[] Points;
            internal PatrolTribeState SavedPatrol, SavedSplit;
        }

        private static void RegisterGroupPatrolSteps()
        {
            Runner.Register("PathfindingGroupPatrol.Patrol", GroupPatrol);
            Runner.Register("PathfindingGroupPatrol.Save", GroupPatrolSave);
            Runner.Register("PathfindingGroupPatrol.Reload", GroupPatrolReload);
            Runner.Register("PathfindingGroupPatrol.VerifyReloaded", GroupPatrolVerifyReloaded);
        }

        // Observes patrol orders, patrol legs, index changes and member positions on the simulation thread.
        private sealed class PatrolWatch : IDisposable
        {
            private readonly List<GroupActor> capable, excluded;
            private readonly IDisposable moveSubscription, createSubscription;
            private readonly Action<int> tick;
            private readonly IDictionary cohorts;
            private readonly Action<int> observe;
            internal PatrolPhase Phase;
            internal (int X, int Y) FarTarget;

            internal PatrolWatch(List<GroupActor> actors, GroupTarget target)
            {
                capable = actors.Where(actor => actor.Capable).ToList();
                excluded = actors.Where(actor => !actor.Capable).ToList();
                object queue = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processExtendedShiftCommandQueueRuntime");
                cohorts = AccessTools.Field(queue.GetType(), "cohorts")?.GetValue(queue) as IDictionary;
                Runner.Require(cohorts != null, "the Pathfinding Shift queue state (cohorts) is not readable");
                observe = _ => ObserveGroupActors(actors, target);
                tick = OnTick;
                GameTimeManagerAPI.Instance.OnTick += observe;
                GameTimeManagerAPI.Instance.OnTick += tick;
                moveSubscription = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(OnTribeMove);
                createSubscription = TribeR3EventHooks.OnTribeCreate.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post) return;
                    lock (this)
                        if (Phase != null && Phase.Armed && !Phase.Ordered)
                            Phase.Created.Add((Volatile.Read(ref UiAcceptancePlugin.Ticks), args.PlayerIdOwner, args.ReturnValue));
                });
            }

            internal int CohortCount { get { lock (HuntSteps.Engine()) return cohorts.Count; } }

            internal PatrolPhase Begin(string label, int tribe, uint global, (int X, int Y) target,
                Func<int, int, bool> home, Func<int, int, bool> destination)
            {
                var phase = new PatrolPhase { Label = label, Tribe = tribe, TribeGlobal = global, Armed = true,
                    ArmTick = Volatile.Read(ref UiAcceptancePlugin.Ticks), Visited = new bool[capable.Count, 2] };
                phase.Surfaces[0] = home;
                phase.Surfaces[1] = destination;
                phase.Points[1] = target;
                lock (this) Phase = phase;
                return phase;
            }

            // Continues an already running patrol (after a save reload) without a new player order.
            internal PatrolPhase Resume(KeptPatrol kept)
            {
                var phase = new PatrolPhase { Label = "reloaded", Tribe = kept.Tribe, TribeGlobal = kept.TribeGlobal,
                    Ordered = true, Visited = new bool[capable.Count, 2], SplitTribe = kept.SplitTribe, SplitGlobal = kept.SplitGlobal };
                phase.Surfaces = kept.Surfaces;
                phase.Points = kept.Points;
                lock (this) Phase = phase;
                return phase;
            }

            private void OnTribeMove(TribeIssueOrderMoveHereEventArgs args)
            {
                PatrolPhase phase;
                lock (this) phase = Phase;
                if (phase == null || args.TribeId != phase.Tribe && args.TribeId != phase.SplitTribe) return;
                int now = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                bool order = args.IsNewOrder && args.IsPatrolPath == (short)TribePatrolMode.PatrolInfinite && args.TribeId == phase.Tribe;
                if (order && phase.Armed && !phase.Ordered)
                {
                    if (args.Phase == EventHookPhase.Pre)
                    {
                        // The split copies the record before any native write; it is unchanged here in either
                        // handler order (Pathfinding's admission before or after this subscriber).
                        if (phase.Before == null)
                        {
                            phase.Before = ReadPatrolTribe(phase.Tribe);
                            phase.PreTick = now;
                        }
                        return;
                    }
                    phase.Result = args.ReturnValue;
                    phase.PostTick = now;
                    phase.After = ReadPatrolTribe(phase.Tribe);
                    var tribes = excluded.Select(actor => RegressionTribe(actor.Id)).Distinct().ToList();
                    if (tribes.Count == 1 && tribes[0] > 0 && tribes[0] != phase.Tribe)
                    {
                        phase.SplitTribe = tribes[0];
                        phase.Split = ReadPatrolTribe(phase.SplitTribe);
                        phase.SplitGlobal = phase.Split?.Global ?? 0;
                        phase.LastSplitIndex = phase.Split?.Index ?? -1;
                    }
                    phase.Points[0] = phase.After != null && phase.After.Count > 0 ? phase.After.Points[0] : (-1, -1);
                    phase.LastIndex = phase.After?.Index ?? -1;
                    ResetVisited(phase);
                    lock (this) phase.Ordered = true;
                    AcceptLog.Info($"PATHFINDING_PATROL_ORDER case={phase.Label} tick={now} result={phase.Result} " +
                        $"before=[{phase.Before}] after=[{phase.After}] split=[{phase.Split}] created=[{string.Join(" ", phase.Created)}]");
                    return;
                }
                // 11A980 legs: no new order, patrol argument 0, one of the stored points.
                if (args.IsNewOrder || args.IsPatrolPath != 0 || !phase.Ordered) return;
                var tile = (args.TileX, args.TileY);
                if (args.TribeId == phase.Tribe && !phase.Points.Contains(tile)) return;
                if (args.Phase == EventHookPhase.Pre)
                {
                    // Diagnostic only: depends on the subscriber order relative to the queue runtime.
                    if (args.SkipOriginalFunction)
                        AcceptLog.Info($"PATHFINDING_PATROL_LEG_PRE_SKIPPED case={phase.Label} tribe={args.TribeId} tile={tile} held={phase.ShiftHeld}");
                    return;
                }
                bool held = phase.ShiftHeld;
                lock (this)
                {
                    phase.Legs.Add((now, args.TribeId, tile, args.ReturnValue, held, false));
                    if (held && args.TribeId == phase.Tribe) phase.HeldLegs++;
                }
                AcceptLog.Info($"PATHFINDING_PATROL_LEG case={phase.Label} tick={now} tribe={args.TribeId} tile={tile} " +
                    $"result={args.ReturnValue} shiftHeld={held} cohorts={cohorts.Count}");
            }

            private void ResetVisited(PatrolPhase phase)
            {
                for (int i = 0; i < capable.Count; i++) phase.Visited[i, 0] = phase.Visited[i, 1] = false;
            }

            private void OnTick(int _)
            {
                try
                {
                    PatrolPhase phase;
                    lock (this) phase = Phase;
                    if (phase == null || !phase.Ordered) return;
                    int now = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    for (int i = 0; i < capable.Count; i++)
                    {
                        var position = PatrolActorTile(capable[i].Id, capable[i].Global);
                        if (position.X < 0) continue;
                        for (int point = 0; point < 2; point++)
                            if (phase.Points[point].X >= 0 && NearPatrolPoint(position, phase.Points[point], point) &&
                                phase.Surfaces[point](position.X, position.Y))
                                phase.Visited[i, point] = true;
                    }
                    if (phase.ShiftHeld) phase.MaxCohortsWhileHeld = Math.Max(phase.MaxCohortsWhileHeld, cohorts.Count);
                    var current = ReadPatrolIndex(phase.Tribe, phase.TribeGlobal);
                    if (current >= 0 && phase.LastIndex >= 0 && current != phase.LastIndex)
                    {
                        int from = phase.LastIndex;
                        var missing = Enumerable.Range(0, capable.Count).Where(i => !phase.Visited[i, from & 1]).Select(i => capable[i].Id).ToList();
                        lock (this)
                        {
                            phase.Changes.Add((now, from, current));
                            phase.Arrivals.Add((now, phase.Changes.Count, from, string.Join(",", missing)));
                            if (phase.Changes.Count == 1 && excluded.Count > 0)
                            {
                                // GRP-04 case 3: the patrol must not wait for an excluded member that still runs its own order.
                                var busy = excluded.Select(actor => (actor, Busy: IsPatrolActorBusy(actor.Id, actor.Global, FarTarget))).ToList();
                                phase.AnyExcludedBusyAtFirstLeg = busy.Any(entry => entry.Busy);
                                phase.BusyAtFirstLeg = string.Join("; ", busy.Select(entry => $"{entry.actor.Id} busy={entry.Busy} {DescribeRegressionActor(entry.actor.Id)}"));
                            }
                        }
                        ResetVisited(phase);
                        phase.LastIndex = current;
                        AcceptLog.Info($"PATHFINDING_PATROL_INDEX case={phase.Label} tick={now} tribe={phase.Tribe} {from}->{current} " +
                            $"arrivedAt={from} missing=[{string.Join(",", missing)}] shiftHeld={phase.ShiftHeld} cohorts={cohorts.Count}" +
                            (phase.Changes.Count == 1 && phase.BusyAtFirstLeg != null ? $" excludedAtFirstLeg=[{phase.BusyAtFirstLeg}]" : ""));
                    }
                    else if (current >= 0 && phase.LastIndex < 0) phase.LastIndex = current;
                    if (phase.SplitTribe > 0)
                    {
                        var split = ReadPatrolIndex(phase.SplitTribe, phase.SplitGlobal);
                        if (split >= 0 && phase.LastSplitIndex >= 0 && split != phase.LastSplitIndex)
                        {
                            lock (this) phase.SplitChanges.Add((now, phase.LastSplitIndex, split));
                            AcceptLog.Info($"PATHFINDING_PATROL_SPLIT_INDEX case={phase.Label} tick={now} tribe={phase.SplitTribe} {phase.LastSplitIndex}->{split}");
                        }
                        if (split >= 0) phase.LastSplitIndex = split;
                    }
                }
                catch (Exception error) { AcceptLog.Warn("PATHFINDING_PATROL_OBSERVE_ERROR " + error.Message); }
            }

            // The final leg has no later index change; its arrival is checked directly.
            internal string MissingAtCurrentDestination()
            {
                lock (HuntSteps.Engine())
                {
                    var phase = Phase;
                    int destination = phase.LastIndex & 1;
                    var missing = Enumerable.Range(0, capable.Count).Where(i => !phase.Visited[i, destination]).Select(i => capable[i].Id).ToList();
                    return missing.Count == 0 ? null : $"destination {destination} {phase.Points[destination]}: [{string.Join(",", missing)}]";
                }
            }

            public void Dispose()
            {
                GameTimeManagerAPI.Instance.OnTick -= tick;
                GameTimeManagerAPI.Instance.OnTick -= observe;
                moveSubscription.Dispose();
                createSubscription.Dispose();
            }
        }

        // A patrol point gathers the group on per-member slots around it; the wall slots spread along the crest.
        private static bool NearPatrolPoint((int X, int Y) tile, (int X, int Y) point, int index) =>
            Math.Max(Math.Abs(tile.X - point.X), Math.Abs(tile.Y - point.Y)) <= (index == 0 ? 3 : 4);

        private static unsafe (int X, int Y) PatrolActorTile(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == global
                ? (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) : (-1, -1);

        // 188340: idle means +0x74E (typed r_PathPlanStateBitFlags) zero and, with a connection record
        // +0x8EC (typed 0x290), standing on the own request +0x744/+0x746.
        private static unsafe bool IsPatrolActorBusy(int id, uint global, (int X, int Y) farTarget)
        {
            if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != global)
                return false;
            var tile = (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
            bool idle = unit->r_PathPlanStateBitFlags == 0 &&
                (unit->r_SelectedConnectionRecordId == 0 || tile == (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2));
            return !idle && (farTarget == default || tile != farTarget);
        }

        private static unsafe int ReadPatrolIndex(int id, uint global) =>
            GameTribeManagerAPI.Instance.TryGetTribeById(id, out GameTribe* tribe) && tribe != null &&
            tribe->r_AliveState == AliveState.IsAlive && tribe->r_GlobalId == global ? tribe->r_PatrolCurrentTargetIndex : -1;

        private static unsafe PatrolTribeState ReadPatrolTribe(int id)
        {
            if (id <= 0 || !GameTribeManagerAPI.Instance.TryGetTribeById(id, out GameTribe* tribe) || tribe == null ||
                tribe->r_AliveState != AliveState.IsAlive) return null;
            // The Extender's GameTribe starts at raw record +0x2A (PatrolMemberSplit checks the same relation).
            byte* raw = (byte*)tribe - 0x2A;
            var order = new byte[PatrolOrderFields.Sum(field => field.Length)];
            int offset = 0;
            foreach (var (start, length) in PatrolOrderFields)
                for (int i = 0; i < length; i++) order[offset++] = raw[start + i];
            var points = new (int X, int Y)[10];
            for (int i = 0; i < points.Length; i++)
                points[i] = (*(ushort*)(raw + 0x5B4 + i * 4), *(ushort*)(raw + 0x5B6 + i * 4));
            return new PatrolTribeState
            {
                Id = id, Global = tribe->r_GlobalId, Owner = tribe->r_PlayerIdOwner, Members = tribe->r_UnitsInGroup,
                Leader = tribe->r_LeaderUnitId, Mode = (short)tribe->r_PatrolMode, Index = tribe->r_PatrolCurrentTargetIndex,
                Count = tribe->r_CurrentPatrolPoints, Stance = tribe->r_TribeStance, Points = points, Order = order
            };
        }

        private static unsafe int ReadUnitSelector(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global ? unit->r_UnitSelected : -1;

        private static string DescribePatrolSelection(IEnumerable<GroupActor> actors)
        {
            lock (HuntSteps.Engine())
                return string.Join(" ", actors.Select(actor => $"{actor.Id}:{ReadUnitSelector(actor.Id, actor.Global)}")) +
                    " roster=" + CaptureRegressionRoster(out _);
        }

        // Exactly the given members are selected (roster and per-unit selector).
        private static bool PatrolSelectionIs(IEnumerable<GroupActor> selected, IEnumerable<GroupActor> deselected)
        {
            lock (HuntSteps.Engine())
            {
                if (CaptureRegressionRoster(out int[] roster) == "unavailable") return false;
                var wanted = selected.Select(actor => actor.Id).OrderBy(id => id).ToList();
                return roster.OrderBy(id => id).SequenceEqual(wanted) &&
                    selected.All(actor => ReadUnitSelector(actor.Id, actor.Global) > 0) &&
                    deselected.All(actor => ReadUnitSelector(actor.Id, actor.Global) == 0);
            }
        }

        private static string PatrolMembership(int tribe, IEnumerable<GroupActor> expected)
        {
            lock (HuntSteps.Engine())
            {
                var state = ReadPatrolTribe(tribe);
                var outside = expected.Where(actor => RegressionTribe(actor.Id) != tribe).Select(actor => actor.Id).ToList();
                if (state == null) return $"tribe {tribe} is not alive";
                if (state.Members != expected.Count()) return $"tribe {tribe} has {state.Members} members, expected {expected.Count()}";
                return outside.Count == 0 ? null : $"members outside tribe {tribe}: [{string.Join(",", outside)}]";
            }
        }

        // Vanilla's HUD patrol: Patrol button (Troops_Patrol), then a left click on the map tile.
        private static IEnumerable<Wait> IssueHudPatrol(PatrolWatch watch, PatrolPhase phase, (int X, int Y) target)
        {
            int start = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("the HUD patrol mode is not armed before the order", () =>
            {
                Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < start + 120, "the HUD patrol mode stayed armed from an earlier order");
                return GameData.Instance.lastGameState.troops_patrol_mode == 0;
            });
            MainViewModel.Instance.ButtonUnitPatrolCommand.Execute(null);
            int armTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            // The managed toggle is immediate; the next published native state confirms it.
            yield return new Until("Vanilla armed the HUD patrol mode", () =>
            {
                Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < armTick + 120, "Vanilla did not arm the HUD patrol mode");
                return Volatile.Read(ref UiAcceptancePlugin.Ticks) >= armTick + 3 && GameData.Instance.lastGameState.troops_patrol_mode != 0;
            });
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            lock (HuntSteps.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
            int clickTick;
            try
            {
                int hoverTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                yield return new Until($"the patrol hover is published at {target}", () =>
                {
                    lock (HuntSteps.Engine())
                    {
                        int elapsed = Volatile.Read(ref UiAcceptancePlugin.Ticks) - hoverTick;
                        Runner.Require(elapsed < 120, $"the native cursor did not reach {target} within 120 ticks");
                        return elapsed >= 4 && CursorMatchesTile(target);
                    }
                });
                AcceptLog.Info($"PATHFINDING_PATROL_CURSOR case={phase.Label} target={target} feedback={ReadCursorFeedback()} " +
                    $"armed={GameData.Instance.lastGameState.troops_patrol_mode}");
                foreach (Wait wait in InputSteps.ClickTile(target.X, target.Y, rightButton: !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
                clickTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            }
            finally { lock (HuntSteps.Engine()) InputSteps.ClearMapHover(); }
            yield return new Until("the patrol order reached the native tribe order", () =>
                phase.Ordered || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= clickTick + 60);
            int settle = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("the HUD patrol mode was consumed", () =>
                GameData.Instance.lastGameState.troops_patrol_mode == 0 || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= settle + 20);
            if (GameData.Instance.lastGameState.troops_patrol_mode != 0)
            {
                // A rejected click can leave the mode armed; disarm it so the next fixture starts clean.
                AcceptLog.Warn($"PATHFINDING_PATROL_STILL_ARMED case={phase.Label} ordered={phase.Ordered}");
                MainViewModel.Instance.ButtonUnitPatrolCommand.Execute(null);
            }
            Runner.Require(phase.Ordered, $"{phase.Label}: no native patrol order (new order, PatrolInfinite) for tribe {phase.Tribe} after the click");
        }

        // Far tile in the given component for the busy excluded member (case 3).
        private static (int X, int Y) FindPatrolFarTile((int X, int Y) from, int region)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int distance = 140; distance >= 80; distance -= 10)
            for (int direction = 0; direction < 16; direction++)
            {
                double angle = direction * Math.PI / 8;
                var point = (X: from.X + (int)Math.Round(distance * Math.Cos(angle)), Y: from.Y + (int)Math.Round(distance * Math.Sin(angle)));
                if (tiles.IsTileInsideMapBounds(point.X, point.Y) && IsFreeGround(point.X, point.Y) &&
                    !IsGroupMoatTile(point.X, point.Y) && RegressionRegion(point) == region)
                    return point;
            }
            throw new StepFailure($"no free ground 80-140 tiles from {from} in component {region} for the busy excluded member");
        }

        // args: <start moat|dry> <target crest> <composition> [options]
        // options: previous=move|far-move|patrol|queue (excluded members' order before the patrol, default move),
        //          legs=<n> (patrol legs = native index changes to observe, default 3), shift-legs (hold Shift from the
        //          first leg on), keep (leave the patrol running for PathfindingGroupPatrol.Save), deadline=<ticks>
        private static IEnumerable<Wait> GroupPatrol(Step step)
        {
            string startKind = step.Arg(0), targetKind = step.Arg(1);
            var composition = ParseGroupComposition(step.Arg(2));
            var options = new HashSet<string>(step.Args.Skip(3));
            string Option(string name, string fallback) => options.Where(o => o.StartsWith(name + "=", StringComparison.Ordinal))
                .Select(o => o.Substring(name.Length + 1)).DefaultIfEmpty(fallback).First();
            string previous = Option("previous", "move");
            int legs = int.Parse(Option("legs", "3"), CultureInfo.InvariantCulture);
            int deadline = int.Parse(Option("deadline", "20000"), CultureInfo.InvariantCulture);
            bool shiftLegs = options.Contains("shift-legs"), keep = options.Contains("keep");
            string label = $"{step.Id}:{startKind}->{targetKind}";
            Runner.Require(patrolKept == null, "a kept patrol fixture was not verified and removed");
            Runner.Require(legs >= 2, "a patrol case observes at least two legs");
            Runner.Require(new[] { "move", "far-move", "patrol", "queue" }.Contains(previous), $"unknown previous order {previous}");
            Runner.Require(!shiftLegs || legs >= 3, "shift-legs needs at least two legs while Shift is held");
            GroupTarget target;
            List<(int X, int Y)> pool;
            int homeRegion;
            lock (HuntSteps.Engine())
            {
                target = ResolveGroupTarget(targetKind);
                pool = GroupStartPool(startKind);
                VerifyGroupLadders();
                homeRegion = RegressionRegion(pool[0]);
            }
            Func<int, int, bool> home = (x, y) => RegressionRegion((x, y)) == homeRegion && !IsGroupMoatTile(x, y);
            var actors = SpawnGroupActors(composition, pool, excludedFirst: false);
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            Runner.Require(excluded.Count > 0 || previous == "move", $"previous={previous} needs excluded members");
            var problems = new List<string>();
            bool finished = false, kept = false;
            PatrolWatch watch = null;
            PatrolPhase phase = null, previousPhase = null;
            PathfindingShiftOrders queued = null;
            IDisposable queueMoves = null;
            int lastPosts = 0, lastBeforeOrder = 0, capableToRally = 0;
            long logMark = AcceptLog.Position;
            try
            {
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                uint tribeGlobal;
                lock (HuntSteps.Engine()) tribeGlobal = ReadPatrolTribe(tribe)?.Global ?? 0;
                Runner.Require(tribe > 0 && tribeGlobal != 0, "the selected fixture group has no live tribe");
                AcceptLog.Info($"PATHFINDING_PATROL_SETUP case={label} target={target.Tile} tribe={tribe}/{tribeGlobal} " +
                    $"leader={GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)} homeRegion={homeRegion} previous={previous} " +
                    $"legs={legs} shiftLegs={shiftLegs} keep={keep} members={DescribeGroupActors(actors)}");
                // Point 0 of a HUD patrol is the leader's tile; an excluded leader would carry it away with its own order.
                int leader = GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe);
                Runner.Require(capable.Any(actor => actor.Id == leader),
                    $"test precondition: native leader {leader} is not an admitted member (spawn order no longer chooses the leader)");
                watch = new PatrolWatch(actors, target);

                if (excluded.Count > 0 && previous == "patrol")
                {
                    // The whole group (all members reach the island tile) first patrols on its start surface; the
                    // excluded members must inherit and continue exactly this order after the split.
                    var used = new HashSet<(int X, int Y)>(actors.SelectMany(actor => new[] { actor.Start, actor.Rally, actor.RallyLast }));
                    var leaderStart = (actors.FirstOrDefault(actor => actor.Id == GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)) ?? actors[0]).Start;
                    var local = pool.Where(p => !used.Contains(p)).OrderByDescending(p => Math.Max(Math.Abs(p.X - leaderStart.X), Math.Abs(p.Y - leaderStart.Y)))
                        .ThenBy(p => p.Y).ThenBy(p => p.X).FirstOrDefault();
                    Runner.Require(local != default, "no free start-surface tile for the preceding local patrol");
                    previousPhase = watch.Begin(label + ":local", tribe, tribeGlobal, local, home, home);
                    foreach (Wait wait in IssueHudPatrol(watch, previousPhase, local)) yield return wait;
                    Runner.Require(previousPhase.Result == 1 && previousPhase.SplitTribe == 0 && previousPhase.Created.Count == 0,
                        $"the all-reachable local patrol split or failed: result={previousPhase.Result} split={previousPhase.SplitTribe} created={previousPhase.Created.Count}");
                    Runner.Require(previousPhase.After != null && previousPhase.After.Mode == (short)TribePatrolMode.PatrolInfinite &&
                        previousPhase.After.Count == 2 && previousPhase.After.Points[1] == local,
                        $"the local patrol was not stored natively: {previousPhase.After}");
                    int localTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    yield return new Until("the local patrol advanced at least once", () =>
                    {
                        Runner.Require(Volatile.Read(ref UiAcceptancePlugin.Ticks) < localTick + 3000, "the local patrol did not advance within 3000 ticks");
                        lock (HuntSteps.Engine()) return previousPhase.Changes.Count > 0;
                    });
                    foreach (var actor in excluded) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                }
                else if (excluded.Count > 0 && previous == "queue")
                {
                    // As G15's queue case: the whole group queues two start-surface waypoints; the patrol must
                    // replace only the admitted members' queue.
                    queued = new PathfindingShiftOrders(actors.Select(actor => actor.Id).ToArray(), excluded[0].Rally, excluded[0].RallyLast);
                    var rider = excluded[0];
                    queueMoves = UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                    {
                        if (args.Phase != EventHookPhase.Post || args.ReturnValue != 1) return;
                        if (!queued.IsShiftQueueMove) return;
                        if (args.UnitId == rider.Id && NearQueueWaypoint((args.TileX, args.TileY), rider.RallyLast))
                        {
                            Interlocked.Increment(ref lastPosts);
                            if (phase == null || !phase.Ordered) Interlocked.Exchange(ref lastBeforeOrder, 1);
                        }
                        else if (phase != null && phase.Ordered && capable.Any(actor => actor.Id == args.UnitId) &&
                            NearQueueWaypoint((args.TileX, args.TileY), rider.RallyLast))
                            Interlocked.Increment(ref capableToRally);
                    });
                    foreach (Wait wait in queued.SelectAndEnqueue(owner)) yield return wait;
                    yield return new Until("the excluded member started its queued waypoints", () =>
                    {
                        var order = ReadRegressionOrder(rider.Id, rider.Global);
                        return order.Position != rider.Start &&
                            (NearQueueWaypoint(order.Target, rider.Rally) || NearQueueWaypoint(order.Target, rider.RallyLast));
                    });
                    // SelectAndEnqueue reselects the group, which moves it into a new native tribe (run 11:
                    // 495 -> 487); the patrol phase must observe the tribe the click actually commands.
                    lock (HuntSteps.Engine())
                    {
                        tribe = RegressionTribe(actors[0].Id);
                        tribeGlobal = ReadPatrolTribe(tribe)?.Global ?? 0;
                        Runner.Require(tribe > 0 && tribeGlobal != 0 && actors.All(actor => RegressionTribe(actor.Id) == tribe),
                            $"the queued group is not one live tribe after the reselection: {DescribeGroupActors(actors)}");
                    }
                    AcceptLog.Info($"PATHFINDING_PATROL_RETRIBE case={label} tribe={tribe}/{tribeGlobal}");
                }
                else if (excluded.Count > 0)
                {
                    lock (HuntSteps.Engine())
                    {
                        if (previous == "far-move")
                        {
                            watch.FarTarget = FindPatrolFarTile(excluded[0].Start, homeRegion);
                            foreach (var actor in excluded) actor.Rally = watch.FarTarget;
                        }
                        foreach (var actor in excluded) MoveRegressionActor(actor.Id, actor.Rally);
                    }
                    yield return new Until("excluded members hold their own live Move before the patrol", () =>
                        excluded.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                    foreach (var actor in excluded) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                    AcceptLog.Info($"PATHFINDING_PATROL_PREVIOUS case={label} previous={previous} far={watch.FarTarget} " +
                        $"excluded={DescribeGroupActors(excluded)}");
                }

                // The tested player order.
                logMark = AcceptLog.Position;
                phase = watch.Begin(label, tribe, tribeGlobal, target.Tile, home, target.Surface);
                foreach (Wait wait in IssueHudPatrol(watch, phase, target.Tile)) yield return wait;
                if (phase.Result != 1) problems.Add($"patrol order result {phase.Result}");
                if (phase.Before == null || phase.After == null) problems.Add($"order snapshots missing before={phase.Before} after={phase.After}");
                else if (phase.After.Mode != (short)TribePatrolMode.PatrolInfinite || phase.After.Count != 2 ||
                    phase.After.Points[1] != target.Tile || !home(phase.After.Points[0].X, phase.After.Points[0].Y))
                    problems.Add($"patrol tribe did not store the HUD patrol (point 0 on the start surface, point 1 the click): {phase.After}");
                if (AcceptLog.Count(logMark, new Regex(PatrolSplitUnavailable)) != 0) problems.Add($"{PatrolSplitUnavailable} logged");
                if (excluded.Count == 0)
                {
                    // Control: no split, Vanilla patrol of the whole group in its own tribe.
                    if (phase.SplitTribe != 0)
                        problems.Add($"all-capable patrol split: split={phase.SplitTribe} created=[{string.Join(" ", phase.Created)}]");
                    string membership = PatrolMembership(tribe, capable);
                    if (membership != null) problems.Add("control membership: " + membership);
                }
                else
                {
                    if (phase.SplitTribe == 0 || phase.Split == null)
                        problems.Add($"excluded members did not move into one new tribe: tribes=[{string.Join(",", excluded.Select(actor => RegressionTribe(actor.Id)))}]");
                    else
                    {
                        if (!phase.Created.Any(created => created.Tribe == phase.SplitTribe && created.Player == owner))
                            problems.Add($"split tribe creation: split={phase.SplitTribe} created=[{string.Join(" ", phase.Created)}]");
                        if (phase.Split.Owner != owner) problems.Add($"split tribe owner {phase.Split.Owner}");
                        // 11DB40 copy: every order field equals the patrol tribe's record before the order.
                        if (!phase.Split.SameOrder(phase.Before))
                            problems.Add($"split tribe order fields differ from the previous order: before=[{phase.Before}] split=[{phase.Split}]");
                        string splitMembers = PatrolMembership(phase.SplitTribe, excluded);
                        if (splitMembers != null) problems.Add("split membership: " + splitMembers);
                    }
                    string patrolMembers = PatrolMembership(tribe, capable);
                    if (patrolMembers != null) problems.Add("patrol membership: " + patrolMembers);
                    int selectTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    yield return new Until("only the patrolling members stay selected", () =>
                        PatrolSelectionIs(capable, excluded) || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= selectTick + 60);
                    if (!PatrolSelectionIs(capable, excluded)) problems.Add($"selection after the split: {DescribePatrolSelection(actors)}");
                    if (previous == "move" || previous == "far-move")
                        foreach (var actor in excluded)
                        {
                            var after = ReadRegressionOrder(actor.Id, actor.Global);
                            if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder)
                                problems.Add($"excluded {actor.Id} order changed {actor.Before} -> {after}");
                        }
                }
                AcceptLog.Info($"PATHFINDING_PATROL_SPLIT_STATE case={label} patrol=[{ReadPatrolTribeLocked(tribe)}] " +
                    $"split=[{ReadPatrolTribeLocked(phase.SplitTribe)}] selection={DescribePatrolSelection(actors)}");

                int orderTick = phase.PostTick, lastLog = orderTick;
                bool holding = false;
                try
                {
                    yield return new Until($"the patrol advanced {legs} legs", () =>
                    {
                        int now = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                        int changes;
                        lock (HuntSteps.Engine()) changes = phase.Changes.Count;
                        if (shiftLegs && !holding && changes >= 1)
                        {
                            // S6: hold Shift while the following legs become due. The old capture needed the
                            // patrolling tribe to be the local selection; otherwise the case proves nothing.
                            Runner.Require(PatrolSelectionIs(capable, excluded), $"test precondition: the patrolling group is not selected: {DescribePatrolSelection(actors)}");
                            EnsurePatrolShiftHold();
                            lock (HuntSteps.Engine()) phase.ShiftHeld = true;
                            Volatile.Write(ref patrolShiftHeld, true);
                            holding = true;
                            AcceptLog.Info($"PATHFINDING_PATROL_SHIFT_HOLD case={label} tick={now} cohorts={watch.CohortCount}");
                        }
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_PATROL_PROGRESS case={label} tick={now - orderTick} legs={changes}/{legs} " +
                                $"shift={EditorDirector.instance?.shiftPressed} cohorts={watch.CohortCount} patrol=[{ReadPatrolTribeLocked(tribe)}] " +
                                $"split=[{ReadPatrolTribeLocked(phase.SplitTribe)}] members={DescribeGroupActors(actors)}");
                        }
                        return changes >= legs || now >= orderTick + deadline;
                    });
                    int legsTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    yield return new Until("the members reached the destination of the last observed leg", () =>
                        watch.MissingAtCurrentDestination() == null || Volatile.Read(ref UiAcceptancePlugin.Ticks) >= Math.Max(legsTick + 1500, orderTick + deadline));
                }
                finally
                {
                    if (holding)
                    {
                        Volatile.Write(ref patrolShiftHeld, false);
                        lock (HuntSteps.Engine()) phase.ShiftHeld = false;
                        AcceptLog.Info($"PATHFINDING_PATROL_SHIFT_RELEASE case={label} heldLegs={phase.HeldLegs} maxCohorts={phase.MaxCohortsWhileHeld}");
                    }
                }

                lock (HuntSteps.Engine())
                {
                    if (phase.Changes.Count < legs) problems.Add($"only {phase.Changes.Count}/{legs} patrol legs within {deadline} ticks");
                    foreach (var arrival in phase.Arrivals.Where(entry => entry.Missing.Length > 0))
                        problems.Add($"leg {arrival.Leg} advanced although members never reached destination {arrival.Destination} " +
                            $"{phase.Points[arrival.Destination & 1]}: [{arrival.Missing}]");
                    var rejected = phase.Legs.Where(leg => leg.Tribe == tribe && leg.Result != 1).ToList();
                    if (rejected.Count > 0) problems.Add($"native rejected patrol legs: [{string.Join(" ", rejected.Select(leg => $"{leg.Tile}@{leg.Tick}"))}]");
                    if (phase.Legs.Count(leg => leg.Tribe == tribe) < Math.Min(phase.Changes.Count, legs))
                        problems.Add($"{phase.Legs.Count(leg => leg.Tribe == tribe)} leg orders for {phase.Changes.Count} index changes");
                }
                string last = watch.MissingAtCurrentDestination();
                if (last != null) problems.Add("last leg without arrival at " + last);
                var onTarget = excluded.Where(actor => actor.OnTarget != 0).Select(actor => actor.Id).ToList();
                if (onTarget.Count > 0) problems.Add($"excluded members reached the patrol target surface: [{string.Join(",", onTarget)}]");
                if (shiftLegs)
                {
                    if (phase.HeldLegs < legs - 1) problems.Add($"only {phase.HeldLegs} patrol legs executed while Shift was held");
                    if (phase.MaxCohortsWhileHeld != 0) problems.Add($"a Shift queue entry existed while legs ran with Shift held (max cohorts {phase.MaxCohortsWhileHeld})");
                    if (watch.CohortCount != 0) problems.Add($"Shift queue not empty after the held legs ({watch.CohortCount})");
                }
                if (previous == "far-move" && excluded.Count > 0 && !phase.AnyExcludedBusyAtFirstLeg)
                    problems.Add($"test precondition: no excluded member was still busy when the first leg advanced: [{phase.BusyAtFirstLeg}]");
                if (previous == "patrol" && excluded.Count > 0)
                {
                    if (phase.SplitChanges.Count == 0) problems.Add("the split tribe did not continue its inherited patrol (no index change)");
                    var away = excluded.Where(actor => !home(PatrolActorTile(actor.Id, actor.Global).X, PatrolActorTile(actor.Id, actor.Global).Y))
                        .Select(actor => actor.Id).ToList();
                    if (away.Count > 0) problems.Add($"excluded members left the start surface during the inherited patrol: [{string.Join(",", away)}]");
                }
                if (queued != null)
                {
                    var rider = excluded[0];
                    int queueTick = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    yield return new Until("the excluded member completed its preserved queue", () =>
                        Volatile.Read(ref lastPosts) > 0 && queued.Finished && NearQueueWaypoint(ReadRegressionOrder(rider.Id, rider.Global).Position, rider.RallyLast) ||
                        Volatile.Read(ref UiAcceptancePlugin.Ticks) >= queueTick + 4000);
                    if (lastPosts != 1 || lastBeforeOrder != 0 || !queued.Finished)
                        problems.Add($"excluded queue: last waypoint posts={lastPosts} beforeOrder={lastBeforeOrder} finished={queued.Finished}");
                    if (capableToRally != 0) problems.Add($"patrolling members still executed the replaced queue ({capableToRally} moves)");
                }
                if (AcceptLog.Count(logMark, new Regex(PatrolSplitUnavailable)) != 0) problems.Add($"{PatrolSplitUnavailable} logged during the patrol");
                finished = true;
                if (keep && problems.Count == 0)
                {
                    patrolKept = new KeptPatrol
                    {
                        Actors = actors, Capable = capable, Excluded = excluded, Previous = previous,
                        Tribe = tribe, TribeGlobal = tribeGlobal, SplitTribe = phase.SplitTribe, SplitGlobal = phase.SplitGlobal,
                        Surfaces = phase.Surfaces, Points = phase.Points
                    };
                    kept = true;
                }
                Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
            }
            finally
            {
                Volatile.Write(ref patrolShiftHeld, false);
                queueMoves?.Dispose();
                queued?.Dispose();
                watch?.Dispose();
                AcceptLog.Info($"PATHFINDING_PATROL_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} kept={kept} " +
                    $"legs={phase?.Changes.Count ?? 0} legChanges=[{string.Join(" ", phase?.Changes ?? new List<(int, int, int)>())}] " +
                    $"splitChanges=[{string.Join(" ", phase?.SplitChanges ?? new List<(int, int, int)>())}] heldLegs={phase?.HeldLegs ?? 0} " +
                    $"problems=[{string.Join("; ", problems)}] members={DescribeGroupActors(actors)}");
                if (!kept) ReleaseRegressionActors(actors.Select(actor => (actor.Id, actor.Global)).ToArray());
            }
            if (!kept)
                foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
        }

        private static PatrolTribeState ReadPatrolTribeLocked(int id)
        {
            if (id <= 0) return null;
            lock (HuntSteps.Engine()) return ReadPatrolTribe(id);
        }

        private static string PatrolSavePath()
        {
            // Runners that label runs by name (e.g. the group series, whose saves folder is snapshotted and
            // restored) get a run-unique name from the label and this game process; the caller still refuses
            // an existing file, so no foreign save is ever overwritten.
            if (!Guid.TryParseExact(AcceptLog.RunId, "N", out Guid id) || id == Guid.Empty)
            {
                Runner.Require(!string.IsNullOrEmpty(AcceptLog.RunId) && AcceptLog.RunId != "none",
                    "the test runner must label the run to own its save");
                using (var md5 = System.Security.Cryptography.MD5.Create())
                    id = new Guid(md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(AcceptLog.RunId + "|" +
                        System.Diagnostics.Process.GetCurrentProcess().StartTime.Ticks)));
            }
            return Path.Combine(ConfigSettings.GetSavesPath(), "SerpAcceptance-" + id.ToString("N") + ".sav");
        }

        // Saves the world with the kept split patrol; only the run's own SerpAcceptance-<RunId>.sav.
        private static IEnumerable<Wait> GroupPatrolSave(Step step)
        {
            var kept = patrolKept ?? throw new StepFailure("no kept patrol fixture (PathfindingGroupPatrol.Patrol ... keep)");
            string path = PatrolSavePath();
            Runner.Require(!File.Exists(path), "the fixture save already exists");
            yield return new Until("game safe to save", () => Director.instance.SafeToSave());
            lock (HuntSteps.Engine())
            {
                kept.SavedPatrol = ReadPatrolTribe(kept.Tribe);
                kept.SavedSplit = ReadPatrolTribe(kept.SplitTribe);
                Runner.Require(kept.SavedPatrol?.Global == kept.TribeGlobal && (kept.SplitTribe == 0 || kept.SavedSplit?.Global == kept.SplitGlobal),
                    "the kept patrol tribes changed before the save");
            }
            var screen = CameraControls2D.instance.getScreenXYForSaveCentring(1, 1);
            int centreX = -1, centreY = -1;
            GameMap.instance.getRotationCentre(ref centreX, ref centreY);
            Runner.Require(EngineInterface.SaveSaveGame(path, screen.x, screen.y, centreX, centreY, false, false, false),
                "the game rejected the patrol fixture save");
            yield return new Until("patrol fixture save written", () => File.Exists(path) && new FileInfo(path).Length > 0);
            patrolSavePath = path;
            AcceptLog.Info($"PATHFINDING_PATROL_SAVED path={path} patrol=[{kept.SavedPatrol}] split=[{kept.SavedSplit}] " +
                $"members={DescribeGroupActors(kept.Actors)}");
        }

        private static IEnumerable<Wait> GroupPatrolReload(Step step)
        {
            Runner.Require(patrolKept != null && patrolSavePath != null && File.Exists(patrolSavePath), "no saved patrol fixture");
            long before = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            foreach (Wait wait in GameSteps.LoadSave(new Step { Id = step.Id + "-native", Args = new[] { patrolSavePath } })) yield return wait;
            Runner.Require(Interlocked.Read(ref UiAcceptancePlugin.StartedSession) != before, "the reload did not start a new mission session");
        }

        // args: [legs, default 2]. Same tribe identities, members and stored route; the patrol and the
        // inherited patrol of the split tribe both continue after the reload.
        private static IEnumerable<Wait> GroupPatrolVerifyReloaded(Step step)
        {
            var kept = patrolKept ?? throw new StepFailure("no kept patrol fixture");
            int legs = step.Int(0, 2);
            var problems = new List<string>();
            bool finished = false;
            PatrolWatch watch = null;
            PatrolPhase phase = null;
            long logMark = AcceptLog.Position;
            try
            {
                lock (HuntSteps.Engine())
                {
                    foreach (var actor in kept.Actors)
                        if (!IsRegressionActorAlive(actor.Id, actor.Global)) problems.Add($"member {actor.Id}/{actor.Global} missing after the reload");
                    var patrol = ReadPatrolTribe(kept.Tribe);
                    var split = ReadPatrolTribe(kept.SplitTribe);
                    if (patrol?.Global != kept.TribeGlobal || !patrol.SameRoute(kept.SavedPatrol))
                        problems.Add($"patrol tribe after the reload [{patrol}] differs from the save [{kept.SavedPatrol}]");
                    if (kept.SplitTribe != 0 && (split?.Global != kept.SplitGlobal || !split.SameRoute(kept.SavedSplit)))
                        problems.Add($"split tribe after the reload [{split}] differs from the save [{kept.SavedSplit}]");
                    AcceptLog.Info($"PATHFINDING_PATROL_RELOADED patrol=[{patrol}] split=[{split}] members={DescribeGroupActors(kept.Actors)}");
                }
                Runner.Require(problems.Count == 0, string.Join("; ", problems));
                string membership = PatrolMembership(kept.Tribe, kept.Capable);
                if (membership != null) problems.Add("patrol membership after the reload: " + membership);
                if (kept.SplitTribe != 0)
                {
                    membership = PatrolMembership(kept.SplitTribe, kept.Excluded);
                    if (membership != null) problems.Add("split membership after the reload: " + membership);
                }
                Runner.Require(problems.Count == 0, string.Join("; ", problems));
                watch = new PatrolWatch(kept.Actors, null);
                phase = watch.Resume(kept);
                int start = Volatile.Read(ref UiAcceptancePlugin.Ticks), lastLog = start;
                yield return new Until($"both patrols advance after the reload ({legs} legs)", () =>
                {
                    int now = Volatile.Read(ref UiAcceptancePlugin.Ticks);
                    int changes, splitChanges;
                    lock (HuntSteps.Engine()) { changes = phase.Changes.Count; splitChanges = phase.SplitChanges.Count; }
                    if (now - lastLog >= 500)
                    {
                        lastLog = now;
                        AcceptLog.Info($"PATHFINDING_PATROL_RELOAD_PROGRESS tick={now - start} legs={changes}/{legs} splitLegs={splitChanges} " +
                            $"patrol=[{ReadPatrolTribeLocked(kept.Tribe)}] split=[{ReadPatrolTribeLocked(kept.SplitTribe)}]");
                    }
                    bool splitDone = kept.Previous != "patrol" || splitChanges > 0;
                    return changes >= legs && splitDone || now >= start + 20000;
                });
                lock (HuntSteps.Engine())
                {
                    if (phase.Changes.Count < legs) problems.Add($"only {phase.Changes.Count}/{legs} patrol legs after the reload");
                    // Members stand on or walk to the running leg's destination at the reload, so every change shows arrival.
                    foreach (var arrival in phase.Arrivals.Where(entry => entry.Missing.Length > 0))
                        problems.Add($"reloaded leg {arrival.Leg} advanced although members never reached destination {arrival.Destination}: [{arrival.Missing}]");
                    if (kept.Previous == "patrol" && phase.SplitChanges.Count == 0)
                        problems.Add("the split tribe's inherited patrol did not continue after the reload");
                }
                if (AcceptLog.Count(logMark, new Regex(PatrolSplitUnavailable)) != 0) problems.Add($"{PatrolSplitUnavailable} logged");
                finished = true;
                Runner.Require(problems.Count == 0, string.Join("; ", problems));
            }
            finally
            {
                watch?.Dispose();
                AcceptLog.Info($"PATHFINDING_PATROL_RELOAD_RESULT finished={finished} pass={finished && problems.Count == 0} " +
                    $"legChanges=[{string.Join(" ", phase?.Changes ?? new List<(int, int, int)>())}] " +
                    $"splitChanges=[{string.Join(" ", phase?.SplitChanges ?? new List<(int, int, int)>())}] problems=[{string.Join("; ", problems)}] " +
                    $"members={DescribeGroupActors(kept.Actors)}");
                ReleaseRegressionActors(kept.Actors.Select(actor => (actor.Id, actor.Global)).ToArray());
                patrolKept = null;
            }
            foreach (Wait wait in RemoveGroupActors(kept.Actors)) yield return wait;
        }

        // Shift held for the S6 case: EditorDirector.Update rewrites shiftPressed from the real keyboard every
        // frame, unlocked against the simulation thread. The transpiler ORs the held state into that single
        // store, so the queue runtime's IsShiftPressed() sees Shift without a racing second write.
        private static bool patrolShiftHeld, patrolShiftPatched, patrolShiftApplied;
        private static readonly FieldInfo DirectorShiftPressed = AccessTools.Field(typeof(EditorDirector), nameof(EditorDirector.shiftPressed));
        private static MethodInfo DirectorUpdate => AccessTools.Method(typeof(EditorDirector), "Update");

        private static void EnsurePatrolShiftHold()
        {
            if (!patrolShiftPatched)
            {
                patrolShiftPatched = true;
                // Validate the original IL first so a changed game fails here instead of silently not holding Shift.
                InsertPatrolShiftHold(PatchProcessor.GetOriginalInstructions(DirectorUpdate));
                UiAcceptancePlugin.Harmony.Patch(DirectorUpdate,
                    transpiler: new HarmonyMethod(typeof(PathfindingHoverSteps), nameof(TranspilePatrolShiftHold)));
            }
            Runner.Require(Volatile.Read(ref patrolShiftApplied), "the Shift hold transpiler is not installed (see the Patching error in the log)");
        }

        private static IEnumerable<CodeInstruction> TranspilePatrolShiftHold(IEnumerable<CodeInstruction> instructions) =>
            SafeTranspiler.Run(UiAcceptancePlugin.Guid, "patrol-shift-hold", instructions, InsertPatrolShiftHold, UiAcceptancePlugin.Log,
                applied => Volatile.Write(ref patrolShiftApplied, applied));

        private static List<CodeInstruction> InsertPatrolShiftHold(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var sites = Enumerable.Range(0, code.Count)
                .Where(i => code[i].opcode == OpCodes.Stfld && Equals(code[i].operand, DirectorShiftPressed)).ToList();
            if (sites.Count != 1)
                throw new InvalidOperationException($"EditorDirector.Update has {sites.Count} shiftPressed stores, expected 1");
            var hold = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PathfindingHoverSteps), nameof(PatrolShiftForUpdate)));
            // The `a || b` value reaches the store through a branch label; the call must take it over.
            hold.MoveLabelsFrom(code[sites[0]]);
            code.Insert(sites[0], hold);
            return code;
        }

        private static bool PatrolShiftForUpdate(bool pressed) => pressed || Volatile.Read(ref patrolShiftHeld);
    }
}
