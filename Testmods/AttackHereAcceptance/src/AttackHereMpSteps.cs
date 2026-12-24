using APIShared;
using APIShared.Simulation;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;

namespace InGameTestFramework
{
    internal static partial class AttackHereSteps
    {
        private const int MpHostPlayer = 1, MpClientPlayer = 2;
        private const string MpAttackStep = "AttackHere.MpAttack";

        internal static bool RequiresStopQueue(Step step) =>
            step.Do == FixtureStep ||
            (step.Do == MpAttackStep && step.Arg(0, "") == "client" &&
                step.Arg(8, "full") is ("full" or "cancel" or "stop"));

        private static IEnumerable<Wait> MultiplayerAttack(Step step)
        {
            bool host = step.Arg(0) == "host";
            bool paired = step.Arg(7, "") == "paired";
            string exercise = step.Arg(8, "full");
            bool hostControl = exercise == "host-control";
            bool issueHud = host == hostControl;
            int attacker = hostControl ? MpHostPlayer : MpClientPlayer;
            Runner.Require(exercise is "full" or "building" or "cancel" or "stop" or "host-control",
                $"unknown Attack Here multiplayer case: {exercise}");
            Runner.Require(!hostControl || paired, "the host control needs the paired fixture");
            Runner.Require(!paired || (pairedFixture?.Finished == true && pairedFixture.Failure == null),
                "the paired fixture must be confirmed before the HUD exercise");
            Runner.Require(!paired || pairedFixture.Attacker == attacker, "the paired fixture has the wrong attacking player");
            var orders = paired ? pairedFixture.Orders :
                new List<(TribeAICommand Command, int Target, uint Actor, int Tribe, int Tick)>();
            using (paired ? pairedFixture.OrderSubscription : SubscribeMpOrders(orders, attacker))
            {
                AcceptLog.Info("ATTACK_HERE_MP_ARMED role=" + step.Arg(0));
                yield return new Until("real multiplayer with a running simulation", () =>
                    FrameworkPlugin.Missions.Current?.Mode.IsRealMultiplayer == true && MpTick() > 0);
                var mission = FrameworkPlugin.Missions.Current;
                Runner.Require(mission.IsHost == host && mission.LocalPlayerId == (host ? MpHostPlayer : MpClientPlayer) &&
                    mission.Mode.RealNetworkGameMembers == 2, "expected host in player slot 1 and client in player slot 2");

                var keep = GamePlayerManagerAPI.Instance.GetPlayerKeepPosition(MpHostPlayer);
                var actorTile = (X: keep.X + step.Int(1), Y: keep.Y + step.Int(2));
                var buildingTile = (X: keep.X + step.Int(3), Y: keep.Y + step.Int(4));
                var wallTile = (X: keep.X + step.Int(5), Y: keep.Y + step.Int(6));
                var tiles = GameTileManagerAPI.Instance;
                Runner.Require(new[] { actorTile, buildingTile, wallTile }.All(p => tiles.IsTileInsideMapBounds(p.X, p.Y)),
                    "fixture tile outside map");
                int actorTileId = tiles.GetTileId(actorTile.X, actorTile.Y);
                int buildingTileId = tiles.GetTileId(buildingTile.X, buildingTile.Y);
                int wallId = hostControl ? 0 : tiles.GetTileId(wallTile.X, wallTile.Y);

                int actor = 0, tribe = 0, building = 0;
                uint actorGlobal = 0, buildingGlobal = 0;
                AcceptLog.Info($"ATTACK_HERE_MP_WAIT actor={actorTile} building={buildingTile} wall={wallTile}");
                if (!paired && host)
                {
                    bool hutSubmitted = false, wallSubmitted = false;
                    int nextPreparationTick = 0;
                    yield return new Until("host building and wall exist or can be prepared from normal stock", () =>
                    {
                        if (MpTargetsReady(tiles, buildingTileId, wallId)) return true;
                        int now = MpTick();
                        if (now >= nextPreparationTick)
                        {
                            nextPreparationTick = now + 20;
                            PairedResyncSteps.PrepareAttackHereTargets(buildingTile, wallTile, MpHostPlayer,
                                ref hutSubmitted, ref wallSubmitted);
                        }
                        return false;
                    });
                }
                else if (!paired)
                {
                    owner = MpClientPlayer;
                    yield return new Until("client spearman at the fixture or selected for movement", () =>
                        TryReadMpFixture(tiles, actorTileId, buildingTileId, wallId, attacker,
                            out actor, out tribe, out building, out actorGlobal, out buildingGlobal) ||
                        (MpTargetsReady(tiles, buildingTileId, wallId) && (actor = SelectedMpSpearman()) != 0));
                    if (actorGlobal == 0)
                    {
                        foreach (var wait in SelectUnit(actor)) yield return wait;
                        ExpectMode(MoveMode);
                        AcceptLog.Info($"ATTACK_HERE_MP_MOVE unit={actor} destination={actorTile}");
                        foreach (var wait in InputSteps.ClickTile(actorTile.X, actorTile.Y, !ConfigSettings.Settings_SH1RTSControls))
                            yield return wait;
                    }
                }
                yield return new Until("spearman on the actor tile, hostile building and freestanding hostile wall",
                    () => TryReadMpFixture(tiles, actorTileId, buildingTileId, wallId, attacker,
                        out actor, out tribe, out building, out actorGlobal, out buildingGlobal));
                if (paired)
                    Runner.Require((actorGlobal, buildingGlobal, wallId) == pairedFixture.Identity,
                        "the HUD fixture differs from the synchronized setup");

                using var damage = exercise == "stop" ? new MpStopDamageObserver(actor, actorGlobal) : null;
                if (issueHud)
                {
                    owner = attacker;
                    foreach (var wait in SelectUnit(actor)) yield return wait;
                    int selectedTribe = 0;
                    yield return new Until($"native selection of spearman {actorGlobal} has a matching tribe",
                        () => (selectedTribe = ReadMpSelectedTribe(actor, actorGlobal, attacker)) != 0);
                    AcceptLog.Info($"ATTACK_HERE_MP_SELECTION case={exercise} actor={actorGlobal} " +
                        $"fixtureTribe={tribe} selectedTribe={selectedTribe}");
                    ExpectMode(MoveMode);
                    if (exercise == "full")
                    {
                        Arm();
                        ExpectMode(ArmedMode);
                        foreach (var wait in InputSteps.ClickTile(wallTile.X, wallTile.Y, !ConfigSettings.Settings_SH1RTSControls))
                            yield return wait;
                        ExpectMode(MoveMode);
                    }
                }

                bool Saw(TribeAICommand command, int? target, int firstTick, out (int Tribe, int Tick) found)
                {
                    lock (orders)
                    {
                        var seen = orders.FindIndex(o => o.Actor == actorGlobal && o.Command == command &&
                            o.Tick >= firstTick &&
                            (!target.HasValue || o.Target == target.Value));
                        found = seen < 0 ? default : (orders[seen].Tribe, orders[seen].Tick);
                        return seen >= 0;
                    }
                }

                int Health() => ReadMpBuildingHealth(building, buildingGlobal);

                (int Tribe, int Tick) wallOrder = default, buildingOrder = default, stopOrder = default;
                if (exercise == "full")
                {
                    try
                    {
                        yield return new Until($"executed Client wall attack by spearman {actorGlobal} on wall {wallId}",
                            () => Saw(ForcedWallOrder, wallId, 0, out wallOrder));
                    }
                    finally
                    {
                        if (wallOrder.Tribe == 0)
                        {
                            lock (orders)
                            {
                                var seen = orders.Where(o => o.Command == ForcedWallOrder).ToArray();
                                var last = seen.LastOrDefault();
                                AcceptLog.Info($"ATTACK_HERE_MP_WALL_UNCONFIRMED actor={actorGlobal} wall={wallId} " +
                                    $"observed={seen.Length} matchingTarget={seen.Count(o => o.Target == wallId)} " +
                                    $"lastActor={last.Actor} lastTribe={last.Tribe} lastTarget={last.Target} lastTick={last.Tick}");
                            }
                        }
                    }
                    AcceptLog.Info($"ATTACK_HERE_MP_WALL actor={actorGlobal} tribe={wallOrder.Tribe} wall={wallId} tick={wallOrder.Tick}");
                }
                int before = hostControl ? pairedFixture.InitialBuildingHealth : Health();
                if (issueHud)
                {
                    Arm();
                    ExpectMode(ArmedMode);
                    foreach (var wait in InputSteps.ClickTile(buildingTile.X, buildingTile.Y, !ConfigSettings.Settings_SH1RTSControls))
                        yield return wait;
                    ExpectMode(hostControl ? ArmedMode : MoveMode);
                }
                yield return new Until("executed building attack", () =>
                    Saw(TribeAICommand.ForceAttackBuilding, building, wallOrder.Tick, out buildingOrder));
                AcceptLog.Info($"ATTACK_HERE_MP_BUILDING case={exercise} actor={actorGlobal} " +
                    $"building={buildingGlobal} tribe={buildingOrder.Tribe} tick={buildingOrder.Tick}");

                if (exercise is "building" or "cancel" or "host-control")
                {
                    if (!host && exercise == "cancel")
                    {
                        LogMpSelection(exercise, "before-rearm", actor, actorGlobal);
                        ExpectMode(MoveMode);
                        EndMpHudTargeting(actor, actorGlobal, stop: false);
                        before = Health();
                    }
                    yield return new Until("building hit by the spearman", () => Health() < before);
                    if (exercise == "cancel")
                        Runner.Require(!Saw(TribeAICommand.UnitStop, null, buildingOrder.Tick, out _),
                            "Stop was executed during the cancel case");
                    if (issueHud) LogMpSelection(exercise, "after-hit", actor, actorGlobal, attacker);
                    AcceptLog.Info($"ATTACK_HERE_MP_DAMAGE case={exercise} actor={actorGlobal} building={buildingGlobal} " +
                        $"healthBefore={before} healthAfter={Health()}");
                    yield break;
                }

                if (!host)
                {
                    if (exercise == "full")
                    {
                        yield return new Until("first building hit", () => Health() < before);
                        LogMpSelection(exercise, "before-toggle", actor, actorGlobal);
                        EndMpHudTargeting(actor, actorGlobal, stop: false);
                        int afterToggle = Health();
                        yield return new Until("another building hit after toggle", () => Health() < afterToggle);
                    }
                    else
                    {
                        yield return new Until("the Client spearman starts moving towards the attacked building",
                            () => ReadMpActorTile(actor, actorGlobal) != actorTileId);
                    }
                    LogMpSelection(exercise, "before-stop", actor, actorGlobal);
                    if (exercise == "stop" && paired)
                        lock (WorldActions.Engine())
                        {
                            string blocker = pairedFixture.StopRangeBlocker();
                            Runner.Require(blocker == null, blocker);
                        }
                    damage?.CheckBeforeStop();
                    ExpectMode(MoveMode);
                    EndMpHudTargeting(actor, actorGlobal, stop: true);
                }

                yield return new Until("executed client Stop",
                    () => Saw(TribeAICommand.UnitStop, null, buildingOrder.Tick, out stopOrder));
                Runner.Require(buildingOrder.Tick <= stopOrder.Tick && (exercise != "full" || Health() < before),
                    "the building attack and Stop were not observed in order");
                AcceptLog.Info($"ATTACK_HERE_MP_STOP case={exercise} actor={actorGlobal} tribe={stopOrder.Tribe} tick={stopOrder.Tick}");
                yield return new Until("finish any impact already started before Stop", () => MpTick() - stopOrder.Tick >= 25);
                int healthAfterStop = Health();
                int settleFrom = MpTick();
                yield return new Until("building remains intact after Stop", () => MpTick() - settleFrom >= 120);
                Runner.Require(Health() == healthAfterStop, "the attack continued after Stop");
                var trace = ExpectMpSpearman(actor, actorGlobal, paired);
                if (damage != null)
                {
                    Runner.Require(trace != null && trace.CoveredStopWindow && trace.HealthUnchangedSinceStop &&
                        trace.HealthAtStop == damage.InitialHealth && !damage.SawDamage,
                        "the Stop case did not establish an undamaged spearman through the observation window");
                }
                AcceptLog.Info($"ATTACK_HERE_MP_RESULT actor={actorGlobal} wall={wallId} wallTribe={wallOrder.Tribe} wallTick={wallOrder.Tick} " +
                    $"building={buildingGlobal} buildingTribe={buildingOrder.Tribe} buildingTick={buildingOrder.Tick} " +
                    $"stopTribe={stopOrder.Tribe} stopTick={stopOrder.Tick} health={healthAfterStop}");
                if (!host)
                {
                    LogMpSelection(exercise, "after-stop-settled", actor, actorGlobal);
                    if (exercise == "full") ExpectMode(MoveMode);
                }
            }
        }

