using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Projectiles;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace InGameTestFramework
{
    // GRP-01 G14 (Attack Here building cursor, hook 0x8E0B1) and the deferred-move preservation (unit +0xEC/+0xEE,
    // native row +0x748) of members the mod excludes from building and wall attacks (adapters 0x11FCC9/0x1203FF).
    // World: SP-pathfinding-group-g14-ec = the g15-g18 fixture (own moat island, hostile ring with own ladder,
    // inner stairs and the Hovel inside). Every case starts on fixed fixture tiles and removes its actors.
    internal static partial class PathfindingHoverSteps
    {
        private static (int X, int Y) g14Tower, g14OuterHovel;

        private static void RegisterGroupG14Steps()
        {
            Runner.Register("PathfindingG14.RequireHooks", G14RequireHooks);
            Runner.Register("PathfindingG14.HudMeleeBlocked", G14HudMeleeBlocked);
            Runner.Register("PathfindingG14.MixedBuildingAttack", G14MixedBuildingAttack);
            Runner.Register("PathfindingG14.PlaceRangedTargets", G14PlaceRangedTargets);
            Runner.Register("PathfindingG14.HudRangedOrdinary", G14HudRangedOrdinary);
            Runner.Register("PathfindingG14.HudRangedTower", G14HudRangedTower);
            Runner.Register("PathfindingG14.WallAttack", G14WallAttack);
        }

        // The cases prove the installed Pathfinding build; a build without the G14 commit must fail here, not later.
        private static IEnumerable<Wait> G14RequireHooks(Step step)
        {
            g14RingWalls = null; // a new G14 world; the first wall case captures its ring
            object runtime = G14Runtime();
            bool cursor = G14Flag(runtime, "hudBuildingAttackCursorReady");
            bool building = G14Flag(runtime, "manualBuildingAttackReady");
            bool wall = G14Flag(runtime, "manualWallAttackReady");
            var saves = AccessTools.Field(runtime.GetType(), "attackDeferredMoveSaves");
            Runner.Require(AccessTools.Field(runtime.GetType(), "hudBuildingCursorDecision") != null && saves != null,
                "the installed Pathfinding build lacks the G14 cursor decision or the deferred-move saves");
            AcceptLog.Info($"PATHFINDING_G14_HOOKS cursor={cursor} buildingDispatch={building} wallDispatch={wall} " +
                $"saves={saves.GetValue(runtime) != null}");
            Runner.Require(cursor && building && wall, "G14 cursor hook or the building/wall dispatch adapters are not installed");
            yield break;
        }

        // (a) No member has a legal approach and the G14 hook is the deciding refusal: a Crossbowman and a Knight on the
        // own moat island at the Hovel behind the hostile ring. Neither can leave the island (the Knight cannot cross
        // the moat; the Crossbowman is no digger), and at an ordinary building command 36 sends Crossbowmen through
        // the melee approach loop as well. A melee-only selection cannot prove G14 here: its representative takes
        // B70C0 (plus the Pathfinding moat upgrade) and, without a ranged member, 196790 refuses before 0x8E0B1
        // (run grp-accept-run/010: Knights only, decision none). 18D460 ranks ranged types before melee, so the
        // Crossbowman represents the selection, and ranged types at ordinary buildings take the pure distance test
        // (8DDA0 -> 8E028), which reaches the hook.
        private static IEnumerable<Wait> G14HudMeleeBlocked(Step step)
        {
            var fixture = G14Island();
            var hovel = G14Hovel(false);
            int xbow = SpawnRegressionActor(owner, fixture.Start, eChimps.CHIMP_TYPE_XBOWMAN);
            int knight = SpawnRegressionActor(owner, fixture.Companion, eChimps.CHIMP_TYPE_KNIGHT);
            uint xbowGlobal = ReadRegressionActorIdentity(xbow), knightGlobal = ReadRegressionActorIdentity(knight);
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { xbow, knight })) yield return wait;
                var xbowBefore = ReadRegressionOrder(xbow, xbowGlobal);
                var knightBefore = ReadRegressionOrder(knight, knightGlobal);
                int tribe = RegressionTribe(xbow);
                var orders = new List<(bool Move, TribeAICommand Command, int A, int B)>();
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && (args.TribeId == tribe || args.TribeId == RegressionTribe(xbow)))
                        lock (orders) orders.Add((true, default, args.TileX, args.TileY));
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && (args.TribeId == tribe || args.TribeId == RegressionTribe(xbow)))
                        lock (orders) orders.Add((false, args.AICommand, args.TargetValue1, args.TargetValue2));
                }))
                {
                    G14ArmAttackHere();
                    G14ClearCursorDecision();
                    (int File, int Image, int Command, int Detail) cursor = default, expected = default;
                    (int X, int Y) mouse = default;
                    string vanilla = null;
                    G14CursorDecision decision = default;
                    foreach (Wait wait in RegressionClick(ladderAttackBuilding, () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == hovel.Id,
                        actual =>
                        {
                            cursor = actual;
                            decision = G14ReadCursorDecision();
                            expected = G14ExpectedFailedDistanceCursor(new[] { xbow, knight }, ladderAttackBuilding, true, out mouse, out vanilla);
                        })) yield return wait;
                    int clickedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the refused HUD click has passed the native command window", () =>
                        Volatile.Read(ref FrameworkPlugin.Ticks) >= clickedAt + 20);
                    (bool Move, TribeAICommand Command, int A, int B)[] seen;
                    lock (orders) seen = orders.ToArray();
                    string seenText = string.Join("; ", seen.Select(order => order.Move ? $"MoveHere ({order.A},{order.B})" : $"{order.Command} {order.A}/{order.B}"));
                    AcceptLog.Info($"PATHFINDING_G14_HUD_MELEE_BLOCKED hovel={hovel.Id}/{hovel.Global} cursor={cursor} expected={expected} {vanilla} " +
                        $"decision={decision} orders=[{seenText}] mode={AttackHereSteps.ReadModes()} " +
                        $"members={DescribeRegressionActor(xbow)} | {DescribeRegressionActor(knight)}");
                    // Trigger proof: the G14 hook itself evaluated this hover and proved the empty member set.
                    Runner.Require(decision.Present && decision.BuildingId == hovel.Id && decision.BuildingGlobal == hovel.Global && !decision.Keep,
                        $"the G14 hook did not refuse this Hovel (decision={decision}); a refusal before 0x8E0B1 would not prove G14");
                    // The hook continues at 0x8E130, Vanilla's failed-distance continuation for this representative.
                    Runner.Require(cursor == expected, $"the refused Hovel must show Vanilla's failed-distance cursor {expected} ({vanilla}), got {cursor}");
                    Runner.Require(!seen.Any(order => order.Move || order.Command == TribeAICommand.ForceAttackBuilding ||
                        order.Command == TribeAICommand.AttackBuilding),
                        $"the refused HUD click issued a building attack or a Move: {seenText}");
                    bool ground = expected == (0x6B, 0x20, 9, 0);
                    // A ground cursor is Vanilla's accepted ground Attack Here at the mouse tile (ranged only, melee skipped).
                    Runner.Require(ground
                        ? seen.Length > 0 && seen.All(order => order.Command == TribeAICommand.AttackTilePosition && (order.A, order.B) == mouse)
                        : seen.Length == 0,
                        $"the click on the {(ground ? "ground" : "blocked")} cursor issued [{seenText}]");
                    Runner.Require(ReadRegressionOrder(knight, knightGlobal) == knightBefore &&
                        (ground || ReadRegressionOrder(xbow, xbowGlobal) == xbowBefore),
                        $"the refused HUD click changed a member: {DescribeRegressionActor(xbow)} | {DescribeRegressionActor(knight)}");
                    Runner.Require(RegressionBuildingGlobal(ladderAttackBuilding) == hovel.Global &&
                        (ground || ReadRegressionBuildingHealth(hovel.Id, hovel.Global) == hovel.Health), "the refused click changed the Hovel");
                    AcceptLog.Info($"PATHFINDING_G14_RESULT case=hud-no-approach-blocked hovel={hovel.Id}/{hovel.Global} cursor={cursor} keep={decision.Keep}");
                }
            }
            finally
            {
                G14DisarmAttackHere();
                RemoveRegressionActor(xbow, xbowGlobal);
                RemoveRegressionActor(knight, knightGlobal);
            }
            foreach (Wait wait in G14AwaitRemoved(new[] { fixture.Start, fixture.Companion }, (xbow, xbowGlobal), (knight, knightGlobal)))
                yield return wait;
        }

        // (b) and +0xEC (building): Maceman (crosses the own moat, climbs the own ladder) and Knight (no approach)
        // on the island. Args: "hud" = Attack Here (command 36), "click" = ordinary click (command 9).
        private static IEnumerable<Wait> G14MixedBuildingAttack(Step step)
        {
            bool hud = step.Arg(0, "click") == "hud";
            TribeAICommand command = hud ? TribeAICommand.ForceAttackBuilding : TribeAICommand.AttackBuilding;
            var fixture = G14Island();
            var wall = (X: west, Y: wallCenter.Y);
            Runner.Require(RegressionLadderConnects(wall, RegressionRegion(fixture.Approach), RegressionRegion(wall)),
                "the live own ladder must connect the dry approach to the crest");
            var hovel = G14Hovel(true);
            var (maceman, knight) = SpawnRegressionPair("capable-first", fixture.Start, eChimps.CHIMP_TYPE_MACEMAN,
                fixture.Companion, eChimps.CHIMP_TYPE_KNIGHT);
            uint macemanGlobal = ReadRegressionActorIdentity(maceman), knightGlobal = ReadRegressionActorIdentity(knight);
            try
            {
                foreach (Wait wait in SelectRegressionPair("capable-first", maceman, knight)) yield return wait;
                var rally = FindMoatIslandRally(fixture.Start, fixture.Companion);
                lock (WorldActions.Engine()) MoveRegressionActor(knight, rally);
                yield return new Until("the excluded Knight has a live island Move before the building click", () =>
                {
                    var order = ReadRegressionOrder(knight, knightGlobal);
                    return order.Target == rally && order.Position != rally && order.PlanLength > 0;
                });
                var knightBefore = ReadRegressionOrder(knight, knightGlobal);
                int tribe = RegressionTribe(maceman);
                // Sentinels: the Maceman's own tile, the Knight's live Move target (harmless if the game consumes it).
                var probe = new G14DeferredProbe(id => id == tribe || id == RegressionTribe(maceman), command, hovel.Id, hovel.Global,
                    new[] { (maceman, macemanGlobal, G14Pack(fixture.Start)), (knight, knightGlobal, G14Pack(rally)) });
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                    probe.Observe(args.Phase, args.TribeId, args.AICommand, args.TargetValue1, args.TargetValue2, args.ReturnValue)))
                {
                    if (hud)
                    {
                        G14ArmAttackHere();
                        G14ClearCursorDecision();
                    }
                    (int File, int Image, int Command, int Detail) cursor = default;
                    G14CursorDecision decision = default;
                    foreach (Wait wait in RegressionClick(ladderAttackBuilding, () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == hovel.Id,
                        actual => { cursor = actual; if (hud) decision = G14ReadCursorDecision(); })) yield return wait;
                    AcceptLog.Info($"PATHFINDING_G14_BUILDING_CURSOR input={(hud ? "hud" : "click")} hovel={hovel.Id}/{hovel.Global} cursor={cursor} decision={decision}");
                    Runner.Require(cursor.File == 0x6B && cursor.Image == 0x20 && cursor.Command == 9 && cursor.Detail > 0,
                        $"a selection with a capable Maceman must show the object attack cursor, got {cursor}");
                    if (hud)
                        Runner.Require(decision.Present && decision.BuildingId == hovel.Id && decision.BuildingGlobal == hovel.Global && decision.Keep,
                            $"the G14 hook must keep the attack cursor for the capable Maceman, decision={decision}");
                    yield return new Until($"native {command} for Hovel {hovel.Id}/{hovel.Global} returned", () => probe.Completed);
                    var after = ReadRegressionOrder(knight, knightGlobal);
                    AcceptLog.Info($"PATHFINDING_G14_DEFERRED kind=building input={(hud ? "hud" : "click")} {probe} " +
                        $"knightBefore={knightBefore} knightAfter={after}");
                    Runner.Require(probe.Result == 1 && probe.Failure == null, $"{command} on the exact Hovel failed: {probe}");
                    // Admitted control in the same call: Vanilla's loop-1 clear stays.
                    Runner.Require(probe.Pre[0] == G14Pack(fixture.Start) && probe.Post[0] == 0,
                        $"the admitted Maceman's deferred move must be cleared like Vanilla: {probe}");
                    // Excluded member: the mod's loop-2 skip writes back the saved value.
                    Runner.Require(probe.Pre[1] == G14Pack(rally) && probe.Post[1] == G14Pack(rally),
                        $"the excluded Knight lost its deferred move: {probe}");
                    Runner.Require(after.Target == rally && after.AIOrder == knightBefore.AIOrder && after.ContextTarget == knightBefore.ContextTarget,
                        $"the building attack changed the excluded Knight's live order from {knightBefore} to {after}");
                    yield return new Until($"Maceman crosses the moat, climbs the own ladder and damages Hovel {hovel.Id}/{hovel.Global}", () =>
                        IsRegressionActorAlive(maceman, macemanGlobal) && IsInsideWall(maceman) &&
                        RegressionBuildingGlobal(ladderAttackBuilding) == hovel.Global &&
                        ReadRegressionBuildingHealth(hovel.Id, hovel.Global) < hovel.Health);
                    yield return new Until("the excluded Knight finished its original island Move", () =>
                        ReadRegressionOrder(knight, knightGlobal).Position == rally);
                    AcceptLog.Info($"PATHFINDING_G14_RESULT case=building-{(hud ? "hud" : "click")} hovel={hovel.Id}/{hovel.Global} " +
                        $"health={hovel.Health}->{ReadRegressionBuildingHealth(hovel.Id, hovel.Global)} cursor={cursor} keep={decision.Keep} " +
                        $"deferred(maceman {probe.Pre[0]:X8}->{probe.Post[0]:X8}, knight {probe.Pre[1]:X8}->{probe.Post[1]:X8})");
                }
            }
            finally
            {
                if (hud) G14DisarmAttackHere();
                RemoveRegressionActor(maceman, macemanGlobal);
                RemoveRegressionActor(knight, knightGlobal);
            }
            foreach (Wait wait in G14AwaitRemoved(new[] { fixture.Start, fixture.Companion }, (maceman, macemanGlobal), (knight, knightGlobal)))
                yield return wait;
        }

        // A hostile tower (ranged fortification) and a hostile Hovel (ordinary building) beside the island,
        // on the side away from the ring, so the island actors are in range but cannot walk there.
        private static IEnumerable<Wait> G14PlaceRangedTargets(Step step)
        {
            var fixture = G14Island();
            var axis = G14AwayFromRing(fixture);
            lock (WorldActions.Engine())
            {
                g14Tower = G14NearestSite(fixture.Start, axis, eMappers.MAPPER_TOWER2);
                WithLadderBarrierBuildRange(() => PlaceRegressionBuilding(g14Tower, eMappers.MAPPER_TOWER2));
            }
            yield return new Until("the hostile tower beside the island is live", () => RegressionBuildingGlobal(g14Tower) != 0);
            lock (WorldActions.Engine())
            {
                g14OuterHovel = G14NearestSite(fixture.Start, axis, eMappers.MAPPER_HOVEL);
                WithLadderBarrierBuildRange(() => PlaceRegressionBuilding(g14OuterHovel, eMappers.MAPPER_HOVEL));
            }
            yield return new Until("the hostile Hovel beside the island is live", () => RegressionBuildingGlobal(g14OuterHovel) != 0);
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("both buildings are published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
                VerifyLadderBarrierMoat(fixture.Start);
                VerifyLadderBarrier(fixture);
                int tower = BuildingIdAtRegressionTile(g14Tower), outer = BuildingIdAtRegressionTile(g14OuterHovel);
                eStructs towerType = G14BuildingType(tower, RegressionBuildingGlobal(g14Tower));
                eStructs outerType = G14BuildingType(outer, RegressionBuildingGlobal(g14OuterHovel));
                Runner.Require(towerType >= eStructs.STRUCT_TOWER1 && towerType <= eStructs.STRUCT_TOWER5,
                    $"the tower fixture is {towerType}, not a ranged fortification");
                Runner.Require(!(outerType >= eStructs.STRUCT_TOWER1 && outerType <= eStructs.STRUCT_TOWER5) &&
                    !(outerType >= eStructs.STRUCT_GATE_MAIN && outerType <= eStructs.STRUCT_GATE_POSTERN) && outerType != eStructs.STRUCT_PITCH_DITCH,
                    $"the ordinary building fixture is {outerType}");
                AcceptLog.Info($"PATHFINDING_G14_RANGED_FIXTURE island={fixture.Start}/{RegressionRegion(fixture.Start)} axis={axis} " +
                    $"tower={g14Tower}/{tower}/{towerType} hovel={g14OuterHovel}/{outer}/{outerType} " +
                    $"distance={G14Steps(fixture.Start, g14Tower)}/{G14Steps(fixture.Start, g14OuterHovel)}");
            }
        }

        // Control for (c): the same Crossbowmen at an ordinary building have only the approach role and no route
        // off the island, so the hook must lower the cursor to Vanilla's failed-distance continuation. With the pointer
        // on the Hovel footprint Vanilla's router leaves the cursor tile at (0,0) (see G14ExpectedFailedDistanceCursor),
        // so that continuation is the blocked cursor, as under a real mouse on the footprint.
        private static IEnumerable<Wait> G14HudRangedOrdinary(Step step)
        {
            var fixture = G14Island();
            int building = BuildingIdAtRegressionTile(g14OuterHovel);
            uint global = RegressionBuildingGlobal(g14OuterHovel);
            Runner.Require(global != 0, "the ordinary building beside the island is missing");
            int first = SpawnRegressionActor(owner, fixture.Start, eChimps.CHIMP_TYPE_XBOWMAN);
            int second = SpawnRegressionActor(owner, fixture.Companion, eChimps.CHIMP_TYPE_XBOWMAN);
            uint firstGlobal = ReadRegressionActorIdentity(first), secondGlobal = ReadRegressionActorIdentity(second);
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { first, second })) yield return wait;
                G14ArmAttackHere();
                G14ClearCursorDecision();
                (int File, int Image, int Command, int Detail) cursor = default, expected = default;
                string vanilla = null;
                G14CursorDecision decision = default;
                foreach (Wait wait in G14Hover(g14OuterHovel, building, actual =>
                {
                    cursor = actual;
                    decision = G14ReadCursorDecision();
                    expected = G14ExpectedFailedDistanceCursor(new[] { first, second }, g14OuterHovel, true, out _, out vanilla);
                }))
                    yield return wait;
                AcceptLog.Info($"PATHFINDING_G14_HUD_RANGED_ORDINARY building={building}/{global} cursor={cursor} expected={expected} {vanilla} decision={decision}");
                Runner.Require(decision.Present && decision.BuildingId == building && decision.BuildingGlobal == global && !decision.Keep,
                    $"Crossbowmen without a route must be refused at an ordinary building by the G14 hook, decision={decision}");
                // Exact Vanilla continuation from the same native state; a mismatch means the hook's jump to 0x8E130
                // does not reproduce Vanilla's failed-distance state.
                Runner.Require(cursor == expected, $"the lowered cursor must be Vanilla's failed-distance cursor {expected} ({vanilla}), got {cursor}");
                AcceptLog.Info($"PATHFINDING_G14_RESULT case=hud-ranged-ordinary building={building}/{global} cursor={cursor} keep={decision.Keep}");
            }
            finally
            {
                G14DisarmAttackHere();
                RemoveRegressionActor(first, firstGlobal);
                RemoveRegressionActor(second, secondGlobal);
            }
            foreach (Wait wait in G14AwaitRemoved(new[] { fixture.Start, fixture.Companion }, (first, firstGlobal), (second, secondGlobal)))
                yield return wait;
        }

        // (c) Ranged-only selection at a hostile tower: Vanilla stays in charge, G14 does not take part. In mode 5
        // a ranged representative at a gate or tower gets EBX = -1 (8DDA0 -> 8DDD7 -> 8DE27 -> 8DF92 -> 8E028), so
        // the distance test fails before 0x8E0B1 and 8ED3C offers ground Attack Here in reach. 18D460 ranks ranged
        // types first, so any selection with a Crossbowman has this representative; the hook's direct ranged role
        // at gates and towers mirrors command 36 and only matters for a non-ranged representative. The click fires
        // at the clicked tile without any approach (the Crossbowmen stay on the island).
        private static IEnumerable<Wait> G14HudRangedTower(Step step)
        {
            var fixture = G14Island();
            int tower = BuildingIdAtRegressionTile(g14Tower);
            uint global = RegressionBuildingGlobal(g14Tower);
            Runner.Require(global != 0, "the hostile tower beside the island is missing");
            int island = RegressionRegion(fixture.Start);
            int first = SpawnRegressionActor(owner, fixture.Start, eChimps.CHIMP_TYPE_XBOWMAN);
            int second = SpawnRegressionActor(owner, fixture.Companion, eChimps.CHIMP_TYPE_XBOWMAN);
            uint firstGlobal = ReadRegressionActorIdentity(first), secondGlobal = ReadRegressionActorIdentity(second);
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { first, second })) yield return wait;
                int tribe = RegressionTribe(first);
                bool posted = false, moved = false, building = false;
                (int X, int Y) mouse = (-1, -1);
                long result = 0;
                int fired = 0;
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && (args.TribeId == tribe || args.TribeId == RegressionTribe(first))) moved = true;
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || (args.TribeId != tribe && args.TribeId != RegressionTribe(first))) return;
                    AcceptLog.Info($"PATHFINDING_G14_RANGED_ORDER command={args.AICommand} target={args.TargetValue1}/{args.TargetValue2} result={args.ReturnValue}");
                    if (args.AICommand == TribeAICommand.ForceAttackBuilding || args.AICommand == TribeAICommand.AttackBuilding) building = true;
                    if (args.AICommand == TribeAICommand.AttackTilePosition && (args.TargetValue1, args.TargetValue2) == mouse && !posted)
                    {
                        result = args.ReturnValue;
                        posted = true;
                    }
                }))
                using (ProjectileR3EventHooks.OnProjectileSpawn.Observable.Subscribe(args =>
                {
                    if (posted && args.Phase == EventHookPhase.Post && args.ReturnValue > 0 &&
                        (args.SourceUnitId == first || args.SourceUnitId == second)) Interlocked.Increment(ref fired);
                }))
                {
                    G14ArmAttackHere();
                    G14ClearCursorDecision();
                    (int File, int Image, int Command, int Detail) cursor = default, expected = default;
                    string vanilla = null;
                    G14CursorDecision decision = default;
                    foreach (Wait wait in RegressionClick(g14Tower, () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == tower,
                        actual =>
                        {
                            cursor = actual;
                            decision = G14ReadCursorDecision();
                            expected = G14ExpectedFailedDistanceCursor(new[] { first, second }, g14Tower, false, out var tile, out vanilla);
                            mouse = tile;
                        })) yield return wait;
                    AcceptLog.Info($"PATHFINDING_G14_HUD_RANGED_TOWER tower={tower}/{global} cursor={cursor} expected={expected} {vanilla} decision={decision}");
                    // Vanilla's refusal precedes 0x8E0B1: the hook neither ran nor changed the cursor.
                    Runner.Require(!decision.Present, $"the G14 hook ran for a ranged representative at a tower, decision={decision}");
                    // The fixture keeps the tower in ground range, so Vanilla offers ground Attack Here at the tower tile.
                    Runner.Require(expected == (0x6B, 0x20, 9, 0) && cursor == expected,
                        $"Crossbowmen at a hostile tower must see Vanilla's ground Attack Here in reach ({vanilla}), got {cursor}");
                    yield return new Until($"native AttackTilePosition at {mouse} beside tower {tower}/{global} posted", () => posted);
                    Runner.Require(result == 1 && !moved && !building,
                        $"ranged HUD ground attack returned {result}, issued a Move={moved} or a building attack={building}");
                    yield return new Until("a Crossbowman fires after the HUD ground attack", () => Volatile.Read(ref fired) > 0);
                    var positions = new[] { PathfindingShiftOrders.Tile(first), PathfindingShiftOrders.Tile(second) };
                    Runner.Require(positions.All(position => RegressionRegion(position) == island),
                        $"ranged fire must not need an approach; the Crossbowmen left the island: {string.Join(", ", positions)}");
                    AcceptLog.Info($"PATHFINDING_G14_RESULT case=hud-ranged-tower-vanilla tower={tower}/{global} cursor={cursor} " +
                        $"result={result} projectiles={Volatile.Read(ref fired)}");
                }
            }
            finally
            {
                G14DisarmAttackHere();
                RemoveRegressionActor(first, firstGlobal);
                RemoveRegressionActor(second, secondGlobal);
            }
            foreach (Wait wait in G14AwaitRemoved(new[] { fixture.Start, fixture.Companion }, (first, firstGlobal), (second, secondGlobal)))
                yield return wait;
        }

        // +0xEC on the wall dispatch. Args: "island" = Maceman + Knight on the moat island (Knight excluded, value
        // restored); "dry" = both on the dry ring approach (Knight admitted, value cleared like Vanilla). Arg 1: wall row offset.
        // The click uses the Unit HUD Attack Here mode: the own ladder gives the Maceman a route onto this crest, so a
        // normal click offers the ascent (BEF-07, cursor 0xAC/0xB5/1/-1) instead of the attack. In mode 5 the wall
        // branch (8EC13 -> B72C0) publishes the wall attack cursor 0x6B/0x20/9/6 (8ED03). In Attack Here the executed
        // order is the forced wall order 0x23 (Extender: Unknown35; AttackHereSteps audit and its passing HUD wall
        // tests), not AttackWallTileId 23 of the ordinary click. Run grp-accept-run/011 waited 150 s for 23 and saw
        // no matching event while the Maceman kept attacking (the crest merged into the approach afterwards).
        // The Pathfinding wall adapter treats both IDs as wall attacks (IsWallAttackCommand).
        private const TribeAICommand G14ForcedWallOrder = TribeAICommand.Unknown35;

        private static IEnumerable<Wait> G14WallAttack(Step step)
        {
            bool island = step.Arg(0, "island") == "island";
            int offset = int.Parse(step.Arg(1, "-3"), System.Globalization.CultureInfo.InvariantCulture);
            Runner.Require(offset != 0 && Math.Abs(offset) < wallCenter.Y - north, "the wall target must be a west face tile other than the ladder");
            // Independent of the previous case: rebuild any ring wall an earlier attack destroyed before the fixture check.
            foreach (Wait wait in G14RestoreRingWall()) yield return wait;
            var fixture = G14Island();
            var target = (X: west, Y: wallCenter.Y + offset);
            var tiles = GameTileManagerAPI.Instance;
            int tileId = tiles.GetTileId(target.X, target.Y);
            Runner.Require((tiles.GetTilePropertyFlag(tileId) & TilePropertyFlag.IsWall) != 0 && (tiles.GetWallOwnerLayer()[tileId] & 7) + 1 == enemy,
                $"wall fixture needs the hostile wall at {target}");
            byte damage = tiles.GetDamageLayer()[tileId];
            (int X, int Y) macemanStart, knightStart;
            if (island) (macemanStart, knightStart) = (fixture.Start, fixture.Companion);
            else
            {
                int approach = RegressionRegion(fixture.Approach);
                var dry = Enumerable.Range(2, 5).SelectMany(dx => Enumerable.Range(-2, 5).Select(dy => (X: west - dx, Y: target.Y + dy)))
                    .Where(tile => IsFreeGround(tile.X, tile.Y) && RegressionRegion(tile) == approach).Take(2).ToArray();
                Runner.Require(dry.Length == 2, $"no two free dry tiles on the ring approach beside {target}");
                (macemanStart, knightStart) = (dry[0], dry[1]);
            }
            var (maceman, knight) = SpawnRegressionPair("capable-first", macemanStart, eChimps.CHIMP_TYPE_MACEMAN,
                knightStart, eChimps.CHIMP_TYPE_KNIGHT);
            uint macemanGlobal = ReadRegressionActorIdentity(maceman), knightGlobal = ReadRegressionActorIdentity(knight);
            try
            {
                foreach (Wait wait in SelectRegressionPair("capable-first", maceman, knight)) yield return wait;
                (int X, int Y) knightSentinel = knightStart;
                if (island)
                {
                    knightSentinel = FindMoatIslandRally(fixture.Start, fixture.Companion);
                    var rally = knightSentinel;
                    lock (WorldActions.Engine()) MoveRegressionActor(knight, rally);
                    yield return new Until("the excluded Knight has a live island Move before the wall click", () =>
                    {
                        var order = ReadRegressionOrder(knight, knightGlobal);
                        return order.Target == rally && order.Position != rally && order.PlanLength > 0;
                    });
                }
                var knightBefore = ReadRegressionOrder(knight, knightGlobal);
                int tribe = RegressionTribe(maceman);
                var probe = new G14DeferredProbe(id => id == tribe || id == RegressionTribe(maceman), G14ForcedWallOrder, tileId, 0,
                    new[] { (maceman, macemanGlobal, G14Pack(macemanStart)), (knight, knightGlobal, G14Pack(knightSentinel)) });
                // Every order of these tribes after the click, so a missing or different dispatch is visible in the log.
                var seen = new List<string>();
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    probe.Observe(args.Phase, args.TribeId, args.AICommand, args.TargetValue1, args.TargetValue2, args.ReturnValue);
                    if (args.TribeId == tribe || args.TribeId == RegressionTribe(maceman) || args.TribeId == RegressionTribe(knight))
                        lock (seen) seen.Add($"{args.Phase}:{args.TribeId}:{args.AICommand}:{args.TargetValue1}/{args.TargetValue2}:{args.ReturnValue}");
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Pre && (args.TribeId == tribe || args.TribeId == RegressionTribe(maceman) ||
                        args.TribeId == RegressionTribe(knight)))
                        lock (seen) seen.Add($"Pre:{args.TribeId}:MoveHere:{args.TileX}/{args.TileY}");
                }))
                {
                    G14ArmAttackHere();
                    (int File, int Image, int Command, int Detail) cursor = default;
                    foreach (Wait wait in RegressionClick(target, () => RegressionFortificationHover("wall", target, 0), actual => cursor = actual))
                        yield return wait;
                    Runner.Require(cursor == (0x6B, 0x20, 9, 6),
                        $"in Attack Here the wall with a capable Maceman must show the wall attack cursor, got {cursor}");
                    int clickedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                    bool reported = false;
                    yield return new Until($"native {G14ForcedWallOrder} for wall {target}/{tileId} returned", () =>
                    {
                        if (probe.Completed) return true;
                        int elapsed = Volatile.Read(ref FrameworkPlugin.Ticks) - clickedAt;
                        if (elapsed < 60 || reported) return false;
                        // Bounded: one diagnostic snapshot, then fail instead of letting the attack run into the next case.
                        reported = true;
                        string orders;
                        lock (seen) orders = string.Join("; ", seen);
                        AcceptLog.Info($"PATHFINDING_G14_WALL_NO_DISPATCH wall={target}/{tileId} elapsedTicks={elapsed} " +
                            $"mode={AttackHereSteps.ReadModes()} tribes={tribe}/{RegressionTribe(maceman)}/{RegressionTribe(knight)} " +
                            $"orders=[{orders}] probe={probe} damage={damage}->{tiles.GetDamageLayer()[tileId]} " +
                            $"maceman={DescribeRegressionActor(maceman)} order={ReadRegressionOrder(maceman, macemanGlobal)} " +
                            $"knight={DescribeRegressionActor(knight)} order={ReadRegressionOrder(knight, knightGlobal)}");
                        throw new StepFailure($"no {G14ForcedWallOrder} dispatch for wall {target}/{tileId} within {elapsed} ticks; orders=[{orders}]");
                    });
                    string observed;
                    lock (seen) observed = string.Join("; ", seen);
                    AcceptLog.Info($"PATHFINDING_G14_WALL_ORDERS wall={target}/{tileId} mode={AttackHereSteps.ReadModes()} orders=[{observed}]");
                    var after = ReadRegressionOrder(knight, knightGlobal);
                    AcceptLog.Info($"PATHFINDING_G14_DEFERRED kind=wall start={(island ? "island" : "dry")} wall={target}/{tileId} {probe} " +
                        $"knightBefore={knightBefore} knightAfter={after}");
                    Runner.Require(probe.Result == 1 && probe.Failure == null, $"{G14ForcedWallOrder} on {target} failed: {probe}");
                    Runner.Require(probe.Pre[0] == G14Pack(macemanStart) && probe.Post[0] == 0,
                        $"the admitted Maceman's deferred move must be cleared like Vanilla: {probe}");
                    if (island)
                    {
                        Runner.Require(probe.Pre[1] == G14Pack(knightSentinel) && probe.Post[1] == G14Pack(knightSentinel),
                            $"the excluded Knight lost its deferred move: {probe}");
                        Runner.Require(after.Target == knightBefore.Target && after.AIOrder == knightBefore.AIOrder &&
                            after.ContextTarget == knightBefore.ContextTarget,
                            $"the wall attack changed the excluded Knight's live order from {knightBefore} to {after}");
                    }
                    else
                    {
                        Runner.Require(probe.Pre[1] == G14Pack(knightSentinel) && probe.Post[1] == 0,
                            $"the admitted Knight's deferred move must be cleared like Vanilla: {probe}");
                        Runner.Require(after != knightBefore, $"the dry Knight was not ordered by the wall attack: {after}");
                    }
                    yield return new Until($"the Maceman damages wall {target}", () => tiles.GetDamageLayer()[tileId] != damage);
                    if (island)
                        yield return new Until("the excluded Knight finished its original island Move", () =>
                            ReadRegressionOrder(knight, knightGlobal).Position == knightSentinel);
                    AcceptLog.Info($"PATHFINDING_G14_RESULT case=wall-{(island ? "island" : "dry")} wall={target}/{tileId} " +
                        $"damage={damage}->{tiles.GetDamageLayer()[tileId]} cursor={cursor} " +
                        $"deferred(maceman {probe.Pre[0]:X8}->{probe.Post[0]:X8}, knight {probe.Pre[1]:X8}->{probe.Post[1]:X8})");
                }
            }
            finally
            {
                G14DisarmAttackHere();
                RemoveRegressionActor(maceman, macemanGlobal);
                RemoveRegressionActor(knight, knightGlobal);
            }
            foreach (Wait wait in G14AwaitRemoved(new[] { macemanStart, knightStart }, (maceman, macemanGlobal), (knight, knightGlobal)))
                yield return wait;
        }

        // Hostile ring walls of the G14 world, captured before the first wall attack. A wall case may destroy its target
        // (run 011: the crest merged into the approach); every wall case first rebuilds the captured walls, refreshes the
        // path components and lets G14Island verify the three components again.
        private static HashSet<(int X, int Y)> g14RingWalls;

        private static IEnumerable<Wait> G14RestoreRingWall()
        {
            var tiles = GameTileManagerAPI.Instance;
            bool IsHostileWall((int X, int Y) point)
            {
                int id = tiles.GetTileId(point.X, point.Y);
                return (tiles.GetTilePropertyFlag(id) & TilePropertyFlag.IsWall) != 0 && (tiles.GetWallOwnerLayer()[id] & 7) + 1 == enemy;
            }
            (int X, int Y)[] missing;
            lock (WorldActions.Engine())
            {
                g14RingWalls ??= new HashSet<(int X, int Y)>(RingTiles().Where(IsHostileWall));
                missing = g14RingWalls.Where(point => !IsHostileWall(point)).ToArray();
            }
            if (missing.Length == 0) yield break;
            AcceptLog.Info($"PATHFINDING_G14_WALL_RESTORE missing=[{string.Join(" ", missing)}]");
            lock (WorldActions.Engine())
            {
                var players = GamePlayerManagerAPI.Instance;
                for (int i = 0; i < missing.Length; i++) players.TryAddGood(enemy, eGoods.STORED_STONE_BLOCKS, 25);
                WithLadderBarrierBuildRange(() =>
                {
                    foreach (var point in missing)
                        GameBuildingManagerAPI.Instance.CreateWall(enemy, point.X, point.Y, point.X, point.Y, eMappers.MAPPER_WALL);
                });
            }
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the rebuilt ring walls are published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                var still = missing.Where(point => !IsHostileWall(point)).ToArray();
                Runner.Require(still.Length == 0, $"could not rebuild the hostile ring walls [{string.Join(" ", still)}]");
                Runner.Require(APIShared.Pathfinding.PathComponentRefresh.TryRefresh(force: true, out _, out string why), why);
            }
            // Portal records follow the component rebuild (same settling as PrepareLadderBarrier).
            yield return new Until("portal records reflect the restored ring", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 23);
        }

        // Writes the sentinels in the Pre of the outermost matching 11E960 call and reads them in its Post, so no
        // simulation tick can consume or rewrite +0xEC between them; the difference is exactly the dispatch.
        private sealed class G14DeferredProbe
        {
            private readonly Func<int, bool> tribe;
            private readonly TribeAICommand command;
            private readonly int subject;
            private readonly uint global;
            private readonly (int Id, uint Global, uint Sentinel)[] members;
            private int depth, calls;
            private bool armed, completed;
            internal readonly uint[] Pre, Post;
            internal long Result;
            internal string Failure;

            internal G14DeferredProbe(Func<int, bool> tribe, TribeAICommand command, int subject, uint global,
                (int Id, uint Global, uint Sentinel)[] members)
            {
                this.tribe = tribe;
                this.command = command;
                this.subject = subject;
                this.global = global;
                this.members = members;
                Pre = new uint[members.Length];
                Post = new uint[members.Length];
            }

            internal bool Completed { get { lock (this) return completed; } }

            internal void Observe(EventHookPhase phase, int tribeId, TribeAICommand order, int target, int targetGlobal, long result)
            {
                if (order != command || target != subject || (global != 0 && targetGlobal != unchecked((int)global)) || !tribe(tribeId)) return;
                lock (this)
                {
                    if (phase == EventHookPhase.Pre)
                    {
                        calls++;
                        if (depth++ != 0 || armed) return;
                        armed = true;
                        // Never throw inside the native hook: record and assert later.
                        for (int i = 0; i < members.Length; i++)
                            if (!G14TryWriteDeferredMove(members[i].Id, members[i].Global, members[i].Sentinel) ||
                                !G14TryReadDeferredMove(members[i].Id, members[i].Global, out Pre[i]))
                                Failure ??= $"member {members[i].Id}/{members[i].Global} unavailable before the dispatch";
                    }
                    else if (phase == EventHookPhase.Post)
                    {
                        if (depth > 0) depth--;
                        if (!armed || completed || depth != 0) return;
                        for (int i = 0; i < members.Length; i++)
                            if (!G14TryReadDeferredMove(members[i].Id, members[i].Global, out Post[i]))
                                Failure ??= $"member {members[i].Id}/{members[i].Global} unavailable after the dispatch";
                        Result = result;
                        completed = true;
                    }
                }
            }

            public override string ToString()
            {
                lock (this)
                    return $"command={command} subject={subject}/{global} calls={calls} result={Result} failure={Failure ?? "none"} members=[" +
                        string.Join(", ", members.Select((member, i) => $"{member.Id}/{member.Global} sentinel={member.Sentinel:X8} pre={Pre[i]:X8} post={Post[i]:X8}")) + "]";
            }
        }

        private struct G14CursorDecision
        {
            internal bool Present, Keep;
            internal int BuildingId, Tick;
            internal uint BuildingGlobal;
            public override string ToString() => Present ? $"building={BuildingId}/{BuildingGlobal} keep={Keep} tick={Tick}" : "none";
        }

        private static object G14Runtime()
        {
            object runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime");
            Runner.Require(runtime != null, "the Pathfinding unit command runtime is not live");
            return runtime;
        }

        private static bool G14Flag(object runtime, string name)
        {
            var field = AccessTools.Field(runtime.GetType(), name);
            Runner.Require(field?.FieldType == typeof(bool), $"the installed Pathfinding build has no {name}");
            return (bool)field.GetValue(runtime);
        }

        // Only invalidates the per-tick cache; the next cursor evaluation rebuilds it.
        private static void G14ClearCursorDecision()
        {
            object runtime = G14Runtime();
            var field = AccessTools.Field(runtime.GetType(), "hudBuildingCursorDecision");
            Runner.Require(field != null, "the installed Pathfinding build has no G14 cursor decision");
            lock (WorldActions.Engine()) field.SetValue(runtime, null);
        }

        private static G14CursorDecision G14ReadCursorDecision()
        {
            object runtime = G14Runtime();
            object decision;
            lock (WorldActions.Engine()) decision = AccessTools.Field(runtime.GetType(), "hudBuildingCursorDecision")?.GetValue(runtime);
            if (decision == null) return default;
            var type = decision.GetType();
            return new G14CursorDecision
            {
                Present = true,
                Keep = (bool)AccessTools.Field(type, "Keep").GetValue(decision),
                BuildingId = (int)AccessTools.Field(type, "BuildingId").GetValue(decision),
                BuildingGlobal = (uint)AccessTools.Field(type, "BuildingGlobalId").GetValue(decision),
                Tick = (int)AccessTools.Field(type, "Tick").GetValue(decision)
            };
        }

        private static void G14ArmAttackHere()
        {
            Runner.Require(AttackHereSteps.ReadModes() == (1, 1), "a previous fixture left the HUD Attack Here mode armed");
            MainViewModel.Instance.ButtonUnitAttackHereCommand.Execute(null);
            Runner.Require(AttackHereSteps.ReadModes() == (5, 5), "the actual Unit HUD Attack Here button did not arm native mode 5");
        }

        private static void G14DisarmAttackHere()
        {
            if (AttackHereSteps.ReadModes() == (5, 5)) MainViewModel.Instance.ButtonUnitAttackHereCommand.Execute(null);
        }

        // Vanilla's mode-5 continuation after a failed building distance test, which the G14 hook also takes
        // (FBCB9319, 8E130 -> 8ED3C..8EDF3): an Archer or Crossbowman representative keeps the ground range
        // R15D = 0xB64 (type switch 0x90424 -> 8EDAD) and gets ground Attack Here (8EDFC: 0x6B/0x20/9/0) iff the
        // squared distance from the native mouse tile (cursor +0x6C/+0x70) to its tile (+0x71C/+0x71E) is at most
        // 0xB64; otherwise 8E7F5 publishes the blocked tuple 0xAC/0x41/0x11 with EBX = -1 (8EDC3). 18D460 takes, per
        // type, the first selected unit in ascending id order and ranks Archers before Crossbowmen before every melee
        // type, so without Archers the representative is the lowest-id Crossbowman.
        private const int G14RangedGroundRangeSquared = 0xB64;

        private static unsafe (int File, int Image, int Command, int Detail) G14ExpectedFailedDistanceCursor(int[] selected,
            (int X, int Y) hover, bool ordinaryBuilding, out (int X, int Y) mouse, out string evidence)
        {
            lock (WorldActions.Engine())
            {
                int representative = 0;
                (int X, int Y) tile = default;
                foreach (int id in selected.OrderBy(id => id))
                {
                    Runner.Require(APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null, $"selected unit {id} is gone");
                    Runner.Require(unit->r_UnitChimp != eChimps.CHIMP_TYPE_ARCHER, "the failed-distance model assumes no Archer in the selection");
                    if (representative != 0 || unit->r_UnitChimp != eChimps.CHIMP_TYPE_XBOWMAN) continue;
                    representative = id;
                    tile = (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY);
                }
                Runner.Require(representative != 0, "the failed-distance model needs a Crossbowman representative");
                GameCursorManager* cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
                Runner.Require(cursor != null, "native cursor manager unavailable");
                var tiles = GameTileManagerAPI.Instance;
                int raw = unchecked((int)cursor->r_MouseTileId), routed = unchecked((int)cursor->r_MouseTileId2);
                mouse = (unchecked((int)cursor->r_MouseTileX), unchecked((int)cursor->r_MouseTileY));
                // Precondition: the native pointer really is on the hovered tile (raw +0x78), and the routed fields hold
                // what Vanilla's pointer router 459D0 derives from it. 459D0 zeroes +0x68..+0x77 first; on a building
                // footprint tile (flag 0x400) its type switch (0x45D04/0x45CFC) keeps a routed tile only for Keeps
                // 0x28..0x2C, type 0x3D and towers 0x4A..0x4E (45B17); every other building, the Hovel included, goes to
                // 45B2D and the routed X/Y stays (0,0), exactly as under a real mouse on that footprint.
                Runner.Require(raw == tiles.GetTileId(hover.X, hover.Y),
                    $"the native raw pointer tile {raw} is not the hovered tile {hover}/{tiles.GetTileId(hover.X, hover.Y)}");
                if (ordinaryBuilding)
                    Runner.Require(routed == 0 && mouse == (0, 0),
                        $"Vanilla routes a pointer on an ordinary building footprint to tile 0, got {routed}/{mouse}");
                else
                    Runner.Require(routed == raw && mouse == hover,
                        $"the routed pointer on the fortification is {routed}/{mouse}, not the hovered tile {hover}");
                int dx = mouse.X - tile.X, dy = mouse.Y - tile.Y, squared = dx * dx + dy * dy;
                evidence = $"representative={representative}@{tile} pointer raw={raw} routed={routed} mouse={mouse} " +
                    $"distance2={squared}/{G14RangedGroundRangeSquared}";
                return squared <= G14RangedGroundRangeSquared ? (0x6B, 0x20, 9, 0) : (0xAC, 0x41, 0x11, -1);
            }
        }

        // RegressionClick without the click: the cursor is read after the native hover resolved the building.
        private static IEnumerable<Wait> G14Hover((int X, int Y) target, int building,
            Action<(int File, int Image, int Command, int Detail)> record)
        {
            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(target.X, target.Y));
            lock (WorldActions.Engine()) InputSteps.HoverMapTile(target.X, target.Y);
            try
            {
                int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until($"native hover resolved building {building}", () =>
                {
                    lock (WorldActions.Engine())
                    {
                        int elapsed = Volatile.Read(ref FrameworkPlugin.Ticks) - hoverTick;
                        if (elapsed < 4) return false;
                        if (GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building) return true;
                        Runner.Require(elapsed < 120, $"native hover did not resolve building {building} after 120 simulation ticks");
                        return false;
                    }
                });
                var cursor = ReadCursorFeedback();
                record(cursor);
                AcceptLog.Info($"PATHFINDING_G14_HOVER target={target} building={building} feedback={cursor}");
            }
            finally { lock (WorldActions.Engine()) InputSteps.ClearMapHover(); }
        }

        private static IEnumerable<Wait> G14AwaitRemoved((int X, int Y)[] starts, params (int Id, uint Global)[] actors)
        {
            yield return new Until("G14 actors retired and released their fixture starts", () =>
            {
                lock (WorldActions.Engine())
                    return actors.All(actor => RegressionIdentityRemoved(actor.Id, actor.Global)) &&
                        starts.All(start => UnitIdAtRegressionTile(start) == 0);
            });
        }

        private static LadderBarrierFixture G14Island()
        {
            var fixture = ladderBarrier ?? throw new StepFailure("the own moat island must be prepared before the G14 cases");
            Runner.Require(fixture.Kind == "moat", "the G14 cases need the moat island fixture");
            lock (WorldActions.Engine())
            {
                VerifyLadderBarrierMoat(fixture.Start);
                VerifyLadderBarrier(fixture);
            }
            return fixture;
        }

        private static (int Id, uint Global, int Health) G14Hovel(bool resetHealth)
        {
            lock (WorldActions.Engine())
            {
                int building = BuildingIdAtRegressionTile(ladderAttackBuilding);
                uint global = RegressionBuildingGlobal(ladderAttackBuilding);
                int health = ReadRegressionBuildingHealth(building, global);
                Runner.Require(global != 0 && health > 0, "the exact hostile Hovel inside the ring must be alive");
                if (resetHealth)
                {
                    // Same margin for every attack on this Hovel, so destruction cannot hide damage to its identity.
                    const short fixtureHealth = 1000;
                    var buildings = GameBuildingManagerAPI.Instance;
                    buildings.SetMaxHealth(building, (ushort)fixtureHealth);
                    buildings.SetCurrentHealth(building, fixtureHealth);
                    health = ReadRegressionBuildingHealth(building, global);
                    Runner.Require(health == fixtureHealth, $"could not reset the Hovel {building}/{global} to {fixtureHealth}");
                }
                AcceptLog.Info($"PATHFINDING_G14_HOVEL tile={ladderAttackBuilding} id={building}/{global} health={health}");
                return (building, global, health);
            }
        }

        private static (int X, int Y) G14AwayFromRing(LadderBarrierFixture fixture)
        {
            int dx = fixture.Start.X - fixture.Approach.X, dy = fixture.Start.Y - fixture.Approach.Y;
            return Math.Abs(dx) >= Math.Abs(dy) ? (Math.Sign(dx), 0) : (0, Math.Sign(dy));
        }

        // Nearest clear flat footprint beyond the island moat along the axis (same predicate as FindRegressionBuildingSite).
        private static (int X, int Y) G14NearestSite((int X, int Y) origin, (int X, int Y) axis, eMappers mapper)
        {
            var tiles = GameTileManagerAPI.Instance;
            int footprint = BuildingScales.GetScale(mapper);
            for (int distance = 8; distance <= 16; distance++)
            foreach (int side in Enumerable.Range(0, 17).Select(i => (i + 1) / 2 * (i % 2 == 0 ? 1 : -1)))
            {
                int x = origin.X + axis.X * distance - axis.Y * side, y = origin.Y + axis.Y * distance + axis.X * side;
                if (IsFreeGround(x, y) && Enumerable.Range(y - 1, footprint + 2).All(row =>
                    Enumerable.Range(x - 3, footprint + 4).All(column => IsFreeGround(column, row) &&
                        tiles.GetTileHeight(tiles.GetTileId(column, row)) == tiles.GetTileHeight(tiles.GetTileId(x, y)))))
                    return (x, y);
            }
            throw new StepFailure($"no clear flat footprint for {mapper} beside the island {origin} along {axis}");
        }

        private static int G14Steps((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        // Typed +0xEC (low word) and +0xEE (high word) = native DWORD +0x748 of the unit row.
        private static uint G14Pack((int X, int Y) tile) => unchecked((uint)(ushort)tile.X | ((uint)(ushort)tile.Y << 16));

        private static unsafe bool G14TryReadDeferredMove(int id, uint global, out uint value)
        {
            value = 0;
            if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global) return false;
            value = unit->N0000012E | ((uint)unit->N0000012E_2 << 16);
            return true;
        }

        private static unsafe bool G14TryWriteDeferredMove(int id, uint global, uint value)
        {
            if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global) return false;
            unit->N0000012E = unchecked((ushort)value);
            unit->N0000012E_2 = unchecked((ushort)(value >> 16));
            return true;
        }

        private static unsafe eStructs G14BuildingType(int id, uint global) =>
            APIShared.BuildingAccess.TryGetById(id, out GameBuilding* building, out _) && building != null && building->r_GlobalId == global
                ? building->r_BuildingType : (eStructs)0;
    }
}
