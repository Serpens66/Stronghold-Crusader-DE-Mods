using BepInEx.Configuration;
using CrusaderDE;
using HarmonyLib;
using System;
using static VanillaQoL.PartyMenu;

namespace VanillaQoL
{
    internal static partial class Deliveries
    {
        private static ConfigEntry<int> seconds,keepStock,cap,templateGood,templateAmount;
        private static int rulePage;

        internal static void Menu(HUD_AlliesPanel panel)
        {
            if(panel==null || !MainViewModel.Instance.Allies_SendGoodsViewVis) return;
            int session=generation;
            int Read(string key)=>(int)AccessTools.Field(typeof(HUD_AlliesPanel),key).GetValue(panel);
            int[] Allies()=>(int[])AccessTools.Field(typeof(HUD_AlliesPanel),"ally").GetValue(panel);
            void Draw()
            {
                if(session!=generation || !panel.IsVisible || !MainViewModel.Instance.Allies_SendGoodsViewVis) { Close(); return; }
                int index=Read("curr_ally"),count=Read("num_allies"),good=Read("selectedGoods"),amount=Read("selectedGoodsAmount");
                var list=Allies();
                int ally=list!=null && index>=0 && index<count && index<list.Length?list[index]:0;
                Title(T("Lieferungen","Deliveries"));
                if(ally>0 && good>0 && good<(int)Enums.Goods.Count && amount>0)
                {
                    Title("P"+ally+" · "+amount+" × "+(Enums.Goods)good);
                    if(Find(ally,good)==null)
                        Item(T("Start bestätigen …","Confirm start …"),()=>Start(amount));
                    Item(T("Als Vorlage speichern","Save as template"),()=>{
                        templateGood.Value=good; templateAmount.Value=amount; Refresh();
                    });
                    if(templateGood.Value==good && templateAmount.Value>0 && templateAmount.Value<=amount && Find(ally,good)==null)
                        Item(T("Vorlage starten … ","Start template … ")+templateAmount.Value,()=>Start(templateAmount.Value));
                    void Start(int value)
                    {
                        Close();
                        if(generation!=session || !panel.IsVisible || !MainViewModel.Instance.Allies_SendGoodsViewVis ||
                            Read("curr_ally")!=index || Read("num_allies")<=index || Allies()[index]!=ally ||
                            Read("selectedGoods")!=good || Read("selectedGoodsAmount")<value) return;
                        Confirm(index,count,list,good,value);
                    }
                }
                else Title(T("Zuerst Empfänger, Ware und Menge wählen.","Choose recipient, goods and amount first."));
                if(templateAmount.Value>0) Title(T("Vorlage ","Template ")+templateAmount.Value+" × "+(Enums.Goods)templateGood.Value);
                Title(T("Für alle Regeln","All rules"));
                Item(T("Intervall ","Interval ")+seconds.Value+" s   +1 / Shift −1 / Ctrl ×10",()=>{
                    seconds.Value=Adjust(seconds.Value,1,300);
                    interval=seconds.Value*TimerCountdownPolicy.TicksPerSecond;
                    foreach(var r in rules) r.Due=(long)GameData.Instance.lastGameState.game_time+interval;
                    Refresh();
                });
                Item("Reserve "+reserve+"    + / Shift −",()=>{ reserve=keepStock.Value=Adjust(reserve,0,int.MaxValue); Refresh(); });
                Item(T("Empfängerlimit ","Recipient limit ")+recipientLimit+"    + / Shift −",()=>{
                    recipientLimit=cap.Value=Adjust(recipientLimit,0,int.MaxValue); Refresh();
                });
                if(rules.Count==0) return;
                rulePage%=rules.Count;
                var rule=rules[rulePage];
                Item((rulePage+1)+"/"+rules.Count+"   P"+rule.Ally+"  "+rule.Amount+" × "+(Enums.Goods)rule.Good+"  ›",()=>{rulePage++;Refresh();});
                Item(rule.Paused?T("Pausiert · Fortsetzen","Paused · Resume"):T("Aktiv · Pausieren","Active · Pause"),()=>{
                    rule.Paused=!rule.Paused;
                    rule.Due=(long)GameData.Instance.lastGameState.game_time+interval;
                    Refresh();
                });
                Item(T("Diese Regel beenden","Stop this rule"),()=>{rules.Remove(rule);Refresh();});
            }
            PartyMenu.Show(Draw);
        }
        private static int Adjust(int value,int min,int max)
        {
            long change=UnityEngine.Input.GetKey(UnityEngine.KeyCode.LeftControl)?10L:1L;
            if(UnityEngine.Input.GetKey(UnityEngine.KeyCode.LeftShift)) change=-change;
            return (int)Math.Max(min,Math.Min(max,value+change));
        }
    }
}
