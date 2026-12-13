# Approach floods: nested Assassin scratch and repeated wall contacts [Scope: Vanilla]

Static audit, 2026-12-13. Canonical installed CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT. All addresses below are RVAs, preferred image base `0x180000000`. **Confirmed static** for the listed branches and writes. Conditional consequences are distinguished from normal-game reachability. No native code, game or tests were executed.

## Evidence and scope

[Binary Ninja evidence](../binja/approach-nested-search-evidence.json) contains complete information, decompile and disassembly responses for `0xDBC60`, `0xE2CA0`, `0xD9C40`, `0xDC3C0`, `0x123090`, `0x1232E0` and `0x117820`. Pagination ends with `nextOffset: null` for every view. A separate owned Binary Ninja tab was opened and closed without saving; other tabs and the service were left alone. [Canonical crosscheck](../binja/approach-nested-search-crosscheck.json) independently verifies all seven complete PE spans against Ghidra raw hashes and Capstone decoding, plus the eight contact-direction table rows.

This continues [APPROACH_LIST_BOUNDS.md](APPROACH_LIST_BOUNDS.md) and [UNIT_COMMAND_PROBE_SCRATCH.md](UNIT_COMMAND_PROBE_SCRATCH.md#approach-flood-builders). It closes the nested-search memory ownership question and the machine-level repeated-contact loop. Cache lifetime/reset policy and the complete space of legal wall layouts are separate scopes. No mod, hook, API or test was changed.

## P01: exact nested branch

Native approach calls use the canonical path manager `M = 0x60AD660`. During `0xDBC60`'s outer flood, a candidate not already stamped with the current generation reaches these alternatives in order:

1. Its PCL matches the supplied source PCL: admit without a macro query.
2. `0xE2610` accepts the player/PCL pair: admit through that existing macro query.
3. If the `0x117820` Assassin-context predicate is nonzero, call `0xE2CA0(M, original target tile, candidate tile, 0)` at `0xDBF33`.

The exact `0xE2610` write closure is already documented in [MANUAL_GROUP_REGION_RECOVERY.md](MANUAL_GROUP_REGION_RECOVERY.md#macro-query-write-closure); it does not overwrite the outer tile flood. The third alternative can behave differently: same-PCL/cache/invalid-PCL early returns from `0xE2CA0` do not invoke its tile search, while the actual tile-search path calls `0xD9C40` at `0xE2EB5` with budget 400000 and continuation argument **zero**. This audit does not equate every cache miss with an initialized fresh search; early validation paths remain possible.

## P01: shared state is not preserved

When that valid fresh-search path initializes `0xD9C40`, it uses the same canonical manager and global arrays as the suspended `0xDBC60` flood:

| State | Native storage | Nested fresh-search effect |
|---|---|---|
| Generation | DWORD `M+4` | Increment; above 32000 reset to 1 and clear the stamp grid. |
| Depth and head | DWORDs `M+0x155F38` / `+0x155F3C` | QWORD store 1 initializes depth 1 and head 0 together. |
| Tail | DWORD `M+0x155F44` | Reset to 1, then advance during the nested search. |
| Tile queue | DWORDs at `M+0x155F6C` | Seed from the nested source and overwrite visited queue entries. |
| Coordinates | WORD arrays at `M+0x28F3EC` / `+0x32BE2C` | Seed and overwrite nested Y/X entries. |
| Distances/stamps | WORD grids `0x5225B10` / `0x52C2550` | Write nested distances/current generation as nodes are admitted. |

Neither `0xE2CA0` nor the call/return sequence in `0xDBC60` saves and restores those arrays or manager fields. ABI-preserved outer registers and stack locals are not a memory snapshot of the search workspace.

After a positive nested return, `0xDBC60` reloads the manager's **current** depth (`0xDBF50`), generation (`0xDBF6C`) and tail (`0xDBF79`) before appending the outer candidate. The appended X/Y still derive from the suspended outer tile and direction, while its distance/stamp and queue position use the manager state left by the nested search. At outer-loop advancement it also reloads the current head (`0xDBFFD`).

After an unsuccessful nested search that initialized and mutated this workspace, the candidate is not appended, but there is likewise no rollback. Later outer iterations still consume the changed manager/queue/grid state. Thus a false result is not generally a workspace-preserving negative query.

The outcome is a confirmed shared-workspace interference contract on this specific nested branch. It does **not** establish a normal-game symptom, how often the branch is taken, an infinite loop, or a particular final candidate list. The earlier 441-coordinate proof for `0xDBC60` remains valid only when its flood retains its own queue/generation/stamps, such as the ordinary nonnested path; it cannot be extended to this branch by assuming that a reachability query is read-only. General `0xE2CA0` cache lifetime and reset writers are intentionally not re-audited here.

**P01 completion status:** closed for the requested static ownership question. All required links are identified: actual nested-call preconditions, canonical-manager alias, fresh-search writes, both result continuations, and outer post-return reloads. Reconstructing a particular game's final output or measuring its cost is outside this static proof.

## P02: four contact attempts per stand tile

`0xDC3C0` first builds its own depth-3 or depth-10 flood. Unlike the nested Assassin path above, the inspected wall flood uses `0xE2610` without an `0xE2CA0` tile-search fallback. Its output pass visits queued stand positions whose tile flags satisfy `(flags & 0x10000300) == 0`.

The canonical table at `0x3123D0 + direction*0x20` has eight rows, each ordering all four cardinal offsets. It changes contact order, not the set of four directions. The inner loop starts at `0xDC720` and computes each contact from the queue's stored X/Y. It accepts a contact only when:

- Contact flags have a nonzero `0x10000300` intersection and mask `0x2` is clear.
- The contact has no building ID, or its building type is outside the excluded set {10, 40, 41, 42}.
- The encoded owner/team lookup differs from the requesting player's team.
- In mode 1 only, the contact occupancy-head WORD is zero.
- The contact tile ID is nonzero.

These are local predicates, not a proof that any chosen configuration is produced by a complete ordinary map/flood. A terrain flag assignment alone does not establish a legal reachable wall layout.

## P02: marking the queue does not stop the inner loop

For an accepted contact, the canonical instructions:

1. Reload the current stand tile from the queue at `0xDC7DE` and write it into the output record at `0xDC7E8`.
2. Write the contact tile into the companion field, increment the output count, and compare it with capacity. `0xDC7F9` returns when the capacity is reached.
3. If capacity was not reached, store `0xFFFFFFFF` into that queue entry at `0xDC806`.
4. Advance the contact-table pointer and loop back at `0xDC825` while fewer than four attempts have been made. There is no accepted-contact break.

The next contact's coordinate calculation still uses the stored queue X/Y. If a later contact for this same stand position is also accepted, the queue reload at `0xDC7DE` now supplies `0xFFFFFFFF`, so that later record's stand-tile DWORD is **-1**, not a preserved copy of the original stand tile. The first accepted contact must leave room below capacity for this later iteration; reaching capacity returns before the queue mark and before another attempt.

This is not a decompiler artifact: both Binary Ninja and the original instruction order show the reload, mark and loop. The later movement-only fallback excludes marked queue entries from its output, but does not undo already emitted contact records. The existing scorers use **zero** tile as their terminator, not -1; their full bounds/sentinel behavior remains in [APPROACH_LIST_BOUNDS.md](APPROACH_LIST_BOUNDS.md).

The demonstrated result is conditional: a stand position must actually be reached by the native flood and have at least two contacts satisfying all the above predicates in table order, with spare output capacity. No fully derived ordinary map state or observed gameplay failure is asserted here. This local condition is a more precise follow-up target than assuming a 500-entry overflow solely from an allocated array size.

## P02: remaining conditions for an ordinary 500-entry consequence

The existing ordinary depth-10 geometric envelope contains at most 441 unique flood coordinates. That does not bound contact records to 441: a stand position can contribute several contact records, whereas a position with none may contribute a movement-only fallback. A loose bound is four outputs per eligible position, not a proof that such a maximum is geometrically achievable. The depth-3 variant is tighter.

A constructive ordinary-input 500-entry proof still needs **all** of these links:

1. A legal native call supplies requested count >= 250, giving capacity 500, with the appropriate mode, player, source PCL, direction and start tile.
2. A legal map's actual direction bytes, PCLs and macro-query results make enough stand coordinates enter this flood; no arbitrary disconnected flag grid substitutes for this reachability proof.
3. Those stand positions and cardinal contacts simultaneously satisfy the exact structure/ownership/occupancy predicates. The sum of accepted contact records plus unmarked eligible movement-only records reaches 500 before termination. Repeated contacts and -1 queue marking must be accounted for rather than assuming one record per stand tile.
4. For a downstream physical-boundary consequence, the caller reaches the sentinel-walking scorer and all relevant records/tail values fail to supply an earlier zero tile. The separate adjacent-storage condition in the prior bounds audit must also hold; reaching the producer cap alone is insufficient.

This audit neither constructs all those conditions nor proves that the native geometry excludes them. **P02 completion status:** the contact-loop and conditional second-record contract are closed statically; ordinary 500-entry reachability remains explicitly open with the above necessary conditions. No overflow, crash, performance regression or safe patch is claimed for ordinary gameplay.

## P02 follow-up: constructor-admissible low-stair contact geometry, 2026-12-13

Parent independently continued the geometry audit using complete [Binary Ninja terrain/flood captures](../binja/wall-contact-geometry-evidence.json), the selected Ghidra bodies and [canonical spans plus analytic count](../binja/wall-contact-geometry-crosscheck.json). No native function or game ran; no map/save file was generated. This narrows the prior open geometry question without upgrading a data-state proof into normal UI/gameplay acceptance.

### Two simultaneous contacts do not require an arbitrary height/flag assignment

The native one-cell terrain constructor `6CB20(tileManager, owner, x, y, mapper)` first calls `77CF0`. On an empty ordinary interior tile with default/current height8, no foreign nearby units/buildings and no excluded terrain/occupancy, that validator admits the tile. It does not impose completeness of a multi-tile staircase. For admitted mapper `0xB9`, the constructor resets height from the default, adds16, sets stair bit`0x800`, and then the common wall bit`0x100`; it writes owner-minus-one low bits and refresh/dirty helpers. Thus the derived surface is height24, flags`0x900`, buildingID0, classification byte0. This is a real native writer path, not a free invented pairing of unrelated flags and height. The numeric mapper contract is primary; historical labels for a staircase part do not change these writes.

For ordinary floor8/flags0 and that low-stair24/flags900 pair, the complete `D86F0` branches admit both directions at their inclusive16-height difference. Stair classification takes the non-high-building path; its stair bit also exempts the relevant wall-corner diagonal suppression. With no other terrain/building exceptions, all eight local directions remain admitted for both surface kinds, including adjacent equal-height surfaces. `E49D0`'s seed mask does not exclude either flags0 or900; a refreshed connected patch belongs to one PCL. Owner does not split that ordinary region flood.

A ground stand with low-stair cells on two cardinal sides can therefore have two accepted contacts under the already listed `DC3C0` predicates: hostile encoded owner team, no building ID, no Goodsyard bit, nonzero packed contact tiles, and mode0. This closes the missing simultaneous-contact data-state witness. After its first accepted contact, the previously proved second-record reload uses -1 when spare capacity remains. Actual UI placement of isolated staircase parts or a player-visible consequence has not been tested or established by this lower-level constructor proof.

### Static capacity calculation

Extend those two native-admissible surface kinds as an alternating parity pattern over an ordinary interior patch, with a contact margin around the queried area. Choose ground on even coordinate-sum parity and low-stair cells on odd parity, all hostile contacts owned by the same other player; place terrain before any querying units. A sufficient empty/own-structure-free initial state satisfies the known cell-validator proximity conditions. No portal/gate or building footprint is needed for the resulting direction/PCL calculation.

With all local direction bits admitted, the depth10 wall flood seeded at distance1 queues a Chebyshev-radius10 square:21*21=441 coordinates. Depending on start parity it contains221 or220 eligible ground stands; every such stand has four hostile cardinal contacts in the margin-complete pattern. Hence the unconstrained contact count is **884 or880**, already above500 before any movement-only fallback. The count calculation follows from parity and degree, rather than treating441 queued coordinates as441 output records. Queue marking changes later emitted stand values to -1 but does not reduce the contact count or terminate this inner loop.

Requested count250 supplies the existing500 cap. The actual wall-dispatch call windows `1206A1..1206C3` and `1208AE` onward pass mode0, so a universal argument that normal wall dispatch always uses the smaller depth3 mode is refuted. Tribe/member storage does not impose a250-member prohibition; the exact caller admission/count predicates remain necessary. The caller's leader-neighbour start selection can move the centre without defeating the parity count in a sufficiently extended patch. This establishes that **the audited native surface/flood/contact predicates do not provide a geometric bound below500**; at that producer capacity return no fresh zero terminator is emitted.

### Remaining scope boundary

The construction is admitted by native one-cell terrain rules and the path/flood/contact rules; it is not evidence that a shipped map contains it, that ordinary player staircase gestures produce the whole alternating pattern, or that a historical game reached it. Full ordinary frontend placement of this pattern and an actual command/scorer execution remain unperformed. The proof does not claim a crash: adjacent-storage state and downstream behavior, including the already separate -1 records, must not be inferred solely from filling the producer. No game test scenario or mod change was created.

**P02 static conclusion:** repeated-contact reachability at the native state-contract level and absence of a general sub500 geometry guarantee are now supported by a concrete writer-derived construction. Normal UI/gameplay occurrence and its visible consequence remain outside the permitted static evidence. This supersedes the earlier lack of any compatible contact geometry, while preserving the original bounded-loop evidence above.
