using System.Threading;
using APIShared.Economy;

namespace UiAcceptance
{
    // Observe the actual AI workload. Never retain a profile pointer or request a trade.
    internal static class AiMarketProbe
    {
        private static AiMarketRegistration registration;
        private static int pending, errors, decisions, recruits, buys, sales;

        internal static void Start()
        {
            Runner.Require(registration == null && UiAcceptancePlugin.LastContext != null &&
                !UiAcceptancePlugin.LastContext.Mode.IsRealMultiplayer, "expected local AI mission");
            Runner.Require(AiMarketEvents.IsAvailable && AiMarketEvents.CheckIntegrity(), AiMarketEvents.Diagnostic);
            Runner.Require(AiMarketEvents.TryRegister(UiAcceptancePlugin.Guid, "acceptance.market",
                Begin, End, out registration, out string diagnostic,
                onFailure: _ => Interlocked.Increment(ref errors)), diagnostic);
            registration.SetEnabled(true);
        }

        private static long Begin(AiMarketContext context)
        {
            Interlocked.Increment(ref pending);
            return context.InvocationId;
        }

        private static void End(AiMarketContext context, long token, bool completed, int rawResult)
        {
            if (Interlocked.Decrement(ref pending) < 0 || !completed || token != context.InvocationId)
                Interlocked.Increment(ref errors);
            switch (context.Operation)
            {
                case AiMarketOperation.PurchaseDecision: Interlocked.Increment(ref decisions); break;
                case AiMarketOperation.Recruitment: Interlocked.Increment(ref recruits); break;
                case AiMarketOperation.Buy: Interlocked.Increment(ref buys); break;
                case AiMarketOperation.Sell: Interlocked.Increment(ref sales); break;
                default: Interlocked.Increment(ref errors); break;
            }
        }

        internal static void Finish()
        {
            Runner.Require(registration != null, "market observation missing");
            lock (HuntSteps.Engine())
            {
                registration.SetEnabled(false);
                AcceptLog.Info($"MARKET_PAIRS decisions={decisions} recruits={recruits} buys={buys} sales={sales} pending={pending} errors={errors}");
                Runner.Require(AiMarketEvents.CheckIntegrity() && pending == 0 && errors == 0 &&
                    decisions + recruits > 0, "missing or incomplete AI market callbacks");
            }
        }
    }
}
