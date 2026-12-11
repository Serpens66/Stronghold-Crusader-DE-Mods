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
