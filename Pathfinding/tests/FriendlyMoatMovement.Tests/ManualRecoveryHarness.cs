using System;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Pathfinding.UnitCommands;

namespace APIShared.Internal {internal static class GroundMovePreviewEligibility {internal const int OrdinaryMoveCommandMode=1;}}
namespace APIShared.GameModes { internal static class GameModeHelper { internal static bool Editor; internal static bool IsMapEditor()=>Editor; } }
namespace SHCDESE.Interop { internal enum eChimps { CHIMP_TYPE_ARAB_ASSASIN = 73, CHIMP_TYPE_TREBUCHET=40,CHIMP_TYPE_MANGONEL=41,CHIMP_TYPE_BALLISTA=61 } }
namespace SHCDESE.Interop.Enums { internal enum TilePropertyFlag : uint { IsWall = 0x100 } internal enum TribePatrolMode : short { None = 0, PatrolOnce = -1, PatrolInfinite = 1 } }
namespace CommandFixture
{
    internal struct FormationUnit { internal int UnitId; internal uint GlobalId; }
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
        private int ResolveMovementSurface(GameUnit* unit) => 0;
        private byte ReadMovementSurfaceTile(int tile) => 0x80;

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
                var roofOrder = new TribeIssueOrderMoveHereEventArgs();
                var roofParent = BeginManualGroupAdmission(roofOrder);
                Check(manualAdmission.RequiresMemberDispatch && UsesExactManualDestinations(roofOrder) && probes == 2 &&
                    manualAdmission.AssassinClimbers.Contains(1) && manualAdmission.IsExcluded(2, units[2].r_GlobalId),
                    "a mixed Keep roof move applies the per-member exact result before native writes");
                Check(units[1].r_CurrentTilePositionX == 101 && units[1].r_CurrentPositionTileId == 80101,
                    "the exact probe restores the moving actor's real position");
                EndManualGroupAdmission(roofParent);
                keepMoveSurfaces.Clear();
                manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                roofParent = BeginManualGroupAdmission(new());
                Check(!manualAdmission.Supported && probes == 2, "unrelated elevated structures keep their original dispatch policy");
                EndManualGroupAdmission(roofParent);

                fortificationRoofSurfaces.Add(16020);
                manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                var towerOrder = new TribeIssueOrderMoveHereEventArgs();
                roofParent = BeginManualGroupAdmission(towerOrder);
                Check(manualAdmission.RequiresMemberDispatch && UsesExactManualDestinations(towerOrder) && probes == 4 &&
                    manualAdmission.AssassinClimbers.Contains(1) && manualAdmission.IsExcluded(2, units[2].r_GlobalId),
                    "an elevated fortification roof uses the same exact admission as the cursor's roof witness");
                EndManualGroupAdmission(roofParent);

                tileFlags[16020] = 0;
                fortificationRoofSurfaces.Clear();
                tileFlags[80106] = 0x10000000;
                fortificationRoofSurfaces.Add(80106);
                manualPlayerMove = new ManualPlayerMoveFrame { Valid = true, Tribe = 1 };
                roofParent = BeginManualGroupAdmission(new());
                Check(manualAdmission.RequiresMemberDispatch && probes == 6 &&
                    manualAdmission.IsExcluded(2, units[2].r_GlobalId),
                    "an actor whose real movement start is on a fortification roof can leave it on an exact route");
                EndManualGroupAdmission(roofParent);
                tileFlags[80106] = 0;
                fortificationRoofSurfaces.Clear();
                AssassinClimbingAllowed = null;
                manualPlayerMove = default;
                originalCentralMovementPlan = (m,id,x,y) => { probes++; throw new Exception("Forbidden full path probe"); };

