using APIShared.GameModes;
using System.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace EngineHarness
{
    internal enum AliveState { IsAlive, Dead }
    // Extender eStructs values used by PlagueDamageModel (keeps, gates, towers, roof table).
    internal enum eStructs
    {
        STRUCT_NULL, STRUCT_KEEP_ONE = 40, STRUCT_KEEP_TWO = 41, STRUCT_KEEP_THREE = 42, STRUCT_KEEP_FOUR = 43, STRUCT_KEEP_FIVE = 44,
        STRUCT_GATE_MAIN = 45, STRUCT_GATE_INNER = 46, STRUCT_GATE_WOOD = 47, STRUCT_GATE_POSTERN = 48, STRUCT_DRAWBRIDGE = 49, STRUCT_GATEHOUSE = 60,
        STRUCT_TOWER = 61, STRUCT_SIEGE_TOWER = 69, STRUCT_KEEPDOOR_LEFT = 71, STRUCT_KEEPDOOR_RIGHT = 72, STRUCT_KEEPDOOR = 73,
        STRUCT_TOWER1 = 74, STRUCT_TOWER2 = 75, STRUCT_TOWER3 = 76, STRUCT_TOWER4 = 77, STRUCT_TOWER5 = 78, STRUCT_TOWER5_DESTROYED = 79,
        STRUCT_TOWER1_DESTROYED = 86, STRUCT_TOWER2_DESTROYED = 87, STRUCT_TOWER3_DESTROYED = 88, STRUCT_TOWER4_DESTROYED = 89,
        STRUCT_GATE_WOOD1A = 127, STRUCT_GATE_WOOD1B = 128, STRUCT_GATE_WOOD1C = 129, STRUCT_GATE_WOOD1D = 130,
        STRUCT_GATE_STONE1A = 131, STRUCT_GATE_STONE1B = 132, STRUCT_GATE_STONE2A = 133, STRUCT_GATE_STONE2B = 134
    }
    internal static class eChimps
    {
        internal const int CHIMP_TYPE_ARAB_ASSASIN = 0x49, CHIMP_TYPE_CATAPULT = 0x27, CHIMP_TYPE_TREBUCHET = 0x28, CHIMP_TYPE_MANGONEL = 0x29,
            CHIMP_TYPE_SIEGE_TOWER = 0x3A, CHIMP_TYPE_BATTERING_RAM = 0x3B, CHIMP_TYPE_PORTABLE_SHIELD = 0x3C, CHIMP_TYPE_BALLISTA = 0x3D,
            CHIMP_TYPE_ARAB_BALLISTA = 0x4D, CHIMP_TYPE_HEALER = 34, CHIMP_TYPE_LORD = 55,
            CHIMP_TYPE_KNIGHT = 28, CHIMP_TYPE_LADDERMAN = 29, CHIMP_TYPE_ARAB_HORSEMAN = 74,
            CHIMP_TYPE_BEDOUIN_CAMEL_LANCER = 78, CHIMP_TYPE_BEDOUIN_HEAVY_CAMEL = 83, CHIMP_NUM_TYPES = 89,
            CHIMP_TYPE_TUNNELER = 5, CHIMP_TYPE_ARCHER = 22, CHIMP_TYPE_SPEARMAN = 24, CHIMP_TYPE_PIKEMAN = 25,
            CHIMP_TYPE_MACEMAN = 26, CHIMP_TYPE_SWORDSMAN = 27, CHIMP_TYPE_ENGINEER = 30, CHIMP_TYPE_MONK = 37,
            CHIMP_TYPE_ARAB_SLAVE = 71, CHIMP_TYPE_ARAB_SWORDSMAN = 75, CHIMP_TYPE_BEDOUIN_EUNUCH = 80,
            CHIMP_TYPE_BEDOUIN_SAPPER = 84, CHIMP_TYPE_BEDOUIN_DEMOLISHER = 85,
            CHIMP_TYPE_XBOWMAN = 0x17, CHIMP_TYPE_ARCHER_debug = 0x26, CHIMP_TYPE_ARAB_BOW = 0x46,
            CHIMP_TYPE_ARAB_SLINGER = 0x48, CHIMP_TYPE_ARAB_GRENADIER = 0x4C,
            CHIMP_TYPE_BEDOUIN_AMBUSHER = 0x51, CHIMP_TYPE_BEDOUIN_SKIRMISHER = 0x52;
    }
    internal enum TribeAICommand { Move, AttackUnit=4, AttackTilePosition=5, DigMoatTileId = 6, Unknown7 = 7, AttackBuilding=9, ForceAttackBuilding=36 }
    internal enum EventHookPhase { Pre, Post }
    internal sealed class TribeIssueOrderWithTargetEventArgs { }
    internal class UnitMoveHereEventArgs
    {
        public EventHookPhase Phase;
        public int UnitId, TileX, TileY, Unknown;
        public long ReturnValue;
        public bool SkipOriginalFunction;
        public UnitMoveHereEventArgs(EventHookPhase phase, int unitId, int tileX, int tileY, int unknown)
        { Phase = phase; UnitId = unitId; TileX = tileX; TileY = tileY; Unknown = unknown; }
    }
    internal struct UnmanagedVector2<T> { public T X, Y; }
    internal struct SelectedUnitInfo { public int UnitId, UnitType; }
    internal enum AttackPipelineStage { Mode, Builder }
    // Pathfinding RouteTilePolicySnapshot.cs contract (not compiled into this harness).
    internal static class GatePolicyNeutrality { internal static System.Func<int, bool> Current; internal static System.Func<byte[][]> CurrentMasks; }
    [StructLayout(LayoutKind.Sequential, Size = 0x490)]
    internal unsafe struct GameUnit
    {
        public uint r_GlobalId, r_CurrentPositionTileId;
        public int r_TribeId;
        public ushort r_AttackMoveToTargetTileX, r_AttackMoveToTargetTileY;
        public int r_ControllableForPlayerId, r_CurrentTilePositionX, r_CurrentTilePositionY;
        public int r_NextTilePositionX2, r_NextTilePositionY2, r_PathPlanStateBitFlags, r_MovementSubstep;
        public int r_CurrentPathPlanIndex, r_PathPlanLength, r_TargetTilePositionX2, r_TargetTilePositionY2, r_PreviousTilePositionX, r_PreviousTilePositionY;
        public int r_AI_LastIssuedTribeCommand;
        public int r_AIState;
        public AliveState r_AliveState;
        public int r_UnitSelected, r_UnitHover;
        public bool Digger;
        public int r_UnitChimp;
        public int r_SelectionAllowed;
        public int r_IsKilledByProjectile;
        public ushort r_SelectedConnectionRecordId;
        public uint r_SelectedConnectionRecordGlobalId;
        public int r_CurrentSpeed;
        public ushort N000000D8, N000000DB;
        public ushort r_InterestingTodo1, N00000573, r_IsMannedByEngineer;
        public byte N000001F6_3;
    }
    internal struct GameCursorManager { public uint r_HoverOverBuildingId,r_HoverOverUnitId,r_HoverOverBuildingTileId,r_MouseTileId2,r_HoveringOverWall,r_MouseTileId,r_MouseTileX,r_MouseTileY; }
    internal unsafe struct CursorPointer { public GameCursorManager* Pointer; }
    internal unsafe class GameUnitManagerAPI
    {
        public UnitQuery QueryUnits() => new UnitQuery(this);
        public delegate bool UnitPredicate(in GameUnit unit);
        public sealed class UnitQuery
        {
            private readonly GameUnitManagerAPI manager;
            private UnitPredicate predicate;
            public UnitQuery(GameUnitManagerAPI manager) { this.manager = manager; }
            public UnitQuery Where(UnitPredicate filter) { predicate = filter; return this; }
            public void ToIdList(System.Collections.Generic.List<int> ids)
            {
                var records = manager.GetUnitsAsSpan();
                for (int spanIndex = 0; spanIndex < records.Length; spanIndex++)
                    if (predicate == null || predicate(in records[spanIndex])) ids.Add(spanIndex + 1);
            }
        }

        public static GameUnitManagerAPI Instance = new GameUnitManagerAPI();
        public GameUnit* Units;
        public int LookupCalls;
        public Span<GameUnit> GetUnitsAsSpan() => new Span<GameUnit>(Units+1,1024);
        public bool IsValidId(int id) => id > 0 && id < 1025;
        public bool TryGetUnitById(int id, out GameUnit* unit)
        { LookupCalls++; unit = id > 0 && id < 1025 ? Units + id : null; return unit != null; }
        // Extender MoveToTile (196280): calls are recorded; MoveHandler plays the native result.
        public readonly System.Collections.Generic.List<int[]> Moves = new System.Collections.Generic.List<int[]>();
        public System.Action<int, int, int> MoveHandler;
        public void MoveToTile(int unitId, int tileX, int tileY, int unknown = 0)
        { Moves.Add(new[] { unitId, tileX, tileY }); MoveHandler?.Invoke(unitId, tileX, tileY); }
    }
    internal unsafe class GamePlayerManagerAPI
    {
        public const int MAX_PLAYERS = 8;
        public static GamePlayerManagerAPI Instance = new GamePlayerManagerAPI();
        public GameCursorManager* Cursor;
        public CursorPointer GetCursorManager() => new CursorPointer { Pointer=Cursor };
        // Bit p: player p is an AI.
        public int AIPlayerMask;
        public bool IsAIPlayer(int id) => id >= 0 && id < 31 && (AIPlayerMask & (1 << id)) != 0;
        public bool IsPlayerIdValid(int id) => id > 0 && id <= 8;
        public bool IsPlayerAlliedTo(int a, int b) => a == b;
        public int GetLocalPlayerId() => 1;
        public int KeepId;
        public UnmanagedVector2<int> KeepDoor;
        public int GetPlayerKeepId(int player) => KeepId;
        public UnmanagedVector2<int> GetPlayerKeepDoorPosition(int player) => KeepDoor;
        public SelectedUnitInfo[] GetSelectedChimps()
        {
            int[] selected = EngineInterface.Selection;
            var result = new SelectedUnitInfo[selected.Length / 2];
            for (int index = 0; index < result.Length; index++)
            {
                result[index] = new SelectedUnitInfo
                {
                    UnitId = selected[index * 2],
                    UnitType = selected[index * 2 + 1]
                };
            }
            return result;
        }
    }
    internal unsafe class GameTileManagerAPI
    {
        public static GameTileManagerAPI Instance = new GameTileManagerAPI();
        public int* Rows;
        public ushort* Buildings;
        public ushort GetTileBuildingId(int tile) => Buildings[tile];
        public int GetTileId(int x, int y) => x >= 0 && x < 800 && y >= 0 && y < 800 ? Rows[y * 3] + x : -1;
        public bool IsTileInsideMapBounds(int x, int y) => (uint)x < 800 && (uint)y < 800;
        public GameTileManagerView TileManager = new GameTileManagerView();
        public IntPtr GetTileManager() => TileManager;
        public readonly Dictionary<int,int> Occupants = new Dictionary<int,int>();
        public bool ForceOccupied;
        public int GetTileUnitId(int tile) => ForceOccupied ? 2 : Occupants.TryGetValue(tile,out int id) ? id : 0;
        public UnmanagedVector2<ushort> GetTileVectorFromId(int tile) =>
            new UnmanagedVector2<ushort> { X = (ushort)(tile % 1000), Y = (ushort)(tile >= 2000 ? 11 : 10) };
        public bool IsValidTileId(int tile) => tile >= 0 && tile < 640000;
        public bool HasTilePropertyFlag(int tile, TilePropertyFlag flag) => tile >= 0 && tile < TileManager.LogicGrid.Length && (TileManager.LogicGrid[tile] & (int)flag) != 0;
    }
    internal sealed unsafe partial class FriendlyMoatMovementRuntime
    {
        private bool nativeTraversalDisabled, manualCommandsEnabled;
        private bool moatTraversalOff;
        private bool EngineEnabled => !nativeTraversalDisabled && ExtensionsEnabled;
        private bool Enabled => EngineEnabled && !moatTraversalOff;
        private bool TraversalEnabled => !nativeTraversalDisabled && ExtensionsEnabled;
        private FriendlyMoatMovementRuntime Traversal => TraversalEnabled ? this : null;
        private bool ManualCommandsEnabled => manualCommandsEnabled;
        private static bool nativeManualProbe;
        private object BeginTemporaryRouteReport(IntPtr m,string source="fixture",int? argument2=null,int? argument3=null)=>null;
        private void EndTemporaryRouteReport(IntPtr m,object token,bool completed,int result) {}
        private void ObserveTemporaryNativeBuilderOutput(object token,int result) {}
        private static bool TemporaryAssassinPublicationRejected(string reason) => false;
        private int nativeBarrierReports;
        private bool suppressNativeBarrierReports;
        private long builderOriginalEntries, reconstructionOriginalEntries;
        private int lastPathBuilderResult, lastPathReconstructionResult;
        private void ReportNativeDetourBarrier(string stage,Exception ex) { nativeBarrierReports++; if (!suppressNativeBarrierReports) throw new InvalidOperationException(stage,ex); }
        private void ResetFastCommandMap() {}

        private bool IsNativeManualGroupFlood(IntPtr manager,int p,int r,int x,int y)=>false;
        // The addon fixture exercises its existing placement provider with the
        // optional dry-command admission owner inactive. That owner's generated
        // native gate and scoped decisions run in FriendlyMoatMovement.Tests.
        private IntPtr manualAdmissionSlot;
        private bool HasMixedDryLadderRoute(int unitId, GameUnit* unit, int start, int destination) => false;
        private sealed class DryAdmissionBoundary { internal bool CommonEntered, MoatSlotsPrepared; internal IntPtr NativeState; internal int Tribe,X,Y,Player; internal HashSet<int> AssassinClimbers;
            // Never reached here (RequiresManualMemberDispatch is false); FriendlyMoatMovement.Tests executes it.
            internal int PrepareCombatMembersForCommonMove(IntPtr unitManager)=>0; }
        private DryAdmissionBoundary manualAdmission;
        private bool RequiresManualMemberDispatch(int tribe,int x,int y)=>false;
        internal bool HasProvedAttackUnitExclusion(TribeIssueOrderWithTargetEventArgs args,int unitId,uint globalId)=>false;
        private bool CanRestoreManualAdmission(IntPtr state)=>state==IntPtr.Zero;
        // Route graph ladder capability (WEG-05): this cursor/connectivity fixture installs no slotless ladder.
        private bool CanClimbSlotlessLadders(GameUnit* unit) => false;
        // This fixture has no slotless climb geometry. The authored-ladder acceptance exercises dry rally recovery.
        private PlacementUnit CreateDryRallyUnstackUnit(IntPtr manager, int id) => null;
        private void KeepDryRallyUnstackOnGround(PlacementUnit scope, IntPtr manager, int x, int y) { }
        private void InvalidateManualGroupAdmission(){}
        private bool TryQualifyNativeMoatStart(PlanScope p,out RouteProbeSummary s) { s=default; return false; }
        private Func<int,int,int,bool> nativeManualPathProbe;
        private bool ProbeNativeManualPath(int id,int x,int y,bool fromMovementStart = false)=>nativeManualPathProbe?.Invoke(id,x,y)==true;
        private bool ProbeNativeManualPath(int id,int x,int y,out bool usedLadder,bool fromMovementStart = false)
        { usedLadder=false; return ProbeNativeManualPath(id,x,y,fromMovementStart); }
        private bool ProbeManualAdmissionPath(int id,int x,int y,out bool ladder) => ProbeNativeManualPath(id,x,y,out ladder,true);
        private bool ProbeNativeCursorPath(int id,int x,int y,bool fromMovementStart = false) =>
            ProbeNativeManualPath(id,x,y,fromMovementStart);
        private bool ProbeNativeCursorConnectivity(int p,int a,int b,out RouteProbeSummary s) { s=default;return false; }
        private bool TryProbeBuildingCursorLadder(int id,GameUnit* unit,int start,int target,bool fromMovementStart = true) =>
            buildingCursorLadderProbe?.Invoke(id,start,target)==true;
        private Func<int,int,int,bool> buildingCursorLadderProbe;
        // Slotless ladders: none is registered in this harness, so the building cursor stage never offers.
        private bool TryOfferSlotlessBuildingAttackCursor(BuildingCursorConnectivityScope scope, GameUnit* unit,
            int routeStart, int approachTile) => false;
        // The ordinary manual-cursor family executes in FriendlyMoatMovement.Tests;
        // this fixture isolates the existing traversal provider, like its exact-probe seam below.
        private sealed class ManualCommandMode { internal int Read()=>1; }
        private static class ManualRegionAdmissionBatch { internal const int Capacity=10000; }
        private ManualCommandMode manualGroundCommandMode=new();
        // The GRP-01 move witness is covered by FriendlyMoatMovement.Tests; this harness keeps exercising the
        // traversal witnesses that named exceptions (e.g. MoatTileTarget) still use.
        internal struct MoveRuleQuery {}
        private bool TryCreateMoveRuleQuery(int tribe,int player,int x,int y,object batch,out MoveRuleQuery q,out int exception){q=default;exception=0;return false;}
        private bool TryQualifyMoveWitness(AttackCursorPairScope p,int[] ids,string token,ref MoveRuleQuery q,out AttackCursorPairScope b,out CursorGroupRouteSummary s){b=null;s=default;return false;}
        // No slotless ladder in this harness; the ladder ground witness runs in FriendlyMoatMovement.Tests (LadderTests).
        private bool TryQualifyLadderGroundWitness(AttackCursorPairScope p,int[] ids,string token,ref AttackCursorPairScope b,ref CursorGroupRouteSummary s)=>false;
        // Scripted ladder-only witness of selections without the member rule and without a Vanilla digger.
        private Func<AttackCursorPairScope,bool> ladderGroundOnlyWitness;
        private int ladderGroundOnlyQueries;
        private bool TryQualifySelectedLadderGroundRoute(AttackCursorPairScope p,out AttackCursorPairScope b,out CursorGroupRouteSummary s)
        {
            ladderGroundOnlyQueries++; b=null; s=default;
            if(ladderGroundOnlyWitness?.Invoke(p)!=true) return false;
            b=p; b.LadderGroundOnly=true; b.GroupCursorAuthorized=true; s.AllowFallback=true; return true;
        }
        private static bool IsStationarySiege(int type)=>type==40||type==41||type==61;
        private bool TryQualifyNativeSelection(AttackCursorPairScope p,int[] ids,string token,out AttackCursorPairScope b,out CursorGroupRouteSummary s) { b=null;s=default;return false; }

        private static int tick = 10;
        private object log;
        private readonly EngineOptions settings = TestSettings.Settings;
        internal static int CaptureCurrentGameTick() => tick;
        private bool disposed, targetedRouteProbeBusy, weightedShadowBusy;
        private int mapEpoch = 1;
        private PlanScope activePlan, pendingPlan;
        private PlanScope FindManualMoatPlan(int id, int x, int y) => null;
        private bool IsAdmittedAssassinClimber(int id, int x, int y) => false;
        private bool CanPublishAssassinClimbMove(int id, UnitMoveHereEventArgs args) => false;
        internal void DispatchPlayerMove(IntPtr manager, int tribe, int x, int y, int patrol, int flags) { }
        private UnitMoveFrame unitMoveFrame;
        private MoveCommandScope activeMoveCommand;
        private AttackCommandScope activeAttackCommand;
        private object activeAttackApproachDiagnostic;
        private int* cursorTargetX, cursorTargetY;
        private Func<IntPtr,int> selectionCanDigMoat;
        private Func<IntPtr,int,int> getRepresentativeSelectedUnit;
        private bool TryResolveHostileLivingBuildingFromRawCursor(int p,uint b,uint h,uint m2,uint m,int x,int y,out int tx,out int ty,out int tile,out BuildingCursorTarget target)
        { tx=ty=tile=-1;target=default;return false; }
        private bool TryGetHostileLivingBuildingForCursor(int p,int tile,out BuildingCursorTarget target,out bool wall)
        { target=default;wall=false;return false; }
        private AttackCursorPairScope pendingAttackCursorPair;
        private Func<IntPtr,int,int,byte,int> originalCursorTilePairReachability;
        private void DiagnoseAttackApproachTilePair(object scope,int t,int s,byte cache,int result) {}
        private static void ValidatePin(ReadOnlySpan<byte> memory, int rva, string hex, string name) =>
            throw new InvalidOperationException("The grid fixture does not install native bindings.");

        private const int NativeHeightLayerRva = 0x320000;
        private static class SimulationRunScope { internal const long Current = 0; }
        private long nativeModeEntries, preBuilderFailures, preBuilderRecovered;
        private readonly Dictionary<string,long> preBuilderRejections=new Dictionary<string,long>();
        private void LogUnitWithoutBuilder(UnitMoveFrame frame, long result) {}
        private MoatWorkSelectionScope activeMoatWorkSelection;
        private IntPtr nativePathManager;
        private IntPtr nativeTribeManager;
        private DirectCursorMoveScope activeDirectCursorMove;
        private Func<IntPtr,int,int> originalFirstGroupUnitOnCompletedMoat;
        private Func<IntPtr,int,int,int> getGroupUnitId;
        private static void LogCommandDiagnostic(string message) {}
        private RedBirdDetour<T> InstallConnectivityObserver<T>(
            RedBird.X64.Hooks.Transaction.HookTransaction transaction,
            ReadOnlySpan<byte> memory,
            ulong libraryBase,
            int rva,
            string bytes,
            T callback) where T : Delegate => null;
        private byte* nativeUnitManager;
        private byte* nativeHeightLayer, movementTargetAvailability, nativeMovementMasks;
        private ushort* nativeBuildingLayer;
        private int* moatPathMode;
        private uint* tileFlags;
        private ushort* pathRegionGrid;
        private WeightedMoatRoutePlanner weightedMoatRoutePlanner;
        private int[] visitedWithoutMoat, visitedWithMoat, visitedWithEnemyMoat;
        private int[] distanceWithoutMoat, distanceWithMoat, distanceWithEnemyMoat, queue;
        private int[] observedRouteRegions, reachedGroundRegions, reachedFriendlyMoatRegions, reachedEnemyMoatRegions;
        private int gridGeneration, cacheMapEpoch = -1, cachePlayerId, cacheStartX, cacheStartY;
        private bool cacheIncludesEnemyRoutes;
        internal bool DisableWordReachability;
        private sealed class ExhaustedReachability { internal long Forgets; internal ulong[] Ground, Any; }
        private readonly ExhaustedReachability[] exhaustedReachability = new ExhaustedReachability[9];
        internal long ExhaustedReachabilityHits, ExhaustedReachabilityKept;
        private int reachabilityQueueHead, reachabilityQueueTail, reachabilityTick;
        private object reachabilityOwner;
        private readonly Dictionary<long, bool> nativeGroundDecisions = new Dictionary<long, bool>();
        private object nativeGroundOwner;
        private int nativeGroundEpoch, nativeGroundTick, nativeGroundPlayer;
        private bool nativeGroundProbeBusy;
        private long nativeGroundQueries, nativeGroundCacheHits;
        private FastCommandQueue fastCommands = new FastCommandQueue();
        private int fastRoundRobin;
        private int? fastLastTick;
        private bool fastLoadReady;
        private byte[] fastLoadedCommands;
        private long fastQueuedCommands, fastExecutedCommands, fastCommandRetries;
        private bool deferredFastMoveAuthorized;
        private int cachedReachabilityExpandedNodes, cachedTraversedRegionCount, cachedReachabilityMapHits;
        private RouteProbeSummary cachedRouteSummary;
        private BuildingConsumerPerformanceScope activeBuildingConsumerPerformance;
        private Performance activeBuildingApproachPerformance;
        private class Performance { public int ReachabilityCacheHits, ReachabilityMapsBuilt; }
        private class MoveCommandScope
        {
            public int ActiveUnitsAtDispatch, DiggersAtDispatch;
            public bool GroupSummaryCaptured;
            internal MovementOptionsSnapshot Options = MovementOptionsSnapshot.Capture();
            internal RequiredRouteMetrics Required = new RequiredRouteMetrics();
            internal RequiredRouteCache RequiredCache = new RequiredRouteCache();
            internal int[] ActiveUnitIdsAtDispatch = Array.Empty<int>();
            public bool IsNewOrder;
            public bool IsPatrolPath;
            public int WeightedPublished, WeightedDecisions;
            public int TargetX, TargetY, ModeCalls, TargetedRouteCacheHits, TargetedRouteSearches, TargetedRouteExpandedNodes;
            public int TargetedRouteSearchPasses, BuilderCalls, FloodFillBypasses, FallbackBuilderCalls, FallbackRollbacks;
            public bool BuilderReached;
            public int RegionCalls, TribeId, UnitsOnMoatAtDispatch;
            public bool MoatRelevant, NativeCommonFallback;
            public string LastGroupMoatModeDiagnostic;
            public int UnitMoveCalls, UnitMoveCompleted, UnitMovePositive, UnitMoveWithoutBuilder, UnitMoveAlreadyArrived;
            public int UnitMoveAbandoned, BuilderIntermediateTargets, FallbackContractRejections;
            public int PreBuilderFailures, PreBuilderRecovered;
            public Dictionary<string,int> PreBuilderRejectionReasons = new Dictionary<string,int>();
            public double TargetedRouteSearchMilliseconds, TargetedRouteMaximumSearchMilliseconds;
            public Dictionary<RouteDecisionKey, TargetedRouteDecision> TargetedRouteDecisions => RequiredCache.Decisions;
        }
        private void CaptureMoveCommandGroupSummary(MoveCommandScope command)
        { if (command != null) command.GroupSummaryCaptured = true; }
        private static void EnsureAttackCommandCandidates(AttackCommandScope scope)
        { if (scope != null) scope.CandidatesCaptured = true; }
        private Func<IntPtr,int,int,int> originalBuildingCursorReachability = (m,b,u)=>0;
        private Func<IntPtr,int,int> getMoatIdAtTile;
        private Func<IntPtr,int,int,int,int> originalHasFillMoatApproach;
        private Func<IntPtr,int,int,int,int> originalFindMoatWorkTarget;
        private bool IsImprovedMoatFillingEnabled() => true;
        private Func<IntPtr, int, int> originalUnitStandingOnCompletedMoat = (p, id) => 0;
        private Func<IntPtr, int, int, int> originalPathBuilder;
        private Func<IntPtr, int> originalPathReconstruction;
        private Func<IntPtr, int, int, int, int, int> originalRegionPairReachability;
        private LadderAttackProbeScope activeLadderAttackProbe;
        private Func<IntPtr, int, int, int, int, int> originalRegionReachability = (p, player, region, x, y) => 0;
        private bool TryAllowEarlyMoveHereGroupRegion(IntPtr p, int player, int region, int x, int y, int vanilla, out int result)
        { result = vanilla; return false; }
        private bool throwAudit;
        private class BuilderWeightedScope
        {
            public PlanScope FillPlan;
            public string WorkKind;
            public BuilderWeightedScope() {}
            public BuilderWeightedScope(int epoch,int id,int type,int player,int tribe,TribeAICommand command,string context,
                int sequence,int sx,int sy,int tx,int ty,int currentX,int currentY,uint ai,uint raw,string work,string phase,
                WeightedMovementCostProfile profile,bool reserved,bool calibratable)
            { MapEpoch=epoch;UnitId=id;UnitType=type;PlayerId=player;TribeId=tribe;Command=command;CommandContext=context;
                CommandSequence=sequence;StartX=sx;StartY=sy;TargetX=tx;TargetY=ty;SnapshotCurrentX=currentX;SnapshotCurrentY=currentY;
                AiState=ai;RawCommand=raw;WorkKind=work;WorkPhase=phase;CostProfile=profile;AllowReservedTarget=reserved; }
            public int MapEpoch,TribeId,CommandSequence,SnapshotCurrentX,SnapshotCurrentY;
            public uint AiState,RawCommand;
            public TribeAICommand Command;
            public string CommandContext,WorkPhase;
            public string CaptureSource => "unit-builder";
            public long OptimisticLowerBoundTicks;
            public int PublishedBuilderResult = -1;
            public int UnitId, UnitType, PlayerId, StartX, StartY, TargetX, TargetY, SearchPasses;
            public uint UnitGlobalId;
            public bool AllowReservedTarget, CandidateFound;
            public WeightedMovementCostProfile CostProfile;
            public WeightedMoatRouteSummary Candidate;
            public WeightedMoatEncodedRoute CandidateRoute;
            public double AccumulatedSearchMilliseconds;
        }
        private CadenceFixture nativeMovementCadenceResolver = new CadenceFixture();
        private class CadenceFixture
        {
            public bool TryGetPlausibleSpeedBonuses(int type, int current, out int[] bonuses, out ulong rva, out string reason)
            { bonuses = new[] {current,1}; rva=0;reason=null;return true; }
        }
        private bool captureWeighted;
        private bool TryCaptureWeightedMovementCostProfile(GameUnit* u,out WeightedMovementCostProfile p,out string why)
        { bool valid=WeightedMovementCostProfile.TryCreate(1,1,0,0,0,0,false,out p,out why);return captureWeighted && valid; }
        private void ResolveCommandDiagnosticContext(int id,GameUnit* u,out TribeAICommand command,out string context,out int sequence)
        { command=(TribeAICommand)u->r_AI_LastIssuedTribeCommand;context="fixture";sequence=0; }
        private bool IsIsolatedActiveGroupUnit(int id,int tribe)=>false;
        private void LogWeightedShadowDecision(BuilderWeightedScope s,string d)=>RecordFillRouteDecision(s,d);
        private void LogWeightedPublicationDecision(int id,string message) {}
        private void StartOrRefreshWeightedShadowTracker(BuilderWeightedScope s,int length,WeightedMoatRouteSummary n,bool valid,string d) {}
        private PendingFillMoatApproach pendingFillMoatApproach;
        private PendingDigMoatTarget pendingDigMoatTarget;
        private Func<IntPtr,int,int,uint,uint,int> originalResolveMoatWorkTile;
        private void LogMoatWorkSelection(MoatWorkSelectionScope scope) {}
        private void LogResolvedFillMoatApproach(PendingFillMoatApproach p) {}
        private void LogResolvedDigMoatTarget(PendingDigMoatTarget p) {}
        private bool ShouldLogUnitPipeline => false;
        private static void RecordVanillaBuilderResult(MoveCommandScope c, int r) { }
        private static void RecordBuilderResult(MoveCommandScope c, int r) { }
        private static void MarkCommandMoatRelevant(MoveCommandScope c, RouteProbeSummary s) { }
        private void RecordFallbackContractRejection(PlanScope p, string reason = "retry-contract", IntPtr m = default)
        { if (activeMoveCommand != null) activeMoveCommand.FallbackContractRejections++; }
        private static void TryLogDiagnosticFailure(string s, Exception e) { }
        // No active cursor batch in this traversal fixture; covered by ManualHarness.
        private void ObserveCursorGroundBuilder(IntPtr manager, int player, int profile, int result) { }
        private static void StartOrRefreshPathfindingTracker(PlanScope p, RouteProbeSummary s, int r) { }
        private static bool IsPublishedWalkableBuildingApproach(int unitId, int tileId) => false;
        private bool occupied { get => GameTileManagerAPI.Instance.ForceOccupied; set => GameTileManagerAPI.Instance.ForceOccupied=value; }
        private static bool HasDownstreamMovementBlockingFlags(uint flags) => (flags & 0x10000130) != 0;
        private static bool CanDigMoat(GameUnit* u) => u->Digger;
        private static bool IsValidTileId(int tile) => tile >= 0 && tile < NativeTileCount;
        private bool IsLadderWallOverflowTarget(int tile) => IsValidTileId(tile) &&
            (tileFlags[tile] & (uint)TilePropertyFlag.IsWall) != 0;
        private bool IsCompletedMoatTile(int tile) => (tileFlags[tile] & CompletedMoatTileFlag) != 0;
        private HashSet<int> enemyTiles = new HashSet<int>();
        private int enemyPlayerId;
        private bool injectOwnerFailure;
        private CompletedMoatRelationship ResolveCompletedMoatRelationship(int player, int tile)
        {
            if (injectOwnerFailure) throw new Exception("injected owner lookup failure");
            if (throwAudit) throw new Exception("injected audit failure");
            return enemyTiles.Contains(tile) && (enemyPlayerId == 0 || enemyPlayerId == player)
                ? CompletedMoatRelationship.Enemy : CompletedMoatRelationship.Friendly;
        }
        private bool IsFriendlyCompletedMoatForWeightedShadow(int player, int tile) =>
            IsCompletedMoatTile(tile) && ResolveCompletedMoatRelationship(player, tile) == CompletedMoatRelationship.Friendly;
        private PlanScope qualifiedAttackProbe;
        private bool TryQualifyAttackMovementPlan(int id, GameUnit* u, int vanilla,
            out PlanScope p, out RouteProbeSummary s, out string reason)
        {
            p = qualifiedAttackProbe?.UnitId == id ? qualifiedAttackProbe : null;
            s = default;
            reason = p == null ? "fixture-no-attack" : "fixture-qualified-attack";
            return p != null;
        }
        private static bool IsAttackCommand(TribeAICommand c) => false;
        private static void LogPipelineDiagnostic(string s) { }
        private static void LogMovementContext(string s) { }
        private static void LogModeContext(PlanScope p, GameUnit* u, int v)
        { Check(p.UnitId > 0 && GameUnitManagerAPI.Instance.Units + p.UnitId == u, "mode plan matches actual unit"); }
        private static void LogFailure(string s, Exception e) => throw new Exception(s, e);
        private static void LogUnscopedAttackMode(int id, GameUnit* u, int v) { }
        private static void LogAttackScopeDecision(string s, int id, GameUnit* u, int v, string reason, RouteProbeSummary sum) { }
        private static void MarkTrackedAttackPipeline(int id, AttackPipelineStage stage, int x, int y, bool b) { }
        private static void LogDiggerDecision(string s, int id, GameUnit* u, int x, int y, bool b, bool friendlyMoatRequired) { }
        private static int assertions;
        private static void Check(bool result, string message)
        { assertions++; if (!result) throw new Exception("FAIL: " + message); }

        public static void RunTests()
        {
            var f = new FriendlyMoatMovementRuntime();
            f.Tests();
            f.SlotlessBuildingAttackCommandTests();
            Console.WriteLine("PASS: " + assertions + " assertions (unit plans, native buffers, real tile graph, work selection cache).");
        }
        // Serie 15 g14b-hud-mixed-ec-building: commands 9 and 36 share 11E960's building branch, and 0x11FC25
        // commits the target to tribe +0x622/+0x626 for both, so the forced HUD attack takes the slotless ladder
        // stage like the click. Wall and unit attacks, a stale target and another command scope stay outside.
        private void SlotlessBuildingAttackCommandTests()
        {
            byte* tribe = (byte*)NativeMemory.AllocZeroed(0x700);
            GameTribe* previous = GameTribeManagerAPI.Instance.Tribe, previousTable = GameTribeManagerAPI.Instance.Table;
            AttackCommandScope previousCommand = activeAttackCommand;
            try
            {
                GameTribeManagerAPI.Instance.Table = null;
                GameTribeManagerAPI.Instance.Tribe = (GameTribe*)tribe;
                *(ushort*)(tribe + 0x622) = 41; *(uint*)(tribe + 0x626) = 1086;
                foreach (var (command, expected) in new[] { (TribeAICommand.AttackBuilding, true), (TribeAICommand.ForceAttackBuilding, true),
                    (TribeAICommand.AttackUnit, false) })
                {
                    var scope = new AttackCommandScope { Command = command, TribeId = 1, TargetValue1 = 41, TargetValue2 = 1086, MapEpoch = mapEpoch };
                    activeAttackCommand = scope;
                    Check(IsCurrentSlotlessBuildingAttack(scope) == expected, "slotless building stage for command " + command);
                }
                var forced = new AttackCommandScope { Command = TribeAICommand.ForceAttackBuilding, TribeId = 1, TargetValue1 = 41,
                    TargetValue2 = 1086, MapEpoch = mapEpoch };
                activeAttackCommand = forced;
                *(uint*)(tribe + 0x626) = 1087;
                Check(!IsCurrentSlotlessBuildingAttack(forced), "a forced attack with another committed target identity keeps no ladder stage");
                *(uint*)(tribe + 0x626) = 1086;
                activeAttackCommand = null;
                Check(!IsCurrentSlotlessBuildingAttack(forced), "a forced attack outside its own command scope keeps no ladder stage");
            }
            finally
            {
                activeAttackCommand = previousCommand;
                GameTribeManagerAPI.Instance.Tribe = previous; GameTribeManagerAPI.Instance.Table = previousTable;
                NativeMemory.Free(tribe);
            }
        }

        private void Tests()
        {
            var allocations = new List<IntPtr>();
            IntPtr Alloc(int bytes)
            { var p = (IntPtr)NativeMemory.AllocZeroed((nuint)bytes); allocations.Add(p); return p; }
            try
            {
                int* rows = (int*)Alloc(800 * 3 * sizeof(int));
                for (int y = 0; y < 800; y++) rows[y * 3] = NativeTileCount;
                rows[10 * 3] = 1000;
                GameTileManagerAPI.Instance.Rows = rows;
                tileFlags = (uint*)Alloc(NativeTileCount * sizeof(uint));
                pathRegionGrid = (ushort*)Alloc(NativeTileCount * sizeof(ushort));
                ushort* buildings = (ushort*)Alloc(NativeTileCount * 2); nativeBuildingLayer = buildings;
                byte* heights = (byte*)Alloc(NativeHeightLayerRva + 2 * NativeTileCount) + NativeHeightLayerRva;
                nativeHeightLayer = heights;
                movementTargetAvailability = (byte*)Alloc(MapCellCount);
                nativePlaceReservations = (byte*)Alloc(NativeTileCount);
                movementTargetAvailability[10*800+17] = 1;
                byte* masks = (byte*)Alloc(NativeTileCount); nativeMovementMasks = masks;
                byte* directions = (byte*)Alloc(8);
                byte* types = (byte*)Alloc(0x32C * 10001);
                movementSurfaceBuildingTypes = types + 0x12E;
                movementSurfaceBuildingTypeCount = 512;
                movementSurfaceBuildingWhitelist = (int*)Alloc(movementSurfaceBuildingTypeCount * sizeof(int));
                for (int i = 0; i < 8; i++) directions[i] = (byte)(1 << i);
                for (int tile = 0; tile < NativeTileCount; tile++) tileFlags[tile] = 0x100;
                // One-tile-wide corridor: ground 10..12, friendly moat 13, ground 14..18.
                for (int x = 10; x <= 18; x++)
                { tileFlags[1000 + x] = 0x8000; masks[1000 + x] = 0x44; pathRegionGrid[1000 + x] = (ushort)(x < 13 ? 1 : 2); }
                masks[1010] = 0x04; masks[1018] = 0x40;
                tileFlags[1013] = CompletedMoatTileFlag;
                weightedMoatRoutePlanner = new WeightedMoatRoutePlanner(rows, tileFlags, buildings,
                    heights, masks, directions, types, ResolveCompletedMoatRelationship, tile => false);
                weightedMoatRoutePlanner.KernelFactory=(w,h,e)=>new MoatSearchKernel(w,h,e);
                weightedMoatRoutePlanner.AllowAdditionalMoatEntry=()=>true;
                weightedMoatRoutePlanner.AllowAdditionalMoatEntry=()=>false;
                Check(!weightedMoatRoutePlanner.TryGetTraversalEdge(1,12,10,1012,13,10,1013,2,
                    false,false,MoatTraversalPolicy.FriendlyOnly,out _,out _),
                    "main alone rejects additional ground-to-completed-moat entry");
                Check(weightedMoatRoutePlanner.TryGetTraversalEdge(1,13,10,1013,14,10,1014,2,
                    false,false,MoatTraversalPolicy.FriendlyOnly,out _,out _),
                    "current moat retains exit edge when addon is absent");
                Check(weightedMoatRoutePlanner.TryGetTraversalEdge(1,12,10,1012,13,10,1013,2,
                    true,false,MoatTraversalPolicy.AllowEnemyForDiagnostic,out _,out _),
                    "independent fill terminal contact remains available without addon");
                weightedMoatRoutePlanner.AllowAdditionalMoatEntry=()=>true;
                GameUnit* units = (GameUnit*)Alloc(1025 * sizeof(GameUnit));
                GameUnitManagerAPI.Instance.Units = units;
                for (int id = 1; id <= 1000; id++)
                    units[id] = new GameUnit { Digger = true, N000000DB = 1, r_ControllableForPlayerId = 1,
                        r_CurrentTilePositionX = 10, r_CurrentTilePositionY = 10,
                        r_NextTilePositionX2 = 10, r_NextTilePositionY2 = 10, r_MovementSubstep = 8 };
                nativeUnitManager = (byte*)Alloc(NativeUnitPathBufferOffset + 1025 * NativeUnitPathBufferStride);
                nativePathManager = Alloc(PathManagerOutputLengthOffset + 16);
                moatPathMode = (int*)Alloc(sizeof(int));
                byte* manager = (byte*)nativePathManager;
                *(int*)(manager + 8) = 10; *(int*)(manager + 12) = 10;
                *(int*)(manager + 16) = 17; *(int*)(manager + 20) = 10;
                SurfacePolicyAndPublicationTests();

                byte* buildingResultEntry = manager + PathManagerFloodResultTileOffset;
                *(int*)buildingResultEntry = 128900;
                *(int*)(buildingResultEntry + 4) = 0;
                *(int*)(buildingResultEntry + 8) = 19;
                AttackApproachState approachOnly = CaptureAttackApproachState(
                    nativePathManager, requirePairedResult: true);
                Check(approachOnly.ResultCount == 1 && approachOnly.UsableResultCount == 0 &&
                    approachOnly.MalformedResultCount == 1,
                    "building approach-only entry is not a usable tile pair");
                *(int*)(buildingResultEntry + 4) = 128901;
                AttackApproachState pairedApproach = CaptureAttackApproachState(
                    nativePathManager, requirePairedResult: true);
                Check(pairedApproach.ResultCount == 1 && pairedApproach.UsableResultCount == 1 &&
                    pairedApproach.MalformedResultCount == 0,
                    "building approach and positive footprint form a usable tile pair");
                *(int*)(buildingResultEntry + 8) = VanillaUnreachableCandidateScore;
                AttackApproachState producerPair = CaptureAttackApproachState(
                    nativePathManager,
                    requirePairedResult: true,
                    requireReachableScore: false);
                Check(producerPair.UsableResultCount == 1 && producerPair.MalformedResultCount == 0,
                    "DA020 producer pair remains valid when its unwritten score is stale");
                *(int*)buildingResultEntry = 0;
                *(int*)(buildingResultEntry + 4) = 0;
                *(int*)(buildingResultEntry + 8) = 0;

                var routeModes = new List<int>();
                originalRegionPairReachability = (path, player, source, target, mode) =>
                {
                    routeModes.Add(mode);
                    return mode == 1 ? 2 : 0;
                };
                activeLadderAttackProbe = new LadderAttackProbeScope(
                    AttackApproachKind.UnitFlood, 1, 498, 6, 0,
                    406, 359, 1, 1, 1);
                Check(TryHandleVanillaLadderRegionPair(
                        nativePathManager, 1, 1, 2, 0, 0, out int unitModeResult) &&
                    unitModeResult == 2 && routeModes.SequenceEqual(new[] { 1 }) &&
                    activeLadderAttackProbe.ModeRetryCount == 1 &&
                    activeLadderAttackProbe.PositiveModeRetryCount == 1,
                    "unit attack repeats E2610 with Vanilla group mode and preserves result");

                routeModes.Clear();
                activeAttackCommand = new AttackCommandScope
                {
                    MapEpoch = mapEpoch,
                    Sequence = 2,
                    TribeId = 498,
                    Command = TribeAICommand.AttackBuilding,
                    TargetValue1 = 3
                };
                activeLadderAttackProbe = new LadderAttackProbeScope(
                    AttackApproachKind.BuildingApproach, 2, 498, 6, 3,
                    -1, -1, 1, 1, 1);
                Check(TryHandleVanillaLadderRegionPair(
                        nativePathManager, 1, 1, 2, 0, 0, out int buildingModeResult) &&
                    buildingModeResult == 2 && routeModes.SequenceEqual(new[] { 1 }) &&
                    activeAttackCommand.PositiveLadderRegionTransitions.SetEquals(
                        new[] { new LadderRegionTransition(1, 1, 2) }),
                    "building attack records the exact positive Vanilla region transition");
                activeAttackCommand = null;

                routeModes.Clear();
                activeLadderAttackProbe = new LadderAttackProbeScope(
                    AttackApproachKind.UnitFlood, 3, 498, 6, 0,
                    406, 359, 1, 1, 0);
                Check(!TryHandleVanillaLadderRegionPair(
                        nativePathManager, 1, 1, 2, 0, 0, out int zeroModeResult) &&
                    zeroModeResult == 0 && routeModes.Count == 0,
                    "zero Vanilla group mode leaves attack reachability unchanged");

                activeLadderAttackProbe = new LadderAttackProbeScope(
                    AttackApproachKind.UnitFlood, 4, 498, 6, 0,
                    406, 359, 1, 1, 1);
                originalRegionPairReachability = (path, player, source, target, mode) => 0;
                Check(!TryHandleVanillaLadderRegionPair(
                        nativePathManager, 1, 1, 2, 0, 0, out int failedModeResult) &&
                    failedModeResult == 0 && activeLadderAttackProbe.ModeRetryCount == 1 &&
                    activeLadderAttackProbe.PositiveModeRetryCount == 0,
                    "failed Vanilla group-mode retry leaves attack reachability unchanged");
                Check(!TryHandleVanillaLadderRegionPair(
                        nativePathManager, 2, 1, 2, 0, 0, out int foreignResult) &&
                    foreignResult == 0 && activeLadderAttackProbe.ModeRetryCount == 1,
                    "foreign player context cannot use the scoped group mode");
                activeLadderAttackProbe = null;
                originalRegionPairReachability = null;

                // Native building attacks call 196280 directly. They have no UnitMoveHere
                // frame or central planner; the qualifying mode call must hand F4930 its plan.
                foreach (var role in new[] { (eChimps.CHIMP_TYPE_MACEMAN, true), (eChimps.CHIMP_TYPE_ARAB_ASSASIN, true),
                    (eChimps.CHIMP_TYPE_ARCHER, false), (eChimps.CHIMP_TYPE_ENGINEER, false) })
                {
                    var attacker = new GameUnit { r_UnitChimp = role.Item1 };
                    Check(IsManualBuildingMelee(&attacker) == role.Item2,
                        "building preview moat capability also requires a native melee attack assignment");
                }
                activeMoveCommand = null;
                activeAttackCommand = new AttackCommandScope { Command = TribeAICommand.AttackBuilding };
                qualifiedAttackProbe = new PlanScope(1, 17, 10)
                {
                    PlayerId = 1,
                    AttackMovementQualified = true
                };
                anchorAvailable = true;
                try
                {
                    Check(!TryFindFastRequiredRoute(new PlanScope(1, 17, 10), false, true, out _),
                        "ordinary out-of-task route still defers to the native planner with Anchor active");
                    Check(TryFindFastRequiredRoute(qualifiedAttackProbe, false, true, out RouteProbeSummary wetAttack) &&
                        wetAttack.RouteDistance == 7 && wetAttack.FriendlyMoatTiles > 0,
                        "published building attack approach retains an exact wet route without an Anchor task");
                    qualifiedAttackProbe.FriendlyRouteQualified = true;
                }
                finally
                {
                    anchorAvailable = false;
                    ResetFastTraversalCaches();
                }
                *(byte**)(manager + PathManagerOutputBufferOffset) =
                    nativeUnitManager + NativeUnitPathBufferOffset + NativeUnitPathBufferStride;
                Check(GetCurrentUnitMoveFrame() == null && activePlan == null && pendingPlan == null,
                    "direct building attack starts outside a MoveHere frame");
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1) == 1,
                    "direct building attack authorizes friendly moat mode");
                Check(GetBuilderPlan(nativePathManager) == qualifiedAttackProbe &&
                    qualifiedAttackProbe.ModeObserved && qualifiedAttackProbe.RouteStartX == 10,
                    "direct building attack hands its qualified approach to the actual unit buffer");
                *moatPathMode = 1;
                int approachRegion = pathRegionGrid[GameTileManagerAPI.Instance.GetTileId(17, 10)];
                Check(approachRegion > 0 && AllowBuilderAfterFailedRegionSearch(nativePathManager,
                        1, approachRegion, 10, 10) == approachRegion,
                    "direct building attack permits its exact failed region query");
                Check(AllowBuilderAfterFailedRegionSearch(nativePathManager, 2, approachRegion, 10, 10) == 0 &&
                    AllowBuilderAfterFailedRegionSearch(nativePathManager, 1, approachRegion, 11, 10) == 0 &&
                    AllowBuilderAfterFailedRegionSearch(nativePathManager, 1, approachRegion + 1, 10, 10) == 0,
                    "other region queries cannot reuse the direct building attack plan");
                *(int*)(manager + PathManagerRouteVariantOffset) = 0;
                originalPathBuilder = (_, _, _) => 0;
                int attackLength = BuildPathWithCompletedMoatRouteVariant(nativePathManager, 1, 1);
                byte* attackBuffer = nativeUnitManager + NativeUnitPathBufferOffset + NativeUnitPathBufferStride;
                Check(attackLength == 7 && *moatPathMode == 1 && attackBuffer[0] == 0x22,
                    "direct building attack publishes a live audited seven-step moat path to the unit buffer");
                new Span<byte>(attackBuffer, NativeUnitPathBufferStride).Clear();
                *(int*)(manager + PathManagerOutputLengthOffset) = 0;
                *moatPathMode = 0;
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 2) == 0 &&
                    pendingPlan == null, "unqualified second attack member does not inherit the first plan");
                // The former native-record wet ladder handoff (WetLadderRoute) is gone: ladder chains are route graph
                // stages (WEG-05) published per UnitMoveHere frame; see FastRouteFieldTests.RouteGraph*.
                ushort finalRegion = pathRegionGrid[1018];
                units[1].r_SelectedConnectionRecordId = 0;
                units[1].r_SelectedConnectionRecordGlobalId = 0;
                originalRegionReachability = (_, _, _, _, _) => 0;
                pathRegionGrid[1018] = finalRegion;
                pendingPlan = null;
                *moatPathMode = 0;
                activeAttackCommand = null;
                qualifiedAttackProbe = null;

                // A completed friendly-moat endpoint is an immediate cheap exclusion proof.
                tileFlags[1010] = CompletedMoatTileFlag;
                activeMoveCommand = new MoveCommandScope { TargetX = 17, TargetY = 10 };
                for (int id = 1; id <= 27; id++)
                {
                    Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, id) == 1, "group member qualified");
                    Check(pendingPlan.UnitId == id, "group plan identity");
                    byte* path = nativeUnitManager + NativeUnitPathBufferOffset + id * NativeUnitPathBufferStride;
                    *(byte**)(manager + PathManagerOutputBufferOffset) = path;
                    Check(GetBuilderPlan(nativePathManager) == pendingPlan, "builder binds each actual buffer");
                    Check(TryCaptureUnitFallbackPathBuffer(nativePathManager, pendingPlan, units + id,
                        out byte* captured, out int length, out byte[] backup), "capture matching buffer");
                    path[0] = 123;
                    RestoreFallbackPathBuffer(nativePathManager, captured, backup, length);
                    Check(path[0] == 0, "rollback bytes");
                }
                Check(fastSimulationRouting.Pool.Builds == 1, "one new Fast field for ordinary group");
                Check(fastSimulationRouting.Pool.Hits >= 26, "remaining members reuse new Fast field");
                Check(weightedMoatRoutePlanner.SearchRuns == 0, "Fast does not enter weighted planner");

                activeAttackCommand = new AttackCommandScope();
                activeMoveCommand = new MoveCommandScope { TargetX = 17, TargetY = 10,
                    Required = activeAttackCommand.Required, RequiredCache = activeAttackCommand.RequiredCache };
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1) == 1,
                    "first nested attack move qualifies required route");
                activeMoveCommand = new MoveCommandScope { TargetX = 17, TargetY = 10,
                    Required = activeAttackCommand.Required, RequiredCache = activeAttackCommand.RequiredCache };
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 2) == 1,
                    "second nested attack move reuses command-bound route decision");
                Check(fastSimulationRouting.Pool.Builds == 1 && fastSimulationRouting.Pool.Hits >= 28,
                    "nested exact attack moves share the same new Fast field");
                activeAttackCommand = null;
                tileFlags[1010] = OrdinaryWalkableTileFlag;
                MarkFastTopologyAll();

                var trackerSample = new RequiredRouteMetrics();
                for (int id = 1; id <= 680; id++)
                    Check(trackerSample.TryTrackUnit(id) == (id <= 8), "required tracker sample limit");
                Check(trackerSample.TryTrackUnit(1), "selected tracker can refresh");
                Check(trackerSample.TrackersStarted == 8 && trackerSample.TrackersSuppressed == 672,
                    "680-unit command starts exactly eight follow-tick trackers");

                tileFlags[1013] = OrdinaryWalkableTileFlag;
                MarkFastTopologyAll();
                placementRevision++; MarkFastTopologyAll();
                activeMoveCommand = new MoveCommandScope { TargetX = 17, TargetY = 10 };
                long distinctRegionRunsBefore = weightedMoatRoutePlanner.SearchRuns;
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1) == 0,
                    "unknown fast-mode ground connection stays entirely with vanilla");
                Check(weightedMoatRoutePlanner.SearchRuns == distinctRegionRunsBefore &&
                    fastSimulationRouting.Pool.Builds == 2,
                    "ambiguous ground answer uses one shared unweighted ground field");
                for (int x = 13; x <= 18; x++) pathRegionGrid[1000 + x] = 1;
                placementRevision++; MarkFastTopologyAll();
                activeMoveCommand = new MoveCommandScope { TargetX = 17, TargetY = 10 };
                long samePclRunsBefore = weightedMoatRoutePlanner.SearchRuns;
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1) == 0,
                    "same positive PCL region stays entirely with vanilla");
                Check(weightedMoatRoutePlanner.SearchRuns == samePclRunsBefore &&
                    fastSimulationRouting.Pool.Builds == 2,
                    "ground proof reuses the common field without a new search");
                Check(activeMoveCommand.Options.RequiredOnly, "command captures required-only mode");
                for (int x = 13; x <= 18; x++) pathRegionGrid[1000 + x] = 2;
                tileFlags[1013] = CompletedMoatTileFlag;
                placementRevision++; MarkFastTopologyAll();
                cursorTopologies[1] = new CursorTopology
                {
                    Ready = true,
                    Epoch = mapEpoch,
                    RegionGeneration = 0
                };
                activeMoveCommand = new MoveCommandScope { TargetX = 17, TargetY = 10 };
                Check(!TryCaptureUnitFallbackPathBuffer(nativePathManager, new PlanScope(1,17,10), units+1,
                    out _, out _, out _), "foreign buffer rejected");
                *(int*)(manager+8) = 11;
                Check(!TryCaptureUnitFallbackPathBuffer(nativePathManager, pendingPlan, units+27,
                    out _, out _, out _), "wrong actual start rejected");
                *(int*)(manager+8) = 10;
                Check(!TryCaptureUnitFallbackPathBuffer(nativePathManager, new PlanScope(27,18,10), units+27,
                    out _, out _, out _), "wrong target rejected");
                units[2].Digger = false;
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,2) == 0, "mixed group capability");
                units[2].Digger = true;
                activePlan = new PlanScope(1,17,10) { FriendlyRouteQualified = true };
                EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,2);
                Check(activePlan.UnitId == 1 && pendingPlan.UnitId == 2, "outer context preserved");
                *(byte**)(manager+PathManagerOutputBufferOffset) = nativeUnitManager + NativeUnitPathBufferOffset + 2*1000;
                Check(GetBuilderPlan(nativePathManager).UnitId == 2, "nested buffer selects pending unit");
                activePlan = new PlanScope(2,18,10);
                EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,2);
                Check(activePlan.UnitId == 2 && activePlan.TargetX == 18 && pendingPlan.TargetX == 18,
                    "central planner formation target retained");
                activePlan = new PlanScope(1,17,10) { FriendlyRouteQualified = true };
                pendingPlan = new PlanScope(2,18,10) { FriendlyRouteQualified = true, MoatWorkMovement = true };
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,2) == 1 &&
                    pendingPlan.MoatWorkMovement && pendingPlan.TargetX == 18 && activePlan.UnitId == 1,
                    "nested work handoff survives unrelated outer plan");
                pendingPlan = new PlanScope(2,18,10) { FriendlyRouteQualified = true };
                activePlan = null;
                activeMoveCommand = new MoveCommandScope { TargetX = 11, TargetY = 10 };
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,2) == 0, "new ground target rejects old qualification");
                int searched = activeMoveCommand.TargetedRouteSearches;
                Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,3) == 0, "negative decision reused");
                Check(activeMoveCommand.TargetedRouteSearches == searched, "negative cache avoids new search");
                activeMoveCommand = null; pendingPlan = null;

                captureWeighted=true;
                TestUnitMovePipeline(manager, units);
                captureWeighted=false;

                DigWorkFallbackTests();
                MoatWorkSelectionScope NewScope() => new MoatWorkSelectionScope(mapEpoch, (IntPtr)1, 1, 1, 2, 10, 10, 1010, 1);
                var work = NewScope();
                for (int repeat = 0; repeat < 20; repeat++)
                for (int x = 14; x <= 18; x++)
                    Check(TryGetMoatWorkRoute(work,x,10,out _), "friendly work candidate reachable");
                Check(work.SearchBuilds == 1 && work.EndpointCacheHits == 95, "one graph for many fill candidates");
                Check(!TryGetMoatWorkRoute(work,9,10,out _), "unreachable endpoint");
                int builds = work.SearchBuilds;
                Check(!TryGetMoatWorkRoute(work,9,10,out _), "negative endpoint cache");
                Check(work.SearchBuilds == builds, "negative endpoint does not rebuild");
                Check(!cacheIncludesEnemyRoutes, "work map excludes enemy diagnostic graph");
                // Terrain changes between selections, with unchanged player/start/tick.
                tileFlags[1013] = 0x8000;
                Check(!TryGetMoatWorkRoute(NewScope(),17,10,out var ground) && ground.ReachedWithoutMoat,
                    "new selection sees filled moat as ground");
                tileFlags[1013] = CompletedMoatTileFlag; enemyTiles.Add(1013);
                Check(!TryGetMoatWorkRoute(NewScope(),17,10,out var enemy) && !enemy.ReachedWithMoat,
                    "enemy moat cannot be work traversal");
                EnsureReachabilityMap(1,10,10,includeEnemyRoutes:true);
                Check(GetCachedRouteSummaryForTarget(17,10).EnemyOnlyReachable, "explicit enemy cursor diagnostic");
                enemyTiles.Clear();
                var handoff = NewScope();
                Check(TryGetMoatWorkRoute(handoff,17,10,out _), "fresh handoff");
                var approach = new MoatWorkApproach(1,2017,17,10,1017,0,default);
                rows[11 * 3] = 2000;
                byte* handoffRecords = (byte*)Alloc(MoatRecordCountOffset + 16);
                *(int*)(handoffRecords + MoatRecordCountOffset) = 2;
                *(int*)(handoffRecords + MoatRecordArrayOffset + MoatRecordSize) = 2017;
                *(short*)(handoffRecords + MoatRecordArrayOffset + MoatRecordSize + 4) = 17;
                *(short*)(handoffRecords + MoatRecordArrayOffset + MoatRecordSize + 6) = 11;
                var pending = new PendingFillMoatApproach(mapEpoch,(IntPtr)handoffRecords,1,1,1,10,10,approach,true)
                    { SearchScope = handoff };
                Check(ValidatePendingFillApproach(pending), "selected approach valid");
                occupied = true;
                Check(!ValidatePendingFillApproach(pending), "occupancy rechecked despite positive cache");
                occupied = false;
                Check(ValidatePendingFillApproach(pending), "released occupancy permits handoff");
                tick++;
                Check(!TryGetMoatWorkRoute(handoff,17,10,out _), "expired handoff rejected");
                Check(!ValidatePendingFillApproach(pending), "expired fill handoff rejected");
                rows[11 * 3] = NativeTileCount;
                Check(TryGetMoatWorkRoute(NewScope(),17,10,out _), "new tick selection recomputes");
                units[1].r_CurrentTilePositionX = 13;
                var moatStart = new MoatWorkSelectionScope(mapEpoch,(IntPtr)1,1,1,2,13,10,1013,2);
                Check(TryGetMoatWorkRoute(moatStart,17,10,out _), "start on friendly moat");
                units[1].r_CurrentTilePositionX = 10;

                // The new fallback never calls the native flood a second time.
                activeMoveCommand = new MoveCommandScope { TargetX = 17, TargetY = 10 };
                pendingPlan = new PlanScope(1,17,10) { FriendlyRouteQualified = true, ModeObserved = true };
                byte* retryPath = nativeUnitManager + NativeUnitPathBufferOffset + 1000;
                *(byte**)(manager+PathManagerOutputBufferOffset) = retryPath;
                for (int scenario = 0; scenario < 3; scenario++)
                {
                    int calls = 0;
                    throwAudit = scenario == 1;
                    injectOwnerFailure = scenario == 2;
                    retryPath[0] = 3;
                    *(int*)(manager+PathManagerOutputLengthOffset) = 0;
                    *(int*)(manager+PathManagerRouteVariantOffset) = 1;
                    *moatPathMode = 1;
                    originalPathBuilder = (m,c,p) => {
                        calls++;
                        if (scenario == 0) enemyTiles.Add(1013);
                        return 0;
                    };
                    weightedMoatRoutePlanner.SetSearchSession(new object(), 1, mapEpoch, tick);
                    Check(BuildPathWithCompletedMoatRouteVariantCore(nativePathManager,1,1) == 0, "failed publication returns failure");
                    Check(calls == 1, "one vanilla call and no duplicate native flood");
                    Check(retryPath[0] == 3 && *(int*)(manager+PathManagerOutputLengthOffset) == 0,
                        "transaction restores buffer and length");
                    Check(*(int*)(manager+PathManagerRouteVariantOffset) == 1 && *moatPathMode == 1,
                        "transaction restores route variant and moat mode");
                    enemyTiles.Clear(); throwAudit = injectOwnerFailure = false;
                }
                int positiveCalls = 0;
                originalPathBuilder = (m,c,p) => {
                    positiveCalls++;
                    for (int i=0;i<4;i++) retryPath[i]=0x22;
                    *(int*)(manager+PathManagerOutputLengthOffset)=7;
                    return 7;
                };
                Check(BuildPathWithCompletedMoatRouteVariantCore(nativePathManager,1,1) == 7 && positiveCalls == 1,
                    "valid positive vanilla builder runs exactly once");                injectOwnerFailure = true;
                bool searchThrew = false;
                try { TryGetMoatWorkRoute(NewScope(),17,10,out _); }
                catch { searchThrew = true; }
                Check(searchThrew && cacheMapEpoch == -1, "incomplete graph is never published");
                injectOwnerFailure = false;
                Check(TryGetMoatWorkRoute(NewScope(),17,10,out _), "search recovers after lookup failure");
                CursorAdapterTests();
                FillSelectionTests();
                PlacementTests();
                AnchorIntegrationTests();
                FillFormationTests();
                BuildingCandidateTests();
                ManualMoatRetriesAfterLiveEdgeChange(rows, masks, units + 1);
            }
            finally { foreach (var p in allocations) NativeMemory.Free((void*)p); }
        }

        private void ManualMoatRetriesAfterLiveEdgeChange(int* rows, byte* masks, GameUnit* unit)
        {
            // A shortest straight route crosses row 10's moat. Row 11 provides a
            // longer approach to the same moat if the live straight edge closes.
            rows[10 * 3] = 1000;
            rows[11 * 3] = 1800;
            for (int x = 10; x <= 17; x++)
            {
                tileFlags[1000 + x] = OrdinaryWalkableTileFlag;
                nativeHeightLayer[1000 + x] = 0;
                nativeBuildingLayer[1000 + x] = 0;
                masks[1000 + x] = 0x44;
            }
            tileFlags[1013] = CompletedMoatTileFlag;
            masks[1017] |= 1 << 4;
            for (int x = 15; x <= 17; x++)
            {
                tileFlags[1800 + x] = OrdinaryWalkableTileFlag;
                nativeHeightLayer[1800 + x] = 0;
                nativeBuildingLayer[1800 + x] = 0;
                masks[1800 + x] = 1 << 6;
            }
            masks[1815] = 1 << 0;
            unit->r_CurrentTilePositionX = 17;
            unit->r_CurrentTilePositionY = 10;
            unit->r_MovementSubstep = 8;
            unit->r_PathPlanStateBitFlags = 0;
            weightedMoatRoutePlanner.AllowAdditionalMoatEntry = () => true;
            weightedMoatRoutePlanner.SetSearchSession(null, -1, mapEpoch, tick);
            enemyTiles.Clear();
            enemyTiles.Add(1013);
            enemyPlayerId = 2;
            for (int repeat = 0; repeat < 5; repeat++)
            {
                Check(weightedMoatRoutePlanner.GetMoatRelationship(1, 1013) == CompletedMoatRelationship.Friendly &&
                    weightedMoatRoutePlanner.GetMoatRelationship(2, 1013) == CompletedMoatRelationship.Enemy &&
                    weightedMoatRoutePlanner.GetMoatRelationship(3, 1013) == CompletedMoatRelationship.Friendly,
                    "evaluating the same completed moat alternately for allies and enemies uses the current player");
            }
            Check(weightedMoatRoutePlanner.classifiedCount == 1, "player changes track a classified tile for reset only once");
            weightedMoatRoutePlanner.ResetClassifications();
            Check(weightedMoatRoutePlanner.GetMoatRelationship(2, 1013) == CompletedMoatRelationship.Enemy &&
                weightedMoatRoutePlanner.GetMoatRelationship(1, 1013) == CompletedMoatRelationship.Friendly,
                "the cache also works when an enemy reads the moat first after reset");
            weightedMoatRoutePlanner.ResetClassifications();
            Check(TryProbeFastCursorRoute(1, 1017, 1010, RouteSurfaceClass.Any, out RouteProbeSummary cold, allowWetWitness: true) &&
                cold.ReachedWithMoat && cold.RouteDistance == 7,
                "the first cursor query certifies the short allied-moat route");
            Check(!TryProbeShortManualMoatRoute(2, unit, 10, 10),
                "the short witness does not authorize an enemy moat");
            FastRoutePool cursorPool = GetFastRouting(true).Pool;
            for (int target = 8011; target <= 8013; target++)
                using (cursorPool.Acquire(new FastFieldKey(1, target, true))) { }
            // Three cursor fields (the former reserved ladder-entrance field now serves route graph keys).
            Check(cursorPool.BufferBytes == 3L * MapWidth * MapWidth * 9,
                "cursor lookups use at most three fields even across three targets");
            enemyTiles.Clear();
            enemyPlayerId = 0;
            fastSimulationRouting = null;
            cursorTopologies.Clear();

            var warm = new PlanScope(1, 10, 10) { PlayerId = 1 };
            bool refreshed = false;
            int budget = 1;
            Check(ClassifyManualMoatRoute(warm, unit, ref budget, ref refreshed) == ManualRegionAdmission.Reachable &&
                warm.QualifiedRoute.Route.DirectionCount == 7 && warm.QualifiedRoute.Summary.MoatEdges > 0,
                "manual movement can publish a verified short route when the shared reverse field is cold");
            refreshed = false;
            budget = 1000;
            Check(ClassifyManualMoatRoute(warm, unit, ref budget, ref refreshed) == ManualRegionAdmission.Reachable &&
                warm.QualifiedRoute.Route.DirectionCount == 7, "manual moat fixture caches the straight route");

            masks[1016] &= 0xBF; // No notification: reproduce the live audit discovering the stale edge.
            var repaired = new PlanScope(1, 10, 10) { PlayerId = 1 };
            refreshed = false;
            budget = 1000;
            Check(ClassifyManualMoatRoute(repaired, unit, ref budget, ref refreshed) == ManualRegionAdmission.Reachable &&
                repaired.QualifiedRoute.Route.DirectionCount == 9 && repaired.QualifiedRoute.Summary.MoatEdges > 0,
                "the same command repairs its stale Fast edge and takes the still-legal detour through the moat");

            // GRP-01: a member far from the target is decided by the shared field, not by its own budget.
            // An open row next to the target puts 24 nodes into earlier reverse-BFS layers than the start
            // (route 9); a member budget of 15 covers its own work (lookup + route) but not that area. The
            // former rank charge left it undecided on a cold field and admitted it only on a warm one.
            rows[9 * 3] = 2600;
            for (int x = 0; x <= 40; x++)
            {
                tileFlags[2600 + x] = OrdinaryWalkableTileFlag;
                nativeHeightLayer[2600 + x] = 0;
                nativeBuildingLayer[2600 + x] = 0;
                masks[2600 + x] = (byte)(x == 0 ? 0x04 : x == 40 ? 0x40 : 0x44);
            }
            masks[2610] |= 1 << 4;
            for (int order = 0; order < 2; order++)
            {
                if (order == 0) fastSimulationRouting = null; // cold field first, then the warm field
                var far = new PlanScope(1, 10, 10) { PlayerId = 1 };
                refreshed = false;
                budget = 15;
                Check(ClassifyManualMoatRoute(far, unit, ref budget, ref refreshed) == ManualRegionAdmission.Reachable &&
                    far.QualifiedRoute.Route.DirectionCount == 9 && budget == 15 - 1 - 9,
                    "a far moat member is admitted with only its own work charged, on a cold and a warm field alike");
            }
            // G18: a slot extends the admitted route by a dry suffix; the whole route is audited live.
            masks[1010] |= 1 << 0;
            var admitted = new PlanScope(1, 10, 10) { PlayerId = 1, UnitGlobalId = unit->r_GlobalId, IdentityBound = true };
            refreshed = false;
            budget = 1000;
            Check(ClassifyManualMoatRoute(admitted, unit, ref budget, ref refreshed) == ManualRegionAdmission.Reachable &&
                TryExtendManualMoatRoute(admitted, unit, 11, 9, new byte[] { 0, 2 }, out PlanScope slot) &&
                slot.TargetX == 11 && slot.TargetY == 9 && slot.QualifiedRoute.Route.DirectionCount == 11 &&
                slot.QualifiedRoute.Summary.MoatEdges > 0 && GetReusableQualifiedRoute(slot, unit) != null &&
                GetReusableQualifiedRoute(admitted, unit) != null,
                "a slot route is the admitted route plus its suffix and keeps the clicked-tile route");
            Check(!TryExtendManualMoatRoute(admitted, unit, 10, 11, new byte[] { 4 }, out _) && // no south bit at (10,10)
                !TryExtendManualMoatRoute(admitted, unit, 11, 9, new byte[] { 0 }, out _),
                "a suffix edge the live audit rejects or a suffix ending elsewhere gives no slot route");
            masks[1010] &= unchecked((byte)~(1 << 0));
            rows[9 * 3] = NativeTileCount;
            fastSimulationRouting = null;
        }

        private void TestUnitMovePipeline(byte* manager, GameUnit* units)
        {
            byte* Buffer(int id) => nativeUnitManager + NativeUnitPathBufferOffset + id * NativeUnitPathBufferStride;
            void SetBuilder(int id, int x, int start = 10)
            {
                *(byte**)(manager + PathManagerOutputBufferOffset) = Buffer(id);
                *(int*)(manager + PathManagerOutputLengthOffset) = 0;
                *(int*)(manager + PathManagerRouteVariantOffset) = 1;
                *(int*)(manager + 8) = start; *(int*)(manager + 12) = 10;
                *(int*)(manager + 16) = x; *(int*)(manager + 20) = 10;
            }
            UnitMoveHereEventArgs Pre(int id, int x, int unknown = 0)
            {
                var args = new UnitMoveHereEventArgs(EventHookPhase.Pre, id, x, 10, unknown);
                ObserveUnitMoveOrder(args);
                return args;
            }
            void Post(int id, int x, long result = 1, int unknown = 0) =>
                ObserveUnitMoveOrder(new UnitMoveHereEventArgs(EventHookPhase.Post, id, x, 10, unknown) { ReturnValue = result });
            void NewCommand(int x = 17)
            {
                ClearUnitMoveFrames();
                activePlan = pendingPlan = null;
                activeMoveCommand = new MoveCommandScope {
                    TargetX = x, TargetY = 10, MoatRelevant = true };
                activeMoveCommand.ActiveUnitIdsAtDispatch=System.Linq.Enumerable.Range(1,120).ToArray();
                cursorTopologies[1] = new CursorTopology
                {
                    Ready = true,
                    Epoch = mapEpoch,
                    RegionGeneration = 0
                };
            }
            int nativeCalls = 0;
            originalPathBuilder = (m, c, p) =>
            {
                nativeCalls++;
                if (*moatPathMode == 0) return 0;
                int length = *(int*)(manager + 16) - *(int*)(manager + 8);
                byte* output = *(byte**)(manager + PathManagerOutputBufferOffset);
                for (int i = 0; i < (length + 1) / 2; i++) output[i] = 0x22;
                *(int*)(manager + PathManagerOutputLengthOffset) = length;
                return length;
            };
            // Actual sequence: group context -> per-unit Pre (formation target) ->
            // native mode callback -> unit buffer/target binding -> builder -> Post.
            originalPathReconstruction = m => originalPathBuilder(m, 1, 1);
            foreach (int count in new[] { 1, 5, 20, 27, 29, 120, 680, 1000 })
            foreach (bool formation in new[] { false, true })
            {
                NewCommand();
                activeMoveCommand.ActiveUnitIdsAtDispatch=Enumerable.Range(1,count).ToArray();
                for (int id = 1; id <= count; id++)
                {
                    int target = formation ? 14 + id % 5 : 17;
                    Pre(id, target);
                    *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, id);
                    Check(*moatPathMode == 0, "fast defers at the native mode event");
                    Check(AllowBuilderAfterFailedRegionSearch(nativePathManager, 1, 2, 10, 10) == 0,
                        "fast leaves the region gate native until a proven failure");
                    SetBuilder(id, target);
                    movementTargetAvailability[10 * MapWidth + target] = 1;
                    GetNativeMovementStart(units + id, out int recoveryStartX, out int recoveryStartY);
                    Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager,id,recoveryStartX,recoveryStartY,target,10)==1,
                        $"fast qualifies only at the validated pre-builder failure ({unitMoveFrame?.RecoveryRejection})");
                    PlanScope request = unitMoveFrame.Plan;
                    Check(request.UnitId == id && request.TargetX == target && activeMoveCommand.TargetX == 17,
                        "request identity is separate from click target");
                    int before = nativeCalls;
                    int result = id%2==0
                        ? BuildReconstructedUnitPath(nativePathManager)
                        : BuildPathWithCompletedMoatRouteVariant(nativePathManager, 1, 1);
                    Check(result == target - 10 && nativeCalls == before,
                        "ready Fast route publishes without another native flood");
                    Check(TryAuditFallbackPath(nativePathManager, Buffer(id), result, request, units + id, out _),
                        "published path bytes pass actual owner and endpoint audit");
                    Check(*moatPathMode == 1 && *(int*)(manager + PathManagerRouteVariantOffset) == 0,
                        "published moat route sets native consumer mode and normal route variant");
                    Post(id, target, 1);
                    Check(unitMoveFrame == null && pendingPlan == null && activePlan == null,
                        "unit Post leaves no plan for next group member");
                }
                Check(activeMoveCommand.UnitMoveCalls == count && activeMoveCommand.UnitMoveCompleted == count &&
                    activeMoveCommand.UnitMovePositive == count && activeMoveCommand.BuilderCalls == count &&
                    activeMoveCommand.FallbackContractRejections == 0, "all eligible formation members accounted for");
                Check(activeMoveCommand.WeightedDecisions == 0 && activeMoveCommand.WeightedPublished == 0,
                    "required-only group performs no weighted decisions or publications");
                Check(fastSimulationRouting.Pool.Hits > 0 &&
                    fastSimulationRouting.Pool.BufferBytes + (fastCandidateField?.BufferBytes ?? 0) <= 64L * 1024 * 1024,
                    "Fast groups reuse bounded fields");
            }

            NewCommand();
            Pre(1, 17);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            PlanScope outer = unitMoveFrame.Plan;
            Pre(2, 18);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 2);
            SetBuilder(2, 16);
            PlanScope intermediate = GetBuilderPlan(nativePathManager);
            Check(intermediate.UnitId == 2 && intermediate.TargetX == 16 && intermediate.ExactRouteEndpoints &&
                intermediate.FriendlyRouteQualified && unitMoveFrame.Plan.TargetX == 18,
                "native intermediate endpoint separately qualified without rewriting request");
            int intermediateResult = BuildPathWithCompletedMoatRouteVariantCore(nativePathManager, 1, 1);
            Check(intermediateResult == 6, "intermediate fallback published");
            Post(2, 18);
            Check(ReferenceEquals(unitMoveFrame.Plan, outer), "different-unit nested call restores parent plan");
            Pre(1, 18);
            EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            Check(!ReferenceEquals(unitMoveFrame.Plan, outer), "same-unit nested invocation owns new plan");
            Post(1, 18);
            Check(ReferenceEquals(unitMoveFrame.Plan, outer), "same-unit nested call restores parent");
            SetBuilder(2, 17);
            activePlan = new PlanScope(2, 17, 10) { FriendlyRouteQualified = true };
            Check(GetBuilderPlan(nativePathManager, true) == null, "foreign buffer rejected even if an older plan matches it");
            activePlan = null;
            SetBuilder(1, 17, 11);
            Check(GetBuilderPlan(nativePathManager, true) == null, "incorrect actual start rejected");
            SetBuilder(1, 800);
            Check(GetBuilderPlan(nativePathManager, true) == null, "invalid builder target rejected");
            SetBuilder(1, 17);
            *(int*)(manager + PathManagerOutputLengthOffset) = 2001;
            Check(!TryCaptureUnitFallbackPathBuffer(nativePathManager, outer, units + 1, out _, out _, out _),
                "invalid output length rejected before retry, not before native initialization");
            Check(DescribeFallbackContractFailure(nativePathManager, outer, units + 1) == "length",
                "length rejection has specific diagnostic reason");
            SetBuilder(1, 17);
            Check(!TryCaptureUnitFallbackPathBuffer(nativePathManager, outer, units + 2, out _, out _, out _),
                "foreign unit struct rejected even with matching coordinates");
            Post(1, 17);

            NewCommand();
            var changed = Pre(1, 17);
            changed.UnitId = 2; changed.TileX = 18; changed.Unknown = 1;
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 2);
            Check(unitMoveFrame.Plan.UnitId == 2 && unitMoveFrame.Plan.TargetX == 18,
                "later subscriber changes read before native mode");
            // Unknown=1 uses a different native builder; there need not be an F4930 callback.
            Post(1, 17, 1);
            Check(unitMoveFrame == null && activeMoveCommand.UnitMoveWithoutBuilder == 1,
                "Post with original args closes changed request without observed F4930");
            Pre(2, 18); // Simulate an earlier subscriber changing Pre before our observer.
            Post(1, 17);
            Check(unitMoveFrame == null, "earlier subscriber mutation still closes via synchronous LIFO");

            Pre(1, 17);
            var parentFrame = unitMoveFrame;
            Pre(2, 18); // Child input was originally (1,17), changed before our observer.
            Post(1, 17);
            Check(ReferenceEquals(unitMoveFrame, parentFrame),
                "mutated child's original Post args cannot accidentally close identical parent input");
            Post(1, 17);

            Pre(1, 17);
            EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            outer = unitMoveFrame.Plan;
            var skipped = Pre(1, 18);
            skipped.SkipOriginalFunction = true;
            Check(ReferenceEquals(GetCurrentUnitMoveFrame().Plan, outer), "skipped nested original restores parent before reuse");
            Post(1, 17);
            skipped = Pre(2, 18);
            skipped.SkipOriginalFunction = true;
            Pre(3, 17);
            Check(unitMoveFrame.Parent == null, "next Pre prunes skipped original with no Post");
            Post(3, 17, 0);
            Check(unitMoveFrame == null, "native early failure without builder closes scope");
            Pre(1, 17);
            tick++;
            Check(GetCurrentUnitMoveFrame() == null, "missing Post cannot survive tick change");
            Pre(1, 17);
            mapEpoch++;
            Check(GetCurrentUnitMoveFrame() == null, "missing Post cannot survive map change");
            Pre(1, 17);
            activeMoveCommand = new MoveCommandScope { TargetX = 18, TargetY = 10 };
            Check(GetCurrentUnitMoveFrame() == null, "missing Post cannot survive command replacement");
            Pre(1, 17);
            ClearUnitMoveFrames();
            Check(unitMoveFrame == null, "command end clears incomplete invocation");

            NewCommand();
            units[1].r_PathPlanStateBitFlags = 2;
            units[1].r_NextTilePositionX2 = 11;
            Pre(1, 17);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            SetBuilder(1, 17, 11);
            Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager, 1, 11, 10, 17, 10) == 1,
                "moving unit qualifies only after the native failure");
            Check(unitMoveFrame.Plan.RouteStartX == 11 && BuildPathWithCompletedMoatRouteVariantCore(nativePathManager, 1, 1) == 6,
                "moving unit qualifies and publishes from native next tile");
            Post(1, 17);
            units[1].r_PathPlanStateBitFlags = 0; units[1].r_NextTilePositionX2 = 10;
            units[1].r_CurrentTilePositionX = 13;
            originalUnitStandingOnCompletedMoat = (p, id) => id == 1 ? 1 : 0;
            Pre(1, 17);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            SetBuilder(1, 17, 13);
            Check(unitMoveFrame.Plan.RouteStartX == 13 && BuildPathWithCompletedMoatRouteVariantCore(nativePathManager, 1, 1) == 4,
                "start on friendly moat preserves native positive builder");
            Post(1, 17);
            units[1].r_CurrentTilePositionX = 10;
            originalUnitStandingOnCompletedMoat = (p, id) => 0;

            NewCommand();
            Pre(1, 17);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            SetBuilder(1, 12);
            int callsBeforeGround = nativeCalls;
            Check(BuildPathWithCompletedMoatRouteVariantCore(nativePathManager, 1, 1) == 0 && nativeCalls == callsBeforeGround + 1,
                "ground intermediate uses vanilla mode with no moat retry");
            SetBuilder(1, 19);
            Check(!GetBuilderPlan(nativePathManager).FriendlyRouteQualified, "unreachable intermediate is not authorized");
            tileFlags[1018] = CompletedMoatTileFlag; enemyTiles.Add(1018);
            SetBuilder(1, 18);
            Check(!GetBuilderPlan(nativePathManager).FriendlyRouteQualified &&
                BuildPathWithCompletedMoatRouteVariantCore(nativePathManager, 1, 1) == 0,
                "enemy intermediate cannot inherit friendly request authorization");
            enemyTiles.Remove(1018); tileFlags[1018] = 0x8000;
            Post(1, 17);

            // Audit hostile path bytes even if a previous command cached a friendly decision.
            SetBuilder(1, 17);
            for (int i = 0; i < 4; i++) Buffer(1)[i] = 0x22;
            *(int*)(manager + PathManagerOutputLengthOffset) = 7;
            enemyTiles.Add(1013);
            Check(!TryAuditFallbackPath(nativePathManager, Buffer(1), 7, new PlanScope(1, 17, 10), units + 1, out _),
                "actual audit rejects enemy crossing despite valid direction bytes");
            Check(!TryAuditFallbackPath(nativePathManager, Buffer(1), 7, new PlanScope(1, 17, 10), units + 1, out _, edgesAudited: true),
                "an anchor-audited route skips the owner check, not only the edge check");
            enemyPlayerId = 1;
            SetBuilder(2, 17);
            for (int i = 0; i < 4; i++) Buffer(2)[i] = 0x22;
            *(int*)(manager + PathManagerOutputLengthOffset) = 7;
            units[2].r_ControllableForPlayerId = 2;
            Check(TryAuditFallbackPath(nativePathManager, Buffer(2), 7, new PlanScope(2, 17, 10), units + 2, out _),
                "audit recomputes cached enemy classifications for another player");
            units[2].r_ControllableForPlayerId = 1; enemyPlayerId = 0;
            SetBuilder(1, 17);
            *(int*)(manager + PathManagerOutputLengthOffset) = 7;
            enemyTiles.Clear();
            tileFlags[1016] = CompletedMoatTileFlag; enemyTiles.Add(1016);
            var fillContact = new PlanScope(1, 17, 10) { PlayerId = 1, MoatWorkMovement = true, MoatWorkTargetTileId = 1016 };
            units[1].r_AI_LastIssuedTribeCommand = (int)TribeAICommand.Unknown7;
            bool fillAllowed = TryAuditFallbackPath(nativePathManager, Buffer(1), 7, fillContact, units + 1, out string fillAudit);
            Check(fillAllowed, "native terminal Fill contact remains permitted: " + fillAudit);
            Check(!TryAuditFallbackPath(nativePathManager, Buffer(1), 7, new PlanScope(1, 17, 10), units + 1, out _),
                "terminal enemy contact never authorizes ordinary movement");
            enemyTiles.Clear(); tileFlags[1016] = 0x8000;
            units[1].r_AI_LastIssuedTribeCommand = 0;

            NewCommand();
            var workSource = new PlanScope(1, 17, 10) {
                MoatWorkMovement = true, MoatWorkTargetTileId = 2017, FriendlyRouteQualified = true,
                MoatWorkSearch = new MoatWorkSelectionScope(mapEpoch, (IntPtr)1, 1, 1, 2, 10, 10, 1010, 1)
            };
            pendingPlan = workSource;
            activePlan = new PlanScope(2, 18, 10) { FriendlyRouteQualified = true };
            Pre(1, 17);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            Check(unitMoveFrame.Plan.MoatWorkMovement && unitMoveFrame.Plan.MoatWorkTargetTileId == 2017 &&
                ReferenceEquals(unitMoveFrame.Plan.MoatWorkSearch, workSource.MoatWorkSearch),
                "matching work handoff retains work identity and shared selection graph");
            SetBuilder(1, 17);
            Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager, 1, 10, 10, 17, 10) == 1,
                "work handoff is recovered after the native failure");
            Check(BuildPathWithCompletedMoatRouteVariant(nativePathManager, 1, 1) == 7 && pendingPlan == null,
                "actual wrapper consumes copied work handoff after builder");
            Post(1, 17);
            Check(activePlan.UnitId == 2 && workSource.TargetX == 17, "work call preserves unrelated outer context");
            NewCommand(); pendingPlan=workSource; activePlan=null;
            Pre(2,17);
            *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,2);
            Check(unitMoveFrame.InheritedPlan==null && !unitMoveFrame.Plan.MoatWorkMovement,
                "foreign pending work context is not bound as a handoff");
            SetBuilder(2,17);
            BuildPathWithCompletedMoatRouteVariant(nativePathManager,1,1);
            Check(ReferenceEquals(pendingPlan,workSource),"foreign unit cannot consume another worker's pending handoff");
            Post(2,17);
            NewCommand();
            activePlan = new PlanScope(1, 17, 10) { AttackMovementQualified = true, PostCombatRepath = true };
            Pre(1, 17);
            EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            Check(unitMoveFrame.Plan.AttackMovementQualified && unitMoveFrame.Plan.PostCombatRepath,
                "matching attack and post-combat context flags survive event binding");
            Post(1, 17);
            Pre(1, 18);
            EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            Check(!unitMoveFrame.Plan.AttackMovementQualified, "different request target cannot inherit old attack context");
            Post(1, 18);

            NewCommand();
            activeMoveCommand.MoatRelevant = false;
            Pre(1, 17);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement(
                (IntPtr)nativeUnitManager, 1);
            long fastRecruitRuns = weightedMoatRoutePlanner.SearchRuns;
            Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager, 1,
                10, 10, 17, 10) == 1 &&
                weightedMoatRoutePlanner.SearchRuns == fastRecruitRuns,
                "internal scoped move uses the new unweighted Fast field");
            Post(1, 17, 0);

            NewCommand(); activeMoveCommand = null;
            Pre(1, 17);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 1);
            SetBuilder(1, 12);
            long unboundSearchRuns = weightedMoatRoutePlanner.SearchRuns;
            Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager, 1, 10, 10, 17, 10) == 1 &&
                weightedMoatRoutePlanner.SearchRuns == unboundSearchRuns,
                "later native unit move uses its bound frame without expiring authority");
            int beforeStandalone = nativeCalls;
            Check(BuildPathWithCompletedMoatRouteVariant(nativePathManager, 1, 1) == 0 && nativeCalls == beforeStandalone + 1,
                "standalone intermediate also restores vanilla mode without group context");
            Post(1, 17);

            // Cheap native PCL admission is a hint, never an endpoint reachability proof.
            NewCommand();
            int pclCalls = 0;
            *(int*)(manager+0xC0)=41; *(int*)(manager+0xC4)=42; *(int*)(manager+0x98)=43;
            originalRegionPairReachability = (p,player,source,target,mode) => {
                pclCalls++; *(int*)(manager+0xC0)=91; *(int*)(manager+0xC4)=92; *(int*)(manager+0x98)=0;
                return target;
            };
            for (int id=1;id<=2;id++)
            {
                Pre(id,17);
                *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,id);
                Check(*moatPathMode==0 && !unitMoveFrame.Plan.NativeGroundPrecheck,
                    "fast defers directly to vanilla without duplicating E2610");
                Check(*(int*)(manager+0xC0)==41 && *(int*)(manager+0xC4)==42 && *(int*)(manager+0x98)==43,
                    "fast leaves every native PCL scratch value untouched");
                SetBuilder(id,17);
                Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager,id,10,10,17,10)==1,
                    "native failure performs the late moat qualification");
                Check(BuildPathWithCompletedMoatRouteVariant(nativePathManager,1,1)==7,
                    "failed vanilla path still receives exact late moat qualification");
                Post(id,17);
            }
            Check(pclCalls==0,"fast performs no duplicate native PCL precheck");
            // Positive second-phase E2610 answers only describe a blocked portal route.
            NewCommand();
            originalRegionPairReachability=(p,player,source,target,mode)=> { *(int*)(manager+0x98)=1; return target; };
            Pre(1,17); *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            Check(!unitMoveFrame.Plan.NativeGroundPrecheck && *moatPathMode==0,
                "fast does not probe or override mode before the native failure");
            Post(1,17,0);
            originalRegionPairReachability=null;
            // Model the actual native failure branch, before buffer initialization.
            foreach(int id in new[]{1,2,5,20,27,29})
            {
                NewCommand(); Pre(id,17);
                *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,id);
                long runs=weightedMoatRoutePlanner.SearchRuns;
                Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager,id,10,10,17,10)==1,"native portal failure enters own buffer initialization");
                Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager,id,10,10,17,10)==0,"one recovery per invocation");
                SetBuilder(id,17);
                Check(BuildPathWithCompletedMoatRouteVariant(nativePathManager,1,1)==7,"recovered native call publishes its retained owner-safe route");
                Check(weightedMoatRoutePlanner.SearchRuns<=runs+1,"recovery route is not searched again at publication");
                Post(id,17);
            }
            NewCommand(); Pre(1,17); *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            *(short*)((byte*)(units+1)+0x2A4)=44; *(short*)((byte*)(units+1)+0x290)=45;
            Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager,1,10,10,17,10)==1,"rollback fixture recovers");
            enemyTiles.Add(1013); SetBuilder(1,17); Buffer(1)[0]=122;
            Check(BuildPathWithCompletedMoatRouteVariant(nativePathManager,1,1)==0 && Buffer(1)[0]==122,"owner change rejects retained recovery and restores bytes");
            Post(1,17,0);
            Check(*(short*)((byte*)(units+1)+0x2A4)==44 && *(short*)((byte*)(units+1)+0x290)==45,"native failure restores recovery control fields");
            enemyTiles.Clear();
            NewCommand(); Pre(1,17); *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager,2,10,10,17,10)==0,"foreign recovery unit rejected");
            movementTargetAvailability[10*800+17]=0;
            Check(TryRecoverBeforeBuilder((IntPtr)nativeUnitManager,1,10,10,17,10)==0,"unavailable recovery target rejected");
            movementTargetAvailability[10*800+17]=1; Post(1,17,0);
            foreach(int id in new[]{799,800,32768,63999}) Check(IsValidMoatRecordId(id,64000),"full native moat capacity");
            foreach(int id in new[]{-1,0,64000,65535}) Check(!IsValidMoatRecordId(id,64000),"invalid moat slot rejected");
            Check(!IsValidMoatRecordId(950,950) && !IsValidMoatRecordId(950,64001),"moat high-water and capacity independently checked");

            NewCommand(); Pre(1,17,1);
            *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            SetBuilder(1,17);
            int reconstructionCalls=0, oldNativeCalls=nativeCalls;
            originalPathReconstruction=m=>{
                reconstructionCalls++;
                for(int i=0;i<4;i++)Buffer(1)[i]=0x22;
                *(int*)(manager+PathManagerOutputLengthOffset)=7; return 7;
            };
            Check(BuildReconstructedUnitPath(nativePathManager)==7 && reconstructionCalls==1 && nativeCalls==oldNativeCalls,
                "E32B0 positive path uses its own audited adapter without F4930");
            Post(1,17,1,1);
            tileFlags[1013] = 0x8000; placementRevision++; MarkFastTopologyAll();
            NewCommand(); Pre(1,17,1);
            *moatPathMode = EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            SetBuilder(1,17);
            int beforeGroundReconstruction = reconstructionCalls;
            Check(BuildReconstructedUnitPath(nativePathManager) == 7 &&
                reconstructionCalls == beforeGroundReconstruction && *moatPathMode == 0,
                "Fast reconstruction publishes shared ground alternative instead of consuming another member's moat field");
            Post(1,17,1,1);
            tileFlags[1013] = CompletedMoatTileFlag; placementRevision++; MarkFastTopologyAll();
            NewCommand(); Pre(1,17,1);
            *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            SetBuilder(1,17); originalPathReconstruction=m=>0;
            long unqualifiedReconstructionRuns=weightedMoatRoutePlanner.SearchRuns;
            int unqualifiedReconstruction=BuildReconstructedUnitPath(nativePathManager);
            Check(unqualifiedReconstruction==0 && weightedMoatRoutePlanner.SearchRuns==unqualifiedReconstructionRuns,
                "unqualified Fast E32B0 failure stays fail-closed without a second search");
            Post(1,17,unqualifiedReconstruction>0?1:0,1);

            NewCommand(); Pre(1,17,1);
            *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            SetBuilder(1,17); Buffer(1)[0]=123;
            originalPathReconstruction=m=>{
                enemyTiles.Add(1013);
                for(int i=0;i<4;i++)Buffer(1)[i]=0x22;
                *(int*)(manager+PathManagerOutputLengthOffset)=7; return 7;
            };
            Check(BuildReconstructedUnitPath(nativePathManager)==0 && Buffer(1)[0]==123 &&
                *(int*)(manager+PathManagerOutputLengthOffset)==0,"unsafe E32B0 output is fully rolled back");
            enemyTiles.Clear(); Post(1,17,0,1);

            // A nonstandard reconstruction variant cannot turn an audit rejection into success.
            NewCommand(); Pre(1,17,1);
            *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            SetBuilder(1,17); Buffer(1)[0]=124;
            *(int*)(manager+PathManagerRouteVariantOffset)=2;
            Check(BuildReconstructedUnitPath(nativePathManager)==0 && Buffer(1)[0]==124 &&
                *(int*)(manager+PathManagerRouteVariantOffset)==2,
                "unsupported reconstruction variant rejects and restores unsafe native result");
            enemyTiles.Clear(); Post(1,17,0,1);

            NewCommand(); Pre(1,17);
            *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            SetBuilder(1,17);
            units[1].r_GlobalId++;
            Check(GetBuilderPlan(nativePathManager,true)==null,"recycled game ID cannot reuse old unit qualification");
            units[1].r_GlobalId--; Post(1,17,0);

            // Execute the actual weighted publisher against native encoded bytes.
            NewCommand(); Pre(1,17);
            *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            SetBuilder(1,17);
            WeightedMovementCostProfile.TryCreate(1,1,0,0,0,0,false,out var profile,out _);
            byte* weightedBuffer=Buffer(1);
            for(int i=0;i<7;i++)weightedBuffer[i]=0;
            for(int i=0;i<13;i++)weightedBuffer[i>>1]|=(byte)((i<7||i>=10?2:6)<<((i&1)*4));
            *(int*)(manager+PathManagerOutputLengthOffset)=13;
            Check(weightedMoatRoutePlanner.TryDescribeEncodedPath(1,10,10,17,10,profile,weightedBuffer,13,false,out var baseline),
                "native incumbent fixture has valid real encoded edges");
            var shadow=new BuilderWeightedScope {UnitId=1,PlayerId=1,UnitGlobalId=units[1].r_GlobalId,
                StartX=10,StartY=10,TargetX=17,TargetY=10,CostProfile=profile};
            Check(TryPublishSafelyFasterWeightedRoute(nativePathManager,weightedBuffer,13,shadow,baseline,
                out var published,out long saving,out _,out _) && shadow.PublishedBuilderResult==7 && saving>0,
                "actual publisher enforces all profiles, writes own buffer and validates roundtrip");
            Check(profile.EstimateRouteTicks(baseline.GroundEdges,baseline.MoatEdges)-published.EstimatedTicks>=40,
                "actual runtime profile retains the forty-tick margin");
            Post(1,17);

            // A native work consumer may require one enemy contact as the penultimate node.
            NewCommand();
            tileFlags[1016]=CompletedMoatTileFlag; enemyTiles.Add(1016);
            units[1].r_AI_LastIssuedTribeCommand=(int)TribeAICommand.Unknown7;
            pendingPlan=new PlanScope(1,17,10) {MoatWorkMovement=true,MoatWorkTargetTileId=1016,
                MoatWorkSearch=new MoatWorkSelectionScope(mapEpoch,(IntPtr)1,1,1,2,10,10,1010,1)};
            Pre(1,17);
            *moatPathMode=EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager,1);
            SetBuilder(1,17);
            Check(*moatPathMode==0 && !unitMoveFrame.Plan.QualifiedTerminalRoute.IsValid,
                "required-only fails closed on an enemy terminal moat");
            Check(BuildPathWithCompletedMoatRouteVariant(nativePathManager,1,1)==0,
                "required-only leaves enemy terminal moat handling to vanilla");
            Post(1,17);
            enemyTiles.Clear(); tileFlags[1016]=0x8000; units[1].r_AI_LastIssuedTribeCommand=0;

            units[2].Digger = false;
            NewCommand(); Pre(2, 17);
            Check(EnableCompletedMoatModeForScopedMovement((IntPtr)nativeUnitManager, 2) == 0,
                "mixed group member without moat capability receives no mode");
            Post(2, 17, 0); units[2].Digger = true;
            NewCommand();
            activeMoveCommand = null;
            SetBuilder(1, 17);
            *moatPathMode = 0;
        }
    }
}

