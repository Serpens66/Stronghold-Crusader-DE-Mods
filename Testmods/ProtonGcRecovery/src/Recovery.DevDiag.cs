using System;
using System.Diagnostics;
using System.IO;
using BepInEx;
using BepInEx.Logging;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Scripting;
using UnityEngine.UI;

namespace ProtonGcRecovery
{
    public sealed partial class Plugin
    {
        partial void StartRecovery()
        {
            try
            {
                if (!WineHost.IsLinux()) return;
                Shared.DevDiag.Attach(Logger);
                var collector = MonoCollector.Open();
                if (collector == null)
                {
                    Logger.LogWarning($"{DateTime.UtcNow:O} GC_UNSUPPORTED_MONO");
                    return;
                }
                new Recovery(collector, Logger).Start();
            }
            catch (Exception error)
            {
                Logger.LogWarning($"{DateTime.UtcNow:O} GC_INITIALIZATION_ERROR {error.GetType().Name}");
            }
        }
    }

    internal sealed class Recovery
    {
        private readonly MonoCollector collector;
        private readonly ManualLogSource logger;
        private readonly StallDetector detector = new StallDetector(Stopwatch.Frequency);
        private readonly string path = Path.Combine(Paths.BepInExRootPath, "ProtonGcRecovery.log");
        private long nextSample, nextAttempt, confirmationDeadline;
        private int samples, attempts, recoveries, postCollectionCount, lastIgnoredCount = -1;
        private bool awaitingAutomatic, failureReported, logUnavailable;
        private GameObject notice;

        internal Recovery(MonoCollector collector, ManualLogSource logger)
        {
            this.collector = collector;
            this.logger = logger;
        }

        internal void Start()
        {
            Write("GC_READY platform=linux thresholdMiB=64 windowSeconds=20", fresh: true);
            // These process-lived Unity events survive destruction of the BepInEx startup object.
            Application.onBeforeRender += Sample;
            Application.quitting += Quit;
        }

        private void Sample()
        {
            long now = Stopwatch.GetTimestamp();
            if (now < nextSample) return;
            nextSample = now + 5 * Stopwatch.Frequency;
            try
            {
                int count = GC.CollectionCount(0);
                long used = Profiler.GetMonoUsedSizeLong();
                bool enabled = GarbageCollector.GCMode == GarbageCollector.Mode.Enabled;
                if (samples++ == 0) Write($"GC_SAMPLING count={count} used={used} enabled={enabled}");

                if (awaitingAutomatic)
                {
                    if (enabled && count != postCollectionCount)
                    {
                        awaitingAutomatic = false;
                        recoveries++;
                        Write($"GC_RECOVERED attempt={attempts} count={count} used={used}");
                        if (notice != null) UnityEngine.Object.Destroy(notice);
                    }
                    else if (!failureReported && now >= confirmationDeadline)
                    {
                        failureReported = true;
                        Write($"GC_RECOVERY_NOT_CONFIRMED attempt={attempts} count={count} used={used}", warning: true);
                        ShowNotice();
                    }
                }

                bool stalled = detector.Observe(now, used, count, enabled);
                if (!stalled || awaitingAutomatic || now < nextAttempt) return;

                CollectorState state = collector.Read();
                if (!state.HasWrappedThreshold)
                {
                    if (lastIgnoredCount != count)
                    {
                        lastIgnoredCount = count;
                        Write($"GC_STALL_WITHOUT_WINE_SIGNATURE count={count} used={used} stack={state.StackBytes} threshold={state.Threshold}");
                    }
                    return;
                }

                Recover(count, used, state);
            }
            catch (Exception error)
            {
                Application.onBeforeRender -= Sample;
                Write($"GC_MONITOR_ERROR {error.GetType().Name}", warning: true);
                if (attempts > recoveries) ShowNotice();
            }
        }

