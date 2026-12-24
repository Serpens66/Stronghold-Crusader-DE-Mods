using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Projectiles;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static IEnumerable<Wait> RegressionHudFortificationAttack(string kind, (int X, int Y) target, int buildingId, int climber, int companion, bool shift)
        {
            const int ordinary = 1, attackHere = 5;
            // Native ID 0x23 is the forced wall order used by Attack Here.
            TribeAICommand command = buildingId == 0 ? TribeAICommand.Unknown35 : TribeAICommand.ForceAttackBuilding;
            var tiles = GameTileManagerAPI.Instance;
            int tileId = tiles.GetTileId(target.X, target.Y);
            if (buildingId == 0)
                Runner.Require((tiles.GetTilePropertyFlag(tileId) & TilePropertyFlag.IsWall) != 0 &&
                    (tiles.GetWallOwnerLayer()[tileId] & 7) + 1 == enemy,
                    $"HUD wall fixture needs the actual hostile wall at {target}");
            int subject = buildingId == 0 ? tileId : buildingId;
            uint global = buildingId == 0 ? 0 : RegressionBuildingGlobal(target);
            int ReadDamageState() => buildingId == 0 ? tiles.GetDamageLayer()[tileId] : ReadRegressionBuildingHealth(buildingId, global);
            int before = ReadDamageState();
            var adjacentWallDamage = new List<(int Tile, byte Damage)>();
            if (buildingId == 0)
            {
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int adjacent = tiles.GetTileId(target.X + dx, target.Y + dy);
                    if (adjacent != tileId && (tiles.GetTilePropertyFlag(adjacent) & TilePropertyFlag.IsWall) != 0)
                        adjacentWallDamage.Add((adjacent, tiles.GetDamageLayer()[adjacent]));
                }
            }
            int tribe = RegressionTribe(climber);
            bool moved = false, attacked = false;
            using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
            {
                if (args.Phase == EventHookPhase.Pre && args.TribeId == tribe) moved = true;
            }))
            using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
            {
                if (args.Phase != EventHookPhase.Post || args.TribeId != tribe) return;
                AcceptLog.Info($"PATHFINDING_REGRESSION_HUD_FORTIFICATION_ORDER kind={kind} command={args.AICommand} " +
                    $"target={args.TargetValue1}/{args.TargetValue2} result={args.ReturnValue}");
                if (args.AICommand == command && args.TargetValue1 == subject &&
                    (global == 0 || args.TargetValue2 == unchecked((int)global)) && args.ReturnValue == 1) attacked = true;
                if (buildingId == 0 && attacked)
                    AcceptLog.Info($"PATHFINDING_REGRESSION_HUD_WALL_ASSIGN wall={tileId} " +
                        $"climber={DescribeRegressionActor(climber)} context={RegressionHudWallActorTarget(climber)} " +
                        $"companion={DescribeRegressionActor(companion)} context={RegressionHudWallActorTarget(companion)}");
            }))
            {
                Runner.Require(AttackHereSteps.ReadModes() == (ordinary, ordinary), "previous fixture left the HUD Attack Here mode armed");
                MainViewModel.Instance.ButtonUnitAttackHereCommand.Execute(null);
                Runner.Require(AttackHereSteps.ReadModes() == (attackHere, attackHere), "the actual Unit HUD Attack Here button did not arm native mode 5");
                (int File, int Image, int Command, int Detail) cursor = default;
                foreach (Wait wait in RegressionClick(target, () => buildingId == 0 ? RegressionHudWallHover(target) :
                    RegressionFortificationHover(kind, target, buildingId), actual => cursor = actual, shift: shift))
                    yield return wait;
                Runner.Require(cursor.File == 0x6B && cursor.Image == 0x20 && cursor.Command == 9 && cursor.Detail > 0 && !moved,
                    $"explicit HUD attack on {kind} showed {cursor} or issued Move={moved}; native mode {AttackHereSteps.ReadModes()}");
                bool completed = false;
                try
                {
                    yield return new Until($"native {command} attacked target {subject}/{global} or issued an unexpected Move", () => moved || (attacked && ReadDamageState() != before));
                    completed = true;
                }
                finally
                {
                    if (!completed)
                    {
                        AcceptLog.Info($"PATHFINDING_REGRESSION_HUD_FORTIFICATION_PENDING kind={kind} attacked={attacked} moved={moved} " +
                            $"damage={before}->{ReadDamageState()} climber={DescribeRegressionActor(climber)} companion={DescribeRegressionActor(companion)}");
                        foreach (var adjacent in adjacentWallDamage)
                        {
                            int damage = tiles.GetDamageLayer()[adjacent.Tile];
                            if (damage != adjacent.Damage)
                                AcceptLog.Info($"PATHFINDING_REGRESSION_HUD_WALL_NEIGHBOR target={tileId} adjacent={adjacent.Tile} damage={adjacent.Damage}->{damage}");
                        }
                    }
                }
                Runner.Require(!moved && attacked && ReadDamageState() != before, $"explicit HUD attack on {kind} did not damage its target exclusively through Attack");
                Runner.Require(AttackHereSteps.ReadModes() == (ordinary, ordinary), "QoL did not end the accepted building or wall attack mode");
                AcceptLog.Info($"PATHFINDING_REGRESSION_RESULT fortification-hud-attack kind={kind} shift={shift} target={subject}/{global} tile={target} cursor={cursor} command={command} moved={moved} damage={before}->{ReadDamageState()}");
            }
        }

        private static unsafe int RegressionHudWallActorTarget(int unitId) =>
            APIShared.UnitAccess.TryGetById(unitId, out var unit, out _) && unit != null
                ? (int)unit->r_AI_ContextTargetBuildingTileId : -1;

        private static IEnumerable<Wait> RegressionHudGroundAttack(Step step)
        {
            bool shift = step.Arg(0, "") == "shift";
            bool prefilled = step.Arg(1, "") == "prefilled";
            var start = (X: west - 8, Y: wallCenter.Y - 4);
            var meleeStart = (X: start.X, Y: start.Y + 1);
            var target = (X: start.X + 4, Y: start.Y);
            Runner.Require(IsFreeGround(target.X, target.Y) && RegressionRegion(start) == RegressionRegion(target),
                "the HUD ground attack control requires reachable and empty ground");
            var (archer, maceman) = SpawnRegressionPair("capable-first", start, eChimps.CHIMP_TYPE_ARCHER,
                meleeStart, eChimps.CHIMP_TYPE_MACEMAN);
            uint archerGlobal = ReadRegressionActorIdentity(archer), macemanGlobal = ReadRegressionActorIdentity(maceman);
            try
            {
                foreach (Wait wait in SelectRegressionPair("capable-first", archer, maceman)) yield return wait;
                int tribe = RegressionTribe(archer);
                (int X, int Y) oldWaypoint = default;
                if (prefilled)
                {
                    int component = RegressionRegion(start);
                    var remote = Enumerable.Range(18, 12)
                        .SelectMany(distance => Enumerable.Range(-4, 9).Select(y => (X: start.X - distance, Y: start.Y + y)))
                        .FirstOrDefault(tile => IsFreeGround(tile.X, tile.Y) && RegressionRegion(tile) == component);
                    oldWaypoint = Enumerable.Range(3, 5).Select(y => (X: start.X, Y: start.Y + y))
                        .FirstOrDefault(tile => IsFreeGround(tile.X, tile.Y) && RegressionRegion(tile) == component);
                    Runner.Require(remote != default && oldWaypoint != default, "prefilled HUD fixture needs remote and local dry targets");
                    QueueHudGroundWaypoints(tribe, remote, oldWaypoint);
                    yield return new Until("both actors start the long Move with the old waypoint still pending", () =>
                    {
                        lock (WorldActions.Engine())
                        {
                            var melee = ReadRegressionOrder(maceman, macemanGlobal);
                            return HudGroundPendingWaypoints(archer, archerGlobal) == 1 &&
                                HudGroundPendingWaypoints(maceman, macemanGlobal) == 1 &&
                                melee.AIOrder == (int)TribeAICommand.MoveHerePosition && melee.Target.X < start.X - 10 &&
                                melee.Position != melee.Target;
                        }
                    });
                }
                var previous = ReadRegressionOrder(maceman, macemanGlobal);
                var orderAtAttack = previous;
                bool moved = false, attacked = false, fired = false;
                bool sawAttackPre = false, keptMeleeOrder = false;
                bool macemanMoved = false, archerMoved = false;
                (int Archer, int Maceman) queuesBeforeAttack = (-1, -1);
                (int Archer, int Maceman) queuesAtAttack = (-1, -1);
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && args.TribeId == tribe &&
                        (!prefilled || (args.TileX, args.TileY) == target)) moved = true;
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.TribeId != tribe || args.AICommand != TribeAICommand.AttackTilePosition ||
                        (args.TargetValue1, args.TargetValue2) != target) return;
                    if (prefilled && args.Phase == EventHookPhase.Pre)
                    {
                        orderAtAttack = ReadRegressionOrder(maceman, macemanGlobal);
                        queuesBeforeAttack = (HudGroundPendingWaypoints(archer, archerGlobal),
                            HudGroundPendingWaypoints(maceman, macemanGlobal));
                        sawAttackPre = true;
                    }
                    if (args.Phase != EventHookPhase.Post || args.ReturnValue != 1) return;
                    if (prefilled)
                    {
                        queuesAtAttack = (HudGroundPendingWaypoints(archer, archerGlobal),
                            HudGroundPendingWaypoints(maceman, macemanGlobal));
                        keptMeleeOrder = sawAttackPre && ReadRegressionOrder(maceman, macemanGlobal) == orderAtAttack;
                    }
                    attacked = true;
                }))
                using (ProjectileR3EventHooks.OnProjectileSpawn.Observable.Subscribe(args =>
                {
                    if (attacked && args.Phase == EventHookPhase.Post && args.SourceUnitId == archer && args.ReturnValue > 0) fired = true;
                }))
                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (!prefilled || args.Phase != EventHookPhase.Post || args.ReturnValue != 1 ||
                        (args.TileX, args.TileY) != oldWaypoint) return;
                    if (args.UnitId == maceman) macemanMoved = true;
                    if (args.UnitId == archer) archerMoved = true;
                }))
                {
                    MainViewModel.Instance.ButtonUnitAttackHereCommand.Execute(null);
                    Runner.Require(AttackHereSteps.ReadModes() == (5, 5), "ground attack did not arm native mode 5");
                    (int File, int Image, int Command, int Detail) cursor = default;
                    foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target) &&
                        GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 && GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0,
                        actual => cursor = actual, shift: shift)) yield return wait;
                    yield return new Until("the Archer has fired after the native HUD ground AttackTilePosition", () => attacked && fired);
                    var current = ReadRegressionOrder(maceman, macemanGlobal);
                    AcceptLog.Info($"PATHFINDING_REGRESSION_HUD_GROUND shift={shift} target={target} cursor={cursor} attack={attacked} fired={fired} " +
                        $"move={moved} macemanBefore={previous} macemanAfter={current} mode={AttackHereSteps.ReadModes()}");
                    Runner.Require(cursor == (0x6B, 0x20, 9, 0) && !moved && AttackHereSteps.ReadModes() == (1, 1) &&
                        (prefilled ? keptMeleeOrder : current == previous),
                        "HUD ground Attack ordered movement or changed the Maceman that cannot attack the ground");
                    if (prefilled)
                    {
                        Runner.Require(queuesBeforeAttack == (1, 1) && queuesAtAttack == (0, 1),
                            $"HUD ground attack must retire only the Archer's old waypoint, observed={queuesBeforeAttack}->{queuesAtAttack}");
                        yield return new Until("the excluded Maceman executes the previous queued waypoint",
                            () => macemanMoved && ReadRegressionOrder(maceman, macemanGlobal).Position == oldWaypoint &&
                                HudGroundPendingWaypoints(maceman, macemanGlobal) == 0);
                        Runner.Require(!archerMoved && HudGroundPendingWaypoints(archer, archerGlobal) == 0,
                            "the Archer received the superseded waypoint after shooting");
                        AcceptLog.Info($"PATHFINDING_REGRESSION_HUD_PREFILLED shift={shift} queuesBefore={queuesBeforeAttack} queuesAfter={queuesAtAttack} " +
                            $"waypoint={oldWaypoint} macemanArrived={macemanMoved} archerMoved={archerMoved}");
                    }
                }
            }
            finally
            {
                RemoveRegressionActor(archer, archerGlobal);
                RemoveRegressionActor(maceman, macemanGlobal);
            }
        }

        private static void QueueHudGroundWaypoints(int tribe, (int X, int Y) first, (int X, int Y) last)
        {
            lock (WorldActions.Engine())
            {
                var director = EditorDirector.instance;
                Runner.Require(director != null, "HUD waypoint setup needs the native input context");
                bool shift = director.shiftPressed;
                try
                {
                    director.shiftPressed = true;
                    Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, first.X, first.Y,
                        tribeMoveType: TribeMoveType.DefaultInSync), "the long first waypoint was refused");
                    Runner.Require(GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, last.X, last.Y,
                        tribeMoveType: TribeMoveType.DefaultInSync), "the previous waypoint was refused");
                }
                finally { director.shiftPressed = shift; }
            }
        }

        private static int HudGroundPendingWaypoints(int id, uint global)
        {
            lock (WorldActions.Engine())
            {
                object queue = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processExtendedShiftCommandQueueRuntime");
                Runner.Require(queue != null, "HUD prefilled test needs the live extended Shift queue");
                var cohorts = AccessTools.Field(queue.GetType(), "cohorts")?.GetValue(queue) as IDictionary;
                Runner.Require(cohorts != null, "extended Shift cohorts are unavailable to the test");
                foreach (object cohort in cohorts.Values)
                {
                    var type = cohort.GetType();
                    foreach (object member in (IEnumerable)AccessTools.Property(type, "Members").GetValue(cohort))
                    {
                        var identity = member.GetType();
                        if ((int)AccessTools.Property(identity, "UnitId").GetValue(member) == id &&
                            (uint)AccessTools.Property(identity, "GlobalId").GetValue(member) == global)
                            return (int)AccessTools.Property(type, "PendingCount").GetValue(cohort);
                    }
                }
                return 0;
            }
        }

        private static IEnumerable<Wait> ProveOrdinaryWallMove((int X, int Y) sourceTile, (int X, int Y) target)
        {
            int assassin = SpawnRegressionActor(owner, sourceTile, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            uint global = ReadRegressionActorIdentity(assassin);
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { assassin })) yield return wait;
                (int File, int Image, int Command, int Detail) cursor = default;
                foreach (Wait wait in RegressionClick(target, () => RegressionFortificationHover("wall", target, 0), actual => cursor = actual))
                    yield return wait;
                Runner.Require(IsKeepMoveFeedback(cursor), $"the ordinary click must offer movement to the reachable wall: {cursor}");
                yield return new Until("the Assassin reaches the exact wall via ordinary Move", () => PathfindingShiftOrders.Tile(assassin) == target);
            }
            finally { RemoveRegressionActor(assassin, global); }
            yield return new Until("the first Assassin is removed", () => !IsRegressionActorAlive(assassin, global));
        }

        private static IEnumerable<Wait> RegressionHudRejectWallAttack((int X, int Y) sourceTile, (int X, int Y) target)
        {
            foreach (Wait wait in ProveOrdinaryWallMove(sourceTile, target)) yield return wait;
            int assassin = SpawnRegressionActor(owner, sourceTile, eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            uint global = ReadRegressionActorIdentity(assassin);
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { assassin })) yield return wait;
                int tribe = RegressionTribe(assassin);
                var previous = ReadRegressionOrder(assassin, global);
                bool ordered = false;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && args.TribeId == tribe) ordered = true;
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && args.TribeId == tribe) ordered = true;
                }))
                {
                    MainViewModel.Instance.ButtonUnitAttackHereCommand.Execute(null);
                    Runner.Require(AttackHereSteps.ReadModes() == (5, 5), "the blocked wall test did not arm native mode 5");
                    (int File, int Image, int Command, int Detail) cursor = default;
                    foreach (Wait wait in RegressionClick(target, () => RegressionHudWallHover(target), actual => cursor = actual))
                        yield return wait;
                    int clickedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the rejected click has passed the native command window", () =>
                        Volatile.Read(ref FrameworkPlugin.Ticks) >= clickedAt + 12);
                    Runner.Require(cursor == (0xAC, 0x41, 0x11, -1) && !ordered &&
                        ReadRegressionOrder(assassin, global) == previous && AttackHereSteps.ReadModes() == (5, 5),
                        $"the rejected wall attack changed the Assassin, his order or native mode: {cursor}, ordered={ordered}");
                    AcceptLog.Info($"PATHFINDING_REGRESSION_RESULT fortification-hud-blocked wall={target} cursor={cursor} ordered={ordered} prior={previous}");
                }
            }
            finally
            {
                if (AttackHereSteps.ReadModes() == (5, 5)) MainViewModel.Instance.ButtonUnitAttackHereCommand.Execute(null);
                RemoveRegressionActor(assassin, global);
            }
        }

        private static unsafe bool RegressionHudWallHover((int X, int Y) target)
        {
            var cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
            int rawTile = GameTileManagerAPI.Instance.GetTileId(target.X, target.Y);
            return cursor != null && cursor->r_MouseTileId == (uint)rawTile && RegressionFortificationHover("wall", target, 0);
        }
    }
}
