using System;
using System.Collections.Generic;

namespace Pathfinding
{


    internal enum QueueCommandKind
    {
        Move,
        AttackUnit,
        AttackBuilding,
        ForceAttackBuilding
    }

    internal enum QueueVisualMarkerMode
    {
        Hidden,
        Move,
        Attack
    }

    internal static class QueueVisualContract
    {
        public const int MovementMarkerCategory = 0xAC;
        public const int MovementMarkerLayer = 0x12;
        public const int MovementMarkerVerticalOffset = -1;
        public const int MovementMarkerFlags = 0xA0022;
        public const int PatrolOnceFlagSpriteFirst = 0x138;
        public const int PatrolOnceFlagSpriteLast = 0x141;
        public const int PatrolOnceNumberSpriteFirst = 0x12E;
        public const int PatrolOnceNumberSpriteLast = 0x136;

        public static bool ShouldSuppressFlag(QueueVisualMarkerMode mode) =>
            mode == QueueVisualMarkerMode.Hidden;

        public static bool ShouldSuppressNumber(
            QueueVisualMarkerMode mode,
            bool showPageNumbers) =>
            mode == QueueVisualMarkerMode.Hidden || !showPageNumbers;

        public static bool IsPatrolOnceFlagSubmission(
            int category,
            int spriteId,
            int layer,
            int verticalOffset,
            int flags) =>
            category == MovementMarkerCategory &&
            layer == MovementMarkerLayer &&
            verticalOffset == MovementMarkerVerticalOffset &&
            flags == MovementMarkerFlags &&
            spriteId >= PatrolOnceFlagSpriteFirst &&
            spriteId <= PatrolOnceFlagSpriteLast;

        public static bool IsPatrolOnceNumberSubmission(
            int category,
            int spriteId,
            int layer,
            int verticalOffset,
            int flags) =>
            category == MovementMarkerCategory &&
            layer == MovementMarkerLayer &&
            verticalOffset == MovementMarkerVerticalOffset &&
            flags == MovementMarkerFlags &&
            spriteId >= PatrolOnceNumberSpriteFirst &&
            spriteId <= PatrolOnceNumberSpriteLast;
    }

    internal sealed class QueueCommand
    {
        public QueueCommand(QueueCommandKind kind, int argument1, int argument2, int argument3 = 0)
        {
            Kind = kind;
            Argument1 = argument1;
            Argument2 = argument2;
            Argument3 = argument3;
        }

        public QueueCommandKind Kind { get; }
        public int Argument1 { get; }
        public int Argument2 { get; }
        public int Argument3 { get; }

        public bool IsAttack => Kind != QueueCommandKind.Move;

        public bool HasSamePayload(QueueCommand other) =>
            other != null &&
            Kind == other.Kind &&
            Argument1 == other.Argument1 &&
            Argument2 == other.Argument2 &&
            Argument3 == other.Argument3;

        public override string ToString() =>
            $"{Kind}({Argument1},{Argument2},{Argument3})";
    }

    internal static class QueueCommandClassifier
    {
        public const int AttackUnitValue = 4;
        public const int AttackBuildingValue = 9;
        public const int ForceAttackBuildingValue = 36;

        public static bool TryClassifyTarget(int commandValue, out QueueCommandKind kind)
        {
            switch (commandValue)
            {
                case AttackUnitValue:
                    kind = QueueCommandKind.AttackUnit;
                    return true;
                case AttackBuildingValue:
                    kind = QueueCommandKind.AttackBuilding;
                    return true;
                case ForceAttackBuildingValue:
                    kind = QueueCommandKind.ForceAttackBuilding;
                    return true;
                default:
                    kind = default(QueueCommandKind);
                    return false;
            }
        }
    }

    internal sealed class QueueVisualSlot
    {
        public QueueVisualSlot(
            int pageNumber,
            int ordinal,
            QueueCommand command,
            bool isVanillaWaypoint,
            int nativeWaypointIndex,
            bool completed)
        {
            PageNumber = pageNumber;
            Ordinal = ordinal;
            Command = command ?? throw new ArgumentNullException(nameof(command));
            IsVanillaWaypoint = isVanillaWaypoint;
            NativeWaypointIndex = nativeWaypointIndex;
            Completed = completed;
        }

