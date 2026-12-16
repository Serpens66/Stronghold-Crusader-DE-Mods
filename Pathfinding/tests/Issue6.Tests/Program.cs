using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

// Executes production queue entrypoints with boundary doubles (Issue 6 infinite patrol).
// No Unity/Noesis or native simulation is started; gameplay acceptance is separate.
string root = args.Length >= 1 ? Path.GetFullPath(args[0]) : Directory.GetCurrentDirectory();
bool baseline = args.Contains("--baseline");
string Read(string path)
{
    if (!baseline || path != "Pathfinding/src/CommandQueue/ExtendedShiftCommandQueueRuntime.cs")
        return File.ReadAllText(Path.Combine(root, path));
    var start = new System.Diagnostics.ProcessStartInfo("git") { WorkingDirectory=root, RedirectStandardOutput=true, UseShellExecute=false };
    // In this release the historical implementation still belonged to BugfixesAndQoL.
    start.ArgumentList.Add("show"); start.ArgumentList.Add("SerpsMods/v1.0.28:BugfixesAndQoL/src/ExtendedShiftCommandQueueRuntime.cs");
    using var process=System.Diagnostics.Process.Start(start);
    string source=process.StandardOutput.ReadToEnd();process.WaitForExit();
    if(process.ExitCode!=0)throw new Exception("Cannot load release baseline");return source;
}
CompilationUnitSyntax Parse(string text) => CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
string extenderDirectory = Environment.GetEnvironmentVariable("SHCDESE_EXTENDER_DIR") ??
    @"E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\BepInEx\plugins\000shcdese";
var extender = Assembly.LoadFrom(Path.Combine(extenderDirectory, "SHCDESE.dll"));
string EnumSource(string name)
{
    var type = extender.GetType("SHCDESE.Interop." + name) ?? extender.GetType("SHCDESE.Interop.Enums." + name, true);
    string fields = string.Join(",", type.GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(f => f.Name + "=" + Convert.ToInt64(f.GetRawConstantValue())));
    return "public enum " + name + " : " + Enum.GetUnderlyingType(type).FullName + " {" + fields + "}";
}
string enums = "using System; namespace SHCDESE.Interop {" + EnumSource("eGoods") + EnumSource("eChimps") + "}"
    + "namespace SHCDESE.Interop.Enums {" + EnumSource("TribePatrolMode") + EnumSource("TribeMoveType") + EnumSource("TribeAICommand") + "}";
var queueTree = Parse(Read("Pathfinding/src/CommandQueue/ExtendedShiftCommandQueueRuntime.cs"));
string[] names = { "HandleMoveChore", "HandleTargetOrderChore", "ShouldMarkOutgoingMultiplayerOrder", "OnMoveOrderCore",
    "AppendMovementWaypointCore", "TryEnqueueSynchronizedCommand", "CancelQueueForPatrol", "MaintainMultiplayerQueue",
    "DefersMoveOrder", "IsSinglePlayerShiftMove", "IsNativeMoveInProgress" };
string members = string.Join("\n", queueTree.DescendantNodes().OfType<MethodDeclarationSyntax>()
    .Where(m => names.Contains(m.Identifier.Text)).Select(m => m.ToFullString()));
members += queueTree.DescendantNodes().OfType<FieldDeclarationSyntax>()
    .SingleOrDefault(field => field.Declaration.Variables.Any(variable => variable.Identifier.Text == "AdmissionId"))?.ToFullString()
    ?? "const string AdmissionId = null;";
