using System;
using System.Collections.Generic;
using System.IO;
using APIShared;
using APIShared.Buildings;
using APIShared.ModSettings;
using APIShared.Simulation;
using CrusaderDE;
using SHCDESE.API;
using SHCDESE.Interop;
using SHCDESE.Interop.Enums;

namespace InGameTestFramework
{
    internal static partial class RuntimeAiSteps
    {
        private static int civilSlot, civilOwner, civilDue, civilHp;
        private static uint civilGlobal;
        private static volatile string civilResult;

        private static IEnumerable<Wait> ConfigureCivil(Step step)
        {
            Runner.Require(FatControler.currentScene == Enums.SceneIDS.FrontEnd, "front end required");
            Runner.Require(ModSettingsApplication.Endpoints.TryGetValue("ExtraFeatures_Serp", out var model), "mod missing");
            model.System_LoadModDefaults();
            var setting = model.GetType().GetProperty("EnableAiCivilRepair");
            Runner.Require(!(bool)setting.GetValue(model), "unexpected default");
            setting.SetValue(model,true);
            SavegameModSettings.PrepareLoad(Path.Combine(ConfigSettings.GetSavesPath(), step.Arg(0)), true);
            yield break;
        }

        private static unsafe void PrepareCivilSave()
        {
            Runner.Require(SimulationTickEvents.TryGetCurrentTick(out int now), "save tick");
            var players = GamePlayerManagerAPI.Instance;
            var all = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
            for (int i = 0; i < all.Length; i++)
            {
                ref var b = ref all[i];
                int p = b.r_PlayerIdOwner;
                if (b.r_AliveState != AliveState.IsAlive || b.r_CurrentHealth != b.r_MaxHealth ||
                    b.r_MaxHealth < 10 || b.r_OnFireTicks != 0 || !players.IsAIPlayer(p) ||
                    (b.r_BuildingType != eStructs.STRUCT_HOVEL && b.r_BuildingType != eStructs.STRUCT_WOODCUTTERS_HUT &&
                     b.r_BuildingType != eStructs.STRUCT_BAKERS_WORKSHOP)) continue;
                civilDue = now + (300*p - now%2400 + 2400)%2400;
                if (civilDue < now + 100) civilDue += 2400;
                civilOwner = p;
                civilGlobal = b.r_GlobalId;
                civilSlot = i + 1;
                civilHp = b.r_CurrentHealth = (short)(b.r_MaxHealth / 4);
                AcceptLog.Info($"CIVIL_PREPARE t={now} due={civilDue} owner={p} id={civilSlot}/{civilGlobal} hp={civilHp}");
                return;
            }
            throw new StepFailure("no existing civilian building");
        }

        private static unsafe void CheckCivilSave(bool repaired)
        {
            Runner.Require(BuildingAccess.TryGetById(civilSlot,out GameBuilding* b,out _) &&
                b->r_GlobalId == civilGlobal && b->r_PlayerIdOwner == civilOwner &&
                b->r_CurrentHealth == (repaired ? b->r_MaxHealth : civilHp), "unexpected HP or identity");
        }

        private static void SupplyCivil()
        {
            var players = GamePlayerManagerAPI.Instance;
            players.AddPlayerGold(civilOwner, 4000-players.GetPlayerGold(civilOwner));
            if (players.GetGoodAmount(civilOwner,eGoods.STORED_WOOD_PLANKS) < 20)
                players.TryAddGood(civilOwner,eGoods.STORED_WOOD_PLANKS,20);
            Runner.Require(players.GetPlayerGold(civilOwner) == 4000 &&
                players.GetGoodAmount(civilOwner,eGoods.STORED_WOOD_PLANKS) >= 20, "supply");
        }

