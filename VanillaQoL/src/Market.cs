using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using CrusaderDE;
using Noesis;

namespace VanillaQoL
{
    internal static class Market
    {
        private static int[] order;
        private static bool active;
        private static Grid row,host;
        private static readonly List<Button> shortcuts=new List<Button>();
        private static bool failed;
        private static readonly List<TextBlock> labels=new List<TextBlock>();

        private static bool InMarket(MainViewModel vm)
        {
            var data=GameData.Instance;
            var state=data?.lastGameState;
            return data!=null && data.app_mode==16 &&
                (data.app_sub_mode==25 || (data.app_sub_mode>=53 && data.app_sub_mode<=56)) &&
                state!=null && state.spectatorMode==0 && state.in_structure>0 &&
                state.in_structure_type==(int)Enums.eStructs.STRUCT_TRADEPOST &&
                state.trade_buy_amounts!=null && vm!=null && vm.Show_InGameUI && ObserverPanel.Ready(vm);
        }

        private static void Choose(object sender,RoutedEventArgs args)
        {
            args.Handled=true;
            var vm=MainViewModel.Instance;
            if(!InMarket(vm) || !(sender is Button button) || !(button.CommandParameter is string key) ||
                !int.TryParse(key,out int good) || Array.IndexOf(order,good)<0) return;
            var prices=GameData.Instance.lastGameState.trade_buy_amounts;
            if(good<prices.Length && prices[good]>=0) vm.ButtonExtendedFeaturesFunction(key);
        }

        internal static void Hide()
        {
            if(row!=null && row.Visibility!=Visibility.Collapsed) row.Visibility=Visibility.Collapsed;
        }

        internal static void Refresh(MainViewModel vm)
        {
            if(!active || failed) return;
            if(!InMarket(vm)) { Hide(); return; }
            try
            {
                var layer=LocalHud.Layer(vm.HUDRoot);
                if(layer==null) return;
                if(row==null || !ReferenceEquals(host,layer))
                {
                    host=layer;
                    shortcuts.Clear(); labels.Clear();
                    row=new Grid { VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Center,
                        Margin=new Thickness(0,104,0,0),Height=146,Width=640 };
                    for(int i=0;i<order.Length;i++)
                    {
                        int good=order[i];
                        int sprite=(int)vm.goodsSpriteEnumFromGoodsEnum((Enums.Goods)good);
                        var icon=new Image { Source=vm.GameSprites[sprite],Width=28,Height=28,Stretch=Stretch.Uniform };
                        var button=new Button {Width=60,Height=38,Content=icon,CommandParameter=good.ToString(),
                            VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,
                            Margin=new Thickness(64*(i%10),73*(i/10),0,0)};
                        button.Click+=Choose;
                        shortcuts.Add(button);
                        row.Children.Add(button);
                        var badge=new TextBlock { Width=62,FontSize=12,TextAlignment=TextAlignment.Center,
                            Foreground=new SolidColorBrush(Colors.White),Background=new SolidColorBrush(Color.FromArgb(210,38,28,18)),
                            IsHitTestVisible=false,VerticalAlignment=VerticalAlignment.Top,HorizontalAlignment=HorizontalAlignment.Left,
                            Margin=new Thickness(64*(i%10),39+73*(i/10),0,0) };
                        labels.Add(badge);
                        row.Children.Add(badge);
                    }
                    layer.Children.Add(row);
                }
                var prices=GameData.Instance.lastGameState.trade_buy_amounts;
                for(int i=0;i<order.Length;i++)
                {
                    int good=order[i];
                    var state=GameData.Instance.lastGameState;
                    bool available=good<prices.Length && prices[good]>=0;
                    shortcuts[i].IsEnabled=available;
                    var stock=state.resources;
                    var buy=state.trade_buy_costs;
                    var sell=state.trade_sell_costs_fixed;
                    string value=available && stock!=null && buy!=null && sell!=null && good<stock.Length && good<buy.Length && good<sell.Length ?
                        stock[good]+"\n"+(buy[good]/5)+" / "+sell[good] : "–";
                    if(labels[i].Text!=value) labels[i].Text=value;
                }
                row.Visibility=Visibility.Visible;
            }
            catch(Exception e){ failed=true; Hide(); Plugin.Log.LogError(e); }
        }