        public int PageNumber { get; }
        public int Ordinal { get; }
        public QueueCommand Command { get; }
        public bool IsVanillaWaypoint { get; }
        public int NativeWaypointIndex { get; }
        public bool Completed { get; private set; }

        public bool Complete()
        {
            if (Completed)
                return false;
            Completed = true;
            return true;
        }

    }

    internal sealed class QueueVisualPage
    {
        private readonly List<QueueVisualSlot> slots = new List<QueueVisualSlot>(9);

        public QueueVisualPage(int pageNumber)
        {
            PageNumber = pageNumber;
        }

        public int PageNumber { get; }
        public IReadOnlyList<QueueVisualSlot> Slots => slots;
        public bool IsFull => slots.Count == 9;
        public bool IsComplete => slots.Count != 0 && slots.TrueForAll(slot => slot.Completed);

        public void RemoveTail(int count) => slots.RemoveRange(slots.Count - count, count);

        public QueueVisualSlot Add(
            QueueCommand command,
            bool isVanillaWaypoint,
            int nativeWaypointIndex,
            bool completed)
        {
            if (IsFull)
                throw new InvalidOperationException("A visual queue page cannot contain more than nine slots.");

            QueueVisualSlot slot = new QueueVisualSlot(
                PageNumber,
                slots.Count + 1,
                command,
                isVanillaWaypoint,
                nativeWaypointIndex,
                completed);
            slots.Add(slot);
            return slot;
        }
    }

    internal sealed class TribeQueueState
    {
        private readonly Queue<QueueCommand> pending = new Queue<QueueCommand>();
        private readonly List<ExpectedMoveSignal> expectedMoveChores = new List<ExpectedMoveSignal>();
        private readonly List<ExpectedMoveSignal> expectedMoveEvents = new List<ExpectedMoveSignal>();
        private readonly List<QueueUnitIdentity> members;
        private readonly List<QueueVisualPage> visualPages = new List<QueueVisualPage>();
        private readonly Dictionary<QueueCommand, QueueVisualSlot> visualSlots =
            new Dictionary<QueueCommand, QueueVisualSlot>();
        private int currentVisualPageIndex;
        private int nextVisualPageNumber = 1;
        private int outstandingVisualCount;

        public TribeQueueState(
            uint tribeGlobalId,
            int maximumPendingCommands,
            IEnumerable<QueueUnitIdentity> members = null,
            int ownerPlayerId = 0,
            long cohortId = 0,
            int boundTribeId = 0)
        {
            if (maximumPendingCommands <= 0)
                throw new ArgumentOutOfRangeException(nameof(maximumPendingCommands));

            TribeGlobalId = tribeGlobalId;
            OwnerPlayerId = ownerPlayerId;
            CohortId = cohortId;
            BoundTribeId = boundTribeId;
            MaximumPendingCommands = maximumPendingCommands;
            this.members = members == null
                ? new List<QueueUnitIdentity>()
                : new List<QueueUnitIdentity>(members);
            this.members.Sort(QueueUnitIdentity.Compare);
        }

        public uint TribeGlobalId { get; private set; }
        public long CohortId { get; }
        public int BoundTribeId { get; private set; }
        public int OwnerPlayerId { get; }
        public IReadOnlyList<QueueUnitIdentity> Members => members;
        public int MaximumPendingCommands { get; }
        public int PendingCount => pending.Count;
        public int OutstandingVisualCount => outstandingVisualCount;
        public int ExpectedMoveChoreCount => expectedMoveChores.Count;
        public int ExpectedMoveEventCount => expectedMoveEvents.Count;
        public QueueCommand Active { get; private set; }
        public QueueCommand ExternalAttack { get; set; }
        public bool ExternalAttackNeedsRedispatch { get; private set; }
        public bool WaitForVanillaMovement { get; set; }
        public bool ActiveNeedsRedispatch { get; private set; }
        public int CurrentVisualPageNumber =>
            visualPages.Count == 0 ? 0 : visualPages[currentVisualPageIndex].PageNumber;
        public int CurrentVisualPageIndex => currentVisualPageIndex;
        public int VisualPageCount => visualPages.Count;
        public IReadOnlyList<QueueVisualPage> VisualPages => visualPages;
        public IReadOnlyList<QueueVisualSlot> CurrentVisualSlots =>
            visualPages.Count == 0
                ? Array.Empty<QueueVisualSlot>()
                : visualPages[currentVisualPageIndex].Slots;

