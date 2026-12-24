using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using System.Reflection;

string root = AppContext.BaseDirectory;
while (!File.Exists(Path.Combine(root, "RandomEvents/src/RandomEventsRuntime.cs")))
    root = Directory.GetParent(root)?.FullName ?? throw new Exception("Workspace not found.");
var runtime = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "RandomEvents/src/RandomEventsRuntime.cs"))).GetRoot();
var members = runtime.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "RandomEventsRuntime").Members
    .Where(m => m is MethodDeclarationSyntax method && method.Identifier.Text == "ActivatePendingBanditGroup" ||
        m is StructDeclarationSyntax type && new[] { "PendingBanditGroup", "BanditMoveTarget", "BanditUnitReference" }.Contains(type.Identifier.Text));
var repair = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "RandomEvents/src/RandomEventsRuntime.Resync.cs"))).GetRoot();
var repairMembers = repair.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "RandomEventsRuntime").Members
    .Where(m => m is not MethodDeclarationSyntax method || method.Identifier.Text != "RegisterResync");
var gate = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, "Shared/Runtime/Diagnostics/DebugLogHelper.cs"))).GetRoot()
    .DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.Text == "LogRateGate");
// A real omitted-unit regression: execute the entire production activation method
// and limiter. Only game lookups/orders are simulated; counters expose log-only rereads.
string fixture = """
using System;using System.IO;using System.Linq;using System.Collections.Generic;using System.Diagnostics;using System.Runtime.InteropServices;using SHCDESE.API;using SHCDESE.Interop;using RandomEvents;
public enum AliveState{NeedsInit=1,IsAlive=2,Dead=0}public enum eStructs{Ordinary,Excluded}enum TribeStance{Aggressive}enum TribeMoveType{DefaultInSync}
struct GamePlayerResources{public int r_LordUnitId;}
namespace SHCDESE.Interop{public struct GameBuilding{public uint r_GlobalId;public AliveState r_AliveState;public int r_PlayerIdOwner;public eStructs r_BuildingType;}}
struct GameUnit{public uint r_GlobalId;public int r_ControllableForPlayerId,r_TribeId,r_TribeLeaderUnitId,r_CurrentTilePositionX,r_CurrentTilePositionY;public bool Alive;public AliveState r_AliveState;}
struct GameTribe{public uint r_GlobalId;public int r_PlayerIdOwner;public TribeStance r_TribeStance;}
unsafe class GamePlayerManagerAPI{public const int MAX_PLAYERS=8;public static GamePlayerManagerAPI Instance=new();private GamePlayerResources* p=(GamePlayerResources*)Marshal.AllocHGlobal(sizeof(GamePlayerResources));public GamePlayerManagerAPI(){*p=default;}public bool TryGetPlayerResourcesById(int id,out GamePlayerResources* r){r=p;return true;}public int GetPlayerTeam(int id)=>9;public bool IsPlayerAlliedTo(int a,int b)=>false;}
namespace SHCDESE.API{public unsafe class GameBuildingManagerAPI{public static GameBuildingManagerAPI Instance=new();public bool Found=true;public int Reads;public GameBuilding* P=(GameBuilding*)Marshal.AllocHGlobal(sizeof(GameBuilding));public bool IsValidId(int id)=>id>0&&id<=100;public bool TryGetBuildingById(int id,out GameBuilding* p){Reads++;p=P;return Found;}public Span<GameBuilding> GetBuildingsAsSpan()=>Span<GameBuilding>.Empty;}}
class GameUnitManagerAPI{public static GameUnitManagerAPI Instance=new();}
unsafe class GameTribeManagerAPI{public static GameTribeManagerAPI Instance=new();public int Creates,Moves,Assignments;public (int X,int Y) Destination;public GameTribe* P=(GameTribe*)Marshal.AllocHGlobal(sizeof(GameTribe));public uint Create(int owner){Creates++;*P=new(){r_GlobalId=99,r_PlayerIdOwner=owner};return 7;}public bool TryGetTribeById(int id,out GameTribe* p){p=P;return true;}public bool AssignUnit(int tribe,int unit){Assignments++;APIShared.UnitAccess.Units[unit].r_TribeId=tribe;return true;}public bool SetStance(int id,TribeStance s){P->r_TribeStance=s;return true;}public bool IssueMoveHereCommand(int id,int x,int y,bool isPatrolPath,int bIsNewOrder,TribeMoveType tribeMoveType){Moves++;Destination=(x,y);return true;}}
namespace APIShared{enum UnitLookupFailure{None,Unavailable}unsafe static class UnitAccess{public static GameUnit* Units=(GameUnit*)Marshal.AllocHGlobal(sizeof(GameUnit)*32);public static int Reads,LifeReads;public static bool TryGetById(int id,out GameUnit* p,out UnitLookupFailure failure)=>TryGetById(GameUnitManagerAPI.Instance,id,out p,out failure);public static bool TryGetById(GameUnitManagerAPI manager,int id,out GameUnit* p,out UnitLookupFailure failure){Reads++;p=id==4?null:Units+id;failure=p==null?UnitLookupFailure.Unavailable:UnitLookupFailure.None;return p!=null;}public static bool IsReallyAlive(GameUnit* p){LifeReads++;return p->Alive;}}}
static class BanditTargetEligibility{public static bool IsEligibleStructureType(eStructs type)=>type!=eStructs.Excluded;}
namespace SHCDESE.Interop.Enums
{
 [Flags] enum TilePropertyFlag { None=0, IsWall=1, GoodsyardRelated=2 }
}
class GameTileManagerAPI
{
 public const int MAX_WIDTH = 12, MAX_HEIGHT = 12;
 public static GameTileManagerAPI Instance = new();
 public int WallOwner;
 public int GetCurrentMapSize() => MAX_WIDTH;
 public bool IsTileInsideMapBounds(int x,int y) => x>=0 && x<MAX_WIDTH && y>=0 && y<MAX_HEIGHT && Math.Abs(x-6)+Math.Abs(y-6)<=6;
 public int GetTileId(int x,int y) => y*MAX_WIDTH+x;
 public bool IsValidTileId(int tile) => tile>=0 && tile<MAX_WIDTH*MAX_HEIGHT;
 public int GetTilePlayerOwnerId(int tile) => IsTileWalkableAndUnoccupied(tile) ? 0 : (WallOwner-1) | 16;
 public bool IsTileWalkableAndUnoccupied(int tile) => WallOwner==0 || tile!=GetTileId(6,5);
 public SHCDESE.Interop.Enums.TilePropertyFlag GetTilePropertyFlag(int tile) =>
    IsTileWalkableAndUnoccupied(tile) ? 0 : SHCDESE.Interop.Enums.TilePropertyFlag.IsWall;
}
class GamePathingManagerAPI
{
 public static GamePathingManagerAPI Instance = new();
 public ushort[] Grid = new ushort[144];
 public Span<ushort> GetPathComponentGrid() => Grid;
}
static class ScenarioSignpostRegistry
{
 public static bool TryGetPlayerAnchor(int player,out double x,out double y,out string anchor,out string failure)
 { x=y=6; anchor="Keep"; failure=""; return player==1; }
}
namespace Shared
{
 struct GameBuildingFootprintBounds { public int MinX => 0; public int MaxX => 0; public int MinY => 0; public int MaxY => 0; }
 static class GameBuildingFootprint
 {
  public static bool TryGetBounds(ref GameBuilding building,out GameBuildingFootprintBounds bounds)
  { bounds=default; return false; }
 }
}
static class RandomEventsCooldownCodec{public const int EventCount=15,FullIndividualLength=135;}
namespace RandomEvents
{
sealed class RandomEventsBatchChorePacket
{
 public int ProtocolVersion, OperationId, DueAbsoluteMonth;
 public ulong PrngState0, PrngState1;
 public int[] EventKinds, EventStrengths, TargetPlayerIds;
}
}
namespace Shared{static class DebugLogHelper{public static bool DiagnosticsEnabled=>false;}__GATE__}
public unsafe class Fixture{
 private long currentSessionId=17;private long now;
 private Shared.LogRateGate banditActivationLogGate;
 private List<string> lines=new();private List<bool> warnings=new();
 private readonly RandomEventsRuntimeState state = new()
 {
  StartAbsoluteMonth = 1,
  NextDueAbsoluteMonth = 2,
  Schedule = new RandomEventsSchedule(1, false, 1, 1),
  SharedCooldownUntilAbsoluteMonths = new int[RandomEventsCooldownCodec.EventCount],
  IndividualCooldownUntilAbsoluteMonths = new int[RandomEventsCooldownCodec.FullIndividualLength]
 };
 private bool banditEventsEnabled=true,multiplayerInitializationReceived=true,multiplayerInitializationConfirmed=true;
 private List<PendingBanditGroup> pendingBanditGroups=new();
 public Fixture(){banditActivationLogGate=new Shared.LogRateGate(()=>now,1,16);}
 private void LogWarning(string m){lines.Add(m);warnings.Add(true);}private void LogSupportInfo(string m){lines.Add(m);warnings.Add(false);}private void LogDebug(string m){}
 __MEMBERS__
 private static void Check(bool b,string m){if(!b)throw new Exception(m);}
 private static void ResetUnits(){for(int id=1;id<=31;id++)APIShared.UnitAccess.Units[id]=new(){r_GlobalId=(uint)id,r_ControllableForPlayerId=8,Alive=true};APIShared.UnitAccess.Units[2].Alive=false;APIShared.UnitAccess.Units[3].r_GlobalId=30;}
 public static void Run(){
  var f=new Fixture();*GameBuildingManagerAPI.Instance.P=new(){r_GlobalId=50,r_AliveState=AliveState.IsAlive,r_PlayerIdOwner=1};
  ResetUnits();var pending=new PendingBanditGroup(8,9,new[]{1},1,new[]{new BanditUnitReference(1,1),new BanditUnitReference(2,2),new BanditUnitReference(3,3),new BanditUnitReference(4,4)},new BanditMoveTarget(5,50,10,20),100);
  f.ActivatePendingBanditGroup(pending);
  Check(f.lines.Count==1&&f.warnings[0]&&f.lines[0].Contains("session=17")&&f.lines[0].Contains("scheduledTick=100")&&f.lines[0].Contains("living=1, omitted=3, lookupFailures=1"),"Group support log lost decision/session/counts");
  Check(f.lines[0].Contains("unit=3, expectedGlobal=3, actualGlobal=30")&&f.lines[0].Contains("lookup=Unavailable")&&f.lines[0].Contains("liveness=not-living"),"Lookup, replaced identity and dead unit are not distinguishable");
  Check(APIShared.UnitAccess.Reads==5&&APIShared.UnitAccess.LifeReads==2&&GameBuildingManagerAPI.Instance.Reads==1,"Logging added world/liveness lookups");
  Check(GameTribeManagerAPI.Instance.Moves==1&&GameTribeManagerAPI.Instance.Assignments==1,"Logging changed surviving group orders");
  for(int id=5;id<=25;id++){ResetUnits();var group=new PendingBanditGroup(8,9,new[]{1},1,new[]{new BanditUnitReference(id,999)},pending.Target,100);f.ActivatePendingBanditGroup(group);}
  Check(f.lines.Count==1,"Changing unit IDs bypassed suppression");
  f.now=31;ResetUnits();f.ActivatePendingBanditGroup(pending);
  Check(f.lines.Count==2&&f.lines[1].Contains("suppressedGroups=21"),"Suppression count lost");
  f.now=62;ResetUnits();var dead=new PendingBanditGroup(8,9,new[]{1},1,new[]{new BanditUnitReference(2,2)},pending.Target,100);f.ActivatePendingBanditGroup(dead);
  Check(f.lines.Count==3&&!f.warnings[2]&&f.lines[2].Contains("living=0"),"Expected deaths should be bounded info, not technical warnings");
  int reads=APIShared.UnitAccess.Reads;GameBuildingManagerAPI.Instance.P->r_GlobalId=51;f.ActivatePendingBanditGroup(pending);
  Check(f.lines.Count==4&&f.lines[3].Contains("reason=target-identity-changed")&&f.lines[3].Contains("expectedGlobal=50, actualGlobal=51")&&APIShared.UnitAccess.Reads==reads,"Target rejection lost observed identity or queried unrelated units");
  RepairContinuation();
  RepairFortificationApproach();
  PreparedBatch();
 }
 private static void PreparedBatch()
 {
  int theft = (int)RandomEventKind.GranaryTheft;
  int rangeIndex = (int)RandomEventStrengthKind.GranaryTheft - 1;
  int rangeCount = Enum.GetValues<RandomEventStrengthKind>().Length - 1;
  var saved = new RandomEventsRuntimeState
  {
   Schedule = new RandomEventsSchedule(1, true, 3, 4),
   StartAbsoluteMonth = 10,
   NextDueAbsoluteMonth = 14,
   Chances = new int[RandomEventDefinitions.All.Length],
   StrengthMinimums = new int[rangeCount],
   StrengthMaximums = new int[rangeCount],
   PreparedDirectKinds = new[] { theft },
   PreparedDirectStrengths = new[] { 100 },
   PreparedDirectTargetPlayerIds = new[] { 1 }
  };
  saved.Chances[theft] = 50;
  saved.StrengthMinimums[rangeIndex] = 1;
  saved.StrengthMaximums[rangeIndex] = 100;
  Check(RandomEventsBatchValidator.CanRestorePreparedBatch(saved, saved.NextDueAbsoluteMonth), "An eligible prepared batch was discarded.");

  saved.StrengthMaximums[rangeIndex] = 1;
  Check(!RandomEventsBatchValidator.CanRestorePreparedBatch(saved, saved.NextDueAbsoluteMonth), "A prepared 100% theft was kept at current strength 1%.");
  var packet = new RandomEventsBatchChorePacket
  {
   ProtocolVersion = 2, OperationId = 1, PrngState0 = 1, DueAbsoluteMonth = saved.NextDueAbsoluteMonth,
   EventKinds = saved.PreparedDirectKinds, EventStrengths = saved.PreparedDirectStrengths, TargetPlayerIds = saved.PreparedDirectTargetPlayerIds
  };
  Check(RandomEventsBatchValidator.Validate(packet, packet.ProtocolVersion, saved, out _), "Restore strength limits changed Chore validation.");
  saved.PreparedDirectStrengths[0] = 1;
  Check(RandomEventsBatchValidator.CanRestorePreparedBatch(saved, saved.NextDueAbsoluteMonth), "A prepared strength on the configured boundary was discarded.");

  saved.StrengthMinimums[rangeIndex] = saved.StrengthMaximums[rangeIndex] = 2;
  Check(!RandomEventsBatchValidator.CanRestorePreparedBatch(saved, saved.NextDueAbsoluteMonth), "A prepared strength below the configured minimum was accepted.");
  saved.PreparedDirectStrengths[0] = 2;
  saved.Chances[theft] = 0;
  Check(!RandomEventsBatchValidator.CanRestorePreparedBatch(saved, saved.NextDueAbsoluteMonth), "A saved action for a disabled event was accepted.");
  saved.Chances[theft] = 50;
  saved.PreparedDirectTargetPlayerIds[0] = 0;
  Check(!RandomEventsBatchValidator.CanRestorePreparedBatch(saved, saved.NextDueAbsoluteMonth), "An invalid saved target was accepted.");
  saved.PreparedDirectTargetPlayerIds[0] = 1;

  // Strengthless events have an encoded zero and do not consult the configured strength ranges.
  saved.PreparedDirectKinds[0] = (int)RandomEventKind.Fair;
  saved.PreparedDirectStrengths[0] = 0;
  saved.Chances[(int)RandomEventKind.Fair] = 50;
  saved.NextDueAbsoluteMonth = 13;
  Check(RandomEventsBatchValidator.CanRestorePreparedBatch(saved, saved.NextDueAbsoluteMonth), "An enabled strengthless event was discarded.");
  Check(!RandomEventsBatchValidator.CanRestorePreparedBatch(saved, 14), "A batch from the old due date was kept.");
  saved.NextDueAbsoluteMonth = 12;
  Check(!RandomEventsBatchValidator.CanRestorePreparedBatch(saved, 12), "An unscheduled prepared batch was kept.");
 }
 private static void RepairContinuation()
 {
  ResetUnits();
  GameBuildingManagerAPI.Instance.P->r_GlobalId=50;
  var host=new Fixture();var client=new Fixture();
  host.state.NextDueAbsoluteMonth=7;
  host.banditEventsEnabled=false; // A later spawn failure does not cancel the previous pending group.
  host.state.SharedCooldownUntilAbsoluteMonths[1]=10;
  APIShared.UnitAccess.Units[6].Alive=false;
  APIShared.UnitAccess.Units[6].r_AliveState=AliveState.NeedsInit;
  host.pendingBanditGroups.Add(new PendingBanditGroup(8,9,new[]{1},1,
   new[]{new BanditUnitReference(1,1),new BanditUnitReference(5,5),new BanditUnitReference(6,6)},new BanditMoveTarget(5,50,10,20),100));
  byte[] wire=host.CaptureEventContinuation();
  APIShared.UnitAccess.Units[5].r_GlobalId=400;
  var prepared=client.PrepareEventContinuation(wire);
  Check(client.state.NextDueAbsoluteMonth==2&&client.pendingBanditGroups.Count==0,"Prepare changed the live state");
  client.CommitEventContinuation(prepared);
  Check(client.state.NextDueAbsoluteMonth==7&&client.repairedTimelineBeforeMonth==7&&client.state.SharedCooldownUntilAbsoluteMonths[1]==10,"Repair lost the shared calendar or cooldown");
  Check(client.pendingBanditGroups.Count==1&&client.pendingBanditGroups[0].Units.Select(unit=>unit.GlobalId).SequenceEqual(new uint[]{1,6})&&client.pendingBanditGroups[0].ExecuteAtMapTick==100,"Repair lost a living or newly placed member or kept the replaced member");
  Check(!client.banditEventsEnabled,"Repair re-enabled spawning after a failure");
  try{client.PrepareEventContinuation(wire.AsMemory(0,wire.Length-1));throw new Exception("Truncated repair was accepted");}
  catch(EndOfStreamException){}
  Check(client.pendingBanditGroups.Count==1,"Truncated repair changed the live groups");
 }

 private static void RepairFortificationApproach()
 {
  ResetUnits();
  var host = new Fixture();
  var client = new Fixture();
  host.pendingBanditGroups.Add(new PendingBanditGroup(8,9,new[]{1},1,
   new[]{new BanditUnitReference(1,1)},new BanditMoveTarget(0,0,10,20),100));
  client.CommitEventContinuation(client.PrepareEventContinuation(host.CaptureEventContinuation()));
  var pending = client.pendingBanditGroups.Single();
  Check(pending.Target.IsFortification,"Resync discarded the fortification target");
  var tribes = GameTribeManagerAPI.Instance;
  int moves = tribes.Moves;
  var tiles = GameTileManagerAPI.Instance;
  var path = GamePathingManagerAPI.Instance.Grid;
  path[tiles.GetTileId(6,2)] = path[tiles.GetTileId(5,5)] = path[tiles.GetTileId(7,5)] = 7;
  path[tiles.GetTileId(2,6)] = 8;
  APIShared.UnitAccess.Units[1].r_CurrentTilePositionX = 6;
  APIShared.UnitAccess.Units[1].r_CurrentTilePositionY = 2;
  client.ActivatePendingBanditGroup(pending);
  Check(tribes.Moves==moves,"A removed wall without a replacement got a move command");
  tiles.WallOwner = 2;
  Check(!FortificationApproach.TryFind(1,7,out _,out _),"Another player's wall was treated as the target fortification");
  tiles.WallOwner = 1;
  Check(!FortificationApproach.TryFind(1,8,out _,out _),"A wall outside the source component was considered reachable");
  client.ActivatePendingBanditGroup(pending);
  Check(tribes.Moves==moves+1 && tribes.Destination==(5,5) && tribes.P->r_TribeStance==TribeStance.Aggressive,
   "Bandits did not use the renewed fortification approach after resync");
 }
}
""";
fixture = fixture.Replace("__MEMBERS__", string.Join("\n", members.Concat(repairMembers).Select(m => m.ToFullString()))).Replace("__GATE__", gate.ToFullString());
var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator).Select(p => MetadataReference.CreateFromFile(p));
var sources = new[]
{
    "APIShared/src/Buildings/BuildingAccess.cs",
    "RandomEvents/src/RandomEventsBatchValidator.cs",
    "RandomEvents/src/RandomEventDefinitions.cs",
    "RandomEvents/src/RandomEventsState.cs",
    "RandomEvents/src/RandomEventsCalendar.cs",
    "RandomEvents/src/RandomEventsBatchRoll.cs",
    "RandomEvents/src/FortificationApproach.cs",
    "RandomEvents/src/SignpostTargeting.cs"
}.Select(path => CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root, path))));
var compilation = CSharpCompilation.Create("BanditFixture", sources.Prepend(CSharpSyntaxTree.ParseText(fixture)), references,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));
using var output = new MemoryStream();
var result = compilation.Emit(output);
if (!result.Success) throw new Exception(string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
try { Assembly.Load(output.ToArray()).GetType("Fixture")!.GetMethod("Run")!.Invoke(null, null); }
catch (TargetInvocationException e) { throw e.InnerException ?? e; }
Console.WriteLine("PASS: production bandit activation and repair preparation; shared deadline and cooldown, invalid and replaced records, bounded groups and unchanged world-query counts.");

Console.WriteLine("PASS: Random Events restores eligible batches and rejects incompatible strengths, disabled events and invalid targets, stale dates and unscheduled batches.");
