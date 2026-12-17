using System;
using System.Collections.Generic;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using static Pathfinding.UnitCommands.UnitCommandPathRuntime;
namespace Pathfinding.UnitCommands
{
    // First stage of a member's route in the route graph. Without Ladder the stage is the whole
    // route. With Ladder the member walks to (EntryX, EntryY), climbs ladder LadderId to
    // (ExitX, ExitY), and the landing replan decides the rest. StagePlan carries the published moat
    // route of a wet stage (target = stage end); a dry stage has none and uses the normal movement path.
    internal struct ManualRouteStage
    {
        internal bool Ladder;
        internal int LadderId, EntryX, EntryY, ExitX, ExitY;
        internal PlanScope StagePlan;
        internal int[] SubsequentEntries;
        internal int LastExitTile;
    }

    internal abstract unsafe class UnitCommandTraversalProvider
    {
        internal virtual void RefreshPlacementGateAccess(int player) { }
        internal virtual bool IsDryRallyEdge(int player, int from, int to, int direction) => false;
        internal virtual bool IsGroupMoatSlotEdge(int player, int from, int to, int direction) => false;
        // Friendly-moat movement (Pathfinding). Pathfinding owns the native hooks and calls these
        // only while TraversalEnabled; without the provider every hook keeps the Vanilla result.
        internal abstract void AttackApproachFloodTraversal(
            IntPtr pathManager, int tribeId, int targetContext, uint targetX, uint targetY,
            int requestedResults, int sourceRegion, int movementClass);
        internal abstract void BuildingApproachBuilderTraversal(
            IntPtr pathManager, int tribeId, int buildingId, int requestedResults,
            int sourceRegion, int movementClass);
        internal abstract void BuildingCandidateConsumerTraversal(
            IntPtr tribeManager, int tribeId, int builderVariant);
        internal abstract int ResolveAttackScopeRegionPairTraversal(AttackApproachDiagnosticScope scope,
            int movementClass, int sourceRegion, int targetRegion, int routeKind, int vanillaResult);
        internal abstract bool ProbeCursorConnectivityTraversal(int player, int start, int target, out RouteProbeSummary summary);
        internal abstract bool TryQualifySelectedGroupCursorRouteTraversal(
            AttackCursorPairScope template, int[] ids, string token,
            ref AttackCursorPairScope boundScope, out CursorGroupRouteSummary group);
        internal abstract DirectFillCommandScope CreateDirectFillCommandScopeTraversal(TribeIssueOrderWithTargetEventArgs args);
        internal abstract bool TryAllowDirectFillRegionPairTraversal(
            DirectFillCommandScope scope, int candidateRegion, int startRegion);
        internal abstract void LogDirectFillCommandTraversal(DirectFillCommandScope scope, TribeIssueOrderWithTargetEventArgs args);
        internal abstract bool CanReachPlacementThroughFriendlyMoatTraversal(int unitId, int x, int y);
        internal abstract void PrepareFriendlyMoatPlacementTraversal(UnitMoveFrame frame, PlacementBatch batch,
            GameUnit* unit, int player, int sx, int sy);
        internal abstract PlacementUnit CreateFriendlyMoatUnstackUnitTraversal(IntPtr manager, int id);
        internal abstract void FindUnstackPlaceTraversal(PlacementUnit scope, IntPtr manager, int x, int y);
        internal abstract bool TryGetMoatWorkRouteTraversal(
            MoatWorkSelectionScope scope, int targetX, int targetY,
            out RouteProbeSummary summary);
        internal abstract int BuildPathWithCompletedMoatRouteVariantTraversal(
            IntPtr pathManager, int movementClass, int movementProfile,
            PlanScope resolvedPlan, bool planResolved, bool reconstruction);
        internal abstract int SelectOwnerSafeGroupMoatModeTraversal(
            IntPtr tribeManager, int tribeId, int vanillaResult, MoveCommandScope command);
        internal virtual bool TryProbeShortManualMoatRoute(int playerId, GameUnit* unit, int targetX, int targetY) => false;

        internal virtual bool TryPrepareShortManualMoatRoute(PlanScope plan, GameUnit* unit) => false;