string queueDoubles = """
using System; using System.Collections.Generic; using System.Runtime.InteropServices;
using SHCDESE.Interop.Enums;
namespace SHCDESE.EventAPI { public enum EventHookPhase { Pre,Post } }
namespace SHCDESE.Interop {
 public struct GameTribe {}
 public struct GameUnit {
  public ushort r_AI_LastIssuedTribeCommand,r_AIState,r_PathPlanStateBitFlags,r_CurrentPathPlanIndex,r_PathPlanLength,r_MovementSubstep;
  public ushort r_NextTilePositionX2,r_NextTilePositionY2,r_CurrentTilePositionX,r_CurrentTilePositionY;
  public eChimps r_UnitChimp;
 }
}
namespace SHCDESE.EventAPI.Tribes {
 public class TribeIssueOrderMoveHereEventArgs {
  public SHCDESE.EventAPI.EventHookPhase Phase=SHCDESE.EventAPI.EventHookPhase.Pre;
  public int TribeId=7,TileX=10,TileY=20;public short IsPatrolPath;public bool IsNewOrder=true,SkipOriginalFunction;
  public TribeMoveType MoveType=TribeMoveType.DefaultInSync;public long ReturnValue;
 }
}
namespace Shared { internal static class MissionEvents { internal static bool ClockAvailable=true; internal static bool TryGetCurrentMapTick(out int tick){tick=0;return ClockAvailable;} } public static class CrashBreadcrumbDiagnostics { public static void Record(string m,int outcome=0){} }
 public static class DebugLogHelper { public static bool DiagnosticsEnabled => true;  public static void LogErrorLimited(object l,string p,string m){} } }
namespace APIShared.Units { internal static class UnitOrders {
 internal static bool Programmatic;
 internal static bool IsProgrammaticOrder(int id) => Programmatic && id == 7;
} }
namespace Pathfinding { static class PathfindingPlugin {internal const string PluginGuid="Pathfinding_Serp";} }
namespace Pathfinding.UnitCommands {
 static class UnitCommandPathAPI {
  public static bool FormationDispatchActive;
  internal static MoveRuntime Runtime=new();
  internal sealed class MoveRuntime {
   private TribeIssueOrderMoveHereEventArgs pending;
   internal void StageQueueMove(TribeIssueOrderMoveHereEventArgs args)=>pending=args;
   internal TribeIssueOrderMoveHereEventArgs ConsumeQueueMove(){var args=pending;pending=null;return args;}
  }
 }
 static class FormationMoveSupport { public static string Source; }
 static class SimulationAgreement {
  public static int Faults;
  public static (string Owner, string Feature, string Cause, long? Tick) LastFault;
  public static void ReportFault(string ownerGuid,string featureId,string causeCode,string message,Exception error=null,long? tick=null) {
   Faults++; LastFault=(ownerGuid,featureId,causeCode,tick);
  }
 }
 enum QueueCommandKind { Move }
 class QueueCommand { public QueueCommand(QueueCommandKind k,int x,int y,int mode){} }
 class RuntimeExpectedMove { public int TribeId;public RuntimeExpectedMove(int t,QueueCommand c,int expires){TribeId=t;} }
 unsafe partial class QueueFixture {
  __MEMBERS__
  const string NativeMoveChoreSource = "vanilla-chore-17";
  const ushort SettledMovementSubstep = 8;
  bool installed=true,internalDispatch=false,multiplayerSynchronizationReady=true,multiplayerMarkerFailureLogged;
  bool MultiplayerQueueAdmitted=true;
  bool IsMultiplayerReady=>multiplayerSynchronizationReady;
  bool FeatureEnabled=true,Multiplayer,Shift=true,Ai,Selected=true;int currentTick,ExpectedMoveChoreLifetimeTicks=2;
  object log;IntPtr choreModePointer,choreTribeIdPointer,choreCommandOrTileXPointer,choreMoveTypePointer,chorePatrolModePointer;
  List<RuntimeExpectedMove> expectedMoveChores=new(),expectedMoveEvents=new();HashSet<int> observedAttacks=new();
  Dictionary<int,int> queued=new(); int OriginalCalls,LastMarker,AppendCalls,DuplicateSignalChecks,ImmediateMoveCancellations; (int,int,ushort,ushort,int,short) Appended;
  Action<IntPtr,int,ushort,ushort,int,short> originalSharedAppend;
  Action originalSharedTarget;
  bool IsRealMultiplayer()=>Multiplayer;bool IsShiftPressed()=>Shift;bool IsAiOwnedAliveTribe(int id)=>Ai;
  bool IsLocalSelectedTribe(int id,out SHCDESE.Interop.GameTribe* tribe){tribe=null;return Selected;}
  bool TryGetAliveTribe(int id,out SHCDESE.Interop.GameTribe* tribe){tribe=null;return true;}
  bool TryApplyQueuedCommand(int id,SHCDESE.Interop.GameTribe* t,QueueCommand c){queued[id]=queued.GetValueOrDefault(id)+1;return true;}
  void CancelQueuesForTribeUnits(int id)=>queued.Remove(id);
  void CancelQueuesForMove(TribeIssueOrderMoveHereEventArgs args){ImmediateMoveCancellations++;CancelQueuesForTribeUnits(args.TribeId);}
  bool HasQueuedUnitInTribe(int id)=>queued.ContainsKey(id);
  bool TryConsumeExpectedMoveSignal(List<RuntimeExpectedMove> s,int id,QueueCommand c){DuplicateSignalChecks++;return false;}
  void RecordQueueFull(int id,QueueCommand c)=>throw new Exception("Unexpected queue full");
  bool ShouldLogUnexpectedOnce(string s)=>true;
  void LogMultiplayerMarkerFailure(string s,Exception e)=>throw new Exception(s,e);
  void InvokeOriginalMoveChore(int mode,ref bool entered){entered=true;OriginalCalls++;LastMarker=Marshal.ReadInt32(choreMoveTypePointer);}
  static void Check(bool b,string m){if(!b)throw new Exception(m);}
  public static void Run(){
   foreach(bool mp in new[]{false,true}) {
    var f=new QueueFixture{Multiplayer=mp}; f.queued[7]=3;f.queued[8]=2;
    f.expectedMoveChores.Add(new(7,null,0));f.expectedMoveEvents.Add(new(7,null,0));
    var a=new SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs{IsPatrolPath=(short)TribePatrolMode.PatrolInfinite,
      MoveType=(TribeMoveType)(mp?0x41:1)};
    f.OnMoveOrderCore(a);
    Check(!a.SkipOriginalFunction && (int)a.MoveType==1,"Patrol first order was consumed or marked");
    Check(f.queued[7]==3,"only native patrol completion replaces predecessor work");
    f.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=1});
    Check(!f.queued.ContainsKey(7)&&f.queued[8]==2&&f.expectedMoveChores.Count==0&&f.expectedMoveEvents.Count==0,"Stale queue/dedup state survived or another tribe was cleared");
    f.originalSharedAppend=(m,t,x,y,i,mode)=>{f.AppendCalls++;f.Appended=((int)m,t,x,y,i,mode);};
    for(int i=1;i<=3;i++)f.AppendMovementWaypointCore((IntPtr)123,7,(ushort)(10+i),(ushort)(20+i),i,(short)TribePatrolMode.PatrolInfinite);
    Check(f.AppendCalls==3&&f.Appended==(123,7,13,23,3,(short)TribePatrolMode.PatrolInfinite)&&!f.queued.ContainsKey(7),"Patrol points did not reach Vanilla unchanged");
    f.AppendMovementWaypointCore((IntPtr)123,7,14,24,4,(short)TribePatrolMode.PatrolOnce);
    Check(f.AppendCalls==3&&f.queued[7]==1,"Ordinary Shift waypoint stopped using the queue");
    var normal=new SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs{MoveType=(TribeMoveType)(mp?0x41:1)};
    f.OnMoveOrderCore(normal);Check(normal.SkipOriginalFunction&&f.queued[7]==2,"Ordinary queued move changed");
    f.Shift=false;
    var immediate=new SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs{MoveType=(TribeMoveType)1};
    f.OnMoveOrderCore(immediate);
    Check(f.queued[7]==2,"mutable Move Pre leaves predecessor work intact");
    f.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=0});
    Check(f.queued[7]==2,"rejected Move leaves predecessor work intact");
    f.OnMoveOrderCore(immediate);
    f.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=1});
    Check(!immediate.SkipOriginalFunction&&f.ImmediateMoveCancellations==1&&!f.queued.ContainsKey(7)&&f.queued[8]==2,
      "ordinary SP and unmarked MP moves use the admission-aware queue cancellation once");
   }
   if (__CURRENT__) {
    APIShared.Units.UnitOrders.Programmatic=true;
    try {
     var programmatic=new QueueFixture{Selected=false,Shift=true};programmatic.queued[7]=3;programmatic.queued[8]=2;
     var order=new SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs();
     programmatic.OnMoveOrderCore(order);
     Check(!order.SkipOriginalFunction && programmatic.queued[7]==3,"Programmatic move was captured by Shift or cleared work before dispatch");
     programmatic.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=0});
     Check(programmatic.queued[7]==3,"Refused programmatic move lost running work");
     programmatic.OnMoveOrderCore(order);
     programmatic.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=1});
     Check(programmatic.ImmediateMoveCancellations==1 && !programmatic.queued.ContainsKey(7) && programmatic.queued[8]==2,
       "Accepted programmatic move failed to retire only its own predecessor queue");
    } finally { APIShared.Units.UnitOrders.Programmatic=false; }
   }
   Shared.MissionEvents.ClockAvailable=false;
   var loading=new QueueFixture();var early=new SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs();
   loading.OnMoveOrderCore(early);Check(!early.SkipOriginalFunction&&loading.queued.Count==0,"Initialization must not partially enqueue without native time");
   loading.originalSharedAppend=(m,t,x,y,i,mode)=>loading.AppendCalls++;
   loading.AppendMovementWaypointCore((IntPtr)123,7,14,24,4,(short)TribePatrolMode.PatrolOnce);
   Check(loading.AppendCalls==1&&loading.queued.Count==0,"Unavailable clock preserves one original waypoint call");
   loading.Multiplayer=true;
   loading.AppendMovementWaypointCore((IntPtr)123,7,14,24,4,(short)TribePatrolMode.PatrolOnce);
   Check(loading.AppendCalls==1&&loading.queued.Count==0&&SimulationAgreement.Faults==1,
     "An admitted multiplayer waypoint with no clock reports the fault before calling Vanilla or enqueuing");
   Check(SimulationAgreement.LastFault==(PathfindingPlugin.PluginGuid,AdmissionId,"waypoint-tick-unavailable",null),
     "The waypoint clock failure identifies Pathfinding and the Shift feature without fabricating a current tick");
   Shared.MissionEvents.ClockAvailable=true;
   var marker=new QueueFixture{Multiplayer=true};IntPtr mem=Marshal.AllocHGlobal(24);
   try {
    marker.choreModePointer=mem;marker.choreTribeIdPointer=mem+4;marker.choreCommandOrTileXPointer=mem+8;
    marker.choreMoveTypePointer=mem+12;marker.chorePatrolModePointer=mem+16;
    Marshal.WriteInt32(mem,QueueNativeContract.ChorePackMode);Marshal.WriteInt32(mem+4,7);
    foreach(int patrol in new[]{(int)TribePatrolMode.PatrolInfinite,(int)TribePatrolMode.PatrolOnce,(int)TribePatrolMode.None}) {
     Marshal.WriteInt32(mem+12,1);Marshal.WriteInt32(mem+16,patrol);marker.HandleMoveChore();
     Check(marker.LastMarker==(patrol==(int)TribePatrolMode.PatrolInfinite?1:0x41),"Outgoing patrol/queue classification failed");
     Check(Marshal.ReadInt32(mem+12)==1,"Outgoing temporary marker not restored");
    }
   }finally{Marshal.FreeHGlobal(mem);}
  }
  public static void RunAgreement(){
   IntPtr mem=Marshal.AllocHGlobal(24);
   try {
    foreach(bool agreed in new[]{false,true}) {
     // The second peer fails its local installation when there is no agreement.
     var first=new QueueFixture{Multiplayer=true,MultiplayerQueueAdmitted=agreed};
     var second=new QueueFixture{Multiplayer=true,MultiplayerQueueAdmitted=agreed,multiplayerSynchronizationReady=agreed};
     foreach(var peer in new[]{first,second}) {
      peer.choreModePointer=mem;peer.choreTribeIdPointer=mem+4;peer.choreCommandOrTileXPointer=mem+8;
      peer.choreMoveTypePointer=mem+12;peer.chorePatrolModePointer=mem+16;
      peer.originalSharedTarget=()=>peer.LastMarker=Marshal.ReadInt32(mem+8);
      peer.originalSharedAppend=(m,t,x,y,i,mode)=>peer.AppendCalls++;
      Marshal.WriteInt32(mem,QueueNativeContract.ChorePackMode);Marshal.WriteInt32(mem+4,7);
      Marshal.WriteInt32(mem+12,1);Marshal.WriteInt32(mem+16,0);
      peer.HandleMoveChore();
      Check(peer.LastMarker==(agreed?0x41:1)&&peer.OriginalCalls==1,"Peers must serialize the same movement protocol");
      var move=new SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs{MoveType=(TribeMoveType)peer.LastMarker};
      peer.OnMoveOrderCore(move);
      Check(move.SkipOriginalFunction==agreed&&peer.queued.GetValueOrDefault(7)==(agreed?1:0),"Each peer must consume an agreed movement once, or run Vanilla");

      Marshal.WriteInt32(mem+8,4);
      peer.HandleTargetOrderChore();
      Check(peer.LastMarker==(agreed?132:4)&&Marshal.ReadInt32(mem+8)==4,"Peers must serialize the same target protocol and restore payload");
      peer.AppendMovementWaypointCore((IntPtr)123,7,14,24,4,(short)TribePatrolMode.PatrolOnce);
      Check(peer.AppendCalls==(agreed?0:1)&&peer.queued.GetValueOrDefault(7)==(agreed?2:0),"Native waypoint behavior follows the same agreement");
     }
    }
    SimulationAgreement.Faults=0;
    var lateLoss=new QueueFixture{Multiplayer=true,multiplayerSynchronizationReady=false};
    var marked=new SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs{MoveType=(TribeMoveType)0x41};
    lateLoss.OnMoveOrderCore(marked);
    Check(marked.SkipOriginalFunction&&lateLoss.queued.Count==0&&SimulationAgreement.Faults==1,"A marked order may not fall through after loss of a required hook");
    var settingDisabled=new QueueFixture{Multiplayer=true,FeatureEnabled=false};
    marked=new SHCDESE.EventAPI.Tribes.TribeIssueOrderMoveHereEventArgs{MoveType=(TribeMoveType)0x41};
    settingDisabled.OnMoveOrderCore(marked);
    Check(marked.SkipOriginalFunction&&settingDisabled.queued.GetValueOrDefault(7)==1,"An already marked order must follow the agreed receive path");
   }finally{Marshal.FreeHGlobal(mem);}
   Console.WriteLine("PASS: Shift movement and target packet admission, waypoint fallback, and late-loss veto.");
  }
 }
}
""";
const string singlePlayerFirstShift = """
using System;
using System.Collections.Generic;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace Pathfinding.UnitCommands;

unsafe partial class QueueFixture
{
    public static void RunSinglePlayerFirstShift()
    {
        foreach (bool shift in new[] { false, true })
        {
            FormationMoveSupport.Source = NativeMoveChoreSource;
            var first = new TribeIssueOrderMoveHereEventArgs { IsPatrolPath = (short)TribePatrolMode.PatrolOnce };
            var fixture = new QueueFixture { Shift = shift };
            Check(fixture.DefersMoveOrder(first), "The recorded first Shift waypoint must defer route admission");
            fixture.OnMoveOrderCore(first);
            Check(first.SkipOriginalFunction && fixture.queued.GetValueOrDefault(7) == 1,
                "The first native Shift waypoint must be consumed after key-up as well as while held");
            Check(fixture.DuplicateSignalChecks == 0 && fixture.expectedMoveChores.Count == 0,
                "Chore 17 must not consume or create a paired append signal");

            fixture.AppendMovementWaypointCore(IntPtr.Zero, 7, 10, 20, 2, (short)TribePatrolMode.PatrolOnce);
            Check(fixture.queued.GetValueOrDefault(7) == 2, "A second click on the same tile is a separate waypoint");

            var ordinary = new TribeIssueOrderMoveHereEventArgs();
            Check(!fixture.DefersMoveOrder(ordinary), "A later Shift press cannot change the ordinary native move");
            fixture.OnMoveOrderCore(ordinary);
            fixture.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=1});
            Check(!ordinary.SkipOriginalFunction && fixture.queued.Count == 0, "Ordinary native move still supersedes the queue");

            first = new TribeIssueOrderMoveHereEventArgs { IsPatrolPath = (short)TribePatrolMode.PatrolOnce, IsNewOrder = false };
            Check(!fixture.DefersMoveOrder(first), "A native continuation must not insert a new waypoint");
            fixture.OnMoveOrderCore(first);
            fixture.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=1});
            Check(!first.SkipOriginalFunction && fixture.queued.Count == 0, "A native continuation still executes normally");

            FormationMoveSupport.Source = null;
            ordinary = new TribeIssueOrderMoveHereEventArgs();
            Check(fixture.DefersMoveOrder(ordinary) == shift, "A direct API order still uses its live Shift input");
            fixture.OnMoveOrderCore(ordinary);
            if(!shift)fixture.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=1});
            Check(ordinary.SkipOriginalFunction == shift && fixture.queued.GetValueOrDefault(7) == (shift ? 1 : 0),
                "The direct API insertion must agree with admission");

            // S6: a patrol leg of 11A980 (11B520(point, patrol 0, newOrder 0)) is no Shift insertion,
            // even while the player holds Shift.
            int queuedBeforeLeg = fixture.queued.GetValueOrDefault(7);
            var leg = new TribeIssueOrderMoveHereEventArgs { IsNewOrder = false };
            Check(!fixture.DefersMoveOrder(leg), "A native patrol leg must not defer route admission");
            fixture.OnMoveOrderCore(leg);
            Check(!leg.SkipOriginalFunction && fixture.queued.GetValueOrDefault(7) == queuedBeforeLeg,
                "A native patrol leg must run natively and never become a queue entry");
            fixture.OnMoveOrderCore(new(){Phase=SHCDESE.EventAPI.EventHookPhase.Post,ReturnValue=1});
        }
    }

    public static void RunMovementProgress()
    {
        var unit = new GameUnit
        {
            r_AI_LastIssuedTribeCommand = (ushort)TribeAICommand.MoveHerePosition,
            r_UnitChimp = eChimps.CHIMP_TYPE_ARAB_ASSASIN,
            r_PathPlanStateBitFlags = 2, r_CurrentPathPlanIndex = 2, r_PathPlanLength = 2,
            r_CurrentTilePositionX = 328, r_CurrentTilePositionY = 161,
            r_NextTilePositionX2 = 329, r_NextTilePositionY2 = 161
        };
        Check(IsNativeMoveInProgress(in unit), "A consumed final direction can still be one physical tile away");
        unit.r_NextTilePositionX2 = 328;
        Check(IsNativeMoveInProgress(in unit), "A final step waiting for its transition is still active");
        unit.r_MovementSubstep = 8;
        unit.r_PathPlanStateBitFlags = 0;
        foreach (ushort climb in new ushort[] { 126, 127, 128, 129 })
        {
            unit.r_AIState = climb;
            Check(IsNativeMoveInProgress(in unit), "A native Assassin climb can suspend ordinary route stepping");
        }
        unit.r_AIState = 101;
        Check(!IsNativeMoveInProgress(in unit), "A finished climb does not hold the next waypoint");
        unit.r_PathPlanStateBitFlags = 5;
        unit.r_NextTilePositionX2 = 329;
        Check(!IsNativeMoveInProgress(in unit), "A terminal route with no steps remaining does not block the suffix");
        unit.r_PathPlanStateBitFlags = 4;
        unit.r_CurrentPathPlanIndex = 1;
        Check(IsNativeMoveInProgress(in unit), "Ordinary remaining route steps still hold the queue");
        unit.r_AI_LastIssuedTribeCommand = (ushort)TribeAICommand.AttackUnit;
        Check(!IsNativeMoveInProgress(in unit), "An unrelated attack does not masquerade as the move waypoint");
    }
}
""";
string queueUsings = "using SHCDESE.Interop;using SHCDESE.EventAPI;using SHCDESE.EventAPI.Tribes;";
string[] queueSources = { enums, Read("Pathfinding/src/UnitCommands/Movement/QueueNativeContract.cs"),
    Read("Pathfinding/src/Assassins/AssassinClimbCancellationPolicy.cs"), queueUsings + queueDoubles.Replace("__MEMBERS__", members).Replace("__CURRENT__", baseline ? "false" : "true") };
