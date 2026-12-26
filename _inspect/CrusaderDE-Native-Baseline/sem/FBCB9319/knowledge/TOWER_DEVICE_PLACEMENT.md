# Tower weapon and Brazier placement [Scope: Vanilla]

Static audit: 2026-12-25. Canonical installed native SHA-256:
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
RVA coordinates below apply only to this binary (image base 0x180000000).
Evidence: semantic decompiler export plus direct Capstone disassembly of the
installed DLL. Conclusions are confirmed-static unless marked otherwise. The
section "In-game confirmation" lists what was tested in single-player and multiplayer.

Question: which conditions let a player place a stationary Mangonel (mapper
`0xD2`, unit type `0x29`), a stationary Ballista (mapper `0xD3`, unit type
`0x3D`) or a Brazier (mapper `0x94`, projectile type `0x0E`) on a tower that is
full of units?

## Mangonel and Ballista input

Managed `EngineInterface.PlaceMapperItem` enters `0x85BD0` -> `0x8AAF0` ->
`0x90CD0`. The tile comes from `GameMap.CalcMapTileFromMousePos`, which uses
tile and building heights only, not units.

`0x90CD0` has one branch per weapon, entered at `0x90D73` and `0x90F7E`. Each
has a hover path (constructingOnly set) and a click path. Both test the tile
under the cursor:

1. structure grid entry nonzero;
2. building owner equals the local player;
3. building type minus `0x4D` is at most 1: `STRUCT_TOWER4` or `STRUCT_TOWER5`;
4. tile logic flag `0x10000000`;
5. **unit occupancy head (`0x4C559B0`, tile manager `+0xBF6C00`) is zero**;
6. building byte `0x64CCEA1 + id*0x32C` (slot `+0x2F1`) is zero: no weapon yet.

The click path additionally calls the affordability check `0xCC420`.

| Weapon | Path | Occupancy compare and branch | Next instruction | On failure |
|---|---|---|---|---|
| Mangonel | hover | `0x90DF0`, `0x90DF9` | `0x90DFB` | invalid ghost `0x100005` |
| Mangonel | click | `0x90E8D`, `0x90E96` | `0x90E9C` | exit `0x91FEB` |
| Ballista | hover | `0x90FFB`, `0x91004` | `0x91006` | invalid ghost `0x100005` |
| Ballista | click | `0x91098`, `0x910A1` | `0x910A7` | exit `0x91FEB` |

Only the single hovered tile is tested, never the footprint or the final weapon
tile. After acceptance both branches discard the cursor tile: the target is the
building begin tile plus 2 on both axes (fine coordinate `tile*8+4`). The branch
then queues Chore 42 through `0x23990` at `0x90F72`. Vanilla can therefore
already create a weapon on an occupied tile when the player points at a free
roof tile of the same tower. The input is blocked everywhere only when every
roof tile is occupied.

A linear decode of `0x90CD0..0x92F00` found no direct jump into the four spans
`0x90DF0..0x90E00`, `0x90E8D..0x90E9C`, `0x90FFB..0x9100B` and
`0x91098..0x910A7`. Indirect switch targets were not enumerated for this check.

## Chore 42 execution

Dispatch table cell `0x2C7B80` (`0x2C7A30 + 42*8`) holds `0x138D0`. The handler
creates a unit of the transmitted type and bills cost rows 86 and 87 for `0x29`
and `0x3D`. The structured record names it `PlaceTowerWeapon`. The upstream issue
snapshot called it "PlaceSiegeTent"; the handler contains no tent path. The
historical build uses the same address and the same logic.

Payload: Int16 fine X, Int16 fine Y, Int16 height, byte unit type. In mode 0:

- in network mode it repeats `0xCC420` for the issuing player;
- for `0x29`/`0x3D` it returns if the building on the target tile already has a
  weapon (slot `+0x2F1`);
- it calls the unit constructor `0x17FEF0` and then the debit `0xC8A90`.

It reads neither the occupancy grid nor the building owner. The occupancy rule
is a local input rule, not an execution rule.

`0x17FEF0` sets slot `+0x2F1` to 1 (Mangonel) or 2 (Ballista) and registers the
unit through `0x180230` -> `0x1802A0`. That registration inserts the ID into the
sorted per-tile unit chain; units already on the tile stay in the chain. No
eviction of present units was found on this path.

## AI placement

`0x29B40` (caller `0x2AE40`) creates AI tower weapons directly through `0x17FEF0`
at `0x29E27`, at the AIV tile. It requires the same two tower types (`0x29D41`)
and has no occupancy read either.

The AI call at `0x2AEE4` passes the policy pointer and player. With player
offset `P = player * 0x583C`, entry requires a lord at `P + 0x379D0D0`,
a positive slot at `P + 0x379AFCC` whose structure is `0x18` (Engineers'
Guild), and a nonzero plan flag at `P + 0x379E744`. The table at `0x2CEF00`
maps its first two entries to AIV groups 2 and 3, unit types 41 and 61,
and price rows 86 and 87. The gold test at `0x29D7B..0x29D9D` includes the
lord's credit. The delay test follows before tile conversion at `0x29DBD`.
The native payment call at `0x29E8E` follows unit creation and slot assignment.

Single-player evidence in `.work/t/ingame/268` (ConstructionCostsTest,
costs-registered-base, APIShared 0.110.0) exercised the real routine with
a fixed one-target plan, actual AI guild/towers, zero credit and delay.
Both device types were created for their AI owner at the configured price.
The fixture bypasses normal scheduling and does not establish AI strategy.

