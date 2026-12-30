using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

string root=Path.GetFullPath(args.Length==0?".":args[0]);
if (args.Contains("--native-detour-only")) { NativeCommandDetourContract.Validate(root); return; }
SplitContracts.Validate(root);
GateCompletionTests.Validate(root);
string path=Path.Combine(root,"Pathfinding/src/UnitCommands/Runtime/ManualUnitCommands.cs");
foreach (bool diagnostic in new[] { false, true })
{
var options = new CSharpParseOptions(preprocessorSymbols: diagnostic ? new[] { "SERP_DEVDIAG" } : Array.Empty<string>());
var syntax=CSharpSyntaxTree.ParseText(File.ReadAllText(path), options);
var names=new HashSet<string> {"nativeManualProbe","manualCommandContexts","ManualCommandContext",
    "nativeCursorAnswers","nativeCursorAnswerTick","preferredKeepCursorWitness","NativeCursorProbeKey","ProbeNativeCursorPath","TryQualifyNativeSelection",
    "RejectOrdinaryBuildingCursorPair",
    "NativeProbeManagerBytes","NativeProbeGridBytes","nativeProbeGrid","nativeProbeRectangle",
    "nativeProbeManagerBackup","nativeProbeGridBackup","nativeProbeRectangleBackup","nativeProbeMemoryHelperBackup",
    "PushManualCommandContext","RestoreManualCommandContext","ProbeNativeManualPath","ProbeManualAdmissionPath","CanUseAssassinClimb","AssassinClimbingAllowed","AssassinCursorRuntime",
    "nativeProbeBatchDepth","nativeProbeBatchSnapshot","BeginNativeProbeBatch","EndNativeProbeBatch",
    "PrepareNativeManualGroup","IsNativeManualGroupFlood","CaptureTargetCommandContext",
    "moveEventObservers","moveEventDepths","targetCommandParents","targetEventObservers",
    "pendingQueueMove","StageQueueMove","ConsumeQueueMove","pendingQueueTarget","StageQueueTarget","queueTargetAppliedEvent",
    "MoveDispatchCheckpoint","TargetDispatchCheckpoint","CaptureMoveDispatch","CaptureTargetDispatch","CompleteMoveDispatch","CompleteTargetDispatch",
    "WetWallAttackScope","wetWallAttack","IsWallAttackCommand","BeginWetWallAttack","EndWetWallAttack",
    "DispatchMoveEvent","DispatchTargetEvent","InvalidateFastMoatData","InvalidateFastMoatTile","InvalidateFastMoatDirections","LogAndResetFastMoatMetrics"};
var permanent=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Native/PermanentCommandHooks.cs")));
var traversal=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Movement/TraversalDispatch.cs")));
var proof=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Cursor/CursorRegionRejectProof.cs")), options, "CursorRegionRejectProof.cs");
var proofDiag=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Cursor/CursorRegionRejectProof.DevDiag.cs")), options, "CursorRegionRejectProof.DevDiag.cs");
var ground=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Cursor/CursorGroundRejectRuntime.cs")), options, "CursorGroundRejectRuntime.cs");
var region=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Attack/UnitCommandPathRuntime.RegionFallback.cs")), options);
var recovery=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Runtime/ManualGroupAdmission.cs")), options);
var ladder=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Runtime/ManualLadderProbe.cs")), options);
var wallAttack=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Attack/ManualWallAttackApproach.cs")), options);
// GRP-01 member rule: every member of the runtime rule file belongs to the command seam.
var memberRule=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Rules/UnitCommandPathRuntime.MoveMemberRule.cs")), options);
// WEG-05 route graph rule (first stage, ladder load, DF720 choice): every member belongs to the seam as well.
var routeGraph=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Rules/UnitCommandPathRuntime.RouteGraph.cs")), options);
var ladderFoot=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Ladders/SlotlessLadderWallOverflow.cs")), options);
var admissionNames = new HashSet<string> { "BeginManualGroupAdmission", "IssueQueuedMove", "QueuedMoveDispatch", "queuedMoveDispatch", "ConsumeQueuedMoveDispatch", "EndManualGroupAdmission", "RequiresManualMemberDispatch", "QueryManualGroupRegion",
    "AddManualAdmissionMember", "ClassifyManualMoatMember", "ClassifySpecialManualMember", "FindManualMoatPlan", "IsAdmittedAssassinClimber", "QueryGroupRegionPreservingState", "QueryPreviewGroupRegion", "CapturePreviewFormationAdmission",
    "FilterFormationMembers", "ApplyDefaultGroupDestination", "PrepareDefaultGroupDestinations", "TryRejectPreparedFormationWithoutSlots", "PlanGroupDestinations", "PrepareGroupSlots", "PlanFormationSlots", "BindPreferredSlots", "IsRouteBoundMember", "TryAcceptMemberSlot", "CommitSlotMoatRoutes", "CreateTargetSurfaceFilter", "ReadSurfaceClass", "FindMoatPlanFor", "RejectPreparedMove", "manualAdmissionReady", "manualAdmissionPool", "manualAdmission", "manualAdmissionGeneration", "AdmitFormationMembers", "manualPlayerMove", "ManualPlayerMoveFrame" };
admissionNames.Add("GetMoveQueueExclusions");
admissionNames.Add("ReconcileMarchPaceAfterMove");
admissionNames.Add("reconcileMarchPace");
admissionNames.Add("IsNativePatrolLeg");
// Option A slot rounds (Vanilla E1D30 spacing) of PrepareDefaultGroupDestinations.
admissionNames.Add("FormationSlotSearchLimit");
admissionNames.Add("ladderLoad"); admissionNames.Add("ladderLoadGeneration");
names.Add("moveAdmissionParents");
names.Add("LadderPlacementScope"); names.Add("ladderPlacement"); names.Add("SelectLadderPlaces"); names.Add("NearestLadderPlaces"); names.Add("StepsBetweenPlaces"); names.Add("LeaningWall");
var ladderPlacement=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Ladders/SlotlessLadderPlacement.cs")), options);
names.Add("queueDefersMove");
names.Add("CheckGroupFloodAgreement");
// Frame of the 11B520 invocation in progress (Begin/EndManualGroupAdmission; SlotlessLadderGroupMove.cs).
var groupMove=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Ladders/SlotlessLadderGroupMove.cs")), options);
var groupMoveNames=new HashSet<string>{"EnterTribeMoveFrame","LeaveTribeMoveFrame","ResetTribeMoveFrames","TribeMoveFrame","tribeMoveFrames","tribeMoveFrame"};
var unitMovement=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Movement/UnitMovementContext.cs")), options);
names.Add("ObserveFinalRegionPairReachability");
names.Add("TransformScopedRegionPairReachability");
var members=(diagnostic ? new[]{syntax,permanent,traversal,proof,proofDiag,region,ground,recovery,ladder,wallAttack,memberRule,routeGraph,groupMove,ladderPlacement} : new[]{syntax,permanent,traversal,proof,region,ground,recovery,ladder,wallAttack,memberRule,routeGraph,groupMove,ladderPlacement}).SelectMany(t=>t.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
    .Single(c=>c.Identifier.Text=="UnitCommandPathRuntime").Members).Where(m=>m switch {
        _ when m.SyntaxTree==proof || m.SyntaxTree==proofDiag || m.SyntaxTree==ground || m.SyntaxTree==ladder || m.SyntaxTree==memberRule || m.SyntaxTree==routeGraph=>true,
        MethodDeclarationSyntax method when m.SyntaxTree==groupMove=>groupMoveNames.Contains(method.Identifier.Text),
        FieldDeclarationSyntax field when m.SyntaxTree==groupMove=>field.Declaration.Variables.Any(v=>groupMoveNames.Contains(v.Identifier.Text)),
        StructDeclarationSyntax type when m.SyntaxTree==groupMove=>groupMoveNames.Contains(type.Identifier.Text),
        _ when m.SyntaxTree==groupMove=>false,
        MethodDeclarationSyntax method when m.SyntaxTree==recovery=>admissionNames.Contains(method.Identifier.Text),
        FieldDeclarationSyntax field when m.SyntaxTree==recovery=>field.Declaration.Variables.Any(v=>admissionNames.Contains(v.Identifier.Text)),
        StructDeclarationSyntax type when m.SyntaxTree==recovery=>admissionNames.Contains(type.Identifier.Text),
        MethodDeclarationSyntax method=>names.Contains(method.Identifier.Text),
        ClassDeclarationSyntax type=>names.Contains(type.Identifier.Text),
        StructDeclarationSyntax type=>names.Contains(type.Identifier.Text),
        FieldDeclarationSyntax field=>field.Declaration.Variables.Any(v=>names.Contains(v.Identifier.Text)),
        _=>false}).ToArray();
var selectionSyntax=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Cursor/UnitCommandPathRuntime.Selection.cs")));
members=members.Concat(selectionSyntax.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>new[]{"TryGetLivingControlledCursorUnit","CanWitnessGroundMove","IsStationarySiege","TryGetFriendlyCursorUnit","IsFriendlyMoatGroundCursorTarget","IsAlliedGroundOccupant","TryBindFriendlyGroundCursor","TryQualifyCapturedGroupCursorRoute"}.Contains(m.Identifier.Text))).ToArray();
members = members.Append(unitMovement.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m=>m.Identifier.Text=="GetNativeMovementStart")).ToArray();
members = members.Concat(ladderFoot.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
    .Single(c=>c.Identifier.Text=="UnitCommandPathRuntime").Members).ToArray();
