using System;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;

namespace Pathfinding.UnitCommands
{
    // Keep mod-specific input, planning and packets in the mod. APIShared retains
    // the native interception points and calls this explicit integration boundary.
    internal sealed unsafe partial class FormationRuntime
    {
        bool IFormationCommandHandler.IsDispatching => IsDispatching;
        bool IFormationCommandHandler.HasPendingFormation(TribeIssueOrderMoveHereEventArgs args)
        {
            lock (stateSync) return Enabled && pendingCommand?.Matches(args) == true && !pendingCommand.NativeDispatchObserved;
        }
        bool IFormationCommandHandler.HasPreparedFormation(TribeIssueOrderMoveHereEventArgs args)
        {
            lock (stateSync) return Enabled && activeCommand != null && activeCommand.Matches(args);
        }
        // A fully deferred command intentionally skips the native mover and its Post event.
        void IFormationCommandHandler.CompleteDeferredFormation(TribeIssueOrderMoveHereEventArgs args, int count)
        {
            lock (stateSync)
            {
                if (activeCommand == null || !activeCommand.Matches(args)) return;
                var evidence = FormationMoveSupport.Current;
                if (evidence?.Matches(args) == true)
                    evidence.FullyDeferred = count > 0 && count == activeCommand.ExpectedCount;
                ClearUnitAssignmentFrames(activeCommand);
                if (ReferenceEquals(commonGroupCommand, activeCommand)) commonGroupCommand = null;
                activeCommand = null;
                RecordFormationTargets(args, count);
            }
        }
        bool IFormationCommandHandler.TryChooseStandardFormationSlot(IntPtr manager, int spacing, int x, int y) =>
            TryChooseStandardFormationSlot(manager, spacing, x, y);
        bool IFormationCommandHandler.TryChooseAssassinFormationSlot(IntPtr manager, int spacing, int x, int y, out int tileId) =>
            TryChooseAssassinFormationSlot(manager, spacing, x, y, out tileId);
        long IFormationCommandHandler.CommonGroupMoveHook(IntPtr manager, int tribeId, short x, short y,
            short patrol, int newOrder, Func<long> original) =>
            CommonGroupMoveHook(manager, tribeId, x, y, patrol, newOrder, original);
        void IFormationCommandHandler.OnTribeIssueOrderMoveHere(TribeIssueOrderMoveHereEventArgs args) =>
            OnTribeIssueOrderMoveHere(args);
        void IFormationCommandHandler.OnUnitMoveHere(UnitMoveHereEventArgs args, (int X, int Y)? eventTile) =>
            OnUnitMoveHere(args, eventTile);
        void IFormationCommandHandler.ResetTransientState() => ResetTransientState();
        void IFormationCommandHandler.ClearRepairPreview()
        {
            ReleaseConsumptionWatch interrupted;
            lock (stateSync)
            {
                interrupted = releaseConsumptionWatch;
                releaseConsumptionWatch = null;
                supportHistory.Clear();
            }
            if (interrupted != null)
                LogFormationSupport("repair-interrupted", $"FORMATION_OBSERVATION_INCOMPLETE reason=resync operation={interrupted.OperationId} player={interrupted.Player}");
            ClearPreview();
        }
        void IFormationCommandHandler.DisableForProcess(string contract, Exception exception) =>
            DisableForProcess(contract, exception);
    }
}
