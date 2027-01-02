# Direction-byte finalization and reverse-edge propagation [Scope: Vanilla + mod integration]

Static audit, 2026-12-13. Canonical installed `CrusaderDE.dll` SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
matches CURRENT and the selected semantic dataset. Addresses are RVAs, preferred
image base `0x180000000`. Confidence: **confirmed static** for the listed queue,
branch and write contracts. No game, native-function or runtime-hook execution.

## Evidence and bounds

Complete Binary Ninja information, decompilation and disassembly for seven
functions: [capture](../binja/direction-finalize-evidence.json). Independent
canonical PE hashes, complete instruction decoding and selected instruction
listings: [crosscheck](../binja/direction-finalize-crosscheck.json), reproducible
with [its script](../binja/direction_finalize_crosscheck.py). All seven contiguous
body hashes match the selected Ghidra export. Generic names and inferred
decompiler prototypes are not additional ABI guarantees; the register accesses
and writes establish the contracts below.

This closes the `0xE04B0` follow-up left open by
[GROUND_ROUTE_BUILDERS.md](GROUND_ROUTE_BUILDERS.md). It does not repeat every
terrain classification in `0xD86F0`, establish global graph symmetry, identify
the particular historical unreported byte change, or measure cache latency/FPS.
Published machine-analysis generations and historical raw exports are unchanged.

## Queue production and lifetime [Vanilla facts]

For canonical path manager `M` at image `0x60AD660`:

| Storage | Contract |
|---|---|
| `M+0x1CAB4 + i*4` | Signed DWORD packed tile IDs awaiting reverse-edge propagation. |
| `M+0x155F34` | Signed DWORD pending prefix length, not a terminator. |
| Difference between the two offsets | `0x139480` bytes, space for 320,800 DWORDs before the count. |

In its queue-enabled source-class branch, `0xD86F0` removes diagonal candidates
when both adjoining cardinal directions are absent from its output byte and
present in its local rejected-neighbour mask. The four combinations are:

| Rejected cardinal pair | Diagonal bit cleared |
|---|---|
| N / E (`0x01 / 0x04`) | NE `0x02` |
| N / W (`0x01 / 0x40`) | NW `0x80` |
| S / E (`0x10 / 0x04`) | SE `0x08` |
| S / W (`0x10 / 0x40`) | SW `0x20` |

This local mask is **not the source tile's previous direction byte**. For this
branch, the function appends the source tile and increments the count at most
once per invocation, even if several diagonal tests apply. Other source classes
have their separate inline diagonal rules and need not enqueue. This is not a
list of every rebuilt or changed tile. Repeated calls on one tile can append it
again; no cross-call deduplication or capacity check appears in this producer.
Normal full-map rebuilding invokes the producer once per packed tile.

`0xE04B0(M)` walks the counted prefix in order. For each tile `t`, it reads its
signed row from image `0x3AAE2A4 + t*2` and invokes
`0xDE6A0(M, t, row)`. The loop rereads the count at its continuation test.
After the loop it resets the count to zero; a nonpositive entry count is also
reset to zero. It does **not** clear the stored DWORDs or append a zero sentinel.
Stale list bytes beyond the current count therefore carry no membership meaning.
No safety contract for corrupt counts or arbitrary callers is inferred.

## Reverse-edge propagation, 0xDE6A0 [Vanilla facts]

The 244-byte helper uses EDX for the packed source tile and R8D for its row.
It uses the canonical global grids; incoming RCX is not dereferenced as a
private graph. It snapshots the source direction byte `C[t]` from image
`0x51890D0`, then visits all eight neighbours in native direction order.
Neighbour `n = t + offsets[row*8+d]`, with offsets at image `0x405EDB0`.

A neighbour is eligible only when its tile flags have no `0x30` border bits,
and either `(flags[n] & 0x4A5014B1) == 0`, or flag `0x1000` is present and
`0x107160(vegetationManager, n)` accepts its vegetation state. The latter is the
existing nonzero vegetation-index / signed stage >=5 and !=15 exception.

For an eligible neighbour, it sets **or clears** exactly the reverse direction
bit `(d+4)&7` in `C[n]` to agree with the captured bit `d` of `C[t]`. Other bits
of that neighbour byte are preserved. Ineligible neighbours are left unchanged.
The helper does this for cardinal and diagonal directions alike; calling it
only a diagonal postprocessor hides part of its write contract.

There is no height comparison, player/alliance test, path search, PCL rebuild,
RNG advance, tile-report call or recursive propagation in this helper. It does
not directly rewrite the source byte. Processing multiple queued tiles is
ordered: a later entry snapshots the byte then present, including prior writes.
This is one pass, not an iteration to a proven global fixed point. Restricted
neighbours retain their existing bits, so this is not universal graph symmetry.

## Full rebuild and local refresh boundaries [Vanilla facts]

- `0xDAA50` resets the pending count, invokes `0xD86F0` for all 320,800 packed
  tiles, sets image `0x67E6424=1`, and flushes through `0xE04B0` when the count
  is positive. Its return boundary includes the neighbour writes of that flush.
