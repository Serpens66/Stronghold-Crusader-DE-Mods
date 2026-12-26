using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using APIShared.GameModes;
using CrusaderDE;
using SHCDESE.API;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private const string ExtendedDataSettingsPath = "ExtendedData.TrailIntegration::runtime.settings";

        private static IEnumerable<Wait> HostExtendedDataCoop(Step step)
        {
            yield return new Until("main menu", GameSteps.MenuReady);
            var view = MainViewModel.Instance;
            string label = step.Arg(0);
            string fingerprint = step.Arg(1);
            object settings = GameSteps.ResolveStatic(ExtendedDataSettingsPath);
            var activeFingerprint = settings.GetType().GetProperty("ActiveCoopPackageFingerprint");
            Runner.Require(activeFingerprint?.PropertyType == typeof(string), "ExtendedData's package identity is unavailable.");
            view.ButtonMainMenuFunction("Skirmish");
            Noesis.ComboBox picker = null;
            int index = -1;
            yield return new Until("installed ExtendedData package in the Coop dropdown", () =>
            {
                picker = GameXAMLManagerAPI.Instance.FindGlobalElement("ExtendedDataCoopTrailDropdown") as Noesis.ComboBox;
                if (picker?.IsVisible != true || !picker.IsEnabled) return false;
                object model = picker.DataContext;
                var labels = model?.GetType().GetProperty("Options")?.GetValue(model) as string[];
                if (labels == null && picker.ItemsSource is IEnumerable items)
                    labels = items.Cast<object>().Select(item => item?.ToString()).ToArray();
                if (labels == null) return false;
                index = Array.IndexOf(labels, label);
                return index >= 0;
            });
            picker.SelectedIndex = index;
            yield return new Until("exact Coop package fingerprint selected", () =>
                string.Equals((string)activeFingerprint.GetValue(settings), fingerprint, StringComparison.OrdinalIgnoreCase));
            AcceptLog.Info("COOP_EXTENDED_PACKAGE label=" + label + " fingerprint=" + fingerprint);
            foreach (Wait wait in OpenAndCustomizeCoop(view, step.Int(2))) yield return wait;
        }

        private static IEnumerable<Wait> RejectCoopStart(Step step)
        {
            yield return new Until("ready customized Coop lobby", LobbyReady);
            Runner.Require(Lobby.currentLobby.isHost && HumanMembers() == 2, "Two-player host required");
            CheckNoCoopLaunch();
            const string owner = "MultiplayerAcceptance";
            int rejected = 0, observed = 0;
            bool armed = true;
            bool registered = APIShared.Lobby.LobbyLaunchGuards.TryRegister(owner, "reject-once", context =>
            {
                if (!armed || context.Command != "Play" || context.Lobby != Lobby) return null;
                rejected++;
                return "Coop launch rejection fixture";
            }, out string reason, int.MinValue);
            Runner.Require(registered, reason);
            registered = APIShared.Lobby.LobbyActionEvents.TryRegisterObserver(owner, "observe-rejection", action =>
            {
                if (armed && action.Command == "Play" && !action.OriginalInvoked) observed++;
            }, out reason);
            Runner.Require(registered, reason);
            try { Lobby.ButtonClicked("Play"); }
            finally { armed = false; }
            Runner.Require(rejected == 1 && observed == 1, "Expected exactly one rejected Play without Vanilla");
            CheckNoCoopLaunch();
            AcceptLog.Info("COOP_REJECTED guard=" + rejected + " observed=" + observed);
        }

        private static IEnumerable<Wait> ExpectNoCoopLaunch(Step step)
        {
            // The partner has acknowledged the veto. Allow a misordered launch packet to arrive.
            yield return new Delay(2500);
            CheckNoCoopLaunch();
        }

        private static void CheckNoCoopLaunch()
        {
            const string root = "ExtendedData.TrailIntegration::runtime.";
            var pending = (bool)GameSteps.ResolveStatic(root + "coopLaunchPending");
            var preset = GameSteps.ResolveStatic(root + "missionSettingsCoordinator.missionPresetLifecycle.PendingLaunch");
            Runner.Require(!pending && preset.ToString() == "None" && LobbyReady() && HumanMembers() == 2,
                "Unexpected Coop launch pending=" + pending + " preset=" + preset);
            AcceptLog.Info("COOP_NO_PENDING host=" + Lobby.currentLobby.isHost + " preset=" + preset);
        }

        // Ready in the Steam lobby can precede the partner's report for the newly
        // selected mission. Use the same roster and status comparison as Play.
        private static IEnumerable<Wait> WaitPackageReady(Step step)
        {
            var runtime = GameSteps.ResolveStatic("ExtendedData.TrailIntegration::runtime");
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var roster = runtime.GetType().GetMethod("GetHumanPackageStates", flags);
            var ready = runtime.GetType().GetMethod("AreAllHumanPlayersPackageReady", flags);
            Runner.Require(roster != null && ready?.ReturnType == typeof(bool), "Missing Coop package readiness checks");
            var lobby = Lobby.currentLobby;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            long next = 0;
            yield return new Until("matching Coop package receipts on both PCs", () =>
            {
                if (watch.ElapsedMilliseconds < next) return false;
                next = watch.ElapsedMilliseconds + 150;
                Runner.Require(ReferenceEquals(lobby, Lobby.currentLobby) && lobby.isHost && HumanMembers() == 2,
                    "Coop lobby changed before package confirmation");
                var states = (ICollection)roster.Invoke(runtime, new object[] { Lobby });
                return states.Count == 2 && (bool)ready.Invoke(runtime, new object[] { states });
            });
        }

        private static IEnumerable<Wait> ExpectExtendedDataCoopMission(Step step)
        {
            int mission = step.Int(0);
            var context = FrameworkPlugin.LastContext;
            Runner.Require(context != null && context.Mode.Kind == GameModeKind.CoopTrail &&
                context.Mode.IsRealMultiplayer && context.Mode.RealNetworkGameMembers == 2 &&
                context.Mode.CustomizedMissionId == mission && !context.IsSave,
                "Expected the selected ExtendedData mission with two real players.");
            Runner.Require(File.Exists(context.FilePath), "The started mission map file is missing: " + context.FilePath);
            string actual;
            using (var stream = File.OpenRead(context.FilePath))
            using (var hash = SHA256.Create())
                actual = BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
            Runner.Require(string.Equals(actual, step.Arg(1), StringComparison.OrdinalIgnoreCase),
                "The actual mission map hash did not match the test package: " + actual);
            AcceptLog.Info("COOP_EXTENDED_MISSION mission=" + mission + " map=" + context.MapName +
                " sha256=" + actual + " mode=" + context.Mode.ToDiagnosticString());
            yield break;
        }
    }
}
