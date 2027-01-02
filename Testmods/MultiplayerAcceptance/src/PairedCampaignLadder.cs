using System;
using APIShared;
using APIShared.Pathfinding;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Role = SHCDESE.Interop.Enums.AITribeStorageRole16;
using Unit = SHCDESE.Interop.eChimps;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private sealed unsafe partial class CampaignProbe
        {
            internal bool Mounted => installed != 0;
            internal void ShowLadder() => P.SetScreenCenterToTilePosition(new System.Numerics.Vector2(x-4,y+r));
            private int carrier, ladderGroup, retryTick, accepted, crest, installed, killed, nextTarget, stable;
            private uint carrierUid, climberUid;
            private int actualCrest, foot, climber;
            private bool route;
            private int sent, ascent, arrived;
            internal bool Arrived => arrived!=0;

            private void CheckClimb(int tick)
            {
                const int climbState=0x68; // Native ladder state, also checked by PathfindingAcceptance.
                Runner.Require(UnitAccess.TryGetById(climber,out GameUnit* m,out _) &&
                    m->r_GlobalId==climberUid && m->r_ControllableForPlayerId==A &&
                    m->r_UnitChimp==Unit.CHIMP_TYPE_MACEMAN && UnitAccess.IsReallyAlive(in *m),"lost climber");
                Runner.Require(LadderGeometry.TryReadInstalled(carrier,carrierUid,out var access) &&
                    access.Foot==foot && access.Crest==actualCrest && Wall(actualCrest),"lost ladder");
                var paths=GamePathingManagerAPI.Instance;
                int mx=m->r_CurrentTilePositionX, my=m->r_CurrentTilePositionY;
                int tile=Map.GetTileId(mx,my);
                bool climbing=m->r_AIState==climbState && m->r_InterestingTodo1==(ushort)PathConnectionClass.LadderClimb;
                if (sent==0)
                {
                    if (tick<installed+100) return;
                    Runner.Require(route && paths.GetPathComponentId(mx,my)==access.FootComponent &&
                        my>y+r && ring.TrueForAll(Wall),"start outside closed wall");
                    int group=(int)Groups.Create(A);
                    Runner.Require(group>0 && Groups.AssignUnit(group,climber),"climber group");
                    var target=access.CrestPosition;
                    bool connected=paths.ArePathComponentsConnected(A,access.FootComponent,access.CrestComponent,PathConnectionQueryMode.IncludeAll);
                    AcceptLog.Info($"CAMPAIGN move t={tick} actor={climberUid} group={group} start={tile} goal={actualCrest} all={connected}");
                    Runner.Require(Groups.IssueMoveHereCommand(group,target.X,target.Y),"climb dispatch");
                    sent=tick;
                    return;
                }
                if (climbing && ascent==0)
                {
                    Runner.Require(tile==foot,"climbing at another foot");
                    ascent=tick;
                    AcceptLog.Info($"CAMPAIGN climbing t={tick} actor={climberUid} foot={tile} record={m->r_SelectedConnectionRecordId}");
                }
                if (!climbing && tile==actualCrest && paths.GetPathComponentId(mx,my)==access.CrestComponent)
                {
                    Runner.Require(ascent>sent && tick>ascent,"no climb observed");
                    arrived=tick;
                    AcceptLog.Info($"CAMPAIGN on-wall t={tick} actor={climberUid} tile={tile} state={m->r_AIState}");
                    return;
                }
                if ((tick-sent)%100==0) Describe(climber,"climber");
                Runner.Require(tick<sent+1200,"no physical climb");
            }
            private int originalLord;
            private uint originalLordUid;
            private static GameTribeManagerAPI Groups => GameTribeManagerAPI.Instance;

            // Observe only the production pass (priority 450). The initial command and
            // interruption happen earlier, outside this observation window.
            internal void BeforeLadder(int tick)
            {
                if (Done || Error!=null || retryTick==0 || tick!=retryTick) return;
                try
                {
                    Runner.Require(P.TryGetPlayerResourcesById(A,out GamePlayerResources* a) &&
                        a->r_SiegeAttackTargetPlayerId==D && a->r_AISiegeState==2,"missing expedition");
                    Describe(carrier,"before-retry");
                    Runner.Require(UnitAccess.TryGetById(carrier,out GameUnit* u,out _) && u->r_GlobalId==carrierUid &&
                        u->r_TribeId==ladderGroup && u->r_AIState<=2 && (u->r_PathPlanStateBitFlags&2)==0,"carrier not idle");
                    Runner.Require(!Connected() && ring.TrueForAll(Wall),"premature opening");
                    a->r_AISiegeState=5;
                    AcceptLog.Info($"CAMPAIGN idle t={tick} state={u->r_AIState} group={ladderGroup}");
                    monitor=TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(e=>
                    {
                        if (e.Phase!=EventHookPhase.Post || e.TribeId!=ladderGroup ||
                            e.AICommand!=TribeAICommand.AttachLadderToWall || e.ReturnValue!=1) return;
                        accepted++;
                        crest=e.TargetValue1;
                    });
                }
                catch(Exception e) { Error=tick+" "+e; AcceptLog.Info("CAMPAIGN FAIL "+Error); }
            }

            private static bool Marching(int id) =>
                UnitAccess.TryGetById(id,out GameUnit* unit,out _) && (unit->r_PathPlanStateBitFlags&2)!=0;

            private void LadderAndSuccession(int tick,GamePlayerResources* a,GamePlayerResources* d)
            {
                if (retryTick==0)
                {
                    // Leave one full AI update after the rally before staging the approach.
                    // Keep the 60-tick idle interval away from the rally refresh at xx26.
                    // In this fixture an early rally still collects loose soldiers during
                    // the approach at 6497. Start the new cases after that collection.
                    int earliest=Dual || Mode=="heavy" ? Math.Max(tick+330,6700) : tick+330;
                    retryTick=((earliest+255-97)/256)*256+97;
                    while ((retryTick+100-26)%100 < 65) retryTick+=256;
                    return;
                }
                if (tick==retryTick-130)
                {
                    int tx=x-4, ty=y+r+12;
                    Runner.Require(Map.IsTileWalkableAndUnoccupied(Map.GetTileId(tx,ty)),"ladder start");
                    carrier=world.Spawn(A,tx,ty,Unit.CHIMP_TYPE_LADDERMAN);
                    Runner.Require(UnitAccess.TryGetById(carrier,out GameUnit* u,out _),"ladderman");
                    carrierUid=u->r_GlobalId;
                    if (Dual)
                    {
                        Runner.Require(Map.IsTileWalkableAndUnoccupied(Map.GetTileId(tx+5,ty)),"second start");
                        second=world.Spawn(A,tx+5,ty,Unit.CHIMP_TYPE_LADDERMAN);
                        Runner.Require(UnitAccess.TryGetById(second,out GameUnit* v,out _),"second carrier");
                        secondUid=v->r_GlobalId;
                    }
                    if (SwarmScenario) return;
                    climber=world.Spawn(A,tx,ty+2,Unit.CHIMP_TYPE_MACEMAN);
                    Runner.Require(UnitAccess.TryGetById(climber,out GameUnit* m,out _),"climber");
                    climberUid=m->r_GlobalId;
                }
                if (tick==retryTick-90)
                {
                    Assign(carrier,Role.SiegeLaddermen);
                    Runner.Require(Groups.TryGetAITribeStorageRole(A,Role.SiegeLaddermen,out ushort id,out _),"ladder group");
                    ladderGroup=id;
                    if (Dual) Runner.Require(Groups.AssignUnit(id,second),"second assignment");
                    if (SwarmScenario) return; // K36 selects the first wall with no test order.
                    int first=Map.GetTileId(x-4,y+r);
                    Runner.Require(Wall(first) && Groups.AttachLadderToWall(id,first),"first order");
                    AcceptLog.Info($"CAMPAIGN first t={tick} carrier={carrier}/{carrierUid} target={first}");
                }
                if ((Dual || Mode=="heavy") && tick==retryTick-60)
                {
                    // Cancel only an existing rally movement before the assault.
                    // Neither the ladder target nor the storm order is supplied by the test.
                    if (Marching(carrier) || (Dual && Marching(second)))
                    {
                        Runner.Require(Groups.Stop(ladderGroup),"cancel rally");
                        AcceptLog.Info($"CAMPAIGN cancel-rally t={tick}");
                    }
                }
                if (!SwarmScenario && tick==retryTick-60)
                {
                    Runner.Require(UnitAccess.TryGetById(carrier,out GameUnit* u,out _) && u->r_GlobalId==carrierUid &&
                        u->r_AIState>2 && u->r_AIState!=3,"no approach");
                    AcceptLog.Info($"CAMPAIGN interrupt t={tick} state={u->r_AIState} xy={u->r_CurrentTilePositionX},{u->r_CurrentTilePositionY}");
                    Runner.Require(Groups.Stop(ladderGroup),"interrupt");
                }
                if (tick<retryTick) return;
                if (tick==retryTick)
                {
                    Runner.Require(accepted==1 && ring.Contains(crest) && Wall(crest),"no K36 ladder order");
                    AcceptLog.Info($"CAMPAIGN retry t={tick} target={crest}");
                }
                if (installed==0)
                {
                    if (LadderGeometry.TryReadInstalled(carrier,carrierUid,out var ladder) &&
                        ladder.FootComponent>0 && ladder.CrestComponent>0 && ladder.FootComponent!=ladder.CrestComponent)
                    {
                        // The placement resolver may shift the requested point along a wall.
                        // Check the actual side, approach component and the live wall component.
                        var path=GamePathingManagerAPI.Instance;
                        int fy=Map.MapColumnLookupTable[ladder.Foot];
                        int cy=Map.MapColumnLookupTable[ladder.Crest];
                        int cx=Map.GetTileXFromTileIdAndY(ladder.Crest,cy);
                        AcceptLog.Info($"CAMPAIGN endpoints owner={ladder.Owner} requested={crest} actual={ladder.Crest} xy={cx},{cy} footY={fy}");
                        Runner.Require(ladder.Owner==A && ring.Contains(ladder.Crest) && Wall(ladder.Crest) &&
                            cy==y+r && fy==cy+1 && path.GetPathComponentIdByTileId(crest)==ladder.CrestComponent &&
                            path.GetPathComponentId(x-4,y+r+12)==ladder.FootComponent,"wrong ladder endpoints");
                        actualCrest=ladder.Crest;
                        foot=ladder.Foot;
                        installed=tick;
                        AcceptLog.Info($"CAMPAIGN attached t={tick} foot={ladder.Foot} crest={ladder.Crest} components={ladder.FootComponent}/{ladder.CrestComponent}");
                    }
                    if (tick%200==0) Describe(carrier,"carrier");
                    Runner.Require(tick<retryTick+1800,"ladder timeout");
                    return;
                }
                if (SwarmScenario) { WatchSwarm(tick,a); return; }
                if (!route && tick%10==0 && LadderGeometry.TryReadInstalled(carrier,carrierUid,out var access))
                {
                    Runner.Require(UnitAccess.TryGetById(climber,out GameUnit* m,out _) && m->r_GlobalId==climberUid &&
                        UnitAccess.IsReallyAlive(in *m) && m->r_ControllableForPlayerId==A,"lost climber");
                    int start=GamePathingManagerAPI.Instance.GetPathComponentId(m->r_CurrentTilePositionX,m->r_CurrentTilePositionY);
                    var paths=GamePathingManagerAPI.Instance;
                    int next=access.CrestComponent;
                    // Probe this carrier's directional leg and the actual actor's permission.
                    // A region query alone cannot identify which ladder it used.
                    bool leg=access.TryGetLeg(A,climberUid,m->r_UnitChimp,start,next,out int entry,out int exit);
                    if (tick-installed<=10)
                    {
                        bool plain=paths.ArePathComponentsConnected(A,start,next,PathConnectionQueryMode.ExcludeLadderClimb);
                        bool all=paths.ArePathComponentsConnected(A,start,next,PathConnectionQueryMode.IncludeAll);
                        AcceptLog.Info($"CAMPAIGN probe t={tick} from={start} to={next} plain={plain} all={all} leg={leg} entry={entry} exit={exit}");
                    }
                    if (leg && entry==foot && exit==actualCrest)
                    {
                        route=true;
                        AcceptLog.Info($"CAMPAIGN leg t={tick} actor={climberUid} from={start} to={next}");
                    }
                }
                if (!Arrived) { CheckClimb(tick); return; }
                if (tick<installed+300 || tick<arrived+180) return;
                if (killed==0)
                {
                    Runner.Require(LadderGeometry.TryReadInstalled(carrier,carrierUid,out var ladder) && ladder.Crest==actualCrest && ladder.Foot==foot &&
                        a->r_SiegeAttackTargetPlayerId==D && a->r_AISiegeState>=5 && a->r_AISiegeState<=6,"unstable ladder or assault");
                    int lord=P.GetLordUnitId(D);
                    Runner.Require(lord>0 && d->r_WinLossState!=WinLossState.Loss,"missing lord");
                    Runner.Require(UnitAccess.TryGetById(lord,out GameUnit* victim,out _) &&
                        victim->r_GlobalId==d->r_LordUnitGlobalId && UnitAccess.IsReallyAlive(in *victim),"target already dead");
                    originalLord=lord;
                    originalLordUid=victim->r_GlobalId;
                    killed=tick;
                    AcceptLog.Info($"CAMPAIGN loss t={tick} lord={lord} phase={a->r_AISiegeState}");
                    GameUnitManagerAPI.Instance.KillUnit(lord);
                    return;
                }
                int foe=(int)a->r_SiegeAttackTargetPlayerId;
                if (tick%400==0)
                    AcceptLog.Info($"CAMPAIGN transition t={tick} phase={a->r_AISiegeState} foe={foe} outcome={d->r_WinLossState}");
                bool dead=!UnitAccess.TryGetById(originalLord,out GameUnit* previous,out _) ||
                    previous->r_GlobalId!=originalLordUid || !UnitAccess.IsReallyAlive(in *previous);
                if (dead && (foe==1 || foe==2) && !P.IsPlayerAlliedTo(A,foe) &&
                    UnitAccess.TryGetById(P.GetLordUnitId(foe),out GameUnit* other,out _) && UnitAccess.IsReallyAlive(in *other))
                {
                    if (foe!=nextTarget)
                    {
                        nextTarget=foe;
                        stable=tick;
                        AcceptLog.Info($"CAMPAIGN successor t={tick} foe={foe} phase={a->r_AISiegeState}");
                    }
                    if (tick-stable>=600 && a->r_AISiegeState==2 && a->r_SiegeReferenceTileId>0)
                    {
                        Runner.Require(route,"missing ladder connection");
                        Done=true;
                        AcceptLog.Info($"CAMPAIGN PASS t={tick} successor={foe} phase={a->r_AISiegeState}");
                    }
                }
                else nextTarget=0;
                Runner.Require(tick<killed+10000,"no transition");
            }
        }
    }
}
