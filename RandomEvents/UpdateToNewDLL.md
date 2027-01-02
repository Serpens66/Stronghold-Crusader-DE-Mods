# Updating Random Events for a new CrusaderDE.dll

## Audited baseline

- Steam build ID: `24816905`
- DLL size: `3451392` bytes
- SHA-256: `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`

The audited hash uses direct RVAs after local byte/semantic validation. Changed
DLLs use unique executable-section signatures and the signpost lookup may use
its additional structural fallback. A failed component remains inactive without
disabling unrelated events.

## Direct spawn capacity

Only the SHA-256 above enables these read-only module-relative data accesses.
On a mismatch or short image, skip direct unit events. No signature fallback
can establish the counter semantics and manager layouts on another build.
Recheck these contracts against the new DLL and the referenced Extender:

- Setup 0x26370 and allocator 0x17FEF0 use DWORD 0x3668E34 as the exclusive
  bound (3000 or 10000). The unit span skips ID zero. Only state zero is free.
- 0xCBD90 writes 0x37EF950 and 0x37EF954 (AI and human quotas). Verify both
  branches against outpost recruitment and 0xD69A0. The comparison sums
  0x379B30C and 0x379E6D4 plus player ID times 0x583C (resource offsets
  0x53C and 0x3904). Reserve initializing arrivals until soldier updates.
  Case 148 sets both groups to state 2 immediately. The allocator copies
  the current map tick (0x3665F58) into GameUnit +0x98. Count those new
  archers and monks before accepting a second event in the same tick.
- 0x119C00 uses tribe IDs 1 through 4499, state at manager + ID * 0x688
  + 0x40. The tribe span includes slot zero and begins at manager + 0x2A.
- 0x81870 forwards strength to 0x1045F0. Case 148 calls 0x1264D0 twice
  (archers and one monk), case 133 creates five visitors. Recheck 0x11E150
  actions 221/222 for 3–4 lions and 14–21 rabbits per tribe.

## Native address map

| Source pattern / target | Reference RVA | Use |
| --- | ---: | --- |
| `LookupPattern` | `0xCB800` | signpost lookup and manager-field derivation |
| `ArcherSourceNativeLayout.Pattern` | `0x104E13` | selected signpost slot and Case 148 source-coordinate fields |
| `PenaltyWritePattern` | `0x104CBA` | bandit player stride/state offset |
| `HasBuildingPattern` | `0xB8D50` | building prerequisite delegate |
| `WheatPattern` | `0xC3130` | wheat handler |
| `HopsPattern` | `0xC2E30` | hops handler |
| `ApplePattern` | `0xC2C30` | apple handler |
| `MadCowUnitPattern` | `0x194C40` | mad-cow unit handler |
| `MadCowBuildingPattern` | `0xC6090` | mad-cow building handler |
| `GranaryTheftPattern` | `0xC5F70` | theft handler |
| `PresentationCallsitePattern` | `0xF9B74` | derives manager `0x1B62EE0` and handler `0x1031B0` |
| `RandomEventSoundNativeLayout.MarriageCallsitePattern` | `0x104A20` | derives global SFX manager `0x64C4490` and handler `0x2940` for marriage bells |
| `WildlifeHandlerPattern` | `0x11E150` | common wildlife delegate |
| `WildlifeBranchPattern` | `0x11E638` | lion/rabbit branch validation |
| `RabbitPredicatePattern` | `0x1177A0` | count/limit state |
| `RabbitSpawnerPattern` | `0x123AC0` | rabbit spawn function |
| `RabbitTileMaskPattern` | `0x123B86` | rejected tile mask |
| `RabbitWrapperPattern` | `0x10496A` | event wrapper/timer |
| `RabbitSourceWritePattern` | `0x123BD3` | source X/Y offsets |
| `LionCasePattern` | `0x11E261` | lion case/tile mask |
| `LionActivationPattern` | `0x104C64` | tribe stride/activation offset |
| `LionActionPointWrapperPattern` | `0x104C46` | action-point wrapper |
| `ActionPointHandlerPattern` | `0xF4D40` | action-point handler |
| Vanilla Peace Time active flag | `0x38722DC` | one-byte active state; suppress bandit, lion, and archer events |

The named source constants contain the complete byte patterns.

