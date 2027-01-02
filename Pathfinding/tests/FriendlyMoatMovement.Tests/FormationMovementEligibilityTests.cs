using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

internal static class FormationMovementEligibilityTests
{
    internal static void Validate(string root)
    {
        // Compile the actual command records, Pre/Post handling and fallback engine.
        // Only external publishers/game memory are simulated; permission is never
        // implemented by a duplicate test predicate or an invented type blacklist.
        var syntax = CSharpSyntaxTree.ParseText(FeatureSourceModel.Read(root,
            "FormationRuntime", "Pathfinding/src/Formations")).GetRoot();
        string[] methods = { "OnUnitMoveHere", "PruneUnitAssignmentFrames",
            "ClearUnitAssignmentFrames", "TryGetMatchingUnit", "FinishUnitAssignmentFrame",
            "RunUnitFallbacks", "LogFormationOrderResult", "OnTribeIssueOrderMoveHere",
            "ComputeSelectionHash", "CombineAdmissionPlanHash", "ComputePlanHash", "PublishFormationDestinations",
            "PlanFormation", "RecordFormationExecution" };
        string[] types = { "ActiveFormationCommand", "UnitAssignmentFrame", "NativeDestination",
            "UnitFallbackAttempt", "UnitFallbackRequest", "UnitFallbackSummary", "SelectionIdentity" };
        string members = string.Join("\n", syntax.DescendantNodes()
            .Where(n => n is MethodDeclarationSyntax m && m.ExplicitInterfaceSpecifier == null && methods.Contains(m.Identifier.Text) ||
                n is BaseTypeDeclarationSyntax t && types.Contains(t.Identifier.Text))
            .Select(n => n.ToFullString()));
        string fixture = """
using System;using System.Linq;using System.Collections.Generic;
using SHCDESE.Interop;using SHCDESE.API;using SHCDESE.EventAPI;using SHCDESE.EventAPI.Units;
namespace SHCDESE.EventAPI {public enum EventHookPhase {Pre,Post}}
namespace SHCDESE.EventAPI.Tribes {public class TribeIssueOrderMoveHereEventArgs {public int TribeId,TileX,TileY;public EventHookPhase Phase;public bool SkipOriginalFunction;public long ReturnValue;}}
namespace SHCDESE.EventAPI.Units {
    public class UnitMoveHereEventArgs {
        public EventHookPhase Phase;public int UnitId,TileX,TileY,Unknown;
        public bool SkipOriginalFunction;public long ReturnValue;
    }
}
namespace SHCDESE.Interop {
    public struct GameUnit {
        public uint r_GlobalId;public int r_TribeId;public bool Alive;
        public ushort r_TargetTilePositionX,r_TargetTilePositionY,r_TargetTilePositionX2,r_TargetTilePositionY2,r_AttackMoveToTargetTileX,r_AttackMoveToTargetTileY;
    }
}
namespace APIShared.Units { internal static class UnitOrders { internal static bool IsProgrammaticOrder(int tribe) => false; } }
namespace APIShared {
    public unsafe static class UnitAccess {
        public static GameUnit* Units;
        public static bool TryGetById(int id,out GameUnit* unit,out int index) {
            index=id-1;unit=id>=1&&id<=8?Units+index:null;return unit!=null;
        }
        public static bool IsReallyAlive(GameUnit* unit)=>unit->Alive;
    }
}
// This fixture asserts the enabled compact fallback summary, so its logging boundary
// explicitly opts in; the actual logger's disabled path is covered separately.
namespace Shared { public static class DevDiag { public static void Log(Func<string> m) {} } public static class DebugLogHelper { public static bool DiagnosticsEnabled => true; public static void LogWarningLimited(object l,string k,string m) {} } }
namespace SHCDESE.API {
    public class GameUnitManagerAPI {
        public static GameUnitManagerAPI Instance=new GameUnitManagerAPI();
        public Action<int,int,int,int> Move;
        public void MoveToTile(int id,int x,int y,int unknown)=>Move(id,x,y,unknown);
    }
}
namespace Pathfinding.UnitCommands {
    using SHCDESE.EventAPI.Tribes;
    internal static class UnitCommandPathAPI {internal static Commands Runtime=new Commands();internal static UnitCommandTraversalProvider Traversal;}
    internal class UnitCommandTraversalProvider {internal int Plans,Tribe;internal int[] Ids,Xs;internal virtual void ObserveFormationDestinations(int tribeId,int[] unitIds,uint[] globalIds,int[] targetX,int[] targetY){Plans++;Tribe=tribeId;Ids=unitIds;Xs=targetX;}}
    // Route graph seam of FormationRuntime's per-unit Post (WEG-05): no ladder redirect unless a test sets one.
    internal delegate bool LadderStageProbe(object args,int x,int y,out int entryX,out int entryY);
    internal sealed class Commands {internal int Binds,AnchorUnit; internal bool IsLadderStageOf(object args,int x,int y,out int entryX,out int entryY){entryX=entryY=-1;return LadderStage!=null&&LadderStage(args,x,y,out entryX,out entryY);} internal LadderStageProbe LadderStage;
        internal EligibilityFixture.NativeDestination[] PlanFormationSlots(TribeIssueOrderMoveHereEventArgs args,int tribe,int x,int y,FormationUnit[] units,EligibilityFixture.NativeDestination[] destinations){
            if(destinations.Length==0)return destinations;Binds++;for(int i=0;i<units.Length;i++)if(units[i].UnitId==AnchorUnit)destinations[i]=new EligibilityFixture.NativeDestination(0,562,360,destinations[i].Role);return destinations;}
        internal bool TryRejectPreparedFormationWithoutSlots(TribeIssueOrderMoveHereEventArgs args){args.SkipOriginalFunction=true;args.ReturnValue=0;return true;}
        internal void RejectPreparedMove(TribeIssueOrderMoveHereEventArgs args) { args.SkipOriginalFunction=true;args.ReturnValue=0; } internal int Blocked;
        internal FormationUnit[] AdmitFormationMembers(FormationUnit[] units,int tribe,int x,int y)=>units.Where(u=>u.UnitId>Blocked).ToArray();
    }
    public unsafe class EligibilityFixture {
        private object log; private readonly object stateSync=new object();private bool Enabled=true;private Commands commandRuntime=UnitCommandPathAPI.Runtime;
        private ActiveFormationCommand activeCommand;private UnitAssignmentFrame unitAssignmentFrame;
        private UnitFallbackAttempt unitFallbackAttempt;
        private PendingFormationCommand pendingCommand;
        private ActiveFormationCommand commonGroupCommand;
        private FormationUnit[] ordered;
        private int availableSlots=8,plannedCount,plannedRows;
        private void DetectUnexpectedSecondOrder(TribeIssueOrderMoveHereEventArgs args,PendingFormationCommand pending){}
        private void RecordFormationVeto(TribeIssueOrderMoveHereEventArgs args,string reason){}
        private void RecordFormationTargets(TribeIssueOrderMoveHereEventArgs args,int count){}
        private FormationUnit[] CaptureOrderedGroupUnits(int tribe)=>ordered;
        private NativeDestination[] BuildManagedDestinations(int x,int y,FormationKind kind,int density,int direction,int rows,
            RangedPlacementMode placement,FormationUnit[] units,bool explicitDirection,out FormationDirectionIndicator indicator) {
            indicator=default;plannedCount=units.Length;plannedRows=rows;
            if(units.Length>availableSlots)throw new Exception("No room for all selected units");
            return units.Select(u=>new NativeDestination(0,570+u.UnitId,361,u.Role)).ToArray();
        }
        private readonly List<string> Logs=new List<string>();
        private void LogDebugNoThrow(string text)=>Logs.Add(text);
        private void LogWarningNoThrow(string text)=>Logs.Add(text);
        private void DisableAfterNativeFailure(string contract,Exception e)=>throw new Exception(contract,e);
        private class FormationOrderPacket {public int TribeId=415,TargetX=562,TargetY=360,IsNewOrder=1,OperationId=12;
            public int Formation,Density=2,DirectionSector,AspectWidth=3,AspectDepth=2,PlacementMode;}
        private class PendingFormationCommand {
            public FormationOrderPacket Packet=new FormationOrderPacket();public string Source="fixture";
            public bool NativeDispatchObserved;
            public bool Matches(TribeIssueOrderMoveHereEventArgs args)=>true;
        }
        __MEMBERS__
        private static void Check(bool value,string message) {if(!value)throw new Exception(message);}
        private ActiveFormationCommand CreateCommand(params int[] types) {
            var units=types.Select((type,index)=>new FormationUnit(index+1,(uint)(index+101),type,FormationRole.Neutral)).ToArray();
            var destinations=units.Select(u=>new NativeDestination(0,570+u.UnitId,361,FormationRole.Neutral)).ToArray();
            return activeCommand=new ActiveFormationCommand(new PendingFormationCommand(),FormationKind.Line,2,units,destinations);
        }
        private void Complete(int id,long result,bool veto=false,bool missingPost=false,bool changedArgs=false,bool targetMatches=true) {
            var pre=new UnitMoveHereEventArgs {Phase=EventHookPhase.Pre,UnitId=id,TileX=562,TileY=360,Unknown=7};
            OnUnitMoveHere(pre);
            Check(pre.TileX==570+id,"Formation target was not assigned to permitted member");
            if(veto)pre.SkipOriginalFunction=true;
            if(changedArgs)pre.Unknown=8;
            if(!veto&&!missingPost) {
                var unit=APIShared.UnitAccess.Units+id-1;
                // 196280: X2/Y2 is the requested tile; X/Y only the current leg (here a ladder waypoint).
                if(result>0) {unit->r_TargetTilePositionX2=(ushort)(targetMatches?pre.TileX:599);unit->r_TargetTilePositionY2=(ushort)pre.TileY;
                    unit->r_TargetTilePositionX=(ushort)(pre.TileX-4);unit->r_TargetTilePositionY=(ushort)pre.TileY;}
                OnUnitMoveHere(new UnitMoveHereEventArgs {Phase=EventHookPhase.Post,UnitId=id,TileX=562,TileY=360,Unknown=7,ReturnValue=result});
            }
        }
        private UnitFallbackSummary Finish(ActiveFormationCommand command) {
            ClearUnitAssignmentFrames(command);activeCommand=null;
            return RunUnitFallbacks(command);
        }
        public static void Run() {
            GameUnit* memory=stackalloc GameUnit[8];APIShared.UnitAccess.Units=memory;
            for(int i=0;i<8;i++)memory[i]=new GameUnit {Alive=true,r_GlobalId=(uint)(i+101),r_TribeId=415};
            var calls=new List<(int Id,int Unknown)>();EligibilityFixture current=null;
            GameUnitManagerAPI.Instance.Move=(id,x,y,unknown)=>{
                calls.Add((id,unknown));memory[id-1].r_TargetTilePositionX2=(ushort)x;memory[id-1].r_TargetTilePositionY2=(ushort)y;
                memory[id-1].r_TargetTilePositionX=(ushort)(x-4);memory[id-1].r_TargetTilePositionY=(ushort)y;
                current.OnUnitMoveHere(new UnitMoveHereEventArgs {Phase=EventHookPhase.Post,UnitId=id,TileX=x,TileY=y,Unknown=unknown,ReturnValue=1});
            };
            // The default group slot was already applied when FormationRuntime received Pre.
            // Post still carries the original click. A different Post must never authorize a retry.
            foreach (bool matchingPost in new[] { true, false }) {
                current=new EligibilityFixture();calls.Clear();var redirected=current.CreateCommand(22);
                var pre=new UnitMoveHereEventArgs {Phase=EventHookPhase.Pre,UnitId=1,TileX=569,TileY=359,Unknown=7};
                current.OnUnitMoveHere(pre,(562,360));
                memory[0].r_TargetTilePositionX2=(ushort)pre.TileX;
                memory[0].r_TargetTilePositionY2=(ushort)pre.TileY;
                current.OnUnitMoveHere(new UnitMoveHereEventArgs {Phase=EventHookPhase.Post,UnitId=1,
                    TileX=matchingPost?562:569,TileY=matchingPost?360:359,Unknown=7,ReturnValue=matchingPost?1:0});
                current.Finish(redirected);
                Check(redirected.ObservedTerminalCount==(matchingPost?1:0) &&
                    redirected.SuccessfulTerminalCount==(matchingPost?1:0) && calls.Count==0,
                    "Post must match the click, not the previously assigned group slot");
                Check(pre.TileX==(matchingPost?571:569) && pre.TileY==(matchingPost?361:359),
                    "A rejected frame must restore the previous slot");
            }
            // Standard/Assassin selectors and the native moat common path all end
            // at these events. Native-excluded members receive no terminal event.
            foreach(string path in new[]{"standard","assassin","common"}) {
                current=new EligibilityFixture();calls.Clear();var command=current.CreateCommand(0x3d,0x28,0x29,22,23,24);
                if(path=="common")command.CommonPathEntered=true;else command.RecordSelectorAssignment(path=="assassin");
                current.Complete(4,1); // Allowed soldier succeeds, three stationary engines are skipped.
                current.Complete(5,0); // Allowed soldier fails only at its formation slot.
                // Slot 6 models any other native state exclusion: no call, no inferred permission.
                var summary=current.Finish(command);
                Check(calls.SequenceEqual(new[]{(5,7)}),path+": skipped/successful member moved or parameter lost");
                Check(command.SkippedTerminalCount==4&&command.ObservedTerminalCount==2,"Native skipped accounting");
                Check(summary.Succeeded==1&&summary.TechnicalErrors==0,"Allowed fallback failed");
                current.LogFormationOrderResult(command,1,summary);
                var support=new FormationMoveSupport(415,562,360);
                FormationMoveSupport.Current=support;
                current.RecordFormationExecution(new TribeIssueOrderMoveHereEventArgs{TribeId=415,TileX=562,TileY=360},command,1,summary);
                FormationMoveSupport.Current=null;
                Check(support.ExecutionSummaryObserved&&support.ExpectedMembers==6&&support.TerminalNotAttempted==4&&
                    support.TerminalAttempts==2&&support.TerminalObserved==2&&support.FormationSucceeded==1&&
                    support.FallbackSucceeded==1&&support.FallbackFailed==0&&support.FallbackTechnicalErrors==0,
                    "Support snapshot must distinguish skipped members and successful fallback");
                Check(current.Logs.Count==1&&current.Logs[0].Contains("FORMATION_FALLBACK_SUMMARY")&&
                    current.Logs[0].Contains("succeeded=1")&&current.Logs[0].Contains("rejected=0"),
                    "Expected one compact group summary without per-unit/skipped chatter");
            }
            foreach(string reason in new[]{"veto","missing-post","changed-args","success-different-target","unexpected-return"}) {
                current=new EligibilityFixture();calls.Clear();var command=current.CreateCommand(22);
                current.Complete(1,reason=="success-different-target"?1:reason=="unexpected-return"?-1:0,
                    veto:reason=="veto",missingPost:reason=="missing-post",changedArgs:reason=="changed-args",targetMatches:false);
                current.Finish(command);Check(calls.Count==0,"Unauthorized retry: "+reason);
            }
            foreach(string reason in new[]{"global-id","tribe","dead"}) {
                current=new EligibilityFixture();calls.Clear();var command=current.CreateCommand(22);current.Complete(1,0);
                if(reason=="global-id")memory[0].r_GlobalId++;if(reason=="tribe")memory[0].r_TribeId++;if(reason=="dead")memory[0].Alive=false;
                current.Finish(command);Check(calls.Count==0,"Identity revalidation failed: "+reason);
                memory[0]=new GameUnit {Alive=true,r_GlobalId=101,r_TribeId=415};
            }
            current=new EligibilityFixture();calls.Clear();var repeated=current.CreateCommand(22);
            current.Complete(1,0);current.Complete(1,0);current.Finish(repeated);
            Check(calls.SequenceEqual(new[]{(1,7)}),"Repeated failed native calls produced multiple retries");
            current=new EligibilityFixture();calls.Clear();var nested=current.CreateCommand(22,23);
            current.Complete(1,0,missingPost:true);current.Complete(2,0);current.Finish(nested);
            Check(calls.SequenceEqual(new[]{(2,7)}),"Unobserved parent borrowed child feedback");
            current=new EligibilityFixture();calls.Clear();var abandoned=current.CreateCommand(22);
            current.Complete(1,0,missingPost:true);current.Complete(1,0);current.Finish(abandoned);
            Check(calls.Count==0,"Ambiguous same-unit parent acquired fallback permission");
            current=new EligibilityFixture();calls.Clear();var empty=current.CreateCommand(0x3d,0x28,0x29);
            current.Finish(empty);Check(calls.Count==0&&empty.SkippedTerminalCount==3,"Stationary-only group moved");
            var skipped=new FormationMoveSupport(415,562,360){PostReturn=1,Assigned=0};
            FormationMoveSupport.Current=skipped;
            current.RecordFormationExecution(new TribeIssueOrderMoveHereEventArgs{TribeId=415,TileX=562,TileY=360},empty,0,new UnitFallbackSummary(0,0,0));
            FormationMoveSupport.Current=null;
            Check(skipped.ShouldWarn&&skipped.TerminalAttempts==0&&skipped.TerminalObserved==0&&
                skipped.TerminalNotAttempted==3&&skipped.Describe().Contains("terminalNotAttempted=3")&&
                !skipped.Describe().Contains("vanillaSkipped"),"No observed targets must not invent failed terminal calls or native causes");
            foreach(int blocked in new[]{0,3,5}) {
                current=new EligibilityFixture();
                current.ordered=Enumerable.Range(1,6).Select(id=>new FormationUnit(id,(uint)(id+100),22,FormationRole.Neutral)).ToArray();
                current.pendingCommand=new PendingFormationCommand();var packet=current.pendingCommand.Packet;
                packet.Formation=(int)FormationKind.Line;
                current.availableSlots=6-blocked;UnitCommandPathAPI.Runtime.Blocked=blocked;
                current.OnTribeIssueOrderMoveHere(new TribeIssueOrderMoveHereEventArgs{Phase=EventHookPhase.Pre});
                Check(current.plannedCount==6-blocked && current.activeCommand.ExpectedCount==6-blocked,
                    "only admitted members occupy formation slots on a small island");
                Check(current.plannedRows==Math.Min(2,6-blocked),"formation retains requested rows for the admitted subset");
                Check(current.activeCommand.ExecutionPlanHash!=0,"execution hash includes full selection and admitted mask");
            }
            // The traversal provider receives the admitted plan once: every planned unit with its slot.
            var provider=new UnitCommandTraversalProvider();UnitCommandPathAPI.Traversal=provider;
            current=new EligibilityFixture();
            current.ordered=Enumerable.Range(1,6).Select(id=>new FormationUnit(id,(uint)(id+100),22,FormationRole.Neutral)).ToArray();
            current.pendingCommand=new PendingFormationCommand();var planPacket=current.pendingCommand.Packet;
            planPacket.Formation=(int)FormationKind.Line;
            current.availableSlots=6;UnitCommandPathAPI.Runtime.Blocked=0;
            current.OnTribeIssueOrderMoveHere(new TribeIssueOrderMoveHereEventArgs{Phase=EventHookPhase.Pre});
            Check(provider.Plans==1&&provider.Ids.Length==current.activeCommand.ExpectedCount&&
                provider.Ids.All(id=>current.activeCommand.TryGetUnitDestination(id,out NativeDestination d,out _)&&provider.Xs[Array.IndexOf(provider.Ids,id)]==d.X),
                "the formation plan does not reach the traversal provider exactly once with each unit's slot");
            UnitCommandPathAPI.Traversal=null;
            current=new EligibilityFixture();
            current.ordered=new[]{new FormationUnit(1,101,22,FormationRole.Neutral),new FormationUnit(2,102,22,FormationRole.Neutral)};
            current.pendingCommand=new PendingFormationCommand();
            var exact=current.pendingCommand;
            UnitCommandPathAPI.Runtime.Binds=0;UnitCommandPathAPI.Runtime.AnchorUnit=2;
            var exactArgs=new TribeIssueOrderMoveHereEventArgs{Phase=EventHookPhase.Pre};
            current.OnTribeIssueOrderMoveHere(exactArgs);
            Check(exact.NativeDispatchObserved && current.pendingCommand==null && current.activeCommand!=null &&
                current.plannedCount==2 && UnitCommandPathAPI.Runtime.Binds==1 && !exactArgs.SkipOriginalFunction &&
                current.activeCommand.TryGetUnitDestination(1,out NativeDestination kept,out _) && kept.X==571 &&
                current.activeCommand.TryGetUnitDestination(2,out NativeDestination clicked,out _) && clicked.X==562 && clicked.Y==360,
                "G18/FOR-01: an exact command keeps its formation; a member that cannot be bound to its slot keeps the clicked tile");
            UnitCommandPathAPI.Runtime.AnchorUnit=0;
            current=new EligibilityFixture();current.pendingCommand=new PendingFormationCommand();
            var consumed=current.pendingCommand;
            current.OnTribeIssueOrderMoveHere(new TribeIssueOrderMoveHereEventArgs{Phase=EventHookPhase.Pre,SkipOriginalFunction=true});
            Check(consumed.NativeDispatchObserved && current.activeCommand==null && current.plannedCount==0,
                "all-rejected order is handled without planning slots or replaying native movement");
            current=new EligibilityFixture();current.ordered=new[]{new FormationUnit(1,101,22,FormationRole.Neutral)};
            current.pendingCommand=new PendingFormationCommand();
            UnitCommandPathAPI.Runtime.Blocked=0;
            current.OnTribeIssueOrderMoveHere(new TribeIssueOrderMoveHereEventArgs{Phase=EventHookPhase.Pre});
            Check(current.activeCommand!=null && current.plannedCount==1,"single survivor must be planned");
            UnitCommandPathAPI.Runtime.Blocked=0;
            APIShared.UnitAccess.Units=null;
        }
    }
}
""";
        fixture = fixture.Replace("__MEMBERS__", members);
        var trees = new[] { "FormationModel.cs", "FormationPresentation.cs", "FormationMoveSupport.cs" }
            .Select(p => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
                "Pathfinding/src/Formations", p))))
            .Append(CSharpSyntaxTree.ParseText(fixture));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("ProductionFormationMovementEligibility", trees, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
        using var output = new MemoryStream();var result = compilation.Emit(output);
        if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(output.ToArray()).GetType("Pathfinding.UnitCommands.EligibilityFixture")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        Console.WriteLine("PASS: production formation command/event/fallback flow preserves native skipped members, vetoes, missing feedback, successes and current identity; only observed zero gets one retry.");
    }
}
