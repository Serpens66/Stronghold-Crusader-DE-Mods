# Selected movement marker records [Scope: Vanilla + mod integration]

Observed 2026-10-27. Native SHA-256:
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Evidence: current semantic function exports for RVAs 0x8C5F0, 0x1222A0,
0x417A0, 0x41D60, 0x41D10 and 0x1A13C0, checked against the installed DLL hash.
Roles and record flow below are confirmed-static; the database's anonymous
function names remain candidate names rather than an invocation API.

## Vanilla records and lifetime

The selected-group publisher at 0x1222A0 is reached from 0x8C5F0. It enumerates
the selected tribe and publishes persistent movement markers (category 107,
sprites 82..89), the separate short click animation and other order overlays.
Animation transparency changes the upper flags without changing tile identity.

0x417A0 receives (drawManager, category, sprite, horizontalOffset,
verticalOffset, tileId, flags). A negative signed tileId is silently ignored.
Records are accepted only while manager+0x622248 is below 250. The index starts
at one: usable records are 1..249 and index zero terminates a list.

The 28-byte records start at drawManager+0x6206F0. Their first two int32 fields
are **sprite at +0**, then **category at +4**. Horizontal offset, vertical
offset, tileId, flags and next index follow at +8/+12/+16/+20/+24. Duplicate
identity is (tileId, sprite, category), independent of offset and transparency.
The global ushort tile head grid is at RVA 0x47BDD30.

0x41D60 traverses the visible tiles and these linked records. Its normal
overlay branch forwards category and sprite in that order to 0x1A13C0 mode 8,
including terrain/structure height adjustment and transparency. Mode 8 indexes
its hash cache by identity, at manager+0x101D0B0 (8-byte entries); the following
table begins at +0x1025580. The existing bounded extension reserves identities
250..4249 (4,000 additional identities), without extending native storage.
The reset at 0x41D10 clears used tile heads and next links and resets count to
one at the end of the visible rendering pass.

## Renderer recovery [mod integration]

The 2026-10-27 11:34:02.581 game log reported an overflow exception from the
additional-marker renderer. Its former boolean insertion result combined an
invalid tile and a full buffer into the same failure. The available log does
not identify which condition occurred. The renderer's process failure latch
then made FormationRuntime.TryStartDrag reject every later gesture, matching
the user's observation that small selections also stopped working.

The corrected insertion separates Added, Duplicate, InvalidTile and
CapacityReached; the last two skip that marker without latching a failure.
Native duplicate reads follow the field order above. Additional identity
capacity remains 4,000; command/selection capacity is separately 10,000.
Unexpected presentation errors count once per real native render pass or
input gesture. One healthy completed attempt resets the applicable streak;
critical contract failures and three consecutive matching failures stop the
affected local path. Published native hooks are never removed or repatched.

Map-editor manual admission ignores saved AI flags for all eight players;
the editor user controls every player. Regular game AI commands retain their
existing early return. Preview and execution use the existing native region
query and preserve its scratch state, without additional per-unit full paths.
Production-source fixture acceptance and actual Unity/editor acceptance are
separate: fixture success does not establish in-game visual behavior.

## 2026-12-11: per-member target marker source

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. Static audit of 2026-12-11; marker
category, image and field offsets rechecked against `0x1222A0`.

- `0x1222A0` (from `0x8C5F0` at `0x8C6BA`) draws for each selected member
  of the local player (`+0x8F8 == 0`, `+0x9B0 == 0`) the persistent marker
  (category 107, images 82..89) at the member's own tile `+0x934/+0x936`
  (typed `+0x2D8/+0x2DA`, Extender `r_AttackMoveToTargetTileX/Y`), while the
  countdown `+0x6D4` (typed `+0x78`) runs or the member still has a route
  (cursor `+0x752` below length `+0x754`). [confirmed for fields and
  category, rechecked; route condition audit only]
- `0x417A0` drops duplicates with the same tile, image and category, so
  members sharing a tile show one marker. [confirmed, see above]
- `0x11B520` assigns individual slots via `0xE0970/0xE0AC0/0xE1D30` (also
  for structures), stores them in these marker fields (the `d34/d36` of the
  group-move notes are `0x67E8D34/0x67E8D36` = native `+0x934/+0x936`) and
  arms the countdown 16; `0x118E00` writes the clicked tile to every member
  and arms no countdown. [probable, audit only; countdown writer confirmed in
  GATEHOUSE_TARGET_MARKER_HEIGHT.md, first `+0x934` store of `0x118E00` in
  MANUAL_GROUP_ADMISSION.md]

## 2026-12-13: marker after Stop and the native unstack

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`; static audit, runtime
observation in UiAcceptance runs 042/043 (editor, `test_pathfinding.map`).

- Stop (`0x11E960` case `0x1F`) per member in state 2 without death marker, `+0xA6B == 0` and `+0x8F6 != 1`: writes
  `+0xA1D = 3`, order `+0x9F4 = 3`, `+0xA08 = 0`, calls `0x197950` (zeroes cursor/length `+0x752/+0x754`, `+0x92A`,
  `+0x8EC`) and `0x198ED0`, clears `+0xA00` and `+0x99E`, and turns state `0x7C` into 0. It writes neither the marker
  tile `+0x934/+0x936` nor the countdown `+0x6D4`. [confirmed, pseudocode export]
- The order value 3 is also written by `0x11B520` and `0x118E00`; it does not identify a Stop. [confirmed]
- `0x181890` (idle unstack): if the tile's registered unit (`0x4C559B0[tile]`) is another unit, it finds a free tile
  (`0xF03C0`, or `0xF0710` on structures) and calls `0x196280`, then sets state `0x65`. It writes only the route fields,
  not `+0x934`. [confirmed, pseudocode export]
- `0x1222A0` draws the persistent marker at `+0x934/+0x936` while the countdown runs, or while cursor < length and the
  order is not 4, 5 or 0x10 (rechecked). A one-step unstack route has cursor = length by the next input phase
  (`0x1855A0` advances the cursor before the physical step), so it draws nothing (runs 042/043: three stacked members,
  no drawn marker). A longer unstack leg draws the marker at the previous target. [confirmed static; runtime
  for the one-step case]

### [mod integration] Pathfinding display filter

Pathfinding (`CommandQueue/StopMarkerSuppression.cs`, model `StopMarkerSuppressionModel.cs`) records the members of an
accepted Stop with their marker tile and, locally in the overlay pass, suppresses Vanilla's marker on a tile when every
member drawing there is such a stopped member with countdown 0, unchanged marker and a route target other than the
marker. No simulation state is written. Runtime acceptance pending.
## 2026-12-15: free-place recovery boundary

The installed `FBCB9319…31E2` build, semantic query `function 0x181890` and `function 0xF03C0`, confirms that the ground recovery call is gated by the tile's occupant word (`0x4C559B0[tile] != unitId`), including zero. The executing-unit global (`0x9302C4`) is read after a successful `0x196280` for its state write. `0xF03C0` floods tiles with the same building-layer word (`0x4B6AA50`), subject to its placement flags, and returns X, Y and tile ID at path manager `+0x44`, `+0x48` and `+0x4C`. It does not compare the path component. Bare ground across a wall can satisfy the placement check even though reaching it requires a portal. `0x181890` only passes a nonzero returned tile to `0x196280` and leaves the order marker intact. This is separate from the `0xF0710` recovery branch for a unit already on a wall.
