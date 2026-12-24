# AIV tower and gate construction range [Scope: Vanilla + mod integration]

## Follow-up: copied-entry probe allocation failure [mod integration]

The 2026-10-05 18:51 startup logged a BugfixesAndQoL probe failure at heap address
0x2D00FCCD100: RedBird could not allocate a 65536-byte slab in its nearby window.
The actual EEF90 detour was never attempted. The fix places the full scan buffer
near the real target with NativeMemoryManager.AllocateStub and initializes it
through WriteStub. The process-wide slab is not freed; only the never-published
probe hook is rolled back. Both probe and live hook now allow only Indirect.
No change to the audited native range predicate, ABI, full function hash or
Indirect/10 contract. Installed SHCDESE hash remains DE5B88749C18A257E5F6A6E246F685300BF8DF970969DF1E6EA35C8C95F2A4AF;
RedBird.Core hash EE4B036C486077F7D8898AE054F124EDDE73E6AE1A059E8991C361E2B720D29F.
The allocator's near-target behavior and public write API were read from the
installed assembly. Corrected gameplay acceptance is pending.

## Follow-up: zero mapper records in imported AIVs

High confidence for the same native hash: current managed AIVLoader.SaveData.GetRawData
encodes one-position type-zero frames as [0,offset]. Import 0x55320 tests signed
type < 0 for the counted branch, so zero consumes one offset. 0x53CA0 transforms
that offset; 0x6A190's -1 result is clamped to footprint one before the zero mapper
and frame index overwrite the raster. Rotation 0x56670 preserves the cell value;
0x57080 excludes zero cells from fit checks, and 0x53D00 marks them processed
without emitting a build record. This is a cell clear, not a positionless no-op.
The existing prepared/prebuild execution chain therefore needs no new hook.
Empty legacy [0,0] remains byte-compatible and clears cell zero. Multiple
positions for JSON type zero have no valid counted native representation.
The 18:51 log's snake2, snake7 and snake8-elite Goodwins Workshop warnings were
caused by our encoder/parser rejection and decoder's erroneous <=0 count branch.
See CastlePlanner/UpdateToNewDLL.md for the coordinated repair and regressions.

Audit date: 2026-10-05. Canonical installed native SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
All addresses below are RVAs for this binary (image base `0x180000000`).
Installed SHCDESE SHA-256: `DE5B88749C18A257E5F6A6E246F685300BF8DF970969DF1E6EA35C8C95F2A4AF`.
Local Extender commit `f8d51730fcb54b25af43d3c9348d57db058e077f`, tree
`657af449e1397c58e6c5ec054977d83198b68e66`, match baseline provenance.

## Audited flow and confidence

High confidence for the range contract: current PE dispatch-table reads, direct
Iced disassembly of the installed binary, and baseline caller/callee decompilation
agree. The user subsequently confirmed (2026-10-05) that the castle builds on
500x500 after failing on 400x400. This is a user-observed comparison, not an
instrumented capture of the first rejecting branch.

- Managed AIVLoader.SaveData.GetRawData writes frames in order. Import `0x55320`
  calls `0x53CA0`: serialized `(x,y)` becomes `(x,99-y)` before painting each
  positive-X/Y square. `0x56670` rotates the raster. `0x53D00` prepares frame
  anchors from its first surviving cells; later writes can overwrite earlier cells.
- `0x94350` builds mapper 61 at the prepared Keep anchor with the selected AIV
  orientation. `0x74DA0 -> 0xD0630` publishes the Keep reference coordinate.
  Relative to the 7x7 Keep anchor it is `(3,7)`, `(-1,3)`, `(3,-1)`, `(7,3)`
  for native orientations 0,2,4,6. This is not the raw AIV Keep anchor.
- `0x539B0` processes prepared AIVs through `0x51790`; the alternative `0x52270`
  is the procedural-economy path, not an alternative that bypasses the prepared
  defensive frames. `0x55F50` also reaches `0x51790` for prebuild.
- `0x51790` checks frame status, delays, resources (`0xCC420`), building capacity,
  and AI availability (`0x41230/0x41280/0x41380/0x414A0`). It runs obstruction
  cleanup `0x5CD90`, checks access connectivity `0xC3BF0`, then calls `0x6D580`.
  The cleanup return is not a universal build veto. Neither free construction
  nor prebuild's free flag by itself bypasses placement validation.
