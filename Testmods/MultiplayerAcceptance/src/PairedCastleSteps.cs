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
        private static CastleBattle castle;

        private static IEnumerable<Wait> ArmCastle(Step step)
        {
            castle = new CastleBattle(step.Arg(0,"near"));
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "castle-battle",
                castle.Tick, out string why, 460), why);
            if (step.Arg(0,"near") == "auto" || step.Arg(0,"near") == "engines" || step.Arg(0,"near") == "engine-save") castle.ObserveConstruction();
            if (step.Arg(0,"near") == "roof" || step.Arg(0,"near") == "auto" || step.Arg(0,"near") == "engines" || step.Arg(0,"near") == "engine-save")
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "roof-before",
                    castle.BeforeRoof, out why, 440), why);
            yield break;
        }

        private static IEnumerable<Wait> ViewCastle(Step step)
        {
            yield return new Until("castle ready", () => castle.Ready || castle.Error != null);
            Runner.Require(castle.Error == null, castle.Error ?? "");
            castle.CenterTower();
            yield return new Delay(800);
        }

        private static IEnumerable<Wait> VerifyCastle(Step step)
        {
            yield return new Until("siege and post-loss observation", () => castle.Done || castle.Error != null);
            Runner.Require(castle.Error == null && castle.Done, castle.Error ?? "not complete");
        }

        private static IEnumerable<Wait> AfterLoss(Step step)
        {
            yield return new Until("first tower lost", () => castle.Withdrawn || castle.Error != null);
            Runner.Require(castle.Error == null, castle.Error ?? "");
        }

        private static IEnumerable<Wait> Rebuilt(Step step)
        {
            yield return new Until("second fortification", () => castle.Replaced || castle.Error != null);
            Runner.Require(castle.Error == null, castle.Error ?? "");
            castle.CenterTower();
            yield return new Delay(600);
        }

        private sealed unsafe partial class CastleBattle
        {
            private const int Ai = 3, Host = 1;
            private const AIDefensivePositionClass Kind = AIDefensivePositionClass.Crossbowman;
            private const AITribeStorageRole16 First = AITribeStorageRole16.CrossbowDefensive;
            private readonly int[] groups = new int[3], guards = new int[12];
            private readonly uint[] identities = new uint[12];
            private readonly List<int> attackers = new List<int>();
            private readonly int[] posts = new int[3];
            private readonly bool reserve;
            private readonly int[] reinforcements = new int[4];
            private readonly uint[] fresh = new uint[4];
            private int gx, gy;
            private readonly bool pressure, repeat;
            internal volatile bool Withdrawn, Replaced;
            private bool diverted;
            internal CastleBattle(string mode)
            {
                roundtrip = mode == "engine-save";
                engines = roundtrip || mode == "engines";
                automatic = engines || mode == "auto";
                roofTest = automatic || mode == "roof";
                repeat = mode == "repeat"; pressure = repeat || mode == "pressure";
                reserve = pressure || mode == "reserve";
            }
            private int x, y, quarry, ox, hp, lost, army, damage, balanced;
            private uint towerGlobal;
            internal int Tower;
            internal volatile bool Ready, Done;
            internal volatile string Error;
            private GameTileManagerAPI Map => GameTileManagerAPI.Instance;
            private GamePlayerManagerAPI Players => GamePlayerManagerAPI.Instance;
            private GameTribeManagerAPI Tribes => GameTribeManagerAPI.Instance;

            internal void Tick(int tick)
            {
                if (Done || Error != null || tick < 300) return;
                try
                {
                    if (engines && tick>=1200)
                    {
                        MonitorRecovery(tick);
                        InspectTrade(tick);
                        if (secondBarrage && lost==0) { Bombard(tick); return; }
                    }
                    if (roofTest && lost != 0) { WatchRoof(tick); return; }
                    if (rebuiltAt != 0) { SecondWave(tick); return; }
                    if (tick == 300) Build();
                    if (tick == 350) Prepare();
                    if (tick == 380)
                    {
                        if (roofTest) AssignRoofs();
                        else Assign();
                    }
                    if (tick < 380) return;
                    int left = 0, right = 0, moved = 0, roof = 0;
                    for (int i = 0; i < guards.Length; i++)
                    {
                        if (guards[i] == 0 || !UnitAccess.TryGetById(guards[i], out GameUnit* u, out _) ||
                            u->r_GlobalId != identities[i] || !UnitAccess.IsReallyAlive(u)) continue;
                        if (u->r_TribeId == groups[2] && Map.GetTileBuildingId((int)u->r_CurrentPositionTileId) == Tower) roof++;
                        if (i >= 10) continue;
                        if (u->r_TribeId == groups[0]) left++;
                        if (u->r_TribeId == groups[1])
                        {
                            right++;
                            if (i < 8 && Math.Abs(u->r_CurrentTilePositionX - (gx+6)) <= 2 &&
                                Math.Abs(u->r_CurrentTilePositionY - gy) <= 2) moved++;
                        }
                    }
                    bool live = BuildingAccess.TryGetById(Tower, out GameBuilding* tower, out _) &&
                        tower->r_GlobalId == towerGlobal && tower->r_AliveState == AliveState.IsAlive;
                    int health = live ? tower->r_CurrentHealth : 0;
                    if (tick % 120 == 0)
                        AcceptLog.Info($"CASTLE_SAMPLE t={tick} originalGuards={left}/{right} originalArrivals={moved} roof={roof} hp={health}");
                    if (balanced == 0 && left == 5 && right == 5 && moved == 3)
                    {
                        balanced = tick;
                        AcceptLog.Info($"CASTLE_BALANCED t={tick} groups={groups[0]}/{groups[1]}");
                    }
                    if (tick == 1500)
                    {
                        Runner.Require(live && roof == 2, "tower guard absent before siege");
                        if (roundtrip) return;
                        for (int i = 0; i < 32; i++)
                        {
                            int knight=Spawn(Host, (automatic ? assaultX : x+8)+i%6,
                                (automatic ? assaultY : y)+i/6, eChimps.CHIMP_TYPE_KNIGHT);
                            attackers.Add(knight);
                            if (roofTest)
                            {
                                Runner.Require(UnitAccess.TryGetById(knight,out GameUnit* attacker,out _),"knight identity");
                                attackingIds.Add(attacker->r_GlobalId);
                            }
                        }
                    }
                    // A single lethal hit leaves the real ruin intact for saving.
                    // Melee groups otherwise keep striking it in the same update.
                    if (roundtrip && tick==1520)
                    {
                        Runner.Require(live && health==hp && device!=0,"intact armed tower");
                        damage=tick;
                        GameBuildingManagerAPI.Instance.Damage(Tower,checked((short)(hp+1)),Host);
                        AcceptLog.Info($"ENGINE_HIT t={tick} tower={Tower}/{towerGlobal} hp={hp}");
                        return;
                    }
                    if (tick == 1520)
                    {
                        army = (int)Tribes.Create(Host);
                        foreach (int id in attackers) Runner.Require(Tribes.AssignUnit(army,id), "knight assignment");
                        Runner.Require(Tribes.AttackBuilding(army,Tower), "tower attack refused");
                        AcceptLog.Info($"CASTLE_ATTACK t={tick} army={army} target={Tower}/{towerGlobal} hp={health}");
                    }
                    if (tick <= 1520) { Runner.Require(live && health == hp, "tower lost health before attack"); return; }
                    if (live && damage == 0 && health < hp)
                    {
                        damage = tick;
                        AcceptLog.Info($"CASTLE_HIT t={tick} hp={health}");
                    }
                    if (!live && lost == 0)
                    {
                        Runner.Require(damage != 0, "disappeared without damage");
                        lost = tick;
                        if (!roundtrip && (roofTest || (reserve && !pressure)))
                        {
                            var home = Players.GetPlayerKeepDoorPosition(Host);
                            Runner.Require(Tribes.IssueMoveHereCommand(army, (int)home.X, (int)home.Y), "withdrawal refused");
                            AcceptLog.Info($"CASTLE_WITHDRAW t={tick} army={army} target={home.X},{home.Y}");
                        }
                        AcceptLog.Info($"CASTLE_LOSS t={tick} guards={left}/{right} roof={roof}");
                        if (roofTest) { Withdrawn = !roundtrip; return; }
                    }
                    if (lost != 0)
                    {
                        Runner.Require(!live, "tower still live");
                        for (int i = 0; i < 10; i++)
                            if (UnitAccess.TryGetById(guards[i], out GameUnit* u, out _) &&
                                u->r_GlobalId == identities[i] && UnitAccess.IsReallyAlive(u))
                                Runner.Require(u->r_TribeId != groups[2], "reinforced lost tower");
                        if (reserve && tick > lost + 500) { Reinforce(tick); return; }
                        if (tick == lost + 500)
                        {
                            Runner.Require(balanced != 0 && balanced < 1500, "no autonomous balance before siege");
                            Runner.Require(left+right > 0, "no surviving ground guards");
                            if (reserve)
                            {
                                Runner.Require(left == 5 && right == 5, "reserve guards lost");
                                for (int i = 0; i < reinforcements.Length; i++)
                                    reinforcements[i] = Spawn(Ai, !pressure && i == 0 ? gx+3 : gx, gy, eChimps.CHIMP_TYPE_XBOWMAN);
                                return;
                            }
                            AcceptLog.Info($"CASTLE_DONE t={tick} balance={balanced} hit={damage} loss={lost} guards={left}/{right}");
                            if (repeat) rebuiltAt = tick;
                else Done = true;
                        }
                    }
                    if (tick == 4600 && lost == 0) throw new StepFailure("tower survived, hp=" + health);
                }
                catch (Exception ex) { Error = ex.Message; AcceptLog.Info("CASTLE_FAILURE t=" + tick + " " + ex); }
            }

            private void FindRearPosts()
            {
                var paths = GamePathingManagerAPI.Instance;
                int ground = paths.GetPathComponentIdByTileId(Map.GetTileId(x+2,y+10));
                for (int offset = 40; offset <= 70; offset++)
                for (int dx = -15; dx <= 15; dx++)
                {
                    int tx = x+dx, ty = y-offset;
                    bool clear = ground != 0;
                    for (int i = -2; clear && i <= 8; i++)
                    for (int j = -2; clear && j <= 2; j++)
                    {
                        if (!Map.IsTileInsideMapBounds(tx+i,ty+j)) { clear = false; break; }
                        int tile = Map.GetTileId(tx+i,ty+j);
                        clear = Map.IsTileWalkableAndUnoccupied(tile) && Map.GetTileBuildingId(tile) == 0 &&
                            paths.GetPathComponentIdByTileId(tile) == ground;
                    }
                    if (!clear) continue;
                    gx = tx;
                    gy = ty;
                    AcceptLog.Info($"CASTLE_REAR at={gx},{gy} component={ground}");
                    return;
                }
                throw new StepFailure("no connected reserve position");
            }

            private void Reinforce(int tick)
            {
                if (pressure && tick == lost+1800)
                {
                    var home = Players.GetPlayerKeepDoorPosition(Host);
                    if (Tribes.TryGetTribeById(army, out GameTribe* g) && g->r_AliveState == AliveState.IsAlive && g->r_UnitsInGroup > 0)
                        Runner.Require(Tribes.IssueMoveHereCommand(army, (int)home.X, (int)home.Y), "withdrawal refused");
                    AcceptLog.Info($"CASTLE_RELIEF t={tick}");
                }
                if (tick < lost+520) return;
                Runner.Require(Players.GetAIDefensivePositionTileIds(Ai,Kind)[2] == posts[2], "lost post removed by engine");
                if (tick == lost+520)
                {
                    for (int i = 0; i < reinforcements.Length; i++)
                    {
                        int id = reinforcements[i];
                        Runner.Require(UnitAccess.TryGetById(id, out GameUnit* u, out _) &&
                            UnitAccess.IsReallyAlive(u) && Tribes.AssignUnit(groups[0],id), "reinforcement unavailable");
                        fresh[i] = u->r_GlobalId;
                        u->r_AITribeRole = 1;
                        u->r_AIState = 0;
                    }
                }
                int left = 0, right = 0, present = 0;
                for (int i = 0; i < 14; i++)
                {
                    int id = i < 10 ? guards[i] : reinforcements[i-10];
                    uint global = i < 10 ? identities[i] : fresh[i-10];
                    Runner.Require(UnitAccess.TryGetById(id, out GameUnit* u, out _) &&
                        UnitAccess.IsReallyAlive(u) && u->r_GlobalId == global, "reserve lost");
                    bool second = u->r_TribeId == groups[1];
                    Runner.Require(second || u->r_TribeId == groups[0], "invalid reserve destination");
                    if (second) right++; else left++;
                    int dest = second ? gx+6 : gx;
                    bool here = Math.Abs(u->r_CurrentTilePositionX - dest) <= 2 &&
                        Math.Abs(u->r_CurrentTilePositionY - gy) <= 2;
                    if (here) present++;
                    if (!pressure && tick == lost+520 && i == 10)
                        Runner.Require(u->r_CurrentPositionTileId == Map.GetTileId(gx+3,gy), "straggler setup");
                    if (pressure && tick % 960 == 0 && Tribes.TryGetTribeById(u->r_TribeId, out GameTribe* group))
                        AcceptLog.Info($"CASTLE_DUTY t={tick} i={i} unit={id} role={u->r_AITribeRole} state={u->r_AIState} " +
                            $"atk={u->r_AttackingUnitId}/{u->r_AttackingUnitGlobalId} range={u->r_RangedAttackTargetUnitId} " +
                            $"enemy={u->r_WorldDistanceToNearestEnemy} flags={u->r_PathPlanStateBitFlags} selection={u->r_SelectionAllowed} " +
                            $"tribe={u->r_TribeId} count={group->r_UnitsInGroup} target={group->r_AttackTargetUnitId} tile={u->r_CurrentPositionTileId}");
                    if (tick == lost+520 || (!here && (tick % 480 == 0 || tick == lost+5000)))
                        AcceptLog.Info($"CASTLE_MAN t={tick} index={i} unit={id}/{global} group={u->r_TribeId} " +
                            $"at={u->r_CurrentTilePositionX},{u->r_CurrentTilePositionY} post={dest},{gy} " +
                            $"order={u->r_TargetTilePositionX},{u->r_TargetTilePositionY} state={u->r_AIState} " +
                            $"role={u->r_AITribeRole} flags={u->r_PathPlanStateBitFlags} enemy={u->r_WorldDistanceToNearestEnemy}");
                }
                if (tick == lost+520)
                {
                    Runner.Require(left == 9 && right == 5, "reserve setup");
                    Withdrawn = true;
                    AcceptLog.Info($"CASTLE_RESERVE t={tick} guards={left}/{right} lostTile={posts[2]}");
                }
                if (tick % 240 == 0 && Players.TryGetPlayerResourcesById(Ai, out GamePlayerResources* r) &&
                    UnitAccess.TryGetById(guards[0], out GameUnit* guard, out _))
                    AcceptLog.Info($"CASTLE_RECOVERY t={tick} guards={left}/{right} present={present} lastStand={r->r_AILastStandPhase} first={guard->r_CurrentTilePositionX},{guard->r_CurrentTilePositionY} state={guard->r_AIState}");
                if (tick > lost+8400) throw new StepFailure($"reserve timeout {left}/{right} present={present}");
                if (pressure)
                {
                    Runner.Require(Players.TryGetPlayerResourcesById(Ai, out GamePlayerResources* owner), "AI owner");
                    if (owner->r_AILastStandPhase != 0)
                    {
                        if (present == 0) diverted = true;
                        Runner.Require(left == 9 && right == 5, "transfer during last stand");
                        return;
                    }
                    if (tick <= lost+1800) return;
                    Runner.Require(diverted, "missing diversion to keep");
                }
                if (left != 7 || right != 7 || present != 14) return;
                AcceptLog.Info($"CASTLE_DONE t={tick} balance={balanced} hit={damage} loss={lost} guards={left}/{right} present={present}");
                if (repeat) rebuiltAt = tick;
                else Done = true;
            }

            private int rebuiltAt, second, secondHp, secondGroup, secondLoss;
            private uint secondIdentity;
            private bool secondHit;
            private readonly int[] extra = new int[6];
            private readonly uint[] extraIds = new uint[6];

            private void SecondWave(int tick)
            {
                int dt = tick-rebuiltAt;
                if (dt == 1)
                {
                    var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
                    int saved = range.GetValue();
                    try
                    {
                        range.SetValue(Map.GetCurrentMapSize());
                        Runner.Require(Map.GetTileBuildingId(posts[2]) == 0, "old footprint occupied");
                        Tower = Place(x,y,eMappers.MAPPER_TOWER3);
                        second = Place(x+8,y+7,eMappers.MAPPER_TOWER3);
                    }
                    finally { range.SetValue(saved); }
                    return;
                }
                if (dt < 50) return;
                if (dt == 50)
                {
                    var replacement = Building(Tower,eStructs.STRUCT_TOWER3);
                    Runner.Require(replacement->r_GlobalId != towerGlobal && Map.GetTileBuildingId(posts[2]) == Tower, "not a replacement");
                    towerGlobal = replacement->r_GlobalId;
                    var other = Building(second,eStructs.STRUCT_TOWER3);
                    secondIdentity = other->r_GlobalId;
                    secondHp = other->r_CurrentHealth;
                    int tile = Map.GetTileId(x+10,y+9);
                    Runner.Require(secondHp>0 && Map.GetTileBuildingId(tile)==second && Map.HasTilePropertyFlag(tile,TilePropertyFlag.IsElevated), "second roof");
                    Runner.Require(!Tribes.TryResolveAITribeStorageRole(Ai,First+3,out GameTribe* _), "occupied fourth role");
                    Players.GetAIDefensivePositionTileIds(Ai,Kind)[3]=(uint)tile;
                    Runner.Require(Players.SetAIDefensivePositionCount(Ai,Kind,4), "four posts");
                    for(int i=0;i<4;i++) extra[i]=Spawn(Ai,i<2?x+2:x+10,i<2?y+2:y+9,eChimps.CHIMP_TYPE_XBOWMAN);
                }
                if (dt == 75)
                {
                    if (!Tribes.TryResolveAITribeStorageRole(Ai,First+2,out GameTribe* old))
                    {
                        groups[2]=(int)Tribes.Create(Ai);
                        Runner.Require(Tribes.SetAITribeStorageRole(Ai,First+2,groups[2]),"restore tower slot");
                    }
                    else Runner.Require(old->r_UnitsInGroup==0, "unexpected surviving roof group");
                    secondGroup=(int)Tribes.Create(Ai);
                    Runner.Require(Tribes.SetAITribeStorageRole(Ai,First+3,secondGroup),"second tower slot");
                    for(int i=0;i<4;i++) Enlist(i,i<2?groups[2]:secondGroup);
                    Replaced=true;
                    AcceptLog.Info($"CASTLE_REBUILT t={tick} replacement={Tower}/{towerGlobal} second={second}/{secondIdentity}");
                }
                if (dt<75) return;
                if (dt==600)
                {
                    for(int i=0;i<4;i++)
                        Runner.Require(UnitAccess.TryGetById(extra[i],out GameUnit* g,out _) && UnitAccess.IsReallyAlive(g) &&
                            g->r_GlobalId==extraIds[i] && Map.GetTileBuildingId((int)g->r_CurrentPositionTileId)==(i<2?Tower:second), "unmanned roof "+i);
                    attackers.Clear();
                    for(int i=0;i<40;i++) attackers.Add(Spawn(Host,x+7+i%8,y+1+i/8,eChimps.CHIMP_TYPE_KNIGHT));
                }
                if (dt==620)
                {
                    army=(int)Tribes.Create(Host);
                    foreach(int id in attackers) Runner.Require(Tribes.AssignUnit(army,id),"wave two");
                    Runner.Require(Tribes.AttackBuilding(army,second),"attack two");
                    AcceptLog.Info($"CASTLE_SECOND_ATTACK t={tick} target={second} occupied=2/2");
                }
                bool live = BuildingAccess.TryGetById(second,out GameBuilding* b,out _) &&
                    b->r_GlobalId==secondIdentity && b->r_AliveState==AliveState.IsAlive;
                if (live && dt>620 && b->r_CurrentHealth<secondHp) secondHit=true;
                if (!live && secondLoss==0)
                {
                    Runner.Require(secondHit,"second tower vanished without attack");
                    secondLoss=tick;
                    var home=Players.GetPlayerKeepDoorPosition(Host);
                    Runner.Require(Tribes.IssueMoveHereCommand(army,(int)home.X,(int)home.Y),"retreat two");
                    AcceptLog.Info($"CASTLE_SECOND_LOSS t={tick}");
                    for(int i=4;i<6;i++) extra[i]=Spawn(Ai,gx,gy,eChimps.CHIMP_TYPE_XBOWMAN);
                }
                Runner.Require(dt<12000 && (secondLoss!=0 || dt<4000), "second siege timeout");
                if(secondLoss==0 || tick<secondLoss+20) return;
                if(tick==secondLoss+20) for(int i=4;i<6;i++) Enlist(i,groups[0]);
                int left=0, present=0;
                for(int i=0;i<16;i++)
                {
                    int id=i<10?guards[i]:i<14?reinforcements[i-10]:extra[i-10];
                    uint global=i<10?identities[i]:i<14?fresh[i-10]:extraIds[i-10];
                    Runner.Require(UnitAccess.TryGetById(id,out GameUnit* u,out _) && UnitAccess.IsReallyAlive(u) &&
                        u->r_GlobalId==global && (u->r_TribeId==groups[0] || u->r_TribeId==groups[1]), "wave two guard "+i);
                    bool first=u->r_TribeId==groups[0];
                    if(first) left++;
                    if(Math.Abs(u->r_CurrentTilePositionX-(first?gx:gx+6))<=2 && Math.Abs(u->r_CurrentTilePositionY-gy)<=2) present++;
                }
                if(tick==secondLoss+20) Runner.Require(left==9,"second imbalance");
                if(tick%480==0) AcceptLog.Info($"CASTLE_SECOND_RECOVERY t={tick} left={left} present={present}");
                if(left!=8 || present!=16 || tick<secondLoss+500) return;
                Runner.Require(Building(Tower,eStructs.STRUCT_TOWER3)->r_GlobalId==towerGlobal,"replacement lost");
                AcceptLog.Info($"CASTLE_SECOND_DONE t={tick} guards=8/8 present={present}");
                Done=true;
            }

            private void Enlist(int i,int group)
            {
                Runner.Require(UnitAccess.TryGetById(extra[i],out GameUnit* u,out _) && UnitAccess.IsReallyAlive(u) &&
                    Tribes.AssignUnit(group,extra[i]),"reinforcement "+i);
                extraIds[i]=u->r_GlobalId;
                u->r_AITribeRole=1;
                u->r_AIState=0;
            }

            internal int Spawn(int owner, int tx, int ty, eChimps type)
            {
                int id = (int)GameUnitManagerAPI.Instance.CreateUnitLocal(owner, owner, tx, ty,
                    Map.GetTileHeight(Map.GetTileId(tx,ty)), type);
                Runner.Require(id > 0, "spawn " + type);
                return id;
            }

            internal bool Clear(int tx, int ty)
            {
                if (!Map.IsTileInsideMapBounds(tx,ty)) return false;
                int height = Map.GetTileHeight(Map.GetTileId(tx,ty));
                for (int j = -2; j <= 13; j++)
                for (int i = -14; i <= 15; i++)
                {
                    if (!Map.IsTileInsideMapBounds(tx+i,ty+j)) return false;
                    int tile = Map.GetTileId(tx+i,ty+j);
                    if (Map.GetTileHeight(tile) != height || !Map.IsTileWalkableAndUnoccupied(tile) ||
                        Map.GetTileBuildingId(tile) != 0 || Map.GetTilePropertyFlag(tile) != TilePropertyFlag.IsLand) return false;
                }
                return true;
            }

            internal int Place(int tx, int ty, eMappers mapper, int owner = Ai)
            {
                GameBuildingManagerAPI.Instance.CreatePrefab(owner,tx,ty,mapper,BuildingScales.GetScale(mapper),
                    WorldActions.AutomaticSpriteVariation,true,true);
                int id = Map.GetTileBuildingId(Map.GetTileId(tx,ty));
                AcceptLog.Info($"CASTLE_BUILD {mapper} at={tx},{ty} id={id}");
                Runner.Require(id > 0, "placement " + mapper);
                return id;
            }

            private void Build()
            {
                Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer && Players.IsAIPlayer(Ai), "expected AI in MP");
                var runtime = GameSteps.FindType("BugfixesAndQoL.AiCastleLogistics");
                foreach (string key in new[] { "postsReady", "oxReady", "postsActive", "oxActive", "postsAgreed", "oxAgreed" })
                    Runner.Require((bool)runtime.GetField(key, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null), key);
                Runner.Require(Players.TryGetPlayerResourcesById(Ai, out GamePlayerResources* r), "AI resources");
                Runner.Require(Players.GetAIDefensivePositionCount(Ai,Kind) == 0, "existing crossbows");
                if (automatic) { ReadPlannedTowers(r); return; }
                for (int radius = roofTest || (reserve && !pressure) ? 100 : 30; radius <= 135 && x == 0; radius += 2)
                for (int dx = -radius; dx <= radius && x == 0; dx += 2)
                for (int dy = -radius; dy <= radius && x == 0; dy += Math.Abs(dx) == radius ? 2 : 2*radius)
                {
                    int tx = (int)r->r_KeepTilePositionX+dx, ty = (int)r->r_KeepTilePositionY+dy;
                    if (Clear(tx,ty) && (!roofTest || HasRetreat(tx,ty))) { x=tx; y=ty; }
                }
                Runner.Require(x > 0, "flat parcel missing");
                var range = GameBuildingManagerAPI.Instance.KeepProximityOverride;
                int saved = range.GetValue();
                try
                {
                    range.SetValue(Map.GetCurrentMapSize());
                    Tower = Place(x,y,eMappers.MAPPER_TOWER3);
                    if (roofTest)
                    {
                        second = Place(x,y+5,eMappers.MAPPER_TOWER3);
                        return;
                    }
                    quarry = Place(x-12,y,eMappers.MAPPER_QUARRY);
                    ox = Place(x-10,y+9,eMappers.MAPPER_OXENBASE);
                }
                finally { range.SetValue(saved); }
            }

            private GameBuilding* Building(int id, eStructs type)
            {
                Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* b, out _) &&
                    b->r_PlayerIdOwner == Ai && b->r_BuildingType == type && b->r_AliveState == AliveState.IsAlive,
                    "invalid " + type + "/" + id);
                return b;
            }

            private void Prepare()
            {
                GameBuilding* tower = Building(Tower,TowerType);
                towerGlobal = tower->r_GlobalId;
                hp = tower->r_CurrentHealth;
                Runner.Require(hp > 0, "no tower health");
                if (roofTest)
                {
                    PrepareRoofs();
                    return;
                }
                CheckDemand();
                gx = x+2;
                gy = y+10;
                if (reserve) FindRearPosts();
                posts[0] = Map.GetTileId(gx,gy);
                posts[1] = Map.GetTileId(gx+6,gy);
                posts[2] = Map.GetTileId(x+2,y+2);
                Runner.Require(Map.GetTileBuildingId(posts[2]) == Tower && Map.HasTilePropertyFlag(posts[2],TilePropertyFlag.IsElevated), "roof");
                for (int i = 0; i < guards.Length; i++)
                    guards[i] = Spawn(Ai, i >= 10 ? x+2 : i < 8 ? gx : gx+6, i < 10 ? gy : y+2, eChimps.CHIMP_TYPE_XBOWMAN);
                Ready = true;
            }

            private void Assign()
            {
                var slots = Players.GetAIDefensivePositionTileIds(Ai,Kind);
                slots.Clear();
                for (int i = 0; i < groups.Length; i++)
                {
                    Runner.Require(!Tribes.TryResolveAITribeStorageRole(Ai,(AITribeStorageRole16)((int)First+i),out GameTribe* _), "occupied post");
                    slots[i] = (uint)posts[i];
                    groups[i] = (int)Tribes.Create(Ai);
                    Runner.Require(Tribes.SetAITribeStorageRole(Ai,(AITribeStorageRole16)((int)First+i),groups[i]), "post setup");
                }
                Runner.Require(Players.SetAIDefensivePositionCount(Ai,Kind,3), "post count");
                for (int i = 0; i < guards.Length; i++)
                {
                    Runner.Require(UnitAccess.TryGetById(guards[i],out GameUnit* u,out _) && UnitAccess.IsReallyAlive(u), "guard");
                    identities[i] = u->r_GlobalId;
                    Runner.Require(Tribes.AssignUnit(groups[i < 8 ? 0 : i < 10 ? 1 : 2],guards[i]), "group");
                    u->r_AITribeRole = 1;
                    u->r_AIState = 0;
                }
            }

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate int NativeDemand(IntPtr manager, int player);

            private void CheckDemand()
            {
                var q = Building(quarry,eStructs.STRUCT_QUARRY);
                var pile = Building(q->r_StoneQuarry_StockPileBuildingId,eStructs.STRUCT_QUARRYPILE);
                var tether = Building(ox,eStructs.STRUCT_OXEN_BASE);
                Runner.Require(Players.TryGetPlayerResourcesById(Ai,out GamePlayerResources* r), "owner");
                var yard = Building((int)r->r_FirstGoodsyardId,eStructs.STRUCT_GOODS_YARD);
                var saved = *pile;
                var old = *q;
                ushort previous = tether->r_OxTetherAssignedQuarryId;
                uint wanted = r->r_AIQuarryNeedingOxTetherId;
                IntPtr module = IntPtr.Zero;
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName,"CrusaderDE.dll",StringComparison.OrdinalIgnoreCase)) module = m.BaseAddress;
                Runner.Require(module != IntPtr.Zero && Marshal.ReadInt32(module,0x2DD30) == 0x245C8948, "unexpected native demand entry");
                var ask = Marshal.GetDelegateForFunctionPointer<NativeDemand>(module + 0x2DD30);
                int Decision() => ask(module + 0x404C950,Ai) == 0 ? 0 : (int)r->r_AIQuarryNeedingOxTetherId;
                try
                {
                    tether->r_OxTetherAssignedQuarryId = (ushort)quarry;
                    q->r_StoneQuarryAssignedOxTether1Id = (ushort)ox;
                    pile->r_TilePositionYBegin = yard->r_TilePositionYBegin;
                    pile->r_TilePositionXBegin = (ushort)(yard->r_TilePositionXBegin+8);
                    pile->r_StoneBlocksAmount = 20;
                    int near = Decision();
                    pile->r_StoneBlocksAmount = 24;
                    int atLimit = Decision();
                    pile->r_StoneBlocksAmount = 25;
                    int aboveLimit = Decision();
                    Runner.Require(atLimit==0 && aboveLimit==quarry, "near second ox threshold");
                    pile->r_StoneBlocksAmount = 31;
                    int backlog = Decision();
                    pile->r_TilePositionXBegin += 45;
                    pile->r_StoneBlocksAmount = 20;
                    int far = Decision();
                    pile->r_StoneBlocksAmount = 0;
                    int clear = Decision();
                    tether->r_OxTetherAssignedQuarryId = 0;
                    int first = Decision();
                    AcceptLog.Info($"CASTLE_DEMAND q={quarry} short={near} at24={atLimit} at25={aboveLimit} backlog={backlog} long={far} clear={clear} first={first}");
                    Runner.Require(near == 0 && backlog == quarry && far == quarry && clear == 0 && first == quarry, "native demand");
                }
                finally
                {
                    *pile = saved;
                    *q = old;
                    tether->r_OxTetherAssignedQuarryId = previous;
                    r->r_AIQuarryNeedingOxTetherId = wanted;
                }
            }
        }
    }
}
