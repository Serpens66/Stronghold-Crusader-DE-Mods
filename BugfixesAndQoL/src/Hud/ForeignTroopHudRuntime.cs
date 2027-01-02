using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using APIShared;
using BepInEx.Logging;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using UnityEngine;

namespace BugfixesAndQoL
{
    internal sealed class ForeignTroopEntry
    {
        internal int Owner;
        internal int Type;
        internal GM Material;
        internal int ColorId; // UI portrait order, not the material palette or unit sprite slot.
        internal uint OwnerColorArgb;
        internal int Count;
        internal ulong CurrentHealth;
        internal ulong MaxHealth;
    }

    internal static class ForeignTroopHudRuntime
    {
        private static readonly Dictionary<int, ForeignTroopEntry> grouped = new Dictionary<int, ForeignTroopEntry>();
        private static readonly List<ForeignTroopEntry> entries = new List<ForeignTroopEntry>();
        private static readonly List<ForeignTroopEntry> entryPool = new List<ForeignTroopEntry>();
        private static readonly ForeignTroopPlayerColors playerColors = new ForeignTroopPlayerColors();
        private static ManualLogSource log;
        private static ForeignTroopHudView view;
        private static IMissionLifecycleCapability lifecycle;
        private static MissionContext activeSession;
        private static bool initialized;
        private static bool layoutValidated;
        private static bool readyLogged;
        private static bool lordIconWarningLogged;
        private static string lastExceptionKey;
        private static string lastHideExceptionKey;
        private static int resetPending;
        private static int activeSurfaces;
        private static int lastFrame = -1;
        private static APIShared.Presentation.IUiFrameWorkRegistration frameWork;
        private static EngineInterface.PlayState stateBeforeReady;
        private static MainViewModel ownedTroopHud;
        private static string lastSpectatorSelectionKey;
        private static string lastCameraErrorKey;
        private static string lastHealthErrorKey;
        private static readonly List<MarkedUnitReference> displayed = new List<MarkedUnitReference>();
        private static MarkedUnitSelectionSnapshot renderedSelection;
        private static int renderedPlayer;
        private static int renderedSpectatorMode;
        private static MarkedUnitSelectionSnapshot markedSnapshot;
        private static BugfixesAndQoLViewModel settings;
        private static SelectedUnitHealthFeature health;
        private static TroopHudMiddleClickCameraFeature camera;

        internal static void Initialize(ManualLogSource logger, BugfixesAndQoLViewModel options,
            SelectedUnitHealthFeature ownHealth, TroopHudMiddleClickCameraFeature cameraFeature)
        {
            if (initialized) return;
            log = logger;
            settings = options;
            health = ownHealth;
            camera = cameraFeature;
            view = new ForeignTroopHudView();
            view.CenterOnGroup = CenterOnGroup;
            view.FilterGroup = FilterGroup;
            if (!ApiShared.ForMod(BugfixesAndQoLPlugin.PluginGuid).Ui.TryRegisterBeforeRender(
                "foreign-troop-hud", OnBeforeRender, out frameWork, out string reason, 100))
                throw new InvalidOperationException("Foreign troop HUD scheduling unavailable: " + reason);
            if (!ApiShared.Current.TryGetMissionLifecycle(BugfixesAndQoLPlugin.PluginGuid, out lifecycle, out NativeCapabilityDiagnostic diagnostic))
                throw new InvalidOperationException("APIShared mission lifecycle unavailable: " + diagnostic?.Reason);
            if (!lifecycle.TryRegisterObserver("BugfixesAndQoL.ForeignTroopHud", OnSessionStarted, OnSessionEnded, null, out diagnostic))
                throw new InvalidOperationException("APIShared mission observer registration failed: " + diagnostic?.Reason);
            if (!MarkedUnitSelectionAPI.TryRegisterObserver(BugfixesAndQoLPlugin.PluginGuid, OnMarkedSelectionChanged))
                throw new InvalidOperationException("APIShared marked-unit selection observer registration failed.");
            settings.SettingChanged += OnSettingChanged;
            PublishActivation();
            initialized = true;
            Shared.DebugLogHelper.LogDebug(log, "FOREIGN_TROOP_HUD_INITIALIZED: static render publisher and APIShared mission events registered.");
        }

