using System.Collections.Generic;

namespace Pathfinding.UnitCommands
{
    // Plain data of the slotless ladder; free of game types so the admission batch and its offline
    // tests (FriendlyMoatMovement.Tests) compile it directly.
    internal sealed class SlotlessLadderRecord
    {
        internal readonly int Id;
        internal readonly uint GlobalId, Serial;
        internal volatile int Participants, WaitingParticipants;
        internal readonly int NativePortalId;

        internal SlotlessLadderRecord(int id, uint globalId, uint serial, int nativePortalId = 0)
        {
            Id = id;
            GlobalId = globalId;
            Serial = serial;
            NativePortalId = nativePortalId;
        }
    }

    // Shared only by the live approaches of one group. Never retain the reusable admission batch.
    internal sealed class LadderGroupSlots
    {
        internal int X, Y, Repeat;
        internal readonly HashSet<int> Assigned = new HashSet<int>();
    }

    internal sealed class SlotlessLadderApproach
    {
        internal SlotlessLadderRecord Ladder;
        internal uint ActorGlobalId;
        internal int EntryTile, ExitTile;
        internal int EntryX, EntryY, TargetX, TargetY;
        internal bool AwaitingImmediate, Climbing, Reserved, HasFinalMoveMarker;
        internal LinkedListNode<int> WaitingNode;
        // The route graph's wet first stage to EntryX/EntryY (a Pathfinding PlanScope with its published
        // moat route), or null when the member walks to the entry on the normal movement path.
        // Typed as object so this file stays free of runtime types.
        internal object Stage;
        // Planning only. Entries after the selected first portal, in traversal order.
        internal int[] SubsequentEntries;
        internal int LastExitTile;
        internal LadderGroupSlots GroupSlots;

        // The same admitted ladder leg toward another final tile of the target's component (G18 slot).
        // Only TargetX/Y change; the landing replan routes from the exit to whichever tile is stored.
        internal SlotlessLadderApproach WithTarget(int x, int y) => x == TargetX && y == TargetY ? this
            : new SlotlessLadderApproach
            {
                Ladder = Ladder, ActorGlobalId = ActorGlobalId, EntryTile = EntryTile, ExitTile = ExitTile,
                EntryX = EntryX, EntryY = EntryY, TargetX = x, TargetY = y, Stage = Stage,
                SubsequentEntries = SubsequentEntries, LastExitTile = LastExitTile
            };
    }
}
