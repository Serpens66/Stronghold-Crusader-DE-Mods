# Attack approach lists: capacities, sentinels and stale tails [Scope: Vanilla]

Static audit, 2026-12-13. Canonical installed CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT. All addresses below are RVAs, preferred image base `0x180000000`. **Confirmed static** for the listed branches and memory operations; geometric bounds carry their stated ordinary-input assumptions. No game or runtime test was performed, and no normal-game crash or complete 500-entry reproduction is claimed.

## Evidence and scope

[Binary Ninja evidence](../binja/approach-route-modes-evidence.json) contains the scorer, producer and dispatcher captures. [Canonical crosscheck](../binja/approach-list-bounds-crosscheck.json) independently verifies six complete function spans and Ghidra raw hashes with Capstone: `0x123090` (584 bytes), `0x1232E0` (370), `0xDA020` (1392), `0xDBC60` (1884), `0xDC3C0` (1340) and ring enumerator `0xC0270` (590). The large `0x11E960` dispatcher is checked at relevant call/consumption windows; its embedded tables mean its contiguous span hash differs from its Ghidra raw-body hash. No whole-dispatcher CFG identity is implied by that span hash.

This refines the open 500-entry candidate in [UNIT_COMMAND_PROBE_SCRATCH.md](UNIT_COMMAND_PROBE_SCRATCH.md#approach-flood-builders). It closes the representation and termination contract, without repeating the route/flood algorithms or proving every possible attack geometry. Other producer families, including `0xDC900`, are outside the three-producer bound derived here.

## Representation and producer exits

With path manager `M = 0x60AD660`, the scratch list begins at `M+0x1B344`. Its 500 records have stride 12: DWORD tile at +0, DWORD companion at +4, DWORD score at +8. Record 500 would begin at `M+0x1CAB4`, which is already the separate direction-finalization queue, not an allocated 501st approach record. See [DIRECTION_FINALIZATION.md](DIRECTION_FINALIZATION.md).

For ordinary nonnegative requested counts, all three producers compute capacity `C = clamp(2*requested, 50, 500)`. This is a producer limit, not a stored list count passed to the scorers. Their output paths write tile and companion, advance the output pointer/count, then compare the emitted count with C. At count >= C they return immediately, **before** their ordinary termination stores. They do not clear all 500 records first, and do not clear the remaining score/tile/companion tail on that return.

Only a non-capacity exit stores zero to the next record's tile and companion. It does not initialize its score or the rest of the array. Thus a capacity-limited list has no newly written terminator at C; whether there is already a zero there depends on earlier scratch history. The same issue exists at smaller capacities, not only C = 500.

## Exact scorer walks

`0x123090` and `0x1232E0` perform a fresh route-distance search and then walk records while the **tile DWORD** is nonzero. Neither scoring walk compares its index with C or 500, and neither uses the companion field as that walk's terminator. A current stamp produces the signed distance WORD as the score; a noncurrent stamp produces 10000000.

`0x123090` additionally performs repeated adjacent swaps. Its inner sort stops when the current companion is zero, the next tile is zero, or the next companion is zero. It swaps all three DWORDs only when the next signed score is strictly less than the current score, so equal scores retain their order within that sorted prefix. Movement-only entries after the companion-zero boundary are not globally distance-sorted. This companion-based sort boundary does not bound the earlier scoring walk or the later compaction walk.

Both compactors traverse until the next tile DWORD is zero, keep records whose score is not 10000000, and copy all three DWORDs when source and destination indices differ. They then write **only the next tile DWORD** to zero. There is no 500 or producer-cap comparison in that walk or final store; the companion/score of the new terminator can remain stale. In particular, a zero first tile does not imply a zero first companion.

The two functions are not otherwise identical: `0x123090` can select the Assassin search and sorts the nonzero-companion prefix; `0x1232E0` has neither behavior. The native search budget passed by `0x123090` is 400000, while `0x1232E0` passes 100000. These are passed budgets, not a proof of complete flood coverage or successful search; the search routines retain their own budget and negative-target-mode rules. Existing descriptions saying the latter is simply the same scorer without sorting omit this budget distinction.

## Geometric attempts to refute full-capacity reachability

The missing bound in a scorer alone does not establish a normal-game 500-record overrun. The producers impose additional limits:

- **Building approach `0xDA020`:** the canonical table at `0x2E8FD8` has ring counts 0, 4, 8, ..., 56 for indices 0..14. Within that ordinary ring-enumerator domain, the function visits its initial ring and later rings only through 13. The largest total for rings 1..13 is 364; starting at a larger ring removes earlier rings, while ring 14 alone has 56 candidates. At most one record is emitted per visited enumerator item. This refutes filling a 500-entry list through that bounded ordinary enumeration. It does not cover corrupt/out-of-domain shape indices.
- **Unit-target approach `0xDBC60`:** provided its generation/queue/stamp scratch remains the flood's own, the depth-10 flood marks each coordinate once. With ordinary valid neighbour geometry, even the conservative square envelope contains at most 21*21 = 441 unique coordinates. Its three output passes are disjoint by Chebyshev distance: exactly 2, optionally exactly 1, then greater than 2. They therefore do not multiply that count. This refutes 500 emitted records from that bounded flood, for example the ordinary non-Assassin path without nested searches replacing its scratch. It is not a universal bound for the Assassin fallback: the existing audit shows that an `0xE2CA0` cache miss can call `0xD9C40` using shared search scratch. That separate nested-state interaction is not resolved here.
- **Wall approach `0xDC3C0`:** its flood has the same conservative 441-coordinate envelope in the depth-10 mode, but each stand tile scans four contact neighbours and can emit more than one pair. The inner loop does not break after its first accepted contact. Consequently 441 nodes is **not** a 441-record bound here. Whether an ordinary reachable wall layout satisfies enough simultaneous admission/contact predicates to fill all 500 records remains open. The smaller depth-3 mode has a tighter node envelope; neither envelope alone proves a normal overflow.

These are static bounds, not frequency estimates. No synthetic malformed record or hypothetical unbounded requested count is needed for the producer/consumer capacity mismatch itself; a full-500 normal-game consequence remains unproven.

## Conditional stale-tail and adjacent-storage contract

If a producer returns at C and the existing tile DWORD at record C is nonzero, the scorer continues into that stale tail. This conclusion follows directly from the missing producer terminator and tile-only reader test, even when C is 50..498 and the accesses remain inside the physical 500-record allocation. A previous larger list can supply such nonzero tail records; no current capacity is communicated to the reader to distinguish them from fresh records. This is a conditional state contract, not a claimed observed gameplay defect.

If all first 500 tile fields are nonzero and the following storage is also nonzero at the reader's stride, scoring/compaction continue outside the approach array. The adjacent direction queue is not an implicit permanent zero sentinel: its count reset does not clear its backing entries, as established in [DIRECTION_FINALIZATION.md](DIRECTION_FINALIZATION.md). This proves the **conditional boundary behavior**, not that one of these ordinary game paths has been shown to create that complete state or crash.

## Dispatcher consumers

Relevant building/wall paths in `0x11E960` call the producers and then a scorer before assigning results to eligible tribe members. The initial result gate reads the first **companion** DWORD at image `0x60C89A8`, while per-member use reads the tile at companion-pointer minus four. It advances that pointer by 12 only when it consumes a nonzero tile. Its outer iteration is bounded by the signed tribe member count and member admission, not by an approach index comparison with 500 or the producer's C. A tile-zero terminator causes the shown remaining members to receive no further tile from that position; it does not retroactively bound the scorer's earlier walk.

This distinction explains why a stale first companion is not evidence of a valid nonempty list, and why the consumer's finite member loop cannot be used as a bounds proof for the scorer. Existing attack case/type admission and native route publication contracts stay in [UNIT_COMMAND_PROBE_SCRATCH.md](UNIT_COMMAND_PROBE_SCRATCH.md). No mod, hook, API or test was changed as part of this audit.

## Wall-geometry bound refined, 2026-12-13

[APPROACH_NESTED_SEARCH.md](APPROACH_NESTED_SEARCH.md#p02-follow-up-constructor-admissible-low-stair-contact-geometry-2026-12-13) adds a native-writer-derived low-stair/floor state satisfying the direction, region and contact predicates. Its analytic count exceeds500 at the producer input-contract level, so there is no general sub500 bound from those rules. This refines the earlier open geometry statement: normal frontend production of that pattern, execution in a real game and downstream physical-boundary/crash behavior remain unproved. It also confirms that a later accepted contact reloads a stand queue DWORD already marked -1. No test or mod change was made.
