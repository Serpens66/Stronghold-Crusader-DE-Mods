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
