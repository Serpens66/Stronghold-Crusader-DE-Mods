using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using APIShared;
using BepInEx;
using BepInEx.Bootstrap;
using UnityEngine;
using UnityEngine.Profiling;

namespace CrashDiagnostics
{
    internal sealed partial class CrashDiagnosticsRuntime
    {
        private const int MemoryRecordWidth = 512;
        private const int MemoryRecordCount = 2048;
        private readonly byte[] memoryRecord = new byte[MemoryRecordWidth];
        private FileStream memoryTrace;
        private int memorySlot;
        private long memoryDue;
        private string memoryMission = "0,unknown,unknown";
        private string reportedMemoryMission;
        private bool memorySourcesResolved;

        private void InitializeMemoryTrace()
        {
            using (Process process = Process.GetCurrentProcess())
            {
                var file = new FileStream(Path.Combine(Paths.BepInExRootPath, "CrashDiagnostics.Memory.csv"),
                    FileMode.Create, FileAccess.Write, FileShare.Read, 4096);
                try
                {
                    file.SetLength(MemoryRecordWidth * MemoryRecordCount);
                    WriteMemoryLine(file, "pid=" + process.Id.ToString(CultureInfo.InvariantCulture) +
                        ",started=" + process.StartTime.ToUniversalTime().ToString("o") +
                        ",utc,monoUsed,monoReserved,unityAllocated,unityReserved,gc0,gc1,gc2,dispatchPending,missionId,host,phase" +
                        ",aivChunks,aivBytes,coopDraftMods,coopDraftBytes,savePeers,saveRetries,saveRetired");
                    file.Flush();
                    memoryTrace = file;
                }
                catch
                {
                    DisposeMemoryFile(file, false);
                    throw;
                }
            }

            Application.onBeforeRender += SampleMemoryTrace;
            Application.quitting += FinishMemoryTrace;
            try
            {
                var api = ApiShared.ForMod(CrashDiagnosticsPlugin.PluginGuid);
                if (!api.TryGetMissionLifecycle(out var lifecycle, out var diagnostic) ||
                    !lifecycle.TryRegisterObserver("crash.memory-missions", UpdateMemoryMission,
                        UpdateMemoryMission, UpdateMemoryMission, out diagnostic))
                    Log("MEMORY_MISSION unavailable");
            }
            catch (Exception error) { Log("MEMORY_MISSION unavailable: " + error.GetType().Name); }
            Log("MEMORY_TRACE_READY; fixed-size Proton capture");
        }

        private void UpdateMemoryMission(MissionLifecycleNotification notification)
        {
            var context = notification.Context;
            System.Threading.Volatile.Write(ref memoryMission, context.SessionId.ToString(CultureInfo.InvariantCulture) +
                "," + (context.Mode.IsRealMultiplayer ? context.IsHost.ToString() : "unknown") + "," + notification.Kind);
        }

        private void SampleMemoryTrace()
        {
            var file = memoryTrace;
            long now = Stopwatch.GetTimestamp();
            if (file == null || now < memoryDue) return;
            memoryDue = now + Stopwatch.Frequency * 5;
            try
            {
                file.Position = (++memorySlot * MemoryRecordWidth);
                if (!memorySourcesResolved) ResolveMemorySources();
                string mission = System.Threading.Volatile.Read(ref memoryMission);
                if (!string.Equals(reportedMemoryMission, mission, StringComparison.Ordinal))
                {
                    Log("MEMORY_MISSION " + mission);
                    reportedMemoryMission = mission;
                }
                string values = string.Format(CultureInfo.InvariantCulture, "{0:o},{1},{2},{3},{4},{5},{6},{7},{8},{9}",
                    DateTime.UtcNow, Profiler.GetMonoUsedSizeLong(), Profiler.GetMonoHeapSizeLong(),
                    Profiler.GetTotalAllocatedMemoryLong(), Profiler.GetTotalReservedMemoryLong(),
                    GC.CollectionCount(0), GC.MaxGeneration >= 1 ? GC.CollectionCount(1) : 0,
                    GC.MaxGeneration >= 2 ? GC.CollectionCount(2) : 0,
                    -1,
                    mission);
                WriteMemoryLine(file, values + CaptureMemoryOwners());
                if (memorySlot == MemoryRecordCount - 1) memorySlot = 0;
                file.Flush();
            }
            catch (Exception error)
            {
                memoryTrace = null;
                ReportMemoryFailure("memory trace", error);
                DisposeMemoryFile(file, false);
            }
        }