        private static void OnSessionStarted(MissionLifecycleNotification notification)
        {
            activeSession = notification.Context;
            Volatile.Write(ref markedSnapshot, null);
            stateBeforeReady = GameData.Instance?.lastGameState;
            Interlocked.Exchange(ref resetPending, 1);
            frameWork.Request();
            lastExceptionKey = null;
            lastHideExceptionKey = null;
            lordIconWarningLogged = false;
            lastSpectatorSelectionKey = null;
            lastCameraErrorKey = null;
            lastHealthErrorKey = null;
            if (Shared.DebugLogHelper.DiagnosticsEnabled)
                Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/ForeignTroopHudRuntime/OnSessionStarted", () => "FOREIGN_TROOP_HUD_SESSION_READY: session=" + activeSession.SessionId + ", mode=" + activeSession.Mode.Kind);
        }

        private static void OnSessionEnded(MissionLifecycleNotification notification)
        {
            activeSession = null;
            Volatile.Write(ref markedSnapshot, null);
            stateBeforeReady = null;
            Interlocked.Exchange(ref resetPending, 1);
            frameWork.Request();
            lastExceptionKey = null;
            lastHideExceptionKey = null;
            lordIconWarningLogged = false;
            lastSpectatorSelectionKey = null;
            lastCameraErrorKey = null;
            lastHealthErrorKey = null;
        }

        private static void OnMarkedSelectionChanged(MarkedUnitSelectionSnapshot selection)
        {
            // This may run inside EngineInterface.run. No Noesis or HUD work belongs here.
            Volatile.Write(ref markedSnapshot, selection);
            frameWork.Request();
        }

        private static void OnSettingChanged(string propertyName)
        {
            if (propertyName == nameof(BugfixesAndQoLViewModel.EnableClientFeatures) ||
                propertyName == nameof(BugfixesAndQoLViewModel.ShowForeignTroopHud) ||
                propertyName == nameof(BugfixesAndQoLViewModel.ShowSelectedUnitHealth)) PublishActivation();
        }

        private static void PublishActivation()
        {
            int next = settings.EnableClientFeatures
                ? (settings.ShowForeignTroopHud ? 1 : 0) | (settings.ShowSelectedUnitHealth ? 2 : 0) : 0;
            if (Interlocked.Exchange(ref activeSurfaces, next) != next)
            {
                Interlocked.Exchange(ref resetPending, 1);
                frameWork.Request();
            }
        }

        private static void OnBeforeRender()
        {
            int surfaces = Volatile.Read(ref activeSurfaces);
            if (surfaces == 0 && Volatile.Read(ref resetPending) == 0) return;
            if (Time.frameCount == lastFrame) return;
            lastFrame = Time.frameCount;
            try
            {
                if (Interlocked.Exchange(ref resetPending, 0) != 0)
                {
                    HideForeignHud();
                    health.Hide();
                    grouped.Clear();
                    entries.Clear();
                    entryPool.Clear();
                    playerColors.Reset();
                    view.ResetForMap();
                }
                if (surfaces == 0) return;
                if ((surfaces & 1) != 0) Refresh();
                if (view.IsVisible) health.Hide();
                else if ((surfaces & 2) != 0) RefreshOwnHealth();
            }
            catch (Exception error)
            {
                // Reset may already have consumed its flag before a Noesis hide/reset failed.
                // Preserve idempotent cleanup demand even after a session ends with features enabled.
                Interlocked.Exchange(ref resetPending, 1);
                string key = error.GetType().FullName + ":" + error.Message;
                try { HideForeignHud(); }
                catch (Exception hideError)
                {
                    string hideKey = "hide:" + hideError.GetType().FullName + ":" + hideError.Message;
                    if (hideKey != lastHideExceptionKey) Shared.DebugLogHelper.LogError(log, "FOREIGN_TROOP_HUD_HIDE_ERROR: " + hideError);
                    lastHideExceptionKey = hideKey;
                }
                health.Hide();
                if (key == lastExceptionKey) return;
                lastExceptionKey = key;
                Shared.DebugLogHelper.LogError(log, "FOREIGN_TROOP_HUD_ERROR: " + error);
            }
            finally
            {
                if (Volatile.Read(ref resetPending) != 0 ||
                    Volatile.Read(ref activeSurfaces) != 0 && activeSession != null)
                    frameWork.RequestAfter(TimeSpan.FromMilliseconds(100));
            }
        }