public static class EngineInterface { private static int[] selectedChimps = Array.Empty<int>(); public static int[] Selection { get=>selectedChimps; set=>selectedChimps=value; } }
namespace EngineHarness {
    // Route type of the slotless ladder stage (src/UnitCommands/Ladders); no harness path creates one.
    internal sealed class SlotlessLadderApproach { }
    // Ladder records of the route graph (FastMoatRouting.ResolveLadderPortals). Empty unless a test installs ladders.
    internal sealed class SlotlessLadderRuntime
    {
        internal bool HasBorrowedPortals { get; set; }
        internal readonly struct InstalledLadder
        {
            internal InstalledLadder(int id, int participants, int owner, int foot, int crest, int footX, int footY, int crestX, int crestY,
                int footComponent, int crestComponent)
            {
                Id = id; Participants = participants; Owner = owner; Foot = foot; Crest = crest; FootX = footX; FootY = footY;
                CrestX = crestX; CrestY = crestY; FootComponent = footComponent; CrestComponent = crestComponent;
            }
            internal readonly int Id, Participants, Owner, Foot, Crest, FootX, FootY, CrestX, CrestY, FootComponent, CrestComponent;
        }
        internal readonly List<InstalledLadder> Installed = new List<InstalledLadder>();
        internal void CollectInstalled(List<InstalledLadder> output) => output.AddRange(Installed);
        internal bool HasActiveLadders => Installed.Count != 0;
    }
    internal static class SlotlessLadderCandidate { internal static SlotlessLadderRuntime Runtime { get; set; } }
    internal struct ManualRouteStage
    {
        internal bool Ladder;
        internal int LadderId, EntryX, EntryY, ExitX, ExitY;
        internal int[] SubsequentEntries;
        internal int LastExitTile;
        internal object StagePlan;
    }
    internal struct GameBuilding { public uint r_GlobalId; public AliveState r_AliveState; public int r_PlayerIdOwner; public eStructs r_BuildingType; public ushort r_TilePositionXBegin, r_TilePositionYBegin, r_HeightElevation; public uint r_OccupyTileGridSize, r_OccupiedTileIdsArrayBegin, r_TileIdBegin; }
    internal unsafe class GameBuildingManagerAPI {
        public static GameBuildingManagerAPI Instance = new GameBuildingManagerAPI();
        public GameBuilding* Building;
        public int LookupCalls;
        public bool IsValidId(int id) => id == 1;
        public bool TryGetBuildingById(int id,out GameBuilding* building) { LookupCalls++; building=id==1?Building:null;return building!=null; }
    }
}

