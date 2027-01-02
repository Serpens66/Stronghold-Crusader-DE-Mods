# Player costs in BuildingCosts 1.0.128

Requires APIShared 0.107.0 or later on every peer. Use the Human and AI
columns for absolute overrides. Blank inherits the current base, 0 removes
the line. A registered building variant uses its own key. APIShared callbacks
can further distinguish individual players. See APIShared/docs/PURCHASE_COSTS.md.

The host setting PlayerCosts contains semicolon-separated records. Each
record has H or A, target, good and amount separated by commas. Target and
good use URI escaping. Unknown keys survive editing. For example
`H,MAPPER_WELL,STORED_GOLD,12;A,MAPPER_WELL,STORED_GOLD,31` overrides an
existing global well price only for paid purchases. Buffs scale these values.

Both cost mods keep their historical host keys for relative changes so
presets and mission permissions continue to work. A stored legacy table
is read before defaults and converted to `v2|` followed by the same record
format as PlayerCosts. Each signed change applies after the fixed override
and before temporary effects. Clearing it restores zero change. A legacy
negative construction gold entry is a separate success-only grant
(`GOLD_CREDIT`), even for an otherwise free price. It is never multiplied
or added to the receipt. Unit horse requirements use `HORSE`.

The global table remains the common basis for readers without a player. Keep one owner for
each charge, including goods offered by a provider. Native storage contents
are never copied into the provider balance.

Ordinary purchases keep a receipt by object generation and payer. Later
price changes leave earlier receipts intact. A custom inventory provider
must save and resynchronize its own balances. Free placement, terrain and
native equipment follow their specific engine rules.

## Verification

ConstructionCostsTest.costs-registered-base with the matching BuildingCosts
layout verifies the global override, visible personal price and actual
construction. Run 251 charged the Human 12 gold and three cloth, refused a
second order without cloth, and charged the AI 31 gold. After reload, removal
at 50 percent with the engine's 0.5 gold multiplier returned three gold
during the refund event and one cloth. The total wallet change across the
whole command also included a separate ten gold. Use event deltas for this
check. Run 247 (paired 476) checked cost effects on two peers across two
real repairs of divergent effect state.

Run 256 also confirmed the visible detailed cost line before and after
loading, a second well with a registered variant at seven gold and one
cloth, and default prices after disabling the mod. MP-player-costs-host
258 (paired 480) built the same paid well on both peers at tick 1600.
The six-cloth requirement was discounted to three. Both peers charged
12 gold and kept two cloth for the subsequent troop order. The building
fixture calls CreatePrefab in synchronized simulation on each peer.
The troop command uses the host's network queue.

## Physical goods and multiplayer

Use APIShared 0.114.0 or later for native multiplayer purchases. UnitCosts
and BuildingCosts use the same inventory and owner sequence. A registered
stockpile good needs no second balance and no opt-in by the supplying mod.
Ordinary stockpile claims participate in the native storage save record.
Protected storage and standalone production cargo retain their mode limits.

Test with Tests.ps1 and the matching workspace SDK. Use the Script Extender
for MP-pooled-workshop-save-host and add MakeDesync and BugfixesAndQoL for
MP-pooled-workshop-repair-host. Include both cost mods for MP-player-costs-host.
The save and repair scenarios keep a workshop delivery in flight while
checking the two physical pads independently. The carrier delivers armour,
while the pads hold wax.

On 2026-12-26 run 281 (paired 491, SDK 0.113.0) passed 31 host and 19 client
steps. Both clients restored the 4 and 3 items on slots 6/983 and 8/985.
Delivery occurred once at tick 4488. In run 284 (paired 492, SDK 0.114.0)
the client deliberately dropped from 7 to 0 and later 7 to 3. Both host
records transferred 608 bytes each. The two peers restored 7 after each
repair and delivered once at tick 4818. All in-game steps passed. The
original outer assertion expected exactly one transfer and rejected that run.

Run 294 (paired 496, SDK 0.114.0) exercised both mods with migrated
adjustments and a physical inventory. Each peer paid 10 + 2 gold, three
cloth and three wax for the well at tick 1600. Recruitment then consumed
the remaining two cloth and three wax. The host queued demolition after
the unit transition. Both peers received one cloth and one wax back.

