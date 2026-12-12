using System;
using System.IO;
using System.Threading;
using APIShared.Multiplayer;
using APIShared.Savegames;
using Shared;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class SlotlessLadderRuntime
    {
        private const int MaximumStateBytes = HeaderBytes + (UnitCapacity - 1) * (LadderBytes + ActorBytes);
        private bool repairRegistered;
        private bool synchronizedSaveBound;

        internal bool IsMultiplayerReady => synchronizedSaveBound && repairRegistered && hooks.IsPublished && commandHooksReady();

        private void RegisterMultiplayerRepair()
        {
            synchronizedSaveBound = VersionedSaveData.GetAtomicWriteBinding(PreCaptureSaveRoute.Synchronized, out string saveReason) ==
                AtomicSaveRouteBinding.FrameworkBound;
            if (!synchronizedSaveBound)
                note("SLOTLESS_MP_SAVE_UNAVAILABLE: " + saveReason);

            // Register on inactive peers as well so the repair schema remains consistent.
            repairRegistered = MultiplayerResyncData.TryRegister(PathfindingPlugin.PluginGuid,
                SlotlessLadderCandidate.MultiplayerId, 1, MaximumStateBytes,
                CaptureRepair, PrepareRepair, state => Volatile.Write(ref current, state), out string reason);
            if (!repairRegistered)
                note("SLOTLESS_REPAIR_UNAVAILABLE: " + reason);
        }

        private byte[] CaptureRepair()
        {
            if (!SlotlessLadderCandidate.MultiplayerAdmitted)
                return Array.Empty<byte>();
            var session = Volatile.Read(ref current);
            var mission = MissionEvents.CurrentContext;
            if (mission?.Mode.IsRealMultiplayer != true || session == null || session.Ended ||
                session.Id != mission.SessionId)
                throw new InvalidDataException("The agreed ladder repair has no active mission state.");
            return CaptureState(session) ?? throw new InvalidDataException("Cannot capture an inconsistent ladder climb.");
        }

        private Session PrepareRepair(ReadOnlyMemory<byte> bytes)
        {
            if (!SlotlessLadderCandidate.MultiplayerAdmitted)
            {
                if (!bytes.IsEmpty)
                    throw new InvalidDataException("Private ladder data arrived without multiplayer admission.");
                return null;
            }

            var mission = MissionEvents.CurrentContext;
            if (mission?.Mode.IsRealMultiplayer != true)
                throw new InvalidDataException("The agreed ladder repair has no active multiplayer mission.");
            var state = ReadState(bytes.ToArray(), mission.SessionId);
            string mismatch = ValidateRestoredState(state);
            if (mismatch != null)
                throw new InvalidDataException(mismatch);
            state.AcceptingOrders = enabled();
            return state;
        }

        internal static void ReportMultiplayerFault(string cause, string message, Exception error = null)
        {
            if (SlotlessLadderCandidate.MultiplayerAdmitted)
                SimulationAgreement.ReportFault(PathfindingPlugin.PluginGuid, SlotlessLadderCandidate.MultiplayerId,
                    cause, message, error);
        }
    }
}
