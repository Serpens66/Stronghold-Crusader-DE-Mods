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
        private void PublishPreview(ActiveDrag state, bool force)
        {
            bool taken = false;
            try
            {
                if (speechEngineLock == null) return;
                System.Threading.Monitor.TryEnter(speechEngineLock, 0, ref taken);
                if (!taken) return;
                lock (stateSync)
                    if (ReferenceEquals(drag, state)) PublishPreviewLocked(state, force);
            }
            finally { if (taken) System.Threading.Monitor.Exit(speechEngineLock); }
        }

        private void PublishPreviewLocked(ActiveDrag state, bool force)
        {
            if (state.ReleaseGate.ReleaseEventSeen || state.ReleaseGate.VanillaReleaseClaimed)
            {
                ClearPreview();
                return;
            }
            if (!HasCurrentPreviewAdmission(state))
            {
                state.HasPreviewPlan = false;
                ClearPreview();
                return;
            }
            APIShared.Internal.GroundMovePreviewRejection modeRejection =
                EvaluateCommandMode();
            if (modeRejection != APIShared.Internal.GroundMovePreviewRejection.None)
            {
                state.HasPreviewPlan = false;
                ClearPreview();
                return;
            }
            APIShared.Internal.GroundMovePreviewRejection targetRejection =
                EvaluateFormationTargetBounds(state.Target);
            if (targetRejection != APIShared.Internal.GroundMovePreviewRejection.None)
            {
                state.HasPreviewPlan = false;
                ClearPreview();
                return;
            }
            ResolveDirectionAndWidth(state, out int direction, out int width);
            state.DirectionSector = direction;
            state.Width = width;
            FormationPreviewKey previewKey = FormationPreviewKey.Create(
                state.Kind,
                state.Density,
                state.PlacementMode,
                direction,
                width,
                state.Target.NativeX,
                state.Target.NativeY,
                state.PreviewUnits?.Length ?? state.Selection.Length,
                HasExplicitDirection(state), state.Rows);
            if (!force && state.HasLastPreviewKey &&
                state.LastPreviewKey.Equals(previewKey))
                return;
            state.LastPreviewKey = previewKey;
            state.HasLastPreviewKey = true;
            state.HasPreviewPlan = false;

            FormationUnit[] units = state.PreviewUnits;
            if (units == null || units.Length == 0)
            {
                ClearPreview();
                return;
            }

            try
            {
                NativeDestination[] destinations = BuildManagedDestinations(
                    state.Target.NativeX,
                    state.Target.NativeY,
                    state.Kind,
                    state.Density,
                    direction,
                    state.Rows,
                    state.PlacementMode,
                    units,
                    HasExplicitDirection(state),
                    out FormationDirectionIndicator directionIndicator);

                destinations = commandRuntime.PlanFormationSlots(null, state.TribeId, state.Target.NativeX,
                    state.Target.NativeY, units, destinations);
                var points = new FormationPreviewPoint[destinations.Length];
                for (int index = 0; index < destinations.Length; index++)
                {
                    points[index] = new FormationPreviewPoint(
                        destinations[index].X,
                        destinations[index].Y,
                        destinations[index].Role);
                }
                state.HasPreviewPlan = destinations.Length == units.Length;
                state.PreviewDestinations = destinations;
                state.PlannedMembers = units;
                var markerTiles = new int[destinations.Length];
                for (int index = 0; index < destinations.Length; index++)
                    markerTiles[index] = destinations[index].TileId;
                markerRenderer.SetPreviewMarkerTiles(markerTiles, state.PreviewAuthorization);
                if (!markerRenderer.ReplacementAvailable)
                {
                    menuViewModel.ClearPreview();
                    return;
                }
                ++previewPublicationVersion;
                menuViewModel.PublishPreview(points, directionIndicator);
            }
            catch (Exception exception)
            {
                Shared.DevDiag.Count("manual.preview.slotsFailure");
                ClearPreview();
                if (Shared.DebugLogHelper.DiagnosticsEnabled)
                    Shared.DebugLogHelper.LogDebugLimited(log, "Pathfinding/FormationRuntime.Preview/PublishPreviewLocked", $"Formation preview unavailable for this target: {exception.Message}");
            }
        }

        private static void ResolveDirectionAndWidth(
            ActiveDrag state,
            out int direction,
            out int width)
        {
            direction = state.Geometry.Direction;
            width = FormationModel.ResolveWidthForRows(state.Kind, Math.Max(1,
                state.PreviewUnits?.Length ?? state.Selection.Length), state.Rows);
        }

        private static bool HasExplicitDirection(ActiveDrag state) => state.Geometry.ExplicitDirection;

        // DEVDIAG only (remove once the G18 crest gesture is explained): the complete native feedback of an
        // unconfirmed formation gesture, logged when it changes. Release builds drop the call.
        [System.Diagnostics.Conditional("SERP_DEVDIAG")]
        private static void DiagUnconfirmedGestureCore(ActiveDrag state, GroundMoveFeedback feedback, bool coherent)
        {
#if SERP_DEVDIAG
            string signature = $"anchor=({state.Target.NativeX},{state.Target.NativeY}) feedback=({feedback.X},{feedback.Y}) " +
                $"mode={feedback.Mode} kind={feedback.Kind} file=0x{feedback.File:X} image=0x{feedback.Image:X} " +
                $"command={feedback.Command} detail={feedback.CommandDetail} wall={feedback.Wall} hoverUnit={feedback.HoveredUnit} " +
                $"hoverBuilding={feedback.HoveredBuilding} player={feedback.Player}/{state.PlayerId} tribe={feedback.Tribe}/{state.TribeId} " +
                $"count={feedback.Count} coherent={coherent}";
            if (signature == state.DiagLastFeedback) return;
            state.DiagLastFeedback = signature;
            Shared.DevDiag.Log(() => "FORMATION_GESTURE_UNCONFIRMED " + signature);
#endif
        }

        private bool AuthorizePreview(ActiveDrag state)
        {
            if (!nativeFeedbackRunActive || speechEngineLock == null ||
                !System.Threading.Monitor.IsEntered(speechEngineLock)) return false;
            GestureSelectionState selection = RefreshGestureSelection(state);
            if (selection == GestureSelectionState.Changed)
            {
                AbortDrag("preview-selection-changed");
                return false;
            }
            if (selection == GestureSelectionState.Unavailable || selection == GestureSelectionState.Empty) return false;
            bool allowed;
            lock (stateSync)
            {
                allowed = false;
                if (nativeFeedbackRunActive && speechEngineLock != null && System.Threading.Monitor.IsEntered(speechEngineLock) &&
                    LocalInputEnabled && ReferenceEquals(drag, state) && ValidateActiveDrag(state))
                {
                    GroundMoveFeedback feedback = groundFeedbackReader.Read();
                    GameCursorManager* cursor = GamePlayerManagerAPI.Instance.GetCursorManager().Pointer;
                    bool coherent = cursor != null && cursor->r_IsCursorInGame == 1 &&
                        cursor->r_MouseTileX == (uint)feedback.X &&
                        cursor->r_MouseTileY == (uint)feedback.Y;
                    bool wasConfirmed = state.Authorization.IsConfirmed;
                    allowed = state.Authorization.Observe(feedback, nativeFeedbackRunGeneration, coherent);
                    if (!wasConfirmed && allowed) Shared.DevDiag.Count("manual.gesture.confirmed");
                    if (!allowed) Shared.DevDiag.Count("manual.gesture.unconfirmed");
                    if (!allowed) DiagUnconfirmedGestureCore(state, feedback, coherent);
                }
            }
            if (state.DisplayedAuthorization != allowed)
            {
                state.DisplayedAuthorization = allowed;
                Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(() => {
                    lock (stateSync) if (ReferenceEquals(drag, state) && state.DisplayedAuthorization == allowed)
                        menuViewModel.SetPreviewAuthorization(allowed);
                });
            }
            return allowed;
        }

        private void ObserveNativeGroundFeedback()
        {
            if (!nativeFeedbackRunActive || speechEngineLock == null ||
                !System.Threading.Monitor.IsEntered(speechEngineLock)) return;
            FormationNativeRunContext.MarkRender(this);
            ActiveDrag state;
            lock (stateSync) state = nativeFeedbackRunActive ? drag : null;
            if (state == null) return;
            AuthorizePreview(state);
            bool captured;
            lock (stateSync)
            {
                captured = ReferenceEquals(drag, state) && (CapturePreviewAdmission(state) || state.PreviewDirty);
                if (captured) state.PreviewDirty = false;
            }
            if (captured) Shared.UnityMainThreadDispatch.TryRunInlineOrEnqueue(() => PublishPreview(state, true));
        }

        private bool CapturePreviewAdmission(ActiveDrag state)
        {
            if (speechEngineLock == null ||
                !System.Threading.Monitor.IsEntered(speechEngineLock)) return false;
            bool sameTerrain = state.PreviewAdmissionCaptured && state.PreviewAdmissionRevision == commandRuntime.placementRevision;
            long rules = APIShared.Pathfinding.RouteTileRules.Version;
            if (sameTerrain && state.PreviewRuleVersion == rules) return false;
            bool forbidden = commandRuntime.IsForbiddenMoveDestination(state.PlayerId, state.Target.NativeX, state.Target.NativeY);
            state.PreviewRuleVersion = rules;
            // Only the rule on the fixed anchor affects this regional admission.
            if (sameTerrain && forbidden == state.PreviewAnchorForbidden) return false;
            state.PreviewAdmissionCaptured = true;
            state.PreviewAdmissionRevision = commandRuntime.placementRevision;
            state.PreviewAnchorForbidden = forbidden;
            try
            {
                // Requalify from survivors, including those excluded by the previous terrain.
                if (forbidden)
                    state.PreviewUnits = Array.Empty<FormationUnit>();
                else
                {
                    var units = new FormationUnit[state.Selection.Length];
                    for (int i = 0; i < units.Length; i++)
                    {
                        SelectionIdentity member = state.Selection[i];
                        units[i] = new FormationUnit(member.UnitId, member.GlobalId, member.UnitType, Classify((eChimps)member.UnitType));
                    }
                    state.PreviewUnits = commandRuntime.CapturePreviewFormationAdmission(units, state.TribeId,
                        state.Target.NativeX, state.Target.NativeY, out state.PreviewAdmissionRevision);
                }
                state.Geometry = state.Geometry.WithCount(state.PreviewUnits.Length);
                return true;
            }
            catch (Exception)
            {
                state.PreviewUnits = null; // Gesture proof and authoritative dispatch are independent.
                Shared.DevDiag.Count("manual.preview.admissionFailure");
                return true;
            }
        }

        private bool HasCurrentPreviewAdmission(ActiveDrag state) =>
            state.PreviewAdmissionCaptured && state.PreviewAdmissionRevision == commandRuntime.placementRevision &&
            (state.PreviewRuleVersion == APIShared.Pathfinding.RouteTileRules.Version ||
                state.PreviewAnchorForbidden == commandRuntime.IsForbiddenMoveDestination(state.PlayerId, state.Target.NativeX, state.Target.NativeY));

        private sealed class ActiveDrag
        {
            internal FormationMoveAuthorization Authorization;
            internal int MapEpoch;
            internal int PlayerId;
            internal Func<bool> PreviewAuthorization;
            internal bool DisplayedAuthorization;
            internal FormationUnit[] PreviewUnits;
            internal NativeDestination[] PreviewDestinations;
            internal FormationUnit[] PlannedMembers;
            internal long PreviewAdmissionRevision;
            internal long PreviewRuleVersion;
            internal bool PreviewAnchorForbidden;
            internal string DiagLastFeedback; // DEVDIAG only (DiagUnconfirmedGestureCore)
            internal bool PreviewAdmissionCaptured;
            internal bool PreviewDirty;
            internal bool UseVanillaFallback;
            internal bool ReleaseDeferred;
            internal volatile bool ReleasePassThrough;
            internal readonly SelectionIdentity[] OriginalSelection;
            internal readonly SelectionIdentity[] SelectionScratch;
            internal readonly bool[] RemainingOriginals, SeenSurvivors;
            internal readonly Dictionary<int, int> OriginalOrdinals;
            internal ActiveDrag(
                int commandButton,
                int tribeId,
                GroundTarget target,
                SelectionIdentity[] selection,
                FormationKind kind,
                int density,
                RangedPlacementMode placementMode,
                FormationAspectRatio rememberedAspect)
            {
                CommandButton = commandButton;
                TribeId = tribeId;
                Target = target;
                Selection = selection;
                OriginalSelection = selection;
                SelectionScratch = new SelectionIdentity[selection.Length];
                RemainingOriginals = new bool[selection.Length];
                SeenSurvivors = new bool[selection.Length];
                OriginalOrdinals = new Dictionary<int, int>(selection.Length);
                for (int i = 0; i < selection.Length; i++)
                {
                    OriginalOrdinals.Add(selection[i].UnitId, i);
                    RemainingOriginals[i] = true;
                }
                Kind = kind;
                Density = density;
                PlacementMode = placementMode;
                ReleaseGate = new FormationReleaseGate(commandButton);
                int sumX = 0;
                int sumY = 0;
                for (int index = 0; index < selection.Length; index++)
                {
                    sumX += selection[index].X;
                    sumY += selection[index].Y;
                }
                int centerX = sumX / selection.Length;
                int centerY = sumY / selection.Length;
                DefaultDirectionSector = FormationModel.QuantizeDirection(
                    target.NativeX - centerX,
                    target.NativeY - centerY,
                    0);
                Geometry = new FormationGestureState(kind, selection.Length, DefaultDirectionSector, rememberedAspect);
            }

            internal int CommandButton { get; }
            internal int TribeId { get; set; }
            internal GroundTarget Target { get; }
            internal SelectionIdentity[] Selection { get; set; }
            internal FormationKind Kind { get; }
            internal int Density { get; }
            internal RangedPlacementMode PlacementMode { get; }
            internal FormationReleaseGate ReleaseGate { get; }
            internal FormationGestureState Geometry { get; set; }
            internal int Rows => Geometry.Rows;
            internal int DefaultDirectionSector { get; }
            internal int DirectionSector { get; set; }
            internal int Width { get; set; }
            internal bool HasLastPreviewKey { get; set; }
            internal FormationPreviewKey LastPreviewKey { get; set; }
            internal bool HasPreviewPlan { get; set; }
        }

        private enum DispatchDisposition
        {
            Rejected = 0,
            Accepted = 1
        }
    }
}