- `0x6D580` normally calls `0x77E60`; a prevalidated-state flag is a separate
  bypass. Its rejection field at tile manager +0x204E6FC prevents construction.
  Success dispatches mapper 147/structure 45 to `0x74240`, and mapper 113/
  structure 77 to `0x77230`, which create records and tile state.
- The actual dispatch bytes at `0x79914 + mapper - 51`, followed by the RVA
  table at `0x798F4`, route both mapper 113 and 147 to `0x7833C`.
  This bypasses `0x78334`, which would set a +5 allowance: these towers and
  gates receive **no +5 allowance**. The local was initialized to zero.
- Outside the editor branch, this block checks enemy proximity (`0xEE640`),
  then, with the Skirmish global nonzero, range (`0x6AF00 -> 0xEEF90`) and enemy
  Keep proximity (`0xEE840`). It iterates every footprint cell using `0x69850`.
  `0x619C0` creates those offsets as `0..size-1` in both axes. The mapper size
  table in `0x6A190` gives tower 113 size 6 and gate 147 size 7.
- `0xEEF90` accepts a cell when its maximum absolute axis delta from the own
  stored Keep reference is <= range. Otherwise, a same-team Keep may accept
  that cell at <= integer(range/2). If neither does, it returns 1 and writes
  reason 18. `0x783F1 -> 0x78472 -> 0x7848A` publishes placement failure.
  Subsequent tile/height/occupancy checks can also reject; they do not turn this
  range failure into success. Editor/non-Skirmish paths have different gates.
- Back in `0x51790`, failure sets ordinary defensive frames to status 5 and
  retry delay 16; success sets status 3 and delay 10. The scheduler can revisit
  the failure. Waiting or supplying stone cannot remove a permanent range failure.

Default `0x6AF00` map-size/range pairs: 160/45, 200/50, 300/60, 400/70,
500/80, 600/90, 700/100, 800/100; unknown size falls back to 70.
The Extender replaces this function but reproduces those defaults; its public
KeepProximityOverride and SetKeepProximityRange can change them.

## Baibars file application

Reproduction: workspace `_inspect/BaibarsBuildRangeAudit.ps1`; native hash guarded.
The raster check found all 49 remote gate cells and all 36 cells of each remote
tower still belonging to their original frames. No later frame overwrites them.
The distant targets require range 76 for the gate and 73 for each tower, across
all four native rotations with the matching Keep rotation.

| File | SHA-256 | Gate frame | Tower frames |
| --- | --- | ---: | --- |
| Nimrod1.aivjson | BB78019A77A642843FE369EEE4DE42A23091B87323CDD7F098D2DD53294A8D71 | 77 | 78,79 |
| Nimrodwest.aivjson | 2A86142A92F61A2F1F675C87F5BD1C6777703AF4275CC8D6D9939203B3373CE5 | 96 | 99,117 |
| Nimrodwest2.aivjson | 0B19EE3D9521EE60F797AC73A1C463111DB714CAE5F03ED9E0D0DF9ED380DF7E | 121 | 123,131 |

Thus an ordinary size-400 Skirmish with range 70 and no allied-Keep exception
rejects all three, even on clear terrain. Size 500's range 80 passes this one
condition, but is not a guarantee against terrain, occupancy, resource, enemy
proximity, connectivity, or mod-specific rejection. The reported map/save and
live settings were not supplied, so its exact first rejecting branch is unknown.
The subsequent successful 500x500 comparison supports this distance diagnosis.

### Vanilla layouts and the 100-tile bound

A read-only scan of the 376 CastlePlanner VanillaAIV files (including Community
variants) found a maximum required range of 56 for mapper 113/147, in jewel3.
This subset contained 458 tower and 46 gate placements. Unlike Baibars' 73/76,
these all fit the default 400-map range of 70. This is a geometric comparison,
not a guarantee that every Vanilla castle builds on every terrain or tiny map.

Valid full footprints occupy cells 0..99 on each axis. The 7x7 Keep's anchor
occupies 0..93; its four rotated reference offsets put the reference between
-1 and 100. Therefore max(abs(dx),abs(dy)) is at most 100 for any valid cell.
The inclusive <= comparison accepts that bound. A Euclidean diagonal bound
is unnecessary. ExtraFeatures/tests/KeepBuildRangeTests.cs enumerates all Keep
anchors and four orientations against the raster's extremal corners.

