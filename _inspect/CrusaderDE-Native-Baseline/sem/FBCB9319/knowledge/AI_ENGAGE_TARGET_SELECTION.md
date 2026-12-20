# Engage Units and siege target selection [Scope: Vanilla]

## Identity and scope

Installed native DLL SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
All addresses are RVAs. Findings dated 30 November 2026. This is static
evidence from the matching semantic and installed-DLL disassembly records.
The separate Castle & CPU Lord Editor's `PnlEditLordViewModel` binds
`SelectedEngageTroopType` and `EngageTroopLimit` to `siege_shock_troop`
and `siege_shock_amount`. The group occupies AI storage slot 189, distinct
from unit role 18 and the natural group-action code 0x3FB.

## Phase 4 and 5

- Scheduler 0x57330 -> 0x2AE40 -> 0x3C2E0. The siege controller calls
  0x3CDC0 on every phase-4 consideration and for the periodic phase-5
  strategic dispatch after the task rebuild, subject to its own
  admission and phase checks. 0x3CDC0 checks AIC, nonzero tribe ID, matching
  storage Global-ID and nonzero leader, sets the tribe stance and calls
  0x122B40 with 0x3FB.
- Per eligible member the 0x3FB branch of 0x122B40 reaches CALL 0x111AF0 at
  0x122DF3. Return zero goes via 0x122F4F/0x122F51 to 0x12304E, the next
  group member. It does not call a wall or building selector there.
  0x111AF0 reads the bounded shared task table written by 0x10DF60. It
  considers unreserved rows, ranks by the max-coordinate distance stored
  by 0x79C0, and reserves the first strictly best row.
- The per-unit retarget routine 0x122800, entered by unit FSMs with their
  stored action, calls the same selector at 0x122909. If that fails its
  branch at 0x122947 calls 0x111620. This selects from the per-attacker
  wall table (count 0x2EA70E4, records 0x2EA70EC, attacker stride 0x177BC).
  The 0x10DF60 writer checks the wall tile flags, siege target identity,
  height and the planned approach region. Ordinary building rows have
  separate producers/consumers. 0x111620 scores free rows as max-coordinate
  distance plus eight times the row cost, both signed values, with strict
  improvement from 1000 and a separate row cost ceiling.
- A successful wall selector changes the unit action to 0x3F2, and only
  changes the tribe action if the same unit is the leader (0x122964..0x122993).
  Selection writes a reservation before the route. The group-dispatch
  success path can mark a unit for deletion on a failed route
  (0x122FFC -> result zero). The per-unit retarget path ignores its native
  path-call return, so successful retarget return alone does not prove
  movement. 0x196280 can clear/replace route state before failure, and
  0x19B1B0 can repair coordinates and occupancy if the unit started incoherent.

## Phase 6

- The relevant call is 0x3C2E0 -> 0x3B450 -> 0x30E90 for eligible non-Lord
  group orders. 0x3B450's slot ordering and live leader determine whether
  the same SiegeShock group instead receives a move toward the victim Lord.
- 0x30E90 admits matching stored building ID/Global-ID with zero fire
  counter before selection. It does not inspect an attack-point or route
  result at that return. Fresh choice uses one native selector on the
  attacker's current siege victim. 0x2C620 uses the three priority tables.
  Its inner bound is the best rank itself, exclusive, at 0x2C6D7..0x2C6E0.
  The first equal-rank building remains the winner. 0x2C710 uses Manhattan
  distance returned by 0x79C0 plus twice the type rank and strict improvement
  from the initial score. 0x2C710 takes one random-generator step, while
  0x2C620 does not. Neither selector tests the group's final melee point.
- 0x30FB5 calls 0x199C00 with the group, command 9, building ID and building
  Global-ID. The latter writes Chore 36 state and calls 0x23990. The
  building identity is cached by 0x30E90 at 0x30FC1/0x30FD7 after that call.
  The executed Chore handler 0x12BF0 calls 0x199C70 -> 0x11E960.
  0x23990 normally schedules the command but also has an immediate local
  execution branch. Chore 36 and command 9 do not uniquely identify this
  producer. Player Attack Here can use the same path.
- The attack-point consumer call at 0x11FFA7 runs 0x123090, then branches
  on the first **building** field at 0x11FFAC. The filter may clear only
  the first approach field when compacting every candidate away. Therefore
  an empty approach prefix with a nonzero first building field is not
  evidence that this branch rejected the command. The native unit-type
  switch can include independent dispatch, such as type 0x3B's approach
  helper, after passing this gate.

