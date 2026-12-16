# Moat terrain restoration [Scope: Vanilla + mod integration]

Observation: 2026-10-25. Canonical native SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The function names in the database remain candidate symbols; the following particular
machine writes, branches and register contracts are confirmed statically against the
installed image. This is not in-game or multiplayer acceptance.

## Soil and terminal states

The native tile manager is at module `+0x405EDB0`. Its `Logic2Grid` is a byte per
packed tile at manager `+0x9D2500`, separate from logic flags `+0x898400`, height
`+0xD7E5A0`, default height `+0xDCCAC0` and structure IDs `+0xB0BCA0`. The physical
capacity is 320800. `TileType.OasisGrass` is bit `0x10`; the complete original byte
must be retained, rather than inferring grass from neighboring cells or recording
only that bit. Native readers also distinguish foliage, sand, height-edge and stone bits.

`0x639C0(manager, taskIndex)` increments the byte progress of a 16-byte moat record.
Only its completed branch (progress >=4) reaches `0x63A4E`: task state becomes 0x0204,
height becomes zero, planned/pitch flags are cleared, completed moat is set, and
`0x63A9F` explicitly writes soil zero. Task-index callers from all ten audited unit
handlers share this branch. `0x69470(manager, taskIndex)` decrements progress; positive
progress returns without removal. At <=0 it restores height 8, clears completed moat,
invalidates/rebuilds path data and removes the task through `0x61E70`. It never restores
the original soil. A resource-visual update can follow if a building occupies the tile.

`0x6FE90` iterates accepted brush cells. Its moat operation numbers are 0 plan,
1 cancel plan, 2 immediate completed placement, 3 direct removal. Modes 2/3 pass the
soil-zero writer `0x705BF`; mode 2 allocates through `0x59210` afterwards, so a hook
only on task creation would already observe the erased byte. `0x70940` is reached
after the accepted mutation and before the unchanged 3x3 update call. It is also used
by non-moat terrain operations; these represent explicit replacement, not restoration.
Some texture-only paints skip that update block, and require the accepted texture
commit at `0x7082E`. The editor's `0x7AE50` clear operation deliberately replaces soil
with zero/height-edge bits and must invalidate history, including when invoked as
preparation for another paint by `0x6FE90`.

## Bridges and replacement

`0x6D580` validates a building request before iterating its footprint. At `0x6D8DF`,
`RBX=tileManager`, `ESI=packed tile`, `R12D=native building struct type` (drawbridge 0x31).
It deletes prior moat tasks and clears the moat/planned bits before dispatching to
drawbridge creation `0x739C0`. That function writes the bridge occupancy and recreates
tasks with `0x59210`. Therefore capture/preservation has to precede the cleanup, and
the later allocation must not replace the retained origin with the current dirt.
The native bridge mapper selects its underlying moat cells; other footprint cells
also need origins because bridge removal ORs soil bit 2 on non-moat footprint cells.

`0x622D0` may remove a bridge while keeping a completed moat underneath. Its later
soil OR-2 path follows the existing height-restoration block. `0x6240E` is after the
last soil write but before structure occupancy is cleared. Remaining completed moat
retains its origin. `0x6CA30` purges the bridge footprint and its `0x6CADD` block is
after task/flag cleanup. `0xED2E0` area removal reaches `0xEDA8C` after the moat flag
and height writers and before later region/3x3 publication.

Filling a moat under a surviving bridge can finish before the bridge disappears.
Restoring soil at filling completion must retain the bridge's origin until a later
bridge demolition, otherwise the OR-2 writer can again change the restored soil.
An old untracked moat or lowered bridge is not a source of historical information.

Ordinary building preparation invalidates history. `0x5D740` is another accepted
replacement path, and vegetation creation/update `0x108320/0x109930` can clear moat
state after allocating or updating vegetation. Their committed replacement branches
invalidate history rather than repainting the new object.

## Ownership, persistence and evidence [mod integration]

BugfixesAndQoL's private native stubs own only the disjoint soil/capture spans listed
in its `MoatTerrain/NativeDefinition.cs`. ExtraFeatures retains its height hooks;
command-runtime task entry detours remain authoritative. APIShared's terrain broker owns Paint (0x7082E).
BugfixesAndQoL subscribes to its before-write phase, where the released Paint invalidation ran.
Its private Erase invalidation stays at 0x7AFAF, separate from the broker's later Clear notification at 0x7AFF0.
On brush removal, a second visit to a now-unmarked cell still reaches the soil-zero store.
The terrain owner stages that unmarked cell's current soil before the store and restores it
afterward. A tracked first removal uses its stored origin. An untracked moat still follows
Vanilla's first removal.

