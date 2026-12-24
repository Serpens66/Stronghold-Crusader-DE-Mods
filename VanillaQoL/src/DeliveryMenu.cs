using System;
using BugfixesAndQoL;
using Noesis;
using CrusaderDE;
using APIShared.Presentation;
using BugfixesAndQoL.AutoSend;
using BepInEx.Configuration;

namespace VanillaQoL
{
    internal static partial class WorldView
    {
        internal static int DeliveryStockLocked(int player,int good)=>
            player>=1 && player<=8 && good>0 && good<(int)Enums.Goods.Count?StockLocked(player,good):-1;
    }

    internal static partial class Deliveries
    {
        static ConfigEntry<int> seconds,keepStock,cap,templateGood,templateAmount;

        // The original planner quotes a fair share. Only Tick may submit an order.
        sealed class QuoteWorld : IAutoSendWorld
        {
            public int GetStock(int player,int good)=>WorldView.DeliveryStockLocked(player,good);
            public int GetFreeCapacity(int player,int good)
            {
                var rule=Find(player,good);
                if(rule==null || rule.Paused || !rule.Managed)return 0;
                int stock=GetStock(player,good);
                return stock<0?0:Math.Max(0,rule.Maximum-stock);
            }
            public bool IsAlliedLiving(int sender,int recipient)
            {
                var game=GameData.Instance.lastGameState;
                return sender==GameData.Instance.playerID && recipient!=sender && sender>0 && recipient>0 &&
                    Math.Max(sender,recipient)<game.teams.Length && game.teams[sender]==game.teams[recipient] &&
                    (game.is_valid_player(recipient) || game.is_skirmish_player(recipient));
            }
            public AutoSendTransferResult Transfer(int sender,int recipient,int good,int amount)
            {
                var r=Find(recipient,good);
                if(r!=null && !r.Paused && r.Managed && r.Player==sender)r.Amount=amount;
                return new AutoSendTransferResult(0,0,true);
            }
        }
        static readonly QuoteWorld quote=new QuoteWorld();
        static AutoSendPlanner planner;
        static AutoSendView view;
        static AutoSendState state=AutoSendGoods.NewState();
        static HUD_AlliesPanel attached;
        static bool showing, attempted;

        static FrameworkElement CreateEditor(AllyGoodsSectionContext context)
        {
            var panel=(Border)view.Create(context);
            foreach(var child in ((Grid)panel.Child).Children)
                if(child is CheckBox box && box.Name=="AutoSendChatMessages") box.Visibility=Visibility.Collapsed;
            return panel;
        }

        internal static void RefreshView()=>view?.Refresh();
        static void InstallUi()
        {
            APIShared.Internal.UnityMainThreadDispatch.thread=Environment.CurrentManagedThreadId;
            view=new AutoSendView(new AutoSendRuntime());
            if(!AllyGoodsPanelExtensions.TryRegisterSection(Plugin.PluginGuid,"auto-send",CreateEditor,
                AllyGoodsSectionPlacement.GoodsDialogBottom,out var section,out string reason,100))
                throw new InvalidOperationException(reason);
            view.RegisterDisclosure(section);
            if(!AllyGoodsPanelExtensions.TryRegisterGoodsAdornment(Plugin.PluginGuid,"auto-send-active-goods",view.CreateAdornment,
                out _,out reason,100))throw new InvalidOperationException(reason);
        }

        static void Clicked(HUD_AlliesPanel __instance,string __0,bool __runOriginal)
        {
            if(!__runOriginal || view==null)return;
            AllyPanelButtonEvents.completed?.Invoke(new AllyPanelButtonPostEventArgs{Panel=__instance,Button=__0});
        }

