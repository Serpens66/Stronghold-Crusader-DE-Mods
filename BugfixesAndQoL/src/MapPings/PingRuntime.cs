using System;
using System.Globalization;
using System.Threading;
using APIShared;
using APIShared.Networking;
using BepInEx.Logging;
using CrusaderDE;
using Noesis;
using SHCDESE.API.LowLevel;
using UnityEngine;

namespace BugfixesAndQoL.MapPings
{
    internal sealed class PingRuntime
    {
        private readonly ManualLogSource log;
        private readonly BugfixesAndQoLViewModel settings;
        private readonly PingView view;
        private readonly PingNetwork network;
        private IMissionLifecycleCapability lifecycle;
        private MissionContext mission;
        private long readySession;
        private int lastFrame = -1;
        private int armedFrame = -1;
        private bool armed, localPanel, frameError, presentationActive;
        private ulong[] recipients = Array.Empty<ulong>();

        internal PingRuntime(ManualLogSource log, BugfixesAndQoLViewModel settings)
        {
            this.log = log;
            this.settings = settings;
            network = new PingNetwork(this);
            view = new PingView(this);
        }

        internal bool Multiplayer => mission?.Mode.IsRealMultiplayer == true;
        internal bool Enabled => PingInput.Available && settings.EnableClientFeatures && settings.EnableMapPings;
        internal MainViewModel Main => MainViewModel.viewModelLoaded ? MainViewModel.Instance : null;
        internal bool Ready => mission != null && lifecycle?.Current?.SessionId == mission.SessionId &&
            Interlocked.Read(ref readySession) == mission.SessionId &&
            FatControler.currentScene == Enums.SceneIDS.ActualMainGame && GameMap.instance != null;

        internal void Initialize(ModApiClient client, CrusaderLibraryLoadContext context)
        {
            network.Initialize(client);
            // An older standalone PingTest owns these same input and radar boundaries.
            if (BepInEx.Bootstrap.Chainloader.PluginInfos.ContainsKey("PingTest_Serp"))
            {
                Error("PING_LEGACY Remove the standalone PingTest plugin to enable BugfixesAndQoL map pings.");
                return;
            }
            if (!client.TryGetMissionLifecycle(out lifecycle, out var diagnostic))
                throw new InvalidOperationException(diagnostic?.Reason);
            if (!client.TryGetMissionPlayStateReadiness(out var readiness, out diagnostic))
                throw new InvalidOperationException(diagnostic?.Reason);
            if (!lifecycle.TryRegisterObserver("ping-mission",
                entry => client.Ui.TryPost(() => Start(entry.Context)),
                entry => client.Ui.TryPost(() => End(entry.Context.SessionId)),
                null, out diagnostic))
                throw new InvalidOperationException(diagnostic?.Reason);
            if (!readiness.TryRegisterObserver("ping-world",
                entry => Interlocked.Exchange(ref readySession, entry.Context.SessionId), out diagnostic))
                throw new InvalidOperationException(diagnostic?.Reason);
            PingInput.Install(this, log);
            RadarCapture.Install(log, context);
            Application.onBeforeRender += Render;
            Application.focusChanged += FocusChanged;
            Info("PING_READY");
        }

        private void Start(MissionContext context)
        {
            if (lifecycle.Current?.SessionId != context.SessionId) return;
            if (mission != null) Reset();
            mission = context;
            network.Begin();
            // Hold the most recently uploaded transform even before the first ping.
            // A paused game may keep that same texture until the next unpaused frame.
            RadarCapture.Demand = Enabled;
            Info($"PING_MISSION session={context.SessionId} {context.Mode.ToDiagnosticString()}");
        }

        private void End(long session)
        {
            if (mission?.SessionId == session) Reset();
        }

        private void Reset()
        {
            Cancel();
            localPanel = false;
            mission = null;
            presentationActive = false;
            network.Clear();
            RadarCapture.Reset();
            view.Clear();
        }

        private void FocusChanged(bool focused)
        {
            if (!focused)
            {
                Cancel();
                localPanel = false;
            }
        }

        internal void ToggleLocalPanel()
        {
            if (!Enabled || !Ready || Multiplayer || !Application.isFocused) return;
            if (armed) { Cancel(); return; }
            MainViewModel main = Main;
            if (main == null || main.AlliesPanelVisible || Modal(main)) { localPanel = false; return; }
            // In skirmish, vanilla owns this key and toggles the Allies panel itself.
            if (Director.instance?.SkirmishModeGame != true) localPanel = !localPanel;
        }

        internal bool CloseWithEscape()
        {
            if (!armed && !localPanel) return false;
            Cancel();
            localPanel = false;
            return true;
        }

        internal void Arm(bool fromChat) => ArmTargeting(fromChat, fromMinimap: false);

        internal void ArmFromMinimap() => ArmTargeting(fromChat: false, fromMinimap: true);