### ExtraFeatures API integration [mod integration]

KeepBuildRange is a host setting, default -1, integer -1..500. Nonpositive
settings release only this feature's override; positive values use the existing
public GameBuildingManagerAPI.KeepProximityOverride. No private game members,
new native patches or changed map-size table are involved. Existing ExtraFeatures
mode restrictions apply. Human and AI construction share this global value.

The installed RedBird ManagedValue<int>.SetValue replaces the current top entry;
it does not push a new override. ClearOverrides on map unload removes entries
above the base only, so a base SetValue can survive unload. The feature must
explicitly release its value on mission end/mode disable and reconcile during
central initialization before native prebuild and after save restoration.
Restore the saved predecessor only when the current value still equals the last
own write. This API has no owner token: an external write of the identical value
cannot be distinguished from our value. Other writers of this setting require
coordination; the inspected Fixes sources do not write it.

Local mod review: ExtraFeatures' defense settings affect enemy proximity and
post-success rebuilding; BugfixesAndQoL's tower-ruin/overbuild policies affect
cleanup. TunnelPlacementDistanceFeature excludes AI players. The canonical
Fixes clone's custom Keep rotation applies to human players. No range override
was found in those feature sources. This does not establish which mods/settings
the reporting player actually used.

## Correction to older cleanup-radius evidence

`0x79C0` RETURNS `abs(dx)+abs(dy)` but also writes dx, dy, min and max to
the supplied four-int buffer. With base `0x1834A9F50`, `0x1834A9F5C` is MAX,
not the return value. Both `0xEEF90` and `0x5CD90` read that max output.
Consequently the native cleanup boundary in `0x5CD90` is Chebyshev <=20,
not Manhattan <=20 as stated in the older AITowerRuinRebuildNativeAnalysis.md.
The independent mod policy BetterAIOverbuildPolicy currently does use Manhattan;
that is a code/native discrepancy requiring a separate scoped review, not a
reason to silently alter the mod during this Lord-file diagnosis.

## AI-only distance experiment and settings-flow review (2026-10-05) [mod integration]

Testmods/AIKeepRangeLimitTest targets the complete EEF90 function, including its
7A3B0 and EE320 callers, not only AIV 51790. Procedural economy construction
52270 also reaches ordinary validation through 6D580. Other caller-owned terrain,
occupancy, enemy proximity and resource checks remain intact. The public player
API IsAIPlayer bounds IDs 1..MAX_PLAYERS (8) and derives AI status from GetAILord.

The audited 317-byte body SHA-256 is
83D062DDDBAFEC9EB33F704FA914609B6761E16DAE351A64F7491319984DF12E.
Installed NativeX64 1.5.0.0 Indirect detours use six patch bytes, displacing two
five-byte saved-register instructions. Resume at EEF9A. Full-function Iced
inspection and current database xrefs show no interior entry. Database xrefs
include calls 7A73A/EE611 and function reference 88F5680; placement call 783EA is
confirmed independently because the callgraph omits part of 77E60. An additional
executable-section rel32 candidate scan found no interior target. The testmod's
UpdateToNewDLL.md records all validation, trampoline and fail-closed contracts.

ExtraFeatures now avoids writes for already effective values and does not claim
a foreign matching override. Its original predecessor survives owned positive
changes. Its existing internal lock only guards bookkeeping. Host/preset/trail
handling remains shared; no private engine lock or new synchronization is added.
The earlier synthetic concurrent ManagedValue stress results establish missing
API thread safety, not a demonstrated failure of the normal pregame settings flow.

Automated backend tests execute the installed NativeX64 detour/trampoline using
the audited prologue and a synthetic continuation. Actual Baibars/testmod,
prebuild, rebuild, economic placement, save/load and multiplayer acceptance remain
pending. The user's successful 500x500 comparison predates both mod changes.
## Integration into BugfixesAndQoL [mod integration]

