using SHCDESE.API;
using System;
using System.Threading;

namespace UnitLimit
{
    public sealed partial class UnitLimitRuntime
    {
        // UnitLimitPlugin.Awake constructs the runtime, so this is Unity's main thread.
        private readonly int unityThreadId = Thread.CurrentThread.ManagedThreadId;
        // Each shown or hidden message gets a new generation; a timer only hides the message it was started for.
        private int limitMessageGeneration;

        private bool IsUnityThread => Thread.CurrentThread.ManagedThreadId == unityThreadId;

        // Inline on Unity as before. From the simulation (Chores, Extender timers) the work is posted to Unity and
        // dropped there when the mission changed in between.
        private void RunPresentationOnUnity(Action presentation)
        {
            if (IsUnityThread)
            {
                presentation();
                return;
            }

            long? session = Shared.MissionEvents.CurrentContext?.SessionId;
            if (!APIShared.ApiShared.ForMod(UnitLimitPlugin.PluginGuid).Ui.TryPost(() =>
            {
                if (session == Shared.MissionEvents.CurrentContext?.SessionId)
                    presentation();
            }))
            {
                Shared.DebugLogHelper.LogWarningLimited(log, "UnitLimit/UnitLimitRuntime.Notifications/RunPresentationOnUnity",
                    "UnitLimit could not post presentation work to Unity; the update was dropped.");
            }
        }

        private void DisplayLimitNotification(string message)
        {
            SiegeLimitNotification.Hide();
            LimitNotification.Show(message);
            StartLimitMessageTimer();
        }

        private void DisplaySiegeLimitNotification(string message)
        {
            LimitNotification.Hide();
            SiegeLimitNotification.Show(message);
            StartLimitMessageTimer();
        }

        private void StartLimitMessageTimer()
        {
            CancelLimitMessageTimer();
            int generation = Interlocked.Increment(ref limitMessageGeneration);
            limitMessageTimerHandle = GameTimeManagerAPI.Instance.GetTimerEngine().AddDelayedAction(
                LimitMessageDurationMilliseconds,
                () => OnLimitMessageTimerElapsed(generation),
                null);
        }

        // Extender timers run on the simulation loop. A newer message may be shown before the posted hide runs.
        private void OnLimitMessageTimerElapsed(int generation)
        {
            RunPresentationOnUnity(() =>
            {
                if (generation != Volatile.Read(ref limitMessageGeneration))
                    return;

                limitMessageTimerHandle = null;
                LimitNotification.Hide();
                SiegeLimitNotification.Hide();
            });
        }

        private void HideLimitMessage()
        {
            Interlocked.Increment(ref limitMessageGeneration);
            CancelLimitMessageTimer();
            LimitNotification.Hide();
            SiegeLimitNotification.Hide();
        }

        private void CancelLimitMessageTimer()
        {
            if (string.IsNullOrEmpty(limitMessageTimerHandle))
                return;

            try
            {
                GameTimeManagerAPI.Instance.GetTimerEngine().RemoveAction(limitMessageTimerHandle);
            }
            catch (System.Exception ex)
            {
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebug("UnitLimit/UnitLimitRuntime.Notifications/CancelLimitMessageTimer", "Could not cancel limit message timer:", ex.Message);
                }
            }

            limitMessageTimerHandle = null;
        }
    }
}
