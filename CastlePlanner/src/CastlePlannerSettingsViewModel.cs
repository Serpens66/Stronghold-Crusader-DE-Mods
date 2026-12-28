using APIShared.Input;
using APIShared.ModSettings;
using BepInEx.Logging;
using SHCDESE.API;
using SHCDESE.API.Components.ModManager;
using SHCDESE.API.Components.Network;
using SHCDESE.NoesisUtil;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Input;
using UnityEngine;

namespace CastlePlanner
{
    internal sealed class BulkObservableCollection<T> : ObservableCollection<T>
    {
        internal void ReplaceWith(IEnumerable<T> values)
        {
            Items.Clear();
            foreach (T value in values)
                Items.Add(value);
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(new NotifyCollectionChangedEventArgs(
                NotifyCollectionChangedAction.Reset));
        }
    }

    public sealed class CastlePlannerSettingsViewModel : APIShared.ModSettings.PresetLobbyModSettingsViewModel
    {
        private readonly ManualLogSource log;
        private AivFileCatalog catalog = new AivFileCatalog();
        private readonly CastlePlannerRuntimeStorage runtimeStorage;
        private readonly RuntimePersistedState runtimeState =
            new RuntimePersistedState();
        private bool enableClientFeatures = true;
        private bool enableMod = true;
        private bool enableAivPlacementLobby = true;
        private bool blueprints = true;
        private bool blueprintShowFortifications = true;
        private bool blueprintShowBuildings = true;
        private bool blueprintShowDefensiveGroundFeatures = true;
        private bool blueprintShowFearFactorBuildings = true;
        private bool spawnCastle;
        private int castleSelectionTimeoutSeconds =
            FreeCastleProtocol.DefaultPreviewTimeoutSeconds;
        private bool spawnFortifications =
            CastleSpawnContentPolicy.DefaultFortifications;
        private bool spawnBuildings = CastleSpawnContentPolicy.DefaultBuildings;
        private bool spawnDefensiveGroundFeatures =
            CastleSpawnContentPolicy.DefaultDefensiveGroundFeatures;
        private bool spawnFearFactorBuildings =
            CastleSpawnContentPolicy.DefaultFearFactorBuildings;
        private bool spawnSiegeEngines =
            CastleSpawnContentPolicy.DefaultSiegeEngines;
        private bool spawnBraziersAndFlags;
        private bool allowRotation = CastleSpawnContentPolicy.DefaultAllowRotation;
        private string selectedCastle;
        private bool castleCatalogLoaded;
        private Task<CatalogLoadResult> castleCatalogTask;
        private DateTime nextCatalogRetryUtc;
        private const int HotkeyKeyMask = 0xffff;
        private const int HotkeyAltMask = 1 << 16;
        private const int HotkeyControlMask = 1 << 17;
        private const int HotkeyShiftMask = 1 << 18;
        private const int HotkeyModifierMask = HotkeyAltMask | HotkeyControlMask | HotkeyShiftMask;
        private int blueprintHotkey;
        private double blueprintIconScale;
        private double blueprintIconAlpha;
        private bool isCapturingHotkey;
        private ModKeybindRegistration blueprintKeybind;
        private readonly BulkObservableCollection<string> castleOptions =
            new BulkObservableCollection<string>();

        protected override string ResolveSettingsUiText(string key, string fallback) =>
            SerpLocalization.Get(key);

        protected override void OnSettingsSnapshotApplied()
        {
            base.OnSettingsSnapshotApplied();
            if (!CanEditHostSettings ||
                !CastleSpawnContentPolicy.ShouldDisableBeforeContentChange(
                    spawnCastle,
                    true,
                    spawnFortifications,
                    spawnBuildings,
                    spawnDefensiveGroundFeatures,
                    spawnFearFactorBuildings,
                    spawnSiegeEngines,
                    spawnBraziersAndFlags,
                    allowRotation))
            {
                return;
            }

            // Snapshot property order must not decide the final invariant.
            SpawnCastle = false;
        }

        public CastlePlannerSettingsViewModel(
            ManualLogSource log,
            string pluginAssemblyLocation)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            if (string.IsNullOrWhiteSpace(pluginAssemblyLocation))
            {
                throw new ArgumentException(
                    "The plugin assembly location is required.",
                    nameof(pluginAssemblyLocation));
            }

            blueprintHotkey = (int)KeyCode.None;
            blueprintIconScale = 1.0;
            blueprintIconAlpha = 0.3;

            runtimeStorage = new CastlePlannerRuntimeStorage(
                pluginAssemblyLocation,
                message => Shared.DebugLogHelper.LogWarningLimited(
                    log, "CastlePlanner/runtime-storage", message));
            runtimeStorage.Load(runtimeState);
            NormalizeRuntimeState();
            ResetToDefaultCommand = new RelayCommand(ResetToDefault);
            AssignHotkeyCommand = new RelayCommand(BeginHotkeyCapture);
            ClearHotkeyCommand = new RelayCommand(ClearHotkey);
            HotkeyInputCommand =
                new ParameterRelayCommand(CaptureNoesisHotkeyInput);
        }

