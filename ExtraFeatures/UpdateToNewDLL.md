# Updating Extra Features for a new CrusaderDE.dll

## Audited baseline

- Steam build ID: `24816905`
- DLL size: `3451392` bytes
- SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`

The audited hash uses locally validated direct RVAs. On another hash, only the
signature- and semantics-validated features use bounded unique scans. Knight mount/dismount uses only public Script
Extender fields and the bidirectional stable-link API, so it has no private RVA.

Hash-bound (fail closed on any other CrusaderDE.dll, no scan): Monks always run,
fear-factor neutralization, apothecary plague range, No Kill Reward, Bedouin healer
targets, AI defense placement, the AI-flag Disease exception and elevated moats.
Their absolute RVAs, branch targets and the absence of incoming branches into
each span are proven offline against the canonical DLL
(`_inspect/ExtraFeaturesNativeTests`, `_inspect/ElevatedMoatHeightTests`); on a
new build re-audit them and update the hash only together. Nothing is bound to a
Script Extender, RedBird or Iced version: backend contracts (spans, schemes) are
checked against the installed backend's actual behavior.

Installation rule for every owned hook transaction: call
`ExtraFeaturesHookInfrastructure.RootBeforeCommit` directly before `Commit()`,
verify `Success`, `IsInstalled` and the actual `DisplacedByteCount` afterwards,
and dispose the transaction on any mismatch before publishing. RedBird only logs
rollback failures (`HookCommitPipeline.Rollback`, `HookTransaction.Dispose`), so
native memory read by a stub is freed only when no commit was attempted.

## Semantic-baseline audit (2026-09-02)

This pass used `_inspect/CrusaderDE-Native-Baseline/CURRENT.json` and the
semantic database under `sem/FBCB9319`. The installed canonical DLL hashes to
the same complete value shown above. Candidate function names were treated only
as search hints; conclusions below use exact bytes, function boundaries,
callers/callees, referenced globals, Script Extender source provenance and
managed/native links as applicable.

| Feature group | Baseline evidence checked | Result |
| --- | --- | --- |
| Building refunds and retained storage goods | Building delete/resource events, `GameBuilding` goods fields and pre-delete lifetime | Existing Script Extender event path remains correct; no private native address is used. |
| Goods-gain and money multipliers | Resource-change event direction, market-trade exclusion and Vanilla price conversion | Existing event guards and arithmetic remain correct. |
| Global and per-good market prices | AI buy/sell helpers at `0xCEB10`/`0xCEB90`, complete 31-byte functions, ABI, 10-byte detour spans and transaction callers | Since 2026-11 owned by APIShared (`APIShared.Economy.MarketPriceModifiers`); ExtraFeatures only contributes price factors and installs no market hook. See `../APIShared/UpdateToNewDLL.md`. |
| Plague duration and AI flag disease | Handler `0x9A080..0x9A21A`, lifetime block at `0x9A164`, AI flag routine `0x504F0..0x50620`, projectile spawn provenance and save identity | Confirmed contracts remain valid. Corrected fail-closed behavior: on unknown DLL hashes only the self-validating global lifetime block is used; the separate layout-/provenance-dependent AI-flag/Cesspit exception detour is not installed. |
| Apothecary plague range | Handler `0x9F700..0x9F90D`, comparison at `0x9F86B`, Vanilla distance 30 and projectile/building context | Since 2026-11: one 14-byte native inline hook at `0x9F866..0x9F874` (pattern start `0x9F85F`) that calls distance function `0x79C0` and rejects at `0x9F8CD` by absolute audited RVA; hash-bound because a nearby pattern cannot confirm those targets. |
| Campfire peasants and Lord health | Public Script Extender player/unit APIs, Lord IDs and `GameUnit` health fields | No private native target; current 1-based ID use is correct. |
| Monks always run | Monk handler `0x151090..0x152011`, decision at `0x151436`, complete overwrite instructions, branch targets and state/speed writes | Since 2026-11 hash-bound: the incoming-branch audit of the 20-byte span runs offline (`TestMonkHookHasNoIncomingDirectBranches`), not at startup. |
| Knight mount/dismount | Public `GameUnit`/stable fields, 1-based alive-unit IDs, stable links, horse slots and Chore synchronization | Current public-API implementation and ID basis remain correct. |
| Extra church priests | Complete worker table beginning at `0x2E5DE0`, unique pattern at `0x2E5E58` and church/cathedral worker lifecycle | Existing table-start calculation and reversible writes remain valid. |
| AI proximity and defense repair | Functions `0x51790..0x52266` and `0x5CD90..0x5D1C5`, placement pairing, origin globals and damage/spawn observations | Existing exact-hash restriction remains required and correct. |
| Gatehouse automation | Handler `0xB73D0..0xB7CE5`, gate-query hook `0xB7B4B`, native unit offset at `0xB7B34`, gate entries and building IDs | Corrected: the locally built and installed Script Extender 1.42.0 exposes `GatehouseQueryEventArgs.UnitId` as a 0-based span index. ExtraFeatures converts it exactly once and evaluates the replaced Vanilla candidate checks against the intended unit. |
| Gatehouse timing values | Full handler raw SHA-256 `F73E9FF6...FA57C8`, executable section, decision blocks and four immediates | Hardened locally: full catalog validation, instruction invariants, finite/UInt16 conversion and page-based transactional writes. Unknown hashes now fail closed. |

The ID/index audit found one missing boundary conversion in the Script Extender
gatehouse-query event. `BulkBuildingDetours` obtains the candidate with
`GetIndexByOffset(...)` but publishes it as `GatehouseQueryEventArgs.UnitId`
without `+1`. Native RVA `0xB7B34` proves that this value is a byte offset based
on a zero-based unit slot (`slot * 0x490`). ExtraFeatures therefore treats only
this event field as `unitSpanIndex` and converts it once before calling any
manager ID API. All direct building spans likewise use zero-based `spanIndex`;
every transition to a manager ID uses exactly `spanIndex + 1`.
`GetAllAliveUnits`, selected-unit IDs and all other audited event IDs are
consumed directly as 1-based game IDs.

Every local dependency on this workaround is tagged
`SE-GATEHOUSE-UNIT-ID-COMPAT`. After any Script Extender update, inspect those
tags and the upstream `BulkBuildingDetours` implementation before rebuilding.
If upstream adds the missing `+1`, remove the local conversion and adjust its
regression test together; retaining both would introduce a new off-by-one.

Automated gatehouse timing coverage remains in `_inspect/ExtraFeaturesNativeTests`.
The shared gatehouse-query UnitId contract is covered by
`_inspect/BugfixesAndQoLNativeTests` because the reachable-enemy filter now owns
that compatibility boundary. The timing tests map the canonical PE into its
virtual image, validate the DLL and handler hashes, and exercise idempotence,
Vanilla restoration, invalid numeric input, external mutation, partial writes,
rollback and protection/cache-cleanup failures with a fake native-memory adapter.

## Native address map

| Source pattern | Reference RVA | Unknown-hash behavior / use |
| --- | ---: | --- |
| APIShared `AivBuildStep` target | `0x51790` | audited-hash-only shared detour; ExtraFeatures registers an immutable observer |
| `PlacementPattern` | `0x5CD90` | audited-hash-only paired AIV placement detour |
| `AiFlagRoutinePattern` | `0x504F0` | audited-hash-only detour captures exact AI flag projectile provenance |
| `LifetimePattern` | `0x9A164` | scan; lifetime immediate at `+9`, conditional comparison hook at `+18` (`0x9A176`) |
| `HookPattern` (apothecary range) | `0x9F85F` | audited-hash-only; 14-byte native inline hook at `0x9F866` |
| `MovementDecisionPattern` (Monk handler) | `0x151436` | audited-hash-only; 20-byte inline decision hook |
| worker-table byte pattern | `0x2E5E58` | full-image data scan; table begins `0x2E5DE0` |
| `DistanceBlockPattern` | `0xB7BBB` | executable-section unique scan; derives the three related gatehouse immediates below |
| Gatehouse AI closing-distance immediate | `0xB7BC3` | `DistanceBlockPattern`; Vanilla `200` native units = `25` fields |
| Gatehouse AI reopening-delay immediate | `0xB7BCA` | `DistanceBlockPattern`; Vanilla `1200` ticks = `30` seconds at gamespeed 40 |
| Gatehouse human closing-distance immediate | `0xB7BD3` | `DistanceBlockPattern`; Vanilla `140` native units = `17.5` fields |
| Gatehouse human reopening-delay immediate | `0xB7C35` | `HumanDelayPattern`; Vanilla `100` ticks = `2.5` seconds at gamespeed 40 |

The gatehouse timing patch owns live memory only through the exclusive end of
the final immediate at `0xB7C39`. The independent Fixes farmer-stuck hook starts
exactly at `0xB7C39`; its bytes must neither be treated as timing invariants nor
be written or restored by ExtraFeatures. The immutable source image still uses
the complete function hash and original instruction blocks for version checks.
Native tests cover both plugin load orders and preservation of the adjacent hook.

The named source constants and `WorkerTablePattern` contain the complete
authoritative patterns. RIP-relative targets are additionally checked against
the loaded image and their surrounding native contract.

Gatehouse timing and distance values are four related `int32` immediates in the
same audited decision region. On the reference hash their RVAs and Vanilla
values are validated directly. On another hash both bounded semantic patterns
must resolve uniquely, remain within `0x100` bytes, and all four Vanilla values
must match before any write occurs. The four values are written as one guarded
transaction and restored together when the feature is disabled. Revalidate the
fixed 50-tick gatehouse scan cadence separately; the mod deliberately leaves it
unchanged.

## Required update audit

1. Require one match for every relevant entry and verify hook boundaries,
   delegates, register/stack assumptions and RIP-relative target bounds.
2. Verify the complete Vanilla worker table and its table-start calculation.
3. Revalidate plague lifetime value `800`, the 16-bit age limit behind
   `MaximumLifetime` (see below), the comparison hook's `R8+RBX`
   projectile pointer, and Vanilla distance comparison `30`. Confirm that the
   AI flag routine still calls the generic projectile spawn synchronously and
   does not call `c_game_disease_create_one_herd`.
4. Test every setting enabled/disabled, restore paths, map reloads, church
   workers, plague behavior and knights.
5. Revalidate both AI market-price helpers as one atomic hook set:
   - ABI `int (playerManager, playerId, good, amount)` in `RCX/EDX/R8D/R9D`;
   - signed `unchecked((basePrice / 5) * amount)` arithmetic;
   - the first two instructions remain 3+7 bytes, cover PolyHook2.NET 1.1.3's
     six-byte minimum, contain no RIP-relative operand, and are followed by
     `mov eax, 66666667h`;
   - no direct call or branch targets the interior of either 10-byte span and
     the two spans do not overlap;
   - buy callers still include the AI gold decision and the actual purchase,
     while the sell helper still supplies the transaction proceeds.
6. Update every RVA and only then approve the shared hash.
7. Revalidate the Monk handler at `0x151090` and its movement decision:
    - the hook at `0x151436` remains three complete instructions of `9+2+9`
      bytes and the following `je` remains at `0x15144A`;
    - no direct control transfer enters the open interval
      `0x151436..0x15144A`;
    - walking remains `state=1, speedBonus=0` at `0x151463`, while running
      remains `state=0x81, speedBonus=1` at `0x15144C`;
    - the enabled branch still matches the official Improved-Spearmen
      translation of the ordinary Archer decision (`+0x914`, tribe `+0x582`,
      and `+0xA64`), while the disabled branch reproduces Monk Vanilla
      (`+0x914` and `+0x99E`);
    - Monk type 37 still dispatches to this handler and both
      `GM_BODY_FIGHTING_MONK` and `GM_BODY_TEMPLE_GUARD` remain material/skin
      selections inside that same handler.

## Audit for Steam build 24651686

Every code signature has exactly one executable match; the worker-table pattern
and table start remain `0x2E4E58`/`0x2E4DE0`. The market call chain, statistic
target, plague constants (`800`, `30`) and all hook boundaries remain
semantically unchanged. Vanilla stable release was also verified to decrement
`r_TotalHorses`, clear the horse slot and then recount `r_UsedHorses`; the mod
reproduces that state transition through public Script Extender access and has
no stable-release RVA or pattern to update. `setupBuildingEntrancesOffset`
still writes the candidate pair at manager
`+0x31B7D0/+0x31B7D4` with the same ABI and rotation cases. Functional setting,
reload and multiplayer tests remain post-build game smoke tests.

The AI flag routine at RVA `0x504F0` reads the selected lord's `flag_type` and
calls the generic projectile spawn at RVA `0x9B2B0` directly. The separate
plague-herd routine at RVA `0xD17D0` calls the same generic spawn but is not in
the flag path. At the Disease lifetime comparison at RVA `0x9A176`, `R8+RBX`
is the current `GameProjectile`; the conditional hook therefore substitutes
Vanilla lifetime `800` only for an identity captured during the synchronous AI
flag call.

Plague lifetime limit (audit 2026-11-02, same hash): `0x9A080` increments the
cloud age at `+0xD0` as a signed 16-bit value (`inc word`, once per call from
the projectile update `0x9F960`, which runs the type-22 handler on every pass)
and compares it with `cmp word [age], ax; jl`, so only `AX` of the substituted
lifetime counts. New records start with age `0` (`0x9B2B0`). Once the age
reaches the lifetime, phase `1016` is set; on every later call the loop branch
resets it to `8` and sets `1016` again while age >= lifetime, until the
Disease phase step (period `4` from table `0x2DAF70` entry 22, applied in
`0x9F960` before the handler) moves it to `1017`. The fade branch no longer
reads the age. The age therefore reaches lifetime + 3 while still compared, and
must not wrap past `32767`: `PlagueDurationPatch.MaximumLifetime` is `32764`
and `MaximumMultiplier` is `40` (lifetime `32000`). Larger values would fade
clouds at once (`AX` negative) or truncate the lifetime modulo `65536`. On an
update, revalidate the 16-bit age increment and compare, the phase reset of
`1016`, and the type-22 phase period; `ExtraFeaturesNativeTests` checks the
period on the reference hash. The unknown-hash scan validates the compare but
not the period.

The Monk update handler starts at RVA `0x151040`; unit-dispatch entry 37 points
to it. Its audited movement block chooses walking at RVA `0x151413`
(`state=1`, speed bonus `0`) or running at RVA `0x1513FC` (`state=0x81`, speed
bonus `1`). The new inline hook starts at RVA `0x1513E6`, replaces exactly
`9+2+9=20` bytes, and ends before the original conditional jump at
`0x1513FA`. Direct branches across all executable sections were checked and no
external branch targets the interior of this span; the existing predecessor
targets the hook start, which remains a basic-block boundary. The concrete
`X64InlineHook` writes a 14-byte absolute indirect jump, so the validated
20-byte span fully contains its detour without splitting an instruction.

When the setting is disabled, the generated branch reproduces the two original
Monk comparisons at unit fields `+0x914` and `+0x99E`. When enabled, it uses the
ordinary Archer walk/run decision already translated for the official Improved
Spearmen option: unit `+0x914`, tribe state `+0x582`, and unit `+0xA64`. This is
the necessary distinction from Fast Recruit Rally Movement: forcing Monk's
maximum Vanilla cadence values alone still selects the slow walking state and
animation. The hook's unmanaged enable flag is initialized to zero, so merely
loading the mod does not alter Monk behavior.

Both Monk appearances are covered without a separate animation patch. The
same type-37 handler selects either `GM_BODY_FIGHTING_MONK` or
`GM_BODY_TEMPLE_GUARD` as its material before reaching this shared movement
state machine; both skins therefore consume the same running state `0x81`.

The AI market-price override detours two complete native helpers. The buy
helper at `0xCEB10` is called at `0x3ED72` for the AI gold/price decision and at
`0x29684` by the purchase transaction; the latter is invoked by the AI at
`0x3ED9E`. The sell helper at `0xCEB90` is called at `0x29732` by the sale
transaction that the AI invokes at `0x3F22F`. The audited AI sale decision
selects excess goods from stock/minimum thresholds and has no separate price
comparison. Correct sale proceeds therefore influence later decisions through
the resulting gold balance.

Both helper delegates return `int` and receive `playerManager`, `playerId`,
`good`, and `amount` through the Windows x64 `RCX`, `EDX`, `R8D`, and `R9D`
argument registers. Their Vanilla total is signed
`unchecked((basePrice / 5) * amount)`, including division toward zero before
the multiplication. The buy and sell base-price fields are read at manager
displacements `0x1817B8` and `0x1817BC` respectively.

On the audited hash, the implementation validates the full function bytes at
the two reference RVAs and does not scan. On any other hash it searches only
executable PE sections and requires exactly one full-signature match for each
helper. Both addresses, their 10-byte spans, following instructions, direct
incoming branch targets, and non-overlap are validated before the first hook is
added. The two detours then commit through one rollback-on-failure transaction.
If either resolution or safety check fails, neither detour remains installed:
only AI-specific Vanilla market prices are disabled for that process, while
the global/per-good market factors and every other Extra Features feature stay
active. There is deliberately no fallback that temporarily changes global
prices or infers trades from resource/gold differences.

## Audit for Steam build 24816905

Every mod-owned signature matches the new DLL. Most code RVAs are unchanged.
The priest worker table moved to `0x2E5E58`. The Monk decision and handler moved
by `0x50` to `0x151436` and `0x151090`; the two validated walking branch targets
now resolve to `0x151463`. The gatehouse delay code remains at `0xB7C32`, while
its relocated data operand changed by `0x1000`; only that displacement is now
wildcarded and the four Vanilla distance/delay values are still checked.

The latest old-build log independently demonstrated these two failures and the
worker-table fallback, while plague, AI defense and market signatures installed
successfully. Live Monk and gatehouse tests remain post-build smoke tests.

## AI defense live audit for Steam build 24816905

The 2026-08-24 finished-castle trace disproved `0x52270` as the ongoing path
for that game mode: the temporary hook received zero calls while later tower
placement and rebuilds were observed. The dispatcher at `0x539B0` calls
`0x52270` only when the current AIV entry field at `+0x14` is zero. Otherwise
it iterates frames through `ExecuteBuildStep` at `0x51790`. APIShared now owns
the single `0x51790` detour, while ExtraFeatures keeps only its synchronous
placement-helper detour at `0x5CD90`; the obsolete `0x52270` observer has been removed.

The live trace also established that a permanently obstructed tower target is
not discarded. It was retried 49 times with a median interval of 2690 ticks
(67.25 game seconds), an average of 2651.3 ticks, and no building spawn. In the
same run, a tower ruin spawned at tick 75120 and Vanilla reached its next tower
placement at tick 77622, 2502 ticks later. The ruin fix marked the obstruction,
Vanilla revalidated the footprint, and the replacement tower spawned in that
same tick. `OnBuildingDelete` emitted no corresponding combat-destruction
events, so it must not be used as the rebuild clock.

The production state stores only whether each `(playerId, frameIndex)` has
successfully produced a defense. This deliberately avoids building-ID lifetime
and prepared-frame-status interpretation while still separating an AIV part
that never fit from a genuine post-success retry. Short-lived damage-event
identity is used only to anchor a later rebuild delay to the last confirmed hit.

APIShared validates the complete `0x51790..0x52266` function and installs the
permanent RedBird detour. ExtraFeatures validates and detours only
`0x5CD90..0x5D1C5`; its prologue begins with two five-byte instructions and
therefore has a complete ten-byte boundary at `0x5CD9A`. Recheck direct incoming
targets and any new detour overlap before accepting a future DLL.

Target-coordinate resolution reads the audited process-state origin fields
at placement-state offsets `0x204E760` and `0x204E764`. Those fixed offsets are
not proven by the function signatures. Consequently the shared build-step
capability and local placement helper are disabled on an unknown DLL hash, while the independent
managed repair-radius behavior remains available. For a new DLL, revalidate
the `ExecuteBuildStep` ABI `(aivState, playerId, frameIndex, restrictedMode,
freeOrForced)`, the frame bound `0x922`, both origin fields, and the placement
helper ABI before updating the baseline hash.

### Follow-up live result and minimal rebuild gate

The 2026-08-24 `1.0.47` follow-up ran for about 61,500 simulation ticks with
both native hooks installed and no callback failure. A player-4 tower at
`(437,118)`, frame 107, produced ruins at ticks 43702, 47134 and 53484. Its
successful Vanilla rebuilds occurred synchronously inside the same
`ExecuteBuildStep` frame at ticks 44906 and 49556. Later calls at ticks 55256,
57806 and 60356 reached the same placement helper but did not spawn; the repair
proximity query at the same target was blocked by nearby enemies. This confirms
that the existing proximity function is also the correct per-target gate for
this rebuild path. It also confirms that returning its normal blocked result
does not consume or globally stop the AIV frame: Vanilla revisits the target.

The implemented delay therefore keeps no building IDs, destruction events or
AIV status interpretation. During `OnStartMap(Pre)..Post` it records only that
an AI tower/gate target position has existed. A later placement in the same
`(playerId, frameIndex)` is a rebuild; its first Vanilla placement detection
stores one immutable tick. Until the configured duration has elapsed, the
synchronous proximity question returns Vanilla's blocked value. Rejected calls
never rewrite that tick. Once elapsed, subsequent calls remain released even
when the configured enemy radius independently blocks them. A successful
synchronous spawn clears only that frame's missing-period timer. This makes the
delay per target, keeps multi-part gate calls in one atomic frame state, and
does not prevent Vanilla from advancing through other frames.

Initial frame placements remain Vanilla: neither the delay nor the shared
radius is applied until the target was observed as a prior tower/gate spawn.
`-1` bypasses the respective rule, and `0` creates no delay state. Live setting
changes continue to compare against the original first-detection tick.

The historical diagnostic log contained 130 summarized proximity windows,
including 32 with a native blocked result, but no `OnBuildingRepair` event.
That instrumentation served its purpose and has been removed from production;
the finding remains relevant because it prevented treating the building-repair
Chore as the AI tower/gate repair path.

## Release-quarantine rollback

The temporary `1.0.49` DLL-update release quarantine has been removed. The AI
defense settings are visible again and default/reset to radius `30` and delay
`60`. Both values at `-1` form a true Vanilla mode: the runtime installs no new
event subscriptions or native detours when starting in that configuration. If
hooks were installed before a live switch to Vanilla, every callback directly
passes through without tracking, mutation or feature diagnostics, and retained
timer state is discarded. A later lobby-side activation retries both
managed and native initialization against the retained canonical DLL mapping.

## 2026-08-25 finished-castle anchor correction

The first post-release live trace exposed a concrete identity mismatch for a
finished-castle tower. Its ruin spawned at `(427,119)` on tick `5436`, while the
first later placement call supplied raw coordinates `(427,119)` but an
origin-adjusted proximity target `(428,120)`. Because prior spawn identity had
been compared only with the adjusted target, frame 17 was misclassified as an
initial placement and rebuilt at tick `6164` with `delay=vanilla`, only 728
ticks (18.2 internal seconds) after the ruin despite a 60-second setting.

Rebuild identity now uses the raw placement coordinates that exactly match the
building-spawn anchor. The validated origin-adjusted position remains separate
and is still used by the native proximity and placement checks. The old
adjusted identity remains a compatibility fallback for mapper and
multi-part gate variants not represented in this trace, so the correction does
not discard previously valid matches. The first detected missing-period tick
is still immutable and rejected attempts still cannot restart the delay.

## Fear-factor neutralization (1.0.91)

Optional host setting `EnableFearFactorNeutralization`, default false. Both sites are native-only inline stubs (`FearFactorNativeStubs`, since 21.10.2026; formerly a managed detour and a managed context hook) that read one native activation byte, so neither path enters managed code: the damage helper runs per melee/projectile hit and the overlay load per marked visible unit and tick inside the renderer 0x41D60. Disabled damage executes the displaced Vanilla instructions and continues in Vanilla; disabled UI keeps the loaded value. Uses the shared ExtraFeatures mode gate, including the map editor. `RootBeforeCommit` and the process-rooted runtime keep the hooks and the activation byte alive beyond startup cleanup.

Reference SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. SE target 2.4.0; semantic extraction commit 5d5719c1002aec043d331162d72b2e7f3111b34b. Validate installed hash against CURRENT.json and dataset binary_hash before reusing addresses.

- Damage helper RVA 0x180560, length 47; full pattern in FearFactorNativeDefinition. Function entry inline hook replaces 17 bytes (MOVSXD RAX,R8D; IMUL RCX,RAX,0x583C; LEA RAX,[RIP -> fear table RVA 0x379CF04]); RedBird requires at least 14. RAX and entry flags are dead, so the stub tests the byte through RAX; enabled it returns `mov eax,edx; ret`, otherwise it replays the three instructions (the RIP-relative LEA is re-encoded by Iced) and returns to 0x180571. Vanilla computes damage * (fear + 20) * 5 / 100; replacement returns base damage only when enabled. A raw scan of all executable sections finds no direct branch into the 17-byte span. Melee caller RVA 0x199110 (2189 bytes), projectile caller RVA 0x192750 (4664 bytes), each calls this helper once. These labels correct the swapped names in the former test definition.
- UI hook RVA 0x1A19F2, length 14 (IMUL RCX,R10,0x583C; MOV EAX,[RCX+RDI+0x379CF04]); return 0x1A1A00 before TEST EAX,EAX. Surrounding function RVA 0x1A13C0, length 5079. Validate all direct incoming targets and actual RedBird DisplacedByteCount. No interior entry is allowed.
- Resolution checks the pattern at the reference RVA through Shared.NativePatternResolver; exact audited RVA and full semantic validation remain mandatory. Pattern uniqueness is proven offline (`FearFactorStubTests`), so startup no longer scans the image. Unknown hashes remain unsupported because fixed resource layout, caller/function boundaries and render-frame semantics lack a validated cross-version derivation. No automatic address migration on unknown binaries.
- Failure rolls back the entire owned hook transaction and disables only this feature. Success logs resolved RVAs and actual span. A loaded FearFactorNeutralizationTest_Serp blocks installation to prevent overlapping patches.
- Setting changes do not uninstall hooks or overwrite global fear; they only write the activation byte. RAX is the only intentionally changed UI result, after both displaced instructions: the overlay stub replays IMUL, tests the byte through RAX (dead before the load; MOV keeps the CMP flags), replays the load and zeroes EAX when enabled. R11 (live render-cache key) and every other GPR stay untouched. The following TEST regenerates needed condition flags. Neither stub touches XMM state.
- Test: `_inspect/ExtraFeaturesNativeTests/FearFactorStubTests.cs` (run by `build.bat`) executes the Vanilla bytes and both stub paths in a fake image with the audited RVA distances and compares all GPRs; it also checks the actual RedBird spans and the branch scan.

### Preserved test investigation and evidence

#### Fear overlay investigation, diagnostic revision 3

Native SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Source: CURRENT.json and semantic function 0x1A13C0 (5079 bytes), matching the installed DLL.

The selected-unit branch reads the owner's fear at RVA 0x1A19F9.
The load is exactly `8B 84 39 04 CF 79 03` (7 bytes): MOV EAX,[RCX+RDI+0x379CF04].
RCX is the owner stride, RDI the module base, R10 the owner index; RBP carries the unit stride.
At 0x1A1A00 TEST EAX,EAX selects the neutral branch at 0x1A1A2E.
The neutral frame is healthBarBlocks + 17, while positive/negative fear selects a different frame group.
The result participates in R11's render-cache key. The outgoing unit command passes the health frame
to GameMap.addUpdateChimp's hpsFrame, which selects sprite file 16 and caches it in Chimp.image5.
The lord (native type 0x37) takes a separate branch and does not execute this fear load.

The installed RedBird.X64 ContextStub emits BeforeCallback instructions before saving context.
ContextAssemblyGenerator saves/restores only requested GPRs (plus internal stack bookkeeping).
The old RAX-only mask therefore allowed a managed callback to destroy live RCX/RDX/R8-R11,
including R11's cache key. Revision 2 requests All and changes only the saved RAX value.
Revision 2 incorrectly assumed HookSize=7 displaced exactly seven bytes. Installed X64InlineHook
uses Math.Max(minHookSize,14), so the original span included MOV, TEST, JE and IMUL EDX,EAX,11.
BeforeCallback therefore branched before neutralization: positive fear became frame 128 (null sprite),
negative fear retained EDX=-55 and frame 238. Logs at 20:23-20:24 confirm both results.
Revision 3 starts at 0x1A19F2: IMUL RCX,R10,0x583C (7 bytes) then the MOV (7 bytes).
The complete replacement span is 0x1A19F2..0x1A1A00, exactly 14 bytes; displaced bytes are
49 69 CA 3C 58 00 00 8B 84 39 04 CF 79 03. Neither instruction branches or uses RIP-relative memory.
R10 is read before RCX is written; RCX/RDI are read before RAX is replaced. The callback changes
only RAX after both instructions. The original memory read completes before RAX is changed.
The following TEST at the return address defines the flags consumed by JE; IMUL flags are dead.
The actual RedBird DisplacedByteCount is checked at installation and against a copied byte buffer
in the offline regression test; no native test hook is enabled.
No incoming interior direct branch exists in the decoded containing function. Stack and
callee-saved registers must remain as on entry; no XMM operands occur in the displaced span.

The minimum-span mismatch explains the reported asymmetry. Runtime verification of revision 3
remains required. No game-mode or editor exclusion exists in either callback: hooks apply to
all native calls, including editor simulations. The five-second render diagnostic
reports hook counts/signs, last owner/fear, hook status, selected native health/fear, and the
actual managed frame/sprite cache. It runs during pause and never edits that cache.
READY states that the load is forced to zero, not that visual success has been verified.

Test: select ordinary soldiers at positive and negative fear for at least 6 seconds each;
also select a lord separately. Compare healthBlocks+17 with cache.frame and record the visible
result. If overlayCalls stays zero, the branch was not reached. If suppressed increases but
cache.frame remains non-neutral, inspect command/cache propagation. If frame is neutral but
an icon remains, identify the separate displayed sprite. Test combat independently.

Migration acceptance: testmod editor logs on 2026-09-07 at 20:33:43 showed base damage 20, Vanilla 24/16 and returned damage 20 for both parties. This is historical testmod evidence, not a multiplayer or ExtraFeatures runtime acceptance result. Integration still requires an enabled/disabled game test on all peers.

### No Kill Reward (native lord-defeat loot)

- Reference SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Owner: lord-death state function RVA `0x15A950`. The feature remains hash-bound because its resource layout, cleanup contract and message ordering are not derived for other builds.
- Reward hook RVA `0x15C4EA`, exact 14-byte span ending at `0x15C4F8`: `4C 69 D5 0F 16 00 00 4C 69 ED 3C 58 00 00`. The native pattern resolver requires a unique match in the mapped image and the audited RVA. The first reward write follows at `0x15C4FC`; suppression branches to cleanup RVA `0x15C980`. The callback supplies resource-base RVA `0x366C210` in RCX, places the actual credited gold in R12D and uses RDX for the generated post-callback decision.
- Gold-message hook RVA `0x15CA65`, exact 15-byte span ending at `0x15CA74`: `8B D6 44 2B E0 44 89 64 24 20 E8 5C FE EB FF`. With zero reward it skips only the gold-message call; positive rewards are emitted as one or more base-30000 messages of at most 900,000,000 gold each to fit the native signed-short payload. The preceding victory message and later follow-up remain Vanilla. The pattern resolver again requires a unique audited RVA. There is no live copied-buffer probe (removed 2026-11-17; a copy could fail to get near stub memory): after the commit, while the configuration is still Vanilla, `NoKillRewardStubContract` checks both generated stubs of the real hooks (bounded to the committed stub region) and a mismatch rolls the unpublished transaction back. `NoKillRewardContractTests` checks the same spans and stubs offline with the installed backend.
- Before committing the two hooks, compare both complete spans in the current executable pages with the validated load-time snapshot; repeat immediately before commit. A mismatch or failed native contract leaves the feature disabled and is logged once by the feature initialization guard; a post-commit span mismatch rolls both hooks back before publication and no second commit is attempted. Published hooks remain rooted until process exit; settings change only the atomic role mask. The local Fixes and Script Extender sources and active own-mod hook sites have no known overlap at these spans.

- Configurable reward data (2026-10-27): raw player-zero resources RVA `0x379ADD0`, stride `0x583C`; source totals `+0x4D0`, incoming `+0x46C`, gold `+0x50C`, goods notification `+0x3C`; winner award statistic RVA `0x087EED98` plus one-based winnerId*4. Resolve it from LEA R13,[RIP+disp32] at `0x15C988` (next RIP `0x15C98F`, displacement `0x08417991`) and ADD [R13+RBP*4+disp32],R12D at `0x15C997` (displacement `0x0027AA78`). Validate the complete zero-through-MAX_PLAYERS Int32 range against SizeOfImage and a writable non-executable PE data section before publishing either hook; recheck both live anchor instructions immediately before commit. The previous `0x887EED98` was an erroneous RVA outside this image and must be rejected. The twenty goods indices come from the native table RVA `0x3327B0`, validated against the installed Extender enums. Bases follow the gold/goods writers at `0x15C4FC..0x15C977` and statistic writer `0x15C997`; Extender pointer equality and struct offsets are checked before writing. There is no unknown-hash layout fallback: only this feature fails closed on hash/layout mismatch. Source data and all credit amounts are staged before the first write; no throwing API follows crediting.
- Cleanup clears the loser's incoming goods table, not its totals. Actual credited gold is bounded by both current-gold and award-statistic signed Int32 headroom before the original cleanup adds the statistic. The message continuation uses only Win64 nonvolatile RBP/RSI/R12/R13 across calls; R12 is dead before Vanilla overwrites it at `0x15CA7B`. Executed native fixtures verify chunking through Int32.MaxValue with volatile-clobbering recorders.
- Full current audit: `../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/KILL_REWARD_PERCENT.md`. Update checks include both original guards/cleanup paths, all twenty source/destination entries, field/table/stride anchors, positive-only goods notification, zero gold, three-chunk gold messages, statistic bounds, peer determinism, and profile/Trail migration.

## 2026-10-05: manual-only drawbridges

The existing gate controls now also support `STRUCT_DRAWBRIDGE` in `ShowDrawbridge`. No additional native hook belongs to ExtraFeatures: APIShared owns the optional `IGatehouseAutomationCapability` and the four audited spans described in `../APIShared/UpdateToNewDLL.md`. Reference native SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`; complete baseline: `../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/GATE_BRIDGE_AUTOMATION.md`.

