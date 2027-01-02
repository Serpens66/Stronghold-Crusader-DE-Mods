using System;
using System.Collections.Generic;
using System.Reflection;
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
        private static SiegeProbe siege;
        private static void RegisterSiege55()
        {
            Runner.Register("Siege55.Arm", s => GameSteps.Do(() =>
            {
                siege = new SiegeProbe();
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"siege55-stage",siege.Stage,out string why,440),why);
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"siege55",siege.Tick,out why,460),why);
            }));
            Runner.Register("Siege55.View", ViewSiege);
            Runner.Register("Siege55.Verify", VerifySiege);
        }

        private static IEnumerable<Wait> ViewSiege(Step step)
        {
            yield return new Until("siege setup", () => siege.Center > 0 || siege.Error != null);
            Runner.Require(siege.Error == null, siege.Error);
            GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(siege.Center);
            yield return new Delay(800);
        }

        private static IEnumerable<Wait> VerifySiege(Step step)
        {
            yield return new Until("two AI armies", () => siege.Done || siege.Error != null);
            Runner.Require(siege.Done && siege.Error == null, siege.Error ?? "siege incomplete");
        }

        private sealed unsafe class SiegeProbe
        {
            private const int Defender = 3, Attacker = 4;
            private readonly CastleBattle world = new CastleBattle("engines");
            private readonly int[] roofs = new int[20], guns = new int[3];
            private readonly int[] escorts = new int[2];
            private readonly uint[] gunIds = new uint[3];
            private readonly HashSet<int> shots = new HashSet<int>();
            private readonly HashSet<int> targets = new HashSet<int>();
            private readonly HashSet<int> occupied = new HashSet<int>();
            private int x,y,removed,device,loss,previous,peak,crew;
            private uint deviceUid,oldUid;
            private bool fundedEarly, replaced, empty, attack, ballista, mangonel, moved;
            internal bool Done;
            internal string Error;
            internal int Center;
            private static GameTileManagerAPI Map => GameTileManagerAPI.Instance;
            private static GamePlayerManagerAPI P => GamePlayerManagerAPI.Instance;
            private static GameTribeManagerAPI Groups => GameTribeManagerAPI.Instance;

            internal void Stage(int tick)
            {
                if(tick<2100 || Error!=null || Done || !P.TryGetPlayerResourcesById(Attacker,out GamePlayerResources* a)) return;
                a->r_SiegeAttackTargetPlayerId=Defender;
                a->r_AISiegeState=3;
            }

            internal void Tick(int tick)
            {
                if (Done || Error != null || tick < 300) return;
                try
                {
                    if (tick == 300) Prepare();
                    if (tick < 1200) return;
                    tick -= 600; // Relative clock after economy initialization.
                    Runner.Require(P.TryGetPlayerResourcesById(Defender,out GamePlayerResources* r),"defender");
                    if (tick == 600) { P.SetPlayerGold(Defender,0); Plan(r); }
                    if (tick < 800) P.SetPlayerGold(Defender,0);
                    if (tick == 800)
                    {
                        P.SetPlayerGold(Defender,50000);
                        Plan(r);
                    }
                    if(tick==1300) SupplyRoofs();
                    if(tick==1312 || tick==1512) Mount();
                    if(loss>0 && tick==loss+15)
                    {
                        Runner.Require(UnitAccess.TryGetById(device,out GameUnit* u,out _) && u->r_GlobalId==deviceUid &&
                            u->r_IsMannedByEngineer==0 && u->r_AssignedEngineer1==0 && u->r_AssignedEngineer2==0,"no vacancy");
                        Runner.Require(UnitAccess.TryGetById(removed,out GameUnit* e,out _) && e->r_GlobalId==oldUid,"lost engineer");
                        GameUnitManagerAPI.Instance.KillUnit(removed);
                        for(int j=0;j<4;j++) engineers.Add(world.Spawn(Defender,u->r_CurrentTilePositionX-1,
                            u->r_CurrentTilePositionY-j%2,Unit.CHIMP_TYPE_ENGINEER));
                        AcceptLog.Info($"SIEGE55 vacant device={device}/{deviceUid} removed={removed}/{oldUid}");
                    }
                    if (tick == 1500) Attack();
                    if (tick >= 1500)
                    {
                        ObserveShots();
                        CheckSiege(tick);
                    }
                    if (tick%400==0) AcceptLog.Info($"SIEGE55 status guild={r->r_EngineersGuildId} market={r->r_TradePostId} flag={r->N0000535B} idle={r->N00004FD5} gold={r->r_TotalGoodsGold} count={P.GetAIDefensivePositionCount(Defender,Post.Mangonel)}");
                    if (tick % 10 == 0) Observe(tick);
                    if (tick >= 4400 || (tick>=3000 && screened && retarget && peak==20 && crew==20 && replaced && moved && attack && ballista && mangonel && targets.Count>=2))
                    {
                        Runner.Require(screened && retarget && !fundedEarly && empty && peak==20 && replaced && moved && attack && ballista && mangonel &&
                            targets.Count>=2 && crew==20, "incomplete "+Status());
                        Done=true;
                        AcceptLog.Info("SIEGE55 PASS "+Status());
                    }
                }
                catch(Exception e) { Error=tick+" "+e; AcceptLog.Info("SIEGE55 FAIL "+Error); }
            }

            private readonly int[] px=new int[20], py=new int[20];

            private bool Free(int a,int b,int component)
            {
                if(!Map.IsTileInsideMapBounds(a,b)) return false;
                int tile=Map.GetTileId(a,b);
                return Map.GetTileBuildingId(tile)==0 && Map.IsTileWalkableAndUnoccupied(tile) &&
                    Map.GetTilePropertyFlag(tile)==TilePropertyFlag.IsLand &&
                    GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(tile)==component;
            }

            private int SpawnNear(int owner,int tx,int ty,Unit type)
            {
                int component=GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(Map.GetTileId(x-13,y));
                for(int d=0;d<=16;d++)
                for(int i=-d;i<=d;i++)
                for(int j=-d;j<=d;j++)
                    if(Math.Max(Math.Abs(i),Math.Abs(j))==d && Free(tx+i,ty+j,component))
                        return world.Spawn(owner,tx+i,ty+j,type);
                throw new StepFailure("no spawn "+tx+","+ty);
            }

            private void Prepare()
            {
                Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer && P.IsAIPlayer(Defender) &&
                    P.IsAIPlayer(Attacker) && !P.IsPlayerAlliedTo(Defender,Attacker),"two hostile AIs required");
                var runtime=GameSteps.FindType("BugfixesAndQoL.AiCastleLogistics");
                foreach (string key in new[]{"siegeReady","siegeActive","siegeAgreed","engineActive","engineAgreed"})
                    Runner.Require((bool)runtime.GetField(key,BindingFlags.Static|BindingFlags.NonPublic).GetValue(null),key);
                var door=P.GetPlayerKeepDoorPosition(Defender);
                var path=GamePathingManagerAPI.Instance;
                int land=path.GetPathComponentIdByTileId(Map.GetTileId(door.X,door.Y));
                for (int d=8;d<260 && x==0;d+=4)
                for (int i=-d;i<=d && x==0;i+=4)
                for (int j=-d;j<=d && x==0;j+=Math.Abs(i)==d?4:2*d)
                {
                    int tx=door.X+i,ty=door.Y+j;
                    if(!Free(tx-82,ty+4,land) || !Free(tx-13,ty,land) || !Free(tx,ty,land)) continue;
                    int count=0;
                    for(int col=0;col<7 && count<20;col++)
                    for(int row=-2;row<=5 && count<20;row++)
                    {
                        int bx=tx+8*col,by=ty+8*row;
                        if(!Free(bx,by,land)) continue;
                        int h=Map.GetTileHeight(Map.GetTileId(bx,by));
                        bool clear=true;
                        for(int a=-1;a<=6 && clear;a++)
                        for(int b=-1;b<=6 && clear;b++)
                            clear=Free(bx+a,by+b,land) && Map.GetTileHeight(Map.GetTileId(bx+a,by+b))==h;
                        if(!clear) continue;
                        px[count]=bx; py[count]=by; count++;
                    }
                    if(count==20 && px[0]==tx) { x=tx; y=ty; }
                }
                Runner.Require(x>0,"twenty connected footprints, land="+land);
                AcceptLog.Info($"SIEGE55 field={x},{y} component={land}");
                var range=GameBuildingManagerAPI.Instance.KeepProximityOverride;
                int saved=range.GetValue();
                try
                {
                    range.SetValue(Map.GetCurrentMapSize());
                    for (int i=0;i<20;i++)
                    {
                        int tx=px[i],ty=py[i];
                        int id=world.Place(tx,ty,eMappers.MAPPER_TOWER4);
                        roofs[i]=Map.GetTileId(tx+3,ty+3);
                        Runner.Require(Map.GetTileBuildingId(roofs[i])==id,"tower roof "+i);
                        if(i==6) Center=id;
                    }
                    world.AddFacility(eMappers.MAPPER_ENGINEERS_GUILD);
                    world.AddFacility(eMappers.MAPPER_TRADEPOST);
                }
                finally { range.SetValue(saved); }
            }

            private void Plan(GamePlayerResources* r)
            {
                if (r->r_EngineersGuildId==0) world.AddFacility(eMappers.MAPPER_ENGINEERS_GUILD);
                if (r->r_TradePostId==0) world.AddFacility(eMappers.MAPPER_TRADEPOST);
                AcceptLog.Info($"SIEGE55 guild={r->r_EngineersGuildId} trade={r->r_TradePostId} flag={r->N0000535B} pop={r->r_CurrentPopularity}");
                var aics=GameAIManagerAPI.Instance.GetAICArray();
                int index=(int)r->r_AILordMinusOne-1;
                Runner.Require((uint)index<aics.Length,"AIC");
                var profile=aics.GetValuePointer(index);
                profile->buy_defense_machines_delay=1;
                profile->buy_defense_machines_at=r->r_TotalGoodsGold==50000?0:200;
                foreach(var kind in new[]{Post.Mangonel,Post.Ballista})
                {
                    var slots=P.GetAIDefensivePositionTileIds(Defender,kind);
                    slots.Clear();
                    for(int i=r->r_TotalGoodsGold==0?5:0;i<10;i++) slots[i]=(uint)roofs[i+(kind==Post.Mangonel?0:10)];
                    Runner.Require(P.SetAIDefensivePositionCount(Defender,kind,10),"plan");
                }
            }

            private readonly Dictionary<int,int> jobs=new Dictionary<int,int>();
            private readonly List<int> engineers=new List<int>();

            private void AddCrew(int owner,int id,int person)
            {
                int group=(int)Groups.Create(owner);
                Runner.Require(Groups.AssignUnit(group,person),"crew");
                jobs.Add(group,id);
                engineers.Add(person);
            }

            private void Mount()
            {
                foreach(var job in jobs) Runner.Require(Groups.ManSiegeEquipment(job.Key,job.Value),"mount "+job.Value);
                jobs.Clear();
            }

            private void SupplyRoofs()
            {
                int id=0;
                foreach(ref var u in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                {
                    id++;
                    if(u.r_ControllableForPlayerId!=Defender || !UnitAccess.IsReallyAlive(in u) ||
                        (u.r_UnitChimp!=Unit.CHIMP_TYPE_MANGONEL && u.r_UnitChimp!=Unit.CHIMP_TYPE_BALLISTA)) continue;
                    int tx=u.r_CurrentTilePositionX,ty=u.r_CurrentTilePositionY;
                    for(int j=0;j<2;j++)
                        AddCrew(Defender,id,world.Spawn(Defender,tx-1,ty-j,Unit.CHIMP_TYPE_ENGINEER));
                }
            }

            private void Attack()
            {
                for (int i=0;i<3;i++)
                {
                    int tx=x-82,ty=y+4+i*6;
                    int id=guns[i]=SpawnNear(Attacker,tx,ty,Unit.CHIMP_TYPE_CATAPULT);
                    Runner.Require(UnitAccess.TryGetById(id,out GameUnit* gun,out _),"catapult");
                    gunIds[i]=gun->r_GlobalId;
                    gun->r_AITribeRole=21; // Native harassment engine
                    gun->r_StoneAmmoLeft=20;
                    for(int j=0;j<2;j++) AddCrew(Attacker,id,SpawnNear(Attacker,tx-2,ty+j,Unit.CHIMP_TYPE_ENGINEER));
                }
                for(int i=0;i<2;i++)
                {
                    for(int j=0;j<4;j++) guards[i*4+j]=SpawnNear(Attacker,x-93+j,y+3+i*8,
                        i==0?Unit.CHIMP_TYPE_SPEARMAN:Unit.CHIMP_TYPE_ARCHER);
                }
                for(int i=0;i<60;i++) SpawnNear(Attacker,x-13+i%6,y+i/6,Unit.CHIMP_TYPE_KNIGHT);
            }

            private readonly int[] guards=new int[8];
            private int lostRoof, affected;
            private bool retarget, screened;
            private void Reserves()
            {
                for(int i=0;i<2;i++)
                {
                    int group=escorts[i]=(int)Groups.Create(Attacker);
                    var role=i==0 ? AITribeStorageRole16.SiegeReserve0 : AITribeStorageRole16.SiegeReserve1;
                    Runner.Require(Groups.SetAITribeStorageRole(Attacker,role,group),"reserve");
                    for(int j=0;j<4;j++) Runner.Require(Groups.AssignUnit(group,guards[i*4+j]),"guard");
                }
            }

            private void CheckSiege(int tick)
            {
                if(tick==1615) Reserves();
                if(tick<1615) return;
                if(UnitAccess.TryGetById(guards[0],out GameUnit* front,out _) &&
                    UnitAccess.TryGetById(guards[4],out GameUnit* rear,out _) &&
                    UnitAccess.TryGetById(guns[0],out GameUnit* anchor,out _) && anchor->r_GlobalId==gunIds[0])
                {
                    int at=anchor->r_CurrentTilePositionX;
                    int a=front->r_CurrentTilePositionX-at,b=rear->r_CurrentTilePositionX-at;
                    if(!screened && a>0 && a<=9 && b<0 && b>=-9 && front->r_TribeId==escorts[0] && rear->r_TribeId==escorts[1])
                    {
                        screened=true;
                        AcceptLog.Info($"SIEGE55 screen t={tick} front={a} rear={b} gun={at}");
                    }
                    if(tick==1616 || tick==1650 || tick%400==0)
                        AcceptLog.Info($"SIEGE55 positions t={tick} front={a}/{front->r_TribeId}/{escorts[0]} rear={b}/{rear->r_TribeId}/{escorts[1]} gun={at}");
                }
                if(tick<2400 || retarget) return;
                for(int i=0;i<guns.Length;i++)
                {
                    if(!UnitAccess.TryGetById(guns[i],out GameUnit* gun,out _) || gun->r_GlobalId!=gunIds[i]) continue;
                    int tile=(int)gun->N000000CA; // Native siege aim cache, negative while waiting
                    if(tile<=0 || !Map.IsValidTileId(tile)) continue;
                    int roof=Map.GetTileBuildingId(tile);
                    if(roof<=0 || !BuildingAccess.TryGetById(roof,out GameBuilding* tower,out _) ||
                        tower->r_PlayerIdOwner!=Defender || tower->r_BuildingType!=eStructs.STRUCT_TOWER4 || tower->r_CurrentHealth<=0) continue;
                    if(lostRoof==0)
                    {
                        if(roof==Center || !UnitAccess.TryGetById(device,out GameUnit* engine,out _) ||
                            Map.GetTileBuildingId(Map.GetTileId(engine->r_CurrentTilePositionX,engine->r_CurrentTilePositionY))==roof) continue;
                        lostRoof=roof;
                        affected=guns[i];
                        GameBuildingManagerAPI.Instance.Damage(roof,checked((short)(tower->r_CurrentHealth+1)),Attacker);
                        AcceptLog.Info($"SIEGE55 drop t={tick} gun={affected} roof={lostRoof}");
                    }
                    else if(guns[i]==affected && roof!=lostRoof &&
                        (!BuildingAccess.TryGetById(lostRoof,out GameBuilding* old,out _) ||
                            old->r_BuildingType!=eStructs.STRUCT_TOWER4 || old->r_CurrentHealth<=0))
                    {
                        retarget=true;
                        AcceptLog.Info($"SIEGE55 retarget t={tick} gun={affected} roof={roof}");
                        return;
                    }
                }
            }

            private void ObserveShots()
            {
                foreach(ref var p in GameProjectileManagerAPI.Instance.GetProjectilesAsSpan())
                {
                    if (p.r_AliveState!=AliveState.IsAlive || p.r_SourceUnitId==0 ||
                        !UnitAccess.TryGetById(p.r_SourceUnitId,out GameUnit* u,out _)) continue;
                    int index=Array.IndexOf(guns,(int)p.r_SourceUnitId);
                    bool gun=index>=0 && gunIds[index]==u->r_GlobalId && u->r_UnitChimp==Unit.CHIMP_TYPE_CATAPULT;
                    if(!gun && (u->r_ControllableForPlayerId!=Defender ||
                        (u->r_UnitChimp!=Unit.CHIMP_TYPE_BALLISTA && u->r_UnitChimp!=Unit.CHIMP_TYPE_MANGONEL))) continue;
                    int tx=p.r_TargetWorldTileX/8,ty=p.r_TargetWorldTileY/8;
                    if(!Map.IsTileInsideMapBounds(tx,ty)) continue;
                    int roof=Map.GetTileBuildingId(Map.GetTileId(tx,ty));
                    if(gun && roof>0 && BuildingAccess.TryGetById(roof,out GameBuilding* b,out _) &&
                        b->r_PlayerIdOwner==Defender && b->r_BuildingType==eStructs.STRUCT_TOWER4) { attack=true; targets.Add(roof); }
                    if(!gun && tx<x)
                    {
                        if(u->r_UnitChimp==Unit.CHIMP_TYPE_BALLISTA) ballista=true;
                        else mangonel=true;
                    }
                    if(shots.Add(p.r_SourceUnitId))
                        AcceptLog.Info($"SIEGE55 shot={u->r_UnitChimp}/{p.r_SourceUnitId} at={tx},{ty} roof={roof}");
                }
            }

            private string Status() => $"screen={screened} retarget={retarget} peak={peak} crew={crew} loss={loss} replacement={replaced} move={moved} attack={attack} targets={targets.Count} ballista={ballista} mangonel={mangonel}";

            private void Observe(int tick)
            {
                if(tick==1320 || tick==1520 || tick==1600 || tick==1800 || tick==3300)
                    foreach(int e in engineers)
                        if((e==engineers[0] || e==engineers[engineers.Count-1]) && UnitAccess.TryGetById(e,out GameUnit* person,out _))
                            AcceptLog.Info($"SIEGE55 e={e} t={tick} alive={person->r_AliveState} xy={person->r_CurrentTilePositionX},{person->r_CurrentTilePositionY} tribe={person->r_TribeId} state={person->r_AIState} obj={person->r_AIObjectiveState} cmd={person->r_AI_LastIssuedTribeCommand}");
                if(tick>1615 && tick%200==0)
                {
                    foreach(int group in escorts)
                        if(Groups.TryGetTribeById(group,out GameTribe* team) &&
                            UnitAccess.TryGetById(team->r_LeaderUnitId,out GameUnit* lead,out _))
                            AcceptLog.Info($"SIEGE55 guard={group} t={tick} x={lead->r_CurrentTilePositionX-x} target={lead->r_TargetTilePositionX-x} role={lead->r_UnitChimp} following={team->r_FollowTargetTribeId} attacking={team->r_AttackTargetUnitId} path={lead->r_PathPlanStateBitFlags} stored={Groups.TryResolveAITribeStorageRole(Attacker,group==escorts[0]?AITribeStorageRole16.SiegeReserve0:AITribeStorageRole16.SiegeReserve1,out GameTribe* current) && current==team}");
                    foreach(int key in engineers)
                        if(key>=engineers[engineers.Count-4] && UnitAccess.TryGetById(key,out GameUnit* local,out _))
                            AcceptLog.Info($"SIEGE55 spare={key} t={tick} state={local->r_AIState} tribe={local->r_TribeId} role={local->r_AITribeRole} obj={local->r_AIObjectiveState} busy={local->N00006BC0} cmd={local->r_AI_LastIssuedTribeCommand} roof={Map.GetTileBuildingId(Map.GetTileId(local->r_CurrentTilePositionX,local->r_CurrentTilePositionY))}");
                }
                occupied.Clear();
                int n=0,id=0;
                foreach(ref var u in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                {
                    id++;
                    if(!UnitAccess.IsReallyAlive(in u)) continue;
                    int index=Array.IndexOf(guns,id);
                    if(u.r_ControllableForPlayerId==Attacker && index>=0 && gunIds[index]==u.r_GlobalId)
                    {
                        if(u.r_CurrentTilePositionX>x-76) moved=true;
                        if(tick%400==0) AcceptLog.Info($"SIEGE55 gun={id} x={u.r_CurrentTilePositionX-x} state={u.r_AIState} man={u.r_IsMannedByEngineer} role={u.r_AITribeRole} ammo={u.r_StoneAmmoLeft}");
                    }
                    if(u.r_ControllableForPlayerId!=Defender || (u.r_UnitChimp!=Unit.CHIMP_TYPE_MANGONEL &&
                        u.r_UnitChimp!=Unit.CHIMP_TYPE_BALLISTA)) continue;
                    int roof=Map.GetTileBuildingId(Map.GetTileId(u.r_CurrentTilePositionX,u.r_CurrentTilePositionY));
                    int start=u.r_UnitChimp==Unit.CHIMP_TYPE_MANGONEL?0:10,slot=-1;
                    for(int i=start;i<start+10;i++) if(roof>0 && Map.GetTileBuildingId(roofs[i])==roof) slot=i;
                    if(lostRoof!=0 && roof==lostRoof) continue;
                    Runner.Require(slot>=0 && occupied.Add(roof),"wrong or duplicate roof "+roof);
                    if(tick<=800 && !fundedEarly) { fundedEarly=true; AcceptLog.Info($"SIEGE55 early slot={slot} t={tick}"); }
                    if(tick%800==0 && slot%5==0) AcceptLog.Info($"SIEGE55 roof={slot} id={id} state={u.r_AIState} man={u.r_IsMannedByEngineer} crew={u.r_AssignedEngineer1}/{u.r_AssignedEngineer2}");
                    if(id==device && tick%200==0) AcceptLog.Info($"SIEGE55 replacement t={tick} id={id}/{u.r_GlobalId} man={u.r_IsMannedByEngineer} crew={u.r_AssignedEngineer1}/{u.r_AssignedEngineer2}");
                    if(u.r_IsMannedByEngineer!=2) { if(tick<1100) empty=true; continue; }
                    n++;
                    if(slot%10<5 || u.r_AssignedEngineer1==0) continue;
                    if(loss==0 && tick>=1650 && n>0 && crew==20)
                    {
                        device=id; deviceUid=u.r_GlobalId;
                        removed=u.r_AssignedEngineer1; oldUid=u.r_AssignedEngineer1GlobalId;
                        Runner.Require(UnitAccess.TryGetById(removed,out GameUnit* e,out _) && e->r_GlobalId==oldUid &&
                            e->r_UnitChimp==Unit.CHIMP_TYPE_ENGINEER,"crew identity");
                        loss=tick;
                        int dismount=(int)Groups.Create(Defender);
                        Runner.Require(Groups.AssignUnit(dismount,device) && Groups.DissolveSiegeEquipment(dismount,device),"dismount");
                    }
                    else if(id==device && u.r_GlobalId==deviceUid && tick>loss &&
                        u.r_AssignedEngineer1GlobalId!=oldUid && u.r_AssignedEngineer2GlobalId!=oldUid &&
                        UnitAccess.TryGetById(u.r_AssignedEngineer1,out GameUnit* fresh,out _) &&
                        fresh->r_GlobalId==u.r_AssignedEngineer1GlobalId && fresh->r_UnitChimp==Unit.CHIMP_TYPE_ENGINEER)
                        replaced=true;
                }
                peak=Math.Max(peak,occupied.Count);
                crew=Math.Max(crew,n);
                if(previous!=occupied.Count || tick%200==0) AcceptLog.Info($"SIEGE55 t={tick} live={occupied.Count} manned={n} "+Status());
                previous=occupied.Count;
            }
        }
    }
}