        private static void RefreshOwnHealth()
        {
            try { health.Refresh(); }
            catch (Exception error)
            {
                health.Hide();
                string key = error.GetType().FullName + ":" + error.Message;
                if (key == lastHealthErrorKey) return;
                lastHealthErrorKey = key;
                Shared.DebugLogHelper.LogError(log, "SELECTED_UNIT_HEALTH_ERROR: " + error);
            }
        }

        private static void Refresh()
        {
            if (!settings.EnableClientFeatures || !settings.ShowForeignTroopHud)
            {
                HideForeignHud();
                return;
            }
            EngineInterface.PlayState state = GameData.Instance?.lastGameState;
            MissionContext session = activeSession;
            string readiness = session == null ? "waiting-session" :
                state == null ? "waiting-play-state" :
                stateBeforeReady != null && ReferenceEquals(state, stateBeforeReady) ? "waiting-new-play-state" :
                !MainViewModel.viewModelLoaded ? "waiting-main-view-model" : null;
            if (readiness != null)
            {
                HideForeignHud();
                return;
            }
            MainViewModel main = MainViewModel.Instance;
            int inputControlledPlayerId = state.spectatorMode != 0 ? PlayerPerspectiveAPI.GetInputControlledPlayerId() : 0;
            bool spectator = SpectatorInputControlPolicy.IsObservingSpectator(state.spectatorMode, inputControlledPlayerId);
            bool vanillaTroopSelection = !spectator && state.app_mode == 14 &&
                (state.app_sub_mode == 61 || state.app_sub_mode == 62);
            string hudBlocker = main == null ? "missing-MainViewModel.Instance" :
                main.HUDmain == null ? "missing-HUDmain" :
                main.HUDTroopPanel == null ? "missing-HUDTroopPanel" :
                vanillaTroopSelection ? "vanilla-troop-selection" :
                main.Show_HUD_Troops && !ReferenceEquals(main, ownedTroopHud) ? "vanilla-troop-hud-owned-elsewhere" :
                main.Show_HUD_Building ? "vanilla-building-hud" :
                main.Show_HUD_Briefing ? "vanilla-briefing-hud" :
                main.Show_HUD_MissionOver ? "vanilla-mission-over-hud" :
                !main.Show_InGameUI ? "in-game-ui-hidden" : null;
            if (hudBlocker != null)
            {
                HideForeignHud(vanillaTroopSelection);
                return;
            }
            if (!readyLogged)
            {
                readyLogged = true;
                Shared.DebugLogHelper.LogDebug(log, "FOREIGN_TROOP_HUD_RUNTIME_ALIVE: static publisher ran after startup cleanup and map load.");
            }
            if (!layoutValidated)
            {
                ValidateInteropLayout();
                layoutValidated = true;
            }
            int ownPlayerId = ResolveOwnPlayerId(session, state.spectatorMode, inputControlledPlayerId);
            MarkedUnitSelectionSnapshot selection = Volatile.Read(ref markedSnapshot);
            if (selection == null || selection.SessionId != session.SessionId)
            {
                if (!MarkedUnitSelectionAPI.TryCapture(session.SessionId, out selection))
                {
                    HideForeignHud();
                    return;
                }
                Volatile.Write(ref markedSnapshot, selection);
            }
            renderedSelection = null;
            displayed.Clear();
            grouped.Clear();
            entries.Clear();
            playerColors.Reset();
            int usedEntries = 0;
            Span<GameUnit> units = GameUnitManagerAPI.Instance.GetUnitsAsSpan();
            bool invalidCachedId = false;
            for (int index = 0; index < selection.Count; index++)
            {
                int id = selection[index];
                if (id < 1 || id > units.Length || units[id - 1].r_UnitHover == 0)
                { invalidCachedId = true; break; }
            }
            if (invalidCachedId)
            {
                MarkedUnitSelectionAPI.RequestResync(session.SessionId);
                if (!MarkedUnitSelectionAPI.TryCapture(session.SessionId, out selection))
                {
                    HideForeignHud();
                    return;
                }
                Volatile.Write(ref markedSnapshot, selection);
            }
            int hoveredCount = 0;
            bool spectatorDiagnostics = spectator && Shared.DebugLogHelper.IsDebugEnabled();
            ulong spectatorSignature = 1469598103934665603UL;
            for (int index = 0; index < selection.Count; index++)
            {
                int spanIndex = selection[index] - 1;
                if (!APIShared.IndexBounds.IsValidIndex(spanIndex, units.Length)) continue;
                ref GameUnit unit = ref units[spanIndex];
                if (!APIShared.UnitAccess.IsReallyAlive(in unit) || unit.r_UnitHover == 0) continue;
                hoveredCount++;
                int owner = unit.r_ControllableForPlayerId;
                if (spectatorDiagnostics)
                {
                    unchecked
                    {
                        spectatorSignature = (spectatorSignature ^ (uint)(spanIndex + 1)) * 1099511628211UL;
                        spectatorSignature = (spectatorSignature ^ (uint)owner) * 1099511628211UL;
                        spectatorSignature = (spectatorSignature ^ unit.r_SpritePlayerColorId) * 1099511628211UL;
                        spectatorSignature = (spectatorSignature ^ unit.r_SpawnedForPlayerIndex) * 1099511628211UL;
                    }
                }
                if (owner == ownPlayerId && ownPlayerId != 0 || owner > 8) continue;
                int type = (int)unit.r_UnitChimp;
                if (type <= 0 || type >= 89) continue;
                displayed.Add(new MarkedUnitReference(selection[index], in unit));
                int key = (owner << 8) | type;
                ForeignTroopEntry entry;
                if (!grouped.TryGetValue(key, out entry))
                {
                    if (usedEntries == entryPool.Count) entryPool.Add(new ForeignTroopEntry());
                    entry = entryPool[usedEntries++];
                    entry.Owner = owner;
                    entry.Type = type;
                    // The first matching unit represents this owner/type group's actual skin.
                    entry.Material = unit.r_GameMaterialIndex;
                    ForeignTroopPlayerColor color = playerColors.Get(owner);
                    entry.ColorId = color.PortraitColorId;
                    entry.OwnerColorArgb = color.LabelArgb;
                    entry.Count = 0;
                    entry.CurrentHealth = 0;
                    entry.MaxHealth = 0;
                    grouped.Add(key, entry);
                    entries.Add(entry);
                }
                entry.Count++;
                entry.CurrentHealth += unit.r_CurrentHealth;
                entry.MaxHealth += unit.r_MaxHealth;
            }
            if (spectatorDiagnostics)
            {
                int perspectivePlayer = PlayerPerspectiveAPI.GetViewedPlayerId();
                int editorPlayer = EditorDirector.instance?.ActivePlayerID ?? 0;
                string selectionKey = activeSession.SessionId + ":" + perspectivePlayer + ":" + editorPlayer +
                    ":" + hoveredCount + ":" + spectatorSignature;
                if (selectionKey != lastSpectatorSelectionKey)
                {
                    lastSpectatorSelectionKey = selectionKey;
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/ForeignTroopHudRuntime/Refresh", "FOREIGN_TROOP_HUD_SPECTATOR_SELECTION: perspectivePlayer=" + perspectivePlayer +
                            ", editorPlayer=" + editorPlayer + ", selectedUnits=" + hoveredCount +
                            ", groups=" + entries.Count + ", samples=" + BuildSpectatorSamples(units, selection));
                }
            }
            else lastSpectatorSelectionKey = null;
            if (entries.Count == 0)
            {
                HideForeignHud();
                return;
            }
            entries.Sort((a, b) => a.Owner != b.Owner ? a.Owner.CompareTo(b.Owner) : a.Type.CompareTo(b.Type));
            APIShared.Presentation.TroopActionHud.NotifyForeignPanelActivating();
            string missingElement;
            if (!view.ActivateVanilla(main, out missingElement))
            {
                HideForeignHud();
                return;
            }
            if (!view.Show(main, entries, settings.ShowSelectedUnitHealth, out missingElement))
            {
                HideForeignHud();
                return;
            }
            renderedPlayer = ownPlayerId;
            renderedSpectatorMode = state.spectatorMode;
            renderedSelection = selection;
            if (view.LordIconMissing && !lordIconWarningLogged)
            {
                lordIconWarningLogged = true;
                Shared.DebugLogHelper.LogWarning(log, "FOREIGN_TROOP_HUD_RESOURCE_MISSING: Lord portrait; Lord entry uses its type label.");
            }
            if (!main.Show_HUD_Troops)
            {
                ownedTroopHud = main;
                main.Show_HUD_Troops = true;
            }
        }

