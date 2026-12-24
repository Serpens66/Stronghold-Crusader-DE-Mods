// Feature: Protect loaded borderless display settings during startup and focus changes without permanent frame polling.
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using System;
using System.Diagnostics;
using System.Reflection;
using UnityEngine;

namespace BugfixesAndQoL
{
    internal sealed class DisplayResolutionPersistenceHook : IDisposable
    {
        private const long RecoveryTimeoutMilliseconds = 5000;

        private delegate void LoadSettingsDelegate();
        private delegate void SaveSettingsDelegate(bool onlyWhenAlreadyExists);
        private delegate void OptionsButtonDelegate(HUD_Options self, int parameter);

        private readonly ManualLogSource log;
        private readonly BugfixesAndQoLViewModel settings;
        private readonly DisplayResolutionFocusState state = new DisplayResolutionFocusState();
        private Hook loadSettingsHook;
        private Hook saveSettingsHook;
        private Hook optionsButtonHook;
        private LoadSettingsDelegate loadSettingsOriginal;
        private SaveSettingsDelegate saveSettingsOriginal;
        private OptionsButtonDelegate optionsButtonOriginal;
        private long recoveryStartedTimestamp;
        private APIShared.Presentation.IUiFrameWorkRegistration recoveryWork;
        private int lastRecoveryFrame = -1;
        private int manualApplyDepth;
        private bool settingsLoaded;
        private bool focusRecoveryPending, startupPending, requested, matchedOnce, retried;
        private Resolution requestDesktop;
        private bool interceptedSaveLogged;
        private bool failureLogged;
        private bool disposed;

