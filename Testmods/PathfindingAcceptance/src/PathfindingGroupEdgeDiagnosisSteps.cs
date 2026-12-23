using APIShared;
using CrusaderDE;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace InGameTestFramework
{
    // Follow-ups of run 023 (SP-pathfinding-group-edges):
    // - DamagedCrest: a damaged but standing crest tile as Move target. GRP-01 reference: every member type alone,
    //   then the group on the same tile; the group must be the union of the single results. Vanilla's own verdict
    //   (Move, wall attack or blocked) is only logged.
    // - AssassinSlotDiagnosis: a pure Assassin group got one G18 marker for three movers. Logs per Assassin the
    //   requested end tile (+0xE8, r_TargetTilePositionX2/Y2), marker, plan and climb state after the click, and the
    //   Pathfinding admission batch (G18 slot decision) as the member's UnitMoveHere sees it; single-Assassin controls
    //   on the neighbouring crest tiles show whether those slots are reachable alone. Pathfinding is only read.
    internal static partial class PathfindingHoverSteps
    {
        private static (int X, int Y) edgeDamagedTile;

        private sealed class EdgeClickResult
        {
            internal (int File, int Image, int Command, int Detail) Cursor;
            internal readonly List<(eChimps Type, string Outcome)> Members = new List<(eChimps, string)>();
            internal int AttackAccepted;
            internal bool AnyMove => Members.Any(member => member.Outcome == "move");
            public override string ToString() =>
                $"cursor={Cursor} attackAccepted={AttackAccepted} members=[{string.Join(" ", Members.Select(m => $"{m.Type}:{m.Outcome}"))}]";
        }

        private static bool IsEdgeWallAttack(TribeAICommand command) =>
            command == TribeAICommand.AttackWallTileId || command == TribeAICommand.Unknown35;

        // args: [row offset from the ring centre, default 3] [composition, default 2xMACEMAN+1xSPEARMAN+1xKNIGHT]
        // Must run after every case that needs an undamaged ring (the damaged tile stays for the rest of the match).
        private static IEnumerable<Wait> EdgeDamagedCrest(Step step)
        {
            int offset = step.Int(0, 3);
            var types = ParseGroupComposition(step.Arg(1, "2xMACEMAN+1xSPEARMAN+1xKNIGHT")).Select(member => member.Type).ToList();
            Runner.Require(offset != 0 && offset != 1, "the damaged tile must be neither the ladder row nor the shared crest target");
            foreach (Wait wait in EdgeRequireIntactRing()) yield return wait;
            var target = (X: west, Y: wallCenter.Y + offset);
            var tiles = GameTileManagerAPI.Instance;
            int tileId;
            string before;
            (int X, int Y) attackStart;
            lock (WorldActions.Engine())
            {
                Runner.Require(IsStressWall(tiles, target.X, target.Y), $"{target} is not a hostile ring wall");
                tileId = tiles.GetTileId(target.X, target.Y);
                before = DescribeRegressionCursorTile(tileId);
                attackStart = GroupStartPool("dry").First();
            }
            // Damage the tile with a real wall attack and stop at the first damage step, so the wall still stands.
            int attacker = SpawnRegressionActor(owner, attackStart, eChimps.CHIMP_TYPE_MACEMAN);
            uint attackerGlobal = ReadRegressionActorIdentity(attacker);
            try
            {
                yield return new Until("the damaging Maceman is live", () => IsAlive(attacker));
                lock (WorldActions.Engine())
                    Runner.Require(GameTribeManagerAPI.Instance.IssueTargettedCommand(EnsureRegressionTribe(owner, attacker),
                        TribeAICommand.AttackWallTileId, tileId, 0), "native AttackWallTileId rejected the damaging attack");
                int start = Volatile.Read(ref FrameworkPlugin.Ticks);
                yield return new Until($"wall {target} took its first damage", () =>
                {
                    Runner.Require(Volatile.Read(ref FrameworkPlugin.Ticks) < start + 4000, $"wall {target} took no damage within 4000 ticks");
                    lock (WorldActions.Engine()) return EdgeDamage(tileId) != 0;
                });
            }
            finally { RemoveRegressionActor(attacker, attackerGlobal); }
            foreach (Wait wait in MatrixAwaitRemoved((attacker, attackerGlobal))) yield return wait;
            lock (WorldActions.Engine())
            {
                Runner.Require(IsStressWall(tiles, target.X, target.Y), $"precondition: the damaging attack destroyed {target}");
                edgeDamagedTile = target;
                AcceptLog.Info($"PATHFINDING_GROUP_EDGE_DAMAGED_TILE tile={target} damage={EdgeDamage(tileId)} before={before} " +
                    $"after={DescribeRegressionCursorTile(tileId)} ladderRow={wallCenter.Y}");
            }

            var singles = new Dictionary<eChimps, EdgeClickResult>();
            foreach (var type in types.Distinct())
            {
                EdgeClickResult single = null;
                foreach (Wait wait in EdgeClickDamaged(new List<eChimps> { type }, target, tileId, result => single = result)) yield return wait;
                singles[type] = single;
                AcceptLog.Info($"PATHFINDING_GROUP_EDGE_DAMAGED_SINGLE type={type} {single}");
            }
            EdgeClickResult group = null;
            foreach (Wait wait in EdgeClickDamaged(types, target, tileId, result => group = result)) yield return wait;

            // GRP-01: a member type moves in the group iff it moves alone; Move wins over Attack (BEF-07).
            var problems = new List<string>();
            bool anyMove = singles.Values.Any(single => single.AnyMove);
            bool anyAttack = singles.Values.Any(single => single.AttackAccepted > 0);
            if (anyMove)
            {
                if (!IsKeepMoveFeedback(group.Cursor)) problems.Add($"group cursor {group.Cursor} is not Move although a single member moves");
                if (group.AttackAccepted > 0) problems.Add("the group click attacked although a single member moves");
                foreach (var member in group.Members)
                {
                    bool expected = singles[member.Type].AnyMove;
                    if (expected != (member.Outcome == "move")) problems.Add($"{member.Type} in the group: {member.Outcome}, alone: {singles[member.Type]}");
                    if (!expected && member.Outcome != "unchanged") problems.Add($"{member.Type} is excluded but its order changed ({member.Outcome})");
                }
            }
            else if (anyAttack)
            {
                if (!(group.Cursor.File == 0x6B && group.Cursor.Image == 0x20 && group.Cursor.Command == 9 && group.Cursor.Detail > 0))
                    problems.Add($"group cursor {group.Cursor} is not the attack cursor although a single member attacks");
                if (group.AttackAccepted == 0) problems.Add("the group click accepted no wall attack although a single member does");
            }
            else
            {
                if (!IsBlockedFeedback(group.Cursor)) problems.Add($"group cursor {group.Cursor} is not blocked although every single click is");
                if (group.Members.Any(member => member.Outcome != "unchanged")) problems.Add("a refused group member changed its order");
            }
            AcceptLog.Info($"PATHFINDING_GROUP_EDGE_DAMAGED_RESULT tile={target} vanilla=[{string.Join("; ", singles.Select(pair => $"{pair.Key}: {pair.Value}"))}] " +
                $"group={group} pass={problems.Count == 0} problems=[{string.Join("; ", problems)}]");
            Runner.Require(problems.Count == 0, string.Join("; ", problems));
        }

        private static unsafe byte EdgeDamage(int tileId) => GameTileManagerAPI.Instance.GetDamageLayer()[tileId];

        // One click on the damaged tile with the given members (dry approach, idle). Outcome per member:
        // move (accepted Move onto the wall surface near the tile), attack (wall attack order), unchanged, other.
        private static IEnumerable<Wait> EdgeClickDamaged(List<eChimps> types, (int X, int Y) target, int tileId, Action<EdgeClickResult> record)
        {
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine()) pool = GroupStartPool("dry");
            Runner.Require(pool.Count >= types.Count, "the dry approach has too few free tiles");
            var actors = new List<(int Id, uint Global, eChimps Type)>();
            var result = new EdgeClickResult();
            var moved = new HashSet<int>();
            int clicked = 0;
            try
            {
                for (int i = 0; i < types.Count; i++)
                {
                    int id = SpawnRegressionActor(owner, pool[i], types[i]);
                    actors.Add((id, ReadRegressionActorIdentity(id), types[i]));
                }
                foreach (Wait wait in SelectRegressionActors(actors.Select(actor => actor.Id).ToArray())) yield return wait;
                int tribe = RegressionTribe(actors[0].Id);
                var before = actors.Select(actor => ReadRegressionOrder(actor.Id, actor.Global)).ToArray();
                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.ReturnValue == 1 && Volatile.Read(ref clicked) != 0 &&
                        Math.Max(Math.Abs(args.TileX - target.X), Math.Abs(args.TileY - target.Y)) <= 2 &&
                        IsStressWall(GameTileManagerAPI.Instance, args.TileX, args.TileY))
                        lock (moved) moved.Add(args.UnitId);
                }))
                using (TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(args =>
                {
                    if (args.Phase == EventHookPhase.Post && args.TribeId == tribe && args.ReturnValue == 1 && Volatile.Read(ref clicked) != 0 &&
                        IsEdgeWallAttack(args.AICommand)) Interlocked.Increment(ref result.AttackAccepted);
                }))
                {
                    Interlocked.Exchange(ref clicked, 1);
                    foreach (Wait wait in RegressionClick(target, () => CursorMatchesTile(target) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0,
                        actual => result.Cursor = actual)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the damaged-tile click settled", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 20);
                }
                for (int i = 0; i < actors.Count; i++)
                {
                    var after = ReadRegressionOrder(actors[i].Id, actors[i].Global);
                    bool move;
                    lock (moved) move = moved.Contains(actors[i].Id);
                    string outcome = move ? "move"
                        : IsEdgeWallAttack((TribeAICommand)after.AIOrder) && after.AIOrder != before[i].AIOrder ? "attack"
                        : after.AIOrder == before[i].AIOrder && after.Target == before[i].Target ? "unchanged" : $"other({after.AIOrder}@{after.Target})";
                    result.Members.Add((actors[i].Type, outcome));
                }
                AcceptLog.Info($"PATHFINDING_GROUP_EDGE_DAMAGED_CLICK members={actors.Count} {result} damage={EdgeDamage(tileId)} " +
                    $"actors=[{string.Join(" | ", actors.Select(actor => DescribeRegressionActor(actor.Id)))}]");
                record(result);
            }
            finally { ReleaseRegressionActors(actors.Select(actor => (actor.Id, actor.Global)).ToArray()); }
            foreach (Wait wait in MatrixAwaitRemoved(actors.Select(actor => (actor.Id, actor.Global)).ToArray())) yield return wait;
        }

        // ---------------------------------------------------------------------------------------------------------
        // args: [Assassin count, default 3]. Diagnosis only: passes when the fixture works; the log decides.
        private static IEnumerable<Wait> EdgeAssassinSlotDiagnosis(Step step)
        {
            int count = step.Int(0, 3);
            foreach (Wait wait in EdgeRequireIntactRing()) yield return wait;
            GroupTarget target;
            List<(int X, int Y)> pool;
            lock (WorldActions.Engine())
            {
                target = ResolveGroupTarget("crest");
                pool = GroupStartPool("dry");
            }
            var ids = new List<(int Id, uint Global)>();
            var dispatch = new List<string>();
            int clicked = 0;
            try
            {
                for (int i = 0; i < count; i++)
                {
                    int id = SpawnRegressionActor(owner, pool[i], eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                    ids.Add((id, ReadRegressionActorIdentity(id)));
                }
                foreach (Wait wait in SelectRegressionActors(ids.Select(actor => actor.Id).ToArray())) yield return wait;
                var members = new HashSet<int>(ids.Select(actor => actor.Id));
                // UnitMoveHere runs on the simulation thread inside the group dispatch, where Pathfinding's
                // [ThreadStatic] admission batch of this command is current.
                using (UnitR3EventHooks.OnUnitMoveHere.Observable.Subscribe(args =>
                {
                    if (Volatile.Read(ref clicked) == 0 || !members.Contains(args.UnitId)) return;
                    string line = AcceptLog.Stamp($"{args.Phase} unit={args.UnitId} tile=({args.TileX},{args.TileY}) result={args.ReturnValue} " +
                        $"skip={args.SkipOriginalFunction} {DescribeEdgeAdmission(args.UnitId)}");
                    lock (dispatch) dispatch.Add(line);
                }))
                {
                    Interlocked.Exchange(ref clicked, 1);
                    (int File, int Image, int Command, int Detail) cursor = default;
                    foreach (Wait wait in RegressionClick(target.Tile, target.Hover, actual => cursor = actual)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the Assassin dispatch settled", () => Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 10);
                    Interlocked.Exchange(ref clicked, 0);
                    string[] seen;
                    lock (dispatch) seen = dispatch.ToArray();
                    AcceptLog.Info($"PATHFINDING_GROUP_EDGE_ASSASSIN_DIAG_CLICK target={target.Tile} cursor={cursor} dispatchEvents={seen.Length}");
                    foreach (string line in seen) AcceptLog.Info("PATHFINDING_GROUP_EDGE_ASSASSIN_DIAG_DISPATCH " + line);
                    foreach (var actor in ids) AcceptLog.Info("PATHFINDING_GROUP_EDGE_ASSASSIN_DIAG_UNIT phase=after-click " + DescribeEdgeAssassin(actor.Id, actor.Global));
                    yield return new Until("the Assassins stopped or the observation ended", () =>
                        ids.All(actor => { var o = ReadRegressionOrder(actor.Id, actor.Global); return o.PlanIndex >= o.PlanLength && o.Position == o.Target; }) ||
                        Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 3000);
                    var finals = ids.Select(actor => PathfindingShiftOrders.Tile(actor.Id)).ToList();
                    foreach (var actor in ids) AcceptLog.Info("PATHFINDING_GROUP_EDGE_ASSASSIN_DIAG_UNIT phase=final " + DescribeEdgeAssassin(actor.Id, actor.Global));
                    AcceptLog.Info($"PATHFINDING_GROUP_EDGE_ASSASSIN_DIAG_RESULT finalTiles=[{string.Join(" ", finals)}] distinct={finals.Distinct().Count()}/{ids.Count}");
                }
            }
            finally { ReleaseRegressionActors(ids.ToArray()); }
            foreach (Wait wait in MatrixAwaitRemoved(ids.ToArray())) yield return wait;

            // Controls: one Assassin alone onto each neighbouring crest tile (the candidate G18 slots of the click).
            foreach (var neighbour in new[] { (X: west, Y: wallCenter.Y + 2), (X: west, Y: wallCenter.Y) })
            {
                bool wall;
                lock (WorldActions.Engine()) wall = IsStressWall(GameTileManagerAPI.Instance, neighbour.X, neighbour.Y);
                if (!wall) { AcceptLog.Info($"PATHFINDING_GROUP_EDGE_ASSASSIN_DIAG_CONTROL tile={neighbour} skipped=not-a-wall"); continue; }
                int id = SpawnRegressionActor(owner, pool[0], eChimps.CHIMP_TYPE_ARAB_ASSASIN);
                uint global = ReadRegressionActorIdentity(id);
                var climbed = new List<string>();
                Action<int> observe = _ => { if (EdgeIsLadderClimbing(id, global)) lock (climbed) if (climbed.Count == 0) climbed.Add("ladder"); };
                var time = GameTimeManagerAPI.Instance;
                try
                {
                    foreach (Wait wait in SelectRegressionActors(new[] { id })) yield return wait;
                    time.OnTick += observe;
                    (int File, int Image, int Command, int Detail) cursor = default;
                    var tile = neighbour;
                    foreach (Wait wait in RegressionClick(tile, () => CursorMatchesTile(tile) && GamePlayerManagerAPI.Instance.GetHoveredBuildingId() == 0,
                        actual => cursor = actual)) yield return wait;
                    int clickTick = Volatile.Read(ref FrameworkPlugin.Ticks);
                    yield return new Until("the control Assassin arrived or the observation ended", () =>
                        PathfindingShiftOrders.Tile(id) == tile || Volatile.Read(ref FrameworkPlugin.Ticks) >= clickTick + 2000);
                    AcceptLog.Info($"PATHFINDING_GROUP_EDGE_ASSASSIN_DIAG_CONTROL tile={tile} cursor={cursor} arrived={PathfindingShiftOrders.Tile(id) == tile} " +
                        $"ladder={climbed.Count > 0} {DescribeEdgeAssassin(id, global)}");
                }
                finally
                {
                    time.OnTick -= observe;
                    ReleaseRegressionActors((id, global));
                }
                foreach (Wait wait in MatrixAwaitRemoved((id, global))) yield return wait;
            }
        }

        private static unsafe bool EdgeIsLadderClimbing(int id, uint global) =>
            UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null && unit->r_GlobalId == global &&
            SlotlessLadderState.TryGetClimb(unit, out _);

        private static unsafe string DescribeEdgeAssassin(int id, uint global)
        {
            lock (WorldActions.Engine())
            {
                if (!UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || unit->r_GlobalId != global) return $"{id}/{global} removed";
                return $"{id}/{global} tile=({unit->r_CurrentTilePositionX},{unit->r_CurrentTilePositionY}) height={unit->r_HeightElevation} " +
                    $"requested=({unit->r_TargetTilePositionX2},{unit->r_TargetTilePositionY2}) current=({unit->r_TargetTilePositionX},{unit->r_TargetTilePositionY}) " +
                    $"marker=({unit->r_AttackMoveToTargetTileX},{unit->r_AttackMoveToTargetTileY}) plan={unit->r_CurrentPathPlanIndex}/{unit->r_PathPlanLength} " +
                    $"ai={unit->r_AIState} connection={unit->r_InterestingTodo1} portal={unit->r_SelectedConnectionRecordId}/{unit->r_SelectedConnectionRecordGlobalId} " +
                    $"order={unit->r_AI_LastIssuedTribeCommand}";
            }
        }

        private static FieldInfo edgeAdmissionField;

        // Read-only view of UnitCommandPathRuntime.manualAdmission ([ThreadStatic], simulation thread) for one member.
        private static string DescribeEdgeAdmission(int unitId)
        {
            try
            {
                const BindingFlags any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                edgeAdmissionField ??= GameSteps.FindType("Pathfinding.UnitCommands.UnitCommandPathRuntime")?.GetField("manualAdmission", any);
                if (edgeAdmissionField == null) return "admission=unavailable";
                object batch = edgeAdmissionField.GetValue(null);
                if (batch == null) return "admission=none";
                Type type = batch.GetType();
                object Read(string name) => type.GetField(name, any)?.GetValue(batch) ?? type.GetProperty(name, any)?.GetValue(batch, null);
                int count = (int)Read("Count");
                string member = "absent";
                if (Read("Members") is Array members)
                    for (int i = 0; i < count && i < members.Length; i++)
                    {
                        object entry = members.GetValue(i);
                        Type entryType = entry.GetType();
                        object Field(string name) => entryType.GetField(name, any)?.GetValue(entry);
                        if ((int)Field("Id") != unitId) continue;
                        member = $"decision={Field("Decision")} reason={Field("Reason")} hasDestination={Field("HasDestination")} " +
                            $"destination=({Field("DestinationX")},{Field("DestinationY")})";
                        break;
                    }
                string climbers = Read("AssassinClimbers") is IEnumerable set ? string.Join(",", set.Cast<object>()) : "none";
                bool slotless = (bool)(type.GetMethod("HasSlotlessRoute", any)?.Invoke(batch, new object[] { unitId }) ?? false);
                return $"admission=[tribe={Read("Tribe")} click=({Read("X")},{Read("Y")}) count={count} reachable={Read("Reachable")} " +
                    $"excluded={Read("Excluded")} dispatch={Read("RequiresMemberDispatch")} slots={Read("DefaultSlotsPrepared")} " +
                    $"exact={Read("ExactDestinations")} common={Read("CommonEntered")} climbers=[{climbers}] slotlessRoute={slotless} member=[{member}]]";
            }
            catch (Exception error) { return "admission-error " + error.GetType().Name + ": " + error.Message; }
        }
    }
}