        static void AttachGoods(HUD_AlliesPanel panel)
        {
            var root=panel.FindName("LayoutRoot") as Grid;
            if(root==null)return;
            var frameStyle=root.TryFindResource("BDR_SH1DE60") as Style;
            var footerStyle=root.TryFindResource("BDR_SH1DEe") as Style;
            if(frameStyle==null || footerStyle==null)return;
            foreach(var child in root.Children)
                if(child is Button b && b.Style==frameStyle && b.Command==null &&
                    BindingOperations.GetBinding(b,UIElement.VisibilityProperty)?.Path?.Path=="Allies_GoodsViewVis")
                    AllyGoodsPanelAnchors.SetRole(b,AllyGoodsPanelAnchorRole.GoodsFrame);
            MarkFooter(root,footerStyle);
            var host=(Grid)OriginalUi.Element("Goods","APISharedAllyGoodsExtensionsHost",root);
            root.Children.Add(host);
            SHCDESE.API.GameXAMLManagerAPI.Instance.goods.OnNoesisElementBound(host);
            attached=panel;
        }
        static void MarkFooter(Panel parent,Style style)
        {
            bool confirm=false,cancel=false;
            Button background=null;
            foreach(var child in parent.Children)
            {
                if(child is Panel inner)MarkFooter(inner,style);
                if(!(child is Button button))continue;
                confirm|=button.CommandParameter as string=="ConfirmGoods";
                cancel|=button.CommandParameter as string=="CancelGoods";
                if(button.Command==null && button.Style==style)background=button;
            }
            if(!confirm || !cancel)return;
            AllyGoodsPanelAnchors.SetRole(parent,AllyGoodsPanelAnchorRole.Footer);
            if(background!=null) AllyGoodsPanelAnchors.SetRole(background,AllyGoodsPanelAnchorRole.FooterBackground);
        }
        internal static void Present()
        {
            var main=MainViewModel.viewModelLoaded?MainViewModel.Instance:null;
            bool open=main!=null && main.AlliesPanelVisible && main.Allies_GoodsViewVis;
            if(!open && !showing)return;
            showing=open;
            try
            {
                if(!attempted && open){attempted=true;InstallUi();}
                if(view==null)return;
                if(open && main.HUDAlliesPanel!=null && main.HUDAlliesPanel!=attached) AttachGoods(main.HUDAlliesPanel);
                PresentationEvents.Gui();
                view.Refresh();
            }
            catch(Exception e){Plugin.Log.LogError(e);Reset();view=null;}
        }

        static void Remove(Rule rule)
        {
            rules.Remove(rule);
            if(rule.Managed)state.TryEditRule(rule.Player,rule.Ally,rule.Good,AutoSendEdit.Enabled,0,false,out _);
        }

        internal static AutoSendDisplay Display(AllyGoodsPanelContext c,bool[] active)
        {
            var data=new AutoSendDisplay{SessionId=generation,SenderPlayerId=c.LocalPlayerId,ChatMessages=true,ChatSuppressionUnavailable=true};
            if(active!=null)Array.Clear(active,0,active.Length);
            var game=GameData.Instance?.lastGameState;
            int me=c.LocalPlayerId,to=c.RecipientPlayerId,good=(int)c.Good.GetValueOrDefault();
            if(!c.IsSendMode || game==null || me<1 || me>8 || me!=GameData.Instance.playerID ||
                game.spectatorMode!=0 || c.ViewedPlayerId!=me || !Ready(Director.instance))return data;
            data.SenderReady=true;
            if(to<1 || to>8 || me==to || game.teams.Length<=Math.Max(me,to) || game.teams[me]!=game.teams[to])
            {data.RecipientReadiness=AutoSendRecipientReadiness.NotAllied;return data;}
            if(!game.is_valid_player(to) && !game.is_skirmish_player(to))
            {data.RecipientReadiness=AutoSendRecipientReadiness.NotLiving;return data;}
            data.RecipientReadiness=AutoSendRecipientReadiness.AlliedLiving;
            if(active!=null)for(int i=0;i<active.Length;i++)active[i]=Find(to,(int)AutoSendGoods.Values[i])!=null;
            if(!state.ContainsGood(good))return data;
            data.Selected=data.Ready=true;
            data.Reserve=state.GetReserve(me,good);
            var existing=Find(to,good);
            data.Paused=existing!=null && existing.Paused;
            if(existing!=null && !existing.Managed)
            {
                data.Reserve=existing.Keep;
                data.Rule=FixedDisplay(existing);
            }
            else data.Rule=state.GetRule(me,to,good);
            return data;
        }

        static AutoSendRule FixedDisplay(Rule r)=>new AutoSendRule(0,r.Amount,true,r.Period/TimerCountdownPolicy.TicksPerSecond);

