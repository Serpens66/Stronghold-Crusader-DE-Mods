using APIShared.GameModes;
using APIShared;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using HarmonyLib;
using Iced.Intel;
using Noesis;
using R3;
using RedBird.Abstractions.Hooks;
using RedBird.Backends.NativeX64;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.Detours;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Buildings;
using SHCDESE.EventAPI.Player;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.IO;
using Path = System.IO.Path;
using System.Reflection;
using System.Runtime.InteropServices;
using Marshal = System.Runtime.InteropServices.Marshal;
using System.Security.Cryptography;
using System.Threading;

namespace Spectator
{
    internal static partial class SpectatorRuntime
    {
        public const string Guid = "Spectator_Serp";
        public const string Name = "Spectator";
        public const string Version = SpectatorPlugin.PluginVersion;

        // The plugin component is destroyed during startup. Hooks, callbacks, and the logger
        // therefore remain rooted in static fields for the entire process lifetime.
        private static SpectatorViewModel settings;
        private static Harmony harmony;
        private static bool initialized;
        private static TimestampLog log;
        private static HUD_Main activeHud;
        private static int lastOwner = int.MinValue;
        private static int lastScreen = int.MinValue;
        private static int hudLayoutDiagnostics;
        private static HUD_Main initialLayoutLoggedHud;
        private static FieldInfo buildIconListsField;
        private static FieldInfo buildButtonsField;
        private static bool runtimeConfirmed;
        private static readonly HashSet<string> loggedFailures = new HashSet<string>();
        [ThreadStatic] private static int lastEditorMouseState;
        [ThreadStatic] private static bool rawMouseReleasePending;
        [ThreadStatic] private static BuildingRequest buildingClickScope;
        [ThreadStatic] private static PitchRequest pitchClickScope;
        [ThreadStatic] private static WallBuildScope buildingWall;
        private static volatile BuildingRequest pendingBuilding;
        private static volatile WallRequest activeWall;
        private static volatile WallRequest pendingWall;
        private static IDisposable buildStructureSubscription;
        private static IDisposable wallBuildSubscription;
        private static IDisposable subtractResourceSubscription;
        private static IDisposable pitchBuildSubscription;
        private static NativeDetour<BuildAvailabilityDelegate> availabilityDetour;
        private static NativeDetour<VisualMapDelegate> visualMapDetour;
        private static APIShared.Presentation.VisibleMapRenderRegistration visualFrameRegistration;
        private static NativeDetour<VisualResourceDelegate> visualResourceDetour;
        private static int revealHiddenActive;
        private static int visualMapLogged, visualResourceLogged;
        private static ulong nativeImageBase;
        // Caps the tracked moat tiles per session; each probe can refresh the tile visuals.
        private static int moatInputDiagnostics;
        private static volatile SpecialDragRequest activeSpecial;
        private static readonly List<MoatProbe> pendingMoat = new List<MoatProbe>();
        private static readonly object moatLock = new object();
        private static readonly List<PitchRequest> pendingPitch = new List<PitchRequest>();
        private static readonly object pitchLock = new object();
        // Throttles real build-path warnings and errors.
        private static int buildingDiagnostics;
        private static IMissionLifecycleCapability missionLifecycle;
        private static long activeSessionId;
        private static bool humanPlacementMode;
        private static int humanSelectedOwner;
        private static int humanSavedScreen = 1;
        private static int humanSavedSubMode;
        private static bool?[] humanSavedTabs;
        private static IngameUIScreens humanScreen;
        private static HUD_Main humanBoundHud;
        private static Canvas humanCanvas;
        private static Border humanPanel;
        private static Border humanDragHandle;
        private static Button humanToggle;
        private static TextBlock humanToggleText;
        private static readonly Button[] humanOwnerButtons = new Button[9];
        private static readonly TextBlock[] humanOwnerNumbers = new TextBlock[9];
        private static readonly RoutedEventHandler[] humanOwnerHandlers = new RoutedEventHandler[9];
        private static readonly MouseButtonEventHandler[] humanJumpHandlers = new MouseButtonEventHandler[9];
        private static readonly int[] humanDisplayedColours = new int[9];
        private static bool humanDragging;
        private static bool humanCameraFailureLogged;
        private static readonly SolidColorBrush ownerNormalBrush =
            new SolidColorBrush(Noesis.Color.FromArgb(48, 111, 68, 35));
        private static readonly SolidColorBrush ownerSelectedBrush =
            new SolidColorBrush(Noesis.Color.FromArgb(112, 173, 117, 64));

