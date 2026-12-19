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
        internal void OnTribeIssueOrderMoveHere(TribeIssueOrderMoveHereEventArgs args)
        {
            if (!Enabled || args == null || APIShared.Units.UnitOrders.IsProgrammaticOrder(args.TribeId))
                return;

            if (args.Phase == EventHookPhase.Pre)
            {
                PendingFormationCommand pending;
                lock (stateSync)
                {
                    pending = pendingCommand;
                }
                DetectUnexpectedSecondOrder(args, pending);
                if (pending == null || !pending.Matches(args))
                    return;

                pending.NativeDispatchObserved = true;
                if (args.SkipOriginalFunction) return;

                try
                {
                    FormationOrderPacket packet = pending.Packet;
                    FormationKind kind = FormationModel.NormalizeKind(packet.Formation);
                    int density = FormationModel.NormalizeDensity(packet.Density);
                    FormationUnit[] units = CaptureOrderedGroupUnits(packet.TribeId);
                    ulong actualSelectionHash = ComputeSelectionHash(units);
                    bool frozen = packet.Slots != null;
                    if (frozen ? !packet.ContainsSurvivors(units, false) :
                        units.Length != packet.UnitCount || actualSelectionHash != packet.SelectionHash)
                    {
                        RecordFormationSelectionMismatch(args, packet, units.Length, actualSelectionHash);
                        RecordFormationVeto(args, "selection-mismatch");
                        commandRuntime.RejectPreparedMove(args);
                        lock (stateSync) if (ReferenceEquals(pendingCommand, pending)) pendingCommand = null;
                        return;
                    }
                    FormationUnit[] selected = units;
                    units = UnitCommandPathAPI.Runtime?.AdmitFormationMembers(units, packet.TribeId, packet.TargetX, packet.TargetY) ?? units;
                    if (units.Length == 0)
                    {
                        RecordFormationVeto(args, "no-admitted-units");
                        commandRuntime.RejectPreparedMove(args);
                        lock (stateSync) if (ReferenceEquals(pendingCommand, pending)) pendingCommand = null;
                        return;
                    }
                    int rows = FormationModel.ResolveGeometryRows(kind, units.Length,
                        FormationAspectRatio.Create(packet.AspectWidth, packet.AspectDepth));

                    NativeDestination[] destinations = frozen ? ResolveFrozenSlots(packet, units) : BuildManagedDestinations(
                        packet.TargetX,
                        packet.TargetY,
                        kind,
                        density,
                        packet.DirectionSector,
                        rows,
                        FormationModel.NormalizePlacementMode(packet.PlacementMode),
                        units,
                        explicitDirection: false,
                        out _);
                    if (frozen)
                    {
                        if (destinations.Length != units.Length)
                            throw new InvalidOperationException("No safe frozen slot assignment.");
                        // The special wall and moat binders may replace their input in-place.
                        var preferred = (NativeDestination[])destinations.Clone();
                        destinations = commandRuntime.PlanFormationSlots(args, packet.TribeId, packet.TargetX, packet.TargetY, units, destinations);
                        if (destinations.Length != preferred.Length)
                            throw new InvalidOperationException("Incomplete route binding.");
                        for (int i = 0; i < preferred.Length; i++)
                            if (destinations[i].TileId != preferred[i].TileId)
                                throw new InvalidOperationException("Special route would displace a reserved member.");
                    }
                    else destinations = commandRuntime.PlanFormationSlots(args, packet.TribeId, packet.TargetX, packet.TargetY, units, destinations);
                    if (destinations.Length == 0)
                    {
                        // Ordinary slot failure can reject before mutations. Special moat,
                        // structure and Assassin paths retain their prior native fallback.
                        if (!commandRuntime.TryRejectPreparedFormationWithoutSlots(args))
                            throw new InvalidOperationException("No ordinary formation slots; retain the special native command path.");
                        RecordFormationVeto(args, "no-formation-slots");
                        lock (stateSync) if (ReferenceEquals(pendingCommand, pending)) pendingCommand = null;
                        return;
                    }
                    ulong actualPlanHash = ComputePlanHash(
                        units, destinations,
                        FormationModel.NormalizePlacementMode(packet.PlacementMode), rows);
                    ActiveFormationCommand active = new ActiveFormationCommand(
                        pending, kind, density, units, destinations);
                    active.ExecutionPlanHash = CombineAdmissionPlanHash(actualPlanHash, packet.SelectionHash, selected, units);
                    lock (stateSync)
                    {
                        if (!ReferenceEquals(pendingCommand, pending) || activeCommand != null)
                            return;
                        pendingCommand = null;
                        activeCommand = active;
                    }
                    PublishFormationDestinations(packet.TribeId, units, destinations);
                }
                catch (Exception exception)
                {
                    lock (stateSync)
                    {
                        if (ReferenceEquals(pendingCommand, pending))
                            pendingCommand = null;
                        ClearUnitAssignmentFrames(null);
                        activeCommand = null;
                        commonGroupCommand = null;
                    }
                    if (pending.Packet.Slots != null)
                    {
                        RecordFormationVeto(args, "frozen-plan-unavailable");
                        commandRuntime.RejectPreparedMove(args);
                        return;
                    }
                    Shared.DebugLogHelper.LogWarningLimited(log, "formation-preparation-failed",
                        $"FORMATION_ORDER_FELL_BACK_TO_VANILLA: reason=preparation-failed, error={exception.GetType().Name}.");
                    Shared.DevDiag.Log(() => $"Formation preparation: source={pending.Source}, operation={pending.Packet.OperationId}, error={exception}");
                }
                return;
            }

            if (args.Phase != EventHookPhase.Post)
                return;
            DetectUnexpectedSecondOrder(args, null);

            ActiveFormationCommand completed = null;
            try
            {
                lock (stateSync)
                {
                    if (activeCommand != null && activeCommand.Matches(args))
                        completed = activeCommand;
                }
            }
            finally
            {
                lock (stateSync)
                {
                    if (ReferenceEquals(activeCommand, completed))
                    {
                        ClearUnitAssignmentFrames(completed);
                        activeCommand = null;
                    }
                    if (ReferenceEquals(commonGroupCommand, completed))
                        commonGroupCommand = null;
                }
            }

            if (completed == null)
                return;
            int successfulFormationTargets = completed.SuccessfulTerminalCount;
            UnitFallbackSummary fallbackSummary = RunUnitFallbacks(completed);
            RecordFormationTargets(args, successfulFormationTargets + fallbackSummary.Succeeded);
            RecordFormationExecution(args, completed, successfulFormationTargets, fallbackSummary);
            LogFormationOrderResult(completed, successfulFormationTargets, fallbackSummary);
        }

        private void LogFormationOrderResult(
            ActiveFormationCommand completed,
            int successfulFormationTargets,
            UnitFallbackSummary fallbackSummary)
        {
            if (fallbackSummary.TechnicalErrors == 0)
            {
                if (fallbackSummary.Succeeded != 0 || fallbackSummary.Failed != 0)
                    {
                        if (Shared.DebugLogHelper.DiagnosticsEnabled)
                            LogDebugNoThrow($"FORMATION_FALLBACK_SUMMARY: operation={completed.Pending.Packet.OperationId}, " +
                        $"succeeded={fallbackSummary.Succeeded}, rejected={fallbackSummary.Failed}.");
                    }
                return;
            }
            string common =
                $"source={completed.Pending.Source}, " +
                $"operation={completed.Pending.Packet.OperationId}, " +
                $"tribe={completed.TribeId}, path={completed.AssignmentPath}, " +
                $"selectorAssigned={completed.AssignedCount}, " +
                $"terminalAttempts={completed.TerminalAttemptCount}, " +
                $"terminalObserved={completed.ObservedTerminalCount}, " +
                $"terminalNotAttempted={completed.SkippedTerminalCount}, " +
                $"terminalUnobserved={completed.TerminalAttemptCount - completed.ObservedTerminalCount}, " +
                $"formationSucceeded={successfulFormationTargets}, " +
                $"fallbackSucceeded={fallbackSummary.Succeeded}, " +
                $"fallbackFailed={fallbackSummary.Failed}, " +
                $"fallbackTechnicalErrors={fallbackSummary.TechnicalErrors}, " +
                $"expected={completed.ExpectedCount}";
            string marker = successfulFormationTargets == completed.ExpectedCount
                ? "FORMATION_ORDER_APPLIED" : successfulFormationTargets > 0
                    ? "FORMATION_ORDER_PARTIAL_FALLBACK" : "FORMATION_ORDER_FELL_BACK_TO_VANILLA";
            LogWarningNoThrow($"{marker}: {common}.");
        }

        private UnitFallbackSummary RunUnitFallbacks(ActiveFormationCommand command)
        {
            UnitFallbackRequest[] requests = command.GetFallbackRequests();
            int succeeded = 0;
            int failedCount = 0;
            int technicalErrors = 0;
            for (int index = 0; index < requests.Length; index++)
            {
                UnitFallbackRequest request = requests[index];
                if (!TryGetMatchingUnit(
                        request.UnitId, request.GlobalId, out GameUnit* fallbackUnit) ||
                    fallbackUnit->r_TribeId != command.TribeId)
                {
                    failedCount++;
                    technicalErrors++;
                    LogWarningNoThrow(
                        $"FORMATION_UNIT_FALLBACK_ERROR: " +
                        $"operation={command.Pending.Packet.OperationId}, " +
                        $"unit={request.UnitId}, error=unit-identity-changed.");
                    continue;
                }
                var attempt = new UnitFallbackAttempt(
                    request.UnitId,
                    command.TargetX,
                    command.TargetY,
                    request.Unknown);
                bool invocationFailed = false;
                lock (stateSync)
                {
                    if (unitFallbackAttempt != null)
                        throw new InvalidOperationException("Nested unit fallback was rejected.");
                    unitFallbackAttempt = attempt;
                }
                try
                {
                    if (APIShared.UnitAccess.TryGetById(request.UnitId, out _, out _)) GameUnitManagerAPI.Instance.MoveToTile(
                        request.UnitId,
                        command.TargetX,
                        command.TargetY,
                        request.Unknown);
                }
                catch (Exception exception)
                {
                    invocationFailed = true;
                    LogWarningNoThrow(
                        $"FORMATION_UNIT_FALLBACK_ERROR: " +
                        $"operation={command.Pending.Packet.OperationId}, " +
                        $"unit={request.UnitId}, error={exception.Message}.");
                }
                finally
                {
                    lock (stateSync)
                    {
                        if (ReferenceEquals(unitFallbackAttempt, attempt))
                            unitFallbackAttempt = null;
                    }
                }

                bool accepted = attempt.ReturnValue > 0 &&
                    TryGetMatchingUnit(
                        request.UnitId, request.GlobalId, out GameUnit* verifiedUnit) &&
                    // Final requested tile (X2/Y2), not the current leg: see OnUnitMoveHere.
                    verifiedUnit->r_TargetTilePositionX2 == command.TargetX &&
                    verifiedUnit->r_TargetTilePositionY2 == command.TargetY;
                if (accepted)
                    succeeded++;
                else
                    failedCount++;
                bool technicalError = invocationFailed || !attempt.ReturnObserved ||
                    (attempt.ReturnValue != 0 && attempt.ReturnValue != 1) ||
                    (attempt.ReturnValue != 0 && !accepted);
                if (technicalError)
                {
                    technicalErrors++;
                    string result = invocationFailed ? "exception" : !attempt.ReturnObserved
                        ? "missing-feedback" : attempt.ReturnValue != 0 && attempt.ReturnValue != 1
                            ? "unexpected-return" : accepted ? "accepted" : attempt.ReturnValue == 0
                                ? "vanilla-rejected" : "target-unconfirmed";
                    string diagnostic =
                        $"FORMATION_UNIT_FELL_BACK_TO_VANILLA: " +
                        $"operation={command.Pending.Packet.OperationId}, unit={request.UnitId}, " +
                        $"observed={attempt.ReturnObserved}, return={attempt.ReturnValue}, " +
                        $"accepted={accepted}, result={result}.";
                        LogWarningNoThrow(diagnostic);
                }
            }
            return new UnitFallbackSummary(succeeded, failedCount, technicalErrors);
        }

        private sealed class PendingFormationCommand
        {
            internal PendingFormationCommand(FormationOrderPacket packet, string source)
            {
                Packet = packet ?? throw new ArgumentNullException(nameof(packet));
                Source = source ?? string.Empty;
            }

            internal FormationOrderPacket Packet { get; }
            internal string Source { get; }
            internal bool NativeDispatchObserved;

            internal bool Matches(TribeIssueOrderMoveHereEventArgs args) =>
                args != null && FormationOrderMatchModel.Matches(
                    Packet.TribeId,
                    Packet.TargetX,
                    Packet.TargetY,
                    Packet.IsNewOrder,
                    Packet.MoveType,
                    args.TribeId,
                    args.TileX,
                    args.TileY,
                    args.IsPatrolPath,
                    args.IsNewOrder,
                    (int)args.MoveType);
        }

        private sealed class ActiveFormationCommand
        {
            private readonly Dictionary<int, NativeDestination> destinationsByUnitId;
            private readonly Dictionary<int, uint> globalIdsByUnitId;
            private readonly Dictionary<int, int> terminalUnknownByUnitId =
                new Dictionary<int, int>();
            private readonly HashSet<int> successfulTerminalUnitIds = new HashSet<int>();
            private readonly Dictionary<int, long> terminalReturnsByUnitId = new Dictionary<int, long>();
            private readonly HashSet<int> blockedFallbackUnitIds = new HashSet<int>();
            private int standardAssignments;
            private int assassinAssignments;

            internal ActiveFormationCommand(
                PendingFormationCommand pending,
                FormationKind kind,
                int density,
                FormationUnit[] units,
                NativeDestination[] destinations)
            {
                Pending = pending ?? throw new ArgumentNullException(nameof(pending));
                Kind = kind;
                Density = density;
                ExpectedCount = units?.Length ?? 0;
                Destinations = destinations ?? Array.Empty<NativeDestination>();
                destinationsByUnitId = new Dictionary<int, NativeDestination>(ExpectedCount);
                globalIdsByUnitId = new Dictionary<int, uint>(ExpectedCount);
                if (Destinations.Length != ExpectedCount)
                {
                    throw new InvalidOperationException(
                        "The native unit and destination counts do not match.");
                }
                for (int index = 0; index < ExpectedCount; index++)
                {
                    int unitId = units[index].UnitId;
                    uint globalId = units[index].GlobalId;
                    if (unitId <= 0 || globalId == 0 ||
                        destinationsByUnitId.ContainsKey(unitId))
                        throw new InvalidOperationException(
                            $"Invalid or duplicate native unit identity {unitId}/{globalId}.");
                    destinationsByUnitId.Add(unitId, Destinations[index]);
                    globalIdsByUnitId.Add(unitId, globalId);
                }
            }

            internal PendingFormationCommand Pending { get; }
            internal ulong ExecutionPlanHash { get; set; }
            internal FormationKind Kind { get; }
            internal int TribeId => Pending.Packet.TribeId;
            internal int TargetX => Pending.Packet.TargetX;
            internal int TargetY => Pending.Packet.TargetY;
            internal int IsNewOrder => Pending.Packet.IsNewOrder;
            internal int Density { get; }
            internal int ExpectedCount { get; }
            internal NativeDestination[] Destinations { get; }
            internal int Cursor { get; set; }
            internal bool CommonPathEntered { get; set; }
            internal int TerminalAttemptCount => terminalUnknownByUnitId.Count;
            internal int ObservedTerminalCount => terminalReturnsByUnitId.Count;
            internal int SkippedTerminalCount => ExpectedCount - TerminalAttemptCount;
            internal int SuccessfulTerminalCount => successfulTerminalUnitIds.Count;
            internal int AssignedCount =>
                Math.Min(
                    ExpectedCount,
                    standardAssignments + assassinAssignments);
            internal string AssignmentPath
            {
                get
                {
                    int kinds = (standardAssignments > 0 ? 1 : 0) +
                        (assassinAssignments > 0 ? 1 : 0) +
                        (CommonPathEntered ? 1 : 0);
                    if (kinds > 1)
                        return "mixed";
                    if (CommonPathEntered)
                        return "common";
                    if (assassinAssignments > 0)
                        return "assassin";
                    if (standardAssignments > 0)
                        return "standard";
                    return CommonPathEntered ? "common-unassigned" : "none";
                }
            }

            internal bool Matches(TribeIssueOrderMoveHereEventArgs args) =>
                Pending.Matches(args);

            internal bool TryGetUnitDestination(
                int unitId,
                out NativeDestination destination,
                out uint globalId)
            {
                if (destinationsByUnitId.TryGetValue(unitId, out destination) &&
                    globalIdsByUnitId.TryGetValue(unitId, out globalId))
                {
                    return true;
                }
                destination = default;
                globalId = 0;
                return false;
            }

            internal void RecordSelectorAssignment(bool assassin)
            {
                if (assassin)
                    assassinAssignments++;
                else
                    standardAssignments++;
            }

            internal void RecordTerminalAttempt(int unitId, int unknown)
            {
                terminalUnknownByUnitId[unitId] = unknown;
            }

            internal void RecordTerminalResult(int unitId, bool accepted, int unknown,
                bool originalObserved, long returnValue)
            {
                RecordTerminalAttempt(unitId, unknown);
                if (originalObserved)
                    terminalReturnsByUnitId[unitId] = returnValue;
                else
                    blockedFallbackUnitIds.Add(unitId);
                if (accepted)
                    successfulTerminalUnitIds.Add(unitId);
            }

            internal UnitFallbackRequest[] GetFallbackRequests()
            {
                var result = new List<UnitFallbackRequest>();
                foreach (KeyValuePair<int, NativeDestination> pair in destinationsByUnitId)
                {
                    // Native group dispatch owns movement permission. Missing calls,
                    // vetoes and missing Post events never authorize a direct move.
                    if (successfulTerminalUnitIds.Contains(pair.Key) ||
                        blockedFallbackUnitIds.Contains(pair.Key) ||
                        !terminalReturnsByUnitId.TryGetValue(pair.Key, out long returnValue) ||
                        returnValue != 0 ||
                        !globalIdsByUnitId.TryGetValue(pair.Key, out uint globalId))
                        continue;
                    terminalUnknownByUnitId.TryGetValue(pair.Key, out int unknown);
                    result.Add(new UnitFallbackRequest(pair.Key, globalId, unknown));
                }
                result.Sort((left, right) => left.UnitId.CompareTo(right.UnitId));
                return result.ToArray();
            }
        }

        private sealed class UnitFallbackAttempt
        {
            internal UnitFallbackAttempt(int unitId, int x, int y, int unknown)
            {
                UnitId = unitId;
                X = x;
                Y = y;
                Unknown = unknown;
            }

            internal int UnitId { get; }
            internal int X { get; }
            internal int Y { get; }
            internal int Unknown { get; }
            internal long ReturnValue { get; private set; }
            internal bool ReturnObserved { get; private set; }

            internal bool Matches(UnitMoveHereEventArgs args) =>
                args != null && args.Phase == EventHookPhase.Post &&
                args.UnitId == UnitId && args.TileX == X && args.TileY == Y &&
                args.Unknown == Unknown;

            internal void Observe(long returnValue)
            {
                ReturnValue = returnValue;
                ReturnObserved = true;
            }
        }

        private readonly struct UnitFallbackRequest
        {
            internal UnitFallbackRequest(int unitId, uint globalId, int unknown)
            {
                UnitId = unitId;
                GlobalId = globalId;
                Unknown = unknown;
            }

            internal int UnitId { get; }
            internal uint GlobalId { get; }
            internal int Unknown { get; }
        }

        private readonly struct UnitFallbackSummary
        {
            internal UnitFallbackSummary(int succeeded, int failed, int technicalErrors)
            {
                Succeeded = succeeded;
                Failed = failed;
                TechnicalErrors = technicalErrors;
            }

            internal int Succeeded { get; }
            internal int Failed { get; }
            internal int TechnicalErrors { get; }
        }
    }
}
