using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;
using UnityEngine.UI;

namespace WindowsMemoryDiagnostics
{
    public sealed partial class Plugin
    {
        private static MemoryMonitor monitor;

        partial void StartDiagnostics()
        {
            if (monitor != null || Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            Shared.DevDiag.Attach(Logger);
            monitor = new MemoryMonitor(Logger);
        }
    }

    internal sealed class MemoryMonitor
    {
        private const int RecordSize = 256;
        private const int RecordCount = 4096;
        private const long MiB = 1024L * 1024;
        private readonly ManualLogSource log;
        private readonly HeapTrend trend = new HeapTrend(Stopwatch.Frequency);
        private readonly byte[] record = new byte[RecordSize];
        private readonly Process process = Process.GetCurrentProcess();
        private readonly long start = Stopwatch.GetTimestamp();
        private FileStream trace;
        private GameObject notice;
        private Font noticeFont;
        private long nextSample, hideAt;
        private int nextSlot = 1;
        private bool alerted, traceError, measurementError, ready, quitting;

        internal MemoryMonitor(ManualLogSource logger)
        {
            log = logger;
            try
            {
                string path = Path.Combine(Paths.BepInExRootPath, "WindowsMemoryDiagnostics.csv");
                string previous = Path.ChangeExtension(path, ".previous.csv");
                if (File.Exists(path))
                {
                    if (File.Exists(previous)) File.Replace(path, previous, null);
                    else File.Move(path, previous);
                }
                trace = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 4096);
                trace.SetLength(RecordSize * RecordCount);
                WriteTrace("utc,elapsedSeconds,monoUsed,monoReserved,gc0,gcMode,incremental,gcTimeSliceNs,frame,workingSet,privateBytes,growthBytes");
            }
            catch (Exception error) { DisableTrace(error); }
            Application.onBeforeRender += OnBeforeRender;
            Application.quitting += Quit;
        }

        private void OnBeforeRender()
        {
            long now = Stopwatch.GetTimestamp();
            if (quitting || now < nextSample) return;
            nextSample = now + 5 * Stopwatch.Frequency;
            if (notice != null && now >= hideAt)
            {
                UnityEngine.Object.Destroy(notice);
                UnityEngine.Object.Destroy(noticeFont);
                notice = null;
                noticeFont = null;
            }
            try
            {
                long used = Profiler.GetMonoUsedSizeLong();
                long reserved = Profiler.GetMonoHeapSizeLong();
                int collections = GC.CollectionCount(0);
                var mode = GarbageCollector.GCMode;
                bool incremental = GarbageCollector.isIncremental;
                ulong timeSlice = GarbageCollector.incrementalTimeSliceNanoseconds;
                int frame = Time.frameCount;
                long growth = trend.Observe(now, used, collections);
                long seconds = (now - start) / Stopwatch.Frequency;
                long working = -1, privateBytes = -1;
                try
                {
                    process.Refresh();
                    working = process.WorkingSet64;
                    privateBytes = process.PrivateMemorySize64;
                }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }

                if (!ready)
                {
                    ready = true;
                    log.LogInfo(Stamp() + $" MEMORY_MONITOR_READY pid={process.Id} frame={frame} incremental={incremental} mode={mode}");
                }
                if (growth > 0 && !alerted)
                {
                    alerted = true;
                    log.LogWarning(Stamp() + $" MEMORY_GROWTH elapsedSeconds={seconds} monoUsed={used} monoReserved={reserved} " +
                        $"growthBytes={growth} gc0={collections} gcMode={mode} incremental={incremental} gcTimeSliceNs={timeSlice} " +
                        $"frame={frame} workingSet={working} privateBytes={privateBytes}");
                    try { ShowNotice(now, used, growth); }
                    catch (Exception error) { log.LogWarning(Stamp() + " MEMORY_NOTICE_UNAVAILABLE " + error.Message); }
                }
                if (trace != null)
                {
                    trace.Position = nextSlot * RecordSize;
                    WriteTrace(FormattableString.Invariant(
                        $"{DateTime.UtcNow:o},{seconds},{used},{reserved},{collections},{mode},{incremental},{timeSlice},{frame},{working},{privateBytes},{growth}"));
                    if (++nextSlot == RecordCount) nextSlot = 1;
                }
            }
            catch (IOException error) { DisableTrace(error); }
            catch (Exception error)
            {
                if (measurementError) return;
                measurementError = true;
                log.LogWarning(Stamp() + " MEMORY_SAMPLE_ERROR " + error);
            }
        }