        internal static void Install(ConfigFile config)
        {
            order = MarketGoodsOrderDefinition.CreateHdOrder();
            string preference = config.Bind("Local","MarketOrder", string.Join(",", order),
                "Comma-separated goods IDs. Delete this entry to restore the HD order.").Value;
            var parsed = preference.Split(',').Select(s => int.TryParse(s, out int n) ? n : -1).ToArray();
            if (MarketGoodsOrderDefinition.IsValid(parsed)) order = parsed;
            else Plugin.Log.LogWarning("Invalid MarketOrder, using HD order.");
            var icons = AccessTools.PropertySetter(typeof(MainViewModel), nameof(MainViewModel.TradeGoodsAmountText));
            var clicks = AccessTools.Method(typeof(MainViewModel), "ButtonCycleTradeGoodsType");
            if (icons == null) throw new MissingMethodException("TradeGoodsAmountText setter");
            Rewrite(PatchProcessor.GetOriginalInstructions(clicks), 2);
            Plugin.Patches.Patch(icons, postfix: new HarmonyMethod(typeof(Market), nameof(Icons)));
            Plugin.Patches.Patch(clicks, transpiler: new HarmonyMethod(typeof(Market), nameof(Clicks)));
            active = true;
        }

        // The market sets the amount label immediately after both neighbour sprites.
        // Refresh those two bindings only while this panel is being populated.
        private static void Icons(MainViewModel __instance)
        {
            if (!active) return;
            try
            {
                var state = GameData.Instance?.lastGameState;
                const int TradePanel = 57;
                if (state == null || state.app_sub_mode != TradePanel) return;
                int left = (int)__instance.goodsSpriteEnumFromGoodsEnum((Enums.Goods)Previous(state));
                int right = (int)__instance.goodsSpriteEnumFromGoodsEnum((Enums.Goods)Next(state));
                if (left < 0 || right < 0 || Math.Max(left,right) >= __instance.GameSprites.Count ||
                    Math.Max(left,right) >= __instance.GameSpriteDims.GetLength(0))
                    throw new InvalidOperationException("Missing trade sprite");
                __instance.TradePrevGoodsImage = __instance.GameSprites[left];
                __instance.SetSpriteWidth3(left,50);
                __instance.TradeNextGoodsImage = __instance.GameSprites[right];
                __instance.SetSpriteWidth4(right,50);
            }
            catch (Exception ex) { active = false; Plugin.Log.LogError(ex); }
        }

        private static IEnumerable<CodeInstruction> Clicks(IEnumerable<CodeInstruction> source) => Rewrite(source, 2);

        // Replace only the UI's two neighbour reads. The original handler still owns the
        // navigation action, automatic trade confirmation and slider refresh.
        private static List<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source, int expected)
        {
            int prev = 0, next = 0;
            var code = source.Select(i => new CodeInstruction(i)).ToList();
            foreach (var i in code)
            {
                if (i.opcode != OpCodes.Ldfld || !(i.operand is FieldInfo field) ||
                    field.DeclaringType != typeof(EngineInterface.PlayState) || field.FieldType != typeof(short)) continue;
                bool back = field.Name == nameof(EngineInterface.PlayState.trading_prev_goods);
                if (!back && field.Name != nameof(EngineInterface.PlayState.trading_next_goods)) continue;
                if (back) prev++; else next++;
                i.opcode = OpCodes.Call;
                i.operand = AccessTools.Method(typeof(Market), back ? nameof(Previous) : nameof(Next));
            }
            if (prev != expected || next != expected) throw new InvalidOperationException("Market navigation changed");
            return code;
        }

        private static short Previous(EngineInterface.PlayState state) => Pick(state, -1, state.trading_prev_goods);
        private static short Next(EngineInterface.PlayState state) => Pick(state, 1, state.trading_next_goods);

        private static short Pick(EngineInterface.PlayState state, int step, short vanilla)
        {
            if (!active || state.trade_buy_amounts == null) return vanilla;
            int start = Array.IndexOf(order, (int)state.trading_current_goods);
            if (start < 0) return vanilla;
            for (int i = 1; i < order.Length; i++)
            {
                int id = order[(start + i * step + order.Length) % order.Length];
                if (id < state.trade_buy_amounts.Length && state.trade_buy_amounts[id] >= 0) return (short)id;
            }
            return vanilla;
        }
    }
}
