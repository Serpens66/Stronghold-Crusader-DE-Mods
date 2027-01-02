using BepInEx.Logging;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.EventAPI.Units;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        internal void DispatchUnitMoveEvent(UnitMoveHereEventArgs args)
        {
            if (args.Phase == EventHookPhase.Pre)
            {
                // The Extender sends the incoming coordinates in Post, even when our
                // landing or group logic redirects the mutable Pre request.
                var eventTile = (args.TileX, args.TileY);
                // A skipped original has no Post, so nothing below may open a frame.
                if (HoldClimbingLadderman(args)) return;
                try { RedirectClimbingLanding(args); }
                catch (Exception exception) { TryLogDiagnosticFailure("climbing-landing", exception); }
                ApplyDefaultGroupDestination(args);
                formationRuntime?.OnUnitMoveHere(args, eventTile);
                SlotlessLadderApproach route = null;
                PlanScope stagePlan = null;
                Func<bool> scope = null;
                if (SlotlessLadderCandidate.Runtime != null)
                {
                    if (TryApplySlotlessGroupDestination(args, out var batch, out route))
                    {
                        long generation = batch.Generation;
                        scope = () => batch.Generation == generation && IsCurrentSlotlessGroupBatch(batch);
                    }
                    else if (TryApplySlotlessAttackDestination(args, out var attack, out route))
                        scope = () => IsCurrentSlotlessUnitAttack(attack);
                    else if (TryApplySlotlessBuildingAttackDestination(args, out attack, out route))
                        scope = () => IsCurrentSlotlessBuildingAttack(attack);
                    else if (TryApplyRouteGraphReplan(args, out route, out stagePlan))
                    {
                        long tick = CaptureCurrentGameTick(), epoch = mapEpoch;
                        if (route != null) scope = () => CaptureCurrentGameTick() == tick && mapEpoch == epoch;
                    }
                    // Route graph (WEG-05): a wet first stage to the ladder entry rides on the approach.
                    if (route != null) stagePlan = route.Stage as PlanScope;
                }
                // Bound at frame creation (ObserveUnitMoveOrder), before any callback can build frame.Plan.
                pendingStagePlan = stagePlan;
                try { ObserveUnitMoveOrder(args); }
                finally { pendingStagePlan = null; }
                UnitMoveFrame frame = unitMoveFrame;
                if (frame != null && ReferenceEquals(frame.Args, args))
                {
                    if (scope != null)
                    {
                        RecordLadderRedirect(args, route);
                        int unitId = args.UnitId;
                        frame.LadderApproach = route;
                        frame.LadderScopeCurrent = () => ReferenceEquals(unitMoveFrame, frame) && scope() &&
                            !args.SkipOriginalFunction && args.UnitId == unitId &&
                            args.TileX == route.EntryX && args.TileY == route.EntryY;
                    }
                }
            }
            else
            {
                try
                {
                    if (GetCurrentUnitMoveFrame() is { Parent: null } frame && frame.Args.UnitId == args.UnitId &&
                        activeAttackCommand == null)
                        manualAdmission?.RecordMarchMoveResult(args.UnitId, args.ReturnValue);
                    ObserveUnitMoveOrder(args);
                    ObserveClimbingMovePublication(args);
                }
                finally { formationRuntime?.OnUnitMoveHere(args); }
            }
        }

        // Route graph first stage of the UnitMoveHere being opened (DispatchUnitMoveEvent), consumed once.
        private PlanScope pendingStagePlan;

        internal void ObserveUnitMoveOrder(UnitMoveHereEventArgs args)
        {
            if (disposed)
                return;
            if (args.Phase == EventHookPhase.Pre)
            {
                UnitMoveFrame parent = GetCurrentUnitMoveFrame();
                if (parent != null)
                {
                    // A nested move changes search context, not terrain.
                    InvalidateMovementSearchData(terrain: false);
                }
                unitMoveFrame = new UnitMoveFrame(args, parent, mapEpoch,
                    CaptureCurrentGameTick(), activeMoveCommand,
                    MovementOptionsSnapshot.Capture(settings)) { StagePlan = pendingStagePlan };
                pendingStagePlan = null;
                try { PreparePlacement(unitMoveFrame); }
                catch (Exception ex) { TryLogDiagnosticFailure("placement-pre", ex); }
                if (activeMoveCommand != null)
                    activeMoveCommand.UnitMoveCalls++;
                return;
            }
            if (args.Phase != EventHookPhase.Post)
                return;

            // Post contains the ORIGINAL arguments, even if a Pre subscriber changed
            // them. Only synchronous LIFO identifies the invocation: matching coordinates
            // could accidentally close a parent whose input equals a child's original input.
            // Skipped originals emit no Post; discard those frames before restoring a parent.
            UnitMoveFrame frame = GetCurrentUnitMoveFrame();
            if (frame == null)
            {
                unitMoveFrame = null;
                return;
            }
            RestoreFailedRecovery(frame, args.ReturnValue);
            SynchronizePlacement(frame);
            FinishPlacement(frame.Placement, args.ReturnValue > 0);
            if (frame.Command != null)
            {
                frame.Command.UnitMoveCompleted++;
                if (args.ReturnValue > 0)
                    frame.Command.UnitMovePositive++;
                if (!frame.BuilderReached)
                {
                    frame.Command.UnitMoveWithoutBuilder++;
                    LogUnitWithoutBuilder(frame, args.ReturnValue);
                    if (args.ReturnValue > 0 && frame.Plan != null &&
                        frame.Plan.RouteStartX == frame.Args.TileX && frame.Plan.RouteStartY == frame.Args.TileY)
                        frame.Command.UnitMoveAlreadyArrived++;
                }
            }
            unitMoveFrame = frame.Parent;
            GetCurrentUnitMoveFrame();
        }

        internal UnitMoveFrame GetCurrentUnitMoveFrame()
        {
            while (unitMoveFrame != null &&
                (unitMoveFrame.Args.SkipOriginalFunction || unitMoveFrame.MapEpoch != mapEpoch ||
                 unitMoveFrame.Tick != CaptureCurrentGameTick() ||
                 !ReferenceEquals(unitMoveFrame.Command, activeMoveCommand)))
            {
                AbandonUnitMoveFrame(unitMoveFrame);
                unitMoveFrame = unitMoveFrame.Parent;
            }
            return unitMoveFrame;
        }

        internal void AbandonUnitMoveFrame(UnitMoveFrame frame)
        {
            FinishPlacement(frame.Placement, false);
            if (frame.Command != null)
                frame.Command.UnitMoveAbandoned++;
        }

        internal void ClearUnitMoveFrames()
        {
            while (unitMoveFrame != null)
            {
                AbandonUnitMoveFrame(unitMoveFrame);
                unitMoveFrame = unitMoveFrame.Parent;
            }
        }

        internal PlanScope GetUnitMovePlan(UnitMoveFrame frame, int unitId)
        {
            SynchronizePlacement(frame);
            if (frame == null || frame.Args.UnitId != unitId || unitId <= 0 ||
                unitId > MaximumUnitCount ||
                !APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) || unit == null ||
                !APIShared.UnitAccess.IsReallyAlive(unit) || !CanDigMoat(unit))
                return null;
            if (frame.Plan != null && frame.Plan.IdentityBound &&
                (frame.Plan.UnitGlobalId != unit->r_GlobalId || frame.Plan.PlayerId != unit->r_ControllableForPlayerId))
                return null;
            if (frame.Plan == null || frame.Plan.UnitId != unitId ||
                frame.Plan.TargetX != frame.Args.TileX || frame.Plan.TargetY != frame.Args.TileY)
            {
                PlanScope inherited = activePlan != null && activePlan.UnitId == unitId
                    ? activePlan : pendingPlan;
                if (inherited != null && (inherited.UnitId != unitId ||
                    (inherited.IdentityBound && (inherited.UnitGlobalId != unit->r_GlobalId ||
                     inherited.PlayerId != unit->r_ControllableForPlayerId)))) inherited = null;
                bool liveWorkHandoff = inherited != null && inherited.UnitId == unitId && inherited.MoatWorkMovement &&
                    inherited.MoatWorkSearch != null && inherited.MoatWorkSearch.CapturedTick == CaptureCurrentGameTick() &&
                    inherited.MoatWorkSearch.MapEpoch == mapEpoch && inherited.MoatWorkSearch.PlayerId == unit->r_ControllableForPlayerId;
                if (inherited != null && !liveWorkHandoff && (inherited.TargetX != frame.Args.TileX ||
                    inherited.TargetY != frame.Args.TileY))
                    inherited = null;
                PlanScope admitted = FindManualMoatPlan(unitId, frame.Args.TileX, frame.Args.TileY) ??
                    FindRouteStagePlan(frame, unitId, frame.Args.TileX, frame.Args.TileY);
                bool useAdmittedRoute = GetReusableQualifiedRoute(admitted, unit) != null;
                if (useAdmittedRoute) inherited = admitted;
                frame.InheritedPlan = inherited;
                frame.Plan = CopyMovementPlan(inherited, unitId, frame.Args.TileX, frame.Args.TileY);
                // A previous call's mode/qualification never authorizes a new call.
                frame.Plan.ModeObserved = false;
                frame.Plan.NativeGroundPrecheck = false;
                frame.Plan.FriendlyRouteQualified = useAdmittedRoute;
                frame.Plan.ManualMoatAdmission = useAdmittedRoute;
                GetNativeMovementStart(unit, out int startX, out int startY);
                frame.Plan.UnitGlobalId = unit->r_GlobalId;
                frame.Plan.IdentityBound = true;
                frame.Plan.PlayerId = unit->r_ControllableForPlayerId;
                frame.Plan.RouteStartX = startX;
                frame.Plan.RouteStartY = startY;
            }
            return frame.Plan;
        }

        internal static PlanScope CopyMovementPlan(PlanScope source, int unitId, int targetX, int targetY)
        {
            var result = new PlanScope(unitId, targetX, targetY);
            if (source == null || source.UnitId != unitId)
                return result;
            result.UnitGlobalId = source.UnitGlobalId;
            result.IdentityBound = source.IdentityBound;
            result.PlayerId = source.PlayerId;
            result.ModeObserved = source.ModeObserved;
            result.VanillaModeDetected = source.VanillaModeDetected;
            result.NativeGroundPrecheck = source.NativeGroundPrecheck;
            result.VanillaFailureProven = source.VanillaFailureProven;
            result.AttackMovementQualified = source.AttackMovementQualified;
            result.PostCombatRepath = source.PostCombatRepath;
            result.MoatWorkMovement = source.MoatWorkMovement;
            result.MoatWorkSearch = source.MoatWorkSearch;
            result.MoatWorkTargetTileId = source.MoatWorkTargetTileId;
            if (source.TargetX == targetX && source.TargetY == targetY)
            {
                result.QualifiedRoute = source.QualifiedRoute;
            }
            return result;
        }

        internal static void GetNativeMovementStart(GameUnit* unit, out int startX, out int startY)
        {
            bool current = unit->r_PathPlanStateBitFlags == 0 && unit->r_MovementSubstep == 8;
            startX = current ? unit->r_CurrentTilePositionX : unit->r_NextTilePositionX2;
            startY = current ? unit->r_CurrentTilePositionY : unit->r_NextTilePositionY2;
        }

        internal int EnableCompletedMoatModeForScopedMovement(IntPtr unitManager, int unitId)
        {
            int vanillaResult = originalUnitStandingOnCompletedMoat(unitManager, unitId);
            // Native detour barrier: no managed exception may unwind into the caller.
            // Vanilla already ran exactly once, so its result is the safe fallback.
            try { return ResolveScopedCompletedMoatMode(unitManager, unitId, vanillaResult); }
            catch (Exception ex)
            {
                ReportNativeDetourBarrier("mode-context", ex);
                return vanillaResult;
            }
        }

        private int ResolveScopedCompletedMoatMode(IntPtr unitManager, int unitId, int vanillaResult)
        {
            if (nativeManualProbe) return vanillaResult;
            UnitMoveFrame moveFrame = GetCurrentUnitMoveFrame();
            if (vanillaResult == 0 && moveFrame != null && unitManager == (IntPtr)nativeUnitManager &&
                (IsAdmittedAssassinClimber(unitId, moveFrame.Args.TileX, moveFrame.Args.TileY) ||
                 CanPublishAssassinClimbMove(unitId, moveFrame.Args)))
                *(int*)((byte*)nativePathManager + 0x88) = 1;
            SynchronizePlacement(moveFrame);
            if (!TraversalEnabled) return vanillaResult;
            return Traversal.ResolveScopedCompletedMoatModeTraversal(unitManager, unitId, vanillaResult, moveFrame);
        }

    }
}