        private static StringBuilder BuildSpectatorSamples(Span<GameUnit> units, MarkedUnitSelectionSnapshot selection)
        {
            var samples = new StringBuilder(320);
            int count = 0;
            for (int index = 0; index < selection.Count && count < 12; index++)
            {
                int spanIndex = selection[index] - 1;
                if (!APIShared.IndexBounds.IsValidIndex(spanIndex, units.Length)) continue;
                ref GameUnit unit = ref units[spanIndex];
                if (!APIShared.UnitAccess.IsReallyAlive(in unit) || unit.r_UnitHover == 0) continue;
                count++;
                samples.Append(" [unit=").Append(spanIndex + 1)
                    .Append(",type=").Append((int)unit.r_UnitChimp)
                    .Append(",owner=").Append(unit.r_ControllableForPlayerId)
                    .Append(",color=").Append(unit.r_SpritePlayerColorId)
                    .Append(",spawnedFor=").Append(unit.r_SpawnedForPlayerIndex).Append(']');
            }
            return samples;
        }

        // EditorDirector.ActivePlayerID stays nonpositive while an original spectator controls a player.
        private static int ResolveOwnPlayerId(MissionContext session, int spectatorMode, int inputControlledPlayerId)
        {
            bool editor = session.IsEditor || session.Mode.IsMapEditor;
            int ordinaryPlayerId = editor
                ? EditorDirector.instance?.ActivePlayerID ?? 0
                : PlayerPerspectiveAPI.GetControlledPlayerId();
            return SpectatorInputControlPolicy.ResolveOwnPlayerId(spectatorMode, inputControlledPlayerId, ordinaryPlayerId);
        }

