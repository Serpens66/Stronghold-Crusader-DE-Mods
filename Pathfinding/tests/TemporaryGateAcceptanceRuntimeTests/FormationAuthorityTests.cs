using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

// Execute production authorization, schema validation, receiver and dispatch together.
// Native authentication itself belongs to APIShared's independent contract tests.
internal static class FormationAuthorityTests
{
    internal static void Run(string root)
    {
        SyntaxNode Parse(string path) => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, path))).GetRoot();
        var network = Parse("Pathfinding/src/Formations/FormationRuntime.NetworkCommands.cs");
        var names = new[] { "IsAuthorizedFormationMessage", "OnPacketReceived", "TryDispatch", "ValidatePacket", "AcceptFormationOperation" };
        string methods = string.Join("\n", names.Select(name => network.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Single(m => m.Identifier.ValueText == name).ToFullString()));
        var state = Parse("Pathfinding/src/Formations/FormationRuntime.State.cs");
        var constants = new[] { "ProtocolVersion", "MapWidth", "MaximumUnitCount", "MaximumTribeCount" };
        string fields = string.Join("\n", state.DescendantNodes().OfType<FieldDeclarationSyntax>()
            .Where(f => f.Declaration.Variables.Any(v => constants.Contains(v.Identifier.ValueText))));
        var packet = Parse("Pathfinding/src/Formations/FormationOrderPacket.cs").DescendantNodes()
            .OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "FormationOrderPacket");
        packet = packet.WithAttributeLists(default).WithMembers(SyntaxFactory.List<MemberDeclarationSyntax>(
            packet.Members.Select(m => m is FieldDeclarationSyntax f ? f.WithAttributeLists(default) : m)));
        string fixture = Fixture.Replace("/* METHODS */", methods).Replace("/* CONSTANTS */", fields)
            .Replace("/* PACKET */", packet.ToFullString());
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("FormationAuthorityActualMethods", new[] {
            CSharpSyntaxTree.ParseText(fixture),
            CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Pathfinding/src/Formations/FormationModel.cs")))
        }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true,
            optimizationLevel: OptimizationLevel.Release));
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        if (!result.Success) throw new Exception(string.Join(Environment.NewLine,
            result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        Assembly.Load(stream.ToArray()).GetType("Pathfinding.UnitCommands.AuthorityFixture")!.GetMethod("Run")!.Invoke(null, null);
        Console.WriteLine("PASS: actual formation authorization/schema/receiver and synchronous dispatch; foreign/dead/unknown tribes rejected, no MP local apply.");
    }

    private const string Fixture = """
using System;
namespace APIShared.Networking {
 public sealed class AuthenticatedChoreMessage<T> { public T Packet; public int SenderPlayerId; }
 // Deliberately no Send or IsAvailable: the production dispatch can run on the Sim thread.
 public sealed class Channel { public short PacketId=71; }
 public static class ChoreTransport {
  public const int MaximumPayloadBytes=1200;
  public static int RejectAt=-1;
  public static int Calls; public static object Last; public static short Id; public static bool Ready,Accept=true,Throw;
  public static bool TrySend<T>(T packet,short id,bool ready,out int bytes,out string rejection) {
   Calls++;if(Calls==RejectAt)Accept=false;Last=packet;Id=id;Ready=ready;bytes=18;rejection=Accept?null:"transport rejected";
   if(Throw)throw new InvalidOperationException("transport exception");return Accept;
  }
 }
}
namespace SHCDESE.GameGlobals {
 public sealed class GameGlobalsManager { public static readonly GameGlobalsManager Instance=new GameGlobalsManager();public long ChoreManagerVA=1; }
}
namespace Pathfinding.UnitCommands {
 /* PACKET */
 internal enum AliveState { IsAlive=1,Dead=2 }
 internal enum TribeMoveType { DefaultInSync=2,Fast=3 }
 internal struct GameTribe { public AliveState r_AliveState;public int r_PlayerIdOwner;public uint r_GlobalId; }
 internal static class GameNetworkAPI { public static byte[] Serialize(FormationOrderPacket p)=>new byte[p.Slots.Length+80]; public static bool Multiplayer;public static bool IsMultiplayerGame()=>Multiplayer; }
 internal unsafe sealed class GameTribeManagerAPI {
  public static readonly GameTribeManagerAPI Instance=new GameTribeManagerAPI();
  public GameTribe* Tribe;public int Lookups;
  public bool TryGetTribeById(int id,out GameTribe* tribe) { Lookups++;tribe=id==17?Tribe:null;return tribe!=null; }
 }
 public unsafe sealed class AuthorityFixture {
  /* CONSTANTS */
  private enum DispatchDisposition { Rejected,Accepted }
  private APIShared.Networking.Channel packetChannel=new APIShared.Networking.Channel();
  private int applied,errors;private bool applyResult=true,throwApply;private string source;
  private bool ApplyPacket(FormationOrderPacket packet,string origin) { applied++;source=origin;if(throwApply)throw new Exception("apply");return applyResult; }
  private void LogErrorNoThrow(string message) { errors++; }
  private readonly object stateSync=new();
  private readonly System.Collections.Generic.Dictionary<int,FormationOrderPacket.AssemblyBuffer> incomingFormations=new();
  private readonly System.Collections.Generic.Dictionary<int,int> lastFormationOperations=new();
  /* METHODS */
  private static void Check(bool condition,string reason) { if(!condition)throw new Exception(reason); }
  private static FormationOrderPacket Valid()=>new FormationOrderPacket { ProtocolVersion=ProtocolVersion,OperationId=1,
   TribeId=17,TargetX=42,TargetY=24,Density=1,Formation=(byte)FormationKind.Block,UnitCount=3,
   SelectionHash=123,IsNewOrder=1,MoveType=(int)TribeMoveType.DefaultInSync };
  public static void Run() {
   var f=new AuthorityFixture();var tribe=new GameTribe{r_AliveState=AliveState.IsAlive,r_PlayerIdOwner=1};
   GameTribeManagerAPI.Instance.Tribe=&tribe;
   var m=new APIShared.Networking.AuthenticatedChoreMessage<FormationOrderPacket>{Packet=Valid(),SenderPlayerId=2};
   Check(!IsAuthorizedFormationMessage(m),"foreign owner admitted");f.OnPacketReceived(m);Check(f.applied==0,"foreign order applied");
   m.SenderPlayerId=1;Check(IsAuthorizedFormationMessage(m),"own live tribe rejected");
   f.OnPacketReceived(m);Check(f.applied==1&&f.source=="multiplayer-chore","own order missing");
   tribe.r_AliveState=AliveState.Dead;f.OnPacketReceived(m);Check(f.applied==1,"dead tribe applied");tribe.r_AliveState=AliveState.IsAlive;
   m.Packet.TribeId=18;f.OnPacketReceived(m);Check(f.applied==1,"unknown tribe applied");
   foreach(Action<FormationOrderPacket> invalidate in new Action<FormationOrderPacket>[] {
    p=>p.ProtocolVersion++,p=>p.OperationId=0,p=>p.TribeId=0,p=>p.TribeId=MaximumTribeCount,
    p=>p.TargetX=-1,p=>p.TargetY=MapWidth,p=>p.Formation=255,p=>p.Density=0,p=>p.Density=5,
    p=>p.PlacementMode=255,p=>p.DirectionSector=8,p=>p.UnitCount=0,p=>p.UnitCount=MaximumUnitCount+1,
    p=>p.SelectionHash=0,p=>p.IsNewOrder=2,p=>p.MoveType=-1,p=>p.AspectWidth=1 }) {
     m.Packet=Valid();invalidate(m.Packet);int lookups=GameTribeManagerAPI.Instance.Lookups;
     f.OnPacketReceived(m);Check(f.applied==1&&GameTribeManagerAPI.Instance.Lookups==lookups,"schema failure reached tribe/apply");
   }
   m.Packet=null;f.OnPacketReceived(m);f.OnPacketReceived(null);Check(f.applied==1,"null delivery applied");
   m.Packet=Valid();f.OnPacketReceived(m);Check(f.applied==1,"replay accepted");
   tribe.r_GlobalId++;Check(!IsAuthorizedFormationMessage(m),"recycled tribe accepted");tribe.r_GlobalId--;
   Check(f.AcceptFormationOperation(2,int.MaxValue)&&f.AcceptFormationOperation(2,1)&&!f.AcceptFormationOperation(2,int.MaxValue),"operation wrap");
   m.Packet.OperationId=2;f.applyResult=false;f.OnPacketReceived(m);Check(f.errors==1,"apply rejection not reported");
   m.Packet.OperationId=3;f.throwApply=true;f.OnPacketReceived(m);Check(f.errors==2,"apply exception escaped");f.throwApply=false;f.applyResult=true;
   GameNetworkAPI.Multiplayer=true;int before=f.applied;var packet=Valid();
   Check(f.TryDispatch(packet,out var rejection)==DispatchDisposition.Accepted&&rejection==null,"MP send rejected");
   Check(f.applied==before&&APIShared.Networking.ChoreTransport.Calls==1&&ReferenceEquals(APIShared.Networking.ChoreTransport.Last,packet)
    &&APIShared.Networking.ChoreTransport.Id==71&&APIShared.Networking.ChoreTransport.Ready,"MP send bypassed synchronized transport");
   APIShared.Networking.ChoreTransport.Accept=false;Check(f.TryDispatch(packet,out rejection)==DispatchDisposition.Rejected&&rejection=="transport rejected","send rejection lost");
   APIShared.Networking.ChoreTransport.Throw=true;Check(f.TryDispatch(packet,out rejection)==DispatchDisposition.Rejected&&rejection=="transport exception","send exception escaped");
   APIShared.Networking.ChoreTransport.Throw=false;int sends=APIShared.Networking.ChoreTransport.Calls;
   f.packetChannel=null;Check(f.TryDispatch(packet,out rejection)==DispatchDisposition.Rejected&&rejection=="packet hook is unavailable","missing channel accepted");
   f.packetChannel=new APIShared.Networking.Channel();SHCDESE.GameGlobals.GameGlobalsManager.Instance.ChoreManagerVA=0;
   Check(f.TryDispatch(packet,out rejection)==DispatchDisposition.Rejected&&rejection=="Chore manager is unavailable","missing Chore manager accepted");
   Check(APIShared.Networking.ChoreTransport.Calls==sends&&f.applied==before,"unavailable MP sent/applied");
   GameNetworkAPI.Multiplayer=false;Check(f.TryDispatch(packet,out rejection)==DispatchDisposition.Accepted&&f.source=="singleplayer"&&f.applied==before+1,"SP apply lost");
   f.applyResult=false;Check(f.TryDispatch(packet,out rejection)==DispatchDisposition.Rejected&&rejection!=null,"SP rejection lost");
   GameNetworkAPI.Multiplayer=true;SHCDESE.GameGlobals.GameGlobalsManager.Instance.ChoreManagerVA=1;
   var split=Valid();split.OperationId=4;split.UnitCount=267;split.BlockCount=3;split.Slots=new byte[267*9];
   split.SelectionHash=14695981039346656037UL;
   var rng=new Random(123);
   for(int i=1;i<=267;i++){
     uint global=(uint)rng.Next(1,int.MaxValue);
     split.WriteRow(i-1,i,global,rng.Next(640000));
     split.SelectionHash=unchecked((split.SelectionHash^(uint)i)*1099511628211UL);
     split.SelectionHash=unchecked((split.SelectionHash^global)*1099511628211UL);
   }
   APIShared.Networking.ChoreTransport.Accept=true;
   APIShared.Networking.ChoreTransport.RejectAt=sends+2;
   Check(f.TryDispatch(split,out rejection)==DispatchDisposition.Rejected&&APIShared.Networking.ChoreTransport.Calls==sends+2,"continued after failed block");
   var parts=split.TransportPackets();before=f.applied;f.applyResult=true;
   void Receive(int index){m.Packet=parts[index];f.OnPacketReceived(m);}
   Receive(2);Receive(0);Receive(2);
   m.SenderPlayerId=2;Receive(1);m.SenderPlayerId=1;
   tribe.r_GlobalId++;Receive(1);tribe.r_GlobalId--;
   Check(f.applied==before,"partial or foreign completion");
   Receive(1);Receive(1);Receive(0);Receive(2);
   Check(f.applied==before+1,"missing or duplicate formation");
   split.OperationId=5;parts=split.TransportPackets();Receive(0);
   m.Packet=Valid();m.Packet.OperationId=6;f.OnPacketReceived(m);
   Receive(1);Receive(2);
   Check(f.applied==before+2&&f.incomingFormations.Count==0,"older incomplete order revived");
   GameTribeManagerAPI.Instance.Tribe=null;
  }
 }
}
""";
}