        private const string NativeSha256 = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2";
        private const int AvailabilityRva = 0xCC420;
        private const int SpectatorFlagRva = 0x3666080;
        private const int VisualMapRva = 0x65830;
        private const int VisualResourceRva = 0x6E620;
        private static readonly byte[] VisualMapEntry = {
            0x4C, 0x8B, 0xDC, 0x53, 0x55, 0x48, 0x81, 0xEC, 0x88, 0x00, 0x00, 0x00
        };
        private static readonly byte[] VisualResourceEntry = {
            0x48, 0x89, 0x5C, 0x24, 0x18, 0x55
        };
        private static readonly byte[] AvailabilityEntry = {
            0x48, 0x89, 0x5C, 0x24, 0x20, 0x44, 0x89, 0x44, 0x24, 0x18
        };
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int BuildAvailabilityDelegate(IntPtr manager, int mapper, int owner, int showMessage);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void VisualMapDelegate(IntPtr tileManager);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate byte VisualResourceDelegate(IntPtr tileManager, int buildingId);

        private sealed partial class BuildingRequest
        {
            internal int Owner, X, Y, Scale;
            internal eMappers Mapper;
            internal long SessionId;
            internal volatile bool ClickAccepted, BuildStarted;
            internal DateTime ExpiresAtUtc;
        }

        private sealed class WallRequest
        {
            internal int Owner, StartX, StartY, EndX, EndY;
            internal eMappers Mapper;
            internal long SessionId;
            internal DateTime ExpiresAtUtc;
        }

        private sealed class SpecialDragRequest
        {
            internal int Owner;
            internal eMappers Mapper;
            internal long SessionId;
        }

        private sealed class MoatProbe
        {
            internal int Owner, X, Y, BeforeIndex;
            internal uint BeforeFlags;
            internal long SessionId;
            internal DateTime ExpiresAtUtc;
            internal int Samples;
        }

        private sealed class PitchRequest
        {
            internal int Owner, X, Y;
            internal long SessionId;
            internal DateTime ExpiresAtUtc;
            internal bool Built;
        }

        private sealed class WallStoneScope
        {
            internal int Owner;
            internal uint OriginalStone;
        }

        private sealed class WallBuildScope
        {
            internal WallRequest Request;
            internal uint OriginalStone, OriginalCost;
            internal int NativeOwner;
            internal uint NativeOwnerStone, NativeOwnerCost;
            internal bool HasNativeOwnerResources;
            internal int Subtractions;
        }


        // The plugin logger for APIShared helpers that report through a ManualLogSource.
        internal static ManualLogSource RawLog { get; private set; }

