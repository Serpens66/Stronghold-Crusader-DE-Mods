// Feature: Add editable Vanilla maps to editor load dialogs and protect their source files.
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using Noesis;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace VanillaQoL
{
    internal sealed class VanillaMapEditorHook
    {
        private delegate void PopulateListDelegate(HUD_LoadSaveRequester self);
        private delegate void FileListHeaderClickedDelegate(
            HUD_LoadSaveRequester self,
            object sender,
            RoutedEventArgs args);
        private delegate List<FileHeader> GetMapEditableMapsDelegate(
            MapFileManager self,
            int sortMode,
            bool sortAscend);
        private delegate void SaveSaveGameOrMapDelegate(
            EditorDirector self,
            string path,
            string mapName,
            bool lockMap,
            bool tempLockOnly,
            bool mapSave);

        private static readonly FieldInfo RequesterTypeField = FindRequiredField(
            typeof(HUD_LoadSaveRequester),
            "requesterType");
        private static readonly FieldInfo FileListField = FindRequiredField(
            typeof(HUD_LoadSaveRequester),
            "RefFileLists");
        private static readonly FieldInfo ActionButtonField = FindRequiredField(
            typeof(HUD_LoadSaveRequester),
            "RefActionButton");
        private static readonly FieldInfo SelectedHeaderField = FindRequiredField(
            typeof(HUD_LoadSaveRequester),
            "selectedHeader");
        private static readonly FieldInfo HeaderListField = FindRequiredField(
            typeof(HUD_LoadSaveRequester),
            "headerlist");
        private static readonly FieldInfo PanelActiveField = FindRequiredField(
            typeof(HUD_LoadSaveRequester),
            "panelActive");
        private static readonly MethodInfo PopulateListMethod = FindRequiredMethod(
            typeof(HUD_LoadSaveRequester),
            "populateList");
        private static readonly MethodInfo SortListMethod = FindRequiredMethod(
            typeof(MapFileManager),
            "SortList",
            typeof(List<FileHeader>),
            typeof(int),
            typeof(bool));

        [ThreadStatic]
        private static int loadEditorMapPopulateDepth;

        [ThreadStatic]
        private static int editorMapPopulateDepth;

        private readonly ManualLogSource log;
        private readonly LocalOptions settings;
        private readonly Dictionary<ListView, HUD_LoadSaveRequester> requesterByList =
            new Dictionary<ListView, HUD_LoadSaveRequester>();
        private readonly Dictionary<HUD_LoadSaveRequester, PlayerCountSortState> playerSortByRequester =
            new Dictionary<HUD_LoadSaveRequester, PlayerCountSortState>();
        private Hook populateListHook;
        private Hook fileListHeaderClickedHook;
        private Hook editableMapsHook;
        private Hook saveMapHook;
        private PopulateListDelegate populateListOriginal;
        private FileListHeaderClickedDelegate fileListHeaderClickedOriginal;
        private GetMapEditableMapsDelegate editableMapsOriginal;
        private SaveSaveGameOrMapDelegate saveMapOriginal;
        private bool listFailureLogged;
        private bool saveFailureLogged;
        private bool uiFailureLogged;
        private HUD_LoadSaveRequester activeRequester;

        internal VanillaMapEditorHook(ManualLogSource log, LocalOptions settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));

            try
            {
                populateListHook = new Hook(
                    FindRequiredMethod(typeof(HUD_LoadSaveRequester), "populateList"),
                    (PopulateListDelegate)PopulateListHook);
                populateListOriginal = populateListHook.GenerateTrampoline<PopulateListDelegate>();

                fileListHeaderClickedHook = new Hook(
                    FindRequiredMethod(
                        typeof(HUD_LoadSaveRequester),
                        "FileListHeaderClickedHandler",
                        typeof(object),
                        typeof(RoutedEventArgs)),
                    (FileListHeaderClickedDelegate)FileListHeaderClickedHook);
                fileListHeaderClickedOriginal =
                    fileListHeaderClickedHook.GenerateTrampoline<FileListHeaderClickedDelegate>();

                editableMapsHook = new Hook(
                    FindRequiredMethod(
                        typeof(MapFileManager),
                        nameof(MapFileManager.GetMapEditableMaps),
                        typeof(int),
                        typeof(bool)),
                    (GetMapEditableMapsDelegate)GetMapEditableMapsHook);
                editableMapsOriginal = editableMapsHook.GenerateTrampoline<GetMapEditableMapsDelegate>();

                saveMapHook = new Hook(
                    FindRequiredMethod(
                        typeof(EditorDirector),
                        nameof(EditorDirector.SaveSaveGameOrMap),
                        typeof(string),
                        typeof(string),
                        typeof(bool),
                        typeof(bool),
                        typeof(bool)),
                    (SaveSaveGameOrMapDelegate)SaveSaveGameOrMapHook);
                saveMapOriginal = saveMapHook.GenerateTrampoline<SaveSaveGameOrMapDelegate>();

            }
            catch
            {
                DisposeHook(ref saveMapHook);
                DisposeHook(ref editableMapsHook);
                DisposeHook(ref fileListHeaderClickedHook);
                DisposeHook(ref populateListHook);
                throw;
            }
        }

        private bool FeatureEnabled => settings.EnableClientFeatures;

        private bool preserveOriginalMapProtection;
        private bool OriginalMapProtectionEnabled => FeatureEnabled || preserveOriginalMapProtection;
        private bool DialogControlsEnabled => FeatureEnabled;

        private bool ShouldShowBuiltIns => DialogControlsEnabled;

        private void PopulateListHook(HUD_LoadSaveRequester self)
        {
            Enums.RequesterTypes requesterType = GetRequesterType(self);
            bool editorMapRequester = IsEditorMapRequester(requesterType);
            bool loadSaveRequester = IsLoadSaveRequester(requesterType);
            bool exposeBuiltIns = VanillaMapEditorPolicy.ShouldExposeBuiltIns(
                ShouldShowBuiltIns,
                requesterType == Enums.RequesterTypes.LoadEditorMap);
            if (editorMapRequester)
                editorMapPopulateDepth++;
            if (exposeBuiltIns)
            {
                // Once this process exposed original maps, a later Client toggle must not
                // permit an already opened original to be overwritten by an outstanding save.
                preserveOriginalMapProtection = true;
                loadEditorMapPopulateDepth++;
            }

            try
            {
                activeRequester = self;
                RefreshUiState();
                if (editorMapRequester || loadSaveRequester)
                {
                    AttachRequester(self);
                    if (editorMapRequester)
                        ResetPlayerSortForNewDialog(self);
                }
                populateListOriginal(self);
                if (loadSaveRequester)
                    RemoveMissingSaveRows(self);
                if (requesterType == Enums.RequesterTypes.LoadEditorMap)
                    ApplyPlayerCountSort(self);
            }
            finally
            {
                if (exposeBuiltIns)
                    loadEditorMapPopulateDepth--;
                if (editorMapRequester)
                    editorMapPopulateDepth--;
            }

            RefreshUiState();
        }

        private void FileListHeaderClickedHook(
            HUD_LoadSaveRequester self,
            object sender,
            RoutedEventArgs args)
        {
            if (playerSortByRequester.TryGetValue(self, out PlayerCountSortState state))
                state.Active = false;
            fileListHeaderClickedOriginal(self, sender, args);
        }

        private List<FileHeader> GetMapEditableMapsHook(
            MapFileManager self,
            int sortMode,
            bool sortAscend)
        {
            List<FileHeader> vanilla = editableMapsOriginal(self, sortMode, sortAscend);
            if (!FeatureEnabled || editorMapPopulateDepth <= 0)
                return vanilla;

            try
            {
                vanilla = VanillaMapEditorPolicy.RemoveMissingUserMaps(
                    vanilla,
                    header => header.builtinMap,
                    header => header.filePath,
                    File.Exists);
                if (loadEditorMapPopulateDepth <= 0)
                    return vanilla;

                IEnumerable<IEnumerable<FileHeader>> builtInGroups = new[]
                {
                    self.GetFreebuildMaps(sortMode, sortAscend, true, false, false),
                    self.GetInvasionMaps(sortMode, sortAscend, true, false, false),
                    self.GetMultiplayerMaps(sortMode, sortAscend, 0, true, false, false),
                };
                return VanillaMapEditorPolicy.MergeEditableBuiltIns(
                    vanilla,
                    builtInGroups,
                    header => header.builtinMap,
                    header => header.isMapEditable(),
                    header => header.filePath,
                    merged => SortWithVanilla(self, merged, sortMode, sortAscend));
            }
            catch (Exception ex)
            {
                if (!listFailureLogged)
                {
                    listFailureLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/VanillaMapEditorHook/GetMapEditableMapsHook", $"Vanilla QoL could not add Vanilla maps to the editor; Vanilla's user-map list remains active: {ex}");
                }
                return vanilla;
            }
        }

        private void SaveSaveGameOrMapHook(
            EditorDirector self,
            string path,
            string mapName,
            bool lockMap,
            bool tempLockOnly,
            bool mapSave)
        {
            string safePath = path;
            try
            {
                safePath = VanillaMapEditorPolicy.ResolveProtectedSavePath(
                    path,
                    System.IO.Path.Combine(Application.streamingAssetsPath, "Maps"),
                    ConfigSettings.GetUserMapsPath(),
                    OriginalMapProtectionEnabled,
                    mapSave);
                if (!string.Equals(safePath, path, StringComparison.OrdinalIgnoreCase))
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "VanillaQoL/VanillaMapEditorHook/SaveSaveGameOrMapHook.redirected-protected-vanilla-map", $"Vanilla QoL redirected a protected Vanilla map save from [{path}] to [{safePath}].");
                }
            }
            catch (Exception ex)
            {
                if (!saveFailureLogged)
                {
                    saveFailureLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/VanillaMapEditorHook/SaveSaveGameOrMapHook.could-not-validate-map", $"Vanilla QoL could not validate map save path [{path}]; save cancelled: {ex}");
                }
                return;
            }

            saveMapOriginal(self, safePath, mapName, lockMap, tempLockOnly, mapSave);
        }

        private void AttachRequester(HUD_LoadSaveRequester requester)
        {
            try
            {
                ListView list = (ListView)FileListField.GetValue(requester);
                if (list == null)
                    return;

                if (!requesterByList.ContainsKey(list))
                {
                    requesterByList.Add(list, requester);
                    list.SelectionChanged += RequesterSelectionChanged;
                    list.PreviewKeyDown += ListKey;
                    var bar=ListTools.Add(list);
                    if(bar!=null)
                    {
                        var removeButton=ListTools.Action(bar,PartyMenu.T("Auswahl löschen …","Delete selection …"),()=>HandleListCommand(list,Key.Delete));
                        var info=new TextBlock{FontSize=14,Foreground=new SolidColorBrush(Colors.White),VerticalAlignment=VerticalAlignment.Center,MaxWidth=260};
                        bar.Children.Add(info);
                        void Sync()
                        {
                            if(!list.IsVisible) return;
                            activeRequester=requester;
                            bool mp=IsMultiplayerSaveRequester(GetRequesterType(requester));
                            removeButton.Visibility=mp?Visibility.Visible:Visibility.Collapsed;
                            removeButton.IsEnabled=mp && list.SelectedItem!=null && CanDeleteSelectedSave();
                            info.Text=mp?ReadSelectedSaveMapName():"";
                        }
                        list.IsVisibleChanged+=(s,e)=>Sync();
                        list.SelectionChanged+=(s,e)=>Sync();
                        Sync();
                    }
                    if(ContextMenuService.GetContextMenu(list)==null)
                    {
                        bool de=FatControler.locale=="dede";
                        var menu=new Noesis.ContextMenu();
                        var remove=new MenuItem {Header=de ? "Auswahl löschen …" : "Delete selection …"};
                        remove.Click+=(sender,args)=>HandleListCommand(list,Key.Delete);
                        menu.Items.Add(remove);
                        var sort=new MenuItem {Header=de ? "Nach Spielerzahl sortieren" : "Sort by player count"};
                        sort.Click+=(sender,args)=>HandleListCommand(list,Key.F6);
                        menu.Items.Add(sort);
                        menu.Opened+=(sender,args)=>{
                            activeRequester=requester;
                            remove.IsEnabled=list.SelectedItem!=null && (CanDeleteSelectedMap() || CanDeleteSelectedSave());
                            sort.Visibility=GetRequesterType(requester)==Enums.RequesterTypes.LoadEditorMap ? Visibility.Visible : Visibility.Collapsed;
                        };
                        ContextMenuService.SetContextMenu(list,menu);
                    }
                }

                if (!playerSortByRequester.ContainsKey(requester))
                    playerSortByRequester.Add(requester, new PlayerCountSortState());
            }
            catch (Exception ex)
            {
                LogUiFailure("attach the map-menu handlers", ex);
            }
        }

        private void ResetPlayerSortForNewDialog(HUD_LoadSaveRequester requester)
        {
            if (!playerSortByRequester.TryGetValue(requester, out PlayerCountSortState state))
                return;

            if (!FeatureEnabled || !(bool)PanelActiveField.GetValue(requester))
                state.Active = false;
        }

        private void ApplyPlayerCountSort(HUD_LoadSaveRequester requester)
        {
            try
            {
                if (!FeatureEnabled ||
                    !playerSortByRequester.TryGetValue(
                        requester,
                        out PlayerCountSortState state) ||
                    !state.Active)
                {
                    return;
                }

                ListView list = (ListView)FileListField.GetValue(requester);
                ObservableCollection<FileRow> rows =
                    list?.ItemsSource as ObservableCollection<FileRow>;
                if (rows == null || rows.Count < 2)
                    return;

                List<IndexedFileRow> orderedRows = new List<IndexedFileRow>(rows.Count);
                for (int index = 0; index < rows.Count; index++)
                    orderedRows.Add(new IndexedFileRow(rows[index], index));

                orderedRows.Sort((left, right) =>
                {
                    int comparison = VanillaMapEditorPolicy.ComparePlayerCounts(
                        GetPlayerCount(left.Row),
                        GetPlayerCount(right.Row),
                        state.Ascending);
                    return comparison != 0
                        ? comparison
                        : left.OriginalIndex.CompareTo(right.OriginalIndex);
                });

                for (int targetIndex = 0; targetIndex < orderedRows.Count; targetIndex++)
                {
                    FileRow expected = orderedRows[targetIndex].Row;
                    int currentIndex = rows.IndexOf(expected);
                    if (currentIndex >= 0 && currentIndex != targetIndex)
                        rows.Move(currentIndex, targetIndex);
                }
            }
            catch (Exception ex)
            {
                LogUiFailure("apply the editor map player-count sort", ex);
            }
        }

        private static int GetPlayerCount(FileRow row) => row?.fileHeader?.maxPlayers ?? 0;

        private void RequesterSelectionChanged(object sender, SelectionChangedEventArgs args)
        {
            if (sender is ListView list && requesterByList.TryGetValue(list, out HUD_LoadSaveRequester requester))
                activeRequester = requester;
            RefreshUiState();
        }


        private bool CanDeleteSelectedMap()
        {
            return TryGetSelectedDeletableMap(out _, out _);
        }

        private bool CanDeleteSelectedSave() =>
            TryGetSelectedDeletableSave(out _, out _);

        private void DeleteSelectedSave()
        {
            if (!TryGetSelectedDeletableSave(out FileHeader header, out string safePath))
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "VanillaQoL/VanillaMapEditorHook/DeleteSelectedSave.rejected-save-deletion-because", "Vanilla QoL rejected a save deletion because the selection was not a direct user Saves file.");
                ShowDeleteSaveError(string.Empty);
                RefreshUiState();
                return;
            }

            string saveName = string.IsNullOrWhiteSpace(header.display_filename)
                ? System.IO.Path.GetFileNameWithoutExtension(safePath)
                : header.display_filename;
            HUD_LoadSaveRequester requester = activeRequester;
            try
            {
                ListView list = (ListView)FileListField.GetValue(requester);
                int selectedIndex = list?.SelectedIndex ?? -1;
                HUD_ConfirmationPopup.ShowConfirmationMessage(
                    SerpLocalization.Get("VanillaQoL.DeleteSaveConfirmTitle"),
                    () => DeleteSaveConfirmed(requester, safePath, saveName, selectedIndex),
                    RefreshUiState,
                    SerpLocalization.Get(
                        "VanillaQoL.DeleteSaveConfirmMessage",
                        "SaveName",
                        saveName));
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/VanillaMapEditorHook/DeleteSelectedSave.could-not-open-delete", $"Vanilla QoL could not open the delete confirmation for [{safePath}]: {ex}");
                ShowDeleteSaveError(saveName);
            }
        }

        private void DeleteSaveConfirmed(
            HUD_LoadSaveRequester requester,
            string requestedPath,
            string saveName,
            int deletedIndex)
        {
            try
            {
                Enums.RequesterTypes requesterType = GetRequesterType(requester);
                if (!DialogControlsEnabled ||
                    !IsLoadSaveRequester(requesterType) ||
                    !SaveDeletionPolicy.TryResolveDeletableSavePath(
                        requestedPath,
                        ConfigSettings.GetSavesPath(),
                        IsMultiplayerSaveRequester(requesterType),
                        File.Exists,
                        out string safePath))
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "VanillaQoL/VanillaMapEditorHook/DeleteSaveConfirmed.rejected-save-deletion-after", $"Vanilla QoL rejected a save deletion after confirmation because the path was no longer safe: [{requestedPath}].");
                    ShowDeleteSaveError(saveName);
                    return;
                }

                File.Delete(safePath);
                if (File.Exists(safePath))
                    throw new IOException("The save file still exists after File.Delete returned.");

                ClearDeletedSelection(requester, saveName);
                RemoveMissingSaveRows(requester);
                RefreshRequesterList(requester);
                SelectNextAvailableSave(requester, deletedIndex);
                    Shared.DebugLogHelper.LogInfo(
                        log,
                        $"Vanilla QoL permanently deleted user save [{safePath}].");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/VanillaMapEditorHook/DeleteSaveConfirmed.could-not-delete-user", $"Vanilla QoL could not delete user save [{requestedPath}]: {ex}");
                ShowDeleteSaveError(saveName);
            }
            finally
            {
                RefreshUiState();
            }
        }

        private bool TryGetSelectedDeletableSave(out FileHeader header, out string safePath)
        {
            header = null;
            safePath = null;
            try
            {
                if (!DialogControlsEnabled || activeRequester == null)
                    return false;

                Enums.RequesterTypes requesterType = GetActiveRequesterType();
                if (!IsLoadSaveRequester(requesterType))
                    return false;

                header = GetSelectedFileHeader(activeRequester);
                return header != null &&
                    SaveDeletionPolicy.TryResolveDeletableSavePath(
                        header.filePath,
                        ConfigSettings.GetSavesPath(),
                        IsMultiplayerSaveRequester(requesterType),
                        File.Exists,
                        out safePath);
            }
            catch (Exception ex)
            {
                LogUiFailure("validate the selected save for deletion", ex);
                header = null;
                safePath = null;
                return false;
            }
        }

        private void RemoveMissingSaveRows(HUD_LoadSaveRequester requester)
        {
            try
            {
                List<FileHeader> headers = (List<FileHeader>)HeaderListField.GetValue(requester);
                if (headers != null)
                {
                    for (int index = headers.Count - 1; index >= 0; index--)
                    {
                        if (!File.Exists(headers[index]?.filePath))
                            headers.RemoveAt(index);
                    }
                }

                ListView list = (ListView)FileListField.GetValue(requester);
                ObservableCollection<FileRow> rows = list?.ItemsSource as ObservableCollection<FileRow>;
                if (rows != null)
                {
                    for (int index = rows.Count - 1; index >= 0; index--)
                    {
                        if (!File.Exists(rows[index]?.fileHeader?.filePath))
                            rows.RemoveAt(index);
                    }
                }

                FileHeader selected = (FileHeader)SelectedHeaderField.GetValue(requester);
                if (selected != null && !File.Exists(selected.filePath))
                    ClearDeletedSelection(requester, selected.display_filename);
            }
            catch (Exception ex)
            {
                LogUiFailure("remove missing saves from the load dialog", ex);
            }
        }

        private void SelectNextAvailableSave(HUD_LoadSaveRequester requester, int deletedIndex)
        {
            try
            {
                if (!ReferenceEquals(activeRequester, requester) ||
                    !IsLoadSaveRequester(GetRequesterType(requester)) ||
                    !(bool)PanelActiveField.GetValue(requester))
                {
                    return;
                }

                ListView list = (ListView)FileListField.GetValue(requester);
                if (list == null)
                    return;

                bool multiplayer = IsMultiplayerSaveRequester(GetRequesterType(requester));
                string savesPath = ConfigSettings.GetSavesPath();
                int nextIndex = SaveDeletionPolicy.FindNextAvailableIndex(
                    deletedIndex,
                    list.Items.Count,
                    index =>
                    {
                        FileHeader candidate = (list.Items[index] as FileRow)?.fileHeader;
                        return candidate != null &&
                            SaveDeletionPolicy.TryResolveDeletableSavePath(
                                candidate.filePath,
                                savesPath,
                                multiplayer,
                                File.Exists,
                                out _);
                    });
                if (nextIndex < 0)
                    return;

                object nextRow = list.Items[nextIndex];
                list.SelectedItem = nextRow;
                list.ScrollIntoView(nextRow);
            }
            catch (Exception ex)
            {
                LogUiFailure("select the next save after deletion", ex);
            }
        }

        private void DeleteSelectedMap()
        {
            if (!TryGetSelectedDeletableMap(out FileHeader header, out string safePath))
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "VanillaQoL/VanillaMapEditorHook/DeleteSelectedMap.rejected-map-deletion-because", "Vanilla QoL rejected a map deletion because the selection was not a direct user Maps file.");
                ShowDeleteError(string.Empty);
                RefreshUiState();
                return;
            }

            string mapName = string.IsNullOrWhiteSpace(header.display_filename)
                ? System.IO.Path.GetFileNameWithoutExtension(safePath)
                : header.display_filename;
            HUD_LoadSaveRequester requester = activeRequester;
            try
            {
                HUD_ConfirmationPopup.ShowConfirmationMessage(
                    SerpLocalization.Get("VanillaQoL.DeleteMapConfirmTitle"),
                    () => DeleteMapConfirmed(requester, safePath, mapName),
                    RefreshUiState,
                    SerpLocalization.Get(
                        "VanillaQoL.DeleteMapConfirmMessage",
                        "MapName",
                        mapName));
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/VanillaMapEditorHook/DeleteSelectedMap.could-not-open-delete", $"Vanilla QoL could not open the delete confirmation for [{safePath}]: {ex}");
                ShowDeleteError(mapName);
            }
        }

        private void DeleteMapConfirmed(
            HUD_LoadSaveRequester requester,
            string requestedPath,
            string mapName)
        {
            try
            {
                if (!DialogControlsEnabled ||
                    !IsEditorMapRequester(GetRequesterType(requester)) ||
                    !VanillaMapEditorPolicy.TryResolveDeletableUserMapPath(
                        requestedPath,
                        ConfigSettings.GetUserMapsPath(),
                        File.Exists,
                        out string safePath))
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "VanillaQoL/VanillaMapEditorHook/DeleteMapConfirmed.rejected-map-deletion-after", $"Vanilla QoL rejected a map deletion after confirmation because the path was no longer safe: [{requestedPath}].");
                    ShowDeleteError(mapName);
                    return;
                }

                File.Delete(safePath);
                if (File.Exists(safePath))
                    throw new IOException("The map file still exists after File.Delete returned.");

                ClearDeletedSelection(requester, mapName);
                RefreshRequesterList(requester);
                    Shared.DebugLogHelper.LogInfo(
                        log,
                        $"Vanilla QoL permanently deleted user map [{safePath}].");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/VanillaMapEditorHook/DeleteMapConfirmed.could-not-delete-user", $"Vanilla QoL could not delete user map [{requestedPath}]: {ex}");
                ShowDeleteError(mapName);
            }
            finally
            {
                RefreshUiState();
            }
        }

        private bool TryGetSelectedDeletableMap(out FileHeader header, out string safePath)
        {
            header = null;
            safePath = null;
            try
            {
                Enums.RequesterTypes requesterType = GetActiveRequesterType();
                if (!DialogControlsEnabled || !IsEditorMapRequester(requesterType) || activeRequester == null)
                    return false;

                ListView list = (ListView)FileListField.GetValue(activeRequester);
                header = (list?.SelectedItem as FileRow)?.fileHeader;
                return header != null &&
                    !header.builtinMap &&
                    VanillaMapEditorPolicy.TryResolveDeletableUserMapPath(
                        header.filePath,
                        ConfigSettings.GetUserMapsPath(),
                        File.Exists,
                        out safePath);
            }
            catch (Exception ex)
            {
                LogUiFailure("validate the selected map for deletion", ex);
                header = null;
                safePath = null;
                return false;
            }
        }

        private void ClearDeletedSelection(HUD_LoadSaveRequester requester, string mapName)
        {
            if (requester == null)
                return;

            ListView list = (ListView)FileListField.GetValue(requester);
            if (list != null)
                list.SelectedItem = null;
            SelectedHeaderField.SetValue(requester, null);

            Button actionButton = (Button)ActionButtonField.GetValue(requester);
            if (actionButton != null)
                actionButton.IsEnabled = false;

            MainViewModel viewModel = MainViewModel.Instance;
            if (string.Equals(viewModel.LoadSaveFileName, mapName, StringComparison.OrdinalIgnoreCase))
                viewModel.LoadSaveFileName = string.Empty;
            viewModel.RadarRequesterImage = null;
            viewModel.Show_Radar160Border = false;
            viewModel.Show_Radar300Border = false;
            viewModel.Show_Radar500Border = false;
            viewModel.Show_Radar700Border = false;
        }

        private void RefreshRequesterList(HUD_LoadSaveRequester requester)
        {
            if (requester == null)
                return;

            try
            {
                PopulateListMethod.Invoke(requester, null);
            }
            catch (Exception ex)
            {
                LogUiFailure("refresh the load/save list", ex);
            }
        }

        private void ListKey(object sender, KeyEventArgs e)
        {
            if(sender is ListView list && HandleListCommand(list,e.Key)) e.Handled=true;
        }

        private bool HandleListCommand(ListView list, Key key)
        {
            if (!requesterByList.TryGetValue(list, out var requester) ||
                !list.IsVisible || MainViewModel.Instance.Show_HUD_Confirmation ||
                MainViewModel.Instance.Show_HUD_ConfirmationMP || MainViewModel.Instance.Show_HUD_ConfirmationSands ||
                MainViewModel.Instance.Show_HUD_ConfirmationSM) return false;
            activeRequester = requester;
            if (key == Key.Delete)
            {
                if (list.SelectedItem == null) return false;
                if (CanDeleteSelectedMap()) DeleteSelectedMap();
                else if (CanDeleteSelectedSave()) DeleteSelectedSave();
            }
            else if (key == Key.F6 && GetRequesterType(requester) == Enums.RequesterTypes.LoadEditorMap &&
                playerSortByRequester.TryGetValue(requester, out var state))
            {
                state.Ascending = state.Active && !state.Ascending;
                state.Active = true;
                RefreshRequesterList(requester);
            }
            else return false;
            return true;
        }

        private void RefreshUiState()
        {
            if (activeRequester == null || !(FileListField.GetValue(activeRequester) is ListView list)) return;
            string label = ReadSelectedSaveMapName();
            if (GetRequesterType(activeRequester) == Enums.RequesterTypes.LoadEditorMap && list.SelectedItem is FileRow row)
                label = (FatControler.locale == "dede" ? "Spieler" : "Players") + " (F6) " + GetPlayerCount(row);
            list.ToolTip = string.IsNullOrEmpty(label) ? null : label;
        }

        private string ReadSelectedSaveMapName()
        {
            try
            {
                if (!DialogControlsEnabled || !IsLoadSaveRequester(GetActiveRequesterType()))
                    return string.Empty;

                FileHeader header = GetSelectedFileHeader(activeRequester);
                string mapName = header?.standAlone_filename?.Trim();
                // Vanilla substitutes the save filename when the original map name is absent.
                if (string.IsNullOrEmpty(mapName) ||
                    string.Equals(mapName, header.fileName?.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return string.Empty;
                }

                const string mapExtension = ".map";
                if (mapName.EndsWith(mapExtension, StringComparison.OrdinalIgnoreCase))
                    mapName = mapName.Substring(0, mapName.Length - mapExtension.Length).TrimEnd();
                if (mapName.Length == 0)
                    return string.Empty;

                string description = string.Empty;
                return Translate.Instance.translateMapNames(mapName, ref description) ?? string.Empty;
            }
            catch (Exception ex)
            {
                LogUiFailure("read the selected save's map name", ex);
                return string.Empty;
            }
        }

        private static FileHeader GetSelectedFileHeader(HUD_LoadSaveRequester requester)
        {
            ListView list = (ListView)FileListField.GetValue(requester);
            return (list?.SelectedItem as FileRow)?.fileHeader;
        }

        private void ShowDeleteSaveError(string saveName)
        {
            try
            {
                string displayName = string.IsNullOrWhiteSpace(saveName)
                    ? SerpLocalization.Get("VanillaQoL.DeleteSaveUnknownName")
                    : saveName;
                HUD_ConfirmationPopup.ShowConfirmationOKMessage(
                    SerpLocalization.Get("VanillaQoL.DeleteSaveErrorTitle"),
                    RefreshUiState,
                    SerpLocalization.Get(
                        "VanillaQoL.DeleteSaveErrorMessage",
                        "SaveName",
                        displayName));
            }
            catch (Exception ex)
            {
                LogUiFailure("show the save-deletion error", ex);
            }
        }

        private void ShowDeleteError(string mapName)
        {
            try
            {
                string displayName = string.IsNullOrWhiteSpace(mapName)
                    ? SerpLocalization.Get("VanillaQoL.DeleteMapUnknownName")
                    : mapName;
                HUD_ConfirmationPopup.ShowConfirmationOKMessage(
                    SerpLocalization.Get("VanillaQoL.DeleteMapErrorTitle"),
                    RefreshUiState,
                    SerpLocalization.Get(
                        "VanillaQoL.DeleteMapErrorMessage",
                        "MapName",
                        displayName));
            }
            catch (Exception ex)
            {
                LogUiFailure("show the map-deletion error", ex);
            }
        }

        private void LogUiFailure(string action, Exception ex)
        {
            if (uiFailureLogged)
                return;

            uiFailureLogged = true;
            Shared.DebugLogHelper.LogErrorLimited(log, "VanillaQoL/VanillaMapEditorHook/LogUiFailure", $"Vanilla QoL could not {action}; Vanilla map-menu behavior remains available: {ex}");
        }

        private Enums.RequesterTypes GetActiveRequesterType() =>
            activeRequester == null ? (Enums.RequesterTypes)(-1) : GetRequesterType(activeRequester);

        private static bool IsEditorMapRequester(Enums.RequesterTypes requesterType) =>
            requesterType == Enums.RequesterTypes.LoadEditorMap ||
            requesterType == Enums.RequesterTypes.SaveEditorMap;

        private static bool IsLoadSaveRequester(Enums.RequesterTypes requesterType) =>
            requesterType == Enums.RequesterTypes.LoadSinglePlayerGame ||
            requesterType == Enums.RequesterTypes.LoadSinglePlayerCoopGame ||
            requesterType == Enums.RequesterTypes.LoadMultiplayerGame ||
            requesterType == Enums.RequesterTypes.LoadMultiplayerCoopGame;

        private static bool IsMultiplayerSaveRequester(Enums.RequesterTypes requesterType) =>
            requesterType == Enums.RequesterTypes.LoadMultiplayerGame ||
            requesterType == Enums.RequesterTypes.LoadMultiplayerCoopGame;


        private static Enums.RequesterTypes GetRequesterType(HUD_LoadSaveRequester requester) =>
            (Enums.RequesterTypes)RequesterTypeField.GetValue(requester);

        private static List<FileHeader> SortWithVanilla(
            MapFileManager manager,
            List<FileHeader> headers,
            int sortMode,
            bool sortAscend) =>
            (List<FileHeader>)SortListMethod.Invoke(
                manager,
                new object[] { headers, sortMode, sortAscend });

        private static FieldInfo FindRequiredField(Type type, string name) =>
            type.GetField(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) ??
            throw new MissingFieldException(type.FullName, name);

        private static MethodInfo FindRequiredMethod(
            Type type,
            string name,
            params Type[] parameterTypes) =>
            type.GetMethod(
                name,
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                parameterTypes,
                null) ??
            throw new MissingMethodException(type.FullName, name);

        private static void DisposeHook(ref Hook hook)
        {
            Hook current = hook;
            hook = null;
            if (current == null)
                return;

            current.Undo();
            current.Dispose();
        }

        private sealed class PlayerCountSortState
        {
            internal bool Active;
            internal bool Ascending;
        }

        private readonly struct IndexedFileRow
        {
            internal IndexedFileRow(FileRow row, int originalIndex)
            {
                Row = row;
                OriginalIndex = originalIndex;
            }

            internal FileRow Row { get; }
            internal int OriginalIndex { get; }
        }
    }
}
