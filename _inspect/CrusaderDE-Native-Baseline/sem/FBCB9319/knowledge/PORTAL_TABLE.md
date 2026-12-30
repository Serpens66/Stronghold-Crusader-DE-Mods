# Portal table in the path manager: id bound, allocation and per-tick refresh [Scope: Vanilla]

Audit observation: 2026-11-16. Native canonical installed DLL SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. RVAs are evidence
for this image only. Evidence: semantic-database pseudocode of `0xF4540`, `0xD8510`,
`0x1950B0` and `0xDE090`; capstone disassembly of the installed PE for the type
handlers, the jump table, `0x71895`, `0x74080`/`0x74240` and the call order in `0xCDE60`;
a linear `.text` sweep for stores to the table header. No hook contract is defined here.

## Layout (confirmed)

Base `0x60AD660` (path manager), viewed as `int*`. Entry `id` (1..199) starts at byte
`id * 0x204`; int indices below are relative to the base.

| Byte offset in entry | Int index | Meaning |
|---|---|---|
| `+0x2024` | `id*0x81 + 0x809` | state, 0 = free slot |
| `+0x2028` | `+0x80A` | type (jump-table index) |
| `+0x202C` | `+0x80B` | serial, global counter at allocation |
| `+0x2030` | `+0x80C` | building id (0 for unit-based entries) |
| `+0x2034` | `+0x80D` | unit id (unit-based entries) |
| `+0x2038` | `+0x80E` | identity snapshot of the building or unit |
| `+0x203C` | `+0x80F` | enabled |
| `+0x2058`, `+0x205C` | `+0x816`, `+0x817` | region (PCL) at the two access tiles |
| `+0x2208` | `+0x882` | owner player |
| `+0x220C` | `+0x883` | region (PCL) at the centre tile |

The header int `[0]` is **not an entry count**. It is the highest used id + 1, or 0 when
no entry is used.

## Writers

- `0xF4540` (confirmed): the only per-tick writer of `[0]`. It sets `[0] = 0`, then for
  each id 1..199 with state != 0 sets `[0] = id + 1`, runs the type handler from the
  table at `0x3125D0` and `0xF4760`, and wipes the entry with `0xDE090` when the handler
  cleared the state. `[0]` is written before the handler runs, so a slot freed in this
  pass still counts until the next pass.
- `0x71895` in the start/load normalization `0x71670` (confirmed): `[0] = 200`; the same
  function calls `0xF4540` at `0x71B7B`, which shrinks `[0]` again.
- `0xD8510` (confirmed): allocates the **first free** slot 1..199 (returns 0 when full).
  It writes state 1, type, serial, building or unit, enabled 0 and the identity/owner
  snapshot. It writes neither `[0]` nor the region fields.
  - `0x74080` and `0x74240` call it for gatehouses (types 4 and 3; confirmed 2026-11-17: type 3
    is the large 7x7 gatehouse, type 4 the small 5x5 one, see the endpoint section). Both are reached
    from building placement `0x6D580`, synchronously at placement time.
  - `0x1950B0` (from `0x14A3F0`) calls it with type 1, building 0 and a unit id. This is
    the unit-based entry; it is almost certainly the siege ladder (probable).
- Type handlers from `0x3125D0` (confirmed): type 1 `0xD7D50`, type 3 `0xD7E90`, type 4
  `0xD8040`, type 5 `0xD81F0`; the other slots point to `ret` stubs. The gatehouse
  handlers rewrite owner, enabled, endpoints and all three region fields every pass, write
  the entry id back into the building (`0x64CCEDE`), and clear the state when the identity
  snapshot no longer matches the building record (`0x64CCCE4`). The ladder handler clears
  the state when the unit identity or state no longer matches.
- `0xDE090` (confirmed): clears one whole 0x204-byte entry. Its callers besides `0xF4540`
  (load migration `0xE32F0`, construction `0xE62F0`, failed allocations in `0xD8510`) come
  from the xref list and were not re-read individually.
- Region rebuild `0xE49D0` does not touch entries; renumbered regions reach them only
  through the next `0xF4540` pass.

## Timing and consequences

- `0xCDE60` (game tick from `DLL_RunTick` `0x86680`) calls the conditional region
  rebuild `0xE49D0` at `0xCE0BD` and then `0xF4540` at `0xCE1A8`, once per simulation tick
  (confirmed). AI and unit updates follow in the same function.
- A new gatehouse or ladder entry exists immediately after placement; `[0]` and the region
  fields reflect it after the next `0xF4540` pass.
- Destroyed or replaced gates are not freed explicitly: the handler notices the identity
  mismatch in the next pass, the entry is wiped, and `[0]` drops one pass later and only
  if it was the top slot.
- Live entries are never renumbered or compacted, but freed slots are reused, so an id
  can denote a different building later (serial or building + identity distinguish them).
- `[0]` changes only when the top slot changes; slots below it can be allocated, freed or
  reused without any change of `[0]`. Walls, terrain and region rebuilds never change `[0]`.
- The macro region query `0xE2610` reads the same range (ids 1..`[0]`-1) and fields
  `0x809`, `0x80A`, `0x80C`, `0x80F`, `0x882` plus the gate open/captured short at
  `0x64CCED2 + building * 0x32C`.

## Open points

- Answered 2026-11-17: `0x64CCCE4` is building `+0x134` (GlobalId); `0xD8040` compares it with
  portal `+0x2038` and clears the state on mismatch. Still open: when demolition changes it.
- Answered 2026-12-10: the stock portal table has its own save descriptor. See below for the
  archived range and the separate geometry sections.
- Whether a player chore placing a gatehouse runs before or after `0xF4540` in the same
  tick (probable before; chore dispatch inside `0xCDE60` was not confirmed).
- Creators of types 5 and 7 were not found in this image (their handlers exist).

## Save descriptors (2026-12-10)

