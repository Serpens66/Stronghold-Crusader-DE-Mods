using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        [ThreadStatic] internal static bool nativeManualProbe;
        [ThreadStatic] private static Stack<ManualCommandContext> manualCommandContexts;
        internal static Func<int, bool> AssassinClimbingAllowed;
        internal static AssassinPathfindingRuntime AssassinCursorRuntime;

        private static bool CanUseAssassinClimb(GameUnit* unit) =>
            (int)unit->r_UnitChimp == (int)SHCDESE.Interop.eChimps.CHIMP_TYPE_ARAB_ASSASIN &&
            AssassinClimbingAllowed?.Invoke(unit->r_ControllableForPlayerId) == true;
        private sealed class ManualCommandContext
        {
            internal MoveCommandScope Move;
            internal UnitMoveFrame Unit;
            internal PlanScope Plan, Pending;
        }

        internal void PushManualCommandContext()
        {
            if (manualCommandContexts == null) manualCommandContexts = new Stack<ManualCommandContext>();
            manualCommandContexts.Push(new ManualCommandContext {
                Move = activeMoveCommand, Unit = unitMoveFrame, Plan = activePlan, Pending = pendingPlan });
            unitMoveFrame = null;
        }

        internal void RestoreManualCommandContext()
        {
            ClearUnitMoveFrames();
            if (manualCommandContexts == null || manualCommandContexts.Count == 0)
            { activeMoveCommand = null; activePlan = pendingPlan = null; return; }
            ManualCommandContext previous = manualCommandContexts.Pop();
            activeMoveCommand = previous.Move; unitMoveFrame = previous.Unit;
            activePlan = previous.Plan; pendingPlan = previous.Pending;
        }

        private Action CaptureTargetCommandContext()
        {
            AttackCommandScope attack = activeAttackCommand;
            DirectFillCommandScope fill = activeDirectFillCommand;
            WetWallAttackScope wall = wetWallAttack;
            LadderPlacementScope placement = ladderPlacement;
            PlanScope plan = activePlan, pending = pendingPlan;
            UnitMoveFrame unit = unitMoveFrame;
            AttackApproachDiagnosticScope diagnostic = activeAttackApproachDiagnostic;
            BuildingApproachPerformanceScope approach = activeBuildingApproachPerformance;
            BuildingConsumerPerformanceScope consumer = activeBuildingConsumerPerformance;
            unitMoveFrame = null;
            return () => {
                ClearUnitMoveFrames();
                activeAttackCommand = attack; activeDirectFillCommand = fill;
                wetWallAttack = wall; ladderPlacement = placement;
                activePlan = plan; pendingPlan = pending; unitMoveFrame = unit;
                activeAttackApproachDiagnostic = diagnostic;
                activeBuildingApproachPerformance = approach; activeBuildingConsumerPerformance = consumer;
            };
        }

        // Complete FBCB9319 scratch closure of 18E1E0/E7C40/DF720/F4930:
        // context through its last 320800-entry queue, contiguous distance/stamp
        // grids, and F4930's rectangle helper. Cursor queries restore generations
        // together with their grids, so they cannot alter simulation state.
        internal const int NativeProbeManagerBytes = 0x3C886C;
        internal const int NativeProbeGridBytes = 0x139480;
        internal byte* nativeProbeGrid, nativeProbeRectangle;
        private readonly byte[] nativeProbeManagerBackup = new byte[NativeProbeManagerBytes];
        private readonly byte[] nativeProbeGridBackup = new byte[NativeProbeGridBytes];
        private readonly byte[] nativeProbeRectangleBackup = new byte[0x20];
        private readonly byte[] nativeProbeMemoryHelperBackup = new byte[0x18];
        // A probe batch covers consecutive probes with only managed code in between. Every probe
        // restores the exact scratch closure, so the closure captured before the batch's first
        // probe is still byte-identical before each later one and need not be copied again.
        // Never open a batch around native calls that may themselves change the closure.
        private int nativeProbeBatchDepth;
        private bool nativeProbeBatchSnapshot;
        internal void BeginNativeProbeBatch() => nativeProbeBatchDepth++;
        internal void EndNativeProbeBatch()
        {
            if (nativeProbeBatchDepth > 0 && --nativeProbeBatchDepth == 0)
                nativeProbeBatchSnapshot = false;
        }

        internal bool ProbeNativeManualPath(int unitId, int x, int y, bool fromMovementStart = false) =>
            ProbeNativeManualPath(unitId, x, y, out _, fromMovementStart);

        private bool ProbeNativeManualPath(int unitId, int x, int y, out bool usedLadder, bool fromMovementStart = false) =>
            ProbeNativeManualPath(unitId, x, y, out usedLadder, fromMovementStart, -1, -1);

        private bool ProbeManualAdmissionPath(int unitId, int x, int y, out bool usedLadder) =>
            ProbeNativeManualPath(unitId, x, y, out usedLadder, true, -1, -1, groupAdmission: true);

        private bool ProbeNativeManualPath(int unitId, int x, int y, out bool usedLadder, bool fromMovementStart,
            int simulatedStartX, int simulatedStartY, bool groupAdmission = false)
        {
            usedLadder = false;
            if (nativeManualProbe || (uint)x >= MapWidth || (uint)y >= MapWidth ||
                !APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) ||
                unit == null || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                nativePathManager == IntPtr.Zero || nativeProbeGrid == null ||
                nativeProbeRectangle == null || originalCentralMovementPlan == null)
                return false;
            // Admission only. Speculative starts, cursor queries and probes that
            // specifically need a ladder verdict must still run the native probe.
            if (groupAdmission && fromMovementStart && simulatedStartX < 0 &&
                AssassinCursorRuntime != null && CanUseAssassinClimb(unit))
            {
                GetNativeMovementStart(unit, out int sx, out int sy);
                if (AssassinCursorRuntime.TryProveGroupClimb(unit, sx, sy, x, y)) return true;
            }
            long measured = 0;
            Shared.DevDiag.Start(ref measured);
            byte* savedUnit = stackalloc byte[sizeof(GameUnit)];
            byte* manager = (byte*)nativePathManager;
            Buffer.MemoryCopy(unit, savedUnit, sizeof(GameUnit), sizeof(GameUnit));
            if (!nativeProbeBatchSnapshot)
            {
                Marshal.Copy(nativePathManager, nativeProbeManagerBackup, 0, NativeProbeManagerBytes);
                Marshal.Copy((IntPtr)nativeProbeGrid, nativeProbeGridBackup, 0, NativeProbeGridBytes);
                Marshal.Copy((IntPtr)nativeProbeRectangle, nativeProbeRectangleBackup, 0, 0x20);
                Marshal.Copy(nativePathManager - 0x18, nativeProbeMemoryHelperBackup, 0, 0x18);
                nativeProbeBatchSnapshot = nativeProbeBatchDepth > 0;
            }
            else Shared.DevDiag.Count("manual.probe.snapshotReused");
            bool previousProbe = nativeManualProbe;
            MoveCommandScope savedMove = activeMoveCommand;
            AttackCommandScope savedAttack = activeAttackCommand;
            DirectFillCommandScope savedFill = activeDirectFillCommand;
            MoatWorkSelectionScope savedWork = activeMoatWorkSelection;
            PlanScope savedPlan = activePlan, savedPending = pendingPlan;
            UnitMoveFrame savedFrame = unitMoveFrame;
            AttackApproachDiagnosticScope savedDiagnostic = activeAttackApproachDiagnostic;
            BuildingApproachPerformanceScope savedApproach = activeBuildingApproachPerformance;
            BuildingConsumerPerformanceScope savedConsumer = activeBuildingConsumerPerformance;
            nativeManualProbe = true;
            activeMoveCommand = null; activeAttackCommand = null; activeDirectFillCommand = null;
            activeMoatWorkSelection = null; activePlan = pendingPlan = null; unitMoveFrame = null;
            activeAttackApproachDiagnostic = null;
            activeBuildingApproachPerformance = null; activeBuildingConsumerPerformance = null;
            try
            {
                if (fromMovementStart || simulatedStartX >= 0)
                {
                    // 18E1E0 reads Current, while 196280 can start at Next2.
                    // The unit copy in finally restores all three fields.
                    int startX = simulatedStartX, startY = simulatedStartY;
                    if (simulatedStartX < 0) GetNativeMovementStart(unit, out startX, out startY);
                    if ((uint)startX >= MapWidth || (uint)startY >= MapWidth) return false;
                    int start = GameTileManagerAPI.Instance.GetTileId(startX, startY);
                    if (!IsValidTileId(start)) return false;
                    unit->r_CurrentTilePositionX = (ushort)startX;
                    unit->r_CurrentTilePositionY = (ushort)startY;
                    unit->r_CurrentPositionTileId = (uint)start;
                }
                return ProbeNativePathWithLadderSegments(manager, unit, unitId, x, y, out usedLadder);
            }
            finally
            {
                Buffer.MemoryCopy(savedUnit, unit, sizeof(GameUnit), sizeof(GameUnit));
                Marshal.Copy(nativeProbeManagerBackup, 0, nativePathManager, NativeProbeManagerBytes);
                Marshal.Copy(nativeProbeGridBackup, 0, (IntPtr)nativeProbeGrid, NativeProbeGridBytes);
                Marshal.Copy(nativeProbeRectangleBackup, 0, (IntPtr)nativeProbeRectangle, 0x20);
                Marshal.Copy(nativeProbeMemoryHelperBackup, 0, nativePathManager - 0x18, 0x18);
                activeMoveCommand = savedMove; activeAttackCommand = savedAttack;
                activeDirectFillCommand = savedFill; activeMoatWorkSelection = savedWork;
                activePlan = savedPlan; pendingPlan = savedPending; unitMoveFrame = savedFrame;
                activeAttackApproachDiagnostic = savedDiagnostic;
                activeBuildingApproachPerformance = savedApproach; activeBuildingConsumerPerformance = savedConsumer;
                nativeManualProbe = previousProbe;
                Shared.DevDiag.Stop(ref measured, "manual.probe");
            }
        }

        private readonly Dictionary<NativeCursorProbeKey, bool> nativeCursorAnswers = new Dictionary<NativeCursorProbeKey, bool>();
        private int nativeCursorAnswerTick = int.MinValue;
        private readonly struct NativeCursorProbeKey : IEquatable<NativeCursorProbeKey>
        {
            private readonly int unit, x, y, epoch;
            private readonly long revision, ruleVersion;
            private readonly ulong unitState, access, portals;
            internal NativeCursorProbeKey(int unit, int x, int y, int epoch, long revision, long ruleVersion,
                ulong state, ulong access, ulong portals)
            {
                this.unit = unit; this.x = x; this.y = y; this.epoch = epoch; this.revision = revision;
                this.ruleVersion = ruleVersion; unitState = state; this.access = access; this.portals = portals;
            }
            public bool Equals(NativeCursorProbeKey other) => unit == other.unit && x == other.x && y == other.y &&
                epoch == other.epoch && revision == other.revision && ruleVersion == other.ruleVersion &&
                unitState == other.unitState && access == other.access && portals == other.portals;
            public override bool Equals(object obj) => obj is NativeCursorProbeKey other && Equals(other);
            public override int GetHashCode() => unchecked(unit * 397 ^ x * 31 ^ y ^ (int)unitState ^
                (int)revision ^ epoch ^ (int)access ^ (int)portals ^ (int)ruleVersion);
        }
        private bool ProbeNativeCursorPath(int id, int x, int y, bool includeRouteGraph = false, bool fromMovementStart = false)
        {
            if (buildingPortalFingerprint.Reuse && activeBuildingCursorConnectivity != null)
                return ProbeNativeCursorPath(id, x, y, includeRouteGraph, ref buildingPortalFingerprint, fromMovementStart);
            var portalSearch = new PortalFingerprintCache();
            return ProbeNativeCursorPath(id, x, y, includeRouteGraph, ref portalSearch, fromMovementStart);
        }

        // includeRouteGraph: after the native probe, the member's route over the route graph (WEG-05,
        // moat and slotless ladders in any order) from the cursor pool. A sliced graph answer that is
        // still undecided is not cached; the warm field continues in a later frame.
        private bool ProbeNativeCursorPath(int id, int x, int y, bool includeRouteGraph, ref PortalFingerprintCache portalSearch,
            bool fromMovementStart = false)
        {
            if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null) return false;
            int tick = CaptureCurrentGameTick();
            if (!CanUseVanillaRegionRejection()) return fromMovementStart
                ? ProbeNativeManualPath(id, x, y, out _, fromMovementStart: true)
                : ProbeCursorWithRegionReject(id, unit, x, y, tick);
            // Supplemental paths carry live ground and actor-specific ladder evidence.
            // Neither the region rejection batch nor the legacy ladder cache owns it.
            if (HasMixedDryLadderCursorRoute(id, unit, x, y, fromMovementStart) &&
                ProbeNativeManualPath(id, x, y, out _, fromMovementStart: fromMovementStart)) return true;
            if (nativeCursorAnswerTick != tick || nativeCursorAnswers.Count >= 4096)
            {
                nativeCursorAnswers.Clear(); nativeCursorAnswerTick = tick;
            }
            // Cache-key fingerprint of the complete unit record, mixed eight bytes at a time.
            ulong state = 14695981039346656037UL;
            ulong* words = (ulong*)unit;
            int wordCount = sizeof(GameUnit) / sizeof(ulong);
            for (int i = 0; i < wordCount; i++) state = unchecked((state ^ words[i]) * 1099511628211UL);
            for (int i = wordCount * sizeof(ulong); i < sizeof(GameUnit); i++)
                state = unchecked((state ^ ((byte*)unit)[i]) * 1099511628211UL);
            ulong routeOptions = (CanUseAssassinClimb(unit) ? 1UL : 0UL) | (includeRouteGraph ? 2UL : 0UL) |
                (fromMovementStart ? 4UL : 0UL);
            state = unchecked((state ^ routeOptions) * 1099511628211UL);
            ulong portals = ReadLadderCursorFingerprint(unit, x, y, fromMovementStart, ref portalSearch);
            var key = new NativeCursorProbeKey(id, x, y, mapEpoch, placementRevision,
                APIShared.Pathfinding.RouteTileRules.Version, state, cursorDiplomacy, portals);
            if (nativeCursorAnswers.TryGetValue(key, out bool result))
            {
                return result;
            }
            result = fromMovementStart
                ? ProbeNativeManualPath(id, x, y, out _, fromMovementStart: true)
                : ProbeCursorWithRegionReject(id, unit, x, y, tick);
            bool undecided = false;
            if (!result && includeRouteGraph)
            {
                int remaining = GroupCommandRules.MemberMoatRouteBudget;
                bool refreshed = false;
                ManualRegionAdmission graph = ClassifyMemberRoute(unit, id, unit->r_ControllableForPlayerId, x, y, cursor: true,
                    fullField: false, ref remaining, ref refreshed, null, out _, out _);
                result = graph == ManualRegionAdmission.Reachable;
                undecided = graph == ManualRegionAdmission.Unknown;
            }
            if (result || !undecided) nativeCursorAnswers[key] = result;
            return result;
        }
        internal bool TryQualifyNativeMoatStart(PlanScope plan, out RouteProbeSummary summary)
        {
            summary = default;
            if (nativeManualProbe || !ManualCommandsEnabled || plan == null ||
                !APIShared.UnitAccess.TryGetById(plan.UnitId, out GameUnit* unit, out _) || unit == null ||
                !ManualCommandOwner.Is(unit->r_ControllableForPlayerId) ||
                !IsCompletedMoatTile(unchecked((int)unit->r_CurrentPositionTileId)) ||
                !ProbeNativeManualPath(plan.UnitId, plan.TargetX, plan.TargetY)) return false;
            plan.PlayerId = unit->r_ControllableForPlayerId;
            plan.UnitGlobalId = unit->r_GlobalId; plan.IdentityBound = true;
            summary = new RouteProbeSummary(plan.PlayerId) {
                RouteFound = true, AttackProbeEvaluated = true, ReachedWithMoat = true,
                StartRegion = pathRegionGrid[unit->r_CurrentPositionTileId],
                TargetRegion = pathRegionGrid[GameTileManagerAPI.Instance.GetTileId(plan.TargetX, plan.TargetY)] };
            return true;
        }

        internal bool ProbeNativeCursorConnectivity(int player, int start, int target, out RouteProbeSummary summary)
        {
            summary = new RouteProbeSummary(player);
            if (!ManualCommandsEnabled || !IsValidTileId(start) || !IsValidTileId(target) ||
                !ManualCommandOwner.Is(player)) return false;
            // The exact unit binding is supplied by TryQualifyNativeSelection. Other
            // native callers retain their own result instead of a synthetic PCL answer.
            BuildingCursorConnectivityScope binding = activeBuildingCursorConnectivity;
            if (binding == null || binding.PlayerId != player || binding.StartTile != start) return false;
            var destination = GameTileManagerAPI.Instance.GetTileVectorFromId(target);
            bool exactTile = (uint)destination.X < MapWidth && (uint)destination.Y < MapWidth &&
                GameTileManagerAPI.Instance.GetTileId(destination.X, destination.Y) == target;
            bool rejected = exactTile && RejectOrdinaryBuildingCursorPair(binding, start, target);
            bool reachable = !rejected && ProbeNativeCursorPath(binding.UnitId, destination.X, destination.Y);
            summary.AttackProbeEvaluated = true; summary.RouteFound = summary.ReachedWithoutMoat = reachable;
            return true;
        }

        private bool RejectOrdinaryBuildingCursorPair(BuildingCursorConnectivityScope binding, int start, int target)
        {
            if (!manualAdmissionReady || !cursorRejectContractReady || nativeManualProbe || !CanUseVanillaRegionRejection() ||
                nativePathManager == IntPtr.Zero || originalRegionPairReachability == null || activeDirectCursorMove != null ||
                activeLadderAttackProbe != null || activeAttackApproachDiagnostic != null ||
                activeMoatWorkSelection != null || activeMoveCommand != null || activeDirectFillCommand != null ||
                !APIShared.UnitAccess.TryGetById(binding.UnitId, out GameUnit* unit, out _) ||
                unit == null || !APIShared.UnitAccess.IsReallyAlive(unit) ||
                (int)unit->r_UnitChimp == (int)SHCDESE.Interop.eChimps.CHIMP_TYPE_ARAB_ASSASIN ||
                (tileFlags[start] & (CompletedMoatTileFlag | CursorSpecialStructureTileFlagMask)) != 0 ||
                (tileFlags[target] & (CompletedMoatTileFlag | CursorSpecialStructureTileFlagMask)) != 0 ||
                (uint)unit->r_CurrentTilePositionX >= MapWidth || (uint)unit->r_CurrentTilePositionY >= MapWidth ||
                GameTileManagerAPI.Instance.GetTileId(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) != start)
                return false;

            int source = unchecked((short)pathRegionGrid[start]);
            int destination = unchecked((short)pathRegionGrid[target]);
            if (source <= 0 || destination <= 0 || source == destination) return false;

            // ProbeNativeManualPath clears the search modes. For an ordinary cross-region
            // start 18E1E0 then requires E2610 before it can enter the builder.
            int mode = unchecked((short)unit->r_PathConnectionMode);
            var key = (binding.PlayerId, source, destination, mode);
            BuildingCursorDecision decision = binding.Decision;
            bool reuse = decision != null && decision.Tick >= 0 && decision.Tick == CaptureCurrentGameTick() &&
                decision.Epoch == mapEpoch && decision.PlacementRevision == placementRevision;
            bool originalRejected = reuse && decision.RejectedRegions?.Contains(key) == true;

            try
            {
                if (!originalRejected &&
                    QueryGroupRegionPreservingState(binding.PlayerId, source, destination, mode) != 0)
                    return false;

                // Admission to the full native tile probe still requires its
                // exact movement profile and live gate restrictions.
                if ((mode == (int)PathConnectionQueryMode.ExcludeLadderClimb || mode == (int)PathConnectionQueryMode.IncludeAll) &&
                    APIShared.Pathfinding.GroundPortals.TryGetNextComponent(binding.PlayerId, source, destination, out _))
                    return false;
                if (HasMixedDryLadderRoute(binding.UnitId, unit, start, target)) return false;
                if (originalRejected) return true;
                if (reuse)
                    (decision.RejectedRegions ??= new HashSet<(int, int, int, int)>()).Add(key);
                Shared.DevDiag.Count("manual.cursor.buildingRegionReject");
                return true;
            }
            catch (Exception)
            {
                // Optional shortcut. The full probe still owns the effective answer.
                return false;
            }
        }

        private int preferredKeepCursorWitness;

        internal bool TryQualifyNativeSelection(AttackCursorPairScope template, int[] ids, string token,
            out AttackCursorPairScope bound, out CursorGroupRouteSummary group)
        {
            bound = null; group = default; group.SelectionSignature = token;
            if (!ManualCommandsEnabled || !ManualCommandOwner.Is(template.PlayerId)) return false;
            // Tile probes run back to back with only managed reads between them. The building
            // branch runs native B70C0 between its probes and therefore keeps per-probe copies.
            bool batch = template.FallbackKind != CursorPairFallbackKind.BuildingApproach;
            bool directMove = template.FallbackKind == CursorPairFallbackKind.DirectTile;
            bool keepMove = directMove && template.BuildingId > 0;
            // Try the previous Keep witness first. The live probe still decides; a
            // moved, dead or deselected witness cannot authorize the target.
            int first = keepMove ? Math.Max(0, Array.IndexOf(ids, preferredKeepCursorWitness)) : 0;
            int tick = CaptureCurrentGameTick();
            var portalSearch = new PortalFingerprintCache { Reuse = true };
            Dictionary<(int Source, int Mode), bool> ladderStarts = null;
            // GRP-01/G13: melee witnesses of a stationary unit target use the click's contact rule.
            UnitAttackCursorRule unitAttackRule = batch ? CreateUnitAttackCursorRule(template) : null;
            using var cursorRejectScope = BeginCursorRejectBatch(batch, ids.Length);
            if (batch) BeginNativeProbeBatch();
            try
            {
                for (int offset = 0; offset < ids.Length; offset++)
                {
                    int index = first + offset;
                    if (index >= ids.Length) index -= ids.Length;
                    int id = ids[index];
                    if (!TryGetLivingControlledCursorUnit(id, template.PlayerId, out GameUnit* unit)) continue;
                    if (directMove && !CanWitnessGroundMove(unit)) continue;
                    if (template.FriendlyGroundMove && !CanUseAssassinClimb(unit)) continue;
                    group.SelectedUnits++;
                    bool canDig = CanDigMoat(unit);
                    if (canDig) group.DiggerUnits++;
                    bool climbing = IsActiveClimbingTransition(unit);
                    int sx = unit->r_CurrentTilePositionX, sy = unit->r_CurrentTilePositionY;
                    bool reachable;
                    if (climbing)
                        reachable = WitnessClimbingAction(id, unit, template, out sx, out sy);
                    else if (!batch)
                        reachable = originalBuildingCursorReachability != null &&
                            CallBuildingCursorWithRegions((IntPtr)GameBuildingManagerAPI.Instance.GetBuildingManager().Pointer, template.BuildingId, id) != 0;
                    else if (unitAttackRule != null && IsManualUnitAttackMelee(unit->r_UnitChimp))
                        reachable = WitnessUnitAttackContact(id, unit, unitAttackRule, ref portalSearch);
                    else
                    {
                        if (ids.Length > 1 && CanUseAssassinClimb(unit) && AssassinCursorRuntime?.RejectUnreachableCursorClimb(
                            unit, template.TargetX, template.TargetY, tick, placementRevision) == true &&
                            !CanProbeLadderAfterRejectedClimb(id, unit, template.TargetTileId, ref ladderStarts)) continue;
                        reachable = ProbeNativeCursorPath(id, template.TargetX, template.TargetY,
                            directMove && (canDig || CanClimbSlotlessLadders(unit)), ref portalSearch);
                    }
                    if (!reachable) continue;
                    var source = new SelectedCursorUnitSnapshot(id, sx, sy, climbing
                        ? GameTileManagerAPI.Instance.GetTileId(sx, sy) : unchecked((int)unit->r_CurrentPositionTileId), canDig);
                    bound = CreateCursorScopeForSnapshot(template, source);
                    group.LegallyReachableUnits = 1;
                    group.RepresentativeUnitId = id;
                    group.RepresentativeStartX = source.StartX;
                    group.RepresentativeStartY = source.StartY;
                    group.RepresentativeStartTileId = source.StartTileId;
                    group.RepresentativeCanDig = canDig;
                    if (keepMove) preferredKeepCursorWitness = id;
                    // Dispatch still visits every member from its own actual start.
                    break;
                }
            }
            finally { if (batch) EndNativeProbeBatch(); }
            group.AllowFallback = bound != null;
            if (bound != null) { bound.GroupCursorAuthorized = true; bound.GroupSelectionSignature = token; }
            return group.SelectedUnits > 0;
        }

        internal void PrepareNativeManualGroup(TribeIssueOrderMoveHereEventArgs args)
        {
            // A supported member admission already decided every member (GRP-01); its common-mover
            // entry replaces this whole-group native fallback.
            if (!ManualCommandsEnabled || args.SkipOriginalFunction ||
                (manualAdmission?.Supported == true && ReferenceEquals(manualAdmission.NativeArguments, args)) ||
                activeMoveCommand == null ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                !ManualCommandOwner.Is(tribe->r_PlayerIdOwner)) return;
            EnsureMoveCommandGroupSummary(activeMoveCommand);
            if (activeMoveCommand.UnitsOnMoatAtDispatch == 0 ||
                (uint)args.TileX >= MapWidth || (uint)args.TileY >= MapWidth) return;
            if (TraversalEnabled)
            {
                // Additional moat entry remains digger-only. A non-digger already
                // standing in a moat needs the independent native command path,
                // even while the traversal provider is active. Other addon groups
                // retain their existing precise/fast group routing.
                bool nativeOnlyMoatStarter = false;
                foreach (int unitId in activeMoveCommand.ActiveUnitIdsAtDispatch)
                    if (APIShared.UnitAccess.TryGetById(unitId, out GameUnit* unit, out _) &&
                        unit != null && APIShared.UnitAccess.IsReallyAlive(unit) &&
                        unit->r_ControllableForPlayerId == tribe->r_PlayerIdOwner &&
                        IsCompletedMoatTile(unchecked((int)unit->r_CurrentPositionTileId)) &&
                        !CanDigMoat(unit))
                    {
                        nativeOnlyMoatStarter = true;
                        break;
                    }
                if (!nativeOnlyMoatStarter) return;
            }
            // Consecutive probes with only managed code in between share one closure snapshot.
            BeginNativeProbeBatch();
            try
            {
                foreach (int unitId in activeMoveCommand.ActiveUnitIdsAtDispatch)
                    if (ProbeNativeManualPath(unitId, args.TileX, args.TileY))
                    {
                        activeMoveCommand.NativeCommonFallback = true;
                        return;
                    }
            }
            finally { EndNativeProbeBatch(); }
        }
        internal bool IsNativeManualGroupFlood(IntPtr manager, int player, int targetRegion, int x, int y)
        {
            MoveCommandScope command = activeMoveCommand;
            if (nativeManualProbe || command?.NativeCommonFallback != true || manager != nativePathManager ||
                unitMoveFrame != null ||
                (activePlan != null && (manualCommandContexts == null || manualCommandContexts.Count == 0 ||
                    !ReferenceEquals(activePlan, manualCommandContexts.Peek().Plan))) ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(command.TribeId, out GameTribe* tribe) || tribe == null ||
                tribe->r_PlayerIdOwner != player ||
                !APIShared.UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _) || leader == null)
                return false;
            int target = GameTileManagerAPI.Instance.GetTileId(command.TargetX, command.TargetY);
            return IsValidTileId(target) && targetRegion == pathRegionGrid[target] &&
                leader->r_CurrentTilePositionX == x && leader->r_CurrentTilePositionY == y;
        }
    }
}
