using APIShared.ModSettings;
using Noesis;
using SHCDESE.NoesisUtil;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using Shared;
using SHCDESE.API;
using SHCDESE.API.Components.ModManager;

namespace SerpsModsHost
{
    public sealed partial class SerpsModsDiagnosticsViewModel : APIShared.ModSettings.PresetLobbyModSettingsViewModel
    {
        internal PackErrorLog ErrorLog { get; }
        private Action refreshAction;
        private string packVersion = "unknown";
        private int expectedCount;
        private int validatedCount;
        private int registeredCount;
        private string scriptExtenderCompatibilityWarning = string.Empty;
        private ModSettingsSearchViewModel search;
        private readonly ObservableCollection<ModSettingsWorkingSource> globalSources = new ObservableCollection<ModSettingsWorkingSource>();
        private ModSettingsWorkingSource selectedGlobalSource;
        private string preferredGlobalSourceToken = string.Empty;
        private ModSettingsWorkingSource pendingGlobalSource;
        private bool globalResetConfirmationVisible;
        private string globalResetStatus = string.Empty;
        private bool globalResetStatusIsError;

        internal SerpsModsDiagnosticsViewModel(HashSet<string> expectedLogSources)
        {
            ErrorLog = new PackErrorLog(expectedLogSources,
                APIShared.ApiShared.ForMod(SerpsModsHostRuntime.PluginGuid).Ui.TryPost, RefreshErrorProperties);
            RefreshCommand = new RelayCommand(() => { RefreshRestartPreparation(); refreshAction?.Invoke(); });
            InitializeRestartPreparation();
            ClearErrorsCommand = new RelayCommand(ClearErrors);
            LoadGlobalSettingsSourceCommand = new RelayCommand(RequestGlobalSettingsReset);
            ConfirmGlobalSettingsResetCommand = new RelayCommand(ConfirmGlobalSettingsReset);
            CancelGlobalSettingsResetCommand = new RelayCommand(CancelGlobalSettingsReset);
            DismissGlobalSettingsResetStatusCommand = new RelayCommand(DismissGlobalSettingsResetStatus);
            ModSettingsWorkingSourceRegistry.SourcesChanged += RefreshGlobalSources;
            GameXAMLManagerAPI.Instance.RegisteredModSettings.CollectionChanged += OnRegisteredModSettingsChanged;
            PropertyChanged += OnDiagnosticsPropertyChanged;
            RefreshGlobalSources();
        }

        protected override string ResolveSettingsUiText(string key, string fallback) =>
            SerpLocalization.Get(key);