In the canonical `FBCB9319…` PE, the 24-byte descriptor at RVA `0x3371E0` references the
portal table at RVA `0x60AF684` with archive ID `1031` and decoded length
`0x19320` (200 records of `0x204` bytes). Separate save descriptors cover tile flags with
the installed-ladder foot marker (`0x336D30`, ID 3003), heights (`0x336DC0`, ID 3005),
and tile components (`0x336EC8`, ID 3021). These descriptors establish which native
state is persisted. Reusing the archived region numbers across restore or inserting
an external private ladder into a stock record is unnecessary. The runtime restore
and removal cases for a private ladder require a separate save/load test.

## Gatehouse endpoints and the hooked refresh entry (2026-11-17)

Static evidence on the installed DLL (capstone), runtime use in the drawbridge acceptance runs
under `.work/t/bridge-accept/` (dated observations).

- Field offsets below are absolute from the path manager `0x60AD660`; "relative" is from the
  record base `+0x2024 + id*0x204`.
  - Entry tile `+0x2048` (relative `+0x24`), exit tile `+0x2054` (relative `+0x30`): confirmed
    (`0xD8040` at `0xD8153`/`0xD8177`/`0xD8190`/`0xD81B2`, used by every accepted closure run).
  - Region A `+0x2058` is the PCL of the entry tile, region B `+0x205C` the PCL of the exit tile:
    confirmed.
  - Entry X/Y `+0x2040`/`+0x2044`, exit X/Y `+0x204C`/`+0x2050` and axis selector `+0x21F4`
    (2 or 0: row or column layout): probable (single static reading of `0xD8040`).
  - Region C `+0x220C` = PCL of footprint tile (X+1, Y+1) for both gatehouse types: confirmed
    (2026-11-17, the last stores of `0xD7E90` at `0xD802C` and `0xD8040` at `0xD81DC` read
    `[rowTable(Y+1) + X] * 2 + 0x50EC692`). In `test_gates_bridge3.sav` the whole 5x5 gatehouse
    floor of gate 600 was one region, so C equals the corridor region there.
- Type 4 handler `0xD8040` places the endpoints at X+5/X-1 or Y+5/Y-1 around the footprint
  centre +2, i.e. the small 5x5 gatehouse; type 3 `0xD7E90` is the large 7x7 one (confirmed;
  the Extender names them `PathConnectionClass.GatehouseSmall = 4` / `GatehouseBig = 3`).
- The endpoints lie exactly on the outside tiles of the gate aperture edges written by
  `0xD8CE0` (see DRAWBRIDGE_REGION_CLOSURE.md).
- Hook contract of the per-tick refresh `0xF4540(pathManager)`: entry bytes
  `48 89 5C 24 08 57` (NativeX64 Indirect displaces 6 bytes); no branch of the full function
  body targets the displaced span (capstone, 2026-11-16). Mod hook owners are recorded in
  DRAWBRIDGE_REGION_CLOSURE.md (integration section), not here.

## Region rebuild outside the tick position (2026-11-17)

- `0xE49D0` is called from `0x15200`, `0x5BC70`, `0x71670` (load normalization), `0x76780`,
  `0x87460`, `0x87D10`, `0xCDE60` (the simulation tick, at `0xCE0BD`, before `0xF4540` at
  `0xCE1A8`), `0xE1110` and `0xE1640` (path reconstruction repair) (baseline callers query).
  Its countdown/force logic (`DAT_1837ed4cc`, 200 calls; force flag `+0x6C`) decides whether a
  call really rebuilds; the flood stops at region id 999.
- Consequence (probable, observed once): a rebuild that runs after `0xF4540` in the same tick
  renumbers regions while the portal region fields keep the old numbers until the next
  `0xF4540`. During that window region queries through the portals use stale ids (all
  portals, Vanilla). Observed 2026-11-17 in an acceptance pause: gate 600 portal C = 91 while
  the footprint tile and the corridor were region 92; the next runs showed C = 92.

## Portal selection and climb continuation (2026-12-07)

Confirmed against the `FBCB9319` decompile of `0xDF720`, `0x79C0`, `0xE7C40`,
`0x18E1E0`, `0x196280`, `0x1988F0`, and `0x19AB10`.

- With path manager `+0xC0` equal to zero `DF720` returns sentinel 200. Otherwise
  it considers enabled ladder records inside the live bound whose directional A/B
  pair matches its source and next component and whose class the unit can use.
  The score is maximum axis distance from the actor's current tile (`0x79C0`
  writes it, distinct from its return value) plus eight per registered participant.
  The first strictly improved score below 1000 wins. It writes the near endpoint
  to manager `+0x18/+0x1C`.
- If no ladder wins, `DF720` scans slots 1 through 199 for the first active, enabled
  connection that the actor can use with positive C and A or B equal to the next
  component. A wins when both match. It writes that matching endpoint instead,
  which is the far side when following a ground gate link.
- `18E1E0` probes to the original target after portal selection. `196280` retains
  the original request in the unit and builds to the selected endpoint when
  `F4630` returns 1. In `196280`'s completed-moat branch, the result of `E7C40`
  supplies the source component for both `E2610` and `DF720` if it differs from
  the final component. The builder still starts at the actual current/Next2 tile
  selected by `196280`.
- `1988F0` sets the stage to 1 from an active type-1 portal and the ladderman still
  listed as its subject on the access tile. `19AB10` advances the climb after the
  96-update counter passes its boundary. At progress 5 it commits the exit and
  replans toward the original stored target. If the record becomes inactive or
  its serial differs from the actor's stored serial during stage 1, nonnegative
  progress instead sets action `0x70` and the actor's death marker while leaving
  its health intact at that write. A negative progress value cancels the phase
  without the falling state.
- The Spearman handler `0x143400` uses `0x18CD10` to find and push an adjacent
  hostile Ladderman in installed state 3. The push makes the Ladderman fall.
  `D7D50` then retires the portal. A climber that still holds the former serial
  falls through the ordinary `19AB10` check even at full health. The Spearman
  push caller is also documented in [UNIT_VOICES.md](UNIT_VOICES.md).

