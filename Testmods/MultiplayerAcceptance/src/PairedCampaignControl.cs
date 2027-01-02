using System;
using APIShared;
using R3;
using SHCDESE.EventAPI;
using SHCDESE.EventAPI.Tribes;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Unit = SHCDESE.Interop.eChimps;
using Role = SHCDESE.Interop.Enums.AITribeStorageRole16;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private sealed unsafe partial class CampaignProbe
        {
            private readonly bool control;
            private readonly CastleBattle world = new CastleBattle("engines");
            private int guard, outer, inner, probe;
            private bool split, safe, wallOrder, lordOrder;
            private IDisposable monitor;

            private void Order(TribeIssueOrderWithTargetEventArgs e)
            {
                if (e.Phase!=EventHookPhase.Post || e.ReturnValue!=1) return;
                if (e.AICommand==TribeAICommand.AttackWallTileId && ring.Contains(e.TargetValue1) && Wall(e.TargetValue1) &&
                    UnitAccess.TryGetById(outer,out GameUnit* o,out _) && o->r_TribeId==e.TribeId) wallOrder=true;
                else if (e.AICommand==TribeAICommand.AttackUnit && e.TargetValue1==P.GetLordUnitId(D) &&
                    UnitAccess.TryGetById(inner,out GameUnit* u,out _) && u->r_TribeId==e.TribeId) lordOrder=true;
                else return;
                AcceptLog.Info($"CAMPAIGN accepted group={e.TribeId} command={e.AICommand} target={e.TargetValue1}");
            }

            internal CampaignProbe(bool control) { this.control = control; }

            // In the companion run a forward crossbowman covers the original rally tile.
            private void Guard()
            {
                var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
                int saved = range.GetValue();
                try
                {
                    range.SetValue(Map.GetCurrentMapSize());
                    for (int d=8; d<=20; d++)
                    for (int i=-d;i<=d;i++)
                    for (int j=-d;j<=d;j+=Math.Abs(i)==d ? 1 : 2*d)
                    {
                        int tx=395+i, ty=391+j;
                        bool free=true;
                        for (int a=-1;a<=5;a++)
                        for (int b=-1;b<=5;b++)
                        {
                            int t=Map.GetTileId(tx+a,ty+b);
                            if (!Map.IsTileWalkableAndUnoccupied(t) || Map.GetTileBuildingId(t)!=0 ||
                                Map.GetTilePropertyFlag(t)!=TilePropertyFlag.IsLand) free=false;
                        }
                        if (!free) continue;
                        world.Place(tx,ty,eMappers.MAPPER_TOWER3);
                        guard=world.Spawn(D,tx+2,ty+2,Unit.CHIMP_TYPE_XBOWMAN);
                        return;
                    }
                    throw new InvalidOperationException("forward tower");
                }
                finally { range.SetValue(saved); }
            }

            private int CreateFighter(int tx,int ty)
            {
                for (int a=0;a<6;a++)
                {
                    int tile=Map.GetTileId(tx+a,ty);
                    if (Map.IsTileWalkableAndUnoccupied(tile) && Map.GetTileBuildingId(tile)==0)
                        return world.Spawn(A,tx+a,ty,Unit.CHIMP_TYPE_ARAB_SWORDSMAN);
                }
                throw new InvalidOperationException("fighter position");
            }

            private void Assign(int unit, Role role)
            {
                var groups=GameTribeManagerAPI.Instance;
                Runner.Require(!groups.TryResolveAITribeStorageRole(A,role,out GameTribe* _),"occupied "+role);
                int id=(int)groups.Create(A);
                Runner.Require(groups.SetAITribeStorageRole(A,role,id) && groups.AssignUnit(id,unit),"group");
            }

            internal void Before(int tick)
            {
                if (Done || Error!=null || tick!=probe || probe==0) return;
                try
                {
                    Runner.Require(P.TryGetPlayerResourcesById(A,out GamePlayerResources* a),"control");
                    Runner.Require(Rally && split && safe && a->r_SiegeAttackTargetPlayerId==D && !Connected(),"control preconditions");
                    a->r_AISiegeState=5;
                    Assign(outer,Role.SiegeWall6);
                    Assign(inner,Role.SiegeWall7);
                    Describe(outer,"before-out");
                    Describe(inner,"before-in");
                    monitor=TribeR3EventHooks.OnTribeIssueOrderWithTarget.Observable.Subscribe(Order);
                }
                catch(Exception e) { Error=tick+" "+e; AcceptLog.Info("CAMPAIGN FAIL "+Error); }
            }

            private void Describe(int id,string label)
            {
                Runner.Require(UnitAccess.TryGetById(id,out GameUnit* u,out _) && UnitAccess.IsReallyAlive(in *u),"probe unit");
                AcceptLog.Info($"CAMPAIGN {label} group={u->r_TribeId} state={u->r_AIState} path={u->r_PathPlanStateBitFlags} cmd={u->r_AI_LastIssuedTribeCommand} target={u->r_AI_ContextTargetUnitId} xy={u->r_CurrentTilePositionX},{u->r_CurrentTilePositionY}");

            }

            private void Control(int tick,GamePlayerResources* a)
            {
                if (tick==800) Guard();
                if (Rally && !safe)
                {
                    Runner.Require(UnitAccess.TryGetById(guard,out GameUnit* u,out _) && UnitAccess.IsReallyAlive(in *u),"guard");
                    int tx=u->r_CurrentTilePositionX,ty=u->r_CurrentTilePositionY;
                    int radius=GameUnitManagerAPI.Instance.GetUnitAttackRange(u->r_UnitChimp)+6;
                    // Require the original tile within weapon range and the new one outside
                    // both the square weapon envelope and the buffered circular radius.
                    int weapon=radius-6;
                    int DistanceSquared(int dx,int dy) => (dx-tx)*(dx-tx)+(dy-ty)*(dy-ty);
                    int cx=(int)a->r_SiegeRallyTileX, cy=(int)a->r_SiegeRallyTileY;
                    AcceptLog.Info($"CAMPAIGN threat={tx},{ty} radius={radius} camp={a->r_SiegeRallyTileX},{a->r_SiegeRallyTileY}");
                    Runner.Require(Map.HasTilePropertyFlag(Map.GetTileId(tx,ty),TilePropertyFlag.IsElevated) &&
                        DistanceSquared(395,391)<=weapon*weapon && Math.Max(Math.Abs(cx-tx),Math.Abs(cy-ty))>weapon &&
                        DistanceSquared(cx,cy)>radius*radius,"camp exposed");
                    safe=true;
                    GameAIManagerAPI.Instance.GetAICArray().GetValuePointer((int)a->r_AILordMinusOne-1)->who_to_pick_on=4;
                }
                if (safe && !split && (a->N00004FF3==1 || a->N00004FF3==2))
                {
                    split=true;
                    AcceptLog.Info($"CAMPAIGN split t={tick} siege={a->r_SiegeAttackTargetPlayerId} raid={a->N00004FF3}");
                    probe=((tick+400)/256)*256+97;
                }
                if (probe>0 && tick==probe-31)
                {
                    outer=CreateFighter(x-4,y+r+10);
                    inner=CreateFighter(x-4,y+r-3);
                }
                if (probe>0 && tick==probe)
                {
                    Describe(outer,"after-out");
                    Describe(inner,"after-in");
                    Runner.Require(wallOrder && lordOrder,"separate orders");
                    AcceptLog.Info("CAMPAIGN PASS controlled t="+tick);
                    Done=true;
                }
                Runner.Require(tick<16000,"controlled timeout");
            }
        }
    }
}