// Exercise the actual native fallback dispatch before the unrelated addon
// qualification branches. These original-first prefixes are the command seam.
var runtimeSyntax=CSharpSyntaxTree.ParseText(FeatureSourceModel.Read(root, "UnitCommandPathRuntime"));
var fallbackPrefixes=new List<MethodDeclarationSyntax>();
foreach(var (name,count,guard) in new[] {
    ("SelectOwnerSafeGroupMoatMode",5,"NativeCommonFallback"),
    ("AllowBuilderAfterFailedRegionSearch",3,"IsNativeManualGroupFlood") })
{
    var method=runtimeSyntax.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>()
        .Single(m=>m.Identifier.Text==name);
    if(!method.Body!.Statements[count-1].ToString().Contains(guard))
        throw new Exception("Native fallback dispatch order changed: "+name);
    fallbackPrefixes.Add(method.WithBody(method.Body.WithStatements(SyntaxFactory.List(
        method.Body.Statements.Take(count).Append(SyntaxFactory.ParseStatement("return vanillaResult;"))))));
}
string source="using Pathfinding;using Pathfinding.UnitCommands;using APIShared;using APIShared.Pathfinding;using SHCDESE.Interop;using SHCDESE.Interop.Enums;using System;using System.Collections.Generic;using System.Linq;using System.Runtime.InteropServices;namespace CommandFixture { public unsafe partial class UnitCommandPathRuntime {"+
    string.Join("\n",members.Select(m=>m.ToFullString()).Concat(fallbackPrefixes.Select(m=>m.ToFullString()))).Replace("SHCDESE.EventAPI.Units.","").Replace("SHCDESE.EventAPI.Tribes.","")
        .Replace("SHCDESE.EventAPI.","")+"}}";