        public bool MatchesTribe(uint globalId, int ownerPlayerId) =>
            TribeGlobalId == globalId && OwnerPlayerId == ownerPlayerId;

        public void RebindTribe(int tribeId, uint globalId)
        {
            bool changed = BoundTribeId != tribeId || TribeGlobalId != globalId;
            BoundTribeId = tribeId;
            TribeGlobalId = globalId;
            if (changed && Active != null)
                ActiveNeedsRedispatch = true;
            if (changed && ExternalAttack != null)
                ExternalAttackNeedsRedispatch = true;
        }

        public void ReplaceMembers(IEnumerable<QueueUnitIdentity> replacements)
        {
            members.Clear();
            if (replacements != null)
                members.AddRange(replacements);
            members.Sort(QueueUnitIdentity.Compare);
        }

        public bool RemoveMember(QueueUnitIdentity member) => members.Remove(member);

        public int SmallestUnitId => members.Count == 0 ? int.MaxValue : members[0].UnitId;

        public uint SmallestGlobalId => members.Count == 0 ? uint.MaxValue : members[0].GlobalId;

        public bool CanEnqueue => OutstandingVisualCount < MaximumPendingCommands;

        // Branches own their mutable progress containers, while immutable QueueCommand
        // instances are deliberately shared. This keeps splits cheap and independent.
        public TribeQueueState CloneForBranch(
            long cohortId,
            int tribeId,
            uint tribeGlobalId,
            IEnumerable<QueueUnitIdentity> branchMembers)
        {
            TribeQueueState clone = new TribeQueueState(
                tribeGlobalId,
                MaximumPendingCommands,
                branchMembers,
                OwnerPlayerId,
                cohortId,
                tribeId)
            {
                Active = Active,
                ExternalAttack = ExternalAttack,
                WaitForVanillaMovement = WaitForVanillaMovement,
                ActiveNeedsRedispatch = Active != null || ActiveNeedsRedispatch,
                ExternalAttackNeedsRedispatch = ExternalAttack != null || ExternalAttackNeedsRedispatch,
                currentVisualPageIndex = currentVisualPageIndex,
                nextVisualPageNumber = nextVisualPageNumber,
                outstandingVisualCount = outstandingVisualCount
            };

            foreach (QueueCommand command in pending)
                clone.pending.Enqueue(command);
            foreach (ExpectedMoveSignal signal in expectedMoveChores)
                clone.expectedMoveChores.Add(signal);
            foreach (ExpectedMoveSignal signal in expectedMoveEvents)
                clone.expectedMoveEvents.Add(signal);

            foreach (QueueVisualPage sourcePage in visualPages)
            {
                QueueVisualPage targetPage = new QueueVisualPage(sourcePage.PageNumber);
                clone.visualPages.Add(targetPage);
                foreach (QueueVisualSlot sourceSlot in sourcePage.Slots)
                {
                    QueueVisualSlot targetSlot = targetPage.Add(
                        sourceSlot.Command,
                        sourceSlot.IsVanillaWaypoint,
                        sourceSlot.NativeWaypointIndex,
                        sourceSlot.Completed);
                    if (!targetSlot.IsVanillaWaypoint)
                        clone.visualSlots.Add(targetSlot.Command, targetSlot);
                }
            }
            return clone;
        }

        public void MarkActiveRedispatched() => ActiveNeedsRedispatch = false;

        public void MarkExternalAttackRedispatched() => ExternalAttackNeedsRedispatch = false;

        public void CompleteExternalAttack()
        {
            ExternalAttack = null;
            ExternalAttackNeedsRedispatch = false;
        }

        public bool SharesMemberWith(IEnumerable<QueueUnitIdentity> candidates)
        {
            if (candidates == null)
                return false;

            foreach (QueueUnitIdentity candidate in candidates)
            {
                for (int index = 0; index < members.Count; index++)
                {
                    if (members[index].Equals(candidate))
                        return true;
                }
            }
            return false;
        }

