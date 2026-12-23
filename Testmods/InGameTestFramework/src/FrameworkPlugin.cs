using System;
using System.IO;
using System.Threading;
using APIShared;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;

namespace InGameTestFramework
{
    // Scripted acceptance runs. Without Enabled=true and a scenario file the plugin only logs once.
    // Lifetime: everything is rooted in statics; the driver runs through APIShared's process-lived
    // UI work service, which survives the startup destruction of early plugin components.
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("000shcdese", "2.14.0")]
    [BepInDependency("APIShared_Serp", "0.100.0")]
    [BepInDependency("fixes", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("BugfixesAndQoL_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("Spectator_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("CastlePlanner_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("RandomEvents_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("SerpsMods_Serp", BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class FrameworkPlugin : BaseUnityPlugin
    {
        public const string Guid = "InGameTestFramework_Serp", Name = "InGameTestFramework", Version = "0.1.67";
        public static ManualLogSource Log;
        public static Harmony Harmony;
        public static IMissionLifecycleCapability Missions;
        public static long StartedSession, EndedSession, StartedUtcTicks;
        public static MissionContext LastContext;
        public static int Ticks;
        // Native map tick at NativeLoaded of a session: the save's own tick for a load, so it is the same
        // on every MP peer and anchors relative fixture ticks ("+N"). AnchorTick is written before AnchorSession.
        public static long AnchorSession;
        public static int AnchorTick, AnchorLocalSlot;
        private static bool initialized;

        private void Awake()
        {
            if (initialized) return;
            initialized = true;
            Log = Logger;
            AcceptLog.Attach(Logger);
            ConfigEntry<bool> enabled = Config.Bind("Run", "Enabled", false, "Runs the scenario once at startup, then resets itself to false.");
            ConfigEntry<string> file = Config.Bind("Run", "Scenario", "", "Scenario JSON: absolute or relative to BepInEx/config/InGameTestFramework.");
            ConfigEntry<string> label = Config.Bind("Run", "RunLabel", "", "Label written into every ACCEPT line.");
            if (!enabled.Value) { AcceptLog.Info("InGameTestFramework idle (Run.Enabled=false)."); return; }
            enabled.Value = false; // One attempt per configured run, also after a crash.
            Config.Save();
            try
            {
                string path = Path.IsPathRooted(file.Value) ? file.Value : Path.Combine(Paths.ConfigPath, "InGameTestFramework", file.Value);
                Scenario scenario = Scenario.Read(path);
                if (!scenario.Enabled) { AcceptLog.Info("Scenario disabled: " + path); return; }
                AcceptLog.RunId = string.IsNullOrEmpty(label.Value) ? scenario.Series : label.Value;
                Harmony = new Harmony(Guid);
                Modules.Load(scenario, Path.GetDirectoryName(Info.Location));
                var api = ApiShared.ForMod(Guid);
                if (!api.TryGetMissionLifecycle(out Missions, out var diagnostic) ||
                    !Missions.TryRegisterObserver("acceptance", OnStart, OnEnd, OnInitialization, out diagnostic))
                    throw new InvalidOperationException("Mission lifecycle unavailable: " + diagnostic.Reason);
                SHCDESE.API.GameTimeManagerAPI.Instance.OnTick += tick => Interlocked.Increment(ref Ticks);
                if (!api.Ui.TryRegisterBeforeRender("driver", Runner.Tick, out var frame, out string reason, 1000))
                    throw new InvalidOperationException(reason);
                Runner.Start(scenario, frame);
            }
            catch (Exception error) { AcceptLog.Result("INIT", false, error.ToString()); }
        }

        public static event Action MissionStarted, MissionEnded;

        private static void OnStart(MissionLifecycleNotification notification)
        {
            if (notification.IsReplay) return;
            LastContext = notification.Context;
            MissionStarted?.Invoke();
            if (GameSteps.PauseOnLoad && LastContext.IsSave)
            {
                GameSteps.PauseOnLoad = false;
                EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 1, 1);
            }
            Interlocked.Exchange(ref StartedUtcTicks, DateTime.UtcNow.Ticks);
            Interlocked.Exchange(ref StartedSession, notification.Context.SessionId);
            AcceptLog.Info("Mission started session=" + notification.Context.SessionId + " save=" + notification.Context.IsSave +
                " editor=" + notification.Context.IsEditor + " mode=" + notification.Context.Mode.ToDiagnosticString());
        }

        private static void OnInitialization(MissionLifecycleNotification notification)
        {
            if (notification.Phase != MissionInitializationPhase.NativeLoaded || notification.Context == null) return;
            if (!APIShared.Simulation.SimulationClock.TryGetCurrentTick(notification.Context, out int tick))
            {
                AcceptLog.Warn("MISSION_ANCHOR unavailable session=" + notification.Context.SessionId);
                return;
            }
            if (GameSteps.PauseAtArchive && notification.Context.IsSave)
            {
                GameSteps.PauseAtArchive = false;
                EngineInterface.GameAction(Enums.GameActionCommand.Game_Paused, 1, 1);
            }
            Volatile.Write(ref AnchorTick, tick);
            Volatile.Write(ref AnchorLocalSlot, notification.Context.LocalPlayerId.GetValueOrDefault());
            Interlocked.Exchange(ref AnchorSession, notification.Context.SessionId);
            AcceptLog.Info("MISSION_ANCHOR session=" + notification.Context.SessionId + " mapTick=" + tick + " save=" + notification.Context.IsSave);
        }

        private static void OnEnd(MissionLifecycleNotification notification)
        {
            MissionEnded?.Invoke();
            Interlocked.Exchange(ref EndedSession, notification.Context?.SessionId ?? 0);
            AcceptLog.Info("Mission ended session=" + notification.Context?.SessionId + " reason=" + notification.EndReason);
        }
    }
}
