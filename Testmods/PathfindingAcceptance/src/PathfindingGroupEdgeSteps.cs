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
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace InGameTestFramework
{
    // Edge cases of the per-member group rule (Pathfinding/Anforderungen.md GRP-02/GRP-03, G1-G4, G8, G9, BEF-02,
    // BEF-03). World: the g15-g18 fixture (hostile ring near the own Keep, own moat island, interior stairs, Hovel,
    // first own slotless ladder). Every case spawns its own actors on fixed fixture tiles, checks its preconditions,
    // clicks through the real map input and removes its actors (scenario SP-pathfinding-group-edges).
    internal static partial class PathfindingHoverSteps
    {
        private static void RegisterGroupEdgeSteps()
        {
            Runner.Register("PathfindingGroupEdges.Move", EdgeMove);
            Runner.Register("PathfindingGroupEdges.TypeSweep", EdgeTypeSweep);
            Runner.Register("PathfindingGroupEdges.AttackUnit", EdgeAttackUnit);
            Runner.Register("PathfindingGroupEdges.Reset", EdgeReset);
            Runner.Register("PathfindingGroupEdges.DamagedCrest", EdgeDamagedCrest);
            Runner.Register("PathfindingGroupEdges.AssassinSlotDiagnosis", EdgeAssassinSlotDiagnosis);
            // N4 shares this single registration line in RegisterCommandRegressions.
            RegisterAttackMatrixSteps();
        }

        // Statics survive QuitToMenu: the ring captured by G14RestoreRingWall belongs to one world.
        private static IEnumerable<Wait> EdgeReset(Step step)
        {
            g14RingWalls = null;
            edgeDamagedTile = default;
            AcceptLog.Info("PATHFINDING_GROUP_EDGE_RESET");
            yield break;
        }

        // Run 023: a case whose click became a wall attack (BEF-07 is right to offer it when nobody can move) damaged
        // the shared crest; every later crest case then saw the wall attack cursor and the type sweep lost the ladder.
        // Missing ring walls are rebuilt; a damaged wall tile cannot be repaired. Only the tiles a case depends on
        // fail as a named precondition: the ladder crest, the shared crest target and the case's own target (run 025:
        // damage on another ring tile must not make every later case unusable). Other damage is logged.
        // A case with its own crest tile (crest-row) does not depend on the shared crest target (run 026: the G9
        // Trebuchet cases at the end of the scenario must not block each other through the shared tile).
        private static IEnumerable<Wait> EdgeRequireIntactRing((int X, int Y)? caseTarget = null)
        {
            foreach (Wait wait in G14RestoreRingWall()) yield return wait;
            lock (WorldActions.Engine())
            {
                var critical = new HashSet<(int X, int Y)> { (west, wallCenter.Y) };
                if (caseTarget.HasValue) critical.Add(caseTarget.Value);
                else critical.Add((west, wallCenter.Y + 1));
                var damaged = EdgeRingDamage();
                var blocking = damaged.Where(entry => critical.Contains(entry.Tile)).Select(entry => $"{entry.Tile}:{entry.Damage}").ToList();
                var elsewhere = damaged.Where(entry => !critical.Contains(entry.Tile)).Select(entry => $"{entry.Tile}:{entry.Damage}").ToList();
                if (elsewhere.Count > 0) AcceptLog.Info($"PATHFINDING_GROUP_EDGE_RING_DAMAGE_ELSEWHERE tiles=[{string.Join(" ", elsewhere)}]");
                Runner.Require(blocking.Count == 0,
                    $"precondition: an earlier case damaged a ring tile this case depends on (wall attack instead of the tested order): [{string.Join(" ", blocking)}]");
                VerifyGroupLadders();
            }
        }

        private static List<((int X, int Y) Tile, byte Damage)> EdgeRingDamage()
        {
            var tiles = GameTileManagerAPI.Instance;
            var layer = tiles.GetDamageLayer();
            var damaged = new List<((int X, int Y), byte)>();
            foreach (var p in RingTiles())
            {
                int id = tiles.GetTileId(p.X, p.Y);
                // The deliberately damaged tile of EdgeDamagedCrest is part of its own fixture.
                if (layer[id] != 0 && p != edgeDamagedTile) damaged.Add((p, layer[id]));
            }
            return damaged;
        }

        // Native blocked command cursor (0xAC/0x41/0x11); the detail differs per refusing branch and is logged.
        private static bool IsBlockedFeedback((int File, int Image, int Command, int Detail) feedback) =>
            feedback.File == 0xAC && feedback.Image == 0x41 && feedback.Command == 0x11;

        private static bool IsEdgeStationarySiege(eChimps type) =>
            type == eChimps.CHIMP_TYPE_TREBUCHET || type == eChimps.CHIMP_TYPE_MANGONEL || type == eChimps.CHIMP_TYPE_BALLISTA;

        // Own completed moat tiles of the island ring that border dry island ground, nearest to the island start first.
        private static List<(int X, int Y)> EdgeIslandMoatTiles()
        {
            var fixture = ladderBarrier ?? throw new StepFailure("the own moat island is not prepared");
            Runner.Require(fixture.Kind == "moat", "the moat edge cases need the completed own moat island");
            VerifyLadderBarrierMoat(fixture.Start);
            int island = RegressionRegion(fixture.Start);
            return GroupSquare(fixture.Start, 6)
                .Where(p => IsGroupMoatTile(p.X, p.Y) && UnitIdAtRegressionTile(p) == 0 &&
                    GroupSquare(p, 1).Any(q => !IsGroupMoatTile(q.X, q.Y) && IsFreeGround(q.X, q.Y) && RegressionRegion(q) == island))
                .OrderBy(p => Math.Max(Math.Abs(p.X - fixture.Start.X), Math.Abs(p.Y - fixture.Start.Y)))
                .ThenBy(p => p.Y).ThenBy(p => p.X).ToList();
        }

        // Targets of this file next to ResolveGroupTarget: an own moat tile (G4) and dry ground east of the closed
        // hostile ring, reachable from the dry approach only by walking around the ring (BEF-03).
        private static GroupTarget ResolveEdgeTarget(string kind)
        {
            switch (kind)
            {
                case "moat-tile":
                {
                    var moat = EdgeIslandMoatTiles();
                    Runner.Require(moat.Count > 0, "no free own moat tile beside the island");
                    var tile = moat[0];
                    return new GroupTarget
                    {
                        Kind = kind, Tile = tile,
                        Surface = (x, y) => IsGroupMoatTile(x, y) && Math.Max(Math.Abs(x - tile.X), Math.Abs(y - tile.Y)) <= 3,
                        Arrived = id => IsGroupMoatTile(PathfindingShiftOrders.Tile(id).X, PathfindingShiftOrders.Tile(id).Y),
                        Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                            GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0
                    };
                }
                case "around-ring":
                {
                    int approach = RegressionRegion((west - 4, wallCenter.Y + 1));
                    var tile = Enumerable.Range(4, 8).SelectMany(dx => new[] { 0, 1, -1, 2, -2 }.Select(dy => (X: east + dx, Y: wallCenter.Y + dy)))
                        .FirstOrDefault(p => IsFreeGround(p.X, p.Y) && !IsGroupMoatTile(p.X, p.Y) && RegressionRegion(p) == approach);
                    Runner.Require(approach > 0 && tile != default,
                        $"no free dry tile east of the ring in the approach component {approach}: the detour target needs a dry way around");
                    return new GroupTarget
                    {
                        Kind = kind, Tile = tile,
                        Surface = (x, y) => x > east && RegressionRegion((x, y)) == approach,
                        Arrived = id =>
                        {
                            var at = PathfindingShiftOrders.Tile(id);
                            return at.X > east && RegressionRegion(at) == approach && Math.Max(Math.Abs(at.X - tile.X), Math.Abs(at.Y - tile.Y)) <= 3;
                        },
                        Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 &&
                            GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0
                    };
                }
                default:
                    return ResolveGroupTarget(kind);
            }
        }

        private static unsafe void SetEdgeGroupMark(int id, uint global, ushort value)
        {
            Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global,
                $"member {id}/{global} disappeared before its +0x428 mark was written");
            unit->N000000D8 = value;
        }

        private static unsafe bool ReadEdgeGroupCommandable(int id, uint global)
        {
            Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global,
                $"sweep unit {id}/{global} disappeared");
            return unit->N000000DB != 0;
        }

        private static unsafe int ReadEdgeGroupMark(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global ? unit->N000000D8 : -1;

        // Native AI state 207 (0xCF), the second Vanilla skip of 11B520 next to +0x428 (G3). Natively only 181240
        // writes it, for chasing Lions, Hyenas, War dogs and Crocodiles (GROUP_MOVE_EXCLUSION_MARK.md, audit
        // 2026-12-12). The Maceman handler 146A70 returns at once for any state above 0x7D, so an idle Maceman in
        // 207 stands still without side effects until the test writes its idle state 0 back.
        private const ushort EdgeExcludedAiState = 207;

        private static unsafe int ReadEdgeAiState(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global &&
                UnitAccess.IsReallyAlive(unit) ? unit->r_AIState : -1;

        private static unsafe void SetEdgeAiState(int id, uint global, ushort expected, ushort value)
        {
            Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global &&
                UnitAccess.IsReallyAlive(unit), $"member {id}/{global} disappeared before its AI state was written");
            Runner.Require(unit->r_AIState == expected, $"member {id}/{global} left AI state {expected} before the write: {unit->r_AIState}");
            unit->r_AIState = value;
        }

        // A crewed engine without stones: a selectable stationary siege member that cannot shoot the fixture walls
        // (same crewed set-up as AttackHereSteps' catapult; ammunition 0 keeps the ring intact).
        private static unsafe void PrepareEdgeSiege(int id, uint global)
        {
            Runner.Require(UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global,
                $"siege member {id}/{global} disappeared before its crew state was set");
            unit->r_IsMannedByEngineer = 1;
            unit->r_StoneAmmoLeft = 0;
        }

        // SelectRegressionActors without the one-tribe requirement for exempt members (a stationary engine need not
        // join the moving tribe; GRP-02 then excludes it as OtherTribe, which the case still accepts as unchanged).
        private static IEnumerable<Wait> SelectEdgeActors(int[] actors, HashSet<int> tribeExempt)
        {
            if (tribeExempt.Count == 0)
            {
                foreach (Wait wait in SelectRegressionActors(actors)) yield return wait;
                yield break;
            }
            yield return new Until("all edge actors are spawned", () => actors.All(IsAlive));
            foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
            var window = new RegressionTickWindow();
            var issued = new RegressionTickWindow();
            int retries = 0;
            Runner.Require(GamePlayerManagerAPI.Instance.SetSelectedChimps(actors.ToList()), "edge fixture selection refused");
            yield return new Until("native roster contains the edge actors and the mobile members share one tribe", () =>
            {
                string unmet = null;
                if (!LocalSelectionAPI.TryCapture(owner, out var selection)) unmet = "roster unavailable";
                else
                {
                    int[] roster = Enumerable.Range(0, selection.Count).Select(i => selection[i].UnitId).ToArray();
                    int[] mobile = actors.Where(id => !tribeExempt.Contains(id)).Select(RegressionTribe).ToArray();
                    if (roster.Length != actors.Length || actors.Any(id => !roster.Contains(id)))
                        unmet = $"roster=[{string.Join(",", roster)}] request=[{string.Join(",", actors)}]";
                    else if (mobile.Length == 0 || mobile.Any(tribe => tribe <= 0 || tribe != mobile[0]))
                        unmet = $"mobile tribes=[{string.Join(",", mobile)}]";
                }
                if (unmet == null && issued.Ticks >= 4) return true;
                if (window.Elapsed(240, 60))
                    throw new StepFailure($"edge selection did not settle after {window.Ticks} ticks and {retries} re-issues: {unmet} " +
                        $"actors={string.Join(" | ", actors.Select(DescribeRegressionActor))}");
                if (retries < RegressionSelectionRetries && issued.Elapsed(30, 10))
                {
                    retries++;
                    AcceptLog.Info($"PATHFINDING_GROUP_EDGE_SELECTION_RETRY attempt={retries} unmet={unmet}");
                    GamePlayerManagerAPI.Instance.SetSelectedChimps(actors.ToList());
                    issued.Restart();
                }
                return false;
            });
            AcceptLog.Info($"PATHFINDING_GROUP_EDGE_SELECTION actors=[{string.Join(",", actors)}] tribes=[{string.Join(",", actors.Select(RegressionTribe))}] " +
                $"exempt=[{string.Join(",", tribeExempt)}]");
        }

        // args: <start dry|moat|in-moat> <target crest|inside|keep|roof|moat-tile|around-ring> <composition> [options]
        // options: expect-blocked (every member excluded: blocked cursor, no member changes target/AIOrder/context),
        //          mark (excluded non-siege members carry the native +0x428 exclusion mark, G3),
        //          state207 (excluded non-siege Macemen stand idle in native AI state 207, G3; restored to 0 afterwards),
        //          occupy-target (an own unselected Swordsman stands on the clicked tile, G8),
        //          log-only (named exception G4: log acceptance and arrival, no verdict on them),
        //          require-ladder, no-ladder, deadline=<ticks>.
        // Stationary siege types (TREBUCHET, MANGONEL) in the composition are crewed without ammunition (G9).
        // in-moat (G1): every member starts on the island; the first capable member then walks into own moat water.
        private static IEnumerable<Wait> EdgeMove(Step step)
        {
            string startKind = step.Arg(0), targetKind = step.Arg(1);
            var options = new HashSet<string>(step.Args.Skip(3));
            bool blocked = options.Contains("expect-blocked"), logOnly = options.Contains("log-only");
            bool requireLadder = options.Contains("require-ladder"), noLadder = options.Contains("no-ladder");
            bool mark = options.Contains("mark"), occupy = options.Contains("occupy-target");
            bool state207 = options.Contains("state207");
            // G9 (run 025): spawn order decides the native leader; siege-leads/-trails fix and assert it.
            bool siegeLeads = options.Contains("siege-leads"), siegeTrails = options.Contains("siege-trails");
            int? crestRow = options.Where(o => o.StartsWith("crest-row=", StringComparison.Ordinal))
                .Select(o => (int?)int.Parse(o.Substring(10), CultureInfo.InvariantCulture)).FirstOrDefault();
            int deadline = options.Where(o => o.StartsWith("deadline=", StringComparison.Ordinal))
                .Select(o => int.Parse(o.Substring(9), CultureInfo.InvariantCulture)).DefaultIfEmpty(9000).First();
            var composition = ParseGroupComposition(step.Arg(2));
            // expect-blocked: the composition names the members; none of them may receive the order.
            if (blocked) composition = composition.Select(member => (member.Type, false)).ToList();
            Runner.Require(!(blocked && logOnly) && !(requireLadder && noLadder) && !(mark && state207), "contradicting edge options");
            Runner.Require(composition.Where(member => IsEdgeStationarySiege(member.Type)).All(member => !member.Capable),
                "a stationary siege member can only be listed as excluded");
            string label = $"{step.Id}:{startKind}->{targetKind}";
            string poolKind = startKind == "in-moat" ? "moat" : startKind;
            GroupTarget target;
            List<(int X, int Y)> pool;
            (int X, int Y) moatStart = default;
            Runner.Require(!(siegeLeads && siegeTrails) && (crestRow == null || targetKind == "crest" && crestRow != 0),
                "contradicting siege order or crest-row outside a crest target / on the ladder row");
            (int X, int Y)? ownCrest = crestRow.HasValue ? (west, wallCenter.Y + crestRow.Value) : ((int X, int Y)?)null;
            if (targetKind == "crest" || targetKind == "inside")
                foreach (Wait wait in EdgeRequireIntactRing(ownCrest)) yield return wait;
            lock (WorldActions.Engine())
            {
                target = ResolveEdgeTarget(targetKind);
                if (ownCrest is { } crest)
                {
                    // A case-own crest tile: a wrong wall attack there leaves the shared crest target intact.
                    Runner.Require(IsStressWall(GameTileManagerAPI.Instance, crest.X, crest.Y), $"crest-row target {crest} is not on the hostile wall");
                    target.Tile = crest;
                    target.Hover = () => CursorMatchesTile(crest) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0;
                }
                pool = GroupStartPool(poolKind);
                if (targetKind == "crest" || targetKind == "inside") VerifyGroupLadders();
                if (startKind == "in-moat")
                {
                    var moat = EdgeIslandMoatTiles();
                    Runner.Require(moat.Count > 0, "no free own moat tile beside the island for the in-moat start");
                    moatStart = moat[0];
                }
                if (occupy) Runner.Require(UnitIdAtRegressionTile(target.Tile) == 0, $"the target tile {target.Tile} is already occupied");
            }
            if (occupy)
            {
                // A hovered own unit is part of G8: the hover must still resolve the clicked tile, not demand an empty one.
                var tile = target.Tile;
                int building = target.Building;
                target.Hover = () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == building;
            }

            var actors = new List<GroupActor>();
            var siegeIds = new HashSet<int>();
            var marked = new List<GroupActor>();
            var stated = new List<GroupActor>();
            var statedSet = new List<GroupActor>();
            int occupant = 0;
            uint occupantGlobal = 0;
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            int attackOrders = 0, clicked = 0;
            bool finished = false;
            Action<int> observe = null;
            var time = GameTimeManagerAPI.Instance;
            try
            {
                // Released slots of the previous case first, so the spawn order below decides the unit IDs (leader).
                foreach (Wait wait in AwaitRegressionCleanup()) yield return wait;
                // Siege engines take a free 3x3 block (their footprint), then the others fill the pool in order.
                var used = new HashSet<(int X, int Y)>();
                var siegeTiles = new List<((int X, int Y) Tile, eChimps Type)>();
                foreach (var member in composition.Where(member => IsEdgeStationarySiege(member.Type)))
                {
                    var tile = pool.FirstOrDefault(p => !used.Contains(p) && GroupSquare(p, 1).All(q => pool.Contains(q) && !used.Contains(q)));
                    Runner.Require(tile != default, $"no free 3x3 block in the {poolKind} start area for {member.Type}");
                    foreach (var q in GroupSquare(tile, 1)) used.Add(q);
                    siegeTiles.Add((tile, member.Type));
                }
                void SpawnSiege()
                {
                    foreach (var entry in siegeTiles)
                    {
                        int id = SpawnRegressionActor(owner, entry.Tile, entry.Type);
                        var actor = new GroupActor { Id = id, Global = ReadRegressionActorIdentity(id), Type = entry.Type, Capable = false, Start = entry.Tile };
                        lock (WorldActions.Engine()) PrepareEdgeSiege(actor.Id, actor.Global);
                        siegeIds.Add(id);
                        actors.Add(actor);
                    }
                }
                if (!siegeTrails) SpawnSiege();
                var free = pool.Where(p => !used.Contains(p)).ToList();
                var mobile = composition.Where(member => !IsEdgeStationarySiege(member.Type)).ToList();
                int excludedMobile = mobile.Count(member => !member.Capable);
                Runner.Require(free.Count >= mobile.Count + 2 * excludedMobile,
                    $"start area offers {free.Count} tiles, the mobile members need {mobile.Count + 2 * excludedMobile}");
                for (int i = 0; i < mobile.Count; i++)
                {
                    int id = SpawnRegressionActor(owner, free[i], mobile[i].Type);
                    actors.Add(new GroupActor { Id = id, Global = ReadRegressionActorIdentity(id), Type = mobile[i].Type, Capable = mobile[i].Capable, Start = free[i] });
                }
                if (siegeTrails) SpawnSiege();
                int rally = free.Count - 1;
                foreach (var actor in actors.Where(member => !member.Capable && !siegeIds.Contains(member.Id)))
                {
                    actor.Rally = free[rally--];
                    actor.RallyLast = free[rally--];
                }
                var capable = actors.Where(actor => actor.Capable).ToList();
                var excluded = actors.Where(actor => !actor.Capable).ToList();
                if (mark)
                {
                    marked = excluded.Where(actor => !siegeIds.Contains(actor.Id)).ToList();
                    Runner.Require(marked.Count > 0, "the mark option needs an excluded non-siege member");
                    lock (WorldActions.Engine())
                        foreach (var actor in marked) SetEdgeGroupMark(actor.Id, actor.Global, 1);
                }
                if (state207)
                {
                    stated = excluded.Where(actor => !siegeIds.Contains(actor.Id)).ToList();
                    // Only the Maceman handler (146A70) was audited for the forced state; other types are not admitted.
                    Runner.Require(stated.Count > 0 && stated.All(actor => actor.Type == eChimps.CHIMP_TYPE_MACEMAN),
                        "the state207 option needs excluded members that are all Macemen");
                }
                if (occupy)
                {
                    bool onWall;
                    lock (WorldActions.Engine()) onWall = IsStressWall(GameTileManagerAPI.Instance, target.Tile.X, target.Tile.Y);
                    occupant = SpawnRegressionActor(owner, target.Tile, eChimps.CHIMP_TYPE_SWORDSMAN, target.Building, onWall, enemy);
                    occupantGlobal = ReadRegressionActorIdentity(occupant);
                    yield return new Until("the own occupant of the target tile is live", () => IsAlive(occupant));
                    lock (WorldActions.Engine())
                        Runner.Require(GameTribeManagerAPI.Instance.SetStance(EnsureRegressionTribe(owner, occupant), TribeStance.Hold),
                            "the own occupant must hold the clicked tile");
                }
                if (startKind == "in-moat")
                {
                    // Run 023: a direct MoveToTile onto moat water is not executed (order 0, empty plan); only a player
                    // Move onto the moat tile (named exception G4, owner-safe digger routing) parks a digger in the water.
                    var wader = capable.FirstOrDefault(actor => actor.Type != eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                    Runner.Require(wader != null, "the in-moat start needs a capable moat digger");
                    foreach (Wait wait in SelectRegressionActors(new[] { wader.Id })) yield return wait;
                    var waderCursor = (File: 0, Image: 0, Command: 0, Detail: 0);
                    var moatTile = moatStart;
                    foreach (Wait wait in RegressionClick(moatTile, () => CursorMatchesTile(moatTile) &&
                        GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0 && GamePlayerManagerAPI.Instance.GetHoveredUnitId() == 0,
                        actual => waderCursor = actual)) yield return wait;
                    Runner.Require(IsKeepMoveFeedback(waderCursor), $"precondition: the own moat tile {moatTile} offers no Move: {waderCursor}");
                    int sent = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until($"member {wader.Id} stands still in own moat water", () =>
                    {
                        var order = ReadRegressionOrder(wader.Id, wader.Global);
                        Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < sent + 1500,
                            $"precondition: member {wader.Id} did not stop in own moat water within 1500 ticks: {DescribeRegressionActor(wader.Id)}");
                        return IsGroupMoatTile(order.Position.X, order.Position.Y) && order.PlanIndex >= order.PlanLength;
                    });
                    AcceptLog.Info($"PATHFINDING_GROUP_EDGE_IN_MOAT case={label} member={DescribeRegressionActor(wader.Id)} clicked={moatTile} cursor={waderCursor}");
                }
                foreach (Wait wait in SelectEdgeActors(actors.Select(actor => actor.Id).ToArray(), siegeIds)) yield return wait;
                int tribe = RegressionTribe(actors.First(actor => !siegeIds.Contains(actor.Id)).Id);
                if (siegeLeads || siegeTrails)
                {
                    int leader = GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe);
                    Runner.Require(siegeLeads == siegeIds.Contains(leader),
                        $"precondition: native leader {leader} {(siegeLeads ? "is not" : "is")} the stationary siege member [{string.Join(",", siegeIds)}]");
                }
                observe = _ => ObserveGroupActors(actors, target);
                time.OnTick += observe;
                // State-207 members stay idle on their start: a walking member would keep its route in 207.
                var rallied = excluded.Where(actor => !siegeIds.Contains(actor.Id) && !stated.Contains(actor)).ToList();
                if (rallied.Count > 0)
                {
                    lock (WorldActions.Engine())
                        foreach (var actor in rallied) MoveRegressionActor(actor.Id, actor.Rally);
                    yield return new Until("excluded members hold their own live Move before the group command", () =>
                        rallied.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                }
                if (stated.Count > 0)
                {
                    // An idle Maceman alternates between state 0 and the stationary animation 1 (146A70 case 1, back to 0
                    // via 181890); each member is switched in the same engine lock in which it reads 0, so no animation
                    // is cut and no tick passes between check and write.
                    int waitFrom = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("state-207 members are switched from idle state 0", () =>
                    {
                        lock (WorldActions.Engine())
                            foreach (var actor in stated)
                                if (!statedSet.Contains(actor) && ReadEdgeAiState(actor.Id, actor.Global) == 0)
                                {
                                    SetEdgeAiState(actor.Id, actor.Global, 0, EdgeExcludedAiState);
                                    statedSet.Add(actor);
                                }
                        bool done = statedSet.Count == stated.Count;
                        Runner.Require(done || Volatile.Read(ref FrameworkPlugin.Ticks) < waitFrom + 600,
                            $"precondition: state-207 members not idle after 600 ticks: {string.Join(",", stated.Select(actor => $"{actor.Id}:{ReadEdgeAiState(actor.Id, actor.Global)}"))}");
                        return done;
                    });
                    int setTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    // A few simulation ticks prove that nothing (melee contact 195170, handlers) rewrote the forced state.
                    yield return new Until("the forced AI state 207 survives four simulation ticks", () =>
                        Volatile.Read(ref FrameworkPlugin.Ticks) >= setTick + 4);
                    Runner.Require(stated.All(actor => ReadEdgeAiState(actor.Id, actor.Global) == EdgeExcludedAiState),
                        $"precondition: AI state 207 was rewritten before the click: {string.Join(",", stated.Select(actor => $"{actor.Id}:{ReadEdgeAiState(actor.Id, actor.Global)}"))}");
                }
                foreach (var actor in excluded) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                AcceptLog.Info($"PATHFINDING_GROUP_EDGE_SETUP case={label} target={target.Tile} building={target.Building} tribe={tribe} " +
                    $"leader={GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)} options=[{string.Join(",", options)}] " +
                    $"marks=[{string.Join(",", marked.Select(actor => $"{actor.Id}:{ReadEdgeGroupMark(actor.Id, actor.Global)}"))}] " +
                    $"aiStates=[{string.Join(",", stated.Select(actor => $"{actor.Id}:{ReadEdgeAiState(actor.Id, actor.Global)}"))}] " +
                    $"occupant={(occupant == 0 ? "none" : DescribeRegressionActor(occupant))} members={DescribeGroupActors(actors)}");
                if (mark) Runner.Require(marked.All(actor => ReadEdgeGroupMark(actor.Id, actor.Global) == 1), "a +0x428 mark was cleared before the click");

                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.ReturnValue != 1 || Volatile.Read(ref clicked) == 0 ||
                        !target.Surface(args.TileX, args.TileY)) return;
                    var actor = actors.FirstOrDefault(member => member.Id == args.UnitId);
                    if (actor == null) return;
                    lock (actors)
                    {
                        if (actor.Accepted != 0) return;
                        actor.Accepted = 1;
                        actor.AcceptedTile = (args.TileX, args.TileY);
                    }
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && Volatile.Read(ref clicked) != 0)
                        Interlocked.Increment(ref attackOrders);
                }))
                {
                    var preMarkers = actors.ToDictionary(actor => actor.Id, actor => ReadGroupMarker(actor.Id, actor.Global));
                    Interlocked.Exchange(ref clicked, -1);
                    foreach (Wait wait in RegressionClick(target.Tile, target.Hover, actual => cursor = actual)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    Interlocked.Exchange(ref clicked, clickTick);
                    yield return new Until("the dispatch window after the edge click closed", () =>
                        capable.Count > 0 && capable.All(actor => Volatile.Read(ref actor.Accepted) != 0) ||
                        !logOnly && Volatile.Read(ref attackOrders) > 0 ||
                        Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 60);
                    if (!logOnly && Volatile.Read(ref attackOrders) > 0)
                    {
                        // A Move or refused click must never attack (run 023/025: the attack damaged the shared ring).
                        // Remove the actors in the same frame, before they reach the wall, and fail with the evidence.
                        string evidence = DescribeGroupActors(actors);
                        foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
                        problems.Add($"the click issued {attackOrders} targeted tribe orders (cursor {cursor}); actors removed before contact");
                        AcceptLog.Info($"PATHFINDING_GROUP_EDGE_ABORTED_ATTACK case={label} cursor={cursor} members={evidence}");
                        finished = true;
                        Runner.Require(false, $"{label}: " + string.Join("; ", problems));
                    }
                    foreach (var actor in actors)
                    {
                        actor.Marker = ReadGroupMarker(actor.Id, actor.Global);
                        lock (actors)
                            if (actor.Accepted == 0 && actor.Marker != preMarkers[actor.Id] && target.Surface(actor.Marker.X, actor.Marker.Y))
                                actor.Accepted = 2;
                    }
                    // Excluded members: the very same order right after the dispatch (GRP-01, BEF-02).
                    foreach (var actor in excluded)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || after.ContextTarget != actor.Before.ContextTarget)
                            problems.Add($"excluded {actor.Id} {actor.Type} order changed {actor.Before} -> {after}");
                    }
                    var movers = actors.Where(actor => actor.Accepted != 0).ToList();
                    int lastLog = clickTick;
                    int window = blocked ? 200 : deadline;
                    yield return new Until(blocked ? "the refused group stays off the target for 200 ticks" : "the ordered members reached the target surface", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_GROUP_EDGE_PROGRESS case={label} tick={now - clickTick} {DescribeGroupActors(actors)}");
                        }
                        if (!blocked && movers.Count > 0 && movers.All(actor => target.Arrived(actor.Id))) return true;
                        return now >= clickTick + window || !blocked && movers.Count == 0 && now >= clickTick + 60;
                    });
                    var arrivedIds = movers.Where(actor => target.Arrived(actor.Id)).Select(actor => actor.Id).ToList();
                    if (logOnly)
                    {
                        // G4 is a named exception (native moat routing); the run documents what the click did.
                        AcceptLog.Info($"PATHFINDING_GROUP_EDGE_LOG case={label} cursor={cursor} blockedCursor={IsBlockedFeedback(cursor)} " +
                            $"accepted=[{string.Join(",", movers.Select(actor => $"{actor.Id}@{actor.AcceptedTile}"))}] arrived=[{string.Join(",", arrivedIds)}] " +
                            $"targetedOrders={attackOrders} excludedProblems=[{string.Join("; ", problems)}]");
                        problems.Clear();
                    }
                    else if (blocked)
                    {
                        if (!IsBlockedFeedback(cursor)) problems.Add($"cursor {cursor} is not the blocked cursor");
                        if (movers.Count > 0) problems.Add($"refused members received the order: [{string.Join(",", movers.Select(actor => actor.Id))}]");
                        var onTarget = actors.Where(actor => actor.OnTarget != 0).Select(actor => actor.Id).ToList();
                        if (onTarget.Count > 0) problems.Add($"refused members reached the target surface: [{string.Join(",", onTarget)}]");
                        if (attackOrders != 0) problems.Add($"the refused click issued {attackOrders} targeted tribe orders");
                    }
                    else
                    {
                        if (!IsKeepMoveFeedback(cursor)) problems.Add($"cursor {cursor} offers no Move/Climb");
                        var missing = capable.Where(actor => actor.Accepted == 0).Select(actor => actor.Id).ToList();
                        if (missing.Count > 0) problems.Add($"capable members without an accepted order to the target surface: [{string.Join(",", missing)}]");
                        var late = movers.Where(actor => !arrivedIds.Contains(actor.Id)).Select(actor => actor.Id).ToList();
                        if (late.Count > 0) problems.Add($"members without physical arrival after {deadline} ticks: [{string.Join(",", late)}]");
                        var unexpected = excluded.Where(actor => actor.Accepted != 0 || actor.OnTarget != 0).Select(actor => $"{actor.Id}:{actor.Type}").ToList();
                        if (unexpected.Count > 0) problems.Add($"excluded members moved to the target surface: [{string.Join(",", unexpected)}]");
                        if (attackOrders != 0) problems.Add($"the Move issued {attackOrders} targeted tribe orders");
                        if (startKind == "moat" || startKind == "in-moat")
                        {
                            var dry = movers.Where(actor => actor.OnMoat == 0).Select(actor => actor.Id).ToList();
                            if (dry.Count > 0) problems.Add($"members arrived without crossing the own moat: [{string.Join(",", dry)}]");
                        }
                        if (requireLadder)
                        {
                            var noClimb = movers.Where(actor => actor.Type != eChimps.CHIMP_TYPE_ARAB_ASSASIN && actor.Climbed == 0).Select(actor => actor.Id).ToList();
                            if (noClimb.Count > 0) problems.Add($"members reached the wall without a recorded ladder climb: [{string.Join(",", noClimb)}]");
                        }
                        if (noLadder)
                        {
                            var climbed = movers.Where(actor => actor.Climbed != 0).Select(actor => actor.Id).ToList();
                            if (climbed.Count > 0) problems.Add($"members climbed a ladder instead of the dry detour: [{string.Join(",", climbed)}]");
                        }
                        foreach (var actor in excluded)
                        {
                            var after = ReadRegressionOrder(actor.Id, actor.Global);
                            if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder)
                                problems.Add($"excluded {actor.Id} final order changed {actor.Before} -> {after}");
                            if (siegeIds.Contains(actor.Id) && after.Position != actor.Start)
                                problems.Add($"stationary siege {actor.Id} left its tile {actor.Start} -> {after.Position}");
                        }
                    }
                    if (mark)
                    {
                        var lost = marked.Where(actor => ReadEdgeGroupMark(actor.Id, actor.Global) != 1).Select(actor => actor.Id).ToList();
                        if (lost.Count > 0) problems.Add($"the group command cleared the +0x428 mark of [{string.Join(",", lost)}]");
                    }
                    if (state207)
                    {
                        var left = stated.Where(actor => ReadEdgeAiState(actor.Id, actor.Global) != EdgeExcludedAiState)
                            .Select(actor => $"{actor.Id}:{ReadEdgeAiState(actor.Id, actor.Global)}").ToList();
                        if (left.Count > 0) problems.Add($"members left AI state 207 after the group command: [{string.Join(",", left)}]");
                        var moved = stated.Where(actor => PathfindingShiftOrders.Tile(actor.Id) != actor.Start)
                            .Select(actor => $"{actor.Id}@{PathfindingShiftOrders.Tile(actor.Id)}").ToList();
                        if (moved.Count > 0) problems.Add($"state-207 members left their start tile: [{string.Join(",", moved)}]");
                    }
                    finished = true;
                    Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
                }
            }
            finally
            {
                if (observe != null) time.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_GROUP_EDGE_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} " +
                    $"logOnly={logOnly} blocked={blocked} cursor={cursor} target={target.Tile} attackOrders={attackOrders} " +
                    $"problems=[{string.Join("; ", problems)}] members={DescribeGroupActors(actors)}");
                lock (WorldActions.Engine())
                    foreach (var actor in marked)
                        if (ReadEdgeGroupMark(actor.Id, actor.Global) >= 0) SetEdgeGroupMark(actor.Id, actor.Global, 0);
                // Restore the idle state the test replaced; a state rewritten by the game stays (reported above).
                lock (WorldActions.Engine())
                    foreach (var actor in statedSet)
                        if (ReadEdgeAiState(actor.Id, actor.Global) == EdgeExcludedAiState) SetEdgeAiState(actor.Id, actor.Global, EdgeExcludedAiState, 0);
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
                if (occupant != 0) RemoveRegressionActor(occupant, occupantGlobal);
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
            if (occupant != 0)
                yield return new Until("the own occupant retired", () => { lock (WorldActions.Engine()) return RegressionIdentityRemoved(occupant, occupantGlobal); });
        }

        // Pathfinding's own surface predicates (MovementSurfacePolicy.Resolve/Allows and the runtime's tile metadata),
        // read by reflection so the expected per-type result follows the installed product rule, not a copy of it.
        private static bool EdgeSurfaceAllows(eChimps type, int tileId, out string evidence)
        {
            var policy = GameSteps.FindType("Pathfinding.UnitCommands.MovementSurfacePolicy") ??
                throw new StepFailure("Pathfinding has no MovementSurfacePolicy");
            const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            MethodInfo resolve = policy.GetMethod("Resolve", any, null, new[] { typeof(int), typeof(int), typeof(bool) }, null);
            MethodInfo allows = policy.GetMethods(any).FirstOrDefault(method => method.Name == "Allows" && method.GetParameters().Length == 2);
            object runtime = GameSteps.ResolveStatic("Pathfinding.PathfindingRuntime::processUnitCommandPathRuntime") ??
                throw new StepFailure("the Pathfinding unit command runtime is not live");
            MethodInfo read = runtime.GetType().GetMethod("ReadMovementSurfaceTile", any, null, new[] { typeof(int) }, null);
            Runner.Require(resolve != null && allows != null && read != null, "Pathfinding surface predicates changed (Resolve/Allows/ReadMovementSurfaceTile)");
            var profiles = GamePathingManagerAPI.Instance.GetUnitTypePathfindingProfiles();
            Runner.Require((int)type >= 0 && (int)type < profiles.Length, $"no pathfinding profile for {type}");
            int profile = (int)profiles[(int)type];
            bool bypass = GamePathingManagerAPI.Instance.GetUnitTypeNextTileSurfaceValidationBypass(type);
            object surface = resolve.Invoke(null, new object[] { (int)type, profile, bypass });
            object metadata = read.Invoke(runtime, new object[] { tileId });
            bool allowed = (bool)allows.Invoke(null, new[] { surface, metadata });
            evidence = $"profile={profile} bypass={bypass} surface={surface} tileMeta=0x{(byte)metadata:X2}";
            return allowed;
        }

        // args: <comma separated unit types without CHIMP_TYPE_> [deadline=<ticks>]. One unit per type from the dry
        // approach to the crest beside the first own ladder. Expected per type (GRP-02 TargetSurface + WEG-05 ladder
        // edge): Move iff the native ladder class admits the type (CanUnitTypeUsePathConnectionClass LadderClimb, as
        // Pathfinding's CanClimbSlotlessLadders and SlotlessLadderGeometry.TryGetLeg) AND its surface class may enter
        // the crest tile (MovementSurfacePolicy) AND the live unit is natively group-commandable (+0x442); otherwise the
        // blocked cursor and an unchanged order.
        private static IEnumerable<Wait> EdgeTypeSweep(Step step)
        {
            var types = step.Arg(0).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(name =>
            {
                Runner.Require(Enum.TryParse("CHIMP_TYPE_" + name.Trim(), false, out eChimps type) && Enum.IsDefined(typeof(eChimps), type),
                    $"unknown unit type {name}");
                return type;
            }).ToList();
            int deadline = step.Args.Skip(1).Where(o => o.StartsWith("deadline=", StringComparison.Ordinal))
                .Select(o => int.Parse(o.Substring(9), CultureInfo.InvariantCulture)).DefaultIfEmpty(6000).First();
            var problems = new List<string>();
            var results = new List<string>();
            foreach (var type in types)
            {
                foreach (Wait wait in EdgeRequireIntactRing()) yield return wait;
                GroupTarget target;
                List<(int X, int Y)> pool;
                bool expected;
                string evidence;
                lock (WorldActions.Engine())
                {
                    VerifyGroupLadders();
                    target = ResolveGroupTarget("crest");
                    pool = GroupStartPool("dry");
                    Runner.Require(pool.Count >= 2, "the dry approach has no two free tiles");
                    bool ladderClass = GamePathingManagerAPI.Instance.CanUnitTypeUsePathConnectionClass(type, PathConnectionClass.LadderClimb);
                    bool surface = EdgeSurfaceAllows(type, GameTileManagerAPI.Instance.GetTileId(target.Tile.X, target.Tile.Y), out string surfaceEvidence);
                    expected = ladderClass && surface;
                    evidence = $"ladderClass={ladderClass} surfaceAllowed={surface} {surfaceEvidence}";
                }
                var actor = new GroupActor { Type = type, Capable = expected, Start = pool[0], Rally = pool[pool.Count - 1] };
                actor.Id = SpawnRegressionActor(owner, actor.Start, type);
                actor.Global = ReadRegressionActorIdentity(actor.Id);
                var actors = new List<GroupActor> { actor };
                var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
                string outcome = "unfinished";
                int clicked = 0;
                Action<int> observe = _ => ObserveGroupActors(actors, target);
                var time = GameTimeManagerAPI.Instance;
                try
                {
                    foreach (Wait wait in SelectRegressionActors(new[] { actor.Id })) yield return wait;
                    time.OnTick += observe;
                    lock (WorldActions.Engine()) MoveRegressionActor(actor.Id, actor.Rally);
                    yield return new Until($"{type} holds its own live Move before the click", () =>
                        ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally);
                    actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                    // GRP-02 gate before the route: native group command permission +0x442 of the live unit.
                    bool commandable;
                    lock (WorldActions.Engine()) commandable = ReadEdgeGroupCommandable(actor.Id, actor.Global);
                    expected = expected && commandable;
                    actor.Capable = expected;
                    evidence += $" groupCommandable={commandable}";
                    using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                    {
                        if (args.Phase == EventHookPhase.Post && args.ReturnValue == 1 && args.UnitId == actor.Id &&
                            Volatile.Read(ref clicked) != 0 && target.Surface(args.TileX, args.TileY))
                            Interlocked.Exchange(ref actor.Accepted, 1);
                    }))
                    {
                        Interlocked.Exchange(ref clicked, 1);
                        // Run 027: a type that cannot climb is offered the attack on the own crest wall (BEF-07: nobody
                        // can move there). Clicking it damaged the shared crest and broke every later case; the
                        // offered attack instead of a move is the refusal under test, so it is only hovered.
                        bool attackOffered = false;
                        foreach (Wait wait in RegressionClick(target.Tile, target.Hover, actual => cursor = actual,
                            hoverOnly: feedback => attackOffered = !expected && IsAttackFeedback(feedback))) yield return wait;
                        int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                        yield return new Until($"{type} reached the crest or the observation window closed", () =>
                        {
                            int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                            if (expected) return target.Arrived(actor.Id) || now >= clickTick + deadline;
                            return now >= clickTick + 200;
                        });
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        bool moveCursor = IsKeepMoveFeedback(cursor), blockedCursor = IsBlockedFeedback(cursor);
                        bool arrived = target.Arrived(actor.Id);
                        outcome = $"cursor={cursor} accepted={actor.Accepted} arrived={arrived} climbed={actor.Climbed} onTarget={actor.OnTarget}";
                        string problem = null;
                        if (expected && !(moveCursor && actor.Accepted != 0 && arrived && actor.Climbed != 0))
                            problem = $"{type} must move over the ladder onto the crest: {outcome}";
                        else if (!expected && !((blockedCursor || attackOffered) && actor.Accepted == 0 && actor.OnTarget == 0 &&
                            after.Target == actor.Before.Target && after.AIOrder == actor.Before.AIOrder))
                            problem = $"{type} must be refused with an unchanged order: {outcome} before={actor.Before} after={after}";
                        if (problem != null) problems.Add(problem);
                        results.Add($"{type}:{(expected ? "move" : "blocked")}:{(problem == null ? "ok" : "FAIL")}");
                        AcceptLog.Info($"PATHFINDING_GROUP_EDGE_SWEEP type={type} expected={(expected ? "move" : "blocked")} {evidence} " +
                            $"{outcome} pass={problem == null} actor={DescribeRegressionActor(actor.Id)}");
                    }
                }
                finally
                {
                    time.OnTick -= observe;
                    RemoveRegressionActor(actor.Id, actor.Global);
                }
                foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
            }
            AcceptLog.Info($"PATHFINDING_GROUP_EDGE_SWEEP_RESULT results=[{string.Join(" ", results)}] problems=[{string.Join("; ", problems)}]");
            Runner.Require(problems.Count == 0, string.Join("; ", problems));
        }

        // args: <start dry|moat> <composition> [require-ladder] [excluded-first]. GroupAttackUnit without the ladder
        // requirement, so climbing Assassins (G2: pure Assassin group, ANG-02 mixed) are judged by order and damage.
        private static IEnumerable<Wait> EdgeAttackUnit(Step step)
        {
            string startKind = step.Arg(0);
            var composition = ParseGroupComposition(step.Arg(1));
            var options = new HashSet<string>(step.Args.Skip(2));
            bool requireLadder = options.Contains("require-ladder");
            string label = $"{step.Id}:{startKind}->unit";
            (int X, int Y) defenderTile;
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine())
            {
                VerifyGroupLadders();
                Runner.Require(groupTowerBuilding == 0, "the unit attack fixture expects no deployed siege tower");
                var interior = GroupInteriorTiles();
                Runner.Require(interior.Count > 1, "no free interior tile for the hostile defender");
                defenderTile = interior[1];
                pool = GroupStartPool(startKind);
            }
            // A held Swordsman keeps the ladder intact (Spearmen push ladders).
            int defender = SpawnRegressionActor(enemy, defenderTile, eChimps.CHIMP_TYPE_SWORDSMAN);
            uint defenderGlobal = ReadRegressionActorIdentity(defender);
            var actors = SpawnGroupActors(composition, pool, options.Contains("excluded-first"));
            var capable = actors.Where(actor => actor.Capable).ToList();
            var excluded = actors.Where(actor => !actor.Capable).ToList();
            var cursor = (File: 0, Image: 0, Command: 0, Detail: 0);
            var problems = new List<string>();
            long result = 0;
            int delivered = 0;
            uint health = 0, endHealth = 0;
            bool finished = false;
            Action<int> observe = _ => ObserveGroupActors(actors, null);
            var time = GameTimeManagerAPI.Instance;
            try
            {
                foreach (Wait wait in HoldRegressionDefender(defender, defenderTile)) yield return wait;
                lock (WorldActions.Engine()) SetGroupDefenderHealth(defender, defenderGlobal, 100000);
                health = ReadRegressionUnitHealth(defender);
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                if (excluded.Count > 0)
                {
                    lock (WorldActions.Engine())
                        foreach (var actor in excluded) MoveRegressionActor(actor.Id, actor.Rally);
                    yield return new Until("excluded members hold their own live Move before the attack", () =>
                        excluded.All(actor => ReadRegressionOrder(actor.Id, actor.Global).Target == actor.Rally));
                    foreach (var actor in excluded) actor.Before = ReadRegressionOrder(actor.Id, actor.Global);
                }
                AcceptLog.Info($"PATHFINDING_GROUP_EDGE_ATTACK_SETUP case={label} defender={defender}/{defenderGlobal}@{defenderTile} hp={health} " +
                    $"tribe={tribe} leader={GameTribeManagerAPI.Instance.GetLeaderUnitId(tribe)} members={DescribeGroupActors(actors)}");
                time.OnTick += observe;
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase != EventHookPhase.Post || args.TribeId != tribe || args.AICommand != TribeAICommand.AttackUnit ||
                        args.TargetValue1 != defender || args.TargetValue2 != unchecked((int)defenderGlobal)) return;
                    result = args.ReturnValue;
                    Interlocked.Exchange(ref delivered, 1);
                }))
                {
                    foreach (Wait wait in RegressionClick(defenderTile, () => GamePlayerManagerAPI.Instance.GetHoveredUnitId() == defender,
                        actual => cursor = actual, defender, missUnitPickAfterPress: options.Contains("pick-miss"))) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("native AttackUnit posted for the defender", () =>
                        Volatile.Read(ref delivered) != 0 || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 60);
                    int settle = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("member orders settled after the click", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= settle + 8);
                    var ordered = capable.Where(actor => ReadRegressionOrder(actor.Id, actor.Global).AIOrder == (int)TribeAICommand.AttackUnit).ToList();
                    foreach (var actor in excluded)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || after.ContextTarget != actor.Before.ContextTarget)
                            problems.Add($"excluded {actor.Id} order changed {actor.Before} -> {after}");
                    }
                    int lastLog = clickTick;
                    yield return new Until("the capable members reached the defender and damaged it", () =>
                    {
                        int now = Volatile.Read(ref FrameworkPlugin.Ticks);
                        if (now - lastLog >= 500)
                        {
                            lastLog = now;
                            AcceptLog.Info($"PATHFINDING_GROUP_EDGE_PROGRESS case={label} tick={now - clickTick} defenderHp={ReadRegressionUnitHealth(defender)} {DescribeGroupActors(capable)}");
                        }
                        if (Volatile.Read(ref delivered) == 0) return true;
                        return ReadRegressionUnitHealth(defender) < health || now >= clickTick + 9000;
                    });
                    endHealth = ReadRegressionUnitHealth(defender);
                    if (!(cursor.File == 0x6B && cursor.Image == 0x20 && cursor.Command == 9 && cursor.Detail > 0))
                        problems.Add($"cursor {cursor} offers no attack on the defender");
                    if (delivered == 0 || result != 1) problems.Add($"AttackUnit delivered={delivered} result={result}");
                    if (ordered.Count != capable.Count) problems.Add($"capable members with AttackUnit order {ordered.Count}/{capable.Count}");
                    if (endHealth >= health) problems.Add($"defender health unchanged {health}->{endHealth}");
                    if (requireLadder)
                    {
                        var noClimb = capable.Where(actor => actor.Type != eChimps.CHIMP_TYPE_ARAB_ASSASIN && actor.Climbed == 0).Select(actor => actor.Id).ToList();
                        if (noClimb.Count > 0) problems.Add($"members without a recorded ladder climb: [{string.Join(",", noClimb)}]");
                    }
                    foreach (var actor in excluded)
                    {
                        var after = ReadRegressionOrder(actor.Id, actor.Global);
                        if (after.Target != actor.Before.Target || after.AIOrder != actor.Before.AIOrder || IsOnWall(actor.Id) || IsInsideWall(actor.Id))
                            problems.Add($"excluded {actor.Id} final order or position changed {actor.Before} -> {after}");
                    }
                    finished = true;
                    Runner.Require(problems.Count == 0, $"{label}: " + string.Join("; ", problems));
                }
            }
            finally
            {
                time.OnTick -= observe;
                AcceptLog.Info($"PATHFINDING_GROUP_EDGE_ATTACK_RESULT case={label} finished={finished} pass={finished && problems.Count == 0} cursor={cursor} " +
                    $"defender={defender}/{defenderGlobal} hp={health}->{endHealth} result={result} problems=[{string.Join("; ", problems)}] " +
                    $"members={DescribeGroupActors(actors)}");
                foreach (var actor in actors) RemoveRegressionActor(actor.Id, actor.Global);
                RemoveRegressionActor(defender, defenderGlobal);
            }
            foreach (Wait wait in RemoveGroupActors(actors)) yield return wait;
            yield return new Until("the defender retired and released its tile", () =>
            {
                lock (WorldActions.Engine()) return RegressionIdentityRemoved(defender, defenderGlobal) && UnitIdAtRegressionTile(defenderTile) == 0;
            });
        }
    }
}