Run 293 (0.114.0) restored the delivery and physical claims from a local
save. A well consumed one armour and three wax. Demolition returned one
wax and zero armour. Run 296 verified the migrated well setting, edited
the AI adjustment through the profile cell and observed the rollover in
both sessions. It checked the ordinary price of 12, the variant at seven
and AI at 31. The AI bought a mangonel at 17 and a ballista at 63, each
with two cloth. Each purchase consumed the exact available budget.

The final 0.114.0 repeats on 2026-12-26 passed with full restoration.
Run 297 (paired 497) required separate nonzero transfers for repairs
one and two. Both clients restored the 4/3 split after losing all and
then four units on the client. The delivery was credited at tick 5016.
Run 298 (paired 498) finished the save/load cycle with identical sector
generations and a single delivery on both peers at tick 4575.

Run 310 with APIShared 0.117.0 and BugfixesAndQoL 1.0.278 used the
native AI tower routine with mangonel and ballista prices of 17 and 63
plus two cloth at four gold each. One gold short refused both purchases.
The ballista needed three flour. An existing order for one was preserved.
With an empty cell the AI requested three and its normal purchase decision
bought them for 96 gold. The test isolates that decision from other orders.

MP-pooled-workshop-repair-host and MP-pooled-workshop-save-host require
BugfixesAndQoL with AI procurement enabled. In run 315 (paired 503),
both peers observed player 3 pay 11 for the well plus six for wax.
A 50% material effect halved four wax and a separate 50% buy effect
halved the price of six. Two client inventory divergences triggered
740-byte transfers at ticks 3416 and 3816. The AI well and consumed
wax were checked each time, with one workshop delivery at tick 5016.

Run 317 (paired 504) repeated the 17-gold AI purchase, saved while
the workshop delivery was in transit, and loaded in multiplayer.
Both peers confirmed the same well and no remaining AI wax, then
a single delivery at tick 4563. These tests issue specific orders
on behalf of an AI player. They do not measure AIC planning.

## Direct AI purchase checks with APIShared 0.118.1

Run 323 supersedes the queued-demand expectation in run 310. The AI tower
fixture used the production reservation and cancelled twice before issuing
the real ballista order. The entire charge was released once. No inventory
deposit or pending request occurred. One gold short prevented the purchase.
The real AI order spent 63 for the device, 8 for cloth and 96 for three
flour. A separately seeded pending order of one remained unchanged.

Run 325 (paired 506) filled every free AI stockpile pad for the duration
of a well purchase. Both peers charged 107 gold (11 base, 90 for two iron,
6 for two wax after material and market discounts). Free capacity was zero
and the stockpile sequence was unchanged. Both peers verified the same
well and no residual wax after each of two forced resyncs. Independent AI
market orders and earlier vanilla affordability checks remain separate.

Run 326 (paired 507) repeated the purchase at zero free capacity and
verified the same well and empty AI wax balance after loading the save.
Both peers passed (32 host checks, 19 client checks).

## Autonomous Rat skirmish

Run 332 used APIShared 0.119.0, BuildingCosts 1.0.129 and BugfixesAndQoL
1.0.279. Run ConstructionCostsTest.costs-autonomous-control followed by
ConstructionCostsTest.costs-autonomous with these mods and the Script Extender.
Both start separate skirmishes on 4spielerkarte.map with the shipped Rat 8
castle, four storage pads, medium starting goods and no prebuilt castle.
The Rat's own AIC lists metal armour in sell_all15. No buildings, gold or
supplies are injected. The test mod registers virtual cloth with a buy offer.

Both runs reached the end of the layout with two of three planned hovels,
the stone gate and 86 built wall steps. With AI costs enabled, two hovels,
two poleturners and two fletchers each spent 58 gold on metal armour and
8 on two cloth. Both stocks stayed at zero across each purchase.
Check the six individual payment deltas. The wallet at a later tick also
reflects unrelated economic activity. This covers one AI and layout.