        private static void EndMpHudTargeting(int actor, uint actorGlobal, bool stop)
        {
            string button = stop ? "Stop button" : "Attack Here toggle";
            int tribe = ReadMpSelectedTribe(actor, actorGlobal);
            Runner.Require(tribe > 0, $"Client spearman {actorGlobal} has no selected tribe before {button}");
            Arm();
            ExpectMode(ArmedMode);
            AttackHereStopQueue.RequireReady();
            int count = AttackHereStopQueue.Begin(tribe);
            int queued;
            try
            {
                if (stop) MainViewModel.Instance.ButtonUnitStopCommand.Execute(null);
                else Arm();
                queued = AttackHereStopQueue.End(count);
                RequireStopCount(button, queued, stop ? 1 : 0);
            }
            finally { AttackHereStopQueue.Cancel(); }
            ExpectMode(MoveMode);
            AcceptLog.Info($"ATTACK_HERE_MP_BUTTON actor={actorGlobal} tribe={tribe} stop={stop} queuedStop={queued}");
        }

        private static void LogMpSelection(string exercise, string phase, int actor, uint actorGlobal, int attacker = MpClientPlayer)
        {
            bool captured = LocalSelectionAPI.TryCapture(attacker, out var selection);
            bool selectedActor = captured && selection.Count == 1 && selection[0].UnitId == actor;
            var (current, saved) = ReadModes();
            AcceptLog.Info($"ATTACK_HERE_MP_SELECTION_CHECK case={exercise} phase={phase} actor={actorGlobal} " +
                $"captured={captured} selectionCount={selection?.Count} selected={selectedActor} " +
                $"nativeSelectedTribe={ReadMpSelectedTribe(actor, actorGlobal, attacker)} current={current} saved={saved} tick={MpTick()}");
        }