        static void EditFixed(Rule rule,AutoSendEdit operation,int amount,bool enabled)
        {
            if(operation==AutoSendEdit.Reserve){if(amount>=0)rule.Keep=amount;return;}
            if(!AutoSendRuleEdits.TryApply(FixedDisplay(rule),operation,amount,enabled,out var next,out _))return;
            if(!next.Enabled){Remove(rule);return;}
            if(operation==AutoSendEdit.Interval)
            {
                rule.Period=next.IntervalTicks;
                rule.Due=(long)GameData.Instance.lastGameState.game_time+rule.Period;
                return;
            }
            // Fixed shipments and the Modpack editor use different meanings of "maximum".
            // Only convert after the player confirms the new target stock and shared reserve.
            if(operation!=AutoSendEdit.Minimum && operation!=AutoSendEdit.Maximum)return;
            int session=generation,me=rule.Player,to=rule.Ally,good=rule.Good;
            int keep=state.GetReserve(me,good);
            bool de=FatControler.locale=="dede";
            string text=(de?"Festmenge durch Zielbestand ersetzen? ":"Replace fixed shipment with stock targets? ")+
                $"P{to} · {next.Minimum}–{next.Maximum} · {next.IntervalSeconds} s · Reserve {keep}";
            HUD_ConfirmationPopup.ShowConfirmationMessage(de?"Automatische Lieferung":"Automatic delivery",()=>{
                if(session!=generation || !ReferenceEquals(Find(to,good),rule) || rule.Managed ||
                    Director.instance==null || !Director.instance.SimRunning || GameData.Instance?.lastGameState==null ||
                    GameData.Instance.lastGameState.spectatorMode!=0 || !quote.IsAlliedLiving(me,to) ||
                    state.GetReserve(me,good)!=keep)return;
                int now=GameData.Instance.lastGameState.game_time;
                if(!state.TrySetRule(me,to,good,next.Minimum,next.Maximum,true,next.IntervalSeconds,now,out _))return;
                rule.Managed=true;
                rule.Amount=0;
                rule.Maximum=next.Maximum;
                rule.Period=next.IntervalTicks;
                state.RestoreRuleClock(me,to,good,true,now);
                RefreshView();
            },RefreshView,text);
        }

        internal static void Edit(long session,AutoSendEdit operation,int recipient,int good,int amount,bool enabled)
        {
            if(session!=generation || !AllyGoodsPanelExtensions.TryGetContext(out var c) || c.RecipientPlayerId!=recipient ||
                !c.Good.HasValue || (int)c.Good.Value!=good || !Display(c,null).Ready)return;
            int me=c.LocalPlayerId;
            var r=Find(recipient,good);
            if(r!=null && !r.Managed)
            {
                EditFixed(r,operation,amount,enabled);
                return;
            }
            if(operation==AutoSendEdit.Reserve){state.TrySetReserve(me,good,amount,out _);return;}
            if(!state.TryEditRule(me,recipient,good,operation,amount,enabled,out _))return;
            var next=state.GetRule(me,recipient,good);
            if(!next.Enabled){if(r!=null)rules.Remove(r);return;}
            int now=GameData.Instance.lastGameState.game_time;
            if(r==null)
            {
                if(rules.Count==0) last=now;
                r=new Rule{Player=me,Ally=recipient,Good=good,Managed=true};
                rules.Add(r);
            }
            r.Amount=0;
            if(r.Period!=next.IntervalTicks)
                state.RestoreRuleClock(me,recipient,good,true,now);
            r.Period=next.IntervalTicks;r.Maximum=next.Maximum;
        }
    }
}

namespace BugfixesAndQoL.AutoSend
{
    internal sealed partial class AutoSendRuntime
    {
        internal bool LocalFeatureEnabled=>true;
        internal void EditCaptured(long session,AutoSendEdit operation,int recipient,int good,int amount,bool enabled)=>
            VanillaQoL.Deliveries.Edit(session,operation,recipient,good,amount,enabled);
        internal AutoSendDisplay ReadDisplay(AllyGoodsPanelContext context,bool[] activeGoods=null)=>
            VanillaQoL.Deliveries.Display(context,activeGoods);
        internal void RequestViewRefresh()=>AutoSendViewRefresh();
        static void AutoSendViewRefresh()=>VanillaQoL.Deliveries.RefreshView();
    }
}
