using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using APIShared;
using APIShared.Buildings;
using APIShared.Lobby;
using APIShared.Multiplayer;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string StableFaultOwner = "cyclades-stable-fault";
        private static readonly string StableReadinessSentinel = new string("UiAcceptance controlled loss of AI building access readiness".ToCharArray());
        private static readonly Regex StableListRejection = new Regex(
            @"LOBBY_LAUNCH_BLOCKED owner=APIShared_Serp, operation=Start: Players reported different AI building access rules\.",
            RegexOptions.CultureInvariant);
        private static AiBuildingAccessExemptionHandle testWell;
        private static FieldInfo stableReadiness;
        private static readonly StableFallbackObserver FallbackProbe = new StableFallbackObserver();

        internal static void RegisterStableAccessFaultChecks()
        {
            Runner.Register("StableAccess.ExtraWell", step => GameSteps.Do(() => SetStableTestWell(step.Arg(0))));
            Runner.Register("StableAccess.ReadinessFault", step => GameSteps.Do(() => SetStableReadinessFault(step.Arg(0))));
            Runner.Register("StableAccess.ExpectListRejection", ExpectStableListRejection);
            Runner.Register("StableAccess.ArmFallback", ArmStableFallback);
            Runner.Register("StableAccess.VerifyFallback", VerifyStableFallback);
        }

        private static void SetStableTestWell(string mode)
        {
            Runner.Require(Runner.Active.Role == "client" && GameSteps.MenuReady(), "the test contribution belongs to the client before joining");
            Runner.Require(mode == "add" || mode == "clear", "expected add or clear for the test contribution");
            if (testWell == null)
                Runner.Require(AiBuildingAccessExemptions.TryRegister(UiAcceptancePlugin.Guid, StableFaultOwner, out testWell, out string registerError), registerError);
            var types = mode == "add" ? new[] { eStructs.STRUCT_WELL } : Array.Empty<eStructs>();
            Runner.Require(testWell.TrySetTypes(types, out string reason), reason);
            AcceptLog.Info("AI_STABLE_TEST_CONTRIBUTION action=" + mode + " type=well");
        }

        private static void SetStableReadinessFault(string mode)
        {
            Runner.Require(Runner.Active.Role == "client" && GameSteps.MenuReady(), "the test readiness override belongs to the client before joining");
            Runner.Require(mode == "disable" || mode == "restore", "expected disable or restore for readiness");
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var runtime = typeof(AiBuildingAccessExemptions).Assembly.GetType("APIShared.Buildings.AiBuildingAccessNativeRuntime", true);
            if (stableReadiness == null) stableReadiness = runtime.GetField("unavailable", flags);
            Runner.Require(stableReadiness?.FieldType == typeof(string), "the managed native-readiness diagnostic field differs");
            if (mode == "disable")
            {
                Runner.Require(stableReadiness.GetValue(null) == null && AiBuildingAccessExemptions.IsAvailable,
                    "real readiness was already unavailable before the test");
                stableReadiness.SetValue(null, StableReadinessSentinel);
                Runner.Require(!AiBuildingAccessExemptions.IsAvailable && AiBuildingAccessExemptions.UnavailableReason == StableReadinessSentinel,
                    "the production readiness reader did not observe the controlled fault");
            }
            else
            {
                var recheck = runtime.GetMethod("Recheck", flags, null, Type.EmptyTypes, null);
                Runner.Require(recheck?.ReturnType == typeof(bool), "the native integrity check is unavailable");
                Runner.Require(ReferenceEquals(stableReadiness.GetValue(null), StableReadinessSentinel),
                    "the test readiness sentinel was replaced by another diagnostic");
                stableReadiness.SetValue(null, null);
                Runner.Require((bool)recheck.Invoke(null, null) && AiBuildingAccessExemptions.IsAvailable,
                    "actual native readiness failed after removing the test sentinel");
            }
            AcceptLog.Info("AI_STABLE_TEST_READINESS action=" + mode + " ready=" + AiBuildingAccessExemptions.IsAvailable);
        }

        private static IEnumerable<Wait> ExpectStableListRejection(Step step)
        {
            Runner.Require(StableLobbySetup(out _) && Lobby.currentLobby.isHost, "the rejection check requires the configured network lobby");
            long session = Volatile.Read(ref UiAcceptancePlugin.StartedSession);
            var lobby = Lobby.currentLobby;
            LobbyActionNotification observed = null;
            bool attempting = false;
            Runner.Require(LobbyActionEvents.TryRegisterObserver(UiAcceptancePlugin.Guid, StableFaultOwner, action =>
            {
                if (attempting && action.Command == "Play") observed = action;
            }, out string reason), reason);
            var pace = new Stopwatch();
            yield return new Until("production rejects the mismatched building list", () =>
            {
                Runner.Require(LobbyReady() && ReferenceEquals(lobby, Lobby.currentLobby) && HumanMembers() == 2 &&
                    Volatile.Read(ref UiAcceptancePlugin.StartedSession) == session, "mismatch attempt changed the lobby or started a mission");
                if (pace.IsRunning && pace.ElapsedMilliseconds < 3000) return false;
                pace.Restart();
                long before = AcceptLog.Position;
                attempting = true;
                try { Lobby.ButtonClicked("Play"); }
                finally { attempting = false; }
                Runner.Require(observed != null && !observed.OriginalInvoked, "the mismatched list reached Vanilla's mission start");
                observed = null;
                return AcceptLog.Count(before, StableListRejection) > 0;
            });
        }

        private static IEnumerable<Wait> ArmStableFallback(Step step)
        {
            int ai = 0;
            yield return new Until("published Cyclades stall fixture", () => StableLobbySetup(out ai));
            FallbackProbe.Arm(ai);
        }

        private static IEnumerable<Wait> VerifyStableFallback(Step step)
        {
            yield return new Until("the admitted Vanilla fallback kept the stall unbuilt", () => FallbackProbe.Ready);
            FallbackProbe.Check();
        }

        private sealed unsafe class StableFallbackObserver : IAivBuildStepObserver
        {
            private bool registered;
            private FallbackTrial trial;
            internal bool Ready
            {
                get
                {
                    var active = Volatile.Read(ref trial);
                    return active != null && (Volatile.Read(ref active.Fault) != null || Volatile.Read(ref active.Sampled));
                }
            }

            internal void Arm(int player)
            {
                if (!registered)
                {
                    HuntSteps.Engine();
                    Runner.Require(ApiShared.ForMod(UiAcceptancePlugin.Guid).TryGetAivBuildStep(out var aiv, out var diagnostic), diagnostic?.Reason);
                    Runner.Require(aiv.TryRegisterObserver(StableFaultOwner, this, out diagnostic), diagnostic?.Reason);
                    Runner.Require(SimulationTickEvents.TryRegister(UiAcceptancePlugin.Guid, StableFaultOwner, Sample, out string reason), reason);
                    registered = true;
                }
                Volatile.Write(ref trial, new FallbackTrial(player));
            }

            internal void Check()
            {
                var active = Interlocked.Exchange(ref trial, null);
                Runner.Require(active.Fault == null, active.Fault);
                Runner.Require(active.Sampled, "the fallback sample is missing");
            }

            public IAivBuildStepInvocation TryBegin(AivBuildStepContext context)
            {
                var active = Volatile.Read(ref trial);
                if (active == null || active.Attempted || active.Fault != null || context.FreeOrForced != 1 ||
                    context.RestrictedMode != 0 || context.FrameIndex != StableFrame || context.PlayerId != active.Player) return null;
                try { active.Begin(); return active; }
                catch (Exception error) { Volatile.Write(ref active.Fault, error.Message); return null; }
            }

            private void Sample(int tick)
            {
                var active = Volatile.Read(ref trial);
                var mission = UiAcceptancePlugin.Missions.Current;
                if (active == null || active.Sampled || active.Fault != null || mission == null ||
                    Interlocked.Read(ref UiAcceptancePlugin.AnchorSession) != mission.SessionId ||
                    !SimulationClock.TryGetElapsedTicks(Volatile.Read(ref UiAcceptancePlugin.AnchorTick), tick, out int elapsed) ||
                    elapsed != StableSampleTicks) return;
                try
                {
                    Runner.Require(mission.Mode.IsRealMultiplayer && !mission.IsSave, "fallback did not start genuine multiplayer");
                    lock (HuntSteps.Engine()) active.Sample(mission, tick);
                    Volatile.Write(ref active.Sampled, true);
                }
                catch (Exception error) { Volatile.Write(ref active.Fault, error.Message); }
            }
        }

        private sealed unsafe class FallbackTrial : IAivBuildStepInvocation
        {
            internal readonly int Player;
            internal bool Attempted, Sampled;
            internal string Fault;
            private int tile, keepComponent, stableComponent;
            private string decision;

            internal FallbackTrial(int player) { Player = player; }

            internal void Begin()
            {
                var tiles = GameTileManagerAPI.Instance;
                tile = tiles.GetTileId(StableX, StableY);
                AivBuildStep frame = ReadFrame();
                Runner.Require(frame.BuildingType == eMappers.MAPPER_STABLES && frame.MapTileIdOrBufferIndex == tile &&
                    frame.State == AivBuildStepState.Pending && frame.RebuildDelay == 0, "unexpected fallback stall frame");
                for (int y = StableY; y < StableY + StableSize; ++y)
                    for (int x = StableX; x < StableX + StableSize; ++x)
                        Runner.Require(tiles.GetTileBuildingId(tiles.GetTileId(x, y)) == 0, "the fallback stall footprint is occupied");
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(BuildingAccess.TryGetById(players.GetPlayerKeepId(Player), out GameBuilding* keep, out _) &&
                    keep->r_TilePositionXBegin == StableKeepX && keep->r_TilePositionYBegin == StableKeepY,
                    "the AI keep does not match the fixed fallback slot");
                Runner.Require(players.TryGetPlayerResourcesById(Player, out GamePlayerResources* resources) && resources != null,
                    "the AI keep access tile is unavailable");
                var pathing = GamePathingManagerAPI.Instance;
                keepComponent = pathing.GetPathComponentIdByTileId((int)resources->r_KeepTileId);
                stableComponent = pathing.GetPathComponentIdByTileId(tile);
                Runner.Require(keepComponent > 0 && stableComponent > 0 && keepComponent != stableComponent,
                    "the fallback stall is not separated from its own keep");
                foreach (ref PathConnectionRecord record in pathing.GetPathConnectionRecords())
                    Runner.Require(record.r_IsActive == 0 || (record.r_PathComponentA != stableComponent &&
                        record.r_PathComponentB != stableComponent && record.r_PathComponentC != stableComponent),
                        "a portal reaches the fallback stall component");
                decision = ReadFallbackDecision();
            }

            public void Complete(AivBuildStepCompletion completion)
            {
                try
                {
                    AivBuildStep frame = ReadFrame();
                    Runner.Require(completion.VanillaCompleted, "the Vanilla stall build call did not complete");
                    if (completion.VanillaResult == 0 && frame.RebuildDelay == 0 &&
                        (frame.State == AivBuildStepState.Pending || frame.State == AivBuildStepState.RetryPending)) return;
                    Runner.Require(completion.VanillaResult == 0 && frame.State == AivBuildStepState.RetryPending &&
                        frame.RebuildDelay == 16 && GameTileManagerAPI.Instance.GetTileBuildingId(tile) == 0,
                        "the fallback did not run the original access rejection");
                    Volatile.Write(ref Attempted, true);
                    AcceptLog.Info("AI_STABLE_FALLBACK_PREBUILD decision=" + decision + " tile=" + tile + " result=0");
                }
                catch (Exception error) { Volatile.Write(ref Fault, error.Message); }
            }

            internal void Sample(MissionContext mission, int tick)
            {
                Runner.Require(Volatile.Read(ref Attempted) && GameTileManagerAPI.Instance.GetTileBuildingId(tile) == 0,
                    "the simulation did not keep the original rejected stall unbuilt");
                AcceptLog.Info($"OBSERVE run={AcceptLog.RunId} session={mission.SessionId} tick={tick} label=cyclades-stable-fallback " +
                    $"ai={Player} frame={StableFrame} tile={tile} keepPcl={keepComponent} stablePcl={stableComponent} decision={decision} global=0");
            }

            private AivBuildStep ReadFrame()
            {
                var aiv = GameAIVManagerAPI.Instance;
                Runner.Require(aiv.TryGetVillageSlotByPlayerId(Player, out int village), "missing fallback AIV village");
                Runner.Require(aiv.TryGetBuildStep(village, StableFrame, out AivBuildStep* frame) && frame != null, "missing fallback AIV frame");
                return *frame;
            }

            private static string ReadFallbackDecision()
            {
                var agreement = GameSteps.Read(typeof(SimulationAgreement), null, "world", BindingFlags.Static);
                Runner.Require(agreement != null, "missing production multiplayer simulation agreement");
                var type = agreement.GetType();
                var selection = GameSteps.Read(type, agreement, "AiBuildingAccess", BindingFlags.Instance);
                var receipt = GameSteps.Read(type, agreement, "Decision", BindingFlags.Instance);
                Runner.Require(selection != null && receipt != null && !(bool)GameSteps.Read(type, agreement, "AiBuildingAccessEnabled", BindingFlags.Instance),
                    "the agreed stall list was not retained in Vanilla fallback mode");
                var selectionType = selection.GetType();
                var low = (ulong)GameSteps.Read(selectionType, selection, "Low", BindingFlags.Instance);
                var high = (ulong)GameSteps.Read(selectionType, selection, "High", BindingFlags.Instance);
                string hash = (string)GameSteps.Read(selectionType, selection, "Digest", BindingFlags.Instance);
                Runner.Require(high == 0 && low == 1UL << (int)eStructs.STRUCT_STABLES && !string.IsNullOrEmpty(hash),
                    "the client and host did not retain the exact stable-only list");
                string decisionKey = "APIShared_Serp/ai-building-access-v1." + hash + ".vanilla";
                string enabled = (string)GameSteps.Read(receipt.GetType(), receipt, "Enabled", BindingFlags.Instance);
                Runner.Require(enabled.Split(';').Contains(decisionKey, StringComparer.Ordinal), "missing the confirmed Vanilla decision for the same list");
                return decisionKey;
            }
        }
    }
}