        private void ArmTargeting(bool fromChat, bool fromMinimap)
        {
            if (!Ready || !Enabled) return;
            MainViewModel main = Main;
            if (main == null || Modal(main)) return;
            if (fromChat)
            {
                if (!main.MPChatVisible || main.HUDMPChatPanel == null) return;
            }
            else if (main.MPChatVisible || (Multiplayer && !fromMinimap) ||
                (fromMinimap && main.AlliesPanelVisible)) return;

            recipients = Multiplayer
                ? network.CaptureChatRecipients(main.HUDMPChatPanel) : Array.Empty<ulong>();
            if (fromChat)
            {
                main.HUDMPChatPanel.Keyboard.ClearFocus();
                main.MPChatVisible = false;
            }
            else if (main.AlliesPanelVisible)
                HUD_AlliesPanel.Open(false);

            localPanel = false;
            armed = true;
            armedFrame = Time.frameCount;
            RadarCapture.Demand = true;
        }

        internal bool CanTarget()
        {
            if (!armed || armedFrame == Time.frameCount) return false;
            MainViewModel main = Main;
            if (!Enabled || !Ready || !Application.isFocused || main == null ||
                Modal(main) || main.MPChatVisible || main.AlliesPanelVisible)
            {
                Cancel();
                return false;
            }
            return true;
        }

        private static bool Modal(MainViewModel main) => main.Show_HUD_Briefing ||
            main.Show_HUD_IngameMenu || main.Show_HUD_Options || main.Show_HUD_OptionsMP ||
            main.Show_HUD_LoadSaveRequester || main.Show_HUD_LoadSaveRequesterMP ||
            main.Show_HUD_LoadSaveRequesterTrails;

        internal bool TryRadarPointer(Vector3 pointer, out PingPoint uv) =>
            PingView.TryRadarPointer(Main, pointer, out uv);

        internal bool MinimapButtonUnderPointer => view.MinimapButtonUnderPointer;

        internal void Place(Vector3 pointer, bool radar, PingPoint uv, bool keepArmed)
        {
            int x, y;
            if (radar)
            {
                if (!RadarCapture.TryGet(out var projection) || !projection.TryTile(uv.X, uv.Y, out x, out y)) return;
            }
            else if (!TryWorldPointer(pointer, out x, out y)) return;
            if (!TryTile(x, y, out _, out _, out _)) return;

            ulong[] targets = recipients;
            if (!keepArmed) Cancel();
            int player = mission.IsEditor ? EditorDirector.instance?.ActivePlayerID ?? 0 : GameData.Instance.playerID;
            Show(x, y, player);
            network.SendPing(targets, x, y);
        }

        private static bool TryWorldPointer(Vector3 pointer, out int x, out int y)
        {
            x = y = 0;
            Vector3 world = default;
            Vector3Int cell = default;
            int depth = 0;
            GameMap map = GameMap.instance;
            map.CalcMapTileFromMousePos(pointer, ref world, ref cell, ref depth);
            GameMapTile tile = map.getMapTile(cell.x, cell.y);
            if (tile == null) return false;
            x = tile.gameMapX;
            y = tile.gameMapY;
            return true;
        }

        internal void Cancel()
        {
            armed = false;
            recipients = Array.Empty<ulong>();
        }

        internal void Show(int x, int y, int player)
        {
            if (!Enabled || !Ready || !TryTile(x, y, out _, out _, out _)) return;
            view.Add(x, y, player);
            RadarCapture.Demand = true;
            Info($"PING_DISPLAY session={mission.SessionId} tile={x},{y} player={player}");
        }

        internal static bool TryTile(int x, int y, out int cellX, out int cellY, out GameMapTile tile)
        {
            cellX = cellY = 0;
            tile = null;
            GameMap map = GameMap.instance;
            if (map == null || (uint)x >= 800 || (uint)y >= 800) return false;
            map.mapGameTileToTilemapCoord(x, y, out cellX, out cellY);
            tile = map.getMapTile(cellX, cellY);
            return tile != null && tile.gameMapX == x && tile.gameMapY == y;
        }

        private void Render()
        {
            if (lastFrame == Time.frameCount) return;
            lastFrame = Time.frameCount;
            if (!Ready) return;
            try
            {
                MainViewModel main = Main;
                network.Refresh();
                if (!Enabled)
                {
                    if (presentationActive)
                    {
                        Cancel();
                        localPanel = presentationActive = false;
                        RadarCapture.Reset();
                        view.Clear();
                    }
                    return;
                }
                if (main?.HUDmain == null || !main.MainUILoaded) return;
                if (!presentationActive) RadarCapture.Demand = presentationActive = true;
                bool modal = Modal(main);
                if (modal) { Cancel(); localPanel = false; }
                view.Render(main, Multiplayer, armed, localPanel, modal);
            }
            catch (Exception error)
            {
                Cancel();
                if (!frameError) { frameError = true; Error("PING_RENDER " + error); }
            }
        }

        internal void Info(string message) => log.LogInfo(Stamp(message));
        internal void Error(string message) => log.LogError(Stamp(message));
        private static string Stamp(string message) =>
            DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + message;
    }
}
