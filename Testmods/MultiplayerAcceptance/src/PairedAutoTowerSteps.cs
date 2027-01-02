using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using APIShared;
using APIShared.Economy;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class LobbySteps
    {
        private static IEnumerable<Wait> PlanTowers(Step step)
        {
            Runner.Require(LobbyReady() && Lobby.currentLobby.isHost && HumanMembers()==2,"two peers");
            string profile=Path.GetDirectoryName(ConfigSettings.GetSavesPath().TrimEnd(Path.DirectorySeparatorChar));
            string folder=Path.Combine(profile,"CustomLords",StableLord);
            VerifyStableFile(Path.Combine(folder,StableLord+".lordjson"),"E20D0BDA6B1AC9D97F9A1E2BDE3F26EAC6385C5D49F84BE92915E32152463348");
            VerifyStableFile(Path.Combine(folder,StableLord+".aivjson"),"733FCBA924438DC3142EAC8A0326376DE9DD422A0FE0EC2A2F8B7068574A5606");
            var added=new Platform_Multiplayer.MPLobbyMember[1];
            foreach (var wait in AddCustomLord(Lobby,StableLord,rows=>rows.Length==1 && !rows[0].lord.workshop,
                "local template missing","tower fixture joined",added)) yield return wait;
            Runner.Require(StablePlayerId(added[0])==3,"AI must be player 3");
            var info=Lobby.AIVs[2];
            var source=info.aivs.Single();
            var raw=source.data;
            int count=2+raw[1], end=raw.Length-1;
            Runner.Require(raw[count]==8 && end==count+17 && raw[end]==0,"template layout");
            bool large=step.Arg(0,"")=="engines";
            var plan=new short[raw.Length+4];
            Array.Copy(raw,plan,end);
            plan[count]=10;
            plan[end]=plan[end+2]=(short)eMappers.MAPPER_TOWER3;
            plan[end+1]=6661;
            plan[end+3]=6161;
            if (large)
            {
                plan[end]=plan[end+2]=(short)eMappers.MAPPER_TOWER4;
                plan[end+3]=6061;
            }
            const string name="DoNothing - paired tower reconstruction";
            ulong checksum=((ulong)EngineInterface.crc(Encoding.UTF8.GetBytes(name))<<32) | EngineInterface.crc(plan);
            info.aivs=new List<CustomisationFileManager.CustomAIV> {
                new CustomisationFileManager.CustomAIV { lordType=source.lordType,AIVName=name,data=plan,checksum=checksum }
            };
            info.rotation=-1-StableSelector;
            typeof(FRONT_Multiplayer).GetMethod("UpdateHostInfo",StablePrivate,null,new[]{typeof(bool)},null)
                .Invoke(Lobby,new object[]{false});
            AcceptLog.Info($"AUTO_PLAN crc={checksum:X16} offsets=6661/{plan[end+3]}");
        }
    }

    internal static partial class PairedResyncSteps
    {
        private sealed unsafe partial class CastleBattle : IAivBuildStepObserver, IAivBuildStepInvocation
        {
            private readonly bool automatic, engines, roundtrip;
            private long originalSession;
            private bool loaded, proof, reserveSeen;
            private int firstRuin, lastRuin, evaluations, sales;
            private void ObserveEconomy()
            {
                Runner.Require(AiMarketEvents.TryRegister(FrameworkPlugin.Guid,"roof-trade",BeforeTrade,AfterTrade,
                    out var reg,out string why,100,error=>Error=error.Message),why);
                reg.SetEnabled(true);
                Runner.Require(AiMarketSellPolicies.TryRegister(FrameworkPlugin.Guid,"roof-reserve",AiMarketSellSafety.None,
                    out var sale,out why,ObserveReserve,null,100),why);
                sale.SetEnabled(true);
            }

            private void ObserveReserve(AiMarketSellReserveContext c)
            {
                if (lost==0 || witnessed!=0 || c.PlayerId!=Ai || c.Good!=(int)eGoods.STORED_STONE_BLOCKS || reserveSeen) return;
                if (++sales==1 || sales%100==0) AcceptLog.Info($"TRADE_SALE stock={c.Stock} floor={c.OriginalReserve}/{c.Reserve}");
                if (c.Reserve>c.OriginalReserve && c.Reserve>=c.Stock)
                {
                    reserveSeen=true;
                    AcceptLog.Info($"ENGINE_RESERVE stock={c.Stock} floor={c.OriginalReserve}/{c.Reserve}");
                }
            }

            private long BeforeTrade(AiMarketContext c)
            {
                if (c.PlayerId==Ai && c.Operation==AiMarketOperation.PurchaseDecision) evaluations++;
                if (c.PlayerId!=Ai || lost==0 || witnessed!=0 || c.GoodIndex!=(int)eGoods.STORED_STONE_BLOCKS) return 0;
                if (c.Operation==AiMarketOperation.Sell && purchased) Error="resold reconstruction stone";
                if (c.Operation!=AiMarketOperation.Buy) return 0;
                return Players.GetPlayerGold(Ai);
            }

            private void AfterTrade(AiMarketContext c,long token,bool completed,int result)
            {
                if (token<=0 || !completed) return;
                int gold=Players.GetPlayerGold(Ai);
                AcceptLog.Info($"ENGINE_BUY amount={c.SignedAmount} gold={token}/{gold} result={result}");
                if (result!=0 && gold<token && gold>=200 && c.SignedAmount==(secondBarrage ? 35 : 33)) proof=true;
            }

            private void MonitorRecovery(int tick)
            {
                if (lost==0 || witnessed!=0) return;
                if (secondBarrage) Bombard(tick);
                long current=FrameworkPlugin.LastContext.SessionId;
                if (roundtrip && current!=originalSession && !loaded)
                {
                    Runner.Require(tick>=lost && Map.GetTileBuildingId(posts[2])!=Tower ||
                        tick>=lost && (!BuildingAccess.TryGetById(Tower,out GameBuilding* existing,out _) ||
                        existing->r_GlobalId!=towerGlobal || existing->r_AliveState!=AliveState.IsAlive),"load outside recovery");
                    loaded=true;
                    AcceptLog.Info($"ENGINE_LOAD t={tick} sessions={originalSession}/{current} delay={Plan(PlannedFrame).RebuildDelay}");
                }
                if (roundtrip && !secondBarrage && !Withdrawn && tick>=lost+100)
                {
                    AcceptLog.Info($"ENGINE_PRESAVE t={tick} ruin={firstRuin}/{lastRuin}");
                    Withdrawn=true;
                }
                int id=Map.GetTileBuildingId(Map.GetTileId(x,y));
                if (id!=0 && BuildingAccess.TryGetById(id,out GameBuilding* b,out _) &&
                    b->r_PlayerIdOwner==Ai && b->r_BuildingType==eStructs.STRUCT_TOWER4_DESTROYED)
                {
                    if (firstRuin==0)
                    {
                        firstRuin=tick;
                        AcceptLog.Info($"ENGINE_RUIN t={tick} id={id}/{b->r_GlobalId}");
                    }
                    lastRuin=tick;
                }
            }
            private bool secondBarrage;
            private int startFire, shots, initialHp;
            private void BeginBarrage(int tick)
            {
                secondBarrage=true;
                startFire=tick;
                initialHp=Building(Tower,TowerType)->r_CurrentHealth;
                proof=purchased=false;
                firstRuin=lastRuin=0;
                lost=witnessed=rebuiltAt=transferred=stable=attempts=0;
                Replaced=restocked=false;
                AcceptLog.Info($"ENGINE_SECOND t={tick} target={Tower}/{towerGlobal} hp={initialHp}");
            }

            // Controlled source, real engine flight, impacts, damage and construction.
            // Keep shooting at the same footprint until the replacement appears.
            private void Bombard(int tick)
            {
                Runner.Require(tick<startFire+21000,"barrage recovery timeout");
                if (lost==0)
                {
                    bool alive=BuildingAccess.TryGetById(Tower,out GameBuilding* b,out _) &&
                        b->r_GlobalId==towerGlobal && b->r_AliveState==AliveState.IsAlive && b->r_BuildingType==TowerType;
                    if (alive && b->r_CurrentHealth<initialHp) damage=tick;
                    if (!alive)
                    {
                        Runner.Require(damage>startFire,"no damage from second wave");
                        lost=tick;
                        AcceptLog.Info($"ENGINE_SECOND_LOSS t={tick} hit={damage} shots={shots}");
                    }
                }
                if ((tick-startFire)%(lost==0 ? 18 : 180)!=0) return;
                int tx=x+3,ty=y+3;
                long slot=GameProjectileManagerAPI.Instance.CreateProjectile(0,Host,assaultX*8+4,assaultY*8+4,
                    Map.GetTileHeight(Map.GetTileId(assaultX,assaultY)),tx*8+4,ty*8+4,
                    Map.GetTileHeight(Map.GetTileId(tx,ty)),ProjectileType.CatapultRocks,0);
                Runner.Require(slot>0,"catapult shot");
                shots++;
                if (shots%20==1) AcceptLog.Info($"ENGINE_FIRE t={tick} shots={shots} lost={lost}");
            }
            private eStructs TowerType => engines ? eStructs.STRUCT_TOWER4 : eStructs.STRUCT_TOWER3;
            private bool restocked, purchased;
            private uint device, survivor;
            private void CheckSurvivor(int tick)
            {
                const AIDefensivePositionClass kind=AIDefensivePositionClass.Mangonel;
                var tiles=Players.GetAIDefensivePositionTileIds(Ai,kind);
                if (tick==1200)
                {
                    tiles.Clear();
                    tiles[9]=(uint)posts[0];
                    Runner.Require(Players.SetAIDefensivePositionCount(Ai,kind,10),"mangonel positions");
                }
                if (tick<1400 || tick%20!=0) return;
                Runner.Require(Players.GetAIDefensivePositionCount(Ai,kind)==10 && tiles[9]==posts[0],"tenth position changed");
                int count=0;
                foreach (ref var u in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                {
                    if (!UnitAccess.IsReallyAlive(in u) || u.r_UnitChimp!=eChimps.CHIMP_TYPE_MANGONEL ||
                        u.r_ControllableForPlayerId!=Ai) continue;
                    count++;
                    if (survivor==0)
                    {
                        survivor=u.r_GlobalId;
                        AcceptLog.Info($"ENGINE_TENTH t={tick} uid={survivor} donor={second}");
                    }
                    Runner.Require(u.r_GlobalId==survivor && OnRoof(Map.GetTileId(u.r_CurrentTilePositionX,u.r_CurrentTilePositionY),second),
                        "original mangonel changed");
                }
                Runner.Require(count==1,"tenth slot missing or duplicated");
            }
            private int previousStock, previousGold, fixtureGuild;

            internal int AddFacility(eMappers mapper)
            {
                var door=Players.GetPlayerKeepDoorPosition(Ai);
                int land=GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(Map.GetTileId(door.X,door.Y));
                for (int d=7;d<=90;d++)
                for (int dx=-d;dx<=d;dx++)
                for (int dy=-d;dy<=d;dy+=Math.Abs(dx)==d ? 1 : 2*d)
                {
                    int tx=door.X+dx,ty=door.Y+dy;
                    if (!Map.IsTileInsideMapBounds(tx-1,ty-1) || !Map.IsTileInsideMapBounds(tx+5,ty+5) ||
                        GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(Map.GetTileId(tx,ty))!=land) continue;
                    bool clear=true;
                    int h=Map.GetTileHeight(Map.GetTileId(tx,ty));
                    for (int i=-1;i<=5 && clear;i++)
                    for (int j=-1;j<=5 && clear;j++)
                    {
                        int tile=Map.GetTileId(tx+i,ty+j);
                        clear=Map.GetTileBuildingId(tile)==0 && Map.GetTileUnitId(tile)==0 &&
                            Map.GetTileHeight(tile)==h && Map.IsTileWalkableAndUnoccupied(tile) &&
                            Map.GetTilePropertyFlag(tile)==TilePropertyFlag.IsLand;
                    }
                    if (!clear) continue;
                    return Place(tx,ty,mapper);
                }
                throw new StepFailure("no connected footprint for "+mapper);
            }

            private void InspectTrade(int tick)
            {
                Runner.Require(Players.TryGetPlayerResourcesById(Ai,out GamePlayerResources* r),"AI economy");
                var kind=AIDefensivePositionClass.Ballista;
                var slots=Players.GetAIDefensivePositionTileIds(Ai,kind);
                if (tick==1200 && originalSession==0)
                {
                    AcceptLog.Info($"ENGINE_SETUP guild={r->r_EngineersGuildId} market={r->r_TradePostId} flag={r->N0000535B} popularity={r->r_CurrentPopularity}");
                    int guild=fixtureGuild;
                    Runner.Require(guild!=0 && Building(guild,eStructs.STRUCT_ENGINEERS_GUILD)!=null && r->r_TradePostId!=0,"guild or market missing");
                    Runner.Require(r->r_EngineersGuildId==guild,"other guild");
                    var aics=GameAIManagerAPI.Instance.GetAICArray();
                    int lord=(int)r->r_AILordMinusOne-1;
                    Runner.Require((uint)lord<aics.Length,"fixture lord");
                    aics.GetValuePointer(lord)->buy_defense_machines_delay=1;
                    slots.Clear();
                    slots[5]=(uint)Map.GetTileId(x+3,y+3);
                    slots[9]=slots[5];
                    Runner.Require(Players.SetAIDefensivePositionCount(Ai,kind,10),"engine positions");
                }
                Runner.Require(Players.GetAIDefensivePositionCount(Ai,kind)==10 && slots[0]==0 &&
                    slots[5]==Map.GetTileId(x+3,y+3) && slots[9]==slots[5],"plan damaged");
                if (roundtrip) CheckSurvivor(tick);
                if (tick==1500 && lost==0)
                {
                    originalSession=FrameworkPlugin.LastContext.SessionId;
                    var profiles=GameAIManagerAPI.Instance.GetAICArray();
                    int index=(int)r->r_AILordMinusOne-1;
                    Runner.Require((uint)index<profiles.Length,"fixture AIC");
                    profiles.GetValuePointer(index)->trade_stone_at=1;
                    int remove=(int)r->r_TotalGoodsStoneBlocks-2;
                    Runner.Require(remove>0,"starting stone");
                    Players.RemoveGood(Ai,eGoods.STORED_STONE_BLOCKS,remove);
                    Runner.Require(r->r_TotalGoodsStoneBlocks==2,"limited stone");
                }
                int stock=(int)r->r_TotalGoodsStoneBlocks, gold=r->r_TotalGoodsGold;
                if ((tick>=1500 && stock!=previousStock) || tick%1200==0)
                    AcceptLog.Info($"ENGINE_TRADE t={tick} stone={previousStock}/{stock} gold={previousGold}/{gold} market={r->N0000535B} pop={r->r_CurrentPopularity}");
                if (lost!=0 && stock>previousStock && gold<previousGold && gold>=200) purchased=true;
                previousGold=gold;
                previousStock=stock;
                if (tick%20!=0) return;
                int count=0;
                uint found=0;
                foreach (ref var u in GameUnitManagerAPI.Instance.GetUnitsAsSpan())
                    if (UnitAccess.IsReallyAlive(in u) && u.r_UnitChimp==eChimps.CHIMP_TYPE_BALLISTA &&
                        u.r_ControllableForPlayerId==Ai)
                    {
                        count++;
                        found=u.r_GlobalId;
                        int actual=Map.GetTileId(u.r_CurrentTilePositionX,u.r_CurrentTilePositionY);
                        if (found!=device) AcceptLog.Info($"ENGINE_POS current={u.r_CurrentPositionTileId} xy={u.r_CurrentTilePositionX},{u.r_CurrentTilePositionY} actual={actual} plan={slots[5]} roof={Map.GetTileBuildingId(actual)}");
                        if (lost==0 || rebuiltAt!=0) Runner.Require(OnRoof(actual,Tower),"misplaced engine");
                    }
                Runner.Require(count<=1,"duplicate engine");
                if (found!=0 && found!=device)
                {
                    AcceptLog.Info($"ENGINE_BUILT t={tick} old={device} new={found} gold={gold}");
                    if (device!=0)
                    {
                        Runner.Require(rebuiltAt!=0 && purchased,"no paid recovery");
                        restocked=true;
                    }
                    device=found;
                }
                if (tick==1500) Runner.Require(device!=0,"missing ballista before attack");
            }
            private const int PlannedFrame=9;
            private int assaultX, assaultY, attempts, witnessed, lastDelay=-1;
            private uint witnessedGlobal, beforeStone;
            private int beforeId;

            internal void CenterTower()
            {
                if (automatic)
                    Players.SetScreenCenterToTilePosition(new System.Numerics.Vector2(engines ? x+3 : x-5, engines ? y+2 : y-5));
                else Players.SetScreenCenterToBuilding(Tower);
            }

            internal void ObserveConstruction()
            {
                WorldActions.Engine();
                if (engines) ObserveEconomy();
                Runner.Require(ApiShared.ForMod(FrameworkPlugin.Guid).TryGetAivBuildStep(out var aiv,out var why),why?.Reason);
                Runner.Require(aiv.TryRegisterObserver("paired-auto-tower",this,out why),why?.Reason);
            }

            private AivBuildStep Plan(int frame)
            {
                var aiv=GameAIVManagerAPI.Instance;
                Runner.Require(aiv.TryGetVillageSlotByPlayerId(Ai,out int slot),"AI village");
                Runner.Require(aiv.TryGetBuildStep(slot,frame,out AivBuildStep* value) &&
                    value->BuildingType==(engines ? eMappers.MAPPER_TOWER4 : eMappers.MAPPER_TOWER3),"tower frame "+frame);
                return *value;
            }

            private void ReadPlannedTowers(GamePlayerResources* owner)
            {
                var target=Plan(PlannedFrame);
                var other=Plan(PlannedFrame+1);
                var a=Map.GetTileVectorFromId(target.MapTileIdOrBufferIndex);
                var b=Map.GetTileVectorFromId(other.MapTileIdOrBufferIndex);
                Tower=Map.GetTileBuildingId(target.MapTileIdOrBufferIndex);
                second=Map.GetTileBuildingId(other.MapTileIdOrBufferIndex);
                x=a.X; y=a.Y;
                if (engines)
                {
                    fixtureGuild=AddFacility(eMappers.MAPPER_ENGINEERS_GUILD);
                    AddFacility(eMappers.MAPPER_TRADEPOST);
                }
                posts[0]=Map.GetTileId(b.X+2,b.Y+2);
                AcceptLog.Info($"AUTO_START at={x},{y}/{b.X},{b.Y} ids={Tower}/{second} frames={target.State}/{other.State} stone={owner->r_TotalGoodsStoneBlocks}");
                Runner.Require(target.State==AivBuildStepState.Built && other.State==AivBuildStepState.Built &&
                    Tower!=second && Math.Abs(x-b.X)+Math.Abs(y-b.Y)==(engines ? 6 : 5),"prebuilt pair");
                Building(Tower,TowerType);
                Building(second,TowerType);
                // Supplies come exclusively from the regular match. The lobby's starting
                // goods need not have reached the stockpile at the first sample.
                var home=Players.GetPlayerKeepDoorPosition(Host);
                var path=GamePathingManagerAPI.Instance;
                int ground=path.GetPathComponentIdByTileId(Map.GetTileId(home.X,home.Y));
                for (int d=7; d<=18; d++)
                for (int side=0; side<4; side++)
                {
                    int tx=x+(side==0 ? d : side==1 ? -d : 0);
                    int ty=y+(side==2 ? d : side==3 ? -d : 0);
                    bool clear=ground!=0;
                    for (int i=0; i<32 && clear; i++)
                    {
                        int tile=Map.GetTileId(tx+i%6,ty+i/6);
                        clear=Map.IsTileWalkableAndUnoccupied(tile) && Map.GetTileUnitId(tile)==0 &&
                            path.GetPathComponentIdByTileId(tile)==ground;
                    }
                    if (!clear) continue;
                    assaultX=tx; assaultY=ty;
                    AcceptLog.Info($"AUTO_READY knights={tx},{ty} home={home.X},{home.Y} stone={owner->r_TotalGoodsStoneBlocks}");
                    return;
                }
                throw new StepFailure("no connected staging ground");
            }

            public IAivBuildStepInvocation TryBegin(AivBuildStepContext context)
            {
                if (!automatic || Done || Error!=null || lost==0 || witnessed!=0 || context.PlayerId!=Ai ||
                    context.FrameIndex!=PlannedFrame || context.RestrictedMode!=0 || context.FreeOrForced!=0) return null;
                if (!Players.TryGetPlayerResourcesById(Ai,out GamePlayerResources* owner)) return null;
                beforeStone=owner->r_TotalGoodsStoneBlocks;
                beforeId=Map.GetTileBuildingId(posts[2]);
                attempts++;
                return this;
            }

            public void Complete(AivBuildStepCompletion completion)
            {
                try
                {
                    var plan=Plan(PlannedFrame);
                    int id=Map.GetTileBuildingId(posts[2]);
                    if (lastDelay!=plan.RebuildDelay || attempts%50==1 || id!=beforeId)
                        AcceptLog.Info($"AUTO_STEP n={attempts} result={completion.VanillaResult} state={plan.State} delay={plan.RebuildDelay} building={beforeId}/{id} stone={beforeStone}");
                    lastDelay=plan.RebuildDelay;
                    if (!completion.VanillaCompleted || completion.VanillaResult==0 ||
                        plan.State!=AivBuildStepState.Built || id==0 ||
                        !BuildingAccess.TryGetById(id,out GameBuilding* created,out _) ||
                        created->r_BuildingType!=TowerType || created->r_PlayerIdOwner!=Ai ||
                        created->r_GlobalId==towerGlobal || created->r_TilePositionXBegin!=x || created->r_TilePositionYBegin!=y) return;
                    Runner.Require(Players.TryGetPlayerResourcesById(Ai,out GamePlayerResources* owner),"resource owner");
                    AcceptLog.Info($"AUTO_BUILT frame={completion.Context.FrameIndex} forced={completion.Context.FreeOrForced} tower={id}/{created->r_GlobalId} stone={beforeStone}/{owner->r_TotalGoodsStoneBlocks}");
                    Runner.Require(beforeStone>owner->r_TotalGoodsStoneBlocks,"no stone debited during AIV construction");
                    witnessedGlobal=created->r_GlobalId;
                    witnessed=id;
                }
                catch (Exception ex) { Error=ex.Message; AcceptLog.Info("AUTO_ERROR "+ex); }
            }

            private void ObserveReplacement(int tick)
            {
                if (tick%600==0)
                {
                    var frame=Plan(PlannedFrame);
                    AcceptLog.Info($"AUTO_WAIT t={tick} state={frame.State} delay={frame.RebuildDelay} attempts={attempts} at={Map.GetTileBuildingId(posts[2])}");
                }
                Runner.Require(tick<lost+14500,"no observed paid tower rebuild");
                if (witnessed==0) return;
                if (engines) Runner.Require(!roundtrip || loaded,"no reload after loss");
                if (roundtrip && !secondBarrage)
                    Runner.Require(firstRuin!=0 && lastRuin>=lost+100 && lastRuin>=tick-2,"ruin did not persist until the rebuild");
                Runner.Require(BuildingAccess.TryGetById(witnessed,out GameBuilding* built,out _) &&
                    built->r_GlobalId==witnessedGlobal,"replacement identity");
                if (built->r_AliveState==AliveState.NeedsInit) return;
                Tower=witnessed;
                rebuiltAt=tick;
            }
        }
    }
}
