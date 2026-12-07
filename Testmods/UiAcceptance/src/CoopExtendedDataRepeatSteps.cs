using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using CrusaderDE;
using HarmonyLib;
using Noesis;
using SHCDESE.API;
using SHCDESE.API.Components.Network;
using Steamworks;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string ExtendedPackageStatus = "CoopPackageStatus";
        private static readonly Regex ExtendedPlayBlocked = new Regex(
            @"LOBBY_LAUNCH_BLOCKED owner=ExtendedData_Serp, operation=Start: .*command=Play;");
        private static MethodInfo extendedPerPlayerApply;
        private static HeldExtendedDataReceipt extendedReceipt;

        internal static void RegisterExtendedDataRepeatChecks()
        {
            Runner.Register("Coop.ArmExtendedDataRepeat", ArmExtendedDataRepeat);
            Runner.Register("Coop.RepeatExtendedDataPlay", RepeatExtendedDataPlay);
            Runner.Register("Coop.ReleaseExtendedDataReceipt", ReleaseExtendedDataReceipt);
        }

        private static IEnumerable<Wait> ArmExtendedDataRepeat(Step step)
        {
            Runner.Require(Runner.Active.Role == "host" && UiAcceptancePlugin.Missions.Current == null &&
                GameSteps.MenuReady(), "arm the ExtendedData receipt hold on the host before creating the test lobby");
            Type plugin = GameSteps.FindType("ExtendedData.ExtendedDataPlugin") ?? throw new StepFailure("ExtendedData was not loaded");
            object runtime = GameSteps.Read(plugin, null, "runtime", BindingFlags.Static);
            object settings = GameSteps.ResolveStatic(ExtendedDataSettingsPath);
            var expected = runtime?.GetType().GetMethod("ExpectedReadyStatus", BindingFlags.Instance | BindingFlags.NonPublic,
                null, Type.EmptyTypes, null);
            Runner.Require(expected?.ReturnType == typeof(string), "ExtendedData's package-attestation contract changed");

            if (extendedPerPlayerApply == null)
            {
                var target = typeof(GameXAMLManagerAPI).GetMethod("ApplyPerPlayerUpdate", BindingFlags.Static | BindingFlags.NonPublic,
                    null, new[] { typeof(object), typeof(PropertyInfo), typeof(LobbyModSettingSyncPacket), typeof(object), typeof(CSteamID?) }, null);
                Runner.Require(target?.ReturnType == typeof(void) && target.GetMethodBody() != null,
                    "the Extender's managed per-player application point is unavailable");
                UiAcceptancePlugin.Harmony.Patch(target, prefix: new HarmonyMethod(typeof(LobbySteps), nameof(HoldExtendedDataReceipt)));
                extendedPerPlayerApply = target;
            }
            Runner.Require(extendedReceipt == null, "an ExtendedData receipt hold is already active");
            extendedReceipt = new HeldExtendedDataReceipt(runtime, settings, expected, step.Arg(0), step.Int(1));
            AcceptLog.Info($"COOP_ED_REPEAT_ARMED mission={extendedReceipt.Mission} fingerprint={extendedReceipt.Fingerprint}");
            yield break;
        }

        private static bool HoldExtendedDataReceipt(object __0, PropertyInfo __1, LobbyModSettingSyncPacket __2, object __3, CSteamID? __4)
        {
            var hold = extendedReceipt;
            if (hold == null || !ReferenceEquals(hold.Settings, __0) || __1?.Name != ExtendedPackageStatus ||
                __2?.PropertyName != ExtendedPackageStatus || !(__3 is string status) || !__4.HasValue) return true;
            if (Environment.CurrentManagedThreadId != hold.UnityThread)
                return true; // APIShared owns the thread handoff; an unexpected callback is never replayed by the fixture.

            var lobby = Lobby?.currentLobby;
            if (lobby?.isHost != true || !lobby.coopTrailGame || lobby.coopTrailID != 0 ||
                lobby.coopSelectedMission != hold.Mission || Platform_Multiplayer.Instance?.activeLobby?.id.m_SteamID != lobby.id.m_SteamID ||
                !string.Equals(hold.ReadSetting("ActiveCoopPackageFingerprint") as string, hold.Fingerprint, StringComparison.OrdinalIgnoreCase))
                return true;
            var partner = lobby.members.SingleOrDefault(member => IsHuman(member) && !member.IsSelf() && !member.dummyToBeKicked);
            if (partner == null || partner.GetSteamID() != __4.Value.m_SteamID ||
                GameNetworkAPI.GetPlayerIdForSteamId(__4.Value) != __2.SourcePlayerId || __2.SourcePlayerId <= 0 ||
                !status.StartsWith("OK|", StringComparison.Ordinal) || !string.Equals(status, hold.CurrentExpected(), StringComparison.Ordinal))
                return true;
            if (hold.Arguments == null)
            {
                hold.Lobby = lobby;
                hold.Slot = __2.SourcePlayerId;
                hold.TransportSender = __4.Value;
                hold.Status = status;
                hold.Arguments = new[] { __0, __1, __2, __3, __4 };
                AcceptLog.Info($"COOP_ED_READY_HELD lobby={lobby.id.m_SteamID} slot={hold.Slot} mission={hold.Mission} original=true");
            }
            if (!ReferenceEquals(lobby, hold.Lobby) || hold.Slot != __2.SourcePlayerId || hold.Status != status ||
                hold.TransportSender != __4.Value) return true;
            hold.HeldCount++;
            return false;
        }

        private static IEnumerable<Wait> RepeatExtendedDataPlay(Step step)
        {
            var hold = extendedReceipt ?? throw new StepFailure("the ExtendedData receipt delay was not armed");
            yield return new Until("the real ExtendedData ready report is held", () => hold.Arguments != null);
            long start = AcceptLog.Position;
            for (int click = 1; click <= 3; click++)
            {
                ExpectExtendedDataHeld(hold);
                Noesis.Button play = null;
                yield return new Until("the genuinely enabled Play button for the ready participants", () =>
                    (play = FindExtendedDataPlay()) != null);
                foreach (var wait in InputSteps.ClickElement(play, "ExtendedData Play (pending receipt)")) yield return wait;
                int expectedCount = click;
                yield return new Until("ExtendedData rejected the latest genuine Play click", () =>
                    AcceptLog.Count(start, ExtendedPlayBlocked) >= expectedCount);
                ExpectExtendedDataHeld(hold);
                if (GameSteps.ConfirmationVisible())
                {
                    MainViewModel.Instance.ButtonConfirmationCommand.Execute("1");
                    yield return new Until("the existing rejection dialog is dismissed", () => !GameSteps.ConfirmationVisible());
                }
                yield return new Delay(350);
            }
            Runner.Require(AcceptLog.Count(start, ExtendedPlayBlocked) == 3, "the three real Play presses did not each reach ExtendedData's guard");
            AcceptLog.Info($"COOP_ED_PLAY_REPEATED lobby={hold.Lobby.id.m_SteamID} clicks=3 slot={hold.Slot} nativeStarts=0");
        }

        private static IEnumerable<Wait> ReleaseExtendedDataReceipt(Step step)
        {
            var hold = extendedReceipt ?? throw new StepFailure("there is no held ExtendedData receipt");
            try
            {
                ExpectExtendedDataHeld(hold);
                extendedReceipt = null;
                // Continue the captured authenticated receiver call verbatim, on the same thread.
                extendedPerPlayerApply.Invoke(null, hold.Arguments);
                yield return new Until("the original partner report was applied", () => hold.SlotStatus() == hold.Status);
                Runner.Require(Interlocked.Read(ref UiAcceptancePlugin.StartedSession) == hold.InitialSession,
                    "an earlier blocked Play unexpectedly started a mission");
                AcceptLog.Info($"COOP_ED_READY_RELEASED lobby={hold.Lobby.id.m_SteamID} slot={hold.Slot} " +
                    $"mission={hold.Mission} identical=true heldDeliveries={hold.HeldCount}");
            }
            finally { extendedReceipt = null; }
        }

        private static void ExpectExtendedDataHeld(HeldExtendedDataReceipt hold)
        {
            Runner.Require(Environment.CurrentManagedThreadId == hold.UnityThread && hold.Arguments != null &&
                LobbyReady() && ReferenceEquals(Lobby.currentLobby, hold.Lobby) &&
                hold.Lobby.isHost && hold.Lobby.coopSelectedMission == hold.Mission && HumanMembers() == 2 &&
                GameNetworkAPI.GetPlayerIdForSteamId(hold.TransportSender) == hold.Slot &&
                hold.Status == hold.CurrentExpected() && hold.SlotStatus() != hold.Status &&
                Interlocked.Read(ref UiAcceptancePlugin.StartedSession) == hold.InitialSession,
                "the pending report no longer belongs to the same unstarted package, lobby and authenticated partner");
        }

        private static Noesis.Button FindExtendedDataPlay() =>
            new[] { Lobby?.RefMultiplayerPlayButton, FRONT_CoopTrail1.Instance?.RefMultiplayerPlayButton }
                .FirstOrDefault(button => button?.IsVisible == true && button.IsEnabled &&
                    button.ActualWidth > 0 && button.ActualHeight > 0);

        private sealed class HeldExtendedDataReceipt
        {
            internal readonly int UnityThread = Environment.CurrentManagedThreadId;
            internal readonly long InitialSession = Interlocked.Read(ref UiAcceptancePlugin.StartedSession);
            internal readonly object Runtime, Settings;
            internal readonly MethodInfo Expected;
            internal readonly string Fingerprint;
            internal readonly int Mission;
            internal Platform_Multiplayer.MPLobby Lobby;
            internal CSteamID TransportSender;
            internal int Slot, HeldCount;
            internal string Status;
            internal object[] Arguments;

            internal HeldExtendedDataReceipt(object runtime, object settings, MethodInfo expected, string fingerprint, int mission)
            {
                Runtime = runtime;
                Settings = settings;
                Expected = expected;
                Fingerprint = fingerprint;
                Mission = mission;
            }

            internal object ReadSetting(string name) => GameSteps.Read(Settings.GetType(), Settings, name, BindingFlags.Instance);
            internal string CurrentExpected() => (string)Expected.Invoke(Runtime, null);
            internal string SlotStatus() => ((string[])ReadSetting(ExtendedPackageStatus + "Data"))[Slot];
        }
    }
}
