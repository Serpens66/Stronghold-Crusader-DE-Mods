using APIShared.ModSettings;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using NoesisKey = Noesis.Key;
using NoesisKeyEventArgs = Noesis.KeyEventArgs;
using NoesisTextBox = Noesis.TextBox;
using SHCDESE.API;
using SHCDESE.API.Components.ModManager;
using SHCDESE.API.LowLevel;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;

namespace SerpsModsHost
{
    internal sealed class SerpsModsHostRuntime
    {
        private const string ScriptExtenderGuid = "000shcdese";
        private const string InfoFileName = "info.json";
        public const string PluginGuid = "SerpsMods_Serp";
        public const string PluginName = "Serps Mods";
        public const string PluginVersion = SerpsModsHostPlugin.PluginVersion;
        public const bool ExtendedDataModSettingsOptOut = true;
        private const string ManifestFileName = "serps-modpack.json";

        private static SerpsModsHostRuntime instance;
        private readonly SerpsModsHostPlugin owner;
        private ManualLogSource Logger => owner.HostLogger;
        private static IDisposable lobbyJoinSubscription;
        private static LobbyModHashWarning lobbyModHashWarning;
        private static int settingsSortQueued;
        private readonly List<PackModRecord> activeMods = new List<PackModRecord>();
        private readonly List<PackModRecord> pendingUpdates = new List<PackModRecord>();
        private readonly string apiVersion;
        private readonly HashSet<string> expectedLogSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private SerpsModsDiagnosticsViewModel diagnostics;
        private ModSettingsSearchViewModel modSettingsSearch;
        private PackManifest manifest;
        private string pluginsRoot;
        private int validatedCount;
        private int registeredCount;

        internal SerpsModsHostRuntime(SerpsModsHostPlugin owner)
        {
            APIShared.SavegameModSettings.ExcludePluginFromAutomaticSettings(owner.GetType());
            this.owner = owner;
            instance = this;
            apiVersion = Chainloader.PluginInfos.TryGetValue(PackPluginDiagnosticMessages.ApiSharedGuid, out PluginInfo api)
                ? api.Metadata.Version.ToString() : "missing";
            diagnostics = new SerpsModsDiagnosticsViewModel(expectedLogSources);
            diagnostics.SetRefreshAction(() => AuditLoadedPlugins(refresh: true));
            modSettingsSearch = new ModSettingsSearchViewModel(Logger);
            diagnostics.SetSearch(modSettingsSearch);

            try
            {
                LoadAndAuditPack();
            }
            catch (Exception ex)
            {
                ReportError("H000", $"Host initialization failed: {ex}");
            }

            BepInEx.Logging.Logger.Listeners.Add(diagnostics.ErrorLog);
            // LibraryLoaded can run inline before child plugins start. The next Unity
            // dispatch sees the completed chainloader even if settings registration fails.
            UnityMainThreadDispatcher.EnqueueStatic(() => AuditLoadedPlugins(refresh: false));

            try
            {
                lobbyModHashWarning = new LobbyModHashWarning(Logger);
                lobbyJoinSubscription = Shared.LobbyLifecycle.SubscribeJoined(
                    Logger,
                    lobbyModHashWarning.CheckAfterJoin);
            }
            catch (Exception ex)
            {
                ReportError("H007", $"Lobby mod-hash monitoring could not be installed: {ex}");
            }

            // CrusaderLibrary invokes late subscribers immediately, which makes this safe
            // even though the Script Extender itself loads before this host.
            CrusaderLibrary.Instance.LibraryLoaded += OnCrusaderLibraryLoaded;
        }

