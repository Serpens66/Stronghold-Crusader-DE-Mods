# Bulldozer query and typed removal [Scope: Vanilla + mod integration]

Static audit dated 2026-11-11, canonical native SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Internal function labels remain candidate names; the specific branches and fields
below were checked in the matching export and canonical machine code. No game
acceptance is claimed. Managed members were checked against the installed genuine
`Assembly-CSharp.dll`, not a publicized reference.

## Input and native permission

`EditorDirector.preDLLCallActions` calls `EngineInterface.DeleteBuilding` for
primary states 1/2, not release 3. The wrapper locks the engine monitor and enters
`DLL_MapAction` 0x85BD0 with delete mapper 39. Dispatch 0x8AAF0 reaches 0x90830.
Default mouse state zero does not enqueue removal. The dispatcher consumes
cursor-derived fields as well as coordinates: arbitrary-coordinate wrapper loops
are not a complete targeting contract.

Permission 0x79B90 takes `(tileManager, actor, tileX, tileY)`. Its full writer set
is the seven tile-manager dwords 204E6FC/704/720/76C/770/774/7F8, cursor state
within RVA 3A11DC0's first 80 hexadecimal bytes, and eight neighbor integers at
8DDCA0..8DDCBC. Callees are read-only proximity scan EE640, moat lookup 69560,
and neighbor scratch builder 64F80. Flattened selector 204E694 is an input.
Moat eligibility admits teammates; exact ownership is a separate consumer rule.
The ordinary cursor builder 459D0 can emit a hover event through 109EF0 and is
not a side-effect-free replacement for explicit permission input preparation.

## Flattened landscape and the rendered footprint

On the same native hash and managed assembly `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`,
bulldozer action 6 uses the usual height-aware `GameMap.CalcMapTileFromMousePos`
in either view. The mode arrives at `DLL_RunTick` (`0x86680`); `0x72720`
updates the native selector and requests a render refresh on change. The
flattened tile branch in `0x41D60` chooses the flat art and sets the base height
to 8 with zero height effect. `0x1A2D90` exports base height minus effect in
row 5 of the ground record. `GameMap.processTestMap` divides this signed value
by 32 and `gameTile.GetTileData` uses it as the ground tile's world-Y translation.
The mouse resolver can still use other sprite and height fields; its probe hull
is a point-targeting envelope rather than the drawn ground footprint.

## Ordinary typed execution

Chore 29 at 12400 reads signed 16-bit building/pitch slot, refund byte and global
identity. A positive slot with matching identity refunds through C4480 and marks
through C4290. Parent refund tests the LOW 16 bits of raw slot +2E4 (typed +288),
not the entire dword. Gate types GATE_MAIN/INNER search at most two attached
drawbridges through B9330, refund/mark them, then process the parent. C4290 also
marks compound-linked records; later C60F0 -> B8310 performs terminal cleanup.
Negative slot with matching pitch identity removes via 62EB0 without refund.

Chore 41 at 13750 reads a tile and signed refund byte. Normal wall removal refunds
via C4480 then calls 63700. Canonical branch 13880 is `7F 11`: height minus default
height <=60 halves the producer's 50 percent refund. Fixes' recognized `EB 11`
skips this halving. This parent-handler policy is outside the reusable helpers.

**Dug-moat sentinel -1 removes in one operation.** At 1383D the byte write targets
`tileManager + taskIndex*16 + 1F3EE3D`, task progress +D, not work type +E.
Progress is zeroed BEFORE 69470 decrements/tests it. Terminal removal clears moat,
restores height, frees lookup/task through 61E70, and the handler clears tile
MiscDisplay bit 400. An earlier provisional four-step interpretation was disproved
by the full instruction sequence and must not be reused.

Un-dug PlannedMoat is a separate selector and Chore 21 cancellation route. Its
full cancellation contract is not established by this audit.

## Testmod integration [mod integration]

AreaDemolitionTest supplies typed targets under the engine monitor and restores
all cursor, flattened, actor and neighbor scratch it changes. It calls existing
live helper entries; no additional native detour or native reader substitution is
needed. Exact target ownership and all affected linked children are revalidated.
Query and helper bindings, ABI, native hashes and reference/fallback behavior are
documented in `Testmods/AreaDemolitionTest/UpdateToNewDLL.md` from the workspace root.

