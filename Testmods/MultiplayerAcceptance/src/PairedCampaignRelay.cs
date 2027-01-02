using System;
using System.Collections;
using System.Reflection;
using APIShared;
using APIShared.Pathfinding;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Role = SHCDESE.Interop.Enums.AITribeStorageRole16;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private sealed unsafe partial class CampaignProbe
        {
            private sealed class Soldier
            {
                internal int Id;
                internal uint Uid;
                internal bool Waiting, Replanned, Climbing, Across;
            }

            private Soldier[] relay;
            private int relayReady, waveGroup, expected;
            private uint waveSerial;

            private static uint ReadGroupSerial(int group)
            {
                Runner.Require(Groups.TryGetAITribeStorageRole(A,Role.SiegeStorm2,out ushort id,out uint serial)
                    && group==id,"unexpected wave role");
                return serial;
            }

            // Read only from the synchronized callback. A pending route by itself
            // does not prove that the actor queued behind a full ladder.
            private static object Field(object obj,string name)
            {
                var field=obj.GetType().GetField(name,BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public);
                Runner.Require(field!=null,"missing Pathfinding field "+name);
                return field.GetValue(obj);
            }

            private static IDictionary Approaches()
            {
                var type=GameSteps.FindType("Pathfinding.UnitCommands.SlotlessLadderCandidate");
                var runtime=type?.GetProperty("Runtime",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)?.GetValue(null);
                Runner.Require(runtime!=null,"slotless runtime");
                return (IDictionary)Field(Field(runtime,"current"),"Actors");
            }

            private static uint Route(Soldier s,IDictionary actors,out bool waiting)
            {
                waiting=false;
                object route=actors[s.Id];
                if (route==null) return 0;
                Runner.Require((uint)Field(route,"ActorGlobalId")==s.Uid,"stale path");
                waiting=Field(route,"WaitingNode")!=null && !(bool)Field(route,"Reserved") && !(bool)Field(route,"Climbing");
                return (uint)Field(Field(route,"Ladder"),"GlobalId");
            }

            private void StartRelay(int tick,int count)
            {
                relay=new Soldier[count];
                relayReady=retryTick+255;
                // The AI refreshes orders at xx26. Keep this outside the 40-tick
                // spawn interval or the fresh soldiers may already be marching.
                while (relayReady<tick+40 || (relayReady+100-26)%100<40) relayReady+=256;
                AcceptLog.Info($"CAMPAIGN stage t={tick} count={count} ready={relayReady} old={carrierUid} spare={secondUid}");
                if (tick==relayReady-40) SpawnRelay();
            }

            private void SpawnRelay()
            {
                int n=0;
                for (int dy=Mode=="wave" ? 10 : 7;dy<=23 && n<relay.Length;dy++)
                for (int dx=Mode=="wave" ? -1 : -7;dx<=7 && n<relay.Length;dx++)
                {
                    int tx=x-5+dx,ty=y+r+dy;
                    if (!Map.IsTileWalkableAndUnoccupied(Map.GetTileId(tx,ty))) continue;
                    int id=world.Spawn(A,tx,ty,eChimps.CHIMP_TYPE_MACEMAN);
                    Runner.Require(UnitAccess.TryGetById(id,out GameUnit* m,out _),"reinforcement");
                    relay[n++]=new Soldier { Id=id, Uid=m->r_GlobalId };
                }
                Runner.Require(n==relay.Length,"not enough ground");
            }

            private void AssignRelay(int tick)
            {
                const Role role=Role.SiegeStorm2;
                if (Mode=="wave" && Groups.TryResolveAITribeStorageRole(A,role,out GameTribe* old))
                {
                    Runner.Require(ReadGroupSerial(waveGroup)==waveSerial && old->r_GlobalId==waveSerial &&
                        Groups.ClearAITribeStorageRole(A,role),"cannot release original test role");
                }
                Assign(relay[0].Id,role);
                Runner.Require(Groups.TryGetAITribeStorageRole(A,role,out ushort group,out uint serial) &&
                    (Mode!="wave" || serial!=waveSerial),"new wave identity");
                for (int i=1;i<relay.Length;i++)
                    Runner.Require(Groups.AssignUnit(group,relay[i].Id),"wave member "+i);
                AcceptLog.Info($"CAMPAIGN wave t={tick} group={group}/{serial} first={relay[0].Uid} last={relay[relay.Length-1].Uid}");
            }

            private void ObserveRelay(int tick,GamePlayerResources* a)
            {
                Runner.Require(tick<relayReady+3200,"relay timeout");
                Runner.Require(LadderGeometry.TryReadInstalled(second,secondUid,out var spare) &&
                    spare.Foot==spareFoot && spare.Crest==spareCrest,"lost remaining ladder");
                if (tick==relayReady-40) SpawnRelay();
                if (tick<relayReady) return;
                if (tick==relayReady)
                {
                    Runner.Require(a->r_SiegeAttackTargetPlayerId==D && a->r_AISiegeState>=5 &&
                        a->r_AISiegeState<=6 && ring.TrueForAll(Wall) && !Connected(),"not closed at wave start");
                    AssignRelay(tick);
                }
                bool probe=Mode=="queue";
                var actors=Approaches();
                int queued=0, other=0, reserved=0, redirected=0, ascended=0, crossed=0;
                foreach (var s in relay)
                {
                    if (lost!=0 && probe && !s.Waiting) continue;
                    Runner.Require(UnitAccess.TryGetById(s.Id,out GameUnit* m,out _) && m->r_GlobalId==s.Uid &&
                        m->r_ControllableForPlayerId==A && UnitAccess.IsReallyAlive(in *m),"lost tracked unit "+s.Uid);
                    if (tick==relayReady)
                        Runner.Require(m->r_AIState<=2 && m->r_CurrentTilePositionY>y+r &&
                            (m->r_PathPlanStateBitFlags&2)==0,$"wave not idle {s.Uid} state={m->r_AIState} path={m->r_PathPlanStateBitFlags}");
                    bool climbing=m->r_AIState==0x68 && m->r_InterestingTodo1==(ushort)PathConnectionClass.LadderClimb;
                    uint route=Route(s,actors,out bool waiting);
                    if (lost==0)
                    {
                        Runner.Require(!climbing,"queue not filled before entry");
                        s.Waiting=waiting && route==carrierUid;
                        if (s.Waiting) queued++;
                        if (waiting && route==secondUid) other++;
                        if (!waiting && route!=0) reserved++;
                        continue;
                    }
                    if (route==secondUid && !s.Replanned)
                    {
                        s.Replanned=true;
                        AcceptLog.Info($"CAMPAIGN remaining t={tick} uid={s.Uid} waiting={waiting}");
                    }
                    if (s.Replanned) redirected++;
                    int tile=Map.GetTileId(m->r_CurrentTilePositionX,m->r_CurrentTilePositionY);
                    if (climbing && !s.Climbing)
                    {
                        Runner.Require(s.Replanned && tile==spareFoot,"wrong relay entry");
                        s.Climbing=true;
                        AcceptLog.Info($"CAMPAIGN relay-up t={tick} uid={s.Uid} foot={tile}");
                    }
                    if (s.Climbing) ascended++;
                    if (s.Climbing && !climbing && tile==spareCrest && !s.Across)
                    {
                        s.Across=true;
                        AcceptLog.Info($"CAMPAIGN relay-exit t={tick} uid={s.Uid} crest={tile}");
                    }
                    if (s.Across) crossed++;
                }
                if (lost==0)
                {
                    if (tick==relayReady+1 || queued>0)
                        AcceptLog.Info($"CAMPAIGN capacity t={tick} reserved={reserved} queued={queued} other={other}");
                    if (queued<2 || other<1) return;
                    Runner.Require(LadderGeometry.TryReadInstalled(carrier,carrierUid,out var original) &&
                        original.Foot==foot,"missing loaded ladder");
                    expected=queued;
                    lost=tick;
                    foreach (var s in relay) if (s.Waiting) AcceptLog.Info($"CAMPAIGN waiting t={tick} uid={s.Uid} ladder={carrierUid}");
                    GameUnitManagerAPI.Instance.KillUnit(carrier);
                    return;
                }
                if (!probe) expected=relay.Length;
                if ((tick-relayReady)%200==0)
                    AcceptLog.Info($"CAMPAIGN progress t={tick} changed={redirected} up={ascended} across={crossed} phase={a->r_AISiegeState}");
                if (crossed!=expected) return;
                Runner.Require(expected>0 && !LadderGeometry.TryReadInstalled(carrier,carrierUid,out _),"lost ladder returned");
                if (arrived==0) arrived=tick;
                if (tick<arrived+40) return;
                Done=true;
                AcceptLog.Info($"CAMPAIGN PASS t={tick} mode={Mode} crossed={crossed}");
            }
        }
    }
}
