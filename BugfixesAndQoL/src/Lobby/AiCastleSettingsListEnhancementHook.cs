// Feature: Sort and filter the AIV and AIC lists in the AI castle/settings dialog.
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
using System.Globalization;
using System.Reflection;

namespace BugfixesAndQoL
{
    // The preset section stays in this class. Moving it would hand five delegates back and split the
    // LoadPreset flow across two types.
    internal sealed class AiCastleSettingsListEnhancementHook : INotifyPropertyChanged
    {
        private delegate void ShowDelegate(
            int thisPlayer,
            FRONT_Multiplayer.MPAIVInfo aivInfo,
            bool mpMode);

        private delegate void ButtonClickedDelegate(FRONT_Multiplayer_AISettings self, string param);
        private delegate void AddSelectedDelegate(FRONT_Multiplayer_AISettings self);

        private enum SortField
        {
            None,
            Name,
            Power,
            Origin
        }

        private enum PresetSortField
        {
            Name,
            SavedUtc
        }

        private static readonly FieldInfo AivInfoField = FindField("AIVInfo");
        private static readonly FieldInfo AivListField = FindField("aivList");
        private static readonly FieldInfo LordListField = FindField("lordList");
        private static readonly FieldInfo MpModeField = FindField("MPMode");

        private readonly ManualLogSource log;
        private readonly BugfixesAndQoLViewModel settings;
        private readonly Action<FRONT_Multiplayer.MPAIVInfo> selectionLoaded;
        private readonly AivAicPresetStore presetStore;
        private readonly AivSelectionListViewModel selectionList = new AivSelectionListViewModel();
        private readonly ObservableCollection<AicDropdownEntry> aicDropdownEntries =
            new ObservableCollection<AicDropdownEntry>();
        private readonly Hook showHook;
        private readonly Hook buttonClickedHook;
        private readonly Hook addSelectedHook;
        private readonly ShowDelegate showTrampoline;
        private readonly ButtonClickedDelegate buttonClickedTrampoline;
        private readonly AddSelectedDelegate addSelectedTrampoline;
        private readonly HashSet<FRONT_Multiplayer_AISettings> attachedViews =
            new HashSet<FRONT_Multiplayer_AISettings>();

        private FRONT_Multiplayer_AISettings activeView;
        private ListView aivListControl;
        private ListView aicListControl;
        private TextBox aivSearchBox;
        private TextBox aicSearchBox;
        private Grid aivHeaderPanel;
        private Grid aicHeaderPanel;
        private Grid aicSearchPanel;
        private FrameworkElement aicDropdownOpenSurface;
        private Popup aicDropdownPopup;
        private TextBox aicDropdownSearchBox;
        private ListBox aicDropdownResults;
        private ListView presetListControl;
        private TextBox presetNameBox;
        private Button okButton;
        private bool aivSearchHasFocus;
        private bool aicSearchHasFocus;
        private bool aicDropdownSessionActive;
        private bool suppressAicDropdownSelection;
        private string aicDropdownSearchText = string.Empty;
        private AicDropdownEntry selectedAicDropdownEntry;
        private string aivSearchText = string.Empty;
        private string aicSearchText = string.Empty;
        private SortField aivSortField;
        private SortField aicSortField;
        private bool aivSortAscending;
        private bool aicSortAscending;
        private bool presetDialogOpen;
        private string presetLordKey = string.Empty;
        private string presetName = string.Empty;
        private AivAicPresetRow selectedPreset;
        private PresetSortField presetSortField = PresetSortField.SavedUtc;
        private bool presetSortAscending;
        private bool activeMpMode;
        private bool dialogFailed;
        private GridViewColumnHeader hoveredSortHeader;

        public AiCastleSettingsListEnhancementHook(
            ManualLogSource log,
            BugfixesAndQoLViewModel settings,
            Action<FRONT_Multiplayer.MPAIVInfo> selectionLoaded)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this.selectionLoaded = selectionLoaded;
            presetStore = new AivAicPresetStore(log);
            ClearAivSearchCommand = new RelayCommand(() => AivSearchText = string.Empty);
            ClearAicSearchCommand = new RelayCommand(() => AicSearchText = string.Empty);
            OpenPresetDialogCommand = new RelayCommand(OpenPresetDialog);
            ClosePresetDialogCommand = new RelayCommand(ClosePresetDialog);
            SavePresetCommand = new RelayCommand(SavePreset, CanSavePreset);
            LoadPresetCommand = new RelayCommand(LoadPreset, CanUseSelectedPreset);
            DeletePresetCommand = new RelayCommand(DeletePreset, CanUseSelectedPreset);
            selectionList.RemoveRequested += RemoveSelectedAiv;

            GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAivHeaderPanel", this);
            GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAivSearchPanel", this);
            GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAicHeaderPanel", this);
            GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAicSearchPanel", this);
            GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAicDropdownHost", this);
            GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAivPresetButtonHost", this);
            GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAivPresetDialog", this);
            GameXAMLManagerAPI.Instance.RegisterBinding("BugfixesAndQoLAivSelectionListHost", selectionList);

