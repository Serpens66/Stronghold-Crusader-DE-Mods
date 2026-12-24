using System;
using System.IO;
using System.Threading;
using APIShared.Multiplayer;
using APIShared.Simulation;
using APIShared.WorldMutations;

namespace BugfixesAndQoL.TrappedUnitRescue
{
    internal sealed partial class TrappedUnitRescueFeature
    {
        private byte[] frozenResync;
        private bool resyncCommitted,resyncHasState;
        private sealed class PreparedResync
        {
            internal WorkerRecoveryService.PreparedResync Workers;
            internal GeneralRescueObserver.PreparedResync Observer;
            internal IdleEscapeOwner Idle;
        }
        private bool RegisterResyncState(out string reason)
        {
            // Freeze before APIShared suspends WorldMutation reads (order0), then
            // resume after it publishes the repaired local generation (order0).
            return MultiplayerResync.TryRegister<PreparedResync>(ownerGuid,"trapped-unit-rescue-state",1,
                RescueResyncCodec.MaximumBytes,CaptureResyncState,PrepareResyncState,CommitResyncState,out reason,
                started: SuspendForResync, completed: ResumeAfterResync, order: 100, freeze: FreezeForResync, captureAtStart: true);
        }
        // GroundEnabled intentionally returns false inside the repair fence.
        // Use the admitted mission decision here. Mounted correction is independent.
        private bool RepairsGround => Volatile.Read(ref current)?.Mode.IsRealMultiplayer == true &&
            Volatile.Read(ref agreedGround) && Volatile.Read(ref multiplayerConfigured);

        private void FreezeForResync()
        {
            frozenResync=null;resyncCommitted=false;
            if (!RepairsGround) return;
            if (!Ready) throw new InvalidOperationException("Agreed rescue state is unavailable.");
            if(!generalObserver.CanFreezeResync || !workers.TryCaptureResync(out var owned) || !idleEscapes.TryCaptureResync(out var idle) ||
                !generalObserver.TryCapturePending(out var pending) || !generalObserver.TryCaptureGeometry(out var geometry) ||
                !RescueResyncCodec.TryEncode(owned,idle,pending,geometry,out frozenResync))
                throw new InvalidDataException("The complete rescue state could not be frozen at repair start.");
        }
        private void SuspendForResync()
        {
            if(Volatile.Read(ref current)?.Mode.IsRealMultiplayer!=true)return;
            MountedScannerEarlyProvider.SetEnabled(false);fixes?.SetWorkerGuardEnabled(false);
            generalObserver?.SetSession(0);generalObserver?.ClearPending();
        }
        private byte[] CaptureResyncState()=>frozenResync??Array.Empty<byte>();
        private PreparedResync PrepareResyncState(ReadOnlyMemory<byte> bytes)
        {
            if (!RepairsGround && bytes.IsEmpty) return null;
            if (!RepairsGround || bytes.IsEmpty) throw new InvalidDataException("Rescue repair participation differs.");
            if(!Ready || !RescueResyncCodec.TryDecode(bytes.ToArray(),out var decoded) ||
                !workers.TryPrepareResync(decoded.Workers,out var owned) ||
                !IdleEscapeOwner.TryPrepareResync(decoded.Idle,idleEscapeWorld,out var idle) ||
                !idleEscapes.HasSameConfiguration(idle) ||
                !generalObserver.TryPrepareResync(decoded.Pending,decoded.Geometry,out var observer))
                throw new InvalidDataException("Invalid complete rescue repair state.");
            return new PreparedResync{Workers=owned,Observer=observer,Idle=idle};
        }
        private void CommitResyncState(PreparedResync state)
        {
            resyncHasState=state!=null;
            if(state!=null)
            {
                workers.CommitResync(state.Workers);generalObserver.CommitResync(state.Observer);
                idleEscapes=state.Idle;runtime.Workers=workers.Supervisor;runtime.IdleEscapes=idleEscapes;
            }

            frozenResync=null;resyncCommitted=true;
        }
        private void ResumeAfterResync()
        {
            var mission=Volatile.Read(ref current);
            if(mission?.Mode.IsRealMultiplayer!=true)return;
            if(!RepairsGround)
            {
                resyncCommitted=false;
                MountedScannerEarlyProvider.RecheckPublishedContracts();
                if(ValidateAgreedContracts(mission))RefreshMountedCorrection(mission);
                return;
            }
            if(!Ready || !resyncCommitted || !WorldMutationEvents.TryGetCurrentWorld(out long session,out long generation) ||
                session!=mission.SessionId || !SimulationTickEvents.TryGetCurrentTick(out int tick))
                throw new InvalidOperationException("Rescue repair did not publish the current world and state.");
            workers.RebindResyncWorld(session,generation,tick);
            MountedScannerEarlyProvider.RecheckPublishedContracts();fixes.RecheckPublishedHooks();
            if(!ValidateAgreedContracts(mission))return;
            RefreshSession();
            if(resyncHasState && !idleEscapes.RebindResync(session,generation,generalObserver.GetOrderSerial))
                throw new InvalidOperationException("Rescue idle receipts could not bind the repaired world.");
            RefreshMountedCorrection(mission);resyncCommitted=false;
        }
    }
}