Large selections use authenticated APIShared batches rather than one queued native
29/41 per target. Local queue space alone is not a proof of remote queue capacity:
both local 23990 and receive 23F10 use slot finder 20950, which returns an active
slot if all 500 are busy. The testmod bounds its own outstanding batches with
all-simulator acknowledgements and never recursively enqueues per-target commands.
This does not guarantee that unrelated game/mod traffic cannot exhaust the queue.

Private-memory tests cover scratch restoration, layouts, refund policy and the
ordered one-step moat writes; they do not establish optical or real multiplayer
acceptance. Ingame acceptance was explicitly deferred by the user on 2026-11-11.

## Follow-up on occupied ordinary walls, 2026-11-21

The installed native hash still matched the SHA-256 above. The ordinary click
dispatcher at `0x90830` returns before querying if the native pause DWORD at
`0x366A0F8` is nonzero. At `0x79F84` the structure-free wall branch has already
validated ownership. It sets the wall selector and checks the pending-removal
bit before reaching the common wall/moat occupancy check at `0x7A047`.
The occupied-wall execution guard at `0x63749` is separate: Chore 41 has already
issued the refund, and the wall helper has already cleared its pending bit.
The successful wall path resets the tile's height and refreshes its topology.
The unit update at `0x182B00` calls the ordinary height normalizer `0x19B260`
and then the standing-height updater on the stationary path.

The wall removal entry has three native callers. Chore 41 supplies the
decoded actor, while map cleanup through `0x62460` and the terrain brush
through `0x62AB0` pass zero. The actor in EDX is still available at
`0x63735`. The LEA there replaces EDX before the occupancy guard, so that
guard itself can no longer identify the actor through EDX.

### Occupied-wall demolition [mod integration]

On 2026-11-21 the prototype and the BugfixesAndQoL integration passed the
single-click occupied-wall tests with and without Fixes 1.31.0. Stationary
units stayed on the tile and adjusted to the ground height. Moving units
continued their orders. Apple farmers completed deliveries on both the
outbound and loaded return routes after the wall was removed. The chicken
initially stayed on the tile. Both it and the intact-wall control chicken
were removed later in the observation window.

With the production option disabled, the occupied wall remained and the
empty control wall was removed with a refund. With the option enabled, a
separate area-demolition run removed the occupied wall once, issued the
refund and preserved the unit position and health.

See [the BugfixesAndQoL native contract](../../../../../BugfixesAndQoL/UpdateToNewDLL.md#occupied-wall-demolition).

## Pending single demolition overlaps a synchronized batch

On the same native hash, `0x90C60..0x90C75` sets the wall tile's
MiscDisplay bit `0x0400` at tile-manager `+0xF05F40` on the issuing peer
before enqueueing Chore 41. The dug-moat input branch also sets the bit.
The wall branch of `0x79B90` tests that bit at `0x79F8A` and sets the
query-blocked result at `0x79F98` before the occupancy check. The dug-moat
branch has the corresponding pending test. Wall execution clears the same
bit at `0x63741`. Native Chore 41 refunds before that helper, including
the recorded overlap where the preceding operation had already cleared the wall.

### Multiplayer capture of 2026-12-08 [mod integration]

In the loaded Coop Trail, the initiating client submitted a single click at
`(433,504)` immediately before an earlier Chore 106 batch executed at
tick 213156. MiscDisplay was `0x2810` on the host and `0x2C10` on the
client. The host removed that wall, while the client's eligibility query
rejected it. The batch consumed five simulation random values on the host and
four on the client. The first regular mismatching checkpoint was 213200.

## Decoration priority and deletion identity [Vanilla facts]

FBCB9319, confirmed static. 0x90830 calls 0x7A340 before 0x79B90.
0x7A35B and 0x628DB call 0xDF9D0 with depth limit 4 and execution
flags 0 and 1 respectively. The initial depth is one. Admission is an
actor/type 10..15 search over fly chains in the neighborhood. Chore 97
(0x19630) transfers two 16-bit coordinates. The execution search uses the
decoded actor. Once reached, 0x9F410 checks display bit 0x1000 and marks
active type 10..15 objects on the matched tile without a second owner check.
An empty fly head on the requested tile is not a negative neighborhood test.
0x8AAF0 rewrites the input tile and 0x3A11E28 but does not derive all
selectors, notably 0x3A11E04, 0x3A11E0C or 0x3A11E1C, from those coordinates.