// DEVDIAG measurement calls compile to nothing in production; the fixture only needs the API shape.
const string devDiagStub="namespace Shared { internal static class DebugLogHelper {internal static void LogWarningLimited(object l,string k,string t){} internal static void LogErrorLimited(object l,string k,string t){} } internal static class DevDiag { internal static void StopSpike(ref long t,string n,int threshold,System.Func<string> detail){} internal static void Log(System.Func<string> text){} internal static void Start(ref long t){} internal static void Stop(ref long t,string n){} internal static void Count(string n){} internal static void Count(string n,long a){} } }";
var trees=new List<SyntaxTree> { CSharpSyntaxTree.ParseText(source, options), CSharpSyntaxTree.ParseText(devDiagStub, options), CSharpSyntaxTree.ParseText(File.ReadAllText(
    Path.Combine(root,"Pathfinding/tests/FriendlyMoatMovement.Tests/ManualHarness.cs")), options) };
var destinationSyntax=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/Formations/FormationRuntime.Destinations.cs")));
var slotNames=new HashSet<string>{"CaptureGroundSlots","TraceGroundSlotSuffixes","SlotStepX","TryEnqueueVanillaCandidate","RentVisited","ReturnVisited","NativeDestination","VanillaSearchNode","visitedScratch","vanillaQueueScratch"};
var slotMembers=destinationSyntax.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c=>c.Identifier.Text=="FormationRuntime").Members.Where(m=>m switch {
    MethodDeclarationSyntax method=>slotNames.Contains(method.Identifier.Text),
    StructDeclarationSyntax type=>slotNames.Contains(type.Identifier.Text),
    FieldDeclarationSyntax field=>field.Declaration.Variables.Any(v=>slotNames.Contains(v.Identifier.Text)),_=>false});
