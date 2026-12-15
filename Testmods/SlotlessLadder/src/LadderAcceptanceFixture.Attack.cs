using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Automation;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace SlotlessLadder
{
    internal sealed partial class LadderAcceptanceFixture
    {
        private const int MovingDefenderEnd = 14;
        private const int SplitDefenderEnd = 16;
        // The native AttackUnit predictor at 0x118310 reads the target's active packed route only in state 2.
        private const int ActivePackedRoute = 2;
        private bool movingAttackTarget;
        private IntPtr waypointModule;

        internal static IEnumerable<AutomationStep> CreateWaypointAttackSteps(Action<string> note, IntPtr module) =>
            new LadderAcceptanceFixture(expectSlotless: true, note) { waypointModule = module }.AttackUnitSteps(true);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void AppendWaypoint(IntPtr manager, int tribe, ushort x, ushort y, int index, short mode);

        private IEnumerable<AutomationWait> VerifyWaypointWrite(AutomationRun run)
        {
            Require(waypointModule != IntPtr.Zero, "missing native module for the waypoint fixture");
            VerifySharedNativeHooks();
            note(run.InSimulation(run.CurrentMission, VerifyWaypointWriteInSimulation));
            yield break;
        }

        private void VerifySharedNativeHooks()
        {
            // The control run uses the installed APIShared from before the migration.
            if (Type.GetType("APIShared.Units.NativePlayerCommands, APIShared") == null) return;
            var api = Type.GetType("Pathfinding.UnitCommands.UnitCommandPathAPI, Pathfinding", throwOnError: true);
            var runtime = api.GetProperty("Runtime", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
            Require(runtime != null, "Pathfinding's native command runtime is unavailable");
            foreach (string field in new[] { "sharedCursorMove", "sharedPlayerMove", "sharedTarget",
                "sharedAppend", "sharedPathBuilder", "sharedPathReconstruction" })
            {
                object registration = runtime.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(runtime);
                Require(registration != null &&
                    Equals(registration.GetType().GetProperty("IsIntact")?.GetValue(registration), true) &&
                    Equals(registration.GetType().GetField("Enabled", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(registration), true),
                    "Pathfinding's shared native registration is inactive: " + field);
            }
            note("SHARED_NATIVE_ENTRIES active=6 intact=6");
        }

        private unsafe string VerifyWaypointWriteInSimulation()
        {
            int group = AssignTribe(knight);
            if (!Tribes.TryGetTribeById(group, out GameTribe* tribe) || tribe == null)
                throw new InvalidOperationException("could not read the waypoint fixture group");
            ushort x = (ushort)(wallX - 6), y = (ushort)(wallY + 2);
            Require(Region(Tile(x, y)) == groundRegion && tribe->r_CurrentPatrolPoints == 0,
                "waypoint fixture needs empty state and a dry target on the approach");
            // Audited 11C3A0 entry, called with the same six arguments as Chore 71.
            var append = Marshal.GetDelegateForFunctionPointer<AppendWaypoint>(waypointModule + 0x11C3A0);
            ushort savedX = tribe->r_PatrolPoint1TileX, savedY = tribe->r_PatrolPoint1TileY;
            var savedMode = tribe->r_PatrolMode;
            try
            {
                append((IntPtr)Tribes.GetTribeManager().Pointer, group, x, y, 0, (short)TribePatrolMode.PatrolInfinite);
                Require(tribe->r_PatrolMode == TribePatrolMode.PatrolInfinite && tribe->r_CurrentPatrolPoints == 1 &&
                    tribe->r_PatrolPoint1TileX == x && tribe->r_PatrolPoint1TileY == y,
                    "the native waypoint did not write the expected mode, count and coordinates");
                return $"WAYPOINT_WRITE point={x},{y} count={tribe->r_CurrentPatrolPoints} mode={tribe->r_PatrolMode}";
            }
            finally
            {
                tribe->r_PatrolPoint1TileX = savedX;
                tribe->r_PatrolPoint1TileY = savedY;
                tribe->r_CurrentPatrolPoints = 0;
                tribe->r_PatrolMode = savedMode;
            }
        }

        internal static IEnumerable<AutomationStep> CreateAttackUnitSteps(Action<string> note) =>
            new LadderAcceptanceFixture(expectSlotless: true, note).AttackUnitSteps();

        internal static IEnumerable<AutomationStep> CreateMovingAttackSteps(Action<string> note, bool expectSlotless) =>
            new LadderAcceptanceFixture(expectSlotless, note) { movingAttackTarget = true }.AttackUnitSteps();

        internal static IEnumerable<AutomationStep> CreateMovingAttackGroupSteps(Action<string> note) =>
            new LadderAcceptanceFixture(expectSlotless: true, note, testClimbingGroup: true)
            { movingAttackTarget = true }.AttackUnitSteps();

        private IEnumerable<AutomationStep> AttackUnitSteps(bool verifyWaypoint = false)
        {
            yield return new AutomationStep("AttackUnit fixed skirmish", TimeSpan.FromSeconds(120), Start);
            yield return new AutomationStep("AttackUnit wall and portal baseline", TimeSpan.FromSeconds(45), Prepare, true);
            if (verifyWaypoint)
                yield return new AutomationStep("native waypoint writes the exact point, count and mode",
                    TimeSpan.FromSeconds(15), VerifyWaypointWrite, true);
            yield return new AutomationStep("AttackUnit installs the ladder", TimeSpan.FromSeconds(65), Install, true);
            yield return new AutomationStep("one enemy-unit click causes climbing and melee contact",
                TimeSpan.FromSeconds(95), AttackEnemyOnWall, true);
        }

        private IEnumerable<AutomationWait> AttackEnemyOnWall(AutomationRun run)
        {
            var mission = run.CurrentMission;
            int x = wallX, y = wallY + 3;
            var defender = run.InSimulation(mission, () =>
            {
                Require(before.Length == 0 && SlotlessLadderGeometry.TryReadInstalled(ladder.Id, ladder.GlobalId, out var geometry) &&
                    geometry.Crest != Destination && geometry.CrestComponent == Region(Destination) &&
                    (Tiles.GetTilePropertyFlag(Destination) & TilePropertyFlag.IsWall) != 0,
                    "the opponent must stand on a clear crown tile beyond the ladder exit");
                if (movingAttackTarget)
                    Require(Enumerable.Range(y, (testClimbingGroup ? SplitDefenderEnd : MovingDefenderEnd) - 2)
                        .All(row => IsDefenderCrown(Tile(x, row))),
                        "every tile of the defender's route must remain on the same normal crest");
                return Spawn(opponent, eChimps.CHIMP_TYPE_SWORDSMAN, x, y);
            });
            yield return AutomationWait.Until("the original enemy unit is live on the selected crown tile", () =>
                run.InSimulation(mission, () =>
                {
                    var state = Read(defender);
                    return state.Live && state.Tile == Destination && state.Region == crownRegion;
                }));
            var (defenderTribe, initialHealth, portals) = run.InSimulation(mission, () =>
            {
                int group = AssignTribe(defender);
                var records = ReadPortals();
                Require(records.Length == (expectSlotless ? 0 : 1), "unexpected number of native portals before the click");
                return (group, ReadAttackHealth(defender), records);
            });
            Require(initialHealth > 0, "could not read the wall defender's health");

            var player = GamePlayerManagerAPI.Instance;
            var attackers = testClimbingGroup ? new[] { spearman, secondSpearman } : new[] { spearman };
            Require(player.SetSelectedChimps(attackers.Select(actor => actor.Id).ToList()), "attacking spearman selection refused");
            player.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x, movingAttackTarget ? wallY + 9 : y));
            var entries = new Observation[attackers.Length];
            var exits = new Observation[attackers.Length];
            var assigned = new bool[attackers.Length];
            int overlapTick = 0, splitReissueTick = 0, splitDeferredTick = 0, splitMoveTick = 0, splitRouteTick = 0, hitter = -1;
            int tribe = 0, primaryPre = 0, primaryPost = 0, reissues = 0, deferred = 0;
            int receivedTile = 0, receiptTick = 0, defenderAtContact = 0, defenderRouteIndex = 0, defenderRouteLength = 0;
            long result = 0;
            string otherOrder = null;
            uint beforeContact = 0, hurtFrom = 0, hurtTo = 0;
            bool exactSelectionAtReceipt = false;
            Observation contact = default;
            int ReadAttackSelection() => testClimbingGroup
                ? TryReadSelectedTribe(secondSpearman, eChimps.CHIMP_TYPE_SPEARMAN)
                : ReadSelectedAttackerTribe(spearman);

            void RecordSplitReissue(bool wasDeferred, long nativeResult)
            {
                if (!testClimbingGroup || (wasDeferred ? splitDeferredTick : splitReissueTick) != 0)
                    return;
                var first = Read(spearman);
                var second = Read(secondSpearman);
                if (!(first.Live && second.Live &&
                    (first.Climbing && !second.Climbing && second.Region == crownRegion ||
                     second.Climbing && !first.Climbing && first.Region == crownRegion)))
                    return;
                if (wasDeferred)
                    splitDeferredTick = first.Tick;
                else
                    splitReissueTick = first.Tick;
                note($"MOVING_ATTACK_GROUP_SPLIT_REISSUE deferred={wasDeferred} result={nativeResult} " +
                    $"defenderTile={Read(defender).Tile} first={spearman}({first}) second={secondSpearman}({second})");
            }
            using var orders = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (tribe == 0 || args.TribeId != tribe)
                    return;
                if (args.AICommand != TribeAICommand.AttackUnit || args.TargetValue1 != defender.Id ||
                    unchecked((uint)args.TargetValue2) != defender.GlobalId)
                {
                    if (args.Phase == EventHookPhase.Pre)
                        otherOrder = $"{args.AICommand} {args.TargetValue1}/{unchecked((uint)args.TargetValue2)}";
                    return;
                }
                if (args.a6 == 0)
                {
                    if (args.Phase == EventHookPhase.Pre)
                    {
                        primaryPre++;
                        exactSelectionAtReceipt = !testClimbingGroup || ReadAttackSelection() == args.TribeId;
                        var target = Read(defender);
                        receivedTile = target.Tile;
                        receiptTick = target.Tick;
                        if (movingAttackTarget)
                            (defenderRouteIndex, defenderRouteLength) = ReadDefenderRoute(defender);
                    }
                    else if (args.Phase == EventHookPhase.Post)
                    {
                        primaryPost++;
                        result = args.ReturnValue;
                    }
                }
                else if (args.a6 == 1 && args.Phase == EventHookPhase.Pre && args.SkipOriginalFunction && movingAttackTarget)
                {
                    if (++deferred == 1)
                        note($"MOVING_ATTACK_DEFERRED actor={spearman} defender={defender} " +
                            $"defenderTile={Read(defender).Tile} {Read(spearman)}");
                    RecordSplitReissue(wasDeferred: true, args.ReturnValue);
                }
                else if (args.a6 == 1 && args.Phase == EventHookPhase.Post)
                {
                    if (++reissues == 1 && movingAttackTarget)
                        note($"MOVING_ATTACK_REISSUE slotless={expectSlotless} actor={spearman} defender={defender} " +
                            $"defenderTile={Read(defender).Tile} result={args.ReturnValue} {Read(spearman)}");
                    RecordSplitReissue(wasDeferred: false, args.ReturnValue);
                }
            });
            using var melee = UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
            {
                if (primaryPost == 0 || args.DamagedUnitId != defender.Id || contact.Live)
                    return;
                int index = args.AttackingUnitId == spearman.Id ? 0 :
                    testClimbingGroup && args.AttackingUnitId == secondSpearman.Id ? 1 : -1;
                if (index < 0 || !SameLiveActor(attackers[index]))
                    return;
                if (args.Phase == EventHookPhase.Pre)
                {
                    var attacker = Read(attackers[index]);
                    var target = Read(defender);
                    assigned[index] |= HasExactAttackAssignment(attackers[index], defender);
                    bool targetReached = movingAttackTarget
                        ? target.Live && IsDefenderCrown(target.Tile) && target.Tile != receivedTile
                        : target.Tile == Destination;
                    beforeContact = entries[index].Live && !attacker.Climbing && attacker.Region == crownRegion &&
                        targetReached ? ReadAttackHealth(defender) : 0;
                    if (beforeContact != 0)
                        defenderAtContact = target.Tile;
                }
                else if (args.Phase == EventHookPhase.Post && beforeContact != 0)
                {
                    if (TryReadAttackHealth(defender, out uint health) && health < beforeContact)
                    {
                        hurtFrom = beforeContact;
                        hurtTo = health;
                        hitter = index;
                        contact = Read(attackers[index]);
                    }
                    beforeContact = 0;
                }
            });

            using (var input = new LadderMapInput(x, y, defender.Id, defender.GlobalId, followUnit: movingAttackTarget))
            {
                yield return AutomationWait.Until("native hover identifies the actual enemy and selected attackers", () =>
                    run.InSimulation(mission, () =>
                    {
                        Require(Read(defender).Live && Read(defender).Tile == Destination,
                            "the defender left its controlled target tile before the click");
                        tribe = ReadAttackSelection();
                        if (tribe == 0 || !CursorMatches(x, y) || player.GetHoveredUnitId() != defender.Id)
                            return false;
                        SetHoldStance(tribe, spearman);
                        if (movingAttackTarget)
                        {
                            Require(Tribes.IssueMoveHereCommand(defenderTribe, wallX, wallY + MovingDefenderEnd),
                                "the defender's ordinary crest move was rejected");
                            return true;
                        }
                        input.Click();
                        return true;
                    }));
                if (movingAttackTarget)
                    yield return AutomationWait.Until("the original defender has moved and still has an active native packed route", () =>
                        run.InSimulation(mission, () =>
                        {
                            var target = Read(defender);
                            Require(target.Live && IsDefenderCrown(target.Tile) && target.Tile != Tile(x, wallY + MovingDefenderEnd),
                                $"the moving defender left the crest or reached its goal before the click: {target}");
                            var position = Tiles.GetTileVectorFromId(target.Tile);
                            var (index, length) = ReadDefenderRoute(defender);
                            if (target.Tile == Destination || length <= index ||
                                !CursorMatches(position.X, position.Y) || player.GetHoveredUnitId() != defender.Id)
                                return false;
                            Require(tribe == ReadAttackSelection(), "the local attacking selection changed while waiting on the defender");
                            input.Click();
                            return true;
                        }));
                yield return AutomationWait.Until("the single click reaches the native AttackUnit dispatcher", () =>
                    input.ClickConsumed && run.InSimulation(mission, () => primaryPost > 0 || otherOrder != null));
            }
            string clickMarker = movingAttackTarget ? "MOVING_ATTACK_CLICK" : "SLOTLESS_ATTACK_CLICK";
            var clicked = run.InSimulation(mission, () => receivedTile > 0 ? Tiles.GetTileVectorFromId(receivedTile) : default);
            note($"{clickMarker} tribe={tribe} actor={spearman} defender={defender} tile={clicked.X},{clicked.Y} " +
                $"native={primaryPre}/{primaryPost} result={result} other={otherOrder ?? "none"} hp={initialHealth}");
            Require(primaryPre == 1 && primaryPost == 1 && result == 1 && otherOrder == null && exactSelectionAtReceipt,
                "expected exactly one accepted AttackUnit with the original defender and attacking selection");
            if (testClimbingGroup)
                note($"MOVING_ATTACK_GROUP_SELECTION tribe={tribe} first={spearman} second={secondSpearman} " +
                    $"defender={defender} tick={receiptTick} exact={exactSelectionAtReceipt}");
            if (movingAttackTarget)
            {
                note($"MOVING_ATTACK_RECEIPT slotless={expectSlotless} actor={spearman} defender={defender} " +
                    $"spawn={Destination} receipt={receivedTile} route={defenderRouteIndex}/{defenderRouteLength} " +
                    $"portals={PortalsToString(portals)}");
                Require(receivedTile != Destination && defenderRouteLength > defenderRouteIndex &&
                    run.InSimulation(mission, () => IsDefenderCrown(receivedTile)),
                    "the exact target must already have changed tile and still be moving when AttackUnit reads its route");
            }

            yield return AutomationWait.Until("original attackers climb and the original defender takes real melee damage", () =>
                run.InSimulation(mission, () =>
                {
                    Require(ReadPortals().SequenceEqual(portals) && primaryPre == 1 && primaryPost == 1 && otherOrder == null,
                        "attack acquired a native portal or received another initial order");
                    var target = Read(defender);
                    Require(contact.Live || target.Live && (movingAttackTarget ? IsDefenderCrown(target.Tile) : target.Tile == Destination),
                        "the defender moved or disappeared before attributable attack damage");
                    int climbingNow = 0, onCrestNow = 0;
                    bool allExited = true;
                    for (int i = 0; i < attackers.Length; i++)
                    {
                        var actor = attackers[i];
                        var state = Read(actor);
                        Require(state.Live && (entries[i].Live || state.Region == groundRegion),
                            $"actor {actor} disappeared or left the approach before its observed climb: {state}");
                        assigned[i] |= HasExactAttackAssignment(actor, defender);
                        if (state.Climbing && state.Progress > 0)
                        {
                            climbingNow++;
                            if (!entries[i].Live)
                            {
                                bool validBinding = expectSlotless ? HasPrivateClimbBinding(actor) : NativeAttackBindingMatches(portals[0]);
                                Require(state.Tile == installedFoot && state.Region == groundRegion && validBinding,
                                    $"actor {actor} started an unexpected climb: {state}");
                                entries[i] = state;
                                if (movingAttackTarget)
                                    note($"MOVING_ATTACK_CLIMB slotless={expectSlotless} actor={actor} ladder={ladder} " +
                                        $"portals={PortalsToString(portals)} {state}");
                            }
                        }
                        if (!state.Climbing && state.Region == crownRegion)
                        {
                            onCrestNow++;
                            if (!exits[i].Live)
                            {
                                exits[i] = state;
                                if (movingAttackTarget)
                                    note($"MOVING_ATTACK_EXIT slotless={expectSlotless} actor={actor} " +
                                        $"defenderTile={target.Tile} assigned={assigned[i]} {state}");
                            }
                        }
                        allExited &= exits[i].Live;
                    }
                    if (testClimbingGroup && climbingNow == attackers.Length && overlapTick == 0)
                    {
                        overlapTick = target.Tick;
                        note($"MOVING_ATTACK_GROUP_OVERLAP tick={overlapTick} ladder={ladder} " +
                            $"first={spearman} entry={entries[0].Tick} second={secondSpearman} entry={entries[1].Tick}");
                    }
                    if (testClimbingGroup && onCrestNow == 1 && climbingNow == 1 && splitMoveTick == 0 && target.Live &&
                        IsDefenderCrown(target.Tile) && target.Tile != Tile(wallX, wallY + SplitDefenderEnd))
                    {
                        splitMoveTick = target.Tick;
                        int goalY = wallY + SplitDefenderEnd;
                        Require(IsDefenderCrown(Tile(wallX, goalY)) && SameLiveActor(defender),
                            "the original defender or the second crest goal is no longer available");
                        string previous = DescribeDefenderMove(defender);
                        long? moveResult = null;
                        using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                        {
                            if (args.Phase == EventHookPhase.Post && args.UnitId == defender.Id &&
                                args.TileX == wallX && args.TileY == goalY)
                                moveResult = args.ReturnValue;
                        }))
                            Units.MoveToTile(defender.Id, wallX, goalY);
                        note($"MOVING_ATTACK_GROUP_DEFENDER_MOVE tick={splitMoveTick} defender={defender} " +
                            $"request={wallX},{goalY} native={moveResult?.ToString() ?? "no-post"} " +
                            $"before=({previous}) after=({DescribeDefenderMove(defender)})");
                    }
                    if (splitMoveTick != 0 && splitRouteTick == 0 && target.Live)
                    {
                        var (index, length) = ReadDefenderRoute(defender, SplitDefenderEnd);
                        if (length > index)
                        {
                            splitRouteTick = target.Tick;
                            note($"MOVING_ATTACK_GROUP_DEFENDER_ROUTE tick={splitRouteTick} defender={defender} " +
                                DescribeDefenderMove(defender));
                        }
                    }
                    if (movingAttackTarget)
                        Require(contact.Live && allExited || Read(attackers[0]).Tick - receiptTick < 1600,
                            $"the moving attack did not finish: exits={exits.Count(item => item.Live)}/{attackers.Length} " +
                            $"contact={contact.Live} reissues={reissues} defender={target}");
                    return contact.Live && allExited;
                }));
            if (testClimbingGroup)
            {
                Require(overlapTick != 0 && deferred > 0 && splitMoveTick != 0 && splitRouteTick != 0 &&
                    splitReissueTick != 0 && splitDeferredTick == 0 &&
                    defenderAtContact == Tile(wallX, wallY + SplitDefenderEnd),
                    $"group continuation lacked its climbing or split witness: overlap={overlapTick} " +
                    $"deferred={deferred} defenderMove={splitMoveTick}/{splitRouteTick} " +
                    $"splitReissue={splitReissueTick}/{splitDeferredTick} defenderAtContact={defenderAtContact}");
            }
            Require(hitter >= 0 && assigned[hitter] && hurtFrom <= initialHealth && hurtTo < hurtFrom,
                $"the original exact unit attack or its attributable damage was not preserved: hp={hurtFrom}->{hurtTo}");
            if (movingAttackTarget)
                note($"MOVING_ATTACK_CONTACT slotless={expectSlotless} actor={attackers[hitter]} defender={defender} " +
                    $"defenderTiles={receivedTile}->{defenderAtContact} hp={hurtFrom}->{hurtTo} " +
                    $"reissues={reissues} deferred={deferred} portals={PortalsToString(portals)} {contact}");
            else
            {
                note($"SLOTLESS_ATTACK_CLIMB actor={spearman} ladder={ladder} portals=0 {entries[0]}");
                note($"SLOTLESS_ATTACK_CONTACT actor={spearman} defender={defender} hp={hurtFrom}->{hurtTo} " +
                    $"reissues={reissues} portals=0 {contact}");
            }
            if (testClimbingGroup)
                note($"MOVING_ATTACK_GROUP_RESULT first={spearman} climb={entries[0].Tick} exit={exits[0].Tick} " +
                    $"second={secondSpearman} climb={entries[1].Tick} exit={exits[1].Tick} overlapTick={overlapTick} " +
                    $"splitMoveTick={splitMoveTick} splitRouteTick={splitRouteTick} splitReissueTick={splitReissueTick} " +
                    $"splitDeferredTick={splitDeferredTick} " +
                    $"hitter={attackers[hitter]} contactTick={contact.Tick} portals={PortalsToString(portals)}");
        }

        private bool IsDefenderCrown(int tile)
        {
            if (Region(tile) != crownRegion || (Tiles.GetTilePropertyFlag(tile) & TilePropertyFlag.IsWall) == 0)
                return false;
            var position = Tiles.GetTileVectorFromId(tile);
            return position.X == wallX && position.Y >= wallY + 3 &&
                position.Y <= wallY + (testClimbingGroup ? SplitDefenderEnd : MovingDefenderEnd);
        }

        private unsafe (int Index, int Length) ReadDefenderRoute(Actor defender, int endOffset = MovingDefenderEnd)
        {
            if (!UnitAccess.TryGetById(defender.Id, out GameUnit* unit, out _) || unit->r_GlobalId != defender.GlobalId ||
                unit->r_PathPlanStateBitFlags != ActivePackedRoute || unit->r_TargetTilePositionX2 != wallX ||
                unit->r_TargetTilePositionY2 != wallY + endOffset)
                return default;
            return (unit->r_CurrentPathPlanIndex, unit->r_PathPlanLength);
        }

        private static unsafe string DescribeDefenderMove(Actor defender) =>
            UnitAccess.TryGetById(defender.Id, out GameUnit* unit, out _) && unit->r_GlobalId == defender.GlobalId
                ? $"tribe={unit->r_TribeId} current={unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY} " +
                    $"target={unit->r_TargetTilePositionX},{unit->r_TargetTilePositionY} " +
                    $"goal={unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2} " +
                    $"flags={unit->r_PathPlanStateBitFlags} route={unit->r_CurrentPathPlanIndex}/{unit->r_PathPlanLength}"
                : "original defender missing";

        private unsafe bool NativeAttackBindingMatches((int Slot, PathConnectionClass Class, uint Serial, int Subject, uint Identity) portal) =>
            portal.Class == PathConnectionClass.LadderClimb && portal.Subject == ladder.Id && portal.Identity == ladder.GlobalId &&
            UnitAccess.TryGetById(spearman.Id, out GameUnit* unit, out _) && unit->r_GlobalId == spearman.GlobalId &&
            unit->r_SelectedConnectionRecordId == portal.Slot && unit->r_SelectedConnectionRecordGlobalId == portal.Serial;

        private unsafe int ReadSelectedAttackerTribe(Actor attacker)
        {
            if (!LocalSelectionAPI.TryCapture(owner, out var selection) || selection.Count != 1 ||
                selection[0].UnitId != attacker.Id || !UnitAccess.TryGetById(attacker.Id, out GameUnit* unit, out _) ||
                unit->r_GlobalId != attacker.GlobalId || !UnitAccess.IsReallyAlive(unit) || unit->r_TribeId == 0 ||
                !Tribes.TryGetTribeById(unit->r_TribeId, out GameTribe* group) || group == null ||
                group->r_PlayerIdOwner != owner || group->r_UnitsInGroup != 1 || group->r_LeaderUnitId != attacker.Id)
                return 0;
            return unit->r_TribeId;
        }

        private static unsafe bool HasExactAttackAssignment(Actor attacker, Actor defender) =>
            UnitAccess.TryGetById(attacker.Id, out GameUnit* unit, out _) && unit->r_GlobalId == attacker.GlobalId &&
            unit->r_AI_LastIssuedTribeCommand == (int)TribeAICommand.AttackUnit &&
            unit->r_AI_ContextTargetUnitId == defender.Id && unit->r_AI_ContextTargetUnitGlobalId == defender.GlobalId;

        private static unsafe bool HasPrivateClimbBinding(Actor actor) =>
            UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) && unit->r_GlobalId == actor.GlobalId &&
            unit->r_SelectedConnectionRecordId == 0 && unit->r_SelectedConnectionRecordGlobalId != 0;

        private static uint ReadAttackHealth(Actor actor) => TryReadAttackHealth(actor, out uint health) ? health : 0;

        private static unsafe bool TryReadAttackHealth(Actor actor, out uint health)
        {
            health = 0;
            if (!UnitAccess.TryGetById(actor.Id, out GameUnit* unit, out _) || unit->r_GlobalId != actor.GlobalId)
                return false;
            health = unit->r_CurrentHealth;
            return true;
        }
    }
}
