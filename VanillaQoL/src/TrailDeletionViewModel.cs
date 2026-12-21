using BepInEx.Logging;
using CrusaderDE;
using Noesis;

using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using Path = System.IO.Path;

namespace VanillaQoL
{
    public sealed class TrailDeletionViewModel
    {
        private readonly ManualLogSource log;
        private readonly LocalOptions settings;
        private ListView importList;
        internal static TrailDeletionViewModel Current { get; private set; }

        internal TrailDeletionViewModel(ManualLogSource log, LocalOptions settings)
        {
            this.log = log;
            this.settings = settings;
            Current = this;
        }

        private bool Enabled => settings.EnableClientFeatures;
        internal static void Attach(FRONT_ManageTrail __instance)
        {
            if (!(__instance.FindName("ImportList") is ListView list)) return;
            list.PreviewKeyDown += Current.ListKey;
            if(ContextMenuService.GetContextMenu(list)!=null) return;
            var menu=new ContextMenu();
            var remove=new MenuItem {Header=FatControler.locale=="dede" ? "Auswahl löschen …" : "Delete selection …"};
            menu.Items.Add(remove);
            menu.Opened+=(sender,args)=>{ Current.importList=list; remove.IsEnabled=Current.CanDelete(); };
            remove.Click+=(sender,args)=>Current.DeleteFromList(list);
            ContextMenuService.SetContextMenu(list,menu);
        }

        private void ListKey(object sender, KeyEventArgs args)
        {
            if (args.Key == Key.Delete && sender is ListView list && DeleteFromList(list)) args.Handled=true;
        }

        private bool DeleteFromList(ListView list)
        {
            if (!list.IsVisible ||
                MainViewModel.Instance.Show_HUD_Confirmation ||
                MainViewModel.Instance.Show_HUD_ConfirmationMP || MainViewModel.Instance.Show_HUD_ConfirmationSands ||
                MainViewModel.Instance.Show_HUD_ConfirmationSM) return false;
            importList = list;
            if (!CanDelete()) return false;
            DeleteSelected();
            return true;
        }

        private void Refresh() { }
        private bool CanDelete() => Enabled && TryResolve(importList?.SelectedItem as FileRow, out _);

        private bool TryResolve(FileRow row, out string path)
        {
            path = null;
            if (row == null || string.IsNullOrWhiteSpace(row.Text1))
                return false;
            try
            {
                string root = ConfigSettings.GetUserCustomTrailsPath();
                MapFileManager.CustomTrailInfo source = row.trail;
                if (source == null)
                {
                    var matches = MapFileManager.Instance.GetCustomTrails()
                        .Where(item => string.Equals(item.Name, row.Text1, StringComparison.Ordinal)).ToArray();
                    if (matches.Length != 1) return false;
                    source = matches[0];
                }
                if (!string.Equals(source.Name, row.Text1, StringComparison.Ordinal)) return false;
                string sourcePath = string.IsNullOrWhiteSpace(source.FullPath)
                    ? Path.Combine(root, source.Name) : source.FullPath;
                return TrailDeletionPolicy.TryResolve(source.Name, sourcePath, source.workshop, root, out path);
            }
            catch (Exception) { return false; }
        }

        private void DeleteSelected()
        {
            FileRow row = importList?.SelectedItem as FileRow;
            if (!Enabled || !TryResolve(row, out string path)) return;
            ListView list = importList;
            try
            {
                HUD_ConfirmationPopup.ShowConfirmationMessage(
                    SerpLocalization.Get("VanillaQoL.DeleteTrailConfirmTitle"),
                    () => DeleteConfirmed(list, row, path), Refresh,
                    SerpLocalization.Get("VanillaQoL.DeleteTrailConfirmMessage", "TrailName", row.Text1),
                    MPConf: true, tall: true);
            }
            catch (Exception exception) { ShowError(row.Text1, exception); }
        }

        private void DeleteConfirmed(ListView list, FileRow row, string requestedPath)
        {
            try
            {
                var rows = list.ItemsSource as ObservableCollection<FileRow>;
                if (!Enabled || rows == null || !rows.Contains(row) ||
                    !TryResolve(row, out string currentPath) ||
                    !string.Equals(currentPath, requestedPath, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The confirmed Trail source is no longer available or safe.");
                TrailDeletionPolicy.Delete(row.Text1, requestedPath, false, ConfigSettings.GetUserCustomTrailsPath());
                    Shared.DebugLogHelper.LogInfo(log, $"Vanilla QoL permanently deleted local Trail [{requestedPath}]; no backup created.");
                rows.Remove(row);
                list.SelectedItem = null;
                if (FRONT_ManageTrail.Instance.FindName("ImportImportButton") is Button importButton)
                {
                    importButton.IsEnabled = false;
                    importButton.Opacity = 0.7f;
                }
                if (FRONT_ManageTrail.Instance.FindName("Import") is Button openButton)
                {
                    openButton.IsEnabled = rows.Count > 0;
                    openButton.Opacity = rows.Count > 0 ? 1f : 0.7f;
                }
                MapFileManager.Instance.RescanCustomTrailsFolder();
            }
            catch (Exception exception) { ShowError(row.Text1, exception); }
            finally { Refresh(); }
        }

        private void ShowError(string name, Exception exception)
        {
            Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/TrailDeletionViewModel/ShowError.trail-deletion-failed", $"Vanilla QoL Trail deletion failed for [{name}]: {exception}");
            try
            {
                HUD_ConfirmationPopup.ShowConfirmationOKMessage(
                    SerpLocalization.Get("VanillaQoL.DeleteTrailErrorTitle"), () => { },
                    SerpLocalization.Get("VanillaQoL.DeleteTrailErrorMessage", "TrailName", name));
                MainViewModel.Instance.Show_HUD_Confirmation = false;
                MainViewModel.Instance.Show_HUD_ConfirmationMP = true;
                MainViewModel.Instance.FrontEndMenu.UpdateFrontMenuPopupScale();
            }
            catch (Exception popupException)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/TrailDeletionViewModel/ShowError.could-not-display-trail", "Vanilla QoL could not display the Trail deletion error: " + popupException);
            }
        }
    }
}
