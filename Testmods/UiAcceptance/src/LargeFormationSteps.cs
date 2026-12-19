using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class PathfindingHoverSteps
    {
        private const int LostIndex = 99;
        private static int LargeCount;
        private static bool SplitOrder => LargeCount == 648;
        private sealed class LargeGroup
        {
            internal int Owner, Tribe;
            internal readonly List<(int id, uint global, int x, int y)> Rows = new List<(int, uint, int, int)>();
        }
        private static LargeGroup[] largeGroups;
        private static volatile string largeFailure;
        private static volatile bool largeChecked;
        private static object largeRuntime;
        private static int largeLast;

        internal static void ArmLarge(bool split)
        {
            LargeCount = split ? 648 : 267;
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
                        if (i == 0) group.Tribe = EnsureRegressionTribe(group.Owner, r.id);
                        else Runner.Require(GameTribeManagerAPI.Instance.AssignUnit(group.Tribe, r.id), "assignment failed at " + i);
                    }
                }
                if (tick == 110) foreach (var group in largeGroups) IssueLarge(group);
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
            // The split case reserves both rectangles exclusively for destinations.
            // Allocate nearby starting tiles on the same connection layer.
            var starts = new List<(int x, int y)>[2];
            var used = new HashSet<int>();
            for (int n = 0; n < 2; n++)
            {
                var o = origins[n];
                starts[n] = new List<(int, int)>();
                if (!SplitOrder)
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
            int batch = SplitOrder ? 4 : 1;
            for (int i = 0; i < LargeCount; i += batch)
            foreach (var group in largeGroups)
            for (int j = 0; j < batch; j++)
            {
                int id = SpawnRegressionActor(group.Owner, starts[group.Owner - 1][i + j], eChimps.CHIMP_TYPE_MACEMAN);
                group.Rows.Add((id, 0u, 0, 0));
            }
            foreach (var group in largeGroups)
            {
                var o = origins[group.Owner - 1];
                group.Rows.Sort((a, b) => a.id.CompareTo(b.id));
                for (int i = 0; i < LargeCount; i++)
                {
                    int slot = i * 137 % LargeCount;
                    int width = SplitOrder ? 36 : 17;
                    group.Rows[i] = (group.Rows[i].id, 0u, o.x + (SplitOrder ? 0 : 21) + slot % width,
                        o.y + (SplitOrder ? 0 : 1) + slot / width);
                }
                AcceptLog.Info($"LARGE_SPAWN owner={group.Owner} origin={o} count={group.Rows.Count}");
            }
        }

        private static void IssueLarge(LargeGroup group)
        {
            var runtime = largeRuntime.GetType();
            var roster = (Array)AccessTools.Method(runtime, "CaptureOrderedGroupUnits").Invoke(largeRuntime, new object[] { group.Tribe });
            Runner.Require(roster.Length == LargeCount, "unexpected group size " + roster.Length);
            var identity = ((int Player, uint GlobalId))AccessTools.Method(runtime, "ReadFormationTribe").Invoke(null, new object[] { group.Tribe });
            Runner.Require(identity.Player == group.Owner, "wrong formation owner");
            var type = runtime.Assembly.GetType("Pathfinding.UnitCommands.FormationOrderPacket", true);
            object packet = Activator.CreateInstance(type);
            void Set(string key, object value) => type.GetField(key).SetValue(packet, value);
            Set("ProtocolVersion", AccessTools.Field(runtime, "ProtocolVersion").GetRawConstantValue());
            Set("OperationId", 1);
            Set("TribeId", group.Tribe);
            Set("GroupGlobalId", identity.GlobalId);
            Set("UnitCount", (ushort)LargeCount);
            Set("TargetX", group.Rows[144].x);
            Set("TargetY", group.Rows[144].y);
            Set("Formation", (byte)1);
            Set("Density", (byte)1);
            Set("MoveType", (int)TribeMoveType.DefaultInSync);
            Set("IsNewOrder", 1);
            Set("BlockCount", (byte)((LargeCount + 119) / 120));
            Set("Slots", new byte[9 * LargeCount]);
            var hash = runtime.GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                .Single(m => m.Name == "ComputeSelectionHash" && m.GetParameters()[0].ParameterType.IsInstanceOfType(roster));
            Set("SelectionHash", hash.Invoke(null, new object[] { roster }));
            var write = AccessTools.Method(type, "WriteRow");
            for (int i = 0; i < LargeCount; i++)
            {
                var r = group.Rows[i];
                write.Invoke(packet, new object[] { i, r.id, r.global, GameTileManagerAPI.Instance.GetTileId(r.x, r.y) });
            }
            Runner.Require((bool)AccessTools.Method(type, "ValidSlotEncoding").Invoke(packet, null), "invalid frozen roster");
            var encoded = (byte[])AccessTools.Method(type, "EncodeRows").Invoke(packet, null);
            Runner.Require(SplitOrder ? encoded == null : encoded != null && encoded[0] == 128 && encoded[1] == 0,
                "unexpected encoding");
            var parts = (Array)AccessTools.Method(type, "TransportPackets").Invoke(packet, null);
            var serialize = AccessTools.Method(typeof(GameNetworkAPI), "Serialize").MakeGenericMethod(type);
            var sizes = parts.Cast<object>().Select(p => ((byte[])serialize.Invoke(null, new[] { p })).Length + 2).ToArray();
            Runner.Require(sizes.Length == (SplitOrder ? 6 : 1) && sizes.All(n => n <= 1200), "invalid wire sizes");
            int local = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            AcceptLog.Info($"LARGE_PACKET owner={group.Owner} local={local} bytes={string.Join(",", sizes)} tribe={identity.GlobalId} hash={type.GetField("SelectionHash").GetValue(packet)}");
            if (local == identity.Player)
            {
                object[] args = { packet, null };
                var outcome = AccessTools.Method(runtime, "TryDispatch").Invoke(largeRuntime, args);
                Runner.Require(outcome.ToString() == "Accepted", "formation dispatch failed " + args[1]);
            }
            DeleteWallActor(group.Rows[LostIndex].id, group.Rows[LostIndex].global);
        }

        private static void VerifyLarge(LargeGroup group)
        {
            int matched = 0;
            string first = "";
            for (int i = 0; i < group.Rows.Count; i++)
            {
                var row = group.Rows[i];
                if (i == LostIndex)
                {
                    Runner.Require(WallUnitGlobalId(row.id) != row.global, "victim survived");
                    continue;
                }
                var order = ReadRegressionOrder(row.id, row.global);
                if (order.Target == (row.x, row.y) || order.Position == (row.x, row.y)) matched++;
                else if (first == "") first = $"unit={row.id} wanted={row.x},{row.y} actual={order}";
            }
            var history = (IDictionary)Member(largeRuntime, "supportHistory");
            int seen = history[group.Owner] is IEnumerable operations ? operations.Cast<object>().Count() : 0;
            AcceptLog.Info($"LARGE_VERIFY owner={group.Owner} tick={largeLast} matched={matched} history={seen} {first}");
            Runner.Require(matched == LargeCount - 1 && seen == 1, "wrong formation targets or execution count " + first);
        }

        internal static IEnumerable<Wait> ExpectLarge(Step step)
        {
            yield return new Until("large formation observed", () => largeFailure != null || largeChecked || largeLast > 180);
            Runner.Require(largeChecked, largeFailure ?? "missed fixture tick");
        }
    }
}