Run("Patrol", queueSources, "Pathfinding.UnitCommands.QueueFixture");

if (!baseline)
{
    Run("MultiplayerQueue", queueSources, "Pathfinding.UnitCommands.QueueFixture", "RunAgreement");
    Run("SinglePlayerFirstShift", queueSources.Append(singlePlayerFirstShift),
        "Pathfinding.UnitCommands.QueueFixture", "RunSinglePlayerFirstShift");
    Run("ShiftMovementProgress", queueSources.Append(singlePlayerFirstShift),
        "Pathfinding.UnitCommands.QueueFixture", "RunMovementProgress");
}

void Run(string name, IEnumerable<string> sources, string typeName, string methodName = "Run")
{
    var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")).Split(Path.PathSeparator)
        .Select(p => MetadataReference.CreateFromFile(p));
    var compilation = CSharpCompilation.Create("Issue6" + name,
        sources.Select(s => CSharpSyntaxTree.ParseText(s)), refs,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe:true));
    using var stream = new MemoryStream();var result=compilation.Emit(stream);
    if(!result.Success)throw new Exception(string.Join("\n",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
    try { Assembly.Load(stream.ToArray()).GetType(typeName).GetMethod(methodName).Invoke(null,null); }
    catch(TargetInvocationException e){
        const string expected="Patrol first order was consumed or marked";
        if(baseline && e.InnerException?.Message==expected) {Console.WriteLine("REPRODUCED release defect: "+expected);return;}
        throw e.InnerException??e;
    }
    if(baseline)throw new Exception("Release baseline unexpectedly passed: "+name);
    Console.WriteLine("PASS: "+name+" production regression cases");
}
