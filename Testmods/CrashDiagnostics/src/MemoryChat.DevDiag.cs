using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Threading;
using APIShared.Input;
using SHCDESE.API;
using UnityEngine;

namespace CrashDiagnostics
{
    internal sealed partial class CrashDiagnosticsRuntime
    {
        private readonly MemoryGrowthStatus memoryGrowth = new MemoryGrowthStatus();
        private int memoryMultiplayerClient;
        private bool memoryChatWarningShown, memoryKeyRegistered, memoryChatErrorReported;
        private long memoryChatNextRequest;
        private FieldInfo memoryViewLoaded, memoryHud, memoryChat;
        private PropertyInfo memoryViewInstance, memoryViewInGame;
        private MethodInfo memoryChatReceive;

        private bool MemoryChatEnabled => memoryTrace != null && Volatile.Read(ref memoryMultiplayerClient) != 0;

        private void UpdateMemoryChat(long now, long used, int collections)
        {
            if (!MemoryChatEnabled) return;
            long growth = memoryGrowth.Observe(now, used, collections);
            try
            {
                if (!memoryKeyRegistered)
                {
                    var chord = new KeybindChord(KeyCode.F8, KeybindModifiers.Shift);
                    memoryKeyRegistered = ModKeybinds.TryRegister(new ModKeybindRegistration(
                        CrashDiagnosticsPlugin.PluginGuid, "memory-status", CrashDiagnosticsPlugin.PluginName,
                        () => "Speicherstatus im Chat anzeigen", chord, () => chord, _ => { },
                        binding => binding.Equals(chord), () => false,
                        () => MemoryChatEnabled, ShowMemoryStatus),
                        out string reason);
                    if (!memoryKeyRegistered)
                    {
                        // The API is process-lived and the render callback can run before UI services are ready.
                        // Retry at the next ordinary memory sample.
                        ReportMemoryChatError("Tastenkombination: " + reason);
                    }
                }

                if (growth > 0 && !memoryChatWarningShown)
                    memoryChatWarningShown = TryShowMemoryChat("Speicher steigt stark. Beendet den Test normal und schickt die Diagnose.zip.");
            }
            catch (Exception error) { ReportMemoryChatError(error.GetType().Name); }
        }

        private void ShowMemoryStatus()
        {
            long now = Stopwatch.GetTimestamp();
            if (now < memoryChatNextRequest) return;
            memoryChatNextRequest = now + 2 * Stopwatch.Frequency;
            try
            {
                string state = memoryGrowth.Growth > 0 ? "Speicher steigt stark" :
                    memoryGrowth.WasDetected ? "Anstieg erkannt, aktuell abgeklungen" :
                    memoryGrowth.Ready ? "Bisher kein auffälliger Anstieg" : "Messung läuft an";
                string size = (memoryGrowth.Used / (1024d * 1024 * 1024)).ToString("0.0", CultureInfo.CurrentCulture);
                TryShowMemoryChat(state + " (" + size + " GiB Mono-Heap).");
            }
            catch (Exception error) { ReportMemoryChatError(error.GetType().Name); }
        }

        private void ReportMemoryChatError(string detail)
        {
            if (memoryChatErrorReported) return;
            memoryChatErrorReported = true;
            Log("MEMORY_CHAT_UNAVAILABLE " + detail);
        }

        private bool TryShowMemoryChat(string text)
        {
            if (!MemoryChatEnabled) return false;
            if (memoryChatReceive == null)
            {
                // Keep the diagnostic free of a hard game-assembly reference. These are
                // public members of the installed game's Unity HUD, not transport APIs.
                Assembly game = null;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                    if (assembly.GetName().Name == "Assembly-CSharp") { game = assembly; break; }
                if (game == null) return false;
                var viewType = game.GetType("CrusaderDE.MainViewModel");
                var chatType = game.GetType("CrusaderDE.HUD_MPChatMessages");
                memoryViewLoaded = viewType?.GetField("viewModelLoaded", BindingFlags.Public | BindingFlags.Static);
                memoryViewInstance = viewType?.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                memoryViewInGame = viewType?.GetProperty("Show_InGame", BindingFlags.Public | BindingFlags.Instance);
                memoryHud = viewType?.GetField("HUDmain", BindingFlags.Public | BindingFlags.Instance);
                memoryChat = viewType?.GetField("HUDMPChatMessages", BindingFlags.Public | BindingFlags.Instance);
                memoryChatReceive = chatType?.GetMethod("recieveIngameChat", BindingFlags.Public | BindingFlags.Instance,
                    null, new[] { typeof(string), typeof(int), typeof(string), typeof(int) }, null);
            }
            if (memoryViewLoaded?.GetValue(null) is not true || memoryChatReceive == null) return false;
            object view = memoryViewInstance?.GetValue(null);
            if (view == null || memoryHud?.GetValue(view) == null || memoryViewInGame?.GetValue(view) is not true)
                return false;
            object chat = memoryChat?.GetValue(view);
            if (chat == null) return false;
            int player = GameNetworkAPI.GetLocalPlayerId();
            if (player <= 0) return false;
            memoryChatReceive.Invoke(chat, new object[] { "Speicherdiagnose", player, text, 30 });
            return true;
        }
    }

    internal sealed class MemoryGrowthStatus
    {
        private const long Threshold = 256L * 1024 * 1024;
        private readonly long[] ticks = new long[7];
        private readonly long[] bytes = new long[7];
        private int next, count, collectionCount = -1;
        private long firstTick = -1;

        internal long Used { get; private set; }
        internal long Growth { get; private set; }
        internal bool WasDetected { get; private set; }
        internal bool Ready { get; private set; }

        internal long Observe(long time, long used, int collections)
        {
            Used = used;
            if (firstTick < 0) firstTick = time;
            Ready = time - firstTick >= 20 * Stopwatch.Frequency;
            if (collections != collectionCount)
            {
                collectionCount = collections;
                next = count = 0;
            }
            Growth = 0;
            for (int i = 0; i < count; i++)
            {
                long age = time - ticks[i];
                if (age >= 20 * Stopwatch.Frequency && age <= 30 * Stopwatch.Frequency)
                    Growth = Math.Max(Growth, used - bytes[i]);
            }
            if (Growth < Threshold) Growth = 0;
            WasDetected |= Growth > 0;
            ticks[next] = time;
            bytes[next] = used;
            next = (next + 1) % ticks.Length;
            count = Math.Min(count + 1, ticks.Length);
            return Growth;
        }
    }
}