        // cursor: local UI (cursor witness, formation preview) uses the separate cursor pool and never
        // reads the simulation's rule journal, so it cannot warm or change simulation state (MP).
        // fullField (cursor only): expand the cursor-pool field completely like the click instead of the
        // per-frame slice; the one-shot formation preview must count exactly the members the click orders.
        internal virtual ManualRegionAdmission ClassifyManualMoatRoute(PlanScope plan, GameUnit* unit, ref int remaining, ref bool refreshed,
            bool cursor = false, bool fullField = false) =>
            ManualRegionAdmission.Unknown;
        // The route graph (Anforderungen WEG-05): moat edges only when moat is set, ladder edges for a
        // nonzero portal class (UnitCommandPathRuntime.ResolveLadderPortalClass). stage names the first
        // stage only; the default provider decides nothing.
        internal virtual ManualRegionAdmission ClassifyManualRoute(PlanScope plan, GameUnit* unit, bool moat, int portals,
            ref int remaining, ref bool refreshed, bool cursor, bool fullField, out ManualRouteStage stage)
        { stage = default; return ManualRegionAdmission.Unknown; }
        // G18: the admitted moat route to the clicked tile plus a dry suffix to the member's slot, audited live.
        internal virtual bool TryExtendManualMoatRoute(PlanScope admitted, GameUnit* unit, int x, int y, byte[] suffix,
            out PlanScope plan)
        { plan = null; return false; }
        internal virtual bool TryPrepareGroupMoatSlot(GameUnit* unit, int id, int player,
            int anchorX, int anchorY, int x, int y, PlanScope admitted, byte[] suffix, out PlanScope plan)
        { plan = null; return false; }
        internal abstract bool TryFindRequiredFriendlyRouteTraversal(
            PlanScope plan,
            bool exactTarget,
            bool allowReservedTarget,
            out RouteProbeSummary summary,
            bool evaluateMissing);
        internal abstract int ResolveScopedCompletedMoatModeTraversal(
            IntPtr unitManager, int unitId, int vanillaResult, UnitMoveFrame moveFrame);
        // Optional work policy. The command owner always tries the complete native selector first.
        internal virtual int FindDigWorkTarget(IntPtr tiles, int player, int unit, int vanillaResult) => vanillaResult;
        internal virtual bool TryAllowDigWorkRegion(MoatWorkSelectionScope scope, int region) => false;
        internal virtual bool TryGetDigWorkRoute(MoatWorkSelectionScope scope, int x, int y, out RouteProbeSummary summary)
        { summary = default; return false; }
        internal virtual PendingDigMoatTarget CreatePendingDigMoatTarget(MoatWorkSelectionScope scope, int moatId) => null;
        internal abstract void ResetMapState();
        internal virtual void ResetRepairDerivedState() => InvalidateFastMoatData();
        internal abstract bool TryPrepareGroundReconstruction(PlanScope plan, GameUnit* unit);
        internal abstract bool HasPendingUnit(int id, uint global);
        internal abstract bool RequiredOnly { get; }
        internal abstract bool Enabled { get; }
        // The shared route core runs although friendly moat traversal (Enabled) may be off.
        internal virtual bool EngineActive => Enabled;
        // Surface policy is independent of friendly-moat enablement and never persists in saves.
        internal virtual long GetMovementSurfaceRevision(RouteSurfaceClass surface) => 0;
        // Builder entry while the core runs without moat traversal; the default keeps Vanilla.
        internal virtual int BuildEngineRoute(UnitCommandPathRuntime runtime, IntPtr pathManager, int movementClass, int movementProfile,
            PlanScope resolvedPlan, bool planResolved, bool reconstruction) =>
            runtime.CallVanillaBuilder(pathManager, movementClass, movementProfile, reconstruction);
        internal abstract IMoatSearchKernel CreateKernel(int width, int height, MoatSearchEdge edge);
        internal abstract void InvalidateFastMoatData();
        // Terrain changed around one tile (native 3x3 tile/moat update): a provider may refresh
        // only the affected area. The default keeps the global invalidation.
        internal virtual void InvalidateFastMoatTile(int tile) => InvalidateFastMoatData();
        // Native mask rebuild (0xDAA50, FBCB9319): every tile's direction byte (0x51890D0) was
        // recomputed by 0xD86F0, which writes nothing else a traversal predicate reads. A provider
        // that observes those bytes itself may skip the global invalidation. Default: global.
        internal virtual void InvalidateFastMoatDirections() => InvalidateFastMoatData();
        // A formation group move (11B520 Pre) assigned these per-unit target tiles; 196280 later
        // moves each unit there. Simulation-deterministic, called once per formation command.
        // Arrays are owned by the caller and must not be kept. The default ignores the plan.
        internal virtual void ObserveFormationDestinations(int tribeId, int[] unitIds, uint[] globalIds, int[] targetX, int[] targetY) { }
        internal abstract void LogAndResetFastMoatMetrics();
        internal abstract bool HasFastFriendlyMoatBridge(int playerId, int startTileId, int targetTileId);
        internal abstract void RetainFastMoveDistribution(MoveCommandScope command);
        internal abstract bool HasFastFriendlyMoatBridgeForCells(
            int playerId, IList<int> starts, IList<int> targets);
        internal abstract bool TryProbeFastCursorRoute(int playerId, int startTileId, int targetTileId,
            out RouteProbeSummary summary);
        internal abstract void RecordFastSearch(
            WeightedMoatRouteSummary summary, long started, long nodesBefore);
        internal abstract void RecordFastFieldSearch(MoatCandidateField field, long started);
        internal abstract bool TryFindFastRequiredRoute(PlanScope plan, bool reserved, bool evaluateMissing, out RouteProbeSummary summary);
        internal abstract bool TryBuildMovementReachabilityEncoded(int player, int sx, int sy, int tx, int ty, bool reserved,
            out WeightedMoatRouteSummary summary, out WeightedMoatEncodedRoute route);
        internal abstract int[] ResolveMovementCandidates(MoatCandidateField precise, IList<int> starts,
            IList<int> targets, MoatSearchEdge edge, MoatSearchEdge terminal, out int expanded);
        internal abstract bool TryChooseFastFormation(IntPtr manager, int x, int y, out int tile);

        // Diagnostic readouts for the dedicated DEVDIAG build. Always declared, with neutral defaults, so a
        // diagnostic Pathfinding and an ordinary provider (or the reverse) stay binary compatible.
        internal virtual long CursorQueryCount => 0;
        internal virtual long CursorQueryTicks => 0;
        internal virtual long CursorTopologyTicks => 0;
        internal virtual string DescribeRejectedQueueWaypointTraversal(MoveCommandScope command) => "provider-diagnostics-unavailable";
    }
}
