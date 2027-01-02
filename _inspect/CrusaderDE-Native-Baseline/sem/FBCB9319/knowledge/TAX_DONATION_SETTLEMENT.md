# Taxes, donations and calendar settlement [Scope: Vanilla]

## Identity and evidence (2026-12-13)

**Confirmed-static on native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.** Addresses are RVAs at preferred image base `0x180000000`. Managed setup terminology refers to `Assembly-CSharp.dll` SHA-256 `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`. Installed identities were checked; no game or native code was executed.

Actual Binary Ninja Free 6.0.10905 text is retained in [tax-evidence.json](../binja/tax-evidence.json) and [tax-supplement.json](../binja/tax-supplement.json). Initial missing function lookups are superseded by successful supplemental text. The independent [tax-crosscheck.json](../binja/tax-crosscheck.json) pins eight native function spans plus the setup fairness-store prefix, and records exact counter-reset instructions and the handler-table pointer. Existing [AI_ECONOMY_OBSERVATION.md](AI_ECONOMY_OBSERVATION.md) establishes the broader settlement/observation boundary; this audit adds the precise formulas, schedule, fields and current-rate preview contract without rewriting that historical evidence.

Scope is Vanilla tax/donation calculation and booking. Popularity effects remain separate in [POPULARITY_PARAMETERS.md](POPULARITY_PARAMETERS.md). Neither an Extender Pre event nor a returned estimate proves a completed gold booking. No runtime economy, multiplayer or save/load acceptance is claimed here.

## Functions and fields

| RVA | Role |
|---|---|
| `0xCB9A0` | Donation calculation; current gold must be positive |
| `0xCBCD0` | Tax calculation and fairness multipliers |
| `0xCCBB0` | All-player accumulation and monthly booking |
| `0xCD560` / `0xCD600` | Current-rate donation / income previews used by `0x19D960` |
| `0xCE330` | Calendar pulse flags |
| `0xD1AD0` | Resource scheduler and calendar-gated settlement caller |
| `0x26370` | Setup transfer, including fairness at transfer DWORD zero |
| `0x159C30` | Fireman handler; only its entry contribution to the tax-base counter is in scope |

Player manager is RVA `0x366C210`. Player IDs are one-based; the resource record is `manager + 0x12EBC0 + playerId*0x583C`, equivalently image RVA `0x379ADD0 + playerId*0x583C`. First-player record is manager `+0x1343FC`. Record offsets below are relative to that resource record, not to the manager.

| Offset | Static role |
|---|---|
| `+0x94`, `+0x1D4` | Keep and KeepDoor IDs; both must be positive for settlement processing |
| `+0x50C` | Signed Int32 gold balance |
| `+0x2140`, `+0x2144` | Last normalized donation / current donation accumulator |
| `+0x2154`, `+0x2158` | Last normalized income / current income accumulator |
| `+0x2180`, `+0x2188` | Population / tax mode |
| `+0x2304` | Counter subtracted from population for tax calculation; see bounded producer evidence below |
| `+0x2248`, `+0x224A` | Gold presentation words (new balance low word / previous cached presentation word) |
| `+0x54` | Presentation state set to zero after booking |

These are native signed operations even where an external struct currently uses unsigned field types. Function byte hashes establish this binary's instructions, not a public prototype for arbitrary inputs.

## Donation and tax formulas

Let `P` be population, `Q` the counter at `+0x2304`, `R` the current tax mode, and `G` current gold. For ordinary nonnegative game quantities without Int32 overflow, the helpers calculate:

- Donation (`0xCB9A0`): `G > 0 ? trunc(((5-R)*P)/2) : 0`.
- Base tax (`0xCBCD0`): `trunc((max(P-Q,0)*(R-1))/2)`.

The caller selects donation only for signed `R < 3`, tax only for signed `R > 3`, and neither for `R == 3`. The helpers themselves do not validate the full tax-mode domain. The existing external `TaxesMode` vocabulary identifies modes 0..2 as donations, 3 as None and 4..11 as tax levels; those names do not change the inspected arithmetic. All division is signed truncation toward zero. Multiplication and accumulation are native Int32 operations; the formulas above are not an unlimited-precision arithmetic promise.

Donation samples the positive-gold condition when accumulating. It does not reserve or immediately debit that amount. Rate 3 adds nothing but does **not** clear amounts accumulated under an earlier rate. A rate change can therefore leave both income and donation due in the same booking period.

## Fairness, not campaign difficulty

The modifier is global RVA `0x87ECAD0`, ChoreManager `+0x2787B0`. Setup copy `0x26370` takes its value from transfer DWORD zero; the actual managed `MultiplayerSetupTransferData` names this field `fairness`. It is not the separate managed `GameDifficulty` enum.

In native mode `0x8574B90 == 0`, the helper returns base tax without fairness scaling. In any nonzero mode (including 99), it uses the following precise classification:

1. The AI-side branch requires registration/progress cell `0x8574BCC + playerId*4 == -1` **and** `(playerId != 2 || coopTrailAt0x366A090 < 1)`. It applies an AI bonus only when `0x8574C44 + playerId*4 != 0` as well.
2. The alternative branch takes the human-side modifiers. The explicit slot-2/Coop exception is part of this predicate; a label alone must not replace it.

| Selected branch | Fairness code | Result after base-tax division |
|---|---:|---|
| Human-side | 1 | `trunc(baseTax*150/100)` |
| Human-side | 2 | `trunc(baseTax*120/100)` |
| Eligible AI-side | 4 | `trunc(baseTax*150/100)` |
| Eligible AI-side | 5 | `trunc(baseTax*250/100)` |
| Any other reached case | other | base tax |