            MethodInfo showMethod = typeof(FRONT_Multiplayer_AISettings).GetMethod(
                "Show",
                BindingFlags.Static | BindingFlags.Public,
                null,
                new[] { typeof(int), typeof(FRONT_Multiplayer.MPAIVInfo), typeof(bool) },
                null);
            MethodInfo buttonClickedMethod = typeof(FRONT_Multiplayer_AISettings).GetMethod(
                "ButtonClicked",
                BindingFlags.Instance | BindingFlags.Public,
                null,
                new[] { typeof(string) },
                null);
            MethodInfo addSelectedMethod = typeof(FRONT_Multiplayer_AISettings).GetMethod(
                "AddSelected",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (showMethod == null || buttonClickedMethod == null || addSelectedMethod == null)
                throw new MissingMethodException("The Vanilla AI-settings dialog methods were not found.");

            Hook installedShow = null;
            Hook installedButtonClicked = null;
            Hook installedAddSelected = null;
            try
            {
                installedShow = new Hook(showMethod, (ShowDelegate)ShowHook);
                showTrampoline = installedShow.GenerateTrampoline<ShowDelegate>();
                installedButtonClicked = new Hook(
                    buttonClickedMethod,
                    (ButtonClickedDelegate)ButtonClickedHook);
                buttonClickedTrampoline =
                    installedButtonClicked.GenerateTrampoline<ButtonClickedDelegate>();
                installedAddSelected = new Hook(addSelectedMethod, (AddSelectedDelegate)AddSelectedHook);
                addSelectedTrampoline = installedAddSelected.GenerateTrampoline<AddSelectedDelegate>();
                showHook = installedShow;
                buttonClickedHook = installedButtonClicked;
                addSelectedHook = installedAddSelected;
            }
            catch
            {
                installedAddSelected?.Dispose();
                installedButtonClicked?.Dispose();
                installedShow?.Dispose();
                throw;
            }

            Shared.DebugLogHelper.LogDebug(log, "Bugfixes and QoL AI castle/settings list hook installed.");
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public RelayCommand ClearAivSearchCommand { get; }
        public RelayCommand ClearAicSearchCommand { get; }
        public RelayCommand OpenPresetDialogCommand { get; }
        public RelayCommand ClosePresetDialogCommand { get; }
        public RelayCommand SavePresetCommand { get; }
        public RelayCommand LoadPresetCommand { get; }
        public RelayCommand DeletePresetCommand { get; }
        public ObservableCollection<AivAicPresetRow> PresetRows { get; } =
            new ObservableCollection<AivAicPresetRow>();
        public ObservableCollection<AicDropdownEntry> AicDropdownEntries => aicDropdownEntries;
        public Visibility EnhancementVisibility => PresentationEnabled ? Visibility.Visible : Visibility.Collapsed;
        public Visibility SelectionEnhancementVisibility => HostEnhancementsEnabled ? Visibility.Visible : Visibility.Collapsed;
        public Visibility PresetDialogVisibility =>
            HostEnhancementsEnabled && presetDialogOpen ? Visibility.Visible : Visibility.Collapsed;
        public Visibility AivSearchPlaceholderVisibility =>
            PresentationEnabled && !aivSearchHasFocus && string.IsNullOrEmpty(aivSearchText)
                ? Visibility.Visible
                : Visibility.Collapsed;
        public Visibility AicSearchPlaceholderVisibility =>
            PresentationEnabled && !aicSearchHasFocus && string.IsNullOrEmpty(aicSearchText)
                ? Visibility.Visible
                : Visibility.Collapsed;
        public string NameHeaderText => SerpLocalization.Get("BugfixesAndQoL.CustomLordNameHeader");
        public string OriginHeaderText => SerpLocalization.Get("BugfixesAndQoL.AiListOriginHeader");
        public string PowerHeaderText => SerpLocalization.Get("BugfixesAndQoL.CustomLordPowerHeader");
        public string SearchHelpText => SerpLocalization.Get("BugfixesAndQoL.AiListSearchHelp");
        public string ClearSearchHelpText => SerpLocalization.Get("BugfixesAndQoL.AiListClearSearchHelp");
        public string AivOriginSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AivOriginSortHelp");
        public string AivNameSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AivNameSortHelp");
        public string AicOriginSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AicOriginSortHelp");
        public string AicNameSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AicNameSortHelp");
        public string AicPowerSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AicPowerSortHelp");
        public string PresetButtonText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetButton");
        public string PresetButtonHelpText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetButtonHelp");
        public string PresetDialogTitle => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetDialogTitle");
        public string PresetNameHeaderText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetNameHeader");
        public string PresetSavedHeaderText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetSavedHeader");
        public string PresetNameHelpText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetNameHelp");
        public string PresetNameSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetNameSortHelp");
        public string PresetSavedSortHelpText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetSavedSortHelp");
        public string PresetSaveText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetSave");
        public string PresetLoadText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetLoad");
        public string PresetDeleteText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetDelete");
        public string PresetCancelText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetCancel");
        public string PresetSaveHelpText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetSaveHelp");
        public string PresetLoadHelpText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetLoadHelp");
        public string PresetDeleteHelpText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetDeleteHelp");
        public string PresetCancelHelpText => SerpLocalization.Get("BugfixesAndQoL.AivAicPresetCancelHelp");
        public string AicDropdownSearchPlaceholder =>
            SerpLocalization.Get("BugfixesAndQoL.AicDropdownSearchPlaceholder");
        public string SelectedAicDropdownText =>
            selectedAicDropdownEntry?.DisplayText ?? AicDropdownDefaultText;
        public ImageSource SelectedAicDropdownIcon =>
            selectedAicDropdownEntry?.Icon;
        public string SelectedAicDropdownOriginHelp =>
            selectedAicDropdownEntry?.OriginHelp ?? AicDropdownDefaultText;

        private string AicDropdownDefaultText =>
            SerpLocalization.Get("BugfixesAndQoL.AicDropdownDefault");

        public string PresetName
        {
            get => presetName;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(presetName, normalized, StringComparison.Ordinal))
                    return;
                presetName = normalized;
                OnPropertyChanged(nameof(PresetName));
                SavePresetCommand.RaiseCanExecuteChanged();
            }
        }

        public AivAicPresetRow SelectedPreset
        {
            get => selectedPreset;
            set
            {
                if (ReferenceEquals(selectedPreset, value))
                    return;
                selectedPreset = value;
                OnPropertyChanged(nameof(SelectedPreset));
                if (value != null)
                    PresetName = value.Name;
                LoadPresetCommand.RaiseCanExecuteChanged();
                DeletePresetCommand.RaiseCanExecuteChanged();
            }
        }