The AI-only EEF90 feature is now owned by BugfixesAndQoL, setting
RemoveAIKeepRangeLimit (SyncHostOnly, default/reset true), under Fixes?.
Its UpdateToNewDLL.md and tests/AIKeepRange.Tests replace the removed testmod's
runtime documentation and tests. Native identity, complete-function and
Indirect/10 trampoline contracts remain unchanged. The global ExtraFeatures
KeepBuildRange setting is independent. No private engine lock or extra sync.

The former testmod's 2026-10-05 log confirmed installation at 14:09:28,
AI bypass for player 2 at range 70 (14:11:28), human Vanilla forwarding for
player 1 at range 70 (14:12:35), and zero Error/Fatal/classification failures.
Two sessions were singleplayer. The user confirmed successful castle building.
This is prior feature evidence; integrated gameplay, save/load, prebuild/rebuild,
additional AI paths, multiplayer and other global slider values remain pending.

The integrated runtime emits one installation Info and one first-callback Debug
marker; classification errors are reported once and keep the feature disabled
until restart. The old testmod is detected before installation to prevent a
duplicate hook. Its source/installed folders are removed after build verification;
_inspect/AIKeepRangeLimit evidence is retained.
## CastlePlanner lobby practice range audit (2026-10-05) [mod integration]

For native SHA256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2,
CastlePlanner mirrors the prepared raster (55320 last writer, 53D00 first surviving
Y/X cell), KEEP2 facing reference (D0630), and whole-footprint rejection through
51790 -> 6D580 -> 77E60 -> 6AF00 -> EEF90. The 77E60 dispatch gives killing pit,
pitch ditch, drawbridge and dog cage +5; gate and tower variants receive no bonus.
AIV wall/moat constructors are distinct and excluded. Allied half-range truncates.
DLL_RegisterSkirmishUser (86550) records lobby teams; 94350 allocates distinct native
teams for zero-team players. Zero therefore does not imply an alliance.

The existing native hash gate also gates this offline contract. No native hook is
added. Positive SE overrides and the mutable range table are captured on the main
thread. Optional public mod queries preview the next lobby game without writes;
ExtraFeatures previews restoration of an owned value, and BugfixesAndQoL reports
only an installed, healthy, enabled AI bypass. Unknown providers withhold a verdict.
Snapshots include teams and effective policy in the existing generation fingerprint.
Vanilla fit, caches and selection retain their existing inputs. Allied start positions
are taken from possible Vanilla outcomes; unproven Keep survival/human starts remain
possible help rather than guaranteed help. Percent deductions union cell sets.

Automated tests cover all four rotations, exact/over-limit boundaries, complete
footprint rejection, overwritten anchors, odd allied half-range, duplicate deductions,
policy fingerprints and all three Baibars Nimrod variants (70 blocked, 80 clear).
Live lobby host/client refresh and visual acceptance remain game smoke tests.

## Prepared village plans and compound footprints (2026-11-19) [Vanilla facts]

Reference native SHA-256, rechecked against the installed canonical DLL:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Confirmed-static evidence: `0x53D00` preparation, `0x539B0` scheduling,
`0x51790` execution, `0x59730` individual moat work, `0x72E10` compound
barracks construction, and direct PE reads of the component tables below.
This is a geometry/state contract, not new in-game acceptance evidence.

Each live village has its own prepared step buffer. `0x53D00` first imports
and rotates the shared 100x100 working raster, then writes per-village
world map-tile IDs using the village layout origin. Ordinary step payloads
are the final constructor origins: each square extends in positive X/Y
from that origin. Do not rotate or translate these coordinates again.
The shared building/step raster is temporary and does not identify all
players' simultaneously loaded plans.

The village's maximum build-step index is inclusive. Future reservation
must not stop at the currently unlocked step. `0x51790` skips states 0
and 4, retries state 5, and can rebuild a state-3 placement after its
building disappears. Retaining every populated step conservatively also
retains abandoned or inactive sites. In `0x539B0`, selection state zero
uses procedural construction; a nonzero selection uses the prepared plan.

Grouped wall, crenel, second crenel, wooden-wall, pitch-ditch and moat
steps store an ordered-buffer index plus tile count, rather than an
ordinary building anchor. Each resolved position reserves one map tile.
In particular, moat mapper 106 uses individual `0x59730` calls; its general
mapper scale of two must not expand each prepared AIV position to 2x2.
Pitch-ditch mapper 99 is grouped; killing-pit mapper 98 is not.

