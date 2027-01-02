using Pathfinding;
using System;
using Pathfinding.UnitCommands;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
namespace CommandFixture
{
    internal sealed unsafe class AssassinPathfindingRuntime
    {
        internal int FindWallApproach(GameUnit* unit,int sx,int sy,int tx,int ty) => -1;
        internal int Calls;
        internal bool TryProveGroupClimb(GameUnit* unit, int sx, int sy, int tx, int ty)
        {
            Calls++;
            return sx == 11 && sy == 12 && tx == 20 && ty == 20;
        }
        internal bool RejectUnreachableCursorClimb(GameUnit* unit, int x, int y, int tick, long revision) => false;
    }
    internal enum AliveState { IsAlive, Dead }
    [StructLayout(LayoutKind.Sequential, Size = 0x490)]
    internal struct GameUnit
    {
        internal AliveState r_AliveState;
        internal int r_ControllableForPlayerId, r_CurrentTilePositionX, r_CurrentTilePositionY;
        internal uint r_GlobalId, r_CurrentPositionTileId;
        internal ushort r_AttackMoveToTargetTileX, r_AttackMoveToTargetTileY;
        internal bool Digger;
        internal int r_UnitChimp;
        internal int r_TribeId, r_AI_LastIssuedTribeCommand;
        internal ushort r_IsKilledByProjectile;
        internal ushort r_PathConnectionMode;
        internal ushort r_NextTilePositionX2, r_NextTilePositionY2;
        internal ushort r_MovementSubstep;
        internal ushort r_PathPlanStateBitFlags;
        internal ushort N000000DB, N000000D8;
        internal int r_AIState;
    }
    internal enum TribeMoveType { DefaultInSync, Fast }
    internal unsafe struct GameTribe { internal int r_PlayerIdOwner, r_LeaderUnitId, r_UnitsInGroup; internal ushort N000007C5_2;
        // Patrol order fields in production order: ten contiguous (X, Y) points, then index and count.
        internal SHCDESE.Interop.Enums.TribePatrolMode r_PatrolMode; internal ushort r_PatrolPoint1TileX, r_PatrolPoint1TileY;
        internal fixed ushort PatrolPointTail[18]; internal ushort r_PatrolCurrentTargetIndex, r_CurrentPatrolPoints; }
    internal unsafe sealed class GameTribeManagerAPI
    {
        internal static GameTribeManagerAPI Instance = new();
        internal GameTribe* Tribe;
        internal Func<TribeIssueOrderMoveHereEventArgs, bool> Move;
        internal bool IssueMoveHereCommand(int tribe, int x, int y, bool isPatrolPath, int bIsNewOrder, TribeMoveType tribeMoveType) =>
            Move(new TribeIssueOrderMoveHereEventArgs { TribeId = tribe, TileX = x, TileY = y,
                IsPatrolPath = isPatrolPath ? (short)1 : (short)0, IsNewOrder = bIsNewOrder == 1, MoveType = tribeMoveType });
        internal bool TryGetTribeById(int id, out GameTribe* tribe) { tribe=Tribe; return id==1 && tribe!=null; }
    }
    internal sealed class GamePlayerManagerAPI
    {
        internal static GamePlayerManagerAPI Instance = new();
        internal bool Ai;
        internal bool IsAIPlayer(int id) => Ai;
        internal bool IsPlayerIdValid(int id) => id>=1 && id<=8;
        internal bool IsPlayerAlliedTo(int first, int second) => first == second || first == 1 && second == 2;
    }
    internal sealed class GameTileManagerView { internal byte[] PathEdgeMaskGrid=new byte[640000]; internal ushort[] PathConnectionGrid=new ushort[640000]; internal int[] LogicGrid=new int[640000]; }
    internal sealed class GameTileManagerAPI
    {
        internal static GameTileManagerAPI Instance = new();
        internal GameTileManagerView TileManager=new();
        internal int[] TileUnitIdGrid=new int[640000];
        internal int GetTileUnitId(int tile)=>TileUnitIdGrid[tile];
        internal int GetTileId(int x,int y)=>y*800+x;
        internal bool IsTileInsideMapBounds(int x, int y) => (uint)x < 800 && (uint)y < 800;
        internal (int X, int Y) GetTileVectorFromId(int tile) => (tile % 800, tile / 800);
        internal unsafe ushort* MapColumnLookupTable;
    }
    internal sealed class UnitMoveHereEventArgs {internal bool SkipOriginalFunction;internal int UnitId,TileX,TileY;}
    internal sealed class TribeIssueOrderMoveHereEventArgs
    {
        internal EventHookPhase Phase;
        internal bool SkipOriginalFunction;
        internal int TribeId=1, TileX=20, TileY=20;
        internal short IsPatrolPath;
        internal bool IsNewOrder = true;
        internal TribeMoveType MoveType;
        internal long ReturnValue;
    }
    internal enum EventHookPhase { Pre, Post }
    internal enum TribeAICommand { AttackWallTileId = 23, Unknown35 = 35 }
    internal sealed class TribeIssueOrderWithTargetEventArgs
    {
        internal EventHookPhase Phase;
        internal bool SkipOriginalFunction;
        internal TribeAICommand AICommand;
        internal int TribeId, TargetValue1;
        internal long ReturnValue;
    }
    internal unsafe sealed partial class FormationRuntime
    {
        internal bool Prepared;
        internal bool IsDispatching => Prepared;
        internal bool Pending;
        internal bool HasPendingFormation(TribeIssueOrderMoveHereEventArgs args)=>Pending;
        internal bool HasPreparedFormation(TribeIssueOrderMoveHereEventArgs args)=>Prepared;
        internal Action<TribeIssueOrderMoveHereEventArgs> Observe;
        internal void OnTribeIssueOrderMoveHere(TribeIssueOrderMoveHereEventArgs args) => Observe?.Invoke(args);
    }
    // Slotless ladder seam of the route graph (MoveRouteStages.GraphRoute). The legacy fixtures register
    // no ladder (Runtime null); the route graph tests (ManualLadderHarness) install a scripted runtime:
    // ladders by id with their endpoint components and live participants, DF720 ranking as in production.
    internal sealed class SlotlessLadderRuntime
    {
        internal bool HasBorrowedPortals { get; set; }
        internal sealed class Ladder { internal int Id, EntryTile, ExitTile, EntryComponent, ExitComponent, Participants; }
        internal readonly List<Ladder> Ladders = new();
        internal bool HasActiveLadders => Ladders.Count != 0;
        internal Func<int, int, int> Distance = (unit, tile) => 0;
        internal bool TrySelectLadder(int unitId, int source, int target, Func<int, int> pending, out int ladderId, out int entryTile)
        {
            ladderId = entryTile = 0; int best = int.MaxValue;
            bool bestFull = true;
            foreach (Ladder ladder in Ladders)
            {
                int load = ladder.Participants + (pending?.Invoke(ladder.Id) ?? 0);
                if (ladder.EntryComponent != source || ladder.ExitComponent != target) continue;
                int score = Distance(unitId, ladder.EntryTile) + 8 * load;
                bool full = load >= 50;
                if (ladderId != 0 && (full != bestFull ? full : score > best || score == best && ladder.Id >= ladderId)) continue;
                best = score; bestFull = full; ladderId = ladder.Id; entryTile = ladder.EntryTile;
            }
            return ladderId != 0;
        }
        internal bool TryCreateApproach(int unitId, int ladderId, int entryTile, int x, int y, bool localUi, out SlotlessLadderApproach route)
        {
            route = null;
            foreach (Ladder ladder in Ladders)
                if (ladder.Id == ladderId && ladder.EntryTile == entryTile)
                    route = new SlotlessLadderApproach { Ladder = new SlotlessLadderRecord(ladderId, 1, 1) { Participants = ladder.Participants },
                        EntryTile = entryTile, ExitTile = ladder.ExitTile, EntryX = entryTile % 800, EntryY = entryTile / 800, TargetX = x, TargetY = y };
            return route != null;
        }
        internal static bool TryRetarget(SlotlessLadderApproach admitted, int x, int y, out SlotlessLadderApproach route)
        { route = admitted?.WithTarget(x, y); return route != null; }
    }
    internal static class SlotlessLadderCandidate { internal static SlotlessLadderRuntime Runtime { get; set; } }
    internal struct LadderGeometry
    {
        internal int Foot, Crest, FootComponent;

