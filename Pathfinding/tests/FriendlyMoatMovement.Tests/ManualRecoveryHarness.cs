using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Pathfinding.UnitCommands;
using SHCDESE.Interop.Enums;

namespace APIShared.Internal {internal static class GroundMovePreviewEligibility {internal const int OrdinaryMoveCommandMode=1;}}
namespace APIShared.GameModes { internal static class GameModeHelper { internal static bool Editor; internal static bool IsMapEditor()=>Editor; } }
namespace SHCDESE.Interop { internal enum eChimps { CHIMP_TYPE_ARAB_ASSASIN = 73, CHIMP_TYPE_TREBUCHET=40,CHIMP_TYPE_MANGONEL=41,CHIMP_TYPE_BALLISTA=61 } }
namespace SHCDESE.Interop.Enums { internal enum TilePropertyFlag : uint { IsWall = 0x100, IsBuilding = 0x400, IsStairs = 0x800, Unknown23 = 1 << 23 } internal enum TribePatrolMode : short { None = 0, PatrolOnce = -1, PatrolInfinite = 1 } }
namespace CommandFixture
{
    internal struct FormationUnit { internal FormationRole Role; internal int UnitId; internal uint GlobalId; }
    public unsafe partial class UnitCommandPathRuntime
    {
        private readonly List<string> diagnosticFailures = new();
        private Func<IntPtr,int,int,int> getGroupUnitId;
        private Func<IntPtr> manualThreadToken = () => (IntPtr)123;
        private Func<int,int,int,int,int> manualRegionQuery;
        private IntPtr manualAdmissionSlot;
        private const uint CursorSpecialStructureTileFlagMask = 0x10000300;
        private readonly HashSet<int> keepMoveSurfaces = new();
        private readonly HashSet<int> fortificationRoofSurfaces = new();
        private bool IsKeepMoveSurface(int tile) => keepMoveSurfaces.Contains(tile);
        private bool IsFortificationRoofDestination(int tile) => fortificationRoofSurfaces.Contains(tile);
        private static class MovementSurfacePolicy { internal static bool Allows(int profile, byte tile) => true; }
        private static class RouteSurfaceClass { internal const int Any = 0; }
        private int ResolveMovementSurface(GameUnit* unit) => RouteSurfaceClass.Any;
        private byte ReadMovementSurfaceTile(int tile) => 0x80;

        // Seam double of PatrolMemberSplit.TrySplitExcludedPatrolMembers (the production split needs the native
        // tribe table; its record layout is tested in ExtendedShiftCommandQueue.Tests). A successful split
        // removes the same leavers from the batch as production does.
        private bool patrolSplitSucceeds = true;
        private readonly List<int[]> patrolSplitCalls = new();
        private bool TrySplitExcludedPatrolMembers(ManualRegionAdmissionBatch batch, out string failure)
        {
            var leavers = new List<KeyValuePair<int, uint>>();
            batch.CollectPatrolLeavers(leavers);
            patrolSplitCalls.Add(leavers.Select(pair => pair.Key).ToArray());
            failure = patrolSplitSucceeds ? null : "fixture";
            if (!patrolSplitSucceeds) return false;
            if (leavers.Count != 0) batch.RemoveMembers(new HashSet<int>(leavers.Select(pair => pair.Key)));
            return true;
        }

        // Same command-level query as TryQualifyCapturedGroupCursorRoute builds for a DirectTile template.
        private bool QualifyMoveWitness(AttackCursorPairScope c, int[] ids, string token, out AttackCursorPairScope w, out CursorGroupRouteSummary s)
        {
            w = null; s = default;
            return TryCreateMoveRuleQuery(-1, c.PlayerId, c.TargetX, c.TargetY, null, out MoveRuleQuery q, out _) &&
                TryQualifyMoveWitness(c, ids, token, ref q, out w, out s);
        }

