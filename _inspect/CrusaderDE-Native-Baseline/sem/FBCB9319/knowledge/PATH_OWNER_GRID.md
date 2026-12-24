# Path owner grid: units, fire masks and read timing [Scope: Vanilla + mod integration]

Static audit, 2026-12-13. Canonical installed CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT and the Ghidra export dataset. All addresses below are RVAs, preferred image base `0x180000000`. Confidence: **confirmed static** for the listed data flow and branches; interpretation and limits are qualified below. No game, runtime probes or multiplayer acceptance.

## Evidence and bounds

[Binary Ninja captures](../binja/path-owner-grid-evidence.json) cover the fire writer, unit-pass owner, mask initializer and selected consumers. Binary Ninja did not identify `0x17FE50` as a function; its 147-byte raw read nevertheless matches the full canonical helper. [Independent canonical crosscheck](../binja/path-owner-grid-crosscheck.json) pins complete canonical byte hashes and Capstone instruction listings for fourteen functions, all matching their Ghidra exported raw hashes. Complete Ghidra bodies supply the producer paths and relevant caller contexts independently of Binary Ninja reconstruction.

This closes the previously unidentified `0x51D75F0` byte-layer producer contract and the meaning of its associated `0x2F7A690` switch. Existing search algorithms remain in [GROUND_ROUTE_BUILDERS.md](GROUND_ROUTE_BUILDERS.md); copied-input requirements remain in [ENEMY_BRIDGE_PAIR_INPUTS.md](ENEMY_BRIDGE_PAIR_INPUTS.md) and [ENEMY_BRIDGE_COUNT_INPUTS.md](ENEMY_BRIDGE_COUNT_INPUTS.md). This is not a new whole-program alias proof, malformed-record safety proof, durable-save format audit or thread-safety guarantee.

## Layer identity [Vanilla facts]

`0x51D75F0` is a 320800-byte packed-tile layer. It aliases TileManager `0x405EDB0 + 0x1178840`; `0x58FC0` publishes that address at TileManager pointer field `+0x204E858`. It is separate from the signed linked-list occupancy heads at `0x4C559B0`, direction bytes at `0x51890D0`, and component WORDs at `0x50EC690`.

The byte is a bitwise union assembled from units and active fire records. It contains neither a unit ID nor a count, and does not encode whether a nonzero bit came from a unit, an expanded unit footprint or fire. Two contributors using the same bit are indistinguishable. A zero/nonzero reader consequently discards the ownership distinction.

`0x2F7A690` is **not the layer's nonempty flag**. It is EffectManager `0x2F7A680 + 0x10`, the count recomputed by `0x9C6B0` for active type-9 fire records. Units can make the layer nonzero while this count remains zero. Earlier labels such as line mode or avoidance-enabled describe how particular readers use this count, not a separately configured pathfinding mode.

## Clear and producer order [Vanilla facts]

The advancing simulation path in `0xCDE60` calls `0x182B00` for the canonical unit manager. In the inspected ordering, AI `0x57330` precedes this call, and effects update `0x9F960` follows it. This ordering is a static call contract, not one update per rendered frame.

Within `0x182B00`:

1. Clear exactly `0x4E520` bytes of the grid through `0x7490` before the unit validation/bookkeeping passes.
2. Before the main type-specific AI/movement pass, scan raw unit IDs 1 through manager count minus one. For each nonzero life WORD raw `+0x6E4`, OR its cached BYTE raw `+0xA28` into `grid[DWORD raw +0x72C]`. This is the current packed tile ID, not the next-tile cache.
3. If WORD raw `+0x6E8 != 0`, also call `0x17FE50(manager, id)`. That helper ORs the same cached byte into a 3x3 neighbourhood around the current tile: centre and +/-1, plus the same three positions on the previous and next rows, using native row-dependent neighbour deltas selected by Y raw `+0x71E`. The centre is harmlessly ORed again by the ordinary write.
4. Call `0x9C6B0(effectManager)` to append fire bits and recompute the fire count; then `0x9F910`, which marks effect-linked units and does not clear or write the grid.
5. Continue into the main per-unit update/type-dispatch/movement phase.

The unit mask producer's gate is **life != 0**, not life exactly 2, strict civilian/military eligibility, death marker zero, or a fresh route reservation. The earlier validation passes can change life; the actual gate at the grid write remains nonzero. The helper does not establish a general bounds/validity guarantee for arbitrary corrupted current-tile or row values.

This is a shared pass-built layer. It does not get rebuilt on demand by every search. The shown producers OR values; the full pass clear removes previous contributions. A movement or deletion later in the pass does not make the earlier byte contribution an exact live occupancy list. Queries before the rebuild, between clear and completion, and after completed rebuild have different temporal contexts. No atomic snapshot or permission to query this memory from another thread follows from its static allocation.

## Cached unit bits and fire bits [Vanilla facts]

Unit initializer `0x19A240` derives cached raw BYTE `+0xA28` from signed owner/control WORD raw `+0x6EE`: owner < 1 gives `0xFF`; otherwise it stores the low byte of `1 << ((owner - 1) & 31)`. It also stores the complement at raw `+0xA29`, except that both bytes are `0xFF` in the owner < 1 case. For ordinary players 1..8 this gives one bit per player. This initializer proves the mask derivation; it is not a proof that every later owner change invokes this initializer. The grid writer copies the cached byte rather than recomputing it from the current owner. Public GameUnit offsets are raw minus `0x65C`: mask `+0x3CC`, current packed tile `+0xD0` and footprint flag WORD `+0x8C`.

