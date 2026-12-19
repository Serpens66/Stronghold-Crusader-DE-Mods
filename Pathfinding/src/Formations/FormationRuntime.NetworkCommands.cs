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
        private bool TryCreatePacket(ActiveDrag state, out FormationOrderPacket packet)
        {
            packet = null;
            if (EvaluateCommandMode() != APIShared.Internal.GroundMovePreviewRejection.None)
                return false;
            if (state.TribeId <= 0 || state.TribeId >= MaximumTribeCount)
                return false;
            bool vanilla = state.UseVanillaFallback;
            packet = new FormationOrderPacket
            {
                ProtocolVersion = ProtocolVersion,
                OperationId = nextOperationId = nextOperationId == int.MaxValue ? 1 : nextOperationId + 1,
                TribeId = state.TribeId,
                TargetX = state.Target.NativeX,
                TargetY = state.Target.NativeY,
                IsNewOrder = 1,
                MoveType = (int)TribeMoveType.DefaultInSync,
                Formation = (byte)(vanilla ? FormationKind.Vanilla : state.Kind),
                Density = (byte)(vanilla ? 1 : FormationModel.NormalizeDensity(state.Density)),
                PlacementMode = (byte)(vanilla ? RangedPlacementMode.Off : state.PlacementMode),
                DirectionSector = (byte)state.Geometry.Direction,
                AspectWidth = vanilla ? (ushort)0 : checked((ushort)state.Geometry.Aspect.Width),
                AspectDepth = vanilla ? (ushort)0 : checked((ushort)state.Geometry.Aspect.Depth),
                UnitCount = checked((ushort)state.Selection.Length),
                SelectionHash = ComputeSelectionHash(state.Selection)
            };
            // A preview slot shortage must not cancel a move for its reachable subset.
            return packet.SelectionHash != 0;
        }

        private readonly Dictionary<int, FormationOrderPacket.AssemblyBuffer> incomingFormations =
            new Dictionary<int, FormationOrderPacket.AssemblyBuffer>();
        private readonly Dictionary<int, int> lastFormationOperations = new Dictionary<int, int>();
        private bool AcceptFormationOperation(int sender, int id)
        {
            if (lastFormationOperations.TryGetValue(sender, out int previous))
            {
                long distance = (long)id - previous;
                if (distance < 0) distance += int.MaxValue;
                if (distance == 0 || distance > int.MaxValue / 2) return false;
            }
            lastFormationOperations[sender] = id;
            return true;
        }

        private bool FreezeFormation(ActiveDrag state, FormationOrderPacket packet)
        {
            var tribe = ReadFormationTribe(packet.TribeId);
            if (tribe.Player != state.PlayerId || state.MapEpoch != commandRuntime.mapEpoch) return false;
            packet.GroupGlobalId = tribe.GlobalId;
            var ordered = CaptureOrderedGroupUnits(packet.TribeId);
            if (ordered.Length != packet.UnitCount || ComputeSelectionHash(ordered) != packet.SelectionHash) return false;
            if (state.UseVanillaFallback) return true;
            CapturePreviewAdmission(state);
            var members = state.PreviewUnits;
            if (members == null || members.Length == 0) return true;
            ResolveDirectionAndWidth(state, out int direction, out int width);
            var key = FormationPreviewKey.Create(state.Kind, state.Density, state.PlacementMode, direction,
                width, packet.TargetX, packet.TargetY, members.Length, HasExplicitDirection(state), state.Rows);
            var slots = state.PreviewDestinations;
            if (!state.HasPreviewPlan || !ReferenceEquals(members, state.PlannedMembers) ||
                !state.HasLastPreviewKey || !state.LastPreviewKey.Equals(key))
            {
                slots = BuildManagedDestinations(packet.TargetX, packet.TargetY, state.Kind, state.Density,
                    direction, state.Rows, state.PlacementMode, members, HasExplicitDirection(state), out _);
                slots = commandRuntime.PlanFormationSlots(null, packet.TribeId, packet.TargetX, packet.TargetY, members, slots);
            }
            if (slots == null || slots.Length != members.Length) return true;
            var byId = new Dictionary<int, int>();
            for (int i = 0; i < members.Length; i++) byId.Add(members[i].UnitId, i);
            packet.Slots = new byte[ordered.Length * 9];
            packet.BlockCount = (byte)((ordered.Length + FormationOrderPacket.RowsPerBlock - 1) / FormationOrderPacket.RowsPerBlock);
            int matched = 0;
            for (int i = 0; i < ordered.Length; i++)
            {
                var unit = ordered[i];
                int tile = FormationOrderPacket.Excluded;
                if (byId.TryGetValue(unit.UnitId, out int index))
                {
                    if (members[index].GlobalId != unit.GlobalId) return false;
                    tile = slots[index].TileId;
                    matched++;
                }
                packet.WriteRow(i, unit.UnitId, unit.GlobalId, tile);
            }
            return matched == members.Length && packet.ValidSlotEncoding();
        }

        private DispatchDisposition TryDispatch(
            FormationOrderPacket packet,
            out string rejection)
        {
            rejection = null;
            if (!GameNetworkAPI.IsMultiplayerGame())
            {
                if (ApplyPacket(packet, "singleplayer"))
                    return DispatchDisposition.Accepted;
                rejection = "Vanilla rejected the synchronized move command";
                return DispatchDisposition.Rejected;
            }

            if (packetChannel == null)
            {
                rejection = "packet hook is unavailable";
                return DispatchDisposition.Rejected;
            }
            if (SHCDESE.GameGlobals.GameGlobalsManager.Instance.ChoreManagerVA == 0)
            {
                rejection = "Chore manager is unavailable";
                return DispatchDisposition.Rejected;
            }
            try
            {
                // Release dispatch runs in EngineInterface.run, which may be on the simulation thread.
                // Keep the existing synchronous sender (channel.Send is Unity-only); receive still
                // requires APIShared's body-bound native issuer and the live tribe owner below.
                var parts = packet.TransportPackets();
                // Preflight every block before submission. Never retry a partial send.
                if (parts.Length > 1)
                    foreach (var part in parts)
                        if (!part.ValidBlock() || GameNetworkAPI.Serialize(part).Length + sizeof(ushort) >
                            APIShared.Networking.ChoreTransport.MaximumPayloadBytes)
                        {
                            rejection = "invalid formation block";
                            return DispatchDisposition.Rejected;
                        }
                foreach (var part in parts)
                    if (!APIShared.Networking.ChoreTransport.TrySend(part, packetChannel.PacketId,
                        true, out _, out rejection)) return DispatchDisposition.Rejected;
                return DispatchDisposition.Accepted;
            }
            catch (Exception exception)
            {
                rejection = exception.Message;
                return DispatchDisposition.Rejected;
            }
        }

        private static bool IsAuthorizedFormationMessage(
            APIShared.Networking.AuthenticatedChoreMessage<FormationOrderPacket> message)
        {
            if (message == null || !ValidatePacket(message.Packet, out _, allowBlock: true)) return false;
            // This matches local gesture admission: a human can order only their own live tribe.
            return GameTribeManagerAPI.Instance.TryGetTribeById(message.Packet.TribeId, out GameTribe* tribe) &&
                tribe != null && tribe->r_AliveState == AliveState.IsAlive &&
                tribe->r_PlayerIdOwner == message.SenderPlayerId && tribe->r_GlobalId == message.Packet.GroupGlobalId &&
                (message.Packet.BlockIndex != 0 || message.Packet.Slots == null || message.Packet.UnitCount <= FormationOrderPacket.MaximumEncodedBytes);
        }

        private void OnPacketReceived(APIShared.Networking.AuthenticatedChoreMessage<FormationOrderPacket> message)
        {
            if (!IsAuthorizedFormationMessage(message)) return;
            try
            {
                int sender = message.SenderPlayerId;
                var packet = message.Packet;
                lock (stateSync)
                {
                    if (!incomingFormations.TryGetValue(sender, out var buffer) || buffer.OperationId != packet.OperationId)
                    {
                        if (!AcceptFormationOperation(sender, packet.OperationId)) return;
                        incomingFormations.Remove(sender);
                        if (packet.BlockIndex != 0)
                            incomingFormations[sender] = buffer = new FormationOrderPacket.AssemblyBuffer(packet);
                    }
                    else if (packet.BlockIndex == 0) return;
                    if (packet.BlockIndex != 0)
                    {
                        packet = buffer.Add(packet);
                        if (packet == null) return;
                        incomingFormations.Remove(sender);
                    }
                }
                if (!ApplyPacket(packet, "multiplayer-chore"))
                {
                    LogErrorNoThrow(
                        "Formation Chore was rejected before Vanilla could accept it.");
                }
            }
            catch (Exception exception)
            {
                LogErrorNoThrow($"Formation Chore execution failed: {exception}");
            }
        }

        private bool ApplyPacket(FormationOrderPacket packet, string source)
        {
            // Local release dispatch precedes EngineInterface.run's own lock. Received
            // Chores already hold it; both paths must plan from one synchronous state.
            lock (speechEngineLock)
            {
                if (packet == null) return ApplyPacketLocked(packet, source);
                var evidence = new FormationMoveSupport(packet.TribeId, packet.TargetX, packet.TargetY);
                var previous = FormationMoveSupport.Current;
                FormationMoveSupport.Current = evidence;
                using (new FormationMoveSupport.SourceScope(source))
                {
                    try { return ApplyPacketLocked(packet, source); }
                    finally
                    {
                        FormationMoveSupport.Current = previous;
                        try { CompleteFormationSupport(packet, source, evidence); }
                        catch { } // Support logging must never change a synchronized command result.
                    }
                }
            }
        }

        private bool ApplyPacketLocked(FormationOrderPacket packet, string source)
        {
            if (!ValidatePacket(packet, out string rejection))
            {
                var evidence = FormationMoveSupport.Current;
                if (evidence != null) evidence.Veto = rejection;
                Shared.DebugLogHelper.LogErrorLimited(log, "formation-packet-" + rejection,
                    $"Rejected Formation Chore: {rejection}.");
                // Consumed rejection: never restore the release or move a different selection.
                return true;
            }
            if (!Enabled)
                return TryIssuePacketVanillaFallback(packet, source, "feature-disabled");

            var command = new PendingFormationCommand(packet, source);

            bool nested;
            lock (stateSync)
            {
                nested = pendingCommand != null || activeCommand != null;
                if (!nested)
                {
                    pendingCommand = command;
                    dispatchDepth++;
                }
            }
            // A nested command keeps the outer command intact and still reaches Vanilla
            // instead of being dropped (multiplayer) or disabling the feature (singleplayer).
            if (nested)
                return TryIssuePacketVanillaFallback(packet, source, "nested-formation-command");
            try
            {
                bool issued = GameTribeManagerAPI.Instance.IssueMoveHereCommand(
                    packet.TribeId,
                    packet.TargetX,
                    packet.TargetY,
                    isPatrolPath: false,
                    bIsNewOrder: packet.IsNewOrder,
                    tribeMoveType: (TribeMoveType)packet.MoveType);
                if (!issued)
                {
                    if (command.NativeDispatchObserved) return true;
                    Shared.DebugLogHelper.LogWarningLimited(log, "formation-dispatch-unobserved",
                        "Formation move command rejected before native dispatch.");
                    return command.NativeDispatchObserved;
                }
                return true;
            }
            finally
            {
                lock (stateSync)
                {
                    dispatchDepth--;
                    if (ReferenceEquals(pendingCommand, command))
                        pendingCommand = null;
                    if (activeCommand != null && activeCommand.Pending == command)
                    {
                        ClearUnitAssignmentFrames(activeCommand);
                        activeCommand = null;
                        commonGroupCommand = null;
                        Shared.DebugLogHelper.LogWarningLimited(log, "formation-missing-post",
                            "Formation command completed without its native Post event.");
                    }
                }
            }
        }

        private bool TryIssuePacketVanillaFallback(
            FormationOrderPacket packet,
            string source,
            string reason)
        {
            if (!ValidatePacket(packet, out _)) return true;
            FormationUnit[] selection = CaptureOrderedGroupUnits(packet.TribeId);
            if (selection.Length != packet.UnitCount || ComputeSelectionHash(selection) != packet.SelectionHash)
                return true;
            bool issued;
            PendingFormationCommand outerPending;
            ActiveFormationCommand outerActive, outerCommon;
            UnitAssignmentFrame outerFrame;
            UnitFallbackAttempt outerAttempt;
            lock (stateSync)
            {
                outerPending = pendingCommand; outerActive = activeCommand; outerCommon = commonGroupCommand;
                outerFrame = unitAssignmentFrame; outerAttempt = unitFallbackAttempt;
                // A nested identical tribe/anchor must not borrow the outer plan or
                // complete its unit frame. The native admission runtime owns its own stack.
                pendingCommand = null; activeCommand = commonGroupCommand = null;
                unitAssignmentFrame = null; unitFallbackAttempt = null;
                dispatchDepth++;
            }
            try
            {
                issued = GameTribeManagerAPI.Instance.IssueMoveHereCommand(
                    packet.TribeId, packet.TargetX, packet.TargetY,
                    isPatrolPath: false, bIsNewOrder: packet.IsNewOrder,
                    tribeMoveType: (TribeMoveType)packet.MoveType);
            }
            finally
            {
                lock (stateSync)
                {
                    ClearUnitAssignmentFrames(null);
                    pendingCommand = outerPending; activeCommand = outerActive; commonGroupCommand = outerCommon;
                    unitAssignmentFrame = outerFrame; unitFallbackAttempt = outerAttempt;
                    dispatchDepth--;
                }
            }
            Shared.DebugLogHelper.LogWarningLimited(log, "formation-fallback-" + reason,
                $"FORMATION_ORDER_FELL_BACK_TO_VANILLA: reason={reason}, issued={issued}.");
            // The native command was already submitted. A negative movement result
            // must not replay the original release as a second whole-group order.
            return true;
        }

        private void CompleteFormationSupport(FormationOrderPacket packet, string source, FormationMoveSupport evidence)
        {
            var identity = ReadFormationTribe(packet.TribeId);
            int? tick = ReadFormationTick();
            lock (stateSync)
            {
                if (!supportHistory.TryGetValue(identity.Player, out var history))
                    supportHistory[identity.Player] = history = new System.Collections.Generic.Queue<(int, int, uint, int?, string, FormationMoveSupport)>();
                if (history.Count >= 32) history.Dequeue();
                history.Enqueue((commandRuntime.mapEpoch, packet.OperationId, identity.GlobalId, tick, source, evidence));
            }
            if (!evidence.ShouldWarn) return;
            // Reserve by stable category before formatting a detailed support record.
            string category = "move-" + evidence.Outcome;
            string site = $"{Shared.MissionEvents.CurrentContext?.SessionId}/{category}";
            long suppressed;
            lock (stateSync)
            {
                if (!formationSupportLogGate.TryReserve(site, 30, out suppressed))
                {
                    pendingSupportCounts.TryGetValue(site, out long count);
                    pendingSupportCounts[site] = count + 1;
                    return;
                }
                pendingSupportCounts.Remove(site);
            }
            LogWarningNoThrow(
                $"FORMATION_MOVE_RESULT {FormationMission(Shared.MissionEvents.CurrentContext)} player={identity.Player} " +
                $"operation={packet.OperationId} tribe={packet.TribeId}/{identity.GlobalId} " +
                $"target={packet.TargetX},{packet.TargetY} release={(source == "singleplayer" ? "claimed" : "remote-or-local-chore")} " +
                $"tick={tick?.ToString() ?? "unknown"} source={source} {evidence.Describe()} suppressed={suppressed}");
        }

        private static bool ValidatePacket(FormationOrderPacket packet, out string rejection, bool allowBlock = false)
        {
            if (packet == null)
                rejection = "packet is null";
            else if (packet.ProtocolVersion != ProtocolVersion)
                rejection = "protocol mismatch";
            else if (packet.OperationId <= 0)
                rejection = "invalid operation ID";
            else if (packet.TribeId <= 0 || packet.TribeId >= MaximumTribeCount)
                rejection = "invalid tribe ID";
            else if ((uint)packet.TargetX >= MapWidth || (uint)packet.TargetY >= MapWidth)
                rejection = "invalid target";
            else if (packet.Formation > (byte)FormationKind.Circle)
                rejection = "invalid formation";
            else if (packet.Density < 1 || packet.Density > 4)
                rejection = "invalid density";
            else if (packet.PlacementMode > (byte)RangedPlacementMode.Center)
                rejection = "invalid ranged placement mode";
            else if (packet.DirectionSector > 7)
                rejection = "invalid direction";
            else if (packet.UnitCount < 1 ||
                     packet.UnitCount > MaximumUnitCount)
                rejection = "invalid unit count";
            else if (!FormationAspectRatio.IsValidPair(packet.AspectWidth, packet.AspectDepth) ||
                     (((FormationKind)packet.Formation == FormationKind.Circle ||
                       (FormationKind)packet.Formation == FormationKind.Vanilla) &&
                      (packet.AspectWidth != 0 || packet.AspectDepth != 0)))
                rejection = "invalid aspect ratio";
            else if (allowBlock && packet.BlockIndex != 0 ? !packet.ValidBlock() : !packet.ValidSlotEncoding())
                rejection = "invalid frozen formation";
            else if (packet.SelectionHash == 0UL)
                rejection = "managed formation packet has no selection identity hash";
            else if (packet.IsNewOrder != 0 && packet.IsNewOrder != 1)
                rejection = "invalid new-order flag";
            else if (packet.MoveType != (int)TribeMoveType.DefaultInSync &&
                     packet.MoveType != (int)TribeMoveType.Fast)
                rejection = "invalid move type";
            else
            {
                rejection = null;
                return true;
            }
            return false;
        }
    }
}
