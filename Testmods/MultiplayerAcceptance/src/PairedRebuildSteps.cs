using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private static RebuildProbe rebuild;

        private static void RegisterRebuild()
        {
            Runner.Register("Rebuild.Arm", ArmRebuild);
            Runner.Register("Rebuild.View", ViewRebuild);
            Runner.Register("Rebuild.Verify", VerifyRebuild);
        }

        private static IEnumerable<Wait> ArmRebuild(Step step)
        {
            rebuild = new RebuildProbe(step.Arg(0) == "sp" ? 2 : 3);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"rebuild-before",
                rebuild.Before,out string why,420),why);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"rebuild-after",
                rebuild.After,out why,460),why);
            yield break;
        }

        private static IEnumerable<Wait> ViewRebuild(Step step)
        {
            yield return new Until("rebuild", () => rebuild.Done || rebuild.Error != null);
            if (rebuild.Center > 0) GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(rebuild.Center);
            yield return new Delay(800);
        }

        private static IEnumerable<Wait> VerifyRebuild(Step step)
        {
            Runner.Require(rebuild.Done && rebuild.Error == null, rebuild.Error ?? "not complete");
            yield break;
        }

        private sealed unsafe class RebuildProbe
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void Wall(IntPtr manager, int player, int tx, int ty, int mapper);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate int Prepare(IntPtr manager, int player, int tx, int ty, int mapper, int scale);

            private const AIDefensivePositionClass Kind = AIDefensivePositionClass.Crossbowman;
            private const AITribeStorageRole16 First = AITribeStorageRole16.CrossbowDefensive;
            private const AITribeStorageRole16 Second = First + 1;
            private readonly CastleBattle world = new CastleBattle("near");
            private readonly int[] guards = new int[4];
            private readonly int ai;
            private int x, y, target, donor, moved;
            private IntPtr module;
            private GameTileManagerAPI Map => GameTileManagerAPI.Instance;
            private GamePlayerManagerAPI Players => GamePlayerManagerAPI.Instance;
            private GameTribeManagerAPI Tribes => GameTribeManagerAPI.Instance;
            internal volatile int Center;
            internal volatile bool Done;
            internal volatile string Error;
            internal RebuildProbe(int player) { ai = player; }
            private int Transfer => 720 + 16 + (ai - 1) * 2;

            private void Setup()
            {
                var runtime = GameSteps.FindType("BugfixesAndQoL.AiCastleLogistics");
                foreach (string key in new[] {"postsReady","postsActive","rebuildReady","rebuildActive"})
                    Runner.Require((bool)runtime.GetField(key,BindingFlags.Static|BindingFlags.NonPublic).GetValue(null),key);
                Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer == (ai == 3) && Players.IsAIPlayer(ai),"mode");
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName,"CrusaderDE.dll",StringComparison.OrdinalIgnoreCase)) module=m.BaseAddress;
                Runner.Require(module != IntPtr.Zero && Marshal.ReadInt16(module,0x77D30)==0x25FF &&
                    Map.GetTileManager() == module+0x405EDB0,"ABI");
                Runner.Require(Players.TryGetPlayerResourcesById(ai,out GamePlayerResources* r),"AI");
                int kx=(int)r->r_KeepTilePositionX, ky=(int)r->r_KeepTilePositionY;
                for (int d=76; d<=145 && x==0; d+=2)
                for (int dx=-d; dx<=d && x==0; dx+=2)
                for (int dy=-d; dy<=d && x==0; dy+= Math.Abs(dx)==d ? 2 : 2*d)
                    if (world.Clear(kx+dx,ky+dy) &&
                        GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(Map.GetTileId(kx+dx,ky+dy))>0)
                    { x=kx+dx; y=ky+dy; }
                Runner.Require(x>0,"flat site");
                Center = world.Place(x-12,y,eMappers.MAPPER_QUARRY,ai);

            }

            private void CheckWall()
            {
                IntPtr manager = Map.GetTileManager();
                var build = Marshal.GetDelegateForFunctionPointer<Wall>(module+0x6CB20);
                var validate = Marshal.GetDelegateForFunctionPointer<Wall>(module+0x77CF0);
                int tile = Map.GetTileId(x+12,y);
                int mapper = (int)eMappers.MAPPER_WALL;
                Runner.Require(Players.TryGetPlayerResourcesById(ai,out GamePlayerResources* owner),"resources");
                if (owner->r_TotalGoodsStoneBlocks < 3)
                    Runner.Require(Players.TryAddGood(ai,eGoods.STORED_STONE_BLOCKS,4),"stone");
                build(manager,ai,x+12,y,mapper);
                Runner.Require(Map.GetTileHeight(tile)>Map.GetTileDefaultHeight(tile),"wall placement");
                validate(manager,ai,x+12,y,mapper);
                Runner.Require(Marshal.ReadInt32(manager,0x204E6E4)==1,"intact wall");
                Map.GetDamageLayer()[tile]=1;
                uint stock=owner->r_TotalGoodsStoneBlocks;
                Runner.Require(stock>0,"budget");
                try
                {
                    owner->r_TotalGoodsStoneBlocks=0;
                    validate(manager,ai,x+12,y,mapper);
                    Runner.Require(Marshal.ReadInt32(manager,0x204E6E4)==1,"zero budget");
                }
                finally { owner->r_TotalGoodsStoneBlocks=stock; }
                validate(manager,1,x+12,y,mapper);
                Runner.Require(Marshal.ReadInt32(manager,0x204E6E4)==1,"foreign wall");
                build(manager,ai,x+12,y,mapper);
                AcceptLog.Info($"REBUILD_WALL owner={ai} damage={Map.GetDamageLayer()[tile]}");
                Runner.Require(Map.GetDamageLayer()[tile]==0,"light damage");
            }

            private void CheckPile()
            {
                var prepare = Marshal.GetDelegateForFunctionPointer<Prepare>(module+0x5CD90);
                Runner.Require(BuildingAccess.TryGetById(Center,out GameBuilding* q,out _),"quarry");
                int pile = q->r_StoneQuarry_StockPileBuildingId;
                Runner.Require(BuildingAccess.TryGetById(pile,out GameBuilding* p,out _) &&
                    p->r_BuildingType==eStructs.STRUCT_QUARRYPILE,"pile");
                int px=p->r_TilePositionXBegin, py=p->r_TilePositionYBegin;
                const eMappers plan = eMappers.MAPPER_TOWER3;
                int scale=BuildingScales.GetScale(plan);
                AcceptLog.Info($"REBUILD_LINK q={Center} pile={pile} at={px},{py} tile={Map.GetTileBuildingId(Map.GetTileId(px,py))} size={p->r_OccupyTileGridSize}");
                Runner.Require(Map.GetTileBuildingId(Map.GetTileId(px,py))==pile,"pile anchor");
                prepare(Map.GetTileManager(),ai,px,py,(int)plan,scale);
                Runner.Require(Map.GetTileBuildingId(Map.GetTileId(px,py))==pile &&
                    q->r_AliveState==AliveState.IsAlive,"original pile and quarry");
                // The separate pile has had a full update cycle to leave NeedsInit.
                int tile=Map.GetTileId(x+2,y);
                int orphan=Map.GetTileBuildingId(tile);
                Runner.Require(BuildingAccess.TryGetById(orphan,out GameBuilding* copy,out _) && orphan!=pile &&
                    copy->r_BuildingType==eStructs.STRUCT_QUARRYPILE,"standalone pile");
                AcceptLog.Info($"REBUILD_COPY id={orphan} state={copy->r_AliveState} size={copy->r_OccupyTileGridSize} owner={copy->r_PlayerIdOwner} workers={copy->r_TotalCurrentWorkers}");
                ushort linked=q->r_StoneQuarry_StockPileBuildingId;
                q->r_StoneQuarry_StockPileBuildingId=(ushort)orphan;
                try { prepare(Map.GetTileManager(),ai,x+2,y,(int)plan,scale); }
                finally { q->r_StoneQuarry_StockPileBuildingId=linked; }
                Runner.Require(Map.GetTileBuildingId(tile)==orphan,"linked pile removed");
                copy->r_StoneBlocksAmount=1;
                prepare(Map.GetTileManager(),ai,x+2,y,(int)plan,scale);
                Runner.Require(Map.GetTileBuildingId(tile)==orphan,"stock removed");
                copy->r_StoneBlocksAmount=0;
                int result=prepare(Map.GetTileManager(),ai,x+2,y,(int)plan,scale);
                AcceptLog.Info($"REBUILD_PILE linked={pile} orphan={orphan} result={result} tile={Map.GetTileBuildingId(tile)}");
                Runner.Require(result==1 && Map.GetTileBuildingId(tile)==0,"abandoned pile retained");
            }

            private void Posts()
            {
                Runner.Require(Players.GetAIDefensivePositionCount(ai,Kind)==0,"existing posts");
                var slots=Players.GetAIDefensivePositionTileIds(ai,Kind);
                slots.Clear();
                slots[0]=(uint)Map.GetTileId(x-8,y+11);
                target=Map.GetTileId(x+8,y+11);
                slots[2]=(uint)target;
                Runner.Require(Players.SetAIDefensivePositionCount(ai,Kind,2),"positions");
                donor=(int)Tribes.Create(ai);
                Runner.Require(Tribes.SetAITribeStorageRole(ai,First,donor),"donor");
                Runner.Require(Tribes.TryGetAITribeStorageRole(ai,Second,out ushort id,out uint uid) && id==0 && uid==0,"vacancy");
                foreach (int guard in guards)
                {
                    Runner.Require(UnitAccess.TryGetById(guard,out GameUnit* u,out _) && Tribes.AssignUnit(donor,guard),"guard");
                    u->r_AITribeRole=1;
                    u->r_AIState=0;
                    AcceptLog.Info($"REBUILD_GUARD id={guard} gid={u->r_TribeId} pos={u->r_CurrentTilePositionX},{u->r_CurrentTilePositionY} enemy={u->r_WorldDistanceToNearestEnemy} path={u->r_PathPlanStateBitFlags} atk={u->r_AttackingUnitId}/{u->r_RangedAttackTargetUnitId}");
                }
                var path=GamePathingManagerAPI.Instance;
                Runner.Require(Players.TryGetPlayerResourcesById(ai,out GamePlayerResources* r),"owner");
                AcceptLog.Info($"REBUILD_POSTS x={x-8} y={y+11} last={r->r_AILastStandPhase} components={path.GetPathComponentIdByTileId((int)slots[0])}/{path.GetPathComponentIdByTileId(target)} clear={Map.IsTileWalkableAndUnoccupied(target)} unit={Map.GetTileUnitId(target)}");
            }

            internal void Before(int tick)
            {
                if (Done || Error!=null) return;
                try
                {
                    if (tick==600) Setup();
                    if (tick==610)
                    {
                        Runner.Require(BuildingAccess.TryGetById(Center,out GameBuilding* q,out _),"quarry");
                        Runner.Require(BuildingAccess.TryGetById(q->r_StoneQuarry_StockPileBuildingId,out GameBuilding* p,out _),"scale");
                        GameBuildingManagerAPI.Instance.CreatePrefab(ai,x+2,y,eMappers.MAPPER_QUARRYPILE,
                            (int)p->r_OccupyTileGridSize,WorldActions.AutomaticSpriteVariation,true,true);
                    }
                    if (tick==680) { CheckWall(); CheckPile(); }
                    if (tick==Transfer-20)
                        for (int i=0; i<guards.Length; i++)
                            guards[i] = world.Spawn(ai,x-8,y+11,eChimps.CHIMP_TYPE_XBOWMAN);
                    if (tick==Transfer) Posts();
                }
                catch (Exception ex) { Fail(ex); }
            }

            internal void After(int tick)
            {
                if (Done || Error!=null || tick<Transfer) return;
                try
                {
                    Runner.Require(Tribes.TryResolveAITribeStorageRole(ai,Second,out GameTribe* group),"missing new group");
                    Runner.Require(Tribes.TryResolveAITribeStorageRole(ai,First,out GameTribe* source),"missing donor");
                    if (tick==Transfer)
                    {
                        Runner.Require(source->r_UnitsInGroup==3 && group->r_UnitsInGroup==1,"transfer count");
                        foreach (int id in guards)
                            if (UnitAccess.TryGetById(id,out GameUnit* u,out _) && u->r_TribeId!=donor) moved=id;
                        AcceptLog.Info($"REBUILD_TRANSFER tick={tick} moved={moved} group={group->r_GlobalId} target={target}");
                    }
                    Runner.Require(UnitAccess.TryGetById(moved,out GameUnit* man,out _) && UnitAccess.IsReallyAlive(man),"lost guard");
                    if (Math.Abs(man->r_CurrentTilePositionX-x-8)<=1 && Math.Abs(man->r_CurrentTilePositionY-y-11)<=1)
                    {
                        AcceptLog.Info($"REBUILD_ARRIVED tick={tick} guard={moved} tile={man->r_CurrentPositionTileId}");
                        Done=true;
                    }
                    Runner.Require(tick<1600,"no arrival");
                }
                catch (Exception ex) { Fail(ex); }
            }

            private void Fail(Exception ex) { Error=ex.ToString(); AcceptLog.Info("REBUILD_FAIL "+ex); }
        }
    }
}