namespace Shared {
 using EngineHarness;
 internal readonly struct GameBuildingFootprintBounds { public GameBuildingFootprintBounds(int minX,int minY,int maxX,int maxY){MinX=minX;MinY=minY;MaxX=maxX;MaxY=maxY;} public int MinX{get;} public int MinY{get;} public int MaxX{get;} public int MaxY{get;} public int CenterXTimesTwo=>MinX+MaxX; public int CenterYTimesTwo=>MinY+MaxY; }
 internal static unsafe class GameBuildingFootprint { public const int MaximumGridSize=6; public static bool TryGetBounds(GameBuilding* building,out GameBuildingFootprintBounds bounds){bounds=default;if(building==null||building->r_OccupyTileGridSize==0||building->r_OccupyTileGridSize>MaximumGridSize)return false;int count=checked((int)(building->r_OccupyTileGridSize*building->r_OccupyTileGridSize));uint* ids=&building->r_OccupiedTileIdsArrayBegin;int minX=int.MaxValue,minY=int.MaxValue,maxX=int.MinValue,maxY=int.MinValue;for(int index=0;index<count;index++){if(ids[index]>int.MaxValue||!GameTileManagerAPI.Instance.IsValidTileId((int)ids[index]))return false;var p=GameTileManagerAPI.Instance.GetTileVectorFromId((int)ids[index]);if(p.X<minX)minX=p.X;if(p.Y<minY)minY=p.Y;if(p.X>maxX)maxX=p.X;if(p.Y>maxY)maxY=p.Y;}bounds=new GameBuildingFootprintBounds(minX,minY,maxX,maxY);return true;} public static bool TryGetBounds(GameBuilding building,out GameBuildingFootprintBounds bounds)=>TryGetBounds(&building,out bounds); public static bool TryGetBounds(ref GameBuilding building,out GameBuildingFootprintBounds bounds){fixed(GameBuilding* pointer=&building)return TryGetBounds(pointer,out bounds);} public static bool ContainsTileId(GameBuilding* building,int tileId){if(building==null||tileId<0||building->r_OccupyTileGridSize==0||building->r_OccupyTileGridSize>MaximumGridSize)return false;int count=checked((int)(building->r_OccupyTileGridSize*building->r_OccupyTileGridSize));uint* ids=&building->r_OccupiedTileIdsArrayBegin;for(int index=0;index<count;index++)if(ids[index]==(uint)tileId)return true;return false;} public static bool ContainsTileId(GameBuilding building,int tileId)=>ContainsTileId(&building,tileId); }
 internal static class DebugLogHelper { public static bool DiagnosticsEnabled => false; public static bool IsCurrentNativeLibraryVersion() => false; public static void LogInfo(object log,string text) {} public static void LogWarning(object log,string text) {} public static void LogError(object log,string text) {} public static void LogDebug(object log,string text) {} public static void LogDebugLimited(object log,string key,string text) {} public static void LogWarningLimited(object log,string key,string text) {} } }

