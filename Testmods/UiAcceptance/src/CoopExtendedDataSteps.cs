using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using APIShared.GameModes;
using CrusaderDE;
using SHCDESE.API;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string ExtendedDataSettingsPath = "ExtendedData.ExtendedDataPlugin::runtime.settings";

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

        private static IEnumerable<Wait> ExpectExtendedDataCoopMission(Step step)
        {
            int mission = step.Int(0);
            var context = UiAcceptancePlugin.LastContext;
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
