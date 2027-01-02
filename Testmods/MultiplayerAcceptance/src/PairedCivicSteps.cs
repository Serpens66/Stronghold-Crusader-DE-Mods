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
        private static CivicProbe civic;

        private static IEnumerable<Wait> ArmCivic(Step step)
        {
            civic = new CivicProbe(step.Arg(0));
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "civic-before",
                civic.Before, out string why, 420), why);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "civic-after",
                civic.After, out why, 440), why);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid, "civic-repair",
                civic.CampAfter, out why, 460), why);
            yield break;
        }

        private static IEnumerable<Wait> ViewCivic(Step step)
        {
            yield return new Until("civic site", () => civic.Done || civic.Error != null);
            if (civic.Center > 0) GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(civic.Center);
            yield return new Delay(800);
        }

        private static IEnumerable<Wait> VerifyCivic(Step step)
        {
            Runner.Require(civic.Done && civic.Error == null, civic.Error ?? "not complete");
            yield break;
        }

        private sealed unsafe class CivicProbe
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Gate(IntPtr manager, int p, int type);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Update(IntPtr manager, int p);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void Panic(IntPtr manager, int p, int category, byte flag);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int Search(IntPtr manager, int id);

            private delegate bool ClearSleep(byte* manager, int player, bool narrow);
            private readonly CastleBattle world = new CastleBattle("near");
            private readonly bool enabled, mp, camp;
            private readonly int ai;
            private int x, y, bakery, tower, well, far, first, second, due, oldDoor;
            private TilePropertyFlag oldFlags;
            private IntPtr module;
            private IntPtr Buildings => (IntPtr)GameBuildingManagerAPI.Instance.GetBuildingManager().Pointer;
            private IntPtr AiManager => module + 0x404C950;
            private GameTileManagerAPI Map => GameTileManagerAPI.Instance;
            private GamePlayerManagerAPI Players => GamePlayerManagerAPI.Instance;
            internal volatile int Center;
            internal volatile bool Done;
            internal volatile string Error;
            private readonly List<string> failures = new List<string>();
            internal CivicProbe(string role)
            {
                mp = role == "host" || role == "client";
                camp = role == "camp";
                enabled = role != "base";
                ai = mp ? 3 : 2;
            }

            private void Test(string name, Action test)
            {
                try { test(); }
                catch (Exception ex) { failures.Add(name + ": " + ex.Message); AcceptLog.Info("CIVIC_FAIL " + name + " " + ex); }
            }

            private GameBuilding* Get(int id)
            {
                Runner.Require(BuildingAccess.TryGetById(id, out GameBuilding* b, out _) &&
                    b->r_PlayerIdOwner == ai && b->r_AliveState == AliveState.IsAlive, "building " + id);
                return b;
            }

            private GameUnit* Fireman(int id)
            {
                Runner.Require(UnitAccess.TryGetById(id, out GameUnit* u, out _) && UnitAccess.IsReallyAlive(u) &&
                    u->r_UnitChimp == eChimps.CHIMP_TYPE_FIREMAN && u->r_ControllableForPlayerId == ai, "fireman " + id);
                return u;
            }

            private void Build()
            {
                Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer == mp && Players.IsAIPlayer(ai), "mode/AI");
                var runtime = GameSteps.FindType("BugfixesAndQoL.AiCivicRules");
                foreach (string key in new[] {"ready","active"})
                    Runner.Require((bool)runtime.GetField(key, BindingFlags.Static|BindingFlags.NonPublic).GetValue(null), key);
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName,"CrusaderDE.dll",StringComparison.OrdinalIgnoreCase)) module = m.BaseAddress;
                Runner.Require(module != IntPtr.Zero && Buildings == module + 0x64CCBB0 &&
                    Marshal.ReadInt32(module,0xC90E0) == 0x24448944, "unexpected access contract");
                Runner.Require(Players.TryGetPlayerResourcesById(ai, out GamePlayerResources* r), "owner");
                int kx = (int)r->r_KeepTilePositionX, ky = (int)r->r_KeepTilePositionY;
                var paths = GamePathingManagerAPI.Instance;
                for (int radius = 76; radius <= 145 && x == 0; radius += 2)
                for (int dx = -radius; dx <= radius && x == 0; dx += 2)
                for (int dy = -radius; dy <= radius && x == 0; dy += Math.Abs(dx) == radius ? 2 : 2*radius)
                {
                    if (!world.Clear(kx+dx,ky+dy)) continue;
                    int component = paths.GetPathComponentIdByTileId(Map.GetTileId(kx+dx,ky+dy));
                    if (component <= 0) continue;
                    var all = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                    for (int i=0; i<all.Length; i++)
                    {
                        ref var b = ref all[i];
                        if (b.r_PlayerIdOwner != ai || b.r_AliveState != AliveState.IsAlive ||
                            b.r_TileAccessPositionX == 0 || b.r_OnFireTicks != 0 ||
                            b.r_BuildingType == eStructs.STRUCT_WELL || b.r_BuildingType == eStructs.STRUCT_WATERPOT ||
                            Math.Abs(b.r_TilePositionXBegin-kx-dx)+Math.Abs(b.r_TilePositionYBegin-ky-dy)<70 ||
                            paths.GetPathComponentIdByTileId(Map.GetTileId(b.r_TileAccessPositionX,b.r_TileAccessPositionY)) != component) continue;
                        x=kx+dx; y=ky+dy; far=i+1; break;
                    }
                }
                Runner.Require(x != 0, "reachable site");
                bakery = world.Place(x-11,y,eMappers.MAPPER_BAKER,ai);
                Center = world.Place(x-2,y,eMappers.MAPPER_ARMOURY,ai);
                well = world.Place(x+8,y,eMappers.MAPPER_WELL,ai);
                tower = world.Place(x+8,y+7,eMappers.MAPPER_TOWER3,ai);
                due = 630 + ((bakery - 1 - 630) & 255);
                AcceptLog.Info($"CIVIC_SITE p={ai} at={x},{y} bakery={bakery} store={Center} well={well} tower={tower} due={due}");
            }

            internal void Before(int tick)
            {
                if (Done || Error != null || tick < (camp ? 400 : 600)) return;
                try
                {
                    if (camp) { CampBefore(tick); return; }
                    if (tick == 600) Build();
                    if (tick == due-3)
                    {
                        first = world.Spawn(ai,x-10,y+6,eChimps.CHIMP_TYPE_FIREMAN);
                        second = world.Spawn(ai,x-9,y+8,eChimps.CHIMP_TYPE_FIREMAN);
                    }
                    if (tick != due) return;
                    Test("housing",Housing);
                    Test("sleep",Sleep);
                    Test("fire",Fire);
                    var b = Get(bakery);
                    oldDoor = Map.GetTileId(b->r_TileAccessPositionX,b->r_TileAccessPositionY);
                    oldFlags = Map.GetTilePropertyFlag(oldDoor);
                    Runner.Require(oldDoor>0 && ((uint)oldFlags & 0x50501481u)==0,"door precondition");
                    Map.AddTilePropertyFlag(oldDoor,TilePropertyFlag.ImpassableEdge);
                }
                catch (Exception ex) { Error = ex.ToString(); AcceptLog.Info("CIVIC_FAILURE " + ex); }
            }

            internal void After(int tick)
            {
                if (camp || tick != due || tick < 600 || Error != null) return;
                Map.SetTilePropertyFlag(oldDoor,oldFlags);
                Test("door", () =>
                {
                    var b = Get(bakery);
                    int door = Map.GetTileId(b->r_TileAccessPositionX,b->r_TileAccessPositionY);
                    AcceptLog.Info($"CIVIC_DOOR {oldDoor}->{door}");
                    Runner.Require(door>0 && (door!=oldDoor)==enabled,"door relocation");
                });
                Test("panic",Demolish);
                Test("stores",Stores);
                if (failures.Count > 0) Error = string.Join(" / ",failures);
                else { AcceptLog.Info($"CIVIC_DONE t={tick} enabled={enabled}"); Done = true; }
            }

            private uint burnedGlobal;
            private int assigned, extinguished;
            private short damage;

            private void CampBefore(int tick)
            {
                if (tick == 400)
                {
                    Build();
                    Runner.Require(Players.TryGetPlayerResourcesById(ai,out GamePlayerResources* r),"housing");
                    uint space=r->r_CivilianHousingSpace, people=r->r_TotalPopulation, idle=r->r_IdlePeasantCurrent;
                    var gate = Marshal.GetDelegateForFunctionPointer<Gate>(module+0x414A0);
                    try
                    {
                        r->r_CivilianHousingSpace=40;
                        r->r_TotalPopulation=20;
                        r->r_IdlePeasantCurrent=7;
                        int seven=gate(AiManager,ai,(int)eMappers.MAPPER_HOVEL);
                        r->r_IdlePeasantCurrent=8;
                        int eight=gate(AiManager,ai,(int)eMappers.MAPPER_HOVEL);
                        AcceptLog.Info($"CIVIC_CAMP seven={seven} eight={eight}");
                        Runner.Require(seven==0 && eight==1,"idle peasant threshold");
                    }
                    finally { r->r_CivilianHousingSpace=space; r->r_TotalPopulation=people; r->r_IdlePeasantCurrent=idle; }
                }
                if (tick==597)
                {
                    first=world.Spawn(ai,x-10,y+6,eChimps.CHIMP_TYPE_FIREMAN);
                    second=world.Spawn(ai,x-9,y+8,eChimps.CHIMP_TYPE_FIREMAN);
                }
                if (tick<600) return;
                var b=Get(bakery);
                if (tick==600 || tick==3000)
                {
                    Players.AddPlayerGold(ai,4000-Players.GetPlayerGold(ai));
                    if (Players.GetGoodAmount(ai,eGoods.STORED_WOOD_PLANKS)<20)
                        Players.TryAddGood(ai,eGoods.STORED_WOOD_PLANKS,20);
                    Runner.Require(Players.GetGoodAmount(ai,eGoods.STORED_WOOD_PLANKS)>=20,"wood");
                }
                if (tick==600)
                {
                    burnedGlobal=b->r_GlobalId;
                    damage=b->r_CurrentHealth=(short)(b->r_MaxHealth*3/4);
                    GameBuildingManagerAPI.Instance.SetOnFireTicks(bakery,1);
                    AcceptLog.Info($"CIVIC_IGNITE t={tick} id={bakery} hp={damage}");
                }
                Runner.Require(b->r_GlobalId==burnedGlobal,"replaced bakery");
                if (assigned==0 && b->r_OnFireTicks!=0)
                {
                    var all=GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                    for (int i=0;i<all.Length;i++)
                    {
                        ref var u=ref all[i];
                        if (u.r_UnitChimp!=eChimps.CHIMP_TYPE_FIREMAN || !UnitAccess.IsReallyAlive(in u) ||
                            u.r_AI_ContextTargetUnitId!=bakery || u.r_AI_ContextTargetUnitGlobalId!=burnedGlobal ||
                            (u.r_AIState!=3 && u.r_AIState!=4)) continue;
                        assigned=i+1;
                        AcceptLog.Info($"CIVIC_ASSIGNED t={tick} unit={assigned}");
                        break;
                    }
                }
                if (extinguished==0 && b->r_OnFireTicks==0)
                {
                    extinguished=tick;
                    AcceptLog.Info($"CIVIC_OUT t={tick} hp={b->r_CurrentHealth}");
                }
                if (tick==3000)
                    Runner.Require(assigned>0 && extinguished>600 && b->r_CurrentHealth<=damage,"natural fire response");
            }

            internal void CampAfter(int tick)
            {
                if (!camp || Error!=null || (tick!=600 && tick!=3000)) return;
                try
                {
                    var b=Get(bakery);
                    AcceptLog.Info($"CIVIC_REPAIR t={tick} hp={b->r_CurrentHealth}/{b->r_MaxHealth} fire={b->r_OnFireTicks}");
                    if (tick==600) Runner.Require(b->r_OnFireTicks>0 && b->r_CurrentHealth==damage,"repair during fire");
                    else
                    {
                        Runner.Require(b->r_CurrentHealth==b->r_MaxHealth && b->r_OnFireTicks==0,"repair after fire");
                        Done=true;
                    }
                }
                catch (Exception ex) { Error=ex.ToString(); AcceptLog.Info("CIVIC_FAILURE "+ex); }
            }

            private void Housing()
            {
                Runner.Require(Players.TryGetPlayerResourcesById(ai,out GamePlayerResources* r),"housing");
                uint space=r->r_CivilianHousingSpace, people=r->r_TotalPopulation, idle=r->r_IdlePeasantCurrent;
                var gate = Marshal.GetDelegateForFunctionPointer<Gate>(module+0x414A0);
                try
                {
                    r->r_CivilianHousingSpace=30;
                    r->r_TotalPopulation=25;
                    int five=gate(AiManager,ai,(int)eMappers.MAPPER_HOVEL);
                    r->r_TotalPopulation=26;
                    int four=gate(AiManager,ai,(int)eMappers.MAPPER_HOVEL);
                    AcceptLog.Info($"CIVIC_HOUSING five={five} four={four}");
                    Runner.Require(five==1 && four==(enabled?0:1) && gate(AiManager,ai,(int)eMappers.MAPPER_BAKER)==0,"reserve");
                }
                finally { r->r_CivilianHousingSpace=space; r->r_TotalPopulation=people; r->r_IdlePeasantCurrent=idle; }
            }

            private void Sleep()
            {
                var policy=GameSteps.FindType("BugfixesAndQoL.AIResourceShortageSleepPolicy");
                var clear=policy.GetMethod("TryClearSleepRequests",BindingFlags.Static|BindingFlags.NonPublic);
                var rules=GameSteps.FindType("BugfixesAndQoL.AiCivicRules");
                bool narrow=(bool)rules.GetProperty("ProcessorsOnly",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
                byte* manager=(byte*)Players.GetPlayerManager();
                byte* table=manager+ai*0x583C+0x130D54;
                byte[] saved=new byte[(int)eStructs.STRUCT_WATERPOT+1];
                Marshal.Copy((IntPtr)table,saved,0,saved.Length);
                var b=Get(bakery);
                byte state=b->r_IsSleeping;
                try
                {
                    table[(int)eStructs.STRUCT_BAKERS_WORKSHOP]=1;
                    table[(int)eStructs.STRUCT_QUARRY]=1;
                    var apply=(ClearSleep)Delegate.CreateDelegate(typeof(ClearSleep),clear);
                    Runner.Require(apply(manager,ai,narrow),"sleep table");
                    int baker=table[(int)eStructs.STRUCT_BAKERS_WORKSHOP], quarry=table[(int)eStructs.STRUCT_QUARRY];
                    var count=GameSteps.FindType("BugfixesAndQoL.AI.Market.MarketPendingDemandFix")
                        .GetMethod("CountWorkshops",BindingFlags.Static|BindingFlags.NonPublic);
                    int Bakers()
                    {
                        var counts=count.Invoke(null,new object[]{ai});
                        return (int)counts.GetType().GetField("Bakers",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(counts);
                    }
                    b->r_IsSleeping=0;
                    int working=Bakers();
                    b->r_IsSleeping=1;
                    int sleeping=Bakers();
                    AcceptLog.Info($"CIVIC_SLEEP bakery={baker} quarry={quarry} bakers={working}/{sleeping}");
                    Runner.Require(baker==0 && quarry==(enabled?1:0) && working==sleeping+1,"processors/demand");
                }
                finally { Marshal.Copy(saved,0,(IntPtr)table,saved.Length); b->r_IsSleeping=state; }
            }

            private void Fire()
            {
                var a=Fireman(first);
                var b=Fireman(second);
                var near=Get(bakery);
                var remote=Get(far);
                var other=Get(Center);
                var search=Marshal.GetDelegateForFunctionPointer<Search>(module+0xB8F40);
                ushort state=a->r_AIState, target=a->r_AI_ContextTargetUnitId;
                uint identity=a->r_AI_ContextTargetUnitGlobalId;
                Runner.Require(near->r_OnFireTicks==0 && remote->r_OnFireTicks==0 && other->r_OnFireTicks==0,"initial fires");
                try
                {
                    near->r_OnFireTicks=1;
                    remote->r_OnFireTicks=1;
                    int own=search(Buildings,first);
                    a->r_AI_ContextTargetUnitId=(ushort)bakery;
                    a->r_AI_ContextTargetUnitGlobalId=near->r_GlobalId;
                    a->r_AIState=4;
                    int diversion=search(Buildings,second);
                    other->r_OnFireTicks=1;
                    int local=search(Buildings,second);
                    near->r_OnFireTicks=0;
                    other->r_OnFireTicks=0;
                    int released=search(Buildings,second);
                    AcceptLog.Info($"CIVIC_FIRE near={own} diversion={diversion} local={local} released={released} far={far}");
                    Runner.Require(own==bakery && diversion==(enabled?0:far) && local==Center && released==far,
                        "reservation, detour or release");
                }
                finally
                {
                    near->r_OnFireTicks=other->r_OnFireTicks=remote->r_OnFireTicks=0;
                    a->r_AIState=state; a->r_AI_ContextTargetUnitId=target; a->r_AI_ContextTargetUnitGlobalId=identity;
                }
            }

            private int Count(bool defense)
            {
                int count=0;
                var all=GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                for(int i=0;i<all.Length;i++)
                {
                    ref var b=ref all[i];
                    if (b.r_PlayerIdOwner!=ai || b.r_AliveState!=AliveState.IsAlive) continue;
                    if (defense ? b.r_BuildingType==eStructs.STRUCT_TOWER3 :
                        b.r_BuildingType==eStructs.STRUCT_WELL || b.r_BuildingType==eStructs.STRUCT_WATERPOT) count++;
                }
                return count;
            }

            private void Demolish()
            {
                var panic=Marshal.GetDelegateForFunctionPointer<Panic>(module+0x2D810);
                int roofs=Count(true), water=Count(false);
                Runner.Require(roofs>0 && water>0,"demolition fixtures");
                panic(AiManager,ai,3,0);
                panic(AiManager,ai,5,0);
                AcceptLog.Info($"CIVIC_PANIC towers={roofs}/{Count(true)} water={water}/{Count(false)}");
                Runner.Require(roofs==Count(true) && Count(false)==(enabled?0:water),"demolition categories");
            }

            private void Stores()
            {
                var store=Get(Center);
                var old=new Dictionary<int,TilePropertyFlag>();
                int size=(int)store->r_OccupyTileGridSize;
                var check=Marshal.GetDelegateForFunctionPointer<Gate>(module+0xC90E0);
                var sweep=Marshal.GetDelegateForFunctionPointer<Update>(module+0xC8F50);
                try
                {
                    for(int i=-2;i<size+2;i++)
                    for(int j=-2;j<size+2;j++)
                    {
                        int tile=Map.GetTileId(store->r_TilePositionXBegin+i,store->r_TilePositionYBegin+j);
                        old.Add(tile,Map.GetTilePropertyFlag(tile));
                        Map.AddTilePropertyFlag(tile,TilePropertyFlag.ImpassableEdge);
                    }
                    int access=check(Buildings,Center,0);
                    Runner.Require(access==0 || access==2,"isolation result "+access);
                    sweep(Buildings,ai);
                    AcceptLog.Info($"CIVIC_STORE access={access} alive={store->r_AliveState}");
                    Runner.Require((store->r_AliveState==AliveState.IsAlive)==enabled,"store policy");
                }
                finally
                {
                    foreach(var tile in old) Map.SetTilePropertyFlag(tile.Key,tile.Value);
                    if (store->r_AliveState==AliveState.IsAlive) check(Buildings,Center,1);
                }
            }
        }
    }
}