// The historical comparison keeps Shared; current API bodies use their independently owned internals.
namespace APIShared.Internal {
 using EngineHarness;
 internal readonly struct GameBuildingFootprintBounds { public GameBuildingFootprintBounds(int minX,int minY,int maxX,int maxY){MinX=minX;MinY=minY;MaxX=maxX;MaxY=maxY;} public int MinX{get;} public int MinY{get;} public int MaxX{get;} public int MaxY{get;} public int CenterXTimesTwo=>MinX+MaxX; public int CenterYTimesTwo=>MinY+MaxY; }
 internal static unsafe class GameBuildingFootprint { public const int MaximumGridSize=6; public static bool TryGetBounds(GameBuilding* building,out GameBuildingFootprintBounds bounds){bounds=default;if(building==null||building->r_OccupyTileGridSize==0||building->r_OccupyTileGridSize>MaximumGridSize)return false;int count=checked((int)(building->r_OccupyTileGridSize*building->r_OccupyTileGridSize));uint* ids=&building->r_OccupiedTileIdsArrayBegin;int minX=int.MaxValue,minY=int.MaxValue,maxX=int.MinValue,maxY=int.MinValue;for(int index=0;index<count;index++){if(ids[index]>int.MaxValue||!GameTileManagerAPI.Instance.IsValidTileId((int)ids[index]))return false;var p=GameTileManagerAPI.Instance.GetTileVectorFromId((int)ids[index]);if(p.X<minX)minX=p.X;if(p.Y<minY)minY=p.Y;if(p.X>maxX)maxX=p.X;if(p.Y>maxY)maxY=p.Y;}bounds=new GameBuildingFootprintBounds(minX,minY,maxX,maxY);return true;} public static bool TryGetBounds(GameBuilding building,out GameBuildingFootprintBounds bounds)=>TryGetBounds(&building,out bounds); public static bool TryGetBounds(ref GameBuilding building,out GameBuildingFootprintBounds bounds){fixed(GameBuilding* pointer=&building)return TryGetBounds(pointer,out bounds);} public static bool ContainsTileId(GameBuilding* building,int tileId){if(building==null||tileId<0||building->r_OccupyTileGridSize==0||building->r_OccupyTileGridSize>MaximumGridSize)return false;int count=checked((int)(building->r_OccupyTileGridSize*building->r_OccupyTileGridSize));uint* ids=&building->r_OccupiedTileIdsArrayBegin;for(int index=0;index<count;index++)if(ids[index]==(uint)tileId)return true;return false;} public static bool ContainsTileId(GameBuilding building,int tileId)=>ContainsTileId(&building,tileId); }
 internal static class DebugLogHelper { public static bool DiagnosticsEnabled => false; public static bool IsCurrentNativeLibraryVersion() => false; public static void LogInfo(object log,string text) {} public static void LogWarning(object log,string text) {} public static void LogError(object log,string text) {} public static void LogDebug(object log,string text) {} public static void LogDebugLimited(object log,string key,string text) {} public static void LogWarningLimited(object log,string key,string text) {} } }