        private void RecoveryTests()
        {
            int firstAssertion = assertions;
            GameUnit* units = (GameUnit*)NativeMemory.AllocZeroed(1301 * (nuint)sizeof(GameUnit));
            GameTribe* tribe = (GameTribe*)NativeMemory.AllocZeroed((nuint)sizeof(GameTribe));
            byte* allocation = (byte*)NativeMemory.AllocZeroed(NativeProbeManagerBytes + 0x18);
            byte* manager = allocation + 0x18;
            nativeProbeGrid = (byte*)NativeMemory.AllocZeroed(NativeProbeGridBytes);
            nativeProbeRectangle = (byte*)NativeMemory.AllocZeroed(0x20);
            movementTargetAvailability = (byte*)NativeMemory.Alloc(800*800);
            tileFlags = (uint*)NativeMemory.AllocZeroed(800*800*sizeof(uint));
            int queries = 0, probes = 0;
            var keys = new HashSet<(int,int,int,int)>();
            try
            {
                APIShared.UnitAccess.Units = units; APIShared.UnitAccess.UnitCapacity = 1301;
                GameTribeManagerAPI.Instance.Tribe = tribe;
                nativePathManager = (IntPtr)manager; nativeTribeManager = (IntPtr)tribe; nativeUnitManager = (byte*)units;
                manualRegionQuery = QueryManualGroupRegion;
                getGroupUnitId = (m,t,i) => i+1;
                originalCentralMovementPlan = (m,id,x,y) => { probes++; throw new Exception("Forbidden full path probe"); };
                new Span<byte>(movementTargetAvailability,800*800).Fill(1);
                void Setup(int count, int outside)
                {
                    manualAdmissionReady = true; ManualCommandsEnabled = true; TraversalEnabled = false; disposed = false;
                    Traversal = new MaintenanceProvider();
                    unitMoveFrame = null; activePlan = pendingPlan = null; activeAttackCommand = null;
                    activeDirectFillCommand = null; activeMoatWorkSelection = null; manualAdmission = null;
                    completedMoatTiles.Clear(); Array.Clear(pathRegionGrid);
                    tribe->r_PlayerIdOwner = 1; tribe->r_LeaderUnitId = 1; tribe->r_UnitsInGroup = count;
                    pathRegionGrid[16020] = 42;
                    for (int id=1; id<=count; id++)
                    {
                        units[id] = new GameUnit { r_AliveState=AliveState.IsAlive, r_GlobalId=(uint)(id+500),
                            r_TribeId=1, r_ControllableForPlayerId=1, r_CurrentTilePositionX=100+id%600,
                            r_CurrentTilePositionY=100+id/600, r_MovementSubstep=8, N000000DB=1 };
                        units[id].r_CurrentPositionTileId=(uint)(units[id].r_CurrentTilePositionY*800+units[id].r_CurrentTilePositionX);
                        pathRegionGrid[units[id].r_CurrentPositionTileId]=(ushort)(id<=outside?7:42);
                    }
                    queries=probes=0;keys.Clear();diagnosticFailures.Clear();
                    originalRegionPairReachability=(m,p,s,t,mode)=>{
                        queries++;keys.Add((p,s,t,mode));
                        *(int*)(manager+0x98)=99;*(int*)(manager+0xC0)=100;*(int*)(manager+0xC4)=101;
                        return 0;
                    };
                }
                Setup(1300,650);
                APIShared.Pathfinding.PclReachabilityBroker.ForeignUnrestrictedTransformRegistered = true;
                try
                {
                    var args = new TribeIssueOrderMoveHereEventArgs();
                    var parent = BeginManualGroupAdmission(args);
                    Check(manualAdmission == null && !args.SkipOriginalFunction && queries == 0,
                        "foreign transform leaves group admission to the normal native call");
                    var selected = new[] { new FormationUnit { UnitId=1, GlobalId=units[1].r_GlobalId } };
                    Check(ReferenceEquals(CapturePreviewFormationAdmission(selected,1,20,20,out _), selected),
                        "foreign transform prevents Vanilla-only preview filtering");
                    EndManualGroupAdmission(parent);
                }
                finally { APIShared.Pathfinding.PclReachabilityBroker.ForeignUnrestrictedTransformRegistered = false; }

                var originalGroupLookup=getGroupUnitId;int aiMemberReads=0;
                getGroupUnitId=(m,t,i)=>{aiMemberReads++;return originalGroupLookup(m,t,i);};
                GamePlayerManagerAPI.Instance.Ai=true;
                for(int lord=0;lord<8;lord++) {
                    var parent=BeginManualGroupAdmission(new TribeIssueOrderMoveHereEventArgs());
                    Check(manualAdmission==null&&aiMemberReads==0&&queries==0&&probes==0,
                        "Eight AI lords must bypass admission before any member scan or search");
                    EndManualGroupAdmission(parent);
                }
                GamePlayerManagerAPI.Instance.Ai=false;getGroupUnitId=originalGroupLookup;
                // Editor control is independent of the saved AI flag, for every player.
                APIShared.GameModes.GameModeHelper.Editor = true;
                GamePlayerManagerAPI.Instance.Ai = true;
                foreach (int player in Enumerable.Range(1, 8))
                {
                    Setup(1300, 650);
                    tribe->r_PlayerIdOwner = player;
                    for (int id = 1; id <= 1300; id++) units[id].r_ControllableForPlayerId = player;
                    var editorArgs = new TribeIssueOrderMoveHereEventArgs();
                    var editorParent = BeginManualGroupAdmission(editorArgs);
                    Check(manualAdmission?.Supported == true && manualAdmission.Reachable == 650,
                        "Editor admission accepts controlled units of all eight players regardless of AI flag");
                    var selected = Enumerable.Range(1, 1300).Select(id => new FormationUnit {
                        UnitId=id, GlobalId=units[id].r_GlobalId }).ToArray();
                    Check(CapturePreviewFormationAdmission(selected,1,20,20,out _).Length == 650,
                        "Editor preview and actual admission agree on island survivors");
                    EndManualGroupAdmission(editorParent);
                }
                APIShared.GameModes.GameModeHelper.Editor = false;
                GamePlayerManagerAPI.Instance.Ai = false;
                foreach(int count in new[]{100,200,550,1000,1300})
                foreach(int blocked in new[]{0,count/2,count})
                {
                    Setup(count,blocked);
                    var args=new TribeIssueOrderMoveHereEventArgs();
                    var parent=BeginManualGroupAdmission(args);
                    var batch=manualAdmission;
                    Check(batch.Supported && batch.Excluded==blocked && batch.Reachable==count-blocked,"all members classified before dispatch");
                    Check(args.SkipOriginalFunction==(blocked==count),"only completely excluded groups are consumed before native mutation");
                    Check(queries==(blocked==0?0:1) && probes==0,"100/200/550/1000: one query per region key, zero full path probes");
                    for(int id=1;id<=count;id++)
                        Check(batch.IsExcluded(id,units[id].r_GlobalId)==(id<=blocked),"stamped native decision matches each stable identity");
                    var selected=new FormationUnit[count];
                    for(int id=1;id<=count;id++) selected[id-1]=new FormationUnit{UnitId=id,GlobalId=units[id].r_GlobalId};
                    Check(AdmitFormationMembers(selected,1,20,20).Length==count-blocked,"formation gets only admitted identities");
                    EndManualGroupAdmission(parent);
                    Check(manualAdmission==null,"command context always closes");
                }

                foreach (bool formation in new[] { false, true })
                {
                    Setup(2,0);
                    formationRuntime = new FormationRuntime { Pending = formation };
                    manualPlayerMove = new ManualPlayerMoveFrame { Valid = !formation, Tribe = 1 };
                    climbingGlobal = units[1].r_GlobalId;
                    var order = new TribeIssueOrderMoveHereEventArgs { IsNewOrder = true };
                    var parent = BeginManualGroupAdmission(order);
                    var group = new[] { new FormationUnit { UnitId=1, GlobalId=climbingGlobal },
                        new FormationUnit { UnitId=2, GlobalId=units[2].r_GlobalId } };
                    Check(manualAdmission.FormationOrder == formation && manualAdmission.Reachable == 2 &&
                        manualAdmission.RequiresMemberDispatch && manualAdmission.IsExcluded(1,climbingGlobal) &&
                        manualAdmission.Members[0].Reason == MemberExclusion.ClimbingTransition &&
                        !order.SkipOriginalFunction, "deferred climber cannot receive an immediate native write");
                    Check(AdmitFormationMembers(group,1,20,20).Length == 2 &&
                        CapturePreviewFormationAdmission(group,1,20,20,out _).Length == 2 &&
                        manualAdmission.IsDeferred(1,climbingGlobal) && !manualAdmission.IsDeferred(2,units[2].r_GlobalId),
                        "preview and execution include the climber but only the companion walks immediately");
                    EndManualGroupAdmission(parent);
                    climbingGlobal = 0; formationRuntime = null; manualPlayerMove = default;
                }

                var tiles=GameTileManagerAPI.Instance.TileManager;
                for(int y=1;y<80;y++)for(int x=1;x<80;x++){
                    tiles.PathConnectionGrid[y*800+x]=42;tiles.PathEdgeMaskGrid[y*800+x]=255;
                }
                manualAdmissionSlot=Marshal.AllocHGlobal(IntPtr.Size);
                foreach(int count in new[]{100,200,550,1000,1300})foreach(short patrol in new short[]{0,1})foreach(bool newOrder in new[]{false,true}){
                    Setup(count,count/2);var command=new TribeIssueOrderMoveHereEventArgs{IsPatrolPath=patrol,IsNewOrder=newOrder};
                    var parent=BeginManualGroupAdmission(command);var current=manualAdmission;
                    PrepareDefaultGroupDestinations(command);
                    Check(current.DefaultSlotsPrepared&&!command.SkipOriginalFunction,"Mixed ordinary group prepares default slots before mutations");
                    var distinct=new HashSet<(int,int)>();current.CommonEntered=true;
                    Marshal.WriteIntPtr(manualAdmissionSlot,current.NativeState);
                    for(int id=1;id<=count;id++){
                        byte[] saved=new ReadOnlySpan<byte>(units+id,sizeof(GameUnit)).ToArray();
                        var move=new UnitMoveHereEventArgs{UnitId=id,TileX=20,TileY=20};
                        ApplyDefaultGroupDestination(move);
                        if(id<=count/2)Check(new ReadOnlySpan<byte>(units+id,sizeof(GameUnit)).SequenceEqual(saved),"Excluded member order/path bytes unchanged by default assignment");
                        else {distinct.Add((move.TileX,move.TileY));Check(units[id].r_AttackMoveToTargetTileX==move.TileX&&units[id].r_AttackMoveToTargetTileY==move.TileY,"Actual per-unit order fields receive prepared slot");}
                    }
                    Check(distinct.Count==current.Reachable&&queries==1&&probes==0,"All admitted default destinations distinct with zero full probes");
                    var selection=new FormationUnit[count];for(int id=1;id<=count;id++)selection[id-1]=new FormationUnit{UnitId=id,GlobalId=units[id].r_GlobalId};
                    int beforeQueries=queries;var preview=CapturePreviewFormationAdmission(selection,1,20,20,out long revision);
                    Check(preview.Length==current.Reachable&&queries-beforeQueries==1&&revision==placementRevision,"Preview independently classifies once per region key");
                    Check(ReferenceEquals(manualAdmission,current),"UI admission never replaces authoritative context");
                    Marshal.WriteIntPtr(manualAdmissionSlot,IntPtr.Zero);EndManualGroupAdmission(parent);
                }
                Setup(8,4);var scarcity=new TribeIssueOrderMoveHereEventArgs();var scarcityParent=BeginManualGroupAdmission(scarcity);
                Array.Clear(tiles.PathEdgeMaskGrid);PrepareDefaultGroupDestinations(scarcity);
                Check(manualAdmission.DefaultSlotsPrepared&&manualAdmission.Members.Where(m=>m.Id>4&&m.Id<=8).Select(m=>(m.DestinationX,m.DestinationY)).Distinct().Count()==1,"True one-tile shortage reuses the sole valid cell without losing command");
                EndManualGroupAdmission(scarcityParent);
                Setup(8,4);var empty=new TribeIssueOrderMoveHereEventArgs();scarcityParent=BeginManualGroupAdmission(empty);
                tiles.PathConnectionGrid[16020]=0;PrepareDefaultGroupDestinations(empty);
                Check(empty.SkipOriginalFunction&&!manualAdmission.DefaultSlotsPrepared,"No slots rejects before queues or member mutations");
                EndManualGroupAdmission(scarcityParent);tiles.PathConnectionGrid[16020]=42;
                Setup(2,1);var noSlots=new TribeIssueOrderMoveHereEventArgs();scarcityParent=BeginManualGroupAdmission(noSlots);
                manualAdmission.Supported=false;
                Check(!TryRejectPreparedFormationWithoutSlots(noSlots)&&!noSlots.SkipOriginalFunction,"Special/unknown admission retains native fallback when ordinary slots are absent");
                manualAdmission.Supported=true;
                Check(TryRejectPreparedFormationWithoutSlots(noSlots)&&noSlots.SkipOriginalFunction,"Ordinary no-slot formation is consumed before mutations");
                EndManualGroupAdmission(scarcityParent);
                Setup(8,4);var explicitOrder=new TribeIssueOrderMoveHereEventArgs();scarcityParent=BeginManualGroupAdmission(explicitOrder);
                formationRuntime=new FormationRuntime{Prepared=true};PrepareDefaultGroupDestinations(explicitOrder);
                Check(!manualAdmission.DefaultSlotsPrepared&&!explicitOrder.SkipOriginalFunction,"Explicit formation never receives a second default plan");
                formationRuntime=null;EndManualGroupAdmission(scarcityParent);

                // Option A (user decision 13.12.2026): default slots follow 11B520/E1D30. A structure target
                // (logic bit 8) uses spacing 1 and spreads from the crest over the whole target component instead of
                // reusing the crest tiles; a ground target uses spacing 2 (even Manhattan distance to the anchor).
                for(int y=1;y<80;y++)for(int x=1;x<80;x++)tiles.PathEdgeMaskGrid[y*800+x]=255;
                Setup(40,4);var crestMove=new TribeIssueOrderMoveHereEventArgs();scarcityParent=BeginManualGroupAdmission(crestMove);
                // Flags after admission: this test isolates the slot step (the structure admission has its own tests).
                for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)tileFlags[(20+dy)*800+20+dx]=0x100; // 3x3 crest
                var crestBatch=manualAdmission;PrepareDefaultGroupDestinations(crestMove);
                var crestTargets=crestBatch.Members.Take(crestBatch.Count).Where(m=>m.Decision==ManualRegionAdmission.Reachable)
                    .Select(m=>(m.DestinationX,m.DestinationY)).ToList();
                Check(crestBatch.DefaultSlotsPrepared&&crestTargets.Count==36&&crestTargets.Distinct().Count()==36,
                    "Structure target: every admitted member gets its own slot in the target component (no crest reuse)");
                Check(crestTargets.Take(9).All(p=>Math.Abs(p.Item1-20)<=1&&Math.Abs(p.Item2-20)<=1)&&
                    crestTargets.Skip(9).All(p=>Math.Abs(p.Item1-20)>1||Math.Abs(p.Item2-20)>1),
                    "Structure target: the crest is filled first in BFS order, the rest goes to the ground behind");
                Check(crestTargets.Any(p=>(Math.Abs(p.Item1-20)+Math.Abs(p.Item2-20))%2==1),"Structure target uses Vanilla spacing 1");
                Check(crestTargets.Take(9).SequenceEqual(new[] { (20,20),(19,20),(21,20),(20,19),
                    (19,19),(21,19),(20,21),(19,21),(21,21) }),
                    "ordinary structure slots follow the audited native flood enqueue order");
                // Counter-check: the former surface-class filter yields only the nine crest tiles, which 36 members reused.
                Check(FormationRuntime.CaptureGroundSlots(20,20,36,1,false,movementTargetAvailability,CreateTargetSurfaceFilter(20,20)).Length<=9,
                    "Counter-check: the surface-class filter confines the slots to the crest");
                // Occupied candidates may be crossed. Only the first free slot should be returned.
                var orderedSlots=FormationRuntime.CaptureGroundSlots(20,20,36,1,false,movementTargetAvailability);
                int inspectedSlots=0;
                var freeSlot=FormationRuntime.CaptureGroundSlots(20,20,1,1,false,movementTargetAvailability,
                    acceptSlot: (tile,x,y)=>++inspectedSlots>24);
                Check(inspectedSlots==25 && freeSlot.Length==1 && freeSlot[0].TileId==orderedSlots[24].TileId,
                    "Rally recovery traverses the occupied prefix and stops on the first free tile");
                Check(FormationRuntime.CaptureGroundSlots(20,20,1,1,false,movementTargetAvailability,
                    inspectionLimit:24,acceptSlot:(tile,x,y)=>false).Length==0,
                    "A full search window cannot invent a rally destination");
                EndManualGroupAdmission(scarcityParent);
                for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)tileFlags[(20+dy)*800+20+dx]=0;
                Setup(40,4);var groundMove=new TribeIssueOrderMoveHereEventArgs();scarcityParent=BeginManualGroupAdmission(groundMove);
                forbiddenSlots.Add((19,19));
                var groundBatch=manualAdmission;PrepareDefaultGroupDestinations(groundMove);
                forbiddenSlots.Clear();
                var groundTargets=groundBatch.Members.Take(groundBatch.Count).Where(m=>m.Decision==ManualRegionAdmission.Reachable)
                    .Select(m=>(m.DestinationX,m.DestinationY)).ToList();
                Check(groundTargets.Count==36&&groundTargets.Distinct().Count()==36&&
                    groundTargets.All(p=>(Math.Abs(p.Item1-20)+Math.Abs(p.Item2-20))%2==0),"Ground target uses Vanilla spacing 2");
                Check(groundTargets[1]==(21,19) && !groundTargets.Contains((19,19)),
                    "the first forbidden spacing-2 slot is skipped in native order");
                EndManualGroupAdmission(scarcityParent);

