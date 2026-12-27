using BepInEx.Configuration;
using BepInEx.Logging;
using CrusaderDE;
using MonoMod.RuntimeDetour;
using R3;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.Backends.NativeX64;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.API.LowLevel;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Input;
using SHCDESE.EventAPI.Network;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class FormationRuntime
    {
        private int EngineRunHook(Func<bool, int> engineRunOriginal, bool mpFrameSkip)
        {
            if (!startupConfirmed && initialized && HasValidMap())
            {
                startupConfirmed = true;
                {
                    if (Shared.DebugLogHelper.DiagnosticsEnabled)
                        LogDebugNoThrow("FORMATION_RUNTIME_AFTER_STARTUP_CLEANUP: persistent EngineInterface.run callback reached.");
                }
            }
            if (!LocalInputEnabled)
            {
                try
                {
                    if (!Enabled) ResetTransientState();
                    else AbortDrag("local-input-disabled");
                }
                catch (Exception ex) { FailOpen("disabled-reset", ex); }
                // The run marker does not depend on the formation options.
                SimulationRunScope.Enter();
                try { return engineRunOriginal(mpFrameSkip); }
                finally { SimulationRunScope.Exit(); }
            }

            bool originalEntered = false;
            FormationMouseState inputState = default;
            ActiveDrag state = null;
            try
            {
                AgeReleaseConsumptionWatch();
                EditorDirector director = EditorDirector.instance;
                if (director == null)
                    return RunOriginalOnce(engineRunOriginal, mpFrameSkip, ref originalEntered);

                lock (stateSync)
                    state = drag;
                if (state == null && System.Threading.Volatile.Read(ref pendingStart) != null)
                    state = TryCompletePendingStart();
                if (state == null)
                    return RunOriginalOnce(engineRunOriginal, mpFrameSkip, ref originalEntered);

                FormationReleaseDisposition disposition;
                FormationOrderPacket packet;
                FormationSpeechRequest speechRequest;
                lock (speechEngineLock)
                {
                    inputState = CaptureMouseState(director);
                    disposition = PrepareFormationRelease(state, inputState, out packet, out speechRequest);
                }
                if (disposition == FormationReleaseDisposition.Deferred)
                    return RunOriginalWithDeferredRelease(state, director, inputState, engineRunOriginal, mpFrameSkip, ref originalEntered);
                if (disposition == FormationReleaseDisposition.Cancelled)
                {
                    ConsumeGestureRelease(state, director, 0);
                    QueueSpeech(null);
                    ClearPreview();
                    lock (stateSync) inputFailures.RecordSuccess(inputAttempt);
                    return RunOriginalOnce(engineRunOriginal, mpFrameSkip, ref originalEntered);
                }
                if (disposition != FormationReleaseDisposition.Accepted)
                    return RunOriginalOnce(engineRunOriginal, mpFrameSkip, ref originalEntered);
                return RunOriginalAfterReleaseConsumed(state, director, engineRunOriginal, mpFrameSkip,
                    packet, inputState, speechRequest, ref originalEntered);
            }
            catch (Exception exception)
            {
                // Once claimed, even a presentation/dispatch exception must not hand
                // this release back to Vanilla at the current mouse position.
                if (!originalEntered && state?.ReleaseGate.VanillaReleaseClaimed == true)
                {
                    try { ConsumeGestureRelease(state, EditorDirector.instance, 0); } catch { }
                    try { QueueSpeech(null); } catch { }
                }
                FailOpen("engine-run", exception);
                if (originalEntered)
                    throw;
                return RunOriginalOnce(engineRunOriginal, mpFrameSkip, ref originalEntered);
            }
        }

        private enum FormationReleaseDisposition { Vanilla, Deferred, Cancelled, Accepted }

        // Caller holds the engine lock; do not run the native frame while preparing.
        private FormationReleaseDisposition PrepareFormationRelease(ActiveDrag state,
            FormationMouseState input, out FormationOrderPacket packet, out FormationSpeechRequest speech)
        {
            packet = null; speech = null;
            bool validContext = ValidateActiveDrag(state);
            if (!validContext && (state.MapEpoch != commandRuntime.mapEpoch || !HasValidMap()))
            {
                AbortDrag("release-context-changed");
                return FormationReleaseDisposition.Vanilla;
            }
            var commandRejection = EvaluateCommandMode();
            if (commandRejection != APIShared.Internal.GroundMovePreviewRejection.None)
            {
                AbortCommandMode("engine-release-command", commandRejection);
                return FormationReleaseDisposition.Vanilla;
            }
            if (!validContext ||
                EvaluateFormationTargetBounds(state.Target) != APIShared.Internal.GroundMovePreviewRejection.None)
            {
                AbortDrag("release-context-changed");
                return FormationReleaseDisposition.Vanilla;
            }
            GestureSelectionState selection = RefreshGestureSelection(state);
            if (selection == GestureSelectionState.Changed)
            {
                AbortDrag("release-selection-changed");
                return FormationReleaseDisposition.Vanilla;
            }
            if (!FormationReleaseStateModel.HasCommandRelease(input, state.CommandButton))
                return FormationReleaseDisposition.Vanilla;
            if (selection == GestureSelectionState.Unavailable)
            {
                if (state.Authorization.IsConfirmed || (state.Geometry.ExplicitDirection && state.Authorization.OwnsGroundGesture))
                {
                    lock (stateSync)
                    {
                        state.ReleaseGate.ObserveInputRelease(); // Freeze controls even without a managed KeyUp.
                        state.ReleaseDeferred = true;
                    }
                    return FormationReleaseDisposition.Deferred;
                }
                AbortDrag("release-unavailable-unclassified");
                return FormationReleaseDisposition.Vanilla;
            }
            bool cancelled = selection == GestureSelectionState.Empty || !state.Authorization.IsConfirmed;
            if (cancelled && selection != GestureSelectionState.Empty &&
                (!state.Geometry.ExplicitDirection || !state.Authorization.OwnsGroundGesture))
            {
                AbortDrag("release-unclassified");
                return FormationReleaseDisposition.Vanilla;
            }
            lock (stateSync)
            {
                if (!ReferenceEquals(drag, state) || !state.ReleaseGate.TryClaimVanillaRelease(input))
                    return FormationReleaseDisposition.Vanilla;
                drag = null;
                state.ReleaseDeferred = false;
                RefreshNativeObserverDemand();
            }
            if (cancelled) return FormationReleaseDisposition.Cancelled;
            // The identity snapshot and packet are captured under the same engine lock.
            if (EvaluateCommandMode() != APIShared.Internal.GroundMovePreviewRejection.None ||
                !TryCreatePacket(state, out packet) || !ConfirmReleaseGroup(state, packet))
            {
                ReportFormationReleaseFailure(state, packet?.OperationId ?? 0, "packet-creation-failed");
                return FormationReleaseDisposition.Cancelled;
            }
            speech = CaptureSpeech(state, (TribeMoveType)packet.MoveType);
            if (TryDispatch(packet, out string rejection) == DispatchDisposition.Accepted)
                return FormationReleaseDisposition.Accepted;
            LogDispatchRejected(state, packet, rejection);
            // Ownership is already established; a technical rejection cannot retarget the release.
            return FormationReleaseDisposition.Cancelled;
        }

        private void LogDispatchRejected(ActiveDrag state, FormationOrderPacket packet, string rejection)
        {
            ReportFormationReleaseFailure(state, packet.OperationId, rejection);
        }

        private void ConsumeGestureRelease(ActiveDrag state, EditorDirector director, int operationId)
        {
            if (director == null) throw new InvalidOperationException("EditorDirector disappeared during release.");
            // Unity can already have published an independent click on the other button.
            // Never write a snapshot back over that newer input.
            if (state.CommandButton == 0)
                director.clearMouseStateForEngine();
            else
            {
                rightMouseUpField.SetValue(director, false);
                rightMouseDownField.SetValue(director, false);
            }
            BeginReleaseSupport(state, operationId);
        }

        private int RunOriginalWithDeferredRelease(ActiveDrag state, EditorDirector director, FormationMouseState input,
            Func<bool, int> engineRunOriginal, bool mpFrameSkip, ref bool originalEntered)
        {
            long deferredAttempt = inputAttempt;
            ApplyMouseState(director, FormationReleaseStateModel.Consume());
            try { return RunOriginalOnce(engineRunOriginal, mpFrameSkip, ref originalEntered); }
            finally
            {
                // No command accepted: retry this edge only while the same gesture
                // still owns it. An abort/new press during the native run must not revive it.
                lock (stateSync)
                {
                    if (state.ReleasePassThrough)
                    {
                        if (inputAttempt == deferredAttempt && drag == null && pendingStart == null &&
                            LocalInputEnabled && state.MapEpoch == commandRuntime.mapEpoch && HasValidMap())
                            ApplyMouseState(director, FormationReleaseStateModel.RestoreDeferredForVanilla(
                                CaptureMouseState(director), input, state.CommandButton));
                        state.ReleaseDeferred = false;
                    }
                    else if (ReferenceEquals(drag, state) && state.ReleaseDeferred) ApplyMouseState(director, input);
                }
            }
        }

        private void DiscardDeferredRelease(ActiveDrag state)
        {
            if (state == null || !state.ReleaseDeferred || EditorDirector.instance == null) return;
            FormationMouseState current = CaptureMouseState(EditorDirector.instance);
            ApplyMouseState(EditorDirector.instance, FormationReleaseStateModel.DiscardDeferred(current, state.CommandButton));
            state.ReleaseDeferred = false;
        }

        private int RunOriginalAfterReleaseConsumed(
            ActiveDrag state,
            EditorDirector director,
            Func<bool, int> engineRunOriginal, bool mpFrameSkip,
            FormationOrderPacket packet,
            FormationMouseState originalState,
            FormationSpeechRequest speechRequest,
            ref bool originalEntered)
        {
            ConsumeGestureRelease(state, director, packet.OperationId);
            ClearPreview();
            QueueSpeech(speechRequest);
            lock (stateSync) inputFailures.RecordSuccess(inputAttempt);

            try
            {
                Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(() => {
                    formationConfig.Value = state.Kind;
                    densityConfig.Value = FormationModel.NormalizeDensity(state.Density);
                    placementModeConfig.Value = state.PlacementMode;
                });
            }
            catch (Exception exception)
            {
                LogWarningNoThrow(
                    $"FORMATION_SELECTION_PERSIST_FAILED: operation={packet.OperationId}, " +
                    $"error={exception.Message}.");
            }

            // The accepted packet is now the sole authority for this gesture. Do not
            // restore any release state even if the original run reports an error:
            // restoring it would enqueue a second Vanilla move on the next tick.
            return RunOriginalOnce(engineRunOriginal, mpFrameSkip, ref originalEntered);
        }

        private int RunOriginalOnce(Func<bool, int> engineRunOriginal, bool mpFrameSkip, ref bool originalEntered)
        {
            if (originalEntered)
                throw new InvalidOperationException(
                    "EngineInterface.run original was entered more than once for one hook invocation.");
            originalEntered = true;
            var previous = FormationNativeRunContext.Enter(this,
                System.Threading.Interlocked.Increment(ref nativeFeedbackGeneration));
            // One managed run calls DLL_RunTick exactly once; the gate-closing query reuses per-run results
            // only inside this marker and computes fresh outside it (SimulationRunScope).
            SimulationRunScope.Enter();
            try
            {
                // Only a real native render entry can confirm input or emit speech.
                // A no-buffer managed run cannot manufacture that proof.
                return engineRunOriginal(mpFrameSkip);
            }
            finally
            {
                SimulationRunScope.Exit();
                FormationNativeRunContext.Restore(previous);
            }
        }

        // KeyManager and EditorDirector run in either order. Allow a complete intervening
        // Update before retiring a key-up with no remaining engine edge. Vanilla may have
        // read it already, so never synthesize another command or clear newer input.
        private void RetireMissingRelease(ActiveDrag state)
        {
            lock (stateSync)
            {
                if (!ReferenceEquals(drag, state) || !state.InputReleaseFrame.HasValue ||
                    unchecked(Time.frameCount - state.InputReleaseFrame.Value) < 2 ||
                    state.ReleaseDeferred || state.ReleaseGate.VanillaReleaseClaimed) return;
                var director = EditorDirector.instance;
                if (director == null) return;
                var mouse = CaptureMouseState(director);
                if (FormationReleaseStateModel.HasCommandRelease(mouse, state.CommandButton) ||
                    (state.CommandButton == 0 && mouse.UpPending)) return;
                drag = null;
                RefreshNativeObserverDemand();
            }
            ClearPreview();
        }

        private void CameraUpdateHook(Action<CameraControls2D> cameraUpdateOriginal, CameraControls2D self)
        {
            ActiveDrag state;
            lock (stateSync)
                state = drag;
            if (LocalInputEnabled && state != null && state.Authorization.IsConfirmed)
                self.AllowZoom = false;
            cameraUpdateOriginal(self);
            if (!LocalInputEnabled) return;
            lock (stateSync) cameraAttempt++;
            try
            {
                if (state != null && state.ReleaseGate.ReleaseEventSeen) RetireMissingRelease(state);
                menuViewModel.RefreshHostState();
                menuViewModel.RefreshPreview();
                lock (stateSync) cameraFailures.RecordSuccess(cameraAttempt);
            }
            catch (Exception ex) { FailOpen("camera-presentation", ex); }
        }

        private void AgeReleaseConsumptionWatch()
        {
            ReleaseConsumptionWatch expired;
            lock (stateSync)
            {
                expired = releaseConsumptionWatch;
                if (expired != null && expired.MapEpoch != commandRuntime.mapEpoch)
                {
                    releaseConsumptionWatch = null;
                    return;
                }
                if (expired == null || expired.AdvanceEngineRun())
                    return;
                releaseConsumptionWatch = null;
            }
            ReportAdditionalOrder(expired);
        }

        private void DetectUnexpectedSecondOrder(
            TribeIssueOrderMoveHereEventArgs args,
            PendingFormationCommand pending)
        {
            var current = FormationMoveSupport.Current;
            if (current != null && current.Matches(args))
            {
                if (args.Phase == EventHookPhase.Pre) current.PreSkip = args.SkipOriginalFunction;
                else current.PostReturn = args.ReturnValue;
            }
            lock (stateSync)
            {
                var watch = releaseConsumptionWatch;
                if (watch == null || watch.MapEpoch != commandRuntime.mapEpoch || args.TribeId != watch.TribeId)
                    return;
                if (args.Phase == EventHookPhase.Post)
                {
                    if (!watch.AdditionalAmbiguous && watch.Additional?.Matches(args) == true && !watch.Additional.PostReturn.HasValue &&
                        Environment.CurrentManagedThreadId == watch.AdditionalThread && FormationMoveSupport.Source == watch.AdditionalSource)
                        watch.Additional.PostReturn = args.ReturnValue;
                    return;
                }
                if ((pending != null && pending.Matches(args)) || current?.Matches(args) == true)
                    return;
                if (watch.Additional != null)
                {
                    if (!watch.Additional.PostReturn.HasValue && watch.Additional.Matches(args))
                        watch.AdditionalAmbiguous = true;
                    return;
                }
                watch.Additional = new FormationMoveSupport(args.TribeId, args.TileX, args.TileY) { PreSkip = args.SkipOriginalFunction };
                watch.AdditionalSource = FormationMoveSupport.Source;
                watch.AdditionalTick = ReadFormationTick();
                watch.AdditionalThread = Environment.CurrentManagedThreadId;
                watch.NewPress = inputAttempt != watch.Attempt;
            }
        }

        private sealed class ReleaseConsumptionWatch
        {
            private int remainingEngineRuns;

            internal ReleaseConsumptionWatch(
                int operationId,
                int tribeId,
                int commandButton,
                int remainingEngineRuns)
            {
                OperationId = operationId;
                TribeId = tribeId;
                CommandButton = commandButton;
                this.remainingEngineRuns = remainingEngineRuns;
            }

            internal int OperationId { get; }
            internal int TribeId { get; }
            internal int CommandButton { get; }
            internal APIShared.MissionContext Mission;
            internal string Handoff;
            internal uint GlobalId;
            internal int? ReleaseTick, AdditionalTick;
            internal long Attempt;
            internal int Player, X, Y, MapEpoch;
            internal FormationMoveSupport Additional;
            internal string AdditionalSource;
            internal int AdditionalThread;
            internal bool NewPress, AdditionalAmbiguous;

            internal bool AdvanceEngineRun()
            {
                remainingEngineRuns--;
                return remainingEngineRuns > 0;
            }
        }
    }
}
