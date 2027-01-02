using System;
using System.Collections.Generic;
using System.Reflection;
using APIShared;
using APIShared.Simulation;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;
using Unit = SHCDESE.Interop.eChimps;

namespace InGameTestFramework
{
    internal static partial class PairedResyncSteps
    {
        private static CampaignProbe offensive;
        private static void RegisterCampaign()
        {
            Runner.Register("Campaign.Arm", step => GameSteps.Do(() =>
            {
                bool control = step.Arg(0,"") == "control";
                offensive = new CampaignProbe(control) { Mode = step.Arg(0,"") };
                if (offensive.LadderScenario) Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"campaign-ladder",offensive.BeforeLadder,out string status,440),status);
                if (control) Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"campaign-control",offensive.Before,out string note,440),note);
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"campaign",offensive.Tick,out string why,460),why);
            }));
            Runner.Register("Campaign.View", CampaignView);
        }

        private static IEnumerable<Wait> CampaignView(Step step)
        {
            int view = step.Int(0);
            yield return new Until("campaign",()=>offensive.Error != null || (view==1 ? offensive.Done : view==2 ? offensive.Mounted : view==3 ? offensive.Arrived : offensive.Rally));
            Runner.Require(offensive.Error == null,offensive.Error);
            if (offensive.LadderScenario) offensive.ShowLadder();
            else GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(offensive.Keep);
            yield return new Delay(800);
        }

        private sealed unsafe partial class CampaignProbe
        {
            private const int A = 4, D = 3;
            private static GameTileManagerAPI Map => GameTileManagerAPI.Instance;
            private static GamePlayerManagerAPI P => GamePlayerManagerAPI.Instance;
            internal bool Rally, Done;
            internal string Mode;
            private long sourceSession;
            private uint camp,attempt;
            private bool resumed;
            internal int Keep;
            internal string Error;
            private int x,y,r,last = -1,firstHole,firstCross;
            private bool closed,advanced,storm,shot;
            private readonly HashSet<uint> outside = new HashSet<uint>(), gap = new HashSet<uint>();
            private readonly List<int> ring = new List<int>();

            private bool Wall(int t) => Map.HasTilePropertyFlag(t,TilePropertyFlag.IsWall) &&
                (Map.GetTilePlayerOwnerId(t)&7)+1 == D;

            private void Enclose()
            {
                var door = P.GetPlayerKeepDoorPosition(D);
                Keep = P.GetPlayerKeepId(D);
                var center = P.GetPlayerKeepPosition(D);
                var bm = GameBuildingManagerAPI.Instance;
                var range = bm.KeepProximityOverride;
                int saved = range.GetValue();
                try
                {
                    range.SetValue(Map.GetCurrentMapSize());
                    for (int radius = 11; radius <= 26; radius++)
                    for (int i = -4; i <= 4; i += 2)
                    for (int j = -4; j <= 4; j += 2)
                    {
                        x = center.X+i; y = center.Y+j; r = radius;
                        if (Math.Max(Math.Abs(door.X-x),Math.Abs(door.Y-y)) >= r-1) continue;
                        ring.Clear();
                        for (int a=-r;a<=r;a++)
                        for (int b=-r;b<=r;b+=Math.Abs(a)==r ? 1 : 2*r) ring.Add(Map.GetTileId(x+a,y+b));
                        if (!ring.TrueForAll(t=>Map.IsValidTileId(t) && Map.GetTileBuildingId(t)==0 &&
                            Map.GetTilePropertyFlag(t)==TilePropertyFlag.IsLand && Map.GetTileVegetationId(t)==0 &&
                            Map.IsTileWalkableAndUnoccupied(t))) continue;
                        foreach (int t in ring)
                        {
                            int ty = Map.MapColumnLookupTable[t], tx = Map.GetTileXFromTileIdAndY(t,ty);
                            if (P.GetGoodAmount(D,eGoods.STORED_STONE_BLOCKS)<10) P.TryAddGood(D,eGoods.STORED_STONE_BLOCKS,25);
                            bm.CreateWall(D,tx,ty,tx,ty,eMappers.MAPPER_WALL);
                            Runner.Require(Wall(t),$"wall refused {tx},{ty}");
                        }
                        if (SwarmScenario)
                        {
                            P.TryAddGood(D,eGoods.STORED_STONE_BLOCKS,25);
                            bm.CreateWall(D,x-r+1,y+8,x-r+6,y+8,eMappers.MAPPER_STAIR);
                        }
                        AcceptLog.Info($"CAMPAIGN ring={ring.Count} center={x},{y} door={door.X},{door.Y} radius={r}");
                        return;
                    }
                    throw new InvalidOperationException($"no free perimeter at {center.X},{center.Y}");
                }
                finally { range.SetValue(saved); }
            }

            private bool Connected()
            {
                var home = P.GetPlayerKeepDoorPosition(A);
                var goal = P.GetPlayerKeepDoorPosition(D);
                var path = GamePathingManagerAPI.Instance;
                int h = path.GetPathComponentId(home.X,home.Y), g = path.GetPathComponentId(goal.X,goal.Y);
                Runner.Require(h > 0 && g > 0,"keep components");
                return path.ArePathComponentsConnected(A,h,g);
            }

            internal void Tick(int tick)
            {
                if (monitor != null) { monitor.Dispose(); monitor=null; }
                if (tick < 20 || Done || Error != null) return;
                try
                {
                    Runner.Require(P.TryGetPlayerResourcesById(A,out GamePlayerResources* a),"attack AI");
                    Runner.Require(P.TryGetPlayerResourcesById(D,out GamePlayerResources* d),"defense AI");
                    if (Mode=="save" && Rally && !resumed && FrameworkPlugin.LastContext.SessionId!=sourceSession)
                    {
                        Runner.Require(a->r_AISiegeState==2 && a->r_SiegeAttackTargetPlayerId==D &&
                            a->r_SiegeReferenceTileId==camp && a->r_AISiegeAttempts==attempt &&
                            ring.TrueForAll(Wall) && !Connected(),"wrong loaded campaign");
                        var loadedAi=GameAIManagerAPI.Instance.GetAICArray().GetValuePointer((int)a->r_AILordMinusOne-1);
                        AcceptLog.Info($"CAMPAIGN loaded profile trigger={loadedAi->siege_trigger_level} delay={loadedAi->siege_soften_up_delay} troop={loadedAi->siege_storm_troop}");
                        resumed=true;
                        AcceptLog.Info($"CAMPAIGN loaded t={tick} camp={camp} attempt={attempt} storm={a->r_AICurrentSiegeStormUnitCount}");
                    }
                    if (tick == 20)
                    {
                        new NaturalSiege(false).Economy(a,d);
                        var ai = GameAIManagerAPI.Instance.GetAICArray().GetValuePointer((int)a->r_AILordMinusOne-1);
                        ai->siege_trigger_level=20;
                        ai->siege_soften_up_delay=6;
                        ai->siege_storm_amount=30;
                        if (SwarmScenario) ai->siege_storm_tribes=1; // Reserve the second slot for the test group.
                        ai->siege_ladder_amount=ai->siege_tunnel_amount=ai->siege_assasin_amount=0;
                        ai->siege_troops_on_site_percent=65;
                        if (Mode=="save")
                        {
                            // Make the crossing observable even after the first casualties.
                            // The controller counts all offensive roles towards the trigger.
                            ai->siege_trigger_level=32;
                            ai->siege_herring_amount=ai->siege_moat_amount=ai->siege_shock_amount=0;
                            ai->siege_cover_amount=ai->siege_wall_amount=0;
                            ai->siege_reserve_amount=3;
                        }
                    }
                    if (tick == 300) Enclose();
                    if (tick == 600)
                    {
                        var type = GameSteps.FindType("BugfixesAndQoL.AiCastleLogistics");
                        Runner.Require((bool)type.GetProperty("SiegeEnabled",BindingFlags.NonPublic|BindingFlags.Static).GetValue(null),"siege hooks");
                        Runner.Require(ring.TrueForAll(Wall) && !Connected(),"not enclosed");
                        closed = true;
                    }
                    if (LadderScenario && Rally) { LadderAndSuccession(tick,a,d); return; }
                    if (control) Control(tick,a);
                    if (Done || !closed || tick%2 != 0) return;
                    int phase = (int)a->r_AISiegeState;
                    if (phase != last || tick%2000==0)
                    {
                        AcceptLog.Info($"CAMPAIGN t={tick} phase={phase} foe={a->r_SiegeAttackTargetPlayerId} camp={a->r_SiegeRallyTileX},{a->r_SiegeRallyTileY} storm={a->r_AICurrentSiegeStormUnitCount} army={a->N00004015} wall={ring.FindAll(Wall).Count} path={Connected()}");
                        last=phase;
                    }
                    if (!Rally && phase==2 && a->r_SiegeAttackTargetPlayerId==D && a->r_SiegeReferenceTileId>0)
                    {
                        Runner.Require(!Connected() && ring.TrueForAll(Wall),"premature gap");
                        if (Mode=="save") Runner.Require(a->r_AICurrentSiegeStormUnitCount>=10,"insufficient storm force");
                        sourceSession=FrameworkPlugin.LastContext.SessionId;
                        camp=a->r_SiegeReferenceTileId;
                        attempt=a->r_AISiegeAttempts;
                        Rally=true;
                    }
                    if (Mode=="save" && resumed)
                        Runner.Require(phase>=2 && phase<=6 && a->r_AISiegeAttempts==attempt,"first expedition ended");
                    if (Rally && phase>=2 && phase<=6) Runner.Require(a->r_SiegeAttackTargetPlayerId==D,"retarget");
                    if (Rally && (phase==3 || phase==4)) advanced=true;
                    if (advanced && phase==5) storm=true;
                    if (advanced && !shot)
                    {
                        foreach (ref var p in GameProjectileManagerAPI.Instance.GetProjectilesAsSpan())
                            if (p.r_AliveState==AliveState.IsAlive && p.r_ProjectileType==ProjectileType.CatapultRocks &&
                                UnitAccess.TryGetById(p.r_SourceUnitId,out GameUnit* u,out _) && u->r_ControllableForPlayerId==A)
                            { shot=true; AcceptLog.Info($"CAMPAIGN shot t={tick} source={u->r_GlobalId}"); break; }
                    }
                    if (advanced && firstHole==0 && !ring.TrueForAll(Wall))
                    {
                        firstHole=tick;
                        AcceptLog.Info($"CAMPAIGN breach t={tick} tile={ring.Find(t=>!Wall(t))}");
                    }
                    if (Rally && (tick%40==0 || firstHole>0))
                    foreach (ref var u in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                    {
                        if (u.r_ControllableForPlayerId!=A || u.r_UnitChimp!=Unit.CHIMP_TYPE_ARAB_SWORDSMAN ||
                            !UnitAccess.IsReallyAlive(in u)) continue;
                        int dx=u.r_CurrentTilePositionX, dy=u.r_CurrentTilePositionY;
                        int distance=Math.Max(Math.Abs(dx-x),Math.Abs(dy-y));
                        uint key=u.r_GlobalId;
                        if (distance>r && u.r_AITribeRole>=11 && u.r_AITribeRole<=20) outside.Add(key);
                        if (firstHole==0 || !outside.Contains(key)) continue;
                        if (distance==r && !Wall(Map.GetTileId(dx,dy)) && gap.Add(key))
                            AcceptLog.Info($"CAMPAIGN gap t={tick} uid={key} xy={dx},{dy}");
                        if (distance<r && gap.Contains(key) && firstCross==0 && Connected())
                        {
                            firstCross=tick;
                            AcceptLog.Info($"CAMPAIGN inside t={tick} uid={key} xy={dx},{dy} phase={phase} shot={shot} storm={storm}");
                        }
                    }
                    if (firstCross>0 && phase==6 && tick>=firstCross+20)
                    {
                        if (Mode=="save") Runner.Require(resumed && a->r_AISiegeAttempts==attempt && shot && storm,"continued siege");
                        AcceptLog.Info($"CAMPAIGN PASS t={tick} gap={firstHole} crossing={firstCross}");
                        Done=true;
                    }
                    Runner.Require(tick<29000,"no crossing");
                }
                catch(Exception e) { Error=tick+" "+e; AcceptLog.Info("CAMPAIGN FAIL "+Error); }
            }
        }
    }
}
