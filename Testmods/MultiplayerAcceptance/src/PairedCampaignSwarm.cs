using APIShared;
using APIShared.Pathfinding;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Role = SHCDESE.Interop.Enums.AITribeStorageRole16;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private sealed unsafe partial class CampaignProbe
        {
            private bool LossScenario => Mode=="loss" || Mode=="wave";
            private bool Dual => Mode=="duo" || LossScenario || Mode=="queue";
            private bool SwarmScenario => Mode=="swarm" || Mode=="heavy" || Dual;
            internal bool LadderScenario => Mode=="ladder" || SwarmScenario;
            private int second, spareFoot, spareCrest, lost, fallen, dead, overlap;
            private uint secondUid;
            private eChimps Fighter(int index) =>
                Mode=="heavy" && index==3 ? eChimps.CHIMP_TYPE_SWORDSMAN :
                Mode!="swarm" && index%2==1 ? eChimps.CHIMP_TYPE_SPEARMAN : eChimps.CHIMP_TYPE_MACEMAN;
            private readonly int[] attackers=new int[4];
            private readonly uint[] identities=new uint[4];
            private int entered,finished,peak,ready;

            private const int AllFighters=(1<<4)-1;
            private int onSpare;

            private void WatchFall(int tick,int i,int bit)
            {
                if ((dead&bit)!=0) return;
                Runner.Require(tick<lost+600,"fall timeout");
                bool same=UnitAccess.TryGetById(attackers[i],out GameUnit* m,out _) && m->r_GlobalId==identities[i];
                if (same && (m->r_AIState==0x70 || m->r_AIState==0x72) && (fallen&bit)==0)
                {
                    fallen|=bit;
                    AcceptLog.Info($"CAMPAIGN fall t={tick} uid={identities[i]} state={m->r_AIState}");
                }
                if (!same || m->r_AIState==0x6E || m->r_AliveState!=AliveState.IsAlive)
                {
                    Runner.Require((fallen&bit)!=0,"no fall observed");
                    dead|=bit;
                    AcceptLog.Info($"CAMPAIGN dead t={tick} uid={identities[i]}");
                }
            }

            private void WatchSwarm(int tick,GamePlayerResources* a)
            {
                if (Done) return;
                if (relay!=null) { ObserveRelay(tick,a); return; }
                Runner.Require(a->r_SiegeAttackTargetPlayerId==D && a->r_AISiegeState>=5 &&
                    a->r_AISiegeState<=6 && ring.TrueForAll(Wall),"lost assault or closed ring");
                LadderGeometry access;
                if (lost!=0)
                    Runner.Require(LadderGeometry.TryReadInstalled(second,secondUid,out access) &&
                        access.Foot==spareFoot && access.Crest==spareCrest,"lost surviving ladder");
                else Runner.Require(LadderGeometry.TryReadInstalled(carrier,carrierUid,out access) &&
                    access.Foot==foot && access.Crest==actualCrest,"lost ladder");
                if (ready==0)
                {
                    if (tick<retryTick+215) return;
                    if (Dual && lost==0)
                    {
                        if (!LadderGeometry.TryReadInstalled(second,secondUid,out var other))
                        {
                            Runner.Require(tick<retryTick+600,"second ladder missing");
                            return;
                        }
                        Runner.Require(other.Owner==A && other.FootComponent==access.FootComponent &&
                            other.CrestComponent==access.CrestComponent && other.Foot!=foot &&
                            other.Crest!=actualCrest && Wall(other.Crest) && other.FootPosition.Y==y+r+1,"not competing");
                        AcceptLog.Info($"CAMPAIGN choices first={carrier}/{foot}/{actualCrest} second={second}/{other.Foot}/{other.Crest}");
                        // Approach from beyond the second ladder, forcing a choice against enumeration order.
                        (carrier,second)=(second,carrier);
                        (carrierUid,secondUid)=(secondUid,carrierUid);
                        spareFoot=foot;
                        spareCrest=actualCrest;
                        access=other;
                        foot=access.Foot;
                        actualCrest=access.Crest;
                    }
                    var door=P.GetPlayerKeepDoorPosition(D);
                    var path=SHCDESE.API.GamePathingManagerAPI.Instance;
                    int inside=path.GetPathComponentId(door.X,door.Y);
                    AcceptLog.Info($"CAMPAIGN approach t={tick} outside={access.FootComponent} wall={access.CrestComponent} inside={inside}");
                    Runner.Require(!Connected() && path.ArePathComponentsConnected(A,access.CrestComponent,inside),"no inner stairs");
                    if (Mode=="queue") { StartRelay(tick,108); return; }
                    ready=retryTick+255;
                    while (ready<tick+40) ready+=256; // Let newly created soldiers enter live simulation before assigning a role.
                    for (int i=0;i<attackers.Length;i++)
                    {
                        int tx=x-6+i, ty=y+r+10;
                        if (Dual)
                        {
                            int sign=access.FootPosition.X>Map.GetTileXFromTileIdAndY(spareFoot,y+r+1) ? 1 : -1;
                            tx=access.FootPosition.X+sign*(5+i);
                            ty=y+r+5;
                        }
                        Runner.Require(Map.IsTileWalkableAndUnoccupied(Map.GetTileId(tx,ty)),"storm start");
                        int id=attackers[i]=world.Spawn(A,tx,ty,Fighter(i));
                        Runner.Require(UnitAccess.TryGetById(id,out GameUnit* m,out _),"missing fighter");
                        identities[i]=m->r_GlobalId;
                    }
                    return;
                }
                if (tick<ready) return;
                // The test assigns the idle soldiers to a vacant role, then only observes.
                if (tick==ready)
                {
                    const Role role=Role.SiegeStorm2;
                    Assign(attackers[0],role);
                    Runner.Require(Groups.TryGetAITribeStorageRole(A,role,out ushort group,out _),"storm role");
                    for(int i=1;i<attackers.Length;i++)
                        Runner.Require(Groups.AssignUnit(group,attackers[i]),"storm member");
                    if (Mode=="wave") { waveGroup=group; waveSerial=ReadGroupSerial(group); }
                    AcceptLog.Info($"CAMPAIGN ready t={tick} role={role} group={group}");
                }
                int active=0, wallHits=0;
                if (Dual && lost==0) Runner.Require(LadderGeometry.TryReadInstalled(second,secondUid,out var spare) &&
                    spare.Foot==spareFoot && spare.Crest==spareCrest,"lost alternate");
                for(int i=0;i<attackers.Length;i++)
                {
                    int bit=1<<i;
                    if (lost!=0 && (onSpare&bit)==0) { WatchFall(tick,i,bit); continue; }
                    Runner.Require(UnitAccess.TryGetById(attackers[i],out GameUnit* m,out _) &&
                        m->r_GlobalId==identities[i] && UnitAccess.IsReallyAlive(in *m) &&
                        m->r_ControllableForPlayerId==A && m->r_UnitChimp==Fighter(i),"lost fighter");
                    int tile=Map.GetTileId(m->r_CurrentTilePositionX,m->r_CurrentTilePositionY);
                    if (tick==ready)
                        Runner.Require(m->r_CurrentTilePositionY>y+r && m->r_AIState<=2 &&
                            (m->r_PathPlanStateBitFlags&2)==0,"fighter not idle outside");
                    if ((tick-ready)%200==0 || tick==ready+1) Describe(attackers[i],"fighter"+i);
                    if (tick==ready)
                    {
                        bool permitted=access.TryGetLeg(A,identities[i],Fighter(i),access.FootComponent,access.CrestComponent,out _,out _);
                        AcceptLog.Info($"CAMPAIGN member uid={identities[i]} kind={Fighter(i)} permitted={permitted}");
                        Runner.Require(permitted==(Mode!="heavy" || i!=3),"unexpected permission");
                    }
                    if (m->r_AIState==0x6B && m->r_CurrentTilePositionY==y+r+1) wallHits++;
                    if (m->r_AIState==0x68 && m->r_InterestingTodo1==(ushort)PathConnectionClass.LadderClimb)
                    {
                        active++;
                        if ((entered&bit)!=0) continue;
                        if (Dual && tile==spareFoot) onSpare|=bit;
                        else Runner.Require(tile==foot,"unrelated ladder");
                        entered|=bit;
                        AcceptLog.Info($"CAMPAIGN up t={tick} uid={identities[i]} tile={tile}");
                    }
                    else if ((entered&bit)!=0 && (finished&bit)==0 && tile==((onSpare&bit)!=0 ? spareCrest : actualCrest))
                    {
                        Runner.Require(SHCDESE.API.GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(tile)==access.CrestComponent,"wrong exit");
                        finished|=bit;
                        AcceptLog.Info($"CAMPAIGN crest t={tick} uid={identities[i]} tile={tile}");
                    }
                }
                if (active>peak)
                {
                    peak=active;
                    AcceptLog.Info($"CAMPAIGN simultaneous t={tick} count={peak}");
                }
                if (Mode=="heavy")
                {
                    Runner.Require(entered==0,"split mixed group");
                    if (wallHits==attackers.Length && tick>=ready+250)
                    {
                        Done=true;
                        arrived=tick;
                        AcceptLog.Info($"CAMPAIGN PASS t={tick} wall={wallHits} climbs={entered}");
                    }
                }
                if (LossScenario && lost==0 && active==attackers.Length)
                {
                    if (overlap==0) overlap=tick;
                    if (tick-overlap>=80)
                    {
                        Runner.Require(onSpare!=0 && onSpare!=AllFighters,"no simultaneous competition");
                        lost=tick;
                        AcceptLog.Info($"CAMPAIGN remove t={tick} carrier={carrierUid} active={active}");
                        SHCDESE.API.GameUnitManagerAPI.Instance.KillUnit(carrier);
                        return;
                    }
                }
                if ((finished|dead)==AllFighters)
                {
                    Runner.Require(peak==attackers.Length,"not all climbing together");
                    if (Dual) Runner.Require(onSpare!=0 && onSpare!=AllFighters,"one ladder unused");
                    if (LossScenario) Runner.Require(lost!=0 && fallen==dead && finished==onSpare &&
                        !LadderGeometry.TryReadInstalled(carrier,carrierUid,out _),"loss mismatch");
                    if (Mode=="wave") { StartRelay(tick,4); return; }
                    if (arrived==0) arrived=tick;
                    if (tick<arrived+180) return;
                    for (int j=0;j<attackers.Length;j++) if ((finished&(1<<j))!=0) Describe(attackers[j],"after"+j);
                    Done=true;
                    AcceptLog.Info($"CAMPAIGN PASS t={tick} peak={peak} arrivedMask={finished} deadMask={dead} alternateMask={onSpare}");
                }
                Runner.Require(tick<ready+1800,"no autonomous ascent");
            }
        }
    }
}