An ordinary mapper's square scale is insufficient for these six compound
mappers. Add the component squares at the following offsets from the
prepared base origin. Table `0x2D2E90` contains three (X,Y) pairs per native
rotation, at stride 24 bytes; `0x2D2EF0` contains the oil-smelter pair at
stride eight. `0x51790` uses the same offsets for cleanup, and `0x72E10`
creates the actual additional 5x5 barracks/stockade records.

| Native rotation | Three barracks/stockade offsets | Guild offset | Oil-smelter offset |
| --- | --- | --- | --- |
| 0 / South | (5,0), (0,5), (5,5) | (0,5) | (0,4) |
| 2 / East | (0,-5), (5,0), (5,-5) | (5,0) | (4,0) |
| 4 / North | (-5,0), (0,-5), (-5,-5) | (0,-5) | (0,-4) |
| 6 / West | (0,5), (-5,0), (-5,5) | (-5,0) | (-4,0) |

Mappers 79 (Bedouin stockade), 86 (wooden barracks), and 87 (stone barracks)
use a base 5x5 square and all three additional 5x5 squares. Mappers 88
(engineers' guild) and 89 (tunnelers' guild) use the base 5x5 plus only the
second table pair. Mapper 180 (oil smelter) uses a base 4x4 plus the listed
additional 4x4. These directions are native 0/2/4/6, not degrees.

### Public live-plan projection [mod integration]

Source snapshot verified on 2026-11-19: Script Extender
`API/GameAIVManagerAPI.cs` and `Interop/AivSystem.cs`. Village slots 1..8
are live; slot zero is reserved. Resolve the player's current village
through `TryGetVillageSlotByPlayerId` / `TryGetVillageBySlot`, rather than
assuming player ID equals village slot. `GetBuildSteps` exposes the full
1,000-step capacity; bound reads by `MaximumBuildStep + 1`. Use the village
pointer or a ref/span, never copy the complete `AivSystem` by value.
`GetBuildStepMapTiles` resolves ordinary and grouped payloads;
`GetOrderedMapTileBuffer` also follows optional relocated Fixes storage.
Validate grouped ranges against the populated `GetOrderedMapTiles` count.
The public selection enum names states 1/2 `Usable`/`Perfect` and zero
`None`. `BuildingScales` describes the base square; callers reserving
future AIV footprints must also account for the compound offsets above.

## Executor inactive-frame geometry boundary, 27 November 2026 [Vanilla facts]

Canonical DLL SHA-256 was freshly checked as `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. This expands the already documented state0/4 skip above; it is not a new exception inferred from a test. Full semantic records `0x51790`, `0x539B0` and `0x53D00` were read, with the actual executor instruction stream crosschecked using PE-section-aware reads.

- `0x51790` selects the village from the player's native village-slot field, uses village stride `0x6D98` and frame stride `0x0C`, reads mapper WORD at manager-relative record `+0x3A`, and state BYTE at `+0x38`. Restricted mode can return even earlier for non-Hovel mapper. At `0x517FF` it loads state, `0x51805` tests `AL & 0xFB`, and `0x51807` jumps to `0x5181E` when zero. That branch returns zero without modifying the frame or reaching any geometry writer. Exactly states0 and4 satisfy this test; installed SE `AivBuildStepState:byte` names them `Inactive` and `Abandoned`.
- This does not authorize ignoring other states. Pending/unknown2 proceed to ordinary gates; state3 can rebuild after loss of its original building; retry5 can decrement a delay or reach construction. Their later `0x5CD90` cleanup precedes `0xC3BF0` and `0x6D580`, so a failed eventual build is not proof of an empty geometry footprint.
- `0x539B0` starts its prepared-frame search at index1, not at the first active frame. In `0x53D00`, raster mapper61 takes the Keep-anchor branch and marks the raster visited without populating that frame's ordinary prepared record. The final preparation loop sets state0 for mapper0, mapper62 and mapper325..328. Thus a counted AIV can legitimately contain an inactive zero-mapper hole which the executor repeatedly receives and safely skips. A zero payload in such a record is not an ordinary building anchor to decode.
- These claims describe Vanilla's state at the actual executor entry. They do not guarantee that an arbitrary foreign observer which changes native frame storage leaves the later original invocation unchanged.

## Executor cooldown and existing-building returns, 27 November 2026 [Vanilla facts]

On the same canonical hash, `0x51790` rejects restricted-mode attempts before
geometry except for mapper `0x36` (hovel). RetryPending (state 5) with a nonzero
rebuild delay only decrements that delay. Built (state 3) with a nonzero delay
also skips geometry on the ordered wall, moat and pitch branches and on the
single-stair branch for all six mappers `0xB5` through `0xBA`. With zero delay these
branches can still reach writers. The ordinary Built branch reads the anchor's
building-layer slot and compares its structure field to `0xC77C0`'s native
mapper conversion. A match returns before `0x5CD90` cleanup or placement.
The drawbridge preflight `0x7A170` before this comparison writes scratch state.
These outcomes bound geometry observation only. The original call still owns
the retry byte, messages, and other placement state.

### Stair5/6 convergence recheck, 27 November 2026 [Vanilla facts]

The canonical DLL still hashes to `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Its complete2774-byte executor at `0x51790` matches function hash `69731F77776995C9FC452A7A9A41408385B757B461F0E7FAB76E291BE64C3ECF`. The Iced-verified analysis instructions below were independently compared with the actual PE bytes, not only the decompiler's switch reconstruction.

