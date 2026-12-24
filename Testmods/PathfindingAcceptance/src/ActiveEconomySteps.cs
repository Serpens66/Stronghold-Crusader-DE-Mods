using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;

namespace InGameTestFramework
{
    internal static partial class PathfindingHoverSteps
    {
        private static string economyFile;
        private static byte[] savedEconomy;
        private static string savedDelays;
        private static bool savedPending;

        private static byte[] InspectEconomy(out string delays, out bool active)
        {
            lock (WorldActions.Engine())
            {
                var rt = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLRuntime::processAIPreplacedBuildingFixRuntime");
                object Field(string name) => AccessTools.Field(rt.GetType(), name).GetValue(rt);
                var data = (byte[])AccessTools.Method(rt.GetType(), "CaptureEconomy").Invoke(rt, null);
                var states = new List<string>();
                var values = new List<string>();
                active = false;
                foreach (DictionaryEntry pair in (IDictionary)Field("players"))
                {
                    int id = (int)pair.Key;
                    object Property(string name) => AccessTools.Property(pair.Value.GetType(), name).GetValue(pair.Value);
                    string phase = Property("EconomyFixState").ToString();
                    var wall = ((IDictionary)Field("wallBaselines"))[id];
                    states.Add($"{id}/{Property("WallAccessRole")}/{phase}/lost={((HashSet<int>)Member(wall, "LostWallTiles")).Count}/eligible={((HashSet<int>)Field("economyFixEligiblePlayers")).Contains(id)}");
                    if (!phase.StartsWith("Active", StringComparison.Ordinal)) continue;
                    active = true;
                    // Same audited serialized player block as the production runtime (FBCB9319).
                    ulong module = (ulong)Field("nativeModuleBase");
                    Runner.Require(module != 0 && id >= 1 && id <= 8 && (bool)Field("nativeReady"), "unknown native layout");
                    var address = new IntPtr(checked((long)module + 0x379E748 + id * 0x583C));
                    values.Add(id + "=" + string.Join(",", Enumerable.Range(0, 10).Select(i => System.Runtime.InteropServices.Marshal.ReadInt16(address, i * 2))));
                }
                delays = string.Join(" ", values);
                AcceptLog.Info($"ECONOMY_WORLD tick={GameTimeManagerAPI.Instance.GetElapsedMapTicks()} status={data[4]} bytes={data.Length} states={string.Join(" ", states)} delays={delays}");
                return data;
            }
        }

        private static IEnumerable<Wait> BreachEconomy(Step step)
        {
            Runner.Require(!FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "SP only");
            var attacks = new List<(int actor, int target)>();
            lock (WorldActions.Engine())
            {
                var rt = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLRuntime::processAIPreplacedBuildingFixRuntime");
                var baseline = ((IDictionary)Member(rt, "wallBaselines"))[2];
                var anchors = ((IEnumerable)Member(baseline, "Anchors")).Cast<object>().ToArray();
                var api = GameTileManagerAPI.Instance;
                int issued = 0;
                foreach (var a in anchors.OrderBy(v => (int)Member(v, "WallTileId")))
                {
                    int target = (int)Member(a, "WallTileId");
                    var pos = api.GetTileVectorFromId(target);
                    var outside = api.GetTileVectorFromId((int)Member(a, "OutsideTileId"));
                    int x = (int)outside.X, y = (int)outside.Y;
                    if (Math.Abs(x - pos.X) + Math.Abs(y - pos.Y) != 1 || !IsFreeGround(x, y)) continue;
                    int actor = SpawnRegressionActor(1, (x, y), eChimps.CHIMP_TYPE_MACEMAN);
                    attacks.Add((actor, target));
                    AcceptLog.Info($"ECONOMY_ATTACK target={target} unit={actor} at={x},{y}");
                    if (++issued >= 6) break;
                }
                Runner.Require(issued > 0, $"No free exterior anchor among {anchors.Length}");
            }
            yield return new Until("wall attackers alive", () => attacks.All(a => WallUnitGlobalId(a.actor) != 0));
            string timing = step.Arg(0, "immediate");
            Runner.Require(timing == "published" || timing == "immediate", "unknown group timing");
            bool immediate = timing == "immediate";
            var groups = new Dictionary<int, int>();
            int created;
            lock (WorldActions.Engine())
            {
                created = System.Threading.Volatile.Read(ref FrameworkPlugin.Ticks);
                foreach (var a in attacks)
                {
                    int group = EnsureRegressionTribe(1, a.actor);
                    groups.Add(a.actor, group);
                    if (immediate)
                        Runner.Require(GameTribeManagerAPI.Instance.AttackWall(group, a.target), "attack wall failed");
                }
            }
            if (!immediate)
            {
                yield return new Until("wall groups visible after a complete tick",
                    () => System.Threading.Volatile.Read(ref FrameworkPlugin.Ticks) >= created + 2);
                lock (WorldActions.Engine())
                    foreach (var a in attacks)
                    {
                        Runner.Require(RegressionTribe(a.actor) == groups[a.actor], "wall attacker changed groups");
                        Runner.Require(GameTribeManagerAPI.Instance.AttackWall(groups[a.actor], a.target), "attack wall failed");
                    }
            }
            AcceptLog.Info($"ECONOMY_GROUPS immediate={immediate} created={created} issued={FrameworkPlugin.Ticks} groups={string.Join(",", groups.Values)}");
        }