        private static unsafe void ArmShortage()
        {
            int blocked = civilDue;
            civilDue += 2400;
            int iron = 0, wood = 0;
            ConstructionCostTarget target = default;
            bool changed = false;
            var otherDamage = new Dictionary<int, short>();
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"civil-shortage-before", t =>
            {
                if (t != blocked) return;
                try
                {
                    CheckCivilSave(false);
                    SupplyCivil();
                    Runner.Require(BuildingAccess.TryGetById(civilSlot,out GameBuilding* b,out _), "lost building");
                    target = ConstructionCostTarget.FromStructure(b->r_BuildingType);
                    Runner.Require(ConstructionCosts.TryGetCurrent(target,out var price,out string reason),reason);
                    iron = price.Iron;
                    wood = GamePlayerManagerAPI.Instance.GetGoodAmount(civilOwner,eGoods.STORED_WOOD_PLANKS);
                    Runner.Require(GamePlayerManagerAPI.Instance.GetGoodAmount(civilOwner,eGoods.STORED_IRON_INGOTS) < 750,
                        "unexpected iron stock");
                    Runner.Require(ConstructionCosts.TrySetCurrent(target,eGoods.STORED_IRON_INGOTS,1000,out reason),reason);
                    changed = true;
                    // Isolate the debit check from legitimate fallback repairs elsewhere in this save.
                    var buildings = GameBuildingManagerAPI.Instance.GetBuildingsAsSpan();
                    for (int i = 0; i < buildings.Length; i++)
                    {
                        ref var other = ref buildings[i];
                        if (i + 1 == civilSlot || other.r_PlayerIdOwner != civilOwner ||
                            other.r_AliveState != AliveState.IsAlive || other.r_CurrentHealth <= 0 ||
                            other.r_MaxHealth > short.MaxValue || other.r_CurrentHealth * 5 > other.r_MaxHealth * 4) continue;
                        otherDamage.Add(i + 1,other.r_CurrentHealth);
                        AcceptLog.Info($"CIVIL_OTHER id={i+1} {other.r_BuildingType} hp={other.r_CurrentHealth}/{other.r_MaxHealth}");
                        other.r_CurrentHealth = (short)other.r_MaxHealth;
                    }
                }
                catch (Exception ex) { civilResult = ex.ToString(); }
            },out string why,440),why);
            Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"civil-shortage-after", t =>
            {
                if (t != blocked || !changed) return;
                try
                {
                    foreach (var other in otherDamage)
                    {
                        Runner.Require(BuildingAccess.TryGetById(other.Key,out var b,out _),"other building");
                        b->r_CurrentHealth = other.Value;
                    }
                    AcceptLog.Info($"CIVIL_STOCK before={wood}/4000 after={GamePlayerManagerAPI.Instance.GetGoodAmount(civilOwner,eGoods.STORED_WOOD_PLANKS)}/{GamePlayerManagerAPI.Instance.GetPlayerGold(civilOwner)}");
                    Runner.Require(ConstructionCosts.TrySetCurrent(target,eGoods.STORED_IRON_INGOTS,iron,out string reason),reason);
                    CheckCivilSave(false);
                    Runner.Require(GamePlayerManagerAPI.Instance.GetPlayerGold(civilOwner) == 4000 &&
                        GamePlayerManagerAPI.Instance.GetGoodAmount(civilOwner,eGoods.STORED_WOOD_PLANKS) == wood,
                        "charged despite shortage");
                    AcceptLog.Info($"CIVIL_SHORTAGE t={t} unchanged wood={wood} gold=4000");
                    civilResult = "blocked";
                }
                catch (Exception ex) { civilResult = ex.ToString(); }
            },out why,460),why);
        }

        private static IEnumerable<Wait> SaveCivil(Step step)
        {
            Runner.Require(FrameworkPlugin.LastContext.IsSave && !FrameworkPlugin.LastContext.Mode.IsRealMultiplayer, "SP required");
            ResolveEngineMonitor();
            lock (engine) { PrepareCivilSave(); ArmShortage(); }
            foreach (Wait wait in GameSteps.Pause(new Step { Id=step.Id+"-go", Args=new[]{"off"} })) yield return wait;
            yield return new Until("unaffordable repair", () => civilResult != null);
            Runner.Require(civilResult == "blocked",civilResult);
            civilResult = null;
            yield return new Until("shortly before next slot", () =>
                SimulationTickEvents.TryGetCurrentTick(out int now) && now >= civilDue - 100);
            foreach (Wait wait in GameSteps.Pause(new Step { Id=step.Id+"-hold", Args=new[]{"on"} })) yield return wait;
            lock (engine)
            {
                CheckCivilSave(false);
                Runner.Require(SimulationTickEvents.TryGetCurrentTick(out int now) && now < civilDue, "missed slot");
                AcceptLog.Info($"CIVIL_SAVE t={now} due={civilDue}");
            }
            savedSession = FrameworkPlugin.StartedSession;
            SaveWorld();
            yield break;
        }

        private static IEnumerable<Wait> ResumeCivil(Step step)
        {
            try
            {
                foreach (Wait wait in LoadWorld(step,new[] {savePath,"paused","saved"})) yield return wait;
                lock (engine)
                {
                    CheckCivilSave(false);
                    Runner.Require(SimulationTickEvents.TryGetCurrentTick(out int restored) && restored < civilDue, "restore tick");
                    AcceptLog.Info($"CIVIL_RELOAD t={restored} due={civilDue}");
                }
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"civil-reload-before", t =>
                {
                    if (t != civilDue) return;
                    try
                    {
                        CheckCivilSave(false);
                        SupplyCivil();
                    }
                    catch (Exception ex) { civilResult = ex.ToString(); }
                },out string why,440),why);
                Runner.Require(SimulationTickEvents.TryRegister(FrameworkPlugin.Guid,"civil-reload-after", t =>
                {
                    if (t != civilDue || civilResult != null) return;
                    try { CheckCivilSave(true); civilResult = "full"; }
                    catch (Exception ex) { civilResult = ex.ToString(); }
                },out why,460),why);
                foreach (Wait wait in GameSteps.Pause(new Step { Id=step.Id+"-go", Args=new[]{"off"} })) yield return wait;
                yield return new Until("first due repair", () => civilResult != null);
                Runner.Require(civilResult == "full",civilResult);
                AcceptLog.Info($"CIVIL_RESTORED due={civilDue} id={civilSlot}/{civilGlobal} full");
            }
            finally
            {
                if (savePath != null && File.Exists(savePath) &&
                    Path.GetFileName(savePath).StartsWith("AiMilitaryCheck_",StringComparison.Ordinal))
                    File.Delete(savePath);
            }
        }
    }
}
