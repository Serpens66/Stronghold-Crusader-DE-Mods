using APIShared;
using APIShared.Pathfinding;
using CrusaderDE;
using HarmonyLib;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Projectiles;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace InGameTestFramework
{
    // Attack matrix of Pathfinding/Anforderungen.md: BEF-07 (no Move witness -> Attack, neither -> blocked) for wall,
    // tower and gate, ANG-03 ranged attacks across the own moat (in and out of range, hostile moat as control), ANG-04
    // target lifecycle (death, demolition, slot reuse, delayed Shift attack) and the open G17 case of a defender on a
    // tower or gatehouse (log only). World: hostile ring near the own Keep, own moat island, no ladder
    // (scenario SP-pathfinding-attack-matrix). Every case places its own actors and buildings and removes them.
    internal static partial class PathfindingHoverSteps
    {
        // Island enclosed by a completed moat of the hostile player (ANG-03 control); default = not prepared.
        private static (int X, int Y) matrixEnemyIsland;

        private static void RegisterAttackMatrixSteps()
        {
            Runner.Register("PathfindingAttackMatrix.GroupDecisions", GroupDecisionSeries);
            Runner.Register("PathfindingAttackMatrix.Reset", MatrixReset);
            Runner.Register("PathfindingAttackMatrix.FortificationPriority", MatrixFortification);
            Runner.Register("PathfindingAttackMatrix.PrepareEnemyMoatIsland", MatrixPrepareEnemyIsland);
            Runner.Register("PathfindingAttackMatrix.RangedOverMoat", MatrixRangedOverMoat);
            Runner.Register("PathfindingAttackMatrix.TargetLifecycle", MatrixTargetLifecycle);
            Runner.Register("PathfindingAttackMatrix.RoofDefenderLog", MatrixRoofDefenderLog);
            Runner.Register("PathfindingAttackMatrix.BlockedGroundControl", MatrixBlockedGroundControl);
        }

        // Statics survive QuitToMenu; the matrix world starts with this reset.
        private static IEnumerable<Wait> MatrixReset(Step step)
        {
            matrixEnemyIsland = default;
            g14RingWalls = null;
            AcceptLog.Info("PATHFINDING_ATTACK_MATRIX_RESET");
            yield break;
        }

        private static bool IsAttackFeedback((int File, int Image, int Command, int Detail) feedback) =>
            feedback.File == 0x6B && feedback.Image == 0x20 && feedback.Command == 9 && feedback.Detail > 0;

        private static int MatrixSteps((int X, int Y) a, (int X, int Y) b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        private static double MatrixDistance((int X, int Y) a, (int X, int Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        // Same footprint predicate as FindRegressionBuildingSite plus distance to both islands, so no fixture building
        // can be reached from an island shore. Candidates are visited in the caller's order; the first fitting one wins.
        // plannedIsland: a hostile island candidate that is not dug yet (reservation check of MatrixFindEnemyIslandSite).
        private static (int X, int Y) MatrixBuildingSite(IEnumerable<(int X, int Y)> candidates, eMappers mapper, int groundRegion,
            (int X, int Y) plannedIsland = default)
        {
            var tiles = GameTileManagerAPI.Instance;
            int footprint = BuildingScales.GetScale(mapper);
            var islands = new List<(int X, int Y)>();
            if (ladderBarrier != null) islands.Add(ladderBarrier.Start);
            if (matrixEnemyIsland != default) islands.Add(matrixEnemyIsland);
            if (plannedIsland != default) islands.Add(plannedIsland);
            foreach (var site in candidates)
            {
                if (islands.Any(island => MatrixSteps(site, island) < 14 + footprint)) continue;
                if (!IsFreeGround(site.X, site.Y) || RegressionRegion((site.X - 3, site.Y)) != groundRegion) continue;
                int height = tiles.GetTileHeight(tiles.GetTileId(site.X, site.Y));
                if (Enumerable.Range(site.Y - 1, footprint + 2).All(row => Enumerable.Range(site.X - 3, footprint + 4).All(column =>
                    IsFreeGround(column, row) && !IsGroupMoatTile(column, row) && tiles.GetTileHeight(tiles.GetTileId(column, row)) == height)))
                    return site;
            }
            return default;
        }

        // The dry-approach fixture sites of BEF-07 (tower/gate) and ANG-04 (Hovel); MatrixFindEnemyIslandSite reserves them.
        private static int MatrixApproachRegion() => RegressionRegion((west - 4, wallCenter.Y + 1));

        private static (int X, int Y) MatrixFortificationSite(eMappers mapper, int approach, (int X, int Y) plannedIsland = default) =>
            MatrixBuildingSite(MatrixRings((west - 16, wallCenter.Y), 0, 14), mapper, approach, plannedIsland);

        private static (int X, int Y) MatrixLifecycleHovelSite(int approach, (int X, int Y) plannedIsland = default) =>
            MatrixBuildingSite(MatrixRings((west - 16, wallCenter.Y - 6), 0, 12), eMappers.MAPPER_HOVEL, approach, plannedIsland);

        // Null when a hostile island at the candidate still leaves every dry-approach fixture a site. The gate has the
        // largest footprint of the BEF-07 buildings: MatrixBuildingSite's footprint rectangle and island distance grow
        // with it, so a gate site is also a tower site, and the G17 roof search (radius 30 around (west-16, Y+4))
        // contains this whole candidate area.
        private static string MatrixReservedFixtureMissing((int X, int Y) island)
        {
            int approach = MatrixApproachRegion();
            if (MatrixFortificationSite(eMappers.MAPPER_GATE_STONE1A, approach, island) == default) return "BEF-07 gate";
            if (MatrixLifecycleHovelSite(approach, island) == default) return "ANG-04 Hovel";
            return null;
        }

        // Rings of increasing Chebyshev distance around a centre, deterministic order.
        private static IEnumerable<(int X, int Y)> MatrixRings((int X, int Y) center, int from, int to)
        {
            for (int d = from; d <= to; d++)
            for (int i = -d; i <= d; i++)
            {
                yield return (center.X + i, center.Y - d);
                yield return (center.X + i, center.Y + d);
                if (i != -d && i != d)
                {
                    yield return (center.X - d, center.Y + i);
                    yield return (center.X + d, center.Y + i);
                }
            }
        }

        private static IEnumerable<Wait> MatrixPlaceBuilding((int X, int Y) site, eMappers mapper, Action<int, uint> record)
        {
            lock (WorldActions.Engine()) WithLadderBarrierBuildRange(() => PlaceRegressionBuilding(site, mapper));
            yield return new Until($"hostile {mapper} exists at {site}", () => RegressionBuildingGlobal(site) != 0);
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the new building is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                record(BuildingIdAtRegressionTile(site), RegressionBuildingGlobal(site));
            }
        }

        private static IEnumerable<Wait> MatrixRemoveBuilding((int X, int Y) site, int building, uint global)
        {
            if (building == 0 || global == 0) yield break;
            lock (WorldActions.Engine())
                if (RegressionBuildingGlobal(site) == global) GameBuildingManagerAPI.Instance.DeleteBuildingSafe(building);
            yield return new Until($"fixture building {building}/{global} removed", () => RegressionBuildingGlobal(site) != global);
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the removal is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine()) Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
        }

        private static IEnumerable<Wait> MatrixAwaitRemoved(params (int Id, uint Global)[] actors)
        {
            yield return new Until("matrix actors retired", () =>
            {
                lock (WorldActions.Engine()) return actors.All(actor => actor.Id == 0 || RegressionIdentityRemoved(actor.Id, actor.Global));
            });
        }

        // ---------------------------------------------------------------------------------------------------------
        // BEF-07: args <wall|tower|gate> <attack-only|blocked-all> [wall row offset, default -3] [attacker type].
        // attack-only: a ground attacker that cannot reach the top (wall: Maceman without ladder, tower/gate: Knight,
        //   which may not stand on structures) -> attack cursor, AttackBuilding/AttackWallTileId, damage, no Move.
        // blocked-all: a Knight on the own moat island can neither reach the top nor approach the fortification
        //   -> blocked cursor, no accepted order, unchanged live order and undamaged target.
        // The scenario repeats every case in both control schemes (Relay.Controls).
        private static IEnumerable<Wait> MatrixFortification(Step step)
        {
            string kind = step.Arg(0), variant = step.Arg(1);
            Runner.Require(kind == "wall" || kind == "tower" || kind == "gate", $"unknown fortification {kind}");
            Runner.Require(variant == "attack-only" || variant == "blocked-all", $"unknown BEF-07 variant {variant}");
            bool blockedAll = variant == "blocked-all";
            string label = $"{step.Id}:{kind}:{variant}:{(ConfigSettings.Settings_SH1RTSControls ? "classic" : "modern")}";
            int building = 0;
            uint buildingGlobal = 0;
            (int X, int Y) target, ground, site = default;
            if (kind == "wall")
            {
                foreach (Wait wait in G14RestoreRingWall()) yield return wait;
                int offset = int.Parse(step.Arg(2, "-3"), CultureInfo.InvariantCulture);
                target = (west, wallCenter.Y + offset);
                ground = (west - 3, target.Y + 1);
                lock (WorldActions.Engine())
                    Runner.Require(IsStressWall(GameTileManagerAPI.Instance, target.X, target.Y) && regressionLadderId == 0 &&
                        IsFreeGround(ground.X, ground.Y) && RegressionRegion(ground) != RegressionRegion(target),
                        $"BEF-07 wall fixture needs a closed hostile wall at {target} without ladder and free ground at {ground}");
            }
            else
            {
                eMappers mapper = kind == "tower" ? eMappers.MAPPER_TOWER2 : eMappers.MAPPER_GATE_STONE1A;
                lock (WorldActions.Engine())
                {
                    site = MatrixFortificationSite(mapper, MatrixApproachRegion());
                    Runner.Require(site != default, $"no clear flat site for the hostile {kind} on the dry approach away from the islands");
                }
                foreach (Wait wait in MatrixPlaceBuilding(site, mapper, (id, global) => { building = id; buildingGlobal = global; })) yield return wait;
                (_, target, ground) = RegressionRoofSites(building, site);
            }
            bool finished = false;
            var problems = new List<string>();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            int actor = 0;
            uint actorGlobal = 0;
            try
            {
                if (!blockedAll)
                {
                    eChimps type = kind == "wall" ? eChimps.CHIMP_TYPE_MACEMAN : eChimps.CHIMP_TYPE_KNIGHT;
                    if (step.Args.Length > 3)
                        Runner.Require(Enum.TryParse("CHIMP_TYPE_" + step.Arg(3), false, out type), $"unknown attacker type {step.Arg(3)}");
                    actor = SpawnRegressionActor(owner, ground, type);
                    actorGlobal = ReadRegressionActorIdentity(actor);
                    foreach (Wait wait in SelectRegressionActors(new[] { actor })) yield return wait;
                    int tribe = RegressionTribe(actor);
                    int moved = 0;
                    var roof = target;
                    using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                    {
                        if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1 && (args.TileX, args.TileY) == roof)
                            Interlocked.Exchange(ref moved, 1);
                    }))
                        // Asserts the object attack cursor, the accepted native attack and the physical damage.
                        foreach (Wait wait in RegressionAttackFortification(kind, target, building, actor)) yield return wait;
                    // RegressionAttack already required the object attack cursor (PATHFINDING_REGRESSION_CURSOR line).
                    if (moved != 0) problems.Add($"the attack-only click also moved the {type} onto the top {target}");
                }
                else
                {
                    var fixture = ladderBarrier ?? throw new StepFailure("BEF-07 blocked-all needs the own moat island");
                    lock (WorldActions.Engine())
                    {
                        VerifyLadderBarrierMoat(fixture.Start);
                        Runner.Require(IsFreeGround(fixture.Start.X, fixture.Start.Y), "the island start is occupied");
                    }
                    actor = SpawnRegressionActor(owner, fixture.Start, eChimps.CHIMP_TYPE_KNIGHT);
                    actorGlobal = ReadRegressionActorIdentity(actor);
                    foreach (Wait wait in SelectRegressionActors(new[] { actor })) yield return wait;
                    var rally = FindMoatIslandRally(fixture.Start, fixture.Companion);
                    lock (WorldActions.Engine()) MoveRegressionActor(actor, rally);
                    yield return new Until("the island Knight holds its own live Move", () => ReadRegressionOrder(actor, actorGlobal).Target == rally);
                    var before = ReadRegressionOrder(actor, actorGlobal);
                    int tribe = RegressionTribe(actor);
                    var tiles = GameTileManagerAPI.Instance;
                    int wallTile = tiles.GetTileId(target.X, target.Y);
                    byte damage = tiles.GetDamageLayer()[wallTile];
                    int health = building != 0 ? ReadRegressionBuildingHealth(building, buildingGlobal) : 0;
                    var accepted = new List<string>();
                    using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                    {
                        if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1)
                            lock (accepted) accepted.Add($"MoveHere ({args.TileX},{args.TileY})");
                    }))
                    using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                    {
                        if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1)
                            lock (accepted) accepted.Add($"{args.AICommand} {args.TargetValue1}/{args.TargetValue2}");
                    }))
                    {
                        foreach (Wait wait in MatrixReleaseSelectionInput(label)) yield return wait;
                        foreach (Wait wait in RegressionClick(target, () => RegressionFortificationHover(kind, target, building), actual =>
                        {
                            cursor = actual;
                            AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_INPUT_STATE phase=cursor-sample case={label} cursor={actual} {DescribeMatrixInputState()}");
                        }))
                            yield return wait;
                        int clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("the refused click passed the native command window", () =>
                            Volatile.Read(ref FrameworkPlugin.Ticks) >= clicked + 20);
                    }
                    var after = ReadRegressionOrder(actor, actorGlobal);
                    if (!IsBlockedFeedback(cursor)) problems.Add($"cursor {cursor} is not blocked although neither Move nor Attack is possible");
                    lock (accepted) if (accepted.Count > 0) problems.Add($"the refused click was accepted: [{string.Join("; ", accepted)}]");
                    if (after.Target != before.Target || after.AIOrder != before.AIOrder || after.ContextTarget != before.ContextTarget)
                        problems.Add($"the refused click changed the Knight's order {before} -> {after}");
                    if (building != 0 ? ReadRegressionBuildingHealth(building, buildingGlobal) != health : tiles.GetDamageLayer()[wallTile] != damage)
                        problems.Add("the refused click damaged the fortification");
                }
                finished = true;
                Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
            }
            finally
            {
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_FORT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"target={target} building={building}/{buildingGlobal} ground={ground} cursor={cursor} " +
                    $"actor={(actor == 0 ? "none" : DescribeRegressionActor(actor))} problems=[{string.Join("; ", problems)}]");
                if (actor != 0) RemoveRegressionActor(actor, actorGlobal);
            }
            foreach (Wait wait in MatrixAwaitRemoved((actor, actorGlobal))) yield return wait;
            foreach (Wait wait in MatrixRemoveBuilding(site, building, buildingGlobal)) yield return wait;
        }

        // ---------------------------------------------------------------------------------------------------------
        // ANG-03 control: a second island enclosed by a completed moat of the hostile player.
        private static IEnumerable<Wait> MatrixPrepareEnemyIsland(Step step)
        {
            var fixture = ladderBarrier ?? throw new StepFailure("the own moat island must exist before the hostile moat island");
            (int X, int Y) site = default;
            lock (WorldActions.Engine())
            {
                WithLadderBarrierBuildRange(() => site = MatrixFindEnemyIslandSite(fixture));
                Runner.Require(MatrixSteps(site, fixture.Start) >= 20, $"the hostile moat site {site} is too close to the own island {fixture.Start}");
            }
            // Runs 027 and 028 both lost exactly the brush (305,388) of site (301,384): its tiles stayed plain land
            // (no planned moat, no task), 4 tiles from the hostile local wall ring (y=393). Moat placement outside
            // the editor rejects a brush near foreign walls/buildings (0xEE320, radius 7+width/2, baseline
            // vanilla/pathing.md); MatrixFindEnemyIslandSite keeps every brush clear of them. ChainPlaceMoat holds the
            // build range until the chore dug the brushes and logs every missing tile.
            foreach (Wait wait in ChainPlaceMoat("hostile-island", LadderBarrierMoatBrushes(site).ToList())) yield return wait;
            int tick = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the hostile moat ring is published", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= tick + 20);
            lock (WorldActions.Engine())
            {
                // Run 023: the brush placed nothing for the hostile player beside the own Keep (all 54 tiles without
                // a record). The ring is dug for the local player and its completed records are handed to the
                // hostile player; Pathfinding reads the owner from this record byte (as ClaimTestMapMoat).
                string own = MatrixMissingMoat(site, owner);
                Runner.Require(own == null, $"precondition: the moat ring for the hostile island at {site} is incomplete: {own}");
                int handed = MatrixHandMoatTo(site, enemy);
                Runner.Require(PathComponentRefresh.TryRefresh(true, out _, out string why), why);
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_ENEMY_MOAT_OWNER site={site} handed={handed} newOwner={enemy}");
                string missing = MatrixMissingMoat(site, enemy);
                Runner.Require(missing == null, $"precondition: the hostile moat ring is incomplete: {missing}");
                int island = RegressionRegion(site), outside = RegressionRegion((site.X + 7, site.Y));
                Runner.Require(island > 0 && outside > 0 && island != outside && IsFreeGround(site.X, site.Y) && IsFreeGround(site.X + 1, site.Y) &&
                    RegressionRegion((site.X + 1, site.Y)) == island,
                    $"the hostile moat did not isolate its island: island={island} outside={outside}");
                matrixEnemyIsland = site;
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_ENEMY_ISLAND site={site} island={island} outside={outside} moatOwner={enemy} ownIsland={fixture.Start}");
            }
        }

        // Native foreign wall/building search of a moat brush: radius 7 + width/2 (= 8 for the 3x3 brush), metric not
        // audited. Every metric used there is >= Chebyshev, so an empty Chebyshev square of 7 + full width (= 10)
        // around the brush centre also covers a per-tile origin.
        private const int MatrixMoatForeignStructureClearance = 10;

        // FindLadderBarrierSite's candidate order and conditions (same approach, flat clear 13x13 IsLand square, own
        // build range, hostile Lord and Keep clearance), plus: 20+ tiles from the own island and no foreign wall or
        // building within MatrixMoatForeignStructureClearance of any brush centre, and the dry-approach fixture sites
        // stay available (MatrixReservedFixtureMissing). Candidates refused only for these reasons are logged, so a later
        // layout change shows which structure or reservation moved the site.
        private static (int X, int Y) MatrixFindEnemyIslandSite(LadderBarrierFixture fixture)
        {
            const int radius = 6;
            var tiles = GameTileManagerAPI.Instance;
            var approach = fixture.Approach;
            int elevation = tiles.GetTileHeight(tiles.GetTileId(approach.X, approach.Y));
            int component = RegressionRegion(approach);
            var players = GamePlayerManagerAPI.Instance;
            var lord = PathfindingShiftOrders.Tile(players.GetLordUnitId(enemy));
            var hostileKeep = players.GetPlayerKeepPosition(enemy);
            var keep = players.GetPlayerKeepPosition(owner);
            var buildings = GameBuildingManagerAPI.Instance;
            int range = buildings.KeepProximityOverride.GetValue();
            if (range <= 0) range = buildings.GetKeepProximityRange(tiles.GetCurrentMapSize());
            var refused = new List<string>();
            var reserved = new List<string>();
            for (int distance = radius + 10; distance <= 52; distance++)
            foreach (var direction in new[] { (X: -1, Y: 0), (X: 0, Y: -1), (X: 0, Y: 1), (X: 1, Y: 0) })
            foreach (int side in new[] { 0, -6, 6, -12, 12 })
            {
                var site = (X: approach.X + distance * direction.X - side * direction.Y,
                    Y: approach.Y + distance * direction.Y + side * direction.X);
                if (Math.Max(Math.Abs(site.X - keep.X), Math.Abs(site.Y - keep.Y)) + radius > range ||
                    MatrixSteps(site, fixture.Start) < 20 ||
                    Math.Max(Math.Abs(site.X - lord.X), Math.Abs(site.Y - lord.Y)) <= radius + 17 ||
                    Math.Max(Math.Abs(site.X - hostileKeep.X), Math.Abs(site.Y - hostileKeep.Y)) <= radius + 17 ||
                    !IsFreeGround(site.X, site.Y) || RegressionRegion(site) != component) continue;
                if (!Enumerable.Range(site.Y - radius, 2 * radius + 1).All(y =>
                    Enumerable.Range(site.X - radius, 2 * radius + 1).All(x =>
                        IsFreeGround(x, y) && tiles.GetTileHeight(tiles.GetTileId(x, y)) == elevation &&
                        tiles.GetTilePropertyFlag(tiles.GetTileId(x, y)) == TilePropertyFlag.IsLand))) continue;
                string foreign = LadderBarrierMoatBrushes(site)
                    .Select(cell => (Cell: cell, Hit: MatrixForeignStructureNear(cell, MatrixMoatForeignStructureClearance)))
                    .Where(hit => hit.Hit != null).Select(hit => $"brush {hit.Cell} near {hit.Hit}").FirstOrDefault();
                if (foreign != null)
                {
                    refused.Add($"{site}: {foreign}");
                    continue;
                }
                // Run 034: the first free site (289, 384) lay 15 tiles from the BEF-07/ANG-04 search centres; with the
                // own island (285, 412) the island distance of MatrixBuildingSite then left no gate and no Hovel site
                // (028 had no hostile island and placed both). The island only takes a site that leaves them one.
                string starved = MatrixReservedFixtureMissing(site);
                if (starved != null)
                {
                    reserved.Add($"{site}: no {starved} site");
                    continue;
                }
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_ENEMY_ISLAND_SITE site={site} approach={approach} ownKeep=({keep.X}, {keep.Y}) " +
                    $"lord={lord} hostileKeep=({hostileKeep.X}, {hostileKeep.Y}) clearance={MatrixMoatForeignStructureClearance} " +
                    $"brushes=[{string.Join(" ", LadderBarrierMoatBrushes(site).Select(cell => $"{cell}/keep={MatrixSteps(cell, ((int)keep.X, (int)keep.Y))}"))}] " +
                    $"refusedForForeignStructures={refused.Count} [{string.Join("; ", refused.Take(6))}] " +
                    $"refusedForReservedFixtures={reserved.Count} [{string.Join("; ", reserved.Take(6))}]");
                return site;
            }
            throw new StepFailure($"precondition: no clear level hostile-moat site near {approach} with every brush {MatrixMoatForeignStructureClearance}+ " +
                $"tiles from foreign walls and buildings; refused for structures: {refused.Count} [{string.Join("; ", refused.Take(6))}]; " +
                $"refused for reserved fixtures: {reserved.Count} [{string.Join("; ", reserved.Take(6))}]");
        }

        // First wall or building tile not owned by the local player within the Chebyshev square, or null.
        private static unsafe string MatrixForeignStructureNear((int X, int Y) center, int clearance)
        {
            var tiles = GameTileManagerAPI.Instance;
            for (int y = center.Y - clearance; y <= center.Y + clearance; y++)
            for (int x = center.X - clearance; x <= center.X + clearance; x++)
            {
                if (!tiles.IsTileInsideMapBounds(x, y)) continue;
                int tile = tiles.GetTileId(x, y);
                TilePropertyFlag flags = tiles.GetTilePropertyFlag(tile);
                if ((flags & (TilePropertyFlag.IsWall | TilePropertyFlag.IsBuilding)) == 0) continue;
                int id = tiles.GetTileBuildingId(tile);
                int structureOwner = id != 0 && BuildingAccess.TryGetById(id, out GameBuilding* building, out _) && building != null
                    ? building->r_PlayerIdOwner
                    : (flags & TilePropertyFlag.IsWall) != 0 ? (tiles.GetWallOwnerLayer()[tile] & 7) + 1 : 0;
                if (structureOwner == owner) continue;
                return $"({x},{y})/{flags}/owner={structureOwner}/building={id}";
            }
            return null;
        }

        private static unsafe int MatrixHandMoatTo((int X, int Y) site, int moatOwner)
        {
            var tiles = GameTileManagerAPI.Instance;
            var done = new HashSet<(int X, int Y)>();
            int handed = 0;
            foreach (var cell in LadderBarrierMoatBrushes(site))
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                int x = cell.X + dx, y = cell.Y + dy;
                if (!done.Add((x, y)) || !tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) || work.IsNull) continue;
                work.Pointer->r_OwnerPlayerId = checked((byte)moatOwner);
                handed++;
            }
            return handed;
        }

        private static unsafe string MatrixMissingMoat((int X, int Y) site, int moatOwner)
        {
            var tiles = GameTileManagerAPI.Instance;
            var missing = new List<string>();
            foreach (var cell in LadderBarrierMoatBrushes(site))
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                int x = cell.X + dx, y = cell.Y + dy;
                bool task = tiles.TryGetMoatWorkTaskAtTile(x, y, out var work) && !work.IsNull;
                if ((tiles.GetTilePropertyFlag(tiles.GetTileId(x, y)) & TilePropertyFlag.IsMoat) == 0 || !task || work.Pointer->r_OwnerPlayerId != moatOwner)
                    missing.Add($"({x},{y})/{(task ? $"owner={work.Pointer->r_OwnerPlayerId}" : "no task")}");
            }
            return missing.Count == 0 ? null : $"{missing.Count} tiles, first: {string.Join(" ", missing.Take(8))}";
        }

        // ---------------------------------------------------------------------------------------------------------
        // ANG-03 ranged: args <ARCHER|XBOWMAN> <hovel|tower> <near|far> <own|enemy> [expect=attack|blocked].
        // Two units of the type start on the island (own moat or hostile moat). near = inside the native attack range
        // (GetUnitAttackRange), far = beyond it. Vanilla's building cursor (0x8C5F0, mode 5 and the ordinary object
        // branch) refuses a ranged representative against an ordinary building whose squared distance exceeds 0xB64
        // (54 tiles) at 0x8E0AD, before the Pathfinding hook at 0x8E0B1 and also on dry land (baseline
        // MOVE_COMMAND_RELEASE.md, mode-5 building cursor, 2026-12-12); far therefore expects the blocked cursor, and
        // the Archer move control shows that the refusal is not the moat's. Invariants of every case (BEF-01,
        // ANG-01, BEF-05): the cursor shows what the click does (attack cursor <=> accepted attack; blocked cursor <=>
        // no order, unchanged state), an accepted attack has an effect (own projectile or damage), a non-digger and
        // every unit at a hostile moat never enter moat water. expect= adds the requirement's verdict for the case.
        // Future feature "ranged units attack distant buildings and walk into range" (not implemented): the far cases
        // then switch to expect=attack; see Pathfinding/Anforderungen.md, "Offene Feature-Idee: Fernkampf-Gebäudeangriff".
        // 0xB64 = 54 * 54, the squared ranged building-cursor distance at 0x8E0AD (FBCB9319).
        private const int NativeRangedBuildingCursorReach = 54;

        private static IEnumerable<Wait> MatrixRangedOverMoat(Step step)
        {
            Runner.Require(Enum.TryParse("CHIMP_TYPE_" + step.Arg(0), false, out eChimps type) &&
                (type == eChimps.CHIMP_TYPE_ARCHER || type == eChimps.CHIMP_TYPE_XBOWMAN), $"ranged type {step.Arg(0)} is not ARCHER or XBOWMAN");
            string targetKind = step.Arg(1), band = step.Arg(2), moatSide = step.Arg(3);
            string expect = step.Args.Skip(4).Where(o => o.StartsWith("expect=", StringComparison.Ordinal)).Select(o => o.Substring(7)).FirstOrDefault() ?? "any";
            Runner.Require((targetKind == "hovel" || targetKind == "tower") && (band == "near" || band == "far") &&
                (moatSide == "own" || moatSide == "enemy") && (expect == "any" || expect == "attack" || expect == "blocked"),
                "args: <ARCHER|XBOWMAN> <hovel|tower> <near|far> <own|enemy> [expect=attack|blocked]");
            string label = $"{step.Id}:{type}:{targetKind}:{band}:{moatSide}";
            (int X, int Y) start, companion, outerShore;
            if (moatSide == "own")
            {
                var fixture = ladderBarrier ?? throw new StepFailure("the own moat island is not prepared");
                lock (WorldActions.Engine()) VerifyLadderBarrierMoat(fixture.Start);
                (start, companion, outerShore) = (fixture.Start, fixture.Companion, fixture.NearShore);
            }
            else
            {
                Runner.Require(matrixEnemyIsland != default, "the hostile moat island is not prepared");
                lock (WorldActions.Engine())
                {
                    string missing = MatrixMissingMoat(matrixEnemyIsland, enemy);
                    Runner.Require(missing == null, $"the hostile moat ring changed: {missing}");
                }
                (start, companion, outerShore) = (matrixEnemyIsland, (matrixEnemyIsland.X + 1, matrixEnemyIsland.Y), (matrixEnemyIsland.X + 7, matrixEnemyIsland.Y));
            }
            eMappers mapper = targetKind == "tower" ? eMappers.MAPPER_TOWER2 : eMappers.MAPPER_HOVEL;
            int range = GameUnitManagerAPI.Instance.GetUnitAttackRange(type);
            Runner.Require(range > 12, $"implausible native attack range {range} for {type}");
            (int X, int Y) site;
            lock (WorldActions.Engine())
            {
                int outer = RegressionRegion(outerShore);
                Runner.Require(outer > 0 && outer != RegressionRegion(start), $"the island {start} is not separated from its outer shore {outerShore}");
                int from = band == "near" ? 9 : range + 6, to = band == "near" ? Math.Max(10, range / 2) : range + 20;
                var island = start;
                // Run 025: the Chebyshev rings put the first far site 84 tiles away (a corner); a far target just beyond
                // the range (Euclidean range+6..range+20, nearest first) keeps the approach short.
                if (band == "far")
                    site = MatrixBuildingSite(MatrixRings(start, from, to)
                        .Where(p => MatrixDistance(p, island) >= range + 6 && MatrixDistance(p, island) <= range + 20)
                        .OrderBy(p => MatrixDistance(p, island)).ThenBy(p => p.Y).ThenBy(p => p.X), mapper, outer);
                else
                {
                    // Just beyond the island's own moat ring (radius 6), on its outer shore; MatrixBuildingSite would keep
                    // 14+ tiles from this island, so the near band has its own search with the same footprint predicate.
                    var tiles = GameTileManagerAPI.Instance;
                    int footprint = BuildingScales.GetScale(mapper);
                    var other = moatSide == "own" ? matrixEnemyIsland : ladderBarrier?.Start ?? default;
                    site = MatrixRings(start, from, to).FirstOrDefault(p => MatrixDistance(p, island) <= range - 6 &&
                        (other == default || MatrixSteps(p, other) >= 14 + footprint) &&
                        RegressionRegion((p.X - 3, p.Y)) == outer && IsFreeGround(p.X, p.Y) &&
                        Enumerable.Range(p.Y - 1, footprint + 2).All(row => Enumerable.Range(p.X - 3, footprint + 4).All(column =>
                            IsFreeGround(column, row) && !IsGroupMoatTile(column, row) &&
                            tiles.GetTileHeight(tiles.GetTileId(column, row)) == tiles.GetTileHeight(tiles.GetTileId(p.X, p.Y)))));
                }
                Runner.Require(site != default, $"precondition: no clear flat {mapper} site in the {band} band ({from}..{to}, range {range}) " +
                    $"of island {start} on its outer shore component {outer}");
                // far must lie outside Vanilla's ranged building-cursor reach for either possible representative
                // (anchor distance minus the footprint covers the building centre).
                int footprintSlack = BuildingScales.GetScale(mapper);
                var representatives = new[] { start, companion };
                Runner.Require(band != "far" || representatives.All(p => MatrixDistance(site, p) - footprintSlack > NativeRangedBuildingCursorReach),
                    $"precondition: the far site {site} is not clearly outside the native ranged building-cursor reach " +
                    $"{NativeRangedBuildingCursorReach} of {start}/{companion}");
            }
            int building = 0;
            uint buildingGlobal = 0;
            foreach (Wait wait in MatrixPlaceBuilding(site, mapper, (id, global) => { building = id; buildingGlobal = global; })) yield return wait;
            int first = SpawnRegressionActor(owner, start, type), second = SpawnRegressionActor(owner, companion, type);
            uint firstGlobal = ReadRegressionActorIdentity(first), secondGlobal = ReadRegressionActorIdentity(second);
            var members = new[] { (Id: first, Global: firstGlobal), (Id: second, Global: secondGlobal) };
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            bool finished = false;
            int accepted = 0, rejected = 0, fired = 0, wet = 0, clicked = 0;
            int health = 0, endHealth = 0;
            var orders = new List<string>();
            Action<int> observe = _ =>
            {
                try
                {
                    foreach (var member in members)
                    {
                        var tile = MatrixUnitTile(member.Id, member.Global);
                        if (tile.HasValue && IsGroupMoatTile(tile.Value.X, tile.Value.Y)) Interlocked.Exchange(ref wet, 1);
                    }
                }
                catch (Exception error) { AcceptLog.Warn("PATHFINDING_ATTACK_MATRIX_OBSERVE_ERROR " + error.Message); }
            };
            var time = GameTimeManagerAPI.Instance;
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { first, second })) yield return wait;
                int tribe = RegressionTribe(first);
                health = ReadRegressionBuildingHealth(building, buildingGlobal);
                var before = members.Select(member => ReadRegressionOrder(member.Id, member.Global)).ToArray();
                time.OnTick += observe;
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.TribeId != tribe || Volatile.Read(ref clicked) == 0) return;
                    lock (orders) orders.Add($"{args.AICommand} {args.TargetValue1}/{args.TargetValue2} result={args.ReturnValue}");
                    if ((args.AICommand == TribeAICommand.AttackBuilding || args.AICommand == TribeAICommand.ForceAttackBuilding) &&
                        args.TargetValue1 == building && args.TargetValue2 == unchecked((int)buildingGlobal))
                    {
                        if (args.ReturnValue == 1) Interlocked.Increment(ref accepted);
                        else Interlocked.Increment(ref rejected);
                    }
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && Volatile.Read(ref clicked) != 0)
                        lock (orders) orders.Add($"MoveHere ({args.TileX},{args.TileY}) result={args.ReturnValue}");
                }))
                using (ProjectileR3EventHooks.OnProjectileSpawn.Observable.Subscribe(args =>
                {
                    if (Volatile.Read(ref clicked) != 0 && args.Phase == EventHookPhase.Post && args.ReturnValue > 0 &&
                        (args.SourceUnitId == first || args.SourceUnitId == second)) Interlocked.Increment(ref fired);
                }))
                {
                    Interlocked.Exchange(ref clicked, 1);
                    foreach (Wait wait in RegressionClick(site, () => GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building,
                        actual => cursor = actual)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the native attack window after the click closed", () =>
                        Volatile.Read(ref accepted) != 0 || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 30);
                    int lastLog = clickTick;
                    yield return new Until("an accepted ranged attack shows its effect", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_RANGED_PROGRESS case={label} tick={now - clickTick} fired={fired} " +
                                $"hp={ReadRegressionBuildingHealth(building, buildingGlobal)} wet={wet} {DescribeRegressionActor(first)} | {DescribeRegressionActor(second)}");
                        }
                        if (Volatile.Read(ref accepted) == 0) return now >= clickTick + 60;
                        return Volatile.Read(ref fired) > 0 || ReadRegressionBuildingHealth(building, buildingGlobal) < health || now >= clickTick + 5000;
                    });
                    endHealth = ReadRegressionBuildingHealth(building, buildingGlobal);
                    bool attackCursor = IsAttackFeedback(cursor), blockedCursor = IsBlockedFeedback(cursor);
                    bool effect = fired > 0 || endHealth < health;
                    if (attackCursor != (accepted > 0)) problems.Add($"cursor {cursor} does not match the click result accepted={accepted}");
                    if (!attackCursor && !blockedCursor) problems.Add($"cursor {cursor} is neither attack nor blocked");
                    if (accepted > 0 && !effect) problems.Add("the accepted ranged attack neither fired nor damaged the target within 5000 ticks");
                    if (blockedCursor)
                        for (int i = 0; i < members.Length; i++)
                        {
                            var after = ReadRegressionOrder(members[i].Id, members[i].Global);
                            if (after.Target != before[i].Target || after.AIOrder != before[i].AIOrder || after.Position != before[i].Position)
                                problems.Add($"the refused click changed member {members[i].Id}: {before[i]} -> {after}");
                        }
                    if (wet != 0 && (type == eChimps.CHIMP_TYPE_XBOWMAN || moatSide == "enemy"))
                        problems.Add($"{type} entered moat water although it may not cross this {moatSide} moat");
                    if (expect == "attack" && !(attackCursor && accepted > 0 && effect)) problems.Add("requirement expects an executed attack");
                    if (band == "far" && accepted == 0 && type == eChimps.CHIMP_TYPE_ARCHER && moatSide == "own")
                    {
                        // Control: is the legal approach real? The same Archers get an ordinary Move to the ground beside
                        // the building (the approach tile of the footprint search). Move accepted across the own moat =
                        // the attack refusal is Vanilla's cursor distance, not the moat (runs 027/028: accepted=2, wet=1).
                        var approachTile = (X: site.X - 3, Y: site.Y);
                        var moveCursor = (File: 0, Image: 0, Command: 0, Detail: 0);
                        int moveAccepted = 0;
                        using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                        {
                            if (args.Phase == EventHookPhase.Post && args.ReturnValue == 1 && (args.UnitId == first || args.UnitId == second))
                                Interlocked.Increment(ref moveAccepted);
                        }))
                        {
                            foreach (Wait wait in RegressionClick(approachTile, () => CursorMatchesTile(approachTile) &&
                                GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0, actual => moveCursor = actual)) yield return wait;
                            int moveTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                            yield return new Until("the control Move settled", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= moveTick + 30);
                        }
                        AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_RANGED_MOVE_CONTROL case={label} approach={approachTile} cursor={moveCursor} " +
                            $"accepted={moveAccepted} wet={wet} members={DescribeRegressionActor(first)} | {DescribeRegressionActor(second)}");
                    }
                    if (expect == "blocked" && !blockedCursor) problems.Add("requirement expects the blocked cursor");
                    finished = true;
                    Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
                }
            }
            finally
            {
                time.OnTick -= observe;
                string seen;
                lock (orders) seen = string.Join("; ", orders);
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_RANGED case={label} finished={finished} pass={finished && problems.Count == 0} expect={expect} " +
                    $"range={range} building={building}/{buildingGlobal}@{site} distance={MatrixDistance(site, start):F1} cursor={cursor} " +
                    $"accepted={accepted} rejected={rejected} fired={fired} hp={health}->{endHealth} wet={wet} orders=[{seen}] " +
                    $"problems=[{string.Join("; ", problems)}] members={DescribeRegressionActor(first)} | {DescribeRegressionActor(second)}");
                RemoveRegressionActor(first, firstGlobal);
                RemoveRegressionActor(second, secondGlobal);
            }
            foreach (Wait wait in MatrixAwaitRemoved((first, firstGlobal), (second, secondGlobal))) yield return wait;
            foreach (Wait wait in MatrixRemoveBuilding(site, building, buildingGlobal)) yield return wait;
        }

        private static unsafe (int X, int Y)? MatrixUnitTile(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && UnitAccess.IsReallyAlive(unit) && unit->r_GlobalId == global
                ? (unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) : ((int X, int Y)?)null;

        // ---------------------------------------------------------------------------------------------------------
        // ANG-04: args <unit-dies|building-demolished|slot-reuse|shift-dead|shift-reuse>. Three Macemen on the dry
        // approach outside the ring; targets on the same dry component.
        //  unit-dies / building-demolished: the target is hovered with the attack cursor, then removed; the click must
        //    not accept an attack on the old identity and no member may keep it as its target.
        //  slot-reuse: a killed target's slot is reused by a new hostile unit; the click must dispatch the new global ID.
        //  shift-dead / shift-reuse: Shift chain Move W1 -> AttackUnit T -> Move W2; T dies (and its slot is reused)
        //    before the attack is due. The due attack must not run on the dead or reused identity and W2 must follow.
        private static IEnumerable<Wait> MatrixTargetLifecycle(Step step)
        {
            string mode = step.Arg(0);
            Runner.Require(new[] { "unit-dies", "building-demolished", "slot-reuse", "shift-dead", "shift-reuse" }.Contains(mode), $"unknown lifecycle case {mode}");
            bool shift = mode.StartsWith("shift-", StringComparison.Ordinal), reuse = mode.EndsWith("reuse", StringComparison.Ordinal);
            string label = $"{step.Id}:{mode}";
            List<(int X, int Y)> pool;
            (int X, int Y) targetTile = default, w1 = default, w2 = default, site = default;
            int approach;
            lock (WorldActions.Engine())
            {
                approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                pool = GroupStartPool("dry");
                Runner.Require(pool.Count >= 9, $"the dry approach offers only {pool.Count} free tiles");
                (int X, int Y) Dry((int X, int Y) center, int radius) => GroupSquare(center, radius)
                    .Where(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == approach && !pool.Take(3).Contains(p))
                    .OrderBy(p => MatrixSteps(p, center)).ThenBy(p => p.Y).ThenBy(p => p.X).FirstOrDefault();
                if (mode != "building-demolished")
                {
                    targetTile = Dry((west - 14, wallCenter.Y - 6), 4);
                    Runner.Require(targetTile != default, "no free dry tile for the hostile lifecycle target");
                }
                else
                {
                    site = MatrixLifecycleHovelSite(approach);
                    Runner.Require(site != default, "no clear flat site for the hostile Hovel on the dry approach");
                }
                if (shift)
                {
                    // Run 027: at Speed 40 the members reached W1 at west-22 (7 s) before Vanilla freed the dead
                    // target's slot for reuse (also about 7 s); the first leg must outlast that.
                    w1 = Dry((west - 40, wallCenter.Y + 8), 4);
                    w2 = Dry((west - 8, wallCenter.Y + 8), 3);
                    Runner.Require(w1 != default && w2 != default && MatrixSteps(w1, w2) >= 6 && MatrixSteps(w1, targetTile) >= 8,
                        $"no distinct dry waypoints for the Shift chain (W1={w1} W2={w2} target={targetTile})");
                }
            }
            var attackers = new List<(int Id, uint Global)>();
            int target = 0, building = 0;
            uint targetGlobal = 0, buildingGlobal = 0;
            int reused = 0;
            uint reusedGlobal = 0;
            var problems = new List<string>();
            var orders = new List<string>();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var cursorAfterRemoval = cursor;
            bool finished = false;
            try
            {
                for (int i = 0; i < 3; i++)
                {
                    int id = SpawnRegressionActor(owner, pool[i], eChimps.CHIMP_TYPE_MACEMAN);
                    attackers.Add((id, ReadRegressionActorIdentity(id)));
                }
                foreach (Wait wait in SelectRegressionActors(attackers.Select(a => a.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(attackers[0].Id);
                if (mode == "building-demolished")
                    foreach (Wait wait in MatrixPlaceBuilding(site, eMappers.MAPPER_HOVEL, (id, global) => { building = id; buildingGlobal = global; })) yield return wait;
                else
                {
                    target = SpawnRegressionActor(enemy, targetTile, eChimps.CHIMP_TYPE_SWORDSMAN);
                    targetGlobal = ReadRegressionActorIdentity(target);
                    foreach (Wait wait in HoldRegressionDefender(target, targetTile)) yield return wait;
                    lock (WorldActions.Engine()) SetGroupDefenderHealth(target, targetGlobal, 100000);
                }
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_LIFECYCLE_SETUP case={label} tribe={tribe} attackers=[{string.Join(" | ", attackers.Select(a => DescribeRegressionActor(a.Id)))}] " +
                    $"target={(target != 0 ? DescribeRegressionActor(target) : $"building {building}/{buildingGlobal}@{site}")} w1={w1} w2={w2}");
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.TribeId != tribe && !attackers.Any(a => RegressionTribe(a.Id) == args.TribeId)) return;
                    lock (orders) orders.Add(AcceptLog.Stamp($"{args.Phase} {args.AICommand} {args.TargetValue1}/{args.TargetValue2} result={args.ReturnValue}"));
                }))
                {
                    if (!shift)
                    {
                        var before = attackers.Select(a => ReadRegressionOrder(a.Id, a.Global)).ToArray();
                        if (mode == "slot-reuse")
                        {
                            foreach (Wait wait in MatrixReuseSlot(target, targetGlobal, targetTile, (id, global) => { reused = id; reusedGlobal = global; })) yield return wait;
                            int health = (int)ReadRegressionUnitHealth(reused);
                            foreach (Wait wait in RegressionClick(targetTile, () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == reused,
                                actual => cursor = actual, reused)) yield return wait;
                            int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                            yield return new Until("the attack on the reused slot hit the new unit", () =>
                                ReadRegressionUnitHealth(reused) < health || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 6000);
                            string[] seen;
                            lock (orders) seen = orders.ToArray();
                            string fresh = $"Post AttackUnit {reused}/{unchecked((int)reusedGlobal)} result=1";
                            string stale = $"AttackUnit {target}/{unchecked((int)targetGlobal)}";
                            if (!IsAttackFeedback(cursor)) problems.Add($"cursor {cursor} offers no attack on the new unit");
                            if (!seen.Any(order => order.Contains(fresh))) problems.Add($"no accepted AttackUnit with the new global ID ({fresh})");
                            if (seen.Any(order => order.Contains(stale))) problems.Add("an order carried the dead occupant's global ID");
                            var context = attackers.Select(a => ReadRegressionOrder(a.Id, a.Global)).Where(o => o.AIOrder == (int)TribeAICommand.AttackUnit).ToList();
                            if (context.Count == 0 || context.Any(o => o.ContextTarget != reusedGlobal))
                                problems.Add($"members do not target the new global {reusedGlobal}: [{string.Join(" ", context.Select(o => o.ContextTarget))}]");
                            if (ReadRegressionUnitHealth(reused) >= health) problems.Add("the new unit in the reused slot took no damage");
                        }
                        else
                        {
                            // Hover with the attack cursor, remove the target, then click the same hover.
                            (int X, int Y) hover = mode == "unit-dies" ? targetTile : site;
                            GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(hover.X, hover.Y));
                            try
                            {
                                lock (WorldActions.Engine())
                                {
                                    if (mode == "unit-dies") InputSteps.HoverMapUnit(hover.X, hover.Y, target);
                                    else InputSteps.HoverMapTile(hover.X, hover.Y);
                                }
                                int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                                yield return new Until("the live target shows the attack cursor", () =>
                                {
                                    lock (WorldActions.Engine())
                                    {
                                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < hoverTick + 120,
                                            $"the live target did not show the attack cursor: {ReadCursorFeedback()}");
                                        bool hovered = mode == "unit-dies" ? GamePlayerManagerAPI.Instance.GetHoveredUnitId() == target
                                            : GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building;
                                        return Volatile.Read(ref FrameworkPlugin.Ticks) >= hoverTick + 4 && hovered && IsAttackFeedback(ReadCursorFeedback());
                                    }
                                });
                                cursor = ReadCursorFeedback();
                                lock (WorldActions.Engine())
                                {
                                    if (mode == "unit-dies") Runner.Require(WorldActions.TryKillUnit(target), "the attack target disappeared before it could be killed");
                                    else GameBuildingManagerAPI.Instance.DeleteBuildingSafe(building);
                                }
                                yield return new Until("the hovered target is gone", () => mode == "unit-dies"
                                    ? !IsRegressionActorAlive(target, targetGlobal) : RegressionBuildingGlobal(site) != buildingGlobal);
                                int gone = Volatile.Read(ref FrameworkPlugin.Ticks);
                                yield return new Until("the removal reached the cursor", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= gone + 3);
                                // Run 025: a hover bound to the dead unit is never picked again (pick=unit-dead) and the click
                                // waited forever. A real mouse stays on the tile: hover the tile itself before the click.
                                lock (WorldActions.Engine()) InputSteps.HoverMapTile(hover.X, hover.Y);
                                int rehover = Volatile.Read(ref FrameworkPlugin.Ticks);
                                yield return new Until("the tile hover reached the cursor", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= rehover + 4);
                                cursorAfterRemoval = ReadCursorFeedback();
                                foreach (Wait wait in InputSteps.ClickTile(hover.X, hover.Y, !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
                            }
                            finally { lock (WorldActions.Engine()) InputSteps.ClearMapHover(); }
                            int clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                            yield return new Until("the click passed the native command window", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= clicked + 30);
                            string[] seen;
                            lock (orders) seen = orders.ToArray();
                            string stale = mode == "unit-dies" ? $"AttackUnit {target}/{unchecked((int)targetGlobal)} result=1"
                                : $"AttackBuilding {building}/{unchecked((int)buildingGlobal)} result=1";
                            if (seen.Any(order => order.Contains("Post " + stale))) problems.Add($"the click accepted an attack on the removed target ({stale})");
                            // The members were idle before the click; an attack order now can only point at the removed target.
                            for (int i = 0; i < attackers.Count; i++)
                            {
                                var after = ReadRegressionOrder(attackers[i].Id, attackers[i].Global);
                                bool staleOrder = mode == "unit-dies"
                                    ? after.AIOrder == (int)TribeAICommand.AttackUnit && after.ContextTarget == targetGlobal
                                    : after.AIOrder == (int)TribeAICommand.AttackBuilding && before[i].AIOrder != after.AIOrder;
                                if (staleOrder) problems.Add($"member {attackers[i].Id} took the removed target: {after}");
                            }
                        }
                    }
                    else
                    {
                        object queue = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processExtendedShiftCommandQueueRuntime");
                        var cohorts = queue == null ? null : AccessTools.Field(queue.GetType(), "cohorts")?.GetValue(queue) as IDictionary;
                        Runner.Require(cohorts != null, "the extended Shift queue is not active (EnableExtendedShiftCommandQueue)");
                        Runner.Require(QueueCount(cohorts) == 0, "the Shift lifecycle case needs an empty queue");
                        lock (WorldActions.Engine())
                        {
                            var director = EditorDirector.instance;
                            Runner.Require(director != null, "the native input context is missing");
                            bool oldShift = director.shiftPressed;
                            var tribes = GameTribeManagerAPI.Instance;
                            director.shiftPressed = true;
                            try
                            {
                                Runner.Require(tribes.IssueMoveHereCommand(tribe, w1.X, w1.Y, tribeMoveType: TribeMoveType.DefaultInSync), "Shift move to W1 rejected");
                                Runner.Require(tribes.IssueTargettedCommand(tribe, TribeAICommand.AttackUnit, target, unchecked((int)targetGlobal)), "Shift attack not inserted");
                                Runner.Require(tribes.IssueMoveHereCommand(tribe, w2.X, w2.Y, tribeMoveType: TribeMoveType.DefaultInSync), "Shift move to W2 rejected");
                            }
                            finally { director.shiftPressed = oldShift; }
                        }
                        string[] early;
                        int inserted;
                        lock (orders) { early = orders.ToArray(); inserted = orders.Count; }
                        Runner.Require(!early.Any(order => order.Contains($"Post AttackUnit {target}/")), "the Shift attack ran immediately instead of waiting for W1");
                        Runner.Require(QueueCount(cohorts) > 0, "the Shift chain did not enter the extended queue");
                        lock (WorldActions.Engine()) Runner.Require(WorldActions.TryKillUnit(target), "the attack target disappeared before it could be killed");
                        yield return new Until("the queued attack target died", () => !IsRegressionActorAlive(target, targetGlobal));
                        int killedAt = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (reuse)
                        {
                            foreach (Wait wait in MatrixReuseSlot(target, targetGlobal, targetTile, (id, global) => { reused = id; reusedGlobal = global; },
                                killed: true)) yield return wait;
                            string[] dueBefore;
                            // Run 025: the insertion's own Pre event matched here; only later events can be the due attack.
                            lock (orders) dueBefore = orders.Skip(inserted).ToArray();
                            // The reuse must precede the due attack, otherwise the case proves nothing (test timing).
                            Runner.Require(!dueBefore.Any(order => order.Contains($"AttackUnit {target}/")) &&
                                attackers.All(a => MatrixSteps(ReadRegressionOrder(a.Id, a.Global).Position, w1) > 1),
                                "precondition: the queued attack became due before the slot was reused (raise W1 distance or lower the speed)");
                        }
                        int reusedHealth = reused != 0 ? (int)ReadRegressionUnitHealth(reused) : 0;
                        int lastLog = killedAt;
                        yield return new Until("every member reached W2 after the skipped attack and the queue emptied", () =>
                        {
                            int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                            if (now - lastLog >= 500)
                            {
                                lastLog = now;
                                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_LIFECYCLE_PROGRESS case={label} tick={now - killedAt} queue={QueueCount(cohorts)} " +
                                    $"members=[{string.Join(" | ", attackers.Select(a => DescribeRegressionActor(a.Id)))}]");
                            }
                            Runner.Require(now < killedAt + 8000, $"the Shift chain did not reach W2 within 8000 ticks (queue={QueueCount(cohorts)})");
                            return QueueCount(cohorts) == 0 && attackers.All(a => NearQueueWaypoint(ReadRegressionOrder(a.Id, a.Global).Position, w2));
                        });
                        string[] seen;
                        lock (orders) seen = orders.ToArray();
                        if (seen.Any(order => order.Contains($"Post AttackUnit {target}/") && order.EndsWith("result=1", StringComparison.Ordinal)))
                            problems.Add("the due Shift attack was accepted for the dead or reused slot");
                        // Run 028: damage alone also came from the members' own engagement while they passed the hostile
                        // on the way back from W1 (no attack order on the new identity was issued); a stale entry shows
                        // as an attack order on the reused slot's new identity. Damage stays logged as an observation.
                        if (reused != 0 && seen.Any(order => order.Contains($"AttackUnit {reused}/{unchecked((int)reusedGlobal)}")))
                            problems.Add("the reused slot's new unit was attacked by the stale Shift entry");
                        if (reused != 0)
                            AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_REUSED_HEALTH unit={reused}/{reusedGlobal} hp={reusedHealth}->{ReadRegressionUnitHealth(reused)}");
                        var stale = attackers.Select(a => ReadRegressionOrder(a.Id, a.Global))
                            .Where(o => o.AIOrder == (int)TribeAICommand.AttackUnit && (o.ContextTarget == targetGlobal || reused != 0 && o.ContextTarget == reusedGlobal)).ToList();
                        if (stale.Count > 0) problems.Add($"members still target the stale identity: [{string.Join(" ", stale)}]");
                    }
                    finished = true;
                    Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
                }
            }
            finally
            {
                string seenText;
                lock (orders) seenText = string.Join("; ", orders);
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_LIFECYCLE case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"cursor={cursor} cursorAfterRemoval={cursorAfterRemoval} target={target}/{targetGlobal} reused={reused}/{reusedGlobal} " +
                    $"building={building}/{buildingGlobal} orders=[{seenText}] problems=[{string.Join("; ", problems)}] " +
                    $"members=[{string.Join(" | ", attackers.Select(a => DescribeRegressionActor(a.Id)))}]");
                ReleaseRegressionActors(attackers.ToArray());
                if (target != 0) RemoveRegressionActor(target, targetGlobal);
                if (reused != 0) RemoveRegressionActor(reused, reusedGlobal);
            }
            foreach (Wait wait in MatrixAwaitRemoved(attackers.Concat(new[] { (target, targetGlobal), (reused, reusedGlobal) }).ToArray())) yield return wait;
            if (building != 0) foreach (Wait wait in MatrixRemoveBuilding(site, building, buildingGlobal)) yield return wait;
        }

        private static int QueueCount(IDictionary cohorts)
        {
            lock (WorldActions.Engine()) return cohorts.Count;
        }

        // Kills (unless already killed) a hostile unit, waits until Vanilla freed its slot and spawns a new hostile unit,
        // which takes the first free slot from 1 (0x17FEF0, GROUP_MOVE_EXCLUSION_MARK.md). The freed slot must be that
        // first free slot; otherwise the case cannot show a reuse and fails as a test precondition.
        private static IEnumerable<Wait> MatrixReuseSlot(int id, uint global, (int X, int Y) tile, Action<int, uint> record, bool killed = false)
        {
            if (!killed)
            {
                lock (WorldActions.Engine()) Runner.Require(WorldActions.TryKillUnit(id), "the unit disappeared before it could be killed");
                yield return new Until("the original target died", () => !IsRegressionActorAlive(id, global));
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("Vanilla freed the dead target's slot and tile", () =>
            {
                Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 4000, "the dead target's slot was not freed within 4000 ticks");
                lock (WorldActions.Engine()) return !RegressionActorSlotHeld(id, global) && MatrixSlotFree(id) && UnitIdAtRegressionTile(tile) == 0;
            });
            // Run 038: another fixture freed a lower slot meanwhile, so the spawn took that one. Lower free slots are
            // occupied by short-lived fillers (beside the tile) until the spawn takes the freed slot; then removed.
            var fillers = new List<(int Id, uint Global)>();
            int next = SpawnRegressionActor(enemy, tile, eChimps.CHIMP_TYPE_SWORDSMAN);
            uint nextGlobal = ReadRegressionActorIdentity(next);
            while (next < id && fillers.Count < 32)
            {
                fillers.Add((next, nextGlobal));
                lock (WorldActions.Engine()) MoveRegressionActor(next, (tile.X, tile.Y + 2));
                next = SpawnRegressionActor(enemy, tile, eChimps.CHIMP_TYPE_SWORDSMAN);
                nextGlobal = ReadRegressionActorIdentity(next);
            }
            foreach (var filler in fillers) RemoveRegressionActor(filler.Id, filler.Global);
            AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_SLOT_FILLERS count={fillers.Count} slots=[{string.Join(",", fillers.Select(f => f.Id))}]");
            record(next, nextGlobal);
            Runner.Require(next == id && nextGlobal != global,
                $"precondition: the new unit took slot {next}/{nextGlobal} instead of the freed slot {id} (fillers={fillers.Count})");
            foreach (Wait wait in HoldRegressionDefender(next, tile)) yield return wait;
            lock (WorldActions.Engine()) SetGroupDefenderHealth(next, nextGlobal, 100000);
            AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_SLOT_REUSE slot={id} old={global} new={nextGlobal} tile={tile} unit={DescribeRegressionActor(next)}");
        }

        private static unsafe bool MatrixSlotFree(int id) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_AliveState == AliveState.None;

        // ---------------------------------------------------------------------------------------------------------
        // G17 rest (Anforderungen G17 "Offen"): a hostile defender on a tower or gatehouse tile, three Macemen on the dry
        // approach click it. Only the behaviour is logged (cursor, order, member orders, damage); no verdict.
        private static IEnumerable<Wait> MatrixRoofDefenderLog(Step step)
        {
            string kind = step.Arg(0);
            Runner.Require(kind == "tower" || kind == "gate", $"unknown roof kind {kind}");
            eMappers mapper = kind == "tower" ? eMappers.MAPPER_TOWER2 : eMappers.MAPPER_GATE_STONE1A;
            (int X, int Y) site;
            lock (WorldActions.Engine())
            {
                int approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                // Run 025: the gate found no free site within 14 tiles after the earlier fortification fixtures.
                site = MatrixBuildingSite(MatrixRings((west - 16, wallCenter.Y + 4), 0, 30), mapper, approach);
                Runner.Require(site != default, $"no clear flat site for the hostile {kind}");
            }
            int building = 0;
            uint buildingGlobal = 0;
            foreach (Wait wait in MatrixPlaceBuilding(site, mapper, (id, global) => { building = id; buildingGlobal = global; })) yield return wait;
            var (_, roof, _) = RegressionRoofSites(building, site);
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine()) pool = GroupStartPool("dry");
            int defender = SpawnRegressionActor(enemy, roof, eChimps.CHIMP_TYPE_SWORDSMAN, building);
            uint defenderGlobal = ReadRegressionActorIdentity(defender);
            var attackers = new List<(int Id, uint Global)>();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            long result = 0;
            int delivered = 0;
            uint health = 0, endHealth = 0;
            string memberOrders = "none";
            try
            {
                foreach (Wait wait in HoldRegressionDefender(defender, roof)) yield return wait;
                lock (WorldActions.Engine()) SetGroupDefenderHealth(defender, defenderGlobal, 100000);
                health = ReadRegressionUnitHealth(defender);
                for (int i = 0; i < 3; i++)
                {
                    int id = SpawnRegressionActor(owner, pool[i], eChimps.CHIMP_TYPE_MACEMAN);
                    attackers.Add((id, ReadRegressionActorIdentity(id)));
                }
                foreach (Wait wait in SelectRegressionActors(attackers.Select(a => a.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(attackers[0].Id);
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.TribeId != tribe || args.AICommand != TribeAICommand.AttackUnit ||
                        args.TargetValue1 != defender) return;
                    result = args.ReturnValue;
                    Interlocked.Exchange(ref delivered, 1);
                }))
                {
                    // Run 025: the native hover did not resolve the defender on the tower (rawUnit=0, building hovered).
                    // Log only: hover the defender, record whether it is picked, then click the tile either way.
                    GamePlayerManagerAPI.Instance.SetScreenCenterToTilePosition(new System.Numerics.Vector2(roof.X, roof.Y));
                    int hoverTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    bool picked = false;
                    try
                    {
                        lock (WorldActions.Engine()) InputSteps.HoverMapUnit(roof.X, roof.Y, defender);
                        yield return new Until("the roof defender hover settled or 120 ticks passed", () =>
                        {
                            lock (WorldActions.Engine())
                            {
                                picked = GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender;
                                int elapsed = Volatile.Read(ref FrameworkPlugin.Ticks) - hoverTick;
                                return elapsed >= 8 && picked || elapsed >= 120;
                            }
                        });
                        if (!picked) lock (WorldActions.Engine()) InputSteps.HoverMapTile(roof.X, roof.Y);
                        int settle = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until("the roof cursor settled", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= settle + 4);
                        cursor = ReadCursorFeedback();
                        AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_G17_HOVER roof={roof} defenderPicked={picked} hoveredUnit={GamePlayerManagerAPI.Instance.GetHoveredUnitId()} " +
                            $"hoveredBuilding={GamePlayerManagerAPI.Instance.GetHoveredBuildingId()} cursor={cursor}");
                        foreach (Wait wait in InputSteps.ClickTile(roof.X, roof.Y, !ConfigSettings.Settings_SH1RTSControls)) yield return wait;
                    }
                    finally { lock (WorldActions.Engine()) InputSteps.ClearMapHover(); }
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the roof attack window closed", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 30);
                    memberOrders = string.Join(" ", attackers.Select(a => ReadRegressionOrder(a.Id, a.Global)));
                    yield return new Until("the roof defender took damage or the observation ended", () =>
                        Volatile.Read(ref delivered) == 0 || ReadRegressionUnitHealth(defender) < health ||
                        Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 3000);
                    endHealth = ReadRegressionUnitHealth(defender);
                }
            }
            finally
            {
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_G17_ROOF kind={kind} building={building}/{buildingGlobal}@{site} roof={roof} " +
                    $"defender={defender}/{defenderGlobal} cursor={cursor} attackCursor={IsAttackFeedback(cursor)} blockedCursor={IsBlockedFeedback(cursor)} " +
                    $"delivered={delivered} result={result} hp={health}->{endHealth} memberOrdersAfterClick=[{memberOrders}] " +
                    $"members=[{string.Join(" | ", attackers.Select(a => DescribeRegressionActor(a.Id)))}]");
                ReleaseRegressionActors(attackers.ToArray());
                RemoveRegressionActor(defender, defenderGlobal);
            }
            foreach (Wait wait in MatrixAwaitRemoved(attackers.Concat(new[] { (defender, defenderGlobal) }).ToArray())) yield return wait;
            foreach (Wait wait in MatrixRemoveBuilding(site, building, buildingGlobal)) yield return wait;
        }
        // Control for BEF-07 blocked-all (run 025: classic scheme showed (107,0,1,0) on fortifications although the click
        // did nothing). A Knight on the own moat island clicks dry ground it cannot reach, no structure involved. The
        // case logs the cursor per control scheme and requires that the click changes nothing; whether the cursor is the
        // blocked one is only logged here, so this control separates a scheme-wide cursor from a fortification path.
        private static IEnumerable<Wait> MatrixBlockedGroundControl(Step step)
        {
            var fixture = ladderBarrier ?? throw new StepFailure("the ground control needs the own moat island");
            var target = fixture.NearShore;
            lock (WorldActions.Engine())
            {
                VerifyLadderBarrierMoat(fixture.Start);
                Runner.Require(IsFreeGround(target.X, target.Y) && RegressionRegion(target) != RegressionRegion(fixture.Start),
                    $"the control target {target} must be free dry ground off the island");
            }
            int knight = SpawnRegressionActor(owner, fixture.Start, eChimps.CHIMP_TYPE_KNIGHT);
            uint global = ReadRegressionActorIdentity(knight);
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var accepted = new List<string>();
            string scheme = ConfigSettings.Settings_SH1RTSControls ? "classic" : "modern";
            try
            {
                foreach (Wait wait in SelectRegressionActors(new[] { knight })) yield return wait;
                var before = ReadRegressionOrder(knight, global);
                int tribe = RegressionTribe(knight);
                using (TribeR3EventHooks.OnTribeIssueOrderMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1)
                        lock (accepted) accepted.Add($"MoveHere ({args.TileX},{args.TileY})");
                }))
                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.UnitId == knight && args.ReturnValue == 1)
                        lock (accepted) accepted.Add($"UnitMoveHere ({args.TileX},{args.TileY})");
                }))
                {
                    foreach (Wait wait in MatrixReleaseSelectionInput("ground-control:" + scheme)) yield return wait;
                    foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                        GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0, actual =>
                        {
                            cursor = actual;
                            AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_INPUT_STATE phase=cursor-sample case=ground-control:{scheme} cursor={actual} {DescribeMatrixInputState()}");
                        })) yield return wait;
                    int clicked = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the control click passed the native command window", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= clicked + 20);
                }
                var after = ReadRegressionOrder(knight, global);
                string seen;
                lock (accepted) seen = string.Join("; ", accepted);
                AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_GROUND_CONTROL scheme={scheme} target={target} cursor={cursor} blockedCursor={IsBlockedFeedback(cursor)} " +
                    $"accepted=[{seen}] before={before} after={after}");
                Runner.Require(after.Target == before.Target && after.AIOrder == before.AIOrder && after.Position == before.Position,
                    $"the unreachable ground click changed the Knight {before} -> {after} ({seen})");
            }
            finally { ReleaseRegressionActors((knight, global)); }
            foreach (Wait wait in MatrixAwaitRemoved((knight, global))) yield return wait;
        }
        // Native input words named by the coordinator's audit (FBCB9319 RVAs, read only): 0x34A9D00 is the selection-box
        // flag that makes 0x8EFCD skip the ground decision (then 0x8D377 leaves the mode-1 default cursor 107/0/1/0);
        // the others are logged beside it for the audit.
        private static readonly int[] MatrixInputStateRvas = { 0x34A9D00, 0x34A9D04, 0x60AD56C, 0x67E8410 };
        private const int MatrixSelectionBoxFlagRva = 0x34A9D00;
        private static FieldInfo matrixBoxOnField, matrixSelectionOnField, matrixSelectorInstanceField;
        private static PropertyInfo matrixSelectorInstanceProperty;

        private static object MatrixTroopSelector()
        {
            Type type = AccessTools.TypeByName("TroopSelector");
            if (type == null) return null;
            matrixSelectorInstanceField ??= AccessTools.Field(type, "instance");
            matrixSelectorInstanceProperty ??= matrixSelectorInstanceField == null ? AccessTools.Property(type, "instance") : null;
            matrixSelectionOnField ??= AccessTools.Field(type, "selection_on");
            return matrixSelectorInstanceField?.GetValue(null) ?? matrixSelectorInstanceProperty?.GetValue(null, null);
        }

        private static string DescribeMatrixInputState()
        {
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            string natives = image == IntPtr.Zero ? "natives=unavailable"
                : string.Join(" ", MatrixInputStateRvas.Select(rva => $"0x{rva:X}={Marshal.ReadInt32(image, rva)}"));
            object selector = MatrixTroopSelector();
            object selectionOn = selector == null || matrixSelectionOnField == null ? "n/a" : matrixSelectionOnField.GetValue(selector);
            var director = EditorDirector.instance;
            matrixBoxOnField ??= AccessTools.Field(typeof(EditorDirector), "troopSelectionBoxOn");
            object boxOn = director == null || matrixBoxOnField == null ? "n/a" : matrixBoxOnField.GetValue(director);
            object action = MainControls.instance == null ? "n/a" : (object)MainControls.instance.CurrentAction;
            return $"{natives} selection_on={selectionOn} troopSelectionBoxOn={boxOn} CurrentAction={action} " +
                $"classic={ConfigSettings.Settings_SH1RTSControls}";
        }

        private static int MatrixSelectionBoxFlag()
        {
            IntPtr image = GetModuleHandle("CrusaderDE.dll");
            return image == IntPtr.Zero ? -1 : Marshal.ReadInt32(image, MatrixSelectionBoxFlagRva);
        }

        // Before the hover: leave the input as after a real button release. Only the managed selection-box sources
        // (TroopSelector.selection_on, EditorDirector.troopSelectionBoxOn) are cleared; the native flag follows them on
        // the next passes and is then required to be clear, otherwise the case fails as a named precondition.
        private static IEnumerable<Wait> MatrixReleaseSelectionInput(string label)
        {
            string before = DescribeMatrixInputState();
            bool cleared = false;
            object selector = MatrixTroopSelector();
            if (selector != null && matrixSelectionOnField?.GetValue(selector) is bool on && on)
            {
                matrixSelectionOnField.SetValue(selector, false);
                cleared = true;
            }
            var director = EditorDirector.instance;
            matrixBoxOnField ??= AccessTools.Field(typeof(EditorDirector), "troopSelectionBoxOn");
            if (director != null && matrixBoxOnField?.GetValue(director) is bool box && box)
            {
                matrixBoxOnField.SetValue(director, false);
                cleared = true;
            }
            int start = Volatile.Read(ref FrameworkPlugin.Ticks);
            yield return new Until("the native selection-box flag is clear before the hover", () =>
            {
                int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                if (now < start + 3) return false;
                if (MatrixSelectionBoxFlag() == 0) return true;
                Runner.Require(now < start + 60, $"precondition: the native selection-box flag stayed set after the release: {DescribeMatrixInputState()}");
                return false;
            });
            AcceptLog.Info($"PATHFINDING_ATTACK_MATRIX_INPUT_STATE phase=released case={label} cleared={cleared} before=[{before}] after=[{DescribeMatrixInputState()}]");
        }
    }
}
