using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using BepInEx.Bootstrap;
using CrusaderDE;
using HarmonyLib;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private static readonly Regex CoopLaunchWaiting = new Regex(@"COOP_TRAIL_LAUNCH_WAITING.*attempt=(\d+)");
        private static readonly Regex CoopLaunchTimeout = new Regex(@"COOP_TRAIL_LAUNCH_FAILED.*attempt=(\d+).*within 10 seconds");
        private static readonly Regex CoopLaunchAborted = new Regex(@"COOP_TRAIL_LAUNCH_RETIRED.*attempt=(\d+).*reason=(?:lobby-selection-or-partner-changed|trail-context-cleared|trail-setup-changed)");
        private static readonly Regex CoopLaunchConfirmed = new Regex("COOP_TRAIL_LAUNCH_RETIRED.*reason=partner-confirmed");
        private static MethodInfo confirmCoopLaunch;
        private static DelayedConfirmation delayedConfirmation;

        private static IEnumerable<Wait> DelayCoopConfirmation(Step step)
        {
            Runner.Require(LobbyReady() && Lobby.currentLobby.isHost && FRONT_Multiplayer.coopGame && HumanMembers() == 2,
                "A customized Coop host lobby with its real partner is required.");
            InstallConfirmationDelay();
            var lobby = Lobby.currentLobby;
            long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            long logStart = AcceptLog.Position;
            var delay = new DelayedConfirmation(Lobby);
            delayedConfirmation = delay;
            var launchClock = Stopwatch.StartNew();
            try
            {
                Lobby.ButtonClicked("Play");
                yield return new Until("the partner's authenticated Trail confirmation", () =>
                {
                    ExpectSameCoopLobby(lobby, session);
                    return delay.Packet != null;
                });
                foreach (int clickAt in new[] { 2000, 4500, 7000 })
                {
                    yield return new Until("repeated Play click before the confirmation deadline", () =>
                    {
                        ExpectSameCoopLobby(lobby, session);
                        return launchClock.ElapsedMilliseconds >= clickAt;
                    });
                    Runner.Require(launchClock.ElapsedMilliseconds < 9500, "The test missed a scheduled Play click.");
                    Lobby.ButtonClicked("Play");
                }

                yield return new Until("one timeout while the partner is still in the lobby", () =>
                {
                    ExpectSameCoopLobby(lobby, session);
                    return AcceptLog.Count(logStart, CoopLaunchTimeout) > 0;
                });
                long timeoutMs = launchClock.ElapsedMilliseconds;
                Runner.Require(timeoutMs >= 9500 && timeoutMs < 13500,
                    "Trail confirmation timed out outside the expected interval: " + timeoutMs + " ms.");
                List<long> attempts = AcceptLog.Numbers(logStart, CoopLaunchWaiting);
                Runner.Require(attempts.Count == 1 && AcceptLog.Numbers(logStart, CoopLaunchTimeout).SequenceEqual(attempts),
                    "Repeated Play must produce one waiting attempt and one timeout for the same attempt.");

                // Feed the actual reply to the ordinary receiver continuation after its original deadline.
                delayedConfirmation = null;
                confirmCoopLaunch.Invoke(delay.Feature, new[] { delay.Frontend, delay.Packet, delay.Sender });
                AcceptLog.Info("COOP_CONFIRMATION_REPLAY attempt=" + attempts[0] + " timeoutMs=" + timeoutMs);
                yield return new Delay(2500);
                ExpectSameCoopLobby(lobby, session);
                Runner.Require(AcceptLog.Count(logStart, CoopLaunchTimeout) == 1 &&
                    AcceptLog.Count(logStart, CoopLaunchConfirmed) == 0,
                    "The late reply repeated the timeout or was accepted.");
                string[] unexpectedErrors = AcceptLog.Errors(logStart).Where(error =>
                    !CoopLaunchTimeout.IsMatch(error) &&
                    !(error.Contains("LOBBY_LAUNCH_BLOCKED") && error.Contains("attempt=" + attempts[0] + " "))).ToArray();
                Runner.Require(unexpectedErrors.Length == 0, "Unexpected error during the intentional timeout: " +
                    string.Join(" | ", unexpectedErrors));
            }
            finally { delayedConfirmation = null; }
        }

        private static IEnumerable<Wait> CancelCoopConfirmation(Step step)
        {
            Runner.Require(LobbyReady() && Lobby.currentLobby.isHost && FRONT_Multiplayer.coopGame && HumanMembers() == 2,
                "A customized Coop host lobby with its real partner is required.");
            InstallConfirmationDelay();
            var lobby = Lobby.currentLobby;
            long session = Interlocked.Read(ref FrameworkPlugin.StartedSession);
            long logStart = AcceptLog.Position;
            var delay = new DelayedConfirmation(Lobby);
            delayedConfirmation = delay;
            var clock = Stopwatch.StartNew();
            try
            {
                Lobby.ButtonClicked("Play");
                yield return new Until("the partner's authenticated Trail confirmation", () => delay.Packet != null);
                yield return new Until("the partner leaves and the pending attempt retires", () =>
                {
                    Runner.Require(AcceptLog.Count(logStart, CoopLaunchTimeout) == 0,
                        "The attempt timed out before the client left.");
                    bool departed = !ReferenceEquals(Lobby?.currentLobby, lobby) || HumanMembers() == 1;
                    return departed && AcceptLog.Count(logStart, CoopLaunchAborted) > 0;
                });
                long cancelledAt = clock.ElapsedMilliseconds;
                List<long> attempts = AcceptLog.Numbers(logStart, CoopLaunchWaiting);
                Runner.Require(cancelledAt < 10000 && attempts.Count == 1 &&
                    AcceptLog.Numbers(logStart, CoopLaunchAborted).SequenceEqual(attempts),
                    "The departing client must retire exactly the pending attempt before its deadline.");

                delayedConfirmation = null;
                confirmCoopLaunch.Invoke(delay.Feature, new[] { delay.Frontend, delay.Packet, delay.Sender });
                yield return new Delay(Math.Max(0, 11500 - clock.ElapsedMilliseconds));
                Runner.Require(Interlocked.Read(ref FrameworkPlugin.StartedSession) == session &&
                    AcceptLog.Count(logStart, CoopLaunchTimeout) == 0 && AcceptLog.Count(logStart, CoopLaunchConfirmed) == 0,
                    "The retired attempt accepted the departed client's reply, launched a mission, or reported a timeout.");
                AcceptLog.Info("COOP_CONFIRMATION_DEPARTURE attempt=" + attempts[0] + " cancelledMs=" + cancelledAt);
            }
            finally { delayedConfirmation = null; }
        }

        private static void ExpectSameCoopLobby(Platform_Multiplayer.MPLobby lobby, long session)
        {
            Runner.Require(LobbyReady() && ReferenceEquals(Lobby.currentLobby, lobby) && HumanMembers() == 2 &&
                Interlocked.Read(ref FrameworkPlugin.StartedSession) == session,
                "The peer left or a mission launched while the confirmation was delayed.");
        }

        private static void InstallConfirmationDelay()
        {
            if (confirmCoopLaunch != null) return;
            Runner.Require(Chainloader.PluginInfos.TryGetValue("BugfixesAndQoL_Serp", out var mod),
                "BugfixesAndQoL is required for the Trail confirmation delay.");
            Assembly assembly = mod.Instance.GetType().Assembly;
            Type packet = assembly.GetType("BugfixesAndQoL.TrailCustomizationPacket", throwOnError: true);
            Type feature = assembly.GetType("BugfixesAndQoL.TrailCustomizationFeature", throwOnError: true);
            object[] peerArgs = { Lobby.currentLobby, 0UL };
            var receiver = feature.GetMethod("TryGetCoopPeer", BindingFlags.Static | BindingFlags.NonPublic);
            var partner = Lobby.currentLobby.members.Single(m => m != null && !m.IsSelf() && !m.dummyToBeKicked && IsHuman(m));
            var origin = GameSteps.ResolveStatic("BugfixesAndQoL.TrailCustomizationLaunchOriginApi::Origin");
            Runner.Require(receiver != null && (bool)receiver.Invoke(null, peerArgs) &&
                (ulong)peerArgs[1] == partner.id.m_SteamID && (ulong)peerArgs[1] != 0,
                $"Coop receiver did not resolve the actual partner: skirmish={partner.SkirmishMember} human={partner.SkirmishHumanMember} origin={origin}");
            Runner.Require(origin.ToString() == "CustomizedCoopTrail", $"Expected customized Coop setup, found {origin}");
            MethodInfo target = feature.GetMethod("ConfirmCoopLaunch", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(FRONT_Multiplayer), packet, typeof(ulong) }, null);
            Runner.Require(target?.ReturnType == typeof(void), "The managed Trail confirmation receiver has changed.");
            FrameworkPlugin.Harmony.Patch(target, prefix: new HarmonyMethod(typeof(LobbySteps), nameof(HoldCoopConfirmation)));
            confirmCoopLaunch = target;
        }

        private static bool HoldCoopConfirmation(object __instance, object __0, object __1, ulong __2)
        {
            // The stable channel dispatches this receiver on Unity after authenticating the sender.
            var delay = delayedConfirmation;
            if (delay == null || !ReferenceEquals(delay.Frontend, __0)) return true;
            if (delay.Packet == null)
            {
                delay.Feature = __instance;
                delay.Packet = __1;
                delay.Sender = __2;
                AcceptLog.Info("COOP_CONFIRMATION_HELD realReply=true");
            }
            return false;
        }

        private sealed class DelayedConfirmation
        {
            internal DelayedConfirmation(FRONT_Multiplayer frontend) { Frontend = frontend; }
            internal object Frontend { get; }
            internal object Feature, Packet;
            internal ulong Sender;
        }
    }
}