        public IEnumerable<QueueCommand> PendingCommands => pending;

        internal bool HasSamePendingCommands(TribeQueueState other)
        {
            if (other == null || pending.Count != other.pending.Count)
                return false;
            // Concrete Queue enumerators are value types; no array snapshots or boxing.
            using (Queue<QueueCommand>.Enumerator left = pending.GetEnumerator())
            using (Queue<QueueCommand>.Enumerator right = other.pending.GetEnumerator())
            {
                while (left.MoveNext())
                {
                    if (!right.MoveNext() ||
                        !(ReferenceEquals(left.Current, right.Current) ||
                          (left.Current != null && left.Current.HasSamePayload(right.Current))))
                        return false;
                }
            }
            return true;
        }

        public bool TryEnqueue(QueueCommand command)
        {
            return TryEnqueue(command, out _);
        }

        public bool TryEnqueue(QueueCommand command, out QueueVisualSlot visualSlot)
        {
            if (command == null)
                throw new ArgumentNullException(nameof(command));
            // Include active commands and an imported Vanilla predecessor so the overlay can
            // always display every outstanding destination within the declared queue limit.
            if (OutstandingVisualCount >= MaximumPendingCommands)
            {
                visualSlot = null;
                return false;
            }

            pending.Enqueue(command);
            visualSlot = AddVisualSlot(command, false, 0, false);
            return true;
        }

        public QueueVisualSlot AddVanillaWaypoint(
            QueueCommand command,
            int nativeWaypointIndex,
            bool completed)
        {
            if (nativeWaypointIndex <= 0)
                throw new ArgumentOutOfRangeException(nameof(nativeWaypointIndex));
            return AddVisualSlot(command, true, nativeWaypointIndex, completed);
        }

        public bool UpdateVanillaVisualProgress(int currentWaypointIndex)
        {
            foreach (QueueVisualPage page in visualPages)
            {
                foreach (QueueVisualSlot slot in page.Slots)
                {
                    if (slot.IsVanillaWaypoint && slot.NativeWaypointIndex < currentWaypointIndex &&
                        slot.Complete())
                    {
                        outstandingVisualCount--;
                    }
                }
            }
            return AdvanceVisualPageIfComplete();
        }

        public bool CompleteVanillaVisuals()
        {
            foreach (QueueVisualPage page in visualPages)
            {
                foreach (QueueVisualSlot slot in page.Slots)
                {
                    if (slot.IsVanillaWaypoint && slot.Complete())
                        outstandingVisualCount--;
                }
            }
            return AdvanceVisualPageIfComplete();
        }

        public void ExpectMoveChore(QueueCommand command, int expiresAfterTick)
        {
            if (command == null)
                throw new ArgumentNullException(nameof(command));
            if (command.Kind != QueueCommandKind.Move)
                throw new ArgumentException("Only Move commands have waypoint chores.", nameof(command));

            expectedMoveChores.Add(new ExpectedMoveSignal(command, expiresAfterTick));
        }

        public bool TryConsumeExpectedMoveChore(QueueCommand command, int currentTick)
        {
            return TryConsumeExpectedMoveSignal(expectedMoveChores, command, currentTick);
        }

        public void ExpectMoveEvent(QueueCommand command, int expiresAfterTick)
        {
            if (command == null)
                throw new ArgumentNullException(nameof(command));
            if (command.Kind != QueueCommandKind.Move)
                throw new ArgumentException("Only Move commands have move-order events.", nameof(command));

            expectedMoveEvents.Add(new ExpectedMoveSignal(command, expiresAfterTick));
        }

        public bool TryConsumeExpectedMoveEvent(QueueCommand command, int currentTick)
        {
            return TryConsumeExpectedMoveSignal(expectedMoveEvents, command, currentTick);
        }

        private static bool TryConsumeExpectedMoveSignal(
            List<ExpectedMoveSignal> expectedSignals,
            QueueCommand command,
            int currentTick)
        {
            for (int index = expectedSignals.Count - 1; index >= 0; index--)
            {
                if (expectedSignals[index].ExpiresAfterTick < currentTick)
                    expectedSignals.RemoveAt(index);
            }

            for (int index = 0; index < expectedSignals.Count; index++)
            {
                if (!expectedSignals[index].Command.HasSamePayload(command))
                    continue;

                expectedSignals.RemoveAt(index);
                return true;
            }

            return false;
        }

