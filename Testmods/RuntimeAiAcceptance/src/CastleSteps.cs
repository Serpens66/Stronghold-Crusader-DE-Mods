using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using APIShared;
using APIShared.ModSettings;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class RuntimeAiSteps
    {
        private static IEnumerable<Wait> ConfigureCastle(Step step)
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "front end required");
            Runner.Require(ModSettingsApplication.Endpoints.TryGetValue("BugfixesAndQoL_Serp", out var model), "mod missing");
            model.System_LoadModDefaults();
            foreach (string name in new[] { "EnableAiPostBalance", "EnableAiDynamicOxen" })
            {
                var property = model.GetType().GetProperty(name);
                Runner.Require(!(bool)property.GetValue(model), name + " default");
                property.SetValue(model, name != "EnableAiDynamicOxen" || step.Arg(1,"on") != "off");
            }
            SavegameModSettings.PrepareLoad(Path.Combine(ConfigSettings.GetSavesPath(), step.Arg(0)), true);
            yield break;
        }

        private static IEnumerable<Wait> CheckCastle(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext.IsSave && !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "SP required");
            ResolveEngineMonitor();
            Func<bool> done;
            lock (engine) done = SetupCastle();
            foreach (Wait wait in GameSteps.Pause(new Step { Id = step.Id + "-run", Args = new[] { "off" } }))
                yield return wait;
            yield return new Until("guard arrives", () => { lock (engine) return done(); });
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int NativeDemand(IntPtr manager, int player);

        private static unsafe void CheckDemand(Type runtime)
        {
            var pressure = runtime.GetMethod("Pressure", TacticsFields);
            int Score(int n, uint load, int d) => (int)pressure.Invoke(null, new object[] { n, load, d });
            Runner.Require(Score(0, 0, 1) > Score(1, 200, 80) && Score(1, 20, 19) == 0 &&
                Score(1, 24, 19) == 0 && Score(1, 25, 19) == 1 && Score(2, 61, 19) == 0 && Score(2, 62, 19) == 1 &&
                Score(1, 20, 20) == 0 && Score(1, 21, 44) == 1 && Score(2, 41, 44) == 0 && Score(2, 42, 44) == 1 &&
                Score(1, 12, 45) == 0 && Score(1, 13, 45) == 1 && Score(2, 31, 45) == 0 && Score(2, 32, 45) == 1 &&
                Score(3, 500, 60) == 0, "pressure thresholds");

            var all = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            var players = GamePlayerManagerAPI.Instance;
            for (int p = 1; p <= 8; p++)
            {
                if (!players.IsAIPlayer(p) || !players.TryGetPlayerResourcesById(p, out GamePlayerResources* owner)) continue;
                var quarries = new List<int>();
                var oxen = new List<int>();
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].r_AliveState != AliveState.IsAlive || all[i].r_PlayerIdOwner != p) continue;
                    if (all[i].r_BuildingType == eStructs.STRUCT_QUARRY) quarries.Add(i+1);
                    if (all[i].r_BuildingType == eStructs.STRUCT_OXEN_BASE) oxen.Add(i+1);
                }
                if (p != 2) continue; // This save has three fully supplied quarries for the second AI.
                Runner.Require(quarries.Count == 3 && oxen.Count == 9, "save economy changed");
                IntPtr module = IntPtr.Zero;
                foreach (System.Diagnostics.ProcessModule m in System.Diagnostics.Process.GetCurrentProcess().Modules)
                    if (string.Equals(m.ModuleName, "CrusaderDE.dll", StringComparison.OrdinalIgnoreCase)) module = m.BaseAddress;
                Runner.Require(module != IntPtr.Zero && Marshal.ReadInt32(module, 0x2DD30) == 0x245C8948, "unexpected native demand entry");
                var ask = Marshal.GetDelegateForFunctionPointer<NativeDemand>(module + 0x2DD30);
                uint old = owner->r_AIQuarryNeedingOxTetherId;
                int id = quarries[0];
                ref var quarry = ref all[id-1];
                ref var yard = ref all[(int)owner->r_FirstGoodsyardId-1];
                ref var pile = ref all[quarry.r_StoneQuarry_StockPileBuildingId-1];
                Runner.Require(yard.r_PlayerIdOwner == p && yard.r_BuildingType == eStructs.STRUCT_GOODS_YARD,
                    "invalid stockpile");
                var snapshot = pile;
                var original = quarry;
                var links = new ushort[oxen.Count];
                for (int j = 0; j < links.Length; j++) links[j] = all[oxen[j]-1].r_OxTetherAssignedQuarryId;
                try
                {
                    Runner.Require(pile.r_BuildingType == eStructs.STRUCT_QUARRYPILE && pile.r_PlayerIdOwner == p, "invalid pile");
                    int Decision()
                    {
                        int result = ask(module + 0x404C950, p);
                        return result == 0 ? 0 : (int)owner->r_AIQuarryNeedingOxTetherId;
                    }
                    pile.r_StoneBlocksAmount = 100;
                    int full = Decision();
                    int detached = 0;
                    for (int j = 0; j < links.Length; j++)
                        if (links[j] == id && detached < 2)
                        {
                            all[oxen[j]-1].r_OxTetherAssignedQuarryId = 0;
                            detached++;
                        }
                    Runner.Require(links.Length == 9 && Array.FindAll(links, link => link == id).Length == 3 && detached == 2, "expected two removable links");
                    pile.r_TilePositionYBegin = yard.r_TilePositionYBegin;
                    pile.r_TilePositionXBegin = (ushort)(yard.r_TilePositionXBegin + 8);
                    pile.r_StoneBlocksAmount = 20;
                    int near = Decision();
                    pile.r_StoneBlocksAmount = 31;
                    int backlog = Decision();
                    pile.r_StoneBlocksAmount = 20;
                    pile.r_TilePositionXBegin += 45;
                    int far = Decision();
                    pile.r_StoneBlocksAmount = 0;
                    int clear = Decision();
                    for (int j = 0; j < links.Length; j++)
                        if (links[j] == id) all[oxen[j]-1].r_OxTetherAssignedQuarryId = 0;
                    int first = Decision();
                    AcceptLog.Info($"castle demand q={id} full={full} near={near} backlog={backlog} far={far} clear={clear} first={first}");
                    Runner.Require(full == 0 && near == 0 && backlog == id && far == id && clear == 0 && first == id, "native demand");

                }
                finally
                {
                    pile = snapshot;
                    quarry = original;
                    for (int j = 0; j < links.Length; j++) all[oxen[j]-1].r_OxTetherAssignedQuarryId = links[j];
                    owner->r_AIQuarryNeedingOxTetherId = old;
                }
                return;
            }
            throw new InvalidOperationException("economy fixture missing");
        }

        private static Func<bool> resumedGuards;
        private static Action checkPartial;

        private static IEnumerable<Wait> SaveGuards(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext.IsSave && !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "SP required");
            ResolveEngineMonitor();
            checkPartial = null;
            lock(engine) resumedGuards = SetupCastle(step.Arg(0));
            foreach (Wait wait in GameSteps.Pause(new Step { Id = step.Id + "-run", Args = new[] { "off" } }))
                yield return wait;
            yield return new Until("partial transfer", () =>
            {
                lock(engine)
                {
                    resumedGuards();
                    return checkPartial != null;
                }
            });
            foreach (Wait wait in GameSteps.Pause(new Step { Id = step.Id + "-hold", Args = new[] { "on" } }))
                yield return wait;
            lock(engine) checkPartial();
            savedSession = FrameworkPlugin.StartedSession;
            SaveWorld();
            AcceptLog.Info($"GUARD_SAVE type={step.Arg(0)} groups=6/4 path={savePath}");
        }

        private static IEnumerable<Wait> ResumeGuards(Step step)
        {
            try
            {
                foreach (Wait wait in LoadWorld(step, new[] {savePath,"paused","saved"})) yield return wait;
                lock(engine) checkPartial();
                AcceptLog.Info("GUARD_RESTORE verified original groups=6/4");
                foreach (Wait wait in GameSteps.Pause(new Step { Id=step.Id+"-go", Args=new[]{"off"} }))
                    yield return wait;
                yield return new Until("guards finish after reload", () => { lock(engine) return resumedGuards(); });
            }
            finally
            {
                checkPartial=null;
                resumedGuards=null;
                if(savePath!=null && File.Exists(savePath) && Path.GetFileName(savePath).StartsWith("AiMilitaryCheck_",StringComparison.Ordinal))
                    File.Delete(savePath);
            }
        }

        private static unsafe Func<bool> SetupCastle(string troop = "archer")
        {
            var runtime = GameSteps.FindType("BugfixesAndQoL.AiCastleLogistics");
            foreach (string f in new[] { "postsReady", "oxReady", "postsActive", "oxActive" })
                Runner.Require((bool)runtime.GetField(f, TacticsFields).GetValue(null), f);
            if(troop=="archer") CheckDemand(runtime);
            var tribes = GameTribeManagerAPI.Instance;
            var map = GameTileManagerAPI.Instance;
            var players = GamePlayerManagerAPI.Instance;
            var kind = AIDefensivePositionClass.Archer;
            var first = AITribeStorageRole16.ArcherDefensive;
            var type = eChimps.CHIMP_TYPE_ARCHER;
            if(troop=="pike") {kind=AIDefensivePositionClass.Pikeman; first=AITribeStorageRole16.PikemanDefensive; type=eChimps.CHIMP_TYPE_PIKEMAN;}
            if(troop=="slinger") {kind=AIDefensivePositionClass.ArabSlinger; first=AITribeStorageRole16.ArabSlingerDefensive; type=eChimps.CHIMP_TYPE_ARAB_SLINGER;}
            int slot = Array.FindIndex(((AIDefensivePositionClass,AITribeStorageRole16,eChimps)[])runtime.GetField("classes",TacticsFields).GetValue(null), c=>c.Item1==kind);
            Runner.Require(slot>=0, "missing defense class");
            int player = 0, x = 0, y = 0;
            for (int p = 1; p <= 8 && player == 0; p++)
            {
                if (!players.IsAIPlayer(p) || !players.TryGetPlayerResourcesById(p, out GamePlayerResources* res) || res->r_KeepId == 0 ||
                    tribes.TryResolveAITribeStorageRole(p, first, out GameTribe* _) ||
                    tribes.TryResolveAITribeStorageRole(p, first + 1, out GameTribe* _)) continue;
                for (int dx = -16; dx <= 12 && player == 0; dx++)
                for (int dy = -12; dy <= 12 && player == 0; dy++)
                {
                    x = (int)res->r_KeepTilePositionX + dx;
                    y = (int)res->r_KeepTilePositionY + dy;
                    int component = 0;
                    for (int k = 0; k <= 6; k++)
                    {
                        if (!map.IsTileInsideMapBounds(x+k, y)) break;
                        int tile = map.GetTileId(x+k, y);
                        int current = GamePathingManagerAPI.Instance.GetPathComponentIdByTileId(tile);
                        if (!map.IsTileWalkableAndUnoccupied(tile) || map.GetTileBuildingId(tile) != 0 ||
                            current == 0 || (k > 0 && current != component)) break;
                        component = current;
                        if (k == 6) player = p;
                    }
                }
            }
            Runner.Require(player > 0, "no free defense slots");
            var initial = players.GetAIDefensivePositionTileIds(player, kind);
            initial.Clear();
            int a = map.GetTileId(x,y), b = map.GetTileId(x+6,y);
            initial[0] = (uint)a;
            initial[4] = (uint)b;
            Runner.Require(players.SetAIDefensivePositionCount(player, kind, 2), "post count");
            int[] groups = new int[2];
            int[] ids = new int[10];
            for (int i = 0; i < ids.Length; i++)
            {
                int side = i < 8 ? 0 : 1;
                ids[i] = (int)GameUnitManagerAPI.Instance.CreateUnitLocal(player, player, x + (i == 8 ? 3 : side * 6), y,
                    map.GetTileHeight(side == 0 ? a : b), type);
                Runner.Require(ids[i] > 0, "create guard");
            }
            var globalIds = new uint[ids.Length];
            bool started = false;
            return () =>
            {
                if (!started)
                {
                    foreach (int id in ids)
                        if (!UnitAccess.TryGetById(id, out GameUnit* guard, out _) || !UnitAccess.IsReallyAlive(guard)) return false;
                    var positions = players.GetAIDefensivePositionTileIds(player, kind);
                    Runner.Require(positions[0] == a && positions[4] == b &&
                        !tribes.TryResolveAITribeStorageRole(player, first, out GameTribe* _) &&
                        !tribes.TryResolveAITribeStorageRole(player, first+1, out GameTribe* _), "guard posts changed");
                    groups[0] = (int)tribes.Create(player);
                    groups[1] = (int)tribes.Create(player);
                    for (int i = 0; i < ids.Length; i++)
                    {
                        Runner.Require(tribes.AssignUnit(groups[i < 8 ? 0 : 1], ids[i]), "guard assignment");
                        Runner.Require(UnitAccess.TryGetById(ids[i], out GameUnit* actor, out _), "guard");
                        globalIds[i]=actor->r_GlobalId;
                        actor->r_AITribeRole = 1;
                        actor->r_AIState = 0;
                        actor->r_WorldDistanceToNearestEnemy = 1;
                    }
                    Runner.Require(tribes.SetAITribeStorageRole(player, first, groups[0]) &&
                        tribes.SetAITribeStorageRole(player, first+1, groups[1]), "store groups");
                    void Run() => runtime.GetMethod("Tick", TacticsFields).Invoke(null, new object[] { (player-1+slot*8)*2 });
                    int Count()
                    {
                        Runner.Require(tribes.TryGetTribeById(groups[0], out GameTribe* left), "group lost");
                        return left->r_UnitsInGroup;
                    }
                    Run();
                    Runner.Require(Count()==8, "moved despite combat");
                    foreach (int id in ids)
                    {
                        Runner.Require(UnitAccess.TryGetById(id, out GameUnit* u, out _), "guard missing");
                        u->r_WorldDistanceToNearestEnemy = 500;
                    }
                    // One member of the smaller group starts three tiles from its post. Native
                    // group movement ignores him there. Do not recall him during a last stand.
                    Runner.Require(UnitAccess.TryGetById(ids[8], out GameUnit* late, out _) &&
                        late->r_CurrentPositionTileId == map.GetTileId(x+3,y), "straggler setup");
                    Runner.Require(players.TryGetPlayerResourcesById(player, out GamePlayerResources* owner), "AI owner");
                    uint originalPhase = owner->r_AILastStandPhase;
                    try
                    {
                        owner->r_AILastStandPhase = 4;
                        Run();
                        Runner.Require(Count() == 8 && late->r_AIState == 0, "interfered with last stand");
                    }
                    finally { owner->r_AILastStandPhase = originalPhase; }
                    positions[4] = 0;
                    Run();
                    Runner.Require(Count()==8, "moved despite missing post");
                    positions[4] = (uint)b;
                    for (int i = 0; i < 2; i++)
                    {
                        Run();
                        Runner.Require(Count() == 7 - i, "balance step " + i + " left=" + Count());
                    }
                    AcceptLog.Info($"castle balance 8:2 -> 6:4 player={player} groups={groups[0]}/{groups[1]}");
                    started = true;
                    if (troop!="archer")
                    {
                        checkPartial = () => {
                            Runner.Require(Count()==6 && tribes.TryGetTribeById(groups[1],out GameTribe* second) &&
                                second->r_UnitsInGroup==4,"expected 6:4 at save boundary");
                            for(int i=0;i<ids.Length;i++)
                                Runner.Require(UnitAccess.TryGetById(ids[i],out GameUnit* g,out _) &&
                                    g->r_GlobalId==globalIds[i] && g->r_UnitChimp==type && UnitAccess.IsReallyAlive(g),"saved guard changed");
                        };
                    }
                }
                int arrived = 0;
                for (int i = 0; i < 8; i++)
                    if (UnitAccess.TryGetById(ids[i], out GameUnit* u, out _) && u->r_TribeId == groups[1] &&
                        Math.Abs(u->r_CurrentTilePositionX - (x+6)) <= 2 && Math.Abs(u->r_CurrentTilePositionY-y) <= 2) arrived++;
                if (arrived != 3) return false;
                for (int i = 0; i < 2; i++)
                    Runner.Require(tribes.TryGetTribeById(groups[i], out GameTribe* g) && g->r_UnitsInGroup == 5,
                        "expected equal groups");
                Runner.Require(UnitAccess.TryGetById(ids[8], out GameUnit* lagging, out _) &&
                    lagging->r_TribeId == groups[1], "straggler lost");
                if (Math.Abs(lagging->r_CurrentTilePositionX - (x+6)) > 2 ||
                    Math.Abs(lagging->r_CurrentTilePositionY - y) > 2) return false;
                AcceptLog.Info("castle straggler returned from three tiles away");
                AcceptLog.Info("castle balance automatic 6:4 -> 5:5, all three arrived");
                return true;
            };
        }
    }
}
