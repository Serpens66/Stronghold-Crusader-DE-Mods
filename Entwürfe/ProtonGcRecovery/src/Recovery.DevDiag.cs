using System;
using System.Diagnostics;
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
                new Recovery(Logger).Start();
            }
            catch (Exception error)
            {
                Logger.LogWarning($"{DateTime.UtcNow:O} GC_INITIALIZATION_ERROR phase=platform_or_start {Recovery.ErrorDetails(error)}");
            }
        }
    }

    internal sealed class Recovery
    {
        private readonly ManualLogSource logger;
        private readonly StallDetector detector = new StallDetector(Stopwatch.Frequency);
        private readonly RecoveryEpisode episode = new RecoveryEpisode(Stopwatch.Frequency);
        private readonly long started = Stopwatch.GetTimestamp();
        private long nextSample, nextStatus, previousSample, peakUsed, lastUsed;
        private int samples, eligibleSamples, attempts, recoveries, lastCount, lastIgnoredCount = -1, gaps;
        private bool collecting, monitorFailed, invalidSample, signatureSeen, otherStallSeen;
        private string lastBlockedReason;
        private GarbageCollector.Mode lastMode;
        private GameObject notice;
        private MonoCollector collector;

        internal Recovery(ManualLogSource logger) => this.logger = logger;

        internal void Start()
        {
            Write($"GC_START platform=linux version={Plugin.Version}");
            try { Write($"GC_RUNTIME {WineHost.DescribeRuntime()}"); }
            catch (Exception error) { Write($"GC_RUNTIME_METADATA_UNAVAILABLE {ErrorDetails(error)}", warning: true); }

            string mono;
            try { collector = MonoCollector.Open(out mono); }
            catch (Exception error)
            {
                Write($"GC_INITIALIZATION_ERROR phase=verify_mono monitoring=inactive {ErrorDetails(error)}", warning: true);
                FlushDiskLog();
                return;
            }
            if (collector == null)
            {
                Write($"GC_UNSUPPORTED_MONO monitoring=inactive {mono}", warning: true);
                FlushDiskLog();
                return;
            }

            Write($"GC_READY thresholdMiB=64 windowSeconds=20 {mono}");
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
                var mode = GarbageCollector.GCMode;
                bool enabled = mode == GarbageCollector.Mode.Enabled;
                ObserveCoverage(now, count, used, mode);

                if (enabled && ConfirmProgress(count))
                {
                    recoveries++;
                    Write($"GC_RECOVERED attempt={attempts} count={count} used={used}");
                    if (notice != null) UnityEngine.Object.Destroy(notice);
                }
                else if (episode.TakeWarning(now))
                {
                    Write($"GC_RECOVERY_NOT_CONFIRMED attempt={attempts} count={count} used={used}", warning: true);
                    ShowNotice();
                }

                bool stalled = detector.Observe(now, used, count, enabled);
                if (!stalled)
                {
                    lastBlockedReason = null;
                    return;
                }

                CollectorState state = collector.Read();
                if (!state.HasWrappedThreshold)
                {
                    if (lastIgnoredCount != count)
                    {
                        lastIgnoredCount = count;
                        otherStallSeen = true;
                        Write($"GC_STALL_WITHOUT_WINE_SIGNATURE count={count} used={used} {DescribeState(state)}");
                    }
                    return;
                }

                signatureSeen = true;
                if (!episode.CanAttempt(now))
                {
                    string reason = episode.RetryLimitReached ? "retry_limit" : "cooldown";
                    if (reason != lastBlockedReason)
                    {
                        lastBlockedReason = reason;
                        Write($"GC_WINE_SIGNATURE_RECOVERY_DEFERRED reason={reason} count={count} used={used} {DescribeState(state)}",
                            warning: episode.RetryLimitReached);
                    }
                    return;
                }

                Recover(count, used, state);
            }
            catch (Exception error)
            {
                Application.onBeforeRender -= Sample;
                monitorFailed = true;
                string phase = collecting ? "forced_collection_or_result" : "sample_or_evidence";
                Write($"GC_MONITOR_ERROR phase={phase} monitoring=stopped {Summary(now)} {ErrorDetails(error)}", warning: true);
                FlushDiskLog();
                if (collecting || episode.InProgress) ShowNotice();
            }
        }

        private void ObserveCoverage(long now, int count, long used, GarbageCollector.Mode mode)
        {
            if (samples == 0)
                Write($"GC_SAMPLING count={count} used={used} mode={mode}");
            else
            {
                if (mode != lastMode) Write($"GC_MODE_CHANGED before={lastMode} after={mode} count={count} used={used}");
                long gapSeconds = (now - previousSample) / Stopwatch.Frequency;
                if (gapSeconds > 10)
                {
                    gaps++;
                    if (gaps == 1 || now >= nextStatus) Write($"GC_SAMPLING_GAP seconds={gapSeconds} gaps={gaps}", warning: true);
                }
            }

            bool invalid = count < 0 || used <= 0;
            if (invalid != invalidSample)
                Write($"GC_SAMPLE_STATUS valid={!invalid} count={count} used={used}", warning: invalid);
            invalidSample = invalid;
            if (!invalid && mode == GarbageCollector.Mode.Enabled) eligibleSamples++;
            samples++;
            lastCount = count;
            lastUsed = used;
            lastMode = mode;
            previousSample = now;
            peakUsed = Math.Max(peakUsed, used);

            if (now < nextStatus) return;
            nextStatus = now + 60 * Stopwatch.Frequency;
            Write($"GC_STATUS {Summary(now)}");
        }

        private bool ConfirmProgress(int count)
        {
            if (!episode.HasLaterCollection(count)) return false;
            CollectorState state = collector.Read();
            return GC.CollectionCount(0) == count && episode.ConfirmProgress(count, state);
        }

        private void Recover(int count, long used, CollectorState state)
        {
            Write($"GC_WINE_SIGNATURE nextAttempt={attempts + 1} count={count} used={used} {DescribeState(state)}");
            Write($"GC_FORCE_BEGIN attempt={attempts + 1} count={count} used={used}");
            FlushDiskLog();
            // A collection on another thread can finish while we read the fields or write the log.
            var mode = GarbageCollector.GCMode;
            int currentCount = GC.CollectionCount(0);
            if (mode != GarbageCollector.Mode.Enabled || currentCount != count)
            {
                Write($"GC_FORCE_SKIPPED reason=mode_or_count_changed mode={mode} expectedCount={count} count={currentCount}");
                return;
            }
            CollectorState currentState = collector.Read();
            currentCount = GC.CollectionCount(0);
            if (!currentState.HasWrappedThreshold || currentCount != count)
            {
                Write($"GC_FORCE_SKIPPED reason=signature_or_count_changed expectedCount={count} count={currentCount} {DescribeState(currentState)}");
                return;
            }

            attempts++;
            collecting = true;
            long start = Stopwatch.GetTimestamp();
            GC.Collect();
            long completed = Stopwatch.GetTimestamp();
            int postCollectionCount = GC.CollectionCount(0);
            long after = Profiler.GetMonoUsedSizeLong();
            episode.CompleteAttempt(completed, postCollectionCount);
            collecting = false;
            detector.Observe(completed, after, postCollectionCount, enabled: false);
            Write($"GC_FORCED attempt={attempts} before={count} after={postCollectionCount} usedBefore={used} usedAfter={after} " +
                $"durationMs={(completed - start) * 1000 / Stopwatch.Frequency}");
            FlushDiskLog();
        }

        private void ShowNotice()
        {
            if (notice != null) return;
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
                if (label.font == null) throw new InvalidOperationException("Unity's built-in Arial.ttf was unavailable.");
                label.fontSize = 20;
                label.color = Color.white;
                label.alignment = TextAnchor.MiddleCenter;
                label.raycastTarget = false;
                label.text = "Speicherbereinigung weiterhin unsicher. Bitte beende das Spiel normal.";
            }
            catch (Exception error)
            {
                if (notice != null) UnityEngine.Object.Destroy(notice);
                Write($"GC_NOTICE_UNAVAILABLE {ErrorDetails(error)}", warning: true);
            }
        }

        private void Quit()
        {
            Application.onBeforeRender -= Sample;
            Application.quitting -= Quit;
            Write($"GC_END {Summary(Stopwatch.GetTimestamp())}");
            FlushDiskLog();
        }

        private string Summary(long now)
        {
            string result = ClassifyRun(monitorFailed, signatureSeen, otherStallSeen, eligibleSamples);
            long sinceSample = samples == 0 ? -1 : (now - previousSample) / Stopwatch.Frequency;
            return $"result={result} monitorFailed={monitorFailed} uptimeSeconds={(now - started) / Stopwatch.Frequency} lastSampleAgeSeconds={sinceSample} " +
                $"samples={samples} eligibleSamples={eligibleSamples} gaps={gaps} mode={lastMode} count={lastCount} " +
                $"used={lastUsed} peakUsed={peakUsed} attempts={attempts} recovered={recoveries} recoveryPending={collecting || episode.InProgress}";
        }

        internal static string ClassifyRun(bool monitorFailed, bool signatureSeen, bool otherStallSeen, int eligibleSamples)
        {
            if (signatureSeen) return "wine_signature_seen";
            if (monitorFailed) return "monitor_failed";
            if (otherStallSeen) return "stall_without_wine_signature";
            return eligibleSamples > 0 ? "not_observed" : "no_eligible_samples";
        }

        private static string DescribeState(CollectorState state) =>
            $"stack={state.StackBytes} threshold={state.Threshold} disabled={state.Disabled} automaticDisabled={state.AutomaticDisabled}";

        internal static string ErrorDetails(Exception error)
        {
            string text = error.ToString().Replace("\r", "").Replace("\n", " | ");
            return text.Length <= 2400 ? text : text.Substring(0, 2400) + " [truncated]";
        }

        private void Write(string message, bool warning = false)
        {
            string line = $"{DateTime.UtcNow:O} {message}";
            if (warning) logger.LogWarning(line);
            else logger.LogInfo(line);
        }

        private void FlushDiskLog()
        {
            try
            {
                foreach (var listener in BepInEx.Logging.Logger.Listeners)
                    if (listener is DiskLogListener disk) disk.LogWriter?.Flush();
            }
            catch (Exception error)
            {
                Write($"GC_LOG_FLUSH_ERROR {ErrorDetails(error)}", warning: true);
            }
        }
    }
}
