# Farm random events and granary theft [Scope: Vanilla + mod integration]

Static audit, 2026-12-13. Native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` matches CURRENT and the canonical installed DLL. All addresses below are RVAs, preferred image base `0x180000000`. Confidence: **confirmed static** for the listed writes, predicates and call contracts; no game execution or runtime acceptance.

## Evidence and bounds

Binary Ninja captures: [initial effects](../binja/farm-events-evidence.json), [complete supplement](../binja/farm-events-supplement.json). The supplement supersedes the initial not-yet-discovered `0xB8D50` response. Independent canonical PE hashes and Capstone instruction checks are pinned in [crosscheck](../binja/farm-events-crosscheck.json). Existing Ghidra `query.ps1 function <RVA>` independently supplies all five effect/prerequisite bodies and the six crop updater/render reader contexts.

This audit closes the immediate farm mutations and theft argument/resource path. Reader checks explain how the crop timer and state bytes are consumed; they do not establish recovery duration in seconds, eventual yield, every worker transition, malformed-record safety, or multiplayer acceptance. Script Extender header names are vocabulary, not separately verified current assembly contracts. Raw building slots below are native manager-relative slots, not a new public SDK ID conversion rule.

## Shared farm predicate and scan [Vanilla facts]

`0xB8D50(manager RCX, player EDX, type R8D) -> EAX` returns 1 for the first matching building, otherwise 0. Signed count is DWORD manager `+0x50`; record stride is `0x32C`. It scans raw slots **1 through count-1**. Each record requires WORD `+0x12C != 0`, sign-extended owner WORD `+0x132 == player`, and sign-extended type WORD `+0x12E == type`.

The three mutation helpers instead scan raw slots **0 through count-1**, returning immediately for count <= 0. Their record predicates use the same nonzero life word and matching owner, with fixed type 30, 31 or 32. Neither predicate means a strict life value of 2; no sleep/pause or strength predicate appears in these bodies. The immediate writes follow stored plot indices rather than performing a fresh tile/ownership search.

## Immediate crop writes [Vanilla facts]

Each helper takes `(buildingManager RCX, player EDX)` and has no strength argument. Plot indices are signed DWORDs beginning at raw record `+0x224`.

| Helper | Fixed type | Plot count | Immediate mutation |
|---|---:|---:|---|
| `0xC3130` | 30 | 36 | For each stored tile, signed old byte >= 8 becomes 101, otherwise 0; then WORD record `+0x220 = -1200`, WORD `+0x2B4 = 2`. |
| `0xC2E30` | 31 | 24 | For each stored tile, signed old byte >= 6 becomes 28, otherwise 0; then WORD record `+0x220 = -1800`, WORD `+0x2B4 = 2`. |
| `0xC2C30` | 32 | 8 | Read signed WORD vegetation index from image `0x4ACE010 + tile*2`; write vegetation DWORD stage = 4 and progress = -1200. No crop-record timer/phase write in this helper. |

The wheat/hops byte layer is image `0x5001730`, corresponding to TileManager `+0xFA2980` (`DamageLayer` vocabulary). Signed comparisons matter: bytes with the high bit set take the zero branch. Apple indexing uses TileManager `+0xA6F260` (`OrganismLayer` vocabulary); vegetation stride is `0x9C`, stage/progress writes are image `0x32DE4E4/0x32DE4E8 + index*0x9C`. No per-plot index validity or vegetation-type guard appears in the apple body; normal caller/state preconditions are assumed, without a claim about malformed records.

These handlers do not remove stored wheat, hops or apples through a goods routine. Apple stage 4 is distinct from the separate woodland Tree Blight stage-5 path documented in [TREE_BLIGHT_DECAY.md](TREE_BLIGHT_DECAY.md).

## Bounded crop readers [Vanilla facts]

Wheat updater `0xA36D0` increments signed WORD record `+0x220`; only when it exceeds 150 does it reset to zero and call `0xC8840`, which advances plot bytes and recomputes phase WORD `+0x2B4`. Hops updater `0xA3810` uses the corresponding threshold 400 and growth/classification helper `0xC8110`. Therefore the negative event timer delays the next periodic growth/classification pass measured in calls to these building updaters. No conversion to simulation ticks or seconds is established here.

The same updaters call `0xC5510` (wheat) and `0xC5110` (hops) to map crop byte states into the render layer. Those readers explain presentation of the written states; they do not themselves prove worker recovery or future output. Apple growth/recovery is outside this immediate-write scope.

## Granary theft [Vanilla facts]

`0xC5F70(unused RCX context, player EDX, percentage R8D)` does not consume its incoming context pointer. It invokes the existing resource-removal primitive `0xB7D80` four times with canonical building manager image `0x64CCBB0`, the player, successive good IDs 10, 11, 12 and 13, amount, and fifth argument 0. Reuse the store traversal/removal/rebuild contract in [ALLY_GOODS_TRANSFERS.md](ALLY_GOODS_TRANSFERS.md); this audit does not replace it.

Each amount is computed just before its own removal call from current DWORD total at image `0x379B2C8`, `0x379B2CC`, `0x379B2D0` or `0x379B2D4` plus sign-extended player `*0x583C`. Computation is **signed 32-bit multiplication**, followed by signed division by 100 truncated toward zero. For nonnegative totals and percentage with no product overflow this equals floor(total * percentage / 100), separately per good. It is not a percentage of one combined food sum. For example, totals 3 and 7 at 10% each request zero removal.

The body performs no percentage clamp, player bounds check, first-granary prerequisite, random choice or presentation enqueue. It returns no removed amount to its caller. The arithmetic contract is not an unlimited-precision expression and makes no guarantee for corrupt/negative totals or signed product overflow.

## RandomEvents consumer [mod integration]

Sources: `RandomEvents/src/NativeVanillaEventDispatcher.cs`, `RandomEventDefinitions.cs`, `RandomEventsSettingsViewModel.cs`, `RandomEventsBatchValidator.cs` and `RandomEventsBatchRoll.cs` in the workspace.

Wheat infestation, hops beetles and apple blight use the two-argument building delegate. `DispatchFarmEvent` first calls `0xB8D50` for the configured corresponding farm type, returns `PrerequisiteNotMet` on zero, otherwise invokes the mutation helper and queues original presentation. Their definitions use `StrengthKind.None` (encoded strength exactly zero); no farm strength is passed to native code.

Granary theft first resolves player resources and requires nonzero `r_FirstGranaryId`, then passes the selected strength unchanged through the three-argument theft delegate. Settings and encoded packet validation constrain it to 1..100; defaults span 1..100. Strength 100 selects presentation 16, other strengths select 14; the video/audio is `action_steal_bread.bik` / `general_message3.wav`.

`Applied` reports that the native invocation and presentation path ran. It does not report a measured reduction in goods: each separately rounded request can be zero and the native helper exposes no removed-count return. These integration observations are static source facts, not game or MP acceptance.