namespace EngineHarness {
 internal enum RouteCalculationMode { Exact = 0, RequiredOnly = 1 }
 internal readonly struct MovementOptionsSnapshot {
  internal MovementOptionsSnapshot(bool enabled, RouteCalculationMode routeMode) { Enabled=enabled;RouteMode=routeMode; }
  internal bool Enabled { get; }
  internal RouteCalculationMode RouteMode { get; }
  internal bool RequiredOnly => RouteMode==RouteCalculationMode.RequiredOnly;
  internal static MovementOptionsSnapshot Capture() => Capture(TestSettings.Settings);
  internal static MovementOptionsSnapshot Capture(EngineOptions settings) => new MovementOptionsSnapshot(settings.EnableMod,
   settings.RouteMode==1?RouteCalculationMode.RequiredOnly:RouteCalculationMode.Exact);
 }
 internal static class TestSettings {
  internal static readonly EngineOptions Settings = new EngineOptions();
 }
 internal sealed class EngineOptions {
  internal bool EnableMod=true;
  internal bool EnableImprovedMoatFilling=true;
  
  // 1: Pathfinding's required-only flow (its only mode); 0 only models Pathfinding without Pathfinding.
  internal int RouteMode=1;
  internal bool AnchorSingleMoves;
  internal bool FireWaitIndefinitely, PlagueWaitIndefinitely;
  internal string PluginDirectory;
 }
}

