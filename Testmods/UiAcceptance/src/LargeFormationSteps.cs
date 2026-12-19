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
        private const int LargeCount = 267, LostIndex = 99;
        private static readonly List<(int id, uint global, int x, int y)> largeRows = new List<(int, uint, int, int)>();
        private static int largeTribe;
        private static volatile string largeFailure;
        private static volatile bool largeChecked;
        private static object largeRuntime;
        private static int largeLast;

        internal static void ArmLarge()
        {
            largeRuntime = FormationRuntime();
            GameTimeManagerAPI.Instance.OnTick += LargeTick;
        }

        internal static void StopLarge()
        {
            if (largeRuntime == null) return;
            GameTimeManagerAPI.Instance.OnTick -= LargeTick;
            largeRuntime = null;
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
                {
                    for (int i = 0; i < largeRows.Count; i++)
                    {
                        var r = largeRows[i];
                        largeRows[i] = (r.id, WallUnitGlobalId(r.id), r.x, r.y);
                        if (i == 0) largeTribe = EnsureRegressionTribe(1, r.id);
                        else Runner.Require(GameTribeManagerAPI.Instance.AssignUnit(largeTribe, r.id), "assignment failed at " + i);
                    }
                }
                if (tick == 110) IssueLarge();
                if (tick == 180) VerifyLarge();
            }
            catch (Exception ex) { largeFailure = ex.ToString(); AcceptLog.Info("LARGE_ERROR " + ex); }
        }

        private static unsafe void SpawnLarge()
        {
            var api = GameTileManagerAPI.Instance;
            // Keep both rectangles on one unobstructed native ground component.
            for (int y = 40; y < 760; y += 4)
            for (int x = 40; x < 760; x += 4)
            {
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
                var ids = new List<int>();
                for (int i = 0; i < LargeCount; i++)
                {
                    int id = SpawnRegressionActor(1, (x + i % 17, y + i / 17), eChimps.CHIMP_TYPE_MACEMAN);
                    ids.Add(id);
                }
                ids.Sort();
                for (int i = 0; i < ids.Count; i++)
                    largeRows.Add((ids[i], 0u, x + 21 + i % 17, y + 1 + i / 17));
                AcceptLog.Info($"LARGE_SPAWN tribe={largeTribe} origin={x},{y} count={ids.Count}");
                return;
            }
            throw new StepFailure("no connected formation rectangle");
        }

        private static void IssueLarge()
        {
            var runtime = largeRuntime.GetType();
            var roster = (Array)AccessTools.Method(runtime, "CaptureOrderedGroupUnits").Invoke(largeRuntime, new object[] { largeTribe });
            Runner.Require(roster.Length == LargeCount, "unexpected group size " + roster.Length);
            var identity = ((int Player, uint GlobalId))AccessTools.Method(runtime, "ReadFormationTribe").Invoke(null, new object[] { largeTribe });
            Runner.Require(identity.Player == 1, "wrong formation owner");
            var type = runtime.Assembly.GetType("Pathfinding.UnitCommands.FormationOrderPacket", true);
            object packet = Activator.CreateInstance(type);
            void Set(string key, object value) => type.GetField(key).SetValue(packet, value);
            Set("ProtocolVersion", AccessTools.Field(runtime, "ProtocolVersion").GetRawConstantValue());
            Set("OperationId", 1);
            Set("TribeId", largeTribe);
            Set("GroupGlobalId", identity.GlobalId);
            Set("UnitCount", (ushort)LargeCount);
            Set("TargetX", largeRows[144].x);
            Set("TargetY", largeRows[144].y);
            Set("Formation", (byte)1);
            Set("Density", (byte)1);
            Set("MoveType", (int)TribeMoveType.DefaultInSync);
            Set("IsNewOrder", 1);
            Set("BlockCount", (byte)3);
            Set("Slots", new byte[9 * LargeCount]);
            var hash = runtime.GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
                .Single(m => m.Name == "ComputeSelectionHash" && m.GetParameters()[0].ParameterType.IsInstanceOfType(roster));
            Set("SelectionHash", hash.Invoke(null, new object[] { roster }));
            var write = AccessTools.Method(type, "WriteRow");
            for (int i = 0; i < LargeCount; i++)
            {
                var r = largeRows[i];
                write.Invoke(packet, new object[] { i, r.id, r.global, GameTileManagerAPI.Instance.GetTileId(r.x, r.y) });
            }
            Runner.Require((bool)AccessTools.Method(type, "ValidSlotEncoding").Invoke(packet, null), "invalid frozen roster");
            var body = (byte[])AccessTools.Method(typeof(GameNetworkAPI), "Serialize").MakeGenericMethod(type).Invoke(null, new[] { packet });
            int local = GamePlayerManagerAPI.Instance.GetLocalPlayerId();
            AcceptLog.Info($"LARGE_PACKET local={local} bytes={body.Length+2} tribe={identity.GlobalId} hash={type.GetField("SelectionHash").GetValue(packet)}");
            if (local == identity.Player)
            {
                object[] args = { packet, null };
                var outcome = AccessTools.Method(runtime, "TryDispatch").Invoke(largeRuntime, args);
                Runner.Require(outcome.ToString() == "Accepted", "formation dispatch failed " + args[1]);
            }
            DeleteWallActor(largeRows[LostIndex].id, largeRows[LostIndex].global);
        }

        private static void VerifyLarge()
        {
            int matched = 0;
            string first = "";
            for (int i = 0; i < largeRows.Count; i++)
            {
                var row = largeRows[i];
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
            int seen = history[1] is IEnumerable operations ? operations.Cast<object>().Count() : 0;
            AcceptLog.Info($"LARGE_VERIFY tick={largeLast} matched={matched} history={seen} {first}");
            Runner.Require(matched == LargeCount - 1 && seen == 1, "wrong formation targets or execution count " + first);
            largeChecked = true;
        }

        internal static IEnumerable<Wait> ExpectLarge(Step step)
        {
            yield return new Until("large formation observed", () => largeFailure != null || largeChecked || largeLast > 180);
            Runner.Require(largeChecked, largeFailure ?? "missed fixture tick");
        }
    }
}
