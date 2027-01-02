using System;
using System.Collections.Generic;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    // Runtime side of GroupCommandRules for Move. ResolveMoveMember is the ONLY per-member Move
    // decision: the cursor witness (TryQualifyMoveWitness), the click admission
    // (EvaluateMoveMembersByRule), the formation preview and due Shift moves all call it with
    // the same query. They differ only in how many members they ask and what they keep.
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        // 11B520 admission list (FIRE_EFFECTS, units.md): AI state 207 is never admitted.
        // Machine contract of FBCB9319; the Extender has no symbol for this state.
        private const int NativeGroupExcludedAiState = 207;

        internal struct MoveRuleQuery
        {
            internal int Tribe, Player, X, Y, Tile, TargetRegion;
            internal bool StructureTarget, MoatTarget;
            // Execution keeps region answers here; previews pass a private batch or null.
            internal ManualRegionAdmissionBatch Batch;
            // Cursor witness (Batch null): E2610 answers of this one synchronous call, keyed like the batch.
            internal Dictionary<(int Source, int Mode), bool> CursorRegions;
            internal bool Refreshed;
            internal Dictionary<(int Source, int Mode), bool> LadderStarts;
            // Click admission and formation preview only (G15): slotless ladders taken by earlier members
            // in dispatch order (DF720 ranking and capacity). Null for the cursor witness.
            internal RouteLadderLoad LadderLoad;
            // Formation preview (local UI, Tribe < 0): decided once per drag anchor and terrain revision,
            // so its moat fields expand completely like the click's; the cursor witness keeps its slice.
            internal bool Preview, DeferClimbers;
        }

        internal struct MoveMemberDecision
        {
            internal ManualRegionAdmission Decision;
            internal MemberExclusion Reason;
            internal MoveMemberTraits Traits;
            internal MoveRouteStages AcceptedBy;
            internal bool Climbs;
            internal int LandingX, LandingY;
            // Accepted by MoveRouteStages.GraphRoute: either a moat route to the target (MoatPlan) or a
            // first stage ending at a slotless ladder (SlotlessRoute, its wet stage in SlotlessRoute.Stage).
            internal PlanScope MoatPlan;
            internal SlotlessLadderApproach SlotlessRoute;
            internal int StartTile, Source;
            internal bool Accepted => Decision == ManualRegionAdmission.Reachable;
        }

        // Command-level preconditions. A failure names the exception that keeps native handling.
        private bool TryCreateMoveRuleQuery(int tribe, int player, int x, int y, ManualRegionAdmissionBatch batch,
            out MoveRuleQuery query, out NamedGroupException exception, bool requireManualCommands = true)
        {
            query = default;
            exception = NamedGroupException.None;
            if (requireManualCommands && !ManualCommandsEnabled) { exception = NamedGroupException.ManualCommandsDisabled; return false; }
            if ((uint)x >= MapWidth || (uint)y >= MapWidth || (x == 0 && y == 0))
            { exception = NamedGroupException.InvalidTarget; return false; }
            int tile = GameTileManagerAPI.Instance.GetTileId(x, y);
            if (!IsValidTileId(tile)) { exception = NamedGroupException.InvalidTarget; return false; }
            bool moat = IsCompletedMoatTile(tile);
            if (moat && (!TraversalEnabled || !ManualCommandsEnabled ||
                ResolveCompletedMoatRelationship(player, tile) != CompletedMoatRelationship.Friendly))
            { exception = NamedGroupException.MoatTileTarget; return false; }
            if (!moat && (movementTargetAvailability[y * MapWidth + x] == 0 ||
                (tileFlags[tile] & 0x30u) != 0 || unchecked((short)pathRegionGrid[tile]) <= 0))
            { exception = NamedGroupException.InvalidTarget; return false; }
            query = new MoveRuleQuery {
                Tribe = tribe, Player = player, X = x, Y = y, Tile = tile,
                TargetRegion = unchecked((short)pathRegionGrid[tile]),
                MoatTarget = moat,
                StructureTarget = (tileFlags[tile] & CursorSpecialStructureTileFlagMask) != 0,
                Batch = batch };
            return true;
        }

        private MoveMemberTraits ReadMoveMemberTraits(GameUnit* unit, in MoveRuleQuery query, out int start, out int source)
        {
            start = -1; source = 0;
            var traits = MoveMemberTraits.None;
            if (!APIShared.UnitAccess.IsReallyAlive(unit)) return traits;
            traits |= MoveMemberTraits.Living;
            if (unit->r_ControllableForPlayerId == query.Player) traits |= MoveMemberTraits.Controlled;
            if (query.Tribe <= 0 || unit->r_TribeId == query.Tribe) traits |= MoveMemberTraits.InTribe;
            if (unit->N000000DB != 0) traits |= MoveMemberTraits.GroupCommandable;
            if (IsStationarySiege((int)unit->r_UnitChimp)) traits |= MoveMemberTraits.StationarySiege;
            if (unit->N000000D8 != 0) traits |= MoveMemberTraits.NativeGroupMark;
            if (unit->r_AIState == NativeGroupExcludedAiState) traits |= MoveMemberTraits.NativeExcludedState;

            GetNativeMovementStart(unit, out int x, out int y);
            int current = unchecked((int)unit->r_CurrentPositionTileId);
            if ((uint)x < MapWidth && (uint)y < MapWidth) start = GameTileManagerAPI.Instance.GetTileId(x, y);
            bool coherent = IsValidTileId(start) && IsValidTileId(current) &&
                (uint)unit->r_CurrentTilePositionX < MapWidth && (uint)unit->r_CurrentTilePositionY < MapWidth &&
                GameTileManagerAPI.Instance.GetTileId(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) == current;
            if (!coherent) return traits;
            traits |= MoveMemberTraits.CoherentPosition;
            source = unchecked((short)pathRegionGrid[start]);
            const uint wall = (uint)TilePropertyFlag.IsWall;
            if (IsCompletedMoatTile(start) || IsCompletedMoatTile(current)) traits |= MoveMemberTraits.StartInMoat;
            if (((tileFlags[start] | tileFlags[current]) & CursorSpecialStructureTileFlagMask) != 0)
                traits |= MoveMemberTraits.StartOnStructure;
            if (((tileFlags[start] | tileFlags[current]) & wall) != 0) traits |= MoveMemberTraits.OnWall;
            if (TraversalEnabled && CanDigMoat(unit)) traits |= MoveMemberTraits.CanCrossMoat;
            if (CanUseAssassinClimb(unit)) traits |= MoveMemberTraits.Climber;
            if (CanClimbSlotlessLadders(unit)) traits |= MoveMemberTraits.LadderClimber;
            if (source > 0 && source == query.TargetRegion) traits |= MoveMemberTraits.SameRegion;
            if (MovementSurfacePolicy.Allows(ResolveMovementSurface(unit), ReadMovementSurfaceTile(query.Tile)))
                traits |= MoveMemberTraits.TargetSurfaceAllowed;
            return traits;
        }

        internal MoveMemberDecision ResolveMoveMember(ref MoveRuleQuery query, int id)
        {
            var result = new MoveMemberDecision { Decision = ManualRegionAdmission.Excluded, Reason = MemberExclusion.NotLiving };
            if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null) return result;
            result.Traits = ReadMoveMemberTraits(unit, query, out result.StartTile, out result.Source);
            // Plan from the verified exit. Publication still guards the live transition.
            if (query.DeferClimbers && IsActiveClimbingTransition(unit))
            {
                // Only the transition-specific skip words and the transient pose are replaced.
                result.Reason = GroupCommandRules.GateMove((result.Traits | MoveMemberTraits.CoherentPosition |
                    MoveMemberTraits.GroupCommandable | MoveMemberTraits.TargetSurfaceAllowed) &
                    ~(MoveMemberTraits.NativeGroupMark | MoveMemberTraits.NativeExcludedState));
                if (result.Reason != MemberExclusion.None) return result;
                result.Reason = MemberExclusion.ClimbingTransition;
                if (TryPlanClimbingMove(id, unit, query, out int x, out int y))
                {
                    result.LandingX = x; result.LandingY = y;
                    result.StartTile = GameTileManagerAPI.Instance.GetTileId(x, y);
                    result.Source = unchecked((short)pathRegionGrid[result.StartTile]);
                    result.Decision = ManualRegionAdmission.Reachable;
                }
                return result;
            }
            result.Reason = GroupCommandRules.GateMove(result.Traits);
            if (result.Reason != MemberExclusion.None) return result;

            if (query.MoatTarget)
            {
                if (result.Traits.Has(MoveMemberTraits.CanCrossMoat) && !IsForbiddenMoveDestination(query.Player, query.X, query.Y))
                {
                    if (result.StartTile == query.Tile) return Accept(ref result, MoveRouteStages.GraphRoute);
                    if (ClassifyMoveMemberRoute(ref query, id, unit, out PlanScope wetPlan, out SlotlessLadderApproach wetApproach) == ManualRegionAdmission.Reachable)
                    {
                        result.MoatPlan = wetPlan;
                        result.SlotlessRoute = wetApproach;
                        return Accept(ref result, MoveRouteStages.GraphRoute);
                    }
                }
                result.Reason = MemberExclusion.Unreachable;
                return result;
            }

            MoveRouteStages stages = GroupCommandRules.PlanMove(result.Traits, query.StructureTarget);
            if ((stages & MoveRouteStages.SameRegion) != 0 && result.Traits.Has(MoveMemberTraits.SameRegion))
                return Accept(ref result, MoveRouteStages.SameRegion);
            bool preferBorrowedLadder = result.Source != query.TargetRegion &&
                result.Traits.Has(MoveMemberTraits.LadderClimber) && !result.Traits.Has(MoveMemberTraits.Climber) &&
                SlotlessLadderCandidate.Runtime?.HasBorrowedPortals == true;
            if ((stages & MoveRouteStages.RegionQuery) != 0 && result.Source > 0 &&
                QueryMoveMemberRegion(ref query, result.Source, preferBorrowedLadder ? 0 : unchecked((short)unit->r_PathConnectionMode)))
                return Accept(ref result, MoveRouteStages.RegionQuery);

            bool probed = false;
            if (!preferBorrowedLadder && (stages & MoveRouteStages.NativeProbe) != 0)
            {
                probed = true;
                if (ProbeMoveMemberNative(ref query, id, unit, out bool usedLadder))
                {
                    result.Climbs = !usedLadder && result.Traits.Has(MoveMemberTraits.Climber);
                    return Accept(ref result, MoveRouteStages.NativeProbe);
                }
            }
            ManualRegionAdmission moat = ManualRegionAdmission.Excluded;
            if ((stages & MoveRouteStages.GraphRoute) != 0)
            {
                moat = ClassifyMoveMemberRoute(ref query, id, unit, out PlanScope plan, out SlotlessLadderApproach approach);
                if (moat == ManualRegionAdmission.Reachable)
                {
                    result.MoatPlan = plan;
                    result.SlotlessRoute = approach;
                    return Accept(ref result, MoveRouteStages.GraphRoute);
                }
            }
            // A bounded moat search that cannot decide this member falls back to its exact native path.
            if (!probed && (moat == ManualRegionAdmission.Unknown ||
                (preferBorrowedLadder && (stages & MoveRouteStages.NativeProbe) != 0)) && ProbeMoveMemberNative(ref query, id, unit, out bool ladder))
            {
                result.Climbs = !ladder && result.Traits.Has(MoveMemberTraits.Climber);
                return Accept(ref result, MoveRouteStages.NativeProbe);
            }
            result.Reason = moat == ManualRegionAdmission.Unknown ? MemberExclusion.RouteUndecided : MemberExclusion.Unreachable;
            return result;
        }

        // Native cursor queries (SlotlessLadderMoveCursor): this member passes the rule's gate and the
        // route graph stage (cursor pool, no simulation writes). That stage is part of ResolveMoveMember,
        // so a true answer here means the click accepts the member as well.
        private bool WitnessSlotlessMoveMember(int id, GameUnit* unit, int player, int x, int y)
        {
            // The ladder cursor offers what the click executes: with the member rule, its route graph stage; without it,
            // the per-unit ladder replan of the native group move (both use the same graph). Independent of the setting.
            if (!TryCreateMoveRuleQuery(-1, player, x, y, null, out MoveRuleQuery query, out _, requireManualCommands: false)) return false;
            MoveMemberTraits traits = ReadMoveMemberTraits(unit, query, out _, out _);
            return GroupCommandRules.GateMove(traits) == MemberExclusion.None &&
                (GroupCommandRules.PlanMove(traits, query.StructureTarget) & MoveRouteStages.GraphRoute) != 0 &&
                ClassifyMoveMemberRoute(ref query, id, unit, out _, out _) == ManualRegionAdmission.Reachable;
        }

        private static MoveMemberDecision Accept(ref MoveMemberDecision decision, MoveRouteStages stage)
        {
            decision.Decision = ManualRegionAdmission.Reachable;
            decision.Reason = MemberExclusion.None;
            decision.AcceptedBy = stage;
            return decision;
        }

        private bool QueryMoveMemberRegion(ref MoveRuleQuery query, int source, int mode)
        {
            if (query.Batch != null)
                return query.Batch.QueryRegion(query.Player, source, query.TargetRegion, mode, QueryManualGroupRegion);
            // Player and target are fixed per query; nothing between two lookups of one call changes the
            // E2610 graph, so equal (source, mode) keys give equal answers (same contract as the batch).
            if (query.CursorRegions != null && query.CursorRegions.TryGetValue((source, mode), out bool known)) return known;
            bool reachable = QueryGroupRegionPreservingState(query.Player, source, query.TargetRegion, mode) != 0;
            if (query.CursorRegions != null) query.CursorRegions[(source, mode)] = reachable;
            return reachable;
        }

        // Local UI only (cursor witness start point); never read by the simulation.
        private int preferredMoveCursorWitness;

        // Reused by every cursor witness call; cleared at its start, never read by the simulation.
        private readonly Dictionary<(int Source, int Mode), bool> cursorMoveRegions = new Dictionary<(int Source, int Mode), bool>();

        private readonly Dictionary<NativeCursorProbeKey, byte> moveMemberProbeAnswers = new Dictionary<NativeCursorProbeKey, byte>();
        private int moveMemberProbeTick = int.MinValue;

        // 18E1E0 from the 196280 start with registered ladders and Assassin climbing. The answer is
        // cached for this tick and unit state, so the hover and the click in one tick agree.
        private bool ProbeMoveMemberNative(ref MoveRuleQuery query, int id, GameUnit* unit, out bool usedLadder)
        {
            usedLadder = false;
            int tick = CaptureCurrentGameTick();
            // Exact negative proof on the unfiltered weighted climb graph; ladders keep the full probe.
            GetNativeMovementStart(unit, out int startX, out int startY);
            bool hasRegionProofScope = cursorRejectBatch != null && (query.Tribe < 0 || query.Batch != null);
            int movementStart = hasRegionProofScope && (uint)startX < MapWidth && (uint)startY < MapWidth
                ? GameTileManagerAPI.Instance.GetTileId(startX, startY) : -1;
            // A mixed dry route is actor-specific. A shared native pair rejection has no answer for it.
            if (HasMixedDryLadderCursorRoute(id, unit, query.X, query.Y, fromMovementStart: true) &&
                ProbeNativeManualPath(id, query.X, query.Y, out usedLadder, fromMovementStart: true)) return true;
            // Inside this admission pass an observed mandatory E2610 rejection applies to the same region pair.
            if (movementStart >= 0 && TryGetCursorRejectKey(unit, query.X, query.Y, tick, out var rejected, movementStart) &&
                cursorRejectBatch.Rejections.ContainsKey(rejected)) return false;
            if (CanUseAssassinClimb(unit) && startX == unit->r_CurrentTilePositionX && startY == unit->r_CurrentTilePositionY &&
                AssassinCursorRuntime?.RejectUnreachableCursorClimb(unit, query.X, query.Y, tick, placementRevision) == true &&
                !CanProbeLadderAfterRejectedClimb(id, unit, query.Tile, ref query.LadderStarts))
                return false;
            if (moveMemberProbeTick != tick || moveMemberProbeAnswers.Count >= 4096)
            {
                moveMemberProbeAnswers.Clear(); moveMemberProbeTick = tick;
            }
            ulong state = 14695981039346656037UL;
            ulong* words = (ulong*)unit;
            int wordCount = sizeof(GameUnit) / sizeof(ulong);
            for (int i = 0; i < wordCount; i++) state = unchecked((state ^ words[i]) * 1099511628211UL);
            for (int i = wordCount * sizeof(ulong); i < sizeof(GameUnit); i++)
                state = unchecked((state ^ ((byte*)unit)[i]) * 1099511628211UL);
            state = unchecked((state ^ (CanUseAssassinClimb(unit) ? 9UL : 8UL)) * 1099511628211UL);
            var search = new PortalFingerprintCache();
            ulong portals = ReadLadderCursorFingerprint(unit, query.X, query.Y, true, ref search);
            var key = new NativeCursorProbeKey(id, query.X, query.Y, mapEpoch, placementRevision,
                APIShared.Pathfinding.RouteTileRules.Version, state, cursorDiplomacy, portals);
            if (moveMemberProbeAnswers.TryGetValue(key, out byte cached))
            {
                usedLadder = (cached & 2) != 0;
                return (cached & 1) != 0;
            }
            bool reachable = movementStart >= 0
                ? ProbeCursorWithRegionReject(id, unit, query.X, query.Y, tick, movementStart, out usedLadder,
                    wallCursor: query.CursorRegions != null && (tileFlags[query.Tile] & (uint)TilePropertyFlag.IsWall) != 0)
                : ProbeNativeManualPath(id, query.X, query.Y, out usedLadder, fromMovementStart: true);
            moveMemberProbeAnswers[key] = (byte)((reachable ? 1 : 0) | (usedLadder ? 2 : 0));
            return reachable;
        }

        // The member's route over the route graph (WEG-05): moat edges when it may cross, ladder edges when
        // it may climb, one search and one per-member budget for previews and execution.
        private ManualRegionAdmission ClassifyMoveMemberRoute(ref MoveRuleQuery query, int id, GameUnit* unit,
            out PlanScope plan, out SlotlessLadderApproach ladder)
        {
            int remaining = GroupCommandRules.MemberMoatRouteBudget;
            // Tribe < 0: cursor witness or formation preview, both local UI (separate pool, MP-safe).
            // Only the per-frame witness is sliced; the one-shot preview expands like the click (GRP-01).
            bool cursor = query.Tribe < 0;
            bool fullField = cursor && query.Preview;
            return ClassifyMemberRoute(unit, id, query.Player, query.X, query.Y, cursor, fullField, ref remaining,
                ref query.Refreshed, query.LadderLoad, out plan, out ladder);
        }

        private static void RecordMoveMember(ManualRegionAdmissionBatch batch, int id, uint globalId,
            MoveMemberDecision decision, bool structure)
        {
            batch.AddDecided(id, globalId, decision.Decision, decision.Reason,
                decision.Traits.Has(MoveMemberTraits.CanCrossMoat));
            if (!decision.Accepted) { Shared.DevDiag.Count("manual.rule.excluded." + decision.Reason); return; }
            if (GroupCommandRules.RequiresExactDestination(decision.Traits, structure))
                batch.ExactDestinations = true;
            if (decision.Traits.Has(MoveMemberTraits.StartInMoat)) batch.HasAcceptedMoatStart = true;
            if (decision.Climbs) (batch.AssassinClimbers ??= new HashSet<int>()).Add(id);
            if (decision.SlotlessRoute != null) batch.SetSlotlessRoute(id, decision.SlotlessRoute);
            if (decision.MoatPlan != null)
            {
                var routes = batch.MoatRoutes as Dictionary<int, PlanScope>;
                if (routes == null) batch.MoatRoutes = routes = new Dictionary<int, PlanScope>();
                routes[id] = decision.MoatPlan;
            }
        }

        // Click admission: every member once, in native order, before any order write.
        private void EvaluateMoveMembersByRule(ManualRegionAdmissionBatch batch, ref MoveRuleQuery query, int count)
        {
            batch.MoatRuleVersion = APIShared.Pathfinding.RouteTileRules.Version;
            query.LadderLoad = new RouteLadderLoad();
            // This prepass only accumulates proposed routes. Slotless ladder reservations are local to the batch.
            using var regionReject = BeginCursorRejectBatch(true, count);
            BeginNativeProbeBatch();
            try
            {
                // Same ordinals as 118E00's member loop (119F90), so ladder loads accumulate in dispatch order.
                for (int ordinal = 0; ordinal < count && batch.Supported; ordinal++)
                {
                    int id = getGroupUnitId(nativeTribeManager, query.Tribe, ordinal);
                    // Dead or vacant slots are no members; every native member loop skips them as well.
                    if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null ||
                        !APIShared.UnitAccess.IsReallyAlive(unit)) continue;
                    MoveMemberDecision decision = ResolveMoveMember(ref query, id);
                    RecordMoveMember(batch, id, unit->r_GlobalId, decision, query.StructureTarget);
                }
            }
            finally { EndNativeProbeBatch(); }
        }

        // Cursor: the same rule, stopped at the first accepted member. Members with the same
        // start, type, route mode and traits share one decision.
        private bool TryQualifyMoveWitness(AttackCursorPairScope template, int[] ids, string token,
            ref MoveRuleQuery query, out AttackCursorPairScope bound, out CursorGroupRouteSummary group)
        {
            bound = null; group = default; group.SelectionSignature = token;
            query.DeferClimbers = true;
            bool keepMove = template.BuildingId > 0;
            // Start at the previous witness (Keep moves: preferredKeepCursorWitness). The cursor needs one accepted
            // member; the order only picks which one. Run 043 (750 Macemen, full slotless ladders): starting at
            // index 0 re-probed about 300 excluded members per frame (ProbeMoveMemberNative 71,917 calls, 4.5 s in
            // the click window). The live rule still decides each frame; a moved, dead or deselected witness
            // cannot authorize the target, and without an accepted member every member is still asked.
            // Mode separates a variant with its own ladder rule from its carrier: APIShared writes it with the rule.
            int first = Math.Max(0, Array.IndexOf(ids, keepMove ? preferredKeepCursorWitness : preferredMoveCursorWitness));
            var classes = new HashSet<(int Start, int Type, int Mode, MoveMemberTraits Traits)>();
            // Classes differ by start tile, so many share one (source, mode) region question.
            if (query.Batch == null) { cursorMoveRegions.Clear(); query.CursorRegions = cursorMoveRegions; }
            using var cursorReject = BeginCursorRejectBatch(true, ids.Length);
            BeginNativeProbeBatch();
            try
            {
                for (int offset = 0; offset < ids.Length; offset++)
                {
                    int index = first + offset;
                    if (index >= ids.Length) index -= ids.Length;
                    int id = ids[index];
                    if (!TryGetLivingControlledCursorUnit(id, template.PlayerId, out GameUnit* unit)) continue;
                    group.SelectedUnits++;
                    bool canDig = CanDigMoat(unit);
                    if (canDig) group.DiggerUnits++;
                    bool climbing = IsActiveClimbingTransition(unit);
                    MoveMemberTraits traits = ReadMoveMemberTraits(unit, query, out int start, out _);
                    if (!climbing && !classes.Add((start, (int)APIShared.Pathfinding.UnitPathTraits.GetEffectivePathfindingType(unit->r_GlobalId, unit->r_UnitChimp), unchecked((short)unit->r_PathConnectionMode), traits)))
                    { Shared.DevDiag.Count("manual.rule.cursorClassReused"); continue; }
                    MoveMemberDecision decision = ResolveMoveMember(ref query, id);
                    if (!decision.Accepted) continue;

                    int x = decision.LandingX, y = decision.LandingY;
                    if (!climbing) GetNativeMovementStart(unit, out x, out y);
                    var source = new SelectedCursorUnitSnapshot(id, x, y, decision.StartTile, canDig);
                    bound = CreateCursorScopeForSnapshot(template, source);
                    bound.GroupCursorAuthorized = true; bound.GroupSelectionSignature = token;
                    group.AllowFallback = true; group.LegallyReachableUnits = 1;
                    group.RepresentativeUnitId = id; group.RepresentativeStartX = x; group.RepresentativeStartY = y;
                    group.RepresentativeStartTileId = decision.StartTile; group.RepresentativeCanDig = canDig;
                    if (keepMove) preferredKeepCursorWitness = id; else preferredMoveCursorWitness = id;
                    return true;
                }
            }
            finally { EndNativeProbeBatch(); }
            return group.SelectedUnits > 0;
        }

        // Ground cursor without the member rule (improved manual commands off). Its witness is the traversal
        // probe, which has no ladder edge (portal class 0), so a ground target whose route needs a slotless ladder
        // stayed blocked (run 038: moat -> ladder -> moat, crest -> ladder -> moat). The click takes exactly such
        // a route there: the traversal-only admission (ClassifyManualMoatMember), the leader query of the native
        // group move (SlotlessLadderGroupMove) and each member's replan (TryApplyRouteGraphReplan) all ask
        // ClassifyMemberRoute (user decision 12.12.2026: the ladder edge replaces the native portal query). This
        // witness asks the same graph and accepts only a first stage that ends at a ladder; moat-only routes keep
        // the traversal witness. Ordinary ground moves only: wall targets stay with SlotlessLadderMoveCursor and
        // its Vanilla exception (0x8E8EF, mode 0). Members of one class (start, type, mode, traits) share a decision.
        private bool TryQualifyLadderGroundWitness(AttackCursorPairScope template, int[] ids, string token,
            ref AttackCursorPairScope bound, ref CursorGroupRouteSummary group)
        {
            if (ManualCommandsEnabled || template.FallbackKind != CursorPairFallbackKind.DirectTile || !template.OrdinaryGroundMove ||
                SlotlessLadderCandidate.Runtime?.HasActiveLadders != true ||
                !TryCreateMoveRuleQuery(-1, template.PlayerId, template.TargetX, template.TargetY, null, out MoveRuleQuery query, out _,
                    requireManualCommands: false))
                return false;
            var classes = new HashSet<(int Start, int Type, int Mode, MoveMemberTraits Traits)>();
            foreach (int id in ids)
            {
                if (!TryGetLivingControlledCursorUnit(id, template.PlayerId, out GameUnit* unit) || !CanClimbSlotlessLadders(unit)) continue;
                MoveMemberTraits traits = ReadMoveMemberTraits(unit, query, out int start, out _);
                if (!classes.Add((start, (int)APIShared.Pathfinding.UnitPathTraits.GetEffectivePathfindingType(unit->r_GlobalId, unit->r_UnitChimp), unchecked((short)unit->r_PathConnectionMode), traits)) ||
                    GroupCommandRules.GateMove(traits) != MemberExclusion.None ||
                    ClassifyMoveMemberRoute(ref query, id, unit, out _, out SlotlessLadderApproach ladder) != ManualRegionAdmission.Reachable ||
                    ladder == null)
                    continue;
                GetNativeMovementStart(unit, out int x, out int y);
                bool canDig = CanDigMoat(unit);
                bound = CreateCursorScopeForSnapshot(template, new SelectedCursorUnitSnapshot(id, x, y, start, canDig));
                bound.GroupCursorAuthorized = true; bound.GroupSelectionSignature = token;
                group.AllowFallback = true; group.LegallyReachableUnits++;
                group.RepresentativeUnitId = id; group.RepresentativeStartX = x; group.RepresentativeStartY = y;
                group.RepresentativeStartTileId = start; group.RepresentativeCanDig = canDig;
                return true;
            }
            return TryQualifyClimbingMoveCursor(template, ids, token, ref query, ref bound, ref group);
        }

        // Formation preview: the same rule for every selected member before any slot is drawn.
        private FormationUnit[] FilterPreviewMembersByRule(FormationUnit[] units, ManualRegionAdmissionBatch batch,
            ref MoveRuleQuery query)
        {
            query.LadderLoad = new RouteLadderLoad();
            int[] order = PreviewDispatchOrder(units, batch.Tribe);
            BeginNativeProbeBatch();
            try
            {
                foreach (int index in order)
                {
                    FormationUnit member = units[index];
                    // Formation preview runs once per drag anchor and terrain revision, under the engine lock.
                    // Same ladder load (G15, query.LadderLoad) as the click, in the click's tribe ordinal order.
                    MoveMemberDecision decision = ResolveMoveMember(ref query, member.UnitId);
                    RecordMoveMember(batch, member.UnitId, member.GlobalId, decision, query.StructureTarget);
                }
            }
            finally { EndNativeProbeBatch(); }
            if (!batch.Supported || batch.Excluded == 0) return units;
            batch.Publish(IntPtr.Zero, IntPtr.Zero); // Private table; never activate a UI decision in a native hook.
            return FilterFormationMembers(units, batch);
        }

        // Only the ladder load mirror depends on member order. The click decides in the tribe's ordinal
        // order (119F90); the formation selection is one tribe (TryCaptureSelection) but sorted by unit
        // id. Visit the selection in that ordinal order, then members the tribe no longer lists.
        private int[] PreviewDispatchOrder(FormationUnit[] units, int tribeId)
        {
            var order = new int[units.Length];
            var visited = new bool[units.Length];
            int written = 0;
            if (getGroupUnitId != null && nativeTribeManager != IntPtr.Zero && units.Length > 1 &&
                GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) && tribe != null)
            {
                var positions = new Dictionary<int, int>(units.Length);
                for (int i = 0; i < units.Length; i++) positions[units[i].UnitId] = i;
                int count = tribe->r_UnitsInGroup;
                for (int ordinal = 0; ordinal < count && written < units.Length; ordinal++)
                    if (positions.TryGetValue(getGroupUnitId(nativeTribeManager, tribeId, ordinal), out int i) && !visited[i])
                    {
                        visited[i] = true;
                        order[written++] = i;
                    }
            }
            for (int i = 0; i < units.Length; i++)
                if (!visited[i]) order[written++] = i;
            return order;
        }
    }
}
