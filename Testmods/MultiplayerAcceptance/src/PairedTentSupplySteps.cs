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
        private static TentSupplyProbe tentSupply;

        private static void RegisterTentSupply()
        {
            Runner.Register("TentSupply.Arm", ArmTentSupply);
            Runner.Register("TentSupply.View", ViewTentSupply);
            Runner.Register("TentSupply.Verify", VerifyTentSupply);
        }

        private static IEnumerable<Wait> ArmTentSupply(Step step)
        {
            tentSupply = new TentSupplyProbe(step.Arg(0) == "sp" ? 2 : 3);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"tent-before",
                tentSupply.Before,out string why,420),why);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"tent-after",
                tentSupply.After,out why,440),why);
            yield break;
        }

        private static IEnumerable<Wait> ViewTentSupply(Step step)
        {
            yield return new Until("tent supply", () => tentSupply.Done || tentSupply.Error != null);
            if (tentSupply.Center > 0) GamePlayerManagerAPI.Instance.SetScreenCenterToBuilding(tentSupply.Center);
            yield return new Delay(800);
        }

        private static IEnumerable<Wait> VerifyTentSupply(Step step)
        {
            Runner.Require(tentSupply.Done && tentSupply.Error == null, tentSupply.Error ?? "not complete");
            yield break;
        }

        private sealed unsafe class TentSupplyProbe
        {
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate void Add(IntPtr manager, int unit, int group);
            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private delegate int Deploy(IntPtr manager, int group, int mapper, int metric, int command);

            private readonly CastleBattle world = new CastleBattle("near");
            private readonly int ai;
            private int guild, x, y, leader, helper, backup, group;
            private uint global;
            private IntPtr module;
            private GameTileManagerAPI Map => GameTileManagerAPI.Instance;
            private GamePlayerManagerAPI Players => GamePlayerManagerAPI.Instance;
            internal volatile int Center;
            internal volatile bool Done;
            internal volatile string Error;
            internal TentSupplyProbe(int p) { ai=p; }

            private GameUnit* Worker(int id)
            {
                Runner.Require(UnitAccess.TryGetById(id,out GameUnit* u,out _) &&
                    UnitAccess.IsReallyAlive(u) && u->r_UnitChimp == eChimps.CHIMP_TYPE_ENGINEER &&
                    u->r_ControllableForPlayerId == ai, "engineer "+id);
                return u;
            }

            private void Setup()
            {
                var runtime = GameSteps.FindType("BugfixesAndQoL.AiTents");
                foreach (string key in new[] {"ready","active"})
                    Runner.Require((bool)runtime.GetField(key,BindingFlags.Static|BindingFlags.NonPublic).GetValue(null),key);
                Runner.Require(FrameworkPlugin.LastContext.Mode.IsRealMultiplayer == (ai == 3) && Players.IsAIPlayer(ai),"mode");
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName,"CrusaderDE.dll",StringComparison.OrdinalIgnoreCase)) module=m.BaseAddress;
                Runner.Require(module != IntPtr.Zero && Marshal.ReadInt16(module,0x1134D0)==0x25FF &&
                    (IntPtr)GameTribeManagerAPI.Instance.GetTribeManager().Pointer == module+0x7CC6720,"ABI");
                Runner.Require(Players.TryGetPlayerResourcesById(ai,out GamePlayerResources* r),"AI");
                int kx=(int)r->r_KeepTilePositionX, ky=(int)r->r_KeepTilePositionY;
                for (int d=76; d<=145 && x==0; d+=2)
                for (int dx=-d; dx<=d && x==0; dx+=2)
                for (int dy=-d; dy<=d && x==0; dy+= Math.Abs(dx)==d ? 2 : 2*d)
                    if (world.Clear(kx+dx,ky+dy) &&
                        GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(Map.GetTileId(kx+dx,ky+dy))>0)
                    { x=kx+dx; y=ky+dy; }
                Runner.Require(x>0,"flat site");
                guild=world.Place(x-3,y+8,eMappers.MAPPER_ENGINEERS_GUILD,ai);
                leader=world.Spawn(ai,x-12,y+4,eChimps.CHIMP_TYPE_ENGINEER);
                helper=world.Spawn(ai,x-11,y+7,eChimps.CHIMP_TYPE_ENGINEER);
                backup=world.Spawn(ai,x-13,y+10,eChimps.CHIMP_TYPE_ENGINEER);
                AcceptLog.Info($"TENT_SITE owner={ai} at={x},{y} engineers={leader}/{helper}/{backup}");
            }

            private void CheckTraining(GameBuilding* tent)
            {
                Runner.Require(Players.TryGetPlayerResourcesById(ai,out GamePlayerResources* r),"training player");
                Runner.Require(BuildingAccess.TryGetById(guild,out GameBuilding* g,out _) &&
                    g->r_AliveState==AliveState.IsAlive && g->r_BuildingType==eStructs.STRUCT_ENGINEERS_GUILD &&
                    g->r_PlayerIdOwner==ai,"training guild");
                var run=GameSteps.FindType("BugfixesAndQoL.AiTents").GetMethod(
                    "Reinforce", BindingFlags.Static|BindingFlags.NonPublic);
                uint originalGuild=r->r_EngineersGuildId, idle=r->r_IdlePeasantCurrent;
                int gold=r->r_TotalGoodsGold;
                ushort inside=tent->r_TotalCurrentWorkers;
                try
                {
                    // Simulate one vacancy for these synchronous calls only. No engine update sees a
                    // changed crew list. Recruitment itself goes through the actual paid game entry.
                    r->r_EngineersGuildId=(uint)guild;
                    r->r_IdlePeasantCurrent=3;
                    tent->r_TotalCurrentWorkers=1;
                    r->r_TotalGoodsGold=499;
                    run.Invoke(null,null);
                    Runner.Require(r->r_TotalGoodsGold==499,"low reserve");
                    r->r_TotalGoodsGold=1000;
                    run.Invoke(null,null);
                    int paid=1000-r->r_TotalGoodsGold;
                    int count=0, recruit=0;
                    var units=GameUnitManagerAPI.Instance.GetUnitsAsSpan();
                    for(int i=0;i<units.Length;i++)
                    {
                        ref var u=ref units[i];
                        if (u.r_ControllableForPlayerId==ai && u.r_UnitChimp==eChimps.CHIMP_TYPE_PEASANT &&
                            u.r_AIState==109 && u.r_TransformIntoUnitOfType==eChimps.CHIMP_TYPE_ENGINEER)
                        { count++; recruit=i+1; }
                    }
                    run.Invoke(null,null);
                    AcceptLog.Info($"TENT_TRAIN guild={guild} count={count} recruit={recruit} price={paid} repeat={1000-paid-r->r_TotalGoodsGold}");
                    Runner.Require(paid>0 && count==1 && r->r_TotalGoodsGold==1000-paid,"one paid recruitment");
                }
                finally
                {
                    r->r_IdlePeasantCurrent=idle;
                    r->r_TotalGoodsGold=gold;
                    r->r_EngineersGuildId=originalGuild;
                    tent->r_TotalCurrentWorkers=inside;
                }
            }


            private void Reservations()
            {
                var release=GameSteps.FindType("BugfixesAndQoL.AiTents").GetMethod(
                    "ReleaseVacantSites",BindingFlags.Static|BindingFlags.NonPublic);
                Runner.Require(GameTribeManagerAPI.Instance.TryGetTribeById(group,out var tribe) &&
                    tribe->r_UnitsInGroup==1 && tribe->r_GlobalId!=0,"live group");
                int* count=(int*)(module+0x2EA9464);
                int old=*count;
                var slot=new Span<int>((void*)(module+0x2EA946C+32),8);
                var saved=slot.ToArray();
                try
                {
                    *count=1;
                    slot[0]=x+10; slot[1]=y+5; slot[2]=Map.GetTileId(x+10,y+5);
                    slot[4]=group; slot[5]=(int)tribe->r_GlobalId; slot[6]=3;
                    release.Invoke(null,null);
                    Runner.Require(slot[6]==3 && slot[4]==group,"live reservation");
                    slot[5]^=0x10000;
                    release.Invoke(null,null);
                    Runner.Require(slot[6]==0 && slot[4]==0 && slot[5]==0,"abandoned reservation");
                    AcceptLog.Info("TENT_SLOT live=protected stale=released");
                }
                finally { saved.AsSpan().CopyTo(slot); *count=old; }
            }

            private void Build()
            {
                var tribes=GameTribeManagerAPI.Instance;
                Runner.Require(Worker(leader)->r_TribeId==0 && Worker(helper)->r_TribeId==0 && Worker(backup)->r_TribeId==0,"free");
                group=checked((int)tribes.Create(ai));
                Runner.Require(group>0,"group");
                Marshal.GetDelegateForFunctionPointer<Add>(module+0x11D370)(module+0x7CC6720,leader,group);
                Runner.Require(Worker(leader)->r_TribeId==group,"assignment");
                Reservations();
                // Temporarily give the native search just one eligible tile, in the second band.
                // Restore the entire affected metric layer before the tick continues.
                int target=Map.GetTileId(x+10,y+5);
                int* selector=(int*)(module+0x2EA70DC+ai*0x177BC);
                int old=*selector;
                const int cells=0x4E520;
                var layer=new Span<short>((void*)(module+0x5759230+cells*2),cells);
                var saved=layer.ToArray();
                int result;
                try
                {
                    *selector=1;
                    layer.Clear();
                    layer[target]=66;
                    var deploy=Marshal.GetDelegateForFunctionPointer<Deploy>(module+0x1134D0);
                    result=deploy(module+0x2E76F10,group,(int)eMappers.MAPPER_CATAPULT,60,
                        (int)TribeAICommand.ManPitchCauldronOrBuildTent);
                }
                finally { saved.AsSpan().CopyTo(layer); *selector=old; }
                Center=Map.GetTileBuildingId(target);
                AcceptLog.Info($"TENT_BUILD result={result} tribe={group} tile={target} id={Center} leader={Worker(leader)->r_AIState}");
                Runner.Require(result==1 && Center>0,"alternative site");
                Runner.Require(BuildingAccess.TryGetById(Center,out GameBuilding* b,out _) &&
                    b->r_PlayerIdOwner==ai && b->r_BuildingType==eStructs.STRUCT_SIEGE_TENT_CATAPULT,"tent");
                global=b->r_GlobalId;
            }

            private bool Going(int id)
            {
                var u=Worker(id);
                return u->r_AIState==8 && u->N000000B9_2==Center && *(uint*)((byte*)u+0x9C)==global;
            }

            internal void Before(int tick)
            {
                if (Done || Error!=null || tick<600) return;
                try
                {
                    if (tick==600) Setup();
                    if (tick==624) Build();
                    if (tick==625 || tick==675)
                    {
                        if (tick==625) Worker(helper)->r_AIState=105;
                        Worker(backup)->r_AIState=105;
                        Runner.Require(Going(leader),"initial order "+Worker(leader)->r_AIState);
                    }
                    if (tick==626) GameUnitManagerAPI.Instance.KillUnit(helper);
                }
                catch (Exception ex) { Fail(ex); }
            }

            internal void After(int tick)
            {
                if (Done || Error!=null || tick<625) return;
                try
                {
                    if (tick==625 || tick==675)
                    {
                        bool first=tick==625 && Going(helper);
                        bool second=Going(backup);
                        AcceptLog.Info($"TENT_GAP tick={tick} leader={Going(leader)} helper={first} reserve={second} state={Worker(backup)->r_AIState} gid={global}");
                        Runner.Require(Going(leader) && first==(tick==625) && second==(tick==675),"replacement count");
                    }
                    if (tick<=675) return;
                    if (BuildingAccess.TryGetById(Center,out GameBuilding* b,out _) && b->r_GlobalId==global &&
                        b->r_TotalCurrentWorkers==2 && b->r_AliveState==AliveState.IsAlive)
                    {
                        AcceptLog.Info($"TENT_ARRIVED tick={tick} crew={b->r_TotalCurrentWorkers}");
                        CheckTraining(b);
                        Done=true;
                    }
                    if (!Done && tick>=1800) throw new Exception($"arrival timeout leader={Worker(leader)->r_AIState} backup={Worker(backup)->r_AIState}");
                }
                catch (Exception ex) { Fail(ex); }
            }

            private void Fail(Exception ex) { Error=ex.ToString(); AcceptLog.Info("TENT_FAIL "+ex); }
        }
    }
}