        private void LoadAndAuditPack()
        {
            string root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            pluginsRoot = Paths.PluginPath;
            string manifestPath = Path.Combine(root, ManifestFileName);
            if (!Shared.RuntimeFiles.Exists(manifestPath))
                throw new InvalidDataException($"H001: Missing pack manifest: {manifestPath}");

            manifest = PackManifestJson.Read(Shared.RuntimeFiles.ReadAllText(manifestPath));
            if (manifest == null || manifest.SchemaVersion != PackManifest.CurrentSchemaVersion)
                throw new InvalidDataException("H002: Unsupported or empty pack manifest.");
            if (!string.Equals(manifest.PackGuid, PluginGuid, StringComparison.Ordinal))
                throw new InvalidDataException($"H002: Pack GUID '{manifest.PackGuid}' does not match '{PluginGuid}'.");
            if (!string.Equals(manifest.HostVersion, PluginVersion, StringComparison.Ordinal))
                throw new InvalidDataException($"H002: Host version '{manifest.HostVersion}' does not match DLL version '{PluginVersion}'.");

            HashSet<string> guids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PackModRecord dependency in manifest.Infrastructure ?? new List<PackModRecord>())
            {
                ValidateRecord(dependency, guids, paths);
                if (!string.Equals(dependency.State, "Infrastructure", StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(dependency.State, "External", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"H002: Invalid infrastructure state for {dependency.Guid}: {dependency.State}");
                expectedLogSources.Add(dependency.Guid);
                expectedLogSources.Add(dependency.Name);
            }
            foreach (PackModRecord mod in manifest.Mods ?? new List<PackModRecord>())
            {
                ValidateRecord(mod, guids, paths);
                if (string.Equals(mod.State, "Active", StringComparison.OrdinalIgnoreCase))
                {
                    activeMods.Add(mod);
                    expectedLogSources.Add(mod.Guid);
                    expectedLogSources.Add(mod.Name);
                }
            }

            CheckScriptExtenderCompatibility(root, manifest);

            AuditDuplicateInstallations();
            List<PackModRecord> assetMods = ScriptExtenderCompatibility.SelectRuntimePackRecords(manifest);
            diagnostics.SetStatus(manifest.PackVersion, assetMods.Count, validatedCount, 0);
            foreach (PackModRecord mod in assetMods)
            {
                string directory = PackManifest.PluginDirectory(pluginsRoot, mod);
                try
                {
                    bool registered = GameAssetModManager.Instance.TryGetRegisteredDirectory(mod.Guid, out string registeredDirectory);
                    if (!RegisteredAssetDirectoryPolicy.TryValidate(directory, registered, registeredDirectory, out string failure))
                        throw new InvalidOperationException(failure);
                    registeredCount++;
                }
                catch (Exception ex)
                {
                    ReportError("H004", $"Script Extender asset registration could not be verified for {mod.Guid}: {ex.Message}");
                }
            }

            diagnostics.SetStatus(manifest.PackVersion, assetMods.Count, validatedCount, registeredCount);
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebug(
                    Logger,
                    $"[{PluginName}] pack={manifest.PackVersion}, expected={assetMods.Count}, validated={validatedCount}, registered={registeredCount}.");
        }

        private void CheckScriptExtenderCompatibility(string root, PackManifest packManifest)
        {
            try
            {
                string scriptExtenderAssemblyPath = ResolveScriptExtenderAssemblyPath();
                ScriptExtenderVersionResolution versionResolution = ResolveScriptExtenderVersion(
                    scriptExtenderAssemblyPath);
                if (!versionResolution.IsResolved)
                    throw new InvalidDataException(versionResolution.Diagnostic);

                string installedVersion = versionResolution.Version;
                var requirements = new List<ScriptExtenderCompatibilityRequirement>();
                var issueLines = new List<string>();
                AddScriptExtenderRequirement(
                    requirements,
                    issueLines,
                    PluginName,
                    Path.Combine(root, InfoFileName));
                foreach (PackModRecord record in ScriptExtenderCompatibility.SelectRuntimePackRecords(packManifest))
                {
                    string name = string.IsNullOrWhiteSpace(record.Name) ? record.Guid : record.Name;
                    AddScriptExtenderRequirement(
                        requirements,
                        issueLines,
                        name,
                        Path.Combine(PackManifest.PluginDirectory(pluginsRoot, record), InfoFileName));
                }

                foreach (ScriptExtenderCompatibilityIssue issue in
                    ScriptExtenderCompatibility.EvaluateAll(installedVersion, requirements))
                {
                    issueLines.Add(FormatScriptExtenderCompatibilityIssue(issue));
                }

                if (issueLines.Count == 0)
                {
                    diagnostics.SetScriptExtenderCompatibilityWarning(string.Empty);
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        Shared.DebugLogHelper.LogDebug(
                            Logger,
                            $"[{PluginName}] Script Extender {installedVersion} satisfies all {requirements.Count} " +
                            $"runtime component requirements; {versionResolution.Diagnostic}.");
                    return;
                }

                string warning = SerpLocalization.Get(
                    SerpLocalization.SerpsModsScriptExtenderIssuesHeader,
                    "Installed", installedVersion) +
                    Environment.NewLine + SerpLocalization.Get(
                        SerpLocalization.SerpsModsScriptExtenderRequiredAction) +
                    Environment.NewLine + string.Join(Environment.NewLine, issueLines.ToArray());
                diagnostics.SetScriptExtenderCompatibilityWarning(warning);
                ReportError("H008", warning);
            }
            catch (Exception ex)
            {
                string warning = SerpLocalization.Get(
                    SerpLocalization.SerpsModsScriptExtenderCheckFailed,
                    "Reason", ex.Message);
                diagnostics.SetScriptExtenderCompatibilityWarning(warning);
                ReportError("H008", warning);
            }
        }

        private static void AddScriptExtenderRequirement(
            List<ScriptExtenderCompatibilityRequirement> requirements,
            List<string> issueLines,
            string name,
            string infoPath)
        {
            try
            {
                if (!Shared.RuntimeFiles.Exists(infoPath))
                    throw new FileNotFoundException("info.json is missing.", infoPath);

                PackManifestJson.ReadStringProperties(
                    Shared.RuntimeFiles.ReadAllText(infoPath),
                    "MinimumScriptExtenderVersion",
                    "MaximumScriptExtenderVersion",
                    out string minimumVersion,
                    out string maximumVersion);
                requirements.Add(new ScriptExtenderCompatibilityRequirement
                {
                    Name = name,
                    MinimumVersion = minimumVersion,
                    MaximumVersion = maximumVersion
                });
            }
            catch (Exception ex)
            {
                issueLines.Add(SerpLocalization.Get(
                    SerpLocalization.SerpsModsScriptExtenderComponentCheckFailed,
                    "Name", name,
                    "Reason", ex.Message));
            }
        }

        private static string FormatScriptExtenderCompatibilityIssue(
            ScriptExtenderCompatibilityIssue issue)
        {
            ScriptExtenderCompatibilityResult result = issue.Result;
            string name = issue.Requirement.Name;
            switch (result.Status)
            {
                case ScriptExtenderCompatibilityStatus.BelowMinimum:
                case ScriptExtenderCompatibilityStatus.AboveMaximum:
                    if (!string.IsNullOrWhiteSpace(result.MinimumVersion) && result.HasMaximum)
                    {
                        return SerpLocalization.Get(
                            SerpLocalization.SerpsModsScriptExtenderComponentRange,
                            "Name", name,
                            "Minimum", result.MinimumVersion,
                            "Maximum", result.MaximumVersion);
                    }
                    if (result.Status == ScriptExtenderCompatibilityStatus.AboveMaximum)
                    {
                        return SerpLocalization.Get(
                            SerpLocalization.SerpsModsScriptExtenderComponentMaximum,
                            "Name", name,
                            "Maximum", result.MaximumVersion);
                    }
                    return SerpLocalization.Get(
                        SerpLocalization.SerpsModsScriptExtenderComponentMinimum,
                        "Name", name,
                        "Minimum", result.MinimumVersion);

                case ScriptExtenderCompatibilityStatus.InvalidMinimumVersion:
                    return SerpLocalization.Get(
                        SerpLocalization.SerpsModsScriptExtenderInvalidMinimum,
                        "Name", name,
                        "Minimum", result.MinimumVersion);

                case ScriptExtenderCompatibilityStatus.InvalidMaximumVersion:
                    return SerpLocalization.Get(
                        SerpLocalization.SerpsModsScriptExtenderInvalidMaximum,
                        "Name", name,
                        "Maximum", result.MaximumVersion);

                case ScriptExtenderCompatibilityStatus.InvalidRange:
                    return SerpLocalization.Get(
                        SerpLocalization.SerpsModsScriptExtenderInvalidRange,
                        "Name", name,
                        "Minimum", result.MinimumVersion,
                        "Maximum", result.MaximumVersion);

                default:
                    return SerpLocalization.Get(
                        SerpLocalization.SerpsModsScriptExtenderComponentCheckFailed,
                        "Name", name,
                        "Reason", result.Status.ToString());
            }
        }

        private static ScriptExtenderVersionResolution ResolveScriptExtenderVersion(string assemblyPath)
        {
            var evidence = new List<ScriptExtenderVersionEvidence>();
            string directory = Path.GetDirectoryName(assemblyPath);
            string infoPath = Path.Combine(directory, InfoFileName);
            try
            {
                evidence.Add(new ScriptExtenderVersionEvidence(
                    "info.json",
                    Shared.RuntimeFiles.Exists(infoPath)
                        ? PackManifestJson.ReadStringProperty(Shared.RuntimeFiles.ReadAllText(infoPath), "Version")
                        : string.Empty));
            }
            catch (Exception ex)
            {
                evidence.Add(new ScriptExtenderVersionEvidence("info.json", "invalid: " + ex.Message));
            }

            if (Chainloader.PluginInfos.TryGetValue(ScriptExtenderGuid, out PluginInfo pluginInfo))
            {
                evidence.Add(new ScriptExtenderVersionEvidence(
                    "BepInEx metadata",
                    pluginInfo.Metadata.Version?.ToString()));
            }

            try
            {
                evidence.Add(new ScriptExtenderVersionEvidence(
                    "assembly version",
                    Shared.RuntimeFiles.ReadViaShortPath(assemblyPath, p => AssemblyName.GetAssemblyName(p).Version?.ToString())));
            }
            catch (Exception ex)
            {
                evidence.Add(new ScriptExtenderVersionEvidence("assembly version", "invalid: " + ex.Message));
            }

            try
            {
                FileVersionInfo fileVersion = Shared.RuntimeFiles.ReadViaShortPath(assemblyPath, FileVersionInfo.GetVersionInfo);
                evidence.Add(new ScriptExtenderVersionEvidence("file version", fileVersion.FileVersion));
                evidence.Add(new ScriptExtenderVersionEvidence("product version", fileVersion.ProductVersion));
            }
            catch (Exception ex)
            {
                evidence.Add(new ScriptExtenderVersionEvidence("file/product version", "invalid: " + ex.Message));
            }

            return ScriptExtenderVersionResolver.Resolve(evidence);
        }

        private static string ResolveScriptExtenderAssemblyPath()
        {
            if (Chainloader.PluginInfos.TryGetValue(ScriptExtenderGuid, out PluginInfo pluginInfo) &&
                !string.IsNullOrWhiteSpace(pluginInfo.Location) &&
                Shared.RuntimeFiles.Exists(pluginInfo.Location))
                return pluginInfo.Location;

            string conventionalPath = Path.Combine(Paths.PluginPath, ScriptExtenderGuid, "SHCDESE.dll");
            if (Shared.RuntimeFiles.Exists(conventionalPath))
                return conventionalPath;

            throw new FileNotFoundException("The installed Script Extender assembly could not be found.", conventionalPath);
        }

        private void ValidateRecord(
            PackModRecord mod,
            HashSet<string> guids,
            HashSet<string> paths)
        {
            if (mod != null && string.Equals(mod.State, "External", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(mod.Guid) || !Version.TryParse(mod.Version, out _) ||
                    !guids.Add(mod.Guid) || !string.IsNullOrEmpty(mod.RelativePath) || (mod.Files?.Count ?? 0) != 0)
                    throw new InvalidDataException("H002: Invalid external dependency record.");
                validatedCount++;
                return;
            }
            if (mod == null || string.IsNullOrWhiteSpace(mod.Guid) || string.IsNullOrWhiteSpace(mod.RelativePath))
                throw new InvalidDataException("H002: A mod record is missing GUID or RelativePath.");
            if (!string.Equals(mod.State, "Active", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(mod.State, "Retired", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(mod.State, "Infrastructure", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"H002: Invalid state for {mod.Guid}: {mod.State}");
            if (!guids.Add(mod.Guid))
                throw new InvalidDataException($"H002: Duplicate mod GUID: {mod.Guid}");
            if (!paths.Add(mod.RelativePath))
                throw new InvalidDataException($"H002: Duplicate mod path: {mod.RelativePath}");

            ValidateFiles(mod, PackManifest.PluginDirectory(pluginsRoot, mod));
        }

        private void ValidateFiles(PackModRecord mod, string directory, Func<Version> lookupVersion = null)
        {
            switch (PackFileIntegrity.Check(directory, mod, out string detail, lookupVersion))
            {
                case PackFileState.AwaitingPlugin:
                    pendingUpdates.Add(mod);
                    return;
                case PackFileState.Damaged:
                    ReportError("H003", PackPluginDiagnosticMessages.DamagedFiles(detail));
                    return;
                case PackFileState.NewerVersion:
                    Shared.DebugLogHelper.LogInfo(
                        Logger,
                        $"[{PluginName}] {mod.Guid} {detail} is newer than the packed version {mod.Version}; its files are not compared with the pack.");
                    break;
            }
            validatedCount++;
        }

        private static Version LoadedVersionInDirectory(string guid, string directory)
        {
            if (!Chainloader.PluginInfos.TryGetValue(guid, out PluginInfo plugin) ||
                string.IsNullOrEmpty(plugin.Location) ||
                !DuplicateInstallationDetector.PathsEqual(Path.GetDirectoryName(plugin.Location), directory))
                return null;
            return plugin.Metadata.Version;
        }

        private void OnCrusaderLibraryLoaded(CrusaderLibraryLoadContext context)
        {
            try
            {
                APIShared.ModSettings.LobbyModSettingsPresetRegistration.Register(
                    owner,
                    Shared.DebugLogHelper.ForExternalCode(Logger),
                    PluginGuid,
                    diagnostics,
                    "ScriptExtenderUI/SerpsModsStatus.xaml",
                    logRoutineActivity: Shared.DebugLogHelper.DiagnosticsEnabled);
                var registrations = GameXAMLManagerAPI.Instance.RegisteredModSettings;
                LobbyModSettingsEntry registration = registrations
                    .FirstOrDefault(entry => ReferenceEquals(entry.ViewModel, diagnostics));
                if (registration != null)
                {
                    ModSettingsRegistrationOrder.PromoteToFront(registrations, registration);
                    SHCDESE.BepInEx.Bootstrap.Plugin.ModSettingsHubViewModel.SelectedTab = registration;
                }
                // Registration order follows BepInEx dependencies, so sort after each batch of additions.
                // Deferring avoids mutating ObservableCollection inside its CollectionChanged callback.
                registrations.CollectionChanged += OnModSettingsRegistered;
                QueueModSettingsSort();
                NoesisTextBox searchTextBox = registration?.View?.FindName("SerpsModSettingsSearchTextBox") as NoesisTextBox;
                if (searchTextBox != null)
                    searchTextBox.PreviewKeyDown += OnSearchTextBoxPreviewKeyDown;
            }
            catch (Exception ex)
            {
                ReportError("H005", $"Diagnostics UI registration failed: {ex}");
            }
        }

        private static void OnModSettingsRegistered(object sender, NotifyCollectionChangedEventArgs args)
        {
            if (args.Action == NotifyCollectionChangedAction.Add)
                QueueModSettingsSort();
        }

        internal static void QueueModSettingsSort()
        {
            if (Interlocked.Exchange(ref settingsSortQueued, 1) != 0)
                return;

            UnityMainThreadDispatcher.EnqueueStatic(() =>
            {
                Interlocked.Exchange(ref settingsSortQueued, 0);
                try
                {
                    var registrations = GameXAMLManagerAPI.Instance.RegisteredModSettings;
                    LobbyModSettingsEntry host = registrations.FirstOrDefault(entry =>
                        string.Equals(entry.Name, PluginGuid, StringComparison.Ordinal));
                    ModSettingsRegistrationOrder.SortAlphabetically(registrations, host, entry => entry.Name);
                }
                catch (Exception ex)
                {
                    Shared.DebugLogHelper.LogErrorLimited(instance.Logger, "SerpsModsHost/SerpsModsHostPlugin/SerpsModsHostRuntime.QueueModSettingsSort", $"Modsettings ordering failed: {ex}");
                }
            });
        }

        private static void OnSearchTextBoxPreviewKeyDown(object sender, NoesisKeyEventArgs args)
        {
            if (args.Key == NoesisKey.Return)
                args.Handled = true;
        }

        private void AuditLoadedPlugins(bool refresh)
        {
            try
            {
                if (refresh) AuditDuplicateInstallations();
                CheckLoadedPlugins();
            }
            catch (Exception ex)
            {
                ReportError("H005", $"Could not finish checking loaded plugins. Check BepInEx/LogOutput.log. {ex}");
            }
        }

        private void CheckLoadedPlugins()
        {
            if (pendingUpdates.Count != 0)
            {
                foreach (PackModRecord mod in pendingUpdates)
                {
                    string directory = PackManifest.PluginDirectory(pluginsRoot, mod);
                    ValidateFiles(mod, directory, () => LoadedVersionInDirectory(mod.Guid, directory));
                }
                pendingUpdates.Clear();
                diagnostics.SetStatus(manifest.PackVersion,
                    ScriptExtenderCompatibility.SelectRuntimePackRecords(manifest).Count, validatedCount, registeredCount);
            }

            bool apiSharedAvailable = AuditInfrastructurePlugins();
            foreach (PackModRecord mod in activeMods)
            {
                if (!Chainloader.PluginInfos.TryGetValue(mod.Guid, out PluginInfo pluginInfo))
                {
                    string message = TryGetScriptExtenderMismatchMessage(mod, out string mismatchMessage)
                        ? mismatchMessage
                        : PackPluginDiagnosticMessages.MissingChild(mod, apiSharedAvailable);
                    ReportError("H005", message);
                    continue;
                }

                string actualVersion = pluginInfo.Metadata.Version?.ToString() ?? string.Empty;
                if (!string.Equals(actualVersion, mod.Version, StringComparison.Ordinal) &&
                    !PackFileIntegrity.IsNewerVersion(actualVersion, mod.Version))
                    ReportError("H005", $"Loaded child version mismatch: {mod.Guid}, expected {mod.Version}, actual {actualVersion}. " +
                        "Update the mod and its files together, then restart the game.");

                string expectedDirectory = PackManifest.PluginDirectory(pluginsRoot, mod);
                string loadedDirectory = Path.GetDirectoryName(pluginInfo.Location);
                if (!DuplicateInstallationDetector.PathsEqual(loadedDirectory, expectedDirectory))
                {
                    ReportError(
                        "H006",
                        $"Child plugin {mod.Guid} was loaded from a separate installation at '{loadedDirectory}' instead of the pack path '{expectedDirectory}'. Remove the separate Workshop/local installation.");
                }
            }
        }

        private bool AuditInfrastructurePlugins()
        {
            bool apiSharedAvailable = true;
            foreach (PackModRecord dependency in manifest?.Infrastructure ?? new List<PackModRecord>())
            {
                bool isApiShared = PackPluginDiagnosticMessages.IsApiShared(dependency);
                if (!Chainloader.PluginInfos.TryGetValue(dependency.Guid, out PluginInfo pluginInfo))
                {
                    if (isApiShared)
                        apiSharedAvailable = false;
                    ReportError("H009", PackPluginDiagnosticMessages.MissingInfrastructure(dependency));
                    continue;
                }

                string actualVersion = pluginInfo.Metadata.Version?.ToString() ?? string.Empty;
                bool external = string.Equals(dependency.State, "External", StringComparison.OrdinalIgnoreCase);
                if (external ? (!Version.TryParse(actualVersion, out Version loadedVersion) ||
                    !Version.TryParse(dependency.Version, out Version minimumVersion) || loadedVersion < minimumVersion) : actualVersion != dependency.Version)
                {
                    if (isApiShared)
                        apiSharedAvailable = false;
                    ReportError(
                        "H009",
                        PackPluginDiagnosticMessages.InfrastructureVersionMismatch(dependency, actualVersion));
                }

                if (string.Equals(dependency.State, "External", StringComparison.OrdinalIgnoreCase)) continue;
                string expectedDirectory = PackManifest.PluginDirectory(pluginsRoot, dependency);
                string loadedDirectory = Path.GetDirectoryName(pluginInfo.Location);
                if (!DuplicateInstallationDetector.PathsEqual(loadedDirectory, expectedDirectory))
                {
                    ReportError(
                        "H006",
                        $"Infrastructure plugin {dependency.Guid} was loaded from a separate installation at " +
                        $"'{loadedDirectory}' instead of the pack path '{expectedDirectory}'. Remove the separate " +
                        "Workshop/local installation.");
                }
            }

            return apiSharedAvailable;
        }

        private bool TryGetScriptExtenderMismatchMessage(PackModRecord mod, out string message)
        {
            message = string.Empty;
            try
            {
                string modDirectory = PackManifest.PluginDirectory(pluginsRoot, mod);
                string infoPath = Path.Combine(modDirectory, InfoFileName);
                PackManifestJson.ReadStringProperties(
                    Shared.RuntimeFiles.ReadAllText(infoPath),
                    "MinimumScriptExtenderVersion",
                    "MaximumScriptExtenderVersion",
                    out string minimumVersion,
                    out string maximumVersion);

                ScriptExtenderVersionResolution resolution = ResolveScriptExtenderVersion(
                    ResolveScriptExtenderAssemblyPath());
                if (!resolution.IsResolved)
                    return false;

                ScriptExtenderCompatibilityResult compatibility = ScriptExtenderCompatibility.Evaluate(
                    resolution.Version,
                    minimumVersion,
                    maximumVersion);
                if (compatibility.Status != ScriptExtenderCompatibilityStatus.BelowMinimum &&
                    compatibility.Status != ScriptExtenderCompatibilityStatus.AboveMaximum)
                {
                    return false;
                }

                message = PackPluginDiagnosticMessages.MissingChildForScriptExtender(
                    mod,
                    compatibility.InstalledVersion,
                    compatibility.MinimumVersion,
                    compatibility.HasMaximum ? compatibility.MaximumVersion : string.Empty);
                return true;
            }
            catch (Exception ex)
            {
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(Logger, "SerpsModsHost/SerpsModsHostPlugin/SerpsModsHostRuntime.TryGetScriptExtenderMismatchMessage", $"[{PluginName}] Could not refine the load diagnostic for {mod.Guid}: {ex.Message}");
                return false;
            }
        }

        private void AuditDuplicateInstallations()
        {
            if (string.IsNullOrWhiteSpace(pluginsRoot))
                return;

            var duplicates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (PackModRecord mod in activeMods)
            {
                string expectedDirectory = PackManifest.PluginDirectory(pluginsRoot, mod);
                try
                {
                    foreach (string duplicateDirectory in DuplicateInstallationDetector.FindSeparateManifestDirectories(
                        Paths.PluginPath,
                        expectedDirectory,
                        mod.Guid))
                    {
                        duplicates.Add(mod.Guid);
                        ReportError(
                            "H006",
                            $"Duplicate installation detected for {mod.Guid}: expected pack path '{expectedDirectory}', additional manifest in '{duplicateDirectory}'. Back up settings, remove old copies and reinstall cleanly from one source.");
                    }
                }
                catch (Exception ex)
                {
                    ReportError("H006", $"Duplicate-installation scan failed for {mod.Guid}: {ex.Message}");
                }
            }
            diagnostics.SetDuplicates(duplicates.Count);
            if (duplicates.Count != 0)
                Shared.DebugLogHelper.LogWarning(Logger, $"H006: {duplicates.Count} duplicated mods. Back up settings, close the game and remove old mod copies before reinstalling from one source per mod. If Workshop updates are blocked, repair Script Extender deployment and reinstall the full mod set cleanly.");
        }

        private void ReportError(string code, string message)
        {
            string full = $"[{PluginName}] ERROR {code}: {message} (Serps Mods {PluginVersion}, APIShared {apiVersion})";
            diagnostics?.RecordError(full);
            Shared.DebugLogHelper.LogErrorLimited(Logger, "SerpsModsHost/SerpsModsHostPlugin/SerpsModsHostRuntime.ReportError", full);
        }
    }
}