        public DisplayResolutionPersistenceHook(
            ManualLogSource log,
            BugfixesAndQoLViewModel settings)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));

            try
            {
                if (!APIShared.ApiShared.ForMod(BugfixesAndQoLPlugin.PluginGuid).Ui.TryRegisterBeforeRender(
                    "display-resolution-recovery", ObserveRecoveryBeforeRender, out recoveryWork, out string reason, 100))
                    throw new InvalidOperationException("Display recovery scheduling unavailable: " + reason);
                loadSettingsHook = new Hook(
                    FindMethod(typeof(ConfigSettings), nameof(ConfigSettings.LoadSettings), true, Type.EmptyTypes),
                    (LoadSettingsDelegate)LoadSettingsHook);
                loadSettingsOriginal = loadSettingsHook.GenerateTrampoline<LoadSettingsDelegate>();
                saveSettingsHook = new Hook(
                    FindMethod(typeof(ConfigSettings), nameof(ConfigSettings.SaveSettings), true, new[] { typeof(bool) }),
                    (SaveSettingsDelegate)SaveSettingsHook);
                saveSettingsOriginal = saveSettingsHook.GenerateTrampoline<SaveSettingsDelegate>();
                optionsButtonHook = new Hook(
                    FindMethod(typeof(HUD_Options), nameof(HUD_Options.ButtonClicked), false, new[] { typeof(int) }),
                    (OptionsButtonDelegate)OptionsButtonHook);
                optionsButtonOriginal = optionsButtonHook.GenerateTrampoline<OptionsButtonDelegate>();
                settings.SettingChanged += OnSettingChanged;
                Application.focusChanged += OnFocusChanged;
            }
            catch
            {
                Dispose();
                throw;
            }

        }

        public void Dispose()
        {
            if (disposed)
                return;

            disposed = true;
            StopRecoveryObservation();
            settings.SettingChanged -= OnSettingChanged;
            Application.focusChanged -= OnFocusChanged;
            UndoAndDispose(ref optionsButtonHook);
            UndoAndDispose(ref saveSettingsHook);
            UndoAndDispose(ref loadSettingsHook);
            state.Cancel();
        }

        private void LoadSettingsHook()
        {
            // Vanilla owns loading and must run exactly once.
            loadSettingsOriginal();

            try
            {
                // A deliberate reload supersedes any snapshot from an earlier load in the same process.
                CancelProtection();
                settingsLoaded = true;
                if (!Application.isFocused)
                {
                    focusRecoveryPending = true;
                    state.OnFocusLost();
                }

                TryArmProtection();
                if (state.IsArmed && Application.isFocused)
                {
                    startupPending = true;
                    recoveryWork.SetContinuous(true);
                }
            }
            catch (Exception ex)
            {
                LogFailureOnce("after settings load", ex);
            }
        }

        private void SaveSettingsHook(bool onlyWhenAlreadyExists)
        {
            try
            {
                DisplaySettingsSnapshot current = CaptureSettings();
                if (state.TryProtectSave(
                        current,
                        IsEnabled,
                        manualApplyDepth > 0,
                        out DisplaySettingsSnapshot protectedSettings))
                {
                    bool changed = !SettingsEqual(current, protectedSettings);
                    RestoreSettings(protectedSettings);
                    if (changed)
                    {
                        if (!interceptedSaveLogged)
                        {
                            interceptedSaveLogged = true;
                            Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/DisplayResolutionPersistenceHook/SaveSettingsHook", "Bugfixes and QoL prevented an automatic borderless resolution change " +
                                $"from reaching settings.cfg: observed={current}, protected={protectedSettings}, " +
                                $"focused={Application.isFocused}.");
                        }

                        // Focused startup changes have no later focus event, so this Save is the recovery trigger.
                        if (Application.isFocused)
                            RecoverProtectedTarget("automatic change detected before settings save");
                    }
                }
                else if (!IsEnabled && state.IsArmed)
                {
                    CancelProtection();
                }
            }
            catch (Exception ex)
            {
                LogFailureOnce("before settings save", ex);
            }

            // Diagnostics and protection must never suppress Vanilla persistence.
            saveSettingsOriginal(onlyWhenAlreadyExists);
        }

        private void OptionsButtonHook(HUD_Options self, int parameter)
        {
            if (parameter != -2)
            {
                optionsButtonOriginal(self, parameter);
                return;
            }

            manualApplyDepth++;
            try
            {
                if (state.IsArmed)
                    CancelProtection();

                // The user's Apply action remains entirely authoritative.
                optionsButtonOriginal(self, parameter);
            }
            finally
            {
                manualApplyDepth--;
            }
        }

        private void OnSettingChanged(string propertyName)
        {
            if (propertyName != nameof(BugfixesAndQoLViewModel.PreserveDisplayResolution) &&
                propertyName != nameof(BugfixesAndQoLViewModel.EnableClientFeatures))
                return;

            try
            {
                if (!IsEnabled)
                {
                    CancelProtection();
                    return;
                }

                if (settingsLoaded)
                    TryArmProtection();
            }
            catch (Exception ex)
            {
                LogFailureOnce("while applying the feature setting", ex);
                CancelProtection();
            }
        }

        private void OnFocusChanged(bool focused)
        {
            try
            {
                if (!focused)
                {
                    StopRecoveryObservation();
                    requested = false;
                    focusRecoveryPending = true;
                    state.OnFocusLost();
                    TryArmProtection();
                    return;
                }

                // Unity can emit an initial focused=true notification without a preceding loss.
                if (!focusRecoveryPending)
                    return;

                focusRecoveryPending = false;
                RecoverAfterFocusGain();
            }
            catch (Exception ex)
            {
                LogFailureOnce($"on focus changed to {focused}", ex);
                CancelProtection();
            }
        }

        private void TryArmProtection()
        {
            if (!settingsLoaded || !IsEnabled)
                return;

            DisplaySettingsSnapshot snapshot = CaptureSettings();
            if (!state.TryArm(snapshot, enabled: true))
                return;

            interceptedSaveLogged = false;
        }

        private void RecoverAfterFocusGain()
        {
            RecoverProtectedTarget("focus regained");
        }

        private void RecoverProtectedTarget(string reason)
        {
            if (!state.IsArmed || requested || state.IsRecoveryActive)
                return;

            if (!IsEnabled)
            {
                CancelProtection();
                return;
            }

            DisplaySettingsSnapshot target = state.Snapshot;
            RestoreSettings(target);
            startupPending = false;
            if (Screen.fullScreenMode != FullScreenMode.FullScreenWindow)
            {
                StopRecoveryObservation();
                return;
            }
            bool matches = ResolutionMatches(target);
            DisplayRecoveryAction action = state.OnFocusGained(enabled: true, matches);
            if (action == DisplayRecoveryAction.Completed)
            {
                StopRecoveryObservation();
                return;
            }

            if (action != DisplayRecoveryAction.ApplyTarget)
                return;

            // Screen.resolutions constrains ExclusiveFullScreen, not Borderless render dimensions.
            // Keep the loaded target even when the monitor's mode list omits it; verify the actual result below.
            requested = true;
            matchedOnce = retried = false;
            requestDesktop = Screen.currentResolution;
            recoveryStartedTimestamp = Stopwatch.GetTimestamp();
            RequestResolution(target);
            lastRecoveryFrame = -1;
            recoveryWork.SetContinuous(true);
            Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/DisplayResolutionPersistenceHook/RecoverProtectedTarget", $"Bugfixes and QoL requested borderless resolution recovery ({reason}): " +
                $"target={target}, observedAtRequest={DescribeActual()}; request issued, application not yet confirmed.");
        }

        private static void RequestResolution(DisplaySettingsSnapshot target) =>
            Screen.SetResolution(target.FullscreenWidth, target.FullscreenHeight,
                FullScreenMode.FullScreenWindow, System.Math.Max(0, target.FullscreenRefresh));

        private void ObserveRecoveryBeforeRender()
        {
            if (lastRecoveryFrame == Time.frameCount)
                return;

            lastRecoveryFrame = Time.frameCount;
            try
            {
                if (startupPending)
                {
                    if (Application.isFocused) RecoverProtectedTarget("first render");
                    else OnFocusChanged(false);
                    return;
                }
                long elapsed = ElapsedMilliseconds(
                    recoveryStartedTimestamp,
                    Stopwatch.GetTimestamp());
                bool focused = Application.isFocused;
                bool matches = state.IsArmed && ResolutionMatches(state.Snapshot);
                Resolution desktop = Screen.currentResolution;
                if (Screen.fullScreenMode != FullScreenMode.FullScreenWindow ||
                    desktop.width != requestDesktop.width || desktop.height != requestDesktop.height ||
                    desktop.refreshRate != requestDesktop.refreshRate)
                {
                    state.OnFocusLost();
                    StopRecoveryObservation();
                    Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/display-context",
                        $"Display context changed, stopping recovery. target={state.Snapshot}, actual={DescribeActual()}, focused={focused}");
                    return;
                }
                if (matchedOnce && !matches && !retried && IsEnabled && focused && elapsed < RecoveryTimeoutMilliseconds)
                {
                    retried = true;
                    RequestResolution(state.Snapshot);
                }
                matchedOnce |= matches;
                DisplayRecoveryAction action = state.ObserveRecovery(
                    IsEnabled,
                    focused,
                    matches,
                    elapsed >= RecoveryTimeoutMilliseconds);

                if (!state.IsRecoveryActive)
                    StopRecoveryObservation();

                if (action == DisplayRecoveryAction.Completed)
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        Shared.DebugLogHelper.LogDebugLimited(log, "BugfixesAndQoL/DisplayResolutionPersistenceHook/ObserveRecoveryBeforeRender.confirmed-borderless-resolution-recovery", $"Bugfixes and QoL confirmed borderless resolution recovery after two rendered frames: actual={DescribeActual()}.");
                }
                else if (action == DisplayRecoveryAction.TimedOut)
                {
                    Shared.DebugLogHelper.LogWarningLimited(log, "BugfixesAndQoL/DisplayResolutionPersistenceHook/ObserveRecoveryBeforeRender.stopped-temporary-resolution-verification", $"Bugfixes and QoL stopped temporary resolution verification after {RecoveryTimeoutMilliseconds} ms; " +
                        $"target={state.Snapshot}, elapsedMs={elapsed}, focused={focused}; " +
                        $"save protection remains armed for the next focus gain. actual={DescribeActual()}; saved target retained, underlying display rejection cause unknown.");
                }
            }
            catch (Exception ex)
            {
                StopRecoveryObservation();
                LogFailureOnce("during temporary recovery verification", ex);
            }
        }

        private void CancelProtection()
        {
            StopRecoveryObservation();
            requested = false;
            focusRecoveryPending = false;
            state.Cancel();
        }

        private void StopRecoveryObservation()
        {
            startupPending = false;
            recoveryWork?.SetContinuous(false);
            recoveryWork?.CancelPending();
            recoveryStartedTimestamp = 0;
            lastRecoveryFrame = -1;
        }

        private static DisplaySettingsSnapshot CaptureSettings()
        {
            return new DisplaySettingsSnapshot(
                ConfigSettings.Settings_LastWindowWidth,
                ConfigSettings.Settings_LastWindowHeight,
                ConfigSettings.Settings_LastFullscreenWidth,
                ConfigSettings.Settings_LastFullscreenHeight,
                ConfigSettings.Settings_LastFullscreenRefresh,
                ConfigSettings.Settings_LastFullscreenType);
        }

        private static void RestoreSettings(DisplaySettingsSnapshot snapshot)
        {
            ConfigSettings.Settings_LastWindowWidth = snapshot.WindowWidth;
            ConfigSettings.Settings_LastWindowHeight = snapshot.WindowHeight;
            ConfigSettings.Settings_LastFullscreenWidth = snapshot.FullscreenWidth;
            ConfigSettings.Settings_LastFullscreenHeight = snapshot.FullscreenHeight;
            ConfigSettings.Settings_LastFullscreenRefresh = snapshot.FullscreenRefresh;
            ConfigSettings.Settings_LastFullscreenType = snapshot.FullscreenType;
        }

        private static bool SettingsEqual(
            DisplaySettingsSnapshot left,
            DisplaySettingsSnapshot right)
        {
            return
                left.WindowWidth == right.WindowWidth &&
                left.WindowHeight == right.WindowHeight &&
                left.FullscreenWidth == right.FullscreenWidth &&
                left.FullscreenHeight == right.FullscreenHeight &&
                left.FullscreenRefresh == right.FullscreenRefresh &&
                left.FullscreenType == right.FullscreenType;
        }

        private static bool ResolutionMatches(DisplaySettingsSnapshot target)
        {
            return
                Screen.fullScreenMode == FullScreenMode.FullScreenWindow &&
                Screen.width == target.FullscreenWidth &&
                Screen.height == target.FullscreenHeight;
        }

        private bool IsEnabled =>
            settings.EnableClientFeatures && settings.PreserveDisplayResolution;

        private static long ElapsedMilliseconds(long start, long end)
        {
            return (end - start) * 1000L / Stopwatch.Frequency;
        }

        private static string DescribeActual()
        {
            return
                $"{Screen.width}x{Screen.height}@{Screen.currentResolution.refreshRate}Hz/" +
                Screen.fullScreenMode + $", desktop={Screen.currentResolution.width}x{Screen.currentResolution.height}, focused={Application.isFocused}";
        }

        private void LogFailureOnce(string phase, Exception ex)
        {
            if (failureLogged)
                return;

            failureLogged = true;
            Shared.DebugLogHelper.LogErrorLimited(log, "BugfixesAndQoL/DisplayResolutionPersistenceHook/LogFailureOnce", $"Bugfixes and QoL display-resolution protection failed {phase}; Vanilla remains active: {ex}");
        }

        private static MethodInfo FindMethod(
            Type type,
            string name,
            bool isStatic,
            Type[] parameterTypes)
        {
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                (isStatic ? BindingFlags.Static : BindingFlags.Instance);
            MethodInfo method = type.GetMethod(name, flags, null, parameterTypes, null);
            if (method == null || method.ReturnType != typeof(void))
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static void UndoAndDispose(ref Hook hook)
        {
            hook?.Undo();
            hook?.Dispose();
            hook = null;
        }
    }
}
