using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Input;
using APIShared;
using CrusaderDE;
using Noesis;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace UiAcceptance
{
    internal static partial class LobbySteps
    {
        private const string CastleHudName = "CastlePlannerBlueprintHud";
        private const string CastleAsset = "Community_wolf1.aivjson";
        private const BindingFlags CastlePrivate = BindingFlags.Static | BindingFlags.NonPublic;
        private static MissionContext castleSource;
        private static int[] castleHumans, castleBefore;

        internal static void RegisterCastlePlannerChecks()
        {
            Runner.Register("CastlePlanner.PreparePreview", PrepareCastlePreview);
            Runner.Register("CastlePlanner.ArmRestartStall", ArmCastleRestartStall);
            Runner.Register("CastlePlanner.ConfirmPreview", ConfirmCastlePreview);
            Runner.Register("CastlePlanner.ExpectRestart", ExpectCastleRestart);
        }

        private static IEnumerable<Wait> PrepareCastlePreview(Step step)
        {
            string map = step.Arg(0);
            int angle = step.Int(1);
            var source = UiAcceptancePlugin.Missions.Current;
            Runner.Require(source?.Mode.IsRealMultiplayer == true && source.Mode.RealNetworkGameMembers == 2 &&
                source.LocalPlayerId.HasValue && !source.IsSave && !source.IsRestart &&
                string.Equals(CastleMapName(source), map, StringComparison.OrdinalIgnoreCase),
                "castle preview did not start in the expected original multiplayer map");
            castleSource = source;
            var members = Platform_Multiplayer.Instance.gameMembers;
            castleHumans = members.Where(member => member != null && !member.skirmishAI && !member.kicked)
                .Select(member => member.playerID).OrderBy(id => id).ToArray();
            Runner.Require(castleHumans.Length == 2 && castleHumans.Distinct().Count() == 2 &&
                castleHumans.Contains(source.LocalPlayerId.Value), "the preview has no two distinct active human slots");
            castleBefore = CastleBuildings(out _);
            var preview = CastleRuntime("previewRuntime");
            var view = MainViewModel.Instance;
            FrameworkElement root = null;
            yield return new Until("visible CastlePlanner selection after the multiplayer connection blackout", () =>
            {
                if (view.Show_HUD_Briefing)
                {
                    if (view.ButtonBriefingResumeCommand?.CanExecute(null) == true)
                        view.ButtonBriefingResumeCommand.Execute(null);
                    return false;
                }
                root = CastleHud();
                return !view.Show_MP_LoadingBlack && !view.Show_BlackOut &&
                    root?.IsVisible == true && (bool)CastleRead(preview, "CanConfirm");
            });
            yield return NextFrame.Instance;

            var searchSurface = CastleElement<FrameworkElement>(root, "CastlePlannerCastleOpenSurface");
            Runner.Require(searchSurface?.IsVisible == true && searchSurface.ActualWidth > 0, "missing CastlePlanner selection surface");
            foreach (var wait in InputSteps.ClickElement(searchSurface, "CastlePlanner search")) yield return wait;
            var popup = CastleElement<Popup>(root, "CastlePlannerCastleSearchPopup");
            var query = CastleElement<TextBox>(root, "CastlePlannerCastleSearchTextBox");
            var list = CastleElement<ListBox>(root, "CastlePlannerCastleSearchResults");
            yield return new Until("the CastlePlanner search popup", () => popup?.IsOpen == true && query?.IsVisible == true && list?.IsVisible == true);
            var choices = (IEnumerable<string>)CastleRead(preview, "CastleChoices");
            string castle = choices.SingleOrDefault(value =>
                value.StartsWith("[Vanilla] ", StringComparison.Ordinal) && value.EndsWith(CastleAsset, StringComparison.OrdinalIgnoreCase));
            Runner.Require(castle != null, "the packaged vanilla castle is missing from CastlePlanner's preview choices");
            var settings = CastleRuntime("processSettings");
            var displayName = settings.GetType().GetMethod("GetCastleDisplayName", BindingFlags.Instance | BindingFlags.NonPublic);
            string display = displayName?.Invoke(settings, new object[] { castle }) as string;
            Runner.Require(!string.IsNullOrWhiteSpace(display), "CastlePlanner did not provide the castle's displayed name");
            // Opening the popup seeds the textbox with the current choice but leaves the list unfiltered.
            // A persisted choice matching the test castle needs an actual text change to start filtering.
            string initialText = query.Text;
            query.Text = string.Empty;
            yield return NextFrame.Instance;
            query.Text = display;
            yield return NextFrame.Instance;
            AcceptLog.Info($"CASTLE_MP_SEARCH role={Runner.Active.Role} choice={castle} initial={initialText} " +
                $"open={popup.IsOpen} text={query.Text} results={list.Items.Count}");
            ListBoxItem option = null;
            yield return new Until("the rendered built-in castle search result", () =>
            {
                for (int i = 0; i < list.Items.Count; i++)
                {
                    if (!(list.Items[i] is string entry) || !string.Equals(entry, display, StringComparison.Ordinal)) continue;
                    option = list.ItemContainerGenerator.ContainerFromIndex(i) as ListBoxItem;
                    return option?.IsVisible == true && option.ActualWidth > 0 && option.ActualHeight > 0;
                }
                return false;
            });
            foreach (var wait in InputSteps.ClickElement(option, "CastlePlanner " + CastleAsset)) yield return wait;
            yield return new Until("the ordinary selection closed the search and updated the production preview", () =>
                !popup.IsOpen && CastleRead(preview, "SelectedChoice") is string choice &&
                string.Equals(choice, castle, StringComparison.Ordinal));

            var rotation = CastleElement<ComboBox>(root, "CastlePlannerRotationComboBox");
            yield return new Until("the CastlePlanner rotation selector", () =>
                rotation?.IsVisible == true && rotation.IsEnabled && rotation.Items.Count > 1);
            string suffix = "(" + angle.ToString(CultureInfo.InvariantCulture) + "°)";
            string direction = rotation.Items.Cast<object>().OfType<string>()
                .SingleOrDefault(item => item.EndsWith(suffix, StringComparison.Ordinal));
            Runner.Require(direction != null, "CastlePlanner rotation choice is unavailable: " + angle);
            rotation.SelectedItem = direction;
            int rendering = 0;
            yield return new Until("an uncovered world and active castle preview renderers for the chosen rotation", () =>
                !view.Show_MP_LoadingBlack && !view.Show_BlackOut && root.IsVisible &&
                (int)CastleRead(preview, "SelectedNativeRotation") == angle / 45 && (rendering = CastleRendererCount(angle)) > 0);
            yield return NextFrame.Instance;
            Runner.Require(!view.Show_MP_LoadingBlack && !view.Show_BlackOut && root.IsVisible,
                "the castle preview became covered before its screenshot");
            AcceptLog.Info($"CASTLE_MP_PREVIEW session={source.SessionId} slot={source.LocalPlayerId} map={map} " +
                $"choice={CastleRead(preview, "SelectedChoice")} rotation={angle} renderers={rendering}");
            GameSteps.CaptureScreenshot("castle-preview-" + Runner.Active.Role);
            yield return new Delay(350);
        }

        private static IEnumerable<Wait> ArmCastleRestartStall(Step step)
        {
            RequireCastleSource();
            Runner.Require(string.Equals(CastleMapName(castleSource), StableMap, StringComparison.OrdinalIgnoreCase),
                "the stall proof requires the Cyclades fixture");
            var ai = Platform_Multiplayer.Instance.gameMembers.Single(member => member != null && member.skirmishAI && !member.kicked);
            // The first native prebuild is already finished while the CastlePlanner preview is paused.
            // This trial observes the free AIV build executed by the commit's linked replacement mission.
            StableProbe.Arm(ai.playerID, true);
            yield break;
        }

        private static IEnumerable<Wait> ConfirmCastlePreview(Step step)
        {
            RequireCastleSource();
            Button confirm = null;
            yield return new Until("the visible CastlePlanner confirmation button", () =>
            {
                var hud = CastleHud();
                var model = hud?.DataContext;
                if (model == null || !(CastleRead(model, "ConfirmCastleCommand") is ICommand command)) return false;
                string label = CastleRead(model, "ConfirmCastleText") as string;
                confirm = FindCastleConfirm(hud, command, label);
                return confirm?.IsVisible == true && confirm.IsEnabled && confirm.ActualWidth > 0 &&
                    confirm.Command.CanExecute(confirm.CommandParameter);
            });
            foreach (var wait in InputSteps.ClickElement(confirm, "CastlePlanner Confirm castle")) yield return wait;
            yield return new Until("the user's CastlePlanner confirmation accepted", () =>
                UiAcceptancePlugin.Missions.Current?.SessionId != castleSource.SessionId ||
                !(bool)CastleRead(CastleRuntime("previewRuntime"), "CanConfirm"));
            AcceptLog.Info($"CASTLE_MP_CONFIRMED source={castleSource.SessionId} slot={castleSource.LocalPlayerId}");
        }

        private static IEnumerable<Wait> ExpectCastleRestart(Step step)
        {
            Runner.Require(castleSource != null, "the preview source mission was not captured");
            MissionContext restarted = null;
            yield return new Until("same-process replacement of the confirmed CastlePlanner source", () =>
            {
                restarted = UiAcceptancePlugin.Missions.Current;
                return restarted != null && restarted.SessionId != castleSource.SessionId;
            });
            Runner.Require(restarted.IsRestart && restarted.RestartedFromSessionId == castleSource.SessionId &&
                restarted.Mode.IsRealMultiplayer && !restarted.IsSave &&
                restarted.LocalPlayerId == castleSource.LocalPlayerId &&
                string.Equals(CastleMapName(restarted), CastleMapName(castleSource), StringComparison.OrdinalIgnoreCase),
                $"the replacement is not a linked restart of {castleSource.SessionId} ({CastleMapName(castleSource)}); " +
                $"current={restarted.SessionId} restart={restarted.IsRestart} from={restarted.RestartedFromSessionId} map={CastleMapName(restarted)}");
            int beforeTicks = Volatile.Read(ref UiAcceptancePlugin.Ticks);
            yield return new Until("the linked replacement advances and leaves CastlePlanner preview", () =>
            {
                var main = MainViewModel.Instance;
                if (main.Show_HUD_Briefing && main.ButtonBriefingResumeCommand?.CanExecute(null) == true)
                    main.ButtonBriefingResumeCommand.Execute(null);
                return Volatile.Read(ref UiAcceptancePlugin.Ticks) - beforeTicks >= 45 &&
                    !(bool)CastleRead(CastleRuntime("previewRuntime"), "IsPreviewActive");
            });
            var after = CastleBuildings(out string digest);
            Runner.Require(after.Zip(castleBefore, (current, original) => current > original).All(increased => increased),
                $"a confirmed castle did not spawn for both human slots: before={string.Join(",", castleBefore)} after={string.Join(",", after)}");
            AcceptLog.Info($"CASTLE_MP_RESTART source={castleSource.SessionId} replacement={restarted.SessionId} from={restarted.RestartedFromSessionId} " +
                $"isRestart={restarted.IsRestart} map={CastleMapName(restarted)} players={string.Join(",", castleHumans)} " +
                $"before={string.Join(",", castleBefore)} buildings={string.Join(",", after)} layout={digest}");
            GameSteps.CaptureScreenshot("castle-after-restart-" + Runner.Active.Role);
            yield return new Delay(350);
        }

        private static void RequireCastleSource() =>
            Runner.Require(castleSource != null && UiAcceptancePlugin.Missions.Current?.SessionId == castleSource.SessionId,
                "the captured CastlePlanner preview source is no longer active");

        private static FrameworkElement CastleHud() => GameXAMLManagerAPI.Instance.FindGlobalElement(CastleHudName);

        private static T CastleElement<T>(FrameworkElement root, string name) where T : FrameworkElement =>
            root?.FindName(name) as T ?? GameXAMLManagerAPI.Instance.FindGlobalElement(name) as T;

        private static Button FindCastleConfirm(DependencyObject root, ICommand command, string label)
        {
            if (root is Button button && button.Command != null &&
                (ReferenceEquals(button.Command, command) || button.Content is string title && title == label)) return button;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var match = FindCastleConfirm(VisualTreeHelper.GetChild(root, i), command, label);
                if (match != null) return match;
            }
            return null;
        }

        private static object CastleRuntime(string field)
        {
            Type plugin = GameSteps.FindType("CastlePlanner.CastlePlannerPlugin");
            return plugin?.GetField(field, CastlePrivate)?.GetValue(null) ??
                throw new StepFailure("CastlePlanner runtime unavailable: " + field);
        }

        private static object CastleRead(object owner, string member) =>
            GameSteps.Read(owner.GetType(), owner, member, BindingFlags.Instance);

        private static string CastleMapName(MissionContext mission) =>
            System.IO.Path.GetFileName(string.IsNullOrEmpty(mission.FilePath) ? mission.MapName : mission.FilePath);

        private static int CastleRendererCount(int angle)
        {
            var controller = CastleRuntime("blueprintRuntime");
            var renderer = CastleRead(controller, "renderer");
            if (renderer == null || !(CastleRead(renderer, "overlayRoot") is GameObject overlay) ||
                overlay == null || !overlay.activeInHierarchy) return 0;
            var layout = CastleRead(renderer, "renderedLayout");
            if (layout == null || !ReferenceEquals(layout, CastleRead(controller, "layout")) ||
                Convert.ToInt32(CastleRead(layout, "CastleRotation"), CultureInfo.InvariantCulture) != angle) return 0;
            return overlay.GetComponentsInChildren<UnityEngine.Renderer>(false).Count(item => item.enabled && item.gameObject.activeInHierarchy);
        }

        private static unsafe int[] CastleBuildings(out string digest)
        {
            var counts = new int[castleHumans.Length];
            var details = new List<string>();
            lock (HuntSteps.Engine())
            {
                var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                foreach (ref var building in buildings)
                {
                    int slot = Array.IndexOf(castleHumans, (int)building.r_PlayerIdOwner);
                    if (slot < 0 || building.r_AliveState != AliveState.IsAlive) continue;
                    counts[slot]++;
                    details.Add(FormattableString.Invariant($"{castleHumans[slot]}/{(int)building.r_BuildingType}/{building.r_TilePositionXBegin},{building.r_TilePositionYBegin}"));
                }
            }
            details.Sort(StringComparer.Ordinal);
            using (var hash = System.Security.Cryptography.SHA256.Create())
                digest = BitConverter.ToString(hash.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join(";", details)))).Replace("-", "");
            return counts;
        }
    }
}
