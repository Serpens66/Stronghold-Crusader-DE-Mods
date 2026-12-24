# Gatehouse deletion, slot reuse and portal identity [Scope: Vanilla]

Static audit, 2026-12-13. Canonical installed CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT. All addresses below are RVAs, preferred image base `0x180000000`. **Confirmed static** for the listed branches and writes. No game, runtime probes or multiplayer acceptance.

## Evidence and bounds

[Binary Ninja evidence](../binja/portal-lifetime-phase-evidence.json) covers the cleanup, allocator and portal refresh functions. The two gatehouse handlers were not identified as functions by Binary Ninja/Ghidra; their complete 421-byte leaf bodies were nevertheless read from Binary Ninja and independently decoded from the canonical PE, ending at their RET instructions. [Canonical crosscheck](../binja/portal-building-lifetime-crosscheck.json) contains 25 complete byte spans and instruction listings: 23 match Ghidra exported raw hashes, and the two leaf handlers match the Binary Ninja raw reads. No missing function object was silently treated as a successful decompile.

This closes the demolition/global-identity question left open in [PORTAL_TABLE.md](PORTAL_TABLE.md#open-points). Existing portal geometry, allocation bounds and region rules remain there. The scope is ordinary small/large gatehouse types `0x2D`/`0x2E`, their native deletion/slot-reuse path and the next relevant portal refresh. It is not a universal callback/foreign-patch audit, a serial-wrap impossibility proof or a guarantee of a fixed number of frames until cleanup.

## Marking is not identity destruction

Ordinary mark helper `0xC4290` stores life WORD raw building `+0x12C = 3`, conditionally marks raw `+0x120`, and can mark compound-linked records. It does not zero the building's DWORD global identity at raw `+0x134`. Its gatehouse path does not immediately clear the portal record. The ordinary demolition command and refund chain are already covered by [AREA_DEMOLITION.md](AREA_DEMOLITION.md#ordinary-typed-execution).

The building update `0xC60F0` scans nonzero-life records below its high-water bound and calls `0xB8310` for life 3. This removal branch is separate from the per-type production cadence. The function's initial modulo-10 branch only recomputes the high-water bound; it does not enclose the entire life-3 cleanup scan.

Immediate removal helper `0xC43A0` also marks life 3, but then calls `0xB8310` synchronously, including eligible compound-linked records. Thus two calls that both mark a building can have different identity lifetimes: `0xC4290` leaves the identity for later cleanup, while a normally completed `0xC43A0` has already run terminal cleanup before returning.

## Exact final clear and cleanup side effects

`0xB8310` runs resource/worker/effect/terrain/player-list cleanup, then calls `0x7490` with length `0x32C`, fill value zero and destination:

`buildingManager + id*0x32C + 0x5C`.

The cleared half-open raw interval is `+0x5C..+0x388`. It includes life `+0x12C`, global identity `+0x134`, and the building's portal backlink WORD raw `+0x32E` (image `0x64CCEDE + id*0x32C`). **This terminal clear is the demonstrated point where demolition makes the old global identity zero.** A preceding life-3 mark alone does not establish that change.

The relevant gatehouse cleanup branches were checked so the final memset is not being mistaken for an earlier hidden explicit portal free:

- `0xB8460` has resource-store removal branches for other building types; those do not run for gatehouse types `0x2D`/`0x2E`.
- `0x1977A0` releases qualifying siege-device worker state; its inspected branches write unit AI/resources, not the portal table. `0xB5C40` emits ordinary destruction effects; generic effect-record construction is separate from portal allocation, as covered by [FIRE_EFFECTS.md](FIRE_EFFECTS.md).
- Gatehouse geometry removal through `0x61FC0` uses the ordinary footprint/property helpers `0x628F0` and `0x61EF0`, then `0x69610`, local refresh `0x725E0` with removal parameter 1, and invalidation/search helper `0xE3B90`. Their relevant writes affect tile/property layers, associated unit fields, direction/search scratch and invalidation flags. They do not clear a portal record or replace the building global identity. The removal parameter skips `0x725E0`'s construction-only gate-aperture branch. If the preceding `0x79AB0` geometry check rejects that helper, `0xB8310` still proceeds to its final record clear; geometry success is not a prerequisite for that memset.
- `0xCFE90` removes a matching building ID from the owner's 20-entry player list. Its additional store/granary-specific helper branches are not taken for these gatehouse types. It does not clear a portal record.
- Final `0xD95A0` changes the PCL-rebuild countdown at `0x37ED4CC`; it does not perform portal deletion.

This is a gatehouse-specific native closure, not a claim that every possible building type has identical demolition side effects. Terrain removal and transient connection changes remain distinct from portal-record identity invalidation; see [TRAPPED_UNIT_RESCUE_AUDIT.md](TRAPPED_UNIT_RESCUE_AUDIT.md) and [DIRECTION_FINALIZATION.md](DIRECTION_FINALIZATION.md).

## Slot reuse assigns a new identity before portal registration

Building allocator `0xB47E0` selects a free slot by life zero. It clears the same `+0x5C..+0x388` interval, stores the current shared DWORD serial at raw `+0x134`, increments the serial at `0x3665F84`, and initializes life 1 and the new building fields. Reusing the same numeric building ID therefore does not preserve the old global identity under the ordinary nonwrapped serial sequence.

Gate constructors `0x74080` and `0x74240` call this allocator and subsequently register portal types 4 and 3 through `0xD8510`. The portal's `+0x2038` field snapshots the newly allocated building global identity. Its `+0x202C` portal serial is separately taken from/increments the shared serial counter. A building ID, building global identity and portal serial are distinct values; none should be substituted for the others.

The native identity check is DWORD equality. This audit does not prove that the shared 32-bit serial can never wrap, that imported data cannot reuse a value, or that a stale record with an equal identity is rejected by another predicate.

## Handler invalidation and backlink ordering

For each active portal, `0xF4540` calls its type handler and then `0xF4760`, before testing the portal state for `0xDE090` cleanup. The gatehouse handlers are complete leaf bodies at `0xD7E90..0xD8035` and `0xD8040..0xD81E5` (half-open ranges). Each:

1. Resolves the portal's building ID to the current numeric building slot.
2. Writes its own portal ID to that building's backlink WORD at raw `+0x32E`.
3. Compares current building global `+0x134` with portal snapshot `+0x2038`; inequality sets portal state `+0x2024 = 0`.
4. Continues refreshing owner, enabled, endpoints and regions. There is **no early return after mismatch** and no independent life/type check in these handlers.

Consequently even a stale portal can temporarily write its ID into a cleared or reused building slot before invalidating itself. The backlink by itself is not proof of a current building/portal identity match. If old and new portals reference the same reused numeric slot, ascending portal-ID iteration determines the order of those writes; no runtime symptom is inferred here.

`0xF4760` first resets its participant count and processes participant identities only while portal state is nonzero. It does not restore a mismatch-cleared state. `0xF4540` then calls `0xDE090`, which zeros the entire `0x204`-byte portal record. The high-water header was already set before the handler, so its reduction can lag the record clear by another refresh, as documented in [PORTAL_TABLE.md](PORTAL_TABLE.md).

## Refresh phase, not a universal frame deadline

In the inspected advancing `0xCDE60` sequence, `0xF4540` precedes `0xC60F0`. If a record is cleared by that later building scan, the earlier refresh could still have seen the unchanged old identity; its later mismatch cleanup needs another relevant portal refresh. Conversely synchronous cleanup before a refresh can be observed by that refresh. Placement/removal can enter through different Chore dates, direct paths or callbacks, so this is not a universal claim that all placements happen before refresh or that every deletion takes exactly one tick/frame.

The reusable contract is: marking, terminal record clear, numeric slot reuse, portal snapshot comparison and full portal wipe are separate transitions. Caches must not infer the current object solely from numeric slot, backlink, header high-water value or a queued demolition mark. No mod code, hook or test was changed.