var modelSyntax=CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/Formations/FormationModel.cs")));
var slotModel=modelSyntax.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>new[]{"NormalizeDensity","IsNativeVanillaSlotCandidate","VanillaSlotSpacing","PassesVanillaSlotSpacing"}.Contains(m.Identifier.Text));
trees.Add(CSharpSyntaxTree.ParseText("using System;using System.Collections.Generic;using Pathfinding.UnitCommands;namespace Pathfinding.UnitCommands {internal enum FormationRole { Neutral }} namespace CommandFixture {internal static class FormationModel {"+string.Join("\n",slotModel.Select(m=>m.ToFullString()))+"} internal unsafe sealed partial class FormationRuntime {private const int MapWidth=800,MaximumVanillaSelectorCandidates=4001,MaximumUnitCount=10000;"+string.Join("\n",slotMembers.Select(m=>m.ToFullString()))+"}}",options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Cursor/CursorRegionRejectPool.cs")), options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Cursor/CursorGroundRejectProof.cs")), options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/tests/FriendlyMoatMovement.Tests/ManualRejectHarness.cs")), options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/tests/FriendlyMoatMovement.Tests/ManualGroundHarness.cs")), options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/tests/FriendlyMoatMovement.Tests/ManualRecoveryHarness.cs")), options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/tests/FriendlyMoatMovement.Tests/ManualLadderHarness.cs")), options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Runtime/ManualRegionAdmissionBatch.cs")), options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Rules/GroupCommandRules.cs")), options));
// The shared manual-command owner rule binds to the fixture's player and editor doubles.
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Rules/ManualCommandOwner.cs"))
    .Replace("using SHCDESE.API;","").Replace("namespace Pathfinding.UnitCommands","namespace CommandFixture"), options));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"Pathfinding/src/UnitCommands/Ladders/SlotlessLadderApproach.cs")), options));
var references=((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))!.Split(Path.PathSeparator)
    .Select(p=>MetadataReference.CreateFromFile(p));
trees.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,"APIShared/src/Core/Collections/IndexBounds.cs")), options));
var compilation=CSharpCompilation.Create("ActualManualCommandFixture",trees,references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,allowUnsafe:true));
using var stream=new MemoryStream();var emitted=compilation.Emit(stream);
if(!emitted.Success)throw new Exception(string.Join("\n",emitted.Diagnostics.Where(d=>d.Severity==DiagnosticSeverity.Error)));
try { Assembly.Load(stream.ToArray()).GetType("CommandFixture.UnitCommandPathRuntime")!.GetMethod("Run")!.Invoke(null,null); }
catch(TargetInvocationException e){System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException??e).Throw();}
}
MoatModeFlagContract.Validate();
// GRP-01 G7: player-issued manual commands decide their owner only through ManualCommandOwner.Is, so cursor,
// admission and execution cannot disagree about AI-owned selections in the map editor. Direct IsAIPlayer
// reads under UnitCommands, Formations and CommandQueue stay limited to genuine AI behaviour (AI siege) and log text.
{
    var aiReadAllowed=new[]{"ManualCommandOwner.cs","SlotlessLadderAiSiege.cs","UnitCommandPathRuntime.WorkTargetSelection.cs"};
    var ownerOffenders=new[]{"UnitCommands","Formations","CommandQueue"}
        .SelectMany(d=>Directory.GetFiles(Path.Combine(root,"Pathfinding/src",d),"*.cs",SearchOption.AllDirectories))
        .Where(f=>!aiReadAllowed.Contains(Path.GetFileName(f))&&File.ReadAllText(f).Contains("IsAIPlayer(")).Select(Path.GetFileName).ToArray();
    if(ownerOffenders.Length!=0)
        throw new Exception("Manual-command owner checks must use ManualCommandOwner.Is: "+string.Join(", ",ownerOffenders));
    Console.WriteLine("PASS: manual-command owner checks in UnitCommands, Formations and CommandQueue use ManualCommandOwner.Is.");
}
NativeCommandDetourContract.Validate(root);
ManualAdmissionMachineTests.Validate();
CombatMemberAdmissionTests.Validate();
// Shared render ABI/dormant-gate coverage now executes APIShared VisibleMapRenderBridge.
CursorPermissionNativeTests.Validate(root);
MovementLifeGeneratorTests.Validate(root);
RallyTerrainGeneratorTests.Validate(root);
CadenceSnapshotTests.Validate(root);
FormationStartupTests.Validate(root);
FormationMoveRuntimeTests.Validate(root);
MoveMarkerRendererTests.Validate(root);
FormationMarkerFallbackTests.Validate(root);
CircleProjectionTests.Validate(root);
FormationMovementEligibilityTests.Validate(root);
FormationCommandPipelineTests.Validate(root);
FormationDispatchOutcomeTests.Validate(root);
ForbiddenMoveTargetTests.Validate(root);
Console.WriteLine("PASS: main command fixes use native probes and group fallback; actual installed RedBird contracts verified.");