namespace APIShared.GameModes { internal static class GameModeHelper { internal static bool IsMapEditor()=>true; } }
namespace EngineHarness {
 internal enum TribeStance : ushort { Hold = 0, Defensive = 1, Aggressive = 2 }
 internal enum TribeMoveType { NoChange = 0, DefaultInSync = 1, Fast = -255 }
 internal enum TilePropertyFlag { PitchTrap = 1 << 3, IsWall = 1 << 8 }
 internal unsafe struct GameTribe {
  public int r_LeaderUnitId, r_PlayerIdOwner, r_UnitsInGroup;
  public uint r_GlobalId;
  public AliveState r_AliveState;
  public TribeStance r_TribeStance;
  public ushort r_PatrolPoint2TileX, r_PatrolPoint2TileY, r_PatrolCurrentTargetIndex, r_CurrentPatrolPoints;
 }
 internal unsafe sealed class GameTribeManagerAPI {
  internal static readonly GameTribeManagerAPI Instance=new GameTribeManagerAPI();
  internal GameTribe* Tribe;
  // Tribe table for tribe commands (ids 1..TableSize-1); without it every id resolves to Tribe.
  internal GameTribe* Table; internal int TableSize; internal uint NextGlobal=50000;
  internal bool FailCreate, FailAssign;
  internal readonly List<int[]> Moves=new List<int[]>();
  // IssueMoveHereCommand (0x11B520): calls are recorded; MoveHandler plays the native member moves.
  internal Func<int,int,int,bool> MoveHandler;
  internal readonly List<int> Deleted=new List<int>();
  internal bool TryGetTribeById(int id,out GameTribe* tribe) {
   if(Table==null){tribe=Tribe;return tribe!=null;}
   tribe=id>0&&id<TableSize?Table+id:null;return tribe!=null;
  }
  internal long Create(int owner,bool unknown) {
   if(FailCreate||Table==null)return -1;
   for(int id=1;id<TableSize;id++)
    if(Table[id].r_AliveState!=AliveState.IsAlive)
    { Table[id]=new GameTribe{r_PlayerIdOwner=owner,r_GlobalId=NextGlobal++,r_AliveState=AliveState.IsAlive,r_TribeStance=TribeStance.Defensive};return id; }
   return -1;
  }
  internal bool AssignUnit(int tribeId,int unitId) {
   if(FailAssign||!TryGetTribeById(tribeId,out GameTribe* tribe))return false;
   GameUnit* unit=GameUnitManagerAPI.Instance.Units+unitId;
   if(unit->r_TribeId!=0)return true;
   unit->r_TribeId=tribeId;tribe->r_UnitsInGroup++;return true;
  }
  internal bool UnassignUnit(int tribeId,int unitId) {
   if(!TryGetTribeById(tribeId,out GameTribe* tribe))return false;
   GameUnit* unit=GameUnitManagerAPI.Instance.Units+unitId;
   if(unit->r_TribeId!=tribeId)return false;
   unit->r_TribeId=0;tribe->r_UnitsInGroup--;return true;
  }
  internal bool DeleteTribeSafe(int tribeId) {
   if(!TryGetTribeById(tribeId,out GameTribe* tribe)||tribe->r_UnitsInGroup!=0)return false;
   tribe->r_AliveState=AliveState.Dead;Deleted.Add(tribeId);return true;
  }
  internal bool IssueMoveHereCommand(int tribeId,int x,int y,bool isPatrolPath=false,int bIsNewOrder=1,TribeMoveType tribeMoveType=TribeMoveType.DefaultInSync) {
   Moves.Add(new[]{tribeId,x,y});
   // 11B520 writes the two-point order (leader tile, commanded tile) only for a new order.
   if(bIsNewOrder!=0&&TryGetTribeById(tribeId,out GameTribe* tribe))
   {tribe->r_PatrolPoint2TileX=(ushort)x;tribe->r_PatrolPoint2TileY=(ushort)y;tribe->r_CurrentPatrolPoints=2;tribe->r_PatrolCurrentTargetIndex=1;}
   return MoveHandler==null||MoveHandler(tribeId,x,y);
  }
 }
 internal sealed class GameTileManagerView {
  internal const int NativePackedTileCapacity=320800;
  internal byte[] PathEdgeMaskGrid=new byte[NativePackedTileCapacity];
  internal ushort[] PathConnectionGrid=new ushort[NativePackedTileCapacity];
  internal int[] LogicGrid=new int[NativePackedTileCapacity];
  internal IntPtr Pointer=(IntPtr)1; public static implicit operator IntPtr(GameTileManagerView view)=>view.Pointer;
  public static implicit operator GameTileManagerView(IntPtr pointer)=>new GameTileManagerView { Pointer=pointer };
 }
}
namespace APIShared.Commands {
 // APIShared's helper over the harness unit table: living units only, nothing written while unavailable.
 internal static unsafe class GroupMoveExclusion {
  internal static bool Available=true;
  internal static bool IsAvailable=>Available;
  internal static string UnavailabilityReason=>Available?string.Empty:"harness: unavailable";
  internal static bool TryClear(int unitId,out bool wasMarked) {
   wasMarked=false;
   if(!Available||!APIShared.UnitAccess.TryGetById(unitId,out EngineHarness.GameUnit* unit,out _)||!APIShared.UnitAccess.IsReallyAlive(unit))return false;
   if(unit->N000000D8!=0){unit->N000000D8=0;wasMarked=true;}
   return true;
  }
 }
}
namespace APIShared {
 internal sealed class LocalSelectionSnapshot {
  internal EngineHarness.SelectedUnitInfo[] units;
  internal int Count=>units.Length;
  internal EngineHarness.SelectedUnitInfo this[int i]=>units[i];
 }
 internal static class LocalSelectionAPI {
  internal static bool TryCapture(int player,out LocalSelectionSnapshot s) {
   s=null; if(player != EngineHarness.GamePlayerManagerAPI.Instance.GetLocalPlayerId())return false;
   s=new LocalSelectionSnapshot { units=EngineHarness.GamePlayerManagerAPI.Instance.GetSelectedChimps() };return true;
  }
 }
}
// This movement fixture exercises the existing handoff with diagnostics inactive.
// Fail explicitly if a test starts requiring the full diagnostic publication path.
namespace EngineHarness {
 internal sealed unsafe partial class FriendlyMoatMovementRuntime {
  internal static void ReportTemporaryAssassinStage(string stage, string result, string detail, int? player = null) {
   if (APIShared.TemporaryGateRouteAcceptanceBridge.Current != null)
    throw new InvalidOperationException("Pathfinding fixture requires inactive optional diagnostics.");
  }
 }
}