Stair1..4 reach the single-tile branch through the first mapper classification. Stair5/6 take the second classification: `0x51BF5` computes `mapper - 0xB9` (`8D8647FFFFFF`), `0x51BFB` compares it unsigned with1 (`83F801`), and `0x51BFE` jumps below-or-equal to `0x521C8` (`0F86C4050000`). This therefore includes exactly Stair5/6 (`0xB9/0xBA`) at that branch. `0x521C8` compares frame state with Built3; `0x521D0` reads the delay byte, and `0x521D8` jumps on nonzero to `0x51817`. That tail decrements AL, stores only the frame delay at `+0x39` and returns zero at `0x5181E`. It performs no cleanup or geometry write. A zero delay or a state other than Built proceeds through `0x521DE` toward cleanup and the wall/stair constructor, subject to the earlier executor gates. The restricted-mode hovel exception remains earlier and independent. The installed Script Extender enum names were checked directly: `MAPPER_STAIR1..6 =181..186`, `MAPPER_HOVEL =54`.


## Additional executor admission boundaries, 27 November 2026 [Vanilla facts]

Confirmed static scope: canonical native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, complete `0x51790..0x52265` function SHA-256 `69731F77776995C9FC452A7A9A41408385B757B461F0E7FAB76E291BE64C3ECF`. All605 Iced-verified instructions were compared byte-for-byte with the installed PE using its section mappings. The full executor control flow and the semantic bodies of `0xCC420`, `0xB9710`, `0x414A0`, `0x41230`, `0x41380` and `0x41280` were read. These are native boundaries, not new implemented filters or measured invocation frequencies.

- **Built scheduler gate:** after the state5 retry handling, `0x51831` compares state with Built3. For state3, `0x51835` compares signed DWORD at `0x366C210 + playerId * 0x583C + 0x131724` with120. `0x5183E` uses signed `JGE` to continue; otherwise `0x51840` jumps to the zero-return tail `0x5181E`. This precedes every geometry branch and does not depend on the mapper. No stronger semantic name for this counter is needed for the boundary.
- **Manager capacity gate:** `0x5187A` compares signed DWORD at RVA `0x64CCC04` with20; signed `JL` at `0x51881` returns through `0x5181E` before the mapper dispatch or cleanup. Earlier affordability call `0xCC420` may already have executed. Along these executor calls its fourth argument is0; the audited body and its `0xB9710` eligibility predicate do not change this manager counter or geometry. Failed affordability can still update pending-resource deficits and suppress-sell timers. The original executor call must run to preserve these effects; evaluating `0xCC420` as an extra probe would duplicate native side effects.
- **Ordinary Built rebuild cooldown:** after the ordinary anchor comparison fails, `0x51E1F..0x51E4F` checks both DWORDs at `0x366C210 + playerId * 0x583C + 0x1324AC` and `+0x1324B0`. Only when both equal0 and the frame delay byte is nonzero does it decrement that byte and return without cleanup. Either nonzero player flag bypasses this cooldown; a zero delay also proceeds. Consequently, a general Built-plus-delay rule would incorrectly omit real rebuilds. A missing or mismatched anchor alone is not a no-op.
- **Ordered fields are retried in full:** the moat branch initializes its local index to0 at `0x518C5`, pitch at `0x519AA`, and counted wall branches at `0x51AEC`. Each advances from the frame's buffer start through its signed WORD count; no saved progress index authorizes excluding a prefix. Their state3 cooldown can end and the complete field list can be revisited. Existing terrain on one field does not prove that its preliminary cleanup or linked-removal footprint is empty. The local moat success marker does not persist a tail cursor.