        private static int checkpointTick;
        private static byte[] checkpointState;
        private static string checkpointValues;

        private static unsafe string EconomyBuildings()
        {
            Runner.Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(2, out GamePlayerResources* r) && r != null, "AI resources missing");
            return $"{r->r_FarmsAmount}/{r->r_IronMineAmount}/{r->r_QuarryAmount}/{r->r_WoodcuttersHutsActive}/{r->r_WoodcuttersHutsInactive}/{r->r_AICurrentFarmType}";
        }

        private static IEnumerable<Wait> CompareActiveEconomy(Step step)
        {
            bool baseline = step.Arg(0) == "baseline";
            if (baseline) checkpointTick = GameTimeManagerAPI.Instance.GetElapsedMapTicks() + 900;
            int at = 0;
            byte[] data = null;
            string values = null, error = null;
            void Observe(int tick)
            {
                if (GameTimeManagerAPI.Instance.GetElapsedMapTicks() != checkpointTick || at != 0) return;
                try
                {
                    data = InspectEconomy(out string delays, out bool active);
                    values = delays + " buildings=" + EconomyBuildings();
                    if (!active) error = "inactive economy at comparison tick";
                }
                catch (Exception ex) { error = ex.ToString(); }
                finally { System.Threading.Volatile.Write(ref at, checkpointTick); }
            }
            Runner.Require(GamePlayerManagerAPI.Instance.IsLocalPaused(), "comparison must start paused");
            GameTimeManagerAPI.Instance.OnTick += Observe;
            try
            {
                EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 0, 0);
                yield return new Until("matching economy simulation tick", () => System.Threading.Volatile.Read(ref at) != 0 ||
                    GameTimeManagerAPI.Instance.GetElapsedMapTicks() > checkpointTick + 10);
            }
            finally { GameTimeManagerAPI.Instance.OnTick -= Observe; }
            Runner.Require(at == checkpointTick && error == null, error ?? "missed comparison tick");
            AcceptLog.Info($"ECONOMY_COMPARE baseline={baseline} tick={at} {values}");
            if (baseline) { checkpointState = data; checkpointValues = values; }
            else Runner.Require(data.SequenceEqual(checkpointState) && values == checkpointValues,
                "divergent economy after 900 simulation ticks");
        }

        private static int economyGate;
        private static uint economyGateGlobal;

        private static unsafe int StartPortalCapture()
        {
            var gates = (IDictionary)Member(PortalRuntime, "preplacedBuildings");
            foreach (int id in gates.Keys.Cast<int>().OrderBy(i => i))
            {
                if (!APIShared.BuildingAccess.TryGetById(id, out GameBuilding* gate, out _) ||
                    gate->r_PlayerIdOwner != 2 || gate->r_CapturedByPlayerId != 0 ||
                    gate->r_BuildingType != eStructs.STRUCT_GATE_MAIN) continue;
                (int X, int Y) tile;
                try { tile = GateAutomationSteps.FreeRoofTile(id); }
                catch (StepFailure) { continue; }
                economyGate = id;
                economyGateGlobal = gate->r_GlobalId;
                return SpawnGateCaptureActor(1, tile, id);
            }
            throw new StepFailure("no free AI portal roof");
        }

        private static unsafe bool IsPortalCaptured()
        {
            lock (WorldActions.Engine())
            {
                Runner.Require(APIShared.BuildingAccess.TryGetById(economyGate, out GameBuilding* gate, out _) &&
                    gate->r_GlobalId == economyGateGlobal && gate->r_PlayerIdOwner == 2, "portal changed identity or owner");
                return gate->r_CapturedByPlayerId == 1;
            }
        }

        private static IEnumerable<Wait> CaptureEconomyGate(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext.Mode.IsSingleplayerSkirmish &&
                !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer && GamePlayerManagerAPI.Instance.IsLocalPaused(),
                "requires paused SP");
            bool restored = step.Arg(0, "") == "restored";
            if (!restored)
            {
                int actor;
                lock (WorldActions.Engine()) actor = StartPortalCapture();
                EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 0, 0);
                yield return new Until("live gate attacker", () => WallUnitGlobalId(actor) != 0);
                lock (WorldActions.Engine()) HoldGateCaptureActor(1, actor);
                yield return new Until("portal occupied", IsPortalCaptured);
                EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 1, 1);
                yield return new Until("paused after capture", () => GamePlayerManagerAPI.Instance.IsLocalPaused());
            }
            Runner.Require(IsPortalCaptured(), "missing gate occupation");
            AcceptLog.Info($"ECONOMY_GATE id={economyGate}/{economyGateGlobal} owner=2 captured=1 restored={restored}");
        }

        private static IEnumerable<Wait> CheckActiveEconomy(Step step)
        {
            var bytes = InspectEconomy(out _, out bool active);
            lock (WorldActions.Engine())
                Runner.Require(((HashSet<int>)Member(GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLRuntime::processAIPreplacedBuildingFixRuntime"), "economyFixEligiblePlayers")).Contains(2), "AI not readmitted after simulation resumed");
            Runner.Require(bytes[4] == 3 && active, "No active preplaced economy on this map");
            yield break;
        }

        // Only in the disposable, paused SP fixture. Confirm the named Extender field against
        // the production runtime's verified player table before seeding a nonzero retry delay.
        private static unsafe void SeedWoodDelay()
        {
            lock (WorldActions.Engine())
            {
                var ctx = FrameworkPlugin.LastContext;
                Runner.Require(ctx.Mode.IsSingleplayerSkirmish && !ctx.IsSave && !ctx.Mode.IsRealMultiplayer &&
                    GamePlayerManagerAPI.Instance.IsLocalPaused(), "requires a fresh paused skirmish");
                var rt = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLRuntime::processAIPreplacedBuildingFixRuntime");
                ulong module = (ulong)Member(rt, "nativeModuleBase");
                Runner.Require(module != 0 && (bool)Member(rt, "nativeReady") && GamePlayerManagerAPI.Instance.IsAIPlayer(2) &&
                    ((HashSet<int>)Member(rt, "economyFixEligiblePlayers")).Contains(2), "AI is not active");
                Runner.Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(2, out GamePlayerResources* r) && r != null,
                    "missing AI record");
                Runner.Require((ulong)(&r->r_AIWoodcutterSiteSearchRetryDelay) == module + 0x379E748 + 2 * 0x583C,
                    "retry delay layout differs");
                AcceptLog.Info($"ECONOMY_SEED wood={r->r_AIWoodcutterSiteSearchRetryDelay} -> 73");
                r->r_AIWoodcutterSiteSearchRetryDelay = 73;
            }
        }

        private static IEnumerable<Wait> SaveActiveEconomy(Step step)
        {
            Runner.Require(!FrameworkPlugin.LastContext.Mode.IsRealMultiplayer && GamePlayerManagerAPI.Instance.IsLocalPaused(), "requires paused SP");
            if (step.Arg(0, "") == "seed-wood") SeedWoodDelay();
            savedEconomy = InspectEconomy(out savedDelays, out bool active);
            savedPending = step.Arg(0, "") == "pending";
            if (savedPending)
            {
                var rt = GameSteps.ResolveStatic("BugfixesAndQoL.BugfixesAndQoLRuntime::processAIPreplacedBuildingFixRuntime");
                var player = ((IDictionary)Member(rt, "players"))[2];
                Runner.Require(Member(player, "EconomyFixState").ToString() == "PendingBreach" && savedEconomy[4] == 3,
                    "expected an intact enclosure awaiting a breach");
            }
            Runner.Require(active != savedPending && economyFile == null, "unexpected economy phase or pending save");
            string path = Path.Combine(ConfigSettings.GetSavesPath(), "SerpEconomy_" + Guid.NewGuid().ToString("N") + ".sav");
            Runner.Require(!File.Exists(path), "save exists");
            var location = CameraControls2D.instance.getScreenXYForSaveCentring(
                (int)((float)(UnityEngine.Screen.width / 64) / PerfectPixelWithZoom.instance.getZoom()),
                (int)((float)(UnityEngine.Screen.height / 16) / PerfectPixelWithZoom.instance.getZoom()));
            int x = -1, y = -1;
            GameMap.instance.getRotationCentre(ref x, ref y);
            economyFile = path;
            AcceptLog.Info("ECONOMY_SAVE " + path);
            Runner.Require(EngineInterface.SaveSaveGame(path, location.x, location.y, x, y, false, false, false) && File.Exists(path), "save failed");
            yield break;
        }

        private static IEnumerable<Wait> LoadActiveEconomy(Step step)
        {
            Runner.Require(economyFile != null && File.Exists(economyFile), "missing owned save");
            try
            {
                foreach (var wait in GameSteps.LoadSave(new Step { Id = step.Id, Args = new[] { economyFile, "archive" } })) yield return wait;
                var restored = InspectEconomy(out string delays, out bool active);
                Runner.Require(active != savedPending && restored.SequenceEqual(savedEconomy) && delays == savedDelays, "economy state or native delays changed on reload");
            }
            finally
            {
                try { File.Delete(economyFile); }
                catch (IOException) { AcceptLog.Info("ECONOMY_DEFER_DELETE " + economyFile); }
                economyFile = null;
            }
        }
    }
}