The map-scoped ushort buffer is mod memory: planned, dug, bridge and transient direct
placement states are distinct. It never occupies spare Vanilla record fields. Only
persistent, still-relevant entries reach schema-1 `BugfixesAndQoL.MoatTerrain` via
APIShared VersionedSaveData, with map/save scope and simulation-relevant comparison.
Disabled loading discards known history. Unknown future records retain APIShared's
opaque preservation rules and cannot activate this mission's restoration.

The real `EngineInterface.SaveSaveGame` holds its private static `threadLock` around
`DLL_SaveSaveGame` (also for map saves). The mod resolves this existing object once by
validated reflection for lifecycle/save coordination; it adds no lock in native tile
paths. Missions arm after managed initialization and retire/reset through APIShared.

Retained evidence: `.work/a/moat-terrain/001` (18 complete instruction streams,
canonical byte comparisons and feature bodies); compiled-site audit and executable
production tests in `BugfixesAndQoL/tests/MoatTerrain.Tests`. The audit resolves
CURRENT.json and the current database manifest, checks whole function bytes,
instruction-aligned spans, incoming interior xrefs and own overlap. Fixtures execute
the production operations/emitter and use the installed RedBird backend on private
memory; external refresh/call destinations are explicit fixture boundaries.
Game visuals, actual farm placement and real multiplayer remain untested.

Release ownership review, 2026-10-27 [mod integration]: the installed RedBird
transaction activates patches during its default Commit and disposes owned hooks
on Dispose. The terrain owner now explicitly prepares without activation, retains
its buffer after save registration or the first attempted Enable, and publishes
readiness only after all installed-span checks. Initialization failures after either
publication boundary keep the feature logically disabled and retain all resources.
This changes no Vanilla bytes, native spans or terrain/persistence semantics above.

## Pitch on a planned moat

Static audit, 2026-11-11, for the same canonical hash. The moat plan admission
at `0x5CA40` and mode 0 of `0x6FE90` accept an otherwise eligible pitch tile.
`0x59210` creates the dig task and the plan path sets `PlannedMoat` while
retaining `PitchTrap`. `0x639C0` removes that pitch only when excavation
reaches progress 4. Immediate completed placement in the editor removes
pitch in `0x6FE90`.

The pitch branch of `0x77E60` accepts `PlannedMoat`. It rejects `IsMoat` via
`0x7B060` with the installed pitch structure's zero permission entry. At
`0x6D8DF`, `0x6D580` tests the two moat bits. The branch calls `0x61ED0` at
`0x6D902` and clears both bits at `0x6D907` before the normal pitch writer
`0x59380` sets `PitchTrap`. This requests removal of the dig task even though the pitch
admission permitted the tile. The continuation at `0x6D912` writes the display
grid, separate from the moat task-index grid.

## Pitch and planned moat graphics

On the same native image, `0x683CA` stores the visible pitch tile graphic
as `0x8C0000 | (variant & 7)`. The tile export at `0x1A2D90` converts the
zero-based variant to frames 1–8. In the matching managed image (`BC8B6A39…`),
`SpriteMapping.setGenericBuildingTileGraphic` loads that frame from
`Enums.GM.GM_PITCH_DITCHES`.

The planned-moat display in `0x41D60` retains the current base terrain graphic
and passes colour code `0x3F` for faint plan display or `0x39` for the moat
tool to `0x1A2D90`, subject to Vanilla's visibility checks. The render record
reaches the managed tile sprite and `floatColour` through `GameMap`.
`gameTile.setTileColour` maps those codes to `TilemapManager.tileColBlueFaint`
and `tileColBlue`, respectively.

## Pitch payment and native brush sizes

Static follow-up, 2026-11-11, same native hash. In `0xC8A90`, the pitch
structure branch returns before generic resource-table debits. Mode 6 returns
without payment; normal phase 0 removes one raw pitch through `0xB7D80`
(goods index 7), phases 1/2 advance without removal, and phase 3 wraps to 0.
The iron, pitch, gold, wood and stone checks in `0xCC420` are admission
thresholds; configured gold/wood/iron/stone thresholds do not become debits
for pitch. On the prepaid pitch-shortage branch, later gold/wood/stone
checks are skipped. Resource changes by other actions still require fresh
admission before each actual placement.