See also [military admission](AI_MILITARY_ADMISSION.md#active-siege-controller-handoff-evidence)
and [raid target selection](RAID_RETARGET.md).

## Live Chore provenance and non-melee control

On 30 November 2026, a read-only observation of a separate test copy of
`test_stresstest5.sav` matched the Phase-6 selector's cache write to the
actual scheduled order. AI player 4, siege attempt 3, victim player 3,
group 4384/1566415. Tick 121908 logged 0x30E90's building 1639/1394150
with native Chore 36 sender 1, command 100000002, scheduled tick 121908.
The executed original had the same Chore identity and target. Its result
was 1. The building stayed cached, unburned and at health 99 through tick
125455 in the passive baseline. The later shared observer reported Unknown.

The group consisted entirely of Arabian Grenadiers. For Extender unit
type 76, the command-9 native type table at 0x121FD0 (index 76 minus 5)
and dispatch table 0x121FB0 resolve to 0x11FD47. This branch is shared
with ranged units and does not increment the melee counter. A group
consisting entirely of these units bypasses the observed melee consumer
through the zero-count gate at 0x11FF2F/0x11FF32. The observed wait in
this run does not validate a failed melee approach or an alternative
target for that mechanism.

## Live positive controls

In a second copy of the same save, three already-living swordsmen from
the same owner and path component took the places of the Grenadiers in
group 4384/1566415. With the terrain unchanged, the same producer, group,
target and Chore identity yielded AttackPoint at tick 121908. This is a
positive control for reading a completed melee search on the executed
original.

In a separate copy of `Kratersee-1.sav`, AI player 4 in phase 5 issued
the strategic action for group 4432/8117631 against player 3. The task
builder supplied 728 unit rows and 51 wall rows and six macemen received
successful routes toward enemy units. This run does not reach the
missing-unit branch.

In a third copy, 198 native wall cells separated the original farm from
the three swordsmen. Fixture-only build-range and enemy-unit distance
overrides were restored before simulation resumed. The new path component
generation confirmed separation and retained at least one same-type
candidate with an outside stand. The next natural phase-6 producer chose
1809/1381538 instead of 1639/1394150, and the matched order produced
AttackPoint for the selected target. This run does not exercise the
case where the cached target is unreachable. The native selectors listed above have no direct
reachability check, so this changed choice cannot be attributed to such a
check.

A later replay delayed wall placement until tick 121904 and forced the
native path-component rebuild under the game monitor. Building
1639/1394150 was present in the victim's candidate list at the end of
setup. The read-only producer trace showed it absent from that list at
tick 121908, before the selected 0x2C710 routine ran with priority
selector 5. The matched order again yielded AttackPoint for
1809/1381538. This establishes the list change before selection. It does
not identify the update that omitted the first farm.

With the same closure placed at tick 121907, the next natural producer
at tick 121908 still saw 1639 in the victim's list and chose it. The
matched delayed Chore 36 yielded NoAttackPoint on the same group and
target. The original returned 1 and retained that farm in the group
cache. At tick 121967 the same farm was alive, health 99, with no fire.
The swordsmen had no target attack tile and had continued along old
destinations. At tick 122108 the native phase-6 producer for the same
group and siege attempt chose 1809/1381538. That Chore yielded
AttackPoint and all three members received successful native move
returns. This reproduces a failed melee search and a subsequent natural
reselection after 200 ticks. The same run does not show prolonged idle.

A repeat with transition tracing established the cause of the observed
replacement. The old target remained in the group cache throughout.
The farm was alive at health 99 with fire counter 0 after the failed
search. At tick 122105 it entered MarkedForDeletion, still at health 99
and with no fire. At tick 122106 the old building slot had been cleared.
The tick-122108 producer still entered with the stale cache identity,
which could no longer pass the building Global-ID check. It selected
the alternative in the same group and siege attempt. The live trace
therefore covers an unsuccessful search and retention of a living
failed target until its deletion. It does not establish recovery at the
next producer pass while the target is still alive.

## Live persistent-target control

A further fixture kept a small player-3 gate in the farm enclosure
so its owner retained path access. The live component query confirmed
that player 3 could cross from region 2 to 133, player 4 could not,
and the attacker still had a candidate with a reachable stand.
At tick 121908 the exact natural Chore 100000002 for target
1639/1394150 yielded NoAttackPoint. At tick 122108 the same native
producer ran for the same SiegeShock group 4384/1566415 and siege
attempt 3. The target remained alive at health 99, had no fire and
still appeared in the victim's native list. The cached building
passed the identity/fire check and the producer did not enqueue
another Chore. This is a live reproduction of the cached-target
failure on a later native selection pass.

## Live phase-4/5 wall-target control, 30 November 2026

The test creates a fresh fixed Spectator Skirmish on `4spielerkarte.map` with
two passive custom opponents. AI 1 uses a test copy of DoNothing with a
SiegeShock swordsman assignment and a five-troop native siege trigger. The
existing Spectator admission scope supplies six ordinary swordsmen. AI 2
stays alive behind a perimeter of 90 existing native wall tiles. Its interior
and the attacker's outside approach have separate positive path components.

The negative control produced a native group dispatch in phase 4 and repeated
dispatches in phase 5. At tick 4802, after all six swordsmen had settled at the
rally point, the exact call at `0x122DF3` to `0x111AF0` returned zero for
every admitted member. The completed task rebuild belongs to attacker 1 and
victim 2. Its global unit table is empty and its per-attacker wall table has
70 free entries with an approach tile in the outside component. The original
group move left all six former destinations intact. No new wall route or wall
damage occurred in that selection pass.

The positive control added a single live enemy pikeman outside the ring before
the corresponding dispatch. The same producer wrote four rows for that one
objective. Four exact `0x111AF0` results identified the enemy and each
corresponding move returned 1. Available stands are distinct rows, so one
enemy can fill multiple members' reservations. Later members can still miss
after the rows are reserved. The fixture exercised the exact selection path in
phase 5. Earlier phase-4 calls were still moving the group toward the rally
point and do not constitute a phase-4 selector result.

## Siege-tower and ram targets, 2026-12-20 [Vanilla facts + mod integration]

Static audit (capstone, semantic export, hash FBCB9319), no live probes. *(confirmed static unless noted)*
- **Producer:** the tower/ram block of `0x10DF60(taskManager 0x2E76F10, attacker p, victim v)` (`0x10E9CD..0x10EC3B`) fills one table per attacker: count `int32 0x2EBAA00 + p*0x177BC`, rows `0x2EBAA08 + p*0x177BC + i*16` = {wall tile, approach tile, cost, reserving unit}, statistic `0x2EBA9FC + p*0x177BC`, capacity 1000. A wall tile qualifies with `flags & 0x300`, not `flags & 2`, no building, owner+1 == v, distance raster `int16 0x5759230 + (v*0x4E520 + t)*2` > 0, wall height - ground height > 0x14; then **only the four axis sides d = 0, 2, 4, 6** are tried: ring neighbours d, d+1, d-1 reachable from the camp region `int32 0x2E97D10` through `0xE2610(0x60AD660, p, camp, pcl, 0)`, plan bit `0x53AD4B0[t] & 0x20` clear, not listed by `0x10DD90` (list `0x2E93E8C`, count `0x2E97D0C`), approach neighbour d without `0x10000100` and within +-16 height. A hit writes the row and calls `0xE7530(0x60AD660, 4, x, y)`, which marks plan bit 0x20 within 3 steps (row spacing).
- **Consequence for diagonal walls:** a tile inside a diagonal wall line has its line neighbours on opposite ring corners, so every axis side triple contains an unreachable wall tile and Vanilla never produces a tower row there.
- **Afterwards:** `0x115B10` writes costs (0 when the victim distance <= 5, else 9999), `0x112450` the free count `0x2EBAA04 + p*0x177BC`. Dispatch `0x3FE50` sends towers (type 58) with a group to `0x122B40(group, 0x414)` (rams 0x413, same rows); consumer `0x111F20` picks the free row with the smallest max-distance score; `0x122B40` calls `0x181E30` at `0x122E90` and moves the tower to the returned dock. The AI path leaves `+0xA00/+0xA10` at 0, so `0x15ECE0` deploys where the tower arrives.
- **Mod integration (Pathfinding, with `EnableDiagonalSiegeTowerDocking`):** an APIShared `AiGlobalTaskEvents.TryRegisterAdjustment` after `0x10DF60` appends rows for diagonal wall tiles with the predicates above on the two diagonal sides (odd d, triple d-1/d/d+1), approach = the side's axis neighbour (rams stand orthogonally next to the wall) and only when the docking policy finds a dock from the camp region. In game an AI lord (towers only) produced 9-11 such rows and docked a tower diagonally at a closed diamond of diagonal walls. *(observed, run `.work/a/diag-tower/005`)*
