# Mad-cow event: animals and farm breeding delay [Scope: Vanilla + mod integration]

Static audit, 2026-12-13. Canonical installed CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT and the Ghidra export dataset. All addresses below are RVAs, preferred image base `0x180000000`. Confidence is **confirmed static** for the listed branches, writes and arithmetic. No game, runtime or multiplayer acceptance is claimed.

## Evidence and bounds

Binary Ninja captures: [handlers and complete cow/farm updaters](../binja/madcow-evidence.json). Binary Ninja did not identify/decompile `0xC6090`; its raw read nevertheless returned all 77 bytes, independently matching the canonical PE. The complete Ghidra export and canonical Capstone decoding establish that helper's body. [Canonical crosscheck](../binja/madcow-crosscheck.json) pins complete hashes and instruction listings for both effects, both bounded readers and the RNG advance helper, plus the direct caller context. Each of those five decoded functions exhausts its exported size and matches its Ghidra raw hash. The large dispatcher is checked only at the relevant call context; its embedded gaps/data mean its contiguous span is not its Ghidra raw-body hash.

This extends [FARM_RANDOM_EVENTS.md](FARM_RANDOM_EVENTS.md), whose immediate-effects scope covers crops and theft. Existing farm binding, ordinary breeding and Tanner-reservation facts remain in [HUNTER_PREY_RULES.md](HUNTER_PREY_RULES.md#cow-farm-membership-and-tanner-reservation-27-november-2026-vanilla-facts). This audit closes the event's immediate writes and direct cow/farm consumers, not every upstream RNG producer, malformed-record safety, animation duration, guaranteed mortality or elapsed seconds.

## Vanilla caller and ABI [Vanilla facts]

The Ghidra direct-call inventory has one owner for both effect calls: `0xF82B0`, exported size 16240. The FreeBuild event case-19 path inside that function first calls `0xB8D50(buildingManager, targetPlayer, 33)` and aborts this event when it returns zero. On success it calls `0x194C40(unitManager, targetPlayer)` and then `0xC6090(buildingManager, targetPlayer)`, followed by category 201/subtype 10 audio and the `action_mad_cows.bik` presentation. Instruction addresses inside this dispatcher are not separate function entries.

Both effects take their manager pointer in RCX and signed player integer in EDX; neither takes strength or returns an affected count. The prerequisite's raw slots 1..count-1 and nonzero-life/type/owner tests are already audited in [FARM_RANDOM_EVENTS.md](FARM_RANDOM_EVENTS.md#shared-farm-predicate-and-scan-vanilla-facts). Passing it proves neither an eligible cow nor an affected-count guarantee.

## Existing cow mutation, 0x194C40 [Vanilla facts]

The full 160-byte body scans raw unit slots 0 through signed manager DWORD count minus one, stride `0x490`, returning immediately for count <= 0. For every slot all four conditions must hold:

- WORD raw slot `+0x6E4 == 2` (life).
- WORD raw slot `+0x8F8 == 0` (death marker).
- WORD raw slot `+0x6E6 == 51` (cow type).
- Sign-extended owner WORD raw slot `+0x6EE == player`.

`+0x8F8` is **not the AI state**. Cow AI is raw `+0x918`. There is no AI-zero, farm-binding, Tanner-binding, pause or distance predicate in this event helper. Its selection is therefore not restricted to idle unreserved cows.

For each match it sign-extends the current RNG WORD at image `0x856A6D2`, computes signed remainder modulo 300, and stores the low WORD at raw unit `+0xA0C`. It then calls `0x7530` exactly once to advance the shared RNG for the next match; rejected slots do not advance it. The complete RNG advance helper reads the indexed WORD at RNG context `+8 + index*2`, writes context `+2`, increments the DWORD index at `+0x9C48` and wraps the index to zero at 20000. This establishes ordering, not a statistical distribution or a complete upstream RNG-value invariant.

The signed remainder is in -299..299; a nonnegative input yields 0..299. It is not a forced 1..300 countdown. A negative stored WORD follows the reader's 16-bit decrement/wrap behavior; no normal-game frequency for such inputs is asserted.

Unit raw offsets use `unitManager + slot*0x490`; the public GameUnit view adds `0x65C`. Thus raw death marker `+0x8F8` is public `+0x29C`, AI `+0x918` is public `+0x2BC`, and countdown `+0xA0C` is public `+0x3B0`. These distinct fields must not be conflated.

## Cow countdown reader, 0x158780 [Vanilla facts]

The complete 1898-byte updater first performs its existing farm lifetime/pause/farmer checks and membership bookkeeping. Invalid binding can mark life 3; that check does not immediately return. Next, before the AI-state dispatch, it reads WORD raw `+0xA0C`:

- Old value zero: skip this countdown branch entirely.
- Old value nonzero: store old value minus one as a WORD.
- Only if the decremented result is zero: decrement the owner's DWORD cattle counter at image `0x379D048 + player*0x583C` and set AI WORD raw `+0x918 = 110` (`0x6E`).

An initial random zero does not itself trigger event death. A positive value N reaches this transition after N executions of this reader while it remains applicable. This counts updater executions, not a guaranteed number of simulation ticks or seconds. Other state transitions can intervene, and the event can overwrite an existing countdown.

AI 110 is then handled by the existing fade/removal branch in the same updater. It increments the fade byte (capped at 32) and the separate animation counter WORD raw `+0x920`; when that signed counter exceeds 32 it marks life 3. The event transition does not reset those fade/animation fields. Ordinary Tanner states 4/5/6 and other terminal branches retain their existing handling; the event helper neither releases their reciprocal binding nor guarantees every selected cow survives until the event countdown expires. No claim is made that the native cattle counter equals an independently recounted set of animals at every intermediate state.

## Farm mutation and reader, 0xC6090 / 0xA3A70 [Vanilla facts]

The full 77-byte `0xC6090` helper scans raw building slots 0 through signed DWORD manager `+0x50` minus one, stride `0x32C`; count <= 0 returns. It accepts a nonzero life WORD `+0x12C`, sign-extended owner WORD `+0x132 == player`, and type WORD `+0x12E == 33`. Every accepted farm receives WORD raw `+0x30C = 1600`. It calls no helper and checks no farmer, pause, cow count or phase. Repeating the event overwrites this field with 1600 rather than adding to it. With the public building view's `+0x5C` bias this field is public `+0x2B0`.

The complete 2375-byte cattle-farm updater `0xA3A70` decrements this WORD once whenever it is nonzero, before checking its regular farmer slot and before its phase dispatch. No farmer resets the ordinary phase/timer/animation fields, but does not bypass this already-performed decrement.

For phase zero, the fresh-breeding preparation branch requires the live-cow byte raw `+0x2F3 < 3` and the **decremented** event field to equal zero. Its separate ordinary preparation timer raw `+0x2F6` must subsequently exceed 400 before entering phase 1. When that fresh-breeding condition fails, the alternate existing-cow/milking branch can still run when readiness DWORD raw `+0x1A8 == 0`, subject to its own timer, slot and global-ID checks.

The event does not cancel already active phases 1 or 2: their preparation/animation/spawn paths remain reachable while the event timer is nonzero. Likewise the later existing-cow phases 3..6 continue their normal work. Therefore setting 1600 is a **delay on starting the fresh-breeding branch in phase zero**, not an unconditional freeze of the entire farm, removal of stored cheese, or a guarantee that no new cow can appear after invocation. The eventual spawn still depends on normal free slots, identities and native spawn success. No conversion of 1600 updater executions to elapsed time is established here.

## RandomEvents consumer [mod integration]

Current source snapshot 2026-12-13: `RandomEvents/src/NativeVanillaEventDispatcher.cs`, `RandomEventDefinitions.cs` and `RandomEventsSettingsViewModel.cs`. The MadCows branch first requires its unit manager and the validated native cattle-farm prerequisite. It invokes the unit effect before the building effect and queues original audio/video, matching the native sequence. Its definition uses native event code 147, internal case 19, and `StrengthKind.None`; no strength is passed to either effect.

`Applied` reports successful invocation/presentation, not a measured number of dead cows, a guaranteed reduction in animals, a positive countdown for every match, or measured loss of cheese. Eligibility differs between the farm prerequisite, farm mutation and unit mutation. These are source facts; no new game, save/load or multiplayer acceptance was performed.