The callback receives a one-based building ID and resolves its live typed record and current Global-ID before consulting the saved manual set. Gatehouses additionally require the matching path connection record; drawbridges explicitly do not. Only gatehouse types may read/write the manual gate timer. Removed the manual gate's blanket candidate veto: Vanilla and BugfixesAndQoL still decide whether an enemy is eligible; APIShared changes only the recipient of the resulting automatic command. Both linking directions filter each manual recipient before any writes. Direct commands and accepted animations remain Vanilla.

Keep the existing Chore packet identifiers, five fields, save Version 2 and typed map locators. Older Version 1 saves retain support. A reused slot with a different Global-ID is automatic; bridges need no new payload field. All peers must install this implementation. Hooks are permanent and publisher-rooted beyond startup cleanup. A missing/rejected automation capability hides only this button and releases gate sentinels; independent timing settings remain active. JSON/Lifecycle/XAML and workspace hook preflight: `../_inspect/GateBridgeAutomation/Verify.ps1`. No new managed Assembly-CSharp members are accessed. Keep versions unchanged until real gameplay acceptance, including mixed modes, two bridges, orientations, save/load/editor, occupancy, elevated bridges and genuine host/client synchronization.
# Keep build range (2026-10-05)

Host setting `KeepBuildRange`: default -1, whole tiles -1..500; -1/0 release
our override, positive values apply globally to humans and AI in allowed modes.
Uses public `GameBuildingManagerAPI.Instance.KeepProximityOverride.GetValue/SetValue`
and central `MissionEvents.Initialization/Ended`; no new native hook or direct
game member access. Process-static runtime retains callbacks past startup.