        public RelayCommand RefreshCommand { get; }
        public RelayCommand ClearErrorsCommand { get; }
        public RelayCommand LoadGlobalSettingsSourceCommand { get; }
        public RelayCommand ConfirmGlobalSettingsResetCommand { get; }
        public RelayCommand CancelGlobalSettingsResetCommand { get; }
        public RelayCommand DismissGlobalSettingsResetStatusCommand { get; }
        public ObservableCollection<ModSettingsWorkingSource> GlobalSettingsSources => globalSources;
        public ModSettingsWorkingSource SelectedGlobalSettingsSource
        {
            get => selectedGlobalSource;
            set
            {
                if (ReferenceEquals(selectedGlobalSource, value))
                    return;
                selectedGlobalSource = value;
                CancelGlobalSettingsReset();
                OnPropertyChanged(nameof(SelectedGlobalSettingsSource));
                RaiseGlobalSettingsResetProperties();
            }
        }
        public bool CanLoadGlobalSettingsSource
        {
            get
            {
                IModSettingsWorkingCopyEndpoint[] endpoints = GetTargets().Select(target => target.Endpoint).ToArray();
                return GlobalSettingsResetPolicy.CanReset(
                    globalResetConfirmationVisible,
                    IsLocalSettingsHost,
                    selectedGlobalSource != null,
                    endpoints.Length,
                    endpoints.Any(IsReadOnlyMissionEndpoint));
            }
        }
        public bool CanSelectGlobalSettingsSource
        {
            get
            {
                IModSettingsWorkingCopyEndpoint[] endpoints = GetTargets().Select(target => target.Endpoint).ToArray();
                return GlobalSettingsResetPolicy.CanSelect(
                    globalResetConfirmationVisible,
                    IsLocalSettingsHost,
                    endpoints.Length,
                    endpoints.Any(IsReadOnlyMissionEndpoint));
            }
        }
        public string GlobalSettingsSourceText => SerpLocalization.Get(SerpLocalization.SerpsModsResetSettingsTo);
        public string LoadGlobalSettingsSourceText => SerpLocalization.Get(SerpLocalization.SerpsModsResetSettings);
        public string GlobalSettingsSourceHelpText => SerpLocalization.Get(SerpLocalization.SerpsModsResetSettingsHelp);
        public string GlobalSettingsResetConfirmationTitle => SerpLocalization.Get(SerpLocalization.SerpsModsResetSettingsConfirmTitle);
        public string GlobalSettingsResetConfirmationText => SerpLocalization.Get(
            SerpLocalization.SerpsModsResetSettingsConfirm,
            "Source", pendingGlobalSource?.DisplayName ?? selectedGlobalSource?.DisplayName ?? string.Empty);
        public string GlobalSettingsResetConfirmText => SerpLocalization.Get(SerpLocalization.SerpsModsResetSettingsConfirmButton);
        public string GlobalSettingsResetCancelText => SerpLocalization.Get(SerpLocalization.SerpsModsResetSettingsCancelButton);
        public Visibility GlobalSettingsResetConfirmationVisibility =>
            globalResetConfirmationVisible ? Visibility.Visible : Visibility.Collapsed;
        public string GlobalSettingsResetStatusText => globalResetStatus;
        public Visibility GlobalSettingsResetStatusVisibility =>
            string.IsNullOrWhiteSpace(globalResetStatus) ? Visibility.Collapsed : Visibility.Visible;
        public Visibility GlobalSettingsResetErrorVisibility =>
            globalResetStatusIsError && !string.IsNullOrWhiteSpace(globalResetStatus)
                ? Visibility.Visible
                : Visibility.Collapsed;
        public Visibility GlobalSettingsResetSuccessVisibility =>
            Visibility.Collapsed;
        public string GlobalSettingsResetDismissText => SerpLocalization.Get(SerpLocalization.SerpsModsResetSettingsDismiss);
        public ModSettingsSearchViewModel Search => search;
        public string TitleText => SerpLocalization.Get(SerpLocalization.SerpsModsStatusTitle);
        public string GameModeNoticeText => SerpLocalization.Get(SerpLocalization.SerpsModsGameModeNotice);
        public string SummaryTitleText => SerpLocalization.Get(SerpLocalization.SerpsModsSummaryTitle);
        public string ErrorsTitleText => SerpLocalization.Get(SerpLocalization.SerpsModsErrorsTitle);
        public string HookFailureNoticeText => SerpLocalization.Get(SerpLocalization.SerpsModsHookFailureNotice);
        public string LatestHookFailure => ErrorLog.LatestHookFailure;
        public Visibility HookFailureVisibility => LatestHookFailure == null ? Visibility.Collapsed : Visibility.Visible;
        public string RefreshText => SerpLocalization.Get(SerpLocalization.SerpsModsRefresh);
        public string RefreshHelpText => SerpLocalization.Get(SerpLocalization.SerpsModsRefreshHelp);
        public string ClearErrorsText => SerpLocalization.Get(SerpLocalization.SerpsModsClearErrors);
        public string ClearErrorsHelpText => SerpLocalization.Get(SerpLocalization.SerpsModsClearErrorsHelp);
        public string NoErrorsText => SerpLocalization.Get(SerpLocalization.SerpsModsNoErrors);
        public string ScriptExtenderCompatibilityWarning => scriptExtenderCompatibilityWarning;
        public Visibility ScriptExtenderCompatibilityWarningVisibility =>
            string.IsNullOrWhiteSpace(scriptExtenderCompatibilityWarning)
                ? Visibility.Collapsed
                : Visibility.Visible;
        public string SummaryText => SerpLocalization.Get(
            SerpLocalization.SerpsModsSummaryFormat,
            "Version", packVersion,
            "Expected", expectedCount,
            "Validated", validatedCount,
            "Registered", registeredCount);
        private int duplicates;
        public string InstallationWarning
        {
            get
            {
                string key = PackErrorLog.InstallationKey(duplicates, ErrorLog.DeploymentBlocked);
                return key.Length == 0 ? string.Empty : SerpLocalization.Get(key, "Count", duplicates);
            }
        }
        public Visibility InstallationWarningVisibility =>
            duplicates > 0 || ErrorLog.DeploymentBlocked ? Visibility.Visible : Visibility.Collapsed;

        internal void SetDuplicates(int count)
        {
            if (duplicates == count) return;
            duplicates = count;
            RefreshInstallationWarning();
        }

        private void RefreshInstallationWarning()
        {
            OnPropertyChanged(nameof(InstallationWarning));
            OnPropertyChanged(nameof(InstallationWarningVisibility));
        }

