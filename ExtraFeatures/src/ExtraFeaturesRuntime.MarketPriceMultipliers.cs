// Feature: Register ExtraFeatures factors with APIShared's one market-price owner.
using APIShared.Economy;
using APIShared.Modifiers;
using SHCDESE.Interop;
using System;

namespace ExtraFeatures
{
    public sealed partial class ExtraFeaturesRuntime
    {
        private MarketPriceModifierHandle marketPriceModifier;
        private sealed class MarketFactors
        {
            internal readonly decimal[] Buy, Sell;
            internal MarketFactors(decimal[] buy, decimal[] sell) { Buy = buy; Sell = sell; }
        }
        private MarketFactors marketFactors;
        // Startup registration failure, reported when the multipliers are first wanted (null = registered or not tried).
        private string marketPriceUnavailable;
        // True once the multipliers were wanted; before that a disabled apply does nothing, as before startup registration.
        private bool marketPriceActivated;

        // LibraryLoaded only (inside APIShared's startup patch window). The first registration installs APIShared's
        // native market-price hook for the process, so it is never written during a running mission; the handle
        // starts disabled and the settings only switch it logically (AGENTS/native-hooks.md, RedBird finding).
        // It is registered even with EnableMod off, so APIShared's broker also runs then. User decision 12.12.2026:
        // ExtraFeatures off means Vanilla. A save with ExtraFeatures price factors loaded while ExtraFeatures is off
        // gets the saved Vanilla base prices back, because the disabled handle contributes nothing (see
        // Findings/RedBird-ThreadPatchScope-Deadlock.md, "Späte Installationen beim Start").
        private void RegisterMarketPriceModifier()
        {
            if (marketPriceModifier != null || marketPriceUnavailable != null) return;
            try
            {
                if (!MarketPriceModifiers.TryRegister(ExtraFeaturesPlugin.PluginGuid, "market-price-factors",
                    GetMarketPriceContribution, out marketPriceModifier, out string reason))
                    marketPriceUnavailable = string.IsNullOrEmpty(reason) ? "registration was refused" : reason;
            }
            catch (Exception ex) { marketPriceModifier = null; marketPriceUnavailable = ex.Message; }
        }

        private void ApplyMarketPriceMultipliers()
        {
            bool enabled = Shared.GameplayModActivationGate.IsEnabled(settings.EnableMod) &&
                !APIShared.GameModes.GameModeHelper.IsMapEditor();
            if (!enabled && !marketPriceActivated) return;
            // No late registration: it would patch the native market helpers during a running game.
            if (marketPriceModifier == null)
                throw new InvalidOperationException("Shared market-price modifiers unavailable: " +
                    (marketPriceUnavailable ?? "not registered at library load"));
            marketPriceActivated = true;
            var buy = new decimal[GoodsCount];
            var sell = new decimal[GoodsCount];
            for (int i = 0; i < GoodsCount; i++)
            {
                buy[i] = (decimal)MarketGoodPriceDefinition.CombineMultipliers(settings.MarketBuyPriceMultiplier,
                    settings.GetMarketGoodPriceMultiplier((eGoods)i, true));
                sell[i] = (decimal)MarketGoodPriceDefinition.CombineMultipliers(settings.MarketSellPriceMultiplier,
                    settings.GetMarketGoodPriceMultiplier((eGoods)i, false));
            }
            // Publish complete immutable arrays; queries never read a partly updated settings table.
            System.Threading.Volatile.Write(ref marketFactors, new MarketFactors(buy, sell));
            marketPriceModifier.SetEnabled(enabled);
            MarketPriceModifiers.Refresh();
        }

        private ValueModifierContribution GetMarketPriceContribution(MarketPriceModifierContext context)
        {
            if (context.IsAIPlayer && aiMarketVanillaPriceHook != null && aiMarketVanillaPriceHook.UseVanillaAIPricesForSession)
                return ValueModifierContribution.None;
            MarketFactors factors = System.Threading.Volatile.Read(ref marketFactors);
            decimal[] values = factors == null ? null : context.Direction == MarketPriceDirection.Buy ? factors.Buy : factors.Sell;
            int good = (int)context.Good;
            if (values == null || good < 0 || good >= values.Length || values[good] == 1m)
                return ValueModifierContribution.None;
            return ValueModifierContribution.Factor(values[good], ValueModifierStage.BeforeFixedValue);
        }

        private void RestoreTradeBasePrices(bool endSession = false) => marketPriceModifier?.SetEnabled(false);
    }
}
