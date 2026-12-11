namespace APIShared.Economy
{
    // Test-only shape of the registration identity read by the linked MarketPriceCompositionTrace;
    // the real handle (MarketPriceModifiers.cs) needs the full runtime and is not linked here.
    public sealed class MarketPriceModifierHandle
    {
        internal readonly string Owner, Id;
        internal readonly int Order;
    }
}
