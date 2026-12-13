using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Hooks.Transaction;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private readonly HashSet<HookTransaction> publishedCommandTransactions = new HashSet<HookTransaction>();
        private CommitResult CommitPermanentHooks(HookTransaction candidate, string feature)
        {
            // Throws before any byte is written if a foreign patch lies inside a span; the caller's
            // catch then releases the unpublished candidate as before.
            CommitResult result = Shared.NativePatchGuard.Commit(candidate, feature);
            // RollbackAndThrow handles failed, unpublished transactions inside RedBird.
            // Every returned committed transaction is retained before further validation.
            publishedCommandTransactions.Add(candidate);
            return result;
        }
        private bool IsPublished(HookTransaction transaction) =>
            transaction != null && publishedCommandTransactions.Contains(transaction);
        private void RollbackUnpublishedTransaction(HookTransaction transaction)
        {
            if (transaction != null && !IsPublished(transaction)) transaction.Dispose();
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void FastPlayerMoveDelegate(IntPtr manager, int tribe, int x, int y, int patrol, int flags);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void FastChoreDelegate();
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void FastAppendDelegate(IntPtr manager, int tribe, ushort x, ushort y, int index, short mode);

        internal sealed class TraversalCommandHooks
        {
            internal FastPlayerMoveDelegate Move;
            internal FastChoreDelegate Target;
            internal FastAppendDelegate Append;
        }
        private TraversalCommandHooks traversalCommandHooks;
        // Player move wrapper (Chore 17 consumer 10AE0): writes tribe+56C, then calls 11B520.
        private const int PlayerMoveRva = 0x196100;
        private const string PlayerMoveEntryBytes = "48 83 EC 48 48 63 C2 4C 8D 1D 12 06 B3 07";

        internal FastAppendDelegate queueAppendProvider;
        internal FastChoreDelegate queueTargetProvider;
        internal Action<SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs> queueMoveEvent;
        internal Func<SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs, bool> queueDefersMove;
        internal Action<SHCDESE.EventAPI.Tribes.TribeIssueOrderWithTargetEventArgs> queueTargetEvent;
        internal Action<SHCDESE.EventAPI.Tribes.TribeIssueOrderWithTargetEventArgs, long> queueTargetAppliedEvent;
        private FastAppendDelegate traversalAppendProvider;
        private FastChoreDelegate traversalTargetProvider;
        private FastPlayerMoveDelegate nativePlayerMove, traversalMoveProvider;
        // Native detour barriers: providers may come from other assemblies. An exception
        // never unwinds into CrusaderDE; Vanilla runs once unless a provider already reached it.
        [ThreadStatic] private static long playerMoveEntries, appendEntries, targetEntries;
        private static FastPlayerMoveDelegate CountPlayerMove(FastPlayerMoveDelegate native) =>
            (manager, tribe, x, y, patrol, flags) => { playerMoveEntries++; native(manager, tribe, x, y, patrol, flags); };
        private static FastAppendDelegate CountAppend(FastAppendDelegate native) =>
            (manager, tribe, x, y, index, mode) => { appendEntries++; native(manager, tribe, x, y, index, mode); };
        private static FastChoreDelegate CountTarget(FastChoreDelegate native) =>
            () => { targetEntries++; native(); };
        internal void DispatchPlayerMove(IntPtr manager, int tribe, int x, int y, int patrol, int flags)
        {
            // Before Fast capture or 196100's tribe+56C write: a rejected destination must not
            // supersede queued work or mutate the previous native order.
            if (IsForbiddenMoveTarget(tribe, x, y)) return;
            long entries = playerMoveEntries;
            ManualPlayerMoveFrame parentPlayerMove = manualPlayerMove;
            // 196100 ignores its first argument (Vanilla's Chore-17 handler 10AE0 passes the unit
            // manager 67E8400) and always writes the tribe manager's +56C for this tribe.
            bool preserve = manualAdmissionReady && nativeTribeManager != IntPtr.Zero && tribe > 0 && tribe < MaximumTribeCount;
            ushort* movementMode = preserve ? (ushort*)((byte*)nativeTribeManager + tribe * TribeRecordSize + 0x56C) : null;
            ushort previousMode = preserve ? *movementMode : (ushort)0;
            manualPlayerMove = new ManualPlayerMoveFrame { Valid = preserve, Tribe = tribe };
            try
            {
                if (TraversalEnabled && traversalMoveProvider != null) traversalMoveProvider(manager, tribe, x, y, patrol, flags);
                else nativePlayerMove(manager, tribe, x, y, patrol, flags);
            }
            catch (Exception ex)
            {
                ReportNativeDetourBarrier("196100-player-move", ex);
                if (playerMoveEntries != entries) return;
                try { nativePlayerMove(manager, tribe, x, y, patrol, flags); }
                catch (Exception fallback) { ReportNativeDetourBarrier("196100-player-move-fallback", fallback); }
            }
            finally
            {
                // 196100 updates this group flag before the 11B520 event. A fully
                // rejected order must preserve that earlier write as well.
                if (preserve && manualPlayerMove.Rejected)
                    *movementMode = previousMode;
                manualPlayerMove = parentPlayerMove;
            }
        }
        private FastAppendDelegate nativeAppend;
        private FastChoreDelegate nativeTarget;

        [ThreadStatic] private static Stack<bool> moveEventObservers;
        [ThreadStatic] private static Stack<int> moveEventDepths;
        [ThreadStatic] private static Stack<ManualRegionAdmissionBatch> moveAdmissionParents;
        [ThreadStatic] private static Stack<Action> targetCommandParents;
        [ThreadStatic] private static Stack<bool> targetEventObservers;
        [ThreadStatic] private static SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs pendingQueueMove;
        [ThreadStatic] private static SHCDESE.EventAPI.Tribes.TribeIssueOrderWithTargetEventArgs pendingQueueTarget;

        internal readonly struct MoveDispatchCheckpoint
        {
            internal readonly int Epoch, ObserverDepth, EventDepth, AdmissionDepth, ContextDepth;
            internal readonly object PlayerMoveArguments;
            private readonly ClimbingMoveBatch parentClimbingMoves;
            internal void RestoreClimbingMoves() => stagedClimbingMoves = parentClimbingMoves;
            internal readonly SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs ParentQueueMove;

            internal MoveDispatchCheckpoint(UnitCommandPathRuntime runtime)
            {
                Epoch = runtime.mapEpoch;
                ObserverDepth = moveEventObservers?.Count ?? 0;
                EventDepth = moveEventDepths?.Count ?? 0;
                AdmissionDepth = moveAdmissionParents?.Count ?? 0;
                ContextDepth = manualCommandContexts?.Count ?? 0;
                PlayerMoveArguments = manualPlayerMove.GroupArguments;
                parentClimbingMoves = stagedClimbingMoves;
                stagedClimbingMoves = null;
                ParentQueueMove = pendingQueueMove;
                pendingQueueMove = null;
            }
        }

        internal readonly struct TargetDispatchCheckpoint
        {
            internal readonly int Epoch, ObserverDepth, ParentDepth;
            internal readonly SHCDESE.EventAPI.Tribes.TribeIssueOrderWithTargetEventArgs ParentQueueTarget;

            internal TargetDispatchCheckpoint(UnitCommandPathRuntime runtime)
            {
                Epoch = runtime.mapEpoch;
                ObserverDepth = targetEventObservers?.Count ?? 0;
                ParentDepth = targetCommandParents?.Count ?? 0;
                ParentQueueTarget = pendingQueueTarget;
                pendingQueueTarget = null;
            }
        }

        internal MoveDispatchCheckpoint CaptureMoveDispatch() => new MoveDispatchCheckpoint(this);
        internal TargetDispatchCheckpoint CaptureTargetDispatch() => new TargetDispatchCheckpoint(this);

        internal void StageQueueMove(SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs args) =>
            pendingQueueMove = args;

        internal SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs ConsumeQueueMove()
        {
            var args = pendingQueueMove;
            pendingQueueMove = null;
            return args;
        }

        internal void StageQueueTarget(SHCDESE.EventAPI.Tribes.TribeIssueOrderWithTargetEventArgs args) =>
            pendingQueueTarget = args;

        internal void CompleteMoveDispatch(MoveDispatchCheckpoint checkpoint)
        {
            if (checkpoint.Epoch != mapEpoch) return;
            pendingQueueMove = checkpoint.ParentQueueMove;
            checkpoint.RestoreClimbingMoves();
            // Normal Post already closed this call. A later Pre veto or an exception can
            // leave frames behind. Unwind only this call's frames without simulating Post.
            if ((moveAdmissionParents?.Count ?? 0) > checkpoint.AdmissionDepth &&
                manualPlayerMove.GroupArguments is SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs args &&
                !ReferenceEquals(args, checkpoint.PlayerMoveArguments) && args.SkipOriginalFunction)
                manualPlayerMove.Rejected = true;

            while ((moveEventObservers?.Count ?? 0) > checkpoint.ObserverDepth) moveEventObservers.Pop();
            while ((moveEventDepths?.Count ?? 0) > checkpoint.EventDepth) moveEventDepths.Pop();
            try
            {
                while ((manualCommandContexts?.Count ?? 0) > checkpoint.ContextDepth) RestoreManualCommandContext();
            }
            finally
            {
                while ((moveAdmissionParents?.Count ?? 0) > checkpoint.AdmissionDepth)
                    EndManualGroupAdmission(moveAdmissionParents.Pop());
            }
        }

        internal void CompleteTargetDispatch(TargetDispatchCheckpoint checkpoint)
        {
            if (checkpoint.Epoch != mapEpoch) return;
            pendingQueueTarget = checkpoint.ParentQueueTarget;
            while ((targetEventObservers?.Count ?? 0) > checkpoint.ObserverDepth) targetEventObservers.Pop();
            while ((targetCommandParents?.Count ?? 0) > checkpoint.ParentDepth)
                targetCommandParents.Pop().Invoke();
        }

        internal void DispatchMoveEvent(SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs args)
        {
            if (args.Phase == SHCDESE.EventAPI.EventHookPhase.Pre)
            {
                if (!args.SkipOriginalFunction && IsForbiddenMoveTarget(args.TribeId, args.TileX, args.TileY))
                {
                    args.SkipOriginalFunction = true; args.ReturnValue = 0;
                    // Only this wrapper's first matching event owns its earlier +56C write.
                    // A nested rejected group command must not reject an accepted parent.
                    if (manualPlayerMove.Valid && !manualPlayerMove.GroupSeen && manualPlayerMove.Tribe == args.TribeId)
                    {
                        manualPlayerMove.GroupSeen = true; manualPlayerMove.GroupArguments = args; manualPlayerMove.Rejected = true;
                    }
                    // The Extender emits no Post for a skipped Pre; no scope stack was entered.
                    return;
                }
                bool alreadyVetoed = args.SkipOriginalFunction;
                ManualRegionAdmissionBatch admissionParent = BeginManualGroupAdmission(args);
                if (moveAdmissionParents == null) moveAdmissionParents = new Stack<ManualRegionAdmissionBatch>();
                moveAdmissionParents.Push(admissionParent);
                int depth = manualCommandContexts?.Count ?? 0;
                if (moveEventObservers == null) moveEventObservers = new Stack<bool>();
                if (moveEventDepths == null) moveEventDepths = new Stack<int>();
                moveEventObservers.Push(false); moveEventDepths.Push(depth);
                try
                {
                    formationRuntime?.OnTribeIssueOrderMoveHere(args);
                    PrepareDefaultGroupDestinations(args);
                    try { StageClimbingMoves(args, alreadyVetoed); }
                    catch (Exception exception) { TryLogDiagnosticFailure("climbing-move-stage", exception); }
                    if (args.SkipOriginalFunction)
                    {
                        moveEventObservers.Pop(); moveEventDepths.Pop();
                        EndManualGroupAdmission(moveAdmissionParents.Pop());
                        return;
                    }
                    queueMoveEvent?.Invoke(args);
                    if (!args.SkipOriginalFunction)
                    {
                        ObserveTribeMoveOrder(args);
                        moveEventObservers.Pop(); moveEventObservers.Push(true);
                    }
                    else
                    {
                        moveEventObservers.Pop(); moveEventDepths.Pop();
                        EndManualGroupAdmission(moveAdmissionParents.Pop());
                    }
                }
                catch
                {
                    while ((manualCommandContexts?.Count ?? 0) > depth) RestoreManualCommandContext();
                    if (args.SkipOriginalFunction)
                    {
                        moveEventObservers.Pop(); moveEventDepths.Pop();
                        EndManualGroupAdmission(moveAdmissionParents.Pop());
                    }
                    throw;
                }
            }
            else
            {
                bool observe = moveEventObservers?.Count > 0 && moveEventObservers.Pop();
                int depth = moveEventDepths?.Count > 0 ? moveEventDepths.Pop() : 0;
                try { if (observe) ObserveTribeMoveOrder(args); queueMoveEvent?.Invoke(args); }
                finally
                {
                    while ((manualCommandContexts?.Count ?? 0) > depth) RestoreManualCommandContext();
                    try
                    {
                        formationRuntime?.OnTribeIssueOrderMoveHere(args);
                        try { ReconcileMarchPaceAfterMove(args); }
                        catch (Exception exception) { TryLogDiagnosticFailure("march-pace", exception); }
                    }
                    finally { if (moveAdmissionParents?.Count > 0) EndManualGroupAdmission(moveAdmissionParents.Pop()); }
                }
            }
        }
        internal void DispatchTargetEvent(SHCDESE.EventAPI.Tribes.TribeIssueOrderWithTargetEventArgs args)
        {
            if (args.Phase == SHCDESE.EventAPI.EventHookPhase.Pre)
            {
                if (targetCommandParents == null) targetCommandParents = new Stack<Action>();
                if (targetEventObservers == null) targetEventObservers = new Stack<bool>();
                targetCommandParents.Push(CaptureTargetCommandContext());
                targetEventObservers.Push(false);
                try
                {
                    queueTargetEvent?.Invoke(args);
                    DeferSlotlessAttackReissue(args);
                    if (args.SkipOriginalFunction)
                    {
                        targetEventObservers.Pop(); targetCommandParents.Pop().Invoke();
                        return;
                    }
                    ObserveTribeTargetOrder(args);
                    targetEventObservers.Pop(); targetEventObservers.Push(true);
                }
                catch
                {
                    if (args.SkipOriginalFunction)
                    { targetEventObservers.Pop(); targetCommandParents.Pop().Invoke(); }
                    throw;
                }
            }
            else
            {
                bool observe = targetEventObservers?.Count > 0 && targetEventObservers.Pop();
                try
                {
                    var accepted = pendingQueueTarget;
                    pendingQueueTarget = null;
                    if (accepted != null && !accepted.SkipOriginalFunction)
                    {
                        try { queueTargetAppliedEvent?.Invoke(accepted, args.ReturnValue); }
                        catch (Exception exception) { TryLogDiagnosticFailure("target-queue-execution", exception); }
                    }
                    if (observe) ObserveTribeTargetOrder(args);
                }
                finally { if (targetCommandParents?.Count > 0) targetCommandParents.Pop()?.Invoke(); }
            }
        }
        private void DispatchAppend(IntPtr manager, int tribe, ushort x, ushort y, int index, short mode)
        {
            // Reject a newly appended forbidden waypoint before either queue provider records it.
            if (IsForbiddenMoveTarget(tribe, x, y)) return;
            long entries = appendEntries;
            try
            {
                if (queueAppendProvider != null) queueAppendProvider(manager, tribe, x, y, index, mode);
                else ContinueQueueAppend(manager, tribe, x, y, index, mode);
            }
            catch (Exception ex)
            {
                ReportNativeDetourBarrier("11C3A0-queue-append", ex);
                if (appendEntries != entries) return;
                try { nativeAppend(manager, tribe, x, y, index, mode); }
                catch (Exception fallback) { ReportNativeDetourBarrier("11C3A0-queue-append-fallback", fallback); }
            }
        }
        internal void ContinueQueueAppend(IntPtr manager, int tribe, ushort x, ushort y, int index, short mode)
        {
            if (traversalAppendProvider != null) traversalAppendProvider(manager, tribe, x, y, index, mode);
            else nativeAppend(manager, tribe, x, y, index, mode);
        }
        private void DispatchTarget()
        {
            long entries = targetEntries;
            try
            {
                if (traversalTargetProvider != null) traversalTargetProvider();
                else ContinueTraversalTarget();
            }
            catch (Exception ex)
            {
                ReportNativeDetourBarrier("12BF0-target-chore", ex);
                if (targetEntries != entries) return;
                try { nativeTarget(); }
                catch (Exception fallback) { ReportNativeDetourBarrier("12BF0-target-chore-fallback", fallback); }
            }
        }
        private void ContinueTraversalTarget()
        {
            if (queueTargetProvider != null) queueTargetProvider();
            else nativeTarget();
        }
        internal Func<bool> InstallQueueCommandHooks(ReadOnlySpan<byte> memory, ulong libraryBase,
            FastAppendDelegate append, FastChoreDelegate target)
        {
            if (nativeAppend != null) throw new InvalidOperationException("Queue command hooks already installed.");
            HookTransaction candidate = CreateOwnedHookTransaction();
            try
            {
                var targetHook = InstallConnectivityObserver(candidate, memory, libraryBase, 0x12BF0,
                    "40 53 48 83 EC 30 8B 05 F0 63 5E 08 C7 05 EE 63 5E 08 0F 00 00 00", (FastChoreDelegate)DispatchTarget);
                var appendHook = InstallConnectivityObserver(candidate, memory, libraryBase, 0x11C3A0,
                    "4C 63 5C 24 28 4C 63 D2 49 69 C2 88 06 00 00 49 69 D2 A2 01 00 00", (FastAppendDelegate)DispatchAppend);
                CommitResult result = CommitPermanentHooks(candidate, "Command queue hooks");
                nativeTarget = CountTarget(targetHook.Original);
                nativeAppend = CountAppend(appendHook.Original);
                ValidatePublishedCommandHooks(candidate);
                if (!result.IsCompleteSuccess || !targetHook.Committed || !appendHook.Committed)
                    throw new InvalidOperationException("Shared queue hooks failed their publication contract.");
                queueAppendProvider = append;
                queueTargetProvider = target;
                return Shared.NativePatchGuard.CaptureIntegrity(result.Installed, "Command queue hooks");
            }
            catch { RollbackUnpublishedTransaction(candidate); throw; }
        }
        internal void ContinueQueueTarget() => nativeTarget();

        internal TraversalCommandHooks InstallTraversalCommandHooks(ReadOnlySpan<byte> memory, ulong libraryBase,
            FastPlayerMoveDelegate move, FastChoreDelegate target, FastAppendDelegate append)
        {
            if (traversalCommandHooks != null) throw new InvalidOperationException("Traversal command hooks already registered with Pathfinding.");
            if (nativeAppend == null || nativeTarget == null) throw new InvalidOperationException("Main queue hook infrastructure unavailable.");
            // Manual group admission normally owns the published 196100 wrapper already; the
            // provider then only becomes its logical target.
            if (nativePlayerMove != null)
            {
                traversalCommandHooks = new TraversalCommandHooks {
                    Move = nativePlayerMove, Target = ContinueTraversalTarget, Append = nativeAppend };
                traversalMoveProvider = move;
                traversalTargetProvider = target;
                traversalAppendProvider = append;
                return traversalCommandHooks;
            }
            HookTransaction candidate = CreateOwnedHookTransaction();
            try
            {
                var moveHook = InstallConnectivityObserver(candidate, memory, libraryBase, PlayerMoveRva,
                    PlayerMoveEntryBytes, (FastPlayerMoveDelegate)DispatchPlayerMove);
                CommitResult result = CommitPermanentHooks(candidate, "Traversal command hook");
                nativePlayerMove = CountPlayerMove(moveHook.Original);
                var originals = new TraversalCommandHooks {
                    Move = nativePlayerMove, Target = ContinueTraversalTarget, Append = nativeAppend };
                traversalCommandHooks = originals;
                ValidatePublishedCommandHooks(candidate);
                if (!result.IsCompleteSuccess || !moveHook.Committed)
                    throw new InvalidOperationException("Traversal command hook failed its publication contract.");
                traversalMoveProvider = move;
                traversalTargetProvider = target;
                traversalAppendProvider = append;
                return originals;
            }
            catch { RollbackUnpublishedTransaction(candidate); throw; }
        }
    }
}
