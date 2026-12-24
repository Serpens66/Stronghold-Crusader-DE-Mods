using System;
using System.Collections.Generic;

namespace BugfixesAndQoL.TrappedUnitRescue
{
    internal sealed partial class GeneralRescueObserver
    {
        internal bool CanFreezeResync=>!IsRecovering && !HasOpenExternalCalls && !HasUnsettledReplans && batches.Count==0;
        internal sealed class PreparedResync
        {
            internal Dictionary<int,RescuePendingCandidate<UnitSnapshot>> Pending;
            internal Dictionary<int,RescuePendingGeometry> Geometry;
        }
        internal bool TryPrepareResync(RescuePendingCandidate<UnitSnapshot>[] pending,
            RescuePendingGeometry[] retainedGeometry,out PreparedResync state)
        {
            state=null;
            if(pending==null || retainedGeometry==null || pending.Length+retainedGeometry.Length>MaximumPending)return false;
            // Use the same admission as save restoration on an unpublished owner.
            // Stage methods have no native side effects or registrations.
            var prepared=new GeneralRescueObserver(access,null,null);
            prepared.StagePending(pending);prepared.StageGeometry(retainedGeometry);
            if(prepared.staged.Count!=pending.Length || prepared.stagedGeometry.Count!=retainedGeometry.Length)return false;
            state=new PreparedResync{Pending=prepared.staged,Geometry=prepared.stagedGeometry};return true;
        }
        internal void CommitResync(PreparedResync state)
        {
            ClearPending();externalOrders.Clear();externalOrderDepth=0;
            staged=state.Pending;stagedGeometry=state.Geometry;
        }
    }
}
