using System;
using System.Collections.Generic;
using System.Threading;
using APIShared;
using APIShared.Pathfinding;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        // The native AttackUnit predictor at 118310 reads the target's active plan only in state 2.
        private const int PredictiveAttackTargetPlanState = 2;
        private static (int X, int Y) targetLadderWall;

        private static void RegisterAttackTargetRegressions()
        {
            Runner.Register("PathfindingRegression.MovingAttackTarget", RegressionMovingAttackTarget);
            Runner.Register("PathfindingRegression.PrepareTargetLadder", PrepareTargetLadder);
            Runner.Register("PathfindingRegression.AttackTargetChangingRegion", RegressionAttackTargetChangingRegion);
            Runner.Register("PathfindingRegression.ElevatedAttackTarget", RegressionElevatedAttackTarget);
        }

        private static IEnumerable<Wait> PrepareTargetLadder(Step step)
        {
            lock (HuntSteps.Engine())
            {
                targetLadderWall = FindLadderBarrierSite((west - 4, wallCenter.Y + 1), moat: false,
                    minimumFriendlyKeepDistance: 40);
                var (x, y) = targetLadderWall;
                WithLadderBarrierBuildRange(() =>
                    GameBuildingManagerAPI.Instance.CreateWall(owner, x, y - 4, x, y + 4, eMappers.MAPPER_WALL));
                Runner.Require(PathComponentRefresh.TryRefresh(force: true, out _, out string reason), reason);
            }

            var wall = targetLadderWall;
            var foot = (X: wall.X - 2, Y: wall.Y);
            int outside = RegressionRegion(foot), crest = RegressionRegion(wall);
            Runner.Require(outside > 0 && crest > 0 && outside != crest,
                "the defender's ladder requires separate ground and crest components");
            regressionLadderId = SpawnRegressionActor(enemy, foot, eChimps.CHIMP_TYPE_LADDERMAN);
            int ladder = regressionLadderId;
            uint ladderGlobal = ReadRegressionActorIdentity(ladder);
            using var protection = ProtectRegressionActor(ladder, ladderGlobal);
            yield return new Until("hostile ladderman is initialized", () => IsAlive(regressionLadderId));
            regressionLadderGlobalId = ladderGlobal;
            lock (HuntSteps.Engine())
            {
                int tribe = EnsureRegressionTribe(enemy, regressionLadderId);
                int tile = GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y);
                Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(tribe, tile),
                    "the native enemy ladder order was rejected");
            }
            yield return new Until("enemy-access ladder connects the ground to the player-owned wall", () =>
                RegressionLadderConnects(wall, outside, crest, enemy));
        }

        private static IEnumerable<Wait> RegressionAttackTargetChangingRegion(Step step)
        {
            var wall = targetLadderWall;
            var start = (X: wall.X - 8, Y: wall.Y);
            var destination = (X: wall.X, Y: wall.Y + 3);
            var attackStart = (X: wall.X, Y: wall.Y - 3);
            int exterior = RegressionRegion(start), crest = RegressionRegion(destination);
            Runner.Require(exterior > 0 && crest > 0 && exterior != crest &&
                RegressionLadderConnects(wall, exterior, crest, enemy), "the defender needs an enemy-access ladder between two native components");
            int attacker = SpawnRegressionActor(owner, attackStart, eChimps.CHIMP_TYPE_MACEMAN, onWall: true, wallOwner: owner);
            int companion = SpawnRegressionActor(owner, (start.X, start.Y - 3), eChimps.CHIMP_TYPE_MACEMAN);
            int defender = SpawnRegressionActor(enemy, start, eChimps.CHIMP_TYPE_MACEMAN);
            uint attackerGlobal = ReadRegressionActorIdentity(attacker), companionGlobal = ReadRegressionActorIdentity(companion),
                defenderGlobal = ReadRegressionActorIdentity(defender);
            try
            {
                using var protectLadder = ProtectRegressionActor(regressionLadderId, regressionLadderGlobalId);
                using var protectDefender = ProtectRegressionActor(defender, defenderGlobal, allowedMelee: attacker);
                foreach (Wait wait in HoldRegressionDefender(defender, start)) yield return wait;
                foreach (Wait wait in SelectRegressionActors(new[] { attacker, companion })) yield return wait;
                lock (HuntSteps.Engine())
                {
                    var tribes = GameTribeManagerAPI.Instance;
                    int defenderTribe = RegressionTribe(defender);
                    Runner.Require(tribes.SetAttackNearestUnit(defenderTribe, false) &&
                        tribes.IssueMoveHereCommand(defenderTribe, destination.X, destination.Y),
                        "the defender's move up its ladder was rejected");
                }
                var attackAt = start;
                bool StillClimbingFromExterior(AttackTargetObservation state)
                {
                    ReadRegressionLadderAttackState(defender, defenderGlobal, out bool climbing, out _, out _);
                    return state.IdentityPresent && climbing && RegressionRegion(state.Tile) == exterior;
                }

                // A native attack can cause an AI troop on the ground to abandon its planned move.
                // Issue the attack once the defender has committed to the upward connection.
                yield return new Until("defender enters the live ladder while still in the exterior component", () =>
                {
                    var state = ObserveAttackTarget(defender, defenderGlobal);
                    if (!StillClimbingFromExterior(state)) return false;
                    attackAt = state.Tile;
                    return true;
                });
                foreach (Wait wait in VerifyAttackTargetControl(attackAt, defender, defenderGlobal, attacker, attackerGlobal,
                    StillClimbingFromExterior,
                    () => IsOnWall(attacker) && RegressionRegion(PathfindingShiftOrders.Tile(defender)) == crest,
                    "moving-across-native-components", viaClick: false)) yield return wait;
            }
            finally
            {
                RemoveRegressionActor(attacker, attackerGlobal);
                RemoveRegressionActor(companion, companionGlobal);
                RemoveRegressionActor(defender, defenderGlobal);
            }
        }

        private static IDisposable ProtectRegressionActor(int target, uint global, int allowedMelee = 0)
        {
            // Fixture bystanders can make the defender flee or knock down its ladder.
            var protection = new CompositeDisposable();
            protection.Add(UnitR3EventHooks.OnUnitTakeProjectileDamage.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.AttackedUnitId == target && IsRegressionActorAlive(target, global))
                    args.SkipOriginalFunction = true;
            }));
            protection.Add(UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.DamagedUnitId == target &&
                    (allowedMelee == 0 || args.AttackingUnitId != allowedMelee) && IsRegressionActorAlive(target, global))
                    args.SkipOriginalFunction = true;
            }));
            return protection;
        }

        private static IEnumerable<Wait> RegressionMovingAttackTarget(Step step)
        {
            string lead = step.Arg(0, "single");
            bool viaClick = step.Arg(1, "native") == "click";
            var target = (X: west + 2, Y: north + 3);
            var destination = (X: east - 2, Y: target.Y);
            var start = (X: west - 4, Y: target.Y);
            int interior = RegressionRegion(target);
            int exterior = RegressionRegion(start);
            Runner.Require(regressionLadderId == 0 && interior > 0 && exterior > 0 && interior != exterior &&
                RegressionRegion((start.X, start.Y + 1)) == exterior,
                "moving attack control requires a closed wall between the attacker and the defender");
            for (int x = target.X; x <= destination.X; x++)
                Runner.Require(IsFreeGround(x, target.Y) && RegressionRegion((x, target.Y)) == interior,
                    $"the defender's intended ground lane is blocked at ({x},{target.Y})");

            int defender = SpawnRegressionActor(enemy, target, eChimps.CHIMP_TYPE_SPEARMAN);
            var (attacker, companion) = lead == "single"
                ? (SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_ARAB_ASSASIN), 0)
                : SpawnRegressionPair(lead, start, eChimps.CHIMP_TYPE_ARAB_ASSASIN,
                    (start.X, start.Y + 1), eChimps.CHIMP_TYPE_MACEMAN);
            uint defenderGlobal = ReadRegressionActorIdentity(defender);
            uint attackerGlobal = ReadRegressionActorIdentity(attacker);
            uint companionGlobal = companion == 0 ? 0 : ReadRegressionActorIdentity(companion);
            try
            {
                foreach (Wait wait in HoldRegressionDefender(defender, target)) yield return wait;
                foreach (Wait wait in SelectRegressionPair(lead, attacker, companion)) yield return wait;
                lock (HuntSteps.Engine())
                {
                    var tribes = GameTribeManagerAPI.Instance;
                    int defenderTribe = RegressionTribe(defender);
                    Runner.Require(tribes.SetAttackNearestUnit(defenderTribe, false) &&
                        tribes.IssueMoveHereCommand(defenderTribe, destination.X, destination.Y),
                        "the defender's native movement order was rejected");
                }
                var attackAt = target;
                yield return new Until("defender is moving along the enclosed lane with an active predictive path", () =>
                {
                    var state = ObserveAttackTarget(defender, defenderGlobal);
                    if (!state.HasPlan || state.Index == 0 || state.Tile.X <= target.X || state.Tile.X >= destination.X ||
                        state.Tile.Y != target.Y || state.Length - state.Index < 2) return false;
                    attackAt = state.Tile;
                    return true;
                });
                var excludedOrder = companion == 0 ? default : ReadRegressionOrder(companion, companionGlobal);
                foreach (Wait wait in VerifyAttackTargetControl(attackAt, defender, defenderGlobal, attacker, attackerGlobal,
                    state => state.HasPlan && state.Tile.X > target.X && state.Tile.X < destination.X &&
                        state.Tile.Y == target.Y && RegressionRegion(state.Tile) == interior,
                    () => IsInsideWall(attacker), $"moving-{lead}-{(viaClick ? "click" : "native")}", viaClick)) yield return wait;
                if (companion != 0)
                {
                    var after = ReadRegressionOrder(companion, companionGlobal);
                    Runner.Require(after == excludedOrder,
                        $"the moving-target AttackUnit changed the excluded Maceman from {excludedOrder} to {after}");
                }
            }
            finally
            {
                RemoveRegressionActor(attacker, attackerGlobal);
                if (companion != 0) RemoveRegressionActor(companion, companionGlobal);
                RemoveRegressionActor(defender, defenderGlobal);
            }
            yield return new Until("moving attack fixture actors are removed and their starts are free", () =>
                RegressionIdentityRemoved(attacker, attackerGlobal) && RegressionIdentityRemoved(defender, defenderGlobal) &&
                (companion == 0 || RegressionIdentityRemoved(companion, companionGlobal)) &&
                UnitIdAtRegressionTile(start) == 0 && UnitIdAtRegressionTile(target) == 0);
        }

        private static IEnumerable<Wait> RegressionElevatedAttackTarget(Step step)
        {
            bool viaClick = step.Arg(0, "native") == "click";
            string lead = step.Arg(1, "single");
            var target = (X: west, Y: wallCenter.Y + 3);
            var start = (X: west, Y: wallCenter.Y - 3);
            var companionStart = (X: west - 3, Y: start.Y);
            var tiles = GameTileManagerAPI.Instance;
            int crest = RegressionRegion(target);
            int height = tiles.GetTileHeight(tiles.GetTileId(target.X, target.Y));
            int exterior = RegressionRegion(companionStart);
            Runner.Require(regressionLadderId == 0 && crest > 0 && exterior > 0 && exterior != crest &&
                height > tiles.GetTileHeight(tiles.GetTileId(companionStart.X, companionStart.Y)),
                "the elevated attack control requires an isolated, elevated crest");
            for (int y = start.Y; y <= target.Y; y++)
                Runner.Require(IsStressWall(tiles, west, y) && RegressionRegion((west, y)) == crest &&
                    tiles.GetTileHeight(tiles.GetTileId(west, y)) == height,
                    $"no level wall approach at ({west},{y}) in the target component");

            // Fixture cleanup marks units for deletion. Vanilla unlinks their tile occupancy on a later tick.
            yield return new Until($"crest fixture tiles {start} and {target} are clear for reuse", () =>
            {
                lock (HuntSteps.Engine())
                    return UnitIdAtRegressionTile(start) == 0 && UnitIdAtRegressionTile(target) == 0 &&
                        (lead == "single" || UnitIdAtRegressionTile(companionStart) == 0);
            });
            int defender = SpawnRegressionActor(enemy, target, eChimps.CHIMP_TYPE_SPEARMAN, onWall: true);
            int companion = 0;
            if (lead == "companion-first") companion = SpawnRegressionActor(owner, companionStart, eChimps.CHIMP_TYPE_MACEMAN);
            int attacker = SpawnRegressionActor(owner, start, eChimps.CHIMP_TYPE_MACEMAN, onWall: true);
            if (lead == "capable-first") companion = SpawnRegressionActor(owner, companionStart, eChimps.CHIMP_TYPE_MACEMAN);
            uint defenderGlobal = ReadRegressionActorIdentity(defender);
            uint attackerGlobal = ReadRegressionActorIdentity(attacker);
            uint companionGlobal = companion == 0 ? 0 : ReadRegressionActorIdentity(companion);
            try
            {
                foreach (Wait wait in HoldRegressionDefender(defender, target)) yield return wait;
                lock (HuntSteps.Engine())
                    Runner.Require(GameTribeManagerAPI.Instance.SetAttackNearestUnit(RegressionTribe(defender), false),
                        "the elevated defender needs to hold its tile until contacted");
                foreach (Wait wait in SelectRegressionPair(lead, attacker, companion)) yield return wait;
                Runner.Require(ObserveAttackTarget(attacker, attackerGlobal).Height == height &&
                    ObserveAttackTarget(defender, defenderGlobal).Height == height,
                    "both actors must actually stand at the verified wall elevation before AttackUnit");

                var excludedOrder = companion == 0 ? default : ReadRegressionOrder(companion, companionGlobal);
                foreach (Wait wait in VerifyAttackTargetControl(target, defender, defenderGlobal, attacker, attackerGlobal,
                    state => !state.HasPlan && state.Tile == target && state.Height == height,
                    () => IsOnWall(attacker) && PathfindingShiftOrders.Tile(attacker).Y > start.Y,
                    "elevated", viaClick)) yield return wait;
                if (companion != 0)
                {
                    var after = ReadRegressionOrder(companion, companionGlobal);
                    Runner.Require(after == excludedOrder,
                        $"the elevated-target AttackUnit changed the excluded ground Maceman from {excludedOrder} to {after}");
                }
            }
            finally
            {
                RemoveRegressionActor(attacker, attackerGlobal);
                if (companion != 0) RemoveRegressionActor(companion, companionGlobal);
                RemoveRegressionActor(defender, defenderGlobal);
            }
        }

        private static IEnumerable<Wait> VerifyAttackTargetControl((int X, int Y) tile, int defender, uint defenderGlobal,
            int attacker, uint attackerGlobal, Func<AttackTargetObservation, bool> targetState, Func<bool> reached,
            string kind, bool viaClick)
        {
            int tribe = RegressionTribe(attacker);
            var expected = ObserveAttackTarget(defender, defenderGlobal);
            Runner.Require(targetState(expected), $"{kind} defender does not meet the attack control prerequisites: {expected}");
            bool started = false, issued = false, reachedAndDamaged = false;
            int redispatches = 0;
            long outcome = 0;
            uint healthBeforeContact = 0;
            AttackTargetObservation atDispatch = default;
            using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.TribeId != tribe || args.AICommand != TribeAICommand.AttackUnit ||
                    args.TargetValue1 != defender || unchecked((uint)args.TargetValue2) != defenderGlobal) return;
                if (args.Phase == EventHookPhase.Post && args.a6 == 1 && Volatile.Read(ref issued))
                {
                    Interlocked.Increment(ref redispatches);
                    AcceptLog.Info($"PATHFINDING_ATTACK_TARGET_REISSUE case={kind} result={args.ReturnValue} " +
                        $"actor={DescribeRegressionActor(attacker)} target={ObserveAttackTarget(defender, defenderGlobal)}");
                    return;
                }
                if (args.Phase == EventHookPhase.Pre && !Volatile.Read(ref started))
                {
                    // The running attack can reissue itself as a moving target changes tile.
                    atDispatch = ObserveAttackTarget(defender, defenderGlobal);
                    Volatile.Write(ref started, true);
                }
                if (args.Phase != EventHookPhase.Post || !Volatile.Read(ref started) || Volatile.Read(ref issued)) return;
                outcome = args.ReturnValue;
                Volatile.Write(ref issued, true);
                AcceptLog.Info($"PATHFINDING_ATTACK_TARGET_DISPATCH case={kind} attacker={attacker}/{attackerGlobal} " +
                    $"defender={defender}/{defenderGlobal} result={outcome} state={atDispatch}");
            }))
            using (UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
            {
                if (!Volatile.Read(ref issued) || Volatile.Read(ref reachedAndDamaged) ||
                    args.AttackingUnitId != attacker || args.DamagedUnitId != defender ||
                    !IsRegressionActorAlive(attacker, attackerGlobal)) return;
                var target = ObserveAttackTarget(defender, defenderGlobal);
                if (args.Phase == EventHookPhase.Pre)
                {
                    // A zero native damage input selects the attacker/defender damage matrix.
                    healthBeforeContact = target.Health;
                    return;
                }
                if (args.Phase != EventHookPhase.Post) return;
                uint before = healthBeforeContact;
                healthBeforeContact = 0;
                if (!target.IdentityPresent || target.Health >= before || !reached()) return;
                Volatile.Write(ref reachedAndDamaged, true);
                AcceptLog.Info($"PATHFINDING_ATTACK_TARGET_CONTACT case={kind} attacker={DescribeRegressionActor(attacker)} " +
                    $"defender={defender}/{defenderGlobal} hp={before}->{target.Health} inputDamage={args.Damage}");
            }))
            {
                if (viaClick)
                {
                    (int File, int Image, int Command, int Detail) cursor = default;
                    foreach (Wait wait in RegressionClick(tile, () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender,
                        current => cursor = current, defender)) yield return wait;
                    Runner.Require(cursor.File == 0x6B && cursor.Image == 0x20 && cursor.Command == 9 && cursor.Detail > 0,
                        $"AttackUnit cursor for {defender}/{defenderGlobal} was {cursor}");
                }
                else
                {
                    lock (HuntSteps.Engine())
                        Runner.Require(GameTribeManagerAPI.Instance.IssueTargettedCommand(tribe, TribeAICommand.AttackUnit,
                            defender, unchecked((int)defenderGlobal)), $"native AttackUnit rejected {defender}/{defenderGlobal}");
                }
                yield return new Until($"first native AttackUnit posted for {defender}/{defenderGlobal}", () => Volatile.Read(ref issued));
                Runner.Require(outcome == 1, $"first native AttackUnit returned {outcome} for {defender}/{defenderGlobal}");
                Runner.Require(targetState(atDispatch), $"{kind} target at first native AttackUnit dispatch was {atDispatch}");
                try
                {
                    yield return new Until($"actor {attacker}/{attackerGlobal} reached and damaged {defender}/{defenderGlobal}",
                        () => Volatile.Read(ref reachedAndDamaged));
                }
                finally
                {
                    if (!Volatile.Read(ref reachedAndDamaged))
                        AcceptLog.Info($"PATHFINDING_ATTACK_TARGET_PENDING case={kind} attacker={DescribeRegressionActor(attacker)} " +
                            $"defender={defender}/{defenderGlobal} state={ObserveAttackTarget(defender, defenderGlobal)} reissues={redispatches}");
                }
            }
        }

        private readonly struct AttackTargetObservation
        {
            internal readonly (int X, int Y) Tile;
            internal readonly int Height, PlanState, Index, Length;
            internal readonly uint Health;
            internal readonly bool IdentityPresent;

            internal AttackTargetObservation((int X, int Y) tile, int height, int planState, int index, int length, uint health)
            { Tile = tile; Height = height; PlanState = planState; Index = index; Length = length; Health = health; IdentityPresent = true; }

            internal bool HasPlan => PlanState == PredictiveAttackTargetPlanState && Index < Length;

            public override string ToString() => $"tile={Tile} height={Height} plan={PlanState}:{Index}/{Length} hp={Health}";
        }

        private static unsafe AttackTargetObservation ObserveAttackTarget(int unitId, uint globalId)
        {
            lock (HuntSteps.Engine())
            {
                if (!UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != globalId)
                    return default;
                return new AttackTargetObservation((unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY),
                    unit->r_HeightElevation, unit->r_PathPlanStateBitFlags, unit->r_CurrentPathPlanIndex,
                    unit->r_PathPlanLength, unit->r_CurrentHealth);
            }
        }
    }
}
