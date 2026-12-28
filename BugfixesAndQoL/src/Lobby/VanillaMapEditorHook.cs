// Feature: Add editable Vanilla maps to editor load dialogs and protect their source files.
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using Noesis;
using SHCDESE.API;
using SHCDESE.NoesisUtil;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace BugfixesAndQoL
{
    internal sealed class VanillaMapEditorHook : INotifyPropertyChanged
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
        private readonly BugfixesAndQoLViewModel settings;
        private readonly Dictionary<ListView, HUD_LoadSaveRequester> requesterByList =
            new Dictionary<ListView, HUD_LoadSaveRequester>();
        private readonly Dictionary<GridViewColumnHeader, HUD_LoadSaveRequester> requesterByPlayerHeader =
            new Dictionary<GridViewColumnHeader, HUD_LoadSaveRequester>();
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
        private string selectedSaveMapName = string.Empty;

        internal VanillaMapEditorHook(ManualLogSource log, BugfixesAndQoLViewModel settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            DeleteMapCommand = new RelayCommand(DeleteSelectedMap, CanDeleteSelectedMap);
            DeleteSaveCommand = new RelayCommand(DeleteSelectedSave, CanDeleteSelectedSave);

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

                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BugfixesAndQoLShowVanillaMapsHost",
                    this);
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BugfixesAndQoLDeleteMapHost",
                    this);
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BugfixesAndQoLDeleteSaveHost",
                    this);
                GameXAMLManagerAPI.Instance.RegisterBinding(
                    "BugfixesAndQoLSaveMapName",
                    this);
                settings.PropertyChanged += SettingsPropertyChanged;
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

        public event PropertyChangedEventHandler PropertyChanged;

        public RelayCommand DeleteMapCommand { get; }
        public RelayCommand DeleteSaveCommand { get; }

        public bool ShowVanillaMaps
        {
            get => settings.ShowVanillaMapsInEditor;
            set
            {
                if (settings.ShowVanillaMapsInEditor != value)
                    settings.ShowVanillaMapsInEditor = value;
            }
        }

        public string ShowVanillaMapsText => settings.ShowVanillaMapsInEditorText;
        public string ShowVanillaMapsHelpText => settings.ShowVanillaMapsInEditorHelpText;
        public string DeleteMapText => SerpLocalization.Get("BugfixesAndQoL.DeleteMap");
        public string DeleteMapHelpText => SerpLocalization.Get("BugfixesAndQoL.DeleteMapHelp");
        public string DeleteSaveText => SerpLocalization.Get("BugfixesAndQoL.DeleteSave");
        public string DeleteSaveHelpText => SerpLocalization.Get("BugfixesAndQoL.DeleteSaveHelp");

        public Visibility ShowVanillaMapsVisibility =>
            DialogControlsEnabled && GetActiveRequesterType() == Enums.RequesterTypes.LoadEditorMap
                ? Visibility.Visible
                : Visibility.Collapsed;

        public Visibility DeleteMapVisibility =>
            DialogControlsEnabled && IsEditorMapRequester(GetActiveRequesterType())
                ? Visibility.Visible
                : Visibility.Collapsed;

        public bool DeleteMapEnabled => CanDeleteSelectedMap();

        public Visibility DeleteSaveVisibility =>
            DialogControlsEnabled && IsLoadSaveRequester(GetActiveRequesterType())
                ? Visibility.Visible
                : Visibility.Collapsed;

        public bool DeleteSaveEnabled => CanDeleteSelectedSave();

        public string SelectedSaveMapName => selectedSaveMapName;

        public Visibility SelectedSaveMapNameVisibility =>
            selectedSaveMapName.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        private bool FeatureEnabled => settings.EnableClientFeatures && settings.ShowLoadSaveDialogControls;

        private bool preserveOriginalMapProtection;
        private bool OriginalMapProtectionEnabled => FeatureEnabled || preserveOriginalMapProtection;
        private bool DialogControlsEnabled => FeatureEnabled;

        private bool ShouldShowBuiltIns => DialogControlsEnabled && settings.ShowVanillaMapsInEditor;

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
                ConfigurePlayerCountColumn(self, requesterType);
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
                    Shared.RuntimeFiles.Exists);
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
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/GetMapEditableMapsHook", $"Bugfixes and QoL could not add Vanilla maps to the editor; Vanilla's user-map list remains active: {ex}");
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
                    Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/SaveSaveGameOrMapHook.redirected-protected-vanilla-map", $"Bugfixes and QoL redirected a protected Vanilla map save from [{path}] to [{safePath}].");
                }
            }
            catch (Exception ex)
            {
                if (!saveFailureLogged)
                {
                    saveFailureLogged = true;
                    Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/SaveSaveGameOrMapHook.could-not-validate-map", $"Bugfixes and QoL could not validate map save path [{path}]; Vanilla behavior remains active: {ex}");
                }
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
                }

                GridViewColumnHeader playerHeader =
                    requester.FindName("BugfixesAndQoLMaxPlayersHeader") as GridViewColumnHeader;
                if (playerHeader == null)
                {
                    throw new InvalidOperationException(
                        "The patched maximum-player header was not found.");
                }
                if (!requesterByPlayerHeader.ContainsKey(playerHeader))
                {
                    requesterByPlayerHeader.Add(playerHeader, requester);
                    playerHeader.Click += PlayerCountHeaderClicked;
                }
                if (!playerSortByRequester.ContainsKey(requester))
                    playerSortByRequester.Add(requester, new PlayerCountSortState());
            }
            catch (Exception ex)
            {
                LogUiFailure("attach the map-menu handlers", ex);
            }
        }

        private void ConfigurePlayerCountColumn(
            HUD_LoadSaveRequester requester,
            Enums.RequesterTypes requesterType)
        {
            try
            {
                ListView list = (ListView)FileListField.GetValue(requester);
                GridView view = list?.View as GridView;
                if (view == null || view.Columns.Count < 5)
                    throw new InvalidOperationException("The patched map list has no player-count column.");

                bool visible = FeatureEnabled &&
                    requesterType == Enums.RequesterTypes.LoadEditorMap;
                view.Columns[4].Width = visible ? 60 : 0;

                if (requesterType != Enums.RequesterTypes.LoadEditorMap)
                    return;

                MainViewModel.Instance.ColumnWidthName = visible ? "230" : "284";
                MainViewModel.Instance.ColumnWidthDate = visible ? "134" : "140";
                MainViewModel.Instance.ColumnWidthSize = "40";
                MainViewModel.Instance.ColumnWidthType = "200";
            }
            catch (Exception ex)
            {
                LogUiFailure("configure the map player-count column", ex);
            }
        }

        private void ResetPlayerSortForNewDialog(HUD_LoadSaveRequester requester)
        {
            if (!playerSortByRequester.TryGetValue(requester, out PlayerCountSortState state))
                return;

            if (!FeatureEnabled || !(bool)PanelActiveField.GetValue(requester))
                state.Active = false;
        }

        private void PlayerCountHeaderClicked(object sender, RoutedEventArgs args)
        {
            try
            {
                if (!(sender is GridViewColumnHeader header) ||
                    !requesterByPlayerHeader.TryGetValue(
                        header,
                        out HUD_LoadSaveRequester requester) ||
                    !FeatureEnabled ||
                    GetRequesterType(requester) != Enums.RequesterTypes.LoadEditorMap ||
                    !playerSortByRequester.TryGetValue(requester, out PlayerCountSortState state))
                {
                    return;
                }

                state.Ascending = state.Active && !state.Ascending;
                state.Active = true;
                activeRequester = requester;
                RefreshRequesterList(requester);
            }
            catch (Exception ex)
            {
                LogUiFailure("sort the editor map list by maximum players", ex);
            }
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

        private void SettingsPropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(BugfixesAndQoLViewModel.EnableClientFeatures) &&
                args.PropertyName != nameof(BugfixesAndQoLViewModel.ShowLoadSaveDialogControls) &&
                args.PropertyName != nameof(BugfixesAndQoLViewModel.ShowVanillaMapsInEditor))
            {
                return;
            }

            OnPropertyChanged(nameof(ShowVanillaMaps));
            RefreshUiState();
            if (activeRequester != null && IsEditorMapRequester(GetActiveRequesterType()))
                RefreshRequesterList(activeRequester);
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
                Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/DeleteSelectedSave.rejected-save-deletion-because", "Bugfixes and QoL rejected a save deletion because the selection was not a direct user Saves file.");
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
                    SerpLocalization.Get("BugfixesAndQoL.DeleteSaveConfirmTitle"),
                    () => DeleteSaveConfirmed(requester, safePath, saveName, selectedIndex),
                    RefreshUiState,
                    SerpLocalization.Get(
                        "BugfixesAndQoL.DeleteSaveConfirmMessage",
                        "SaveName",
                        saveName));
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/DeleteSelectedSave.could-not-open-delete", $"Bugfixes and QoL could not open the delete confirmation for [{safePath}]: {ex}");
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
                        Shared.RuntimeFiles.Exists,
                        out string safePath))
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/DeleteSaveConfirmed.rejected-save-deletion-after", $"Bugfixes and QoL rejected a save deletion after confirmation because the path was no longer safe: [{requestedPath}].");
                    ShowDeleteSaveError(saveName);
                    return;
                }

                Shared.RuntimeFiles.Delete(safePath);
                if (Shared.RuntimeFiles.Exists(safePath))
                    throw new IOException("The save file still exists after File.Delete returned.");

                ClearDeletedSelection(requester, saveName);
                RemoveMissingSaveRows(requester);
                RefreshRequesterList(requester);
                SelectNextAvailableSave(requester, deletedIndex);
                    Shared.DebugLogHelper.LogInfo(
                        log,
                        $"Bugfixes and QoL permanently deleted user save [{safePath}].");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/DeleteSaveConfirmed.could-not-delete-user", $"Bugfixes and QoL could not delete user save [{requestedPath}]: {ex}");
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
                        Shared.RuntimeFiles.Exists,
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
                        if (!Shared.RuntimeFiles.Exists(headers[index]?.filePath))
                            headers.RemoveAt(index);
                    }
                }

                ListView list = (ListView)FileListField.GetValue(requester);
                ObservableCollection<FileRow> rows = list?.ItemsSource as ObservableCollection<FileRow>;
                if (rows != null)
                {
                    for (int index = rows.Count - 1; index >= 0; index--)
                    {
                        if (!Shared.RuntimeFiles.Exists(rows[index]?.fileHeader?.filePath))
                            rows.RemoveAt(index);
                    }
                }

                FileHeader selected = (FileHeader)SelectedHeaderField.GetValue(requester);
                if (selected != null && !Shared.RuntimeFiles.Exists(selected.filePath))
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
                                Shared.RuntimeFiles.Exists,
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
                Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/DeleteSelectedMap.rejected-map-deletion-because", "Bugfixes and QoL rejected a map deletion because the selection was not a direct user Maps file.");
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
                    SerpLocalization.Get("BugfixesAndQoL.DeleteMapConfirmTitle"),
                    () => DeleteMapConfirmed(requester, safePath, mapName),
                    RefreshUiState,
                    SerpLocalization.Get(
                        "BugfixesAndQoL.DeleteMapConfirmMessage",
                        "MapName",
                        mapName));
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/DeleteSelectedMap.could-not-open-delete", $"Bugfixes and QoL could not open the delete confirmation for [{safePath}]: {ex}");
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
                        Shared.RuntimeFiles.Exists,
                        out string safePath))
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/DeleteMapConfirmed.rejected-map-deletion-after", $"Bugfixes and QoL rejected a map deletion after confirmation because the path was no longer safe: [{requestedPath}].");
                    ShowDeleteError(mapName);
                    return;
                }

                Shared.RuntimeFiles.Delete(safePath);
                if (Shared.RuntimeFiles.Exists(safePath))
                    throw new IOException("The map file still exists after File.Delete returned.");

                ClearDeletedSelection(requester, mapName);
                RefreshRequesterList(requester);
                    Shared.DebugLogHelper.LogInfo(
                        log,
                        $"Bugfixes and QoL permanently deleted user map [{safePath}].");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/DeleteMapConfirmed.could-not-delete-user", $"Bugfixes and QoL could not delete user map [{requestedPath}]: {ex}");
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
                        Shared.RuntimeFiles.Exists,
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

        private void RefreshUiState()
        {
            string mapName = ReadSelectedSaveMapName();
            if (!string.Equals(selectedSaveMapName, mapName, StringComparison.Ordinal))
            {
                selectedSaveMapName = mapName;
                OnPropertyChanged(nameof(SelectedSaveMapName));
                OnPropertyChanged(nameof(SelectedSaveMapNameVisibility));
            }

            OnPropertyChanged(nameof(ShowVanillaMapsVisibility));
            OnPropertyChanged(nameof(DeleteMapVisibility));
            OnPropertyChanged(nameof(DeleteMapEnabled));
            OnPropertyChanged(nameof(DeleteSaveVisibility));
            OnPropertyChanged(nameof(DeleteSaveEnabled));
            DeleteMapCommand.RaiseCanExecuteChanged();
            DeleteSaveCommand.RaiseCanExecuteChanged();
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
                    ? SerpLocalization.Get("BugfixesAndQoL.DeleteSaveUnknownName")
                    : saveName;
                HUD_ConfirmationPopup.ShowConfirmationOKMessage(
                    SerpLocalization.Get("BugfixesAndQoL.DeleteSaveErrorTitle"),
                    RefreshUiState,
                    SerpLocalization.Get(
                        "BugfixesAndQoL.DeleteSaveErrorMessage",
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
                    ? SerpLocalization.Get("BugfixesAndQoL.DeleteMapUnknownName")
                    : mapName;
                HUD_ConfirmationPopup.ShowConfirmationOKMessage(
                    SerpLocalization.Get("BugfixesAndQoL.DeleteMapErrorTitle"),
                    RefreshUiState,
                    SerpLocalization.Get(
                        "BugfixesAndQoL.DeleteMapErrorMessage",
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
            Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/VanillaMapEditorHook/LogUiFailure", $"Bugfixes and QoL could not {action}; Vanilla map-menu behavior remains available: {ex}");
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

        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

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