        internal static void Initialize(ManualLogSource logger, SpectatorViewModel currentSettings)
        {
            if (harmony != null) return;
            log = new TimestampLog(logger, RequestRender);
            RawLog = logger;
            settings = currentSettings;
            Shared.DevDiag.Attach(logger);
            var candidate = new Harmony(Guid);
            harmony = candidate; // Root every published patch, including partial initialization.
            IDisposable candidateBuildStructure = null;
            IDisposable candidateWallBuild = null;
            IDisposable candidateSubtractResource = null;
            IDisposable candidatePitchBuild = null;
            try
            {
                ValidateHudFields();
                InitializeObserverBuildHud();
                Patch(candidate, typeof(HUD_Main), nameof(HUD_Main.SetupModeDependantUI),
                    nameof(AfterSetupModeDependantUI), postfix: true);
                Patch(candidate, typeof(HUD_Main), nameof(HUD_Main.SetupNewBuildScreen),
                    nameof(AfterSetupNewBuildScreen), postfix: true, typeof(int));
                Patch(candidate, typeof(HUD_Main), nameof(HUD_Main.NewBuildScreenBlank),
                    nameof(BeforeNewBuildScreenBlank), postfix: false);
                Patch(candidate, typeof(MainViewModel), nameof(MainViewModel.buildControlsFreeze),
                    nameof(BeforeBuildControlsFreeze), postfix: false, typeof(bool));
                Patch(candidate, typeof(MainViewModel), nameof(MainViewModel.CanPlaceMapper),
                    nameof(AfterCanPlaceMapper), postfix: true, typeof(object));
                Patch(candidate, typeof(MainViewModel), "ButtonBuild",
                    nameof(BeforeObserverButtonBuild), postfix: false, typeof(object));
                RegisterSharedHooks();
                Patch(candidate, typeof(GameData), nameof(GameData.setGameState), nameof(AfterToolsPlayState), true, typeof(EngineInterface.PlayState));
                Patch(candidate, typeof(MainViewModel), nameof(MainViewModel.TroopsSelectedGameAction), nameof(BeforeVanillaTroopTransition), false, typeof(bool));
                Patch(candidate, typeof(MainViewModel), nameof(MainViewModel.DefaultGameUIGameAction), nameof(BeforeVanillaHudTransition), false, typeof(bool));
                Patch(candidate, typeof(MainViewModel), nameof(MainViewModel.DefaultMapEditorUIGameAction), nameof(BeforeVanillaHudTransition), false);
                Patch(candidate, typeof(MainViewModel), "ButtonGateControls", nameof(BeforeTestGateCommand), false, typeof(object));
                Patch(candidate, typeof(MainViewModel), "ButtonDrawbridgeControls", nameof(BeforeTestBridgeCommand), false, typeof(object));
                Patch(candidate, typeof(EditorDirector), nameof(EditorDirector.reportSubModeTabChange),
                    nameof(BeforeReportSubModeTabChange), postfix: false, typeof(int));
                Patch(candidate, typeof(EditorDirector), "getMouseStateForEngine",
                    nameof(AfterGetMouseStateForEngine), postfix: true,
                    typeof(bool).MakeByRefType(), typeof(bool).MakeByRefType());
                Patch(candidate, typeof(EditorDirector), nameof(EditorDirector.clearMouseStateForEngine),
                    nameof(BeforeClearMouseStateForEngine), postfix: false);
                Patch(candidate, typeof(EngineInterface), nameof(EngineInterface.DeleteBuilding),
                    nameof(BeforeDeleteBuilding), postfix: false,
                    typeof(int), typeof(int), typeof(int), typeof(bool), typeof(int));
                MethodInfo buildWall = AccessTools.Method(typeof(BulkBuildingDetours),
                    nameof(BulkBuildingDetours.c_game_build_wall_hook_impl));
                if (buildWall == null) throw new MissingMethodException(
                    typeof(BulkBuildingDetours).FullName, "c_game_build_wall_hook_impl");
                candidate.Patch(buildWall, finalizer: new HarmonyMethod(AccessTools.Method(
                    typeof(SpectatorRuntime), nameof(FinalizeBuildWall))));
                candidateBuildStructure = BuildingR3EventHooks.OnBuildStructure.Observable
                    .Subscribe(OnBuildStructure);
                candidateWallBuild = BuildingR3EventHooks.OnBuildWall.Observable.Subscribe(OnBuildWall);
                candidateSubtractResource = PlayerR3EventHooks.OnPlayerSubtractResource.Observable
                    .Where(args => args.Phase == EventHookPhase.Pre).Subscribe(OnSubtractResource);
                candidatePitchBuild = BuildingR3EventHooks.OnBuildPitchDitch.Observable
                    .Subscribe(OnBuildPitchDitch);
                buildStructureSubscription = candidateBuildStructure;
                wallBuildSubscription = candidateWallBuild;
                subtractResourceSubscription = candidateSubtractResource;
                pitchBuildSubscription = candidatePitchBuild;
                DiagSubscribe();
                GameTimeManagerAPI.Instance.OnTick += OnSimulationTick;
                EnableRender();
                CrusaderLibrary.Instance.LibraryLoaded += OnNativeLibraryLoaded;
                if (!ApiShared.Current.TryGetMissionLifecycle(Guid,
                    out IMissionLifecycleCapability lifecycle, out NativeCapabilityDiagnostic diagnostic))
                    throw new InvalidOperationException("Mission lifecycle unavailable: " + diagnostic?.Reason);
                if (!lifecycle.TryRegisterObserver("Spectator.Session",
                    OnMissionStart, OnMissionEnd, null, out diagnostic))
                    throw new InvalidOperationException("Mission lifecycle registration failed: " + diagnostic?.Reason);
                missionLifecycle = lifecycle;
                harmony = candidate;
                RegisterTestActions();
                RegisterMapperSelectionCamera();
                RegisterPowerInput();
                RegisterPerspectiveSelection();
                initialized = true;
                log.LogInfo("SPECTATOR_EDITOR_HOOKS_INSTALLED");
            }
            catch (Exception error)
            {
                // Published hooks remain installed. Session guards keep a partial runtime inert.
                initialized = false;
                log.LogError("SPECTATOR_EDITOR_INIT_FAILED: " + error);
            }
        }