                // A long wall with stairs beside the clicked cell. Early ground candidates
                // and sparse, otherwise valid formation preferences must not shorten the deck.
                foreach (int size in new[] { 4, 15, 16, 20 })
                {
                    Setup(size,0);
                    var command = new TribeIssueOrderMoveHereEventArgs { IsNewOrder = true };
                    var parent = BeginManualGroupAdmission(command);
                    var b = manualAdmission;
                    b.WallOrder = true;
                    for (int x = 20; x < 35; x++)
                    {
                        tileFlags[16000 + x] = (uint)TilePropertyFlag.IsWall;
                        tiles.PathEdgeMaskGrid[16000 + x] = (byte)(x == 20 ? 0x14 : x == 34 ? 0x40 : 0x44);
                    }
                    var roster = b.Members.Take(size).Select(m =>
                        new FormationUnit { UnitId=m.Id, GlobalId=m.GlobalId }).ToArray();
                    var wishes = Enumerable.Range(0,size).Select(j =>
                        new FormationRuntime.NativeDestination(16820+j,20+j,21,FormationRole.Neutral)).ToArray();
                    var placed = PlanGroupDestinations(b,command,roster,wishes);
                    Check(placed.Length == size && placed.Select(s=>s.TileId).Distinct().Count() == size &&
                        placed.Count(s=>s.Y==20 && s.X>=20 && s.X<35) == Math.Min(size,15) &&
                        (size<=15 || placed[15].TileId==16820), "fill all 15 wall cells before using the stair exit");
                    for(int x=20;x<35;x++) { tileFlags[16000+x]=0;tiles.PathEdgeMaskGrid[16000+x]=255; }
                    EndManualGroupAdmission(parent);
                }

