// TEMP_GATE_ROUTE_ACCEPTANCE: fixtures model memory/API contracts only; productive sources are compiled unmodified.
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using Pathfinding.GateRouting;
using Pathfinding.UnitCommands;
namespace BepInEx.Logging { public class ManualLogSource { public void LogDebug(object message) { } public void LogMessage(object message) => Shared.DebugLogHelper.Lines.Add(message.ToString()); } }
namespace BepInEx.Bootstrap { public static class Chainloader { public static readonly Dictionary<string, object> PluginInfos=new Dictionary<string, object>(); } }
namespace Shared { internal static class DebugLogHelper {
    internal static bool DiagnosticsEnabled => true;
    internal static readonly List<string> Lines = new List<string>();
    internal static void LogInfo(BepInEx.Logging.ManualLogSource log, string text) => Lines.Add(text);
}
// Shared.DevDiag is the real Shared/Runtime/Diagnostics/DevDiag.cs (see Program.cs files): this
// fixture opts into SERP_DEVDIAG to execute the retained diagnostic producers.
}
namespace SHCDESE.Interop.Enums {
    public enum AliveState : short { None, NeedsInit, IsAlive, MarkedForDeletion, Unknown, Unknown5, Paused }
    public enum eChimps { CHIMP_TYPE_ARAB_ASSASIN = 0x49 }
    public enum AITribeStorageRole16 { HarassmentCombat0 = 180, SiegeAssassins=11 }
}
namespace SHCDESE.Interop {
    public struct GameUnit { public uint r_GlobalId, r_AI_ContextTargetBuildingTileId, N0000019A; public SHCDESE.Interop.Enums.AliveState r_AliveState; public ushort r_TribeId,r_AI_LastIssuedTribeCommand,r_AIState,r_IsKilledByProjectile; public ushort r_ControllableForPlayerId; public byte N00000569; public ushort r_UnitChimp; public int X,Y; }
    public struct GameTribe { public uint r_GlobalId; public ushort r_PlayerIdOwner; }
    public struct GameBuilding { public uint r_GlobalId; public ushort r_BuildingType,r_PlayerIdOwner,r_CapturedByPlayerId,r_AliveState; }
}
namespace APIShared {

    public static class AssassinPathAPI { internal static bool DirectGatehouseClimbingEnabled=true;internal static string TemporaryWeightedRequestReason="fixture";
        public static AssassinTransitionKind Movement = AssassinTransitionKind.Ground;
        public static AssassinTransitionKind ClassifyNativeTransition(int from, int to, int direction, bool climbing) => Movement;
    }
}
namespace SHCDESE.API {
    public unsafe class GameUnitManagerAPI {
        public delegate bool Predicate(in GameUnit unit);
        public sealed class Query { public Query Where(Predicate predicate)=>this; public void ToIdList(List<int> ids) {} }
        public Query QueryUnits()=>new Query();
        public static readonly GameUnitManagerAPI Instance = new GameUnitManagerAPI();
        public GameUnit* Unit; public int Reads;
        public bool IsValidId(int id) => id == 1;
        public bool TryGetUnitById(int id, out GameUnit* unit) { Reads++; unit = IsValidId(id) ? Unit : null; return unit != null; }
    }
    public unsafe class GameTribeManagerAPI {
        public static readonly GameTribeManagerAPI Instance = new GameTribeManagerAPI();
        public GameTribe* Tribe; public uint StorageGlobal = 9; public int Reads, InvalidReads; public int StorageRole=183;
        public bool IsValidId(int id) => id > 0 && id < 4500;
        public bool TryGetTribeById(int id, out GameTribe* tribe) {
            Reads++; if (!IsValidId(id)) { InvalidReads++; throw new Exception("Invalid SDK lookup"); }
            tribe = id == 37 ? Tribe : null; return tribe != null;
        }
        public bool TryGetAITribeStorageRole(int player, SHCDESE.Interop.Enums.AITribeStorageRole16 role, out ushort id, out uint global) {
            id=37; global=StorageGlobal; return player==5 && (int)role==StorageRole;
        }
        public bool TryResolveAITribeStorageRole(int player, SHCDESE.Interop.Enums.AITribeStorageRole16 role, out GameTribe* tribe) {
            tribe=Tribe; return player==5 && (int)role==StorageRole && tribe != null;
        }
    }
    public class GameTileManagerAPI {
        public static readonly GameTileManagerAPI Instance = new GameTileManagerAPI();
        public int GetTileId(int x,int y) => y*800+x;
        public readonly Dictionary<int,ushort> Buildings=new Dictionary<int,ushort>();
        public ushort GetTileBuildingId(int tile) => Buildings.TryGetValue(tile,out ushort id)?id:(ushort)0;
        public uint GetTilePropertyFlag(int tile) => 0x100;
    }
    public unsafe class GameBuildingManagerAPI {
        public static readonly GameBuildingManagerAPI Instance=new GameBuildingManagerAPI();
        public GameBuilding* Building; public int BuildingId=578;
        public GameBuilding* Additional;
        public bool IsValidId(int id)=>id==BuildingId || (id==579&&Additional!=null&&Additional->r_GlobalId!=0);
        public bool TryGetBuildingById(int id,out GameBuilding* building) { building=id==579&&Additional!=null&&Additional->r_GlobalId!=0?Additional:id==BuildingId?Building:null;return building!=null; }
    }
}
namespace Pathfinding.GateRouting { internal static class GateRoutingNativeLayout { internal static int MaximumTileIdExclusive => 320800; } }
namespace Pathfinding.GateRouting {
    internal sealed class GateOrderEvidence { }
    internal sealed class MacemenCommandDiagnostics {
        internal void BeginSearch(int player,int kind) { }
        internal void EndSearch(bool completed,bool success,long touched) { }
    }
    internal sealed class AttackOrderCorrelationDiagnostics {
        /* ACTUAL_CORRELATION_FRAMES */
        private static List<NativeFrame> nativeFrames;
        internal TemporaryGateRouteAcceptance TemporaryAcceptance;
        internal int Begins,Ends; internal bool ThrowBegin,LastCompleted;
        internal void BeginNativeSearch(string source,int player){Begins++;if(ThrowBegin)throw new Exception("observer");}
        internal void EndNativeSearch(string source,bool completed,bool success){Ends++;LastCompleted=completed;}
        /* ACTUAL_CORRELATION_METHODS */
        internal void Report(int player,string kind,bool success,long touched,string nativeSource=null,int contextPlayer=5) {
            Frame frame=kind==null?null:new Frame {Player=contextPlayer,Kind=kind,Id=1,Tribe=37,Command=3,Target1=100,Target2=101,
                UnitType=kind=="unit"?"CHIMP_TYPE_ARAB_ASSASIN":null,UnitIdentity="unitGlobal=12,controlWord=5"};
            nativeFrames=nativeSource==null?null:new List<NativeFrame>{new NativeFrame {Player=player,Source=nativeSource},new NativeFrame {Player=player,Source="Builder"}};
            ObserveTemporaryBuilderResult(player,frame,true,success,touched,42);
            nativeFrames=null;
        }
    }
}
namespace Pathfinding.GateRouting {
    internal static class GateRoutingFeature { internal static bool IsActive=true; }
    internal partial class ActualStandaloneBuildings {
        private enum QueryKind {BuildingApproach,AlternateBuildingApproach}
        private struct QueryScope { }
        private long buildingApproachQueries,buildingConsumerQueries,alternateBuildingConsumerQueries,exceptions,integrityRevision;
        private readonly AttackOrderCorrelationDiagnostics attackOrderDiagnostics=new AttackOrderCorrelationDiagnostics();
        private MacemenCommandDiagnostics MacemenDiagnostics;
        private enum EnemyGateSearchKind { BuildingApproach, BuildingConsumer }
        internal int Calls,Releases,LastPlayer;internal bool ThrowNative;
        private int ResolveTribePlayer(int t)=>5;
        // Only the wrapper is under test here. The fixture has no live tribe manager.
        private int ResolveAlternateOwner(IntPtr manager,int tribe)=>5;
        private int ResolveBuildingMovementPlayer(int p,int t)=>5;
        private void CaptureScopeSample(QueryKind k,int a,int b,int c,int d){}
        private QueryScope Enter(int p,QueryKind k,bool unmasked=false){LastPlayer=p;return default;}
        private long Complete(QueryScope s,QueryKind k,bool contract,bool success,bool completed=true){Releases++;return 0;}
        private void originalBuilding(IntPtr m,int t,int b,int n,int pcl,int p){Calls++;if(p!=2||t!=37||b!=578)throw new Exception("arguments");if(ThrowNative)throw new InvalidOperationException("original");}
        private void originalConsumer(IntPtr m,int t,int v){Calls++;if(ThrowNative)throw new InvalidOperationException("original");}
        private void originalAlternateConsumer(IntPtr m,int t,int v){Calls++;if(ThrowNative)throw new InvalidOperationException("original");}
        private int ResolveEnemyGateBuildingPlayer(int player,int tribe)=>5;
        private int ResolveEnemyGateTribePlayer(int tribe)=>5;
        private IEnemyGatePathPolicy BeginEnemyGateSearch(int p,EnemyGateSearchKind k,out object token)
        { LastPlayer=p;token=new object();try{attackOrderDiagnostics.BeginNativeSearch(k.ToString(),p);}catch{}return null; }
        private void EndEnemyGateSearch(IEnemyGatePathPolicy p,object token,EnemyGateSearchKind k,bool completed,bool success)
        { Releases++;attackOrderDiagnostics.EndNativeSearch(k.ToString(),completed,success); }
        private object BeginTemporaryAssassinScope(string s,int t,int p,int b,int r)=>null;
        private void EndTemporaryAssassinScope(object t,bool c,int r){}
        private void ObserveEnemyGateAssassinBuilding(IEnemyGatePathPolicy p,int t,int b,int r,int m){}
        private void ObserveBuildingApproachBuilderWithMoat(IntPtr m,int t,int b,int n,int pcl,int p)=>originalBuilding(m,t,b,n,pcl,p);
        private bool RunLadderPlaceConsumer(int tribeId)=>false; private void OrderLadderPlaces(int tribeId) { }
        private void ObserveBuildingCandidateConsumerWithMoat(IntPtr m,int t,int v)=>originalConsumer(m,t,v);
        private int seeds;
        private void ObserveQueueBuildingCandidateGate(int tribe) {}

