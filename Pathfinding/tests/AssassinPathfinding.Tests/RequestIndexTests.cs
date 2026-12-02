using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

internal static partial class Program
{
    private static void TestActualRequestIndex(string[] args)
    {
        string root = Path.GetFullPath(args[0]);
        var runtime = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "Pathfinding/src/Assassins/AssassinPathfindingRuntime.cs"))).GetRoot();
        string methods = string.Join("\n", runtime.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.Text is "BuildRequestIndex" or "TryFindRequestAt" or "IsLiveAssassin" or
                "MergeRequestInfo" or "GetCoordinateIndex")
            .Select(m => m.ToFullString()));
        string info = runtime.DescendantNodes().OfType<StructDeclarationSyntax>()
            .Single(s => s.Identifier.Text == "AssassinRequestInfo").ToFullString();
        var access = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "APIShared/src/Units/Selection/UnitAccess.cs"))).GetRoot();
        string alive = access.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.Text == "IsReallyAlive" &&
                m.ParameterList.Parameters[0].Modifiers.Any(SyntaxKind.InKeyword)).ToFullString();
        string fixture = """
using System;
using System.Collections.Generic;
enum AliveState { None=0, IsAlive=2, MarkedForDeletion=3 }
enum eChimps { Other=1, CHIMP_TYPE_ARAB_ASSASIN=73 }
struct GameUnit {
 public AliveState r_AliveState;
 public eChimps r_UnitChimp;
 public ushort r_IsKilledByProjectile;
 public int r_CurrentTilePositionX,r_CurrentTilePositionY,r_ControllableForPlayerId,r_CurrentSpeed;
}
static class UnitAccess { ALIVE }
sealed class GameUnitManagerAPI {
 public static readonly GameUnitManagerAPI Instance=new();
 public GameUnit[] Units;
 public Span<GameUnit> GetUnitsAsSpan()=>Units;
}
static class AssassinGateRoutePolicy {
 public static int ReadControlPlayer(int control)=>control;
}
public static class RequestIndexFixture {
 const int MapWidth=800;
 METHODS
 INFO
 public static void Run() {
 void Assert(bool value,string label){if(!value)throw new Exception(label);}
 GameUnit Unit(int player,int delay,uint death=0,AliveState state=AliveState.IsAlive)=>
  new() { r_AliveState=state,r_UnitChimp=eChimps.CHIMP_TYPE_ARAB_ASSASIN,
   r_CurrentTilePositionX=10,r_CurrentTilePositionY=20,r_ControllableForPlayerId=player,
   r_CurrentSpeed=delay,r_IsKilledByProjectile=(ushort)death };
 var live=Unit(2,4);
 GameUnitManagerAPI.Instance.Units=new[]{live,Unit(3,99,1),Unit(2,88,2),Unit(4,77,0,AliveState.MarkedForDeletion),Unit(5,66,0,AliveState.None)};
 var result=BuildRequestIndex(); var value=result[GetCoordinateIndex(10,20)];
 Assert(result.Count==1&&!value.Ambiguous&&!value.GateAmbiguous,"corpses do not make live player ambiguous");
 Assert(value.PlayerId==2&&value.GatePlayerId==2&&value.SpeedDelay==4,"corpses do not change owner or weight");
 GameUnitManagerAPI.Instance.Units=new[]{Unit(3,99,1),Unit(2,88,2)};
 Assert(BuildRequestIndex().Count==0,"corpse-only coordinate has no request");
 GameUnitManagerAPI.Instance.Units=new[]{live,Unit(2,9,0x10000)};
 value=BuildRequestIndex()[GetCoordinateIndex(10,20)];
 Assert(!value.Ambiguous&&value.SpeedDelay==9,"unrelated upper word preserves live slowest speed");
 GameUnitManagerAPI.Instance.Units=new[]{live,Unit(3,7)};
 value=BuildRequestIndex()[GetCoordinateIndex(10,20)];
 Assert(value.Ambiguous&&value.GateAmbiguous,"different living players remain ambiguous");

 void CheckCoordinate(Dictionary<int,AssassinRequestInfo> index,int x,int y) {
  bool expected=index.TryGetValue(GetCoordinateIndex(x,y),out AssassinRequestInfo indexed);
  bool found=TryFindRequestAt(x,y,out AssassinRequestInfo direct);
  Assert(found==expected&&(!found||(indexed.PlayerId==direct.PlayerId&&indexed.GatePlayerId==direct.GatePlayerId&&
   indexed.SpeedDelay==direct.SpeedDelay&&indexed.Ambiguous==direct.Ambiguous&&indexed.GateAmbiguous==direct.GateAmbiguous)),
   "live coordinate scan preserves the full index answer");
 }
 var random=new Random(582143);
 var units=new GameUnit[10000];
 for(int i=0;i<units.Length;i++) {
  units[i]=Unit(random.Next(0,10),random.Next(30),random.Next(4)==0?1u:0u);
  units[i].r_CurrentTilePositionX=random.Next(-1,15);
  units[i].r_CurrentTilePositionY=random.Next(2,7);
  if(i%4==0) units[i].r_UnitChimp=eChimps.Other;
  if(i%5==0) units[i].r_AliveState=AliveState.MarkedForDeletion;
 }
 units[0]=live;
 GameUnitManagerAPI.Instance.Units=units;
 result=BuildRequestIndex();
 for(int x=0;x<17;x++)
 for(int y=1;y<8;y++) CheckCoordinate(result,x,y);
 CheckCoordinate(result,10,20);
 units[0].r_CurrentTilePositionX=19;
 Assert(!TryFindRequestAt(10,20,out _)&&TryFindRequestAt(19,20,out var moved)&&moved.PlayerId==2,
  "unscoped requests reread moves within the same simulation tick");
 _=TryFindRequestAt(19,20,out _);
 long allocationStart=GC.GetAllocatedBytesForCurrentThread();
 for(int i=0;i<100;i++) _=TryFindRequestAt(19,20,out _);
 Assert(GC.GetAllocatedBytesForCurrentThread()==allocationStart,"unscoped requests allocate no index");
 }
}
""";
        fixture = fixture.Replace("ALIVE", alive).Replace("METHODS", methods).Replace("INFO", info);
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("ActualAssassinRequestIndex",
            new[] { CSharpSyntaxTree.ParseText(fixture) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Check(emitted.Success, "production request index and life predicate compile: " +
            string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(stream.ToArray()).GetType("RequestIndexFixture").GetMethod("Run").Invoke(null, null); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
        Check(true, "actual indexed and single-coordinate requests preserve live ambiguity and weights without unscoped allocation");
    }
}
