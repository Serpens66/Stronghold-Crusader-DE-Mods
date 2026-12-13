# Scenario-action editor records and interop buffers [Scope: Vanilla]

## Identity and evidence (2026-12-13)

**Confirmed-static on native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` and managed `Assembly-CSharp.dll` SHA-256 `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`.** Addresses are RVAs at preferred image base `0x180000000`; compare installed hashes with `CURRENT.json` before reuse.

The audit combines actual Binary Ninja Free 6.0.10905 Pseudo C/disassembly in [scenario-evidence.json](../binja/scenario-evidence.json), existing semantic Ghidra exports, and independent installed-byte/managed-metadata evidence in [scenario-crosscheck.json](../binja/scenario-crosscheck.json). The latter records thirteen native span hashes, Capstone instruction extents and actual PEReader field/class layouts without loading or executing the managed assembly. No game, native DLL code or ingame test was executed.

Scope is the editor's record-management/transfer contract. Event condition evaluation, effects during simulation, complete save/archive ownership and the meaning of the parallel sort array are not established here. Existing [MISSION_LIFECYCLE.md](MISSION_LIFECYCLE.md), [EDITOR_MAP_LIFECYCLE.md](EDITOR_MAP_LIFECYCLE.md) and [VANILLA_PEACE_TIME.md](VANILLA_PEACE_TIME.md) cover their separate lifecycle/calendar concerns.

## Native function closure

| RVA | Role |
|---|---|
| `0xFCDA0` | Scenario initialization, including count zero and start year 1181 |
| `0x81370` | `DLL_CreateScenarioAction`: create invasion, message or event |
| `0x80FC0` | Partial event-record defaults used by creation type 3 |
| `0x84330` | `DLL_GetScenarioEvent`: copy 228 bytes to caller |
| `0x81060` | `DLL_ApplyScenarioEvent`: copy 228 bytes from caller, then sort |
| `0x843E0` | `DLL_GetScenarioInvasion`: copy 180 bytes to caller |
| `0x81140` | `DLL_ApplyScenarioInvasion`: copy 180 bytes from caller, then sort |
| `0x817A0` | `DLL_DeleteScenarioAction`: compact then sort |
| `0x103C10` | Decrement count and compact 228-byte records |
| `0x103CE0` | Sort by signed year, month, then entry type; swap companion records |
| `0x87C10` | `DLL_UpdateScenarioActionDate`: direct month/year write |
| `0x84490` | `DLL_GetScenarioOverview` wrapper |
| `0xFF1B0` | Overview projection into caller's separate arrays |

The preferred manager base is RVA `0x32C7730`. Signed Int32 entry count is manager `+0x660` (RVA `0x32C7D90`); record zero starts at `+0x664` (RVA `0x32C7D94`) with stride `0xE4` (228). Record fields `+0`, `+4`, `+8` are month, year and entry type. These are zero-based entry indices, not one-based player/unit IDs. The initializer clears the count and writes start year 1181 at manager `+0x80`; this is not a claim that the whole manager or all record bytes are cleared.

## Creation, copying and index lifetime

`DLL_CreateScenarioAction(action)` computes signed 32-bit `count+1`, rejects when that is at least 200, and accepts only actions 1, 2 and 3. In an ordinary initialized state, count 198 can become 199 and return index 198; count 199 refuses the next creation. The overview's 200-element arrays do not change this creation guard or establish a universal 199-entry archive limit.

The managed creation wrappers name action 1 invasion, 2 message, 3 event. Success returns the previous count as the new zero-based index and stores the incremented count. The record's month/year are overwritten with the current scenario start month/year. Unsupported actions and the capacity refusal return Int32 -1 without creating an entry. Per-type initialization is partial; type 3 calls `0x80FC0` and applies selected event defaults. Do not treat creation or initialization as a full zero-fill of all 228 bytes.

Both getter/apply families test signed `0 <= entryID < count`, then transfer their fixed native extent. They do not validate the entry's type, supplied buffer capacity or calendar range. A failed index test returns AL=0 without copying; success returns AL=1. The managed declarations are Boolean: misleading BN full-register return types or reconstructed vector arguments are not authoritative public prototypes. Applying either representation sorts the records afterward.

Delete has a different contract: the wrapper calls `0x103C10` without an index guard. That helper first decrements count and shifts each later 228-byte record left, then the wrapper sorts. A valid existing index and positive count are caller preconditions. Slots are positions, not stable identities: deletion and sorting can change which record an index denotes. No arbitrary invalid-index execution was tested.

## Sorting and date changes

`0x103CE0` performs adjacent swaps using ascending signed Int32 year, then month, then entry type. All comparisons requiring a swap are strict, so equal keys retain their relative order in this routine. Each swap moves the full 228-byte record and an adjacent 160-byte companion record in the array starting at manager `+0xB884` (stride `0xA0`). This proves movement of both arrays, not the companion's semantic meaning or a defect in another writer.

`DLL_UpdateScenarioActionDate(entryID,year,month)` writes month at record `+0` and year at `+4` with no index/range check or sort. Its managed wrapper uses `threadLock`. The observed `MainViewModel.ButtonScenarioAdjustDateBtn` caller applies one common month delta to all overview entries, calculates year/month by division/remainder with 12, updates every entry through this export, then changes the scenario start date through the existing GameAction path. A common shift of ordinary nonnegative calendar values preserves the order of those entries; this observation does not promise that arbitrary direct date updates remain sorted.

## Overview projection

`0x84490` passes the manager and caller buffer to `0xFF1B0`. Its first three Int32 outputs are start month, start year and entry count. It projects active records into separate 200-element month, year, entry-type and detail arrays, plus scenario starting goods, troops and other setup fields. The matching explicit managed schema is `EngineInterface.ScenarioOverviewReturnData`; it is not the 228-byte single-record layout. `convertScenarioOverview` constructs managed entries in the projected order. This audit does not reinterpret every event-specific projection as a general event-execution contract.

## Confirmed static interop size mismatch

The installed managed metadata has explicit offsets, with no `ClassLayout.Size` override for `tl_eventF`, `tl_messageF` or `tl_invasionF`. `evF` occupies four bytes; the invasion's fixed `_size` buffer has an independently recorded class size of 132 bytes. The resulting marshaled sizes are 188, 24 and 172 bytes respectively. These sizes were derived from the actual metadata; the game assembly was not loaded to execute `Marshal.SizeOf`.

| Managed wrapper / serialized type | Managed array bytes | Native direction and extent | Excess beyond array |
|---|---:|---|---:|
| `GetScenarioEvent` / `tl_eventF` | 188 | `0x84330` writes 228 | 40 |
| `GetScenarioMessage` / `tl_messageF` | 24 | `0x84330` writes 228 | 204 |
| `GetScenarioInvasion` / `tl_invasionF` | 172 | `0x843E0` writes 180 | 8 |
| `ApplyScenarioEvent` / `tl_eventF` | 188 | `0x81060` reads 228 | 40 |
| `ApplyScenarioInvasion` / `tl_invasionF` | 172 | `0x81140` reads 180 | 8 |

The native extents come from actual instructions, including `SUB RDX,-0x80` pointer adjustments in the 228-byte transfers. Invasion transfer ends with a **four-byte** access at offset `0xB0`, not another sixteen-byte vector: both invasion exports require 180 bytes. Typed Pseudo C alone is insufficient to determine these widths.

A concrete valid-index trigger is successful `CreateNewScenarioMessage`: the creation wrapper receives a nonnegative index and calls `GetScenarioMessage`; that getter pins its new 24-byte array and calls the 228-byte native copier. Corresponding valid event/invasion getters and apply calls have the table's other mismatches. This establishes access beyond the supplied array's declared extent on the inspected success path. It does not establish a particular crash, overwrite victim, exploit or live symptom.

Counterchecks did not remove the mismatch: metadata contains no hidden larger explicit struct size; the typed getters allocate exactly `Marshal.SizeOf` bytes; `Serialize<T>` allocates both its array and temporary native storage at exactly that size; the P/Invokes pass raw pinned byte pointers with no capacity parameter; and a valid created index reaches the copy instead of its failure exit. The managed getter/apply wrappers ignore the Boolean result. Getters, apply, delete and date wrappers use `threadLock`; creation is not wrapped in that same lock before its subsequent getter. This documents the current call structure and is not an independent concurrency-failure claim.

No fix was implemented, and no editor, heap-corruption, malformed-input or gameplay test was performed. Any later fix needs its own lifecycle, compatibility and validation audit. The published machine-analysis generation and raw baseline are unchanged.

## Managed source locations

- [EngineInterface.cs](../managed/BC8B6A39/decompiled/EngineInterface.cs): `ScenarioOverviewReturnData`, `tl_eventF`, `tl_messageF`, `tl_invasionF`, creation/get/apply/date/delete wrappers, `Serialize<T>` and the confirmed P/Invoke declarations.
- [MainViewModel.cs](../managed/BC8B6A39/decompiled/CrusaderDE/MainViewModel.cs): `ButtonScenarioAdjustDateBtn` uniform-date-shift caller.