        private static void RegisterSharedHooks()
        {
            APIShared.Events.GameHooks.RegisterMapperStart(Guid, "observer", (next, item) =>
            {
                int result = 0;
                return BeforeObserverStartMapper(item, ref result) ? next(item) : result;
            });
            APIShared.Events.GameHooks.RegisterEditorPlayer(Guid, "observer", (next, editor, player) =>
            {
                next(editor, player);
                AfterEditorPlacementOwnerChanged();
            });
            APIShared.Events.GameHooks.RegisterBuildingHud(Guid, "observer", (next, view) =>
            {
                BeforeVanillaHudTransition();
                next(view);
            });
            APIShared.Events.GameHooks.RegisterBuildingPanel(Guid, "observer", (next, view, panel, type) =>
            {
                BeforeGatePanel(ref panel, ref type);
                next(view, panel, type);
            }, -100);
            APIShared.Events.GameHooks.RegisterPrimaryInput(Guid, "observer", (next, editor, state) =>
            {
                BeforeUpdateLeftMouseStateForEngine(state);
                next(editor, state);
            }, -100);
            APIShared.Patching.GameEdits.AfterMapper(Guid, "observer", AfterPreDLLCallActions);
            APIShared.Events.GameHooks.RegisterPlacement(Guid, "observer", PlaceAsObserver, -100);
        }

        // Owner substitution encloses preview policy, limits and variant tracking. Cleanup
        // also runs when a downstream policy declines or the original throws.
        private static void PlaceAsObserver(APIShared.Events.GameHooks.Placement next,
            int item, int x, int y, int size, int player, bool game, bool preview, int mouse)
        {
            MapperPlacementScope scope = null;
            Exception failure = null;
            try
            {
                if (BeforePlaceMapperItem(item, x, y, size, ref player, ref game, preview, mouse, out scope))
                    next(item, x, y, size, player, game, preview, mouse);
                AfterPlaceMapperItem(scope);
            }
            catch (Exception error) { failure = error; throw; }
            finally { FinalizePlaceMapperItem(failure, scope); }
        }

        private static void Patch(Harmony candidate, Type targetType, string targetName,
            string patchName, bool postfix, params Type[] arguments)
        {
            MethodInfo target = AccessTools.Method(targetType, targetName, arguments);
            MethodInfo patch = AccessTools.Method(typeof(SpectatorRuntime), patchName);
            if (target == null || patch == null)
                throw new MissingMethodException(targetType.FullName, targetName);
            candidate.Patch(target, prefix: postfix ? null : new HarmonyMethod(patch),
                postfix: postfix ? new HarmonyMethod(patch) : null);
        }

        private static void ValidateHudFields()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            buildIconListsField = typeof(HUD_Main).GetField("BuildIconLists", flags);
            buildButtonsField = typeof(HUD_Main).GetField("buildButtons", flags);
            if (buildIconListsField?.FieldType != typeof(int[,]) ||
                buildButtonsField?.FieldType != typeof(Button[]))
                throw new MissingFieldException("HUD_Main", "BuildIconLists/buildButtons");
        }

        private static void LogOnce(string message)
        {
            string key = message.Split(new[] { ':', ' ' }, 2)[0];
            lock (loggedFailures) if (!loggedFailures.Add(key)) return;
            log?.LogError(message);
        }
    }
}