        public string ErrorsText => ErrorLog.HasErrors ? ErrorLog.Text : NoErrorsText;
        public Visibility ErrorVisibility => ErrorLog.HasErrors ? Visibility.Visible : Visibility.Collapsed;

        public void SetRefreshAction(Action action) => refreshAction = action;

        private void RefreshGlobalSources()
        {
            string selectedId = selectedGlobalSource?.Id;
            globalSources.Clear();
            globalSources.Add(new ModSettingsWorkingSource { Id = ModSettingsWorkingSourceRegistry.ModDefaultsId, Kind = ModSettingsWorkingSourceKind.ModDefault, DisplayName = SerpLocalization.Get("Common.SettingsSourceDefaults") });
            foreach (ModSettingsWorkingSource source in ModSettingsWorkingSourceRegistry.GetProviderSources(string.Empty))
            {
                if (source.Kind == ModSettingsWorkingSourceKind.Trail) source.DisplayName = SerpLocalization.Get("Common.SettingsSourceTrail");
                if (source.Kind == ModSettingsWorkingSourceKind.Map) source.DisplayName = SerpLocalization.Get("Common.SettingsSourceMap");
                if (source.Kind == ModSettingsWorkingSourceKind.Personal) source.DisplayName = SerpLocalization.Get("Common.SettingsSourcePersonal");
                globalSources.Add(source);
            }
            ModSettingsWorkingSource preferredSource = globalSources.FirstOrDefault(item => item.IsPreferred) ??
                globalSources.FirstOrDefault(item => string.Equals(item.Id, ModSettingsWorkingSourceRegistry.ModDefaultsId, StringComparison.Ordinal));
            string preferred = preferredSource?.Id ?? ModSettingsWorkingSourceRegistry.ModDefaultsId;
            string preferredToken = preferred + "\n" + (preferredSource?.PreferenceContextId ?? string.Empty);
            bool preferredChanged = !string.Equals(preferredGlobalSourceToken, preferredToken, StringComparison.Ordinal);
            selectedGlobalSource = (preferredChanged
                    ? globalSources.FirstOrDefault(item => string.Equals(item.Id, preferred, StringComparison.Ordinal))
                    : globalSources.FirstOrDefault(item => string.Equals(item.Id, selectedId, StringComparison.Ordinal))) ??
                globalSources.FirstOrDefault(item => string.Equals(item.Id, preferred, StringComparison.Ordinal)) ??
                globalSources.FirstOrDefault();
            preferredGlobalSourceToken = preferredToken;
            OnPropertyChanged(nameof(GlobalSettingsSources));
            OnPropertyChanged(nameof(SelectedGlobalSettingsSource));
            CancelGlobalSettingsReset();
            RaiseGlobalSettingsResetProperties();
        }

        private void RequestGlobalSettingsReset()
        {
            if (!CanLoadGlobalSettingsSource)
                return;
            pendingGlobalSource = selectedGlobalSource;
            globalResetConfirmationVisible = true;
            DismissGlobalSettingsResetStatus();
            RaiseGlobalSettingsResetProperties();
        }

        private void ConfirmGlobalSettingsReset()
        {
            ModSettingsWorkingSource source = pendingGlobalSource;
            if (!globalResetConfirmationVisible || source == null)
                return;

            pendingGlobalSource = null;
            globalResetConfirmationVisible = false;
            try
            {
                ResetTarget[] targets = GetTargets();
                IModSettingsWorkingCopyEndpoint[] endpoints = targets.Select(target => target.Endpoint).ToArray();
                if (endpoints.Length == 0 || !IsLocalSettingsHost || endpoints.Any(IsReadOnlyMissionEndpoint))
                    throw new InvalidOperationException("The shared ModSettings reset is not available in the current context.");

                bool missionContext = endpoints.Any(endpoint => endpoint.IsMissionPresetActive);
                if (missionContext || !string.Equals(source.Id, ModSettingsWorkingSourceRegistry.ModDefaultsId, StringComparison.Ordinal))
                {
                    ModSettingsWorkingSourceRegistry.ApplyMany(targets.Select(target => target.Guid), source.Id);
                }
                else
                {
                    GlobalSettingsResetPolicy.ApplyAtomically(
                        endpoints,
                        endpoint => endpoint.System_CreateCurrentWorkingSnapshot(),
                        endpoint => endpoint.System_LoadModDefaults(),
                        (endpoint, snapshot) => endpoint.System_ApplyWorkingSnapshot(snapshot));
                }

                globalResetStatusIsError = false;
                globalResetStatus = string.Empty;
            }
            catch (Exception exception)
            {
                globalResetStatusIsError = true;
                globalResetStatus = SerpLocalization.Get(
                    SerpLocalization.SerpsModsResetSettingsFailed,
                    "Reason", exception.Message);
                RecordError(globalResetStatus);
            }
            RaiseGlobalSettingsResetProperties();
        }