                Setup(8,4);cursorGroundContractReady=true;var cursor=new AttackCursorPairScope();
                Check(TryQualifySameRegionSelection(cursor,Enumerable.Range(1,8).ToArray(),"full-selection",out var witness,out var summary)&&witness.UnitId==5&&summary.AllowFallback&&probes==0,"Cursor finds reachable member after excluded leader without path probes");
                units[5].N000000DB=0;
                Check(TryQualifySameRegionSelection(cursor,Enumerable.Range(1,8).ToArray(),"s",out witness,out summary)&&witness.UnitId==6,"Cursor witness excludes stationary member");
                units[6].Digger=true;TraversalEnabled=true;
                Check(TryQualifySameRegionSelection(cursor,new[]{6},"s",out _,out _)&&probes==0,"Digger capability alone does not block a proven ordinary same-PCL Move with Pathfinding enabled");
                completedMoatTiles.Add((int)units[6].r_CurrentPositionTileId);
                Check(!TryQualifySameRegionSelection(cursor,new[]{6},"s",out _,out _),"Actual moat starter still retains its traversal-specific checks");
                completedMoatTiles.Clear();units[6].Digger=false;TraversalEnabled=false;
                foreach(int mode in new[]{0,1,5,20})foreach(int permission in new[]{0,1})foreach(bool interaction in new[]{false,true}){
                    Check(TryBindFriendlyGroundCursor(1,2,16020,0x8F325,permission,mode,interaction,out int own,out uint global)==(mode==1&&permission!=0&&!interaction),"Own hover preserves native veto and command kind");
                }
                units[2].r_ControllableForPlayerId=2;
                Check(!TryBindFriendlyGroundCursor(1,2,16020,0x8F325,1,1,false,out _,out _),"Foreign hover cannot use friendly fallback");
                foreach(int type in new[]{40,41,61,73}) {
                    units[6].r_UnitChimp=type;
                    Check(!TryQualifySameRegionSelection(cursor,new[]{6},"s",out _,out _),"Native stationary siege and Assassin types cannot provide ordinary cursor witness");
                }
                units[6].r_UnitChimp=0;cursor.OrdinaryGroundMove=false;
                Check(!TryQualifySameRegionSelection(cursor,new[]{6},"s",out _,out _),"AttackHere/other native contexts retain original checks even on ground");
                cursor.OrdinaryGroundMove=true;
                cursor.FallbackKind=CursorPairFallbackKind.UnitApproach;
                Check(!TryQualifySameRegionSelection(cursor,new[]{6},"s",out _,out _),"Attack retains its precise path checks");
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

                foreach(int variant in new[]{0,1,2,3,4,5,6})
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
                    Check(queries==(variant==5 ? 1 : 0) && probes==0,"unknown moat proof preserves the original and special routes are not probed");
                    EndManualGroupAdmission(outer); manualPlayerMove=default; tileFlags[units[1].r_CurrentPositionTileId]=0;
                }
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
                    Check(manualAdmission.RequiresMemberDispatch == (patrol == -1),
                        "a first one-pass native waypoint qualifies but a looping patrol retains its native path");
                    EndManualGroupAdmission(outer);
                }

                foreach (int count in new[] { 1, 4 })
                {
                    Setup(count, count);
                    TraversalEnabled=true;
                    for (int id=1; id<=count; id++) units[id].Digger=true;
                    Traversal.MoatVerdict=ManualRegionAdmission.Reachable;
                    manualPlayerMove=new ManualPlayerMoveFrame{Valid=true,Tribe=1};
                    var command=new TribeIssueOrderMoveHereEventArgs();
                    outer=BeginManualGroupAdmission(command);
                    Check(manualAdmission.RequiresMemberDispatch && manualAdmission.Reachable==count &&
                        manualAdmission.Excluded==0 && RequiresManualMemberDispatch(1,20,20) &&
                        UsesExactManualDestinations(command),
                        "even a lone digger or homogeneous group needs exact handoff of admitted moat routes");
                    PrepareDefaultGroupDestinations(command);
                    Check(!manualAdmission.DefaultSlotsPrepared && !command.SkipOriginalFunction && queries==1 && probes==0,
                        "an all-wet group uses its verified target without building or vetoing ordinary slots");
                    manualAdmission.CommonEntered=true;
                    Marshal.WriteIntPtr(manualAdmissionSlot,manualAdmission.NativeState);
                    Check(FindManualMoatPlan(count,20,20)!=null && FindManualMoatPlan(count,21,20)==null,
                        "the homogeneous route is consumed only for the matching native unit target");
                    Marshal.WriteIntPtr(manualAdmissionSlot,IntPtr.Zero);
                    EndManualGroupAdmission(outer);
                }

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
