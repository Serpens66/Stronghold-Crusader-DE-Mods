using BepInEx.Configuration;
using HarmonyLib;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using CrusaderDE;

namespace VanillaQoL
{
    internal static class Market
    {
        private static int[] order;
        private static bool active;
        internal static void Install(ConfigFile config)
        {
            order = MarketGoodsOrderDefinition.CreateHdOrder();
            string preference = config.Bind("Local","MarketOrder", string.Join(",", order),
                "Comma-separated goods IDs. Delete this entry to restore the HD order.").Value;
            var parsed = preference.Split(',').Select(s => int.TryParse(s, out int n) ? n : -1).ToArray();
            if (MarketGoodsOrderDefinition.IsValid(parsed)) order = parsed;
            else Plugin.Log.LogWarning("Invalid MarketOrder, using HD order.");
            var icons=AccessTools.Method(typeof(FatControler),"NoesisGUIUpdateChecksInGame");
            var clicks=AccessTools.Method(typeof(MainViewModel),"ButtonCycleTradeGoodsType");
            Icons(PatchProcessor.GetOriginalInstructions(icons));
            Rewrite(PatchProcessor.GetOriginalInstructions(clicks),2);
            Plugin.Patches.Patch(icons,transpiler:new HarmonyMethod(typeof(Market),nameof(Icons)));
            Plugin.Patches.Patch(clicks,transpiler:new HarmonyMethod(typeof(Market),nameof(Clicks)));
            active=true;
        }

        // Replace the two neighbour reads where Vanilla resolves V_59 and V_60.
        // Only the four corresponding UI setters are eligible for deduplication.
        private static IEnumerable<CodeInstruction> Icons(IEnumerable<CodeInstruction> source)
        {
            var code=Rewrite(source,1);
            Redirect(code,"set_TradePrevGoodsImage",nameof(LeftImage));
            Redirect(code,"set_TradeNextGoodsImage",nameof(RightImage));
            Redirect(code,"SetSpriteWidth3",nameof(LeftSize));
            Redirect(code,"SetSpriteWidth4",nameof(RightSize));
            return code;
        }

        static void Redirect(List<CodeInstruction> code,string setter,string replacement)
        {
            var original=AccessTools.Method(typeof(MainViewModel),setter);
            var call=code.Single(i=>i.Calls(original));
            call.opcode=OpCodes.Call;
            call.operand=AccessTools.Method(typeof(Market),replacement);
        }
        static void LeftImage(MainViewModel view,Noesis.ImageSource image)
        {
            if(!active || !ReferenceEquals(view.TradePrevGoodsImage,image))view.TradePrevGoodsImage=image;
        }
        static void RightImage(MainViewModel view,Noesis.ImageSource image)
        {
            if(!active || !ReferenceEquals(view.TradeNextGoodsImage,image))view.TradeNextGoodsImage=image;
        }
        static void LeftSize(MainViewModel view,int sprite,int scale)
        {
            if(!active || view.SpriteWidth3!=view.GameSpriteDims[sprite,0]*scale/100 ||
               view.SpriteHeight3!=view.GameSpriteDims[sprite,1]*scale/100)view.SetSpriteWidth3(sprite,scale);
        }
        static void RightSize(MainViewModel view,int sprite,int scale)
        {
            if(!active || view.SpriteWidth4!=view.GameSpriteDims[sprite,0]*scale/100 ||
               view.SpriteHeight4!=view.GameSpriteDims[sprite,1]*scale/100)view.SetSpriteWidth4(sprite,scale);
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