- `0xD90D0` invokes `0xD86F0` on the requested tile and its eight neighbours.
  It does not itself drain the pending prefix. Its EAX-based status should not
  be assumed to be a byte-difference comparison: `0xD86F0`'s machine epilogue
  loads its internal classification value into EAX, not old-byte XOR new-byte.
- `0xE0850` wraps that local refresh and then flushes a positive pending count.
  With an initially empty queue, reverse writes can reach neighbours of the
  refreshed 3x3, hence up to two tile offsets from the original centre. A queue
  already containing other tiles is shared state and is not bounded by that centre.

The direct-reference inventory has 21 callers of `0xE04B0`, including terrain,
construction and removal paths as well as `0xDAA50` and `0xE0850`; their addresses
are retained in the crosscheck. Only three native functions directly call
`0xDE6A0`: `0xE04B0`, reconstruction variant `0xE1110` and `0xE1640`.
The latter two call it during their existing failure repair sequence. This
inventory does not claim exhaustive indirect-call or external-hook discovery.

These are confirmed ways to change direction bytes without executing a new
`0xD90D0` for every changed neighbour. They do not identify which call caused
the old observed `0xF1 -> 0xF5` gate-side change in `pf-iter-10`.

## Current Pathfinding consumers [mod integration]

Source snapshot 2026-12-13; source hashes are in the crosscheck:

- `Pathfinding/src/UnitCommands/Movement/NativeMovementRecovery.cs` observes
  `0xDAA50` **after** the original returns and calls
  `InvalidateMovementSearchData(directionsOnly: true)`. The native contract above
  includes the flush's neighbour writes while still only changing direction
  bytes and scratch/control state, not terrain heights or building/moat records.
- `Pathfinding/src/Engine/TraversalCommandState.cs` resets failure proofs and
  lets a primed direction-byte watcher discover the changed bytes instead of
  forcing an immediate whole-map terrain resweep. This is the existing consumer
  strategy; this audit adds no runtime proof of its latency or command ordering.
- `Pathfinding/src/UnitCommands/Attack/ManualProbeRepairGuards.cs` suppresses
  `0xDE6A0`, `0xC3E50` and `0xE49D0` during its own `nativeManualProbe` scope;
  simulation calls retain the original operations. `NativeMovementRecovery`
  separately suppresses the full `0xDAA50` repair in that same probe scope.
  The new helper closure explains why suppressing/restoring only a selected
  unit or one source byte would not cover these neighbour writes.

These observations describe current source and the native dependencies. They
are not a complete mod review or a recommendation to add another hook.

## 2026-12-31 save/load comparison (FBCB9319)

The save directory at RVA 0x336B20 contains the packed direction layer
at index 35 (tag 3030, 0x51890D0, 320800 bytes) and the component layer
at index 39 (tag 3021, 0x50EC690). Compare the reader call at 0x85496
with 0x85533 -> 0x71670 and 0x71B52 -> 0xDAA50, followed by 0x71B63
-> 0xE49D0. A persisted mask can differ from the rebuilt mask already at
NativeLoaded. The jester call 0x15E2CC -> 0x197050 -> 0xE4FC0 calls
0xDAAC0 at 0xE50B1. Its search uses direction and occupancy bytes and
its path selection uses the current simulation word at 0x856A6D2 and
low bits of the tile noise at 0x485A770.

Observed with AcrossTheStream.map, two PCs, six AI, APIShared 0.127.7,
BugfixesAndQoL 1.0.289, Fixes 1.31.1 and Extender 2.15.2. Control pairs
621/623 without Pathfinding and 622/624 with Pathfinding 0.1.52. In both
623 and 624, all 428 direction bytes differing at NativeLoaded matched
the uninterrupted reference in tag 3030 of each save. The loaded world
had zero outgoing bits on 99 of those tiles carrying logic flag 0x400000.
Replaying only the reference direction differences in the test at this
checkpoint removed the tick-516 jester path difference in both pairs.
With Pathfinding, a new ox route still differed at tick 548. This does
not establish which graph is correct for movement, or that a stale
direction layer is safe to restore on other maps or across map edits.

## Keep doors and early refresh timing (2026-12-31, observed on FBCB9319)

Compared native save flags with the loaded world in pair 624. Of 428
changed direction bytes, 420 retained the same flags and eight went
from 0x8000 to 0x10008000. In 628/629 the latter coordinates belonged
to STRUCT_KEEPDOOR on a cardinal neighbour of each campfire, in all
four orientations. The 99 high centres are a separate case. Refreshing
one can clear the next centre's outgoing byte without refreshing the
far side. Sequential discovery in 628 refreshed only 86 centres.

In pair 635 with APIShared entrance correction, tile 18770 had flags
0x8000 during both ticks. The direction byte changed from 0x83 at 377
to 0x93 at 378. Pathfinding had cached 0x83 before its incremental
observer first sampled that coordinate. A live read returned 0x93.
Pair 636 confirmed the transition at 409/410 and agreement of the cached
and live words by the tick 411 probe after priming the entire watcher.
These timings include mods. No attribution to a specific native writer
or assumption of passability from the land marker alone is implied.