Native provenance: SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Semantic derivation: placement `0x77E60` -> range provider `0x6AF00` ->
full-footprint predicate `0xEEF90` (max-axis output from `0x79C0`). The installed
Extender detours the range provider and accepts a global override only if >0.
These RVAs document the API's implementation, not runtime addresses used by
ExtraFeatures. Search scope on updates: Extender BulkBuildingDetours and
GameBuildingManagerAPI, plus their current native targets; no mod AOB fallback.
If the API operation fails, log the feature error and leave unrelated features
running; do not fall back to direct RVA calls or executable-memory changes.

Audit details and default range table: workspace native baseline
`sem/FBCB9319/knowledge/AIV_BUILD_RANGE.md`. On dependency updates verify the
public property/signatures, >0 test, range table, full-footprint semantics,
RedBird SetValue/ClearOverrides behavior and initialization before prebuilt AIVs.
SetValue replaces the top value; it may survive unload at base depth. Restoration
is conditional on matching our last write. No owner tokens exist for identical
foreign values. Local Fixes source has no competing range override.

Regression: `Test-KeepBuildRange.ps1` exercises the actual installed RedBird value,
ownership restoration, all 500 positive integers, map resets, raster bounds,
host slider contract and locale parity. Live 400-map slider/prebuild/save/MP
validation is still required; the user's 500-map success predates this feature.