The external Script Extender `Interop/Enums/AIAdvantage.cs` calls these LargeHumanAdvantage, SmallHumanAdvantage, Balanced (3), SmallComputerAdvantage and LargeComputerAdvantage. Those are attributed vocabulary, not a claimed enum declaration in the original managed game. The multiplier is applied **after** the base division by two, so merged floating-point formulas can lose native rounding behavior.

## Calendar accumulation and booking

`0xD1AD0` increments its `+0x3A3818` cycle phase, wrapping at 200. Outside app modes 1 and 6 it calls `0xCE330` with the post-increment phase in R8D and `(phase == 0)` in EDX. That helper clears its pulse flags on entry. If calendar-stop global `0x3665F90` and byte `0x8EC03D` are both zero, the phase-zero pulse advances the week counter and sets manager `+0x1812B0`. Four such weeks advance a month and set `+0x1812A8`; twelve months advance the year. These are simulation/calendar pulses, not wall-clock seconds or every frame.

The scheduler calls `0xCCBB0` at `0xD1E13` only inside the weekly-pulse branch. That function visits players 1..8 and, when Keep and KeepDoor IDs are both positive, adds the selected helper result to its corresponding accumulator. On the monthly flag it then:

1. Divides both accumulated amounts by ten, truncating separately.
2. Adds income to gold and to the shared gold-income/reward statistic at `0x87EED9C + (playerId-1)*4`.
3. Subtracts donation and floors a negative final gold balance to zero.
4. Publishes last income/donation, updates the two presentation words, resets presentation state, and clears both accumulators.

The published normalized donation can exceed the actual balance decrease when the final gold floor applies; it is not an independent measured debit. The statistic is also used by other gold/reward paths, so its increment is not exclusively a tax receipt.

The current week's contribution is added before the same call's monthly division. A constant eligible rate/population normally supplies four contributions per ordinary calendar month; changing rate, gold, eligibility or population changes that history. Failed Keep/door eligibility skips both accumulation and monthly booking for that player, leaving its accumulators unchanged. Calendar stopping likewise prevents this normal weekly/monthly path from running. There is no independent additional settlement every raw simulation tick.

## Current-rate HUD previews

Both helpers are called by PlayState exporter `0x19D960`. `0xCD560` calls the donation helper four times with the current arguments when rate <3 and divides the sum by ten. `0xCD600` uses four times the current tax helper result when rate >3 and divides by ten. They otherwise return zero.

At the exporter call sites, `0x19EA71` loads R9D from population, the donation branch skips the tax-base subtraction at `0x19EA7E`, and calls `0xCD560` at `0x19EA96`; the income branch calls `0xCD600` at `0x19EA8C` with population minus the counter. The common output is a WORD at exporter output `+0x37A` (donation negated in AX); this is not the full-width financial ledger.

These estimate a full period at the **current** rate and inputs; they do not return the actual partially accumulated amounts or reconstruct previous rate changes. A None-rate preview can be zero while an earlier contribution remains due. This is a distinction between the preview and booking contracts, not a reproduced UI defect.

## Tax-base counter: known producer and limits

The unit-pass prefix at `0x182B00` resets the counter's slots 0..8: actual zero stores are at `0x182B64`, `0x182B94`, `0x182BB3`, `0x182BD2`, `0x182BF1`, `0x182C10`, `0x182C2F`, `0x182C4E`, `0x182C6D`, using EBP zeroed at `0x182B50`. The first store is slot zero, not evidence by itself for every real player.

At `0x159C9F`, handler `0x159C30` increments its owner's `+0x2304` counter when that owner's popularity is below 5000. The canonical table pointer at RVA `0x321E58` (index 53 of `0x321CB0`) identifies this as the Fireman handler, corroborated by [FIREMAN_TARGETING.md](FIREMAN_TARGETING.md). It is **not** the Peasant handler at table index 1. This establishes one concrete producer and its condition. A bounded exact-displacement search did not identify another matching increment, but computed aliases, bulk writes and the complete semantic classification of all contributors are not excluded. Keep the formula's counter explicit rather than calling it all unemployed, all unhappy workers or all non-taxable population.

The complete 9137-byte unit pass was not re-audited here; only its valid entry/reset prefix and the named Fireman entry condition support this counter observation. No test, hook, live invocation or mod change was added. Published machine-analysis inputs and raw historical baselines remain unchanged.

## Multiplayer fairness initialization on load (2026-12-30)

Confirmed static on the native and managed hashes at the top of this audit.
Cecil inspection of the original Assembly-CSharp.dll shows that
Platform_Multiplayer.StartGame calls EngineInterface.initMultiplayerGame
at IL offset 470 (decimal), then setMultiplayerStartingData at 477.
FRONT_Multiplayer.Update passes MPsetupData and the selected FileHeader to
Platform_Multiplayer.StartSave. This method calls initMultiplayerGame at
123 and loadMultiplayerMap at 541, with no setMultiplayerStartingData
between them. Starting game speed has a separate path.

Native disassembly shows DLL_PreInitMap_Multiplayer (0x86270) calling
0x1BC90 and 0x24220 at 0x862A7 and 0x862B3. Both the 0x211A0 initializer
called from 0x1BC90 and 0x24220 set manager +0x2787B0 to 3
(0x216C7 and 0x246B6). DLL_ApplyMultiplayerSetupData at 0x81050 passes
the transfer to 0x26370, which overwrites this field from DWORD zero.
0x94350 copies the current global value to a local at 0x94691/0x946BA
and writes that local back at 0x94CF4/0x94CFA. That write by itself
does not establish recovery of a previously selected advantage.
Other paths have distinct writers (e.g. 0x28C44). Do not generalize
this managed multiplayer sequence to all map or restart modes.