### Integration limits of the additional boundaries [mod integration]

The current APIShared broker observes before its AIV observer dispatch and eventual original call. These native-entry predicates do not authorize assuming that an arbitrary lower foreign observer leaves frame storage, player fields or arguments unchanged. The audited local Fixes ordered-buffer patches replace the buffer base and village stride, retaining the loop indices and full field iteration; they provide no tail-slice contract. Ordinary Built frames must retain the missing-anchor rebuild path and complete cleanup envelope. No additional Runtime admission was implemented by this audit, and no frequency or performance benefit was measured. The original call and geometric before/after proof remain required for eligible mutations.

## Stable rebuilding and enclosed footprints, 1 December 2026 [Vanilla facts]

Confirmed static on native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Mapper 65 (`MAPPER_STABLES`) selects jump-table case 13 at `0xC7B98 + (65 - 28)`, returning structure 35 (`STRUCT_STABLES`) from `0xC77C0`. The placement-scale table at `0x6A250 + (65 - 44)` selects case 5, returning side length 6. The default-cost loader `0xC33A0` copies row 35 at `0x2DE240 + 35 * 20`: signed Int32 values (20, 0, 0, 0, 400), in wood/stone/iron/pitch/gold order. `0xCC420` reads the corresponding live row and requires sufficient stock and gold on the normal skirmish path. `0xB9710` provides no stable-specific free construction. Cost overrides can change the live row.

For AIV construction, `0x539B0` scans unlocked frames from index 1 and stops at the first successful frame. `0x51790` uses the ordinary building branch for mapper 65. Restricted passes allow only hovels, the two defensive-response gates in `0x41230` reject stables, and `0x414A0/0x41380/0x41280` impose no further stable-specific quota. Existing structure type 35 at the anchor satisfies a Built frame. With the anchor missing, Built uses the documented counter, cooldown and affordability checks. RetryPending decrements its delay before rechecking affordability and capacity. These early rejections do not set a new RetryPending delay.

After preliminary cleanup (`0x5CD90`), `0xC3BF0` reads the destination anchor and player's keep tile (`0x379AFB0 + playerId * 0x583C`) in the PCL layer. The stable's access-exemption DWORD at `0x2E4FE0 + 35 * 4 = 0x2E506C` is zero in the canonical image. With a nonzero keep PCL and a different destination PCL, the actual route call is `0xE2610(context, playerId, keepPcl, anchorPcl, 0)`. It can bridge different region IDs through eligible portals. If no portal has the destination region as an endpoint, neither search pass can reach it. This construction check is separate from ongoing workplace accessibility checks for existing buildings.

When the access check fails, the executor sets the placement-failure flag without calling `0x6D580`. A later placement failure also uses the failure tail. For mapper 65 that tail writes RetryPending (5) with delay 16. A successful ordinary placement writes Built (3) and delay 10. Consequently, a saved RetryPending delay can establish a prior attempt reaching access or placement, but it does not encode the specific failure or the current gold balance. The AIV path retains the original anchor. The distinct no-AIV path `0x52270` can include stables in its lord-dependent procedural quota and uses a coarse site search for its 6x6 footprint.

### First build and completed-castle startup

On the same native hash, `0x53D00` initializes ordinary populated AIV steps as Pending (1). In `0x51790`, the Built-only anchor comparison and rebuild delay are upstream of the common access call. Pending, RetryPending and Built-with-missing-anchor stables therefore converge at the same `0xC3BF0` call before the constructor. An unreachable anchor can reject the first build just as it rejects a rebuild. The separate procedural planner `0x52270` uses coarse site selection and calls `0x6D580` without that `0xC3BF0` call.