        public bool TryActivateNext(out QueueCommand command)
        {
            if (Active != null || pending.Count == 0)
            {
                command = null;
                return false;
            }

            Active = pending.Dequeue();
            command = Active;
            return true;
        }

        internal void DiscardPending()
        {
            int remaining = pending.Count;
            if (remaining == 0) return;

            // Native predecessors are added before mod commands. Activated commands
            // leave the FIFO, so the pending commands occupy the visual tail.
            foreach (QueueCommand command in pending)
                visualSlots.Remove(command);
            outstandingVisualCount -= remaining;
            pending.Clear();

            while (remaining > 0)
            {
                int last = visualPages.Count - 1;
                QueueVisualPage page = visualPages[last];
                int removed = Math.Min(remaining, page.Slots.Count);
                page.RemoveTail(removed);
                if (page.Slots.Count == 0)
                    visualPages.RemoveAt(last);
                remaining -= removed;
            }
            nextVisualPageNumber = visualPages.Count == 0 ? 1 : visualPages[visualPages.Count - 1].PageNumber + 1;
        }

        public bool CompleteActive()
        {
            if (Active != null && visualSlots.TryGetValue(Active, out QueueVisualSlot slot) &&
                slot.Complete())
            {
                outstandingVisualCount--;
            }
            Active = null;
            ActiveNeedsRedispatch = false;
            return AdvanceVisualPageIfComplete();
        }

        private QueueVisualSlot AddVisualSlot(
            QueueCommand command,
            bool isVanillaWaypoint,
            int nativeWaypointIndex,
            bool completed)
        {
            QueueVisualPage page;
            if (visualPages.Count == 0 || visualPages[visualPages.Count - 1].IsFull)
            {
                page = new QueueVisualPage(nextVisualPageNumber++);
                visualPages.Add(page);
            }
            else
            {
                page = visualPages[visualPages.Count - 1];
            }

            QueueVisualSlot slot = page.Add(
                command,
                isVanillaWaypoint,
                nativeWaypointIndex,
                completed);
            if (!isVanillaWaypoint)
                visualSlots.Add(command, slot);
            if (!completed)
                outstandingVisualCount++;
            return slot;
        }

        private bool AdvanceVisualPageIfComplete()
        {
            int oldIndex = currentVisualPageIndex;
            while (currentVisualPageIndex + 1 < visualPages.Count &&
                visualPages[currentVisualPageIndex].IsComplete)
            {
                currentVisualPageIndex++;
            }
            bool changed = currentVisualPageIndex != oldIndex;
            if (!changed)
                return false;

            // Completed history no longer affects rendering after a page transition. Remove
            // it and its command lookup entries so long-running append/execute cycles stay bounded.
            for (int pageIndex = 0; pageIndex < currentVisualPageIndex; pageIndex++)
            {
                foreach (QueueVisualSlot slot in visualPages[pageIndex].Slots)
                {
                    if (!slot.IsVanillaWaypoint)
                        visualSlots.Remove(slot.Command);
                }
            }
            visualPages.RemoveRange(0, currentVisualPageIndex);
            currentVisualPageIndex = 0;
            return true;
        }

        public bool IsEmpty =>
            Active == null && pending.Count == 0 && ExternalAttack == null && !WaitForVanillaMovement;
    }

    internal sealed class ExpectedMoveSignal
    {
        public ExpectedMoveSignal(QueueCommand command, int expiresAfterTick)
        {
            Command = command;
            ExpiresAfterTick = expiresAfterTick;
        }

        public QueueCommand Command { get; }
        public int ExpiresAfterTick { get; }
    }

    internal static class QueueCohortOperations
    {
        public static bool TryEnqueueAtomically(
            IReadOnlyList<TribeQueueState> cohorts,
            QueueCommand command)
        {
            if (cohorts == null)
                throw new ArgumentNullException(nameof(cohorts));
            if (command == null)
                throw new ArgumentNullException(nameof(command));
            for (int index = 0; index < cohorts.Count; index++)
            {
                if (cohorts[index] == null || !cohorts[index].CanEnqueue)
                    return false;
            }
            for (int index = 0; index < cohorts.Count; index++)
            {
                if (!cohorts[index].TryEnqueue(command))
                    throw new InvalidOperationException("Atomic queue capacity changed during enqueue.");
            }
            return true;
        }
    }

