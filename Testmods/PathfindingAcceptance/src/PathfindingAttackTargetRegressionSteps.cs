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

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        // The native AttackUnit predictor at 118310 reads the target's active plan only in state 2.
        private const int PredictiveAttackTargetPlanState = 2;
        private static (int X, int Y) targetLadderWall;

        private static void RegisterAttackTargetRegressions()
        {
            Runner.Register("PathfindingRegression.MovingAttackTarget", RegressionMovingAttackTarget);
            Runner.Register("PathfindingRegression.TargetLadderReference", TargetLadderReference);
            Runner.Register("PathfindingRegression.PrepareTargetLadder", PrepareTargetLadder);
            Runner.Register("PathfindingRegression.AttackTargetChangingRegion", RegressionAttackTargetChangingRegion);
            Runner.Register("PathfindingRegression.ElevatedAttackTarget", RegressionElevatedAttackTarget);
            Runner.Register("PathfindingRegression.ArmPairedTargetLadder", ArmPairedTargetLadder);
            Runner.Register("PathfindingRegression.WaitPairedTargetLadder", WaitPairedTargetLadder);
        }

        private static IEnumerable<Wait> TargetLadderReference(Step step)
        {
            PrepareRegressionWallReference();
            return ClosedWallFixture(step);
        }

        private static IEnumerable<Wait> PrepareTargetLadder(Step step) => PrepareTargetLadder(ReadLocalEngineTick, suspendEnemyAi: true);

        private static IEnumerable<Wait> PrepareTargetLadder(Func<int> tickSource, bool suspendEnemyAi)
        {
            const int wallHalfLength = 4;
            const int wallLength = 2 * wallHalfLength + 1;
            lock (WorldActions.Engine())
            {
                targetLadderWall = FindLadderBarrierSite((west - 4, wallCenter.Y + 1), moat: false,
                    minimumFriendlyKeepDistance: 40);
                var (x, y) = targetLadderWall;
                var players = GamePlayerManagerAPI.Instance;
                const eGoods stone = eGoods.STORED_STONE_BLOCKS;
                int stock = players.GetGoodAmount(owner, stone);
                if (stock < wallLength) players.TryAddGood(owner, stone, wallLength - stock);
                Runner.Require(players.GetGoodAmount(owner, stone) >= wallLength, "the target ladder wall needs native stone");
                WithLadderBarrierBuildRange(() =>
                {
                    var buildings = GameBuildingManagerAPI.Instance;
                    for (int tileY = y - wallHalfLength; tileY <= y + wallHalfLength; tileY++)
                        buildings.CreateWall(owner, x, tileY, x, tileY, eMappers.MAPPER_WALL);
                });
            }
            int wallTick = tickSource();
            yield return new Until("target ladder wall geometry published", () =>
                tickSource() >= wallTick + 20);
            lock (WorldActions.Engine())
            {
                var (x, y) = targetLadderWall;
                var tiles = GameTileManagerAPI.Instance;
                for (int tileY = y - wallHalfLength; tileY <= y + wallHalfLength; tileY++)
                    Runner.Require(IsStressWall(tiles, x, tileY, owner), $"target ladder wall is missing ({x},{tileY})");
                Runner.Require(PathComponentRefresh.TryRefresh(force: true, out _, out string reason), reason);
            }

            var wall = targetLadderWall;
            var foot = (X: wall.X - 2, Y: wall.Y);
            int outside = RegressionRegion(foot), crest = RegressionRegion(wall);
            Runner.Require(outside > 0 && crest > 0 && outside != crest,
                $"the defender's ladder requires separate ground and crest components: {foot}/{outside}, {wall}/{crest}");
            using var suspendAi = suspendEnemyAi ? new RegressionAiOrderScope(enemy) : null;
            regressionLadderId = SpawnRegressionActor(enemy, foot, eChimps.CHIMP_TYPE_LADDERMAN);
            int ladder = regressionLadderId;
            uint ladderGlobal = ReadRegressionActorIdentity(ladder);
            using var protection = ProtectRegressionActor(ladder, ladderGlobal);
            yield return new Until("hostile ladderman is initialized", () => IsAlive(regressionLadderId));
            regressionLadderGlobalId = ladderGlobal;
            lock (WorldActions.Engine())
            {
                int tribe = AssignTargetLadderFixtureTribe(enemy, ladder);
                int tile = GameTileManagerAPI.Instance.GetTileId(wall.X, wall.Y);
                Runner.Require(GameTribeManagerAPI.Instance.AttachLadderToWall(tribe, tile),
                    "the native enemy ladder order was rejected");
            }
            yield return new Until("enemy-access ladder connects the ground to the player-owned wall", () =>
                RegressionLadderConnects(wall, outside, crest, enemy));
        }

        private static int AssignTargetLadderFixtureTribe(int player, params int[] actors)
        {
            // A recruit initially shares an AI-managed group. The AI can move that group away
            // from the ladder before the measured order reaches its first portal.
            var tribes = GameTribeManagerAPI.Instance;
            int tribe = checked((int)tribes.Create(player));
            Runner.Require(tribe > 0, $"could not create a dedicated tribe for player {player}");
            foreach (int actor in actors)
            {
                int previous = RegressionTribe(actor);
                Runner.Require((previous == 0 || tribes.UnassignUnit(previous, actor)) &&
                    tribes.AssignUnit(tribe, actor) && RegressionTribe(actor) == tribe,
                    $"could not isolate fixture actor {actor} in tribe {tribe}");
            }
            Runner.Require(tribes.SetStance(tribe, TribeStance.Hold) && tribes.SetAttackNearestUnit(tribe, false),
                $"could not set the fixture combat behavior for tribe {tribe}");
            return tribe;
        }

        private static IEnumerable<Wait> RegressionAttackTargetChangingRegion(Step step)
        {
            string kind = step.Arg(0, "attack");
            Runner.Require(kind == "attack" || kind == "control", "the ladder transition expects attack or control");
            return RegressionAttackTargetChangingRegion(kind == "attack", ReadLocalEngineTick, paired: false);
        }

        private static IEnumerable<Wait> RegressionAttackTargetChangingRegion(bool attack, Func<int> tickSource, bool paired,
            bool preserveDefender = false)
        {
            string kind = attack ? "attack" : "control";
            var wall = targetLadderWall;
            var start = (X: wall.X - 3, Y: wall.Y);
            var destination = (X: wall.X, Y: wall.Y + 3);
            var attackStart = (X: wall.X, Y: wall.Y - 3);
            var companionStart = (X: start.X, Y: start.Y - 3);
            int exterior = RegressionRegion(start), crest = RegressionRegion(destination);
            Runner.Require(exterior > 0 && crest > 0 && exterior != crest &&
                RegressionLadderConnects(wall, exterior, crest, enemy), "the defender needs an enemy-access ladder between two native components");
            using var suspendAi = paired ? null : new RegressionAiOrderScope(enemy);
            yield return new Until("ladder transition starts and landing are clear", () =>
            {
                lock (WorldActions.Engine())
                    return UnitIdAtRegressionTile(start) == 0 && UnitIdAtRegressionTile(destination) == 0 &&
                        (!attack || (UnitIdAtRegressionTile(attackStart) == 0 && UnitIdAtRegressionTile(companionStart) == 0));
            });

            var actors = new List<(int Id, uint Global)>();
            (int Id, uint Global) Spawn(int player, (int X, int Y) tile, bool onWall = false)
            {
                int id = SpawnRegressionActor(player, tile, eChimps.CHIMP_TYPE_MACEMAN, onWall: onWall,
                    wallOwner: onWall ? owner : 0);
                var actor = (Id: id, Global: ReadRegressionActorIdentity(id));
                actors.Add(actor);
                return actor;
            }

            try
            {
                var attacker = attack ? Spawn(owner, attackStart, onWall: true) : default;
                var companion = attack ? Spawn(owner, companionStart) : default;
                var defender = Spawn(enemy, start);
                using var protectLadder = ProtectRegressionActor(regressionLadderId, regressionLadderGlobalId);
                using var protectDefender = ProtectRegressionActor(defender.Id, defender.Global, allowedMelee: attacker.Id);
                yield return new Until("ladder defender is live", () => IsRegressionActorAlive(defender.Id, defender.Global));
                using var baselineLifetime = preserveDefender ? PreserveBaselineMovingTarget(defender.Id, defender.Global) : null;
                using var baselineAttackerProtection = preserveDefender && attack
                    ? ProtectRegressionActor(attacker.Id, attacker.Global) : null;
                if (attack && paired)
                    yield return new Until("both paired attacking units are initialized", () =>
                        IsRegressionActorAlive(attacker.Id, attacker.Global) && IsRegressionActorAlive(companion.Id, companion.Global));
                if (attack && !paired)
                    foreach (Wait wait in SelectRegressionActors(new[] { attacker.Id, companion.Id })) yield return wait;

                int tribe = 0;
                if (attack)
                    lock (WorldActions.Engine())
                        tribe = paired ? AssignTargetLadderFixtureTribe(owner, attacker.Id, companion.Id) : RegressionTribe(attacker.Id);
                bool entered = false, landed = false, lost = false, dispatched = false, onLadderAtDispatch = false, contact = false;
                bool initialAssignment = false, followUpAssignment = false, assignmentAtContact = false;
                int landedTick = 0, reissuesBeforeLanding = 0, reissuesAfterLanding = 0, acceptedReissuesAfterLanding = 0;
                long? initialResult = null, firstReissueAfterLanding = null;
                uint healthBeforeContact = 0;
                string label = $"case={kind} defender={defender.Id}/{defender.Global} ladder={regressionLadderId}/{regressionLadderGlobalId}";

                // Called under the engine lock from the runner and the exact native order/damage callbacks.
                // A reissue can see the first crest position before the runner's next frame.
                bool ObserveTransition()
                {
                    if (lost) return false;
                    var state = ObserveAttackTarget(defender.Id, defender.Global);
                    string ladderState = ReadRegressionLadderAttackState(defender.Id, defender.Global,
                        out bool climbing, out bool ladderFalling, out bool defenderFalling);
                    if (!IsRegressionActorAlive(defender.Id, defender.Global) || defenderFalling || (!landed && ladderFalling))
                    {
                        lost = true;
                        AcceptLog.Info($"PATHFINDING_TARGET_LADDER_LOST {label} entered={entered} landed={landed} {state} {ladderState}");
                        return false;
                    }

                    int region = RegressionRegion(state.Tile);
                    bool climbingFromExterior = climbing && region == exterior;
                    if (!entered && climbingFromExterior)
                    {
                        entered = true;
                        AcceptLog.Info($"PATHFINDING_TARGET_LADDER_ENTER {label} region={region} {state} {ladderState}");
                    }
                    if (entered && !landed && !climbing && region == crest)
                    {
                        landed = true;
                        landedTick = tickSource();
                        AcceptLog.Info($"PATHFINDING_TARGET_LADDER_EXIT {label} region={region} tick={landedTick} {state} {ladderState} " +
                            DescribeTargetLadderTracking(tribe));
                    }
                    return climbingFromExterior;
                }

                using var orders = TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (!attack || args.TribeId != tribe || args.AICommand != TribeAICommand.AttackUnit ||
                        args.TargetValue1 != defender.Id || unchecked((uint)args.TargetValue2) != defender.Global) return;
                    lock (WorldActions.Engine())
                    {
                        if (!dispatched) return;
                        if (args.a6 == 0 && args.Phase == EventHookPhase.Pre)
                            onLadderAtDispatch = ObserveTransition();
                        if (args.Phase != EventHookPhase.Post) return;
                        if (args.a6 == 0 && !initialResult.HasValue)
                        {
                            initialResult = args.ReturnValue;
                            initialAssignment = HasExactUnitAttackTarget(attacker, defender);
                            AcceptLog.Info($"PATHFINDING_TARGET_LADDER_DISPATCH {label} climbing={onLadderAtDispatch} " +
                                $"result={initialResult} assigned={initialAssignment} {DescribeTargetLadderTracking(tribe)}");
                        }
                        if (args.a6 != 1) return;
                        ObserveTransition();
                        if (!landed)
                        {
                            reissuesBeforeLanding++;
                            return;
                        }
                        reissuesAfterLanding++;
                        if (args.ReturnValue == 1) acceptedReissuesAfterLanding++;
                        followUpAssignment |= args.ReturnValue == 1 && HasExactUnitAttackTarget(attacker, defender);
                        if (firstReissueAfterLanding.HasValue) return;
                        firstReissueAfterLanding = args.ReturnValue;
                        AcceptLog.Info($"PATHFINDING_TARGET_LADDER_REISSUE {label} tick={tickSource()} " +
                            $"result={args.ReturnValue}");
                    }
                });
                using var melee = UnitR3EventHooks.OnUnitTakeMeleeDamage.Observable.Subscribe(args =>
                {
                    if (!attack || args.AttackingUnitId != attacker.Id || args.DamagedUnitId != defender.Id) return;
                    lock (WorldActions.Engine())
                    {
                        if (initialResult != 1 || contact || !IsRegressionActorAlive(attacker.Id, attacker.Global)) return;
                        var target = ObserveAttackTarget(defender.Id, defender.Global);
                        if (args.Phase == EventHookPhase.Pre)
                        {
                            ObserveTransition();
                            var source = ObserveAttackTarget(attacker.Id, attacker.Global);
                            healthBeforeContact = landed && !lost && RegressionRegion(target.Tile) == crest &&
                                RegressionRegion(source.Tile) == crest &&
                                IsStressWall(GameTileManagerAPI.Instance, source.Tile.X, source.Tile.Y, owner) ? target.Health : 0;
                        }
                        else if (args.Phase == EventHookPhase.Post)
                        {
                            contact = target.IdentityPresent && target.Health < healthBeforeContact;
                            if (contact)
                            {
                                assignmentAtContact = HasExactUnitAttackTarget(attacker, defender);
                                baselineLifetime?.RecordContact();
                                AcceptLog.Info($"PATHFINDING_TARGET_LADDER_CONTACT {label} hp={healthBeforeContact}->{target.Health}");
                            }
                            healthBeforeContact = 0;
                        }
                    }
                });

                lock (WorldActions.Engine())
                {
                    var tribes = GameTribeManagerAPI.Instance;
                    if (attack)
                        Runner.Require(tribes.SetAttackNearestUnit(tribe, false),
                            "the attacking tribe must wait for the explicit AttackUnit order");
                    Runner.Require(ObserveAttackTarget(defender.Id, defender.Global).Tile == start,
                        "the defender has moved away from its starting tile before the ladder order");
                    int defenderTribe = AssignTargetLadderFixtureTribe(enemy, defender.Id);
                    Runner.Require(tribes.IssueMoveHereCommand(defenderTribe, destination.X, destination.Y),
                        "the defender's move up its ladder was rejected");
                    AcceptLog.Info($"PATHFINDING_TARGET_LADDER_MOVE {label} tribe={defenderTribe} from={start}/{exterior} to={destination}/{crest}");
                }

                try
                {
                    yield return new Until("same live defender enters the ladder from the exterior", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            if (ObserveTransition() && attack && !dispatched)
                            {
                                // Dispatch in the same engine-lock scope as the climb check.
                                // A ground attack can cause the AI to abandon the ladder before entering it.
                                dispatched = true;
                                GameTribeManagerAPI.Instance.IssueTargettedCommand(tribe, TribeAICommand.AttackUnit,
                                    defender.Id, unchecked((int)defender.Global));
                            }
                            return entered || lost;
                        }
                    });
                    yield return new Until("same live defender exits onto the crest component", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            ObserveTransition();
                            return landed || lost;
                        }
                    });
                    Runner.Require(landed, $"ladder transition lost the defender before the crest: {label}");
                    if (attack)
                    {
                        Runner.Require(initialResult == 1 && onLadderAtDispatch,
                            $"AttackUnit did not complete successfully during the exterior climb: {label} result={initialResult}");
                        // Keep observing reissues even if contact is immediate. A successful attack can continue
                        // through the existing unit order without a tribe-level redispatch.
                        const int followUpObservationTicks = 300;
                        yield return new Until("crest contact and native follow-up observation", () =>
                        {
                            lock (WorldActions.Engine())
                            {
                                if (!contact) ObserveTransition();
                                return (lost && !contact) || (!preserveDefender && contact && followUpAssignment) ||
                                    tickSource() >= landedTick + followUpObservationTicks;
                            }
                        });
                        Runner.Require(contact && (initialAssignment || followUpAssignment),
                            $"the wall attacker needs both an exact AttackUnit assignment and damage to the same defender on the crest: {label}");
                        if (preserveDefender)
                        {
                            lock (WorldActions.Engine())
                            {
                                bool proof = BaselineMovingTargetProof.IsComplete(entered, landed, lost, initialResult == 1,
                                    contact, assignmentAtContact, followUpAssignment,
                                    IsRegressionActorAlive(defender.Id, defender.Global),
                                    tickSource() >= landedTick + followUpObservationTicks);
                                Runner.Require(proof, "the preserved target needs live post-transition contact/assignment and the full observation window: " + label);
                                AcceptLog.Info($"PATHFINDING_BASELINE_TARGET_CONTINUATION {label} assignedAtContact={assignmentAtContact} " +
                                    $"acceptedFollowUp={followUpAssignment} observationTicks={tickSource() - landedTick} " +
                                    $"blockedAfterContact={baselineLifetime.BlockedAfterContact} " +
                                    $"continuation={(followUpAssignment ? "tribe-redispatch" : "existing-unit-order")}");
                            }
                        }
                    }
                    if (paired)
                        AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={FrameworkPlugin.Missions.Current.SessionId} " +
                            $"tick={tickSource()} label=target-ladder-{kind} defender={defender.Id}/{defender.Global} " +
                            $"landing={landedTick} reissues={reissuesAfterLanding}/{acceptedReissuesAfterLanding} contact={contact}");
                }
                finally
                {
                    lock (WorldActions.Engine())
                        AcceptLog.Info($"PATHFINDING_TARGET_LADDER_RESULT {label} entered={entered} landed={landed} lost={lost} " +
                            $"initial={initialResult?.ToString() ?? "none"} assignedInitially={initialAssignment} reissuesBefore={reissuesBeforeLanding} " +
                            $"reissuesAfter={reissuesAfterLanding} acceptedAfter={acceptedReissuesAfterLanding} " +
                            $"firstAfter={firstReissueAfterLanding?.ToString() ?? "none"} assignedAfter={followUpAssignment} contact={contact} " +
                            $"last={ObserveAttackTarget(defender.Id, defender.Global)} {ReadRegressionLadderAttackState(defender.Id, defender.Global)} " +
                            DescribeTargetLadderTracking(tribe));
                }
            }
            finally
            {
                foreach (var actor in actors)
                    RemoveRegressionActor(actor.Id, actor.Global);
            }
            yield return new Until("ladder transition actors are removed", () =>
            {
                lock (WorldActions.Engine())
                {
                    foreach (var actor in actors)
                        if (!RegressionIdentityRemoved(actor.Id, actor.Global)) return false;
                    return true;
                }
            });
        }

        private sealed class RegressionAiOrderScope : IDisposable
        {
            private readonly int player;
            private readonly long session;
            private readonly uint aicIdentity;
            private bool disposed;

            internal unsafe RegressionAiOrderScope(int player)
            {
                this.player = player;
                lock (WorldActions.Engine())
                {
                    var mission = FrameworkPlugin.Missions.Current;
                    GamePlayerResources* resources = null;
                    Runner.Require(mission != null && !mission.Mode.IsRealMultiplayer &&
                        GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out resources) && resources != null,
                        "the attack fixture needs a local mission and a live enemy player record");
                    session = mission.SessionId;
                    // The native AI dispatcher at 2AE40 skips a player whose AIC identity is zero.
                    // Keep the player and its units active so movement and combat updates still run.
                    aicIdentity = resources->r_AILordMinusOne;
                    resources->r_AILordMinusOne = 0;
                }
            }

            public unsafe void Dispose()
            {
                lock (WorldActions.Engine())
                {
                    if (disposed) return;
                    disposed = true;
                    if (FrameworkPlugin.Missions.Current?.SessionId == session &&
                        GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(player, out var resources) && resources != null)
                        resources->r_AILordMinusOne = aicIdentity;
                }
            }
        }

        private static unsafe string DescribeTargetLadderTracking(int tribeId)
        {
            if (tribeId == 0) return string.Empty;
            if (!GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out var tribe) || tribe == null ||
                tribe->r_AliveState != AliveState.IsAlive) return "tracked=tribe-removed";
            // These SDK fields map to 11A980's remembered target slot and global ID.
            return $"tracked={tribe->r_AttackTargetUnitId}/{tribe->r_UnkRefGlobalId}";
        }

        private static unsafe bool HasExactUnitAttackTarget((int Id, uint Global) attacker, (int Id, uint Global) defender) =>
            UnitAccess.TryGetById(attacker.Id, out GameUnit* unit, out _) && UnitAccess.IsReallyAlive(unit) &&
            unit->r_GlobalId == attacker.Global && unit->r_AI_LastIssuedTribeCommand == (int)TribeAICommand.AttackUnit &&
            unit->r_AI_ContextTargetUnitId == defender.Id && unit->r_AI_ContextTargetUnitGlobalId == defender.Global;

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
                lock (WorldActions.Engine())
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
                lock (WorldActions.Engine())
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
                lock (WorldActions.Engine())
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
                    lock (WorldActions.Engine())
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
            lock (WorldActions.Engine())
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
