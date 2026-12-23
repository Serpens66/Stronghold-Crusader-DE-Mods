using BugfixesAndQoL.AutoSend;
using BepInEx.Configuration;
using CrusaderDE;
using HarmonyLib;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace VanillaQoL
{
    internal static partial class Deliveries
    {
        private sealed class Rule
        {
            internal int Player, Ally, Good, Amount;
            internal long Due;
            internal bool Managed,Paused;
            internal int Maximum,Period,Keep;
        }
        private static readonly List<Rule> rules = new List<Rule>();
        private static int interval, reserve, last, recipientLimit;
        internal static int generation=1;

        internal static void Install(ConfigFile config)
        {
            seconds=config.Bind("Local","DeliverySeconds",30,new ConfigDescription("Automatic gifts, in game seconds.",
                new AcceptableValueRange<int>(1,300)));
            interval=seconds.Value*TimerCountdownPolicy.TicksPerSecond;
            keepStock=config.Bind("Local","DeliveryReserve",0,new ConfigDescription("Keep at least this much of the good.",
                new AcceptableValueRange<int>(0,int.MaxValue)));
            reserve=keepStock.Value;
            cap=config.Bind("Local","DeliveryRecipientLimit",0,new ConfigDescription(
                "Skip if the ally's current stock plus the scheduled amount would exceed this value. 0 disables the limit.",
                new AcceptableValueRange<int>(0,int.MaxValue)));
            recipientLimit=cap.Value;
            templateGood=config.Bind("Local","DeliveryTemplateGood",0,"Local template only. No recipient is stored.");
            templateAmount=config.Bind("Local","DeliveryTemplateAmount",0,"Confirm the amount for a new ally to start sending.");
            foreach (var name in new[] {"startSimThread", "stopSimThread"})
                Plugin.Patches.Patch(AccessTools.Method(typeof(Director), name),
                    prefix: new HarmonyMethod(typeof(Deliveries), nameof(Reset)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(Director), "Update"),
                postfix: new HarmonyMethod(typeof(Deliveries), nameof(Tick)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(HUD_AlliesPanel), "UpdateGoods"),
                postfix: new HarmonyMethod(typeof(Deliveries), nameof(Show)));
            Plugin.Patches.Patch(AccessTools.Method(typeof(HUD_AlliesPanel), "ButtonClicked"),
                prefix: new HarmonyMethod(typeof(Deliveries), nameof(Click)),
                postfix: new HarmonyMethod(typeof(Deliveries), nameof(Clicked)));
        }

        private static void Reset() { generation++; rules.Clear(); last = 0; state=AutoSendGoods.NewState(); planner=null; }

        private static Rule Find(int ally, int good)
        {
            foreach (var rule in rules)
                if (rule.Ally == ally && rule.Good == good) return rule;
            return null;
        }

        private static void Show(int ___curr_ally, int ___num_allies, int[] ___ally, int ___selectedGoods)
        {
            if (rules.Count == 0 || !MainViewModel.viewModelLoaded || !MainViewModel.Instance.Allies_SendGoodsViewVis ||
                ___curr_ally < 0 || ___curr_ally >= ___num_allies || ___ally==null || ___curr_ally>=___ally.Length) return;
            var rule = Find(___ally[___curr_ally], ___selectedGoods);
            if (rule != null && (rule.Paused || !rule.Managed)) MainViewModel.Instance.AlliesGoods_Info += rule.Paused?"  [Auto II]":"  [Auto " + rule.Amount + "]";
        }

        private static bool Click(string __0, int ___curr_ally, int ___num_allies, int[] ___ally,
            int ___selectedGoods, int ___selectedGoodsAmount)
        {
            if (!MainViewModel.viewModelLoaded || !MainViewModel.Instance.Allies_SendGoodsViewVis ||
                !(Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt))) return true;
            if (__0 == "Exit") { Reset(); return true; }
            if (__0 != "ConfirmGoods") return true;
            return Confirm(___curr_ally,___num_allies,___ally,___selectedGoods,___selectedGoodsAmount);
        }

        private static bool Confirm(int ___curr_ally,int ___num_allies,int[] ___ally,int ___selectedGoods,int ___selectedGoodsAmount)
        {
            try
            {
                if (___curr_ally < 0 || ___curr_ally >= ___num_allies || ___ally==null || ___curr_ally>=___ally.Length || ___selectedGoods < 1 ||
                    ___selectedGoods >= (int)Enums.Goods.Count || ___selectedGoodsAmount <= 0 || ___selectedGoodsAmount>short.MaxValue ||
                    !Ready(Director.instance)) return false;
                int player = GameData.Instance.playerID, ally = ___ally[___curr_ally];
                if(!state.ContainsGood(___selectedGoods) || player<1 || player>8 || ally<1 || ally>8 || !quote.IsAlliedLiving(player,ally))return false;
                int good = ___selectedGoods, amount = ___selectedGoodsAmount, session = generation;
                var vm = MainViewModel.Instance;
                var old = Find(ally, good);
                bool german = FatControler.locale == "dede";
                if(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift))
                {
                    if(old==null)
                    {
                        templateGood.Value=good;templateAmount.Value=amount;
                        vm.AlliesGoods_Info=(german?"Vorlage gespeichert ":"Template saved ")+amount;
                    }
                    else
                    {
                        old.Paused=!old.Paused;
                        if(old.Managed)
                        {
                            old.Amount=0;
                            state.RestoreRuleClock(player,ally,good,true,GameData.Instance.lastGameState.game_time);
                        }
                        old.Due=(long)GameData.Instance.lastGameState.game_time+old.Period;
                        vm.AlliesGoods_Info=old.Paused?"Auto II":old.Managed?"Auto":"Auto "+old.Amount;
                    }
                    return false;
                }
                if(Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl))
                {
                    if(old!=null || templateGood.Value!=good || templateAmount.Value<=0 || templateAmount.Value>amount)return false;
                    amount=templateAmount.Value;
                }
                var text = old != null ? (german ? "Automatische Lieferung beenden?" : "Stop automatic delivery?") :
                    (german ? "Wiederholt senden? " : "Send repeatedly? ") + "P"+ally+" · "+amount+" × "+(Enums.Goods)good +
                    " / " + interval / TimerCountdownPolicy.TicksPerSecond + " s, Reserve " + reserve +
                    (recipientLimit>0 ? (german ? ", Empfänger bis " : ", recipient up to ")+recipientLimit : "");
                HUD_ConfirmationPopup.ShowConfirmationMessage(german ? "Automatische Lieferung" : "Automatic delivery",
                    () => {
                        if (session != generation || !Director.instance.SimRunning || GameData.Instance.playerID != player ||
                            GameData.Instance.lastGameState==null || GameData.Instance.lastGameState.spectatorMode!=0 ||
                            !quote.IsAlliedLiving(player,ally)) return;
                        if (old != null) Remove(old);
                        else if (Find(ally, good) == null)
                        {
                            int now = GameData.Instance.lastGameState.game_time;
                            if (rules.Count == 0) last = now;
                            rules.Add(new Rule { Player = player, Ally = ally, Good = good, Amount = amount, Keep=reserve, Period=interval, Due = (long)now + interval });
                        }
                        vm.AlliesGoods_Info = old == null ? "Auto " + amount : (german ? "Beendet" : "Stopped");
                    }, () => {}, text);
            }
            catch (Exception ex) { Plugin.Log.LogError(ex); }
            return false;
        }

        private static bool Ready(Director director)
        {
            if (director == null || !director.SimRunning || director.Paused || !MainViewModel.viewModelLoaded) return false;
            var vm = MainViewModel.Instance;
            var state = GameData.Instance?.lastGameState;
            return vm != null && !vm.IsMapEditorMode && !vm.Show_HUD_MissionOver && !vm.Show_HUD_Briefing &&
                !vm.Show_HUD_IngameMenu && !vm.Show_HUD_LoadSaveRequesterMP && !vm.Show_HUD_OptionsMP && !vm.Show_HUD_Confirmation && state != null && state.game_paused == 0 &&
                state.spectatorMode == 0;
        }

        internal static bool StockAllows(int amount, int stock, int keep) =>
            amount > 0 && amount<=short.MaxValue && keep >= 0 && stock >= amount && stock - amount >= keep;

        private static void Tick(Director __instance)
        {
            if (rules.Count == 0 || !Ready(__instance)) return;
            try
            {
                var state = GameData.Instance.lastGameState;
                int now = state.game_time;
                if (rules[0].Player!=GameData.Instance.playerID || now < last) { Reset(); return; }
                if (now == last) return;
                last = now;
                if(planner!=null || rules.Exists(rule=>rule.Managed))
                {
                    if(!WorldView.Begin())return;
                    try
                    {
                        if(planner==null)planner=new AutoSendPlanner(Deliveries.state);
                        planner.Run(quote,now,1<<GameData.Instance.playerID);
                    }
                    finally{WorldView.End();}
                }
                for (int i = 0; i < rules.Count; i++)
                {
                    var r = rules[i];
                    int me = GameData.Instance.playerID, to = r.Ally;
                    if (me != r.Player || me == to || me < 1 || to < 1 || me >= state.teams.Length ||
                        to >= state.teams.Length || state.teams[me] != state.teams[to] ||
                        !(state.is_valid_player(to) || state.is_skirmish_player(to))) { Remove(r); return; }
                    if (r.Paused || (r.Managed?r.Amount<=0:now<r.Due)) continue;
                    int keep=r.Managed ? Deliveries.state.GetReserve(me,r.Good) : r.Keep;
                    int limit=r.Managed ? r.Maximum : recipientLimit;
                    int amount=Math.Min(r.Amount,short.MaxValue);
                    if(r.Managed)r.Amount=0;else r.Due=(long)now+r.Period;
                    int stockIndex=r.Good==(int)Enums.Goods.STORED_PITCH_REFINED ? (int)Enums.Goods.STORED_PITCH_RAW : r.Good;
                    if (!StockAllows(amount, state.resources[stockIndex], keep)) continue;
                    var roster = EngineInterface.GetMeritData();
                    if (roster[me,1] < 0 || roster[to,1] < 0) { Remove(r); return; }
                    // 427 copies the native actor into the payload. Keep both identity and
                    // queue admission stable through submission, including the reentrant lock.
                    if(!WorldView.Begin()) return;
                    try
                    {
                        if(!WorldView.CanDeliverLocked(me,to,r.Good,amount,keep,limit)) continue;
                        if(EngineInterface.GameAction(Enums.GameActionCommand.Ally_SendGoods, to, r.Good, amount)==0) return;
                        Remove(r);
                        Plugin.Log.LogWarning("Delivery rejected. Rule removed.");
                    }
                    finally { WorldView.End(); }
                    return; // At most one submission per observed tick. No catch-up.
                }
            }
            catch (Exception ex) { Reset(); Plugin.Log.LogError(ex); }
        }
    }
}