        internal static bool TryReadInstalled(int id, uint globalId, out LadderGeometry geometry)
        {
            geometry = default;
            if (globalId != 1 || SlotlessLadderCandidate.Runtime == null) return false;
            foreach (var ladder in SlotlessLadderCandidate.Runtime.Ladders)
            {
                if (ladder.Id != id) continue;
                geometry = new LadderGeometry
                {
                    Foot = ladder.EntryTile, Crest = ladder.ExitTile, FootComponent = ladder.EntryComponent
                };
                return true;
            }
            return false;
        }
    }
    internal struct ManualRouteStage
    {
        internal bool Ladder;
        internal int LadderId, EntryX, EntryY, ExitX, ExitY;
        internal UnitCommandPathRuntime.PlanScope StagePlan;
        internal int[] SubsequentEntries;
        internal int LastExitTile;
    }
    public unsafe partial class UnitCommandPathRuntime
    {
        private sealed class ClimbingMoveBatch {}
        [System.ThreadStatic] private static ClimbingMoveBatch stagedClimbingMoves;
        private bool TryQualifyClimbingMoveCursor(AttackCursorPairScope template, int[] ids, string token, ref MoveRuleQuery query,
            ref AttackCursorPairScope bound, ref CursorGroupRouteSummary group) => false;
        private void StageClimbingMoves(TribeIssueOrderMoveHereEventArgs args, bool vetoed) {}
        private FormationRuntime formationRuntime;
        // Only the native AI siege assault (SlotlessLadderAiSiege) is admitted for AI tribes; none here.
        private static bool IsAiLadderAssaultMove(TribeIssueOrderMoveHereEventArgs args, GameTribe* tribe) => false;
        // Defers a native AttackUnit reissue only while a private ladder climber waits; no climber here.
        private void DeferSlotlessAttackReissue(TribeIssueOrderWithTargetEventArgs args) { }
        private const int MapWidth=800;
        private IntPtr nativePathManager;
        private IntPtr nativeTribeManager;
        private bool disposed;
        private Func<IntPtr,int,int> originalFirstGroupUnitOnCompletedMoat;
        private Func<IntPtr,int,int,int,int,int> originalRegionReachability;
        private byte* nativeUnitManager;
        private bool ManualCommandsEnabled=true, TraversalEnabled;
        // No tile rules in this legacy command fixture; the actual rule guard is exercised by ForbiddenMoveTargetTests.
        private bool IsForbiddenMoveTarget(int tribe,int x,int y) => false;
        private MaintenanceProvider Traversal;
        private sealed class MaintenanceProvider
        {
            internal Func<int, int, int, int, bool> RallyEdge;
            internal void RefreshPlacementGateAccess(int player) { }
            internal bool IsDryRallyEdge(int player, int from, int to, int direction) => RallyEdge?.Invoke(player, from, to, direction) ?? true;
            internal int Invalidations, TileInvalidations, DirectionInvalidations, Resets;
            internal void InvalidateFastMoatData()=>Invalidations++;
            internal void InvalidateFastMoatTile(int tile)=>TileInvalidations++;
            internal void InvalidateFastMoatDirections()=>DirectionInvalidations++;
            internal void LogAndResetFastMoatMetrics()=>Resets++;
            internal ManualRegionAdmission MoatVerdict;
            internal Func<int, int, bool> WetPrefix = null;
            internal Func<int, int, bool> CursorWetPrefix = null;
            internal bool TryProbeShortManualMoatRoute(int player, GameUnit* unit, int x, int y) => WetPrefix?.Invoke(x, y) == true;
            internal bool TryPrepareShortManualMoatRoute(PlanScope plan, GameUnit* unit) => WetPrefix?.Invoke(plan.TargetX, plan.TargetY) == true;
            internal int CursorClassifications;
            // WetPrefixVerdict (optional) models a budget end (Unknown) of the entrance field.
            internal Func<int, int, ManualRegionAdmission> WetPrefixVerdict = null;
            // CursorSlicePending models a far member whose UI field the per-frame cursor slice cannot reach:
            // only a sliced cursor call answers Unknown; the click and the full-field preview see MoatVerdict.
            internal bool CursorSlicePending;
            internal int FullFieldClassifications;
            // Route graph double: Graph (optional) scripts the first stage per target, moat flag and portal
            // class; without it the legacy moat verdicts answer moat-only questions.
            internal Func<int, int, bool, int, (ManualRegionAdmission Result, ManualRouteStage Stage)> Graph;
            internal int GraphQueries;
            // Ground cursor witness of the moat topology (TryQualifyCapturedGroupCursorRoute): it has no ladder edge;
            // CursorMoatWitness scripts a moat-only witness of the first selected member.
            internal bool CursorMoatWitness;
            internal int CursorTraversalQueries;
            internal bool TryQualifySelectedGroupCursorRouteTraversal(AttackCursorPairScope template, int[] ids, string token,
                ref AttackCursorPairScope boundScope, out CursorGroupRouteSummary group)
            {
                CursorTraversalQueries++;
                group = default; group.SelectionSignature = token; group.SelectedUnits = ids.Length;
                if (CursorMoatWitness) { boundScope = new AttackCursorPairScope { UnitId = ids[0] }; group.AllowFallback = true; }
                return true;
            }
            internal ManualRegionAdmission ClassifyManualRoute(PlanScope plan, GameUnit* unit, bool moat, int portals,
                ref int remaining, ref bool refreshed, bool cursor, bool fullField, out ManualRouteStage stage)
            {
                stage = default; GraphQueries++;
                if (Graph != null) { var answer = Graph(plan.TargetX, plan.TargetY, moat, portals); stage = answer.Stage; return answer.Result; }
                return moat ? ClassifyManualMoatRoute(plan, unit, ref remaining, ref refreshed, cursor, fullField) : ManualRegionAdmission.Unknown;
            }
            internal ManualRegionAdmission ClassifyManualMoatRoute(PlanScope plan, GameUnit* unit, ref int remaining, ref bool refreshed,
                bool cursor = false, bool fullField = false)
            {
                if (cursor) CursorClassifications++;
                if (cursor && fullField) FullFieldClassifications++;
                if (cursor && !fullField && CursorSlicePending) return ManualRegionAdmission.Unknown;
                if (WetPrefixVerdict != null) return WetPrefixVerdict(plan.TargetX, plan.TargetY);
                return WetPrefix == null ? MoatVerdict : WetPrefix(plan.TargetX, plan.TargetY) ? ManualRegionAdmission.Reachable : ManualRegionAdmission.Excluded;
            }
            // G18 slot extension: SlotAudit models the live audit of admitted route + suffix. The suffix must
            // lead from the admitted (clicked) tile to the slot; a wrong suffix is counted and refused.
            internal bool SlotAudit = true;
            internal int SlotExtensions, SuffixMismatches;
            internal bool TryExtendManualMoatRoute(PlanScope admitted, GameUnit* unit, int x, int y, byte[] suffix, out PlanScope plan)
            {
                plan = null;
                SlotExtensions++;
                int[] dx = { 0, 1, 1, 1, 0, -1, -1, -1 }, dy = { -1, -1, 0, 1, 1, 1, 0, -1 };
                int cx = admitted.TargetX, cy = admitted.TargetY;
                foreach (byte direction in suffix) { cx += dx[direction]; cy += dy[direction]; }
                if (cx != x || cy != y) { SuffixMismatches++; return false; }
                if (!SlotAudit) return false;
                plan = new PlanScope(admitted.UnitId, x, y) {
                    PlayerId = admitted.PlayerId, UnitGlobalId = admitted.UnitGlobalId, IdentityBound = true };
                return true;
            }
        }
        private MoveCommandScope activeMoveCommand;
        private AttackCommandScope activeAttackCommand;
        private bool manualWallAttackReady;
        private readonly struct ManualUnitAttackRoute {}
        private DirectFillCommandScope activeDirectFillCommand;
        private MoatWorkSelectionScope activeMoatWorkSelection;
        private PlanScope activePlan, pendingPlan;
        private UnitMoveFrame unitMoveFrame;
        private AttackApproachDiagnosticScope activeAttackApproachDiagnostic;
        private BuildingApproachPerformanceScope activeBuildingApproachPerformance;
        private BuildingConsumerPerformanceScope activeBuildingConsumerPerformance;
        private ushort[] pathRegionGrid=new ushort[800*800];
        private Func<IntPtr,int,int,int,int> originalCentralMovementPlan;
        private sealed class AttackCommandScope { internal int Sequence, Command, TargetValue1; }
        private static bool IsBuildingAttackCommand(int command) => command == 5;
        private sealed class DirectFillCommandScope {}
        private sealed class MoatWorkSelectionScope { internal int RelationshipMode; }
        private sealed class AttackApproachDiagnosticScope {}
        private sealed class BuildingApproachPerformanceScope {}
        private sealed class BuildingConsumerPerformanceScope {}
        internal sealed class PlanScope
        {
            internal PlanScope() {}
            internal PlanScope(int id,int x,int y) { UnitId=id; TargetX=x; TargetY=y; }
            internal int UnitId, PlayerId, TargetX, TargetY, RouteStartX, RouteStartY;
            internal uint UnitGlobalId;
            internal bool IdentityBound, ExactRouteEndpoints;
        }
        private sealed class UnitMoveFrame {internal bool Stale;}
        private UnitMoveFrame GetCurrentUnitMoveFrame(){if(unitMoveFrame?.Stale==true)unitMoveFrame=null;return unitMoveFrame;}
        private sealed class MoveCommandScope
        {
            internal int Sequence=77;
            internal int TribeId=1, TargetX=20, TargetY=20, UnitsOnMoatAtDispatch=1;
            internal int[] ActiveUnitIdsAtDispatch={1,2};
            internal bool NativeCommonFallback;
            internal int UnitMoveCalls;
        }
        private void ClearUnitMoveFrames()=>unitMoveFrame=null;
        private Action<TribeIssueOrderMoveHereEventArgs> queueMoveEvent;
        private Action<TribeIssueOrderWithTargetEventArgs> queueTargetEvent;
        private readonly List<string> order = new();
        private bool failMovePre;
        private void ObserveTribeMoveOrder(TribeIssueOrderMoveHereEventArgs args)
        {
            order.Add("move-"+args.Phase);
            if(args.Phase==EventHookPhase.Pre) { PushManualCommandContext(); activeMoveCommand=new MoveCommandScope(); if(failMovePre)throw new Exception("pre failure"); }
            else RestoreManualCommandContext();
        }
        private void ObserveTribeTargetOrder(TribeIssueOrderWithTargetEventArgs args)
        {
            order.Add("target-"+args.Phase);
            if (args.Phase == EventHookPhase.Pre)
            {
                BeginWetWallAttack(args);
                activeAttackCommand = new AttackCommandScope();
            }
            else
            {
                EndWetWallAttack(args);
                activeAttackCommand = null;
            }
        }
        private void EnsureMoveCommandGroupSummary(MoveCommandScope command) {}
        private static bool IsValidTileId(int tile)=>(uint)tile<800*800;
        private readonly HashSet<int> completedMoatTiles = new();
        private bool IsCompletedMoatTile(int tile) => completedMoatTiles.Contains(tile);
        private enum CompletedMoatRelationship { None, Friendly }
        private CompletedMoatRelationship ResolveCompletedMoatRelationship(int player, int tile) =>
            IsCompletedMoatTile(tile) ? CompletedMoatRelationship.Friendly : CompletedMoatRelationship.None;
        // The extracted command seam exercises admission and the existing native-slot allocator.
        // Live wet slot planning is covered by the island cohort acceptance scenario.
        private uint climbingGlobal;
        private bool WitnessClimbingAction(int id,GameUnit* unit,AttackCursorPairScope scope,out int x,out int y)
        { x=y=20; return IsActiveClimbingTransition(unit); }
        private bool TryPlanClimbingMove(int id,GameUnit* unit,in MoveRuleQuery query,out int x,out int y)
        { x=20; y=20; return IsActiveClimbingTransition(unit); }
        private bool IsActiveClimbingTransition(GameUnit* unit) => climbingGlobal != 0 && unit->r_GlobalId == climbingGlobal;
        private bool TryPrepareFriendlyMoatGroupSlots(ManualRegionAdmissionBatch batch) => false;
        private readonly HashSet<(int X, int Y)> forbiddenSlots = new HashSet<(int, int)>();
        private bool IsForbiddenMoveDestination(int player, int x, int y) => forbiddenSlots.Contains((x, y));
        private static bool CanDigMoat(GameUnit* unit) => unit->Digger;
        // G13 attack-contact witness: production returns no rule without a living stationary target
        // unit. This fixture models no hostile target units, so every template yields none.
        internal sealed class UnitAttackCursorRule { }
        private UnitAttackCursorRule CreateUnitAttackCursorRule(AttackCursorPairScope template) => null;
        private static bool IsManualUnitAttackMelee(int type) => false;
        private bool WitnessUnitAttackContact(int id, GameUnit* unit, UnitAttackCursorRule rule, ref PortalFingerprintCache portalSearch) => false;
        private static int assertions;
        private static void Check(bool value,string text) { assertions++;if(!value)throw new Exception(text); }
        private int mapEpoch=1;
        private long placementRevision=2;
        private ulong cursorDiplomacy=3;
        private int fixtureTick=7;
        private int CaptureCurrentGameTick()=>fixtureTick;
        public static void Run()
        {
            var fixture=new UnitCommandPathRuntime(); fixture.Tests();
            fixture.DispatchTests();
            fixture.DispatchCompletionTests();
            fixture.WetWallAttackDispatchCompletionTests();
            fixture.MoveQueueExclusionTests();
            new UnitCommandPathRuntime().RejectTests();
            new UnitCommandPathRuntime().GroundTests();
            new UnitCommandPathRuntime().RecoveryTests();
            new UnitCommandPathRuntime().LadderTests();
            Console.WriteLine($"PASS: {assertions} actual manual-path and mixed-group assertions.");
        }
        private void DispatchTests()
        {
            Traversal=new MaintenanceProvider(); TraversalEnabled=false; ManualCommandsEnabled=false;
            InvalidateFastMoatData();InvalidateFastMoatTile(5);InvalidateFastMoatDirections();LogAndResetFastMoatMetrics();
            Check(Traversal.Invalidations==1 && Traversal.TileInvalidations==1 && Traversal.DirectionInvalidations==1 && Traversal.Resets==1,
                "disabled traversal policy still receives topology invalidation and metrics reset");
            Traversal=null;InvalidateFastMoatData();InvalidateFastMoatTile(5);InvalidateFastMoatDirections();
            ManualCommandsEnabled=true;
            var parent=new MoveCommandScope(); activeMoveCommand=parent;
            queueMoveEvent=a=>order.Add("queue-"+a.Phase);
            var move=new TribeIssueOrderMoveHereEventArgs();
            DispatchMoveEvent(move); var outer=activeMoveCommand;
            DispatchMoveEvent(new TribeIssueOrderMoveHereEventArgs());
            DispatchMoveEvent(new TribeIssueOrderMoveHereEventArgs {Phase=EventHookPhase.Post});
            Check(ReferenceEquals(activeMoveCommand,outer),"nested move restores outer command");
            move.Phase=EventHookPhase.Post; DispatchMoveEvent(move);
            Check(ReferenceEquals(activeMoveCommand,parent) && manualCommandContexts.Count==0,"outer move restores original context");
            Check(string.Join(",",order)=="queue-Pre,move-Pre,queue-Pre,move-Pre,move-Post,queue-Post,move-Post,queue-Post","dispatcher queue/command order is explicit and each boundary runs once");
            order.Clear();queueMoveEvent=a=>a.SkipOriginalFunction=true;
            DispatchMoveEvent(new TribeIssueOrderMoveHereEventArgs());
            Check(order.Count==0 && moveEventObservers.Count==0 && moveEventDepths.Count==0 && manualCommandContexts.Count==0,"consumed queue has no command or pending Post frame");
            queueMoveEvent=null;failMovePre=true;
            try{DispatchMoveEvent(new TribeIssueOrderMoveHereEventArgs());}catch(Exception){}
            Check(ReferenceEquals(activeMoveCommand,parent) && manualCommandContexts.Count==0,"failed command Pre restores parent immediately");
            order.Clear();DispatchMoveEvent(new TribeIssueOrderMoveHereEventArgs {Phase=EventHookPhase.Post});
            Check(order.Count==0 && ReferenceEquals(activeMoveCommand,parent) && manualCommandContexts.Count==0,"Post after failed Pre does not consume parent command");
            failMovePre=false;
            order.Clear();
            formationRuntime=new FormationRuntime { Observe=a=> {
                Check(ReferenceEquals(activeMoveCommand,parent),"formation sees parent context before Pre and after completed Post");
                order.Add("formation-"+a.Phase);
            }};
            queueMoveEvent=a=>order.Add("queue-"+a.Phase);
            DispatchMoveEvent(new TribeIssueOrderMoveHereEventArgs());
            DispatchMoveEvent(new TribeIssueOrderMoveHereEventArgs {Phase=EventHookPhase.Post});
            Check(string.Join(",",order)=="formation-Pre,queue-Pre,move-Pre,move-Post,queue-Post,formation-Post",
                "integrated formation runs before queue dispatch and after general command cleanup exactly once");
            formationRuntime=null;
            var attack=new AttackCommandScope();activeAttackCommand=attack;
            queueTargetEvent=a=>order.Add("target-queue");
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs());var outerAttack=activeAttackCommand;
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs());
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs {Phase=EventHookPhase.Post});
            Check(ReferenceEquals(activeAttackCommand,outerAttack),"nested target restores outer attack");
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs {Phase=EventHookPhase.Post});
            Check(ReferenceEquals(activeAttackCommand,attack) && targetCommandParents.Count==0,"target completion restores parent attack");
            queueTargetEvent=a=>a.SkipOriginalFunction=true;
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs());
            Check(ReferenceEquals(activeAttackCommand,attack) && targetEventObservers.Count==0 && targetCommandParents.Count==0,"consumed target retains parent and has no Post frame");
        }
        private void DispatchCompletionTests()
        {
            order.Clear();
            queueMoveEvent = null;
            queueTargetEvent = null;
            var parentMove = new MoveCommandScope();
            activeMoveCommand = parentMove;
            manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 4 };
            var parentCheckpoint = CaptureMoveDispatch();
            var parentArgs = new TribeIssueOrderMoveHereEventArgs { TribeId = 4 };
            DispatchMoveEvent(parentArgs);
            MoveCommandScope outerMove = activeMoveCommand;
            var childCheckpoint = CaptureMoveDispatch();
            var childArgs = new TribeIssueOrderMoveHereEventArgs { TribeId = 4 };
            DispatchMoveEvent(childArgs);
            childArgs.SkipOriginalFunction = true;
            CompleteMoveDispatch(childCheckpoint);
            Check(ReferenceEquals(activeMoveCommand, outerMove) && !manualPlayerMove.Rejected &&
                manualCommandContexts.Count == 1 && moveAdmissionParents.Count == 1,
                "nested late veto unwinds the child without rejecting the matching outer player command");
            parentArgs.SkipOriginalFunction = true;
            CompleteMoveDispatch(parentCheckpoint);
            Check(ReferenceEquals(activeMoveCommand, parentMove) && manualPlayerMove.Rejected &&
                manualCommandContexts.Count == 0 && moveAdmissionParents.Count == 0 && moveEventObservers.Count == 0 &&
                string.Join(",", order) == "move-Pre,move-Pre",
                "outer late veto restores its parent and marks its player frame without calling Post");
            manualPlayerMove = default;

            var parentTarget = new AttackCommandScope();
            activeAttackCommand = parentTarget;
            var targetCheckpoint = CaptureTargetDispatch();
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs());
            AttackCommandScope outerTarget = activeAttackCommand;
            var nestedCheckpoint = CaptureTargetDispatch();
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs());
            StageQueueTarget(new TribeIssueOrderWithTargetEventArgs());
            CompleteTargetDispatch(nestedCheckpoint);
            Check(ReferenceEquals(activeAttackCommand, outerTarget) && targetCommandParents.Count == 1 &&
                pendingQueueTarget == null, "missing nested target Post discards its outcome and retains the outer attack frame");
            var targetPre = new TribeIssueOrderWithTargetEventArgs();
            int targetCompletions = 0;
            queueTargetAppliedEvent = (args, value) =>
            {
                Check(ReferenceEquals(args, targetPre) && value == 1, "completion receives effective Pre and native Post result");
                targetCompletions++;
            };
            StageQueueTarget(targetPre);
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs { Phase = EventHookPhase.Post, ReturnValue = 1 });
            CompleteTargetDispatch(targetCheckpoint);
            Check(ReferenceEquals(activeAttackCommand, parentTarget) && targetCommandParents.Count == 0 &&
                targetEventObservers.Count == 0 && targetCompletions == 1 && pendingQueueTarget == null,
                "normal target Post reports its receipt once and restores the same parent");
            queueTargetAppliedEvent = null;

            var oldCheckpoint = CaptureTargetDispatch();
            mapEpoch++;
            var currentCheckpoint = CaptureTargetDispatch();
            DispatchTargetEvent(new TribeIssueOrderWithTargetEventArgs());
            AttackCommandScope currentTarget = activeAttackCommand;
            CompleteTargetDispatch(oldCheckpoint);
            Check(ReferenceEquals(activeAttackCommand, currentTarget) && targetCommandParents.Count == 1,
                "completion from a prior mission cannot pop a new mission's frame");
            CompleteTargetDispatch(currentCheckpoint);
        }
        // Region = tile / 100: 1 outside, 2 courtyard and outer walkway, 3 the ordered second wall.
        private static void LadderPlaceSelectionTests()
        {
            var scope = new LadderPlacementScope { WallRegion = 3 };
            scope.Reachable.Add(2);
            Func<int, int> region = tile => tile / 100;
            var listed = new List<(int Place, int Wall)> { (210, 310), (110, 220), (211, 220), (212, 311), (120, 0), (213, 0) };
            var kept = SelectLadderPlaces(listed, scope, region);
            Check(kept.Count == 3 && kept[0] == (210, 310) && kept[1] == (212, 311) && kept[2] == (213, 0),
                "ladder places stay at the ordered wall in flood order, waiting places behind the ladders last");
            Check(SelectLadderPlaces(new List<(int Place, int Wall)> { (110, 220), (211, 220), (213, 0) }, scope, region).Count == 0,
                "without a place at the ordered wall the game's own list stays");

            // One row of tiles: the order goes to wall 350. The game lists by the walk of a group far to the left.
            var order = new LadderPlacementScope { WallTile = 350, WallRegion = 3 };
            Func<int, (int X, int Y)> position = tile => (tile % 100, tile / 100);
            var walk = new List<(int Place, int Wall)> { (240, 340), (252, 452), (247, 347), (251, 351), (250, 350), (249, 349), (235, 0), (248, 0) };
            var nearest = NearestLadderPlaces(walk, order, region, position, tile => tile == 250, tile => 0, (x, y) => y == 3 ? 3 : 1);
            Check(nearest.SequenceEqual(new[] { (251, 351), (249, 349), (247, 347), (240, 340), (252, 452), (250, 350), (248, 0), (235, 0) }),
                "ladders go to the ordered wall tile: nearest first, the walk at equal distance, other walls and taken places last");

            // Wall 350 seen from the front (row 2) and from behind (row 4). The wall ends right behind column 51.
            var sides = new List<(int Place, int Wall)> { (245, 345), (250, 350), (251, 351), (450, 350), (447, 347), (248, 0) };
            int Ground(int x, int y) => y == 3 && x >= 40 && x <= 51 ? 3 : 1;
            var expected = new[] { (250, 350), (251, 351), (245, 345), (450, 350), (447, 347), (248, 0) };
            var front = NearestLadderPlaces(sides, order, region, position, tile => false, tile => tile / 100 == 4 ? 90 : 10, Ground);
            Check(front.SequenceEqual(expected), "places behind the wall follow every place in front of it, even near its end");
            var full = NearestLadderPlaces(sides, order, region, position, tile => tile / 100 == 2 && tile != 248,
                tile => tile / 100 == 4 ? 90 : 10, Ground);
            Check(full[0] == (450, 350), "a free place behind the wall precedes a taken one in front");
            var behind = NearestLadderPlaces(sides, order, region, position, tile => false, tile => tile / 100 == 4 ? 10 : 90, Ground);
            Check(behind[0] == (450, 350) && behind.IndexOf((447, 347)) < behind.IndexOf((250, 350)),
                "a group behind the wall turns the sides around");

            // A diagonal wall (52,1), (51,2), (50,3); the order goes to its middle. Place (51,3) lies right in front of it, but the
            // game lists the wall to its west. Place (52,2) is listed with the ordered wall and leans on the one to its north.
            var walls = new HashSet<int> { 152, 251, 350 };
            Func<int, int, int> tileAt = (x, y) => y * 100 + x;
            Func<int, uint> flags = tile => walls.Contains(tile) ? 0x100u : 0u;
            Check(LeaningWall((51, 3), tileAt, flags) == 251 && LeaningWall((52, 2), tileAt, flags) == 152,
                "a ladder leans on the wall the game picks at the placement, not on the listed one");
            Check(LeaningWall((49, 4), tileAt, flags) == 350 && LeaningWall((60, 9), tileAt, flags) == 0 &&
                LeaningWall((51, 3), tileAt, tile => tile == 251 ? 0x400100u : flags(tile)) == 350,
                "diagonal walls come last, blocked walls and open ground give no wall");
            var slanted = new LadderPlacementScope { WallTile = 251, WallRegion = 9 };
            var listedPairs = new List<(int Place, int Wall)> { (252, 251), (351, 350) };
            var leaning = listedPairs.ConvertAll(entry => (entry.Place, LeaningWall(position(entry.Place), tileAt, flags)));
            Func<List<(int Place, int Wall)>, int> first = pairs => NearestLadderPlaces(pairs, slanted, tile => walls.Contains(tile) ? 9 : 1,
                position, tile => false, tile => 0, (x, y) => walls.Contains(tileAt(x, y)) ? 9 : 1)[0].Place;
            Check(first(listedPairs) == 252 && first(leaning) == 351, "at a diagonal wall the ladder goes to the ordered tile, not beside it");
        }
        private void WetWallAttackDispatchCompletionTests()
        {
            LadderPlaceSelectionTests();
            manualWallAttackReady = true;
            TraversalEnabled = true;
            var parentCheckpoint = CaptureTargetDispatch();
            var parent = new TribeIssueOrderWithTargetEventArgs {
                TribeId = 3, TargetValue1 = 80, AICommand = TribeAICommand.AttackWallTileId };
            DispatchTargetEvent(parent);
            WetWallAttackScope parentWall = wetWallAttack;
            pendingPlan = parentWall.PublishedPlan = new PlanScope();
            var placement = ladderPlacement = new LadderPlacementScope { Player = 1, Source = 7 };
            var childCheckpoint = CaptureTargetDispatch();
            var child = new TribeIssueOrderWithTargetEventArgs {
                TribeId = 3, TargetValue1 = 81, AICommand = TribeAICommand.Unknown35 };
            DispatchTargetEvent(child);
            Check(ReferenceEquals(wetWallAttack.Parent, parentWall) && wetWallAttack.Matches(child),
                "nested wet wall attack gets its own target scope");
            child.SkipOriginalFunction = true;
            ladderPlacement = null;
            CompleteTargetDispatch(childCheckpoint);
            Check(ReferenceEquals(ladderPlacement, placement), "a nested order returns the ladder order around it");
            Check(ReferenceEquals(wetWallAttack, parentWall) && ReferenceEquals(pendingPlan, parentWall.PublishedPlan),
                "nested late veto restores the parent wet wall target and its live plan");
            parent.Phase = EventHookPhase.Post;
            DispatchTargetEvent(parent);
            CompleteTargetDispatch(parentCheckpoint);
            Check(ladderPlacement == null, "a finished ladder order leaves no answers behind");
            Check(wetWallAttack == null, "normal outer Post releases the wet wall target exactly once");
            manualWallAttackReady = false;
            TraversalEnabled = false;
        }
        private void MoveQueueExclusionTests()
        {
            var args = new TribeIssueOrderMoveHereEventArgs { TribeId = 4, TileX = 12, TileY = 13 };
            var batch = new ManualRegionAdmissionBatch();
            var previous = manualAdmission;
            bool wasReady = manualAdmissionReady;
            try
            {
                manualAdmissionReady = true;
                batch.Reset(1);
                batch.NativeArguments = args;
                batch.Tribe = args.TribeId;
                batch.X = args.TileX;
                batch.Y = args.TileY;
                batch.Epoch = mapEpoch;
                batch.Tick = fixtureTick;
                batch.Revision = placementRevision;
                batch.MoatRuleVersion = APIShared.Pathfinding.RouteTileRules.Version;
                batch.Add(1, 100, 5, 0, true, true);
                batch.Add(2, 200, 4, 0, true, true);
                batch.Evaluate(1, 5, (_, _, _, _) => 0);
                batch.Publish(IntPtr.Zero, IntPtr.Zero);
                manualAdmission = batch;
                Check(GetMoveQueueExclusions(args) == null, "planned exclusions are not an execution receipt");
                Check(!batch.ExcludesFromMarchPace(2, 200), "an unexecuted exclusion does not affect march pace");
                batch.CommonEntered = true;
                Check(GetMoveQueueExclusions(args)?.WasRejectedByGate(2, 200) == false,
                    "entering the common group mover alone does not exclude any member");
                byte* entry = (byte*)batch.NativeState + ManualRegionAdmissionBatch.HeaderBytes + 2 * ManualRegionAdmissionBatch.EntryBytes;
                entry[ManualRegionAdmissionBatch.RejectedByGateOffset] = 1;
                placementRevision++;
                batch.Supported = false;
                Check(GetMoveQueueExclusions(args)?.WasRejectedByGate(2, 200) == true &&
                    !batch.WasRejectedByGate(2, 201) && !batch.WasRejectedByGate(1, 100),
                    "the same Move keeps an executed exclusion through a search revision change");
                Check(batch.ExcludesFromMarchPace(2, 200) && !batch.ExcludesFromMarchPace(2, 201),
                    "the gate receipt excludes only the rejected unit from march pace");
                placementRevision--;
                Check(GetMoveQueueExclusions(new TribeIssueOrderMoveHereEventArgs { TribeId = 4, TileX = 12, TileY = 13 }) == null,
                    "an equivalent but unrelated Move cannot use the exclusions");
                args.TileX++;
                Check(GetMoveQueueExclusions(args) == null, "changed target cannot use the exclusions");
                args.TileX--;
                args.SkipOriginalFunction = true;
                Check(GetMoveQueueExclusions(args) == null, "vetoed Move cannot use the exclusions");
                args.SkipOriginalFunction = false;
                batch.Epoch--;
                Check(GetMoveQueueExclusions(args) == null, "a map change discards even executed exclusions from the previous map");
                // G12: a member that native admission skips by itself (here: not group-commandable)
                // keeps its old order, so its Shift queue survives without a gate receipt.
                batch.Reset(2);
                batch.NativeArguments = args; batch.Tribe = args.TribeId; batch.X = args.TileX; batch.Y = args.TileY;
                batch.Epoch = mapEpoch; batch.Tick = fixtureTick; batch.Revision = placementRevision;
                batch.Add(1, 100, 5, 0, true, true);
                batch.Add(3, 300, 5, 0, true, false);
                batch.Evaluate(1, 5, (_, _, _, _) => 1);
                batch.Publish(IntPtr.Zero, IntPtr.Zero);
                Check(GetMoveQueueExclusions(args)?.KeepsPreviousOrder(3, 300) == true &&
                    !batch.KeepsPreviousOrder(1, 100) && !batch.KeepsPreviousOrder(3, 301),
                    "a natively skipped member keeps its Shift queue; the ordered member and a reused ID do not");
                batch.CommonEntered = true;
                batch.RecordMarchMoveResult(1, 0);
                Check(batch.ExcludesFromMarchPace(3, 300) && batch.ExcludesFromMarchPace(1, 100) &&
                    !batch.ExcludesFromMarchPace(1, 101), "only a matching native skip or failed Move affects march pace");
                batch.RecordMarchMoveResult(1, 1);
                Check(!batch.ExcludesFromMarchPace(1, 100), "a successful retry restores a member to the march");
            }
            finally
            {
                manualAdmission = previous;
                manualAdmissionReady = wasReady;
                Marshal.FreeHGlobal(batch.NativeState);
            }
        }
        private void Tests()
        {
            GameUnit* units=(GameUnit*)NativeMemory.AllocZeroed(3*(nuint)sizeof(GameUnit));
            byte* managerAllocation=(byte*)NativeMemory.AllocZeroed(NativeProbeManagerBytes+0x18);
            byte* manager=managerAllocation+0x18;
            GameTribe* tribe=(GameTribe*)NativeMemory.AllocZeroed((nuint)sizeof(GameTribe));
            nativeProbeGrid=(byte*)NativeMemory.AllocZeroed(NativeProbeGridBytes);
            nativeProbeRectangle=(byte*)NativeMemory.AllocZeroed(0x20);
            try
            {
                APIShared.UnitAccess.Units=units; nativeUnitManager=(byte*)units;
                nativePathManager=(IntPtr)manager; GameTribeManagerAPI.Instance.Tribe=tribe;
                nativeTribeManager=(IntPtr)tribe;
                tribe->r_PlayerIdOwner=1; tribe->r_LeaderUnitId=1;
                units[1].r_ControllableForPlayerId=units[2].r_ControllableForPlayerId=1;
                units[1].r_GlobalId=41; units[2].r_GlobalId=42;
                units[1].r_CurrentTilePositionX=10; units[1].r_CurrentTilePositionY=10;
                units[2].r_CurrentTilePositionX=11; units[2].r_CurrentTilePositionY=10;
                for(int i=0;i<NativeProbeManagerBytes;i++)manager[i]=(byte)(i*17);
                *(int*)(manager+4)=100; *(int*)(manager+0xC4)=5;
                byte[] managerBefore=new ReadOnlySpan<byte>(manager,NativeProbeManagerBytes).ToArray();
                byte[] unitBefore=new ReadOnlySpan<byte>(units+1,sizeof(GameUnit)).ToArray();
                var parent=new MoveCommandScope(); activeMoveCommand=parent;
                var plan=new PlanScope(); activePlan=plan; pendingPlan=plan;
                var frame=new UnitMoveFrame(); unitMoveFrame=frame;
                var attack=new AttackCommandScope(); activeAttackCommand=attack;
                int calls=0;
                originalCentralMovementPlan=(m,id,x,y)=>
                {
                    calls++;
                    Check(nativeManualProbe && activeMoveCommand==null && activeAttackCommand==null &&
                        activePlan==null && pendingPlan==null && unitMoveFrame==null,"probe isolated from enclosing command");
                    Check(*(int*)(manager+0x80)==0 && *(int*)(manager+0x84)==0 && *(int*)(manager+0x88)==0,
                        "probe cannot inherit another unit's path modes");
                    Check(!ProbeNativeManualPath(id,x,y),"nested probe rejected without another native call");
                    for(int i=0;i<NativeProbeManagerBytes;i++)manager[i]=0xAB;
                    for(int i=0;i<sizeof(GameUnit);i++)((byte*)(units+id))[i]=0xCD;
                    nativeProbeGrid[NativeProbeGridBytes-1]=71; nativeProbeRectangle[31]=37;
                    manager[-8]=99;
                    *(long*)(manager+0x155F60)=12345;
                    *(int*)(manager+4)=101; *(int*)(manager+0xC4)=6;
                    return 3;
                };
                Check(ProbeNativeManualPath(1,20,20) && calls==1,"positive native path is one invocation");
                Check(new ReadOnlySpan<byte>(units+1,sizeof(GameUnit)).SequenceEqual(unitBefore),"entire portal/unit state restored");
                Check(new ReadOnlySpan<byte>(manager,NativeProbeManagerBytes).SequenceEqual(managerBefore),
                    "entire manager, output buffer pointer, queues and generations restored");
                Check(nativeProbeGrid[NativeProbeGridBytes-1]==0 && nativeProbeRectangle[31]==0,
                    "external distance/stamp grids and rectangle restored");
                Check(manager[-8]==0,"native memory helper preceding path manager restored");
                Check(ReferenceEquals(activeMoveCommand,parent) && ReferenceEquals(activePlan,plan) &&
                    ReferenceEquals(pendingPlan,plan) && ReferenceEquals(unitMoveFrame,frame) &&
                    ReferenceEquals(activeAttackCommand,attack) && !nativeManualProbe,"all parent contexts restored");
                // A batch copies the closure once; every probe must still restore it completely,
                // so a later probe in the same batch starts from the identical native state.
                byte[] unit2Before=new ReadOnlySpan<byte>(units+2,sizeof(GameUnit)).ToArray();
                BeginNativeProbeBatch();
                try
                {
                    Check(ProbeNativeManualPath(1,20,20) && ProbeNativeManualPath(2,20,20) && calls==3,
                        "batched probes each invoke native exactly once");
                    Check(new ReadOnlySpan<byte>(manager,NativeProbeManagerBytes).SequenceEqual(managerBefore) &&
                        nativeProbeGrid[NativeProbeGridBytes-1]==0 && nativeProbeRectangle[31]==0 && manager[-8]==0,
                        "batched probes restore the shared snapshot after every probe");
                }
                finally { EndNativeProbeBatch(); }
                Check(new ReadOnlySpan<byte>(units+1,sizeof(GameUnit)).SequenceEqual(unitBefore) &&
                    new ReadOnlySpan<byte>(units+2,sizeof(GameUnit)).SequenceEqual(unit2Before) &&
                    !nativeProbeBatchSnapshot && nativeProbeBatchDepth==0,"batch restores each unit and releases its snapshot");
                {
                    int before = calls;
                    Check(ProbeNativeCursorPath(1,20,20) && ProbeNativeCursorPath(1,20,20) && calls==before+1,
                        "cache hit retains result without a second native call");
                    Check(new ReadOnlySpan<byte>(manager,NativeProbeManagerBytes).SequenceEqual(managerBefore) &&
                        new ReadOnlySpan<byte>(units+1,sizeof(GameUnit)).SequenceEqual(unitBefore) &&
                        ReferenceEquals(activeMoveCommand,parent) && ReferenceEquals(activePlan,plan),
                        "cursor path leaves complete native and managed context unchanged");
                }
                GameUnit standing = units[1];
                units[1].r_MovementSubstep = 7;
                units[1].r_NextTilePositionX2 = 11;
                units[1].r_NextTilePositionY2 = 12;
                int nextTile = GameTileManagerAPI.Instance.GetTileId(11, 12);
                originalCentralMovementPlan = (_, id, _, _) => units[id].r_CurrentTilePositionX == 11 &&
                    units[id].r_CurrentTilePositionY == 12 && units[id].r_CurrentPositionTileId == (uint)nextTile ? 1 : 0;
                Check(!ProbeNativeManualPath(1,20,20) && ProbeNativeManualPath(1,20,20,fromMovementStart:true),
                    "dispatch classifies the exact Next2 start and cursor classifies the current tile");
                Check(units[1].r_CurrentTilePositionX == standing.r_CurrentTilePositionX &&
                    units[1].r_CurrentTilePositionY == standing.r_CurrentTilePositionY &&
                    units[1].r_CurrentPositionTileId == standing.r_CurrentPositionTileId,
                    "dispatch probe restores current position and packed tile ID");
                units[1].r_UnitChimp = (int)SHCDESE.Interop.eChimps.CHIMP_TYPE_ARAB_ASSASIN;
                AssassinCursorRuntime = new AssassinPathfindingRuntime();
                AssassinClimbingAllowed = player => player == 1;
                originalCentralMovementPlan = (_, _, _, _) => 0;
                Check(ProbeManualAdmissionPath(1,20,20,out bool climbedLadder) && !climbedLadder &&
                    AssassinCursorRuntime.Calls == 1, "group climb uses Next2 and needs no ladder");
                Check(!ProbeManualAdmissionPath(1,21,20,out _) && AssassinCursorRuntime.Calls == 2,
                    "an unproved contact falls back to native");
                Check(!ProbeNativeManualPath(1,20,20,fromMovementStart:true) &&
                    !ProbeNativeManualPath(1,20,20) && AssassinCursorRuntime.Calls == 2,
                    "pure ladder and cursor probes cannot borrow admission");
                AssassinClimbingAllowed = _ => false;
                Check(!ProbeManualAdmissionPath(1,20,20,out _) && AssassinCursorRuntime.Calls == 2,
                    "disabled climbing cannot borrow a proof");
                units[1] = standing;
                AssassinClimbingAllowed = _ => true;
                Check(!ProbeManualAdmissionPath(1,20,20,out _) && AssassinCursorRuntime.Calls == 2,
                    "non-climbers never consume a group climb");
                AssassinCursorRuntime = null;
                units[1].r_UnitChimp = (int)SHCDESE.Interop.eChimps.CHIMP_TYPE_ARAB_ASSASIN;
                bool allowClimb = true;
                AssassinClimbingAllowed = player => player == 1 && allowClimb;
                originalCentralMovementPlan = (_, id, _, _) => *(int*)(manager + 0x88);
                Check(ProbeNativeCursorPath(1,20,20), "Assassin cursor uses the unit's own climbing mode");
                allowClimb = false;
                Check(!ProbeNativeCursorPath(1,20,20), "same-tick cursor answer respects a changed climbing permission");
                Check(new ReadOnlySpan<byte>(manager,NativeProbeManagerBytes).SequenceEqual(managerBefore),
                    "climbing probe restores the outer manager modes");
                units[1].r_UnitChimp = 0;
                AssassinClimbingAllowed = null;
                originalCentralMovementPlan=(m,id,x,y)=>throw new InvalidOperationException("native fixture failure");
                bool threw=false; try{ProbeNativeManualPath(1,20,20);}catch(InvalidOperationException){threw=true;}
                Check(threw && !nativeManualProbe && ReferenceEquals(activePlan,plan),"failed probe restores contexts");
                Check(!ProbeNativeManualPath(1,800,20) && !ProbeNativeManualPath(0,20,20),"invalid probes never call native");
                units[1].r_AliveState=AliveState.Dead;
                Check(!ProbeNativeManualPath(1,20,20),"dead unit rejected"); units[1].r_AliveState=AliveState.IsAlive;
                units[1].r_IsKilledByProjectile=1;
                Check(!ProbeNativeManualPath(1,20,20),"dying unit rejected before native probe");
                units[1].r_IsKilledByProjectile=0;
                originalCentralMovementPlan=(m,id,x,y)=>id==2?7:-1;
                var command=new TribeIssueOrderMoveHereEventArgs();
                activeMoveCommand=new MoveCommandScope(); unitMoveFrame=null; activePlan=pendingPlan=null;
                PrepareNativeManualGroup(command);
                Check(activeMoveCommand.NativeCommonFallback,"unreachable leader does not block reachable second member");
                pathRegionGrid[20*800+20]=37;
                Check(IsNativeManualGroupFlood(nativePathManager,1,37,10,10),"fallback bound to actual leader and exact native target component");
                Check(!IsNativeManualGroupFlood(nativePathManager,2,37,10,10) &&
                    !IsNativeManualGroupFlood(nativePathManager,1,38,10,10) &&
                    !IsNativeManualGroupFlood(nativePathManager,1,37,11,10),"unrelated native queries cannot consume group fallback");
                tribe->r_LeaderUnitId=2;
                Check(IsNativeManualGroupFlood(nativePathManager,1,37,11,10),"same command supports opposite leader variant");
                unitMoveFrame=new UnitMoveFrame();
                Check(!IsNativeManualGroupFlood(nativePathManager,1,37,11,10),"unit query retains its own native flood");unitMoveFrame=null;
                foreach(int mode in new[]{0,1,2,3,4})
                {
                    activeMoveCommand=new MoveCommandScope();
                    ManualCommandsEnabled=mode!=1; TraversalEnabled=mode==2;
                    activeMoveCommand.UnitsOnMoatAtDispatch=mode==3?0:1;
                    GamePlayerManagerAPI.Instance.Ai=mode==4;
                    originalCentralMovementPlan=(m,id,x,y)=>mode==0?-1:7;
                    PrepareNativeManualGroup(command);
                    Check(!activeMoveCommand.NativeCommonFallback,"no reachable witness, disabled setting, addon, dry group and AI preserve vanilla");
                }
                GamePlayerManagerAPI.Instance.Ai=false; ManualCommandsEnabled=true; TraversalEnabled=false;
                foreach (int addonMode in new[] { -1, 0, 1, 2 })
                foreach (int moatUnit in new[] { 1, 2 })
                foreach (int leader in new[] { 1, 2 })
                foreach (bool reverse in new[] { false, true })
                foreach (int reachableMask in new[] { 0, 1, 2, 3 })
                {
                    TraversalEnabled=addonMode>=0;
                    tribe->r_LeaderUnitId=leader;
                    completedMoatTiles.Clear(); completedMoatTiles.Add(100+moatUnit);
                    for(int id=1;id<=2;id++)
                    {
                        units[id].r_CurrentPositionTileId=(uint)(100+id);
                        units[id].Digger=id!=moatUnit;
                    }
                    activeMoveCommand=new MoveCommandScope {
                        ActiveUnitIdsAtDispatch=reverse?new[]{2,1}:new[]{1,2} };
                    originalCentralMovementPlan=(m,id,x,y)=>
                        ((reachableMask & (1<<(id-1)))!=0 && x==20 && y==20)?1:0;
                    PrepareNativeManualGroup(command);
                    Check(activeMoveCommand.NativeCommonFallback==(reachableMask!=0),
                        $"native-only moat starter: addon={addonMode}, moat={moatUnit}, leader={leader}, reverse={reverse}, reachable={reachableMask}");
                    Check(units[moatUnit].Digger==false && !nativeManualProbe,
                        "qualification neither grants digging capability nor leaves a probe context");
                    if(reachableMask!=0)
                    {
                        originalFirstGroupUnitOnCompletedMoat=(m,t)=>moatUnit;
                        Check(SelectOwnerSafeGroupMoatMode(nativeTribeManager,1)==leader,
                            "native group mode resolves to the actual leader before addon capability filtering");
                        Check(IsNativeManualGroupFlood(nativePathManager,1,37,
                            units[leader].r_CurrentTilePositionX,units[leader].r_CurrentTilePositionY),
                            "native fallback remains bound to the actual leader in every provider mode");
                        int floods=0;
                        originalRegionReachability=(m,p,r,x,y)=> { floods++; manager[0x18]=91; return 37; };
                        Check(AllowBuilderAfterFailedRegionSearch(nativePathManager,1,37,
                            units[leader].r_CurrentTilePositionX,units[leader].r_CurrentTilePositionY)==0 &&
                            floods==1 && manager[0x18]==91,
                            "group selects native per-unit fallback after exactly one original flood with preserved outputs");
                        unitMoveFrame=new UnitMoveFrame();
                        Check(AllowBuilderAfterFailedRegionSearch(nativePathManager,1,37,
                            units[leader].r_CurrentTilePositionX,units[leader].r_CurrentTilePositionY)==37 && floods==2,
                            "member flood keeps its own native result instead of consuming the group override");
                        unitMoveFrame=null;
                    }
                }
                // A non-digger outside a moat must not change the addon's group mode.
                TraversalEnabled=true; units[1].Digger=false; units[2].Digger=true;
                completedMoatTiles.Clear(); completedMoatTiles.Add(102);
                activeMoveCommand=new MoveCommandScope();
                originalCentralMovementPlan=(m,id,x,y)=>1;
                PrepareNativeManualGroup(command);
                Check(!activeMoveCommand.NativeCommonFallback,"dry non-digger does not alter addon group routing");
                completedMoatTiles.Clear(); completedMoatTiles.Add(101);
                units[1].r_ControllableForPlayerId=2;
                PrepareNativeManualGroup(command);
                Check(!activeMoveCommand.NativeCommonFallback,"foreign non-digger cannot authorize the special group path");
                units[1].r_ControllableForPlayerId=1;
                originalCentralMovementPlan=(m,id,x,y)=>1;
                foreach (int count in new[] { 1, 120, 680 })
                {
                    int probes=count;
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    for(int i=0;i<probes;i++)
                        Check(ProbeNativeManualPath(1,20,20),"snapshot benchmark restores the actual native probe context");
                    Console.WriteLine($"NATIVE PROBE SNAPSHOTS units={count} probes={probes} ms={watch.Elapsed.TotalMilliseconds:F3}; native search mocked, snapshot buffers real");
                }
                completedMoatTiles.Clear(); TraversalEnabled=false;
                activeMoveCommand=new MoveCommandScope(); command.SkipOriginalFunction=true;
                PrepareNativeManualGroup(command);
                Check(!activeMoveCommand.NativeCommonFallback,"consumed queue command is not executed twice");
                var outerMove=activeMoveCommand; var outerFrame=new UnitMoveFrame(); unitMoveFrame=outerFrame;
                var outerPlan=new PlanScope();activePlan=pendingPlan=outerPlan;
                PushManualCommandContext(); activeMoveCommand=new MoveCommandScope();
                PushManualCommandContext(); activeMoveCommand=new MoveCommandScope();
                RestoreManualCommandContext(); RestoreManualCommandContext();
                Check(ReferenceEquals(activeMoveCommand,outerMove) && ReferenceEquals(unitMoveFrame,outerFrame) &&
                    ReferenceEquals(activePlan,outerPlan) && ReferenceEquals(pendingPlan,outerPlan),"nested commands restore original ownership");
            }
            finally { NativeMemory.Free(units);NativeMemory.Free(managerAllocation);NativeMemory.Free(tribe);NativeMemory.Free(nativeProbeGrid);NativeMemory.Free(nativeProbeRectangle);APIShared.UnitAccess.Units=null; }
        }
    }
}
namespace APIShared
{
    internal static unsafe class UnitAccess
    {
        internal static CommandFixture.GameUnit* Units;
        internal static int UnitCapacity=3;
        internal static bool IsReallyAlive(CommandFixture.GameUnit* unit) =>
            unit != null && unit->r_AliveState == CommandFixture.AliveState.IsAlive && unit->r_IsKilledByProjectile == 0;
        internal static bool TryGetById(int id,out CommandFixture.GameUnit* unit,out int failure)
        { failure=0;unit=id>0 && id<UnitCapacity ? Units+id:null;return unit!=null; }
    }
}