namespace Shared {
 internal static class DevDiag {
  [System.Diagnostics.Conditional("SERP_DEVDIAG")] internal static void Count(string name, long count = 1) {}
  [System.Diagnostics.Conditional("SERP_DEVDIAG")] internal static void Start(ref long timestamp) {}
  [System.Diagnostics.Conditional("SERP_DEVDIAG")] internal static void Stop(ref long timestamp,string name) {}
  [System.Diagnostics.Conditional("SERP_DEVDIAG")] internal static void StopSpike(ref long timestamp,string name,long threshold,System.Func<string> details=null) {}
  [System.Diagnostics.Conditional("SERP_DEVDIAG")] internal static void Log(System.Func<string> message) {}
 }
}

// Command modes from the validated cursor contract.
namespace APIShared.Internal {
 internal static class GroundMovePreviewEligibility { internal const int OrdinaryMoveCommandMode = 1; }
 internal static class NativeTroopCommandModeReader { internal const int AttackHereCommandMode = 5; }
}

// Native clock boundary shares the deterministic fixture's map tick.
namespace Shared { internal static class MissionEvents {
 internal static bool TryGetCurrentMapTick(out int tick) { tick=EngineHarness.FriendlyMoatMovementRuntime.CaptureCurrentGameTick(); return true; }
} }

