# Player file paths in the mod workspace

Scope includes shipped mods and linked runtime libraries. APIShared maintains its own implementation.
Build, release, upload and developer tools run in separate processes. Their executable manifests and
AppContext switches do not configure Unity Mono. No project, target, script or runtime caller
references Shared/Runtime/Workshop/WorkshopUploadStaging.cs. That upload helper is outside
the shipped runtime. WorkshopContentPaths is the linked reader.

## Paths using Unicode handles

- `Shared/Runtime/Persistence/PersonalDataFile.cs` uses `PersonalDataIO` for current and legacy data,
  migration receipts, invalid-data backups and temporary files. This covers BugfixesAndQoL's AIV/AIC
  presets, AI selection, lobby map and invite blacklist, plus CastlePlanner's runtime settings and calibration.
- `Pathfinding/src/Settings/LegacyBfqolSettings.cs` and `Spectator/src/LegacySpectatorSettings.cs`
  read old and new settings and publish migration journals under Documents/SHCDE.
  Missing files remain distinct from inaccessible ones. The migration read limit is 4 MiB.
- `Shared/Runtime/Diagnostics/DebugLogHelper.cs` and `Shared/Runtime/Native/NativeResolutionCache.cs`
  read and publish the hash and resolution caches under BepInEx's cache directory.
  A cache failure permits recomputation.
- `Directory.Build.targets` links the workspace implementation into consumers and source-linked tests.
  Direct compiler invocations need the same file. On Windows the implementation normalizes absolute
  paths and uses wide Win32 calls for drive and UNC paths. It passes open handles to FileStream.
  Temporary files have independent short names in the destination directory. This avoids appending
  a GUID and extension to an already long filename and preserves same-volume publication.

## Direct consumers

RuntimeFiles in the same source file routes long paths and relative Windows paths through
the Unicode implementation. File metadata uses GetFileAttributesExW. Directory searches use
FindFirstFileW, FindNextFileW and FindClose, including searches that start at a short root.
Results use ordinary drive or UNC paths for managed policy checks. Recursion skips directory
reparse points and deletion rejects them. RemoveDirectoryW only removes empty directories.
These kernel32 calls add no game hook, event, startup registration or host-wide path setting.

| Area | Entry points and data |
| --- | --- |
| Shared | DebugLogHelper hashes installed files. CrashBreadcrumbRecorder rotates diagnostic text files. SerpLocalization reads locale files and the Steam manifest. WorkshopContentPaths discovers installed directories. |
| SerpsModsHost | DuplicateInstallationDetector, PackFileIntegrity, SerpsModsHostBootstrap and SerpsModsHostPlugin scan installations, read manifests and verify pack files. |
| CastlePlanner | AivFileCatalog, AivCandidateFilePolicy, AivLordJsonResolver, BuiltInAivCorrectionBridge and settings UI read or cache AIV and lord files. Blueprint controllers, renderer and image library read JSON, PNG and manifests. LobbyRequestBuilder checks candidates. AsyncPlacementEvaluation also uses AivJsonFileLoader in Helpers/AIVParser/AIVParser.Core. MapFileReader in Helpers/MapParser/MapParser.Core reads map bytes. |
| BugfixesAndQoL | NativePlacement, NativeBindings and AbruptHostMigrationFix read binaries or file metadata. AreaDemolitionFeature passes a short-lived copy to the BepInEx legacy configuration reader for long paths. TrailMeshes uses AssetBundle.LoadFromMemory for a long shader path. CoopCustomLordSelectionFeature saves and restores the game file. |
| Saves and maps | LocalAutosaveRuntime stages a save in a separate subdirectory, hands its path to EngineInterface.SaveSaveGame and validates the result before replacement. ClassicMapSizeReader, VanillaMapEditorHook and deletion policies inspect files and directories. Reparse-point checks are mandatory before deletion. |
| Pathfinding | PathfindingPlugin.Migration and FormationFeature read or append configuration. AssassinNativeSearch and AnchorRouting load native libraries through Unicode LoadLibraryEx. SlotlessLadderSave compares normalized save paths. |
| ExtraFeatures, ExtremePowers, RandomEvents, Spectator | EnemyProximity reads legacy settings. NativeBuildGuard, RandomEventsDiagnostics and SpectatorRuntime.Native inspect binary contents, versions or hashes. |
| Other shipped mods | BuildingCosts, BuildingLimit, CheatMod, ImprovedHunters, StartConditions, UnitCosts and UnitLimit use linked helpers or framework storage. No independent direct file access identified in their runtime sources. |
| BugfixesAndQoL on main | DrawbridgeDestructionFix/NativeContract reads the installed native image. |
| VanillaQoL | Lobby map memory, invite blacklist and LordChoices use PersonalDataFile. LordProfiles checks the BFQoL preset file. Autosave, map reading and deletion mirror the save and map boundaries above. Blueprint and PlacementReader load AIVs. WorldView reads files directly. |

## External boundaries

Autosave keeps the visible filename and checks the game frame before publication. A unique staging
directory keeps the native argument below 248 UTF-16 code units. For a deep save directory, the
staging directory is under the user's temporary directory, local application data or profile.
The completed save is copied back to a unique sibling on the destination volume and flushed before
replacement. An unavailable short writable directory causes the operation to fail before the game
writer runs. A failed copy leaves the existing save intact.

The existing LongMapFileNames policy rejects paths beyond the game's 259-character limit and uses
the existing native filename alias contract where available. The map path originates in the game
or Workshop header. The policy does not create a directory, copy the file or extend that path.
MapRecordLoadCoordinator can substitute a native filename only. Replacing the complete path would
invalidate the file identity checked during admission. Loading a mod, opening the framework's
own config files (including Config.Reload), and reopening a published save in the game remain external.
File-version, assembly-name and legacy BepInEx config readers receive a short-lived local copy for
long paths. This copy is used solely for metadata or configuration reading. The native module
loaders receive the actual absolute Unicode installation path. TrappedUnitRescue passes open
streams to Mono.Cecil. No assembly is executed from a temporary metadata copy.

External loaders, Steam, BepInEx, Unity and the game's own save routines retain their own path limits.
A loader may fail before any mod code runs. NTFS component limits, OS path limits, permissions,
sharing violations and unmounted redirected folders still apply. Keep path validation and directory
containment checks in place when changing I/O. Never truncate a player-provided path.

## Regression checks

- Shared/Tests/Persistence.Tests exercises migration, publication, backup, metadata, enumeration, short staging and cleanup under a Unicode directory longer than 315 characters.
- Shared/Tests/Native.Tests/NativeResolutionTests checks cache persistence across restarts and version changes at over 300 characters.
- Shared/Tests/Diagnostics.Tests/FileHashCacheTests uses two records in a Unicode cache path over 300 characters.
- Pathfinding/tests/Movement.Tests/LegacySettingsMigrationTests exercises journal creation and restart
  with a Unicode Documents path over 300 characters and an explicitly saved false value.

These are isolated executable tests. They do not prove that external loaders or the game can open
the same path. Recheck new runtime files for File, Directory, FileInfo, DirectoryInfo, streams,
assembly or asset loading and native path arguments. Include temporary, backup and receipt names.