        private void CancelGlobalSettingsReset()
        {
            if (!globalResetConfirmationVisible && pendingGlobalSource == null)
                return;
            pendingGlobalSource = null;
            globalResetConfirmationVisible = false;
            RaiseGlobalSettingsResetProperties();
        }

        private void DismissGlobalSettingsResetStatus()
        {
            if (globalResetStatus.Length == 0)
                return;
            globalResetStatus = string.Empty;
            globalResetStatusIsError = false;
            RaiseGlobalSettingsResetProperties();
        }

        private ResetTarget[] GetTargets() =>
            GameXAMLManagerAPI.Instance.RegisteredModSettings
                .Where(entry => GlobalSettingsResetPolicy.IsSupportedSerpsTarget(
                    entry?.Plugin?.Info?.Metadata?.GUID,
                    entry?.ViewModel is IModSettingsWorkingCopyEndpoint))
                .GroupBy(entry => entry.Plugin.Info.Metadata.GUID, StringComparer.OrdinalIgnoreCase)
                .Select(group => new ResetTarget(
                    group.Key,
                    (IModSettingsWorkingCopyEndpoint)group.First().ViewModel))
                .ToArray();

        private void OnRegisteredModSettingsChanged(object sender, NotifyCollectionChangedEventArgs args) =>
            RaiseGlobalSettingsResetProperties();

        private sealed class ResetTarget
        {
            public ResetTarget(string guid, IModSettingsWorkingCopyEndpoint endpoint)
            {
                Guid = guid;
                Endpoint = endpoint;
            }

            public string Guid { get; }
            public IModSettingsWorkingCopyEndpoint Endpoint { get; }
        }

        private static bool IsReadOnlyMissionEndpoint(IModSettingsWorkingCopyEndpoint endpoint) =>
            endpoint.IsMissionPresetActive &&
            endpoint is PresetLobbyModSettingsViewModel settings &&
            !settings.MissionPresetEditable;

        private void OnDiagnosticsPropertyChanged(object sender, PropertyChangedEventArgs args)
        {
            if (args == null ||
                string.Equals(args.PropertyName, nameof(IsLocalSettingsHost), StringComparison.Ordinal) ||
                string.Equals(args.PropertyName, nameof(IsMissionPresetActive), StringComparison.Ordinal) ||
                string.Equals(args.PropertyName, nameof(MissionPresetEditable), StringComparison.Ordinal))
            {
                RaiseGlobalSettingsResetProperties();
            }
        }

        private void RaiseGlobalSettingsResetProperties()
        {
            OnPropertyChanged(nameof(CanLoadGlobalSettingsSource));
            OnPropertyChanged(nameof(CanSelectGlobalSettingsSource));
            OnPropertyChanged(nameof(GlobalSettingsResetConfirmationText));
            OnPropertyChanged(nameof(GlobalSettingsResetConfirmationVisibility));
            OnPropertyChanged(nameof(GlobalSettingsResetStatusText));
            OnPropertyChanged(nameof(GlobalSettingsResetStatusVisibility));
            OnPropertyChanged(nameof(GlobalSettingsResetErrorVisibility));
            OnPropertyChanged(nameof(GlobalSettingsResetSuccessVisibility));
        }

        public void SetSearch(ModSettingsSearchViewModel value)
        {
            search = value;
            OnPropertyChanged(nameof(Search));
        }

        public void SetStatus(string version, int expected, int validated, int registered)
        {
            packVersion = string.IsNullOrWhiteSpace(version) ? "unknown" : version;
            expectedCount = expected;
            validatedCount = validated;
            registeredCount = registered;
            OnPropertyChanged(nameof(SummaryText));
        }

        public void SetScriptExtenderCompatibilityWarning(string warning)
        {
            scriptExtenderCompatibilityWarning = warning ?? string.Empty;
            OnPropertyChanged(nameof(ScriptExtenderCompatibilityWarning));
            OnPropertyChanged(nameof(ScriptExtenderCompatibilityWarningVisibility));
        }

        public void RecordError(string text) => ErrorLog.Record(text);

        private void ClearErrors() => ErrorLog.Clear();

        private void RefreshErrorProperties()
        {
            RefreshInstallationWarning();
            OnPropertyChanged(nameof(ErrorsText));
            OnPropertyChanged(nameof(ErrorVisibility));
            OnPropertyChanged(nameof(LatestHookFailure));
            OnPropertyChanged(nameof(HookFailureVisibility));
        }
    }
}