The Peace Time flag is read only when the installed DLL has the audited SHA-256 above.
Vanilla's initializer at `0xCA900` writes the flag, the timer at `0xCA870`
clears it after the end tick, and all 36 flag references are audited in
`_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/knowledge/VANILLA_PEACE_TIME.md`.
There is no pattern fallback for this writable global: on a different hash,
missing module handle, out-of-range image, or read failure, only the three
Peace-Time-sensitive events stay suppressed. Other events continue.

## Native entry detours

The presentation, sound and action-point filters are permanent RedBird detours
(`Shared/Runtime/Native/AuditedEntryDetour.cs`, NativeX64 backend, `Indirect`
scheme) on the handler entries. Each entry is compared byte for byte with the
load image and the live code before anything is written; a mismatch keeps only
that filter off (Error log; a foreign patch is named by `NativePatchGuard`).
`Shared/Tests/AuditedEntryDetour.Tests` runs the installed backend on copies of
the real entries during the build.

| Filter | Reference RVA | Displaced entry | Notes |
| --- | ---: | --- | --- |
| presentation | `0x1031B0` | `83 39 00 0F 84 B0 00 00 00` (9 bytes) | the `je` is relocated to its original target `0x103269`; its displacement is build-specific, so this filter stays bound to the audited bytes (no fallback: incoming edges and the branch target are only proven for this hash) |
| sound | `0x2940` | `41 B9 40 00 00 00` (6 bytes) | part of `SoundHandlerPattern`, identical on any matching build |
| action point | `0xF4D40` | `40 53 48 83 EC 20` (6 bytes) | part of `ActionPointHandlerPattern`; RedBird re-encodes `40 53` as `53` in the trampoline |

Audited on the reference hash: whole instructions, no RIP-relative operand in
the plain instructions, no direct branch from anywhere in the executable
sections into the interior of a span, and none of the three functions calls
itself. On a new DLL repeat this per entry before changing the constants in
`NativeVanillaEventDispatcher.cs` / `NativeWildlifeEventDispatcher.cs` and the
test.

## Required update audit

1. Require one match for each entry and revalidate every delegate ABI,
   relative-call chain, RIP-relative target and image bound.
2. Revalidate signpost lookup and archer-source semantics: eight slots,
   building stride `0x32C`, type `52`, manager offset, 32-bit source X/Y at
   `signpost slots + 0x40`, and a `0x10`-byte source-record stride.
3. Revalidate bandit resource stride/state offset, event prerequisites,
   presentation targets, wildlife masks, rabbit limit and lion tribe fields.
4. Test each event independently, failed-component isolation, scenario
   signposts, timeline events, map reloads and both multiplayer distribution modes.
5. Update the RVA table. The signature fallbacks can continue on an unknown
   hash, but update the shared hash only after every fixed semantic check passes.

## Audit for Steam build 24651686

All 21 table signatures match exactly once. The presentation manager target
remains `0x1B61EE0`; its handler moved to `0x103160`. Signpost slots/stride/type,
bandit player state, all event prerequisites and wildlife masks/limits retain
their previous semantics. The unit-spawn function is now `0x17FEA0`. Script
Extender 1.41 names its first two managed arguments `playerOwnerId` and
`playerColorId`; the native function writes them to `GameUnit +0x92/+0x0C`.
Independent event, reload and multiplayer tests remain post-build game smoke
tests. Multiplayer tests must verify matching initialization/batch Chore operation
IDs, payload sizes below 1200 bytes and identical action order on host and client.

## Audit for Steam build 24816905

All original 21 signature sites resolve successfully in the latest game log and
in the independent scanner. Unchanged handlers include signposts, prerequisites,
granary theft and action points. Code after the inserted block moved by `0x50`:
bandit penalty `0x104CBA`, mad-cow unit `0x194C40`, presentation call/handler
`0xF9B74`/`0x1031B0`, and all wildlife sites now recorded in source from
`0x10496A` through `0x123BD3`. The presentation manager moved by `0x1000` to
`0x1B62EE0`; unit spawn is `0x17FEF0`. Event field semantics and masks are
unchanged. Independent event, reload and multiplayer tests remain smoke tests.

The archer `FreeBuild_Event` case `148` begins its selected-slot source lookup
at RVA `0x104E13`. It reads X from `gPlayerManager+0x1838CC` and Y from
`gPlayerManager+0x1838D0`, with the selected slot scaled to a `0x10`-byte
record. RandomEvents validates this relation before temporarily exposing the
chosen signpost as slot zero and replacing only that record's coordinates.
The added archer-source signature also resolves uniquely in the installed DLL;
its first runtime log verification remains part of the post-build smoke test.