namespace EngineHarness {
 internal enum PathfindingProfile { Large=0, Default=1 }
 internal sealed class GamePathingManagerAPI {
  internal static readonly GamePathingManagerAPI Instance=new GamePathingManagerAPI();
  internal readonly bool[] SurfaceBypasses=new bool[90];
  public bool GetUnitTypeNextTileSurfaceValidationBypass(int type)=>type>=0&&type<SurfaceBypasses.Length&&SurfaceBypasses[type];
 }
}
namespace APIShared.ScriptExtenderReplacements {
 internal sealed class GamePathingManagerAPI {
  internal static readonly GamePathingManagerAPI Instance=new GamePathingManagerAPI();
  internal readonly EngineHarness.PathfindingProfile[] Profiles=System.Linq.Enumerable.Repeat(EngineHarness.PathfindingProfile.Default,90).ToArray();
  public System.Span<EngineHarness.PathfindingProfile> GetUnitTypePathfindingProfiles()=>Profiles;
 }
}

namespace APIShared.Pathfinding {
 internal static class UnitPathTraits {
  internal static int GetEffectivePathfindingType(uint globalId, int carrier) => carrier;
  internal static MovementSurfaceClass GetEffectiveSurface(uint globalId, int carrier, EngineHarness.PathfindingProfile profile) =>
   MovementSurfaceRules.Resolve(carrier, (int)profile, EngineHarness.GamePathingManagerAPI.Instance.GetUnitTypeNextTileSurfaceValidationBypass(carrier));
 }
}