                // This ladder links a three-slot crest to a separate ground component. The
                // native crest flood cannot find ground without the explicit foot-side plan.
                var referenceSlots = new Dictionary<(bool, int), (int, int)[]>();
                foreach (string input in new[] { "click", "preview", "formation" })
                foreach (bool borrowed in new[] { false, true })
                foreach (int groundCase in new[] {0, 1, 2, 3})
                {
                    bool groundAvailable = groundCase == 0 || groundCase == 3;
                    Setup(8,0);
                    tileFlags[20 * 800 + 20] = 0;
                    var move = new TribeIssueOrderMoveHereEventArgs {IsNewOrder = true};
                    var parent = BeginManualGroupAdmission(move);
                    var batch = manualAdmission;
                    const int crest = 20 * 800 + 20, foot = 21 * 800 + 20;
                    var ladder = new SlotlessLadderRecord(900, 1, 1, borrowed ? 1 : 0);
                    var secondLadder = new SlotlessLadderRecord(901, 1, 2, borrowed ? 2 : 0);
                    SlotlessLadderCandidate.Runtime = new SlotlessLadderRuntime();
                    SlotlessLadderCandidate.Runtime.Ladders.Add(new SlotlessLadderRuntime.Ladder
                    {
                        Id = ladder.Id, EntryTile = foot, ExitTile = crest, EntryComponent = 7, ExitComponent = 42
                    });
                    SlotlessLadderCandidate.Runtime.Ladders.Add(new SlotlessLadderRuntime.Ladder
                    {
                        Id = secondLadder.Id, EntryTile = foot + 1, ExitTile = crest + 1, EntryComponent = 7, ExitComponent = 42
                    });
                    manualPlayerMove.GroupArguments = move;
                    for (int id = 1; id <= 8; id++)
                    {
                        int lane = id % 2;
                        batch.SetSlotlessRoute(id, new SlotlessLadderApproach
                        {
                            Ladder = lane == 0 ? ladder : secondLadder, EntryTile = foot + lane, ExitTile = crest + lane,
                            EntryX = 20 + lane, EntryY = 21, LastExitTile = crest + lane,
                            SubsequentEntries = groundCase == 3 ? new[] { 40 * 800 + 40, 60 * 800 + 60 } : null
                        });
                    }
                    for (int x = 19; x <= 21; x++)
                    {
                        int tile = 20 * 800 + x;
                        tiles.PathEdgeMaskGrid[tile] = 0x44;
                        tiles.PathConnectionGrid[tile] = pathRegionGrid[tile] = 42;
                        tileFlags[tile] = (uint)TilePropertyFlag.IsWall;
                    }
                    tiles.PathConnectionGrid[crest - 2] = tiles.PathConnectionGrid[crest + 2] = 0;
                    for (int y = 21; y <= 27; y++)
                    for (int x = 18; x <= 22; x++)
                    {
                        int tile = y * 800 + x;
                        tiles.PathEdgeMaskGrid[tile] = byte.MaxValue;
                        tiles.PathConnectionGrid[tile] = pathRegionGrid[tile] = 7;
                    }
                    tiles.PathEdgeMaskGrid[foot] = tiles.PathEdgeMaskGrid[foot + 1] =
                        groundAvailable ? byte.MaxValue : groundCase == 1 ? (byte)0 : (byte)0x10;
                    tileFlags[foot] = tileFlags[foot + 1] = (uint)TilePropertyFlag.Unknown23;
                    pathRegionGrid[26 * 800 + 17] = 42; // A nearby part of the upper component outside the ground flood.
                    forbiddenSlots.Add((20,25));
                    if (groundCase == 2)
                    {
                        forbiddenSlots.Add((20,22));
                        forbiddenSlots.Add((21,22));
                    }
                    Traversal.RallyEdge = (_, _, to, _) => !forbiddenSlots.Contains((to % 800, to / 800));

                    if (groundCase == 3)
                    {
                        // Two narrow intermediate courtyards, two free tiles at each approach.
                        foreach (int y in new[] {40,60})
                        for (int x = y; x <= y + 2; x++)
                        {
                            int t = y * 800 + x;
                            tiles.PathConnectionGrid[t] = pathRegionGrid[t] = (ushort)y;
                            tiles.PathEdgeMaskGrid[t] = x == y ? (byte)4 : x == y + 2 ? (byte)64 : (byte)68;
                            tileFlags[t] = x == y ? (uint)TilePropertyFlag.Unknown23 : 0;
                        }
                        Traversal.RallyEdge = (_, from, to, _) => pathRegionGrid[from] == pathRegionGrid[to] &&
                            !forbiddenSlots.Contains((to % 800, to / 800));
                    }
                    // A building cell must never receive a ground destination.
                    tileFlags[foot + 800] = (uint)TilePropertyFlag.IsBuilding;
                    if (input == "click") PrepareDefaultGroupDestinations(move);
                    else
                    {
                        manualPlayerMove = default;
                        batch.FormationOrder = input == "formation";
                        var roster = batch.Members.Take(8).Reverse()
                            .Select(m => new FormationUnit { UnitId=m.Id, GlobalId=m.GlobalId }).ToArray();
                        var preferred = Enumerable.Repeat(
                            new FormationRuntime.NativeDestination(crest,20,20,FormationRole.Neutral),8).ToArray();
                        var placed = input == "preview"
                            ? PlanGroupDestinations(batch, null, roster, preferred)
                            : PlanFormationSlots(move,1,20,20,roster,preferred);
                        Check(placed.Length == roster.Length && placed.Select((slot,k) =>
                            (slot.X,slot.Y) == referenceSlots[(borrowed,groundCase)][roster[k].UnitId-1]).All(ok=>ok),
                            $"per-identity slot parity for {input}, borrowed={borrowed}, ground={groundCase}");
                    }
                    tileFlags[foot + 800] = 0;
                    if (input == "click") referenceSlots[(borrowed,groundCase)] = batch.Members.Take(8)
                        .Select(m => (m.DestinationX,m.DestinationY)).ToArray();
                    var upper = batch.Members.Take(3).ToArray();
                    var remaining = batch.Members.Skip(3).Take(5).ToArray();
                    Check(batch.DefaultSlotsPrepared && upper.Select(m => (m.DestinationX, m.DestinationY)).Distinct().Count() == 3 &&
                        upper.All(m => m.DestinationY == 20 && !m.LadderFootDestination),
                        $"crest slots are filled first without repetition: ground={groundAvailable} supported={batch.Supported} prepared={batch.DefaultSlotsPrepared} " +
                        $"upper=[{string.Join(",", upper.Select(m => (m.DestinationX,m.DestinationY,m.LadderFootDestination)))}] " +
                        $"diagnostics=[{string.Join(",", diagnosticFailures)}]");
                    if (groundCase == 3)
                    {
                        Check(remaining.Select(m => m.DestinationY).Take(4).SequenceEqual(new[] {60,60,40,40}) &&
                            remaining[4].LadderFootDestination && remaining[4].DestinationY < 30 &&
                            remaining.Select(m => (m.DestinationX,m.DestinationY)).Distinct().Count() == 5 &&
                            remaining.Take(4).All(m => batch.TryGetSlotlessRoute(m.Id, m.GlobalId, out var prefix) &&
                                prefix.TargetY == m.DestinationY && prefix.TargetX == m.DestinationX &&
                                prefix.EntryY == 21), "three transitions fill last, previous and finally first approach in order");
                    }
                    else if (groundAvailable)
                    {
                        Check(remaining.Select(m => (m.DestinationX, m.DestinationY)).Distinct().Count() == 5 &&
                            remaining.All(m => m.LadderFootDestination && (m.DestinationX, m.DestinationY) != (20,25) &&
                                (m.DestinationX, m.DestinationY) != (20,22) &&
                                pathRegionGrid[m.DestinationY * 800 + m.DestinationX] == 7 &&
                                !batch.TryGetSlotlessRoute(m.Id, m.GlobalId, out _)),
                            $"overflow gets distinct reachable foot slots on the dry side (borrowed={borrowed})");
                        Check(remaining.Any(m => Math.Max(Math.Abs(m.DestinationX - 20), Math.Abs(m.DestinationY - 21)) <= 1),
                            "a legal ground slot next to the ladder mouth is no longer skipped");
                        batch.CommonEntered = true;
                        Marshal.WriteIntPtr(manualAdmissionSlot, batch.NativeState);
                        foreach (var member in remaining)
                        {
                            var step = new UnitMoveHereEventArgs {UnitId = member.Id, TileX = 20, TileY = 20};
                            ApplyDefaultGroupDestination(step);
                            Check((step.TileX, step.TileY) == (member.DestinationX, member.DestinationY) &&
                                units[member.Id].r_AttackMoveToTargetTileX == step.TileX &&
                                units[member.Id].r_AttackMoveToTargetTileY == step.TileY,
                                "the issued ordinary ground move uses the same slot as the final marker");
                        }
                        Marshal.WriteIntPtr(manualAdmissionSlot, IntPtr.Zero);
                        batch.Members[3].HasDestination = false;
                        Check(batch.TryGetSlotlessRoute(remaining[0].Id, remaining[0].GlobalId, out _),
                            "rolling back a foot destination exposes the admitted ladder route again");
                    }
                    else
                        Check(remaining.All(m => !m.LadderFootDestination && m.DestinationY == 20 &&
                            batch.TryGetSlotlessRoute(m.Id, m.GlobalId, out _)),
                            $"without any proved foot-side slot the existing crest placement remains available (borrowed={borrowed})");
                    Check(probes == 0, "wall overflow does not probe separate full paths per member");
                    forbiddenSlots.Clear();
                    manualPlayerMove = default;
                    SlotlessLadderCandidate.Runtime = null;
                    EndManualGroupAdmission(parent);
                }
                for (int y = 20; y <= 24; y++)
                for (int x = 18; x <= 22; x++)
                {
                    int tile = y * 800 + x;
                    tiles.PathEdgeMaskGrid[tile] = byte.MaxValue;
                    tiles.PathConnectionGrid[tile] = 42;
                    tileFlags[tile] = 0;
                }