## Crew

Both weapons use the same crew search (Mangonel handler `0x1547F0`, Ballista
handler `0x161CB0`, state 6): two living Engineers of the same owner with order
`0x10` for this weapon, maximum axis distance below 30 fine units and height
difference below 17.

Group order case `0x10` in `0x11E960` gives each Engineer a tile from a ring of
16 offsets (`0x31FBD0`) around the weapon. A candidate must be on the map, within
16 height units and reachable by region. Tile occupancy is not tested. Two
Engineers already standing on a completely filled roof reached and manned the
Ballista in game.

## Brazier

`0x90CD0` handles mapper `0x94` at `0x915F0`. Hover and click share the check
`0x6B330(tileManager, tile, player)`; mode kind 6 adds a gold comparison.
`0x6B330` returns a height or 0 for rejection and requires:

- nonzero region (PCL `0x50EC690`);
- MiscDisplay bit `0x1000` clear. `0x9C730` sets this bit for the decoration
  projectile types 10 to 15, so an existing Brazier, flag or head blocks;
- on a wall tile (logic `0x100`): logic bit `0x2` clear and matching wall owner;
- otherwise an own building of an accepted type. Types `0x29..0x2C` and
  `0x4A..0x4E` (all five towers) need all eight neighbour tiles to belong to the
  same building, so roof edge tiles are rejected. Types `0x2D`/`0x2E` need only
  two opposite neighbours.

Height comes from `0x6B910`. The click queues Chore 69 at `0x91764`; its handler
`0x172B0` creates the projectile through `0x9B2B0`.

No occupancy-grid read exists in `0x6B330`, `0x6B910`, `0x172B0` or `0x9B2B0`,
and the `0x0E` branch of `0x9C730` does not use unit occupancy. Units on the
tower are therefore not a Vanilla rejection reason for a Brazier. An observed
rejection on an inner, undecorated roof tile would need a runtime diagnosis.

## In-game confirmation

Single-player, 2026-12-25, `Tests.ps1 run -Test SP-tower-weapons`, two missions
in one game start. Each full tower had 32 units, one on every roof tile.

- Vanilla: hover is invalid (`0x100005`) on every roof tile and the click creates
  no weapon. An empty tower of the same type accepts the same weapon.
- With the four occupancy JNEs skipped (BugfixesAndQoL,
  `EnableTowerWeaponsOnOccupiedTowers`): hover is valid on every roof tile, the
  click creates one weapon, slot `+0x2F1` is 1 or 2, and all 32 units stay alive
  on the tower.
- A second weapon, a `STRUCT_TOWER3` and an enemy tower stay refused.
- The unit field `r_CurrentTilePosition` of the finished weapon is begin tile
  +3/+3, on full and on empty towers alike. The Chore still carries begin tile
  plus 2; the step that causes the difference was not traced.
- The Brazier is accepted on an inner tile of the full tower in both missions.
- Two Engineers ordered from the ground reach a full `STRUCT_TOWER5` over one wall
  tile and a stair and man its Ballista, as on an equally built empty tower. A
  tower without a wall or stair is not reached from the ground, even when empty.

Single-player use, 2026-12-25, `Tests.ps1 run -Test SP-tower-weapons-play`, also
with all 18 installed mods together. Weapons on empty towers served as the
Vanilla control:

- Without gold the click creates nothing. With gold it takes exactly 50 once.
- Ballista and Mangonel, each on a full and on an empty tower, are manned from the
  roof and shoot. The Mangonel was given an attack order, because its handler has no
  range check for automatic targets.
- A lost weapon takes only its crew of two with it. Slot `+0x2F1` returns to 0 and
  the still full tower accepts a replacement, here placed through the build menu and
  the game's own cursor and click path.
- After saving and loading, weapons, crews and roof units have the same IDs and
  tiles, all weapons shoot again and another full tower accepts a weapon.
- Units leave the tower over a stair while the weapon stays manned.
- When the tower is destroyed, weapon and crew are gone and the other units survive,
  as on the control towers.
- Map editor: placement works on empty and full towers; with the mod switched off,
  full towers refuse it again.
- Vanilla behaviour: stones launched by a Mangonel can kill own units on its own roof
  and on a directly adjacent tower. This happened just as well on the control tower,
  where the weapon was placed first and the units came later. It is not an effect of
  placing the weapon on a full roof.

Multiplayer, 2026-12-25, `Tests.ps1 run -Test MP-tower-weapons-host`, two PCs, two
missions in one game start plus a shared save and load, one full `STRUCT_TOWER5` and
one full `STRUCT_TOWER4` per human player:

- Host option on: each player placed a Ballista on their own tower with the normal
  click. Both peers logged the same weapon IDs, tiles, ticks and unit tiles, and
  ground Engineers manned both weapons on the same tick.
- Host option off: hover and click are refused for both players.
- Shared save and load: weapons, crews, roof units and occupancy slots were unchanged on
  both peers. Afterwards each player placed a Mangonel on the full `STRUCT_TOWER4`.
- All 15 state lines (ticks, unit IDs and tiles, slots, crews, gold) were identical in
  the complete logs of both peers. No desync was reported.
- Pictures from both peers, before and after loading, show the test towers like a
  tower built by a normal click. That click stored sprite variation 15. An earlier test
  version passed 0 as sixth `CreatePrefab` argument, and its towers were drawn wrongly;
  that was a test error, not an effect of the placement.

## Open

- The step that moves the finished weapon from begin tile +2 to +3 (see above).
