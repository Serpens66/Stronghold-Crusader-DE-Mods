# Recruitment gold integration

UnitCosts 1.0.48 requires APIShared 0.107.0 or later. Update the plugin and
its bootstrap patcher together on every peer.

Existing presets stay valid. The additional host setting PlayerCosts uses the
sparse Human and AI format described in BuildingCosts/PlayerCosts.md, with
unit or variant keys. Empty fields inherit and zero removes the line. UnitCosts applies global unit rows to the
Script Extender so AI and global readers keep their configured basis. A global
value of -1 releases the owned override. Signed Human and AI changes enter
APIShared.Recruitment.RecruitmentGold before temporary multipliers. The result
cannot fall below zero. A 16-gold troop with a human adjustment of -4 and a
half-price effect costs 6. A player without either adjustment pays 16.

Legacy preset rows migrate to the versioned adjustment format in BuildingCosts/PlayerCosts.md.
Normal recruitment removes gold from the extra resource rows used for
affordability, Ctrl limits, extra tooltip lines and transition payment. APIShared reserves configured
goods before creation and commits only on success. Stable horses retain their
physical requirement. Signed legacy adjustments are independent of fixed rows. Siege tent placement still
uses construction costs, including any human gold adjustment.

Variant rows use the registered order key. Producers using the existing
VariantOrders.TryPurchase contract still pay all quoted extras. Producers using
TryQuoteRecruitment and TryPurchaseRecruitment receive only the remaining extras.
The native debit already includes the variant gold adjustment. The producer
must deliver the identity to the synchronized purchase, mark the pending unit
and handle only the extras left in VariantQuote. PurchaseCosts already owns
its configured goods. An ordinary queued carrier order cannot be
converted into a variant purchase by marking it later.

See the APIShared EFFECTS guide for ordering and lifetime. Run EffectAcceptance.prices
with the matching development SDK, Script Extender and UnitCosts. Use
EffectAcceptance.values for the separate vanilla-price control.

## Verification on 2026-12-25

Local Tests.ps1 runs 235 (prices) and 236 (values) used the same APIShared
workspace package. Run 235 checked a human quote of 12 and AI quote of 16,
a paid variant at (20 + 4) × 1.5 after save/load and a queued ordinary purchase
at 6 with zero gold left. The managed menu showed 6, allowed three at 18,
disabled the button at 5 and returned to 12 after removal. Run 236 repeated
the discounted purchase without UnitCosts. The tests seed the menu state and
exercise the real GUI update without physical input. The European archer
check used a dry run at 20. AI checks cover quotes only.

MP-mod-drift-host run 237 (paired 473) used a dedicated APIShared price
rule without UnitCosts. The client first had a different factor and later
lost it. After each real resync both peers confirmed 20 for player 1 and
44 for player 2. This checks replication of the effect against matching
permanent rules. It does not exercise a multiplayer purchase.

Run 254 with APIShared 0.108.0 used a Human price of 12 and AI price of 19.
After reload the variant paid 36 gold and four cloth. A queued original paid
six gold and two cloth. The loaded ArabTroopCostsText showed the two-cloth
charge and balances of eight and six. With enough gold for eight units, the
six cloth limited the maximum to three. Holding all six disabled recruitment
and reduced the maximum to zero.

Run 252 exposed an existing lobby hazard. Rebuilding the serialized Human
rows while enabling gameplay changed the host snapshot after map preparation.
Runtime refresh now updates the editor without publishing another setting.

Run 257 repeated the HUD and price checks. MP-player-costs-host 258
(paired 480) used both real mods. Both peers saw 1999 gold plus one
incoming at tick 800. The test waited for the pending amount to reach
zero and a stable wallet. The host then queued one regular Slinger.
At tick 1617 both logs reported eight spent, no incoming transfer and
two cloth spent. Both observed one more Slinger after the transition.
This tests ordinary queued recruitment. The selected variant test uses
the synchronous executor in single player.

## Migrated prices and native storage

Run 294 on 2026-12-26 (paired 496, APIShared 0.114.0) verified the
synchronized player order on two peers. The original signed preset
reduced the fixed price from 20 to 16. The temporary multiplier of
0.5 resulted in a single debit of eight gold at tick 1617. Two cloth
and three wax were also charged exactly once, emptying the physical
pads. See BuildingCosts/PlayerCosts.md for the subsequent refund.

Run 295 (0.114.0) exercised the stored snapshot migration twice, including
an absent variant, then edited the AI adjustment through the profile cell.
After reload the variant paid 36 gold and four cloth. The Slinger tooltip
showed six gold and two cloth, then twelve gold after the effect expired.
The paid order left zero gold and six cloth.

Run 316, APIShared 0.117.0, UnitCosts 1.0.49 and BugfixesAndQoL 1.0.278,
checked an AI Slinger variant after save/load. Its six cloth became three
after the variant effect. A dry run preserved 35 gold and zero cloth.
The real native attempt used 20 gold plus 15 for cloth and created
the marked recruit with both balances at zero. This exercises the AI
payer and selected variant, not autonomous choice of a unit by the AIC.

With APIShared 0.118.1, run 324 repeated the variant purchase after load.
The dry run left the wallet at 35. The actual recruit consumed 20 gold
plus 15 for the missing cloth. The AI had zero cloth before and after.
The extra charge is part of the order and is released on cancellation.
