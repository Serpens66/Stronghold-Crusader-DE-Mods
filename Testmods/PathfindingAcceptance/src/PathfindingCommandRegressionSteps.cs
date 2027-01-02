using APIShared;
using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static int regressionLadderId;
        private static uint regressionLadderGlobalId;

        private static void RegisterCommandRegressions()
        {
            Runner.Register("PathfindingRegression.ClosedWall", RegressionClosedWall);
            Runner.Register("PathfindingRegression.IsolateWallApproach", RegressionIsolateWallApproach);
            Runner.Register("PathfindingRegression.AttachLadder", RegressionAttachLadder);
            Runner.Register("PathfindingRegression.DetachLadder", RegressionDetachLadder);
            Runner.Register("PathfindingRegression.LadderMove", RegressionLadderMove);
            Runner.Register("PathfindingRegression.AttackUnitBehindWall", RegressionAttackUnitBehindWall);
            Runner.Register("PathfindingRegression.AttackBuildingBehindWall", RegressionAttackBuildingBehindWall);
            Runner.Register("PathfindingRegression.LadderAttack", RegressionLadderAttack);
            Runner.Register("PathfindingRegression.PrepareLadderBuildingAttack", PrepareLadderBuildingAttack);
            Runner.Register("PathfindingRegression.LadderBuildingAttack", RegressionLadderBuildingAttack);
            Runner.Register("PathfindingRegression.MeasureMoatLadderAttack", MeasureMoatLadderAttack);
            Runner.Register("PathfindingRegression.ShiftAfterBlockedBuildingAttack", ShiftAfterBlockedBuildingAttack);
            Runner.Register("PathfindingRegression.FortificationPriority", RegressionFortificationPriority);
            Runner.Register("PathfindingRegression.HudGroundAttack", RegressionHudGroundAttack);
            Runner.Register("PathfindingRegression.BuildingBeyondMoat", RegressionBuildingBeyondMoat);
            RegisterAttackTargetRegressions();
            Runner.Register("PathfindingBaseline.CandidateSnapshot", CandidateSnapshot);
            RegisterMovingAttackPerformance();
            RegisterCombinedLadderRegressions();
            RegisterGroupRuleSteps();
            RegisterDiagonalTowerSteps();
            RegisterGroupG14Steps();
            RegisterGroupPatrolSteps();
            RegisterRouteChainSteps();
            RegisterSettingsLifecycleSteps();
            RegisterGroupEdgeSteps();
            RegisterGateAssassinTroopSteps();
            RegisterEditorGroupSteps();
            RegisterRallyRecruitSteps();
            RegisterManualMoatLadderSteps();
        }

        private static IEnumerable<Wait> RegressionClosedWall(Step step)
        {
            RequireCursorLayout();
            ReadEffectiveSettings(moats: true);
            PrepareRegressionWallReference();
            foreach (Wait wait in ClosedWallFixture(step)) yield return wait;
        }

        private static unsafe void PrepareRegressionWallReference(int localPlayer = 0)
        {
            lock (WorldActions.Engine())
            {
                owner = localPlayer == 0 ? WorldActions.Local() : localPlayer;
                enemy = owner == 1 ? 2 : 1;
                Runner.Require(!GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(owner, enemy), "the wall fixture owner must be hostile");
                BindFixtureKeep(enemy);
                regressionLadderId = 0;
                regressionLadderGlobalId = 0;
            }
        }

        private static IEnumerable<Wait> RegressionIsolateWallApproach(Step step)
        {
            int lord = GamePlayerManagerAPI.Instance.GetLordUnitId(enemy);
            uint global;
            (int X, int Y) safe;
            lock (WorldActions.Engine())
            {
                global = ReadRegressionActorIdentity(lord);
                var start = PathfindingShiftOrders.Tile(lord);
                safe = FindRegressionLordSafety(start);
                int tribe = EnsureRegressionTribe(enemy, lord);
                var tribes = GameTribeManagerAPI.Instance;
                Runner.Require(tribes.SetStance(tribe, TribeStance.Hold) && tribes.SetAttackNearestUnit(tribe, false),
                    "could not hold the hostile Lord away from the test actors");
                MoveRegressionActor(lord, safe);
                AcceptLog.Info($"PATHFINDING_REGRESSION_INITIAL_GUARD actor={DescribeRegressionActor(lord)} safe={safe}");
            }
            yield return new Until("hostile Lord physically reached dry ground away from the ladder approach", () =>
                IsRegressionActorAlive(lord, global) && PathfindingShiftOrders.Tile(lord) == safe);
        }

        private static unsafe void MoveRegressionActor(int unitId, (int X, int Y) destination)
        {
            if (APIShared.UnitAccess.TryGetById(unitId, out _, out _))
                GameUnitManagerAPI.Instance.MoveToTile(unitId, destination.X, destination.Y);
            else
                throw new StepFailure($"test actor {unitId} disappeared before its movement order");
        }

        private static (int X, int Y) FindRegressionLordSafety((int X, int Y) start)
        {
            int component = RegressionRegion(start);
            var delta = (X: start.X - wallCenter.X, Y: start.Y - wallCenter.Y);
            bool horizontal = Math.Abs(delta.X) >= Math.Abs(delta.Y);
            int direction = Math.Sign(horizontal ? delta.X : delta.Y);
            for (int distance = 15; distance <= 32; distance++)
            for (int offset = -5; offset <= 5; offset++)
            {
                var point = horizontal ? (X: start.X + direction * distance, Y: start.Y + offset) :
                    (X: start.X + offset, Y: start.Y + direction * distance);
                if (IsFreeGround(point.X, point.Y) && RegressionRegion(point) == component)
                    return point;
            }
            throw new StepFailure("could not find dry ground to park the hostile Lord away from the ladder approach");
        }

        private static IEnumerable<Wait> RegressionAttachLadder(Step step)
        {
            var wall = (X: west, Y: wallCenter.Y);
            int outsideRegion = RegressionRegion((west - 2, wall.Y));
            int wallRegion = RegressionRegion(wall);
            Runner.Require(outsideRegion > 0 && wallRegion > 0 && outsideRegion != wallRegion,
                $"ladder needs distinct land/wall components, found {outsideRegion}/{wallRegion}");
            regressionLadderId = SpawnRegressionActor(owner, (west - 2, wall.Y), eChimps.CHIMP_TYPE_LADDERMAN);
            yield return new Until("ladderman leaves native initialization", () => IsAlive(regressionLadderId));
            regressionLadderGlobalId = WallUnitGlobalId(regressionLadderId);
            lock (WorldActions.Engine())
            {
                if (step.Arg(0, "") == "unit-order")
                {
                    Runner.Require(APIShared.Units.UnitOrders.TryAttachLadders(owner, new[] { regressionLadderId }, wall.X, wall.Y,
                        out var receipt, out string why) && receipt.LadderTargets == 1,
                        $"API ladder order did not assign the wall: {receipt.Disposition}/{receipt.NativeResult}/{receipt.LadderTargets}: {why}");
                    AcceptLog.Info($"UNIT_ORDERS_LADDER group={receipt.GroupId} assignments={receipt.LadderTargets}");
                }
                else
                {
                    var tribes = GameTribeManagerAPI.Instance;
                    int tribe = EnsureRegressionTribe(owner, regressionLadderId);
                    Runner.Require(tribes.AttachLadderToWall(tribe, GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y)),
                        "native AttachLadderToWall rejected the intended wall segment");
                }
            }
            yield return new Until("the actor's ladder (slotless or vanilla) connects the outside to the selected wall", () =>
                RegressionLadderConnects(wall, outsideRegion, wallRegion));
            lock (WorldActions.Engine())
                AcceptLog.Info($"PATHFINDING_REGRESSION_LADDER owner={owner} unit={regressionLadderId}/{regressionLadderGlobalId} wall={wall} " +
                    $"components={outsideRegion}/{wallRegion} ladder=[{SlotlessLadderState.Describe(regressionLadderId, regressionLadderGlobalId)}] " +
                    $"nativeRecord={DescribeNativeLadderRecord(regressionLadderId)}");
        }

        // Slotless model: the ladder is Pathfinding's private record for this ladderman identity, installed
        // (ladderman state, foot marker, wall crest) and accepting orders. Without a slotless session (single player
        // with improved manual commands off) Pathfinding keeps the vanilla placement; then its native record is checked.
        private static bool RegressionLadderConnects((int X, int Y) wall, int outsideRegion, int wallRegion, int ladderOwner = 0) =>
            SlotlessLadderConnects(regressionLadderId, regressionLadderGlobalId, wall, outsideRegion, wallRegion,
                ladderOwner != 0 ? ladderOwner : owner);

        private static bool SlotlessLadderConnects(int id, uint global, (int X, int Y) wall, int outsideRegion, int wallRegion, int ladderOwner)
        {
            lock (WorldActions.Engine())
            {
                int wallTile = GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y);
                return SlotlessLadderState.TryGet(id, global, out var ladder, out bool accepting) && accepting &&
                    ladder.Owner == ladderOwner && (ladder.Foot == wallTile || ladder.Crest == wallTile) &&
                    ladder.Connects(outsideRegion, wallRegion);
            }
        }

        // Diagnostic only: a slotless ladder is expected to leave the native portal table alone.
        private static unsafe string DescribeNativeLadderRecord(int id) =>
            GamePathingManagerAPI.Instance.TryGetPathConnectionRecordByUnitId(id, out PathConnectionRecord* record) && record != null
                ? $"{record->r_RecordGlobalId}/active={record->r_IsActive}/class={record->r_ConnectionClass}" : "none";

        private static IEnumerable<Wait> RegressionDetachLadder(Step step)
        {
            int id = regressionLadderId;
            uint global = regressionLadderGlobalId;
            Runner.Require(id > 0 && global != 0, "this fixture has no ladder to remove");
            RemoveRegressionActor(id, global);
            yield return new Until("the removed ladder is no longer an installed ladder", () => RegressionLadderRemoved(id, global));
            regressionLadderId = 0;
            regressionLadderGlobalId = 0;
            AcceptLog.Info($"PATHFINDING_REGRESSION_LADDER_DETACHED unit={id}/{global}");
        }

        private static bool RegressionLadderRemoved(int id, uint global)
        {
            lock (WorldActions.Engine())
                return !IsRegressionActorAlive(id, global) && !SlotlessLadderState.IsInstalled(id, global);
        }

        private static IEnumerable<Wait> RegressionLadderMove(Step step)
        {
            var terrain = (X: west, Y: wallCenter.Y);
            var target = (X: west, Y: wallCenter.Y + 1);
            bool mixed = step.Arg(0, "single") == "mixed";
            string lead = step.Arg(1, "");
            bool movingRider = mixed && step.Arg(2, "") == "moving-rider";
            Runner.Require(RegressionLadderConnects(terrain, RegressionRegion((west - 2, terrain.Y)), RegressionRegion(target)),
                "the attached owned ladder must connect the approach to the requested wall crest");
            var start = (X: west - 4, target.Y);
            var (maceman, rider) = mixed ? SpawnRegressionPair(lead, start, eChimps.CHIMP_TYPE_MACEMAN,
                (start.X, start.Y + 1), eChimps.CHIMP_TYPE_ARAB_HORSEMAN) :
                (SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN), 0);
            uint macemanGlobal = ReadRegressionActorIdentity(maceman), riderGlobal = mixed ? ReadRegressionActorIdentity(rider) : 0;
            // Same frame as the spawn, so the rider never acquires the hostile Lord (series 19/24).
            IDisposable riderFire = mixed ? SuppressRegressionAutoFire(eChimps.CHIMP_TYPE_ARAB_HORSEMAN) : null;
            bool groupAccepted = false, unitAccepted = false, completed = false;
            var observed = new List<string>();
            try
            {
                foreach (Wait wait in SelectRegressionPair(lead, maceman, rider)) yield return wait;
                (int X, int Y) rally = default;
                if (movingRider)
                {
                    rally = FindLadderRegressionRally((start.X, start.Y + 1));
                    lock (WorldActions.Engine()) MoveRegressionActor(rider, rally);
                    yield return new Until("excluded rider retained a live route across the approach ground before the wall click", () =>
                    {
                        var state = ReadRegressionOrder(rider, riderGlobal);
                        return state.Target == rally && state.Position != rally && state.PlanLength > 0;
                    });
                }
                int tribe = RegressionTribe(maceman);
                var before = mixed ? ReadRegressionOrder(rider, riderGlobal) : default;
                if (mixed)
                    AcceptLog.Info($"PATHFINDING_REGRESSION_EXCLUDED action=ladder-move actor={rider}/{riderGlobal} before={before}");
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.TribeId != tribe) return;
                    lock (observed)
                    {
                        if (observed.Count < 8) observed.Add($"tribe@{args.TileX},{args.TileY}={args.ReturnValue}");
                        if (args.ReturnValue == 1 && (args.TileX, args.TileY) == target) groupAccepted = true;
                    }
                }))
                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || (args.UnitId != maceman && args.UnitId != rider)) return;
                    lock (observed)
                    {
                        if (observed.Count < 8) observed.Add($"unit{args.UnitId}@{args.TileX},{args.TileY}={args.ReturnValue}");
                        if (args.UnitId == maceman && args.ReturnValue == 1 && (args.TileX, args.TileY) == target) unitAccepted = true;
                    }
                }))
                using (UnitR3EventHooks.OnUnitDelete.Observable.Subscribe(args =>
                {
                    if (mixed && args.Phase == EventHookPhase.Pre && args.UnitId == (uint)rider)
                        AcceptLog.Info($"PATHFINDING_REGRESSION_EXCLUDED_DELETE action=ladder-move expected={rider}/{riderGlobal} " +
                            $"actual={DescribeRegressionActor(rider)}");
                }))
                using (UnitR3EventHooks.OnUnitKilledByMelee.Observable.Subscribe(args =>
                {
                    if (mixed && args.Phase == EventHookPhase.Pre && args.AttackedUnitId == rider)
                        AcceptLog.Info($"PATHFINDING_REGRESSION_EXCLUDED_KILL action=ladder-move expected={rider}/{riderGlobal} " +
                            $"melee={DescribeRegressionActor(args.AttackingUnitId)}");
                }))
                using (UnitR3EventHooks.OnUnitKilledByProjectile.Observable.Subscribe(args =>
                {
                    if (mixed && args.Phase == EventHookPhase.Pre && args.AttackedUnitId == rider)
                        AcceptLog.Info($"PATHFINDING_REGRESSION_EXCLUDED_KILL action=ladder-move expected={rider}/{riderGlobal} projectile={args.ProjectileId}");
                }))
                {
                    if (step.Arg(3, "") == "unit-order")
                    {
                        lock (WorldActions.Engine())
                        {
                            int[] actors = mixed ? new[] { maceman, rider } : new[] { maceman };
                            Runner.Require(APIShared.Units.UnitOrders.TryMove(owner, actors, target.X, target.Y, out var receipt, out string why),
                                $"API ladder Move rejected: {receipt.Disposition}/{receipt.NativeResult}: {why}");
                            groupAccepted = receipt.Disposition == APIShared.Units.UnitOrderDisposition.NativeAccepted ||
                                receipt.Disposition == APIShared.Units.UnitOrderDisposition.Handled;
                            AcceptLog.Info($"UNIT_ORDERS_LADDER_MOVE group={receipt.GroupId} disposition={receipt.Disposition} result={receipt.NativeResult}");
                        }
                    }
                    else
                    {
                        (int File, int Image, int Command, int Detail) cursor = default;
                        foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target), actual => cursor = actual)) yield return wait;
                        Runner.Require(IsKeepMoveFeedback(cursor), $"own ladder wall Move showed cursor {cursor}");
                    }
                    if (movingRider)
                    {
                        var after = ReadRegressionOrder(rider, riderGlobal);
                        Runner.Require(after.Target == rally && after.AIOrder == before.AIOrder && after.ContextTarget == before.ContextTarget,
                            $"wall click changed the excluded rider's live order from {before} to {after}");
                    }
                    yield return new Until("Maceman traversed the only open ladder onto the wall", () =>
                        PathfindingShiftOrders.Tile(maceman) == target && IsOnWall(maceman));
                    lock (observed)
                        Runner.Require(groupAccepted || unitAccepted, "ladder Move arrived without an accepted order to the exact wall destination");
                    if (movingRider)
                        yield return new Until("excluded rider completed its original ground move", () => ReadRegressionOrder(rider, riderGlobal).Position == rally);
                    else if (mixed)
                        Runner.Require(ReadRegressionOrder(rider, riderGlobal) == before, "wall Move changed the ineligible rider's order or position");
                    completed = true;
                }
            }
            finally
            {
                string finalActors = mixed ? $"maceman={DescribeRegressionActor(maceman)} rider={DescribeRegressionActor(rider)}" :
                    $"maceman={DescribeRegressionActor(maceman)}";
                lock (observed)
                    AcceptLog.Info($"PATHFINDING_REGRESSION_LADDER_MOVE target={target} mixed={mixed} completed={completed} " +
                        $"groupAccepted={groupAccepted} unitAccepted={unitAccepted} {finalActors} " +
                        $"events=[{string.Join(", ", observed)}]");
                RemoveRegressionActor(maceman, macemanGlobal);
                if (mixed) RemoveRegressionActor(rider, riderGlobal);
                riderFire?.Dispose();
            }
        }

        private static (int X, int Y) FindLadderRegressionRally((int X, int Y) start)
        {
            int component = RegressionRegion(start);
            for (int x = west - 14; x < west - 7; x++)
                if (IsFreeGround(x, start.Y) && RegressionRegion((x, start.Y)) == component)
                    return (x, start.Y);
            throw new StepFailure("no dry ground rally for the moving rider outside the ladder enclosure");
        }

        // The rider cannot leave the own moat island, so its live Move must stay on the island.
        // Take the island tile farthest from the rider (then from the Maceman, who leaves toward
        // the ladder) so the Move is still running at the building click; fixed order = deterministic.
        private static (int X, int Y) FindMoatIslandRally((int X, int Y) island, (int X, int Y) riderStart)
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                int component = RegressionRegion(riderStart);
                Runner.Require(component > 0 && RegressionRegion(island) == component,
                    $"the rider {riderStart} must start on the moat island {island}");
                int Steps((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
                var rally = Enumerable.Range(island.Y - 3, 7)
                    .SelectMany(y => Enumerable.Range(island.X - 3, 7).Select(x => (X: x, Y: y)))
                    .Where(p => p != island && p != riderStart && IsFreeGround(p.X, p.Y) &&
                        (tiles.GetTilePropertyFlag(tiles.GetTileId(p.X, p.Y)) & TilePropertyFlag.IsMoat) == 0 &&
                        RegressionRegion(p) == component)
                    .OrderByDescending(p => Steps(p, riderStart)).ThenByDescending(p => Steps(p, island))
                    .ThenBy(p => p.X).ThenBy(p => p.Y).FirstOrDefault();
                Runner.Require(rally != default && Steps(rally, riderStart) >= 3,
                    $"no dry island rally at least three steps from the rider {riderStart} on moat island {island}");
                AcceptLog.Info($"PATHFINDING_LADDER_BUILDING_ISLAND_RALLY island={island} rider={riderStart} rally={rally}");
                return rally;
            }
        }

        private static readonly Dictionary<TribeAICommand, (int Ticks, int Delay)> soloApproach =
            new Dictionary<TribeAICommand, (int, int)>();

        private static unsafe int AttackDelay(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global
                ? unit->r_CurrentSpeed2 : -1;

        private static IEnumerable<Wait> CheckAttackPace(int actor, uint identity, TribeAICommand command,
            bool solo, IEnumerable<Wait> attack)
        {
            var time = GameTimeManagerAPI.Instance;
            int first = -1, last = -1, ticks = 0, maxDelay = 0;
            var trace = new List<string>();
            var origin = ReadRegressionOrder(actor, identity).Position;
            void Sample(int tick)
            {
                ticks++;
                if (last >= 0) return;
                var position = PathfindingShiftOrders.Tile(actor);
                int distance = position.X - origin.X;
                if (first < 0 && distance >= 1) first = ticks;
                if (first < 0) return;
                int delay = AttackDelay(actor, identity);
                maxDelay = Math.Max(maxDelay, delay);
                if (distance > trace.Count) trace.Add($"{position.X},{position.Y}@{ticks-first}/{delay}");
                if (distance >= 7) last = ticks;
            }
            time.OnTick += Sample;
            try { foreach (Wait wait in attack) yield return wait; }
            finally { time.OnTick -= Sample; }
            Runner.Require(first >= 0 && last > first, "missing six-tile approach");
            int elapsed = last - first;
            if (solo) soloApproach[command] = (elapsed, maxDelay);
            var baseline = soloApproach[command];
            AcceptLog.Info($"ATTACK_PACE command={command} solo={solo} ticks={elapsed} delay={maxDelay} reference={baseline} trace={string.Join(" ",trace)}");
            Runner.Require(maxDelay > 0 && maxDelay == baseline.Delay && Math.Abs(elapsed - baseline.Ticks) <= 1,
                "excluded swordsman changed six-tile attack pace");
        }

        private static IEnumerable<Wait> RegressionAttackUnitBehindWall(Step step)
        {
            bool pace = step.Arg(3, "") == "pace";
            var target = (X: west + 3, Y: wallCenter.Y + 2);
            var attackStart = (X: west - (pace ? 10 : 3), Y: target.Y);
            Runner.Require(regressionLadderId == 0 && RegressionRegion(attackStart) != RegressionRegion(target),
                "the Assassin target must be isolated by the closed wall, before a ladder is attached");
            bool mixed = step.Arg(0, "mixed") != "single";
            bool viaClick = step.Arg(1, "click") == "click";
            string lead = step.Arg(2, "");
            int defender = SpawnRegressionActor(enemy, target, eChimps.CHIMP_TYPE_SPEARMAN);
            var (assassin, companion) = mixed ? SpawnRegressionPair(lead, attackStart, eChimps.CHIMP_TYPE_ARAB_ASSASIN,
                (attackStart.X, attackStart.Y + 1), pace ? eChimps.CHIMP_TYPE_SWORDSMAN : eChimps.CHIMP_TYPE_MACEMAN) :
                (SpawnRegressionActor(owner, attackStart, eChimps.CHIMP_TYPE_ARAB_ASSASIN), 0);
            uint defenderGlobal = ReadRegressionActorIdentity(defender), assassinGlobal = ReadRegressionActorIdentity(assassin);
            uint companionGlobal = mixed ? ReadRegressionActorIdentity(companion) : 0;
            try
            {
                foreach (Wait wait in SelectRegressionPair(lead, assassin, companion)) yield return wait;
                foreach (Wait wait in HoldRegressionDefender(defender, target)) yield return wait;
                uint hitPoints = ReadRegressionUnitHealth(defender);
                var before = mixed ? ReadRegressionOrder(companion, companionGlobal) : default;
                var attack = RegressionAttack(target, TribeAICommand.AttackUnit, defender, defenderGlobal, assassin,
                    () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender,
                    () => IsInsideWall(assassin) && ReadRegressionUnitHealth(defender) < hitPoints, viaClick);
                foreach (Wait wait in pace ? CheckAttackPace(assassin, assassinGlobal, TribeAICommand.AttackUnit, !mixed, attack) : attack) yield return wait;
                if (mixed) Runner.Require(ReadRegressionOrder(companion, companionGlobal) == before,
                    "mixed Attack changed an excluded Maceman's order or position");
            }
            finally
            {
                RemoveRegressionActor(assassin, assassinGlobal);
                if (mixed) RemoveRegressionActor(companion, companionGlobal);
                RemoveRegressionActor(defender, defenderGlobal);
            }
        }

        private static (int X, int Y) paceHovel;

        private static IEnumerable<Wait> RegressionAttackBuildingBehindWall(Step step)
        {
            string lead = step.Arg(0);
            bool pace = step.Arg(3, "") == "pace";
            bool reuse = pace && lead != "single";
            var target = reuse ? paceHovel : FindRegressionBuildingSite(west + 4, east - 4, north + 2, south - 3, eMappers.MAPPER_HOVEL);
            if (pace) paceHovel = target;
            var start = (X: west - (pace ? 10 : 3), Y: pace ? target.Y : wallCenter.Y + 2);
            int outside = RegressionRegion(start), inside = RegressionRegion((west + 1, target.Y));
            Runner.Require(regressionLadderId == 0 && outside > 0 && inside > 0 && outside != inside,
                $"the hostile Hovel needs a closed dry wall with no ladder, outside={outside} inside={inside}");
            if (!reuse) PlaceRegressionBuilding(target, eMappers.MAPPER_HOVEL);
            yield return new Until("hostile hovel is live inside the closed wall", () => RegressionBuildingGlobal(target) != 0);
            int building = BuildingIdAtRegressionTile(target);
            uint buildingGlobal = RegressionBuildingGlobal(target);
            if (pace)
            {
                GameBuildingManagerAPI.Instance.SetMaxHealth(building, 1000);
                GameBuildingManagerAPI.Instance.SetCurrentHealth(building, 1000);
            }
            int health = ReadRegressionBuildingHealth(building, buildingGlobal);
            bool mixed = lead != "single";
            var (assassin, companion) = mixed ? SpawnRegressionPair(lead, start, eChimps.CHIMP_TYPE_ARAB_ASSASIN,
                (start.X, start.Y + 1), pace ? eChimps.CHIMP_TYPE_SWORDSMAN : eChimps.CHIMP_TYPE_MACEMAN) :
                (SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_ARAB_ASSASIN), 0);
            uint assassinGlobal = ReadRegressionActorIdentity(assassin), companionGlobal = mixed ? ReadRegressionActorIdentity(companion) : 0;
            try
            {
                foreach (Wait wait in SelectRegressionPair(lead, assassin, companion)) yield return wait;
                var before = mixed ? ReadRegressionOrder(companion, companionGlobal) : default;
                var attack = RegressionAttack(target, TribeAICommand.AttackBuilding, building, buildingGlobal, assassin,
                    () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building,
                    () => IsRegressionActorAlive(assassin, assassinGlobal) && IsInsideWall(assassin) &&
                        ReadRegressionBuildingHealth(building, buildingGlobal) < health);
                foreach (Wait wait in pace ? CheckAttackPace(assassin, assassinGlobal, TribeAICommand.AttackBuilding, !mixed, attack) : attack) yield return wait;
                if (mixed) Runner.Require(ReadRegressionOrder(companion, companionGlobal) == before,
                    "building Attack across a closed wall changed the excluded Maceman's order or position");
            }
            finally
            {
                RemoveRegressionActor(assassin, assassinGlobal);
                if (mixed) RemoveRegressionActor(companion, companionGlobal);
            }
        }

        private static (int X, int Y) ladderAttackBuilding;

        private static IEnumerable<Wait> PrepareLadderBuildingAttack(Step step)
        {
            lock (WorldActions.Engine())
            {
                ladderAttackBuilding = FindRegressionBuildingSite(west + 4, east - 4, north + 2, south - 3,
                    eMappers.MAPPER_HOVEL);
                PlaceRegressionBuilding(ladderAttackBuilding, eMappers.MAPPER_HOVEL);
            }
            yield return new Until("hostile Hovel is live inside the ring", () => RegressionBuildingGlobal(ladderAttackBuilding) != 0);

            lock (WorldActions.Engine())
            {
                var stairExit = step.Arg(0, "") == "moat" ? BuildLadderBuildingMoatStairs() : BuildLadderBuildingDryStairs();
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string reason), reason);
                int outside = RegressionRegion((west - 4, wallCenter.Y + 2));
                int crest = RegressionRegion((west, wallCenter.Y));
                int inside = RegressionRegion(stairExit);
                Runner.Require(outside > 0 && crest > 0 && crest == inside && outside != inside,
                    $"inside stairs must connect crest to dry interior ground while leaving exterior isolated: {outside}/{crest}/{inside}");
                AcceptLog.Info($"PATHFINDING_LADDER_BUILDING_FIXTURE hovel={ladderAttackBuilding} stairExit={stairExit} outside={outside} crest={crest} inside={inside}");
            }
        }

        private static IEnumerable<Wait> ShiftAfterBlockedBuildingAttack(Step step)
        {
            string mode = step.Arg(0, "blocked-attack");
            bool vetoMove = mode == "late-move-veto";
            bool vetoAttack = mode == "late-attack-veto";
            var start = (X: west - 4, Y: wallCenter.Y + 2);
            var first = FindLadderRegressionRally(start);
            int building = BuildingIdAtRegressionTile(ladderAttackBuilding);
            uint buildingGlobal = RegressionBuildingGlobal(ladderAttackBuilding);
            int health = ReadRegressionBuildingHealth(building, buildingGlobal);
            Runner.Require(regressionLadderId == 0 && buildingGlobal != 0 && health > 0 &&
                RegressionRegion(start) > 0 && RegressionRegion(first) == RegressionRegion(start) &&
                RegressionRegion(start) != RegressionRegion((west, wallCenter.Y)),
                "the fixture requires a live sealed building and two dry exterior move destinations");

            int actor = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN);
            uint actorGlobal = ReadRegressionActorIdentity(actor);
            int attackAttempts = 0;
            int vetoes = 0;
            try
            {
                foreach (Wait wait in SelectRegressionPair("", actor, 0)) yield return wait;
                var tribes = GameTribeManagerAPI.Instance;
                int tribe = EnsureRegressionTribe(owner, actor);
                using var observed = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.AICommand != TribeAICommand.AttackBuilding ||
                        args.TargetValue1 != building || unchecked((uint)args.TargetValue2) != buildingGlobal) return;
                    Interlocked.Increment(ref attackAttempts);
                    AcceptLog.Info($"PATHFINDING_BLOCKED_SHIFT_ATTACK target={building}/{buildingGlobal} nativeReturn={args.ReturnValue}");
                });
                lock (WorldActions.Engine())
                {
                    var director = EditorDirector.instance;
                    Runner.Require(director != null, "the native input context is missing");
                    bool oldShift = director.shiftPressed;
                    director.shiftPressed = true;
                    try
                    {
                        Runner.Require(tribes.IssueMoveHereCommand(tribe, first.X, first.Y, tribeMoveType: TribeMoveType.DefaultInSync),
                            "the first Shift move was rejected");
                        if (!vetoMove && !vetoAttack)
                            Runner.Require(tribes.AttackBuildingEx(tribe, building, unchecked((int)buildingGlobal)),
                                "the Shift attack was not inserted");
                        Runner.Require(tribes.IssueMoveHereCommand(tribe, start.X, start.Y, tribeMoveType: TribeMoveType.DefaultInSync),
                            "the final Shift move was rejected");
                    }
                    finally { director.shiftPressed = oldShift; }

                    if (vetoMove || vetoAttack)
                    {
                        director.shiftPressed = false;
                        try
                        {
                            if (vetoMove)
                            {
                                var replacement = (X: start.X - 1, Y: start.Y);
                                Runner.Require(IsFreeGround(replacement.X, replacement.Y) &&
                                    RegressionRegion(replacement) == RegressionRegion(start), "the vetoed Move must otherwise be legal");
                                using var lateMove = TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                                {
                                    if (args.Phase != EventHookPhase.Pre || args.TribeId != tribe ||
                                        (args.TileX, args.TileY) != replacement) return;
                                    if (!args.SkipOriginalFunction) vetoes++;
                                    args.SkipOriginalFunction = true;
                                    args.ReturnValue = 1;
                                });
                                tribes.IssueMoveHereCommand(tribe, replacement.X, replacement.Y, tribeMoveType: TribeMoveType.DefaultInSync);
                            }
                            else
                            {
                                using var lateTarget = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                                {
                                    if (args.Phase != EventHookPhase.Pre || args.TribeId != tribe ||
                                        args.AICommand != TribeAICommand.AttackBuilding || args.TargetValue1 != building ||
                                        unchecked((uint)args.TargetValue2) != buildingGlobal) return;
                                    if (!args.SkipOriginalFunction) vetoes++;
                                    args.SkipOriginalFunction = true;
                                    args.ReturnValue = 1;
                                });
                                tribes.AttackBuildingEx(tribe, building, unchecked((int)buildingGlobal));
                            }
                            Runner.Require(vetoes == 1, "late observer did not veto exactly one previously accepted Pre event");
                        }
                        finally { director.shiftPressed = oldShift; }
                    }
                }

                yield return new Until("the actor starts the first Shift movement", () =>
                    ReadRegressionOrder(actor, actorGlobal).Position != start);
                yield return new Until($"the final Shift move runs after {mode}", () =>
                    ReadRegressionOrder(actor, actorGlobal).Target == start &&
                    ReadRegressionOrder(actor, actorGlobal).Position == start);
                Runner.Require(ReadRegressionBuildingHealth(building, buildingGlobal) == health,
                    "the closed-building control unexpectedly took damage");
                AcceptLog.Info($"PATHFINDING_SHIFT_CONTINUED case={mode} target={building}/{buildingGlobal} actor={actor}/{actorGlobal} " +
                    $"nativeAttempts={attackAttempts} lateVetoes={vetoes} final={start}");
            }
            finally { RemoveRegressionActor(actor, actorGlobal); }
            yield return new Until("the Shift control's Maceman is gone and the start is clear", () =>
                RegressionIdentityRemoved(actor, actorGlobal) && UnitIdAtRegressionTile(start) == 0);
        }

        private static (int X, int Y) BuildLadderBuildingDryStairs()
        {
            // Keep the dry fixture's proven west-to-east line.
            int y = Enumerable.Range(north + 2, south - north - 3)
                .OrderByDescending(row => Math.Abs(row - ladderAttackBuilding.Y))
                .FirstOrDefault(row => Enumerable.Range(west + 1, 7).All(x => IsFreeGround(x, row)));
            Runner.Require(y != 0, "the ring needs a clear interior stair row beside the Hovel");
            GameBuildingManagerAPI.Instance.CreateWall(enemy, west + 1, y, west + 6, y, eMappers.MAPPER_STAIR);
            var tiles = GameTileManagerAPI.Instance;
            Runner.Require((tiles.GetTilePropertyFlag(tiles.GetTileId(west + 1, y)) & TilePropertyFlag.IsStairs) != 0,
                $"native stair construction did not attach to the inside of the west wall at row {y}");
            return (west + 7, y);
        }

        private static (int X, int Y) BuildLadderBuildingMoatStairs()
        {
            var tiles = GameTileManagerAPI.Instance;
            var buildings = GameBuildingManagerAPI.Instance;
            var horizontal = Enumerable.Range(north + 2, south - north - 3).SelectMany(y => new[]
            {
                (Wall: (X: west, Y: y), Inward: (X: 1, Y: 0)),
                (Wall: (X: east, Y: y), Inward: (X: -1, Y: 0))
            });
            var vertical = Enumerable.Range(west + 2, east - west - 3).SelectMany(x => new[]
            {
                (Wall: (X: x, Y: north), Inward: (X: 0, Y: 1)),
                (Wall: (X: x, Y: south), Inward: (X: 0, Y: -1))
            });
            const TilePropertyFlag nativeAttachment = TilePropertyFlag.IsWall | TilePropertyFlag.CrenelatedLow | TilePropertyFlag.GoodsyardRelated;
            var rejected = new List<string>();
            (int X, int Y) exit = default;
            WithLadderBarrierBuildRange(() =>
            {
                foreach (var face in horizontal.Concat(vertical).OrderByDescending(face =>
                    Math.Abs(face.Wall.X - ladderAttackBuilding.X) + Math.Abs(face.Wall.Y - ladderAttackBuilding.Y)))
                {
                    (int X, int Y) Tile(int distance) =>
                        (face.Wall.X + distance * face.Inward.X, face.Wall.Y + distance * face.Inward.Y);
                    TilePropertyFlag Flags((int X, int Y) point) => tiles.GetTilePropertyFlag(tiles.GetTileId(point.X, point.Y));
                    var wall = tiles.GetTileId(face.Wall.X, face.Wall.Y);
                    if ((Flags(face.Wall) & nativeAttachment) != TilePropertyFlag.IsWall ||
                        tiles.GetTileHeight(wall) <= 16 ||
                        !Enumerable.Range(1, 7).Select(Tile).All(point => IsFreeGround(point.X, point.Y))) continue;
                    var first = Tile(1);
                    var last = Tile(6);
                    buildings.CreateWall(enemy, first.X, first.Y, last.X, last.Y, eMappers.MAPPER_STAIR);
                    if ((Flags(first) & TilePropertyFlag.IsStairs) != 0)
                    {
                        exit = Tile(7);
                        AcceptLog.Info($"PATHFINDING_LADDER_BUILDING_STAIRS wall={face.Wall} first={first} exit={exit} rejected={rejected.Count}");
                        return;
                    }

                    // A rejected line may be followed by another candidate only while the fixture is still intact.
                    Runner.Require(Enumerable.Range(1, 7).Select(Tile).All(point => IsFreeGround(point.X, point.Y)),
                        $"native stair attempt partly changed the test geometry at {first}");
                    rejected.Add($"{face.Wall}->{last}");
                }
            });
            Runner.Require(exit != default,
                $"native stairs could not attach to the checked inner wall lines: {string.Join(", ", rejected)}");
            return exit;
        }

        private static IEnumerable<Wait> RegressionLadderBuildingAttack(Step step)
        {
            string input = step.Arg(0, "click");
            string lead = step.Arg(1, "");
            bool blocked = input == "blocked";
            bool queuedAttack = input == "shift";
            bool crossesMoat = lead == "moat" || step.Arg(2, "") == "moat";
            bool retainRiderQueue = step.Arg(2, "") == "retain-rider-queue";
            bool mixed = lead == "capable-first" || lead == "companion-first";
            var start = (X: west - 4, Y: wallCenter.Y + 2);
            var riderStart = (X: start.X, Y: start.Y + 1);
            var wall = (X: west, Y: wallCenter.Y);
            var ladderApproach = start;
            if (crossesMoat)
            {
                var fixture = ladderBarrier ?? throw new StepFailure("the moat ring must be prepared before the building attack");
                Runner.Require(fixture.Kind == "moat", "the ladder building attack needs a completed own moat");
                lock (WorldActions.Engine())
                {
                    VerifyLadderBarrierMoat(fixture.Start);
                    VerifyLadderBarrier(fixture);
                }
                start = fixture.Start;
                riderStart = fixture.Companion;
                ladderApproach = fixture.Approach;
            }
            if (blocked)
                Runner.Require(regressionLadderId == 0 && RegressionRegion(start) != RegressionRegion(wall),
                    "the closed ring must have no installed ladder before the blocked building click");
            else
                Runner.Require(RegressionLadderConnects(wall, RegressionRegion(ladderApproach), RegressionRegion(wall)),
                    "the live own ladder must connect its dry approach to the crest");
            int building, health;
            uint buildingGlobal;
            lock (WorldActions.Engine())
            {
                building = BuildingIdAtRegressionTile(ladderAttackBuilding);
                buildingGlobal = RegressionBuildingGlobal(ladderAttackBuilding);
                health = ReadRegressionBuildingHealth(building, buildingGlobal);
                Runner.Require(buildingGlobal != 0 && health > 0, "the exact hostile Hovel must be alive before the attack");
                if (!blocked)
                {
                    // Consecutive cases target the same Hovel. Give every attack the
                    // same margin so destruction cannot hide damage to that identity.
                    const short fixtureHealth = 1000;
                    var buildings = GameBuildingManagerAPI.Instance;
                    buildings.SetMaxHealth(building, (ushort)fixtureHealth);
                    buildings.SetCurrentHealth(building, fixtureHealth);
                    health = ReadRegressionBuildingHealth(building, buildingGlobal);
                    Runner.Require(health == fixtureHealth && buildings.GetMaxHealth(building) == fixtureHealth,
                        $"could not reset the attack fixture's health for Hovel {building}/{buildingGlobal}");
                }
            }
            var (actor, rider) = mixed ? SpawnRegressionPair(lead, start, eChimps.CHIMP_TYPE_MACEMAN,
                riderStart, eChimps.CHIMP_TYPE_KNIGHT) :
                (SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN), 0);
            uint actorGlobal = ReadRegressionActorIdentity(actor);
            uint riderGlobal = mixed ? ReadRegressionActorIdentity(rider) : 0;
            try
            {
                var riderRally = retainRiderQueue ? FindLadderRegressionRally(riderStart) : default;
                var riderLast = retainRiderQueue ? new[] {
                    (X: riderRally.X + 4, Y: riderRally.Y), (X: riderRally.X, Y: riderRally.Y - 4),
                    (X: riderRally.X, Y: riderRally.Y + 4), (X: riderRally.X - 4, Y: riderRally.Y)
                }.FirstOrDefault(tile => tile != riderStart && tile != start && IsFreeGround(tile.X, tile.Y) &&
                    RegressionRegion(tile) == RegressionRegion(riderStart)) : default;
                using var riderQueue = retainRiderQueue ? new PathfindingShiftOrders(
                    lead == "capable-first" ? new[] { actor, rider } : new[] { rider, actor }, riderRally, riderLast) : null;
                int attackTribe = 0;
                bool attackPosted = false, riderLastBeforeAttack = false;
                int riderLastPosts = 0;
                using var observeAttack = retainRiderQueue ? TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == attackTribe &&
                        args.AICommand == TribeAICommand.AttackBuilding && args.TargetValue1 == building &&
                        args.TargetValue2 == unchecked((int)buildingGlobal) && args.ReturnValue == 1)
                        attackPosted = true;
                }) : null;
                using var observeRiderMove = retainRiderQueue ? UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.UnitId != rider || args.ReturnValue <= 0 ||
                        (args.TileX, args.TileY) != riderLast) return;
                    riderLastBeforeAttack |= !attackPosted;
                    riderLastPosts++;
                }) : null;
                if (riderQueue != null)
                {
                    Runner.Require(mixed && riderLast != default &&
                        RegressionRegion(start) == RegressionRegion(riderRally), "the mixed group needs two legal exterior waypoints");
                    // Queue the already mixed group. Selecting the rider first creates a live
                    // single-member cohort that can split him out before the attack click.
                    foreach (Wait wait in SelectRegressionPair(lead, actor, rider)) yield return wait;
                    foreach (Wait wait in riderQueue.SelectAndEnqueue(owner)) yield return wait;
                    attackTribe = RegressionTribe(actor);
                    yield return new Until("the rider has started the mixed group's first exterior waypoint", () =>
                    {
                        var order = ReadRegressionOrder(rider, riderGlobal);
                        return RegressionTribe(rider) == attackTribe && order.Target != riderLast &&
                            order.Target != riderStart && order.Position != order.Target && order.PlanLength > 0;
                    });
                }
                else foreach (Wait wait in SelectRegressionPair(lead, actor, rider)) yield return wait;
                if (blocked)
                {
                    foreach (Wait wait in RejectRegressionLadderBuildingAttack(building, buildingGlobal, actor, actorGlobal))
                        yield return wait;
                }
                else
                {
                    (int X, int Y) rally = default;
                    if (mixed && !queuedAttack && riderQueue == null)
                    {
                        rally = crossesMoat ? FindMoatIslandRally(start, riderStart) : FindLadderRegressionRally(riderStart);
                        lock (WorldActions.Engine()) MoveRegressionActor(rider, rally);
                        yield return new Until("excluded rider has an active exterior Move before the building click", () =>
                        {
                            var order = ReadRegressionOrder(rider, riderGlobal);
                            return order.Target == rally && order.Position != rally && order.PlanLength > 0;
                        });
                    }

                    var riderBefore = mixed ? ReadRegressionOrder(rider, riderGlobal) : default;
                    bool usedLadder = false, enteredMoat = false, checkedRiderOrder = false;
                    foreach (Wait wait in RegressionAttack(ladderAttackBuilding, TribeAICommand.AttackBuilding, building, buildingGlobal, actor,
                        () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building,
                        () =>
                        {
                            if (mixed && !queuedAttack && riderQueue == null && !checkedRiderOrder)
                            {
                                var after = ReadRegressionOrder(rider, riderGlobal);
                                Runner.Require(after.Target == rally && after.AIOrder == riderBefore.AIOrder &&
                                    after.ContextTarget == riderBefore.ContextTarget,
                                    $"building click changed the excluded rider's live order from {riderBefore} to {after}");
                                checkedRiderOrder = true;
                            }
                            if (crossesMoat && !enteredMoat && IsRegressionActorAlive(actor, actorGlobal))
                            {
                                lock (WorldActions.Engine())
                                {
                                    var position = PathfindingShiftOrders.Tile(actor);
                                    var tiles = GameTileManagerAPI.Instance;
                                    enteredMoat = (tiles.GetTilePropertyFlag(tiles.GetTileId(position.X, position.Y)) &
                                        TilePropertyFlag.IsMoat) != 0;
                                }
                            }
                            ReadRegressionLadderAttackState(actor, actorGlobal, out bool climbing, out _, out _);
                            if (climbing && crossesMoat)
                                Runner.Require(enteredMoat, "Maceman reached the ladder without a recorded crossing of the closed moat");
                            usedLadder |= climbing;
                            return (!crossesMoat || enteredMoat) && usedLadder &&
                                IsRegressionActorAlive(actor, actorGlobal) && IsInsideWall(actor) &&
                                RegressionBuildingGlobal(ladderAttackBuilding) == buildingGlobal &&
                                ReadRegressionBuildingHealth(building, buildingGlobal) < health;
                        }, input == "click", $"Maceman climbs own ladder, descends the interior stairs and damages Hovel {building}/{buildingGlobal}",
                        queuedAttack ? (X: start.X, Y: start.Y + 1) : ((int X, int Y)?)null))
                        yield return wait;
                    AcceptLog.Info($"PATHFINDING_LADDER_BUILDING_DAMAGE target={building}/{buildingGlobal} " +
                        $"health={health}->{ReadRegressionBuildingHealth(building, buildingGlobal)} lead={lead} input={input}");
                    if (crossesMoat)
                        AcceptLog.Info($"PATHFINDING_LADDER_BUILDING_MOAT input={input} actor={actor}/{actorGlobal} hovel={building}/{buildingGlobal} crossed={enteredMoat} climbed={usedLadder}");
                    if (riderQueue != null)
                    {
                        Runner.Require(!riderLastBeforeAttack, "the final rider waypoint executed before the tested building attack");
                        yield return new Until("the excluded rider completed the preserved waypoint after the building click", () =>
                            riderLastPosts > 0 && riderQueue.Finished && ReadRegressionOrder(rider, riderGlobal).Position == riderLast);
                        Runner.Require(riderLastPosts == 1, "the rider's final waypoint ran more than once");
                        AcceptLog.Info($"PATHFINDING_LADDER_BUILDING_RIDER_QUEUE lead={lead} rider={rider}/{riderGlobal} retained={riderLast}");
                    }
                    else if (mixed && queuedAttack)
                    {
                        var riderPosition = ReadRegressionOrder(rider, riderGlobal).Position;
                        Runner.Require(RegressionRegion(riderPosition) == RegressionRegion(start),
                            $"queued attack moved the excluded rider off the dry island to {riderPosition}");
                    }
                    else if (mixed)
                    {
                        yield return new Until("excluded rider reached its original exterior Move destination",
                            () => ReadRegressionOrder(rider, riderGlobal).Position == rally);
                        AcceptLog.Info($"PATHFINDING_LADDER_BUILDING_RIDER lead={lead} rider={rider}/{riderGlobal} retained={rally}");
                    }
                }
            }
            finally
            {
                RemoveRegressionActor(actor, actorGlobal);
                if (mixed) RemoveRegressionActor(rider, riderGlobal);
            }
            yield return new Until("ladder-building actors retired and released the fixture starts", () =>
            {
                lock (WorldActions.Engine())
                    return RegressionIdentityRemoved(actor, actorGlobal) && UnitIdAtRegressionTile(start) == 0 &&
                        (!mixed || (RegressionIdentityRemoved(rider, riderGlobal) && UnitIdAtRegressionTile(riderStart) == 0));
            });
        }

        private static IEnumerable<Wait> RejectRegressionLadderBuildingAttack(int building, uint global, int actor, uint actorGlobal)
        {
            var before = ReadRegressionOrder(actor, actorGlobal);
            int tribe = RegressionTribe(actor);
            int health = ReadRegressionBuildingHealth(building, global);
            bool accepted = false;
            using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1) accepted = true;
            }))
            {
                (int File, int Image, int Command, int Detail) cursor = default;
                foreach (Wait wait in RegressionClick(ladderAttackBuilding,
                    () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building, actual => cursor = actual))
                    yield return wait;
                int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("native click settles with the ladder absent", () =>
                    Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
                Runner.Require(cursor.File == 0xAC && cursor.Image == 0x41 && cursor.Command == 0x11 &&
                    !accepted && ReadRegressionOrder(actor, actorGlobal) == before &&
                    RegressionBuildingGlobal(ladderAttackBuilding) == global && ReadRegressionBuildingHealth(building, global) == health,
                    $"without the ladder the building click must be blocked and preserve state: cursor={cursor} accepted={accepted}");
            }
            AcceptLog.Info($"PATHFINDING_LADDER_BUILDING_BLOCKED target={building}/{global} actor={actor}/{actorGlobal}");
        }

        private static IEnumerable<Wait> RegressionLadderAttack(Step step)
        {
            bool viaClick = step.Arg(0, "click") != "native";
            bool expectLadderPush = step.Arg(1, "safe") == "push";
            var wall = (X: west, Y: wallCenter.Y);
            var target = (X: east, Y: wallCenter.Y);
            var start = (X: west - 4, Y: wallCenter.Y + 2);
            Runner.Require(RegressionLadderConnects(wall, RegressionRegion(start), RegressionRegion(target)),
                "the far wall target must be on the crest reached by the attached ladder");
            if (step.Arg(2, "") == "slotless")
            {
                lock (WorldActions.Engine())
                    Runner.Require(SlotlessLadderState.TryGet(regressionLadderId, regressionLadderGlobalId, out var slotless) &&
                        slotless.Installed, "the defense scenario requires the exact installed slotless ladder");
            }
            lock (WorldActions.Engine())
            {
                var pushers = new List<int>();
                GameUnitManagerAPI.Instance.GetAllUnits(pushers, AliveState.IsAlive, eChimps.CHIMP_TYPE_SPEARMAN,
                    PlayerRelationship.Enemy, owner);
                Runner.Require(pushers.Count == 0, "the ladder fixture must start without unrelated hostile Spearmen");
            }
            int defender = SpawnRegressionActor(enemy, target,
                expectLadderPush ? eChimps.CHIMP_TYPE_SPEARMAN : eChimps.CHIMP_TYPE_SWORDSMAN, onWall: true);
            int maceman = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN);
            uint defenderGlobal = ReadRegressionActorIdentity(defender), macemanGlobal = ReadRegressionActorIdentity(maceman);
            try
            {
                foreach (Wait wait in HoldRegressionDefender(defender, target)) yield return wait;
                foreach (Wait wait in SelectRegressionActors(new[] { maceman })) yield return wait;
                uint hitPoints = ReadRegressionUnitHealth(defender);
                using var pushTrace = expectLadderPush ?
                    new LadderDefenseObservation(maceman, macemanGlobal, defender, defenderGlobal, hitPoints) : null;
                using (UnitR3EventHooks.OnUnitKilledByMelee.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && args.AttackedUnitId == maceman)
                        AcceptLog.Info($"PATHFINDING_REGRESSION_LADDER_ATTACK_KILL target={maceman}/{macemanGlobal} " +
                            $"melee={DescribeRegressionActor(args.AttackingUnitId)}");
                }))
                using (UnitR3EventHooks.OnUnitKilledByProjectile.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && args.AttackedUnitId == maceman)
                        AcceptLog.Info($"PATHFINDING_REGRESSION_LADDER_ATTACK_KILL target={maceman}/{macemanGlobal} projectile={args.ProjectileId}");
                }))
                using (UnitR3EventHooks.OnUnitDelete.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && args.UnitId == (uint)maceman)
                    {
                        pushTrace?.Sample("delete-pre");
                        AcceptLog.Info($"PATHFINDING_REGRESSION_LADDER_ATTACK_DELETE target={maceman}/{macemanGlobal} actor={DescribeRegressionActor(maceman)}");
                    }
                }))
                {
                    bool marked = false;
                    string previousLadderState = null;
                    foreach (Wait wait in RegressionAttack(target, TribeAICommand.AttackUnit, defender, defenderGlobal, maceman,
                        () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender,
                        () =>
                        {
                            string ladderState = ReadRegressionLadderAttackState(maceman, macemanGlobal,
                                out _, out _, out _);
                            if (pushTrace != null)
                            {
                                pushTrace.Sample("render");
                                return pushTrace.Complete;
                            }
                            if (ladderState != previousLadderState)
                            {
                                previousLadderState = ladderState;
                                AcceptLog.Info($"PATHFINDING_REGRESSION_LADDER_ATTACK_STATE {ladderState} actor={DescribeRegressionActor(maceman)}");
                            }
                            if (!IsRegressionActorAlive(maceman, macemanGlobal))
                            {
                                if (!marked)
                                    AcceptLog.Info($"PATHFINDING_REGRESSION_LADDER_ATTACK_MARKED actor={DescribeRegressionActor(maceman)}");
                                marked = true;
                                return false;
                            }
                            return IsOnWall(maceman) && PathfindingShiftOrders.Tile(maceman).X >= wallCenter.X &&
                                !expectLadderPush && ReadRegressionUnitHealth(defender) < hitPoints;
                        }, viaClick, expectLadderPush ? "the pushed ladder retires and its undamaged climber falls" : null)) yield return wait;
                }
            }
            finally
            {
                RemoveRegressionActor(maceman, macemanGlobal);
                RemoveRegressionActor(defender, defenderGlobal);
            }
            yield return new Until("both ladder attack actors retired and released the fixture tiles", () =>
            {
                lock (WorldActions.Engine())
                    return RegressionIdentityRemoved(maceman, macemanGlobal) && RegressionIdentityRemoved(defender, defenderGlobal) &&
                        UnitIdAtRegressionTile(start) == 0 && UnitIdAtRegressionTile(target) == 0;
            });
        }

        private sealed class LadderDefenseObservation : IDisposable
        {
            private readonly int climber, defender;
            private readonly uint climberGlobal, defenderGlobal, defenderHealth;
            private readonly long session;
            private readonly Action<int> tick;
            private bool bound, pushed, fallen;
            private string error;

            internal LadderDefenseObservation(int climber, uint climberGlobal, int defender, uint defenderGlobal, uint defenderHealth)
            {
                this.climber = climber;
                this.climberGlobal = climberGlobal;
                this.defender = defender;
                this.defenderGlobal = defenderGlobal;
                this.defenderHealth = defenderHealth;
                session = FrameworkPlugin.Missions.Current.SessionId;
                tick = _ => Sample("tick");
                GameTimeManagerAPI.Instance.OnTick += tick;
            }

            internal void Sample(string phase)
            {
                lock (WorldActions.Engine())
                {
                    if (fallen || error != null || FrameworkPlugin.Missions.Current?.SessionId != session) return;
                    try
                    {
                        var state = ReadRegressionLadderAttackState(climber, climberGlobal,
                            out bool climbing, out bool ladderFalling, out bool actorFalling);
                        bool previouslyBound = bound;
                        bool previouslyPushed = pushed;
                        if (climbing) bound = true;
                        if (bound && ladderFalling) pushed = true;
                        if (pushed && actorFalling && IsRegressionActorAlive(defender, defenderGlobal) &&
                            ReadRegressionUnitHealth(defender) == defenderHealth) fallen = true;
                        if (bound != previouslyBound || pushed != previouslyPushed || fallen)
                            AcceptLog.Info($"PATHFINDING_LADDER_DEFENSE phase={phase} tick={GameTimeManagerAPI.Instance.GetElapsedMapTicks()} " +
                                $"climber={climber}/{climberGlobal} defender={defender}/{defenderGlobal} " +
                                $"bound={bound} pushed={pushed} fallen={fallen} {state}");
                    }
                    catch (Exception failure) { error = failure.Message; }
                }
            }

            internal bool Complete
            {
                get
                {
                    lock (WorldActions.Engine())
                    {
                        Runner.Require(error == null, "ladder defense observation failed: " + error);
                        return fallen;
                    }
                }
            }

            public void Dispose()
            {
                lock (WorldActions.Engine()) GameTimeManagerAPI.Instance.OnTick -= tick;
            }
        }

        private static unsafe bool RegressionIdentityRemoved(int id, uint global) =>
            !UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global;

        private static string ReadRegressionLadderAttackState(int actor, uint global) =>
            ReadRegressionLadderAttackState(actor, global, out _, out _, out _);

        private static unsafe string ReadRegressionLadderAttackState(int actor, uint global,
            out bool climbing, out bool ladderFalling, out bool actorFalling)
        {
            lock (WorldActions.Engine())
            {
                climbing = ladderFalling = actorFalling = false;
                if (!UnitAccess.TryGetById(actor, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global)
                    return "actor-removed";
                int slot = unit->r_SelectedConnectionRecordId;
                bool ladderPresent = UnitAccess.TryGetById(regressionLadderId, out GameUnit* ladder, out _) && ladder != null &&
                    ladder->r_GlobalId == regressionLadderGlobalId;
                bool registered = SlotlessLadderState.TryGet(regressionLadderId, regressionLadderGlobalId, out var slotless);
                // Native 19AB10 reads phase and signed progress before marking a fall on a missing ladder.
                const int fallingAIState = 0x70;
                // Slotless climb: native climb state with portal id 0 and the fixture ladder's private serial.
                climbing = SlotlessLadderState.TryGetClimb(unit, out var climbed) &&
                    climbed.Id == regressionLadderId && climbed.GlobalId == regressionLadderGlobalId;
                ladderFalling = ladderPresent && ladder->r_AIState == fallingAIState && ladder->r_IsKilledByProjectile != 0;
                // The pushed ladder is no longer installed, so the climb tick receives the inactive private record.
                actorFalling = !(registered && slotless.Installed) && unit->r_AIState == fallingAIState &&
                    unit->r_IsKilledByProjectile != 0 && unit->r_CurrentHealth == unit->r_MaxHealth;
                return $"phase={unit->r_InterestingTodo1} progress={unchecked((short)unit->N000000BF)} action={unit->r_AIState} " +
                    $"actorPortal={slot}/{unit->r_SelectedConnectionRecordGlobalId} deathMarker={unit->r_IsKilledByProjectile} " +
                    $"slotless=[{(registered ? slotless.ToString() : "missing")}] climbing={climbing} " +
                    $"stagedLadderAction={(ladderPresent ? ladder->r_AIState : -1)}";
            }
        }

        private static IEnumerable<Wait> HoldRegressionDefender(int defender, (int X, int Y) tile)
        {
            yield return new Until("enemy attack target is live", () => IsAlive(defender));
            lock (WorldActions.Engine())
            {
                int tribe = EnsureRegressionTribe(enemy, defender);
                Runner.Require(PathfindingShiftOrders.Tile(defender) == tile,
                    $"the enemy attack target has moved away from its fixture tile: {DescribeRegressionActor(defender)}");
                Runner.Require(GameTribeManagerAPI.Instance.SetStance(tribe, TribeStance.Hold),
                    "the enemy fixture must hold its target tile until melee contact");
            }
        }

        private static int EnsureRegressionTribe(int player, int actor)
        {
            int tribe = RegressionTribe(actor);
            if (tribe != 0) return tribe;
            var tribes = GameTribeManagerAPI.Instance;
            tribe = checked((int)tribes.Create(player));
            Runner.Require(tribe > 0 && tribes.AssignUnit(tribe, actor) && RegressionTribe(actor) == tribe,
                $"failed to assign fixture actor {actor} to its native tribe");
            return tribe;
        }

        private static IEnumerable<Wait> RegressionFortificationPriority(Step step)
        {
            string kind = step.Arg(0);
            string lead = step.Arg(1, "");
            string action = step.Arg(2, "");
            bool shiftAttack = action == "hud-shift";
            bool hudAttack = action == "hud" || shiftAttack;
            int buildingId = 0;
            (int X, int Y) sourceTile, start, target;
            if (kind == "wall")
            {
                int wallOffset = int.Parse(step.Arg(3, "-3"), System.Globalization.CultureInfo.InvariantCulture);
                target = (west, wallCenter.Y + wallOffset);
                sourceTile = (west - 3, target.Y);
                start = (west - 3, target.Y + 1);
                Runner.Require(regressionLadderId == 0 && RegressionRegion(start) != RegressionRegion(target),
                    "wall priority fixture must be closed to foot troops before adding its ladder");
            }
            else
            {
                eMappers mapper = kind == "tower" ? eMappers.MAPPER_TOWER2 : eMappers.MAPPER_GATE_STONE1A;
                var location = FindRegressionBuildingSite(west - 24, west - 8, wallCenter.Y - 11, wallCenter.Y + 11, mapper);
                PlaceRegressionBuilding(location, mapper);
                yield return new Until($"hostile {kind} exists at its staged footprint", () => RegressionBuildingGlobal(location) != 0);
                buildingId = BuildingIdAtRegressionTile(location);
                (sourceTile, target, start) = RegressionRoofSites(buildingId, location);
            }

            // First prove that the ground attacker alone can damage this same structure.
            eChimps groundAttackerType = kind == "wall" ? eChimps.CHIMP_TYPE_MACEMAN : eChimps.CHIMP_TYPE_KNIGHT;
            int attacker = SpawnRegressionActor(owner, start, groundAttackerType);
            uint attackerGlobal = ReadRegressionActorIdentity(attacker);
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { attacker })) yield return wait;
                foreach (Wait wait in RegressionAttackFortification(kind, target, buildingId, attacker)) yield return wait;
            }
            finally { RemoveRegressionActor(attacker, attackerGlobal); }
            yield return new Until("the attack-only control actor is removed", () => !IsRegressionActorAlive(attacker, attackerGlobal));

            bool roofProven = buildingId == 0;
            if (!roofProven)
                foreach (Wait wait in ProveRegressionRoofRoute(kind, buildingId, sourceTile, target, result => roofProven = result)) yield return wait;
            if (kind == "wall" && hudAttack)
                foreach (Wait wait in ProveOrdinaryWallMove(sourceTile, target)) yield return wait;
            if (action == "hud-blocked")
            {
                Runner.Require(kind == "wall", "the blocked HUD fixture uses a wall that the Assassin can climb but cannot damage");
                foreach (Wait wait in RegressionHudRejectWallAttack(sourceTile, target)) yield return wait;
                yield break;
            }

            var (climber, companion) = SpawnRegressionPair(lead, sourceTile, eChimps.CHIMP_TYPE_ARAB_ASSASIN,
                start, groundAttackerType, buildingId);
            uint climberGlobal = ReadRegressionActorIdentity(climber), companionGlobal = ReadRegressionActorIdentity(companion);
            try
            {
                foreach (Wait wait in SelectRegressionPair(lead, climber, companion)) yield return wait;
                if (buildingId != 0)
                    Runner.Require(IsRegressionActorOnRoof(climber, buildingId, sourceTile),
                        $"mixed {kind} climber does not stand at the verified source elevation: {DescribeRegressionActor(climber)}");
                Runner.Require(roofProven, $"fixture did not prove a direct native Move route to the exact {kind} roof tile");
                if (hudAttack)
                {
                    try
                    {
                        foreach (Wait wait in RegressionHudFortificationAttack(kind, target, buildingId, climber, companion, shiftAttack))
                            yield return wait;
                    }
                    finally
                    {
                        // The scenario enables the QoL toggle. A failed click must not arm the next fixture.
                        if (AttackHereSteps.ReadModes() == (5, 5)) MainViewModel.Instance.ButtonUnitAttackHereCommand.Execute(null);
                    }
                    yield break;
                }
                var before = ReadRegressionOrder(companion, companionGlobal);
                int tribe = RegressionTribe(climber);
                bool moved = false, attacked = false;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1 &&
                        (args.TileX, args.TileY) == target) moved = true;
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe &&
                        (args.AICommand == TribeAICommand.AttackBuilding || args.AICommand == TribeAICommand.AttackWallTileId)) attacked = true;
                }))
                {
                    (int File, int Image, int Command, int Detail) cursor = default;
                    foreach (Wait wait in RegressionClick(target, () => RegressionFortificationHover(kind, target, buildingId),
                        actual =>
                        {
                            cursor = actual;
                            AcceptLog.Info($"PATHFINDING_REGRESSION_FORTIFICATION_PICK kind={kind} building={buildingId} " +
                                DescribeRegressionCursor(target));
                        })) yield return wait;
                    Runner.Require(IsKeepMoveFeedback(cursor) && !attacked,
                        $"reachable {kind} roof must offer Move rather than Attack, got {cursor} attack={attacked}");
                    yield return new Until($"native Move reached the exact {kind} roof", () => moved && PathfindingShiftOrders.Tile(climber) == target);
                    Runner.Require(!attacked && ReadRegressionOrder(companion, companionGlobal) == before,
                        $"choosing Move to {kind} assigned an attack or changed the excluded ground attacker's order");
                }
            }
            finally
            {
                RemoveRegressionActor(climber, climberGlobal);
                RemoveRegressionActor(companion, companionGlobal);
            }
            AcceptLog.Info($"PATHFINDING_REGRESSION_RESULT fortification-priority kind={kind} tile={target} building={buildingId}");
        }

        private static IEnumerable<Wait> ProveRegressionRoofRoute(string kind, int buildingId,
            (int X, int Y) source, (int X, int Y) target, Action<bool> record)
        {
            int assassin = SpawnRegressionActor(owner, source, eChimps.CHIMP_TYPE_ARAB_ASSASIN, buildingId);
            uint global = ReadRegressionActorIdentity(assassin);
            bool accepted = false;
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { assassin })) yield return wait;
                Runner.Require(IsRegressionActorOnRoof(assassin, buildingId, source),
                    $"native roof control failed to place the Assassin on {kind}: {DescribeRegressionActor(assassin)}");
                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.UnitId == assassin && (args.TileX, args.TileY) == target && args.ReturnValue == 1)
                        accepted = true;
                }))
                {
                    int startTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    lock (WorldActions.Engine()) MoveRegressionActor(assassin, target);
                    yield return new Until("direct native Assassin roof control settled", () =>
                        IsRegressionActorOnRoof(assassin, buildingId, target) || Volatile.Read(ref FrameworkPlugin.Ticks) >= startTick + 150);
                    bool arrived = IsRegressionActorOnRoof(assassin, buildingId, target);
                    record(accepted && arrived);
                    AcceptLog.Info($"PATHFINDING_REGRESSION_ROOF_CONTROL kind={kind} source={source} target={target} " +
                        $"accepted={accepted} arrived={arrived} actor={DescribeRegressionActor(assassin)}");
                }
            }
            finally { RemoveRegressionActor(assassin, global); }
            yield return new Until("the direct roof control actor is removed", () => !IsRegressionActorAlive(assassin, global));
        }

        private static unsafe bool IsRegressionActorOnRoof(int id, int buildingId, (int X, int Y) tile)
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                int tileId = tiles.GetTileId(tile.X, tile.Y);
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
                    (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) == tile && tiles.GetTileBuildingId(tileId) == buildingId &&
                    unit->r_HeightElevation == tiles.GetTileHeight(tileId);
            }
        }

        private static IEnumerable<Wait> RegressionAttackFortification(string kind, (int X, int Y) target, int buildingId, int attacker)
        {
            if (kind != "wall")
            {
                uint global = RegressionBuildingGlobal(target);
                int health = ReadRegressionBuildingHealth(buildingId, global);
                foreach (Wait wait in RegressionAttack(target, TribeAICommand.AttackBuilding, buildingId, global, attacker,
                    () => RegressionFortificationHover(kind, target, buildingId),
                    () => ReadRegressionBuildingHealth(buildingId, global) < health)) yield return wait;
                yield break;
            }

            var tiles = GameTileManagerAPI.Instance;
            int tileId = tiles.GetTileId(target.X, target.Y);
            byte damage = tiles.GetDamageLayer()[tileId];
            foreach (Wait wait in RegressionAttack(target, TribeAICommand.AttackWallTileId, tileId, 0, attacker,
                () => RegressionFortificationHover(kind, target, buildingId),
                () => tiles.GetDamageLayer()[tileId] != damage)) yield return wait;
        }

        private static bool RegressionFortificationHover(string kind, (int X, int Y) target, int buildingId) => kind == "wall"
            ? CursorMatchesTile(target) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0
            : GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == buildingId;

        private static unsafe string DescribeRegressionCursor((int X, int Y) target)
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                var cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
                if (cursor == null) return "cursor=missing";
                int expected = tiles.GetTileId(target.X, target.Y);
                string tileState = DescribeRegressionCursorTile(expected);
                int picked = unchecked((int)cursor->r_MouseTileId2);
                return $"requested={target}/{expected} {tileState} mouse=({cursor->r_MouseTileX},{cursor->r_MouseTileY}) " +
                    $"tile0={cursor->r_MouseTileId} tile2={picked} {DescribeRegressionCursorTile(picked)} " +
                    $"buildingTile={cursor->r_HoverOverBuildingTileId} hoverBuilding={cursor->r_HoverOverBuildingId} " +
                    $"hoverUnit={cursor->r_HoverOverUnitId} hoverWall={cursor->r_HoveringOverWall} mode={ReadRegressionCommandMode()}";
            }
        }

        private static unsafe string DescribeRegressionCursorTile(int tile)
        {
            const int nativeAvailabilityWidth = 800;
            var tiles = GameTileManagerAPI.Instance;
            var regions = tiles.GetPathConnectionLayer();
            if ((uint)tile >= regions.Length) return "[invalid tile]";
            var coordinate = tiles.GetTileVectorFromId(tile);
            var runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            int availability = -1;
            if (runtime != null && (uint)coordinate.X < nativeAvailabilityWidth && (uint)coordinate.Y < nativeAvailabilityWidth &&
                AccessTools.Field(runtime.GetType(), "movementTargetAvailability")?.GetValue(runtime) is Pointer boxed)
            {
                var data = (byte*)Pointer.Unbox(boxed);
                if (data != null) availability = data[coordinate.Y * nativeAvailabilityWidth + coordinate.X];
            }
            return $"[point={coordinate.X},{coordinate.Y} flags=0x{(uint)tiles.GetTilePropertyFlag(tile):X} " +
                $"height={tiles.GetTileHeight(tile)} region={regions[tile]} footprint={tiles.GetTileBuildingId(tile)} available={availability}]";
        }

        private static object ReadRegressionCommandMode()
        {
            var runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            var mode = runtime == null ? null : AccessTools.Field(runtime.GetType(), "manualGroundCommandMode")?.GetValue(runtime);
            return mode == null ? null : AccessTools.Method(mode.GetType(), "Read", Type.EmptyTypes)?.Invoke(mode, null);
        }

        private static unsafe ((int X, int Y) RoofStart, (int X, int Y) RoofTarget, (int X, int Y) GroundStart)
            RegressionRoofSites(int buildingId, (int X, int Y) location)
        {
            lock (WorldActions.Engine())
            {
                if (!BuildingAccess.TryGetById(buildingId, out GameBuilding* entry, out _) || entry == null)
                    throw new StepFailure("roof fixture lost its building identity");
                var tiles = GameTileManagerAPI.Instance;
                int startX = entry->r_TilePositionXBegin, startY = entry->r_TilePositionYBegin;
                int size = (int)entry->r_OccupyTileGridSize;
                var roofs = new List<((int X, int Y) Tile, int Region)>();
                for (int y = startY; y < startY + size; y++)
                for (int x = startX; x < startX + size; x++)
                {
                    int tileId = tiles.GetTileId(x, y);
                    if (tiles.GetTileBuildingId(tileId) == buildingId &&
                        (tiles.GetTilePropertyFlag(tileId) & (TilePropertyFlag.IsElevated | TilePropertyFlag.IsWall)) != 0 &&
                        RegressionRegion((x, y)) > 0) roofs.Add(((x, y), RegressionRegion((x, y))));
                }
                var target = roofs.OrderBy(roof => Math.Abs(roof.Tile.X - location.X) + Math.Abs(roof.Tile.Y - location.Y))
                    .FirstOrDefault(candidate => roofs.Any(roof => roof.Tile != candidate.Tile && roof.Region == candidate.Region));
                Runner.Require(target.Region > 0, "fortification must expose two standable roof tiles in a shared component");
                var first = roofs.First(roof => roof.Tile != target.Tile && roof.Region == target.Region);
                var ground = (X: startX - 3, Y: target.Tile.Y);
                Runner.Require(IsFreeGround(ground.X, ground.Y), "fortification ground attacker must start on ordinary land");
                AcceptLog.Info($"PATHFINDING_REGRESSION_ROOF building={buildingId} roof={first.Tile}->{target.Tile} " +
                    $"ground={ground} components={target.Region}/{RegressionRegion(ground)}");
                return (first.Tile, target.Tile, ground);
            }
        }

        private static IEnumerable<Wait> RegressionBuildingBeyondMoat(Step step)
        {
            int moatOwner = PrepareRegressionMoatFixture(step.Arg(0, "own") == "allied");
            string lead = step.Arg(1, "");
            Runner.Require(!GamePlayerManagerAPI.Instance.IsPlayerAlliedTo(owner, enemy), "moat attack target must belong to a hostile player");
            foreach (Wait wait in FinishKeepMoatTerrain(moatOwner)) yield return wait;
            var target = FindRegressionBuildingSite(east + 4, east + 15, north + 2, south - 3, eMappers.MAPPER_HOVEL);
            PlaceRegressionBuilding(target, eMappers.MAPPER_HOVEL);
            yield return new Until("hostile hovel is live outside the completed own moat", () => RegressionBuildingGlobal(target) != 0);
            int buildingId = BuildingIdAtRegressionTile(target);
            uint global = RegressionBuildingGlobal(target);
            int health = ReadRegressionBuildingHealth(buildingId, global);
            var start = FindKeepInteriorStart((west + KeepMoatBrushWidth, north + KeepMoatBrushWidth,
                east - KeepMoatBrushWidth, south - KeepMoatBrushWidth));
            var attackShore = (target.X - 1, target.Y);
            Runner.Require(RegressionRegion(attackShore) > 0 && RegressionRegion(start) != RegressionRegion(attackShore),
                "the hovel approach and interior start must lie on opposite sides of the completed moat");
            var (maceman, rider) = SpawnRegressionPair(lead, start, eChimps.CHIMP_TYPE_MACEMAN,
                (start.X + 1, start.Y), eChimps.CHIMP_TYPE_KNIGHT);
            uint macemanGlobal = ReadRegressionActorIdentity(maceman), riderGlobal = ReadRegressionActorIdentity(rider);
            try
            {
                if (step.Arg(2, "") == "blocked-control")
                    foreach (Wait wait in RejectRegressionMoatAttack(target, buildingId, global, rider, riderGlobal)) yield return wait;
                foreach (Wait wait in SelectRegressionPair(lead, maceman, rider)) yield return wait;
                var before = ReadRegressionOrder(rider, riderGlobal);
                foreach (Wait wait in RegressionAttack(target, TribeAICommand.AttackBuilding, buildingId, global, maceman,
                    () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == buildingId,
                    () => PathfindingShiftOrders.Tile(maceman).X > east && ReadRegressionBuildingHealth(buildingId, global) < health)) yield return wait;
                Runner.Require(ReadRegressionOrder(rider, riderGlobal) == before, "attack across the moat changed the excluded rider's order or position");
            }
            finally { ReleaseRegressionActors((maceman, macemanGlobal), (rider, riderGlobal)); }
        }

        private static IEnumerable<Wait> RejectRegressionMoatAttack((int X, int Y) target, int buildingId, uint global, int rider, uint riderGlobal)
        {
            foreach (Wait wait in SelectRegressionActors(new[] { rider })) yield return wait;
            var before = ReadRegressionOrder(rider, riderGlobal);
            int tribe = RegressionTribe(rider);
            bool accepted = false;
            using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.AICommand == TribeAICommand.AttackBuilding &&
                    args.TargetValue1 == buildingId && args.TargetValue2 == unchecked((int)global) && args.ReturnValue == 1) accepted = true;
            }))
            {
                int health = ReadRegressionBuildingHealth(buildingId, global);
                (int File, int Image, int Command, int Detail) cursor = default;
                foreach (Wait wait in RegressionClick(target, () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == buildingId,
                    actual => cursor = actual)) yield return wait;
                int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until("the blocked native Attack has made no change after dispatch", () =>
                    Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
                Runner.Require(cursor == (0xAC, 0x41, 0x11, -10) && !accepted && ReadRegressionOrder(rider, riderGlobal) == before &&
                    ReadRegressionBuildingHealth(buildingId, global) == health,
                    $"all-excluded moat Attack changed state: cursor={cursor} accepted={accepted} actor={DescribeRegressionActor(rider)}");
                AcceptLog.Info($"PATHFINDING_REGRESSION_RESULT blocked-moat-attack target={buildingId}/{global} actor={rider}/{riderGlobal} oldOrder={before}");
            }
        }

        private static unsafe int PrepareRegressionMoatFixture(bool allied)
        {
            RequireCursorLayout();
            ReadEffectiveSettings(moats: true);
            Runner.Require(APIShared.Simulation.PeaceTimeState.TryGetActive(out bool peace) && !peace,
                "the moat attack requires peace time disabled");
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                owner = WorldActions.Local();
                int[] others = players.GetAlivePlayerIds().Where(id => id != owner && players.GetPlayerKeepId(id) > 0)
                    .OrderBy(id => id).ToArray();
                Runner.Require(others.Length >= (allied ? 2 : 1), "the moat attack fixture requires a separate target owner");
                int moatOwner = allied ? others[0] : owner;
                enemy = allied ? others[1] : others[0];
                if (allied)
                {
                    int localTeam = players.GetPlayerTeam(owner);
                    if (localTeam == 0)
                    {
                        players.SetPlayerTeam(owner, 1);
                        localTeam = 1;
                    }
                    players.SetPlayerTeam(enemy, localTeam == 1 ? 2 : 1);
                    players.SetPlayerTeam(moatOwner, localTeam);
                    Runner.Require(players.IsPlayerAlliedTo(owner, moatOwner), "the moat owner and selected attackers must be allies");
                }
                BindFixtureKeep(moatOwner);
                FindKeepMoatBounds();
                source = FindKeepMoatStart();
                return moatOwner;
            }
        }

        private static (int X, int Y) FindRegressionBuildingSite(int minX, int maxX, int minY, int maxY, eMappers mapper)
        {
            var tiles = GameTileManagerAPI.Instance;
            int footprint = BuildingScales.GetScale(mapper);
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
                if (IsFreeGround(x, y) && Enumerable.Range(y - 1, footprint + 2).All(row =>
                    Enumerable.Range(x - 3, footprint + 4).All(column => IsFreeGround(column, row) &&
                        tiles.GetTileHeight(tiles.GetTileId(column, row)) == tiles.GetTileHeight(tiles.GetTileId(x, y)))))
                    return (x, y);
            throw new StepFailure($"no clear flat regression footprint for {mapper}");
        }

        private static IEnumerable<Wait> RegressionAttack((int X, int Y) target, TribeAICommand command, int subject, uint global,
            int actor, Func<bool> hoverMatches, Func<bool> physicalResult, bool viaClick = true, string physicalWaitLabel = null,
            (int X, int Y)? queuedAfterMove = null)
        {
            int tribe = RegressionTribe(actor);
            object queue = queuedAfterMove.HasValue
                ? GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processExtendedShiftCommandQueueRuntime") : null;
            FieldInfo queueDispatch = queue == null ? null : AccessTools.Field(queue.GetType(), "internalDispatch");
            Runner.Require(!queuedAfterMove.HasValue || queueDispatch?.FieldType == typeof(bool), "the Shift dispatch marker is unavailable");
            bool delivered = false;
            long result = 0;
            // Diagnostics for a missing order: every order of the actor's tribe while waiting. A Pre without its
            // Post means a later Pre subscriber skipped the original (veto); SkipOriginalFunction is as seen here.
            var orders = new List<string>();
            void RecordOrder(string order)
            {
                lock (orders) if (orders.Count < 32) orders.Add(AcceptLog.Stamp(order));
            }
            bool OrderTribe(int id) => id == tribe || id == RegressionTribe(actor);
            using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (OrderTribe(args.TribeId))
                    RecordOrder($"MoveHere {args.Phase} tribe={args.TribeId} tile=({args.TileX},{args.TileY}) newOrder={args.IsNewOrder} " +
                        $"moveType={args.MoveType} skip={args.SkipOriginalFunction} result={args.ReturnValue}");
            }))
            using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (OrderTribe(args.TribeId))
                    RecordOrder($"WithTarget {args.Phase} tribe={args.TribeId} command={args.AICommand} target={args.TargetValue1}/{args.TargetValue2} " +
                        $"skip={args.SkipOriginalFunction} result={args.ReturnValue}");
            }))
            using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Post && args.AICommand == command &&
                    (queuedAfterMove.HasValue ? (bool)queueDispatch.GetValue(queue) && args.TribeId == RegressionTribe(actor) : args.TribeId == tribe) &&
                    args.TargetValue1 == subject && (global == 0 || args.TargetValue2 == unchecked((int)global)))
                {
                    result = args.ReturnValue;
                    delivered = true;
                }
            }))
            {
                if (viaClick)
                {
                    (int File, int Image, int Command, int Detail) cursor = default;
                    foreach (Wait wait in RegressionClick(target, hoverMatches, actual => cursor = actual,
                        command == TribeAICommand.AttackUnit ? subject : 0)) yield return wait;
                    // Native object attacks publish this command and sprite; movement can share them with detail zero.
                    Runner.Require(cursor.File == 0x6B && cursor.Image == 0x20 && cursor.Command == 9 && cursor.Detail > 0,
                        $"{command} cursor for {subject}/{global} was {cursor}");
                }
                else if (queuedAfterMove is { } first)
                {
                    lock (WorldActions.Engine())
                    {
                        var begin = PathfindingShiftOrders.Tile(actor);
                        Runner.Require(IsFreeGround(first.X, first.Y) && RegressionRegion(begin) == RegressionRegion(first),
                            "the preparatory Shift move needs a distinct reachable dry destination");
                        var director = EditorDirector.instance;
                        Runner.Require(director != null, "the native input context is missing");
                        bool oldShift = director.shiftPressed;
                        var tribes = GameTribeManagerAPI.Instance;
                        director.shiftPressed = true;
                        try
                        {
                            Runner.Require(tribes.IssueMoveHereCommand(tribe, first.X, first.Y, tribeMoveType: TribeMoveType.DefaultInSync),
                                "the preparatory Shift move was rejected");
                            Runner.Require(tribes.IssueTargettedCommand(tribe, command, subject, unchecked((int)global)),
                                "the following Shift attack was not inserted");
                            Runner.Require(!delivered, "Shift attack executed immediately instead of waiting for movement");
                        }
                        finally { director.shiftPressed = oldShift; }
                    }
                }
                else
                {
                    lock (WorldActions.Engine())
                        Runner.Require(GameTribeManagerAPI.Instance.IssueTargettedCommand(tribe, command, subject, unchecked((int)global)),
                            $"native direct control rejected {command} for {subject}/{global}");
                }
                bool posted = false;
                try
                {
                    yield return new Until($"native {command} posted for {subject}/{global}", () => delivered);
                    posted = true;
                }
                finally
                {
                    if (!posted)
                    {
                        string[] seen;
                        lock (orders) seen = orders.ToArray();
                        // With INPUT_CLICK_TRACE: empty/foreign underCursor = input, correct list but MoveHere =
                        // product cursor, AttackUnit Pre without Post = veto by a Pre subscriber.
                        AcceptLog.Info($"PATHFINDING_REGRESSION_ORDER_MISSING command={command} target={subject}/{global} " +
                            $"input={(viaClick ? "click" : "direct")} tribe={tribe} actor={DescribeRegressionActor(actor)} orders={seen.Length}");
                        foreach (string order in seen) AcceptLog.Info("PATHFINDING_REGRESSION_ORDER_SEEN " + order);
                    }
                }
                Runner.Require(result == 1, $"native {command} returned {result} for {subject}/{global}");
                bool completed = false;
                try
                {
                    yield return new Until(physicalWaitLabel ?? $"actor {actor} crossed the barrier and damaged {subject}/{global}", physicalResult);
                    completed = true;
                }
                finally
                {
                    if (!completed)
                    {
                        string health = command switch
                        {
                            TribeAICommand.AttackUnit => ReadRegressionUnitHealth(subject).ToString(),
                            TribeAICommand.AttackBuilding => ReadRegressionBuildingHealth(subject, global).ToString(),
                            _ => "n/a"
                        };
                        AcceptLog.Info($"PATHFINDING_REGRESSION_ATTACK_PENDING command={command} target={subject}/{global} " +
                            $"input={(viaClick ? "click" : "direct")} actor={DescribeRegressionActor(actor)} result={result} targetHealth={health}");
                    }
                }
            }
            AcceptLog.Info($"PATHFINDING_REGRESSION_RESULT command={command} input={(viaClick ? "click" : "direct")} target={subject}/{global} tile={target} actor={actor} result={result}");
        }

        private static IEnumerable<Wait> RegressionClick((int X, int Y) target, Func<bool> hoverMatches,
            Action<(int File, int Image, int Command, int Detail)> recordCursor, int unitId = 0, bool shift = false,
            Func<(int File, int Image, int Command, int Detail), bool> hoverOnly = null, bool? overTopHalf = null,
            bool missUnitPickAfterPress = false)
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            lock (WorldActions.Engine())
            {
                if (unitId == 0) InputSteps.HoverMapTile(target.X, target.Y, overTopHalf);
                else InputSteps.HoverMapUnit(target.X, target.Y, unitId);
            }
            bool loggedMiss = false;
            try
            {
                int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                (int File, int Image, int Command, int Detail)? settledCursor = null;
                int settledTick = 0;
                yield return new Until("native hover resolved the actual regression fixture target", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        int elapsed = now - hoverTick;
                        if (elapsed < 4) return false;
                        if (hoverMatches())
                        {
                            // The hover target resolves before the frame's cursor feedback follows it
                            // (series 10: one stale move cursor, attack cursor a few ms later); the cursor
                            // is sampled only after it stayed unchanged for 3 simulation ticks.
                            var feedback = ReadCursorFeedback();
                            if (settledCursor != feedback) { settledCursor = feedback; settledTick = now; }
                            else if (now - settledTick >= 3) return true;
                            Runner.Require(elapsed < 120, "cursor feedback over the fixture target did not settle after 120 simulation ticks");
                            return false;
                        }
                        else settledCursor = null;
                        if (elapsed >= 20 && !loggedMiss)
                        {
                            loggedMiss = true;
                            var player = GamePlayerManagerAPI.Instance;
                            AcceptLog.Info($"PATHFINDING_REGRESSION_HOVER_MISS target={target} expectedUnit={unitId} " +
                                $"tileUnit={UnitIdAtRegressionTile(target)} rawUnit={player.GetHoveredUnitId()} " +
                                $"building={player.GetHoveredBuildingId()} feedback={ReadCursorFeedback()} pick={InputSteps.LastPick}");
                        }
                        Runner.Require(elapsed < 120, "native target under the cursor did not match the fixture after 120 simulation ticks");
                        return false;
                    }
                });
                // The native cursor function clears the command before it decides, so a read beside the engine can be torn.
                (int File, int Image, int Command, int Detail) cursor;
                lock (WorldActions.Engine()) cursor = ReadCursorFeedback();
                recordCursor(cursor);
                AcceptLog.Info($"PATHFINDING_REGRESSION_CURSOR target={target} feedback={cursor}" + (overTopHalf.HasValue ? $" overTopHalf={overTopHalf}" : ""));
                // hoverOnly: the caller only needs the settled cursor for this feedback (no click).
                if (hoverOnly?.Invoke(cursor) == true) yield break;
                foreach (Wait wait in InputSteps.ClickTile(target.X, target.Y, !ConfigSettings.Settings_SH1RTSControls, shift,
                    missUnitPickAfterPress)) yield return wait;
            }
            finally { lock (WorldActions.Engine()) InputSteps.ClearMapHover(); }
        }

        private static IEnumerable<Wait> SelectRegressionActors(int[] actors, int expectedLeader = 0)
        {
            yield return new Until("all command fixture actors are spawned", () => actors.All(IsAlive));
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
            // SetSelectedChimps only queues a one-shot gesture without feedback; a lost or superseded
            // gesture is re-issued a bounded number of times, and every miss is diagnosed in the log.
            var total = new RegressionTickWindow();
            var issued = new RegressionTickWindow();
            int retries = 0;
            bool reported = false;
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(actors.ToList()), "regression fixture selection refused");
            yield return new Until("native roster contains exactly the intended command actors", () =>
            {
                CloseSyntheticBox();
                // An earlier roster stays published until the gesture's TroopSelection calls have run.
                string unmet = issued.Ticks < 4 ? "selection gesture still settling" : RegressionSelectionUnmet(actors);
                if (unmet == null) return true;
                if (!reported && total.Elapsed(60, 20))
                {
                    reported = true;
                    LogRegressionSelectionMiss("report", total, retries, unmet, actors);
                }
                if (total.Elapsed(150, 60) || Runner.RemainingStepMs < 1000)
                {
                    // A re-issue may still be settling; name the roster's own unmet part when it has one.
                    unmet = RegressionSelectionUnmet(actors) ?? unmet;
                    LogRegressionSelectionMiss("timeout", total, retries, unmet, actors);
                    throw new StepFailure($"native roster did not contain exactly the intended command actors after " +
                        $"{total.Ticks} ticks/{total.Frames} frames and {retries} re-issues: {unmet}");
                }
                if (retries < RegressionSelectionRetries && issued.Elapsed(30, 10))
                {
                    retries++;
                    AcceptLog.Info($"PATHFINDING_REGRESSION_SELECTION_RETRY attempt={retries}/{RegressionSelectionRetries} " +
                        $"ticks={total.Ticks} frames={total.Frames} unmet={unmet} request=[{string.Join(",", actors)}]");
                    Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(actors.ToList()), "regression fixture selection refused");
                    issued.Restart();
                }
                return false;
            });
            if (actors.Length > 1 && LocalSelectionAPI.TryCapture(WorldActions.Local(), out var roster))
            {
                int tribe = RegressionTribe(actors[0]);
                int leader = GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe);
                AcceptLog.Info($"PATHFINDING_REGRESSION_SELECTION request=[{string.Join(",", actors)}] tribe={tribe} " +
                    $"roster=[{string.Join(",", Enumerable.Range(0, roster.Count).Select(i => roster[i].UnitId))}] " +
                    $"leader={leader} expectedLeader={expectedLeader}");
                Runner.Require(expectedLeader == 0 || leader == expectedLeader,
                    $"native tribe chose leader {leader}, expected {expectedLeader} from fixture creation order");
            }
        }

        private const int RegressionSelectionRetries = 3;
        private const int SelectionBoxAction = 8;

        // Unity thread. SetSelectedChimps plays a press, drag and release to the engine only. When the press selects a unit, Vanilla
        // reports completeSelectionBox and GameData opens the selection box (CurrentAction 8), which only Unity's mouse-up closes.
        // The engine then sees selection_on forever and 0x8C5F0 (0x8EFCD) decides no ground command: cursor 0x6B/0, no order.
        // No button is down here, so the box ends as that mouse-up would end it.
        private static void CloseSyntheticBox()
        {
            if (MainControls.instance?.CurrentAction != SelectionBoxAction || UnityEngine.Input.GetMouseButton(0)) return;
            TroopSelector.instance.endSelection();
            MainControls.instance.CurrentAction = 0;
            AcceptLog.Info("PATHFINDING_REGRESSION_BOX_CLOSED left open by the synthetic selection");
        }

        // Fixture actors marked for deletion keep their native slot until Vanilla zeroes it; their IDs can
        // then be reused by the next fixture. Entries belong to one mission session.
        private static readonly List<(long Session, int Id, uint Global)> regressionRemovedActors = new List<(long, int, uint)>();
        private static long regressionSelectionClearSession;

        // Counts game ticks and Unity frames together: at high speed several ticks can share one frame,
        // while the queued selection gesture advances per managed TroopSelection call.
        private sealed class RegressionTickWindow
        {
            private int startTick, startFrame;
            internal RegressionTickWindow() => Restart();
            internal void Restart()
            {
                startTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                startFrame = UnityEngine.Time.frameCount;
            }
            internal int Ticks => Volatile.Read(ref FrameworkPlugin.Ticks) - startTick;
            internal int Frames => UnityEngine.Time.frameCount - startFrame;
            internal bool Elapsed(int ticks, int frames) => Ticks >= ticks && Frames >= frames;
        }

        // Returns the first unmet part of the selection contract, or null when the roster matches.
        private static string RegressionSelectionUnmet(int[] actors)
        {
            // The selection is the local player's, who owns no wall fixture on the second peer of a paired test.
            int local = WorldActions.Local();
            if (!LocalSelectionAPI.TryCapture(local, out var selection))
                return $"local roster of player {local} is not available";
            int[] roster = Enumerable.Range(0, selection.Count).Select(i => selection[i].UnitId).ToArray();
            int[] extra = roster.Where(id => !actors.Contains(id)).ToArray();
            if (roster.Length != actors.Length || extra.Length > 0)
                return $"roster mismatch count={roster.Length}/{actors.Length} " +
                    $"missing=[{string.Join(",", actors.Where(id => !roster.Contains(id)))}] extra=[{string.Join(",", extra)}]";
            int[] tribes = actors.Select(RegressionTribe).ToArray();
            if (tribes.Any(tribe => tribe <= 0))
                return $"an actor has no live tribe tribes=[{string.Join(",", tribes)}]";
            if (tribes.Any(tribe => tribe != tribes[0]))
                return $"actors are not in one tribe tribes=[{string.Join(",", tribes)}]";
            return null;
        }

        private static string CaptureRegressionRoster(out int[] roster)
        {
            roster = Array.Empty<int>();
            if (!LocalSelectionAPI.TryCapture(WorldActions.Local(), out var selection)) return "unavailable";
            roster = Enumerable.Range(0, selection.Count).Select(i => selection[i].UnitId).ToArray();
            return $"[{string.Join(",", roster)}] count={selection.Count}";
        }

        private static void LogRegressionSelectionMiss(string phase, RegressionTickWindow total, int retries, string unmet, int[] actors)
        {
            string roster = CaptureRegressionRoster(out int[] ids);
            // Roster entries outside the request are described too: they reveal stale or reused fixture slots.
            string described = string.Join(" | ", actors.Concat(ids.Where(id => !actors.Contains(id))).Select(DescribeRegressionActor));
            AcceptLog.Warn($"PATHFINDING_REGRESSION_SELECTION_MISS phase={phase} ticks={total.Ticks} frames={total.Frames} " +
                $"retries={retries}/{RegressionSelectionRetries} unmet={unmet} owner={owner} request=[{string.Join(",", actors)}] " +
                $"roster={roster} actors={described}");
        }

        private static unsafe bool RegressionActorSlotHeld(int id, uint global)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null &&
                    unit->r_GlobalId == global && unit->r_AliveState != AliveState.None;
        }

        // Waits until the previous fixture's removed actors have left their native slots and a selection
        // clear requested by ReleaseRegressionActors has emptied the roster.
        private static IEnumerable<Wait> AwaitRegressionCleanup()
        {
            long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            regressionRemovedActors.RemoveAll(actor => actor.Session != session);
            bool clearPending = regressionSelectionClearSession == session && session != 0;
            if (regressionRemovedActors.Count == 0 && !clearPending) yield break;
            var total = new RegressionTickWindow();
            var issued = new RegressionTickWindow();
            int retries = 0;
            bool reported = false;
            yield return new Until("previous fixture actors are gone and the cleared selection is empty", () =>
            {
                var held = regressionRemovedActors.Where(actor => RegressionActorSlotHeld(actor.Id, actor.Global)).ToArray();
                string roster = CaptureRegressionRoster(out int[] ids);
                bool empty = !clearPending || roster != "unavailable" && ids.Length == 0;
                if (held.Length == 0 && empty) return true;
                string unmet = (held.Length > 0 ? $"old actors still present=[{string.Join(",", held.Select(a => $"{a.Id}/{a.Global}"))}] " : "") +
                    (empty ? "" : $"selection not empty roster={roster}");
                bool timeout = total.Elapsed(240, 80) || Runner.RemainingStepMs < 1000;
                if (!reported && total.Elapsed(60, 20) || timeout)
                {
                    reported = true;
                    AcceptLog.Warn($"PATHFINDING_REGRESSION_CLEANUP_MISS phase={(timeout ? "timeout" : "report")} ticks={total.Ticks} " +
                        $"frames={total.Frames} clearRetries={retries}/{RegressionSelectionRetries} unmet={unmet} " +
                        $"actors={string.Join(" | ", held.Select(a => a.Id).Concat(ids).Distinct().Select(DescribeRegressionActor))}");
                }
                if (timeout)
                    throw new StepFailure($"previous fixture cleanup did not finish after {total.Ticks} ticks/{total.Frames} frames: {unmet}");
                if (!empty && retries < RegressionSelectionRetries && issued.Elapsed(30, 10))
                {
                    retries++;
                    AcceptLog.Info($"PATHFINDING_REGRESSION_SELECTION_CLEAR_RETRY attempt={retries}/{RegressionSelectionRetries} roster={roster}");
                    Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(new List<int>()), "regression selection clear refused");
                    issued.Restart();
                }
                return false;
            });
            regressionRemovedActors.Clear();
            regressionSelectionClearSession = 0;
        }

        // Clears the native selection before deleting, so the next fixture never inherits these actors as selected.
        private static void ReleaseRegressionActors(params (int Id, uint Global)[] actors)
        {
            regressionSelectionClearSession = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            GamePlayerManagerAPI.Instance.SetSelectedChimps(new List<int>());
            foreach (var actor in actors)
                if (actor.Id != 0) RemoveRegressionActor(actor.Id, actor.Global);
        }

        private static IEnumerable<Wait> SelectRegressionPair(string lead, int capable, int companion)
        {
            if (companion == 0) return SelectRegressionActors(new[] { capable });
            if (lead == "capable-first") return SelectRegressionActors(new[] { capable, companion }, capable);
            return SelectRegressionActors(new[] { companion, capable }, lead == "companion-first" ? companion : 0);
        }

        private static (int Capable, int Companion) SpawnRegressionPair(string lead,
            (int X, int Y) capableTile, eChimps capableType, (int X, int Y) companionTile,
            eChimps companionType, int onBuilding = 0)
        {
            // Native roster sorting has used unit IDs even if the original drag order differed.
            if (lead == "companion-first")
            {
                int companion = SpawnRegressionActor(owner, companionTile, companionType);
                return (SpawnRegressionActor(owner, capableTile, capableType, onBuilding), companion);
            }
            return (SpawnRegressionActor(owner, capableTile, capableType, onBuilding),
                SpawnRegressionActor(owner, companionTile, companionType));
        }

        private static unsafe int SpawnRegressionActor(int player, (int X, int Y) tile, eChimps type,
            int onBuilding = 0, bool onWall = false, int wallOwner = 0)
        {
            lock (WorldActions.Engine())
            {
                var tiles = GameTileManagerAPI.Instance;
                bool clear = onWall ? IsStressWall(tiles, tile.X, tile.Y, wallOwner) && UnitIdAtRegressionTile(tile) == 0 :
                    onBuilding == 0 ? IsFreeGround(tile.X, tile.Y) :
                        BuildingIdAtRegressionTile(tile) == onBuilding && UnitIdAtRegressionTile(tile) == 0;
                Runner.Require(clear,
                    $"regression fixture spawn {tile} is occupied or not on the required surface");
                int unitId = checked((int)GameUnitManagerAPI.Instance.CreateUnitLocal(player, player, tile.X, tile.Y,
                    tiles.GetTileHeight(tiles.GetTileId(tile.X, tile.Y)), type));
                Runner.Require(unitId > 0 && UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) && unit != null &&
                    unit->r_UnitChimp == type && (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) == tile,
                    $"regression fixture did not create {type} at {tile}");
                return unitId;
            }
        }

        private static void PlaceRegressionBuilding((int X, int Y) tile, eMappers mapper)
        {
            lock (WorldActions.Engine())
                // variation: also builds gates, which may read the value as their direction, so the tested 0 stays.
                GameBuildingManagerAPI.Instance.CreatePrefab(enemy, tile.X, tile.Y, mapper, BuildingScales.GetScale(mapper), 0, true, true);
        }

        private static int UnitIdAtRegressionTile((int X, int Y) tile)
        {
            var tiles = GameTileManagerAPI.Instance;
            return tiles.GetTileUnitId(tiles.GetTileId(tile.X, tile.Y));
        }

        private static int BuildingIdAtRegressionTile((int X, int Y) tile)
        {
            var tiles = GameTileManagerAPI.Instance;
            return tiles.GetTileBuildingId(tiles.GetTileId(tile.X, tile.Y));
        }

        private static unsafe uint RegressionBuildingGlobal((int X, int Y) tile)
        {
            int building = BuildingIdAtRegressionTile(tile);
            return BuildingAccess.TryGetById(building, out GameBuilding* entry, out _) && entry != null &&
                entry->r_AliveState == AliveState.IsAlive && entry->r_PlayerIdOwner == enemy ? entry->r_GlobalId : 0;
        }

        private static unsafe int ReadRegressionBuildingHealth(int id, uint global) =>
            BuildingAccess.TryGetById(id, out GameBuilding* entry, out _) && entry != null && entry->r_GlobalId == global
                ? entry->r_CurrentHealth : 0;

        private static unsafe uint ReadRegressionUnitHealth(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* entry, out _) && entry != null && UnitAccess.IsReallyAlive(entry) ? entry->r_CurrentHealth : 0;

        private static unsafe int RegressionTribe(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && UnitAccess.IsReallyAlive(unit) ? unit->r_TribeId : 0;

        private static unsafe bool IsRegressionActorAlive(int id, uint global)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == global;
        }

        private static unsafe uint ReadRegressionActorIdentity(int id)
        {
            lock (WorldActions.Engine())
            {
                // Native creation assigns the global ID before advancing the unit's NeedsInit state.
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId != 0,
                    $"native fixture spawn did not publish an identity for actor {id}");
                return unit->r_GlobalId;
            }
        }

        private static unsafe string DescribeRegressionActor(int id)
        {
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null
                    ? $"{id}/{unit->r_GlobalId} {unit->r_UnitChimp} {unit->r_AliveState} tribe={unit->r_TribeId} hp={unit->r_CurrentHealth} " +
                        $"deathMarker={unit->r_IsKilledByProjectile} " +
                        $"tile=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}) baseHeight={unit->r_HeightElevation} " +
                        $"standingAddition={unit->N0000006A} " +
                        $"target=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2}) " +
                        $"order={unit->r_AI_LastIssuedTribeCommand} plan={unit->r_CurrentPathPlanIndex}/{unit->r_PathPlanLength}"
                    : $"{id}/removed";
        }

        private static int RegressionRegion((int X, int Y) tile)
        {
            var tiles = GameTileManagerAPI.Instance;
            return tiles.GetPathConnectionLayer()[tiles.GetTileId(tile.X, tile.Y)];
        }

        private static unsafe ((int X, int Y) Position, (int X, int Y) Target, int AIOrder, uint ContextTarget,
            int PlanIndex, int PlanLength) ReadRegressionOrder(int id, uint global)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || !UnitAccess.IsReallyAlive(unit) || unit->r_GlobalId != global)
                    throw new StepFailure($"excluded actor identity changed: expected={id}/{global} actual={DescribeRegressionActor(id)}");
                return ((unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY), (unit->r_TargetTilePositionX2, unit->r_TargetTilePositionY2),
                    unit->r_AI_LastIssuedTribeCommand, unit->r_AI_ContextTargetUnitGlobalId, unit->r_CurrentPathPlanIndex, unit->r_PathPlanLength);
            }
        }

        private static void RemoveRegressionActor(int id, uint global)
        {
            lock (WorldActions.Engine())
            {
                // Only actors this call marks are tracked; dead bodies may keep their slot much longer.
                bool marked = global != 0 && IsRegressionActorAlive(id, global);
                DeleteWallActor(id, global);
                if (marked) regressionRemovedActors.Add((Interlocked.Read(ref FrameworkPlugin.StartedSession), id, global));
            }
        }
    }
}