        private static string CaptureMemoryOwners()
        {
            long chunks = -1, chunkBytes = -1, drafts = -1, draftBytes = -1, peers = -1, retries = -1, retired = -1;
            try
            {
                if (Chainloader.PluginInfos.TryGetValue("BugfixesAndQoL_Serp", out var fixes))
                {
                    object runtime = ReadMemoryField(fixes.Instance, "runtime");
                    object aiv = ReadMemoryField(runtime, "multiplayerAivSyncRuntime");
                    if (ReadMemoryField(aiv, "incomingChunks") is Dictionary<ulong, byte[]> incoming)
                    {
                        long total = 0;
                        if (incoming.Count <= 1024)
                            foreach (byte[] chunk in incoming.Values) total += chunk?.Length ?? 0;
                        else total = -1;
                        chunks = incoming.Count;
                        chunkBytes = total;
                    }
                    var saveType = fixes.Instance?.GetType().Assembly.GetType("BugfixesAndQoL.Multiplayer.SaveLoading.IngameSaveLoadFeature");
                    var save = saveType?.GetProperty("Runtime", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                    if (save != null)
                    {
                        peers = (ReadMemoryField(save, "peers") as ulong[])?.Length ?? 0;
                        retries = (ReadMemoryField(save, "releaseRetry") != null ? 1 : 0) +
                            (ReadMemoryField(save, "acknowledgementRetry") != null ? 1 : 0);
                        retired = (ReadMemoryField(save, "retired") as ICollection<string>)?.Count ?? -1;
                    }
                }
                if (Chainloader.PluginInfos.TryGetValue("ExtendedData_Serp", out var extended))
                {
                    var type = extended.Instance?.GetType();
                    object runtime = type?.GetField("runtime", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
                    object settings = ReadMemoryField(runtime, "missionSettingsCoordinator");
                    var field = settings?.GetType().GetField("customizeDraftSnapshots", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (field != null)
                    {
                        var snapshot = (Dictionary<string, Dictionary<string, byte[]>>)field.GetValue(settings);
                        drafts = snapshot?.Count ?? 0;
                        int inspected = 0;
                        long total = 0;
                        if (snapshot != null)
                            foreach (var entries in snapshot.Values)
                            {
                                inspected += entries.Count;
                                if (inspected > 2048) { total = -1; break; }
                                foreach (var bytes in entries.Values) total += bytes?.Length ?? 0;
                            }
                        draftBytes = total;
                    }
                }
            }
            catch (Exception)
            {
                // Older or incompatible consumers may expose different internals.
                // The measurement must never change their state or block core telemetry.
            }
            return string.Format(CultureInfo.InvariantCulture, ",{0},{1},{2},{3},{4},{5},{6}",
                chunks, chunkBytes, drafts, draftBytes, peers, retries, retired);
        }

        private static object ReadMemoryField(object owner, string name) =>
            owner?.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(owner);

        private void ResolveMemorySources()
        {
            memorySourcesResolved = true;
            const BindingFlags StaticInternal = BindingFlags.Static | BindingFlags.NonPublic;
            var assembly = typeof(ApiShared).Assembly;
            try
            {
                // Older SDKs can omit the stable routing snapshot.
                var routes = assembly.GetType("APIShared.Networking.StablePacketRuntime")?
                    .GetMethod("CaptureAgreementKeys", StaticInternal)?.Invoke(null, null) as string[];
                if (routes == null)
                {
                    Log("STABLE_PACKET_ROUTE unavailable");
                    return;
                }
                for (int i = 0; i < Math.Min(routes.Length, 512); i++)
                    Log("STABLE_PACKET_ROUTE " + Clip(routes[i], 384));
                if (routes.Length > 512) Log("STABLE_PACKET_ROUTE omitted=" + (routes.Length - 512));
            }
            catch (Exception error) { Log("STABLE_PACKET_ROUTE snapshot unavailable: " + error.GetType().Name); }
        }

        private void WriteMemoryLine(FileStream file, string value)
        {
            for (int i = 0; i < memoryRecord.Length; i++) memoryRecord[i] = (byte)' ';
            if (Encoding.ASCII.GetByteCount(value) >= memoryRecord.Length)
                throw new IOException("Memory trace record exceeds its fixed width.");
            Encoding.ASCII.GetBytes(value, 0, value.Length, memoryRecord, 0);
            memoryRecord[memoryRecord.Length - 1] = (byte)'\n';
            file.Write(memoryRecord, 0, memoryRecord.Length);
        }

        private void FinishMemoryTrace()
        {
            try
            {
                Log("MEMORY_MANAGED_SHUTDOWN");
                memoryDue = 0;
                SampleMemoryTrace();
            }
            catch (Exception error) { ReportMemoryFailure("memory trace shutdown", error); }
            finally
            {
                var file = memoryTrace;
                memoryTrace = null;
                DisposeMemoryFile(file, true);
            }
        }

        private void DisposeMemoryFile(FileStream file, bool report)
        {
            try { file?.Dispose(); }
            catch (Exception error)
            {
                if (report) ReportMemoryFailure("memory trace close", error);
            }
        }

        private void ReportMemoryFailure(string part, Exception error)
        {
            try { ReportFailure(part, error); }
            catch { /* A failing logger must not leak into Unity's event publisher. */ }
        }
    }
}
