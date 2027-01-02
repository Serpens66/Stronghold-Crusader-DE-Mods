using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Post = SHCDESE.Interop.Enums.AIDefensivePositionClass;
using Unit = SHCDESE.Interop.eChimps;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private static NaturalSiege natural;
        private static void RegisterAutonomousSiege()
        {
            Runner.Register("AutoSiege.Arm", s => GameSteps.Do(() =>
            {
                natural=new NaturalSiege(s.Arg(0,"")=="stairs");
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"autonomous-siege",natural.Tick,out string why,460),why);
            }));
            Runner.Register("AutoSiege.View", ViewNatural);
            Runner.Register("AutoSiege.Verify", VerifyNatural);
        }

        private static IEnumerable<Wait> ViewNatural(Step step)
        {
            yield return new Until("isolated roof",()=>natural.Isolated || natural.Error!=null);
            Runner.Require(natural.Error==null,natural.Error);
            GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(natural.Tower);
            yield return new Delay(800);
        }

        private static IEnumerable<Wait> VerifyNatural(Step step)
        {
            yield return new Until("autonomous assault and access",()=>natural.Done || natural.Error!=null);
            Runner.Require(natural.Done && natural.Error==null,natural.Error ?? "incomplete");
            GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(natural.Tower);
            yield return new Delay(800);
        }

        private sealed unsafe class NaturalSiege
        {
            private const int D=3, A=4;
            private readonly bool automatic;
            private int steps;
            internal NaturalSiege(bool automatic) { this.automatic=automatic; }
            private readonly CastleBattle world=new CastleBattle("engines");
            private static GameTileManagerAPI Map=>GameTileManagerAPI.Instance;
            private static GamePlayerManagerAPI P=>GamePlayerManagerAPI.Instance;
            private readonly HashSet<uint> ground=new HashSet<uint>();
            private readonly HashSet<uint> machines=new HashSet<uint>();
            internal int Tower;
            internal bool Done,Isolated;
            internal string Error;
            private int x,y,roof,device,previous=-1,phase=-1,arrival,firstEmpty;
            private uint deviceUid;
            private bool rally,build,deployed,shot,formed,stairs,ready;
            private int groundBefore,firstPair,stable;
            private uint firstUid,secondUid;
            private readonly HashSet<uint> beforeStairs=new HashSet<uint>();
            private string Summary()=>$"formed={formed} rally={rally} tent={build} deployed={deployed} shot={shot} isolated={Isolated} ground={groundBefore} arrival={arrival}";

            internal void Tick(int tick)
            {
                if(tick<20 || Done || Error!=null) return;
                try
                {
                    Runner.Require(P.TryGetPlayerResourcesById(A,out GamePlayerResources* a),"attack AI");
                    Runner.Require(P.TryGetPlayerResourcesById(D,out GamePlayerResources* d),"defense AI");
                    if(tick==20) Economy(a,d);
                    if(tick==300) Prepare();
                    if(automatic) AccessTest(tick,d);
                    if(tick==1200) Plan(d);
                    if(tick>=100 && tick%10==0) Observe(tick,a,d);
                    if(tick==6400)
                    {
                        Runner.Require(Isolated && ground.Count>=2 && d->N00004FD5>=2 && previous==0,"missing negative control");
                        AcceptLog.Info($"AUTOSIEGE blocked t={tick} available={d->N00004FD5} device={device}/{deviceUid}");
                    }
                    if(!automatic && tick==7600) Connect();
                    if(tick%2==0 && deployed && !shot) Projectiles(tick);
                    if(automatic && arrival>0 && tick>arrival+320)
                    {
                        AcceptLog.Info($"AUTOSIEGE PASS t={tick} "+Summary());
                        Done=true;
                    }
                    else if(tick>=21500 || (!automatic && shot && arrival>0 && tick>arrival+120))
                    {
                        Runner.Require(ready && formed && rally && build && deployed && shot && Isolated && arrival>0,Summary());
                        AcceptLog.Info($"AUTOSIEGE PASS t={tick} "+Summary());
                        Done=true;
                    }
                }
                catch(Exception e) { Error=tick+" "+e; AcceptLog.Info("AUTOSIEGE FAIL "+Error); }
            }

            // Scenario inputs only. No military units, attack orders, target, phase or rally point are injected.
            internal void Economy(GamePlayerResources* a, GamePlayerResources* d)
            {
                Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer && P.IsAIPlayer(A) && P.IsAIPlayer(D) &&
                    !P.IsPlayerAlliedTo(A,D) && a->r_AISiegeState==0 && a->N00004015==0,"two hostile AIs before mobilization");
                Runner.Require(P.GetAILord(A).ToString()==nameof(AILords.SK_SALADIN),"expected Saladin");
                int i=(int)a->r_AILordMinusOne-1;
                var all=GameAIManagerAPI.Instance.GetAICArray();
                Runner.Require((uint)i<all.Length && a->r_AILordMinusOne!=d->r_AILordMinusOne,"different AIC profiles");
                var f=all.GetValuePointer(i);
                P.SetPlayerGold(D,80000);
                P.SetPlayerGold(A,40000);
                f->who_to_pick_on=0; // richest opponent
                f->chance_of_seiging1=f->chance_of_seiging2=f->chance_of_seiging3=100;
                f->chance_of_defensive1=f->chance_of_defensive2=f->chance_of_defensive3=0;
                f->chance_of_harrasment1=f->chance_of_harrasment2=f->chance_of_harrasment3=0;
                f->troop_production_rate1=f->troop_production_rate2=f->troop_production_rate3=1;
                f->percent_chance_waiting_for_joint_attack=0;
                f->siege_trigger_level=14;
                f->siege_trigger_variance=0;
                f->siege_eng_amount=6;
                f->siege_machines1=f->siege_machines2=f->siege_machines3=(int)Unit.CHIMP_TYPE_CATAPULT;
                f->siege_machines4=f->siege_machines5=f->siege_machines6=f->siege_machines7=f->siege_machines8=0;
                f->siege_soften_up_delay=60;
                f->siege_storm_amount=18;
                f->siege_storm_tribes=2;
                f->siege_storm_troop=(int)Unit.CHIMP_TYPE_ARAB_SWORDSMAN;
                f->siege_reserve_amount=6;
                f->siege_reserve_troop=(int)Unit.CHIMP_TYPE_ARAB_BOW;
                f->max_harrasment_machines=0;
                ready=true;
                AcceptLog.Info($"AUTOSIEGE start lord={i+1} other={d->r_AILordMinusOne} gold={a->r_TotalGoodsGold}/{d->r_TotalGoodsGold}");
            }

            private void Prepare()
            {
                var door=P.GetPlayerKeepDoorPosition(D);
                var path=GamePathingManagerAPI.Instance;
                int land=path.GetPathComponentId(door.X,door.Y);
                for(int r=24;r<=120 && x==0;r+=2)
                for(int i=-r;i<=r && x==0;i+=2)
                for(int j=-r;j<=r && x==0;j+=Math.Abs(i)==r?2:2*r)
                {
                    int tx=door.X+i,ty=door.Y+j;
                    if(world.Clear(tx,ty) && land>0 && path.GetPathComponentId(tx,ty)==land)
                    { x=tx; y=ty; }
                }
                Runner.Require(x>0,"tower footprint");
                var range=GameBuildingManagerAPI.Instance.KeepProximityOverride;
                int old=range.GetValue();
                try
                {
                    range.SetValue(Map.GetCurrentMapSize());
                    Tower=world.Place(x,y,eMappers.MAPPER_TOWER4);
                    roof=Map.GetTileId(x+3,y+3);
                    world.AddFacility(eMappers.MAPPER_ENGINEERS_GUILD);
                    world.AddFacility(eMappers.MAPPER_TRADEPOST);
                }
                finally { range.SetValue(old); }
                AcceptLog.Info($"AUTOSIEGE tower={Tower} xy={x},{y} ground={land}");
            }

            private void Plan(GamePlayerResources* d)
            {
                Runner.Require(d->r_EngineersGuildId>0 && d->r_TradePostId>0 && Map.GetTileBuildingId(roof)==Tower,"defensive infrastructure");
                int index=(int)d->r_AILordMinusOne-1;
                var profiles=GameAIManagerAPI.Instance.GetAICArray();
                Runner.Require((uint)index<profiles.Length,"defender profile");
                profiles.GetValuePointer(index)->buy_defense_machines_delay=1;
                var slots=P.GetAIDefensivePositionTileIds(D,Post.Ballista);
                slots.Clear();
                slots[5]=(uint)roof;
                Runner.Require(P.SetAIDefensivePositionCount(D,Post.Ballista,6),"post");
            }

            private bool Connected()
            {
                var door=P.GetPlayerKeepDoorPosition(D);
                var path=GamePathingManagerAPI.Instance;
                Runner.Require(path.TryGetPathComponentId(door.X,door.Y,out ushort home) && home!=0,"keep");
                Runner.Require(path.TryGetPathComponentIdByTileId(roof,out ushort top) && top!=0,"roof");
                return path.ArePathComponentsConnected(D,home,top);
            }

            private int StairCount()
            {
                int n=0;
                for(int i=-7;i<=12;i++)
                for(int j=-7;j<=12;j++)
                    if(Map.HasTilePropertyFlag(Map.GetTileId(x+i,y+j),TilePropertyFlag.IsStairs)) n++;
                return n;
            }

            private void LoseAccess()
            {
                Runner.Require(Connected() && StairCount()==steps && steps>0,"initial path");
                for(int i=12;i>=7;i--)
                {
                    int tile=Map.GetTileId(x+i,y+2);
                    if(!Map.HasTilePropertyFlag(tile,TilePropertyFlag.IsStairs)) continue;
                    Runner.Require((Map.GetTilePlayerOwnerId(tile)&7)+1==D && Map.GetTileUnitId(tile)==0,"unsafe stair");
                    SHCDESE.Detours.BulkBuildingDetours.c_game_bulldoze_wall_hook_impl(Map.GetTileManager(),D,tile);
                }
                Runner.Require(StairCount()==0,"removal");
                AcceptLog.Info($"AUTOSIEGE lost t=950 steps={steps}");
            }

            private void AccessTest(int tick,GamePlayerResources* d)
            {
                if(tick==500)
                {
                    BuildAccess();
                    steps=StairCount();
                    Runner.Require(BuildingAccess.TryGetById(Tower,out GameBuilding* b,out _),"tower");
                    AcceptLog.Info($"AUTOSIEGE initial steps={steps} size={b->r_OccupyTileGridSize} xy={b->r_TilePositionXBegin},{b->r_TilePositionYBegin} owner={Map.GetTilePlayerOwnerId(Map.GetTileId(x+6,y+2))}");
                }
                if(tick==950) LoseAccess();
                if(tick>=950 && tick<7600 && d->r_TotalGoodsStoneBlocks>0)
                    P.RemoveGood(D,eGoods.STORED_STONE_BLOCKS,(int)d->r_TotalGoodsStoneBlocks);
                if(tick==6400) Runner.Require(!Connected() && StairCount()==0 && d->r_TotalGoodsStoneBlocks==0,"stone control");
                if(tick==7600)
                {
                    beforeStairs.UnionWith(ground);
                    for(int i=0;i<5;i++) P.TryAddGood(D,eGoods.STORED_STONE_BLOCKS,25);
                    Runner.Require(d->r_TotalGoodsStoneBlocks>=4 && !Connected() && StairCount()==0,"supply");
                    AcceptLog.Info($"AUTOSIEGE supply t={tick} stone={d->r_TotalGoodsStoneBlocks}");
                }
                if(tick<=7600 || tick%10!=0) return;
                int n=StairCount();
                if(!stairs && n>0)
                {
                    stairs=true;
                    AcceptLog.Info($"AUTOSIEGE repaired t={tick} steps={n} stone={d->r_TotalGoodsStoneBlocks}");
                }
                if(stairs) Runner.Require(n==steps,"partial or duplicate stairs");
                if(tick==7700 || tick==8100)
                {
                    int stub=Map.GetTileId(x+6,y+2),baseTile=Map.GetTileId(x+7,y+2);
                    AcceptLog.Info($"AUTOSIEGE access t={tick} connected={Connected()} n={n} stone={d->r_TotalGoodsStoneBlocks} anchor={Map.GetTilePropertyFlag(stub)} base={Map.GetTilePropertyFlag(baseTile)} roof={Map.GetTilePropertyFlag(roof)}");
                }
                if(tick==8100 || arrival>0) Runner.Require(stairs && Connected(),"not restored");
            }

            private void Connect()
            {
                Runner.Require(Isolated && previous==0 && groundBefore>=2 && !stairs,"isolated roof first");
                BuildAccess();
                beforeStairs.UnionWith(ground);
                stairs=true;
                AcceptLog.Info($"AUTOSIEGE stairs t=7600 available={ground.Count}");
            }

            private void BuildAccess()
            {
                for(int i=0;i<5;i++) P.TryAddGood(D,eGoods.STORED_STONE_BLOCKS,25);
                var bm=GameBuildingManagerAPI.Instance;
                int row=y+2;
                bm.CreateWall(D,x+6,row,x+6,row,eMappers.MAPPER_WALL);
                Runner.Require(Map.HasTilePropertyFlag(Map.GetTileId(x+6,row),TilePropertyFlag.IsWall),"wall");
                bm.CreateWall(D,x+7,row,x+12,row,eMappers.MAPPER_STAIR);
                Runner.Require(Map.HasTilePropertyFlag(Map.GetTileId(x+7,row),TilePropertyFlag.IsStairs),"stair");
            }

            private void Observe(int tick,GamePlayerResources* a,GamePlayerResources* d)
            {
                bool detail=tick%1000==0 || phase!=a->r_AISiegeState;
                phase=(int)a->r_AISiegeState;
                if(phase==0 && a->N00004015>a->r_AICurrentSiegeEngineerCount) formed=true;
                if(phase==2 && a->r_SiegeAttackTargetPlayerId==D && a->r_SiegeReferenceTileId!=0) rally=true;
                if(!build && rally)
                    foreach(ref var b in GameBuildingManagerAPI.Instance.GetBuildingsAsSpan())
                        if(b.r_PlayerIdOwner==A && b.r_AliveState==AliveState.IsAlive && b.r_BuildingType==eStructs.STRUCT_SIEGE_TENT_CATAPULT)
                        {
                            build=true;
                            AcceptLog.Info($"AUTOSIEGE tent t={tick} uid={b.r_GlobalId} xy={b.r_TilePositionXBegin},{b.r_TilePositionYBegin}");
                            break;
                        }
                var um=GameUnitManagerAPI.Instance;
                var units=um.GetUnitsAsSpan();
                int end=units.Length+1;
                int below=0, attackers=0;
                for(int id=1;id<end;id++)
                {
                    ref var u=ref units[id-1];
                    if(!UnitAccess.IsReallyAlive(in u)) continue;
                    if(u.r_ControllableForPlayerId==A)
                    {
                        if(u.r_UnitChimp==Unit.CHIMP_TYPE_ENGINEER) attackers++;
                        if(build && u.r_UnitChimp==Unit.CHIMP_TYPE_CATAPULT && u.r_IsMannedByEngineer==2 && machines.Add(u.r_GlobalId))
                        {
                            deployed=true;
                            AcceptLog.Info($"AUTOSIEGE gun t={tick} id={id}/{u.r_GlobalId} crew={u.r_AssignedEngineer1}/{u.r_AssignedEngineer2} xy={u.r_CurrentTilePositionX},{u.r_CurrentTilePositionY}");
                        }
                    }
                    if(u.r_ControllableForPlayerId!=D || Tower==0 ||
                        !Map.IsTileInsideMapBounds(u.r_CurrentTilePositionX,u.r_CurrentTilePositionY)) continue;
                    int tile=Map.GetTileId(u.r_CurrentTilePositionX,u.r_CurrentTilePositionY);
                    if(u.r_UnitChimp==Unit.CHIMP_TYPE_ENGINEER && Map.GetTileBuildingId(tile)==0 &&
                        !Map.HasTilePropertyFlag(tile,TilePropertyFlag.IsElevated))
                    {
                        below++;
                        if(ground.Add(u.r_GlobalId))
                            AcceptLog.Info($"AUTOSIEGE ground t={tick} id={id}/{u.r_GlobalId} xy={u.r_CurrentTilePositionX},{u.r_CurrentTilePositionY}");
                    }
                    if(u.r_UnitChimp!=Unit.CHIMP_TYPE_BALLISTA || Map.GetTileBuildingId(tile)!=Tower) continue;
                    if(device==0) { device=id; deviceUid=u.r_GlobalId; }
                    Runner.Require(device==id && deviceUid==u.r_GlobalId,"roof device changed");
                    if(previous!=u.r_IsMannedByEngineer)
                    {
                        previous=u.r_IsMannedByEngineer;
                        AcceptLog.Info($"AUTOSIEGE seats t={tick} device={id}/{deviceUid} count={previous} crew={u.r_AssignedEngineer1}/{u.r_AssignedEngineer2}");
                    }
                    if(!stairs)
                    {
                        Runner.Require(previous==0,"crew without access");
                        if(firstEmpty==0) firstEmpty=tick;
                        if(tick>=3500 && tick-firstEmpty>=1000)
                        {
                            var path=GamePathingManagerAPI.Instance;
                            Runner.Require(path.GetPathComponentIdByTileId(roof)!=path.GetPathComponentId(x+12,y+2),"roof not isolated");
                            Isolated=true;
                            groundBefore=ground.Count;
                        }
                    }
                    else if(previous!=2) stable=0;
                    else if(arrival==0)
                    {
                        Runner.Require(beforeStairs.Contains(u.r_AssignedEngineer1GlobalId) && beforeStairs.Contains(u.r_AssignedEngineer2GlobalId) &&
                            u.r_AssignedEngineer1!=u.r_AssignedEngineer2,"unobserved ground crew");
                        if(firstPair==0)
                        {
                            firstPair=tick;
                            firstUid=u.r_AssignedEngineer1GlobalId;
                            secondUid=u.r_AssignedEngineer2GlobalId;
                        }
                        Runner.Require(firstUid==u.r_AssignedEngineer1GlobalId && secondUid==u.r_AssignedEngineer2GlobalId,"pair changed");
                        bool left=Mounted(u.r_AssignedEngineer1,firstUid,tick);
                        bool right=Mounted(u.r_AssignedEngineer2,secondUid,tick);
                        if(!left || !right) stable=0;
                        else if(stable==0) stable=tick;
                        else if(tick-stable>=120)
                        {
                            arrival=tick;
                            AcceptLog.Info($"AUTOSIEGE stable t={tick} since={stable} identities={firstUid}/{secondUid}");
                        }
                    }
                }
                if(tick==6410 || tick==6420 || tick==9610 || tick==9620) detail=true;
                if(detail) AcceptLog.Info($"AUTOSIEGE t={tick} phase={phase} target={a->r_SiegeAttackTargetPlayerId} rally={a->r_SiegeReferenceTileId} mode={a->r_AICombatRecruitmentMode} roles={a->N00004015} eng={a->r_AICurrentSiegeEngineerCount}/{attackers} guild={a->r_EngineersGuildId} post={a->r_ArabMercPostId} pop={a->r_TotalPopulation} gold={a->r_TotalGoodsGold} ground={below} idle={d->N00004FD5} guildD={d->r_EngineersGuildId}");
            }

            private bool Mounted(int id,uint uid,int tick)
            {
                Runner.Require(UnitAccess.TryGetById(id,out GameUnit* e,out _) && e->r_GlobalId==uid &&
                    e->r_UnitChimp==Unit.CHIMP_TYPE_ENGINEER && e->r_ControllableForPlayerId==D &&
                    UnitAccess.IsReallyAlive(in *e),"invalid engineer "+id);
                if(tick==firstPair || tick%100==0)
                    AcceptLog.Info($"AUTOSIEGE seat t={tick} id={id}/{uid} state={e->r_AIState} mounted={e->r_AIObjectiveState} xy={e->r_CurrentTilePositionX},{e->r_CurrentTilePositionY}");
                return e->r_AIState==5 && e->r_AIObjectiveState==1;
            }

            private void Projectiles(int tick)
            {
                foreach(ref var p in GameProjectileManagerAPI.Instance.GetProjectilesAsSpan())
                {
                    if(p.r_AliveState!=AliveState.IsAlive || p.r_ProjectileType!=ProjectileType.CatapultRocks ||
                        p.r_SourceUnitId==0 || !UnitAccess.TryGetById(p.r_SourceUnitId,out GameUnit* u,out _) ||
                        u->r_ControllableForPlayerId!=A || !machines.Contains(u->r_GlobalId)) continue;
                    shot=true;
                    AcceptLog.Info($"AUTOSIEGE shot t={tick} unit={p.r_SourceUnitId}/{u->r_GlobalId} at={p.r_TargetWorldTileX/8},{p.r_TargetWorldTileY/8}");
                    return;
                }
            }
        }
    }
}
