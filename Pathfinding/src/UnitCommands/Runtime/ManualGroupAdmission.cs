using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Iced.Intel;
using RedBird.Abstractions.Hooks;
using RedBird.Abstractions.Hooks.Transaction;
using RedBird.X64.Assembly;
using RedBird.X64.Extensions;
using RedBird.X64.Hooks;
using RedBird.X64.Hooks.Transaction;
using SHCDESE.API;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands
{
    internal sealed unsafe partial class UnitCommandPathRuntime
    {
        private bool manualAdmissionReady;
        private APIShared.Internal.NativeTroopCommandModeReader manualGroundCommandMode;
        private readonly Stack<ManualRegionAdmissionBatch> manualAdmissionPool = new Stack<ManualRegionAdmissionBatch>();
        [ThreadStatic] private static ManualRegionAdmissionBatch manualAdmission;
        private long manualAdmissionGeneration;
        private IntPtr manualAdmissionSlot;
        private ExecutableFunction manualThreadTokenCode;
        [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate IntPtr ThreadTokenDelegate();
        private ThreadTokenDelegate manualThreadToken;
        internal struct ManualPlayerMoveFrame { internal bool Valid, GroupSeen, Rejected; internal int Tribe; internal object GroupArguments; }
        [ThreadStatic] private static ManualPlayerMoveFrame manualPlayerMove;
        private Func<int,int,int,int,int> manualRegionQuery;
        private readonly HookHandle<X64InlineHook> manualAdmissionGate = new HookHandle<X64InlineHook>();

        private void InstallManualGroupAdmission(ReadOnlySpan<byte> memory, ulong libraryBase)
        {
            if (disposed) return;
            HookTransaction candidate = null;
            try
            {
                manualGroundCommandMode = new APIShared.Internal.NativeTroopCommandModeReader(
                    new IntPtr(unchecked((long)libraryBase)), memory);
                if (originalRegionPairReachability == null || originalCommonGroupMove == null ||
                    originalRegionReachability == null || originalFirstGroupUnitOnCompletedMoat == null)
                    throw new InvalidOperationException("The shared native group/region owners are unavailable.");
                ValidateExactBytes(memory, ManualGroupAdmissionGate.Rva, ManualGroupAdmissionGate.Bytes, "manual group admission before order writes");
                ValidateExactBytes(memory, ManualGroupAdmissionGate.SkipRva, new byte[] { 0x0F,0xBF,0x4F,0x5C,0x3B,0xD9 }, "manual group admission loop continuation");
                // PrepareCombatMembersForCommonMove mirrors these bytes: 118E00's member predicates
                // (0x6A skip at 0x118F28) and 11B520's melee writes (+0x92A, state 0x65).
                ValidateExactBytes(memory, ManualRegionAdmissionBatch.CommonMovePredicatesRva,
                    ManualRegionAdmissionBatch.CommonMovePredicateBytes, "118E00 member predicates");
                ValidateExactBytes(memory, ManualRegionAdmissionBatch.MeleeMemberWritesRva,
                    ManualRegionAdmissionBatch.MeleeMemberWriteBytes, "11B520 melee member writes");
                ValidateGameUnitFieldOffset(nameof(GameUnit.r_GlobalId), 0x94);
                ValidateGameUnitFieldOffset(nameof(GameUnit.r_PathConnectionMode), 0x35C);
                ValidateGameUnitFieldOffset(nameof(GameUnit.N000000DB), 0x442);
                ValidateGameUnitFieldOffset(nameof(GameUnit.r_PathPlanStateBitFlags), 0xF2);
                ValidateGameUnitFieldOffset(nameof(GameUnit.r_MovementSubstep), 0xF4);
                // PrepareDefaultGroupDestinations mirrors 11B520's E1D30 spacing (FormationModel.VanillaSlotSpacing):
                // target bit 8/28 selection and the spacing branch, plus the tribe word raw +0x5F8 = typed 0x5CE.
                ValidateExactBytes(memory, VanillaSlotSpacingFlagsRva, VanillaSlotSpacingFlagsBytes, "11B520 slot spacing target flags");
                ValidateExactBytes(memory, VanillaSlotSpacingRva, VanillaSlotSpacingBytes, "11B520 slot spacing");
                ValidateStructFieldOffset(typeof(GameTribe), nameof(GameTribe.N000007C5_2), 0x5CE);
                // Full E2610 non-stack write closure, pinned by the enclosing native hash.
                ValidateExactBytes(memory, 0xE2660, new byte[] { 0xFF,0x81,0xC4,0,0,0 }, "region counter");
                ValidateExactBytes(memory, 0xE2747, new byte[] { 0x45,0x89,0xB4,0x24,0xC0,0,0,0 }, "region state");
                ValidateExactBytes(memory, 0xE2C29, new byte[] { 0x44,0x89,0x35,0xC8,0xAA,0xFC,0x05 }, "region fallback state");
                byte[] live = new byte[14];
                Marshal.Copy(new IntPtr(unchecked((long)(libraryBase + ManualGroupAdmissionGate.Rva))), live, 0, live.Length);
                if (!new ReadOnlySpan<byte>(live).SequenceEqual(ManualGroupAdmissionGate.Bytes))
                    throw new InvalidOperationException("Another hook overlaps the manual admission span.");
                manualAdmissionSlot = Marshal.AllocHGlobal(IntPtr.Size);
                Marshal.WriteIntPtr(manualAdmissionSlot, IntPtr.Zero);
                manualThreadTokenCode = ExecutableFunction.Create(ManualGroupAdmissionGate.EmitThreadToken);
                manualThreadToken = manualThreadTokenCode.GetDelegate<ThreadTokenDelegate>();
                manualRegionQuery = QueryManualGroupRegion;
                for (int i = 0; i < 4; i++) manualAdmissionPool.Push(new ManualRegionAdmissionBatch());
                PrepareSharedPlayerMove();
                candidate = CreateOwnedHookTransaction();
                candidate.AddInline(manualAdmissionGate, HookTarget.FromAddress(libraryBase + ManualGroupAdmissionGate.Rva),
                    (asm, original, resume) => {
                        ManualGroupAdmissionGate.Emit(asm, manualAdmissionSlot, libraryBase + ManualGroupAdmissionGate.SkipRva);
                        asm.AddInstructions(original);
                    }, hookSize: 14);
                CommitResult result = CommitPermanentHooks(candidate, "Manual group admission");
                ValidatePublishedCommandHooks(candidate);
                if (!result.IsCompleteSuccess || !manualAdmissionGate.Success || !manualAdmissionGate.IsInstalled ||
                    manualAdmissionGate.Hook.DisplacedByteCount != 14 || !sharedPlayerMove.IsIntact)
                    throw new InvalidOperationException("The manual group admission hook contract changed.");
                manualAdmissionReady = true;
                sharedPlayerMove.SetEnabled(true);
                Shared.DebugLogHelper.LogInfo(log, "Manual group admission installed: reference-rva=0x118F50 span=14 resume=0x118F5E reject=0x118FBE; " +
                    "player-move wrapper reference-rva=0x196100 restores tribe+0x56C on rejection; native-only member gate.");
            }
            catch (Exception exception)
            {
                manualAdmissionReady = false;
                RollbackUnpublishedTransaction(candidate);
                TryLogDiagnosticFailure("manual-group-admission-install", exception);
            }
        }

        [ThreadStatic] private static QueuedMoveDispatch queuedMoveDispatch;

        private struct QueuedMoveDispatch
        {
            internal bool Pending;
            internal int Tribe, X, Y;
            internal TribeMoveType Mode;
        }

        internal bool IssueQueuedMove(int tribe, int x, int y, TribeMoveType mode)
        {
            QueuedMoveDispatch parent = queuedMoveDispatch;
            queuedMoveDispatch = new QueuedMoveDispatch { Pending = true, Tribe = tribe, X = x, Y = y, Mode = mode };
            try
            {
                return GameTribeManagerAPI.Instance.IssueMoveHereCommand(tribe, x, y, isPatrolPath: false,
                    bIsNewOrder: 1, tribeMoveType: mode);
            }
            finally { queuedMoveDispatch = parent; }
        }

        // 11A980 stores the advanced index (11AD05) before 11B520(manager, tribe, point[idx], patrol 0, newOrder 0)
        // at 11AE2E; mode and points stay. Exactly that call matches: active patrol mode, no new order and the
        // target equals the tribe's current waypoint (raw +0x5B4 + idx*4 = typed r_PatrolPoint1TileX + idx*4).
        private static bool IsNativePatrolLeg(GameTribe* tribe, TribeIssueOrderMoveHereEventArgs args)
        {
            if (args.IsNewOrder || args.IsPatrolPath != (short)TribePatrolMode.None ||
                tribe->r_PatrolMode == TribePatrolMode.None) return false;
            int index = tribe->r_PatrolCurrentTargetIndex;
            // Ten points fit between +0x5B4 and +0x5DB (MOVE_COMMAND_RELEASE 2026-12-12).
            if (index >= tribe->r_CurrentPatrolPoints || index >= 10) return false;
            ushort* point = &tribe->r_PatrolPoint1TileX + index * 2;
            return point[0] == args.TileX && point[1] == args.TileY;
        }

        private bool ConsumeQueuedMoveDispatch(TribeIssueOrderMoveHereEventArgs args)
        {
            if (!queuedMoveDispatch.Pending || queuedMoveDispatch.Tribe != args.TribeId ||
                queuedMoveDispatch.X != args.TileX || queuedMoveDispatch.Y != args.TileY ||
                queuedMoveDispatch.Mode != args.MoveType || args.IsPatrolPath != 0 || !args.IsNewOrder)
                return false;
            queuedMoveDispatch.Pending = false;
            return true;
        }

        private ManualRegionAdmissionBatch BeginManualGroupAdmission(TribeIssueOrderMoveHereEventArgs args)
        {
            ManualRegionAdmissionBatch parent = manualAdmission;
            EnterTribeMoveFrame(args); // Left in EndManualGroupAdmission (SlotlessLadderGroupMove).
            bool ownsQueuedDispatch = ConsumeQueuedMoveDispatch(args);
            bool ownsPlayerFrame = manualPlayerMove.Valid && !manualPlayerMove.GroupSeen && manualPlayerMove.Tribe == args.TribeId;
            if (ownsPlayerFrame) { manualPlayerMove.GroupSeen = true; manualPlayerMove.GroupArguments = args; }
            manualAdmission = null; // Irrelevant nested calls never inherit a parent's decision.
            // Command-level only (NamedGroupException): settings off, ForeignRegionTransform, nested/queued
            // or non-player orders, InvalidTarget. No condition here reads a member's state.
            if (!manualAdmissionReady || (!ManualCommandsEnabled && !TraversalEnabled) || nativeManualProbe || args.SkipOriginalFunction ||
                !CanUseVanillaRegionRejection() ||
                queueDefersMove?.Invoke(args) == true ||
                activeAttackCommand != null || activeDirectFillCommand != null || activeMoatWorkSelection != null ||
                activePlan != null || pendingPlan != null || GetCurrentUnitMoveFrame() != null ||
                (uint)args.TileX >= MapWidth || (uint)args.TileY >= MapWidth || (args.TileX == 0 && args.TileY == 0) ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(args.TribeId, out GameTribe* tribe) || tribe == null ||
                !GamePlayerManagerAPI.Instance.IsPlayerIdValid(tribe->r_PlayerIdOwner)) return parent;
            // AI orders stay NamedGroupException.NonPlayerCommand, except the native AI assault move whose
            // siege decision a slotless ladder enabled (IsAiLadderAssaultMove): it takes the member rule.
            // The owner is valid here, so a non-manual owner is an AI owner outside the map editor.
            bool aiLadderMove = !ManualCommandOwner.Is(tribe->r_PlayerIdOwner);
            if (aiLadderMove && !(aiLadderMove = IsAiLadderAssaultMove(args, tribe))) return parent;
            // NamedGroupException.NativeLeaderUnavailable, then InvalidTarget / MoatTileTarget.
            if (!APIShared.UnitAccess.TryGetById(tribe->r_LeaderUnitId, out GameUnit* leader, out _) ||
                leader == null || !APIShared.UnitAccess.IsReallyAlive(leader) || leader->r_TribeId != args.TribeId ||
                leader->r_ControllableForPlayerId != tribe->r_PlayerIdOwner) return parent;
            int tile = GameTileManagerAPI.Instance.GetTileId(args.TileX, args.TileY);
            if (!IsValidTileId(tile)) return parent;
            bool moatTarget = IsCompletedMoatTile(tile);
            if (moatTarget ? !ManualCommandsEnabled || !TraversalEnabled || aiLadderMove ||
                    ResolveCompletedMoatRelationship(tribe->r_PlayerIdOwner, tile) != CompletedMoatRelationship.Friendly
                : movementTargetAvailability[args.TileY * MapWidth + args.TileX] == 0 || (tileFlags[tile] & 0x30) != 0 ||
                    unchecked((short)pathRegionGrid[tile]) <= 0) return parent;
            ManualRegionAdmissionBatch batch = manualAdmissionPool.Count != 0 ? manualAdmissionPool.Pop() : new ManualRegionAdmissionBatch();
            batch.Reset(checked(++manualAdmissionGeneration));
            batch.Parent = parent; batch.Tribe = args.TribeId; batch.X = args.TileX; batch.Y = args.TileY;
            batch.NativeArguments = args; batch.MoatTarget = moatTarget;
            batch.FormationOrder = formationRuntime?.HasPendingFormation(args) == true;
            batch.Player = tribe->r_PlayerIdOwner; batch.Epoch = mapEpoch; batch.Tick = CaptureCurrentGameTick(); batch.Revision = placementRevision;
            manualAdmission = batch;
            long measured = 0;
            Shared.DevDiag.Start(ref measured);
            try
            {
                int count = tribe->r_UnitsInGroup;
                if (count > ManualRegionAdmissionBatch.Capacity) { batch.Supported = false; return parent; }
                // The first native Shift waypoint is a new player order with the
                // one-pass patrol sentinel. Its route starts now, like an ordinary Move.
                bool opensNativeWaypointSequence = ownsPlayerFrame && args.IsNewOrder &&
                    args.IsPatrolPath == (short)TribePatrolMode.PatrolOnce;
                // GRP-01/GRP-04: a leg of the player's native patrol (11A980 -> 11B520(point[idx], 0, 0, 0))
                // moves the tribe like the player's Move to that waypoint and uses the same member rule,
                // so a leg back across the own moat takes the member's moat/ladder route. Excluded members
                // stay idle. Other orders without a player frame remain NonPlayerCommand (region filter).
                bool patrolLeg = !ownsPlayerFrame && !ownsQueuedDispatch && ManualCommandsEnabled &&
                    IsNativePatrolLeg(tribe, args);
                bool admittedCommand = (args.IsPatrolPath == (short)TribePatrolMode.None || opensNativeWaypointSequence) &&
                    (ownsQueuedDispatch || (ownsPlayerFrame && formationRuntime?.IsDispatching != true) ||
                     batch.FormationOrder || patrolLeg);
                // GRP-01 patrol (option A, 12.12.2026): the player's looping patrol uses the member rule as well;
                // its excluded members leave the tribe (TrySplitExcludedPatrolMembers). Exact rule only: the
                // traversal-only admission below has no split and keeps its former handling.
                bool opensPatrolLoop = ownsPlayerFrame && args.IsNewOrder && formationRuntime?.IsDispatching != true &&
                    args.IsPatrolPath == (short)TribePatrolMode.PatrolInfinite;
                bool exactEligible = (admittedCommand || aiLadderMove) && ManualCommandsEnabled;
                if ((exactEligible || (opensPatrolLoop && ManualCommandsEnabled)) &&
                    TryCreateMoveRuleQuery(args.TribeId, batch.Player, args.TileX, args.TileY, batch, out MoveRuleQuery query, out _))
                {
                    // GRP-01: one decision per member from GroupCommandRules; no member state selects another path.
                    query.DeferClimbers = (ownsPlayerFrame || batch.FormationOrder || ownsQueuedDispatch) && args.IsNewOrder;
                    EvaluateMoveMembersByRule(batch, ref query, count);
                    batch.PatrolLeg = patrolLeg;
                    batch.WallOrder = !aiLadderMove && (admittedCommand || opensPatrolLoop) &&
                        (args.IsNewOrder || patrolLeg) && batch.Reachable > 1 &&
                        IsLadderWallOverflowTarget(query.Tile);
                    // The AI assault keeps Vanilla's handling unless a member actually takes a slotless ladder
                    // (candidate contract: only that admission was added for AI tribes).
                    if (aiLadderMove && !batch.HasSlotlessRoutes) { batch.Supported = false; return parent; }
                    // Both patrol kinds keep one native progression per tribe (11A980), the looping patrol and
                    // the one-pass chain opened by the first Shift waypoint. Before any native write and Publish.
                    if ((opensPatrolLoop || opensNativeWaypointSequence) && batch.Supported && batch.Reachable != 0 &&
                        batch.Excluded != 0 && !TrySplitExcludedPatrolMembers(batch, out string splitFailure))
                    {
                        // NamedGroupException.PatrolSplitUnavailable: the whole order runs natively.
                        batch.Supported = false;
                        Shared.DebugLogHelper.LogErrorLimited(log, "Pathfinding/ManualGroupAdmission/PatrolSplit",
                            $"PATROL_SPLIT_UNAVAILABLE: tribe={args.TribeId}, target={args.TileX},{args.TileY}, " +
                            $"patrol={args.IsPatrolPath}, reason={splitFailure}; this patrol order runs natively for the whole group.");
                        return parent;
                    }
                    if (batch.Supported) batch.Publish(manualThreadToken(), (IntPtr)nativeUnitManager);
                    if (batch.RejectAll)
                    {
                        args.SkipOriginalFunction = true; args.ReturnValue = 0;
                        if (ownsPlayerFrame) manualPlayerMove.Rejected = true;
                    }
                    Shared.DevDiag.Count("manual.admission.members", batch.Count);
                    Shared.DevDiag.Count("manual.admission.excluded", batch.Supported ? batch.Excluded : 0);
                    return parent;
                }
                // Named exceptions (GroupCommandRules.NamedGroupException): ManualCommandsDisabled keeps the
                // traversal-only admission below; NonPlayerCommand keeps the former region filter.
                // The AI assault move takes only the member rule above; every other path keeps it native.
                if (aiLadderMove || moatTarget) { batch.Supported = false; return parent; }
                bool traversalOnly = admittedCommand && TraversalEnabled && !ManualCommandsEnabled;
                bool structureTarget = (tileFlags[tile] & (uint)TilePropertyFlag.IsWall) != 0 ||
                    IsKeepMoveSurface(tile) || IsFortificationRoofDestination(tile);
                int climbers = 0;
                bool needsExactRoute = false;
                for (int ordinal = 0; ordinal < count; ordinal++)
                {
                    int id = getGroupUnitId(nativeTribeManager, args.TribeId, ordinal);
                    AddManualAdmissionMember(batch, id, tile, exactEligible, traversalOnly, structureTarget, ref climbers, ref needsExactRoute);
                }
                Func<ManualRegionAdmissionBatch.Member, bool> checkDryLadder = exactEligible && !batch.HasSpecialMember &&
                    APIShared.Pathfinding.GroundPortals.HasActiveDryLadderRoutes
                    ? member => ProbeMixedDryLadderMember(member, tile, batch.X, batch.Y) : null;
                if (exactEligible && !batch.HasSpecialMember && climbers < batch.Count &&
                    (structureTarget || needsExactRoute))
                {
                    batch.MoatRuleVersion = APIShared.Pathfinding.RouteTileRules.Version;
                    int remaining = 32768;
                    bool refreshed = false;
                    BeginNativeProbeBatch();
                    try { batch.EvaluateExact(id => ClassifySpecialManualMember(batch, id, ref remaining, ref refreshed)); }
                    finally { EndNativeProbeBatch(); }
                }
                else if (structureTarget || needsExactRoute || (climbers != 0 && climbers == batch.Count))
                    batch.Supported = false;
                else if (TraversalEnabled && batch.HasMoatMember && !batch.HasSpecialMember && admittedCommand)
                {
                    batch.MoatRuleVersion = APIShared.Pathfinding.RouteTileRules.Version;
                    int remaining = 32768;
                    bool refreshed = false;
                    batch.Evaluate(batch.Player, unchecked((short)pathRegionGrid[tile]), manualRegionQuery,
                        id => ClassifyManualMoatMember(batch, id, ref remaining, ref refreshed), checkDryLadder);
                    if (!ManualCommandsEnabled && !batch.HasQualifiedMoatRoutes) batch.Supported = false;
                }
                else if (batch.HasMoatMember || !ManualCommandsEnabled) batch.Supported = false;
                else batch.Evaluate(batch.Player, unchecked((short)pathRegionGrid[tile]), manualRegionQuery,
                    checkDryLadder: checkDryLadder);
                if (batch.Supported) batch.Publish(manualThreadToken(), (IntPtr)nativeUnitManager);
                if (batch.RejectAll)
                {
                    args.SkipOriginalFunction = true; args.ReturnValue = 0;
                    if (ownsPlayerFrame) manualPlayerMove.Rejected = true;
                }
                Shared.DevDiag.Count("manual.admission.members", batch.Count);
                Shared.DevDiag.Count("manual.admission.excluded", batch.Supported ? batch.Excluded : 0);
            }
            catch (Exception exception)
            {
                batch.Supported = false;
                TryLogDiagnosticFailure("manual-group-admission", exception);
            }
            finally { Shared.DevDiag.Stop(ref measured, "manual.admission"); }
            return parent;
        }

        private void AddManualAdmissionMember(ManualRegionAdmissionBatch batch, int id, int tile, bool exactEligible,
            bool traversalOnly, bool structureTarget, ref int climbers, ref bool needsExactRoute)
        {
            if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null || !APIShared.UnitAccess.IsReallyAlive(unit)) return;
            GetNativeMovementStart(unit, out int x, out int y);
            bool valid = (uint)x < MapWidth && (uint)y < MapWidth;
            int start = valid ? GameTileManagerAPI.Instance.GetTileId(x, y) : -1;
            bool canCrossMoat = TraversalEnabled && CanDigMoat(unit);
            int current = unchecked((int)unit->r_CurrentPositionTileId);
            const uint wallFlag = (uint)TilePropertyFlag.IsWall;
            bool climber = CanUseAssassinClimb(unit);
            bool startsOnWall = IsValidTileId(start) && (tileFlags[start] & wallFlag) != 0;
            bool startsOnStructure = exactEligible && (startsOnWall || IsKeepMoveSurface(start) ||
                IsFortificationRoofDestination(start) || (current != start &&
                (IsKeepMoveSurface(current) || IsFortificationRoofDestination(current))));
            needsExactRoute |= startsOnStructure;
            if (climber)
            {
                climbers++;
                // Vanilla's common branch enables climb mode only for an all-Assassin group.
                // A traversal-only wet group can classify ordinary dry Assassin members without widening that mode.
                needsExactRoute |= !traversalOnly && IsValidTileId(start) &&
                    (pathRegionGrid[start] != pathRegionGrid[tile] || startsOnWall ||
                     (IsValidTileId(current) && (tileFlags[current] & wallFlag) != 0));
            }
            batch.HasSpecialMember |= unit->N000000D8 != 0 || unit->r_AIState == 207;
            bool ordinary = valid && IsValidTileId(start) && unit->r_TribeId == batch.Tribe &&
                unit->r_ControllableForPlayerId == batch.Player && !IsCompletedMoatTile(start) &&
                (uint)unit->r_CurrentTilePositionX < MapWidth && (uint)unit->r_CurrentTilePositionY < MapWidth &&
                GameTileManagerAPI.Instance.GetTileId(unit->r_CurrentTilePositionX, unit->r_CurrentTilePositionY) ==
                    current &&
                IsValidTileId(current) && !IsCompletedMoatTile(current) &&
                ((tileFlags[start] & CursorSpecialStructureTileFlagMask) == 0 || startsOnStructure) &&
                ((tileFlags[tile] & CursorSpecialStructureTileFlagMask) == 0 || (exactEligible && structureTarget)) &&
                (exactEligible || traversalOnly || (int)unit->r_UnitChimp != (int)eChimps.CHIMP_TYPE_ARAB_ASSASIN);
            batch.Add(id, unit->r_GlobalId, ordinary ? unchecked((short)pathRegionGrid[start]) : 0,
                unchecked((short)unit->r_PathConnectionMode), ordinary, unit->N000000DB != 0, canCrossMoat);
        }

        private ManualRegionAdmission ClassifySpecialManualMember(ManualRegionAdmissionBatch batch, int id,
            ref int remaining, ref bool refreshed)
        {
            if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null)
                return ManualRegionAdmission.Unknown;
            int tile = GameTileManagerAPI.Instance.GetTileId(batch.X, batch.Y);
            if (!MovementSurfacePolicy.Allows(ResolveMovementSurface(unit), ReadMovementSurfaceTile(tile)))
                return ManualRegionAdmission.Excluded;
            if (ProbeNativeManualPath(id, batch.X, batch.Y, out bool usedLadder, fromMovementStart: true))
            {
                if (!usedLadder && CanUseAssassinClimb(unit)) (batch.AssassinClimbers ??= new HashSet<int>()).Add(id);
                return ManualRegionAdmission.Reachable;
            }
            return TraversalEnabled && CanDigMoat(unit)
                ? ClassifyManualMoatMember(batch, id, ref remaining, ref refreshed)
                : ManualRegionAdmission.Excluded;
        }

        // G15 ladder load of one traversal-only admission (reset per batch generation).
        private RouteLadderLoad ladderLoad = new RouteLadderLoad();
        private long ladderLoadGeneration = -1;

        private ManualRegionAdmission ClassifyManualMoatMember(ManualRegionAdmissionBatch batch, int id, ref int remaining, ref bool refreshed)
        {
            if (ladderLoadGeneration != batch.Generation) { ladderLoad = new RouteLadderLoad(); ladderLoadGeneration = batch.Generation; }
            if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null ||
                unit->r_ControllableForPlayerId != batch.Player || unit->r_TribeId != batch.Tribe)
                return ManualRegionAdmission.Unknown;
            var plan = new PlanScope(id, batch.X, batch.Y) {
                PlayerId = batch.Player, UnitGlobalId = unit->r_GlobalId, IdentityBound = true
            };
            // Traversal-only admission (improved manual commands off): the same route graph as the member rule,
            // because slotless ladders are a base capability (user decision 12.12.2026). A moat route to the
            // target keeps its plan; a first stage ending at a ladder is dispatched like a rule member's.
            ManualRegionAdmission result = ClassifyMemberRoute(unit, id, batch.Player, batch.X, batch.Y, cursor: false,
                fullField: false, ref remaining, ref refreshed, ladderLoad, out PlanScope graphPlan, out SlotlessLadderApproach ladder);
            if (result == ManualRegionAdmission.Reachable && ladder != null) { batch.SetSlotlessRoute(id, ladder); return result; }
            if (graphPlan != null) plan = graphPlan;
            if (result == ManualRegionAdmission.Reachable)
            {
                var routes = batch.MoatRoutes as Dictionary<int, PlanScope>;
                if (routes == null) batch.MoatRoutes = routes = new Dictionary<int, PlanScope>();
                routes.Add(id, plan);
            }
            return result;
        }

        // G18: the admitted plan targets the member's final tile (its re-proven slot or the clicked tile).
        private PlanScope FindManualMoatPlan(int id, int x, int y)
        {
            ManualRegionAdmissionBatch batch = manualAdmission;
            return batch?.Supported == true && batch.CommonEntered &&
                manualAdmissionSlot != IntPtr.Zero && Marshal.ReadIntPtr(manualAdmissionSlot) == batch.NativeState &&
                batch.Epoch == mapEpoch &&
                batch.Tick == CaptureCurrentGameTick() && batch.Revision == placementRevision &&
                batch.MoatRuleVersion == APIShared.Pathfinding.RouteTileRules.Version
                ? FindMoatPlanFor(batch.SlotMoatRoutes, id, x, y) ?? FindMoatPlanFor(batch.MoatRoutes, id, x, y) : null;
        }

        private static PlanScope FindMoatPlanFor(object routes, int id, int x, int y) =>
            routes is Dictionary<int, PlanScope> plans && plans.TryGetValue(id, out PlanScope plan) &&
            plan.TargetX == x && plan.TargetY == y ? plan : null;

        private bool IsAdmittedAssassinClimber(int id, int x, int y)
        {
            ManualRegionAdmissionBatch batch = manualAdmission;
            return batch?.Supported == true && batch.CommonEntered && batch.AssassinClimbers?.Contains(id) == true &&
                batch.IsMemberDestination(id, x, y) && batch.Epoch == mapEpoch && batch.Tick == CaptureCurrentGameTick() &&
                batch.Revision == placementRevision && Marshal.ReadIntPtr(manualAdmissionSlot) == batch.NativeState &&
                APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) && unit != null &&
                unit->r_TribeId == batch.Tribe && unit->r_ControllableForPlayerId == batch.Player && CanUseAssassinClimb(unit);
        }

        internal FormationUnit[] CapturePreviewFormationAdmission(FormationUnit[] units, int tribeId, int x, int y,
            out long revision, Action<ManualRegionAdmissionBatch, FormationUnit[]> plan = null)
        {
            revision = placementRevision;
            if (!manualAdmissionReady || !ManualCommandsEnabled || !CanUseVanillaRegionRejection() ||
                (uint)x >= MapWidth || (uint)y >= MapWidth ||
                !GameTribeManagerAPI.Instance.TryGetTribeById(tribeId, out GameTribe* tribe) || tribe == null ||
                !ManualCommandOwner.Is(tribe->r_PlayerIdOwner)) return units;
            ManualRegionAdmissionBatch batch = manualAdmissionPool.Count != 0 ? manualAdmissionPool.Pop() : new ManualRegionAdmissionBatch();
            batch.Reset(checked(++manualAdmissionGeneration));
            batch.Tribe = tribeId; batch.Player = tribe->r_PlayerIdOwner;
            try
            {
                // GRP-01: the preview counts exactly the members the click admission will order.
                // The selection becomes the tribe only at dispatch, so tribe membership is not tested here.
                if (!TryCreateMoveRuleQuery(-1, batch.Player, x, y, batch, out MoveRuleQuery query, out _)) return units;
                query.DeferClimbers = query.Preview = true; // One-shot: full UI moat fields, like the click (no per-frame slice).
                batch.X = x; batch.Y = y; batch.MoatTarget = query.MoatTarget;
                batch.Epoch = mapEpoch; batch.Tick = CaptureCurrentGameTick(); batch.Revision = revision;
                batch.MoatRuleVersion = APIShared.Pathfinding.RouteTileRules.Version;
                var admitted = FilterPreviewMembersByRule(units, batch, ref query);
                if (batch.Supported && admitted.Length > 0) plan?.Invoke(batch, admitted);
                return admitted;
            }
            finally { batch.MoatRoutes = batch.SlotMoatRoutes = null; manualAdmissionPool.Push(batch); }
        }

        private void EndManualGroupAdmission(ManualRegionAdmissionBatch parent)
        {
            ManualRegionAdmissionBatch completed = manualAdmission;
            manualAdmission = parent;
            LeaveTribeMoveFrame();
            if (completed != null && !ReferenceEquals(completed, parent))
            {
                completed.Parent = null;
                completed.NativeArguments = null;
                completed.MoatRoutes = completed.SlotMoatRoutes = null;
                manualAdmissionPool.Push(completed);
            }
        }

        internal void RejectPreparedMove(TribeIssueOrderMoveHereEventArgs args)
        {
            args.SkipOriginalFunction = true; args.ReturnValue = 0;
            if (manualPlayerMove.Valid && ReferenceEquals(manualPlayerMove.GroupArguments, args)) manualPlayerMove.Rejected = true;
        }

        internal FormationRuntime.NativeDestination[] PlanFormationSlots(TribeIssueOrderMoveHereEventArgs args,
            int tribe, int x, int y, FormationUnit[] units, FormationRuntime.NativeDestination[] preferred)
        {
            var batch = manualAdmission;
            if (args != null)
            {
                if (batch?.Supported != true || !ReferenceEquals(batch.NativeArguments, args)) return preferred;
                if (batch.Epoch != mapEpoch || batch.Tick != CaptureCurrentGameTick() || batch.Revision != placementRevision)
                    return Array.Empty<FormationRuntime.NativeDestination>();
                return PlanGroupDestinations(batch, args, units, preferred);
            }

            // Preview plans live only for this call. Never publish the scratch batch to native dispatch.
            var result = preferred;
            CapturePreviewFormationAdmission(units, tribe, x, y, out _, (scratch, admitted) =>
            {
                result = admitted.Length == units.Length ? PlanGroupDestinations(scratch, null, admitted, preferred)
                    : Array.Empty<FormationRuntime.NativeDestination>();
            });
            return result;
        }

        private FormationRuntime.NativeDestination[] PlanGroupDestinations(ManualRegionAdmissionBatch batch,
            TribeIssueOrderMoveHereEventArgs args, FormationUnit[] units = null,
            FormationRuntime.NativeDestination[] preferred = null)
        {
            if (batch.Reachable == 0) return Array.Empty<FormationRuntime.NativeDestination>();
            bool formation = units != null;
            bool complete = formation && preferred.Length == units.Length;
            bool nativeSpread = !complete;
            if (complete && (batch.DeferredCount != 0 || batch.HasSlotlessRoutes || batch.HasMoatMember))
            {
                var seen = new HashSet<int>();
                foreach (var slot in preferred)
                    if (!seen.Add(slot.TileId)) { nativeSpread = true; break; }
            }
            // Preview, player waypoints and active patrol legs use the same wall pool.
            // The tribe retains the native waypoint and advances after members settle.
            bool wall = batch.Reachable > 1 && (args == null || batch.WallOrder ||
                (args.IsNewOrder && args.IsPatrolPath == (short)TribePatrolMode.None &&
                 (batch.FormationOrder || ReferenceEquals(manualPlayerMove.GroupArguments, args)))) &&
                IsLadderWallOverflowTarget(GameTileManagerAPI.Instance.GetTileId(batch.X, batch.Y));
            if (wall && !batch.MoatTarget)
                PrepareWallSlots(batch, complete && !nativeSpread ? units : null, preferred);
            if (!batch.DefaultSlotsPrepared && (nativeSpread || batch.MoatTarget)) PrepareGroupSlots(batch, args, nativeSpread);
            if (!formation) return null;
            if (!batch.DefaultSlotsPrepared)
            {
                if (complete && batch.RequiresMemberDispatch) BindPreferredSlots(batch, units, preferred);
                return preferred;
            }
            var result = new FormationRuntime.NativeDestination[units.Length];
            for (int i = 0; i < units.Length; i++)
            {
                if (!batch.TryGetDefaultDestination(units[i].UnitId, units[i].GlobalId, out int sx, out int sy))
                    return Array.Empty<FormationRuntime.NativeDestination>();
                result[i] = new FormationRuntime.NativeDestination(GameTileManagerAPI.Instance.GetTileId(sx, sy), sx, sy, units[i].Role);
            }
            return result;
        }

        private void BindPreferredSlots(ManualRegionAdmissionBatch batch, FormationUnit[] units,
            FormationRuntime.NativeDestination[] destinations)
        {
            int anchor = GameTileManagerAPI.Instance.GetTileId(batch.X, batch.Y);
            var bound = new FormationRuntime.NativeDestination[destinations.Length];
            var rebound = new List<KeyValuePair<int, PlanScope>>();
            // One suffix search for the slots of all members holding a moat or ladder route.
            Dictionary<int, byte[]> suffixes = null;
            if (batch.MoatRoutes is Dictionary<int, PlanScope> moat && moat.Count != 0)
            {
                var tiles = new List<int>();
                for (int i = 0; i < units.Length; i++)
                    if (moat.ContainsKey(units[i].UnitId)) tiles.Add(destinations[i].TileId);
                if (tiles.Count != 0)
                    // Option A: formation slots of a structure target may lie beyond the clicked surface class
                    // (stairs, deck, ground behind); the unfiltered component BFS reaches every one of them.
                    suffixes = FormationRuntime.TraceGroundSlotSuffixes(batch.X, batch.Y, tiles, null);
            }
            HashSet<int> climbSlots = null;
            BeginNativeProbeBatch();
            try
            {
                for (int i = 0; i < units.Length; i++)
                {
                    FormationRuntime.NativeDestination slot = destinations[i];
                    bound[i] = TryAcceptMemberSlot(batch, units[i].UnitId, slot.X, slot.Y, suffixes, ref climbSlots, out PlanScope plan)
                        ? slot : new FormationRuntime.NativeDestination(anchor, batch.X, batch.Y, slot.Role);
                    if (plan != null) rebound.Add(new KeyValuePair<int, PlanScope>(units[i].UnitId, plan));
                }
            }
            finally { EndNativeProbeBatch(); }
            // Commit only a complete decision: plans, member tiles and the formation's own array agree.
            for (int i = 0; i < bound.Length; i++)
            {
                destinations[i] = bound[i];
                batch.SetMemberDestination(units[i].UnitId, bound[i].X, bound[i].Y);
            }
            CommitSlotMoatRoutes(batch, rebound);
        }

        internal bool TryRejectPreparedFormationWithoutSlots(TribeIssueOrderMoveHereEventArgs args)
        {
            ManualRegionAdmissionBatch batch = manualAdmission;
            if (batch?.Supported != true || !ReferenceEquals(batch.NativeArguments, args) ||
                batch.Epoch != mapEpoch || batch.Tick != CaptureCurrentGameTick() || batch.Revision != placementRevision)
                return false;
            RejectPreparedMove(args);
            return true;
        }

        // G18: 118E00 has no E1D30 selector and writes the clicked tile into every member's
        // r_AttackMoveToTargetTileX/Y, so markers (0x1222A0, duplicate filter 0x417A0) and movement collapse
        // to one tile. Every admitted member receives its own slot here, also on structures, from moat or
        // ladder routes and when climbing (user decision 11.12.2026), like Vanilla's 11B520 spreads them.
        private void PrepareDefaultGroupDestinations(TribeIssueOrderMoveHereEventArgs args)
        {
            ManualRegionAdmissionBatch batch = manualAdmission;
            if (args.SkipOriginalFunction || batch?.Supported != true || batch.Reachable == 0 ||
                batch.Tribe != args.TribeId || batch.X != args.TileX || batch.Y != args.TileY ||
                formationRuntime?.HasPreparedFormation(args) == true) return;
            if (!batch.RequiresMemberDispatch && (!ManualCommandsEnabled || !TraversalEnabled || !batch.HasMoatMember || batch.Reachable < 2)) return;
            PlanGroupDestinations(batch, args);
        }

        private void PrepareGroupSlots(ManualRegionAdmissionBatch batch, TribeIssueOrderMoveHereEventArgs args, bool nativeSpread)
        {
            // Exact and all-wet groups used to keep the clicked tile; without slots they still do.
            // Groups with ordinary members keep their rejection before mutations.
            bool keepClickedTile = batch.ExactDestinations || batch.MoatTarget ||
                (batch.MoatRoutes is Dictionary<int, PlanScope> wet && wet.Count == batch.Reachable);
            var rebound = new List<KeyValuePair<int, PlanScope>>();
            BeginNativeProbeBatch();
            try
            {
                if (TryPrepareFriendlyMoatGroupSlots(batch) || !nativeSpread || !batch.RequiresMemberDispatch || batch.MoatTarget) return;
                // Option A (user decision 13.12.2026, "wie Vanilla"): the slots of 11B520/E1D30. One BFS of the
                // target component over the native edge bytes from the clicked tile, in Vanilla's queue order
                // (crest, then stairs or tower deck, then the ground behind), each member with Vanilla's spacing
                // (FormationModel.VanillaSlotSpacing). No surface-class filter: MovementSurfacePolicy still decides
                // per member (TryAcceptMemberSlot). Exception: an all-Assassin group keeps the clicked surface class,
                // because Vanilla uses its own selectors there (E0970/E0AC0, not audited for this change).
                var spacing = new int[batch.Count];
                bool allAssassins = true;
                GameTribeManagerAPI.Instance.TryGetTribeById(batch.Tribe, out GameTribe* tribe);
                bool tribeWide = tribe != null && tribe->N000007C5_2 != 0; // raw +0x5F8 (offset checked at install)
                int anchorTile = GameTileManagerAPI.Instance.GetTileId(batch.X, batch.Y);
                uint targetFlags = IsValidTileId(anchorTile) ? tileFlags[anchorTile] : 0;
                for (int i = 0; i < batch.Count; i++)
                {
                    if (batch.Members[i].Decision != ManualRegionAdmission.Reachable) continue;
                    int type = APIShared.UnitAccess.TryGetById(batch.Members[i].Id, out GameUnit* unit, out _) && unit != null
                        ? (int)unit->r_UnitChimp : -1;
                    allAssassins &= type == (int)eChimps.CHIMP_TYPE_ARAB_ASSASIN;
                    spacing[i] = FormationModel.VanillaSlotSpacing(tribeWide, targetFlags, batch.HasAcceptedMoatStart, type);
                }
                Func<int, bool> surfaceFilter = allAssassins ? CreateTargetSurfaceFilter(batch.X, batch.Y) : null;
                // The native caller abandons an assignment at cursor 3999. Read only the current
                // flood's selectable prefix, before applying each member's spacing and route rules.
                FormationRuntime.NativeDestination[] slots = FormationRuntime.CaptureGroundSlots(
                    batch.X, batch.Y, batch.Reachable == 1 ? 1 : FormationSlotSearchLimit, 1, false,
                    movementTargetAvailability, surfaceFilter, FormationSlotSearchLimit);
                if (slots.Length == 0) { if (args != null && !keepClickedTile) RejectPreparedMove(args); return; }
                // Moat and ladder members extend their admitted route by a dry suffix: one search for all slots.
                Dictionary<int, byte[]> suffixes = batch.MoatRoutes is Dictionary<int, PlanScope> moat && moat.Count != 0
                    ? FormationRuntime.TraceGroundSlotSuffixes(batch.X, batch.Y, Array.ConvertAll(slots, slot => slot.TileId), surfaceFilter)
                    : null;
                HashSet<int> climbSlots = null;
                // E1D30 uses one cursor for the group, including when spacing changes. A slot
                // search reaching the end returns the anchor and resumes after it for the next unit.
                int next = 0;
                for (int i = 0; i < batch.Count; i++)
                {
                    ManualRegionAdmissionBatch.Member member = batch.Members[i];
                    if (member.Decision != ManualRegionAdmission.Reachable) continue;
                    int x = batch.X, y = batch.Y;
                    while (next < slots.Length)
                    {
                        FormationRuntime.NativeDestination slot = slots[next++];
                        if (!FormationModel.PassesVanillaSlotSpacing(slot.X - batch.X, slot.Y - batch.Y, spacing[i]))
                            continue;
                        if (TryAcceptMemberSlot(batch, member.Id, slot.X, slot.Y, suffixes, ref climbSlots, out PlanScope plan))
                        {
                            x = slot.X; y = slot.Y;
                            if (plan != null) rebound.Add(new KeyValuePair<int, PlanScope>(member.Id, plan));
                            break;
                        }
                        // A route audit can traverse the member's whole stored route. A failed
                        // audit keeps the already proven anchor and does not retry it for every slot.
                        if (IsRouteBoundMember(batch, member.Id)) break;
                    }
                    if (next >= slots.Length && x == batch.X && y == batch.Y) next = 1;
                    member.DestinationX = x; member.DestinationY = y; member.HasDestination = true;
                    batch.Members[i] = member;
                }
                CommitSlotMoatRoutes(batch, rebound);
                batch.DefaultSlotsPrepared = true;
                Shared.DevDiag.Count("manual.slots.unique", slots.Length);
            }
            catch (Exception exception)
            {
                for (int i = 0; i < batch.Count; i++)
                    batch.Members[i].HasDestination = batch.Members[i].LadderFootDestination = false;
                if (args != null && !keepClickedTile) RejectPreparedMove(args); // Still before queues or native member mutations.
                TryLogDiagnosticFailure("manual-default-slots", exception);
            }
            finally { EndNativeProbeBatch(); }
        }

        // FBCB9319: 0x11B865..0x11B881 reads target logic flags 0x48F71B0 and keeps bit 8 or 28 in r12;
        // 0x11BEC6..0x11BF1F picks E1D30's spacing (tribe +0x5F8 -> 3, r12 or moat branch -> 1, type mask -> 4, else 2).
        internal const int VanillaSlotSpacingFlagsRva = 0x11B865;
        internal static readonly byte[] VanillaSlotSpacingFlagsBytes = {
            0x8B,0x84,0x08,0xB0,0x71,0x8F,0x04,0x44,0x8B,0xE0,0x49,0xC1,0xEC,0x08,0x41,0x83,0xE4,0x01,0x0F,0xBA,0xE0,0x1C,
            0x49,0x63,0xC7,0x4D,0x0F,0x42,0xE1 };
        internal const int VanillaSlotSpacingRva = 0x11BEC6;
        internal static readonly byte[] VanillaSlotSpacingBytes = {
            0x48,0x8B,0x44,0x24,0x50,0x66,0x83,0xB8,0xF8,0x05,0x00,0x00,0x00,0x74,0x0A,0xBA,0x03,0x00,0x00,0x00,0xE9,0x59,
            0xFC,0xFF,0xFF,0x4D,0x85,0xE4,0x0F,0x85,0x4B,0xFC,0xFF,0xFF,0x44,0x39,0x64,0x24,0x40,0x0F,0x85,0x40,0xFC,0xFF,
            0xFF,0x66,0x83,0xE9,0x27,0x66,0x83,0xF9,0x26,0x77,0x19,0x48,0xB8,0x01,0x00,0x38,0x00,0x40,0x00,0x00,0x00,0x41,
            0x8D,0x54,0x24,0x04,0x48,0x0F,0xA3,0xC8,0x0F,0x82,0x22,0xFC,0xFF,0xFF,0xBA,0x02,0x00,0x00,0x00,0xE9,0x18,0xFC,
            0xFF,0xFF };

        private const int FormationSlotSearchLimit = 3999;

        // Admitted only to the clicked tile: a friendly moat route or Assassin climbing (slotless ladder routes are retargeted separately).
        private static bool IsRouteBoundMember(ManualRegionAdmissionBatch batch, int id) =>
            batch.AssassinClimbers?.Contains(id) == true ||
            (batch.MoatRoutes is Dictionary<int, PlanScope> routes && routes.ContainsKey(id));

        // G18: may this admitted member take (x, y) instead of the clicked tile? A slot from the target's
        // component BFS lies on the target's PCL and is edge-connected to it, so a member that reaches
        // the target reaches the slot by the same proof as SameRegion; only its movement surface
        // (MovementSurfacePolicy) must allow the slot. A route-bound member needs a route to the slot:
        // - moat route: its admitted route plus the slot's dry suffix, audited live (no new field, no probe);
        // - slotless ladder (route graph): the slot lies in the target's component; the landing replan routes
        //   from the ladder exit to the slot exactly as to the clicked tile;
        // - climbing Assassin: the unit's own proof to the click followed by a directed dry walk.
        // The set belongs to this allocation only. Preview never lends state to execution.
        private bool TryAcceptMemberSlot(ManualRegionAdmissionBatch batch, int id, int x, int y,
            Dictionary<int, byte[]> suffixes, ref HashSet<int> climbSlots, out PlanScope plan)
        {
            plan = null;
            if (x == batch.X && y == batch.Y) return true;
            if (!APIShared.UnitAccess.TryGetById(id, out GameUnit* unit, out _) || unit == null ||
                !APIShared.UnitAccess.IsReallyAlive(unit) || (uint)x >= MapWidth || (uint)y >= MapWidth) return false;
            int tile = GameTileManagerAPI.Instance.GetTileId(x, y);
            if (!IsValidTileId(tile) || IsForbiddenMoveDestination(batch.Player, x, y) ||
                !MovementSurfacePolicy.Allows(ResolveMovementSurface(unit), ReadMovementSurfaceTile(tile)))
                return false;
            // A slotless ladder member keeps its first stage; after the climb the landing replan routes to the
            // stored target, so the approach is retargeted to the slot of the click's component at dispatch.
            if (batch.HasSlotlessRoute(id) || batch.IsDeferred(id, unit->r_GlobalId))
                return pathRegionGrid[tile] == pathRegionGrid[GameTileManagerAPI.Instance.GetTileId(batch.X, batch.Y)];
            if (!IsRouteBoundMember(batch, id)) return true;
            if (batch.AssassinClimbers?.Contains(id) == true)
            {
                // CaptureGroundSlots uses the live outward edge mask, not just component equality.
                // Audit gates and corners once per edge. A foreign tile rule or a different surface
                // needs the original per-unit probe. The movement builder still chooses the actual climb.
                if (Traversal != null && !APIShared.Pathfinding.RouteTileRules.HasRules &&
                    ResolveMovementSurface(unit) == RouteSurfaceClass.Any && unit->r_ControllableForPlayerId == batch.Player)
                {
                    if (climbSlots == null)
                    {
                        Traversal.RefreshPlacementGateAccess(batch.Player);
                        climbSlots = new HashSet<int>();
                        foreach (var destination in FormationRuntime.CaptureGroundSlots(batch.X, batch.Y,
                            FormationSlotSearchLimit, 1, false, movementTargetAvailability, null,
                            FormationSlotSearchLimit, (from, to, direction) =>
                                Traversal.IsDryRallyEdge(batch.Player, from, to, direction)))
                            climbSlots.Add(destination.TileId);
                    }
                    if (climbSlots.Contains(tile)) return true;
                }
                if (!TryCreateMoveRuleQuery(batch.Tribe, batch.Player, x, y, null, out MoveRuleQuery query, out _))
                    return false;
                return ProbeMoveMemberNative(ref query, id, unit, out bool usedLadder) && !usedLadder;
            }
            if (!(batch.MoatRoutes is Dictionary<int, PlanScope> routes) || !routes.TryGetValue(id, out PlanScope admitted) ||
                suffixes == null || !suffixes.TryGetValue(tile, out byte[] suffix)) return false;
            return Traversal.TryExtendManualMoatRoute(admitted, unit, x, y, suffix, out plan);
        }

        private static void CommitSlotMoatRoutes(ManualRegionAdmissionBatch batch, List<KeyValuePair<int, PlanScope>> rebound)
        {
            if (rebound.Count == 0) return;
            var routes = batch.SlotMoatRoutes as Dictionary<int, PlanScope>;
            if (routes == null) batch.SlotMoatRoutes = routes = new Dictionary<int, PlanScope>();
            foreach (KeyValuePair<int, PlanScope> pair in rebound) routes[pair.Key] = pair.Value;
        }

        // G18/FOR-01: the surface class of a structure target. Since option A (13.12.2026) only all-Assassin
        // groups keep their slots on it (default slots and formations); every other group spreads like Vanilla.
        internal Func<int, bool> CreateTargetSurfaceFilter(int x, int y)
        {
            if ((uint)x >= MapWidth || (uint)y >= MapWidth || tileFlags == null) return null;
            int target = GameTileManagerAPI.Instance.GetTileId(x, y);
            if (!IsValidTileId(target) || (tileFlags[target] & CursorSpecialStructureTileFlagMask) == 0) return null;
            ulong surface = ReadSurfaceClass(target);
            return tile => IsValidTileId(tile) && ReadSurfaceClass(tile) == surface;
        }

        // Equal classes give every member the same MovementSurfacePolicy answer as for the target.
        private ulong ReadSurfaceClass(int tile) =>
            (tileFlags[tile] & CursorSpecialStructureTileFlagMask) | ((ulong)ReadMovementSurfaceTile(tile) << 32) |
            (IsKeepMoveSurface(tile) ? 1UL << 40 : 0) | (IsFortificationRoofDestination(tile) ? 1UL << 41 : 0);

        private void ApplyDefaultGroupDestination(SHCDESE.EventAPI.Units.UnitMoveHereEventArgs args)
        {
            ManualRegionAdmissionBatch batch = manualAdmission;
            // 118E00 passes the clicked tile for every member. Route-bound members are included (G18):
            // their admitted plan targets the same destination (FindManualMoatPlan, IsAdmittedAssassinClimber).
            if (args.SkipOriginalFunction || GetCurrentUnitMoveFrame() != null || batch?.RequiresMemberDispatch != true || !batch.CommonEntered ||
                args.TileX != batch.X || args.TileY != batch.Y ||
                batch.Epoch != mapEpoch || batch.Tick != CaptureCurrentGameTick() || batch.Revision != placementRevision ||
                manualAdmissionSlot == IntPtr.Zero || Marshal.ReadIntPtr(manualAdmissionSlot) != batch.NativeState ||
                !APIShared.UnitAccess.TryGetById(args.UnitId, out GameUnit* unit, out _) || unit == null ||
                !APIShared.UnitAccess.IsReallyAlive(unit) || unit->r_TribeId != batch.Tribe ||
                unit->r_ControllableForPlayerId != batch.Player ||
                !batch.TryGetDefaultDestination(args.UnitId, unit->r_GlobalId, out int x, out int y)) return;
            args.TileX = x; args.TileY = y;
            unit->r_AttackMoveToTargetTileX = (ushort)x;
            unit->r_AttackMoveToTargetTileY = (ushort)y;
        }

        private bool TryApplySlotlessGroupDestination(SHCDESE.EventAPI.Units.UnitMoveHereEventArgs args,
            out ManualRegionAdmissionBatch batch, out SlotlessLadderApproach route)
        {
            batch = manualAdmission;
            route = default;
            if (args.SkipOriginalFunction || GetCurrentUnitMoveFrame() != null ||
                !IsCurrentSlotlessGroupBatch(batch) || !batch.IsMemberDestination(args.UnitId, args.TileX, args.TileY) ||
                !APIShared.UnitAccess.TryGetById(args.UnitId, out GameUnit* unit, out _) || unit == null ||
                !APIShared.UnitAccess.IsReallyAlive(unit) || unit->r_TribeId != batch.Tribe ||
                unit->r_ControllableForPlayerId != batch.Player ||
                !batch.TryGetSlotlessRoute(args.UnitId, unit->r_GlobalId, out SlotlessLadderApproach admitted) ||
                // G18: the member's own slot (default or formation) replaces the clicked tile after the climb.
                !SlotlessLadderRuntime.TryRetarget(admitted, args.TileX, args.TileY, out route)) return false;
            int target = GameTileManagerAPI.Instance.GetTileId(args.TileX, args.TileY);
            int anchor = GameTileManagerAPI.Instance.GetTileId(batch.X, batch.Y);
            if (IsValidTileId(target) && IsValidTileId(anchor) && pathRegionGrid[target] == pathRegionGrid[anchor])
            {
                route.GroupSlots = batch.LadderSlots ??= new LadderGroupSlots { X = batch.X, Y = batch.Y };
                route.GroupSlots.Assigned.Add(target);
            }
            args.TileX = route.EntryX;
            args.TileY = route.EntryY;
            return true;
        }

        private bool IsCurrentSlotlessGroupBatch(ManualRegionAdmissionBatch batch) =>
            batch?.Supported == true && batch.CommonEntered && ReferenceEquals(manualAdmission, batch) &&
            batch.Epoch == mapEpoch && batch.Tick == CaptureCurrentGameTick() && batch.Revision == placementRevision &&
            batch.NativeArguments is TribeIssueOrderMoveHereEventArgs order && !order.SkipOriginalFunction &&
            order.TribeId == batch.Tribe && order.TileX == batch.X && order.TileY == batch.Y &&
            manualAdmissionSlot != IntPtr.Zero && Marshal.ReadIntPtr(manualAdmissionSlot) == batch.NativeState;

        private bool RequiresManualMemberDispatch(int tribe, int x, int y) => manualAdmissionReady && !disposed &&
            manualAdmission?.CommonEntered == false &&
            manualAdmission?.RequiresMemberDispatch == true && manualAdmission.Tribe == tribe &&
            manualAdmission.X == x && manualAdmission.Y == y && manualAdmission.Epoch == mapEpoch &&
            manualAdmission.Tick == CaptureCurrentGameTick() && manualAdmission.Revision == placementRevision &&
            (manualAdmission.MoatRuleVersion < 0 || manualAdmission.MoatRuleVersion == APIShared.Pathfinding.RouteTileRules.Version) &&
            manualAdmission.NativeArguments is TribeIssueOrderMoveHereEventArgs args && !args.SkipOriginalFunction &&
            args.TribeId == tribe && args.TileX == x && args.TileY == y;

        internal Action<TribeIssueOrderMoveHereEventArgs, ManualRegionAdmissionBatch> reconcileMarchPace;
        internal bool DispatchesMarchPace => tribeMoveSubscription != null && reconcileMarchPace != null;

        private void ReconcileMarchPaceAfterMove(TribeIssueOrderMoveHereEventArgs args)
        {
            var batch = manualAdmission;
            if (args.ReturnValue != 1) return;
            bool filtered = batch != null && batch.Tribe == args.TribeId &&
                batch.X == args.TileX && batch.Y == args.TileY &&
                batch.Epoch == mapEpoch && batch.Tick == CaptureCurrentGameTick() &&
                (batch.PatrolLeg || batch.HasFailedMove || batch.Excluded > 0 && (batch.CommonEntered || batch.HasNativeSkipMember));
            reconcileMarchPace?.Invoke(args, filtered ? batch : null);
        }

        internal ManualRegionAdmissionBatch GetMoveQueueExclusions(TribeIssueOrderMoveHereEventArgs args)
        {
            // An executed gate rejection remains true after the search decision is invalidated.
            ManualRegionAdmissionBatch batch = manualAdmission;
            // A gate receipt needs the common mover; native skips (GRP-01) hold without it.
            return batch?.Excluded > 0 && (batch.CommonEntered || batch.HasNativeSkipMember) && batch.Epoch == mapEpoch &&
                ReferenceEquals(batch.NativeArguments, args) && !args.SkipOriginalFunction &&
                batch.Tribe == args.TribeId && batch.X == args.TileX && batch.Y == args.TileY
                ? batch : null;
        }

        private void InvalidateManualGroupAdmission()
        {
            if (manualAdmission != null) manualAdmission.Supported = false;
            if (manualAdmissionSlot != IntPtr.Zero) Marshal.WriteIntPtr(manualAdmissionSlot, IntPtr.Zero);
        }

        private void ResetManualGroupAdmission()
        {
            InvalidateManualGroupAdmission();
            manualAdmission = null;
            ResetTribeMoveFrames();
            moveAdmissionParents?.Clear();
            manualPlayerMove = default;
        }

        private bool CanRestoreManualAdmission(IntPtr pointer)
        {
            if (pointer == IntPtr.Zero) return true;
            ManualRegionAdmissionBatch batch = manualAdmission;
            if (batch != null && batch.NativeState == pointer)
                return batch.Supported && batch.Epoch == mapEpoch && batch.Revision == placementRevision;
            if (moveAdmissionParents != null)
                foreach (ManualRegionAdmissionBatch parent in moveAdmissionParents)
                    if (parent != null && parent.NativeState == pointer)
                        return parent.Supported && parent.Epoch == mapEpoch && parent.Revision == placementRevision;
            return false;
        }

        private int QueryManualGroupRegion(int player, int source, int target, int mode)
        {
            Shared.DevDiag.Count("manual.admission.regionQuery");
            return QueryGroupRegionPreservingState(player, source, target, mode);
        }

        private int QueryPreviewGroupRegion(int player, int source, int target, int mode)
        {
            Shared.DevDiag.Count("manual.preview.regionQuery");
            return QueryGroupRegionPreservingState(player, source, target, mode);
        }

        private int QueryGroupRegionPreservingState(int player, int source, int target, int mode) =>
            QueryGroupRegionPreservingState(player, source, target, mode, out _);

        private int QueryGroupRegionPreservingState(int player, int source, int target, int mode, out bool usesPortals)
        {
            byte* manager = (byte*)nativePathManager;
            int fallback = *(int*)(manager + 0x98), state = *(int*)(manager + 0xC0), counter = *(int*)(manager + 0xC4);
            int next;
            try
            {
                next = originalRegionPairReachability(nativePathManager, player, source, target, mode);
                usesPortals = *(int*)(manager + 0xC0) == 1;
            }
            finally { *(int*)(manager + 0x98) = fallback; *(int*)(manager + 0xC0) = state; *(int*)(manager + 0xC4) = counter; }

            if (next == 0 &&
                (mode == (int)PathConnectionQueryMode.ExcludeLadderClimb || mode == (int)PathConnectionQueryMode.IncludeAll) &&
                APIShared.Pathfinding.GroundPortals.TryGetNextComponent(player, source, target, out int groundNext))
            {
                usesPortals = false;
                return groundNext;
            }
            return next;
        }

        internal FormationUnit[] AdmitFormationMembers(FormationUnit[] units, int tribe, int x, int y)
        {
            ManualRegionAdmissionBatch batch = manualAdmission;
            if (batch?.Supported != true || batch.Tribe != tribe || batch.X != x || batch.Y != y ||
                batch.Epoch != mapEpoch || batch.Tick != CaptureCurrentGameTick() || batch.Revision != placementRevision)
                return units;
            return FilterFormationMembers(units, batch);
        }

        private static FormationUnit[] FilterFormationMembers(FormationUnit[] units, ManualRegionAdmissionBatch batch)
        {
            int count = 0;
            foreach (FormationUnit unit in units) if (!batch.IsExcluded(unit.UnitId, unit.GlobalId) || batch.IsDeferred(unit.UnitId, unit.GlobalId)) count++;
            if (count == units.Length) return units;
            var movers = new FormationUnit[count];
            count = 0;
            foreach (FormationUnit unit in units) if (!batch.IsExcluded(unit.UnitId, unit.GlobalId) || batch.IsDeferred(unit.UnitId, unit.GlobalId)) movers[count++] = unit;
            return movers;
        }
    }
}