Skirmish startup `0x94350` prepares the chosen plan and places its keep before the optional `0x55F50(AivSystem*, playerId, 100)` pass. That pass visits frames from zero through the inclusive prepared last index with restrictedMode=0 and free=1. The executor's free byte skips `0xCC420` and is forwarded to the constructor to skip payment. It does not guard the ordinary placement-access call. `0xC3BF0` admits a zero keep-region ID or equal source/destination regions directly, and otherwise tests the current portal graph. The start path performs initial PCL setup via `0x71670` before the prebuild loop. The sequential frame loop does not rebuild the region graph after each frame; ordinary placement performs local path updates and marks regions for a later refresh (`0xE3B90` / `0xD95A0`). Thus the result at an individual prebuild frame depends on path data at that instant, and the final castle's connectivity alone does not determine it.

The independent Vanilla sweep of existing AI buildings (`0x57330 -> 0xC8F50 -> 0xC90E0`) also uses the structure exemption table at `0x2E4FE0`. For an otherwise eligible stable (row 35 = zero), accessibility result 0 or 2 can set building state 3 for removal. This is separate from the AIV construction admission, which can fail even under a mod policy that keeps existing inaccessible stables.

### Native type exemptions are shared with unit entrance searches

On this hash the type table at `0x2E4FE0` serves construction access (`0xC3BF0`), the AI building sweep (`0xC8F50`), and the actual entrance search (`0xC90E0`, `0xBB3D0`). Direct PE reads give row 1 (Hovel) and row 26 (Tradepost) value 1, and row 35 (Stables) value 0. The regular fear decorations at rows 62–66 and 91–105 are also value 1. Those are canonical structure rows rather than tooltip or mapper IDs. Constructor `0x6D580` uses its ordinary single-record path `0x75780 -> 0xB47E0` for Inn (22), Healer (23), Well (27) and Stables (35). The allocator clears the new record and these cases do not assign a group in their constructor. The sweep's independent group writer at `0xC901E` can still mark other active records of a nonzero group when one member fails.

## Compound barracks spawn attribution (2026-12-09) [mod integration]

Single-player completed-castle prebuild using native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, APIShared 0.87.4 (`3d5772ac`), Script Extender 2.15.2 and BugfixesAndQoL 1.0.257. The test directly imported the archived `wolf2.aivjson` (packed AIV SHA-256 `5BF000DAE037420ACDD4F188CFAF4976C2456C344A646108ED70A07280424A6B`) and observed the natural native call to `0x51790`.

On Crusades Crossing, keep slot 6 put the Keep at `(210,321)` and the south-facing stone barracks (frame 8, variant 0) at `(197,359)`. Immediately before the call, all 100 footprint tiles were in bounds, empty, at height 8 and free of impassable edges. The Keep and anchor were both in path component 1. The native call returned 1 and produced four positive `OnBuildingSpawn` Posts in the same invocation. All four matched new live building-ID/Global-ID pairs at their origins. The anchor held the sole stone barracks (21/465631). The other three records were the light, heavy and missile paradegrounds (22/465632, 23/465633 and 24/465634). This demonstrates that one call can create several buildings with an unambiguous primary structure. A case with competing primary candidates remains untested.

On Cyclades the same archival frame completed with result 0, zero Posts and zero new records. The original map's primary footprint ranged from height 8 to 130, beyond the barracks placement tolerance of 12. The first failing native gate remains unknown. Establish the native result before evaluating spawn attribution and check the live footprint and path components at the time of the call.

Workspace evidence: Crusades Crossing run `ccfb74083f09`, `.work/t/aiv-barracks-crossing/001/barracks-live/ccfb74083f09/Player.log`, markers `AIV_BARRACKS_SITE`, `AIV_BARRACKS_RETURN` and `AIV_BARRACKS … class=multiple-anchor-unique` at 19:43:09.650–.657. Cyclades run `552f3ce0dd99`, `.work/t/aiv-barracks-observer/001/barracks-live/552f3ce0dd99/LogOutput.log`, markers at 19:24:11.484–.489. The Cyclades site audit is in `.work/a/aiv-barracks-fit/001/BEFUND.md`.
