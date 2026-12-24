namespace BugfixesAndQoL.AI.Market
{
    internal static partial class MarketPendingDemandFix
    {
        internal struct Request
        {
            internal MarketDemandTarget Target;
            internal MarketAmmoDemandSource.Origin AmmoOrigin;
            internal int SourceRva, SourceStock, GoalAmount, PolicySourceRva, WriteRva, WriteAmount;
            internal long Sequence, GoalSession, WriteSession, WriteSequence;
            internal bool WaitingAfter;

            internal bool ObserveDemand(int stock, int before, int amount, int aicId, long policy,
                MarketDemandSourceFamily family, bool material, int padding, MarketAmmoDemandSource.Origin ammoOrigin,
                out bool keepOrigin)
            {
                keepOrigin = false;
                if (family == MarketDemandSourceFamily.Ammo)
                {
                    bool same = AmmoOrigin.SameIdentity(ammoOrigin);
                    if (!Target.ObserveAutoAmmoStore(stock, before, amount, MarketAmmoDemandSource.RequiredStone,
                        aicId, policy, same, out keepOrigin))
                        return false;
                }
                else if (material)
                {
                    int oldCost = Target.MaterialCost;
                    if (!Target.ObserveMaterialStore(stock, before, amount, padding, aicId, policy, out bool merged))
                        return false;
                    keepOrigin = merged && Target.MaterialCost == oldCost;
                }
                else if (!Target.ObserveFixedStore(stock, before, amount, aicId, policy, family, out keepOrigin))
                    return false;

                // One cell serves both siege reloads and construction, even after a purchase closes.
                AmmoOrigin = Target.Policy == MarketDemandPolicy.AutoAmmo ? ammoOrigin : default;
                return true;
            }

            internal MarketDemandSaveRow ToSaveRow(int player, int good) => new MarketDemandSaveRow
            {
                Player = player, Good = good, SourceRva = SourceRva, PolicySourceRva = PolicySourceRva,
                SourceStock = SourceStock, GoalAmount = GoalAmount, Target = Target,
                UnitId = AmmoOrigin.UnitId, UnitOwner = AmmoOrigin.Owner,
                UnitGlobalId = AmmoOrigin.GlobalId, UnitCreationTick = AmmoOrigin.CreationTick
            };
        }
    }
}