        private void Recover(int count, long used, CollectorState state)
        {
            Write($"GC_WINE_SIGNATURE count={count} used={used} stack={state.StackBytes} threshold={state.Threshold}");
            // A collection on another thread can finish while we read the fields or write the log.
            if (GarbageCollector.GCMode != GarbageCollector.Mode.Enabled || GC.CollectionCount(0) != count ||
                !collector.Read().HasWrappedThreshold || GC.CollectionCount(0) != count)
                return;

            attempts++;
            long start = Stopwatch.GetTimestamp();
            GC.Collect();
            long completed = Stopwatch.GetTimestamp();
            postCollectionCount = GC.CollectionCount(0);
            long after = Profiler.GetMonoUsedSizeLong();
            awaitingAutomatic = true;
            failureReported = false;
            confirmationDeadline = completed + 30 * Stopwatch.Frequency;
            nextAttempt = completed + 60 * Stopwatch.Frequency;
            detector.Observe(completed, after, postCollectionCount, enabled: false);
            Write($"GC_FORCED attempt={attempts} before={count} after={postCollectionCount} usedBefore={used} usedAfter={after} " +
                $"durationMs={(completed - start) * 1000 / Stopwatch.Frequency}");
        }

        private void ShowNotice()
        {
            try
            {
                notice = new GameObject("Proton GC Recovery", typeof(Canvas));
                var canvas = notice.GetComponent<Canvas>();
                canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                canvas.sortingOrder = short.MaxValue;
                var panel = new GameObject("GC recovery notice", typeof(RectTransform), typeof(Image));
                panel.transform.SetParent(notice.transform, false);
                var bounds = panel.GetComponent<RectTransform>();
                bounds.anchorMin = new Vector2(0.20f, 1);
                bounds.anchorMax = new Vector2(0.80f, 1);
                bounds.pivot = new Vector2(0.5f, 1);
                bounds.anchoredPosition = new Vector2(0, -38);
                bounds.sizeDelta = new Vector2(0, 76);
                var background = panel.GetComponent<Image>();
                background.color = new Color(0.14f, 0.04f, 0.03f, 0.96f);
                background.raycastTarget = false;
                var label = new GameObject("Message", typeof(Text)).GetComponent<Text>();
                label.transform.SetParent(panel.transform, false);
                label.rectTransform.anchorMin = Vector2.zero;
                label.rectTransform.anchorMax = Vector2.one;
                label.rectTransform.offsetMin = new Vector2(8, 6);
                label.rectTransform.offsetMax = new Vector2(-8, -6);
                label.font = Resources.GetBuiltinResource<Font>("Arial.ttf");
                label.fontSize = 20;
                label.color = Color.white;
                label.alignment = TextAnchor.MiddleCenter;
                label.raycastTarget = false;
                label.text = "Speicherbereinigung weiterhin unsicher. Bitte beende das Spiel normal.";
            }
            catch (Exception error)
            {
                if (notice != null) UnityEngine.Object.Destroy(notice);
                Write($"GC_NOTICE_UNAVAILABLE {error.GetType().Name}", warning: true);
            }
        }

        private void Quit()
        {
            Application.onBeforeRender -= Sample;
            Application.quitting -= Quit;
            Write($"GC_END samples={samples} attempts={attempts} recovered={recoveries}");
        }

        private void Write(string message, bool warning = false, bool fresh = false)
        {
            string line = $"{DateTime.UtcNow:O} {message}";
            if (warning) logger.LogWarning(line);
            else logger.LogInfo(line);
            if (logUnavailable) return;
            try
            {
                // Event-only journal. Reset on a new run, or at 32 KiB during a very long run.
                if (fresh || (File.Exists(path) && new FileInfo(path).Length >= 32768))
                    File.WriteAllText(path, line + Environment.NewLine);
                else
                    File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (IOException error) { DisableFileLog(error); }
            catch (UnauthorizedAccessException error) { DisableFileLog(error); }
        }

        private void DisableFileLog(Exception error)
        {
            logUnavailable = true;
            logger.LogWarning($"{DateTime.UtcNow:O} GC_FILE_LOG_UNAVAILABLE {error.GetType().Name}");
        }
    }
}