                Setup(2, 2);
                tileFlags[16020] = 0x10000000;
                keepMoveSurfaces.Add(16020);
                units[1].r_UnitChimp = 73;
                units[1].r_PathPlanStateBitFlags = 2;
                units[1].r_NextTilePositionX2 = 106;
                units[1].r_NextTilePositionY2 = 100;
                pathRegionGrid[80106] = 7;
                AssassinClimbingAllowed = _ => true;
                originalCentralMovementPlan = (_, id, _, _) =>
                {
                    probes++;
                    if (id != 1) return 0;
                    Check(units[id].r_CurrentTilePositionX == 106 && units[id].r_CurrentPositionTileId == 80106,
                        "exact Keep dispatch probes a moving actor's native Next2 start");
                    return 1;
                };
                manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                fixtureTick++; // Each command below is a new tick: no cached member probe answers.
                var roofOrder = new TribeIssueOrderMoveHereEventArgs();
                var roofParent = BeginManualGroupAdmission(roofOrder);
                Check(manualAdmission.RequiresMemberDispatch && manualAdmission.ExactDestinations && probes == 2 &&
                    manualAdmission.AssassinClimbers.Contains(1) && manualAdmission.IsExcluded(2, units[2].r_GlobalId),
                    "a mixed Keep roof move applies the per-member exact result before native writes");
                Check(units[1].r_CurrentTilePositionX == 101 && units[1].r_CurrentPositionTileId == 80101,
                    "the exact probe restores the moving actor's real position");
                EndManualGroupAdmission(roofParent);
                keepMoveSurfaces.Clear();
                manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                fixtureTick++;
                roofParent = BeginManualGroupAdmission(new());
                Check(manualAdmission.Supported && probes == 4 && manualAdmission.AssassinClimbers.Contains(1) &&
                    manualAdmission.IsExcluded(2, units[2].r_GlobalId),
                    "GRP-01: every structure target uses the same exact member rule instead of a group fallback");
                EndManualGroupAdmission(roofParent);

                fortificationRoofSurfaces.Add(16020);
                manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                var towerOrder = new TribeIssueOrderMoveHereEventArgs();
                fixtureTick++;
                roofParent = BeginManualGroupAdmission(towerOrder);
                Check(manualAdmission.RequiresMemberDispatch && manualAdmission.ExactDestinations && probes == 6 &&
                    manualAdmission.AssassinClimbers.Contains(1) && manualAdmission.IsExcluded(2, units[2].r_GlobalId),
                    "an elevated fortification roof uses the same exact admission as the cursor's roof witness");
                EndManualGroupAdmission(roofParent);

                tileFlags[16020] = 0;
                fortificationRoofSurfaces.Clear();
                tileFlags[80106] = 0x10000000;
                fortificationRoofSurfaces.Add(80106);
                manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                fixtureTick++;
                roofParent = BeginManualGroupAdmission(new());
                // Only the member starting on the roof needs the exact probe; the ground member uses its region answer.
                Check(manualAdmission.RequiresMemberDispatch && probes == 7 &&
                    manualAdmission.IsExcluded(2, units[2].r_GlobalId),
                    "an actor whose real movement start is on a fortification roof can leave it on an exact route");
                EndManualGroupAdmission(roofParent);
                tileFlags[80106] = 0;
                fortificationRoofSurfaces.Clear();
                AssassinClimbingAllowed = null;
                manualPlayerMove = default;
                originalCentralMovementPlan = (m,id,x,y) => { probes++; throw new Exception("Forbidden full path probe"); };

                // GRP-01: the Move cursor witness is the click admission's member rule, stopped at the first member.
                Setup(8,4);cursorGroundContractReady=true;var cursor=new AttackCursorPairScope();fixtureTick++;
                Check(QualifyMoveWitness(cursor,Enumerable.Range(1,8).ToArray(),"full-selection",out var witness,out var summary)&&witness.UnitId==5&&summary.AllowFallback&&probes==0,"Cursor finds reachable member after excluded leader without path probes");
                Check(queries==1,"the cursor witness asks E2610 once per (source, mode), not once per start-tile class");
                units[5].N000000DB=0;
                Check(QualifyMoveWitness(cursor,Enumerable.Range(1,8).ToArray(),"s",out witness,out summary)&&witness.UnitId==6,"Cursor witness excludes a member the native group move never admits");
                units[6].Digger=true;TraversalEnabled=true;
                Check(QualifyMoveWitness(cursor,new[]{6},"s",out _,out summary)&&summary.AllowFallback&&probes==0,"Digger capability alone does not block a proven ordinary same-PCL Move");
                completedMoatTiles.Add((int)units[6].r_CurrentPositionTileId);
                originalCentralMovementPlan=(m,id,x,y)=>{probes++;return id==6?1:0;};
                Check(QualifyMoveWitness(cursor,new[]{6},"s",out _,out summary)&&summary.AllowFallback&&probes==1,"A moat starter is decided by its own exact native path, not by a group fallback");
                originalCentralMovementPlan=(m,id,x,y)=>{probes++;throw new Exception("Forbidden full path probe");};
                completedMoatTiles.Clear();units[6].Digger=false;TraversalEnabled=false;
                foreach(int mode in new[]{0,1,5,20})foreach(int permission in new[]{0,1})foreach(bool interaction in new[]{false,true}){
                    Check(TryBindFriendlyGroundCursor(1,2,16020,0x8F325,permission,mode,interaction,out int own,out uint global)==(mode==1&&permission!=0&&!interaction),"Own hover preserves native veto and command kind");
                }
                units[2].r_ControllableForPlayerId=2;
                Check(!TryBindFriendlyGroundCursor(1,2,16020,0x8F325,1,1,false,out _,out _),"Foreign hover cannot use friendly fallback");
                completedMoatTiles.Add(16020); TraversalEnabled=true;
                Check(TryBindFriendlyGroundCursor(1,2,16020,0x8F325,1,1,false,out int allied,out _)&&allied==2,
                    "An ally occupying a friendly moat still allows the ordinary move witness");
                Check(!TryBindFriendlyGroundCursor(1,2,16020,0x8F325,0,1,false,out _,out _)&&
                    !TryBindFriendlyGroundCursor(1,2,16020,0x8F325,1,1,true,out _,out _),
                    "The occupied moat keeps native permission and interaction vetoes");
                units[2].r_ControllableForPlayerId=3;
                Check(!TryBindFriendlyGroundCursor(1,2,16020,0x8F325,1,1,false,out _,out _),
                    "An enemy unit occupying a friendly moat does not qualify as friendly ground");
                units[2].r_ControllableForPlayerId=2; TraversalEnabled=false;
                Check(!TryBindFriendlyGroundCursor(1,2,16020,0x8F325,1,1,false,out _,out _),
                    "An occupied moat without friendly traversal keeps native handling");
                completedMoatTiles.Clear();
                foreach(int type in new[]{40,41,61}) {
                    units[6].r_UnitChimp=type;
                    Check(QualifyMoveWitness(cursor,new[]{6},"s",out _,out summary)&&!summary.AllowFallback,"Native stationary siege types cannot witness a Move");
                }
                units[6].r_UnitChimp=73;
                Check(QualifyMoveWitness(cursor,new[]{6},"s",out _,out summary)&&summary.AllowFallback&&probes==1,"An Assassin without climb permission walks by the ordinary member rule");
                units[6].r_UnitChimp=0;
                cursorGroundContractReady=false;

                Setup(2,1);unitMoveFrame=new UnitMoveFrame{Stale=true};
                var staleParent=BeginManualGroupAdmission(new());
                Check(manualAdmission?.RequiresMemberDispatch==true,"Skipped/stale prior unit invocation is pruned before new group admission");
                EndManualGroupAdmission(staleParent);
                Setup(2,1);unitMoveFrame=new UnitMoveFrame();staleParent=BeginManualGroupAdmission(new());
                Check(manualAdmission==null,"Live nested unit invocation still retains native ownership");
                EndManualGroupAdmission(staleParent);unitMoveFrame=null;
                Setup(4,4); units[2].r_PathConnectionMode=ushort.MaxValue; units[3].r_PathConnectionMode=1;
                for(int i=0;i<0x200;i++)manager[i]=(byte)(i^0x5A);
                byte[] before = new ReadOnlySpan<byte>(manager,0x200).ToArray();
                var outer=BeginManualGroupAdmission(new());
                Check(queries==3 && keys.Contains((1,7,42,-1)),"player, source, target and signed native mode form the key");
                Check(new ReadOnlySpan<byte>(manager,0x200).SequenceEqual(before),"all native query scratch bytes restored");
                EndManualGroupAdmission(outer);
                Setup(2,2); originalRegionPairReachability=(m,p,s,t,mode)=>{
                    *(int*)(manager+0x98)=700;*(int*)(manager+0xC0)=800;*(int*)(manager+0xC4)=900;
                    throw new Exception("native graph failure");
                };
                outer=BeginManualGroupAdmission(new());
                Check(!manualAdmission.Supported && diagnosticFailures.Count==1,"a query exception disables admission for this command");
                Check(new ReadOnlySpan<byte>(manager,0x200).SequenceEqual(before),"native scratch restores even through an exception");
                EndManualGroupAdmission(outer);