        private void ShowNotice(long now, long used, long growth)
        {
            // A growth window needs at least 20 seconds of live renders. The canvas
            // is created lazily and has no raycaster or input components.
            Font font = Font.CreateDynamicFontFromOSFont("Segoe UI", 24);
            if (font == null) throw new InvalidOperationException("Segoe UI unavailable.");
            var root = new GameObject("Windows Memory Diagnostics", typeof(Canvas), typeof(CanvasScaler));
            root.SetActive(false);
            try
            {
                var canvas = root.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = short.MaxValue;
                var scaler = root.GetComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1920, 1080);

                var panel = new GameObject("Memory alert", typeof(RectTransform), typeof(Image));
                panel.transform.SetParent(root.transform, false);
                var panelRect = panel.GetComponent<RectTransform>();
                panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 1);
                panelRect.pivot = new Vector2(0.5f, 1);
                panelRect.anchoredPosition = new Vector2(0, -42);
                panelRect.sizeDelta = new Vector2(620, 104);
                var background = panel.GetComponent<Image>();
                background.color = new Color(0.12f, 0.035f, 0.025f, 0.94f);
                background.raycastTarget = false;

                var content = new GameObject("Message", typeof(RectTransform), typeof(Text));
                content.transform.SetParent(panel.transform, false);
                var bounds = content.GetComponent<RectTransform>();
                bounds.anchorMin = Vector2.zero;
                bounds.anchorMax = Vector2.one;
                bounds.offsetMin = new Vector2(12, 8);
                bounds.offsetMax = new Vector2(-12, -8);
                var label = content.GetComponent<Text>();
                label.font = font;
                label.fontSize = 23;
                label.color = Color.white;
                label.alignment = TextAnchor.MiddleCenter;
                label.raycastTarget = false;
                label.text = $"Speicher steigt stark (+{growth / MiB} MiB, aktuell {used / (double)(1024 * MiB):0.0} GiB)\n" +
                    "Test kann jetzt normal beendet werden.";
                root.SetActive(true);
                notice = root;
                noticeFont = font;
                hideAt = now + 45 * Stopwatch.Frequency;
            }
            catch
            {
                UnityEngine.Object.Destroy(root);
                UnityEngine.Object.Destroy(font);
                throw;
            }
        }

        private void WriteTrace(string text)
        {
            for (int i = 0; i < record.Length; i++) record[i] = (byte)' ';
            if (Encoding.ASCII.GetByteCount(text) >= RecordSize) throw new IOException("Trace record too long.");
            Encoding.ASCII.GetBytes(text, 0, text.Length, record, 0);
            record[RecordSize - 1] = (byte)'\n';
            trace.Write(record, 0, record.Length);
            trace.Flush();
        }

        private void DisableTrace(Exception error)
        {
            var file = trace;
            trace = null;
            try { file?.Dispose(); } catch (IOException) { }
            if (traceError) return;
            traceError = true;
            log.LogWarning(Stamp() + " MEMORY_TRACE_UNAVAILABLE " + error.Message);
        }

        private void Quit()
        {
            if (quitting) return;
            quitting = true;
            log.LogInfo(Stamp() + $" MEMORY_MONITOR_END detected={alerted}");
            try { trace?.Dispose(); } catch (IOException error) { DisableTrace(error); }
            process.Dispose();
        }

        private static string Stamp() => DateTime.Now.ToString("[yyyy-MM-dd HH:mm:ss.fff]", CultureInfo.InvariantCulture);
    }
}