        private static unsafe int ReadMpActorTile(int actor, uint actorGlobal)
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(UnitAccess.TryGetById(actor, out GameUnit* unit, out _) &&
                    unit->r_GlobalId == actorGlobal && UnitAccess.IsReallyAlive(in *unit),
                    $"Client spearman {actorGlobal} was lost before Stop");
                return checked((int)unit->r_CurrentPositionTileId);
            }
        }

        private static IDisposable SubscribeMpOrders(
            List<(TribeAICommand Command, int Target, uint Actor, int Tribe, int Tick)> orders,
            int attacker,
            Action<uint, int> observeStop = null) =>
            TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.Phase != EventHookPhase.Post ||
                    (args.AICommand != ForcedWallOrder && args.AICommand != TribeAICommand.ForceAttackBuilding &&
                     args.AICommand != TribeAICommand.UnitStop)) return;
                bool hasTick = SimulationTickEvents.TryGetCurrentTick(out int tick);
                bool hasActor = TryReadMpTribeActor(args.TribeId, attacker, out uint actor);
                if (!hasTick) tick = -1;
                // Keep unresolved forced-wall events as evidence if the first HUD order times out.
                if ((hasTick && hasActor) || args.AICommand == ForcedWallOrder)
                    lock (orders) orders.Add((args.AICommand, args.TargetValue1, actor, args.TribeId, tick));
                if (hasTick && hasActor && args.AICommand == TribeAICommand.UnitStop)
                    observeStop?.Invoke(actor, tick);
            });

        private static unsafe bool TryReadMpTribeActor(int tribeId, int attacker, out uint actorGlobal)
        {
            actorGlobal = 0;
            if (tribeId <= 0 ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out var tribe) ||
                !UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* unit, out _) ||
                !UnitAccess.IsReallyAlive(in *unit) || unit->r_ControllableForPlayerId != attacker ||
                unit->r_UnitChimp != eChimps.CHIMP_TYPE_SPEARMAN || unit->r_TribeId != tribeId) return false;
            actorGlobal = unit->r_GlobalId;
            return actorGlobal != 0;
        }

        private static unsafe int ReadMpSelectedTribe(int actor, uint actorGlobal, int attacker = MpClientPlayer)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(actor, out GameUnit* unit, out _) ||
                    unit->r_GlobalId != actorGlobal || unit->r_UnitSelected != attacker) return 0;
                int tribe = unit->r_TribeId;
                return TryReadMpTribeActor(tribe, attacker, out uint leader) && leader == actorGlobal ? tribe : 0;
            }
        }

        private static bool MpTargetsReady(GameTileManagerAPI tiles, int buildingTile, int wall)
        {
            lock (WorldActions.Engine())
                return TryReadMpTargets(tiles, buildingTile, wall, MpHostPlayer, out _, out _);
        }

        private static unsafe bool TryReadMpTargets(GameTileManagerAPI tiles, int buildingTile, int wall, int defender,
            out int building, out uint globalId)
        {
            globalId = 0;
            building = tiles.GetTileBuildingId(buildingTile);
            if (!BuildingAccess.TryGetById(building, out GameBuilding* target, out _) ||
                target->r_PlayerIdOwner != defender || target->r_CurrentHealth <= 0) return false;
            if (wall != 0 && (!tiles.HasTilePropertyFlag(wall, TilePropertyFlag.IsWall) ||
                (tiles.GetWallOwnerLayer()[wall] & 7) + 1 != defender || tiles.GetStructureLayer()[wall] != 0))
                return false;
            globalId = target->r_GlobalId;
            return globalId != 0;
        }

        private static unsafe int SelectedMpSpearman()
        {
            if (!LocalSelectionAPI.TryCapture(MpClientPlayer, out var selection) || selection.Count != 1)
                return 0;
            int actor = selection[0].UnitId;
            lock (WorldActions.Engine())
                return UnitAccess.TryGetById(actor, out GameUnit* unit, out _) &&
                    UnitAccess.IsReallyAlive(in *unit) && unit->r_UnitChimp == eChimps.CHIMP_TYPE_SPEARMAN &&
                    unit->r_ControllableForPlayerId == MpClientPlayer ? actor : 0;
        }

        private static unsafe bool TryReadMpFixture(GameTileManagerAPI tiles, int actorTile, int buildingTile, int wall, int attacker,
            out int actor, out int tribe, out int building, out uint actorGlobal, out uint buildingGlobal)
        {
            actor = tribe = building = 0;
            actorGlobal = buildingGlobal = 0;
            lock (WorldActions.Engine())
            {
                int defender = attacker == MpClientPlayer ? MpHostPlayer : MpClientPlayer;
                if (!TryReadMpTargets(tiles, buildingTile, wall, defender, out building, out buildingGlobal)) return false;
                actor = tiles.GetChimpLayer()[actorTile];
                if (!UnitAccess.TryGetById(actor, out GameUnit* unit, out _) ||
                    !UnitAccess.IsReallyAlive(in *unit) || unit->r_UnitChimp != eChimps.CHIMP_TYPE_SPEARMAN ||
                    unit->r_ControllableForPlayerId != attacker || unit->r_TribeId == 0) return false;
                tribe = unit->r_TribeId;
                actorGlobal = unit->r_GlobalId;
                return actorGlobal != 0;
            }
        }

        private static unsafe int ReadMpBuildingHealth(int building, uint globalId)
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(BuildingAccess.TryGetById(building, out GameBuilding* target, out _) &&
                    target->r_GlobalId == globalId && target->r_CurrentHealth > 0, "test building was lost or replaced");
                return target->r_CurrentHealth;
            }
        }

        private static StopActorTrace ExpectMpSpearman(int actor, uint globalId, bool paired)
        {
            StopActorTrace trace;
            StopActorSample final;
            lock (WorldActions.Engine())
            {
                int tick = SimulationTickEvents.TryGetCurrentTick(out int current) ? current : -1;
                trace = paired ? pairedFixture.TakeStopTrace() : null;
                final = StopActorSample.Read(actor, tick);
            }
            if (trace != null) trace.Log();
            if (trace != null || !final.Matches(globalId)) final.Log("final", actor, globalId);
            Runner.Require(final.Matches(globalId), "the attacking spearman was lost after Stop");
            if (trace != null) trace.HealthUnchangedSinceStop &= final.Health == trace.HealthAtStop;
            return trace;
        }

        private static int MpTick()
        {
            lock (WorldActions.Engine())
                return SimulationTickEvents.TryGetCurrentTick(out int tick) ? tick : 0;
        }
    }
}