        internal event Action SettingsChanged;
        internal event Action BlueprintVisualSettingsChanged;
        internal event Action BlueprintContentSettingsChanged;

        public ObservableCollection<string> CastleOptions => castleOptions;

        public ICommand AssignHotkeyCommand { get; }
        public ICommand ClearHotkeyCommand { get; }
        public ICommand HotkeyInputCommand { get; }
        public RelayCommand ResetToDefaultCommand { get; }

        public int AvailableFileCount => CastleOptions.Count;

        internal string GetCastleDisplayName(string option) =>
            catalog.GetDisplayName(option);

        internal bool TryResolveCastleDisplayName(
            string displayName,
            IEnumerable<string> availableOptions,
            out string option) =>
            catalog.TryResolveDisplayName(
                displayName,
                availableOptions,
                out option);

        internal bool EnsureCastleCatalogLoaded()
        {
            PumpCastleCatalogLoad();
            return castleCatalogLoaded;
        }

        internal void PumpCastleCatalogLoad()
        {
            if (castleCatalogLoaded)
                return;

            if (castleCatalogTask != null)
            {
                if (!castleCatalogTask.IsCompleted)
                    return;

                Task<CatalogLoadResult> completed = castleCatalogTask;
                castleCatalogTask = null;
                if (completed.Status != TaskStatus.RanToCompletion)
                {
                    Exception error = completed.Exception?.GetBaseException() ??
                        new InvalidOperationException(
                            $"AIVJSON catalog task ended with {completed.Status}.");
                    nextCatalogRetryUtc = DateTime.UtcNow.AddSeconds(5);
                    Shared.DebugLogHelper.LogErrorLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/PumpCastleCatalogLoad.asynchronous-aivjson-catalog-loading-failed", $"Asynchronous AIVJSON catalog loading failed and will be retried: {error}");
                    Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ =>
                        Shared.UnityMainThreadDispatch.TryEnqueue(PumpCastleCatalogLoad));
                    return;
                }

                ApplyCastleCatalog(completed.Result);
                return;
            }

            if ((!IsBlueprintMode && !(IsSpawnMode && HasSpawnContent)) ||
                DateTime.UtcNow < nextCatalogRetryUtc ||
                !Shared.WorkshopContentPaths.IsSteamworksReady())
            {
                return;
            }

            try
            {
                // Unity/Steam-backed source discovery stays on the main thread. All recursive
                // filesystem work and hashing then runs incrementally on a worker.
                AivFileCatalog.DiscoveryPlan plan = AivFileCatalog.PrepareDiscovery(
                    message => Shared.DebugLogHelper.LogWarningLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/PumpCastleCatalogLoad", message));
                castleCatalogTask = Task.Run(() =>
                {
                    var workerCatalog = new AivFileCatalog();
                    var warnings = new System.Collections.Generic.List<string>();
                    IReadOnlyList<string> options = workerCatalog.Discover(
                        plan,
                        warnings.Add);
                    return new CatalogLoadResult(
                        workerCatalog,
                        options.ToArray(),
                        warnings.ToArray());
                });
                castleCatalogTask.ContinueWith(_ =>
                    Shared.UnityMainThreadDispatch.TryEnqueue(PumpCastleCatalogLoad));
                Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/PumpCastleCatalogLoad.asynchronous-aivjson-catalog-loading-started", "Asynchronous AIVJSON catalog loading started; recursive discovery and hashing will not block the game thread.");
            }
            catch (Exception ex)
            {
                nextCatalogRetryUtc = DateTime.UtcNow.AddSeconds(5);
                Shared.DebugLogHelper.LogErrorLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/PumpCastleCatalogLoad.aivjson-catalog-source-preparation", $"AIVJSON catalog source preparation failed and will be retried: {ex}");
                Task.Delay(TimeSpan.FromSeconds(5)).ContinueWith(_ =>
                    Shared.UnityMainThreadDispatch.TryEnqueue(PumpCastleCatalogLoad));
            }
        }

        private void ApplyCastleCatalog(CatalogLoadResult result)
        {
            if (result == null)
                throw new InvalidOperationException("The AIVJSON catalog task returned no result.");
            foreach (string warning in result.Warnings)
                Shared.DebugLogHelper.LogWarningLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/ApplyCastleCatalog", warning);

            catalog = result.Catalog;
            RefreshCastleOptions(result.Options);
            // Catalog readiness must retry Blueprint preparation even when the selection is unchanged.
            SettingsChanged?.Invoke();
        }