        private static void FilterGroup(int owner, int type, bool keepGroup)
        {
            try
            {
                var session = activeSession;
                var selection = renderedSelection;
                var main = MainViewModel.Instance;
                var state = GameData.Instance?.lastGameState;
                if (session == null || selection == null || selection.SessionId != session.SessionId ||
                    main == null || !ReferenceEquals(main, ownedTroopHud) || !main.Show_HUD_Troops ||
                    !main.Show_InGameUI || main.Show_HUD_MissionOver || main.Show_HUD_Briefing ||
                    !settings.EnableClientFeatures || !settings.ShowForeignTroopHud ||
                    Director.instance == null || Director.instance.Paused ||
                    state == null || state.spectatorMode != renderedSpectatorMode) return;
                int control = state.spectatorMode != 0 ? PlayerPerspectiveAPI.GetInputControlledPlayerId() : 0;
                if (ResolveOwnPlayerId(session, state.spectatorMode, control) != renderedPlayer ||
                    (owner == renderedPlayer && renderedPlayer != 0) ||
                    (!SpectatorInputControlPolicy.IsObservingSpectator(state.spectatorMode, control) &&
                     state.app_mode == 14 && (state.app_sub_mode == 61 || state.app_sub_mode == 62))) return;

                if (MarkedUnitSelectionAPI.TryFilterMarkedGroup(selection, displayed.ToArray(), owner, (eChimps)type, keepGroup))
                    renderedSelection = null;
                else
                    Volatile.Write(ref markedSnapshot, null);
                frameWork.Request();
            }
            catch (Exception error)
            {
                Shared.DebugLogHelper.LogError(log, "FOREIGN_TROOP_HUD_FILTER_ERROR: " + error);
            }
        }