## Ladder allocation, admission and approach recheck (2026-12-10)

Confirmed static for the installed SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The direct allocator transfers in decoded `.text` are `0x741FE`, `0x743BE`
and `0x1950F8`, matching the baseline cross-references. The last call passes
type 1, building ID 0 and the Ladderman unit ID. `0x1950B0` sets the tile
marker before this call and writes the placement byte afterward regardless of
the allocation result. When the placement byte is set and the Ladderman leaves
state 3, `0x14A3F0` calls `0x195110`. It clears the subject's own portal ID
and tile marker, then calls tile path refresh `0xE0850`.

The type-1 handler at `0xD7D50` checks the unit's global identity, state 3
and zero death marker. It refreshes the destination and signed component
IDs using the placement direction and recorded access tile, and writes
component C = −1 at `0xD7E5E`. Its owner comes from the allocation snapshot.
On failed validation it clears the active state at `0xD7E6B`.

`0xE26FC` in the macro query compares team-table entries. The surrounding
player admission also accepts player 0 or the generic building-open short
(`0xE2710`), and the macro query receives no actor/type. The
`0xDF720` type-1 scan uses actor/class permission and the A/B pair, without
a per-candidate owner or team comparison. These stages serve different
contracts. `0x1855A0` consumes the approach path and calls `0x1988F0`
at its end when a portal ID is present. If entrance fails, it can wait on
the unit's existing countdown and then reissue `0x196280` with the stored
destination. `0xF4760` independently removes actor registrations whose
live state, global identity or assigned portal ID no longer match.

The eight offset pairs at `0x2D2E50` start with (0,−1), (1,−1), (1,0),
then continue clockwise. `0xD7DAA` sign-extends the subject's direction word
and uses it as a zero-based index into that table. The mapped
`GameUnit.r_MovementDirection` member uses `Dircs` as its CLR type, but this
specific native reader does not interpret `Dircs`'s one-based compass values.
`0x185691` reads the selected portal ID before calling `0x1988F0` at
`0x1856B3`; `0x185CC4` reads it again on a different movement branch.
Complete instruction decoding found 15 portal-record read instructions in the
entrance routine, all based on `r12 + rbp`, and three in `0x19AB10`, all
based on `r10 + r8`. The latter three occur before movement or height
progression and contain the record state, serial and type.

## Siege tower, ladders and height rules (2026-12-11)

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Static audit of 2026-12-11, partly rechecked.

- A deployed siege tower is not a portal. Direct callers of portal
  allocation `0xD8510` are only `0x74080`/`0x74240` (gatehouses) and
  `0x1950B0` (ladder, type 1). [confirmed, xrefs, rechecked]
- Deployment places building `0x5E` (type `0x45`, STRUCT_SIEGE_TOWER);
  `0x76D40` is a generic footprint creator that ORs `0x10000000` into every
  footprint tile (`0x76E14`), stores building ID and height and ends in
  `0x725E0`. For the tower this marks the known 3x3 block. [confirmed,
  disassembly, rechecked]
