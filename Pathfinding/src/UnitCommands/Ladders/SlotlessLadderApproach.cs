namespace Pathfinding.UnitCommands
{
    // Plain data of the slotless ladder; free of game types so the admission batch and its offline
    // tests (FriendlyMoatMovement.Tests) compile it directly.
    internal sealed class SlotlessLadderRecord
    {
        internal readonly int Id;
        internal readonly uint GlobalId, Serial;
        internal volatile int Participants;

        internal SlotlessLadderRecord(int id, uint globalId, uint serial)
        {
            Id = id;
            GlobalId = globalId;
            Serial = serial;
        }
    }

    internal sealed class SlotlessLadderApproach
    {
        internal SlotlessLadderRecord Ladder;
        internal uint ActorGlobalId;
        internal int EntryTile, ExitTile;
        internal int EntryX, EntryY, TargetX, TargetY;
        internal bool AwaitingImmediate, Climbing;
        // The route graph's wet first stage to EntryX/EntryY (a Pathfinding PlanScope with its published
        // moat route), or null when the member walks to the entry on the normal movement path.
        // Typed as object so this file stays free of runtime types.
        internal object Stage;

        // The same admitted ladder leg toward another final tile of the target's component (G18 slot).
        // Only TargetX/Y change; the landing replan routes from the exit to whichever tile is stored.
        internal SlotlessLadderApproach WithTarget(int x, int y) => x == TargetX && y == TargetY ? this
            : new SlotlessLadderApproach
            {
                Ladder = Ladder, ActorGlobalId = ActorGlobalId, EntryTile = EntryTile, ExitTile = ExitTile,
                EntryX = EntryX, EntryY = EntryY, TargetX = x, TargetY = y, Stage = Stage
            };
    }
}
