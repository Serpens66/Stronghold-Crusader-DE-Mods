using System;
using System.Globalization;
using System.Threading;
using APIShared;
using APIShared.Networking;
using BepInEx;
using BepInEx.Logging;
using CrusaderDE;
using Noesis;
using UnityEngine;

namespace PingTest
{
    [BepInPlugin(Guid, "PingTest", "0.1.0")]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.80.0")]
    public sealed class PingPlugin : BaseUnityPlugin
    {
        internal const string Guid = "PingTest_Serp";
        private static PingRuntime runtime;

        private void Awake()
        {
            runtime = new PingRuntime(Logger);
            ApiShared.ForMod(Guid).WhenReady(client =>
            {
                if (!client.Ui.TryPost(() => runtime.Initialize(client)))
                    runtime.Error("Unity dispatch unavailable.");
            });
        }
    }

    internal sealed class PingRuntime
    {
        private readonly ManualLogSource log;
        private readonly PingView view;
        private readonly PingNetwork network;
        private IMissionLifecycleCapability lifecycle;
        private MissionContext mission;
        private long readySession;
        private int lastFrame = -1;
        private int armedFrame = -1;
        private bool armed, localPanel, frameError;
        private ulong[] recipients = Array.Empty<ulong>();

        internal PingRuntime(ManualLogSource log)
        {
            this.log = log;
            network = new PingNetwork(this);
            view = new PingView(this);
        }

        internal bool Multiplayer => mission?.Mode.IsRealMultiplayer == true;
        internal MainViewModel Main => MainViewModel.viewModelLoaded ? MainViewModel.Instance : null;
        internal bool Ready => mission != null && lifecycle?.Current?.SessionId == mission.SessionId &&
            Interlocked.Read(ref readySession) == mission.SessionId &&
            FatControler.currentScene == Enums.SceneIDS.ActualMainGame && GameMap.instance != null;

        internal void Initialize(ModApiClient client)
        {
            try
            {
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
                network.Initialize(client);
                PingInput.Install(this, log);
                RadarCapture.Install(log);
                Application.onBeforeRender += Render;
                Application.focusChanged += FocusChanged;
                Info("PING_READY");
            }
            catch (Exception error) { Error("PING_INIT " + error); }
        }

        private void Start(MissionContext context)
        {
            if (lifecycle.Current?.SessionId != context.SessionId) return;
            if (mission != null) Reset();
            mission = context;
            network.Begin();
            // Hold the most recently uploaded transform even before the first ping.
            // A paused game may keep that same texture until the next unpaused frame.
            RadarCapture.Demand = true;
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
            if (!Ready || Multiplayer || !Application.isFocused) return;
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

        internal void Arm(bool fromChat)
        {
            if (!Ready || !PingInput.Available) return;
            MainViewModel main = Main;
            if (main == null) return;
            if (fromChat)
            {
                if (!main.MPChatVisible || main.HUDMPChatPanel == null) return;
            }
            else if (Multiplayer || main.MPChatVisible) return;

            recipients = fromChat && Multiplayer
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
            if (!Ready || !Application.isFocused || main == null ||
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
            if (!Ready || !TryTile(x, y, out _, out _, out _)) return;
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
                if (main?.HUDmain == null || !main.MainUILoaded) return;
                network.Refresh();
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