        private void RefreshCastleOptions(
            IReadOnlyList<string> discovered)
        {
            castleCatalogLoaded = true;
            if (CastleOptions.Count == discovered.Count)
            {
                bool unchanged = true;
                for (int index = 0; index < discovered.Count; index++)
                    unchanged &= string.Equals(CastleOptions[index], discovered[index], StringComparison.Ordinal);
                if (unchanged)
                {
                    return;
                }
            }

            string previous = selectedCastle ?? string.Empty;
            castleOptions.ReplaceWith(discovered);
            string defaultCastle = CastleOptions.Count > 0 ? CastleOptions[0] : string.Empty;
            string normalized = NormalizeCastle(previous, defaultCastle);
            bool selectionChanged = !string.Equals(selectedCastle, normalized, StringComparison.Ordinal);
            selectedCastle = normalized;
            OnPropertyChanged(nameof(AvailableFileCount));
            if (selectionChanged)
                OnPropertyChanged(nameof(SelectedCastle));
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/RefreshCastleOptions", $"CastlePlanner cached AIVJSON choices including Steam Workshop content; " +
                    $"unique={CastleOptions.Count}, identicalDuplicatesIgnored={catalog.IdenticalFileCount}, " +
                    $"nonAivContainersIgnored={catalog.IgnoredNonAivContainerCount}.");
        }

        private sealed class CatalogLoadResult
        {
            internal CatalogLoadResult(
                AivFileCatalog catalog,
                IReadOnlyList<string> options,
                IReadOnlyList<string> warnings)
            {
                Catalog = catalog;
                Options = options;
                Warnings = warnings;
            }

            internal AivFileCatalog Catalog { get; }
            internal IReadOnlyList<string> Options { get; }
            internal IReadOnlyList<string> Warnings { get; }
        }

        public string ResetToDefaultText => SerpLocalization.Get("Common.ResetToDefault");
        public string EnableClientFeaturesText => SerpLocalization.Get("CastlePlanner.EnableClientFeatures");
        public string EnableClientFeaturesHelpText => SerpLocalization.Get("CastlePlanner.EnableClientFeaturesHelp");
        public string EnableHostFeaturesText => SerpLocalization.Get("CastlePlanner.EnableHostFeatures");
        public string EnableHostFeaturesHelpText => SerpLocalization.Get("CastlePlanner.EnableHostFeaturesHelp");
        public string EnableAivPlacementLobbyText => SerpLocalization.Get("CastlePlanner.EnableAivPlacementLobby");
        public string EnableAivPlacementLobbyHelpText => SerpLocalization.Get("CastlePlanner.EnableAivPlacementLobbyHelp");
        public string TitleText => SerpLocalization.Get("CastlePlanner.Title");
        public string HelpText => SerpLocalization.Get("CastlePlanner.Help");
        public string BlueprintsText => SerpLocalization.Get("CastlePlanner.Blueprints");
        public string BlueprintsHelpText => SerpLocalization.Get("CastlePlanner.BlueprintsHelp");
        public string SpawnCastleText => SerpLocalization.Get("CastlePlanner.SpawnCastle");
        public string SpawnCastleHelpText => SerpLocalization.Get("CastlePlanner.SpawnCastleHelp");
        public string CastleSelectionTimeoutText =>
            SerpLocalization.Get("CastlePlanner.CastleSelectionTimeout");
        public string CastleSelectionTimeoutHelpText =>
            SerpLocalization.Get("CastlePlanner.CastleSelectionTimeoutHelp");
        public string CastleSelectionTimeoutValueText =>
            SerpLocalization.Get(
                "CastlePlanner.CastleSelectionTimeoutValue",
                "0", CastleSelectionTimeoutSeconds);
        public string SpawnFortificationsText => SerpLocalization.Get("CastlePlanner.SpawnFortifications");
        public string SpawnFortificationsHelpText => SerpLocalization.Get("CastlePlanner.SpawnFortificationsHelp");
        public string SpawnBuildingsText => SerpLocalization.Get("CastlePlanner.SpawnBuildings");
        public string SpawnBuildingsHelpText => SerpLocalization.Get("CastlePlanner.SpawnBuildingsHelp");
        public string SpawnDefensiveGroundFeaturesText => SerpLocalization.Get("CastlePlanner.SpawnDefensiveGroundFeatures");
        public string SpawnDefensiveGroundFeaturesHelpText => SerpLocalization.Get("CastlePlanner.SpawnDefensiveGroundFeaturesHelp");
        public string SpawnFearFactorBuildingsText => SerpLocalization.Get("CastlePlanner.SpawnFearFactorBuildings");
        public string SpawnFearFactorBuildingsHelpText => SerpLocalization.Get("CastlePlanner.SpawnFearFactorBuildingsHelp");
        public string SpawnSiegeEnginesText => SerpLocalization.Get("CastlePlanner.SpawnSiegeEngines");
        public string SpawnSiegeEnginesHelpText => SerpLocalization.Get("CastlePlanner.SpawnSiegeEnginesHelp");
        public string SpawnBraziersAndFlagsText => SerpLocalization.Get("CastlePlanner.SpawnBraziersAndFlags");
        public string SpawnBraziersAndFlagsHelpText => SerpLocalization.Get("CastlePlanner.SpawnBraziersAndFlagsHelp");
        public string AllowRotationText => SerpLocalization.Get("CastlePlanner.AllowRotation");
        public string AllowRotationHelpText => SerpLocalization.Get("CastlePlanner.AllowRotationHelp");
        public string HotkeyText => SerpLocalization.Get("CastlePlanner.Hotkey");
        public string HotkeyHelpText => SerpLocalization.Get("CastlePlanner.HotkeyHelp");
        public string ClearText => SerpLocalization.Get("Common.Clear");
        public string ClearHelpText => SerpLocalization.Get("CastlePlanner.ClearHelp");
        public string LocalOptionsText => SerpLocalization.Get("CastlePlanner.LocalOptions");
        public string CastleSectionTitleText => SerpLocalization.Get("CastlePlanner.CastleSectionTitle");
        public string PlacementControlsTitleText => SerpLocalization.Get("CastlePlanner.PlacementControlsTitle");

        [APIShared.ModSettings.PresetLocal]
        public bool EnableClientFeatures
        {
            get => enableClientFeatures;
            set
            {
                if (enableClientFeatures == value)
                    return;

                enableClientFeatures = value;
                OnPropertyChanged(nameof(EnableClientFeatures));
                OnPropertyChanged(nameof(IsBlueprintMode));
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/EnableClientFeatures", $"CastlePlanner local activation changed to {enableClientFeatures}.");
                PumpCastleCatalogLoad();
                SettingsChanged?.Invoke();
            }
        }

        [SyncHostOnly]
        public bool EnableMod
        {
            get => enableMod;
            set
            {
                if (!CanMutateSetting(nameof(EnableMod)) || enableMod == value)
                    return;

                enableMod = value;
                OnPropertyChanged(nameof(EnableMod));
                OnPropertyChanged(nameof(IsSpawnMode));
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/EnableMod", $"CastlePlanner host activation changed to {enableMod}.");
                PumpCastleCatalogLoad();
                SettingsChanged?.Invoke();
            }
        }

        [SyncHostOnly]
        public bool EnableAivPlacementLobby
        {
            get => enableAivPlacementLobby;
            set
            {
                if (!CanMutateSetting(nameof(EnableAivPlacementLobby)) ||
                    enableAivPlacementLobby == value)
                {
                    return;
                }

                enableAivPlacementLobby = value;
                OnPropertyChanged(nameof(EnableAivPlacementLobby));
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/EnableAivPlacementLobby", $"CastlePlanner host AIV placement feature changed to {enableAivPlacementLobby}.");
            }
        }

        [APIShared.ModSettings.PresetLocal]
        public bool Blueprints
        {
            get => blueprints;
            set
            {
                if (blueprints == value)
                    return;

                blueprints = value;
                OnPropertyChanged(nameof(Blueprints));
                OnPropertyChanged(nameof(IsBlueprintMode));
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/Blueprints", $"CastlePlanner local Blueprints changed to {blueprints}.");
                PumpCastleCatalogLoad();
                SettingsChanged?.Invoke();
            }
        }

        [APIShared.ModSettings.PresetLocal]
        public bool BlueprintShowFortifications
        {
            get => blueprintShowFortifications;
            set => SetBlueprintContentOption(
                ref blueprintShowFortifications,
                value,
                nameof(BlueprintShowFortifications));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool BlueprintShowBuildings
        {
            get => blueprintShowBuildings;
            set => SetBlueprintContentOption(
                ref blueprintShowBuildings,
                value,
                nameof(BlueprintShowBuildings));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool BlueprintShowDefensiveGroundFeatures
        {
            get => blueprintShowDefensiveGroundFeatures;
            set => SetBlueprintContentOption(
                ref blueprintShowDefensiveGroundFeatures,
                value,
                nameof(BlueprintShowDefensiveGroundFeatures));
        }

        [APIShared.ModSettings.PresetLocal]
        public bool BlueprintShowFearFactorBuildings
        {
            get => blueprintShowFearFactorBuildings;
            set => SetBlueprintContentOption(
                ref blueprintShowFearFactorBuildings,
                value,
                nameof(BlueprintShowFearFactorBuildings));
        }

        [SyncHostOnly]
        public bool SpawnCastle
        {
            get => spawnCastle;
            set
            {
                if (!CanMutateSetting(nameof(SpawnCastle)))
                    return;

                if (spawnCastle == value)
                    return;

                if (CastleSpawnContentPolicy.ShouldResetBeforeEnabling(
                        spawnCastle,
                        value,
                        CanEditHostSettings && !IsApplyingSettingsSnapshot))
                {
                    ResetHostSpawnContentToDefaults();
                }

                spawnCastle = value;
                OnPropertyChanged(nameof(SpawnCastle));
                OnPropertyChanged(nameof(IsSpawnMode));
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/SpawnCastle", $"CastlePlanner host Spawn Castle changed to {spawnCastle}.");
                PumpCastleCatalogLoad();
                SettingsChanged?.Invoke();
            }
        }

        [SyncHostOnly]
        public int CastleSelectionTimeoutSeconds
        {
            get => castleSelectionTimeoutSeconds;
            set
            {
                if (!CanMutateSetting(nameof(CastleSelectionTimeoutSeconds)))
                    return;

                int normalized =
                    FreeCastleProtocol.NormalizePreviewTimeoutSeconds(value);
                if (castleSelectionTimeoutSeconds == normalized)
                    return;

                castleSelectionTimeoutSeconds = normalized;
                OnPropertyChanged(nameof(CastleSelectionTimeoutSeconds));
                OnPropertyChanged(nameof(CastleSelectionTimeoutValueText));
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/CastleSelectionTimeoutSeconds", $"CastlePlanner host castle-selection timeout changed to {castleSelectionTimeoutSeconds} real seconds.");
            }
        }

        [SyncHostOnly]
        public bool SpawnFortifications
        {
            get => spawnFortifications;
            set => SetHostSpawnOption(
                ref spawnFortifications,
                value,
                nameof(SpawnFortifications));
        }

        [SyncHostOnly]
        public bool SpawnBuildings
        {
            get => spawnBuildings;
            set => SetHostSpawnOption(ref spawnBuildings, value, nameof(SpawnBuildings));
        }

        [SyncHostOnly]
        public bool SpawnDefensiveGroundFeatures
        {
            get => spawnDefensiveGroundFeatures;
            set => SetHostSpawnOption(ref spawnDefensiveGroundFeatures, value, nameof(SpawnDefensiveGroundFeatures));
        }

        [SyncHostOnly]
        public bool SpawnFearFactorBuildings
        {
            get => spawnFearFactorBuildings;
            set => SetHostSpawnOption(ref spawnFearFactorBuildings, value, nameof(SpawnFearFactorBuildings));
        }

        [SyncHostOnly]
        public bool SpawnSiegeEngines
        {
            get => spawnSiegeEngines;
            set => SetHostSpawnOption(ref spawnSiegeEngines, value, nameof(SpawnSiegeEngines));
        }

        [SyncHostOnly]
        public bool SpawnBraziersAndFlags
        {
            get => spawnBraziersAndFlags;
            set => SetHostSpawnOption(
                ref spawnBraziersAndFlags,
                value,
                nameof(SpawnBraziersAndFlags));
        }

        [SyncHostOnly]
        public bool AllowRotation
        {
            get => allowRotation;
            set => SetHostSpawnOption(ref allowRotation, value, nameof(AllowRotation));
        }

        [APIShared.ModSettings.PresetLocal]
        public string SelectedCastle
        {
            get => selectedCastle;
            set
            {
                string normalized = NormalizeCastle(value, string.Empty);
                if (string.Equals(selectedCastle, normalized, StringComparison.Ordinal))
                    return;

                selectedCastle = normalized;
                OnPropertyChanged(nameof(SelectedCastle));
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/SelectedCastle", $"CastlePlanner local AIVJSON selection changed to '{selectedCastle}'.");
                SettingsChanged?.Invoke();
            }
        }

        [APIShared.ModSettings.PresetLocal]
        public int BlueprintHotkey
        {
            get => blueprintHotkey;
            set => SetHotkey(NormalizeHotkey(value));
        }

        [APIShared.ModSettings.PresetLocal]
        public double BlueprintIconScale
        {
            get => blueprintIconScale;
            set
            {
                double normalized = NormalizeIconScale(value);
                if (Math.Abs(blueprintIconScale - normalized) < 0.0001)
                    return;

                blueprintIconScale = normalized;
                OnPropertyChanged(nameof(BlueprintIconScale));
                OnPropertyChanged(nameof(BlueprintIconScaleText));
                BlueprintVisualSettingsChanged?.Invoke();
            }
        }

        [APIShared.ModSettings.PresetLocal]
        public double BlueprintIconAlpha
        {
            get => blueprintIconAlpha;
            set
            {
                double normalized = NormalizeIconAlpha(value);
                if (Math.Abs(blueprintIconAlpha - normalized) < 0.0001)
                    return;

                blueprintIconAlpha = normalized;
                OnPropertyChanged(nameof(BlueprintIconAlpha));
                OnPropertyChanged(nameof(BlueprintIconAlphaText));
                BlueprintVisualSettingsChanged?.Invoke();
            }
        }

        public string BlueprintIconScaleText =>
            BlueprintIconScale.ToString("0.00");

        public string BlueprintIconAlphaText =>
            BlueprintIconAlpha.ToString("0.00");

        public string HotkeyDisplayText =>
            BlueprintHotkey == 0
                ? SerpLocalization.Get("CastlePlanner.NotAssigned")
                : ModKeybinds.Format(ReadBlueprintKeybind());

        public string HotkeyCaptureButtonText =>
            isCapturingHotkey
                ? SerpLocalization.Get("CastlePlanner.PressAnyKey")
                : SerpLocalization.Get("CastlePlanner.AssignKey");

        public bool IsCapturingHotkey => isCapturingHotkey;
        public bool IsBlueprintMode => enableClientFeatures && blueprints;
        public bool IsSpawnMode => enableMod && spawnCastle;
        internal bool HasSpawnContent => CastleSpawnContentPolicy.HasAnyEnabled(
            spawnFortifications, spawnBuildings, spawnDefensiveGroundFeatures,
            spawnFearFactorBuildings, spawnSiegeEngines, spawnBraziersAndFlags);
        internal float BlueprintIconScaleValue => (float)blueprintIconScale;
        internal float BlueprintIconAlphaValue => (float)blueprintIconAlpha;

        internal AivSpawnOptions GetSpawnOptions(int playerId)
        {
            return new AivSpawnOptions
            {
                SpawnFortifications = SpawnFortifications,
                SpawnBuildings = SpawnBuildings,
                SpawnDefensiveGroundFeatures = SpawnDefensiveGroundFeatures,
                SpawnFearFactorBuildings = SpawnFearFactorBuildings,
                SpawnSiegeEngines = SpawnSiegeEngines,
                SpawnBraziersAndFlags = SpawnBraziersAndFlags
            };
        }

        internal AivSpawnOptions GetLocalPreviewSpawnOptions()
        {
            return GetSpawnOptions(0);
        }

        internal AivSpawnOptions GetBlueprintDisplayOptions()
        {
            return new AivSpawnOptions
            {
                SpawnFortifications = BlueprintShowFortifications,
                SpawnBuildings = BlueprintShowBuildings,
                SpawnDefensiveGroundFeatures =
                    BlueprintShowDefensiveGroundFeatures,
                SpawnFearFactorBuildings = BlueprintShowFearFactorBuildings,
                SpawnSiegeEngines = false,
                SpawnBraziersAndFlags = false
            };
        }

        private void SetBlueprintContentOption(
            ref bool field,
            bool value,
            string propertyName)
        {
            if (field == value)
                return;

            field = value;
            OnPropertyChanged(propertyName);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/SetBlueprintContentOption", $"CastlePlanner local {propertyName} changed to {value}.");
            BlueprintContentSettingsChanged?.Invoke();
        }

        private void SetHostSpawnOption(ref bool field, bool value, string propertyName)
        {
            if (!CanMutateSetting(propertyName) || field == value)
                return;

            bool projectedFortifications =
                propertyName == nameof(SpawnFortifications)
                    ? value
                    : spawnFortifications;
            bool projectedBuildings = propertyName == nameof(SpawnBuildings)
                ? value
                : spawnBuildings;
            bool projectedDefensiveGroundFeatures =
                propertyName == nameof(SpawnDefensiveGroundFeatures)
                    ? value
                    : spawnDefensiveGroundFeatures;
            bool projectedFearFactorBuildings =
                propertyName == nameof(SpawnFearFactorBuildings)
                    ? value
                    : spawnFearFactorBuildings;
            bool projectedSiegeEngines =
                propertyName == nameof(SpawnSiegeEngines)
                    ? value
                    : spawnSiegeEngines;
            bool projectedBraziersAndFlags =
                propertyName == nameof(SpawnBraziersAndFlags)
                    ? value
                    : spawnBraziersAndFlags;

            bool projectedAllowRotation = propertyName == nameof(AllowRotation)
                ? value : allowRotation;
            // A rotation-only start remains valid even without any AIV content.
            if (CastleSpawnContentPolicy.ShouldDisableBeforeContentChange(
                    spawnCastle,
                    CanEditHostSettings && !IsApplyingSettingsSnapshot,
                    projectedFortifications,
                    projectedBuildings,
                    projectedDefensiveGroundFeatures,
                    projectedFearFactorBuildings,
                    projectedSiegeEngines,
                    projectedBraziersAndFlags,
                    projectedAllowRotation))
            {
                SpawnCastle = false;
            }

            field = value;
            OnPropertyChanged(propertyName);
            OnPropertyChanged(nameof(HasSpawnContent));
            PumpCastleCatalogLoad();
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/SetHostSpawnOption", $"CastlePlanner host {propertyName} changed to {value}.");
            SettingsChanged?.Invoke();
        }

        private void ResetHostSpawnContentToDefaults()
        {
            AllowRotation = CastleSpawnContentPolicy.DefaultAllowRotation;
            SpawnFortifications = CastleSpawnContentPolicy.DefaultFortifications;
            SpawnBuildings = CastleSpawnContentPolicy.DefaultBuildings;
            SpawnDefensiveGroundFeatures =
                CastleSpawnContentPolicy.DefaultDefensiveGroundFeatures;
            SpawnFearFactorBuildings =
                CastleSpawnContentPolicy.DefaultFearFactorBuildings;
            SpawnSiegeEngines = CastleSpawnContentPolicy.DefaultSiegeEngines;
            SpawnBraziersAndFlags = false;
        }

        internal bool TryGetBlueprintHudPosition(
            out double normalizedX,
            out double normalizedY)
        {
            normalizedX = NormalizeUnitValue(
                runtimeState.BlueprintHudPositionX);
            normalizedY = NormalizeUnitValue(
                runtimeState.BlueprintHudPositionY);
            return runtimeState.HasBlueprintHudPosition;
        }

        internal void SaveBlueprintHudPosition(
            double normalizedX,
            double normalizedY)
        {
            runtimeState.HasBlueprintHudPosition = true;
            runtimeState.BlueprintHudPositionX =
                NormalizeUnitValue(normalizedX);
            runtimeState.BlueprintHudPositionY =
                NormalizeUnitValue(normalizedY);
            runtimeStorage.Save(runtimeState);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/SaveBlueprintHudPosition", $"Blueprint HUD position saved: " +
                    $"x={runtimeState.BlueprintHudPositionX:0.000}, " +
                    $"y={runtimeState.BlueprintHudPositionY:0.000}.");
        }

        internal void LogBlueprintHudMessage(string message)
        {
            Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/LogBlueprintHudMessage", message);
        }

        internal bool TryResolveSelectedFile(out string fullPath)
        {
            return catalog.TryResolve(selectedCastle, out fullPath);
        }

        internal bool TryPrepareSelectedCastle(
            int playerId,
            int rotation,
            out FreeCastleSelection selection,
            out string error)
        {
            selection = null;
            error = string.Empty;
            if (playerId < 1 || playerId > 8)
            {
                error = $"Invalid local player ID {playerId}.";
                return false;
            }
            if (rotation != 0 && rotation != 2 && rotation != 4 && rotation != 6)
            {
                error = $"Invalid castle rotation {rotation}.";
                return false;
            }
            if (!EnsureCastleCatalogLoaded() ||
                !catalog.TryResolveSelection(
                    selectedCastle,
                    out string filePath,
                    out ushort flagProjectileType,
                    out string flagWarning))
            {
                error = $"The selected AIVJSON is unavailable: '{selectedCastle}'.";
                return false;
            }

            try
            {
                if (!string.IsNullOrEmpty(flagWarning))
                    Shared.DebugLogHelper.LogWarningLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/TryPrepareSelectedCastle", flagWarning);
                string json = Shared.RuntimeFiles.ReadAllText(filePath);
                short[] raw = AivRawDataEncoder.Encode(AivJsonReader.Parse(json));
                selection = new FreeCastleSelection
                {
                    Mode = FreeCastleSelectionMode.Castle,
                    PlayerId = playerId,
                    Rotation = rotation,
                    SpawnBraziersAndFlags = SpawnBraziersAndFlags,
                    FlagProjectileType = flagProjectileType,
                    DisplayName = Path.GetFileNameWithoutExtension(selectedCastle),
                    RawData = raw,
                    ContentHash = FreeCastleProtocol.HashSelectionContent(
                        raw,
                        flagProjectileType)
                };
                FreeCastleProtocol.ValidateSelection(selection);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.GetBaseException().Message;
                selection = null;
                return false;
            }
        }

        internal bool TryRegisterBlueprintKeybind(Func<bool> canExecute, Action execute, out string reason)
        {
            var registration = new ModKeybindRegistration(
                CastlePlannerPlugin.PluginGuid, "blueprint-toggle", CastlePlannerPlugin.PluginName, () => HotkeyText,
                new KeybindChord(KeyCode.None), ReadBlueprintKeybind, chord => BlueprintHotkey = EncodeHotkey(chord),
                IsValidKeybind, CanEditBlueprintKeybind, canExecute, execute);
            if (!ModKeybinds.TryRegister(registration, out reason))
                return false;

            blueprintKeybind = registration;
            return true;
        }

        private bool CanEditBlueprintKeybind() =>
            CanEditClientSettings && Shared.MissionEvents.CurrentContext == null;

        private KeybindChord ReadBlueprintKeybind()
        {
            KeybindModifiers modifiers = KeybindModifiers.None;
            if ((BlueprintHotkey & HotkeyAltMask) != 0) modifiers |= KeybindModifiers.Alt;
            if ((BlueprintHotkey & HotkeyControlMask) != 0) modifiers |= KeybindModifiers.Control;
            if ((BlueprintHotkey & HotkeyShiftMask) != 0) modifiers |= KeybindModifiers.Shift;
            return new KeybindChord((KeyCode)(BlueprintHotkey & HotkeyKeyMask), modifiers);
        }

        private static int EncodeHotkey(KeybindChord chord) =>
            (int)chord.Key |
            ((chord.Modifiers & KeybindModifiers.Alt) != 0 ? HotkeyAltMask : 0) |
            ((chord.Modifiers & KeybindModifiers.Control) != 0 ? HotkeyControlMask : 0) |
            ((chord.Modifiers & KeybindModifiers.Shift) != 0 ? HotkeyShiftMask : 0);

        private static bool IsValidKeybind(KeybindChord chord) =>
            chord.Key == KeyCode.None
                ? chord.Modifiers == KeybindModifiers.None
                : (chord.Modifiers == KeybindModifiers.None || chord.Modifiers == KeybindModifiers.Alt ||
                   chord.Modifiers == KeybindModifiers.Control || chord.Modifiers == KeybindModifiers.Shift) &&
                   IsMainHotkey(chord.Key);

        private void CaptureNoesisHotkeyInput(object parameter)
        {
            if (isCapturingHotkey && parameter is Noesis.RoutedEventArgs args)
                ModKeybinds.TryCapture(args);
        }

        private bool IsHotkeyEditorActive()
        {
            var hub = SHCDESE.BepInEx.Bootstrap.Plugin.ModSettingsHubViewModel;
            return hub != null &&
                   hub.WindowVisibility == Noesis.Visibility.Visible &&
                   ReferenceEquals(hub.SelectedTab?.ViewModel, this);
        }

        private void BeginHotkeyCapture()
        {
            if (blueprintKeybind != null &&
                ModKeybinds.BeginCapture(blueprintKeybind, IsHotkeyEditorActive, () => SetCaptureState(false)))
                SetCaptureState(true);
        }

        private void ClearHotkey()
        {
            if (blueprintKeybind == null)
                return;

            ModKeybinds.CancelCapture(blueprintKeybind);
            blueprintKeybind.TrySet(new KeybindChord(KeyCode.None));
        }

        private void SetCaptureState(bool value)
        {
            if (isCapturingHotkey == value)
                return;

            isCapturingHotkey = value;
            OnPropertyChanged(nameof(IsCapturingHotkey));
            OnPropertyChanged(nameof(HotkeyCaptureButtonText));
        }

        private void SetHotkey(int key)
        {
            if (blueprintHotkey == key)
                return;

            blueprintHotkey = key;
            OnPropertyChanged(nameof(BlueprintHotkey));
            OnPropertyChanged(nameof(HotkeyDisplayText));
            if (blueprintKeybind != null)
                ModKeybinds.NotifyBindingChanged();
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/SetHotkey", $"Blueprint toggle hotkey changed to '{HotkeyDisplayText}' ({blueprintHotkey}).");
        }

        private string NormalizeCastle(string value, string fallback)
        {
            string candidate = value?.Trim() ?? string.Empty;
            foreach (string option in CastleOptions)
            {
                if (string.Equals(option, candidate, StringComparison.OrdinalIgnoreCase))
                    return option;
            }

            if (!string.IsNullOrEmpty(candidate))
            {
                // Preserve persisted choices until the one cached catalog scan has
                // actually run and Steam Workshop paths are available.
                if (!castleCatalogLoaded ||
                    !Shared.WorkshopContentPaths.IsSteamworksReady())
                {
                    return candidate;
                }

                Shared.DebugLogHelper.LogWarningLimited(log, "CastlePlanner/CastlePlannerSettingsViewModel/NormalizeCastle", $"Stored AIVJSON is no longer available: '{candidate}'.");
            }

            return fallback;
        }

        private static int NormalizeHotkey(int value)
        {
            if (value == 0)
                return 0;
            KeyCode key = (KeyCode)(value & HotkeyKeyMask);
            int modifiers = value & HotkeyModifierMask;
            return (value & ~(HotkeyKeyMask | HotkeyModifierMask)) == 0 &&
                   IsMainHotkey(key) &&
                   (modifiers & (modifiers - 1)) == 0
                ? value
                : 0;
        }

        internal static bool IsMainHotkey(KeyCode key) =>
            key != KeyCode.None &&
            key != KeyCode.LeftAlt && key != KeyCode.RightAlt &&
            key != KeyCode.LeftControl && key != KeyCode.RightControl &&
            key != KeyCode.LeftShift && key != KeyCode.RightShift &&
            Enum.IsDefined(typeof(KeyCode), key);

        private static double NormalizeIconScale(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return 1.0;

            // Keep malformed persisted values inside the range exposed by the HUD.
            return Math.Round(
                Math.Max(0.05, Math.Min(1.0, value)),
                2,
                MidpointRounding.AwayFromZero);
        }

        private static double NormalizeIconAlpha(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return 0.3;

            return Math.Round(
                Math.Max(0.0, Math.Min(1.0, value)),
                2,
                MidpointRounding.AwayFromZero);
        }

        private static double NormalizeUnitValue(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value))
                return 0.0;

            return Math.Max(0.0, Math.Min(1.0, value));
        }

        private void ResetToDefault()
        {
            EnableClientFeatures = true;
            Blueprints = true;
            BlueprintShowFortifications = true;
            BlueprintShowBuildings = true;
            BlueprintShowDefensiveGroundFeatures = true;
            BlueprintShowFearFactorBuildings = true;
            if (CanEditHostSettings)
            {
                EnableMod = true;
                EnableAivPlacementLobby = true;
                SpawnCastle = false;
                CastleSelectionTimeoutSeconds =
                    FreeCastleProtocol.DefaultPreviewTimeoutSeconds;
                ResetHostSpawnContentToDefaults();
            }

            // Every participant resets their own Blueprint preference.
            SelectedCastle = CastleOptions.Count > 0 ? CastleOptions[0] : string.Empty;
            BlueprintHotkey = (int)KeyCode.None;
            BlueprintIconScale = 1.0;
            BlueprintIconAlpha = 0.3;
        }

        private void NormalizeRuntimeState()
        {
            runtimeState.BlueprintHudPositionX = NormalizeUnitValue(
                runtimeState.BlueprintHudPositionX);
            runtimeState.BlueprintHudPositionY = NormalizeUnitValue(
                runtimeState.BlueprintHudPositionY);
        }

        private sealed class ParameterRelayCommand : ICommand
        {
            private readonly Action<object> execute;

            public ParameterRelayCommand(Action<object> execute)
            {
                this.execute =
                    execute ?? throw new ArgumentNullException(nameof(execute));
            }

            public bool CanExecute(object parameter)
            {
                return true;
            }

            public void Execute(object parameter)
            {
                execute(parameter);
            }

            public event System.EventHandler CanExecuteChanged
            {
                add { }
                remove { }
            }
        }

        private sealed class RuntimePersistedState : ICastlePlannerRuntimeState
        {
            // Window position remains independent from the selected settings preset.
            [SyncPerPlayer]
            public bool HasBlueprintHudPosition { get; set; }

            [SyncPerPlayer]
            public double BlueprintHudPositionX { get; set; }

            [SyncPerPlayer]
            public double BlueprintHudPositionY { get; set; }
        }
    }
}
