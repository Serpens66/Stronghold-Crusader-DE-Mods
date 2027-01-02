using System;
using APIShared;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private sealed unsafe partial class CastleBattle
        {
            private readonly bool roofTest;
            private readonly System.Collections.Generic.List<uint> attackingIds = new System.Collections.Generic.List<uint>();

            private bool HasRetreat(int tx, int ty)
            {
                var home=Players.GetPlayerKeepDoorPosition(Host);
                if (Math.Max(Math.Abs(home.X-tx),Math.Abs(home.Y-ty))<100) return false;
                var path=GamePathingManagerAPI.Instance;
                int ground=path.GetPathComponentIdByTileId(Map.GetTileId(tx+8,ty));
                return ground!=0 && ground==path.GetPathComponentIdByTileId(Map.GetTileId(home.X,home.Y));
            }

            // The group order can leave knights fighting at the foot of the tower.
            // Issue individual retreat orders only to surviving original attackers.
            private void Retreat(int tick)
            {
                var home=Players.GetPlayerKeepDoorPosition(Host);
                int nearby=0, ordered=0;
                for (int i=0; i<attackers.Count; i++)
                {
                    int id=attackers[i];
                    if (!UnitAccess.TryGetById(id,out GameUnit* u,out _) || u->r_GlobalId!=attackingIds[i] ||
                        !UnitAccess.IsReallyAlive(u) || u->r_ControllableForPlayerId!=Host ||
                        Math.Max(Math.Abs(u->r_CurrentTilePositionX-x),Math.Abs(u->r_CurrentTilePositionY-y))>75) continue;
                    nearby++;
                    if (SHCDESE.Detours.BulkUnitDetours.c_game_unit_issueorder_movehere_hook_impl(
                        GameUnitManagerAPI.Instance.GetUnitManager(),id,home.X,home.Y,0)!=0) ordered++;
                }
                AcceptLog.Info($"ROOF_RETREAT t={tick} nearby={nearby} orders={ordered}");
            }
            private const AITribeStorageRole16 RoofSlot = First + 1;
            private int previousDonors, transferred, arrived, stable, toGroup;
            private uint previousGroup, replacementGroup;
            private readonly bool[] onDonor = new bool[3];

            private void PrepareRoofs()
            {
                secondIdentity = Building(second,TowerType)->r_GlobalId;
                if (!automatic) posts[0] = Map.GetTileId(x+2,y+7);
                var donorPost=Map.GetTileVectorFromId(posts[0]);
                posts[2] = Map.GetTileId(x+2,y+2);
                Runner.Require(OnRoof(posts[0],second) && OnRoof(posts[2],Tower),"initial roofs");
                for (int i=0; i<3; i++)
                    guards[i]=Spawn(Ai,donorPost.X,donorPost.Y,eChimps.CHIMP_TYPE_XBOWMAN);
                for (int i=10; i<12; i++)
                    guards[i]=Spawn(Ai,x+2,y+2,eChimps.CHIMP_TYPE_XBOWMAN);
                Ready=true;
            }

            private bool OnRoof(int tile, int building) => Map.GetTileBuildingId(tile)==building &&
                Map.HasTilePropertyFlag(tile,TilePropertyFlag.IsElevated);

            private void AssignRoofs()
            {
                var slots=Players.GetAIDefensivePositionTileIds(Ai,Kind);
                slots.Clear();
                for (int i=0; i<2; i++)
                {
                    Runner.Require(!Tribes.TryResolveAITribeStorageRole(Ai,(AITribeStorageRole16)((int)First+i),out GameTribe* _),"occupied role");
                    slots[i]=(uint)posts[2*i];
                    groups[2*i]=(int)Tribes.Create(Ai);
                    Runner.Require(Tribes.SetAITribeStorageRole(Ai,(AITribeStorageRole16)((int)First+i),groups[2*i]),"initial role");
                }
                Runner.Require(Players.SetAIDefensivePositionCount(Ai,Kind,2),"two roofs");
                for (int i=0; i<guards.Length; i++)
                {
                    if (guards[i]==0) continue;
                    Runner.Require(UnitAccess.TryGetById(guards[i],out GameUnit* u,out _) && UnitAccess.IsReallyAlive(u),"original guard");
                    identities[i]=u->r_GlobalId;
                    Runner.Require(Tribes.AssignUnit(groups[i<3 ? 0 : 2],guards[i]),"initial group");
                    u->r_AITribeRole=1;
                    u->r_AIState=0;
                }
                AcceptLog.Info($"ROOF_INITIAL donor={second}/{secondIdentity} target={Tower}/{towerGlobal} groups={groups[0]}/{groups[2]}");
            }

            private bool Original(int index, out GameUnit* unit) =>
                UnitAccess.TryGetById(guards[index],out unit,out _) && unit->r_GlobalId==identities[index] &&
                UnitAccess.IsReallyAlive(unit) && unit->r_ControllableForPlayerId==Ai;

            // Observe before K33 (450). No orders, spawns, group writes or storage cleanup after combat.
            internal void BeforeRoof(int tick)
            {
                if (Done || Error!=null || rebuiltAt==0 || transferred!=0 || tick%240!=20) return;
                try
                {
                    previousDonors=0;
                    for (int i=0; i<3; i++)
                    {
                        onDonor[i]=Original(i,out GameUnit* u) && u->r_TribeId==groups[0] &&
                            OnRoof((int)u->r_CurrentPositionTileId,second);
                        if (onDonor[i])
                        {
                            previousDonors++;
                            AcceptLog.Info($"ROOF_DUTY t={tick} id={guards[i]} enemy={u->r_WorldDistanceToNearestEnemy} state={u->r_AIState} attack={u->r_AttackingUnitId}/{u->r_RangedAttackTargetUnitId} path={u->r_PathPlanStateBitFlags}");
                        }
                    }
                    Tribes.TryGetAITribeStorageRole(Ai,RoofSlot,out ushort id,out previousGroup);
                    if (id!=0 && Tribes.TryGetTribeById(id,out GameTribe* actual))
                        AcceptLog.Info($"ROOF_SLOT t={tick} stored={id}/{previousGroup} actual={actual->r_GlobalId} state={actual->r_AliveState} owner={actual->r_PlayerIdOwner}");
                    int n=Tribes.TryResolveAITribeStorageRole(Ai,RoofSlot,out GameTribe* g) ? g->r_UnitsInGroup : -1;
                    var paths=GamePathingManagerAPI.Instance;
                    AcceptLog.Info($"ROOF_BEFORE t={tick} donors={previousDonors} slot={id}/{previousGroup} count={n} components={paths.GetPathComponentIdByTileId(posts[0])}/{paths.GetPathComponentIdByTileId(posts[2])} tileUnit={Map.GetTileUnitId(posts[2])}");
                    Runner.Require(n<=0,"roof staffed before K33");
                }
                catch (Exception ex) { Error=ex.Message; AcceptLog.Info("ROOF_FAIL "+ex); }
            }

            private void WatchRoof(int tick)
            {
                Runner.Require(Building(second,TowerType)->r_GlobalId==secondIdentity,"donor tower lost");
                Runner.Require(Players.GetAIDefensivePositionTileIds(Ai,Kind)[1]==posts[2],"roof position removed");
                if ((tick-lost)%300==30 && transferred==0) Retreat(tick);
                if (automatic && rebuiltAt==0)
                {
                    ObserveReplacement(tick);
                    if (rebuiltAt==0) return;
                }
                if (!automatic && rebuiltAt==0)
                {
                    Runner.Require(tick<lost+6000,"footprint or group still occupied");
                    if (tick<lost+1200 || tick%240!=60) return;
                    if (Tribes.TryResolveAITribeStorageRole(Ai,RoofSlot,out GameTribe* old) && old->r_UnitsInGroup!=0)
                    {
                        AcceptLog.Info($"ROOF_WAIT t={tick} remaining={old->r_UnitsInGroup}");
                        return;
                    }
                    for (int dx=0; dx<5; dx++)
                    for (int dy=0; dy<5; dy++)
                    {
                        int tile=Map.GetTileId(x+dx,y+dy);
                        if (Map.GetTileBuildingId(tile)!=0 || Map.GetTileUnitId(tile)!=0) return;
                    }
                    var range=GameBuildingManagerAPI.Instance.KeepProximityOverride;
                    int saved=range.GetValue();
                    try
                    {
                        range.SetValue(Map.GetCurrentMapSize());
                        Tower=Place(x,y,eMappers.MAPPER_TOWER3);
                    }
                    finally { range.SetValue(saved); }
                    rebuiltAt=tick;
                    return;
                }
                if (!automatic && tick<rebuiltAt+50) return;
                var replacement=Building(Tower,TowerType);
                if (!Replaced)
                {
                    Runner.Require(replacement->r_GlobalId!=towerGlobal && Map.GetTileUnitId(posts[2])==0,"replacement not empty");
                    towerGlobal=replacement->r_GlobalId;
                    Replaced=true;
                    AcceptLog.Info($"ROOF_EMPTY t={tick} built={rebuiltAt} tower={Tower}/{towerGlobal} tile={posts[2]}");
                }
                Runner.Require(replacement->r_GlobalId==towerGlobal && OnRoof(posts[2],Tower),"replacement lost");
                Runner.Require(tick<rebuiltAt+4800,"no stable arrival");
                if (!Tribes.TryResolveAITribeStorageRole(Ai,RoofSlot,out GameTribe* target) || target->r_UnitsInGroup==0)
                {
                    Runner.Require(transferred==0,"new group lost");
                    return;
                }
                Runner.Require(Tribes.TryGetAITribeStorageRole(Ai,RoofSlot,out ushort id,out uint uid),"target slot");
                if (transferred==0)
                {
                    Runner.Require(tick%240==20 && previousDonors>=2 && target->r_UnitsInGroup==1,"unexpected transfer");
                    for (int i=0; i<3; i++)
                        if (onDonor[i] && Original(i,out GameUnit* candidate) && candidate->r_TribeId==id) transferred=i+1;
                    Runner.Require(transferred!=0 && Tribes.TryResolveAITribeStorageRole(Ai,First,out GameTribe* source) &&
                        source->r_UnitsInGroup>0,"not from staffed donor");
                    replacementGroup=uid;
                    toGroup=id;
                    AcceptLog.Info($"ROOF_TRANSFER t={tick} guard={guards[transferred-1]}/{identities[transferred-1]} group={id}/{uid}");
                }
                Runner.Require(Original(transferred-1,out GameUnit* man) && man->r_TribeId==toGroup &&
                    id==toGroup && uid==replacementGroup && man->r_AITribeRole==1,"guard changed");
                int current=(int)man->r_CurrentPositionTileId;
                if (!OnRoof(current,Tower)) { stable=0; return; }
                if (stable++==0) arrived=tick;
                if (stable<120 || engines && !restocked) return;
                Runner.Require(Tribes.TryResolveAITribeStorageRole(Ai,First,out GameTribe* donor) &&
                    donor->r_UnitsInGroup>0,"donor emptied");
                AcceptLog.Info($"ROOF_DONE arrival={arrived} t={tick} tile={current} counts={donor->r_UnitsInGroup}/{target->r_UnitsInGroup}");
                if (engines)
                {
                    AcceptLog.Info($"ENGINE_DONE t={tick} bought={proof} protected={reserveSeen} survivor={survivor} decisions={evaluations} ruin={firstRuin}/{lastRuin} reload={loaded} shots={shots}");
                    Runner.Require(proof && reserveSeen,"no observed purchase or protected sale");
                    if (roundtrip && !secondBarrage) { BeginBarrage(tick); return; }
                    if (roundtrip) Runner.Require(shots>0 && lastRuin>lost,"no second ruin");
                }
                Done=true;
            }
        }
    }
}