        private static void CenterOnGroup(int owner, int type)
        {
            try
            {
                MissionContext session = activeSession;
                EngineInterface.PlayState state = GameData.Instance?.lastGameState;
                MainViewModel main = MainViewModel.Instance;
                if (session == null || state == null || main == null ||
                    !ReferenceEquals(main, ownedTroopHud) || !main.Show_HUD_Troops)
                    return;
                int inputControlledPlayerId = state.spectatorMode != 0 ? PlayerPerspectiveAPI.GetInputControlledPlayerId() : 0;
                int ownPlayerId = ResolveOwnPlayerId(session, state.spectatorMode, inputControlledPlayerId);
                if (owner == ownPlayerId && ownPlayerId != 0) return;
                GameUnitManagerAPI unitApi = GameUnitManagerAPI.Instance;
                GamePlayerManagerAPI playerApi = GamePlayerManagerAPI.Instance;
                if (unitApi == null || playerApi == null) return;
                MarkedUnitSelectionSnapshot selection = Volatile.Read(ref markedSnapshot);
                if (selection == null || selection.SessionId != session.SessionId) return;
                Span<GameUnit> units = unitApi.GetUnitsAsSpan();
                for (int index = 0; index < selection.Count; index++)
                {
                    int spanIndex = selection[index] - 1;
                    if (!APIShared.IndexBounds.IsValidIndex(spanIndex, units.Length)) continue;
                    ref GameUnit unit = ref units[spanIndex];
                    if (!APIShared.UnitAccess.IsReallyAlive(in unit) || unit.r_UnitHover == 0 ||
                        unit.r_ControllableForPlayerId != owner || (int)unit.r_UnitChimp != type)
                        continue;
                    camera.JumpToUnit(spanIndex + 1);
                    return;
                }
            }
            catch (Exception error)
            {
                string key = error.GetType().FullName + ":" + error.Message;
                if (key == lastCameraErrorKey) return;
                lastCameraErrorKey = key;
                Shared.DebugLogHelper.LogError(log, "FOREIGN_TROOP_HUD_CAMERA_ERROR: " + error);
            }
        }

        private static void HideForeignHud(bool vanillaTroopTakeover = false)
        {
            renderedSelection = null;
            view?.Hide();
            MainViewModel main = ownedTroopHud;
            ownedTroopHud = null;
            if (!vanillaTroopTakeover && main != null &&
                ReferenceEquals(main, MainViewModel.Instance) && main.Show_HUD_Troops)
                main.Show_HUD_Troops = false;
        }

        private static void ValidateInteropLayout()
        {
            if (Marshal.SizeOf<GameUnit>() != 0x490 ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_AliveState)).ToInt32() != 0x88 ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_UnitChimp)).ToInt32() != 0x8A ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_GameMaterialIndex)).ToInt32() != 0x08 ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_ControllableForPlayerId)).ToInt32() != 0x92 ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_SpritePlayerColorId)).ToInt32() != 0x0C ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_SpawnedForPlayerIndex)).ToInt32() != 0x7C ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_UnitHover)).ToInt32() != 0x30 ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_CurrentHealth)).ToInt32() != 0x3C4 ||
                Marshal.OffsetOf<GameUnit>(nameof(GameUnit.r_MaxHealth)).ToInt32() != 0x3C8)
                throw new InvalidOperationException("Installed GameUnit interop layout differs from the audited native selection layout.");
        }
    }
}
