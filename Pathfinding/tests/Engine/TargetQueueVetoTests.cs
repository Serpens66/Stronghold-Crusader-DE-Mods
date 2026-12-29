using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;
internal static class TargetQueueVetoTests {
 internal static void Run(string root){
  var syntax=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/CommandQueue/ExtendedShiftCommandQueueRuntime.cs"))).GetRoot();
  string[] methods={"OnTargetOrderCore","OnFinalAcceptedTarget","OnTargetApplied","MatchesDispatchingAttack","IsWallQueueCommand","CaptureWallQueueCandidates","MatchesWallTargetPayload","HasPublishedWallTarget","CancelQueuesForMove","CancelQueuesForTribeUnits","RentWorkBuffers","MaintainCommandBoundary","MaintainMultiplayerQueue","ResetMapState","DiscardPendingAfterResync","RemoveCohort"};
  string members=string.Join("\n",syntax.DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>methods.Contains(m.Identifier.Text)).Select(m=>m.ToFullString()));
  members+=string.Join("\n",syntax.DescendantNodes().OfType<ClassDeclarationSyntax>().Where(c=>c.Identifier.Text is "ObservedAttack" or "WallQueueCandidates"));
  members+=string.Join("\n",syntax.DescendantNodes().OfType<FieldDeclarationSyntax>().Where(f=>f.Declaration.Variables.Any(v=>v.Identifier.Text is "AdmissionId" or "wallQueueCandidates")));
  string[] receiptMethods = { "ChooseManualBuildingAttackApproach", "RecordQueueBuildingAssignment", "GetQueueTargetRecipient", "AttackParticipation" };
  string receipt = string.Join("\n", new[] {
      "Pathfinding/src/UnitCommands/Integration/ManualBuildingAttackDispatch.cs",
      "Pathfinding/src/UnitCommands/Attack/QueueTargetExecution.cs"
  }.SelectMany(file => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, file))).GetRoot()
      .DescendantNodes().OfType<MethodDeclarationSyntax>()
      .Where(method => receiptMethods.Contains(method.Identifier.Text))
      .Select(method => method.ToFullString().Replace(" GetQueueTargetRecipient(", " ReadActualRecipient(").Replace("private MarchParticipation AttackParticipation", "internal MarchParticipation AttackParticipation"))));
  string fixture="""
using System;using System.Collections.Generic;using System.Runtime.CompilerServices;using System.Runtime.InteropServices;using Pathfinding.UnitCommands;
namespace Pathfinding {
 static class TribeCommandDispatchBoundary {internal static bool IsAvailable=true;}
 static class PathfindingPlugin {internal const string PluginGuid="Pathfinding_Serp";}
 static class SimulationAgreement {
  internal static int Faults; internal static (string Owner, string Feature, string Cause) LastFault;
  internal static void ReportFault(string ownerGuid,string featureId,string causeCode,string message,Exception error=null,long? tick=null) {
   Faults++; LastFault=(ownerGuid,featureId,causeCode);
  }
 }
 enum EventHookPhase {Pre,Post} enum TribeAICommand {Unknown0=0,MoveHerePosition=3,AttackUnit=4,AttackTilePosition=5,AttackBuilding=9,AttackWallTileId=23,UnitStop=31,Unknown35=35}
 enum QueueTargetRecipient {Unobserved,Excluded,Accepted}
 enum MarchParticipation {Previous,Stationary,Marching}
 class TribeIssueOrderWithTargetEventArgs {public bool SkipOriginalFunction;public EventHookPhase Phase;public TribeAICommand AICommand=TribeAICommand.AttackUnit;public int TribeId=1,TargetValue1=30,TargetValue2=31,a6=32;public long ReturnValue=45;}
 class TribeIssueOrderMoveHereEventArgs {public int TribeId=1;}
 unsafe sealed class UnitCommandPathAPI {
  internal static UnitCommandPathAPI Runtime=new();
  internal int ClimbChecks;
  internal void RememberClimbingAttacks(TribeIssueOrderWithTargetEventArgs args, GameTribe* group, QueueCommandKind kind)=>ClimbChecks++;
  internal ManualRegionAdmissionBatch MoveExclusions;
  internal TribeIssueOrderWithTargetEventArgs StagedTarget;
  internal Func<QueueUnitIdentity,QueueTargetRecipient> Outcome=member=>QueueTargetRecipient.Accepted;
  internal ManualRegionAdmissionBatch GetMoveQueueExclusions(TribeIssueOrderMoveHereEventArgs args)=>MoveExclusions;
  internal void StageQueueTarget(TribeIssueOrderWithTargetEventArgs args)=>StagedTarget=args;
  internal bool UseActualReceipt;
  internal object reconcileAttackPace;
  internal GameUnit* FirstUnit, SecondUnit;
  private TribeIssueOrderWithTargetEventArgs pendingQueueTarget => StagedTarget;
  private bool manualBuildingAttackReady=true, nativeManualProbe, ManualCommandsEnabled;
  private int mapEpoch;
  private readonly AttackCommandScope activeAttackCommand=new();
  private bool IsRallyReceipt(AttackCommandScope command,int id,GameUnit* unit)=>false;
  private int* AdvanceBuildingPair(AttackCommandScope command,int* pair,int approach)=>throw new Exception("unexpected manual advancement");
  private void AssignBuildingPlace(AttackCommandScope command,int unitId,GameUnit* unit,int nativeApproach,int nativeFootprint,
      ref int approach,ref int footprint,ref SlotlessLadderApproach route)=>throw new Exception("unexpected manual placement");
  // This fixture observes ordinary Vanilla receipts. Entering the outpost branch is a test failure.
  private static (int Tribe, int Target) CurrentOutpost => default;
  private static bool CanClimbSlotlessLadders(GameUnit* unit)=>throw new Exception("unexpected outpost check");
  private static bool CanUseAssassinClimb(GameUnit* unit)=>throw new Exception("unexpected assassin check");
  private static bool TryResolveSlotlessBuildingAttack(AttackCommandScope command,GameUnit* unit,int id,
      out int approach,out int footprint,out SlotlessLadderApproach route)=>throw new Exception("unexpected ladder route");
  private struct BuildingApproachCandidate { internal int ApproachTileId; }
  private sealed class MeleePlacement {
   internal void OrderByLoad<T>(Span<T> items, Func<T,int> tile)=>throw new Exception("unexpected ladder placement");
  }
  private sealed class AttackCommandScope {
   internal bool OutpostBuildingLadder;
   internal MeleePlacement Placement;
   internal BuildingApproachCandidate[] ManualBuildingAttackApproaches;
   internal int MapEpoch;
   internal int TribeId=1;
   internal TribeAICommand Command=TribeAICommand.AttackBuilding;
   internal bool QueueBuildingConsumerWasEmpty, BuildingPairsConsumed;
   internal Dictionary<QueueUnitIdentity,int> QueueBuildingAssignments;
   internal int SlotlessBuildingAttackMember;
   internal SlotlessLadderApproach SlotlessBuildingAttackRoute;
   internal bool Matches(TribeIssueOrderWithTargetEventArgs args,int epoch)=>args.TribeId==TribeId && args.AICommand==Command && args.TargetValue1==30 && args.TargetValue2==31;
  }
  private static bool IsBuildingAttackCommand(TribeAICommand command)=>command==TribeAICommand.AttackBuilding;
  private bool IsManualBuildingAttackDispatchEnabled(int tribe)=>ManualCommandsEnabled;
  private static bool IsManualBuildingMelee(GameUnit* unit)=>unit->IsMelee;
  private static bool IsManualUnitAttackMelee(int type)=>type==1;
  private static bool CanDigMoat(GameUnit* unit)=>true;
  private static bool HasProvedAttackUnitExclusion(TribeIssueOrderWithTargetEventArgs args,int id,uint global)=>false;
  private static bool MatchesAttackTargetContext(GameUnit* unit,TribeAICommand command,int target,int global)=>
      target==30 && global==31 && (unit->r_AI_ContextTargetBuildingTileId==80 || unit->r_AI_ContextTargetBuildingTileId==81);
  private static void BeginNativeProbeBatch()=>throw new Exception("Vanilla path must not enter the manual probe");
  private static void EndNativeProbeBatch(){}
  private static bool TryResolveManualBuildingAttackApproach(int id,int a,int f,out int approach,out int footprint,out bool assassin,
      out SlotlessLadderApproach slotless)
  { approach=footprint=0;assassin=false;slotless=null;return false; }
  private static void ReportNativeDetourBarrier(string context,Exception error)=>throw new Exception(context,error);
  internal void ObserveVanillaBuildingPair(int unit,int approach,int footprint) {
   int* pair=stackalloc int[] {approach,footprint};
   activeAttackCommand.QueueBuildingAssignments=null;
   if(ChooseManualBuildingAttackApproach(unit,pair+1,null)!=0)throw new Exception("Vanilla pair was altered");
  }
  internal QueueTargetRecipient GetQueueTargetRecipient(TribeIssueOrderWithTargetEventArgs args,QueueUnitIdentity member)=>
      UseActualReceipt?ReadActualRecipient(args,member):Outcome(member);
  __RECEIPT__
 }
 struct GameTribe {public uint r_GlobalId;}
 // Slotless ladder route of a building attack member; the Vanilla-path checks never produce one.
 sealed class LadderGroupSlots {}
 sealed class SlotlessLadderApproach {}
 struct GameUnit {
  public uint r_GlobalId,r_AI_ContextTargetBuildingTileId,r_AI_ContextTargetUnitGlobalId;
  public ushort r_AIState,r_AI_LastIssuedTribeCommand;
  public int r_TribeId,N000000B9_2,r_PathPlanStateBitFlags,r_CurrentPathPlanIndex,r_PathPlanLength,r_UnitChimp;
  public bool IsMelee;
 }
 static unsafe class APIShared {
  internal static class Units { internal static class UnitOrders { internal static bool IsProgrammaticOrder(int tribe) => false; } }
  internal static class UnitAccess {
   internal static bool TryGetById(int id,out GameUnit* value,out int ignored) {
    value=id==1?UnitCommandPathAPI.Runtime.FirstUnit:UnitCommandPathAPI.Runtime.SecondUnit;
    ignored=0;return value!=null;
   }
   internal static bool IsReallyAlive(GameUnit* unit)=>unit->r_GlobalId!=0;
  }
 }
 static class QueueNativeContract {public static bool TryDecodeQueuedTargetCommand(int value,out int decoded){decoded=value&~128;return (value&128)!=0;}}
 public unsafe class Fixture {
 bool installed=true,internalDispatch,mp,ai,MultiplayerQueueAdmitted=true,IsMultiplayerReady=true,FeatureEnabled=true,selected=true,shift;
 static readonly object VetoedSynchronizedTarget=new();
 static readonly object ConsumedQueuedTarget=new();
 QueueCommand dispatchingAttack;
 int dispatchingAttackTribe;
 bool dispatchingAttackExcluded;
 int log,currentTick,enqueued,nextCohortId;GameTribe* tribe;bool commandBoundaryFailed;
 GameUnit* firstUnit;GameUnit* secondUnit;
 List<int> expectedMoveChores=new(),expectedMoveEvents=new();Dictionary<int,int> pendingTribeSourcesByTargetId=new();
 class Markers {public int Resets;public void Reset(){Resets++;}}Markers largeMoveTargets=new();
 ConditionalWeakTable<TribeIssueOrderWithTargetEventArgs,object> previouslyVetoedTargets=new();
 Dictionary<int,ObservedAttack> observedAttacks=new();HashSet<int> loggedUnsupportedCommands=new();
 Dictionary<long,TribeQueueState> cohorts=new();Dictionary<QueueUnitIdentity,long> unitToCohort=new();
 HashSet<long> loggedPredecessorRedispatchFailures=new(),loggedIsolationFailures=new();Stack<QueueWorkBuffers> workBufferPool=new();
 class QueueWorkBuffers {
  public List<QueueUnitIdentity> Members=new();public List<long> CohortIds=new();
  public void Clear(){Members.Clear();CohortIds.Clear();}
 }
 bool IsRealMultiplayer()=>mp;bool IsAiOwnedAliveTribe(int id)=>ai;bool IsShiftPressed()=>shift;
 bool IsLocalSelectedTribe(int id,out GameTribe* value){value=tribe;return selected;}
 bool TryGetAliveTribe(int id,out GameTribe* value){value=tribe;return value!=null;}
 void TryEnqueueSynchronizedCommand(int id,GameTribe* value,QueueCommand command){enqueued++;}
 bool TryApplyQueuedCommand(int id,GameTribe* value,QueueCommand command){enqueued++;return true;}
 void RecordQueueFull(int id,QueueCommand command){}
 void CaptureTribeMembers(int id,List<QueueUnitIdentity> output,bool groundAttackOnly=false){output.Add(new QueueUnitIdentity(1,100));if(!groundAttackOnly)output.Add(new QueueUnitIdentity(2,200));}
 bool TryGetLivingUnit(QueueUnitIdentity member,out GameUnit* unit){unit=member.UnitId==1?firstUnit:secondUnit;return unit!=null&&unit->r_GlobalId==member.GlobalId;}
 void CompleteObservedTarget(long result=1){var args=UnitCommandPathAPI.Runtime.StagedTarget;UnitCommandPathAPI.Runtime.StagedTarget=null;if(args!=null&&!args.SkipOriginalFunction)OnTargetApplied(args,result);}
 int stopGathers;void GatherSelectionForStop(TribeIssueOrderWithTargetEventArgs args){stopGathers++;}
 __MEMBERS__
 void Seed(bool mixed=false){var member=new QueueUnitIdentity(1,100);var excluded=new QueueUnitIdentity(2,200);var state=new TribeQueueState(9,128,mixed?new[]{member,excluded}:new[]{member},1,7,1);state.ExternalAttack=new QueueCommand(QueueCommandKind.AttackUnit,10,11,12);state.TryEnqueue(new QueueCommand(QueueCommandKind.AttackBuilding,20,21,22));cohorts.Add(7,state);unitToCohort.Add(member,7);if(mixed)unitToCohort.Add(excluded,7);observedAttacks.Add(1,new ObservedAttack(9,state.ExternalAttack));}
 public static void Run(){int checks=0;void Check(bool value,string why){checks++;if(!value)throw new Exception("target queue veto: "+why);}
  GameTribe live=new(){r_GlobalId=9};
  foreach(bool mp in new[]{false,true})foreach(bool marked in new[]{false,true}){
   var f=new Fixture{mp=mp,tribe=&live};f.Seed();var original=f.observedAttacks[1];var args=new TribeIssueOrderWithTargetEventArgs{SkipOriginalFunction=true,AICommand=(TribeAICommand)(4+(marked?128:0))};
   f.OnTargetOrderCore(args);
   Check(f.cohorts.Count==1&&f.cohorts[7].PendingCount==1&&f.unitToCohort.Count==1&&ReferenceEquals(f.observedAttacks[1],original)&&f.enqueued==0&&args.ReturnValue==45,"prior veto preserves real cohort A/B and native return");
   Check((int)args.AICommand==(mp?4:(marked?132:4)),"MP marker normalization independent of admission");
   if(!mp&&marked)continue;
   args.SkipOriginalFunction=false;f.OnFinalAcceptedTarget(args);
   Check(f.cohorts.Count==1,"final managed acceptance alone leaves predecessor work intact");
   f.CompleteObservedTarget();
   Check(f.cohorts.Count==0&&f.unitToCohort.Count==0&&f.observedAttacks[1].Command.Argument1==30&&f.enqueued==0,"native completion retires A/B and records C without enqueuing");
  }
  foreach(int mode in new[]{0,1,2,3}){var f=new Fixture{tribe=&live,ai=mode==0,FeatureEnabled=mode!=1,selected=mode!=2,mp=mode==3,MultiplayerQueueAdmitted=mode!=3};f.Seed();var args=new TribeIssueOrderWithTargetEventArgs{SkipOriginalFunction=true};f.OnTargetOrderCore(args);args.SkipOriginalFunction=false;f.OnFinalAcceptedTarget(args);Check(f.cohorts.Count==1,"AI/disabled SP/unselected/unadmitted MP eligibility preserved");}
  // HUD Stop gathering: synchronized decision, so it does not depend on the local selection (mode 2).
  {
   var f=new Fixture{tribe=&live}; f.Seed(true);
   var runtime=UnitCommandPathAPI.Runtime;
   var attack=new TribeIssueOrderWithTargetEventArgs{AICommand=TribeAICommand.AttackUnit,TargetValue1=34,TargetValue2=55,a6=0};
   int beforeClimb=runtime.ClimbChecks;
   f.OnTargetApplied(attack,0);
   attack.a6=1; f.OnTargetApplied(attack,0);
   attack.AICommand=TribeAICommand.AttackBuilding; attack.a6=-127; f.OnTargetApplied(attack,1);
   Check(runtime.ClimbChecks==beforeClimb+2,"defer direct attacks even on native zero, never automatic reissues");
  }
  foreach(int mode in new[]{0,1,2,3,4}){var f=new Fixture{tribe=&live,ai=mode==0,FeatureEnabled=mode!=1,selected=mode!=2,mp=mode>=3,MultiplayerQueueAdmitted=mode!=3};f.Seed();var stop=new TribeIssueOrderWithTargetEventArgs{AICommand=TribeAICommand.UnitStop};f.OnFinalAcceptedTarget(stop);var other=new TribeIssueOrderWithTargetEventArgs{AICommand=TribeAICommand.AttackUnit};f.OnFinalAcceptedTarget(other);UnitCommandPathAPI.Runtime.StagedTarget=null;Check(f.stopGathers==(mode>=2&&mode!=3?1:0),"Stop gathering runs for accepted human Stops only (AI, disabled SP and unadmitted MP excluded)");}
  var regular=new Fixture{tribe=&live};regular.Seed();var replacement=new TribeIssueOrderWithTargetEventArgs();regular.OnTargetOrderCore(replacement);
  replacement.SkipOriginalFunction=true;regular.OnFinalAcceptedTarget(replacement);regular.CompleteObservedTarget();
  Check(regular.cohorts.Count==1&&regular.observedAttacks[1].Command.Argument1==10,"late veto preserves ordinary target predecessors");
  replacement.SkipOriginalFunction=false;regular.OnFinalAcceptedTarget(replacement);regular.CompleteObservedTarget(result:0);
  Check(regular.cohorts.Count==1,"native refusal preserves ordinary target predecessors");
  regular.OnFinalAcceptedTarget(replacement);regular.CompleteObservedTarget();
  Check(regular.cohorts.Count==0&&regular.observedAttacks[1].Command.Argument1==30,"native completion replaces ordinary target predecessors");
  var queued=new Fixture{tribe=&live,shift=true};queued.Seed();var qargs=new TribeIssueOrderWithTargetEventArgs();queued.OnTargetOrderCore(qargs);Check(qargs.SkipOriginalFunction&&qargs.ReturnValue==1&&queued.enqueued==1&&queued.cohorts.Count==1,"own Shift veto remains queue insertion and preserves predecessor");
  qargs.SkipOriginalFunction=false;queued.OnFinalAcceptedTarget(qargs);queued.CompleteObservedTarget();
  Check(qargs.SkipOriginalFunction&&queued.enqueued==1&&queued.cohorts.Count==1,"late unveto cannot run and enqueue the same target");
  foreach(bool mp in new[]{false,true})foreach(bool shift in new[]{false,true}){
   var mixed=new Fixture{tribe=&live,mp=mp,shift=shift};mixed.Seed(mixed:true);
   var ground=new TribeIssueOrderWithTargetEventArgs{AICommand=TribeAICommand.AttackTilePosition};
   mixed.OnTargetOrderCore(ground);
   Check(!ground.SkipOriginalFunction&&mixed.unitToCohort.Count==2,"ground attack receipt alone cannot retire any queue");
   ground.SkipOriginalFunction=true;mixed.OnFinalAcceptedTarget(ground);
   Check(mixed.unitToCohort.Count==2,"late ground-attack veto preserves all predecessors");
   ground.SkipOriginalFunction=false;mixed.OnFinalAcceptedTarget(ground);
   mixed.CompleteObservedTarget();
   var excluded=new QueueUnitIdentity(2,200);
   Check(mixed.unitToCohort.Count==1&&mixed.unitToCohort.ContainsKey(excluded)&&mixed.cohorts[7].PendingCount==1&&
        mixed.cohorts[7].ExternalAttack.Argument1==10&&mixed.enqueued==0,"only native ground recipients lose the earlier queue, with or without Shift");
  }
  foreach(var second in new[]{QueueTargetRecipient.Excluded,QueueTargetRecipient.Unobserved}){
   var mixed=new Fixture{tribe=&live};mixed.Seed(mixed:true);
   UnitCommandPathAPI.Runtime.Outcome=member=>member.UnitId==1?QueueTargetRecipient.Accepted:second;
   var attack=new TribeIssueOrderWithTargetEventArgs();
   mixed.OnTargetOrderCore(attack);mixed.OnFinalAcceptedTarget(attack);mixed.CompleteObservedTarget();
   Check(mixed.unitToCohort.Count==1&&mixed.unitToCohort.ContainsKey(new(2,200))&&mixed.cohorts[7].PendingCount==1,
       "mixed target retires predecessor work only for an observed recipient");
  }
  foreach(bool mp in new[]{false,true}) foreach(int mode in new[]{0,1,2}) {
   GameUnit melee=new(){r_GlobalId=100,r_TribeId=1,IsMelee=true};
   GameUnit ranged=new(){r_GlobalId=200,r_TribeId=1};
   var attack=new TribeIssueOrderWithTargetEventArgs{AICommand=TribeAICommand.AttackBuilding};
   var ordinary=new Fixture{mp=mp,tribe=&live,firstUnit=&melee,secondUnit=&ranged};
   ordinary.Seed(mixed:true);
   var runtime=UnitCommandPathAPI.Runtime;
   runtime.UseActualReceipt=true; runtime.FirstUnit=&melee; runtime.SecondUnit=&ranged;
   ordinary.OnFinalAcceptedTarget(attack);
   runtime.ObserveVanillaBuildingPair(1,mode==1?0:70,80);
   // Model the native writes after the choice. Same building, wrong footprint
   // remains insufficient; an actual ranged publication has its own fields.
   melee.r_AI_ContextTargetBuildingTileId=mode==0?80u:81u;
   ranged.r_AI_LastIssuedTribeCommand=(ushort)TribeAICommand.AttackBuilding;
   ranged.N000000B9_2=30; ranged.r_AI_ContextTargetUnitGlobalId=31;
   Check(runtime.AttackParticipation(attack,1,100)==(mode==0?MarchParticipation.Marching:MarchParticipation.Previous),
       "an old footprint on the same building is not the new approach");
   ranged.r_PathPlanLength=5;
   Check(runtime.AttackParticipation(attack,2,200)==MarchParticipation.Stationary,
       "ranged attack from stand does not march even with leftover path length");
   ranged.r_PathPlanStateBitFlags=2;
   Check(runtime.AttackParticipation(attack,2,200)==MarchParticipation.Marching,
       "ranged attacker with a live approach participates");
   Check(runtime.AttackParticipation(attack,2,201)==MarchParticipation.Previous,
       "a recycled slot cannot transfer pace");
   ordinary.CompleteObservedTarget();
   Check(!ordinary.unitToCohort.ContainsKey(new(2,200)),"vanilla ranged publication still replaces the queue");
   Check(ordinary.unitToCohort.ContainsKey(new(1,100))==(mode!=0),
       "only a valid Vanilla melee pair with its exact published footprint replaces the queue");
   runtime.UseActualReceipt=false; runtime.FirstUnit=null; runtime.SecondUnit=null;
  }
  foreach(var wallCommand in new[]{TribeAICommand.AttackWallTileId,TribeAICommand.Unknown35}){
   GameUnit fresh=new(){r_GlobalId=100,r_AI_LastIssuedTribeCommand=3};
   GameUnit previous=new(){r_GlobalId=200,r_AIState=126,r_AI_ContextTargetBuildingTileId=30};
   var wall=new Fixture{tribe=&live,firstUnit=&fresh,secondUnit=&previous};wall.Seed(mixed:true);
   var order=new TribeIssueOrderWithTargetEventArgs{AICommand=wallCommand,TargetValue1=30};
   wall.OnFinalAcceptedTarget(order);
   Check(wall.unitToCohort.Count==2,"wall signature captured in final Pre without cancelling the active queue");
   fresh.r_AIState=101;fresh.r_AI_LastIssuedTribeCommand=(ushort)TribeAICommand.Unknown0;
   fresh.r_AI_ContextTargetBuildingTileId=30;
   previous.r_AIState=101;
   wall.CompleteObservedTarget();
   Check(wall.unitToCohort.Count==1&&wall.unitToCohort.ContainsKey(new(2,200)),
       "fresh native wall publication supersedes prior work while same-signature repeats are unobserved");
  }
  foreach(var second in new[]{QueueTargetRecipient.Excluded,QueueTargetRecipient.Accepted,QueueTargetRecipient.Unobserved}){
   var followup=new Fixture{tribe=&live,internalDispatch=true,dispatchingAttackTribe=1,
       dispatchingAttack=new QueueCommand(QueueCommandKind.AttackBuilding,30,31)};
   UnitCommandPathAPI.Runtime.Outcome=member=>member.UnitId==1?QueueTargetRecipient.Excluded:second;
   followup.OnFinalAcceptedTarget(new(){AICommand=TribeAICommand.AttackBuilding});
   followup.CompleteObservedTarget();
   Check(followup.dispatchingAttackExcluded==(second==QueueTargetRecipient.Excluded),
       "only complete exclusion rejects an apparently successful queued attack");
  }
  UnitCommandPathAPI.Runtime.Outcome=member=>QueueTargetRecipient.Accepted;
  var movement=new Fixture{tribe=&live};movement.Seed(mixed:true);
  var exclusions=new ManualRegionAdmissionBatch();
  try {
   exclusions.Reset(1);
   exclusions.Add(1,100,5,0,true,true);
   exclusions.Add(2,200,4,0,true,true);
   exclusions.Evaluate(1,5,(_,_,_,_)=>0);
   exclusions.Publish(IntPtr.Zero,IntPtr.Zero);
   byte* gateEntry=(byte*)exclusions.NativeState+ManualRegionAdmissionBatch.HeaderBytes+2*ManualRegionAdmissionBatch.EntryBytes;
   gateEntry[ManualRegionAdmissionBatch.RejectedByGateOffset]=1;
   exclusions.Supported=false;
   UnitCommandPathAPI.Runtime.MoveExclusions=exclusions;
   movement.CancelQueuesForMove(new());
   var excluded=new QueueUnitIdentity(2,200);
   Check(movement.unitToCohort.Count==1&&movement.unitToCohort.ContainsKey(excluded)&&
        movement.cohorts[7].PendingCount==1&&movement.cohorts[7].ExternalAttack.Argument1==10,
        "normal mixed Move cancels earlier work for the admitted member and preserves the excluded member's real predecessor and pending entry");
  } finally { UnitCommandPathAPI.Runtime.MoveExclusions=null; Marshal.FreeHGlobal(exclusions.NativeState); }
  var failed=new Fixture{tribe=&live};failed.Seed();var oldArgs=new TribeIssueOrderWithTargetEventArgs{SkipOriginalFunction=true};failed.OnTargetOrderCore(oldArgs);TribeCommandDispatchBoundary.IsAvailable=false;
  Check(!failed.MaintainCommandBoundary()&&failed.cohorts.Count==0&&failed.unitToCohort.Count==0&&failed.observedAttacks.Count==0,"boundary loss clears actual cohort state before dispatch on simulation thread");
  Check(!failed.previouslyVetoedTargets.TryGetValue(oldArgs,out _),"boundary loss discards weak event metadata");
  Check(!failed.MaintainCommandBoundary()&&failed.largeMoveTargets.Resets==1,"boundary failure cleanup occurs once");TribeCommandDispatchBoundary.IsAvailable=true;
  foreach(bool agreed in new[]{false,true})foreach(bool ready in new[]{false,true}){
   if(agreed&&!ready)continue;
   var peer=new Fixture{mp=true,tribe=&live,MultiplayerQueueAdmitted=agreed,IsMultiplayerReady=ready,FeatureEnabled=false};
   var command=new TribeIssueOrderWithTargetEventArgs{AICommand=(TribeAICommand)(agreed?132:4)};
   peer.OnTargetOrderCore(command);
   Check(command.SkipOriginalFunction==agreed&&peer.enqueued==(agreed?1:0)&&(int)command.AICommand==4,"Both peers follow the agreed target command path despite different local state");
  }
  var lateLoss=new Fixture{mp=true,tribe=&live,IsMultiplayerReady=false};
  var markedOrder=new TribeIssueOrderWithTargetEventArgs{AICommand=(TribeAICommand)132};
  lateLoss.OnTargetOrderCore(markedOrder);
  Check(markedOrder.SkipOriginalFunction&&(int)markedOrder.AICommand==4&&lateLoss.enqueued==0&&SimulationAgreement.Faults==1,"Late hook loss vetoes target execution and reports a session fault");
  Check(SimulationAgreement.LastFault==(PathfindingPlugin.PluginGuid,AdmissionId,"required-command-hook-lost"),"The fault identifies the admitted Shift feature and lost hook");
  var rejected=new Fixture{mp=true,tribe=&live,MultiplayerQueueAdmitted=false};
  var revertedVeto=new TribeIssueOrderWithTargetEventArgs{AICommand=(TribeAICommand)132,SkipOriginalFunction=true};
  rejected.OnTargetOrderCore(revertedVeto);revertedVeto.SkipOriginalFunction=false;rejected.OnFinalAcceptedTarget(revertedVeto);
  Check(revertedVeto.SkipOriginalFunction&&rejected.enqueued==0&&SimulationAgreement.Faults==2,"A later subscriber cannot restore immediate execution of a marked target in an unadmitted session");
  Check(SimulationAgreement.LastFault==(PathfindingPlugin.PluginGuid,AdmissionId,"marked-order-without-agreement"),"An unadmitted order reports a distinct Shift fault");
  var repaired=new Fixture{mp=true,tribe=&live,MultiplayerQueueAdmitted=false};repaired.Seed();
  var predecessor=repaired.cohorts[7].ExternalAttack;
  var idleMember=new QueueUnitIdentity(2,101);
  var idle=new TribeQueueState(11,128,new[]{idleMember},1,8,2);
  idle.TryEnqueue(new QueueCommand(QueueCommandKind.Move,1,2));
  repaired.cohorts.Add(8,idle);repaired.unitToCohort.Add(idleMember,8);
  repaired.DiscardPendingAfterResync();
  Check(repaired.cohorts[7].PendingCount==1&&idle.PendingCount==1,"unadmitted repair does not edit Shift state");
  repaired.MultiplayerQueueAdmitted=true;repaired.DiscardPendingAfterResync();
  Check(repaired.cohorts.Count==1&&repaired.cohorts[7].PendingCount==0&&
      ReferenceEquals(repaired.cohorts[7].ExternalAttack,predecessor)&&repaired.unitToCohort.Count==1&&
      !repaired.unitToCohort.ContainsKey(idleMember),"repair preserves an executing predecessor and retires the idle cohort and index");
  Console.WriteLine("PASS: "+checks+" actual target queue admission/reconciliation and real cohort state checks.");
 }
 }
}
namespace Shared {static class DebugLogHelper {public static void LogWarningLimited(object log,string key,string message){}}static class CrashBreadcrumbDiagnostics {public static void Record(string text,params int[] values){}}}
""";
  fixture=fixture.Replace("__MEMBERS__",members).Replace("__RECEIPT__",receipt);
  var refs=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p=>MetadataReference.CreateFromFile(p));
  var trees=new[]{CSharpSyntaxTree.ParseText(fixture),CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/CommandQueue/ExtendedShiftCommandQueueModel.cs"))),
      CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Runtime/ManualRegionAdmissionBatch.cs"))),
      CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Rules/GroupCommandRules.cs")))};
  var compilation=CSharpCompilation.Create("ActualTargetQueueVeto",trees,refs,new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:true));using var bytes=new MemoryStream();var result=compilation.Emit(bytes);if(!result.Success)throw new Exception(string.Join("\n",result.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
  try{Assembly.Load(bytes.ToArray()).GetType("Pathfinding.Fixture")!.GetMethod("Run")!.Invoke(null,null);}catch(TargetInvocationException error){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException??error).Throw();}
 }
}
