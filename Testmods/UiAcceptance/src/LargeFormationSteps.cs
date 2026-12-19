using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using APIShared.Multiplayer;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private static ResyncState<long> formationProbe;
        private static int formationStarts, formationRepairs;
        private const int LostIndex = 99;
        private const int MarchLoss = 100;
        internal static IEnumerable<Wait> ArmFormationRepair(Step step)
        {
            formationProbe = ResyncState.Counter(19);
            Runner.Require(MultiplayerResync.TryRegister(UiAcceptancePlugin.Guid,"formation-probe",1,
                formationProbe,out _,out string reason),reason);
            Runner.Require(MultiplayerResync.TryRegisterRebuild(UiAcceptancePlugin.Guid,"formation-observe",
                ()=>formationStarts++,()=>formationRepairs++,out reason),reason);
            yield break;
        }

        internal static IEnumerable<Wait> CheckFormationRepair(Step step)
        {
            yield return new Until("one repair",()=>formationRepairs>0);
            int completed = -1;
            yield return new Until("80 ticks after repair", () =>
            {
                if (!APIShared.Simulation.SimulationClock.TryGetCurrentTick(UiAcceptancePlugin.LastContext, out int tick)) return false;
                if (completed < 0) completed = tick;
                return tick >= completed + 80;
            });
            lock (Member(largeRuntime,"speechEngineLock"))
            {
                Runner.Require(formationStarts==1 && formationRepairs==1 && formationProbe.Value==19,"incomplete repair");
                // ClearRepairPreview clears diagnostic history but retains operation numbers.
                Runner.Require(((IDictionary)Member(largeRuntime,"supportHistory")).Count==0,"command replay after repair");
                var operations = (IDictionary)Member(largeRuntime,"lastFormationOperations");
                foreach (var group in largeGroups)
                    Runner.Require((int)operations[group.Owner]==1,"operation sequence changed after repair");
                AcceptLog.Info("RULE_REPAIR restored without replay");
            }
        }

        internal static IEnumerable<Wait> CheckFormationReload(Step step)
        {
            var runtime = FormationRuntime();
            lock (Member(runtime,"speechEngineLock"))
                Runner.Require(((IDictionary)Member(runtime,"supportHistory")).Count==0,"formation replayed on load");
            yield break;
        }

        private static int LargeCount;
        private static bool DenseOrder => LargeCount == 648;
        private sealed class LargeGroup
        {
            internal int Owner, Tribe;
            internal readonly Dictionary<int, int> PreviousTargets = new Dictionary<int, int>();
            internal readonly List<(int id, uint global, int x, int y)> Rows = new List<(int, uint, int, int)>();
        }
        private static LargeGroup[] largeGroups;
        private static volatile string largeFailure;
        private static volatile bool largeChecked;
        private static object largeRuntime;
        private static int largeLast;

        internal static void ArmLarge(bool dense)
        {
            LargeCount = RulePilot ? 17 : dense ? 648 : 267;
            largeLast = 0;
            largeFailure = null;
            largeChecked = false;
            largeGroups = new[] { new LargeGroup { Owner = 1 }, new LargeGroup { Owner = 2 } };
            largeRuntime = FormationRuntime();
            GameTimeManagerAPI.Instance.OnTick += LargeTick;
        }

        internal static void StopLarge()
        {
            if (largeRuntime == null) return;
            GameTimeManagerAPI.Instance.OnTick -= LargeTick;
            largeRuntime = null;
            largeGroups = null;
        }

        private static void LargeTick(int ignored)
        {
            if (largeFailure != null || largeChecked || largeRuntime == null) return;
            try
            {
                var ctx = UiAcceptancePlugin.LastContext;
                if (ctx == null || ctx.IsSave || !ctx.Mode.IsRealMultiplayer ||
                    !APIShared.Simulation.SimulationClock.TryGetCurrentTick(ctx, out int tick) || tick <= largeLast) return;
                largeLast = tick;
                if (tick == 80) SpawnLarge();
                if (tick == 95)
                foreach (var group in largeGroups)
                {
                    for (int i = 0; i < group.Rows.Count; i++)
                    {
                        var r = group.Rows[i];
                        group.Rows[i] = (r.id, WallUnitGlobalId(r.id), r.x, r.y);
                        if (RulePilot && i == 16) continue;
                        if (i == 0) group.Tribe = EnsureRegressionTribe(group.Owner, r.id);
                        else Runner.Require(GameTribeManagerAPI.Instance.AssignUnit(group.Tribe, r.id), "assignment failed at " + i);
                        if (DenseOrder && group.Owner == 1 && (i == 0 || i == 119 || i == 266 || i == 647))
                            MeasureFormation(group, i+1);
                    }
                }
                if (RulePilot) { RulePilotTick(tick); return; }
                if (tick == 110) foreach (var group in largeGroups) IssueLarge(group);
                if (tick == 140 && formationProbe != null)
                {
                    foreach (var group in largeGroups)
                    {
                        CheckHistory(group,1);
                        var lost = group.Rows[MarchLoss];
                        DeleteWallActor(lost.id,lost.global);
                    }
                    if (Runner.Active.Role=="client") formationProbe.Value=23;
                }
                if (tick == 180)
                {
                    foreach (var group in largeGroups) VerifyLarge(group);
                    largeChecked = true;
                }
            }
            catch (Exception ex) { largeFailure = ex.ToString(); AcceptLog.Info("LARGE_ERROR " + ex); }
        }

        private static unsafe void SpawnLarge()
        {
            var api = GameTileManagerAPI.Instance;
            var origins = new List<(int x, int y)>();
            // Separate the two connected rectangles so simultaneous orders cannot compete for slots.
            for (int y = 40; y < 760; y += 4)
            for (int x = 40; x < 760; x += 4)
            {
                if (origins.Any(o => Math.Abs(o.x - x) < 46 && Math.Abs(o.y - y) < 25)) continue;
                if (!IsFreeGround(x, y) || !IsFreeGround(x + 38, y + 17)) continue;
                int pcl = api.GetPathConnectionLayer()[api.GetTileId(x, y)];
                if (pcl <= 0) continue;
                int j = 0;
                for (; j < 39 * 18; j++)
                {
                    int tx = x + j % 39, ty = y + j / 39;
                    if (!IsFreeGround(tx, ty) || api.GetPathConnectionLayer()[api.GetTileId(tx, ty)] != pcl) break;
                }
                if (j != 39 * 18) continue;
                origins.Add((x, y));
                if (origins.Count == largeGroups.Length) goto Found;
            }
            throw new StepFailure("no connected formation rectangles");

        Found:
            // The dense case reserves both rectangles exclusively for destinations.
            // Allocate nearby starting tiles on the same connection layer.
            var starts = new List<(int x, int y)>[2];
            var used = new HashSet<int>();
            for (int n = 0; n < 2; n++)
            {
                var o = origins[n];
                starts[n] = new List<(int, int)>();
                if (!DenseOrder)
                {
                    for (int i = 0; i < LargeCount; i++) starts[n].Add((o.x + i % 17, o.y + i / 17));
                    continue;
                }
                int layer = api.GetPathConnectionLayer()[api.GetTileId(o.x, o.y)];
                for (int radius = 20; radius <= 80 && starts[n].Count < LargeCount; radius++)
                for (int dy = -radius; dy <= radius && starts[n].Count < LargeCount; dy++)
                for (int dx = -radius; dx <= radius && starts[n].Count < LargeCount; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;
                    int x = o.x + 18 + dx, y = o.y + 9 + dy;
                    if ((uint)x >= 800 || (uint)y >= 800 ||
                        origins.Any(r => x >= r.x - 1 && x <= r.x + 39 && y >= r.y - 1 && y <= r.y + 18) ||
                        !IsFreeGround(x, y)) continue;
                    int tile = api.GetTileId(x, y);
                    if (api.GetPathConnectionLayer()[tile] == layer && used.Add(tile)) starts[n].Add((x, y));
                }
                Runner.Require(starts[n].Count == LargeCount, "insufficient connected spawn tiles");
            }
            int batch = DenseOrder ? 4 : 1;
            for (int i = 0; i < LargeCount; i += batch)
            foreach (var group in largeGroups)
            for (int j = 0; j < batch; j++)
            {
                int id = SpawnRegressionActor(group.Owner, starts[group.Owner - 1][i + j], RulePilot && i % 3 == 0 ? eChimps.CHIMP_TYPE_ARCHER : eChimps.CHIMP_TYPE_MACEMAN);
                group.Rows.Add((id, 0u, 0, 0));
            }
            foreach (var group in largeGroups)
            {
                var o = origins[group.Owner - 1];
                group.Rows.Sort((a, b) => a.id.CompareTo(b.id));
                for (int i = 0; i < LargeCount; i++)
                {
                    int slot = i * 137 % LargeCount;
                    int width = DenseOrder ? 36 : 17;
                    group.Rows[i] = (group.Rows[i].id, 0u, o.x + (DenseOrder ? 0 : 21) + slot % width,
                        o.y + (DenseOrder ? 0 : 1) + slot / width);
                }
                AcceptLog.Info($"LARGE_SPAWN owner={group.Owner} origin={o} count={group.Rows.Count}");
            }
        }

        private static object DragFor(LargeGroup group, int x, int y, int kind, int width, int depth, int placement)
        {
            var rt = largeRuntime.GetType();
            Type TypeOf(string name) => rt.Assembly.GetType("Pathfinding.UnitCommands." + name, true);
            object Create(string name, params object[] args) => Activator.CreateInstance(AccessTools.Inner(rt, name),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, args, null);
            var units = RosterForPilot(group.Tribe);
            var selection = Array.CreateInstance(AccessTools.Inner(rt, "SelectionIdentity"), units.Length);
            for (int i = 0; i < units.Length; i++)
            {
                object unit = units.GetValue(i);
                selection.SetValue(Create("SelectionIdentity", Member(unit,"UnitId"), Member(unit,"GlobalId"),
                    Member(unit,"UnitType"), group.Owner == 1 ? x-1 : x, group.Owner == 1 ? y : y-1), i);
            }
            var aspect = AccessTools.Method(TypeOf("FormationAspectRatio"), "Create").Invoke(null, new object[] { width, depth });
            var drag = Create("ActiveDrag", 1, group.Tribe, Create("GroundTarget", x, y), selection,
                Enum.ToObject(TypeOf("FormationKind"), kind), 1, Enum.ToObject(TypeOf("RangedPlacementMode"),placement), aspect);
            AccessTools.Field(drag.GetType(),"PlayerId").SetValue(drag, group.Owner);
            AccessTools.Field(drag.GetType(),"MapEpoch").SetValue(drag, Member(Member(largeRuntime,"commandRuntime"), "mapEpoch"));
            return drag;
        }

        private static object ReleaseRules(object drag)
        {
            var rt = largeRuntime.GetType();
            object[] args = { drag, null };
            Runner.Require((bool)AccessTools.Method(rt, "TryCreatePacket").Invoke(largeRuntime,args) &&
                (bool)AccessTools.Method(rt, "ConfirmReleaseGroup").Invoke(largeRuntime,args), "group release failed");
            return args[1];
        }

        private static void MeasureFormation(LargeGroup group, int count)
        {
            var rt = largeRuntime.GetType();
            lock (Member(largeRuntime,"speechEngineLock"))
            for (int repeat = 0; repeat < 7; repeat++)
            {
                int x = group.Rows[0].x + 17 + repeat%2, y = group.Rows[0].y + 8;
                object drag = DragFor(group,x,y,1,2,1,0);
                int gcBefore = GC.CollectionCount(0);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                AccessTools.Method(rt,"CapturePreviewAdmission").Invoke(largeRuntime,new[]{drag});
                var units = (Array)Member(drag,"PreviewUnits");
                Runner.Require(units.Length == count, "benchmark admission " + units.Length);
                var geometry = Member(drag,"Geometry");
                object[] build = { null,group.Tribe,x,y,Member(drag,"Kind"),1,Member(geometry,"Direction"),Member(drag,"Rows"),
                    Member(drag,"PlacementMode"),units,false,null };
                var slots = (Array)AccessTools.Method(rt,"PlanFormation").Invoke(largeRuntime,build);
                long preview = sw.ElapsedTicks;
                int gcPreview = GC.CollectionCount(0);
                Runner.Require(slots.Length == count,"incomplete benchmark");
                sw.Restart();
                object packet = ReleaseRules(drag);
                var serialize = AccessTools.Method(typeof(GameNetworkAPI),"Serialize").MakeGenericMethod(packet.GetType());
                int bytes = ((byte[])serialize.Invoke(null, new[]{packet})).Length + 2;
                long release = sw.ElapsedTicks;
                int gcRelease = GC.CollectionCount(0);
                sw.Restart();
                bool ok = (bool)AccessTools.Method(rt,"ApplyPacket").Invoke(largeRuntime,new[]{packet,"measurement"});
                long apply = sw.ElapsedTicks;
                Runner.Require(ok,"benchmark refused");
                double ms = 1000.0/System.Diagnostics.Stopwatch.Frequency;
                AcceptLog.Info($"RULE_BENCH n={count} rep={repeat} preview={preview*ms:F3} release={release*ms:F3} apply={apply*ms:F3} bytes={bytes} packets=1 gc={gcPreview-gcBefore}/{gcRelease-gcPreview}/{GC.CollectionCount(0)-gcRelease}");
            }
        }

        private static void IssueLarge(LargeGroup group)
        {
            if (GamePlayerManagerAPI.Instance.GetLocalPlayerId() == group.Owner)
            {
                var origin = group.Rows[0];
                SendFormation(group, origin.x + (DenseOrder ? 17 : 8), origin.y + 8, 1, DenseOrder ? 2 : 1, 1, 0);
            }
            // The final timing sample may already have ordered some identical destinations.
            // Capture before the synchronized Chore, separately from the counted network order.
            if (DenseOrder)
                foreach (var row in group.Rows)
                {
                    var previous = ReadRegressionOrder(row.id, row.global).Target;
                    group.PreviousTargets[row.id] = GameTileManagerAPI.Instance.GetTileId(previous.Item1, previous.Item2);
                }
            DeleteWallActor(group.Rows[LostIndex].id, group.Rows[LostIndex].global);
        }

        private static void SendFormation(LargeGroup group,int x,int y,int kind,int width,int depth,int placement)
        {
            lock (Member(largeRuntime,"speechEngineLock"))
            {
                object packet = ReleaseRules(DragFor(group,x,y,kind,width,depth,placement));
                var serialize = AccessTools.Method(typeof(GameNetworkAPI),"Serialize").MakeGenericMethod(packet.GetType());
                int bytes = ((byte[])serialize.Invoke(null,new[]{packet})).Length + 2;
                Runner.Require(bytes <= 64,"unexpected rule packet");
                object[] args = { packet, null };
                var outcome = AccessTools.Method(largeRuntime.GetType(),"TryDispatch").Invoke(largeRuntime, args);
                Runner.Require(outcome.ToString()=="Accepted","dispatch failed "+args[1]);
                AcceptLog.Info($"RULE_SEND owner={group.Owner} bytes={bytes} op={Member(packet,"OperationId")}");
            }
        }

        private static void CheckHistory(LargeGroup group,int count)
        {
            var history = (IDictionary)Member(largeRuntime,"supportHistory");
            var records = ((IEnumerable)history[group.Owner]).Cast<object>()
                .Where(e=>(string)Member(e,"Item5")=="multiplayer-chore").ToArray();
            Runner.Require(records.Length==count,"network execution count "+records.Length);
            var entry = records.Last();
            var evidence = Member(entry,"Item6");
            AcceptLog.Info($"RULE_EXEC owner={group.Owner} round={count} op={Member(entry,"Item2")} tick={Member(entry,"Item4")} at={Member(evidence,"X")},{Member(evidence,"Y")} outcome={Member(evidence,"Outcome")} skipped={Member(evidence,"TerminalNotAttempted")}");
        }

        private static void VerifyLarge(LargeGroup group)
        {
            CheckHistory(group,1);
            int unchanged = 0;
            var targets = new HashSet<int>();
            var plan = new List<string>();
            var origin = group.Rows[0];
            foreach(var row in group.Rows)
            {
                if (row.id==group.Rows[LostIndex].id || formationProbe!=null && row.id==group.Rows[MarchLoss].id) { Runner.Require(WallUnitGlobalId(row.id)!=row.global,"victim alive"); continue; }
                var target = ReadRegressionOrder(row.id,row.global).Target;
                int tile = GameTileManagerAPI.Instance.GetTileId(target.Item1,target.Item2);
                Runner.Require(Math.Abs(target.Item1-origin.x-(DenseOrder ? 17 : 8))<=24 &&
                    Math.Abs(target.Item2-origin.y-8)<=24 && targets.Add(tile), $"invalid target {row.id} {target}");
                if (group.PreviousTargets.TryGetValue(row.id, out int prior) && prior == tile) unchanged++;
                plan.Add($"{row.id}/{row.global}={tile}");
            }
            Runner.Require(targets.Count==LargeCount-(formationProbe==null ? 1 : 2),"incomplete order");
            if (DenseOrder)
            {
                AcceptLog.Info($"RULE_TARGETS owner={group.Owner} same={unchanged} changed={targets.Count-unchanged}");
                Runner.Require(unchanged < targets.Count, "no target changed after network order");
            }
            for (int i=0;i<plan.Count;i+=40)
                AcceptLog.Info($"RULE_PLAN owner={group.Owner} start={i} {string.Join(" ",plan.Skip(i).Take(40))}");
        }

        internal static IEnumerable<Wait> ExpectLarge(Step step)
        {
            yield return new Until("large formation observed", () => largeFailure != null || largeChecked || largeLast > (!RulePilot ? 180 : 260));
            Runner.Require(largeChecked, largeFailure ?? "missed fixture tick");
        }
    }
}