- The direction-byte builder `0xD86F0` then links these tiles in all eight
  directions with non-high wall tiles (`0x100`), so outside ground, wall
  crest and courtyard merge into one PCL; the ladder handler `0xD7D50`
  afterwards rewrites both region fields of a ladder record to that PCL
  (A == B == merged region). [probable, static audit only; consistent
  with the in-game observation in
  [CRENELATED_WALLS.md](CRENELATED_WALLS.md#ladders-and-siege-tower-in-game-2026-11-22-vanilla-facts--mod-integration)
  and a dry-Spearman game observation reported with the audit, undated]
- Height rule: moat mode `0xDAFD0` requires a height difference <= `0x10`
  and adds `0xC07C0` on `0x10000000` tiles; `0xC07C0` returns `0x76` for
  type `0x45` (table `0xC0858`/`0xC0830`). Ground mode `0xDA590` reads only
  the direction byte. [confirmed for `0xC07C0`, PE read, rechecked; rest see
  GROUND_ROUTE_BUILDERS.md]
- Physical step `0xDCE60` (class 0, arg 6 = 0) first accepts the start
  tile's direction bit or the target tile's reverse bit, independent of the
  moat word. Only then is the moat branch `0xDCFF9` taken, gated by arg 7,
  which `0x1855A0` loads from unit `+0x9C8` (`0x18593E`); without it the
  Assassin branch (type `0x49`) follows. [confirmed, disassembly, rechecked]
- Ladder choice `0xDF720` (distance + 8 * registered count) and the
  participant registration in `0xF4630` during `0x196280` (counter at
  record `+0x2060`, at most `0x32` = 50) are covered in the sections above.
  [probable for the `+0x2060` offset, audit only]

## Ladder descent, post-portal replan and the portal query chain (2026-12-12)

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(rechecked 2026-12-12). Static read-only audit of the `query.ps1 instructions`
exports of `0x196280`, `0x1988F0`, `0x19AB10`, `0x1855A0`, `0x182B00`,
`0xDF720`, `0xF4630`, `0xF4760`, `0xE2610`, `0xE7C40`, `0xDCE60`, `0xD86F0`,
`0xE49D0`, `0x187110` and `0x185190`. Native unit offsets are typed + `0x65C`.
Record offsets below are relative to the record base `0x60AF684 + id*0x204`
(= path manager `+0x2024 + id*0x204`).

### Record fields read by `0x1988F0` and `0xDF720` [confirmed]

`+0x00` state, `+0x04` type, `+0x08` serial, `+0x10` subject unit, `+0x1C/+0x20`
entry X/Y, `+0x24` entry tile, `+0x28/+0x2C` exit X/Y, `+0x30` exit tile,
`+0x34/+0x38` components A/B, `+0x3C` participant count (absolute `+0x2060`),
50 unit IDs from `+0x40` (absolute `+0x2064`), 50 global IDs from `+0x108`
(absolute `+0x212C`), `+0x1E8` component C (`-1` for ladders).

### Direction and climb, ascent versus descent [confirmed]

- `0xDF720` ladder loop (slots 1..`[0]`-1, state exactly 1, enabled, `0x181E00`
  permission, type 1): A == source and B == next gives direction 0 and the
  entry as near endpoint; A == next and B == source gives direction 1 and the
  exit as near endpoint. The winner's direction is stored to unit `+0x8F4` at
  `0xDF8E3` (0 when no ladder wins, so also for gates), its near endpoint to
  manager `+0x18/+0x1C`.
- `0x1988F0` (only caller `0x1855A0`, call `0x1856B3`): portal 0 returns 1,
  200 returns 0, a serial different from unit `+0x8F0` clears `+0x8EC`
  (`0x198968`) and returns 0. Type 1 requires the record's subject in the
  occupancy chain `0x4C559B0` of the entry tile `+0x24` for both directions
  (`0x1989BA`), otherwise 0. Then `+0x8F6` = type, `+0x9B4` = `+0x9BC` = 0.
  Direction 0: `+0x9B6` = 0, snap to the entry via `0x185190` when the packed
  current tile differs from `+0x24`, Next = exit. Direction 1: `+0x9B6` = 1,
  snap to the exit when it differs from `+0x30`, Next = entry, height
  `+0x712 -= 0x28` (`0x198A8B`). Both save AI state to `+0x9CE` and set AI
  `0x68`. Gate types 3..7 with a matching serial run `0x187110`,
  `0x196280(+0x744,+0x746,0)` at `0x198AEE` and `0x196810`.
  The ladder branch writes Next X/Y at `+0x738/+0x73A` in either direction.
  The packed Next tile at `+0x73C` can still describe the entry. `0x187110`
  computes the committed packed Current tile from Next X/Y at landing.
- `0x182B00` calls `0x19AB10` at `0x1841D6` instead of the movement step while
  `+0x8F6 != 0`. `0x19AB10` advances `+0x9BC` every 96 updates and moves the
  height by 15 (minus 15 when `+0x9B6 == 1`). Progress becomes 5 once the height
  passes the Next tile's height, above it for ascent and below it for descent.
  At `+0x9BC >= 5` (`0x19AFEA`) it sets the Next tile height (`0x19B025`),
  commits Next as Current through `0x187110`, restores the AI state from
  `+0x9CE`, and calls `0x196280(manager, unit, +0x744, +0x746, 0)` at
  `0x19B156`, then `0x196810`. `0x187110` clears `+0x8F6`/`+0x9B4`, sets
  substep 8 and relinks occupancy. It leaves `+0x8EC`, `+0x9C8`, `+0x720`,
  `+0x744` and `+0x74E` unchanged.
- Ascent and descent use the same code. They differ only in the direction source
  `+0x8F4`, the initial `-0x28` of a descent, the mirrored height comparison and
  the presentation tables `0x32CBA0`/`0x32CB88`. During the climb the unit stays
  on its start endpoint tile and keeps `+0x8EC`.

### State when the post-climb replan starts [confirmed]

- The fifth argument of `0x196280` (R13D, `[RSP+0x90]`) is the reconstruction
  selector (`0xE32B0`, and no `0xE2610` outside moat mode when nonzero). It is
  not a new-order flag. No tribe function (`0x196100`, `0x11B520`) is involved.
- On entry: path flags 0 (the route end at `0x185CB8` wrote dword `0x80000`) and
  substep 8, so the start is Current = the landing endpoint; `+0x8EC` = the
  ladder ID (cleared at `0x196371`); `+0x9C8` = the moat word of the approach
  leg (rewritten only on success at `0x19671B`); `+0x720/+0x722` (typed
  `+0xC4/+0xC6`) = the approach sub-goal, i.e. the ladder start endpoint;
  `+0x744/+0x746` = the stored final target; `+0x8F4`/`+0x9B6` still hold the
  climb direction.
- When `0xF4630` returns -1, `0x196280` has already written the `0xDF720`
  result to `+0x8EC` (`0x19654D`) and takes the failure exit `0x19664B` without
  clearing it. The next idle `0x1855A0` call then enters `0x1988F0` with that
  ID. [path confirmed; runtime consequence probable]

### `0xE2610` return value and `+0xC0` [confirmed]

- Equal PCLs return that PCL, a zero PCL returns 0, neither writes state.
  Otherwise `+0xC4++` and the candidate list holds active, enabled records
  admitted by team table `0x37EDF3C` or the open/captured short `0x64CCED2`.
  Type 1 is admitted only for mode != 0, other types only for mode != 2
  (`0xE26DD..0xE26EB`).
- `+0xC0 = 0` (`0xE2747`). Phase 1 is a breadth-first search backward from the
  destination over non-ladder candidates (type-1 skip `0xE276F`). The first
  candidate whose other side is the source returns the current frontier
  component: the component one portal hop from the source on a path to the
  destination (the destination for a single hop). If phase 1 fails,
  `+0xC0 = 1` and `+0x98 = 1` (`0xE297E/0xE298A` or `0xE2996/0xE29A5`), and
  phase 2 repeats with all candidates, ladders included. Total failure writes
  `+0x98 = 0` and returns 0 with `+0xC0` still 1.

### `0xDF720`, `0xF4630` and `0xF4760` in `0x196280` [confirmed]

- `+0xC0 == 0` (gates suffice): `0xDF720` returns 200 at `0xDF75D` without
  writing `+0x8F4`. `0xF4630` returns 0 without registration, and the builder
  targets the final tile through the gates with `+0x8EC = 200`. At the route
  end `0x1988F0` returns 0 for 200, and `0x1855A0` re-issues
  `0x196280(+0x744)`, which clears `+0x8EC` with a zero-length result.
  The gate-only sentinel may still be present at the final tile with path flags
  zero and substep 8. A private ladder scheduled at that tile must keep its
  reservation through the same-tile replan that clears the sentinel.
- `+0xC0 == 1`: ladder loop as above; otherwise the gate loop over slots
  1..199 (fixed bound) accepts state 1, enabled, permission, C > 0 and A or B
  equal to the next component. It does not compare the source. The endpoint
  lies on the next-component side.
- `0xF4630`: `+0xC0 == 0` returns 0; state 0 or count `+0x2060 >= 0x32`
  returns -1; otherwise count++, unit `+0x8F0` = serial (0 for types 3, 4, 5),
  first free of 50 slots, return 1. Then the builder targets manager
  `+0x18/+0x1C`. -1 takes the failure exit `0x19664B`.
- `0xF4760` resets the count every portal pass and counts only listed units with
  `+0x6E4 == 2`, a matching global ID and `+0x8EC` equal to the record. It
  clears all other slots. At most 50 registrations per record therefore succeed
  between two passes.

### `0xE7C40` and stages that start inside a moat [confirmed]

- Arguments: manager, player, destination PCL, start X, start Y. The start tile
  is seeded without a flag test. Expansion enters only 8-neighbours with bit 30
  (completed moat), with no direction-byte, wall or height test. Every
  neighbour outside the blocking mask `0x4A5014B1` (tree exception `0x1000`/
  `0x107160`) yields its PCL, tested once per generation (stamps at manager
  `+0x1084`) with `0xE2610(player, pcl, destination, mode 0)`, i.e. gates only.
  The first passing PCL is returned, and manager `+0x18/+0x1C` gets that dry
  tile. Exhaustion or an out-of-range start returns 0. It also writes manager
  `+0x44`, `+0x48` (qword) and the shared search generation and scratch.
- In `0x196280`, a result equal to the destination PCL builds directly, without
  `0xDF720`/`0xF4630`. Another nonzero result becomes the source for
  `0xE2610(result, destination, +0x9B8)` and `0xDF720(result, next)`. A zero
  result fails through `0xE2610(0, destination)`.
- `0x196840` probes the packed Current tile (`+0x72C`), while `0x196280` starts
  at Next when path flags or substep show a step in progress.
- Completed-moat tiles have PCL 0. `0xD86F0` returns a zero direction byte for a
  source in the blocking mask (`0xD8890..0xD88DB`) and adds no edge to such a
  neighbour (`0xD8A3A..0xD8A46`). `0xE49D0` seeds only tiles outside the mask
  (`0xE4B0B`) and floods along direction bits. Exception: tiles that also
  carry one of the bits tested earlier in `0xD86F0` (`0x800000`, `0x200000`,
  `0x800`, `0x400000`, `0x100`, `0x2`).

### Route end, rejected steps and gates in `0x1855A0` [confirmed]

- Route end (cursor >= length, `+0xA4C == 0`): `+0x92A = 0`, dword `+0x74E =
  0x80000` (`0x185CB8`). With `+0x8EC != 0` it returns, and the portal is handled
  on the next idle call. With `+0x8EC == 0` the request `+0x744/+0x746` is
  overwritten with the current tile (`0x185CE8/0x185CFA`).
- Rejected step (`0x185DF9`): after the `+0xA4C` countdown,
  `0xE2610(player, current PCL, PCL of +0x720/+0x722, 0)` at `0x185EBC`, then
  `0x196280(+0x720, +0x722, 0)` at `0x185F9B` with the unit from `0x9302C4`. The
  new request is the current sub-goal. The final target and the portal
  continuation are lost. A failure sets `+0xA4C = 40`.
- `0xDCE60` and `0xDCD60` read no portal record. A route crosses a gate aperture
  whenever its direction bits exist (`0xD8CE0` removes them when the gate
  closes). Gate reads in `0x1855A0` are limited to the closed-gatehouse stop
  (`0x1858E4..0x18592E`: `+0xA5A != 0`, type `0x2D`/`0x2E` under the
  current tile, `+0x2FE == 2` → `0x185D55`) and the entry marker
  `+0xAA7 = 2` (`0x185A59..0x185AB6`). Registration and the capacity of 50
  concern only waypoints chosen through `0xDF720` with `+0xC0 == 1`.
- `0xDCE60` after a failed direction-bit test: nonzero argument 7 (unit
  `+0x9C8`, loaded at `0x18593E`) takes only the moat branch `0xDCFF9`. Zero
  takes the Assassin branch for type `0x49` only. A route carries one moat word.
- Determinism: these paths read no local player, cursor or camera global, except
  `0x19AB10`'s fall branch. It reads view rotation `0x60AD40C` at `0x19B0D0`
  for the presentation facing `+0x6AC`. `0xDCE60` also reads `0x2F7A690`, a
  count of type-9 records that `0x9C6B0` writes; its caller was not audited.

## Ladder foot marker in the direction-byte builder (2026-12-12)

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(rechecked 2026-12-12). Evidence: semantic-database pseudocode export of `0xD86F0`
(`query.ps1 function 0xD86F0`), cross-checked with runtime component reads.

- A placed ladder creates no tile edge. `0x1950B0` only ORs `0x800000` into the foot tile
  flags. When the source tile carries `0x800000`, `0xD86F0` skips its whole source
  classification (the `0x10000000`, `0x402`, `0x2`, `0x200000`, `0x800`, `0x400000`,
  `0x100` and `0x4A5014B1` branches), so all mode locals stay 0. A plain wall neighbour
  (`0x100`, not high) then takes the ordinary height window `[h-16, h+16]`; for a ground
  foot next to a wall crest (observed heights 23 and 98) no direction bit is written. In
  the reverse direction a wall source (`0x100`) tests a `0x800000` neighbour with the same
  window (`0x800000` is outside `0x4A5014B1`), so the crest gets no bit toward the foot
  either. Consequently `0xE49D0` keeps foot and crest in different PCLs and the type-1
  record carries A != B. [confirmed, pseudocode export; consistent with runtime: with an
  installed ladder the Back-to-Back test wall kept ground component 2 and wall component
  46, and the 2026-12-12 group-patrol run kept island, outer ground and crest separate]
- Contrast: a deployed siege tower marks its footprint `0x10000000`; `0xD86F0` then raises
  the height window by `0xC07C0`'s type bonus and links the footprint to low wall tiles,
  so the tower merges PCLs and needs no portal (section 2026-12-11).
- The marker's only route effect in `0xD86F0` is that the foot tile itself still emits
  height-compatible ordinary edges even if it also carries a blocking bit. Climbing
  between foot and crest exists only through the type-1 portal (`0xE2610` phase 2,
  `0xDF720`, `0xF4630`, `0x1988F0`, `0x19AB10`).

## Spearman ladder search and the group leader's portal query (2026-12-12)

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(rechecked 2026-12-12). Static audit: capstone disassembly of the installed PE, semantic
pseudocode of `0x18E760`, `0xE2C60`, `0x18CD10`, `0x11B520`, a byte-wise rel8/rel32 edge scan of
the executable section. Native unit offsets are typed + `0x65C`.

### Ladder search `0x18E760` [confirmed]

- Only caller `0x143400` (Spearman handler). Requires the Spearman's packed current tile
  `+0x72C` to carry `0x100` (wall); its component (`0x50EC690[tile]`, sign-extended) is kept in
  ECX / `[rsp+0x88]`.
- Walks a per-player unit list (count `0x379CE58 + player*0x583C`, shorts from
  `0x38C19E8 + player*0x4E20`, player = Spearman `+0x6EE`). Per entry (R14 = unit id,
  RBX = id*0x490, RSI = unit manager): type `+0x6E6 == 0x1D` and state `+0x918 == 3`, then
  `0xE2C60(0x60AD660, component, ladderman +0x8EA)` at `0x18E86B`.
- `0xE2C60` (only caller `0x18E760`): record `id*0x204`: state `+0x2024 == 1`, enabled
  `+0x203C != 0` and region A `+0x2058` or B `+0x205C` equal to the component. No owner or team
  test. Portal id 0 reads record slot 0, which is never allocated.
- On a hit `0xE0880` picks a tile near the ladderman in the component (`manager +0x18/+0x1C`),
  score = Chebyshev distance + 10 if the ladderman `+0x902` is already set; the best is stored
  to the Spearman `+0x99C` (target), `+0x6F8` (its global id), `+0x9B2` (score) and the
  ladderman's `+0x902 = 0x19`.
- The push `0x18CD10` reads only the occupancy chain of the eight neighbours, the team table
  `0x37EDF3C` (different team, player != 0), type `0x1D` and state 3; it reads no portal record.
  It sets the ladderman's state `0x70`, death marker `+0x8F8 = 1` and related fields.
- `0xD7D50` (type-1 handler) sets enabled = 1 while global id, state 3 and death marker 0
  hold, region A = component of the entry (foot) tile, B = component of foot + direction offset
  (`0x2D2E50`); otherwise it clears the state. It does not test the crest's wall flags.

### Group move leader query in `0x11B520` [confirmed]

- Outside the moat (`0x117BC0`) and Assassin (`0x117820`) branches and with leader PCL !=
  target PCL, `0x11B520` calls `0x117C70` (group mode) and `0xE2610(0x60AD660, tribe +0x2C,
  leader PCL, target PCL, mode)` at `0x11B755` (return `0x11B75A`).
- Zero: `0xE9D90` / `0xE9FF0` fallback; either zero returns 0 (`0x11BDF2`) before any member
  write. Nonzero: `0xDF720(0x60AD660, leader, leader PCL, result)` at `0x11B7C7`; zero returns 0.
  The E2610 result is used only for this zero test and as DF720's argument; DF720's result only
  for its zero test. Afterwards the target flood, slot assignment and per-member `0x196280` run.
- With `+0xC0 == 0` `0xDF720` returns 200 at `0xDF75D` without writes (see above). A native
  ladder thus admits the group through phase 2 and DF720's type-1 loop for the leader.

## Native ladder records in map files and their release (2026-12-13)

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`; static audit plus an
offline read of a user map (no game start).

- A map saved by the editor stores installed ladders as type-1 records in the portal table section 1031 with the
  laddermen in AI state 3 (section 3015). `test_pathfinding.map` (2026-12-11): records 1..5, class LadderClimb, enabled,
  owner 2, laddermen 15/16/17/39/40, regions A = foot, B = crest. [confirmed, offline map read]
- `0x1950B0` (placement) ORs the foot marker `0x800000` into the foot tile, allocates the record through `0xD8510` and
  sets the ladderman byte raw `+0xA51` = 1. `0xD8510` writes state 1, type, serial, subject identity, the owner
  snapshot (record `+0x1E4` = unit raw `+0x6EE` at allocation) and the record id into the ladderman, raw `+0x8EA`
  (typed `GameUnit +0x28E`). [confirmed, pseudocode export]
- `0x195110` (ladder removal) clears raw `+0x8EA`, removes the foot marker, refreshes the pathfinding pot and clears
  `+0xA51`. The marker alone does not prove a standing ladder: after a test deleted a ladderman in state 3 through the
  unit API, the marker was still set minutes later, while a new ladder stood beside it. [observed, ingame/187 memory
  read, 2026-12-25] `0xDE090` frees a record by zeroing its whole 0x204-byte entry; `0xF4540` skips entries with state 0 and
  lowers `[0]` in its next pass. [confirmed, pseudocode export]
- The only reader of raw `+0x8EA` besides these writers is the spearman ladder search `0x18E760`, which passes it to
  `0xE2C60`. [confirmed in the pseudocode export; disassembly-only accesses not enumerated]
- The skirmish slot remap `0xCFE00` calls `0x198FB0`, `0xC6810`, `0x123E60`, `0x77CA0/0x77C20/0x77C60` and `0xA1C90`;
  none of them touches the path manager `0x60AD660`, so ladder records keep the map player's owner after the remap
  while the laddermen change owner. [confirmed, pseudocode export]
- A unit registered on a record holds it in `+0x8EC` (typed `+0x290`, `r_SelectedConnectionRecordId`) and is counted in
  the record; `0x19AB10` compares the live serial before progressing, so freeing a record under a registered climber
  would retire it mid-route. [confirmed, see the climb continuation section]

### [mod integration] Pathfinding conversion at load

Pathfinding (`SlotlessLadderConversion.cs`, `NativeLadderConversionPlan.cs`) converts every installed, unregistered
native ladder in the native world restore of a map, editor map or save into a slotless ladder: record zeroed like
`0xDE090`, ladderman `+0x28E` cleared like `0x195110`, foot marker and state 3 kept. Runtime acceptance pending.

Later on 2026-12-13, the editor restore was changed to preserve existing native portals. UiAcceptance run 045 saved and reopened the map with all five native ladder-only routes reachable while Pathfinding was disabled, then converted the same five endpoint pairs when starting a match on the original map. The editor copy was removed after use. Its absence was verified after the run. Evidence: `.work/a/grp-accept-run/045`.

## Identity, restore classes and placement phases closed, 2026-12-13 [Vanilla facts]

The formerly open demolition identity point is the terminal `0xB8310` record clear, not the preceding life-3 mark. Portal handlers can write a building backlink before discovering a snapshot mismatch and do not immediately return; the enclosing refresh later clears the portal. Exact gatehouse cleanup/reuse closure is in [PORTAL_BUILDING_LIFETIME.md](PORTAL_BUILDING_LIFETIME.md).

The broad old handler-stub statement is corrected: class 7 has a real body at `0xD83B0`; class 5's gate-like 3x3 geometry is also closed. Known normal allocator callers supply classes 1/3/4, while archives and whole-record transfer are separate origins. Class-6/7 clearing is an old-version migration, not an unconditional load rule. Ordinary gameplay creators/historical meanings of 5/7 remain unresolved. See [PORTAL_LEGACY_TYPES.md](PORTAL_LEGACY_TYPES.md).

Placement versus refresh has a conditional answer: eligible queued Chores execute before the normal simulation/portal pass, while incoming nonpositive-date records can apply after it; later building cleanup also follows refresh. This replaces the earlier probable-before statement with a bounded phase contract in [PORTAL_PHASE_ORDER.md](PORTAL_PHASE_ORDER.md). No universal frame deadline is inferred. The earlier save descriptor already establishes table serialization; no raw archive or descriptor was changed.

## Region-search FIFO capacity (confirmed, 2026-12-14)

For the same audited native hash, both E2610 and E2F60 reserve 200 FIFO
integers followed by 400 integers storing admitted record IDs and visited
flags. E2610 uses RSP+10 for the FIFO and RBP+230 (equal to RSP+330)
for the pairs. E2F60 uses RSP for the FIFO and RSP+320 for the pairs.
Each visited connection can append two endpoint values. Values are queued
in record order without deduplicating equal regions.

E2610 first excludes ladders, then searches all admitted connections if
the ordinary phase fails. It resets the visited flags but retains the
queue tail between phases. Consequently at most four writes per admitted
record can occur across both phases. E2F60 has one phase and at most
two writes per admitted record. The original 199-ID allocation bound
does not bound either FIFO to 200 values.

The 14-byte boundary at E2741 follows main-query admission and precedes
all main FIFO writes. The analogous ground boundary at E3066 follows
admission and the restoration of R13/R14. Main return E2B74 restores the
saved registers then checks the original cookie. Ground return E3276
does likewise. This describes the native frame and control flow.

Copied full-function execution of the installed image compared the
ordinary native result, counter and state fields to an independent FIFO
model. A production repair was then checked on all slot counts through
199, including repeated endpoints. The copied security-check callee was
stubbed in this isolated test. Game crash reproduction and the repair's
live validation belong to the separate mod acceptance evidence.

## Climb presentation and fall state by unit type (2026-12-24) [Vanilla facts]

Static findings for native hash `FBCB9319...`, from the pseudocode export, decoded jump tables
and the installed sprites. Nothing here was observed in a running game.

Per simulation step `0x182B00` calls the type handler (table `0x321CB0`), then `0x19AB10` if
unit `+0x8F6` is not 0, then selects the image by `+0x688`. This is the only call of `0x19AB10`.

- `0x19AB10` writes image `+0x65C = +0x6AC - 8 + +0x660 + frame * 8`. Frame is 1 to 12, read by
  `+0x9B4 >> 3` from `0x32CB88` (up) or `0x32CBA0` (down). `+0x9B4` counts 0 to 95 per step and
  `+0x9BC` ends the climb at 5. The written image survives only while `+0x688` is 0.
- `+0x688 = 0x10` replaces it with the walking image `+0x6AC + +0x660 + +0x9D6 * 8`.
  `+0x9D6` does not advance in the climbing branch, so that image is frozen.
- `0x187110` clears `+0x8F6`, `+0x6BC` and `+0x6C0` when the climb ends. The dispatcher clears the
  offset `+0x6B4` on every step outside a climb. Walking states write `+0x688` and `+0x660` themselves.

| State `0x68` in the handler sets base `+0x660` | Types |
|---|---|
| `0x379` | 22, 70, 72, 76, 81, 82 |
| `0x181` | 23, 24, 30, 71, 73, 79 |
| `0x101` | 26, 37, 84, 85 |
| no branch, `+0x688` stays `0x10` | 25, 27, 75, 80 |

Only types 22, 24, 26 and 82 have climbing pictures at their base. The others show unrelated
frames there, for example shooting (23), dying (72, 76, 81) or sitting (30). The sprite number in
the game's `body_*` assets is the native image index minus 1. [confirmed by rendering the assets]

Fall states, from the decoded handler jump tables [confirmed, disassembly]:

- If the ladder record disappears during a climb, `0x19AB10` sets state `0x70` and `+0x8F8 = 1`
  without a type check. If the record's state is 3 to 7 while the unit is in state `0x6C`, it sets `0x72`.
- Types 70, 71 and 73 have no `0x70` branch. Their table sends it to the default exit (`0x169A7E`,
  `0x16B133`, `0x16E34B`). They do have `0x72` (`0x16987A`, `0x16B01E`, `0x16E220`), shared with
  `0x73` and `0x74`. Statically, such a unit stays dead in place after `0x70`.
- Types 22 to 27, 30, 37, 72, 75, 76, 79 to 82, 84 and 85 have both states. They share one target in
  23, 25, 27, 30, 37, 72, 75, 76, 80 and 81.
- Tunneler (5, `0x12E400`) and Lord (55, `0x15A950`) dispatch by comparisons. No comparison with
  `0x68` or `0x70` was found in either handler. The Lord dies through `0x6E`, which also triggers the
  defeat. A Lord that fell from a ladder would stay in `0x70`, marked dead, without a defeat.

Ladder permission has two native inputs. A type needs both. [confirmed, pseudocode]

- Class 1 of the permission table `0x32BC48` (row `0x32BDB0`), read by `0x181E00`.
- The ladder mode per type at `0x32B0C0`, an Int32 table in writable data. It is 1 only for types 22,
  24, 26 and 82. `0x19A240` copies it to unit `+0x9B8` at type initialization, and the save migration
  `0x19C130` does the same. `0xE2610` skips every ladder while the mode it receives is 0.
- So a changed table does not reach units that already exist. Loaded units keep the saved mode.

## Laddermen: movement rules and the ladder place search (2026-12-24) [Vanilla facts]

Static findings for native hash `FBCB9319...`, from the pseudocode export.

Type 29 (ladderman), handler `0x14A3F0` [confirmed]:

- No branch for state `0x68`. `0x70` and `0x72` share one branch that ends in `0x6E`. State `0x67` walks to a
  ladder place, state 3 is the installed ladder.
- Search profile `0x322540` is 0 (Large, avoids walls), ladder mode `0x32B0C0` is 0 and class 1 is not permitted.
- `0xDCD60` rejects each of its steps onto a wall, together with knights and siege equipment. A type that
  shall use ladders and walls needs all four rules changed.

Order `AttachLadderToWall` (24), `0x11E960` case `0x18` [confirmed]:

- It counts the living laddermen of the tribe and calls `0xDC900(path manager, wall tile, count, PCL of the
  leader's current tile, player)`. This is a search for places, not a route.
- `0xDC900` floods from the wall tile up to depth 10. A tile joins if its PCL is the leader's or
  `0xE2610(player, leader PCL, tile PCL, mode 0)` at `0xDCABB` (return `0xDCAC0`) is not 0. The result is tested
  for zero only. Mode 0 leaves ladders out, so no place behind a ladder is found.
- Results are triples (place, wall, score) from path manager `+0x1B344`: first the flooded ground tiles with a
  foreign wall beside them, nearest first, then the other flooded ground tiles with wall 0. The limit is twice the
  number of laddermen, at least 50 and at most 500. A shorter list ends with place 0 and wall 0. A list that
  reached its limit gets no end mark, so `0x123090` reads on into entries of earlier attack orders
  ([APPROACH_LIST_BOUNDS.md](APPROACH_LIST_BOUNDS.md)). Pathfinding clears the list before every ladder search.
- The flood is not stopped by walls. For a wall close behind another one it also lists places at the front wall.
- `0x123090(tribe manager, tribe, 0)` then replaces the third value by the walking distance from the group, sorts the
  places with a wall by it and removes every place that its ground search did not reach. The laddermen therefore take
  the places nearest to them, not those nearest to the ordered tile. For orders of human players Pathfinding sorts the
  remaining places by the distance to the ordered tile right after `0x123090`; case `0x18` reads only the list order
  and the place/wall pair afterwards. The Fixes mod's SmarterSiegeLaddermen changes sieges of the AI only.
- The listed wall is not always the wall the ladder leans on. `0xDC900` pairs a place with its first wall in the order E, W, S, N
  (table `0x3123B0`, axis neighbours only). At the placement `0x6A560` takes the first low wall in the order N, S, E, W, NE, NW, SE, SW
  (table `0x2D4D40`). They differ where a place touches two walls, as in front of a diagonal wall [confirmed, installed tables; game
  test 30.12.2026: order to (370,411), ladder at place (371,411) leaned on (371,410)]. Pathfinding sorts by the wall of `0x6A560`.
- The list is dealt out in member order. Each ladderman gets the place at unit `+0x934`/`+0x936` and state `0x67` with
  a wall or `0x65` without, then his own route through `0x196280`. The wall tile follows at `+0xA00` and
  `+0xA40`/`+0xA42`. These offsets count from the unit manager, like all unit offsets of the pseudocode.
- Case `0x18` does not test for a climb. It overwrites state `0x68` and routes the climber from the middle of the
  ladder. The landing in `0x19AB10` then restores the state from before the climb (`+0x9CE`) and routes to
  `+0x744`/`+0x746`, so the order is lost. The other way round, a move given during the climb keeps an old `0x67` at
  `+0x9CE`. Pathfinding writes the ordered state to `+0x9CE` and the place to `+0x744`/`+0x746` instead, and turns
  `0x67` into `0x65` when a move replaces it [game test: `LadderInfantry.ChangedOrders`].
- The function writes only search state: the stamp `+4` with its two grids, the queue `+0x155F38` to
  `+0x155F6C`, both coordinate rows and the result list. The next call builds it anew.