        public string AivSearchText
        {
            get => aivSearchText;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(aivSearchText, normalized, StringComparison.Ordinal))
                    return;
                aivSearchText = normalized;
                OnPropertyChanged(nameof(AivSearchText));
                OnPropertyChanged(nameof(AivSearchPlaceholderVisibility));
                RefreshEnhancedLists();
            }
        }

        public string AicSearchText
        {
            get => aicSearchText;
            set
            {
                string normalized = value ?? string.Empty;
                if (string.Equals(aicSearchText, normalized, StringComparison.Ordinal))
                    return;
                aicSearchText = normalized;
                OnPropertyChanged(nameof(AicSearchText));
                OnPropertyChanged(nameof(AicSearchPlaceholderVisibility));
                RefreshEnhancedLists();
            }
        }

        private bool HostEnhancementsEnabled => settings.EnableMod && settings.EnableCustomLordListEnhancements;
        private bool PresentationEnabled => settings.EnableClientFeatures && settings.EnableLordAndMapListEnhancements;
        private bool IsActive => HostEnhancementsEnabled || PresentationEnabled;

        public void ApplySetting()
        {
            OnPropertyChanged(nameof(EnhancementVisibility));
            OnPropertyChanged(nameof(SelectionEnhancementVisibility));
            OnPropertyChanged(nameof(AivSearchPlaceholderVisibility));
            OnPropertyChanged(nameof(AicSearchPlaceholderVisibility));
            if (!PresentationEnabled)
            {
                ClearSortHeaderHelp();
                Shared.AiSettingsHelpHover.ClearCurrentHelp();
                CloseAicDropdown();
            }
            if (!HostEnhancementsEnabled) ClosePresetDialog();
            if (activeView == null || GetAivInfo(activeView) == null) return;
            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(activeView);
            // A personal display change must never trim an allowed host candidate list.
            if (!HostEnhancementsEnabled) TrimSelection(info, activeMpMode ? 1 : 8, "host feature disabled");
            MpModeField.SetValue(activeView, HostEnhancementsEnabled ? false : activeMpMode);
            RestoreCanonicalLists(activeView, info);
            activeView.populateList(null, false);
            if (IsActive) AttachAndRefresh(activeView, "settings changed");
            else RestoreVanillaPresentation(activeView);
            UpdateDialogKeyboardState();
        }

        private void ShowHook(
            int thisPlayer,
            FRONT_Multiplayer.MPAIVInfo aivInfo,
            bool mpMode)
        {
            ClearSortHeaderHelp();
            Shared.AiSettingsHelpHover.ClearCurrentHelp();
            ClosePresetDialog();
            CloseAicDropdown();
            activeMpMode = mpMode;
            if (!HostEnhancementsEnabled)
                TrimSelection(aivInfo, mpMode ? 1 : 8, "Vanilla dialog limit");
            dialogFailed = false;
            if (settings.EnableMod && settings.EnableAiSelectionRepair)
            {
                var frontend = MainViewModel.Instance.FRONTMultiplayer;
                if (!AiSelectionSafety.TryPrepare(aivInfo, log, "open dialog",
                        AiSelectionSafety.CanEdit(frontend), out string failure))
                {
                    FailDialog(aivInfo, thisPlayer, failure);
                    return;
                }
            }
            try
            {
                showTrampoline(thisPlayer, aivInfo, mpMode);
                activeView = FRONT_Multiplayer_AISettings.Instance;
                if (!IsActive) return;
                // Wait until Vanilla Init has completely unwound before replacing list sources.
                MpModeField.SetValue(activeView, HostEnhancementsEnabled ? false : activeMpMode);
                AttachAndRefresh(activeView, "dialog shown", initializing: true);
                UpdateDialogKeyboardState();
            }
            catch (Exception ex)
            {
                if (!settings.EnableMod) throw;
                FailDialog(aivInfo, thisPlayer, ex.ToString());
            }
        }

        private void FailDialog(FRONT_Multiplayer.MPAIVInfo info, int playerId, string failure)
        {
            dialogFailed = true;
            MainViewModel.Instance.Show_MPAISettings = false;
            // Clear both the enhanced footer and list sources; the reusable Vanilla view may
            // still display another Lord when Init throws before assigning its ItemsSource.
            selectionList.Refresh(null, false);
            suppressAicDropdownSelection = true;
            try { aicDropdownEntries.Clear(); }
            finally { suppressAicDropdownSelection = false; }
            var current = FRONT_Multiplayer_AISettings.Instance;
            foreach (var view in new[] { activeView, current })
            {
                if (view == null) continue;
                try
                {
                    if (view.FindName("AIVList") is ListView aiv)
                    { aiv.IsEnabled = false; aiv.ItemsSource = null; }
                    if (view.FindName("LordList") is ListView aic)
                    { aic.IsEnabled = false; aic.ItemsSource = null; }
                    AivListField.SetValue(view, new List<CustomisationFileManager.CustomAIV>());
                    LordListField.SetValue(view, new List<CustomisationFileManager.CustomLordConfig>());
                }
                catch (Exception ex)
                {
                    // The dialog is already hidden and every action is logically disabled.
                    Shared.DebugLogHelper.LogErrorLimited(log, "ai-dialog-cleanup", ex.ToString());
                }
            }
            activeView = null;
            MainViewModel.Instance.Show_MPAISettings = false;
            AiSelectionSafety.ShowFailure(log, info?.lordName, playerId, failure);
        }

        private void ButtonClickedHook(FRONT_Multiplayer_AISettings self, string param)
        {
            if (dialogFailed && settings.EnableMod) return;
            if (aicDropdownPopup?.IsOpen == true && string.Equals(param, "Back", StringComparison.Ordinal))
            {
                CloseAicDropdown();
                return;
            }
            if (presetDialogOpen && string.Equals(param, "Back", StringComparison.Ordinal))
            {
                ClosePresetDialog();
                return;
            }
            if (!IsActive)
            {
                buttonClickedTrampoline(self, param);
                return;
            }

            MpModeField.SetValue(self, HostEnhancementsEnabled ? false : activeMpMode);

            // Preset changes use fixed indexes, so they must start from Vanilla's complete list.
            if (RequiresCanonicalLists(param))
                RestoreCanonicalLists(self, GetAivInfo(self));

            bool clearSelection = string.Equals(param, "Clear_Selected", StringComparison.Ordinal);
            if (clearSelection)
                SelectCustomAivMode(GetAivInfo(self));

            buttonClickedTrampoline(self, param);
            if (clearSelection)
                RefreshEmptyCustomMode(self);
            if (IsListMutation(param))
                AttachAndRefresh(self, $"button '{param}'");
            if (string.Equals(param, "Back", StringComparison.Ordinal))
                UpdateDialogKeyboardState();
        }

        private void AddSelectedHook(FRONT_Multiplayer_AISettings self)
        {
            if (dialogFailed && settings.EnableMod) return;
            if (!HostEnhancementsEnabled || !IsCustomAivMode(GetAivInfo(self)))
            {
                addSelectedTrampoline(self);
                return;
            }

            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(self);
            List<CustomisationFileManager.CustomAIV> available =
                AivListField.GetValue(self) as List<CustomisationFileManager.CustomAIV>;
            if (info?.aivs == null || available == null || aivListControl?.SelectedItems == null)
                return;

            var selectedIndexes = new List<int>();
            foreach (object selected in aivListControl.SelectedItems)
            {
                int index = aivListControl.Items.IndexOf(selected);
                if (index >= 0)
                    selectedIndexes.Add(index);
            }
            int added = AivCandidateSelectionPolicy.AppendDistinct(
                info.aivs,
                available,
                selectedIndexes,
                aiv => aiv.checksum,
                AivAicPresetStore.MaximumAivEntries);

            if (added > 0)
            {
                self.populateList(null, false);
                selectionLoaded?.Invoke(info);
            }
            AttachAndRefresh(self, $"added {added} AIV candidates");
        }

        private void RemoveSelectedAiv(CustomisationFileManager.CustomAIV requested)
        {
            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(activeView);
            if (!HostEnhancementsEnabled || requested == null || info?.aivs == null ||
                !IsCustomAivMode(info, activeView))
                return;
            int index = info.aivs.FindIndex(aiv =>
                ReferenceEquals(aiv, requested) || (aiv != null && aiv.checksum == requested.checksum));
            if (index < 0)
                return;
            info.aivs.RemoveAt(index);
            activeView.populateList(null, false);
            selectionLoaded?.Invoke(info);
            AttachAndRefresh(activeView, "removed an AIV candidate");
        }

        private void AttachAndRefresh(FRONT_Multiplayer_AISettings self, string reason, bool initializing = false)
        {
            try
            {
                Attach(self);
                RefreshEnhancedLists();
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/AttachAndRefresh.refreshed-ai-castle-settings", $"Bugfixes and QoL refreshed AI castle/settings lists after {reason}.");
            }
            catch (Exception ex)
            {
                if (initializing) throw;
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/AttachAndRefresh.could-not-enhance-ai", $"Bugfixes and QoL could not enhance the AI castle/settings lists after {reason}; Vanilla remains usable: {ex}");
            }
        }

        private void Attach(FRONT_Multiplayer_AISettings self)
        {
            activeView = self;
            aivListControl = self.FindName("AIVList") as ListView;
            aicListControl = self.FindName("LordList") as ListView;
            aivSearchBox = self.FindName("BugfixesAndQoLAivSearchBox") as TextBox;
            aicSearchBox = self.FindName("BugfixesAndQoLAicSearchBox") as TextBox;
            aivHeaderPanel = self.FindName("BugfixesAndQoLAivHeaderPanel") as Grid;
            aicHeaderPanel = self.FindName("BugfixesAndQoLAicHeaderPanel") as Grid;
            aicSearchPanel = self.FindName("BugfixesAndQoLAicSearchPanel") as Grid;
            aicDropdownOpenSurface = self.FindName("BugfixesAndQoLAicDropdownOpenSurface") as FrameworkElement;
            aicDropdownPopup = self.FindName("BugfixesAndQoLAicDropdownPopup") as Popup;
            aicDropdownSearchBox = self.FindName("BugfixesAndQoLAicDropdownSearchBox") as TextBox;
            aicDropdownResults = self.FindName("BugfixesAndQoLAicDropdownResults") as ListBox;
            presetListControl = self.FindName("BugfixesAndQoLAivPresetList") as ListView;
            presetNameBox = self.FindName("BugfixesAndQoLAivPresetNameBox") as TextBox;
            okButton = self.FindName("MP_OKSettings") as Button;
            FrameworkElement helpCard = self.FindName("AiSettingsHelpCard") as FrameworkElement;
            if (aivListControl == null || aicListControl == null || aivSearchBox == null ||
                aicSearchBox == null || aivHeaderPanel == null || aicHeaderPanel == null ||
                aicSearchPanel == null || aicDropdownOpenSurface == null || aicDropdownPopup == null ||
                aicDropdownSearchBox == null || aicDropdownResults == null || presetListControl == null ||
                presetNameBox == null || okButton == null || helpCard == null)
                throw new InvalidOperationException("The patched AI-settings controls were not found.");

            Shared.AiSettingsHelpHover.RegisterScope(helpCard, aicDropdownPopup);

            // Search focus must not disable Ctrl/Shift input used by Vanilla multi-selection.
            aivListControl.SelectionMode = SelectionMode.Extended;
            ApplyAivFooterLayout();
            ApplySelectionListMode(self, HostEnhancementsEnabled);

            if (!attachedViews.Add(self))
                return;

            AttachHeader(self, "BugfixesAndQoLAivOriginHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLAivNameHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLAicOriginHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLAicNameHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLAicPowerHeader", HeaderClicked);
            AttachHeader(self, "BugfixesAndQoLPresetNameHeader", PresetHeaderClicked);
            AttachHeader(self, "BugfixesAndQoLPresetSavedHeader", PresetHeaderClicked);
            aivSearchBox.IsKeyboardFocusedChanged += AivSearchFocusChanged;
            aicSearchBox.IsKeyboardFocusedChanged += AicSearchFocusChanged;
            aicDropdownOpenSurface.MouseLeftButtonUp += AicDropdownOpenSurfaceMouseLeftButtonUp;
            aicDropdownPopup.Opened += AicDropdownPopupOpened;
            aicDropdownPopup.Closed += AicDropdownPopupClosed;
            aicDropdownSearchBox.TextChanged += AicDropdownSearchTextChanged;
            aicDropdownSearchBox.IsKeyboardFocusedChanged += AicDropdownSearchFocusChanged;
            aicDropdownResults.SelectionChanged += AicDropdownResultSelected;
            aicListControl.SelectionChanged += AicListSelectionChanged;
            presetNameBox.IsKeyboardFocusedChanged += PresetNameFocusChanged;
            self.IsVisibleChanged += DialogVisibilityChanged;
            // Vanilla registered its handler in the control constructor, so this runs after a
            // double-click action and can safely restore the enhanced presentation.
            aivListControl.MouseDoubleClick += AivListDoubleClicked;
            presetListControl.MouseDoubleClick += PresetListDoubleClicked;
        }

        private void AttachHeader(
            FRONT_Multiplayer_AISettings self,
            string name,
            RoutedEventHandler handler)
        {
            GridViewColumnHeader header = self.FindName(name) as GridViewColumnHeader;
            if (header == null)
                throw new InvalidOperationException($"The patched header '{name}' was not found.");
            ((ButtonBase)header).Click += handler;
            header.MouseEnter += SortHeaderMouseEnter;
            header.MouseLeave += SortHeaderMouseLeave;
        }

        private void SortHeaderMouseEnter(object sender, MouseEventArgs e)
        {
            if (!PresentationEnabled || activeView?.IsVisible != true)
                return;

            GridViewColumnHeader header = sender as GridViewColumnHeader;
            string tag = header?.Tag as string;
            bool isPreset = tag != null && tag.StartsWith("Preset_", StringComparison.Ordinal);
            if (isPreset != presetDialogOpen)
                return;

            string help = GetSortHeaderHelp(tag);
            if (string.IsNullOrEmpty(help))
                return;

            hoveredSortHeader = header;
            Shared.AiSettingsHelpHover.ShowHelp(header, help);
        }

        private void SortHeaderMouseLeave(object sender, MouseEventArgs e)
        {
            if (ReferenceEquals(sender, hoveredSortHeader))
                Shared.AiSettingsHelpHover.ReleaseHover(hoveredSortHeader);
        }

        private string GetSortHeaderHelp(string tag)
        {
            switch (tag)
            {
                case "AIV_Origin": return AivOriginSortHelpText;
                case "AIV_Name": return AivNameSortHelpText;
                case "AIC_Origin": return AicOriginSortHelpText;
                case "AIC_Name": return AicNameSortHelpText;
                case "AIC_Power": return AicPowerSortHelpText;
                case "Preset_Name": return PresetNameSortHelpText;
                case "Preset_Saved": return PresetSavedSortHelpText;
                default: return string.Empty;
            }
        }

        private void ClearSortHeaderHelp()
        {
            if (hoveredSortHeader == null)
                return;

            Shared.AiSettingsHelpHover.ClearIfOwned(hoveredSortHeader);
            hoveredSortHeader = null;
        }

        private void HeaderClicked(object sender, RoutedEventArgs e)
        {
            if (!PresentationEnabled)
                return;

            string tag = (sender as GridViewColumnHeader)?.Tag as string;
            bool isAic = !string.IsNullOrEmpty(tag) && tag.StartsWith("AIC_", StringComparison.Ordinal);
            SortField requested = tag != null && tag.EndsWith("Power", StringComparison.Ordinal)
                ? SortField.Power
                : tag != null && tag.EndsWith("Origin", StringComparison.Ordinal)
                    ? SortField.Origin
                    : SortField.Name;

            if (isAic)
                ChangeSort(ref aicSortField, ref aicSortAscending, requested);
            else
                ChangeSort(ref aivSortField, ref aivSortAscending, requested);
            RefreshEnhancedLists();
        }

        private void AivListDoubleClicked(object sender, MouseButtonEventArgs e)
        {
            if (IsActive && activeView != null)
                AttachAndRefresh(activeView, "AIV double-click");
        }

        private void PresetHeaderClicked(object sender, RoutedEventArgs e)
        {
            if (!presetDialogOpen)
                return;
            string tag = (sender as GridViewColumnHeader)?.Tag as string;
            PresetSortField requested = string.Equals(tag, "Preset_Saved", StringComparison.Ordinal)
                ? PresetSortField.SavedUtc
                : PresetSortField.Name;
            if (presetSortField == requested)
                presetSortAscending = !presetSortAscending;
            else
            {
                presetSortField = requested;
                presetSortAscending = requested == PresetSortField.Name;
            }
            RefreshPresetRows(selectedPreset?.Definition?.Name);
        }

        private void PresetListDoubleClicked(object sender, MouseButtonEventArgs e)
        {
            DependencyObject current = e?.Source as DependencyObject;
            while (current != null && !(current is ListViewItem))
                current = VisualTreeHelper.GetParent(current);
            if (current is ListViewItem && CanUseSelectedPreset())
                LoadPreset();
        }

        private void OpenPresetDialog()
        {
            if (!HostEnhancementsEnabled || activeView == null)
                return;
            CloseAicDropdown();
            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(activeView);
            presetLordKey = AivAicPresetStore.BuildLordKey(info);
            if (string.IsNullOrEmpty(presetLordKey))
                return;
            presetSortField = PresetSortField.SavedUtc;
            presetSortAscending = false;
            PresetName = string.Empty;
            SelectedPreset = null;
            RefreshPresetRows(null);
            presetDialogOpen = true;
            OnPropertyChanged(nameof(PresetDialogVisibility));
            UpdateDialogKeyboardState();
        }

        private void ClosePresetDialog()
        {
            if (!presetDialogOpen)
                return;
            ClearSortHeaderHelp();
            Shared.AiSettingsHelpHover.ClearCurrentHelp();
            presetDialogOpen = false;
            OnPropertyChanged(nameof(PresetDialogVisibility));
            UpdateDialogKeyboardState();
        }

        private bool CanSavePreset()
        {
            string name = (presetName ?? string.Empty).Trim();
            return HostEnhancementsEnabled && presetDialogOpen && name.Length > 0 &&
                name.Length <= AivAicPresetStore.MaximumPresetNameLength && GetAivInfo(activeView) != null;
        }

        private bool CanUseSelectedPreset() =>
            HostEnhancementsEnabled && presetDialogOpen && selectedPreset?.Definition != null;

        private void SavePreset()
        {
            if (!CanSavePreset())
                return;
            string name = PresetName.Trim();
            AivAicPresetDefinition existing = presetStore.Find(presetLordKey, name);
            if (existing != null)
            {
                ShowPresetConfirmation(
                    SerpLocalization.Get("BugfixesAndQoL.AivAicPresetOverwriteTitle"),
                    () => SavePresetConfirmed(name),
                    SerpLocalization.Get("BugfixesAndQoL.AivAicPresetOverwriteMessage", "PresetName", name));
                return;
            }
            SavePresetConfirmed(name);
        }

        private void SavePresetConfirmed(string name)
        {
            if (!HostEnhancementsEnabled) return;
            try
            {
                AivAicPresetDefinition saved = presetStore.Save(
                    presetLordKey, name, GetAivInfo(activeView));
                RefreshPresetRows(saved.Name);
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/SavePresetConfirmed.saved-aiv-aic-preset", $"Bugfixes and QoL saved AIV/AIC preset '{saved.Name}' for {presetLordKey}.");
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/SavePresetConfirmed.could-not-save-aiv", $"Bugfixes and QoL could not save AIV/AIC preset '{name}': {ex}");
            }
        }

        private void LoadPreset()
        {
            if (!CanUseSelectedPreset())
                return;
            try
            {
                FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(activeView);
                RestoreCanonicalLists(activeView, info);
                List<CustomisationFileManager.CustomAIV> availableAivs = GetCanonicalAivs(info);
                List<CustomisationFileManager.CustomLordConfig> availableAics = GetCanonicalAics(info);
                AivAicPresetApplyResult result = presetStore.Apply(
                    selectedPreset.Definition,
                    info,
                    availableAivs,
                    availableAics,
                    GetActiveAivLimit(activeView));
                if (result.Repaired)
                    Shared.DebugLogHelper.LogWarningLimited(log, "ai-preset-repair",
                        $"Repaired AI preset selection: lord={info.lordName}, preset={selectedPreset.Name}; " +
                        "action=use-current-lord-files-or-vanilla-defaults.");
                MainViewModel.Instance.CustomLordName = info.builtInLord
                    ? string.Empty
                    : info.lordConfig?.name ?? string.Empty;
                activeView.populateList(null, false);
                AttachAndRefresh(activeView, $"preset '{selectedPreset.Name}' loaded");
                selectionLoaded?.Invoke(info);
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/LoadPreset.loaded-aiv-aic-preset", $"Bugfixes and QoL loaded AIV/AIC preset '{selectedPreset.Name}' for {presetLordKey}: " +
                        $"loadedAivs={result.LoadedAivs}, missingAivs={result.MissingAivs}, " +
                        $"truncatedAivs={result.TruncatedAivs}, missingAic={result.MissingAic}, rotation={info.rotation}.");
                ClosePresetDialog();
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/LoadPreset.could-not-load-aiv", $"Bugfixes and QoL could not load AIV/AIC preset '{selectedPreset?.Name}': {ex}");
            }
        }

        private void DeletePreset()
        {
            if (!CanUseSelectedPreset())
                return;
            string name = selectedPreset.Name;
            ShowPresetConfirmation(
                SerpLocalization.Get("BugfixesAndQoL.AivAicPresetDeleteTitle"),
                () => DeletePresetConfirmed(name),
                SerpLocalization.Get("BugfixesAndQoL.AivAicPresetDeleteMessage", "PresetName", name));
        }

        private void ShowPresetConfirmation(string title, Action confirmedAction, string message)
        {
            // This dialog is injected after the Vanilla controls and otherwise covers the
            // frontend confirmation popup, including its input surface.
            ClosePresetDialog();
            try
            {
                HUD_ConfirmationPopup.ShowConfirmationMessage(
                    title,
                    () =>
                    {
                        try
                        {
                            confirmedAction();
                        }
                        finally
                        {
                            ReopenPresetDialog();
                        }
                    },
                    ReopenPresetDialog,
                    message,
                    MPConf: true);
            }
            catch
            {
                ReopenPresetDialog();
                throw;
            }
        }

        private void ReopenPresetDialog()
        {
            if (presetDialogOpen || !HostEnhancementsEnabled || activeView == null)
                return;
            presetDialogOpen = true;
            OnPropertyChanged(nameof(PresetDialogVisibility));
            UpdateDialogKeyboardState();
        }

        private void DeletePresetConfirmed(string name)
        {
            if (!HostEnhancementsEnabled) return;
            try
            {
                if (presetStore.Delete(presetLordKey, name))
                {
                    PresetName = string.Empty;
                    SelectedPreset = null;
                    RefreshPresetRows(null);
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/DeletePresetConfirmed.deleted-aiv-aic-preset", $"Bugfixes and QoL deleted AIV/AIC preset '{name}' for {presetLordKey}.");
                }
            }
            catch (Exception ex)
            {
                Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/DeletePresetConfirmed.could-not-delete-aiv", $"Bugfixes and QoL could not delete AIV/AIC preset '{name}': {ex}");
            }
        }

        private void RefreshPresetRows(string selectName)
        {
            var definitions = new List<AivAicPresetDefinition>(presetStore.GetPresets(presetLordKey));
            definitions.Sort(ComparePresets);
            PresetRows.Clear();
            AivAicPresetRow select = null;
            foreach (AivAicPresetDefinition definition in definitions)
            {
                var row = new AivAicPresetRow(definition);
                PresetRows.Add(row);
                if (string.Equals(definition.Name, selectName, StringComparison.OrdinalIgnoreCase))
                    select = row;
            }
            SelectedPreset = select;
        }

        private int ComparePresets(AivAicPresetDefinition left, AivAicPresetDefinition right)
        {
            int comparison = presetSortField == PresetSortField.Name
                ? StringComparer.CurrentCultureIgnoreCase.Compare(left?.Name, right?.Name)
                : DateTime.Compare(left?.SavedUtc ?? DateTime.MinValue, right?.SavedUtc ?? DateTime.MinValue);
            if (!presetSortAscending)
                comparison = -comparison;
            if (comparison == 0)
                comparison = StringComparer.CurrentCultureIgnoreCase.Compare(left?.Name, right?.Name);
            return comparison;
        }

        private int GetActiveAivLimit(FRONT_Multiplayer_AISettings view)
        {
            if (HostEnhancementsEnabled)
                return AivAicPresetStore.MaximumAivEntries;
            return view != null && MpModeField.GetValue(view) is bool mpMode && mpMode ? 1 : 8;
        }

        private static void ChangeSort(ref SortField current, ref bool ascending, SortField requested)
        {
            if (current == requested)
                ascending = !ascending;
            else
            {
                current = requested;
                ascending = requested == SortField.Name;
            }
        }

        private void RefreshEnhancedLists()
        {
            if (!IsActive || activeView == null ||
                aivListControl == null || aicListControl == null)
                return;

            if (!PresentationEnabled)
            {
                FRONT_Multiplayer.MPAIVInfo current = GetAivInfo(activeView);
                RestoreCanonicalLists(activeView, current);
                activeView.populateList(null, false);
                RestoreVanillaPresentation(activeView);
                ApplySelectionListMode(activeView, HostEnhancementsEnabled);
                selectionList.Refresh(current, HostEnhancementsEnabled && IsCustomAivMode(current, activeView));
                return;
            }
            // Vanilla may reapply template dimensions after the XAML patch has run.
            ApplyAivFooterLayout();

            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(activeView);
            List<CustomisationFileManager.CustomAIV> canonicalAivs = GetCanonicalAivs(info);
            List<CustomisationFileManager.CustomLordConfig> canonicalAics = GetCanonicalAics(info);
            if (canonicalAivs == null || canonicalAics == null)
                return;

            List<CustomisationFileManager.CustomAIV> selectedAivs = GetSelectedAivs(aivListControl);
            List<CustomisationFileManager.CustomAIV> visibleAivs =
                new List<CustomisationFileManager.CustomAIV>(canonicalAivs);
            visibleAivs.RemoveAll(aiv => !ContainsIgnoreCase(aiv?.AIVName, aivSearchText));
            if (aivSortField != SortField.None)
                visibleAivs.Sort((left, right) => CompareAivs(left, right, canonicalAivs, info));

            ObservableCollection<FileRow> aivRows = BuildAivRows(visibleAivs);
            // Vanilla and optional dialog extensions translate selected row indexes through this field.
            AivListField.SetValue(activeView, visibleAivs);
            aivListControl.ItemsSource = aivRows;
            SelectAivs(aivRows, selectedAivs);

            CustomisationFileManager.CustomLordConfig selectedAic =
                info?.lordConfig ?? (aicListControl.SelectedItem as FileRow)?.lordConfig;
            List<CustomisationFileManager.CustomLordConfig> visibleAics =
                new List<CustomisationFileManager.CustomLordConfig>(canonicalAics);
            if (info != null && !info.builtInLord)
            {
                visibleAics.RemoveAll(aic => !ContainsIgnoreCase(aic?.name, aicSearchText));
                if (aicSortField != SortField.None)
                    visibleAics.Sort(CompareAics);
            }

            // Vanilla's SelectionChanged handler indexes this private list directly.
            LordListField.SetValue(activeView, visibleAics);
            ObservableCollection<FileRow> aicRows = BuildAicRows(visibleAics);
            aicListControl.ItemsSource = aicRows;
            if (info != null && !info.builtInLord)
                SelectAic(aicRows, selectedAic);
            RefreshAicDropdownEntries(canonicalAics, info);

            aivListControl.Margin = new Thickness(0f, 24f, 0f, 0f);
            aicListControl.Margin = new Thickness(0f, 24f, 0f, 0f);
            SetColumnWidths(aivListControl, 70f, 290f);
            SetColumnWidths(aicListControl, 70f, 200f, 90f);
            bool aicEnabled = aicListControl.IsEnabled;
            aicHeaderPanel.IsEnabled = aicEnabled;
            aicSearchPanel.IsEnabled = aicEnabled;
            selectionList.Refresh(info, HostEnhancementsEnabled && IsCustomAivMode(info, activeView));
        }

        private int CompareAivs(
            CustomisationFileManager.CustomAIV left,
            CustomisationFileManager.CustomAIV right,
            List<CustomisationFileManager.CustomAIV> canonical,
            FRONT_Multiplayer.MPAIVInfo info)
        {
            int comparison = 0;
            if (aivSortField == SortField.Origin)
            {
                comparison = GetAivOrigin(left, canonical.IndexOf(left), info)
                    .CompareTo(GetAivOrigin(right, canonical.IndexOf(right), info));
                if (!aivSortAscending)
                    comparison = -comparison;
            }
            if (comparison == 0)
                comparison = StringComparer.CurrentCultureIgnoreCase.Compare(left?.AIVName, right?.AIVName);
            return aivSortField == SortField.Name && !aivSortAscending ? -comparison : comparison;
        }

        private int CompareAics(
            CustomisationFileManager.CustomLordConfig left,
            CustomisationFileManager.CustomLordConfig right)
        {
            int comparison = 0;
            if (aicSortField == SortField.Origin)
                comparison = (left?.workshop ?? false).CompareTo(right?.workshop ?? false);
            else if (aicSortField == SortField.Power)
                comparison = GetPower(left).CompareTo(GetPower(right));

            if (comparison != 0 && !aicSortAscending)
                comparison = -comparison;
            if (comparison == 0)
                comparison = StringComparer.CurrentCultureIgnoreCase.Compare(left?.name, right?.name);
            return aicSortField == SortField.Name && !aicSortAscending ? -comparison : comparison;
        }

        private static int GetAivOrigin(
            CustomisationFileManager.CustomAIV aiv,
            int canonicalIndex,
            FRONT_Multiplayer.MPAIVInfo info)
        {
            if (aiv == null)
                return int.MaxValue;
            if (aiv.builtIn)
            {
                if (info != null && info.lordType < 16 && canonicalIndex >= 16)
                    return 2;
                if (info != null && info.lordType < 16 && canonicalIndex >= 8)
                    return 1;
                return 0;
            }
            return aiv.workshop ? 4 : 3;
        }

        private static int GetPower(CustomisationFileManager.CustomLordConfig config) =>
            config == null ? 0 : config.lordData.lord_power_display_level;

        private static ObservableCollection<FileRow> BuildAivRows(
            IEnumerable<CustomisationFileManager.CustomAIV> aivs)
        {
            ObservableCollection<FileRow> rows = new ObservableCollection<FileRow>();
            foreach (CustomisationFileManager.CustomAIV aiv in aivs)
            {
                rows.Add(new FileRow
                {
                    Text1 = aiv.AIVName,
                    aiv = aiv,
                    TypeImage = aiv.builtIn
                        ? MainViewModel.Instance.GameSprites[88]
                        : aiv.workshop
                            ? MainViewModel.Instance.GameSprites[89]
                            : MainViewModel.Instance.GameSprites[90]
                });
            }
            return rows;
        }

        private static ObservableCollection<FileRow> BuildAicRows(
            IEnumerable<CustomisationFileManager.CustomLordConfig> configs)
        {
            ObservableCollection<FileRow> rows = new ObservableCollection<FileRow>();
            foreach (CustomisationFileManager.CustomLordConfig config in configs)
            {
                rows.Add(new FileRow
                {
                    Text1 = config.name,
                    Text2 = GetPower(config).ToString(),
                    lordConfig = config,
                    TypeImage = config.workshop
                        ? MainViewModel.Instance.GameSprites[89]
                        : MainViewModel.Instance.GameSprites[90]
                });
            }
            return rows;
        }

        private void SelectAivs(
            ObservableCollection<FileRow> rows,
            List<CustomisationFileManager.CustomAIV> selected)
        {
            if (selected == null || selected.Count == 0)
                return;
            foreach (FileRow row in rows)
            {
                if (selected.Contains(row.aiv))
                    aivListControl.SelectedItems.Add(row);
            }
        }

        private static List<CustomisationFileManager.CustomAIV> GetSelectedAivs(ListView list)
        {
            List<CustomisationFileManager.CustomAIV> selected =
                new List<CustomisationFileManager.CustomAIV>();
            if (list?.SelectedItems == null)
                return selected;
            foreach (object item in list.SelectedItems)
            {
                CustomisationFileManager.CustomAIV aiv = (item as FileRow)?.aiv;
                if (aiv != null)
                    selected.Add(aiv);
            }
            return selected;
        }

        private void SelectAic(
            ObservableCollection<FileRow> rows,
            CustomisationFileManager.CustomLordConfig selected)
        {
            if (selected == null)
                return;
            foreach (FileRow row in rows)
            {
                if (ReferenceEquals(row.lordConfig, selected) || row.lordConfig.checksum == selected.checksum)
                {
                    aicListControl.SelectedItem = row;
                    return;
                }
            }
        }

        private void RefreshAicDropdownEntries(
            List<CustomisationFileManager.CustomLordConfig> canonicalAics,
            FRONT_Multiplayer.MPAIVInfo info)
        {
            var ordered = new List<CustomisationFileManager.CustomLordConfig>(canonicalAics);
            ordered.Sort((left, right) => AicDropdownPolicy.Compare(
                false,
                left?.name,
                left?.workshop ?? false,
                GetPower(left),
                false,
                right?.name,
                right?.workshop ?? false,
                GetPower(right)));

            suppressAicDropdownSelection = true;
            try
            {
                aicDropdownEntries.Clear();
                if (!AiSelectionRepair.IsCustom(info)) AddAicDropdownEntry(null, true);
                foreach (CustomisationFileManager.CustomLordConfig config in ordered)
                    AddAicDropdownEntry(config, false);
                if (aicDropdownResults != null)
                    aicDropdownResults.SelectedIndex = -1;
            }
            finally
            {
                suppressAicDropdownSelection = false;
            }

            SelectCurrentAicDropdownEntry(info);
        }

        private void AddAicDropdownEntry(
            CustomisationFileManager.CustomLordConfig config,
            bool isDefault)
        {
            int power = GetPower(config);
            if (!AicDropdownPolicy.Matches(
                    config?.name,
                    power,
                    isDefault,
                    AicDropdownDefaultText,
                    aicDropdownSearchText))
            {
                return;
            }

            AicDropdownOrigin origin = AicDropdownPolicy.GetOrigin(
                isDefault,
                config?.workshop ?? false);
            aicDropdownEntries.Add(new AicDropdownEntry(
                config,
                isDefault,
                AicDropdownPolicy.FormatDisplayName(
                    config?.name,
                    power,
                    isDefault,
                    AicDropdownDefaultText),
                GetAicDropdownIcon(origin),
                GetAicDropdownOriginHelp(origin)));
        }

        private void SelectCurrentAicDropdownEntry(FRONT_Multiplayer.MPAIVInfo info)
        {
            AicDropdownEntry selected = null;
            if (info == null || info.builtInLord || info.lordConfig == null)
            {
                selected = FindAicDropdownEntry(null, true);
                if (selected == null)
                    selected = CreateAicDropdownEntry(null, true);
            }
            else
            {
                selected = FindAicDropdownEntry(info.lordConfig, false) ??
                    CreateAicDropdownEntry(info.lordConfig, false);
            }

            selectedAicDropdownEntry = selected;
            OnPropertyChanged(nameof(SelectedAicDropdownText));
            OnPropertyChanged(nameof(SelectedAicDropdownIcon));
            OnPropertyChanged(nameof(SelectedAicDropdownOriginHelp));
        }

        private AicDropdownEntry FindAicDropdownEntry(
            CustomisationFileManager.CustomLordConfig config,
            bool isDefault)
        {
            foreach (AicDropdownEntry entry in aicDropdownEntries)
            {
                if (entry.IsDefault == isDefault &&
                    (isDefault || ReferenceEquals(entry.Config, config) ||
                     entry.Config?.checksum == config?.checksum))
                {
                    return entry;
                }
            }
            return null;
        }

        private AicDropdownEntry CreateAicDropdownEntry(
            CustomisationFileManager.CustomLordConfig config,
            bool isDefault)
        {
            int power = GetPower(config);
            AicDropdownOrigin origin = AicDropdownPolicy.GetOrigin(
                isDefault,
                config?.workshop ?? false);
            return new AicDropdownEntry(
                config,
                isDefault,
                AicDropdownPolicy.FormatDisplayName(
                    config?.name,
                    power,
                    isDefault,
                    AicDropdownDefaultText),
                GetAicDropdownIcon(origin),
                GetAicDropdownOriginHelp(origin));
        }

        private static ImageSource GetAicDropdownIcon(AicDropdownOrigin origin)
        {
            switch (origin)
            {
                case AicDropdownOrigin.Workshop:
                    return MainViewModel.Instance.GameSprites[89];
                case AicDropdownOrigin.Local:
                    return MainViewModel.Instance.GameSprites[90];
                default:
                    return MainViewModel.Instance.GameSprites[88];
            }
        }

        private string GetAicDropdownOriginHelp(AicDropdownOrigin origin)
        {
            switch (origin)
            {
                case AicDropdownOrigin.Workshop:
                    return SerpLocalization.Get("BugfixesAndQoL.AicDropdownWorkshop");
                case AicDropdownOrigin.Local:
                    return SerpLocalization.Get("BugfixesAndQoL.AicDropdownLocal");
                default:
                    return AicDropdownDefaultText;
            }
        }

        private void AicDropdownOpenSurfaceMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!PresentationEnabled || aicDropdownPopup == null || aicDropdownPopup.IsOpen)
                return;

            aicDropdownSearchText = string.Empty;
            List<CustomisationFileManager.CustomLordConfig> canonicalAics =
                GetCanonicalAics(GetAivInfo(activeView));
            if (canonicalAics == null)
                return;
            RefreshAicDropdownEntries(canonicalAics, GetAivInfo(activeView));
            aicDropdownPopup.IsOpen = true;
            if (e != null)
                e.Handled = true;
        }

        private void AicDropdownPopupOpened(object sender, Noesis.EventArgs e)
        {
            aicDropdownSessionActive = true;
            suppressAicDropdownSelection = true;
            aicDropdownSearchBox.Text = SelectedAicDropdownText;
            aicDropdownResults.SelectedIndex = -1;
            suppressAicDropdownSelection = false;
            aicDropdownSearchBox.Focus();
            aicDropdownSearchBox.SelectAll();
            UpdateDialogKeyboardState();
        }

        private void AicDropdownPopupClosed(object sender, Noesis.EventArgs e) =>
            EndAicDropdownSession();

        private void AicDropdownSearchTextChanged(object sender, Noesis.RoutedEventArgs e)
        {
            if (!aicDropdownSessionActive || suppressAicDropdownSelection)
                return;

            string query = aicDropdownSearchBox?.Text ?? string.Empty;
            if (string.Equals(aicDropdownSearchText, query, StringComparison.Ordinal))
                return;
            aicDropdownSearchText = query;
            List<CustomisationFileManager.CustomLordConfig> canonicalAics =
                GetCanonicalAics(GetAivInfo(activeView));
            if (canonicalAics != null)
                RefreshAicDropdownEntries(canonicalAics, GetAivInfo(activeView));
        }

        private void AicDropdownResultSelected(object sender, SelectionChangedEventArgs e)
        {
            if (!aicDropdownSessionActive || suppressAicDropdownSelection ||
                !(aicDropdownResults?.SelectedItem is AicDropdownEntry selected))
            {
                return;
            }

            ApplyAicDropdownSelection(selected);
            CloseAicDropdown();
        }

        private void ApplyAicDropdownSelection(AicDropdownEntry selected)
        {
            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(activeView);
            if (info == null || selected == null)
                return;

            if (selected.IsDefault)
            {
                if (settings.EnableMod && AiSelectionRepair.IsCustom(info))
                {
                    // Custom Lords have no built-in AIC. The synthetic default can only
                    // resolve through the optional package-selection repair.
                    if (!settings.EnableAiSelectionRepair) return;
                    var candidate = AiSelectionRepair.Copy(info);
                    candidate.builtInLord = true;
                    candidate.lordConfig = null;
                    if (!AiSelectionSafety.TryPrepare(candidate, log, "default AIC", true, out string failure))
                    {
                        AiSelectionSafety.ShowFailure(log, info.lordName, 0, failure);
                        return;
                    }
                    AiSelectionRepair.CopySelection(candidate, info);
                }
                else
                {
                    info.builtInLord = true;
                    info.lordConfig = null;
                }
                MainViewModel.Instance.CustomLordName = info.lordConfig?.name ?? string.Empty;
            }
            else if (selected.Config != null)
            {
                info.builtInLord = false;
                info.lordConfig = selected.Config;
                MainViewModel.Instance.CustomLordName = selected.Config.name ?? string.Empty;
            }
            else
            {
                return;
            }

            activeView.populateList(null, false);
            AttachAndRefresh(activeView, $"AIC dropdown selection '{selected.DisplayText}'");
            selectionLoaded?.Invoke(info);
        }

        private void AicListSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsActive)
                SelectCurrentAicDropdownEntry(GetAivInfo(activeView));
        }

        private void AicDropdownSearchFocusChanged(
            object sender,
            DependencyPropertyChangedEventArgs e) => UpdateDialogKeyboardState();

        private void CloseAicDropdown()
        {
            if (aicDropdownPopup?.IsOpen == true)
                aicDropdownPopup.IsOpen = false;
            if (aicDropdownSessionActive)
                EndAicDropdownSession();
        }

        private void EndAicDropdownSession()
        {
            if (!aicDropdownSessionActive)
                return;

            aicDropdownSessionActive = false;
            aicDropdownSearchText = string.Empty;
            suppressAicDropdownSelection = true;
            if (aicDropdownSearchBox != null)
            {
                bool wasFocused = aicDropdownSearchBox.IsKeyboardFocused;
                aicDropdownSearchBox.Text = SelectedAicDropdownText;
                if (wasFocused)
                    aicDropdownSearchBox.Keyboard.ClearFocus();
            }
            if (aicDropdownResults != null)
                aicDropdownResults.SelectedIndex = -1;
            suppressAicDropdownSelection = false;
            UpdateDialogKeyboardState();
        }

        private void AivSearchFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            aivSearchHasFocus = e.NewValue is bool focused && focused;
            UpdateDialogKeyboardState();
            OnPropertyChanged(nameof(AivSearchPlaceholderVisibility));
        }

        private void AicSearchFocusChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            aicSearchHasFocus = e.NewValue is bool focused && focused;
            UpdateDialogKeyboardState();
            OnPropertyChanged(nameof(AicSearchPlaceholderVisibility));
        }

        private void PresetNameFocusChanged(object sender, DependencyPropertyChangedEventArgs e) =>
            UpdateDialogKeyboardState();

        private void DialogVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is bool visible && !visible)
            {
                ClearSortHeaderHelp();
                Shared.AiSettingsHelpHover.ClearCurrentHelp();
                CloseAicDropdown();
            }
            UpdateDialogKeyboardState();
        }

        private void UpdateDialogKeyboardState()
        {
            bool dialogVisible = IsActive && activeView?.IsVisible == true;
            MainViewModel.Instance.SetNoesisKeyboardState(dialogVisible);
        }

        private void RestoreCanonicalLists(
            FRONT_Multiplayer_AISettings self,
            FRONT_Multiplayer.MPAIVInfo info)
        {
            List<CustomisationFileManager.CustomAIV> aivs = GetCanonicalAivs(info);
            List<CustomisationFileManager.CustomLordConfig> aics = GetCanonicalAics(info);
            if (aivs != null)
                AivListField.SetValue(self, aivs);
            if (aics != null)
                LordListField.SetValue(self, aics);
        }

        private void ApplyAivFooterLayout()
        {
            if (okButton == null)
                return;

            okButton.Width = 100f;
            okButton.HorizontalAlignment = HorizontalAlignment.Right;
            okButton.Margin = new Thickness(0f, 0f, 20f, 20f);
        }

        private static void RestoreVanillaPresentation(FRONT_Multiplayer_AISettings self)
        {
            ListView aiv = self.FindName("AIVList") as ListView;
            ListView aic = self.FindName("LordList") as ListView;
            if (aiv != null)
            {
                aiv.Margin = new Thickness(0f);
                SetColumnWidths(aiv, 40f, 320f);
            }
            if (aic != null)
            {
                aic.Margin = new Thickness(0f);
                SetColumnWidths(aic, 40f, 320f, 0f);
            }
            ApplySelectionListMode(self, false);
        }

        private static void ApplySelectionListMode(FRONT_Multiplayer_AISettings self, bool extended)
        {
            FrameworkElement host = self?.FindName("BugfixesAndQoLAivSelectionListHost") as FrameworkElement;
            FrameworkElement vanilla = null;
            if (self?.FindName("Player1_Kick") is FrameworkElement kick)
            {
                DependencyObject row = VisualTreeHelper.GetParent(kick);
                vanilla = row == null ? null : VisualTreeHelper.GetParent(row) as FrameworkElement;
            }
            if (host != null)
                host.Visibility = extended ? Visibility.Visible : Visibility.Collapsed;
            if (vanilla != null)
                vanilla.Visibility = extended ? Visibility.Collapsed : Visibility.Visible;
        }

        private static bool IsCustomAivMode(FRONT_Multiplayer.MPAIVInfo info) =>
            info != null && !info.builtIn && !info.community && !info.historical;

        private static bool IsCustomAivMode(
            FRONT_Multiplayer.MPAIVInfo info,
            FRONT_Multiplayer_AISettings view) =>
            IsCustomAivMode(info) && IsUserAivOptionChecked(view);

        private static bool IsUserAivOptionChecked(FRONT_Multiplayer_AISettings view) =>
            (view?.FindName("AIV_User") as RadioButton)?.IsChecked == true;

        private static void SelectCustomAivMode(FRONT_Multiplayer.MPAIVInfo info)
        {
            if (info == null)
                return;
            info.builtIn = false;
            info.community = false;
            info.historical = false;
        }

        private static void RefreshEmptyCustomMode(FRONT_Multiplayer_AISettings view)
        {
            FRONT_Multiplayer.MPAIVInfo info = GetAivInfo(view);
            // Vanilla skips populateList when Clear is pressed on an already empty list.
            if (info?.aivs?.Count == 0 && !IsUserAivOptionChecked(view))
                view.populateList(null, false);
        }

        private void TrimSelection(FRONT_Multiplayer.MPAIVInfo info, int maximum, string reason)
        {
            if (info?.aivs == null || info.aivs.Count <= maximum)
                return;
            int removed = info.aivs.Count - maximum;
            info.aivs.RemoveRange(maximum, removed);
            Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/AiCastleSettingsListEnhancementHook/TrimSelection", $"Bugfixes and QoL trimmed {removed} AIV candidates to Vanilla's {maximum}-entry limit ({reason}).");
        }

        private static void SetColumnWidths(ListView list, params float[] widths)
        {
            GridView grid = list?.View as GridView;
            if (grid == null || grid.Columns.Count != widths.Length)
                return;
            for (int i = 0; i < widths.Length; i++)
                grid.Columns[i].Width = widths[i];
        }

        private static List<CustomisationFileManager.CustomAIV> GetCanonicalAivs(
            FRONT_Multiplayer.MPAIVInfo info)
        {
            if (info == null)
                return null;
            return !string.IsNullOrEmpty(info.lordName)
                ? CustomisationFileManager.Instance.getLordAIVList(-1, info.lordName)
                : CustomisationFileManager.Instance.getLordAIVList(info.lordType);
        }

        private static List<CustomisationFileManager.CustomLordConfig> GetCanonicalAics(
            FRONT_Multiplayer.MPAIVInfo info)
        {
            if (info == null)
                return null;
            return !string.IsNullOrEmpty(info.lordName)
                ? CustomisationFileManager.Instance.getLordLordList(-1, info.lordName)
                : CustomisationFileManager.Instance.getLordLordList(info.lordType);
        }

        private static FRONT_Multiplayer.MPAIVInfo GetAivInfo(FRONT_Multiplayer_AISettings self) =>
            AivInfoField.GetValue(self) as FRONT_Multiplayer.MPAIVInfo;

        private static bool ContainsIgnoreCase(string value, string query) =>
            string.IsNullOrWhiteSpace(query) ||
            (!string.IsNullOrEmpty(value) && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);

        private static FieldInfo FindField(string name) =>
            typeof(FRONT_Multiplayer_AISettings).GetField(
                name,
                BindingFlags.Instance | BindingFlags.NonPublic) ??
            throw new MissingFieldException(typeof(FRONT_Multiplayer_AISettings).FullName, name);

        private static bool RequiresCanonicalLists(string param)
        {
            switch (param)
            {
                case "Default":
                case "Community":
                case "Historical":
                case "User":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsListMutation(string param)
        {
            if (!string.IsNullOrEmpty(param) && param.StartsWith("Kick_", StringComparison.Ordinal))
                return true;

            switch (param)
            {
                case "Default":
                case "Community":
                case "Historical":
                case "User":
                case "Add_Selected":
                case "Replace_Selected":
                case "Clear_Selected":
                case "LordDefault":
                case "LordUser":
                    return true;
                default:
                    return false;
            }
        }

        private void OnPropertyChanged(string propertyName) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    internal sealed class AivAicPresetRow
    {
        public AivAicPresetRow(AivAicPresetDefinition definition)
        {
            Definition = definition ?? throw new ArgumentNullException(nameof(definition));
        }

        public AivAicPresetDefinition Definition { get; }
        public string Name => Definition.Name;
        public string Saved => Definition.SavedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    }

    internal sealed class AicDropdownEntry
    {
        public AicDropdownEntry(
            CustomisationFileManager.CustomLordConfig config,
            bool isDefault,
            string displayText,
            ImageSource icon,
            string originHelp)
        {
            Config = config;
            IsDefault = isDefault;
            DisplayText = displayText ?? string.Empty;
            Icon = icon;
            OriginHelp = originHelp ?? string.Empty;
        }

        public CustomisationFileManager.CustomLordConfig Config { get; }
        public bool IsDefault { get; }
        public string DisplayText { get; }
        public ImageSource Icon { get; }
        public string OriginHelp { get; }
    }
}