The ordinary moat brush is width 3 (nine unique cells, offsets -1..1 on
both axes); Shift uses width 5 (25 unique cells, offsets -2..2). Counts
13/41 from `0x2D1C38` are attempt counts, not distinct cells: `0x619C0`
fills only width-squared offsets and clears the rest of the 169-entry block,
so extra attempts repeat (0,0). The ordinary pitch brush is one cell;
Shift pitch uses four cells with coordinate offsets 0/+1 in `0x12090`.
These are Vanilla brush facts, independent of a line-placement overlay.
## Chore21 terminal call contract (2026-11-13)

Static follow-up on the same canonical native SHA-256. The unnamed database
symbols remain candidates; these particular parameter flows were confirmed
against the current image and decompiler export. Chore21 at0x111D0 deserializes
ordinary X/Y, brush width, operation and variant. Execution passes0x6FE90 the
native TileManager, executing issuer, **packed tile ID** (X plus native row offset),
ordinary Y, width, operation, variant and byte0. For operation0x40000000, variant0
plans and variant2 creates completed moat. After that call,21 invokes0xE3B90 with
PathContext, max(9,width+3), ordinary X/Y. The helper0x1C0A0 bytes
3BCA0F4FD18BC2C3 implement max; the width1 radius is9.

The preview predicate0x5CA40 uses local native player0x88E3D70 and local pending
preview grid0x5DC7D20. It is not an issuer-independent receive predicate. Terminal
0x6FE90 uses its explicit player for proximity and task ownership. Its allocator
0x59210 stores type1/progress0 for planned moat and type2/progress4 for immediate
completed moat, with the same packed tile, ordinary XY and explicit owner.

### Integration consequences [mod integration]

BFQoL's authenticated whole-line106 handler may call the live0x6FE90 entry and
reproduce21's path invalidation without invoking21 on an incompatible106 body.
The live entry preserves SE BulkMapEditorDetours and the existing MoatTerrain
interior hooks. Planned height acceptance must remain with the live terminal gate:
ExtraFeatures' elevated-human-moat hooks bypass the height gates at0x5CC1E and
0x704CC. A copied unconditional height<13 gate would reject that supported path.
Static contracts and an isolated call-ABI fixture do not claim gameplay or real
multiplayer acceptance.

## View rotation and the land flag on completed moats, 2026-11-19 [Vanilla facts]

Canonical native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The local `DLL_SetMapRotation` export at `0x876D0` queues the requested view
rotation in `0x60AD410`. The update path `0xCDE60 -> 0x7A370 -> 0x6C780`
consumes it and sets the rotated neighbour index at TileManager `+0x204E66C`
to 3, 5, 7 or 1 for rotations 0, 2, 4 or 6. It also dirties the whole map
through `0x5D8A0 -> 0x59A30` before the terrain pass runs.

In the terrain pass `0x7C0A0`, the first flag store at `0x7C1FF` recomputes
`IsLand` (`0x8000`) using height, soil, and moat state. For a completed moat,
the neighbour scan is reached only if the neighbour selected by the rotated
index is also a completed moat. The guard reads that index at `0x7C211` and
tests the neighbour's `IsMoat` at `0x7C224`. In the scan, the height and surface
test at `0x7C30E` can lead to the second flag store at `0x7C320`, clearing
`IsLand`. This is a static native path from local view rotation to a
checksummed map flag. `0x22020` hashes the logic grid and Chore 65 transfers
repairs for that grid.

### Multiplayer capture [mod integration]

In the 23:26 local session of Trail of the Antler, mission 3, the two peers
agreed before and after both wood wall commands, including the immediate
direction masks. At ticks 3012, 3412 and 3812, all 281 differing tiles had
`IsMoat` on both peers and differed exclusively in `IsLand`. The client
readbacks after each repair matched the host payload. The affected tile set,
old values and new values recurred in all three repairs. This matches the
native writer's field and surface. The capture did not record either peer's
rotation at the writing pass or the call that dirtied these tiles again.

### Runtime confirmation in the 23:41 multiplayer session [mod integration]

Both peers initially had view 2 and executed the same wood wall at tick 528.
Host kept view 2. At tick 1356 the client changed to view 0. Inside the original
`0x7C0A0` call, tile 136166 changed from `0x40000000` to `0x40008000`.
The selected neighbour changed from the moat at tile 136904 to the wall at
tile 136906. The sampled moat retained height 72, default height 80, soil
`0x40`, and task 233 owned by AI player 4. This row separates the local-view
selection from any change in wall or moat data at the sampled tile.