## Settings-flow correction and AI-only test (2026-10-05)

Repeated identical positive values return without SetValue. A matching foreign
value is not adopted; a foreign replacement releases stale ownership before the
comparison. Positive owned changes retain the original predecessor. The dedicated
KeepBuildRange setting path returns before the general ApplySettings pass.
The internal lock protects ownership bookkeeping only, not external API readers.
Host sync, presets, trails and editing permissions remain entirely in the existing
settings system; there is no engine threadLock access or extra session copy.

The earlier parallel ManagedValue stress test demonstrated that this API is not
thread-safe (142 IndexOutOfRangeException events and 8111 transient default reads
in that synthetic run). It did not demonstrate overlapping writes/reads in the
normal pregame modsettings flow and is not evidence of a reproduced gameplay bug.

The AI-only feature is integrated into BugfixesAndQoL (RemoveAIKeepRangeLimit). Its permanent
EEF90 function detour bypasses only the own/allied Keep distance check for valid
AI players, leaving this global slider and humans' range unchanged. See that
project's UpdateToNewDLL.md for hash, ABI, candidate-only rollback and tests. The former testmod has been removed.

## Bedouin healer targets (HealerTargetsRuntime)

- Reference SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. The feature is hash-bound: `HealerNativeContract.VerifyInstalledBinary` hashes the installed DLL. It is not bound to a RedBird version and has no live copied-entry probe (removed 2026-11-17; a heap copy could fail to get near memory and disabled the feature): `ValidateInstalledDetour` checks the real detour (scheme, span, patch shape, pointer slot) after the commit and a mismatch rolls back the unpublished candidate. `HealerTargetsContractTests` runs the installed backend offline on the real entry bytes for the whole `FunctionScanLimit` window in front of a guard page; rerun it on every RedBird update. There is no pattern fallback because the player list count/ID/Global-ID tables and their strides are fixed-layout data not derivable from a function signature.
- Function detour (Indirect scheme, 10 displaced bytes) on the per-player unit list builder RVA `0x181340`; entry bytes `48 89 5C 24 10 48 89 6C 24 20 57 41 54 41 55 41 56 41 57 48 83 EC 30` are compared live before installation. Vanilla runs exactly once; targets are appended afterwards.
- Data RVAs: unit manager `0x67E8400` (GameUnitArray at `+0x65C`, slot 0 = LastOrderedUnit, game IDs index directly), list count `0x379F66C` (stride `0x583C`), short ID list `0x3945748` (stride 20000), Global-ID list `0x3971668` (stride 40000), capacity 10000 per player.
- GameUnit exclusion fields: `TargetExclusionWordOffset` `0x29C` (no Extender field; hash-bound) and `TargetExclusionByteOffset` `0x458` (hash-bound as well; the Extender's placeholder field names such as `GameUnit.N000000DE` are not a stable contract and are not checked).
- Failure behaviour: any contract mismatch leaves only this feature uninstalled and logged; a callback exception permanently turns the published detour into a Vanilla pass-through. The published instance stays statically rooted until process exit.
- Update audit: re-derive all RVAs/strides above from the list builder and its healer consumers in the new semantic baseline; re-check the two exclusion fields and the Extender unit layout before changing the hash.

## Plague standing heights (2026-10-23)

Native ownership and four-site ABI are in APIShared's Plague standing heights
update contract. Extra Features acquires the owner-bound public capability and
publishes its host-synchronized Walls/Gates/Towers/Keeps policy at tolerance 20.
Defaults are true/true/true/false; global host activation and mission mode gate
control this owner's activation. No own native plague-height hooks remain here.
Vanilla apothecary resistance and Tweaker damage remain unchanged.

## Enemy proximity settings

ExtraFeatures delegates category evaluation to `APIShared.Buildings.EnemyProximityPolicies`
(Override registration `ExtraFeatures_Serp / enemy-proximity`); APIShared/UpdateToNewDLL.md
owns the native predicate contract. Vanilla audit and field/caller evidence:
`_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/ENEMY_BUILD_PROXIMITY.md`.
ExtraFeatures keeps its human/AI scope, the resolution of its -1 (Vanilla) setting, which
contributes no category radius, and the authoritative AI rebuild-delay veto. It installs no
native code and has no direct SE proximity-event subscription.

The common-radius properties are import aliases only; the eight category settings are the
active host-controlled values. On storage changes, check the migration reader's
personal-path candidates and schema-1/2/3 envelope keys against APIShared. All writes use
its working-copy endpoint; explicit values beat aliases. Human special radii and
unclassified AI first placements stay Vanilla.

## Elevated moats and drawbridges (ElevatedMoatPatch)

Hash-bound to the reference SHA-256 above; `ElevatedMoatPatch` refuses any other
build before resolving a pattern. `ElevatedMoatNativeContract` is the authoritative
list of every span, function boundary, branch/call target, data RVA and expected byte
block; this table only orients an update audit. All twenty hooks form one owned
transaction (installed logically disabled; three native flag bytes switch them).

| Hook | RVA | Bytes | Kind |
| --- | ---: | ---: | --- |
| Drawbridge height-failure writer | `0x7870B` | 20 | context |
| AIV moat player-audience capture (function entry `0x59730`) | `0x59730` | 15 | context |
| AIV moat height gate | `0x59827` | 22 | inline |
| `MAPPER_MOAT`/`MAPPER_ANTIMOAT` command height gate | `0x5CC1E` | 14 | inline |
| Shared moat height gate | `0x704CC` | 14 | inline |
| AIV completed-moat height | `0x599E7` | 17 | context |
| Excavated-moat height | `0x63A65` | 16 | context |
| Lowered-drawbridge height write | `0x64546` | 15 | inline |
| Direct completed-moat height | `0x705F7` | 22 | context |
| Completed-drawbridge height write | `0x73B35` | 17 | inline |
| Drawbridge special-renderer prologue | `0x45820` | 19 | inline |
| Drawbridge animated-renderer arguments | `0x43BA2` | 17 | inline |
| Drawbridge static-renderer arguments | `0x44EDD` | 16 | inline |
| Unit drawbridge vertical correction | `0x18511C` | 19 | inline |
| Planned moat cancellation | `0x70562` | 15 | context |
| Direct moat-removal height | `0x70621` | 23 | context |
| Footprint moat-removal height | `0x623DA` | 15 | context |
| Object moat-removal height | `0x6CAA1` | 19 | context |
| Moat work-completion height | `0x694BD` | 22 | context |
| Area moat-removal height | `0xEDA77` | 21 | context |

Data RVAs: tile manager `0x405EDB0`, default height grid `0x4E2B870`, building
manager `0x64CCBB0`, current rendered tile height `0x42D8D8`.

Update audit: re-derive every constant in `ElevatedMoatNativeContract` from the new
semantic baseline (spans, enclosing functions, all incoming branches, call targets,
renderer argument order, register liveness) and run `_inspect/ElevatedMoatHeightTests`,
which validate the contract against the canonical DLL and exercise the drawbridge and
unit-height stub generators.
Only then update the hash.

## Mature tree harvesting

Re-audit the woodcutter selector, arrival and strike for any new native hash.
`MatureTreeHarvestNative` pins the three displaced spans, their continuations,
their rejection entries and the signed current-worker operand. Recheck all
callers, incoming branches, live registers and flags, and the typed vegetation
layout. Keep the already-felled fallback and verify that reduced-health standing
trees can be cleared. Confirm that the Script Extender, Fixes and APIShared
wood-production sites are disjoint before updating the pinned hash and running
`_inspect/ExtraFeaturesNativeTests`.
See the [native baseline](../_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/WOODCUTTER_TREE_MATURITY.md).

## Repair HUD damage eligibility (2026-11-15)

The optional repair HUD reads the live signed Int32 type table at RVA `0x2E6710`
for `STRUCT_NULL` through `STRUCT_GARDEN_LARGE` (indices 0..120). The sole
reference hash is `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The existing full-image hash gate and mapped-image bounds must validate before
publishing the table pointer. A zero entry means no building damage: direct
building-tile damage `0x7EB00`, area damage `0x7DF60`, and target eligibility
`0xC2190`/`0xC2280` check this table. Damage rejects zero entries before HP
subtraction; target helpers additionally special-case towers and gatehouses.
For example `STRUCT_GOODS_YARD` has 500 default HP but a zero damage entry.

No table writes, new hooks, executable spans, pattern fallback or on-disk
native pointer caches are introduced. Unknown hashes or insufficient mapped
bounds hide only this optional HUD button. A pattern alone cannot establish the
meaning or complete type-index layout of this table, so there is no fallback.
Read each selected type's current entry to respect live overrides from other
mods. On DLL updates re-audit both damage paths, type/index bounds and the
stockpile/market entries, then run the production visibility tests against the
new mapped image. Keep the public enum identities verified against installed SE.

Market presentation is a separate UI rule: `MainViewModel.setUpInbuilding`
shows `RefTradepostPanel` for `INSIDE_TRADEPOST`; prices, food, bulk, arms and
manual/automatic trade use other panels. The selected market's repair button
is visible only in that overview. Shared trading subpanels are also suppressed
when opened through another building (for example the granary or armoury).
Hiding uses the existing disabled/EndHover
path, leaving native repair execution and APIShared costs unchanged.

Use the effective managed UI mode (GameData.app_sub_mode) for this visibility
rule. EditorDirector.directSetAppSubMode changes it immediately before switching
the panel; the immutable native repair quote can still describe the previous
panel, particularly while paused. Snapshot identity checks remain separate.

## Multiplayer moat land bit at the terrain loop tail

Audited on native SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. The exclusive RedBird span [0x7C8EE, 0x7C8FD) in 0x7C0A0 contains instructions of 5, 3, 5 and 2 bytes (448B6C242041FFC0448B7C2434FFC6). Continuation increments R12. Direct entries to the first byte at 0x7C189, 0x7C198, 0x7D0F2 and 0x7D102 share the ABI. RBX is the tile manager, R12 the packed tile and [original RSP+0x20] the row. No retained direct entry reaches the interior. Re-audit all four entries, the full function and live bytes when rebasing. SE and Fixes patches on the current layout have no entry in this span.

The terrain pass writes the logic layer only at 0x7C1FF and 0x7C320. The relevant render calculations execute before the hook, and the only callee in the pass, 0xC2170, is a read-only table lookup. The local view index at tile manager +0x204E66C is used by Vanilla and remains untouched. The hook recomputes bit 15 on eligible completed positive-height moats with soil at +0x9D2500, heights at +0xD7E5A0, logic at +0x898400, and the dirty byte at +0xA20D40. The row table has eight signed dword offsets per row and 800 rows. The scan uses reference neighbour 3, preserves Vanilla's ordered first-edge rule, and checks native index bounds before dereferencing. The shared tail requires the original border and dirty gates again. The hook saves scratch registers and flags, then replays the displaced instructions once.

New maps and existing saves enter 0x71670 at 0x95721 and 0x95561 from 0x94350. The helper marks all terrain dirty via 0x59A30 at 0x718E6 and invokes 0xCDE60 at 0x71C76. Its terrain pass runs at 0xCE0C9, before the corresponding 0x22020 checksum at 0x96E91 or 0x955D0. DLL_LoadSaveGame also enters 0x71670 at 0x85533. The regular tick follows the same update helper via 0x869EF. No extra scan is required on those paths.

The executable moat terrain fixture runs the installed RedBird trampoline against exact displaced bytes. It checks both activation paths, register/flag/stack and SIMD preservation, all four local indices, Antler shore geometry, low and raised moats, river and bridge edges, walls, and clean, border and out-of-range tiles. This fixture establishes the machine contract; the Steam multiplayer comparison of rendering and checksum cycles is a separate acceptance test.

ExtraFeatures exclusively owns this hook. The shared admission key is still
`BugfixesAndQoL_Serp/moat-land-rotation`. The synchronized Host option
`SynchronizeElevatedMoatsInMultiplayer` is enabled by default and uses the
current lobby preference even when loading older saves. APIShared activates
the guard for the agreed match before native loading and retires it at match
end. The human and AI moat construction options do not control this guard.
