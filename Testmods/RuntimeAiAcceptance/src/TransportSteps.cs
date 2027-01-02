using System;
using System.Collections.Generic;
using APIShared;
using APIShared.Simulation;
using R3;
using SHCDESE.API;
using SHCDESE.EventAPI;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class RuntimeAiSteps
    {
        private static int closeQuarry;

        private static IEnumerable<Wait> Near(Step step)
        {
            Runner.Require(!FrameworkPlugin.LastContext.IsSave && !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer &&
                GamePlayerManagerAPI.Instance.IsLocalPaused(), "paused skirmish required");
            ResolveEngineMonitor();
            lock(engine) closeQuarry=PlaceNear();
            GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(closeQuarry);
            foreach(Wait wait in GameSteps.Pause(new Step { Id=step.Id+"-start", Args=new[]{"off"} })) yield return wait;
            yield return new Delay(800);
            foreach(Wait wait in GameSteps.Pause(new Step { Id=step.Id+"-stop", Args=new[]{"on"} })) yield return wait;
        }

        private static unsafe int PlaceNear()
        {
            var players=GamePlayerManagerAPI.Instance;
            var map=GameTileManagerAPI.Instance;
            var manager=GameBuildingManagerAPI.Instance;
            Runner.Require(players.TryGetPlayerResourcesById(2,out GamePlayerResources* owner) && players.IsAIPlayer(2), "AI missing");
            Runner.Require(BuildingAccess.TryGetById((int)owner->r_FirstGoodsyardId,out GameBuilding* yard,out _) &&
                yard->r_BuildingType==eStructs.STRUCT_GOODS_YARD, "no yard");
            for(int radius=19;radius>=9;radius--)
            for(int dx=-radius;dx<=radius;dx++)
            for(int dy=-radius;dy<=radius;dy++)
            {
                if(Math.Max(Math.Abs(dx),Math.Abs(dy))!=radius || dx>13 || dy>12) continue;
                int x=yard->r_TilePositionXBegin+dx,y=yard->r_TilePositionYBegin+dy;
                bool clear=map.IsTileInsideMapBounds(x,y);
                if(!clear) continue;
                int height=map.GetTileHeight(map.GetTileId(x,y));
                for(int i=0;clear && i<=6;i++)
                for(int j=0;clear && j<=7;j++)
                {
                    if(!map.IsTileInsideMapBounds(x+i,y+j)) { clear=false; break; }
                    int tile=map.GetTileId(x+i,y+j);
                    clear=map.GetTileHeight(tile)==height && map.IsTileWalkableAndUnoccupied(tile) &&
                        map.GetTileBuildingId(tile)==0 && map.GetTilePropertyFlag(tile)==TilePropertyFlag.IsLand;
                }
                if(!clear) continue;
                manager.CreatePrefab(2,x,y,eMappers.MAPPER_QUARRY,BuildingScales.GetScale(eMappers.MAPPER_QUARRY),
                    WorldActions.AutomaticSpriteVariation,true,true);
                int id=map.GetTileBuildingId(map.GetTileId(x,y));
                Runner.Require(id>0,"quarry placement failed");
                AcceptLog.Info($"OX_SITE q={id} at={x},{y} yard={yard->r_TilePositionXBegin},{yard->r_TilePositionYBegin} aiv={owner->r_AIVVillageSlotIndex}");
                return id;
            }
            throw new StepFailure($"no flat near site at {yard->r_TilePositionXBegin},{yard->r_TilePositionYBegin}");
        }

        private static IEnumerable<Wait> Transport(Step step)
        {
            bool near=step.Arg(2,"")=="near";
            Runner.Require(FrameworkPlugin.LastContext.IsSave != near && !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "SP save only");
            ResolveEngineMonitor();
            var run = new OxRun(step.Arg(0), step.Int(1),near);
            lock (engine) run.Setup();
            using (UnitR3EventHooks.OnQuarryOxDropOffStone.Observable.Subscribe(e => run.Unload(e.UnitId)))
            {
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"ox-trace",run.Tick,out string why,460),why);
                try
                {
                    foreach (Wait wait in GameSteps.Pause(new Step { Id = step.Id+"-run", Args = new[] { "off" } }))
                        yield return wait;
                    yield return new Until("quarry interval", () => run.Done);
                    Runner.Require(run.Error == null, run.Error ?? "");
                }
                finally { run.Done = true; }
            }
        }

        private sealed unsafe class OxRun
        {
            private const int Player = 2;
            private readonly string mode;
            private readonly int duration;
            private readonly List<int> quarries = new List<int>();
            private readonly Dictionary<int,uint> originalIds=new Dictionary<int,uint>();
            private readonly HashSet<uint> bases = new HashSet<uint>();
            private int firstNew, intercepted, lost, start = -1, delivered, samples, labor, waiting, peak, newBases, lastCount;
            internal volatile bool Done;
            internal string Error;
            private readonly bool near;
            internal OxRun(string mode, int duration, bool near) { this.near=near; this.mode = mode; this.duration = duration; }

            internal void Setup()
            {
                var runtime = GameSteps.FindType("BugfixesAndQoL.AiCastleLogistics");
                var settings = runtime.GetField("settings", TacticsFields).GetValue(null);
                Runner.Require((bool)settings.GetType().GetProperty("EnableAiDynamicOxen").GetValue(settings) == (mode=="on") &&
                    (bool)runtime.GetField("oxActive", TacticsFields).GetValue(null) &&
                    (bool)runtime.GetField("oxReady", TacticsFields).GetValue(null), "supply mode");
                var manager = GameBuildingManagerAPI.Instance;
                var all = manager.GetBuildingsAsSpan();
                var players = GamePlayerManagerAPI.Instance;
                Runner.Require(players.TryGetPlayerResourcesById(Player, out GamePlayerResources* owner) && players.IsAIPlayer(Player), "AI missing");
                Runner.Require(owner->r_FirstGoodsyardId>0 && owner->r_FirstGoodsyardId<=all.Length, "invalid goods yard");
                ref var yard = ref all[(int)owner->r_FirstGoodsyardId-1];
                Runner.Require(yard.r_PlayerIdOwner==Player && yard.r_BuildingType==eStructs.STRUCT_GOODS_YARD,"goods yard owner");
                var remove = new List<int>();
                for (int i=0; i<all.Length; i++)
                {
                    ref var b = ref all[i];
                    if (b.r_PlayerIdOwner != Player || b.r_AliveState != AliveState.IsAlive) continue;
                    if (b.r_BuildingType == eStructs.STRUCT_OXEN_BASE) bases.Add(b.r_GlobalId);
                    if (b.r_BuildingType != eStructs.STRUCT_QUARRY) continue;
                    quarries.Add(i+1);
                    originalIds.Add(i+1,b.r_GlobalId);
                    Runner.Require(b.r_StoneQuarry_StockPileBuildingId>0 && b.r_StoneQuarry_StockPileBuildingId<=all.Length, "missing pile");
                    ref var pile = ref all[b.r_StoneQuarry_StockPileBuildingId-1];
                    Runner.Require(pile.r_BuildingType==eStructs.STRUCT_QUARRYPILE && pile.r_PlayerIdOwner==Player,"foreign pile");
                    int distance = Math.Max(Math.Abs(pile.r_TilePositionXBegin-yard.r_TilePositionXBegin),
                        Math.Abs(pile.r_TilePositionYBegin-yard.r_TilePositionYBegin));
                    if(near) Runner.Require(i+1==closeQuarry && distance==13,"short route changed");
                    else Runner.Require(distance==50 || distance==60 || distance==58,"long route changed");
                    pile.r_StoneBlocksAmount = near ? 26u : 15u;
                    AcceptLog.Info($"OX_SETUP {mode} q={i+1} distance={distance} waiting={pile.r_StoneBlocksAmount} workers={b.r_TotalCurrentWorkers} bases={b.r_StoneQuarryAssignedOxTether1Id}/{b.r_StoneQuarryAssignedOxTether2Id}/{b.r_StoneQuarryAssignedOxTether3Id}");
                    if(near) continue;
                    remove.Add(b.r_StoneQuarryAssignedOxTether2Id);
                    remove.Add(b.r_StoneQuarryAssignedOxTether3Id);
                }
                Runner.Require(near ? quarries.Count==1 && bases.Count<=1 : bases.Count==9 && quarries.Count==3 && new HashSet<int>(remove).Count==6, "fixture changed");
                foreach (int id in remove)
                    Runner.Require(id>0 && bases.Contains(all[id-1].r_GlobalId) && manager.DeleteBuildingSafe(id), "remove base");
                AcceptLog.Info($"OX_COST {manager.GetDefaultCost(eStructs.STRUCT_OXEN_BASE)}");
            }

            internal void Unload(int id)
            {
                if (!Done && start >= 0 && UnitAccess.TryGetById(id, out GameUnit* unit, out _) &&
                    unit->r_ControllableForPlayerId == Player && unit->r_UnitChimp==eChimps.CHIMP_TYPE_QUARRY_OX) delivered++;
            }

            // The save contains an active enemy army. Keep attacks off the three
            // deposits without changing teams (an alliance ends this two-AI match).
            private void ClearRaiders()
            {
                var units = GameUnitManagerAPI.Instance;
                var all = units.GetUnitsAsSpan();
                var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                for(int i=0;i<all.Length;i++)
                {
                    if (all[i].r_ControllableForPlayerId!=1 || all[i].r_AliveState!=AliveState.IsAlive) continue;
                    var type=all[i].r_UnitChimp;
                    if (!(type>=eChimps.CHIMP_TYPE_ARCHER && type<=eChimps.CHIMP_TYPE_ENGINEER ||
                        type>=eChimps.CHIMP_TYPE_ARAB_BOW && type<=eChimps.CHIMP_TYPE_BEDOUIN_DEMOLISHER ||
                        type>=eChimps.CHIMP_TYPE_CATAPULT && type<=eChimps.CHIMP_TYPE_MANGONEL ||
                        type>=eChimps.CHIMP_TYPE_SIEGE_TOWER && type<=eChimps.CHIMP_TYPE_BALLISTA ||
                        type==eChimps.CHIMP_TYPE_MONK || type==eChimps.CHIMP_TYPE_TUNNELER)) continue;
                    foreach(int q in quarries)
                    {
                        if (Math.Abs(all[i].r_CurrentTilePositionX-buildings[q-1].r_TilePositionXBegin)>32 ||
                            Math.Abs(all[i].r_CurrentTilePositionY-buildings[q-1].r_TilePositionYBegin)>32) continue;
                        if(UnitAccess.TryGetById(i+1,out GameUnit* raider,out _) && raider->r_GlobalId==all[i].r_GlobalId &&
                            UnitAccess.IsReallyAlive(raider))
                        {
                            units.KillUnit(i+1);
                            intercepted++;
                        }
                        break;
                    }
                }
            }

            internal void Tick(int tick)
            {
                if (Done) return;
                try
                {
                    if (start < 0) start = tick;
                    int elapsed = tick-start;
                    if (elapsed % 20 != 0) return;
                    var all = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                    if (!near && elapsed%100==0) ClearRaiders();
                    int forts=0, count=0, workers=0, backlog=0, buildings=0, assigned=0, miners=0;
                    for (int i=0; i<all.Length; i++)
                    {
                        ref var b = ref all[i];
                        if (b.r_PlayerIdOwner != Player || b.r_AliveState != AliveState.IsAlive) continue;
                        buildings++;
                        if (b.r_BuildingType>=eStructs.STRUCT_TOWER1 && b.r_BuildingType<=eStructs.STRUCT_TOWER5 ||
                            b.r_BuildingType==eStructs.STRUCT_GATEHOUSE || b.r_BuildingType==eStructs.STRUCT_GATE_MAIN ||
                            b.r_BuildingType==eStructs.STRUCT_GATE_INNER) forts++;
                        if (b.r_BuildingType != eStructs.STRUCT_OXEN_BASE) continue;
                        count++;
                        workers+=b.r_TotalCurrentWorkers;
                        if (bases.Add(b.r_GlobalId))
                        {
                            newBases++;
                            if (newBases==1) firstNew=elapsed;
                        }
                        if (quarries.Contains(b.r_OxTetherAssignedQuarryId)) assigned++;
                    }
                    foreach (int id in quarries)
                    {
                        ref var q = ref all[id-1];
                        if (q.r_BuildingType != eStructs.STRUCT_QUARRY || q.r_AliveState != AliveState.IsAlive || q.r_GlobalId!=originalIds[id])
                        {
                            if ((lost & (1 << quarries.IndexOf(id))) == 0)
                                AcceptLog.Info($"OX_LOST t={elapsed} q={id}");
                            lost |= 1 << quarries.IndexOf(id);
                            continue;
                        }
                        Runner.Require(q.r_StoneQuarry_StockPileBuildingId>0 && q.r_StoneQuarry_StockPileBuildingId<=all.Length, "lost pile");
                        miners += q.r_TotalCurrentWorkers;
                        backlog += (int)all[q.r_StoneQuarry_StockPileBuildingId-1].r_StoneBlocksAmount;
                    }
                    samples++; labor+=workers; waiting+=backlog; peak=Math.Max(peak,backlog);
                    if (elapsed%2000==0 || count!=lastCount)
                    {
                        Runner.Require(GamePlayerManagerAPI.Instance.TryGetPlayerResourcesById(Player,out GamePlayerResources* owner),"AI missing");
                        AcceptLog.Info($"OX_TRACE {mode} t={elapsed} bases={count} assigned={assigned} built={newBases} workers={workers} miners={miners} pile={backlog} delivered={delivered} stone={owner->r_TotalGoodsStoneBlocks} wood={owner->r_TotalGoodsWoodPlanks} buildings={buildings} labor={labor} waiting={waiting} samples={samples} peak={peak} lostMask={lost} blocked={intercepted} ready={owner->r_ReadyPeasants} forts={forts} firstNew={firstNew}");
                    }
                    lastCount=count;
                    if (elapsed>=duration)
                    {
                        Runner.Require(newBases>0 && count<=10 && assigned<=quarries.Count*3, "construction limits");
                        Runner.Require(delivered>(near?0:12) && assigned>0 && lost==0, $"incomplete transport delivered={delivered} assigned={assigned} lost={lost}");
                        Done=true;
                    }
                }
                catch(Exception e) { Error=e.ToString(); Done=true; }
            }
        }
    }
}