                Setup(2,2); units[1].r_MovementSubstep=4; units[1].r_NextTilePositionX2=20; units[1].r_NextTilePositionY2=20;
                outer=BeginManualGroupAdmission(new());
                Check(manualAdmission.Members[0].Decision==ManualRegionAdmission.Reachable,"moving unit uses Vanilla's next-tile start");
                EndManualGroupAdmission(outer);

                Setup(2,2);units[1].r_MovementSubstep=8;units[1].r_PathPlanStateBitFlags=2;
                units[1].r_NextTilePositionX2=20;units[1].r_NextTilePositionY2=20;
                outer=BeginManualGroupAdmission(new());
                Check(manualAdmission.Members[0].Decision==ManualRegionAdmission.Reachable,
                    "set path flags at substep8 still select the next tile, exactly like 196280");
                EndManualGroupAdmission(outer);

                Setup(2,1);units[1].r_CurrentPositionTileId++;
                outer=BeginManualGroupAdmission(new());
                Check(!manualAdmission.Supported && queries==0,"units requiring native position normalization remain native-owned");
                EndManualGroupAdmission(outer);

                foreach(int variant in new[]{0,1,2,3,4,6})
                {
                    Setup(2,1);
                    switch(variant){
                        case 0: activeAttackCommand=new();break;
                        case 1: activePlan=new();break;
                        case 2: activeMoatWorkSelection=new();break;
                        case 3: completedMoatTiles.Add((int)units[1].r_CurrentPositionTileId);break;
                        case 4: units[1].r_UnitChimp=73;break;
                        case 5: TraversalEnabled=true;units[1].Digger=true;
                            manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};break;
                        case 6: tileFlags[units[1].r_CurrentPositionTileId]=0x100;break;
                    }
                    outer=BeginManualGroupAdmission(new());
                    Check(manualAdmission==null || !manualAdmission.Supported,"special routes retain existing providers");
                    Check(queries==0 && probes==0,"nested or non-player special routes are not probed");
                    EndManualGroupAdmission(outer); manualPlayerMove=default; tileFlags[units[1].r_CurrentPositionTileId]=0;
                }
                // GRP-01/G5: an undecided moat search falls back to this member's exact path and then
                // excludes only this member. The shore member is still ordered.
                Setup(2,1);
                TraversalEnabled=true; units[1].Digger=true; Traversal.MoatVerdict=ManualRegionAdmission.Unknown;
                originalCentralMovementPlan=(m,id,x,y)=>{probes++;return 0;};
                manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1}; fixtureTick++;
                outer=BeginManualGroupAdmission(new());
                Check(manualAdmission.Supported && manualAdmission.IsExcluded(1,units[1].r_GlobalId) &&
                    !manualAdmission.IsExcluded(2,units[2].r_GlobalId) && queries==1 && probes==1,
                    "an undecided member is excluded alone instead of switching the group to Vanilla");
                EndManualGroupAdmission(outer); manualPlayerMove=default;
                // GRP-01 (review 12.12.2026): a moat member far from the target, whose UI field the per-frame
                // cursor slice cannot finish, is counted by the one-shot formation preview exactly like the
                // click orders it. The preview is never recomputed for the same anchor, so a sliced preview
                // excluded this member for the whole drag. The cursor witness itself stays sliced.
                Setup(2,1);
                TraversalEnabled=true; units[1].Digger=true;
                Traversal.MoatVerdict=ManualRegionAdmission.Reachable; Traversal.CursorSlicePending=true;
                originalCentralMovementPlan=(m,id,x,y)=>{probes++;return 0;};
                manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1}; fixtureTick++;
                outer=BeginManualGroupAdmission(new());
                bool farClickAdmits=manualAdmission.Supported && !manualAdmission.IsExcluded(1,units[1].r_GlobalId) &&
                    !manualAdmission.IsExcluded(2,units[2].r_GlobalId);
                var farSelection=new[]{new FormationUnit{UnitId=1,GlobalId=units[1].r_GlobalId},
                    new FormationUnit{UnitId=2,GlobalId=units[2].r_GlobalId}};
                var farPreview=CapturePreviewFormationAdmission(farSelection,1,20,20,out _);
                Check(farClickAdmits && farPreview.Length==2 && farPreview.Any(u=>u.UnitId==1) &&
                    Traversal.FullFieldClassifications==1 && probes==0,
                    "the formation preview counts a far moat member with the click's full field");
                EndManualGroupAdmission(outer); manualPlayerMove=default;
                cursorGroundContractReady=true; fixtureTick++;
                Check(QualifyMoveWitness(new AttackCursorPairScope(),new[]{1},"far",out _,out summary) && !summary.AllowFallback &&
                    Traversal.FullFieldClassifications==1 && probes==1,
                    "the per-frame cursor witness keeps its bounded slice and falls back to the member's exact probe");
                cursorGroundContractReady=false;
                // The preview mirrors ladder loads in the click's tribe ordinal order (119F90), not in the
                // unit-id order of the formation selection; members the tribe no longer lists come last.
                Setup(4,0); tribe->r_UnitsInGroup=3; getGroupUnitId=(m,t,i)=>3-i;
                Check(PreviewDispatchOrder(Enumerable.Range(1,4).Select(id=>new FormationUnit{UnitId=id,
                    GlobalId=units[id].r_GlobalId}).ToArray(),1).SequenceEqual(new[]{2,1,0,3}),
                    "the formation preview decides members in the click's tribe ordinal order");
                getGroupUnitId=(m,t,i)=>i+1;
                originalCentralMovementPlan=(m,id,x,y)=>{probes++;throw new Exception("Forbidden full path probe");};
                Traversal.MoatVerdict=default;
                Setup(3,2);
                TraversalEnabled=true; units[2].Digger=true;
                Traversal.MoatVerdict=ManualRegionAdmission.Reachable;
                manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                outer=BeginManualGroupAdmission(new());
                Check(manualAdmission.RequiresMemberDispatch && manualAdmission.Reachable==2 && manualAdmission.IsExcluded(1,units[1].r_GlobalId) &&
                    !manualAdmission.IsExcluded(2,units[2].r_GlobalId) && !manualAdmission.IsExcluded(3,units[3].r_GlobalId),
                    "one dry region answer still partitions a proven digger, blocked non-digger and shore member");
                Check(queries==1 && probes==0,"friendly proof does not poison the dry region cache or run a native full probe");
                Check(RequiresManualMemberDispatch(1,20,20),"the matching player move can enter the native per-unit path");
                APIShared.Pathfinding.RouteTileRules.Version++;
                Check(!RequiresManualMemberDispatch(1,20,20),"a new route-rule revision invalidates the resolved group");
                EndManualGroupAdmission(outer);

                Setup(3,2);
                TraversalEnabled=true; units[2].Digger=true;
                Traversal.MoatVerdict=ManualRegionAdmission.Reachable;
                manualPlayerMove=default;
                GameTribeManagerAPI.Instance.Move=args =>
                {
                    var wrongTarget=new TribeIssueOrderMoveHereEventArgs{TileX=21};
                    Check(!ConsumeQueuedMoveDispatch(wrongTarget),"a nested order for a different tile cannot claim the queued move");
                    var wrongMode=new TribeIssueOrderMoveHereEventArgs{MoveType=TribeMoveType.Fast};
                    Check(!ConsumeQueuedMoveDispatch(wrongMode),"a different order mode cannot claim the queued move");
                    var parent=BeginManualGroupAdmission(args);
                    try
                    {
                        Check(manualAdmission.RequiresMemberDispatch && manualAdmission.Reachable==2 &&
                            manualAdmission.IsExcluded(1,units[1].r_GlobalId),
                            "a matched queued waypoint enables the per-member moat route");
                        Check(!ConsumeQueuedMoveDispatch(args),"the same event cannot claim the queued move twice");
                    }
                    finally { EndManualGroupAdmission(parent); }
                    return true;
                };
                try
                {
                    Check(IssueQueuedMove(1,20,20,TribeMoveType.DefaultInSync),"queued move preserves the Extender result");
                    Check(!ConsumeQueuedMoveDispatch(new TribeIssueOrderMoveHereEventArgs()),
                        "queued ownership ends when the Extender returns");
                    GameTribeManagerAPI.Instance.Move=_ => throw new InvalidOperationException("fixture");
                    try { IssueQueuedMove(1,20,20,TribeMoveType.DefaultInSync); }
                    catch (InvalidOperationException failure) when (failure.Message=="fixture") {}
                    Check(!ConsumeQueuedMoveDispatch(new TribeIssueOrderMoveHereEventArgs()),
                        "queued ownership ends when the Extender throws");
                }
                finally { GameTribeManagerAPI.Instance.Move=null; }

                foreach (short patrol in new short[] { -1, 1 })
                {
                    Setup(1, 1);
                    TraversalEnabled = true;
                    units[1].Digger = true;
                    Traversal.MoatVerdict = ManualRegionAdmission.Reachable;
                    manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                    outer = BeginManualGroupAdmission(new() { IsPatrolPath = patrol });
                    // GRP-04 (user decision 12.12.2026): the looping patrol no longer keeps a native exception.
                    Check(manualAdmission.RequiresMemberDispatch,
                        "a first one-pass native waypoint and a looping player patrol both receive the member's moat route");
                    EndManualGroupAdmission(outer);
                }

                // G18 (user decision 11.12.2026): route-bound members are spread too. Each member's admitted
                // route is extended by the dry suffix of the command's one slot search and audited live
                // (TryExtendManualMoatRoute); no new field and no native probe. A failed audit leaves the clicked tile.
                for (int y=1; y<80; y++) for (int x=1; x<80; x++) tiles.PathEdgeMaskGrid[y*800+x]=255; // cleared by the shortage test
                foreach (int count in new[] { 1, 4 })
                foreach (bool slotsOnTargetPcl in new[] { true, false })
                {
                    Setup(count, count);
                    Traversal.SlotAudit=slotsOnTargetPcl;
                    TraversalEnabled=true;
                    for (int id=1; id<=count; id++) units[id].Digger=true;
                    Traversal.MoatVerdict=ManualRegionAdmission.Reachable;
                    manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                    var command=new TribeIssueOrderMoveHereEventArgs();
                    outer=BeginManualGroupAdmission(command);
                    Check(manualAdmission.RequiresMemberDispatch && manualAdmission.Reachable==count &&
                        manualAdmission.Excluded==0 && RequiresManualMemberDispatch(1,20,20) &&
                        manualAdmission.HasQualifiedMoatRoutes,
                        "even a lone digger or homogeneous group needs exact handoff of admitted moat routes");
                    PrepareDefaultGroupDestinations(command);
                    var assigned=manualAdmission.Members.Take(count).Select(m=>(m.DestinationX,m.DestinationY)).ToArray();
                    Check(manualAdmission.DefaultSlotsPrepared && !command.SkipOriginalFunction && queries==1 && probes==0 &&
                        assigned.Distinct().Count()==(slotsOnTargetPcl ? count : 1) && assigned[0]==(20,20) &&
                        Traversal.SlotExtensions==count-1 && Traversal.SuffixMismatches==0,
                        "G18: an all-wet group spreads over slots reached by its admitted routes; unaudited slots keep the clicked tile");
                    manualAdmission.CommonEntered=true;
                    Marshal.WriteIntPtr(manualAdmissionSlot,manualAdmission.NativeState);
                    for (int id=1; id<=count; id++)
                    {
                        var move=new UnitMoveHereEventArgs{UnitId=id,TileX=20,TileY=20};
                        ApplyDefaultGroupDestination(move);
                        Check((move.TileX,move.TileY)==assigned[id-1] && units[id].r_AttackMoveToTargetTileX==move.TileX &&
                            units[id].r_AttackMoveToTargetTileY==move.TileY && FindManualMoatPlan(id,move.TileX,move.TileY)!=null,
                            "the moat member's order fields and admitted route both name its own destination");
                    }
                    Check(FindManualMoatPlan(1,20,20)!=null && FindManualMoatPlan(1,21,20)==null,
                        "a route is consumed only for the matching native unit target");
                    Marshal.WriteIntPtr(manualAdmissionSlot,IntPtr.Zero);
                    EndManualGroupAdmission(outer);
                }
                // FOR-01/G18: an exact formation keeps its slots; route-bound members are re-proven for theirs.
                // (90,20) lies outside the anchor's component: no suffix, so its member keeps the clicked tile.
                Setup(3, 3);
                for (int y=1; y<80; y++) for (int x=1; x<80; x++) pathRegionGrid[y*800+x]=42;
                TraversalEnabled=true;
                for (int id=1; id<=3; id++) units[id].Digger=true;
                Traversal.MoatVerdict=ManualRegionAdmission.Reachable;
                manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                var formationOrder=new TribeIssueOrderMoveHereEventArgs();
                outer=BeginManualGroupAdmission(formationOrder);
                var formationUnits=Enumerable.Range(1,3).Select(id=>new FormationUnit{UnitId=id,GlobalId=units[id].r_GlobalId}).ToArray();
                var formationSlots=new[]{new FormationRuntime.NativeDestination(16020,20,20,FormationRole.Neutral),
                    new FormationRuntime.NativeDestination(16022,22,20,FormationRole.Neutral),
                    new FormationRuntime.NativeDestination(16090,90,20,FormationRole.Neutral)};
                formationSlots=PlanFormationSlots(formationOrder,1,20,20,formationUnits,formationSlots);
                manualAdmission.CommonEntered=true;
                Marshal.WriteIntPtr(manualAdmissionSlot,manualAdmission.NativeState);
                Check(formationSlots[0].X==20 && formationSlots[1].X==22 && formationSlots[2].X==20 && formationSlots[2].TileId==16020 &&
                    FindManualMoatPlan(2,22,20)!=null && FindManualMoatPlan(3,20,20)!=null && FindManualMoatPlan(3,90,20)==null &&
                    !manualAdmission.DefaultSlotsPrepared && probes==0,
                    "an exact formation keeps proven slots and returns an unprovable member to the clicked tile");
                Marshal.WriteIntPtr(manualAdmissionSlot,IntPtr.Zero);
                EndManualGroupAdmission(outer);

                foreach (bool assassinOnDestinationShore in new[] { false, true })
                {
                    Setup(2, assassinOnDestinationShore ? 1 : 2);
                    ManualCommandsEnabled = false;
                    TraversalEnabled = true;
                    units[1].Digger = true;
                    units[2].r_UnitChimp = 73;
                    AssassinClimbingAllowed = _ => true;
                    Traversal.MoatVerdict = ManualRegionAdmission.Reachable;
                    manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                    outer = BeginManualGroupAdmission(new());
                    Check(manualAdmission.RequiresMemberDispatch && manualAdmission.HasQualifiedMoatRoutes &&
                        manualAdmission.AssassinClimbers?.Count is null or 0 && probes == 0 &&
                        manualAdmission.IsExcluded(2, units[2].r_GlobalId) == !assassinOnDestinationShore,
                        "traversal-only orders still move the digger and determine the Assassin's native dry movement without enabling climbing");
                    EndManualGroupAdmission(outer);
                    AssassinClimbingAllowed = null;
                }

                Setup(3,0);
                TraversalEnabled=true; units[2].Digger=true; units[3].N000000DB=0;
                manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                outer=BeginManualGroupAdmission(new());
                Check(!manualAdmission.RequiresMemberDispatch && manualAdmission.Reachable==2 && manualAdmission.Excluded==1,
                    "an immobile member alone does not force the mixed traversal path");
                EndManualGroupAdmission(outer);

                manualPlayerMove=default;
                Setup(2,1); outer=BeginManualGroupAdmission(new());var parentBatch=manualAdmission;
                activeAttackCommand=new();var nestedParent=BeginManualGroupAdmission(new());
                Check(manualAdmission==null,"irrelevant nested command cannot borrow its parent's mask");
                EndManualGroupAdmission(nestedParent);
                Check(ReferenceEquals(manualAdmission,parentBatch),"nested command restores parent admission");
                activeAttackCommand=null;EndManualGroupAdmission(outer);

                Setup(2,0);units[1].N000000DB=0;outer=BeginManualGroupAdmission(new());
                Check(manualAdmission.Excluded==1 && queries==0,"native immobility flag excludes stationary engines without a region query");
                Check(!manualAdmission.IsExcluded(1,units[1].r_GlobalId+1),"reused native ID cannot inherit an old exclusion");
                EndManualGroupAdmission(outer);
                Setup(2,2);queueDefersMove=a=>true;outer=BeginManualGroupAdmission(new());
                Check(manualAdmission==null && queries==0,"Shift insertion waits for execution-time admission");
                EndManualGroupAdmission(outer);queueDefersMove=null;
                Setup(2,1);var rewritten=new TribeIssueOrderMoveHereEventArgs();outer=BeginManualGroupAdmission(rewritten);
                rewritten.TileX++;
                Check(!RequiresManualMemberDispatch(1,20,20),"a later subscriber's retarget cannot reuse the mask");
                EndManualGroupAdmission(outer);
                Setup(2,2);manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                outer=BeginManualGroupAdmission(new());
                Check(manualPlayerMove.Rejected,"fully rejected player move records its earlier native flag write for restoration");
                EndManualGroupAdmission(outer);
                Setup(2,2);manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1,GroupSeen=true};
                outer=BeginManualGroupAdmission(new());
                Check(!manualPlayerMove.Rejected,"nested group call cannot mark the parent player's move rejected");
                EndManualGroupAdmission(outer);manualPlayerMove=default;
                var rejected=new TribeIssueOrderMoveHereEventArgs();
                manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1,GroupSeen=true,GroupArguments=new object()};
                RejectPreparedMove(rejected);Check(!manualPlayerMove.Rejected,"Nested preparation failure cannot roll back parent flag");
                manualPlayerMove.GroupArguments=rejected;RejectPreparedMove(rejected);
                Check(manualPlayerMove.Rejected,"Own preparation failure restores earlier wrapper write");manualPlayerMove=default;

                // GRP-01 patrol (option A): the player's looping patrol and the first Shift waypoint use the member
                // rule; the excluded route members leave the tribe before Publish, native-skip members stay.
                foreach(short patrol in new[]{(short)SHCDESE.Interop.Enums.TribePatrolMode.PatrolInfinite,(short)SHCDESE.Interop.Enums.TribePatrolMode.PatrolOnce}){
                    Setup(8,4);units[2].N000000DB=0;patrolSplitCalls.Clear();patrolSplitSucceeds=true;
                    manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                    var patrolOrder=new TribeIssueOrderMoveHereEventArgs{IsPatrolPath=patrol,IsNewOrder=true};
                    outer=BeginManualGroupAdmission(patrolOrder);var split=manualAdmission;
                    Check(patrolSplitCalls.Count==1&&patrolSplitCalls[0].SequenceEqual(new[]{1,3,4}),
                        "a player patrol splits off exactly the route-excluded members, in unit-id order");
                    Check(split.Supported&&split.Count==5&&split.Reachable==4&&split.Excluded==1&&split.HasNativeSkipMember&&
                        !split.HasExcludedMovableMember&&!patrolOrder.SkipOriginalFunction,
                        "after the split the batch equals the remaining tribe: admitted members plus the native-skip member");
                    Check(split.IsExcluded(2,units[2].r_GlobalId)&&!split.IsExcluded(1,units[1].r_GlobalId)&&
                        !split.KeepsPreviousOrder(1,units[1].r_GlobalId),
                        "only remaining members are published; split members no longer belong to this command");
                    EndManualGroupAdmission(outer);manualPlayerMove=default;

                    Setup(8,4);patrolSplitCalls.Clear();patrolSplitSucceeds=false;
                    manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                    patrolOrder=new TribeIssueOrderMoveHereEventArgs{IsPatrolPath=patrol,IsNewOrder=true};
                    outer=BeginManualGroupAdmission(patrolOrder);
                    Check(patrolSplitCalls.Count==1&&!manualAdmission.Supported&&!manualAdmission.IsExcluded(1,units[1].r_GlobalId)&&
                        !patrolOrder.SkipOriginalFunction&&!manualPlayerMove.Rejected,
                        "PatrolSplitUnavailable leaves the whole patrol to Vanilla without exclusions or rejection");
                    EndManualGroupAdmission(outer);manualPlayerMove=default;patrolSplitSucceeds=true;
                }
                Setup(4,4);patrolSplitCalls.Clear();manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                var unreachablePatrol=new TribeIssueOrderMoveHereEventArgs{IsPatrolPath=(short)SHCDESE.Interop.Enums.TribePatrolMode.PatrolInfinite,IsNewOrder=true};
                outer=BeginManualGroupAdmission(unreachablePatrol);
                Check(patrolSplitCalls.Count==0&&unreachablePatrol.SkipOriginalFunction&&manualPlayerMove.Rejected,
                    "a patrol no member can take is rejected like a Move; nobody leaves the tribe");
                EndManualGroupAdmission(outer);manualPlayerMove=default;
                // GRP-04: a native patrol leg of 11A980 (newOrder 0, patrol 0, target = current waypoint of a patrolling
                // tribe) uses the member rule without a player frame, so a member's moat route returns across the moat.
                // A frameless order to another tile, or with improved manual commands off, keeps the former handling.
                foreach (var (leg, waypointY, manual) in new[] { (true, 20, true), (false, 21, true), (false, 20, false) })
                {
                    Setup(1, 1); patrolSplitCalls.Clear();
                    TraversalEnabled = true; ManualCommandsEnabled = manual;
                    units[1].Digger = true;
                    Traversal.MoatVerdict = ManualRegionAdmission.Reachable;
                    tribe->r_PatrolMode = SHCDESE.Interop.Enums.TribePatrolMode.PatrolInfinite;
                    tribe->r_CurrentPatrolPoints = 2; tribe->r_PatrolCurrentTargetIndex = 0;
                    tribe->r_PatrolPoint1TileX = 20; tribe->r_PatrolPoint1TileY = (ushort)waypointY;
                    var patrolLeg = new TribeIssueOrderMoveHereEventArgs { IsPatrolPath = 0, IsNewOrder = false };
                    outer = BeginManualGroupAdmission(patrolLeg);
                    Check(patrolSplitCalls.Count == 0 && manualAdmission.RequiresMemberDispatch == leg && !manualPlayerMove.Rejected,
                        leg ? "a native patrol leg receives the member's moat route like the player's Move"
                            : "a frameless order that is no current patrol leg keeps the former region filter");
                    EndManualGroupAdmission(outer);
                    tribe->r_PatrolMode = SHCDESE.Interop.Enums.TribePatrolMode.None;
                    tribe->r_CurrentPatrolPoints = tribe->r_PatrolCurrentTargetIndex = 0;
                    tribe->r_PatrolPoint1TileX = tribe->r_PatrolPoint1TileY = 0;
                }
                // Frameless orders that are no current patrol leg (here: tribe not patrolling) and frameless patrols keep the former region filter.
                foreach(var leg in new[]{new TribeIssueOrderMoveHereEventArgs{IsPatrolPath=0,IsNewOrder=false},
                    new TribeIssueOrderMoveHereEventArgs{IsPatrolPath=(short)SHCDESE.Interop.Enums.TribePatrolMode.PatrolInfinite,IsNewOrder=true}}){
                    Setup(8,4);patrolSplitCalls.Clear();
                    outer=BeginManualGroupAdmission(leg);
                    Check(patrolSplitCalls.Count==0&&manualAdmission.Supported&&manualAdmission.Excluded==4,
                        "orders without a player frame never split and keep the region filter (E4)");
                    EndManualGroupAdmission(outer);
                }
                Console.WriteLine($"PASS: {assertions-firstAssertion} production pre-dispatch admission checks; 100/200/550/1000, no full probes.");
            }
            finally
            {
                if(manualAdmissionSlot!=IntPtr.Zero)Marshal.FreeHGlobal(manualAdmissionSlot);manualAdmissionSlot=IntPtr.Zero;
                manualAdmission=null;manualAdmissionReady=false;activeAttackCommand=null;activePlan=null;pendingPlan=null;
                NativeMemory.Free(units);NativeMemory.Free(tribe);NativeMemory.Free(allocation);
                NativeMemory.Free(nativeProbeGrid); NativeMemory.Free(nativeProbeRectangle);
                nativeProbeGrid = nativeProbeRectangle = null;
                NativeMemory.Free(movementTargetAvailability);NativeMemory.Free(tileFlags);
                APIShared.UnitAccess.Units=null;APIShared.UnitAccess.UnitCapacity=3;GameTribeManagerAPI.Instance.Tribe=null;
            }
        }
    }
}