        private void TrySeedManualBuildingAttackApproach(int tribe)
        {
            if (tribe != 37 || Calls != 1 || Releases != 0) throw new Exception("consumer seed ordering");
            seeds++;
        }
        /* ACTUAL_STANDALONE_METHODS */
        internal bool RunInactive()
        { GateRoutingFeature.IsActive=false;try{FilterAlternateConsumer(IntPtr.Zero,37,1);return Calls==1&&Releases==0&&attackOrderDiagnostics.Begins==0;}finally{GateRoutingFeature.IsActive=true;} }
        internal bool Run(int mode,bool failNative,bool failObserver){
            ThrowNative=failNative;attackOrderDiagnostics.ThrowBegin=failObserver;bool threw=false;
            try{if(mode==0)ObserveBuildingApproachBuilder(IntPtr.Zero,37,578,1,2,2);else if(mode==1)ObserveBuildingCandidateConsumer(IntPtr.Zero,37,1);else FilterAlternateConsumer(IntPtr.Zero,37,1);}
            catch(InvalidOperationException){threw=true;}
            return Calls==1&&Releases==1&&LastPlayer==5&&attackOrderDiagnostics.Begins==1&&attackOrderDiagnostics.Ends==1&&attackOrderDiagnostics.LastCompleted==!failNative&&threw==failNative&&seeds==(mode==1&&!failNative?1:0);
        }
    }
}
namespace Pathfinding {
    internal interface IEnemyGatePathPolicy { bool HasPublishedMask {get;} }
    internal interface IEnemyGateAssassinObserver {
        object BeginAssassinSearch(int x,int y,int tx,int ty,int max,int continuation,string state);
        void ObserveAssassinPolicyFiltering(object token,int player,long ground,long climb);
        void EndAssassinSearch(object token,int player,int native,int effective,string outcome,bool cache,int length);
    }
    internal interface IEnemyBridgePathObserver : IEnemyGateAssassinObserver { }
    internal static class EnemyGatePathPolicyBridge { internal static IEnemyGatePathPolicy Current; }
    internal static class EnemyBridgeDiagnosticBridge { internal static IEnemyBridgePathObserver Current; internal static object BeginSearch(string source,int player)=>null; internal static void EndSearch(object token,bool completed,int result){} }
    internal static class AssassinPathfindingRuntime { internal static string TemporaryReconstructionRelaxation="active"; }
    internal class ActualSearchWrapper {
        private static AssassinObservation activeObservation;
        private class AssassinObservation { internal IEnemyGateAssassinObserver Observer; internal IEnemyBridgePathObserver BridgeObserver;
            internal object Token,BridgeToken; internal int NativeResult,EffectiveResult,Player=5,RouteLength=4;
            internal bool? EffectiveWeighted,EffectiveClimbing,ReservedEndpoints;internal ITemporaryAssassinGateObserver DetailedObserver; internal Dictionary<int,GateTransitionEvidence> ParentDecisions;
            internal long FilteredGround,FilteredClimb; internal string Outcome="weighted-published",Error; internal bool CacheHit; }
        private class GateTransitionEvidence { }
        private class Settings { internal bool EnableMod=true,EnableImprovedAssassinPathfinding=true,EnableImprovedAssassinPathfindingAI=true; }
        private readonly Settings settings=new Settings();
        private bool IsWeightedEnabledFor(bool aiPlayer)=>settings.EnableMod&&(aiPlayer?settings.EnableImprovedAssassinPathfindingAI:settings.EnableImprovedAssassinPathfinding);
        internal int Calls; internal Action Nested; internal bool Throw;
        private string DescribeNativeAssassinState(IntPtr context)=>"fixture-state";
        private void LogWarning(string text)=>throw new Exception(text);
        private int BuildWeightedPathCore(IntPtr context,int x,int y,int tx,int ty,int max,int continuation) {
            Calls++; if(activeObservation!=null) activeObservation.NativeResult=0;
            Nested?.Invoke(); if(Throw) throw new InvalidOperationException("fixture-native"); return 1;
        }
        /* ACTUAL_SEARCH_WRAPPER */
        internal int Invoke(IntPtr context,int continuation=0,bool flood=false)=>BuildWeightedPath(context,100,100,flood?-1:103,flood?-1:100,1000,continuation);
    }
}
namespace Pathfinding.UnitCommands {
    internal static class UnitCommandPathAPI { internal static Func<string> AssassinReconstructionRelaxation=()=>Pathfinding.AssassinPathfindingRuntime.TemporaryReconstructionRelaxation; }
    internal static class WeightedMoatRoutePlanner {
        internal const int MaximumRouteEdges=2000;
        internal static readonly int[] DirectionX={0,1,1,1,0,-1,-1,-1}, DirectionY={-1,-1,0,1,1,1,0,-1};
    }
    internal unsafe sealed partial class UnitCommandPathRuntime {
        private const int NativeUnitPathBufferOffset=0xB4FE78, NativeUnitPathBufferStride=1000, MaximumUnitCount=10000, MapWidth=800;
        private const int PathManagerOutputBufferOffset=0x155F60, PathManagerOutputLengthOffset=0x155F68;
        private IntPtr nativePathManager; private byte* nativeUnitManager;
        private int mapEpoch=1; private object activeMoveCommand; private Attack activeAttackCommand;
        private UnitMoveFrame unitMoveFrame;
        private class Attack { internal int TribeId, Sequence, Command, TargetValue1, TargetValue2; }
        internal class Args { internal int UnitId=1; internal bool SkipOriginalFunction; }
        internal class UnitMoveFrame { internal Args Args=new Args(); internal int MapEpoch=1, Tick=3; internal object Command; }
        private int CaptureCurrentGameTick() => 3;
        private static void GetNativeMovementStart(GameUnit* unit,out int x,out int y) { x=unit->X; y=unit->Y; }
        private bool IsValidTileId(int tile) => tile>=0 && tile<320800;
        internal int Calls;
        internal static UnitCommandPathRuntime Create() {
            var runtime = new UnitCommandPathRuntime();
            runtime.nativePathManager=Marshal.AllocHGlobal(0x156000);
            runtime.nativeUnitManager=(byte*)Marshal.AllocHGlobal(NativeUnitPathBufferOffset+3000);
            runtime.Reset(); return runtime;
        }
        internal void Reset() {
            byte* context=(byte*)nativePathManager;
            *(byte**)(context+PathManagerOutputBufferOffset)=nativeUnitManager+NativeUnitPathBufferOffset+1000;
            *(int*)(context+8)=100; *(int*)(context+12)=100; *(int*)(context+16)=103; *(int*)(context+20)=100;
            unitMoveFrame=null;
            var u=GameUnitManagerAPI.Instance.Unit; *u=new GameUnit {r_GlobalId=12,r_UnitChimp=0x49,r_ControllableForPlayerId=5,X=100,Y=100};
        }
        internal int Invoke(int result=3, Action change=null,string source="F4930-builder",int? profile=null) {
            object token=BeginTemporaryRouteReport(nativePathManager,source,2,profile);
            Calls++;
            byte* context=(byte*)nativePathManager;
            byte* path=*(byte**)(context+PathManagerOutputBufferOffset);
            path[0]=0x22; path[1]=2; *(int*)(context+PathManagerOutputLengthOffset)=result;
            change?.Invoke(); ObserveTemporaryNativeBuilderOutput(token,result); EndTemporaryRouteReport(nativePathManager,token,true,result); return result;
        }
        internal void WithFrame(bool skip=false) { unitMoveFrame=new UnitMoveFrame(); unitMoveFrame.Args.SkipOriginalFunction=skip; }
        internal void UnknownBuffer() { *(byte**)((byte*)nativePathManager+PathManagerOutputBufferOffset)=nativeUnitManager+NativeUnitPathBufferOffset+999; }
        internal void PartialTarget() { *(int*)((byte*)nativePathManager+16)=104; }
        internal void Search(int continuation=0,bool flood=false,string outcome="weighted-published") {
            var token=BeginTemporaryAssassinSearch(nativePathManager,100,100,flood?-1:103,flood?-1:100,continuation);
            EndTemporaryAssassinSearch(token,true,0,1,5,outcome,false,4);
        }
        internal bool RejectForTest(string reason)=>TemporaryAssassinPublicationRejected(reason);
        internal IntPtr Context => nativePathManager;
        internal void DisposeFixture() { Marshal.FreeHGlobal(nativePathManager); Marshal.FreeHGlobal((IntPtr)nativeUnitManager); }
    }
}
namespace Pathfinding {
    internal class WeightedProducer {
        private const int MapWidth=800;
        private int[] route;
        private static readonly int[] DirectionX=WeightedMoatRoutePlanner.DirectionX, DirectionY=WeightedMoatRoutePlanner.DirectionY;
        private readonly byte[] directionMasks={1,2,4,8,16,32,64,128}, occupancyLayer=new byte[320800], heightLayer=new byte[320800];
        private AssassinObservation activeObservation;
        private class AssassinObservation { internal object Token, BridgeToken; internal Sink Observer, BridgeObserver; internal int RouteLength; internal string Error;
            internal bool? EffectiveWeighted,EffectiveClimbing,ReservedEndpoints;internal ITemporaryAssassinGateObserver DetailedObserver; internal Dictionary<int,GateTransitionEvidence> ParentDecisions; }
        private class GateTransitionEvidence { internal int From,To,Gate;internal uint Global; internal AssassinTransitionKind Movement;internal bool Allowed;internal string Detail; }
        private class Sink {
            internal TemporaryGateRouteAcceptance Acceptance;
            internal void ObserveAssassinEdge(object token,int player,int from,int to,int direction,bool climb) => Acceptance.AssassinEdge(token,player,from,to,direction,climb);
        }
        private int GetTileId(int x,int y) => y*800+x;
        private bool HasOrdinaryConnection(int from,int to,int direction)=>(occupancyLayer[from]&directionMasks[direction])!=0||(occupancyLayer[to]&directionMasks[direction^4])!=0;
        private bool IsNativeTile(int tile) => tile>=0 && tile<320800;
        private void LogWarning(string message) => throw new Exception(message);
        /* ACTUAL_WEIGHTED_PRODUCER */
        internal void Emit(TemporaryGateRouteAcceptance acceptance,int nodes,bool cache=false,bool climb=false,bool flood=false,int continuation=0) {
            route=new int[Math.Max(nodes,1)];
            for(int i=0;i<nodes;i++) route[i]=80100+nodes-1-i;
            Array.Fill(occupancyLayer,(byte)255); if(climb) { occupancyLayer[80100]=0; occupancyLayer[80101]=0; }
            int tx=flood?-1:100+Math.Max(nodes-1,0), ty=flood?-1:100;
            var token=acceptance.BeginAssassin(5,0,100,100,tx,ty);
            activeObservation=new AssassinObservation {Token=token,Observer=new Sink {Acceptance=acceptance}};
            if(!flood) ObservePreparedAssassinRoute(5,nodes);
            acceptance.EndAssassin(token,5,1,1,"weighted-published",cache,nodes,continuation);
        }
    }
}
public static unsafe class RuntimeAcceptanceTests {
    private sealed class CompatibleObserver : ITemporaryGateRouteAcceptanceObserver, ITemporaryAssassinGateObserver {
        internal int Edges, Decisions; internal bool Throw, Prepared;
        public object BeginRoute(int p,int t,uint tg,int u,uint ug,int type,int x,int y,int tx,int ty,string detail)=>null;
        public void RouteEdge(object token,int from,int to,int d){Edges++;}
        public void EndRoute(object token,string status,int result){}
        public void Raid(int p,int r,int t,uint tg,int b,uint bg,string stage,string result,string detail){}
        public void ObserveAssassinStage(object token,int p,string stage,string result,string detail){}
        public void ObserveAssassinDecision(object token,int p,int from,int to,int d,bool prepared,AssassinTransitionKind movement,bool allowed,int gate,uint global,string detail){Decisions++;Prepared=prepared;if(Throw)throw new Exception("optional observer");}
    }
    private static int assertions;
    private static void Check(bool value,string why) { assertions++; if(!value) throw new Exception(why); }
    private static bool Contains(string text) => text.StartsWith("checked=") && text.Contains(",unclear=")
        ? Shared.DebugLogHelper.Lines.Exists(s=>s.Contains("TEMP_GATE_ROUTE_ACCEPTANCE summary ") &&
            Array.TrueForAll(text.Split(','),part=>s.Contains(","+part+",")||s.EndsWith(","+part)))
        : Shared.DebugLogHelper.Lines.Exists(s=>s.Contains(text));
    public static void Run() {
        GameUnitManagerAPI.Instance.Unit=(GameUnit*)Marshal.AllocHGlobal(sizeof(GameUnit));
        GameTribeManagerAPI.Instance.Tribe=(GameTribe*)Marshal.AllocHGlobal(sizeof(GameTribe));
        GameBuildingManagerAPI.Instance.Building=(GameBuilding*)Marshal.AllocHGlobal(sizeof(GameBuilding));
        *GameTribeManagerAPI.Instance.Tribe=new GameTribe {r_GlobalId=9,r_PlayerIdOwner=5};
        *GameBuildingManagerAPI.Instance.Building = new GameBuilding {r_GlobalId=99,r_BuildingType=45,r_PlayerIdOwner=2,r_AliveState=2};
        var runtime=Pathfinding.UnitCommands.UnitCommandPathRuntime.Create();
        try {
            Check(runtime.Invoke()==3 && runtime.Calls==1 && GameUnitManagerAPI.Instance.Reads==0,"no observer: unchanged result and no SDK reads");
            var searchWrapper=new Pathfinding.ActualSearchWrapper();
            Check(searchWrapper.Invoke(runtime.Context)==1 && searchWrapper.Calls==1 && GameUnitManagerAPI.Instance.Reads==0,
                "actual search wrapper without observer preserves calls/result and no SDK reads");
            var inactiveReport=new UnitCommandPathRuntime.TemporaryRouteReport {Token=new object(),Player=5,NativeResult=1};
            UnitCommandPathRuntime.temporaryRouteCall=inactiveReport;
            UnitCommandPathRuntime.BeginTemporaryFinalValidation();
            UnitCommandPathRuntime.RememberTemporaryFinalEdge(5,80100,80101,2,AssassinTransitionKind.ClimbUp,true,578,99,"fixture");
            long inactiveBytes=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<1000;i++) {
                UnitCommandPathRuntime.BeginTemporaryFinalValidation();
                UnitCommandPathRuntime.RememberTemporaryFinalEdge(5,80100,80101,2,AssassinTransitionKind.ClimbUp,true,578,99,"fixture");
            }
            Check(GC.GetAllocatedBytesForCurrentThread()==inactiveBytes&&inactiveReport.FinalValidatedEdges==null,
                "no registered observer: final evidence allocates nothing");
            UnitCommandPathRuntime.temporaryRouteCall=null;
            RouteTilePolicySnapshot snapshot=new RouteTilePolicySnapshot(new byte[9][],42);
            bool fail=false;
            var acceptance=new TemporaryGateRouteAcceptance(new BepInEx.Logging.ManualLogSource(),()=>fail?throw new Exception("fixture"):snapshot);
            TemporaryGateRouteAcceptanceBridge.Register(acceptance);
            foreach(bool throwObserver in new[]{false,true}) {
                var external=new CompatibleObserver{Throw=throwObserver};
                var delivery=new UnitCommandPathRuntime.TemporaryRouteReport {Observer=external,Token=new object(),Player=5,
                    ExactWeightedPublished=true,FinalValidationPassed=true,FinalValidationPublished=true,
                    FinalValidatedEdges=new Dictionary<long,UnitCommandPathRuntime.TemporaryValidatedEdge>{{80100L*8+2,
                        new UnitCommandPathRuntime.TemporaryValidatedEdge{Player=5,From=80100,To=80101,Direction=2,Movement=AssassinTransitionKind.ClimbUp,Allowed=true,Gate=578,Global=99}}}};
                UnitCommandPathRuntime.ReportTemporaryFinalEdge(delivery,80100,80101,2);
                Check(external.Edges==1&&external.Decisions==1&&!external.Prepared,"public RouteEdge exactly once even when optional evidence throws");
            }
            var producer=new Pathfinding.WeightedProducer();
            foreach(int nodes in new[]{1,2,8}) { Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); producer.Emit(acceptance,nodes); acceptance.End(); Check(Contains("checked=1,violated=0,unclear=0"),"actual weighted producer: nodes -> edges including stationary"); }
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); producer.Emit(acceptance,3,true,true); acceptance.End(); Check(Contains("kind=assassin-weighted-cache,result=checked") && Contains("climbEdges=1"),"cache and climb retained");
            var masks=new byte[9][]; masks[5]=new byte[320800]; Array.Fill(masks[5],(byte)255); masks[5][80100]&=unchecked((byte)~4);
            var owners=new GateEdgeOwnership[9]; owners[5]=new GateEdgeOwnership(); owners[5].Record(80100,2,578);
            snapshot=new RouteTilePolicySnapshot(masks,43,edgeOwners:owners,gateIdentities:new Dictionary<int,RouteTilePolicySnapshot.GateIdentity>{{578,new RouteTilePolicySnapshot.GateIdentity(99,2,0)}});
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); producer.Emit(acceptance,3); acceptance.End(); Check(Contains("violated=1") && Contains("gate=578/attribution=exact"),"blocked passage exact gate");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); APIShared.AssassinPathAPI.Movement=APIShared.AssassinTransitionKind.ClimbUp;
            GameTileManagerAPI.Instance.Buildings[80101]=578;
            producer.Emit(acceptance,2,climb:true); acceptance.End();
            Check(Contains("permittedClimbRoutes=1") && Contains("violated=0") && Contains("permittedClimbEdges=1"), "proven weighted climb preserves masked roof access");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); APIShared.AssassinPathAPI.Movement=AssassinTransitionKind.Unknown;
            var functional=acceptance.BeginAssassin(5,0,100,100,101,100);
            acceptance.ObserveAssassinDecision(functional,5,80100,80101,2,true,AssassinTransitionKind.ClimbUp,true,578,99,"identity=verified,fallbackEndpointAndSurface=True");
            acceptance.EndAssassin(functional,5,1,1,"weighted-staged-exact",false,2,0);acceptance.End();
            Check(Contains("permittedClimbRoutes=1")&&Contains("firstFunctionalClimb=")&&Contains("checked=1"),"actual functional climb evidence supersedes an inconclusive read-only approximation");
            // Replay final-output provenance through the actual main-mod adapter and testmod observer.
            // Native mode94 output deliberately receives no published event, even after validation.
            for(int repeat=0;repeat<40;repeat++) foreach(string mode in new[]{"exact","native-mode94","failed","different-edge","different-player","new-validation","snapshot","identity","nested"}) {
                Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin();
                var savedPolicy=snapshot;
                var final=acceptance.BeginRoute(5,37,9,1,12,73,100,100,101,100,"");
                var report=new UnitCommandPathRuntime.TemporaryRouteReport { Observer=acceptance,Token=final,Player=5,NativeResult=1 };
                UnitCommandPathRuntime.temporaryRouteCall=report;
                UnitCommandPathRuntime.BeginTemporaryFinalValidation();
                UnitCommandPathRuntime.RememberTemporaryFinalEdge(mode=="different-player"?2:5,80100,mode=="different-edge"?80102:80101,2,
                    AssassinTransitionKind.ClimbUp,true,578,99,"identity=verified");
                UnitCommandPathRuntime.ReportTemporaryAssassinStage("route-validation",mode=="failed"?"rejected":"passed","validationPhase=post-native-builder");
                if(mode!="native-mode94") UnitCommandPathRuntime.ReportTemporaryAssassinStage("handoff","published","");
                if(mode=="new-validation") UnitCommandPathRuntime.BeginTemporaryFinalValidation();
                if(mode=="nested") {
                    UnitCommandPathRuntime.temporaryRouteCall=new UnitCommandPathRuntime.TemporaryRouteReport {Observer=acceptance,Token=new object(),Player=5,NativeResult=1};
                    UnitCommandPathRuntime.BeginTemporaryFinalValidation();
                    UnitCommandPathRuntime.temporaryRouteCall=report;
                }
                UnitCommandPathRuntime.ReportTemporaryFinalEdge(report,80100,80101,2);
                if(mode=="snapshot") snapshot=new RouteTilePolicySnapshot(new byte[9][],999);
                if(mode=="identity") GameBuildingManagerAPI.Instance.Building->r_GlobalId=100;
                acceptance.EndRoute(final,"decoded",1);acceptance.End();
                bool publicationProven=mode=="exact"||mode=="nested";
                Check(Contains(publicationProven?"checked=1,violated=0,unclear=0":"checked=0,violated=0,unclear=1"),"final weighted provenance: "+mode);
                if(publicationProven) Check(Contains("validatedWeightedPublishedEdges=1")&&Contains("permittedClimbEdges=1"),"functional movement retained");
                snapshot=savedPolicy;GameBuildingManagerAPI.Instance.Building->r_GlobalId=99;
                UnitCommandPathRuntime.temporaryRouteCall=null;
            }
            APIShared.AssassinPathAPI.Movement=AssassinTransitionKind.ClimbUp;
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); GameTileManagerAPI.Instance.Buildings[80101]=579;
            producer.Emit(acceptance,2,climb:true); acceptance.End();
            Check(Contains("permittedClimbRoutes=0") && Contains("mask-overlap-movement-unproven"), "neighbor gate endpoint cannot prove a climb across this gate mask");
            GameTileManagerAPI.Instance.Buildings[80101]=578;
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin();
            var changing=acceptance.BeginAssassin(5,37,100,100,101,100); acceptance.AssassinEdge(changing,5,80100,80101,2,true);
            GameBuildingManagerAPI.Instance.Building->r_GlobalId=100; acceptance.EndAssassin(changing,5,1,1,"fixture",false,2,0); acceptance.End();
            Check(Contains("checked=0") && Contains("permittedClimbRoutes=0"), "gate reuse after climb observation is never a pass");
            GameBuildingManagerAPI.Instance.Building->r_GlobalId=99;
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin();
            changing=acceptance.BeginAssassin(5,37,100,100,101,100); acceptance.AssassinEdge(changing,5,80100,80101,2,true);
            GameBuildingManagerAPI.Instance.Building->r_CapturedByPlayerId=5; acceptance.EndAssassin(changing,5,1,1,"fixture",false,2,0); acceptance.End();
            Check(Contains("checked=0") && Contains("permittedClimbRoutes=0"), "capture during synchronous observation is not a confirmed climb");
            GameBuildingManagerAPI.Instance.Building->r_CapturedByPlayerId=0;
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); producer.Emit(acceptance,2,climb:false); acceptance.End();
            Check(Contains("mask-overlap-movement-unproven") && Contains("violated=0"), "mere native climb compatibility is not proof");
            APIShared.AssassinPathAPI.Movement=APIShared.AssassinTransitionKind.Ground;
            snapshot=new RouteTilePolicySnapshot(new byte[9][],44);
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); producer.Emit(acceptance,0); producer.Emit(acceptance,0,flood:true,continuation:1); acceptance.End(); Check(Contains("unclear=1") && Contains("positive-without-materialized-route"),"positive without path unclear; flood not a route failure");
            acceptance.Begin(); var old=acceptance.BeginAssassin(5,0,100,100,101,100); acceptance.AssassinEdge(old,5,80100,80101,2,false); snapshot=new RouteTilePolicySnapshot(new byte[9][],45);
            acceptance.EndAssassin(old,5,1,1,"fixture",false,2,0); acceptance.End(); Check(Contains("unclear:snapshot-changed"),"snapshot change");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); old=acceptance.BeginAssassin(5,0,100,100,101,100); acceptance.End(); acceptance.Begin(); acceptance.AssassinEdge(old,5,80100,80101,2,false); acceptance.EndAssassin(old,5,1,1,"fixture",false,2,0); acceptance.End(); Check(Contains("unclear:map-epoch-changed"),"map epoch despite same snapshot reference");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); foreach(int tribe in new[]{0,-1,4500}) acceptance.RaidMove(5,tribe,true,100,100,1); acceptance.End(); Check(GameTribeManagerAPI.Instance.InvalidReads==0,"no invalid Tribe lookup");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.WithFrame(); Check(runtime.Invoke()==3,"frame without moat plan"); acceptance.End(); Check(Contains("kind=assassin-published,result=checked"),"packed publication independent of moat plan");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(); acceptance.End(); Check(Contains("kind=assassin-published,result=checked"),"audited buffer identity without frame");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); GameUnitManagerAPI.Instance.Unit->r_TribeId=37; GameUnitManagerAPI.Instance.Unit->r_UnitChimp=1; acceptance.Begin(); runtime.Invoke(); acceptance.End(); Check(Contains("role=3,kind=raid-published,result=checked"),"raid route classified by exact generation");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); GameUnitManagerAPI.Instance.Unit->r_TribeId=37; acceptance.Begin(); runtime.Invoke(change:()=>GameTribeManagerAPI.Instance.Tribe->r_GlobalId=10); acceptance.End(); Check(Contains("tribe-identity-changed"),"reused Tribe identity"); GameTribeManagerAPI.Instance.Tribe->r_GlobalId=9;
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(change:()=>GameUnitManagerAPI.Instance.Unit->r_GlobalId=13); acceptance.End(); Check(Contains("unit-or-call-identity-changed"),"reused unit identity");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); runtime.PartialTarget(); acceptance.Begin(); runtime.Invoke(); acceptance.End(); Check(Contains("partial-endpoint"),"partial native path not passed");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); runtime.UnknownBuffer(); acceptance.Begin(); runtime.Invoke(); acceptance.End(); Check(Contains("unit-buffer-mismatch"),"unknown buffer rejected before copying");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); runtime.WithFrame(true); acceptance.Begin(); runtime.Invoke(); acceptance.End(); Check(Contains("stale-or-skipped-unit-frame"),"skipped frame not observed or mutated");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(result:0); acceptance.End(); Check(Contains("negativeSearches=1") && Contains("unclear=0"),"known negative separate from unknown route");
            int before=runtime.Calls; runtime.Reset(); acceptance.Begin(); fail=true; Check(runtime.Invoke()==3 && runtime.Calls==before+1,"diagnostic exception leaves native call exactly once"); fail=false; acceptance.End(); Check(TemporaryGateRouteAcceptanceBridge.Failures>0,"diagnostic exception counted");
            Check(GameTribeManagerAPI.Instance.InvalidReads==0,"all paths avoid invalid Tribe reads");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); before=runtime.Calls; runtime.Invoke(change:()=>runtime.Invoke()); acceptance.End(); Check(runtime.Calls==before+2 && Contains("checked=2"),"nested publications exactly match native calls");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(change:()=>GameUnitManagerAPI.Instance.Unit->r_ControllableForPlayerId=0x0105); acceptance.End(); Check(Contains("unit-or-call-identity-changed"),"full control WORD, not only low byte");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); old=acceptance.BeginAssassin(5,37,100,100,101,100); acceptance.AssassinEdge(old,5,80100,80101,2,false); GameTribeManagerAPI.Instance.Tribe->r_GlobalId=10; acceptance.EndAssassin(old,5,1,1,"fixture",false,2,0); acceptance.End(); Check(Contains("tribe-identity-changed") && Contains("checked=0"),"weighted Tribe generation change is not a pass"); GameTribeManagerAPI.Instance.Tribe->r_GlobalId=9;
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(change:()=>searchWrapper.Invoke(runtime.Context)); acceptance.End();
            Check(Contains("nestedAssassinCalls=1,targetSearches=1,floods=0,continuations=0,weightedPublications=1") && Contains("reconstructionRelaxation=active"),
                "actual search wrapper correlates nested weighted publication and logical relaxation");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(change:()=>{
                searchWrapper.Invoke(runtime.Context,continuation:1,flood:true); searchWrapper.Invoke(runtime.Context); }); acceptance.End();
            Check(Contains("nestedAssassinCalls=2,targetSearches=1,floods=1,continuations=1"),"flood/continuation and target counted separately without search history");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(change:()=>{
                searchWrapper.Throw=true; try {searchWrapper.Invoke(runtime.Context);} catch(InvalidOperationException){} finally {searchWrapper.Throw=false;} }); acceptance.End();
            Check(Contains("completed=False") && Contains("weightedPublications=0"),"native exception paired without false publication");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(change:()=>{
                runtime.Invoke(change:()=>searchWrapper.Invoke(runtime.Context)); searchWrapper.Invoke(runtime.Context); }); acceptance.End();
            Check(Shared.DebugLogHelper.Lines.FindAll(s=>s.Contains("kind=assassin-published,result=checked")).Exists(s=>s.Contains("count=2")) &&
                Contains("nestedAssassinCalls=1"),"nested publication restores parent correlation without leaking child count");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(); acceptance.End();
            Check(Contains("fieldOrigin=unknown-preexisting-field") && Contains("firstSearch=[none]"),"previous calls never manufacture older field origin");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); *(int*)((byte*)runtime.Context+0x94)=1;
            acceptance.Begin(); before=runtime.Calls; runtime.Invoke(profile:0,change:()=>runtime.RejectForTest("output-mode94")); acceptance.End();
            Check(runtime.Calls==before+1 && Contains("secondaryGroundFlag94=1/1") && Contains("builderArgument3Raw=0") &&
                Contains("secondaryGroundPassEntryEligible=True") && Contains("secondaryGroundPassExecution=not-observed") &&
                Contains("nativeBuilderReturn=3,nativeOutputEdges=3,effectiveBuilderReturn=3"),"secondary-pass eligibility is not invented execution evidence");
            Check(Contains("publication-rejected,result=source=single-unit/unsupported-output-mode/output-mode94") &&
                Contains("publicationCall="),"precise mode rejection keeps synchronous unit provenance");
            *(int*)((byte*)runtime.Context+0x94)=0;
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin();
            runtime.Invoke(change:()=>runtime.RejectForTest("unit-global")); acceptance.End();
            Check(Contains("identity-or-request/unit-global"),"identity conflicts stay separate from output modes");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin();
            runtime.Invoke(change:()=>runtime.RejectForTest("output-pointer")); acceptance.End();
            Check(Contains("publication-prerequisite/output-pointer"),"publication prerequisites remain separate");
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); Pathfinding.AssassinPathfindingRuntime.TemporaryReconstructionRelaxation="inactive";
            acceptance.Begin(); runtime.Invoke(); acceptance.End(); Check(Contains("reconstructionRelaxation=inactive"),"inactive relaxation preserved in aggregate dimensions");
            Pathfinding.AssassinPathfindingRuntime.TemporaryReconstructionRelaxation="active";
            *GameBuildingManagerAPI.Instance.Building=new GameBuilding {r_GlobalId=99,r_BuildingType=45,r_PlayerIdOwner=2,r_AliveState=2};
            masks=new byte[9][]; masks[5]=new byte[320800]; Array.Fill(masks[5],(byte)255); masks[5][80100]&=unchecked((byte)~4);
            snapshot=new RouteTilePolicySnapshot(masks,46,edgeOwners:owners,gateIdentities:new Dictionary<int,RouteTilePolicySnapshot.GateIdentity>{{578,new RouteTilePolicySnapshot.GateIdentity(99,2,0)}});
            GameTileManagerAPI.Instance.Buildings[80103]=578; GameTileManagerAPI.Instance.Buildings[80101]=578;
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); GameUnitManagerAPI.Instance.Unit->r_TribeId=37; GameTribeManagerAPI.Instance.StorageRole=11;
            acceptance.Begin(); runtime.Invoke(); acceptance.End();
            Check(Contains("group=siege-assassins") && Contains("climb=unknown") && Contains("climbEdges=unknown") &&
                Contains("meaning=gate-endpoint-approach-or-interior") && Contains("edgeIndex=0") && Contains("surfaceRaw=100/100"),
                "native endpoint, exact siege identity and raw surface never assert climbing");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin();
            var packed=acceptance.BeginRoute(5,37,9,1,12,73,100,100,103,100,"command=AttackBuilding,buildingOrUnit=578/99");
            acceptance.RouteEdge(packed,80100,80101,2); acceptance.RouteEdge(packed,80101,80102,2); acceptance.RouteEdge(packed,80102,80103,2);
            acceptance.EndRoute(packed,"decoded",3); acceptance.End();
            Check(Contains("meaning=gate-attack-order-cut-overlap"),"verified gate attack order distinguished from passage");
            GameTileManagerAPI.Instance.Buildings.Remove(80103);
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(); acceptance.End();
            Check(Contains("meaning=blocked-cut-crossing-purpose-unknown") && Contains("nativeAcceptedBranch=not-observed"),"through-cut does not invent accepted native branch");
            Check(Contains("suspectedNativeGroundRoutes=1") && Contains("violated=0") && Contains("confirmedGroundEdges=0") &&
                Contains("suspected-ground-overlap-native-branch-unproven"),"packed live ground classification is suspicion, never execution proof");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin();
            var proven=acceptance.BeginAssassin(5,37,100,100,103,100);
            acceptance.AssassinEdge(proven,5,80100,80101,2,false); acceptance.AssassinEdge(proven,5,80101,80102,2,false); acceptance.AssassinEdge(proven,5,80102,80103,2,false);
            acceptance.EndAssassin(proven,5,1,1,"fixture",false,4,0); acceptance.End();
            Check(Contains("violated=1") && Contains("confirmedGroundEdges=1") && Contains("suspectedNativeGroundRoutes=0"),"weighted ground violation stays confirmed");
            // Replay only the logged edge coordinates/directions, not a fabricated historical distance field.
            foreach(var historical in new[]{(From:96591,To:95971,Direction:1),(From:264634,To:265107,Direction:4)}) {
                var hm=new byte[9][];hm[5]=new byte[320800];Array.Fill(hm[5],(byte)255);hm[5][historical.From]&=unchecked((byte)~(1<<historical.Direction));
                var ho=new GateEdgeOwnership[9];ho[5]=new GateEdgeOwnership();ho[5].Record(historical.From,historical.Direction,578);
                var priorSnapshot=snapshot;
                snapshot=new RouteTilePolicySnapshot(hm,47,edgeOwners:ho,gateIdentities:new Dictionary<int,RouteTilePolicySnapshot.GateIdentity>{{578,new RouteTilePolicySnapshot.GateIdentity(99,2,0)}});
                Shared.DebugLogHelper.Lines.Clear();acceptance.Begin();
                var replay=acceptance.BeginRoute(5,37,9,1,12,73,0,0,1,0,"historicalField=not-reconstructed");
                acceptance.RouteEdge(replay,historical.From,historical.To,historical.Direction);acceptance.EndRoute(replay,"decoded",1);acceptance.End();
                Check(Contains("suspectedNativeGroundRoutes=1") && Contains("violated=0") && Contains("from="+historical.From+",to="+historical.To),"logged gate 58/727 edge assessed without invented native branch");
                snapshot=priorSnapshot;
            }
            Shared.DebugLogHelper.Lines.Clear(); runtime.Reset(); acceptance.Begin(); runtime.Invoke(change:()=>GameBuildingManagerAPI.Instance.Building->r_GlobalId=100); acceptance.End();
            // Identity is captured at edge inspection: a pre-edge change is visible raw, not an invented stale snapshot identity.
            Check(Contains("gateLive=578/100"),"live gate identity explicitly read at inspection");
            GameBuildingManagerAPI.Instance.Building->r_GlobalId=99;
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); packed=acceptance.BeginRoute(5,37,9,1,12,73,100,100,103,100,"");
            acceptance.RouteEdge(packed,80100,80101,2); GameBuildingManagerAPI.Instance.Building->r_GlobalId=101;
            acceptance.EndRoute(packed,"decoded",1); acceptance.End();
            Check(Contains("unclear:invalid-edge-or-player") && Contains("checked=0"),"gate ID reuse during observation cannot pass");
            GameTribeManagerAPI.Instance.StorageRole=183;
            GameTileManagerAPI.Instance.Buildings.Clear(); GameBuildingManagerAPI.Instance.Building->r_GlobalId=99;
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); runtime.Reset();
            runtime.Invoke(source:"E32B0-reconstruction"); acceptance.End();
            Check(Contains("builderSource=E32B0-reconstruction") && Contains("fieldOrigin=unknown-preexisting-field"),"reconstruction source is explicit; field origin remains unknown");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); int routeCallsBefore=runtime.Calls;
            for(int gate=100;gate<140;gate++) {
                GameBuildingManagerAPI.Instance.BuildingId=gate;
                var varyingOwners=new GateEdgeOwnership[9]; varyingOwners[5]=new GateEdgeOwnership(); varyingOwners[5].Record(80100,2,gate);
                snapshot=new RouteTilePolicySnapshot(masks,(ulong)gate,edgeOwners:varyingOwners,gateIdentities:new Dictionary<int,RouteTilePolicySnapshot.GateIdentity>{{gate,new RouteTilePolicySnapshot.GateIdentity(99,2,0)}});
                runtime.Reset(); runtime.Invoke();
            }
            acceptance.End();
            Check(Contains("checked=0,violated=0,unclear=40") && Contains("suspectedNativeGroundRoutes=40") && Shared.DebugLogHelper.Lines.FindAll(s=>s.Contains("kind=mask-overlap,")).Count==40 &&
                runtime.Calls==routeCallsBefore+40,"more than 32 exact gates counted without event cap or extra native calls");
            GameBuildingManagerAPI.Instance.BuildingId=578;
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); int missingReads=GameTribeManagerAPI.Instance.Reads;
            var unattributed=acceptance.BeginAssassin(0,0,100,100,101,100); acceptance.EndAssassin(unattributed,0,1,1,"unresolved-player",false,0,0); acceptance.End();
            Check(Contains("unattributedSearches=1") && Contains("unclear=0") && Contains("context-not-assigned/no-route-inspected") && GameTribeManagerAPI.Instance.Reads==missingReads,
                "unassigned searches preserve native results and never assert a failed human route");
            // Actual scope and evidence callbacks: no additional path search or persistent correlation.
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin();
            int queryReads=GameUnitManagerAPI.Instance.Reads;
            object outer=Pathfinding.UnitCommands.UnitCommandPathRuntime.BeginTemporaryAssassinScope("group-move",37,3,103,100);
            object inner=Pathfinding.UnitCommands.UnitCommandPathRuntime.BeginTemporaryAssassinScope("building-query",37,2,578,1);
            Check(Pathfinding.UnitCommands.UnitCommandPathRuntime.CaptureTemporaryAssassinSource().Contains("source=building-query"),"inner building query overrides group provenance");
            runtime.Search();
            Pathfinding.UnitCommands.UnitCommandPathRuntime.EndTemporaryAssassinScope(inner,true,0);
            Check(Pathfinding.UnitCommands.UnitCommandPathRuntime.CaptureTemporaryAssassinSource().Contains("source=group-move"),"nested scope restores parent");
            Pathfinding.UnitCommands.UnitCommandPathRuntime.EndTemporaryAssassinScope(outer,true,7);
            Check(Pathfinding.UnitCommands.UnitCommandPathRuntime.CaptureTemporaryAssassinSource()=="source=unknown","no later order inherits a completed scope");
            acceptance.End();
            Check(Contains("assassin-synchronous-order")&&Contains("source=building-query")&&Contains("return=7")&&Contains("searches=1"),"both synchronous orders report their actual nested search and return");
            Check(GameUnitManagerAPI.Instance.Reads==queryReads,"scope evidence does not inspect units");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin();
            var detailToken=acceptance.BeginAssassin(5,0,100,100,101,100);
            acceptance.ObserveAssassinStage(detailToken,0,"policy-entry","captured","policyGeneration=19");
            acceptance.ObserveAssassinStage(detailToken,5,"search-entry","entered","source=building-query,tribe=37");
            acceptance.ObserveAssassinStage(detailToken,5,"search-exit","weighted-exact-fallback","native=1,effective=1,requestReason=missing-output-context");
            acceptance.EndAssassin(detailToken,5,1,1,"weighted-exact-fallback",false,0,0);acceptance.End();
            Check(Contains("source=building-query/weighted-exact-fallback/reason=missing-output-context")&&Contains("policyGeneration=19"),"fallback reason, source and generation form one completed search record");
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin();
            for(int i=0;i<1000;i++) acceptance.ObserveAssassinStage(null,5,"handoff","published","source=single-unit,unit="+i);
            acceptance.End();
            Check(Contains("kind=assassin-handoff,result=source=single-unit/published,count=1000"),"varying unit IDs do not split aggregate keys or lose events");
            // Observe actual entry/output callbacks on unmasked captured geometry, including native uncertainty.
            GameBuildingManagerAPI.Instance.BuildingId=578;
            *GameBuildingManagerAPI.Instance.Building=new GameBuilding {r_GlobalId=99,r_BuildingType=45,r_PlayerIdOwner=2,r_AliveState=2};
            *GameTribeManagerAPI.Instance.Tribe=new GameTribe {r_GlobalId=9,r_PlayerIdOwner=5};
            var allGateEdges=new GateEdgeOwnership(); allGateEdges.Record(80100,2,578);
            Func<int,RouteTilePolicySnapshot> gateState=c=>new RouteTilePolicySnapshot(new byte[9][],(ulong)(100+c),
                gateIdentities:new Dictionary<int,RouteTilePolicySnapshot.GateIdentity>{{578,new RouteTilePolicySnapshot.GateIdentity(99,2,c)}},diagnosticGateEdges:allGateEdges);
            Shared.DebugLogHelper.Lines.Clear(); acceptance.Begin(); snapshot=gateState(0); acceptance.ObservePolicyPublication(snapshot,11);
            var prior=acceptance.BeginAssassin(5,37,100,100,101,100);
            acceptance.ObserveAssassinDecision(prior,5,80100,80101,2,true,AssassinTransitionKind.Ground,true,0,0,"existing-weighted-ordinary-decision");
            acceptance.EndAssassin(prior,5,1,1,"weighted-published",false,2,0);
            acceptance.ObserveCapture(578,5,false); acceptance.ObserveCapture(578,5,true);
            GameBuildingManagerAPI.Instance.Building->r_CapturedByPlayerId=5; snapshot=gateState(5); acceptance.ObservePolicyPublication(snapshot,14);
            acceptance.ObserveCapture(578,5,true); // the actual late post must not rearm transition
            var after=acceptance.BeginAssassin(5,37,100,100,101,100);
            acceptance.ObserveAssassinDecision(after,5,80100,80101,2,true,AssassinTransitionKind.Ground,true,0,0,"existing-weighted-ordinary-decision");
            acceptance.EndAssassin(after,5,1,1,"weighted-published",false,2,0);
            var nativeAfter=acceptance.BeginRoute(5,37,9,1,12,0x49,100,100,101,100,"fresh-ground-command");
            acceptance.ObserveAssassinStage(nativeAfter,5,"handoff","published","source=single-unit");
            acceptance.RouteEdge(nativeAfter,80100,80101,2); acceptance.EndRoute(nativeAfter,"decoded",1);
            var during=acceptance.BeginAssassin(5,37,100,100,101,100);
            acceptance.ObserveAssassinDecision(during,5,80100,80101,2,true,AssassinTransitionKind.Ground,true,0,0,"existing-weighted-ordinary-decision");
            acceptance.ObserveCapture(578,2,false); snapshot=gateState(2); GameBuildingManagerAPI.Instance.Building->r_CapturedByPlayerId=2;
            acceptance.ObservePolicyPublication(snapshot,15); acceptance.EndAssassin(during,5,1,1,"weighted-published",false,2,0);
            var savedSnapshot=snapshot;
            foreach(var unavailable in new RouteTilePolicySnapshot[]{null,RouteTilePolicySnapshot.Empty})
            {
                snapshot=unavailable;
                var missing=acceptance.BeginRoute(5,37,9,1,12,0x49,100,100,101,100,"missing-snapshot-probe");
                acceptance.ObserveAssassinStage(missing,5,"handoff","probe","source=single-unit,missingSnapshotProbe=True");
            }
            snapshot=savedSnapshot;
            acceptance.End();
            Check(Contains("phase=before-capture/source=assassin-weighted-fresh"),"actual weighted route before capture");
            Check(Contains("phase=after-confirmed-publication/source=assassin-weighted-fresh") && Contains("Ground/groundMaskAllowed=True"),"captured ground edge remains visible and allowed");
            Check(Contains("phase=after-confirmed-publication/source=assassin-published") && Contains("packed-movement-unproven"),"native bytes never prove climb execution");
            Check(Contains("phase=transition/source=assassin-weighted-fresh") && Contains("routeVerdict=unclear"),"publication during synchronous route cannot pass");
            Check(Contains("policyGeneration=14,generationSource=route-entry-snapshot"),"owned route supplies entry generation without policy-entry observer");
            Check(Contains("missingSnapshotProbe=True")&&Contains("policyGeneration=unknown"),"absent and empty snapshots do not invent an entry generation");
            Check(Contains("entryGeneration=14")&&Contains("endGeneration=15")&&Contains("started=[mono=")&&Contains("emittedUtc="),"real observation time separate from aggregate emission");
            Check(Contains("kind=capture-event")&&Contains("capturingPlayer=5")&&Contains("selfCapturer=True"),"capture and subsequent publication are explicit");
            // One route touches a blocked foreign gate and an allowed own/captured gate.
            GameBuildingManagerAPI.Instance.BuildingId=578; GameBuildingManagerAPI.Instance.Building->r_CapturedByPlayerId=0;
            var mixedOwners=new GateEdgeOwnership[9];mixedOwners[5]=new GateEdgeOwnership();mixedOwners[5].Record(80100,2,578);
            var mixedGeometry=new GateEdgeOwnership();mixedGeometry.Record(80100,2,578);mixedGeometry.Record(80101,2,579);
            snapshot=new RouteTilePolicySnapshot(masks,800,edgeOwners:mixedOwners,
                gateIdentities:new Dictionary<int,RouteTilePolicySnapshot.GateIdentity>{{578,new RouteTilePolicySnapshot.GateIdentity(99,2,0)},{579,new RouteTilePolicySnapshot.GateIdentity(100,5,5)}},diagnosticGateEdges:mixedGeometry);
            GameTileManagerAPI.Instance.Buildings[80100]=578;
            Shared.DebugLogHelper.Lines.Clear();acceptance.Begin();acceptance.ObservePolicyPublication(snapshot,30);
            var mixed=acceptance.BeginRoute(5,37,9,1,12,0x49,100,100,102,100,"fixture-two-gates");
            acceptance.RouteEdge(mixed,80100,80101,2);acceptance.RouteEdge(mixed,80101,80102,2);
            // Fixture supplies the second live identity during completion, as the API lookup would.
            GameBuildingManagerAPI.Instance.Additional=(GameBuilding*)Marshal.AllocHGlobal(sizeof(GameBuilding));
            *GameBuildingManagerAPI.Instance.Additional=new GameBuilding {r_GlobalId=100,r_BuildingType=45,r_PlayerIdOwner=5,r_CapturedByPlayerId=5,r_AliveState=2};
            acceptance.EndRoute(mixed,"decoded",2);acceptance.End();
            Check(Shared.DebugLogHelper.Lines.Exists(l=>l.Contains("kind=gate-route-timing")&&l.Contains("gate=578/")&&l.Contains("gateVerdict=suspected-native-ground-overlap")),"blocked gate retains its own suspect assessment");
            Check(Shared.DebugLogHelper.Lines.Exists(l=>l.Contains("kind=gate-route-timing")&&l.Contains("gate=579/")&&l.Contains("gateVerdict=access-permitted")&&l.Contains("gateSuspectedNativeGround=0")),"allowed gate does not inherit the route's other gate suspicion");
            Marshal.FreeHGlobal((IntPtr)GameBuildingManagerAPI.Instance.Additional);GameBuildingManagerAPI.Instance.Additional=null;
            Shared.DebugLogHelper.Lines.Clear();acceptance.Begin();int beforeMissing=GameUnitManagerAPI.Instance.Reads;
            for(int i=0;i<1000;i++)acceptance.BeginRoute(0,0,0,0,0,-1,-1,-1,-1,-1,"unit-buffer-mismatch");
            acceptance.End();Check(Contains("unobservedPublications=1000")&&Contains("unclear=0")&&Contains("not-inspected/unit-buffer-mismatch,count=1000")&&GameUnitManagerAPI.Instance.Reads==beforeMissing,"unowned buffers count as unobserved coverage, no invented unit or SDK read");
            Shared.DebugLogHelper.Lines.Clear();acceptance.Begin();var correlation=new AttackOrderCorrelationDiagnostics {TemporaryAcceptance=acceptance};
            for(int i=0;i<1200;i++)correlation.Report(5,i%3==0?"unit":i%3==1?"move":null,i%2==0,i%4==0?0:1);
            correlation.Report(5,"unit",false,1,"BuildingApproach");correlation.Report(5,"unit",false,0,contextPlayer:2);
            acceptance.CompareBuilderTotals(1202,601);acceptance.End();Check(Contains("builderCounterAgreement=PASS")&&Contains("aiBuilderResults=1202,aiBuilderNegative=602,aiBuilderFilteredNegative=601"),"AI completion counts preserve exact failed/touched split across many identities");
            Check(Contains("source=building-query/unitType=CHIMP_TYPE_ARAB_ASSASIN")&&Contains("source=unknown/unitType=unknown")&&Contains("source=group-move/unitType=unknown"),"actual synchronous source extractor never guesses missing or conflicting identity");
            Check(Contains("gateCauseProven=false")&&Contains("aiClassification=entry-bound"),"native failure with filtered edges does not prove causal gate denial");
            Shared.DebugLogHelper.Lines.Clear();acceptance.Begin();correlation.Report(5,"unit",false,1);
            acceptance.CompareBuilderTotals(2,1);acceptance.End();
            Check(Contains("builderCounterAgreement=FAIL")&&Contains("ai-builder-counter-mismatch"),"missing AI callback cannot be called complete coverage");
            Check(new ActualStandaloneBuildings().RunInactive(),"inactive gate wrapper calls original once without scopes or observers");
            for(int mode=0;mode<3;mode++)foreach(bool originalFailure in new[]{false,true})foreach(bool observerFailure in new[]{false,true})
                Check(new ActualStandaloneBuildings().Run(mode,originalFailure,observerFailure),"actual current-owner original call/arguments/exception/cleanup preserved with optional context failures");
            snapshot=new RouteTilePolicySnapshot(masks,70,edgeOwners:owners,gateIdentities:new Dictionary<int,RouteTilePolicySnapshot.GateIdentity>{{578,new RouteTilePolicySnapshot.GateIdentity(99,2,0)}});
            GameBuildingManagerAPI.Instance.Building->r_PlayerIdOwner=2;GameBuildingManagerAPI.Instance.Building->r_CapturedByPlayerId=0;
            // BugfixesAndQoL tests the current retry producer. Exercise the gate observer
            // with both materialized routes and failed searches for every raid role.
            for (int role = 0; role < 6; role++)
            foreach (bool success in new[] { true, false })
            {
                Shared.DebugLogHelper.Lines.Clear();acceptance.Begin();runtime.Reset();
                GameTribeManagerAPI.Instance.StorageRole=180+role;
                GameUnitManagerAPI.Instance.Unit->r_TribeId=37;GameUnitManagerAPI.Instance.Unit->r_UnitChimp=1;
                acceptance.Raid(5,role,37,9,578,99,"fixture-candidate","AttackPoint","freshness=nativeSearchObserved,candidateIsNotRoute=true");
                int callsBefore = runtime.Calls;
                runtime.Invoke(success?5:0,()=> {
                    // Native-boundary output: south, east*3, north, a real geometric detour.
                    byte* path=*(byte**)((byte*)runtime.Context+0x155F60);path[0]=0x24;path[1]=0x22;path[2]=0;
                });
                acceptance.End();
                Check(runtime.Calls==callsBefore+1,"one simulated native publication per Raid result");
                Check(Contains("role="+role+",kind=raid-published,result="+(success?"checked":"negative-search-no-route")),"actual final route observer separates detour from failed route for every raid role");
                Check(Contains(success?"checked=1,violated=0":"checked=0,violated=0"),"attack point is never counted as checked route");
            }
            Shared.DebugLogHelper.Lines.Clear();acceptance.Begin();
            GameTribeManagerAPI.Instance.StorageRole=183;
            var savedBuilding=*GameBuildingManagerAPI.Instance.Building;
            for(int i=0;i<40;i++) {
                GameBuildingManagerAPI.Instance.Building->r_BuildingType=20;
                GameBuildingManagerAPI.Instance.Building->r_GlobalId=(uint)(99+i);
                for(int repeat=0;repeat<2;repeat++) {
                    acceptance.RaidOrder(5,37,9,578,(uint)(99+i),true,0,false);
                    acceptance.RaidOrder(5,37,9,578,(uint)(99+i),false,1,false);
                    acceptance.Raid(5,3,37,9,578,(uint)(99+i),"raid-command","NoAttackPoint","validation=nativeFirstBuildingGateFailed,freshness=nativeSearchObserved");
                    acceptance.Raid(5,3,37,9,578,(uint)(99+i),"raid-replacement-command","AttackPoint","validation=validFirstMeleePair");
                }
            }
            acceptance.RaidOrder(5,37,9,578,9999,true,0,true);
            acceptance.RaidOrder(5,0,9,578,99,true,0,false);
            acceptance.End();
            Check(Shared.DebugLogHelper.Lines.FindAll(l=>l.Contains("kind=raid-command,")&&l.Contains("quarry=578/")&&l.Contains("count=2,")).Count==40,"every quarry identity retains exact negative counts beyond 32 patterns");
            Check(Shared.DebugLogHelper.Lines.FindAll(l=>l.Contains("kind=raid-order-pre,")&&l.Contains("quarry=578/")&&l.Contains("count=2,")).Count==40,"raw incoming commands remain independently counted");
            Check(Contains("orderOrigin=outside-this-retarget")&&Contains("orderOrigin=raid-fix-replacement")&&Contains("nativeMovementAssignment=skipped-by-first-building-field-guard"),"native guard and existing replacement source are distinct");
            Check(Contains("targetIdentity=unverified,targetType=unknown")&&Contains("skipAtObserver=True")&&Contains("counterfactualWithoutRaidFix=not-measured"),"stale building cannot gain quarry classification or claim unmodified Vanilla");
            *GameBuildingManagerAPI.Instance.Building=savedBuilding;
            Shared.DebugLogHelper.Lines.Clear();acceptance.RaidOrder(5,37,9,578,99,true,0,false);
            Check(Shared.DebugLogHelper.Lines.Count==0,"inactive diagnostic does no order work");
            Console.WriteLine("PASS: "+assertions+" actual diagnostic path assertions; no moat-plan helper present in fixture.");
        } finally { runtime.DisposeFixture(); Marshal.FreeHGlobal((IntPtr)GameUnitManagerAPI.Instance.Unit); Marshal.FreeHGlobal((IntPtr)GameTribeManagerAPI.Instance.Tribe); Marshal.FreeHGlobal((IntPtr)GameBuildingManagerAPI.Instance.Building); }
    }
}

namespace APIShared.GateRouting.Native { internal static class FixtureNamespaceMarker {} }