The complete 117-byte `0x9C6B0` scans effect slots 1 through signed count-at-manager-`+4` minus one, stride `0xE8`. It first resets DWORD image `0x2F7A690` to zero. A record qualifies only when WORD record `+0x3C == 2` and WORD `+0x3E == 9`. Each match ORs the low byte of `1 << ((signed WORD record +0x40 - 1) & 31)` into the grid at DWORD record `+0x60`, and increments/stores the fire count.

Unlike the unit initializer, this fire writer has no owner < 1 special case. For example, a source WORD of zero yields a truncated zero byte, yet still increments the count. This is the exact arithmetic contract, without claiming that all arbitrary source values occur in normal play. The body does not clear existing unit bits, validate the tile, test fire strength or test a separate hazard Boolean. Fire lifecycle and damage are already covered by [FIRE_EFFECTS.md](FIRE_EFFECTS.md).

## Reader contracts and timing [Vanilla facts]

- `0xDAAC0` rejects a neighbour when the whole grid byte is nonzero, independently of the fire count. Its BFS mechanics are unchanged from [GROUND_ROUTE_BUILDERS.md](GROUND_ROUTE_BUILDERS.md).
- `0xF3060` and `0xF32B0` read the fire count into a local and apply the grid zero test only when that captured count is nonzero. Their path/stamp/direction rules remain in the existing route-builder audit. A nonzero count enables rejection of **all** marked bytes encountered, including unit bits; it does not isolate a fire bit from the union.
- Free-position searches `0xEFD20` and `0xF03C0` accept the searching unit's own occupancy-head ID directly, or otherwise require both zero grid byte and zero linked-list occupancy head. `0xF03C0` additionally requires the candidate building ID to match the initial building. These predicates do not consult the fire count and are not equivalent to a grid-only occupancy test.
- `0x64D40(maskByte)` builds a 24-position bit result at image `0x60AD5D0` using `(grid[tile] & maskByte) != 0`. This is a masked reader rather than a whole-byte zero test; it cannot distinguish the source of a matching bit.
- Physical step predicate `0xDCE60` uses the fire count but does **not** read this grid. On its connected ordinary branch, a zero count or nonzero unit raw `+0xA62` permits movement immediately and clears raw `+0xA60`. Otherwise it checks per-tile effect heads and type 9 directly. Entering a fire tile from a nonfire tile increments `+0xA60`, sets `+0xA4C = 5` and `+0xA62 = 1`, then rejects that attempt. The detailed connection/climb branches remain in existing movement audits. Grid-based search rejection and this physical fire hesitation are separate contracts.

## Initialization and layer transfer [Vanilla facts]

Map-layer reset `0x720C0` clears the same 320800 bytes through the manager-relative alias. It does not by itself establish the later populated state. The published pointer in `0x58FC0` makes the alias discoverable; pointer binding is not another data writer.

`0x16240` handles a layer-chunk transfer tagged `0x2731`. Its layer selector 24 (`0x18`) points to `0x51D75F0 + chunkIndex*0x2729` for a `0x2729`-byte operation. Both directions use `0x1F5F0`; in mode 0 it copies the target layer into the Chore buffer and in mode 1 copies the buffer into the target layer. The direction is independently checked through `0x7140`, which calls `0x1A8EE0(destination = argument 4, source = argument 3, size)`. This gives another bounded writer outside the ordinary rebuild. It does not justify calling the layer purely transient or proving a durable save format, valid chunk range, resync scheduling or completed multiplayer synchronization. Debug exports `0x839A0` and `0x1A2D90` expose layer values without granting them additional semantic authority.

## Current mod consumers [mod integration]

Source snapshot 2026-12-13, read only. No mod code was changed.

- `Pathfinding/src/UnitCommands/Moat/MoatPlacement.cs` binds `nativePlaceReservations` to this layer. `PlacementAvailable` and `NativePlacementAvailable` require a zero byte regardless of the native fire count, alongside separate movement availability and living-unit occupancy checks. The local name does not make the data an owned destination-reservation table. Rejection may come from any union contributor, including cached own-player or neutral-unit bits.
- `BugfixesAndQoL/src/AI/Engage/AiEngageWallFixRuntime.cs` binds the layer as `AvoidanceGridRva` and the count as `AvoidanceEnabledRva`. `CanMoveStraight` captures count != 0 once, then applies the whole-byte test while stepping along the sign-of-difference direct line. This mirrors the native direct-line gate's distinction from the ungated placement checks; it is not a claim that the two consumers should have identical policy.
- APIShared's pathfinding/gate route services and existing copied-input consumers use the native search graph and already audited line/BFS contracts. A copied grid without its relevant fire-count and temporal context cannot reproduce all these readers. Existing bridge-input audits document capture stability and failure on missing inputs; this audit identifies the inputs' producer meaning, without expanding accepted capture lifetimes.

No correctness bug, safe new hook, performance improvement or game acceptance is inferred from these source differences. The new reusable contract is the union's provenance and timing; exact live unit occupancy, hazard meaning, owner permission and search admission remain distinct questions.