    internal readonly struct QueueUnitIdentity : IEquatable<QueueUnitIdentity>
    {
        public QueueUnitIdentity(int unitId, uint globalId)
        {
            UnitId = unitId;
            GlobalId = globalId;
        }

        public int UnitId { get; }
        public uint GlobalId { get; }

        public bool Equals(QueueUnitIdentity other) =>
            UnitId == other.UnitId && GlobalId == other.GlobalId;

        public override bool Equals(object obj) =>
            obj is QueueUnitIdentity other && Equals(other);

        public override int GetHashCode() => (UnitId * 397) ^ unchecked((int)GlobalId);

        public static int Compare(QueueUnitIdentity left, QueueUnitIdentity right)
        {
            int byId = left.UnitId.CompareTo(right.UnitId);
            return byId != 0 ? byId : left.GlobalId.CompareTo(right.GlobalId);
        }

    }

    // Synchronized unit fields a Stop gathering decision reads: tribe (+0x2D4), owner (+0x92) and
    // the synchronized selection word (+0xAE, written by the Chore-16 handler 0x191250 as the player ID).
    internal readonly struct QueueStopUnit
    {
        public QueueStopUnit(int unitId, uint globalId, int tribeId, int ownerPlayerId, int selectedBy, bool alive)
        {
            Identity = new QueueUnitIdentity(unitId, globalId);
            TribeId = tribeId;
            OwnerPlayerId = ownerPlayerId;
            SelectedBy = selectedBy;
            Alive = alive;
        }

        public QueueUnitIdentity Identity { get; }
        public int TribeId { get; }
        public int OwnerPlayerId { get; }
        public int SelectedBy { get; }
        public bool Alive { get; }
    }

    internal readonly struct QueueStopMove
    {
        public QueueStopMove(QueueUnitIdentity identity, int sourceTribeId)
        {
            Identity = identity;
            SourceTribeId = sourceTribeId;
        }

        public QueueUnitIdentity Identity { get; }
        public int SourceTribeId { get; }
    }

    // A plain selection keeps every queue running: Chore 16 (handler 0x10960 -> 0x191250) puts all units with
    // +0xAE == player into one fresh tribe, and the queue then isolates its members again. The HUD Stop is the
    // player's explicit "stop the queues" command: a Stop to a tribe made only of units selected by its owner
    // first gathers the owner's other selected queue members into it, so Stop and every later command reach
    // the whole selection. Only synchronized fields decide, never the local selection (multiplayer).
    internal static class QueueStopSelectionGathering
    {
        public static bool TryPlan(
            int targetTribeId,
            int ownerPlayerId,
            IReadOnlyList<QueueStopUnit> units,
            Func<QueueUnitIdentity, bool> isQueued,
            List<QueueStopMove> moves)
        {
            moves.Clear();
            if (targetTribeId <= 0 || ownerPlayerId <= 0 || units == null || isQueued == null)
                return false;

            bool hasMember = false;
            for (int index = 0; index < units.Count; index++)
            {
                QueueStopUnit unit = units[index];
                if (!unit.Alive || unit.TribeId != targetTribeId)
                    continue;
                // An unselected member means the tribe is not the owner's selection (e.g. an AI or scripted Stop).
                if (unit.SelectedBy != ownerPlayerId)
                    return false;
                hasMember = true;
            }
            if (!hasMember)
                return false;

            for (int index = 0; index < units.Count; index++)
            {
                QueueStopUnit unit = units[index];
                if (unit.Alive && unit.TribeId > 0 && unit.TribeId != targetTribeId &&
                    unit.OwnerPlayerId == ownerPlayerId && unit.SelectedBy == ownerPlayerId &&
                    isQueued(unit.Identity))
                    moves.Add(new QueueStopMove(unit.Identity, unit.TribeId));
            }
            // Deterministic order on every peer: ascending unit IDs.
            moves.Sort((left, right) => QueueUnitIdentity.Compare(left.Identity, right.Identity));
            return moves.Count != 0;
        }
    }
}