namespace Pathfinding
{
    internal static class PathfindingPlugin
    {
        internal const string PluginGuid = "Pathfinding_Serp";
    }
}

namespace APIShared.Pathfinding
{
    internal readonly record struct PclReachabilityResult(IntPtr Manager, int Player, int FirstComponent,
        int SecondComponent, int Mode, int OriginalResult, int CurrentResult);

    internal static class PclReachabilityBroker
    {
        internal static bool ForeignUnrestrictedTransformRegistered;
        internal static bool HasRegisteredForeignUnrestrictedTransform(string ownerGuid) => ForeignUnrestrictedTransformRegistered;
    }

    internal static class GroundPortals
    {
        internal static bool Connected;
        internal static Func<int, int, int, int, bool> Mixed;
        internal static bool HasActiveDryLadderRoutes => Mixed != null;
        internal static bool TryGetDryLadderRoute(int player, int first, int second, int actor, out int next)
        {
            next = Mixed?.Invoke(player, first, second, actor) == true ? second : 0;
            return next != 0;
        }
        internal static bool TryGetNextComponent(int player, int first, int second, out int next)
        {
            next = Connected && player == 1 && first == 1 && second == 2 ? second : 0;
            return next != 0;
        }
    }

    internal readonly record struct GroundPortalLadderSelection(int Slot, uint RecordSerial, uint SubjectGlobal,
        bool Forward, int EntryTile, int ExitTile, int EntryComponent, int ExitComponent);

    internal static class GroundPortalMixedLadders
    {
        internal static Func<int, int, int, GroundPortalLadderSelection?> Selection;
        internal static GroundPortalLadderProbe BeginProbe(int actor, int source, int destination) =>
            Selection?.Invoke(actor, source, destination) is GroundPortalLadderSelection selected ?
                new GroundPortalLadderProbe(selected) : null;
    }

    internal sealed class GroundPortalLadderProbe : IDisposable
    {
        private readonly GroundPortalLadderSelection selection;
        internal GroundPortalLadderProbe(GroundPortalLadderSelection selection) => this.selection = selection;
        internal bool TryGetSelection(out GroundPortalLadderSelection selected)
        {
            selected = selection;
            return true;
        }
        public void Dispose() { }
    }

    internal static class RouteTileRules { internal static long Version; internal static bool HasRules; }
}