The four resyncs at 1412, 1812, 2212 and 3412 flagged only category 6. The
client recorded 281, 256, 299 and 281 changed words, each with XOR `0x8000`.
The first and fourth runs had the same full set of client-before and host
replacement values for the affected words. At tick 1413 and again at 3413,
the next native terrain pass reintroduced the repaired bit on all twelve
observed tiles. With the client back on view 2 at tick 2219, no additional
resync was recorded until it returned to view 0 at tick 3343. Neither of
the original mission archives has planned or completed moat tile flags.
The twelve sampled runtime tasks already belonged to player 4 by tick 2.

## Missing ground side under building ruins, 2026-12-08 [Vanilla facts]

Native `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`,
managed `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`.
A saved ordinary moat at `(453..457,480)` borders destroyed-building
tiles at `(453..457,481)`. Once a camera direction exposes that bank,
`0x7C0A0` computes `ShowHi=8` on both ruined and ordinary bank tiles.
On the dirty land tile, `0x65830` reads StructureWas and MiscDisplay,
selects the ruin family `0x95` at `0x65D3C` and stores its graphic
at `0x65D44`. That branch does not assign PillarGFX. The ground pass
`0x650C0` supplies PillarGFX `0x00090000` on ordinary land when its main
graphic is zero. It skips the ruin tile because the main graphic is
already populated. The map renderer `0x41D60` reads ShowHi and the
pillar graphic separately and serializes the latter through `0x1A2D90`.
A pillar value of zero omits the side from the packet. Managed
`GameMap.processTestMap` uses that separate data for the chevron.

Runtime readback at the same tiles, with the installed modpack and again
with only a standalone observer and no gameplay mods, gave ruined
`(455,481)` ShowHi `8`, GFX `0x0095000F` and pillar `0` in the
exposed directions. Ordinary `(459,481)` gave ShowHi `8` and pillar
`0x00090000`. The two layouts produced the same render inputs after
loading the existing save. This comparison does not reconstruct the
building destruction sequence that originally produced the save.

The observer-only run showed the black strip under the rubble in the
South view. Supplying the ordinary pillar to the five affected cells
and rebuilding the view restored the side. The South and West views
with the production patch exported ordinary side file 9, image 1,
while the main ruin family, height, soil and structure history were
unchanged in the sampled bank. This confirms the presentation failure
and remedy for the saved case.

The same saved bank was also changed in memory using Vanilla's worker
fill terminal `0x69470` and completed brush `0x6FE90`. The moat tile went
from height 0 to 8 and back to 0. Vanilla reproduced the missing pillar
after digging again. The local fix supplied `0x00090000` before and after
that sequence. A real two-player Coop run verified side 9/1 on both
host and client in the South and West views. The Coop run used the same
hook source with the deployed BugfixesAndQoL 1.0.245 and APIShared 0.84
build base. Fresh building destruction in a new match remains unverified.

## Fresh Vanilla FreeBuild reproduction, 2026-12-08 [Vanilla facts]

A new game on the shipped map A Mightier Oasis had a Human hovel at
(456,394) and a completed Human moat at Y393. The observer used the
native constructor, completed moat brush and building damage path.
Destroying the hovel at an existing moat produced real rubble but
left its existing PillarGFX 0x0009000A in use. The same side remained
visible when a second fresh game destroyed the hovel first and then
dug, filled and re-dug a moat along its rubble.

A scratch save from the second game reproduced the black strip after
Vanilla reloaded it. StructureWas was 0x01 for the destroyed hovel,
main GFX stayed in the ruin family 0x95 and ShowHi was 8, but the
derived PillarGFX was zero. The neighbouring unruined control had
the same side height and PillarGFX 0x00090000. Vanilla's save section
table at 0x336B20 omits the pillar layer. Load initialization at
0x8C9E clears it before graphics are derived. The test did not
require any gameplay mods to create the state or reproduce the
missing side on reload.

## Brush removal and task lookup [Vanilla facts]

Static instruction audit on 2026-12-14 for the SHA-256 above. The plan-cancel
branch (`0x70571`) and completed brush removal (`0x70624`) call `0x61ED0`.
That wrapper adds the native row offset to X and jumps directly to `0x61E70`
with the resulting packed tile ID. The callee interprets the argument as a
task slot, rejects values above 63999, and tests the slot's owner byte. For
an occupied slot it clears the lookup at the record's tile (`0x61EAC`),
zeroes the 16-byte record and decrements the active count (`0x61EC0`).
Unless the packed ID happens to equal the task slot, this call can leave the
removed tile's task in place or clear a different slot. Brush removal still
clears the tile's moat flags. On subsequent placement `0x59210` reads the
lookup via `0x69560` (`0x59272`) and returns a nonzero index without checking
the referenced record when the overwrite-owner byte is zero.
