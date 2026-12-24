using System;
using APIShared.Units;
using BepInEx.Logging;
using Pathfinding.UnitCommands;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;

namespace Pathfinding
{
    // Preserve Pathfinding's command actions and their order inside the shared publisher scope.
    internal static class TribeCommandDispatchBoundary
    {
        private sealed class Dispatch
        {
            internal AssassinPathfindingRuntime Assassin;
            internal object Parent;
            internal int Epoch;
            internal UnitCommandPathRuntime Commands;
            internal bool Move;
            internal UnitCommandPathRuntime.MoveDispatchCheckpoint MoveCheckpoint;
            internal UnitCommandPathRuntime.TargetDispatchCheckpoint TargetCheckpoint;
        }

        private static ManualLogSource log;
        private static Action<TribeIssueOrderWithTargetEventArgs> reconcileQueue, cancelClimb, cancelMovement, cancelMarchPace;
        private static AssassinPathfindingRuntime assassin;
        private static bool registered;

        internal static bool IsAvailable => registered && TribeCommandEvents.IsAvailable;
        internal static bool QueueHooksApplied => IsAvailable;
        internal static bool IsDispatching => registered && TribeCommandEvents.IsDispatching;
        internal static bool IsMovingTribe(int tribe) => registered && TribeCommandEvents.IsMovingTribe(tribe);

        internal static void BindAssassin(AssassinPathfindingRuntime owner) => assassin = owner;
        internal static void BindClimb(Action<TribeIssueOrderWithTargetEventArgs> callback) => cancelClimb = callback;
        internal static void BindMovement(Action<TribeIssueOrderWithTargetEventArgs> callback) => cancelMovement = callback;
        internal static void BindQueue(Action<TribeIssueOrderWithTargetEventArgs> callback) => reconcileQueue = callback;
        internal static void BindMarchPace(Action<TribeIssueOrderWithTargetEventArgs> callback) => cancelMarchPace = callback;

        internal static void Initialize(ManualLogSource logger)
        {
            if (registered) return;
            log = logger;
            if (!TribeCommandEvents.TryRegister(PathfindingPlugin.PluginGuid, "tribe-command-scope",
                    Begin, Returned, End, AcceptedTarget, out string reason))
                throw new InvalidOperationException(reason);
            registered = true;
        }

        private static object Begin(int tribe, bool move)
        {
            var state = new Dispatch { Assassin = assassin, Commands = UnitCommandPathAPI.Runtime, Move = move };
            state.Parent = state.Assassin?.EnterCommandDispatch(out state.Epoch);
            try
            {
                if (move) state.MoveCheckpoint = state.Commands?.CaptureMoveDispatch() ?? default;
                else state.TargetCheckpoint = state.Commands?.CaptureTargetDispatch() ?? default;
                return state;
            }
            catch
            {
                state.Assassin?.LeaveCommandDispatch(state.Parent, state.Epoch);
                throw;
            }
        }

        private static long Returned(object context, long result)
        {
            var state = (Dispatch)context;
            if (!state.Move) return result;
            try { return state.Commands?.CommitClimbingMoves(result) ?? result; }
            catch (Exception error) { Report("climbing-move", error); return result; }
        }

        private static void End(object context)
        {
            var state = (Dispatch)context;
            try
            {
                if (state.Move) state.Commands?.CompleteMoveDispatch(state.MoveCheckpoint);
                else state.Commands?.CompleteTargetDispatch(state.TargetCheckpoint);
            }
            finally { state.Assassin?.LeaveCommandDispatch(state.Parent, state.Epoch); }
        }

        private static void AcceptedTarget(TribeIssueOrderWithTargetEventArgs args)
        {
            if (!IsAvailable || args.Phase != EventHookPhase.Pre || args.SkipOriginalFunction) return;
            try { reconcileQueue?.Invoke(args); }
            catch (Exception error) { Report("queue", error); }
            if (args.SkipOriginalFunction) return;
            // Preserve the former logical order, but run after ALL mutable Pre handlers.
            try { UnitCommandPathAPI.Runtime?.CancelClimbingMoves(args); }
            catch (Exception error) { Report("climbing-move-cancel", error); }
            try { cancelClimb?.Invoke(args); }
            catch (Exception error) { Report("climb", error); }
            try { cancelMovement?.Invoke(args); }
            catch (Exception error) { Report("movement", error); }
            try { cancelMarchPace?.Invoke(args); }
            catch (Exception error) { Report("march-pace", error); }
        }

        private static void Report(string feature, Exception error)
        {
            try { Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/accepted-target/" + feature,
                "Final target preparation failed; the native dispatch remains unchanged: " + error); }
            catch { }
        }
    }
}
