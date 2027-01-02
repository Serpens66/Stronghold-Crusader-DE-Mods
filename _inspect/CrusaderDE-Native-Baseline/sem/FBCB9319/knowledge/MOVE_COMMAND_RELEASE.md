# Move-command release contract [Scope: Vanilla + mod integration]

## Scope and provenance

This contract describes how one managed mouse release becomes one native troop
command. Addresses are RVAs for native SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The managed side was checked against the canonical publicized
`Assembly-CSharp` baseline and Script Extender 2.8.0.

## Managed input handoff

`EditorDirector.getMouseStateForEngine` is the single consumer of the managed
release state used by `EditorDirector.preDLLCallActions`:

- The left-command scheme reports release as `leftMouseStateForEngine == 3`.
- The right-command scheme reports release as `rightUpForEngine == true`.
- Reading clears `rightUpForEngine`. Left state 3 normally advances to 0.
- If `upPending` is set, the read clears `upPending` and publishes left state 3
  for the following call instead. `stateRead` is part of this state machine.
- `clearMouseStateForEngine()` sets left state to 0, `stateRead` to true, and
  `upPending` to false; right-up must be cleared separately.

Temporarily hiding a release across `EngineInterface.run` therefore requires a
snapshot and exact restoration of left state, right-up, `stateRead`, and
`upPending`. Once a replacement command has been accepted, restoring any of
those release states can enqueue a second command and is invalid.

## Native flow

`DLL_TroopSelection` at RVA `0x879A0` stores `mouseState`, `rightDown`, and
`rightUp` in the native input globals. `DLL_RunTick` at RVA `0x86680` passes
them to RVA `0x8B7E0` and the command-decision path at RVA `0x8C5F0`, then
clears all three native globals before returning.

RVA `0x8C5F0` uses left state 3 or right-up according to the selected control
scheme. Its ground-move branch stages the selected group and target through
RVA `0x195E30`. The synchronized move then follows Chore 17 at RVA `0x10AE0`,
move staging at `0x196100`, group movement at `0x11B520`, a formation selector
or common-group path, and terminal unit movement at `0x196280`.

The release is an edge-triggered transaction. A mod that sends an equivalent
authoritative move before the original run must still call the original run
once with neutral release state, and must not restore that consumed edge.

## Preview target eligibility

The held-button preview precedes the terminal command decision, so it must not
infer a ground Move from the mouse button alone. `DLL_RunTick` supplies the
current map coordinates and object-depth inputs to RVA `0x8B7E0`; the cursor
target resolver at RVA `0x79B90` rejects out-of-map and unavailable movement
targets and publishes building, unit, wall, and ground identities. The command
dispatcher at RVA `0x8C5F0` handles object attacks and interactions before its
remaining ground branch reaches RVA `0x195E30`.

A managed preview may therefore start only from a coherent cursor snapshot for
the captured native tile with no hovered or tile-resident unit, building, or
wall, nonzero movement-target availability, and a nonzero path component. The
immediate managed `grabTroopsOnScreen` result is part of the same object-target
decision and must also be empty. If the managed tile, native cursor tile, or
native grids disagree, the classification is ambiguous and must fail closed to
Vanilla without consuming the release. While the cursor later supplies drag
direction, only the fixed command tile is revalidated; the live hover identity
must not be mistaken for a replacement command target.

### Native troop-command mode

Object-free ground is not sufficient to identify a movement command. The
managed `Troops_AttackHere` action (`1012`) enters `DLL_GameAction` at RVA
`0x81870`, whose case calls RVA `0x90510` with value `5`. For an ordinary
eligible troop selection, RVA `0x90510` writes `5` to the 32-bit current and
saved troop-command modes at RVAs `0x67E8410` and `0x67E8414`. Special
selections can instead enter modes `0x14` or `0x16`.

The dispatcher at RVA `0x8C5F0` treats current mode `1` as the ordinary
movement/object-command path and mode `5` as Attack Here. The mode-5 ground
branch may call move stager `0x195E30` as part of preparing the special order
before issuing the actual attack-tile command, so observing that stager is not
proof of a Move command. Patrol/attack-move variations remain in mode `1` and
carry their semantics through the separate move parameters.

A held-ground preview must therefore additionally require current native mode
`1` at gesture start, while held, and immediately before release handoff. Any
other or unreadable value fails closed to Vanilla without consuming the release
or publishing a move context. `MainControls.CurrentAction` is a distinct
managed placement/editor state and is not a substitute for this native mode.

## Managed event ordering

Script Extender 2.8.0 raises `OnKeyDown`, `OnKey`, and `OnKeyUp` from the
separate `KeyManager.keys` state machine after the original managed
`KeyManager.Update` has run. Those events and the `EditorDirector` release
state consumed by `preDLLCallActions` are therefore observations of different
state machines; their relative delivery order must not be assumed.

The native-facing `EditorDirector` release is authoritative. A drag controller
may use `OnKeyUp` to capture its final main-thread cursor state and remove its
preview immediately, but it must also accept the native release when no
`OnKeyUp` was observed and use the last held main-thread snapshot. Requiring
both signals can indefinitely defer the native release, leave preview markers
active, and misinterpret later mouse presses as controls for the stale drag.
After an observed input release, a new mouse-down must first discard any stale
unclaimed drag before it may start or modify another gesture.

An input event rejected in a Script Extender 2.8.0 Pre handler is not merely
hidden from the current subscriber: the extender clears the corresponding
`KeyManager.keys` entry. Code must therefore never reject an auxiliary mouse
down and then wait for its later held or release event. In particular, doing
so for the opposite primary button can suppress Vanilla deselection and leave
a permanent capture state. Auxiliary primary and middle clicks must remain
with Vanilla unless their complete down/held/up lifecycle is handled without
depending on the cleared `KeyManager` state.

## Confidence

- Managed state transitions: confirmed-static.
- `DLL_TroopSelection` and `DLL_RunTick` parameter/global flow:
  confirmed-static.
- `0x8C5F0` release branches and ground-move staging: confirmed-static.
- `0x79B90` cursor target rejection and unit/building/wall/ground publication:
  confirmed-static.
- Object-command dispatch preceding the `0x195E30` ground branch at `0x8C5F0`:
  confirmed-static.
- `Troops_AttackHere` mode setup at `0x90510`, 32-bit command-mode global RVA
  `0x67E8410`, and mode-1/mode-5 dispatch split at `0x8C5F0`:
  confirmed-static.
- Duplicate-order consequence from restoring the release: confirmed-runtime
  by a formation command completing all terminal assignments before a later
  Vanilla order replaced its targets.
- Independent Script Extender input-event and `EditorDirector` release state
  machines: confirmed-static against Script Extender 2.8.0 and the publicized
  managed game assembly.
- Missing `OnKeyUp` leaving a FormationTest drag active while the native
  release was repeatedly deferred: confirmed-runtime in the 2026-09-19 log.
- Rejected Pre events clearing the corresponding Script Extender 2.8.0
  `KeyManager.keys` entry: confirmed-static and confirmed-runtime by the lost
  auxiliary release and subsequent blocked Vanilla deselection.


## 2026-10-02: final native ground feedback and formation preview

Revalidated installed native SHA-256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2
and real managed SHA-256 BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789.
Feature audit covers RunTick 86680 → 8B7E0 → 8C5F0; representative selection
18D460 / route mode 18DC40; E7C40, E2610, DB650 and the E2CA0/E9D90/E9FF0
fallbacks; terminal cursor dispatch; renderer 41D60/436DE/41D10; command staging
195E30 → chore17/10AE0 → 196100 → 11B520 → 196280/F4930.

Ground reject 8F3DA writes detail -10 at 60AD560, image 41 at 60AD548,
file AC at 60AD54C and command 11 at 60AD55C. Final cursor dispatch table
90088 entry 3 goes to 90028: 9002D/90033 publishes kind 3 at 34A9E4C.
Approved ordinary ground starts file 6B/image 0, command 1/detail 0; applicable
special ground output uses file 6B/image 20, command 9/detail 0. Type-specific
positive fallback results remain authoritative. Object/wall contexts are excluded.
Terminal kind 3, mode 1 and coherent player/group/count/anchor are required;
unknown or rejected output never authorizes extra green formation markers.

Read-only RVAs: player 88E3D70, active tribe 7CC6720, selection count 67E8420,
mode 67E8410, cursor X/Y 3A11E2C/3A11E30, hovered unit 3A11DF0,
hovered building 3A11DE4, wall 3A11E34, cursor kind 34A9E4C,
file/image/command/detail 60AD54C/548/55C/560. Cursor offsets corroborated by
installed-layout GameCursorManager (unit +30, building +24, wall +74).
The new reader validates unchanged rejection, terminal-dispatch and mode bytes
before use; no executable memory is changed.

IMPORTANT: 41D60 calls 41D10 at the END, after visible tiles and cursor drawing.
It clears 34A9E4C immediately before that reset. Therefore authorization runs in
the first existing 436DE callback of each render pass, not in the reset callback;
reset only invalidates per-pass memoization. A confirmed gesture keeps its fixed
anchor when hover moves during spacing adjustment. EngineInterface.run and
existing input/map paths invalidate changed selection/gesture context. No native
search is added to marker rendering. 195E30 queues before checking feedback;
no additional command veto or artificial replacement order is introduced.

Cursor adapter 8F1BF uses immediate reference-first/filtered-last DB650 on demand.
DB650 scratch mutation is confined to this already audited non-search cursor
callsite; active direct/tactical scopes and reentry defer fail-open. Both scopes
restore via finally. Snapshot identity, epoch and generation guard memoization.
No new hook spans/owners, SE/Fixes conflicts or public APIShared interfaces.


Buildnachweis 02.10.2026: Beide betroffenen build.bat-Treiber abgeschlossen,
DLLs lokal/installiert SHA-256-identisch. Testmod: 1.699 Assertions einschließlich
beider installierten RedBird-Maschinentests, 0 Warnungen/Fehler. Hauptmod:
9.228 Formations-/Queue-Checks und vollständige Treiber-Regressionen bestanden;
0 Fehler, 1 MSB3277-Warnung für MonoMod.Utils-Referenzversionen. Der alte
Quelltexttest im Hauptmod-Nativeharness wurde auf die atomare Veröffentlichung
von Markerkacheln und Autorisierungsdelegate aktualisiert; der erneute komplette
Treiber bestand. JSON-/Lifecycle-/Hookmutations-/XAML-/CRLF-Vorprüfungen bestanden.
Testmod DLL: 19C3DAB31C0B5CEE3054E771CBEA98BB5A20F11FA00DA354EEA97322AC0056B6.
BugfixesAndQoL DLL: 4CD2567C4565FAA0E916561B40092A78A593DD897EDBC4117E6397BF00A36036.
APIShared unverändert; keine Versionserhöhung. Spielabnahme weiterhin offen.


## 2026-10-08: formation Move classification over units

Native SHA-256 remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2. Rechecked the complete command-decision export at 8C5F0, target resolver 79B90 and Move staging 195E30, with the input and terminal flow above. The earlier requirement for empty unit hover/tile occupancy describes our conservative ground-only preview policy, not a general Vanilla prohibition on Move over units.

Ordinary mode 1 initializes file 6B/image 0/command 1/detail 0. Object interactions and attacks set distinct detail values (1..6, 10..12, etc.); rejected routes use detail -10, file AC/image 41. Final kind 3 plus the accepted file/image/command pair and detail 0 classifies ordinary Move; hovered-unit identity alone does not invalidate it. Attack Here remains a separate mode even when staging a preliminary Move. Confidence: confirmed-static; visible game and multiplayer acceptance remain separate.

Formation uses separate authorization from the unchanged strict queue ground policy. A candidate waits for a newer EngineInterface.run and coherent terminal-render cursor feedback at its captured anchor. The render callback can execute inside DLL_RunTick, before run returns; it uses the active run generation so immediate dragging does not miss the first confirmed anchor. A no-buffer run never reaches the terminal render callback and returns zero without advancing the completed generation. The real managed run calls preDLLCallActions then DLL_RunTick when a free buffer exists; its no-buffer path returns zero. Proof is read in the existing first tile-render callback before the render tail clears cursor kind. Later hover affects facing only. Selection/player/group/mode and map identity changes invalidate proof; unconfirmed releases remain untouched for Vanilla. Existing accepted-release consumption and per-slot placement checks remain authoritative.

## 2026-10-17: infinite patrol versus extended Shift queue

Native SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Rechecked the complete Chore-17 pack/unpack function 0x10AE0 against its current
hash-bound dataset. Stager 0x195E30 writes parameter 5 to 0x86C1338; the handler
serializes one byte and sign-extends it before 0x196100 -> 0x11B520. The native
patrol field is therefore distinct from the move-type field at 0x86C133C.
Chore 71 reaches 0x11C3A0 through 0x176C0 and writes the indexed point, point
count and patrol mode; collapsing it to a plain queued Move loses that mode.
The Extender source and referenced assembly agree: PatrolInfinite=1, PatrolOnce=-1.
These data-flow findings are confirmed-static; internal function names remain
candidate-level. Consumer regression tests execute production capture and marker
entrypoints with boundary doubles; native gameplay and real multiplayer looping
remain untested by those fixtures. No new native hooks were installed.


## 2026-10-17: local formation command speech

Native SHA-256 remains FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Confirmed-static complete command feedback chain: 195E30 enqueues Chore17 before
selecting voice at 11A1B0, representative at 18D460, exclusions/route checks and
busy test E0E0; its terminal 1960DC call invokes 3BC0 with dialogue manager
64C4490. Voice selection returns EAX (the decompiled void signature is incomplete).
Near response6 uses inclusive +/-72 on EACH axis relative to the tribe leader and
passes the packed target tile; distant response10 and reject9 pass zero.
Default move type excludes types22,23,39 (not type38); types40,41,61 are silent.
Representative type30 with native unit field at public GameUnit+388 !=0 is silent.
18D460 temporarily changes current-unit global9302C4; callers using it as a pure
query must save/restore that scratch value. 3BC0 owns voice variants, special-type
branches, duplicate suppression and downstream 3770/38A0 -> EDF0 -> native audio.

RunTick86680 updates sound-channel inputs before render41D60; draw reset41D10 is
at its end, before dialogue41C0, native sound handling and return-data export.
This existing reset hook can emit local accepted-gesture feedback without staging
another move. Formation consumes its own local release and calls group movement
directly, bypassing 195E30 feedback; incoming synchronized commands must not emit
that local acknowledgement on every peer. The speech callback does not certify
that each selected unit moved. Data layouts remain canonical-hash bound.

Implementation/update contract: BugfixesAndQoL/UpdateToNewDLL.md, Formation command
speech. Offline behavior and native-contract checks are separate from pending
audible/Mono/real multiplayer acceptance. No additional native hook is installed.

Capture acquires the real private static object EngineInterface.threadLock by
validated reflection and nonblocking Monitor.TryEnter. A busy engine omits only
that optional response. Both the temporary 18D460 scratch write and its restore
are inside this lock. The render-end emitter also requires Monitor.IsEntered
on the same object. EngineInterface.run holds it around preDLLCallActions,
DLL_RunTick and play-state copying; no new native call races the simulation.
The offline test checks this field against the real Assembly-CSharp metadata,
not a publicized assembly, and exercises busy/unprotected/protected cases.

## Formation drag start under a busy engine lock (2026-10-26)

Managed SHA-256 `BC8B6A39...`: `Director.runSimTickTest` runs `EngineInterface.run`
on the separate `Stronghold1Engine` thread; a `System.Threading.Timer` queues ticks at
game speed, and `run` holds `threadLock` for the complete tick. Vanilla blocks the
main thread on that lock only for discrete inputs (`KeyManager` hotkeys and HUD
buttons through `GameAction`); `TroopSelection` and building placement run inside
`preDLLCallActions` on the engine thread. The Formation press therefore captures
its Unity target on the main thread and its native selection only under the lock:
when `TryEnter(0)` fails, the next `EngineInterface.run` hook completes the start
before Vanilla's preparation. A blocking wait was rejected (one frame stall per
command click, up to a long AI tick); dropping to Vanilla was rejected (the
formation is lost under load). A click released before completion remains Vanilla.

## Confirmed render-time cursor lifetime (2026-10-26)

Native SHA-256: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
`DLL_RunTick` (`86680`) calls `8C5F0` at `86920`, then the visible renderer
`41D60` at `86A68`. Renderer range `41D60..4580E`, exclusive end; native body
SHA-256 3EF71AC141815F4AAD74E1A20B6991425175728DA09EC4F07E2C813DF8533FFF.
Its first three instructions save RBX/RBP/RSI at `[rsp+10/18/20]`, 5 bytes each.
Cursor kind is cleared to -1 at `45702`, before the `41D10` draw-list reset call
at `4570C`. Consequently reset-completion feedback is too late for a fresh Move
proof. Six integer/pointer ABI arguments are preserved by an entry observer.

The prologue span has no direct interior targets across executable sections and
no interior exception-function entry. Inline/context minimum 14 therefore rounds
to 15 bytes, continuation `41D6F`. The function includes embedded switch data;
a linear disassembler byte total is not a valid whole-function coverage check.
Evidence: `.work/a/island-targets/001/audit.py` and `native-audit.json`;
production entry/demand machine execution in `GroundFrameMachineTests.cs`.
These are static/machine contracts, not an in-game frame-time measurement.

## Confirmed simulation-thread speech contract (2026-10-26)

Same native SHA-256 as above; real Assembly-CSharp SHA-256
BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789.
Director.Awake starts `Stronghold1Engine`; runSimTickTest calls EngineInterface.run
on this simulation thread. Its private threadLock covers native RunTick and
PlayState copying. The main thread later plays exported speech through GameMap
case18 / SFXManager. Requiring the initialization/main thread at native reset
therefore suppresses valid local acknowledgement.

Correction to the older shorthand "default move type": the conditional exclusion
in 195E30 is parameter6 == 0, matching installed TribeMoveType.NoChange. Actual
DefaultInSync is 1, Fast is -255. Types22/23/39 are excluded only for zero;
types40/41/61 are always excluded, type38 is the explicit debug exception.
The audited 3BC0 special-type branch 0x4F can query DF120 with radius4. This is
a bounded local tile/nearby-unit query using shared scratch, not a full route.
Preserve native Busy/duplicate/special handling under the engine lock; do not
call 195E30 again for audio because it stages another Chore and can reach DB650.
11C650 owns additional rate-limited group Foley; this correction does not add it.

The existing render entry41D60 stamps the owning thread-local run scope, reset
41D10 consumes local pending speech before dialogue41C0 / export19D960. No-buffer
runs and unrelated reset calls cannot provide that render proof. Production-code
two-thread fixtures and native adapter tests verify sequencing and scratch restore;
audible gameplay, actual Mono behavior and host/client remain separate acceptance.


## Anchored rejected gestures and death snapshots (2026-10-26)

Same canonical native SHA-256 as above. The ordinary-ground failed-route producer
8F3DA..8F45E writes command17/detail-10, fileAC/image41, local cursor kind4 which
the terminal renderer dispatch publishes as kind5. Object/structure branches
share rejection imagery, so ownership additionally requires native mode1 and no
hovered unit/building/wall. Details1/3 of command9 are interactions, not a general
ground-denied proof. A fresh result at the captured press tile can own cancellation;
it is never positive movement authorization. Do not consume unclassified input.

The native mode1 release branch at 8F64D handles detail-10 separately (optional
reject sound through 109EF0), while ordinary accepted movement calls 195E30 with
current 3A11E2C/3A11E30. Passing a rejected drag back to Vanilla after moving the
mouse therefore allows a different release target. Consuming the managed release
before the original run prevents that retarget without a new native hook.

LocalSelectionAPI reads a completed PlayState, whereas UnitAccess reads live
native metadata. A selected ID can still be present in that snapshot after its
native death marker is set. UnitAccess.IsReallyAlive (AliveState plus WORD29C)
is the existing audited predicate, including melee writer199110; do not infer
life from health, animation or AliveState alone. Filtering those original stable
identities under the engine lock requires no new death-event hooks or path probes.
The neutral-run/exact-restore input contract above applies only before acceptance;
restoration after cancellation, acceptance or gesture replacement is invalid.

## 2026-11-29: Attack Here exits by target type

The installed native DLL, `CURRENT.json` and the semantic dataset identify SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
HUD and hotkey actions call managed `EngineInterface.GameAction` under its engine lock.
`DLL_GameAction` (`0x81870`) passes Attack Here as mode argument 5 to `0x90510`.
For the ordinary path, `0x90729` and `0x90733` write 5 back to the saved and
current dwords (`0x67E8414`, `0x67E8410`), even when already armed. The separate
special-selection checks run first. Stop reaches `0x905BA` with UnitStop `0x1F`
and queues Chore `0x24` via `0x199B50`, with no mode write.

The release dispatcher (`0x8C5F0`) queues a forced building order with the
building slot and global ID at `0x8FA2C` (`0x199C00`), or an order with the packed
wall tile at `0x8FC03` (`0x199B70`). Both calls stage Chore `0x24`. Their feedback
paths leave mode 5 armed. The accepted ground path queues AttackTilePosition
via `0x199C30`, resets both dwords to 1 and restores cursor image 0 and resource
`0x6B` (`0x60AD548`, `0x60AD54C`). Rejected clicks do not take those accepted
order branches. The receiving executor `0x12BF0` -> `0x199C70` -> `0x11E960`
handles the unit orders independently of the two cursor-mode dwords.

Vanilla in-game report from the user confirms the reset for free-ground attacks
by ranged units and catapults, and the retained target mode after attacks on
buildings and walls. Melee cannot target free ground. The native command queue,
mode writes and cursor stores are confirmed by disassembly.

## 2026-12-07: Attack Here and fortification movement priority

The mode-5 branch bypasses the ordinary object choice at `0x8E207`. Its
forced wall check calls `0xB72C0` from `0x8EC62`. That callee branches to a
negative result when the Assassin selection predicate at `0xB7321` returns
nonzero. A mixed selection with a route to the crest can therefore lose its
attack cursor if a mod uses that movement witness to replace the predicate.
The wall action uses the raw mouse tile at `0x3A11E38` for its eligibility
checks and for the forced order at `0x8FC03`.

Forced building command 36 and ordinary building command 9 enter the same
melee selection and assignment in `0x11E960`. Both build approach slots from
the native tribe leader's source region. Command 36 supplies movement class
0 at `0x11FF6B`. Command 9 supplies the owner-derived class at `0x11FF73`.
The later member loop at `0x1201F4` receives a paired approach/footprint.
At `0x1202B9` the native `0x196280` return is ignored before the per-member
attack context is written. Mode 5's ordinary troop cursor checks the
damageability table at `0x8E0CD`. The receiving forced opcode does not
repeat that cursor check and also serves special native targets.

An accepted mode-5 ground click calls `0x195E30` at `0x8F7BA` before
`0x199C30` at `0x8F7E9`. The first call serializes a separate Chore `0x11`
Move. The second serializes Chore `0x24` with AttackTilePosition and its own
target coordinates. Its receiver at `0x11F81B` assigns those coordinates to
eligible ranged troops and manned siege engines. It skips ordinary melee.
Both control schemes in `hud-base2` reproduced an Archer firing while the
selected Maceman received the preliminary move and left his starting tile.
Skipping the move stager leaves the later attack feedback and cursor reset
intact. The other three native callers of `0x195E30` are at `0x8FD3C`,
`0x8FDC6`, and `0x8FE54`, outside the mode-5 ground branch.

## 2026-12-07: Keep movement and waypoint coordinates

The canonical native hash above applies. The damageability checks at
`0xC2280` and `0xC2190` use the DWORD table at RVA `0x2E6710`. Entries for
Keep types `0x28` through `0x2C` are all zero. With ordinary troops and an
enemy Keep, the generic building-attack path through `0xB70C0` is therefore
unavailable. The distinct native branches for special siege selections and for
the Lord at the player's own Keep still apply.

Ordinary troops can reach the ground/structure movement decision at
`0x8F325`. Its R15D permission retains the preceding `0x198C40` target veto
and `0x1811A0` selection check. Once the tile pair at `0x8F350` succeeds,
`0x8F419` emits file `0xAC`, image `0xB5`, command `1`, detail `-1` when
the selected Keep roof sets the native wall-hover value to `1`. That
climb cursor can release an ordinary Move. The accepted path at `0x8F64D`
uses the native X/Y fields at `0x3A11E2C` and `0x3A11E30` for direct
staging at `0x195E30` and for waypoint staging at `0x196CF0`. The
corresponding routed tile ID at `0x3A11E28` is separate from the raw mouse
tile at `0x3A11E38` and the hovered building ID at `0x3A11DE4`.

The release-215 native trace recorded 200 `0x8F325` calls and no managed
group qualification or `0xE2CA0` calls for the mixed Keep selection. The
feedback was the unreachable tuple `(0xAC, 0x41, 0x11, -10)`. The
December 7 `pass2-1-SP-pathfinding-keep-hover` run on `4spielerkarte.map`
then observed the positive climb tuple on Keep `10/988` at `(403,278)`.
The inside Assassin cohort with an outside spearman produced an accepted
tribe Move to `(403,278)` and satisfied its arrival assertion. A direct
`0xB70C0` probe against the same Keep is an independent attack-helper
measurement and cannot establish the cursor or the order type.

The later `check-2-SP-pathfinding-keep-hover` run measured the same Keep
roof as ElevatedPosition in PCL 3. All eight outside Assassins received
successful unit orders to `(403,278)` and started routes of 68 to 70 tiles.
The leader climbed the closed enemy wall at `(417,284)` and reached the
interior. At the arrival assertion all eight were inside the ring and
the excluded spearman was still at `(467,278)`. The 25-step scenario
passed. The previous 30-second step limit expired during the documented
travel and climb sequence.

The `scenariofinal-1-SP-pathfinding-keep-moat` run passed all 20 steps.
A single Maceman reached the exact roof of the unobstructed own Keep at
`(283,399)`. After the owned completed moat was stamped, the native path
component refresh changed the exterior/door labels from `1/1` to `1/20`.
The Horseman and Assassin alone received the unreachable tuple, and
neither received a Move. With an eligible Maceman selected, hovering
the same roof showed the normal movement tuple `(0x6B, 0, 1, 0)`.
The click staged Move to the actual Keep door `(288,399)` and the
Maceman arrived at that exact coordinate. Two mixed selections repeated
the doorway command. Both diggers crossed into the enclosure and the
Horseman and Assassin retained their outside positions.

The `both-1-SP-pathfinding-keep-wall-moat` run passed all 20 steps with
the same own Keep, a closed stone wall and a separate owned completed
moat around the wall. The outside Horseman, Maceman, Assassin and Slave
selection received the unreachable tuple, and none moved on the click.
The same types selected inside the stone wall received the exact-roof
climb cursor. The three foot troops approached the roof and the
Horseman retained its starting tile.

## 2026-12-07: native patrol state after a Shift movement

The native tribe updater at `0x11A980` calls the all-members-arrived
predicate `0x1178D0` and advances native waypoint indices only in nonzero
patrol mode. On reaching the end of PatrolOnce, it resets the index and
mode while the point count retains its previous value. The predicate
`0x1178D0` visits every living member and calls `0x188340`. That leaf
requires an idle path state and, with a nonzero selected connection
record, the exact recorded target coordinates.

The `releasecheck-1-SP-pathfinding-shift-wall` run recorded a successful
Move for the Assassin to `(329,161)`. At timeout the Assassin was at that
tile with path index/length/state `2/2/0`; excluded units remained idle
at their starts. The tribe showed mode None, point count 3 and index 0.
The residual count can coexist with a completed per-unit movement and a
native patrol that will no longer advance. Mode governs whether to wait
for an active native sequence. Live per-unit movement governs progress
for the common mover's ordinary group order.

The follow-up `finalsp-1-SP-pathfinding-shift-wall` run passed all 26
steps with mouse input. The Assassin was on the wall at `(329,161)` before
the second command ran and was inside at `(331,161)` before the return
command ran. The other three units retained their starting positions
through both commands. All four reached the final exterior rally.

## 2026-12-07: surface priority and the building attack pair

`8C5F0` has already resolved the native mouse target and selected a
representative at `8E207` in the ordinary object branch. The explicit
attack-mode selection at `8DCB0` reaches the shared evaluator through
its own branch. The ordinary movement flow enters at `8EF81`,
including from the successful native fortification climb at `8E31E`.
That entry loads its own ground dispatcher state, applies the regular
ground permission and uses `8F325` / `8F350` for the selection and exact
tile pair. The native object attack instead uses `B70C0` at `8DFF6`,
followed by distance and target-type checks before it publishes Attack.
The target gate `198C40` uses the footprint counters established by
`069850` at `60AD508` (indexes 0, 2 and 3). The selection gate `1811A0`
uses the native executing-unit iterator field. A supplemental route
probe preserves both sets of scratch fields if it evaluates these gates
before the ground dispatcher runs.

`11E960` calls `DA020` and `123090` to prepare building attack candidates.
The first footprint at `60C89A8` gates entry into the latter movement
loop. In that loop `R15` points at the current footprint, with its
approach four bytes earlier and a 12-byte record stride. The member ID
in `R12D` is already through the native role, alive and state checks at
`1201F4`. This is the last point to reject a missing approach before
the actor's movement and AI state are touched at `120223`. `12027E`
selects climb mode for the whole tribe via `117820`. `1202B9` calls
`196280` for the member's path, and `120311` reads the corresponding
footprint for the attack fields. It is unsafe to supply an approach
from an unrelated building or to advance the native list on rejection.
The native frame locals at `+70h..+87h` are free in this building case.
A scoped pair in those locals can drive the original assignment and
give `120344` the exact native continuation without modifying the
native list. The earlier ranged branch in this case has its own target
and path rules and is outside this melee assignment.

## 2026-12-10: preliminary wall reachability for an ordinary Move

The canonical build calls `E2610` before the ground decision when the ordinary
cursor hovers an opposing wall. At `8E86D` the call has the destination region
in `R8D`, source in `R9D`, and mode 1. The caller treats the return at `8E872`
as a Boolean and branches to `8EF8F` when nonzero. The alternative call at
`8E8EA` uses mode 0 and reaches the same continuation through `8EF78` on success.
Only after that continuation can the ordinary movement decision reach `8F1BF`.
Its subsequent `TEST` and `CMOVNE EBX,EAX` independently consume that second
region query. This gives a cursor consumer two distinct reachability decisions
to account for without changing the later target and selection checks.

The 10 December matched test used a single Spearman on `Back to Back.map`, an
ordinary enemy wall at `(132,282)`, and an empty target on that wall at
`(132,285)`. Vanilla returned a nonzero result to `8E872`, displayed cursor
`(172,181,1,-1)`, and took the Spearman across the installed ladder after a
regular map click. With the testmod and no native ladder record, Vanilla's
query returned zero. The testmod supplied Boolean reachability at the audited
input sites, and the same move cursor, climb and actual target arrival were
observed. Directing only the later `8F1BF` query left this fixture in the
original wall-interaction branch and did not offer Move. The alternative
`8E8EA` branch is established by disassembly. [Test evidence](../../../../../Testmods/SlotlessLadder/AUDIT.md)

## 2026-12-11: cursor representative and attack target probes

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` (rechecked 2026-12-11). Static audit of
2026-12-11; items marked "rechecked" were confirmed again against the
instruction exports of `0x8C5F0`, `0xB70C0`, `0xB72C0`, `0x196870` and
`0x18D460`.

- `0x18D460(manager, 1)` collects, per unit type, the first selected living
  unit of the local player (`+0x6E4 == 2`, `+0x8F8 == 0`, `+0x6EE ==
  [0x88E3D70]`, selection mark `+0x68C` (typed `+0x30`) != 0) and writes the current-unit
  global `0x9302C4` while doing so. The representative is then taken by a
  fixed type priority. [confirmed for the collection loop, rechecked;
  priority order not audited]
- Unit-target cursor (`0x8D6F9..0x8D75A`): `0x18DC40` gives the route
  mode, then `0xE2610(representative player, target PCL, representative
  PCL, mode)`; Assassin selections use `0xE2CA0`; otherwise squared
  distance <= `0xB64` (2916, about 54 tiles) unless `0x196790` applies. No
  contact or route test. [confirmed for the calls and the constant,
  rechecked; exact branch order audit only]
- `0x196870(selection)` returns 0 when counter index `0x16` (`+0x5BC`) is
  zero; otherwise 1 only when all other 35 counters from `+0x564` are zero.
  It is therefore "selection consists only of units of counter class
  0x16", i.e. Assassins. [confirmed, disassembly, rechecked; the counter
  class meaning is probable]
- Building target (also HUD mode 5): `0xB70C0` at `0x8DFF6` tests only the
  representative's PCL and height difference `< 0x10` against the ring
  tiles (`0xC07C0` bonus, `0xE2CA0` for Assassins, otherwise `0x18DC40` +
  `0xE2610`); then distance limit `0xB64` (`0x8E0AD`) and the damageability
  table `0x2E6710` (`0x8E0CD`). [confirmed, disassembly, rechecked]
- Wall target `0xB72C0(tile, representative)`: returns 0 at once when
  `0x196870` is nonzero (pure Assassin selection). Otherwise it tests the
  eight neighbours of the tile: nonzero PCL and `0xE2610(player
  +0x6EE, representative PCL, neighbour PCL, 0x18DC40 mode)`. The height
  test compares the clicked tile's height with itself (`0xB7307` and
  `0xB7330` both read `0x4DDD350[tile]`), so it never rejects. `0xB72C0`
  does not call `0xE2CA0`. [confirmed, disassembly, rechecked]

## 2026-12-12: move targets, patrol advancement and mode-5 building cursor

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(rechecked 2026-12-12 against the installed DLL). Source: static read-only
audits of 2026-12-12. Every item marked "rechecked" was re-derived on
2026-12-12 from the `query.ps1 instructions` exports of the named functions
and, for jump tables, from a PE read of the installed DLL. Items marked
"audit only" were not re-derived. Native unit offsets are typed + `0x65C`.

### Per-unit move targets (`0x196280`)

- Gate first: X and Y must be `<= 0x31F` and byte `0x3A11EA4[y*800+x]`
  nonzero (`0x1962CA..0x1962F5`); failure exits at `0x19676C` with 0 and
  no unit write. After that gate the requested tile is written to native
  `+0x744/+0x746` (typed `+0xE8/+0xEA`, `r_TargetTilePositionX2/Y2`) at
  `0x196379/0x196381`, before any route decision, together with
  `+0x8EC = 0` and `+0xA4C = 0`. A later rejection (flags `& 0x30` at
  `0x196476`, failed `0xE2610`/`0xDF720`/`0xF4930`) keeps this request.
  [confirmed, disassembly, rechecked]
- Native `+0x720/+0x722` (typed `+0xC4/+0xC6`, `r_TargetTilePositionX/Y`)
  are written only on success (`0x1963BC` same start and target,
  `0x1966B9` after `0xF4930 > 0`). When the target PCL differs from the
  start PCL, `0xE2610` -> `0xDF720` (result into `+0x8EC`) -> `0xF4630 == 1`
  replace the goal with `0x60AD678/0x60AD67C` (`0x19657E/0x196578`). The
  field then holds the current sub-goal (ladder or gate point), not the
  ordered tile. [confirmed for the data flow, rechecked; "ladder or gate
  point" probable, consistent with PORTAL_TABLE.md]
- Readers that need the ordered tile must use `+0x744/+0x746`; `+0x720`
  is only the current leg. [derived from the two items above]

### Patrol and Shift-chain state

- `0x196100` calls `0x11B520(manager, tribe, x, y, patrol, 1, moveType)`
  at `0x19614F`; `patrol` comes from the Chore-17 byte (see 2026-10-17).
  [confirmed, rechecked]
- `0x11B520` writes the tribe patrol fields only when argument 6
  (`[RSP+0xE8]`, new order) is nonzero (test `0x11B7DD`): `+0x582` =
  argument 5 (`0x11B7F6`); point 0 `+0x5B4/+0x5B6` = leader (`+0x5A`) tile
  `+0x71C/+0x71E` (`0x11B810/0x11B820`); point 1 `+0x5B8/+0x5BA` = click
  tile; DWORD `+0x5DC = 0x20001` (index 1, count 2, `0x11B838`); `+0x58E =
  0` (`0x11B843`). [confirmed, disassembly, rechecked]
- `0x11B520` hands over to `0x118E00` at `0x11B6C9` (leader equals the
  `0x117BC0` result and `0xE7C40` returns 0). `0x118E00` clears `+0x63C`
  (`0x118E48`) and, when its argument 6 is nonzero, writes mode, point 0,
  point 1 and `0x20001` at `0x118E57..0x118EB2`; it does not write
  `+0x58E`. [confirmed, disassembly, rechecked; corrects the audit note
  that `0x118E00` also writes `+0x58E`]
- `0x11B520` returns 0 at `0x11BDF2` without tribe or unit writes for
  X = Y = 0, X or Y `> 0x31F`, zero byte `0x3A11EA4`, flags `& 0x30`,
  target PCL `<= 0` (`0x11B6EA`), failed `0xE2610` plus failed
  `0xE9D90`/`0xE9FF0`, or failed `0xDF720`. Before the PCL test it already
  zeroes `0x60AD6F8` and increments tribe manager `+0x736B10`
  (`0x11B653/0x11B65D`). Members then keep their idle state and pass
  `0x1178D0`. [confirmed for the exits, rechecked; the consequence is
  derived from `0x188340` below]
- Chore 71: handler `0x176C0` unpacks tribe `0x86C132C`, X `0x86C1330`,
  Y `0x86C1334`, signed byte `0x86C1338` (here the point index, not the
  patrol mode) and signed byte `0x86C133C` (mode), then calls `0x11C3A0`
  at `0x1789D`. `0x11C3A0` writes point[idx] at `+0x5B4+idx*4`, `idx+1` at
  `+0x5DE` and the mode at `+0x582`. Neither function bounds idx. Ten
  points fit between `+0x5B4` and `+0x5DB`; a "maximum 10" check is not
  in these two functions. [confirmed, disassembly, rechecked; producer
  bound not audited]
- Tribe pass `0x117520` (caller `0xCDE60`) walks tribes 1..`0x1193`
  ascending (`0x1176EE`) and only those with state `+0x40 == 2`. It
  dispatches on `+0x42` through two jump tables: when
  `0x8574BCC[tribe+0x2C] == -1` and `0x8574B90 == 0`, values 2..`0xC` and
  `0x13..0x27` go to `0x10AA20`, `0xD..0x12` and `0x28..0x2A` to own
  handlers, other values to `0x11A980` (`0x1176B1`); otherwise
  `0x11..0x27` and values outside `0xD..0x2A` go to `0x11A980`. So
  `0x11A980` is the default target, not a call for every tribe.
  [confirmed control flow, rechecked with PE table read; meaning of the
  selector globals open]
- `0x11A980` (after the target-slot branch `+0x63C` and the `+0x634 == 2`
  scan) increments `+0x56` at `0x11AC77` and returns while it is
  `<= 0x32`. With `+0x582 == 0` it takes the auto-attack branch
  `0x11AE38`: only when `+0x634 == 2` and counter `+0x5A6` reaches
  `0x3C`, `0xEDF30(radius 0xF)`, then `0x11E960` command `0x26` (building
  found) or `0x25`. With `+0x582 != 0` it calls `0x1178D0` (`0x11AC99`)
  and returns on 0. On 1: `+0x56 = 0`, idx = `+0x5DC + 1`; when idx
  `>= +0x5DE`, mode -1 writes `+0x5DC = 0` and `+0x582 = 0` and issues no
  leg, other modes wrap idx to 0. The index is stored at `0x11AD05`,
  then the leader gate runs, then `0x11B520(manager, tribe, point[idx],
  0, 0, 0)` at `0x11AE2E` (no new order, so mode and points stay).
  [confirmed, disassembly, rechecked]
- Leader gate: leader type in {`0x16`, `0x17`, `0x46`, `0x48`, `0x4C`,
  `0x51`, `0x52`} (mask `0x1845000000000003` at `0x11AD2D`) with leader
  `+0x8FE <= 0x1B0` skips the leg; for other types the leg runs when the
  type is `0x4A` or `+0x8FE > 0x60`, else it is skipped when tribe
  `+0x634 == 2`. The index has already advanced. [control flow confirmed,
  rechecked; meaning of `+0x8FE` and `+0x634` candidate]
- `0x1178D0` walks members through `0x119F90` for `i < +0x5C`. Members with
  `+0x6E4 == 2` and `+0x8F8 == 0` must pass `0x188340`; others are
  skipped. `0x188340` returns 1 only for `+0x74E == 0` and either
  `+0x8EC == 0` or current tile `+0x71C/+0x71E` equal to the unit's own
  request `+0x744/+0x746`. No tribe waypoint is read: the predicate means
  "every living member is idle", not "at the tribe waypoint". It does not
  apply the `0x118E00` admission filters (`+0x8F6`, `+0xA6B`, `+0x918 !=
  0x6A`, `+0xA9E`, `+0x6EC != 1`), so an idle member the move skipped
  still counts. Callers: `0x11A980`, `0x10AA20`, `0x3CAC0`. [confirmed,
  disassembly and callers query, rechecked]

### Correction (2026-12-12)

The 2026-12-07 section above calls `0x1178D0` the "all-members-arrived
predicate" whose leaf needs "the exact recorded target coordinates". The
compared coordinates are each unit's own request `+0x744/+0x746`, and only
while `+0x8EC != 0`; with `+0x8EC == 0` an idle unit passes wherever it
stands. The curated network summary and mod-side names ("movement
complete") carried the same arrival reading. Correct reading: all living
members idle. A leg that `0x11B520` rejects therefore advances on the
next check.

### Attack Here (mode 5) building cursor in `0x8C5F0`

- `0x8DC86` compares the troop-command mode (`0x67E8410`, loaded at
  `0x8D328`) with 5. `0x8DC8F` calls `0x18D460` for the representative and
  reads the hovered building `0x3A11DE4`; then `0x18DCD0`, `0xC2280` (with
  the representative PCL) and `0x196B20`, a refusal for building type
  `0x43` (`0x8DD27`), `0x196C00` and `0x1968B0`. The ordinary object branch
  enters the same evaluator at `0x8DD56` from `0x8E36B`. [confirmed,
  disassembly, rechecked]
- Unit-type switch `0x8DD72` (bytes `0x90154`, DWORDs `0x9012C`, index
  type - `0x16`):
  - `0x16`, `0x17`, `0x46`, `0x4A`, `0x53` -> `0x8DDA0`, `EBX = R15D`
    (`0xB64`, set at `0x8D34C`). Building switch (`0x9019C`/`0x90194`):
    gates `0x2D..0x30` and towers `0x4A..0x4E` -> `0x8DDD7`, `EBX = -1`;
    for `0x53` `EBX = 0` and the `0xB70C0` path; otherwise the mode-5 test
    at `0x8DE27` leads to `0x8DF92` with `EBX = -1` and a refusal. Other
    buildings -> `0x8E028`: distance test only, no `0xB70C0`.
  - `0x48`, `0x4C`/`0x51`, `0x27`, `0x28`, `0x29`, `0x3D`, `0x4D` have own
    radius branches with the same gate/tower switch; `0x4F` -> `0x8DF36`
    (refusal). [table mapping confirmed; radii not audited]
  - All other types (melee, `0x3B`, `0x52`) -> `0x8DF8B`. At `0x8DF92` a
    gate/tower target is refused when `0x8574B90 != 0`, `0x37ED4C4 != 0`
    and the type is not `0x3B`. Otherwise `0xB70C0` at `0x8DFF6` with
    `EBX = 100000000`. A zero result calls `0x196790`: nonzero ("no
    selected unit of counter classes 0, 3, 11, 12, 16, 17, 19, 21, 23, 25,
    26, 30, 32", counters `+0x564+4*k`) gives `EBX = -1`, else
    `EBX = R15D`. [confirmed, disassembly + PE table read, rechecked]
- Common tail `0x8E02D..0x8E0D5`: pitch ditch `0x44` needs `0x191C70`
  (`0x8E042`); flag `0x38722DC` with `0x8574B90` not 0 or `0x63` refuses;
  squared distance from the representative tile to the building centre is
  compared at `0x8E0AD` (`jg 0x8E130`); `0x18DCD0` nonzero skips the
  damageability table, else `0x2E6710` at `0x8E0CD`; success from
  `0x8E0D7` publishes file `0x6B`, image `0x20`, command 9, detail 1. In
  mode 5 a failed distance (`[RSP+0x58] = 1` from `0x8DC92`) goes to
  `0x8ED3C`. [confirmed, rechecked; `0x8ED3C` as refusal exit audit only]
- Refinement of the 2026-12-11 item "Building target (also HUD mode 5):
  `0xB70C0` at `0x8DFF6`": only melee types, and `0x53` against gates and
  towers, reach `0xB70C0`. Ranged types against ordinary buildings use the
  distance and damageability checks only; against gates and towers mode 5
  refuses them. [confirmed, disassembly, rechecked]

## 2026-12-12: HUD patrol button, move detours and the pointer router

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(rechecked 2026-12-12). Each item was re-derived on 2026-12-12 from the
`query.ps1 instructions` exports, jump tables read from the installed PE and
the managed baseline `BC8B6A39`.

- HUD patrol: managed `Troops_Patrol` (`1019`, `0x3FB`) enters `DLL_GameAction`
  `0x81870`. Table `0x83200` (index action - `0x3EA`, `0x81E7E`) leads to case
  `0x821A6`, which returns `0x22`. `EngineInterface` passes a defined
  `eMappers` result to `placeBuilding`; `MAPPER_PATROL` = 34 = `0x22`.
  `StartMapperItem` calls `DLL_StartMapAction` `0x87830`. Nonzero calls
  `0x8BD60` (`0x8785E`), whose table (byte `0x8C538`, DWORD `0x8C4DC`, index
  code - `0x19`) sends `0x22` to `0x8BF11`. After `0x18D9F0 != -1` it sets
  `0x90500(old == 0)` (`0x8BF26..0x8BF32`) and writes 1 to `0x7CC6740`
  (`0x8BF37`); `0x8BD60` then returns 0, so `0x87830` returns -1 and
  `placeBuilding` leaves `MainControls.CurrentAction` unchanged. `0x90500` only stores ECX into `0x7CC673C` (tribe manager
  `0x7CC6720 + 0x1C`, `r_TroopsPatrolMode`), so the button toggles 0/1. The
  branch does not write the troop command mode `0x67E8410`, which stays 1.
  Attack Here `0x90510` calls `0x90500(0)` at `0x90584`. [confirmed]
- Patrol legs: `0x11A980` stores the index at `0x11AD05` and then calls
  `0x11B520(manager, tribe, point[idx], patrol 0, new order 0, move type 0)` at
  `0x11AE2E` directly, without `0x196100`. [confirmed, see the 2026-12-12
  patrol section above]
- Script Extender detours of the local fork (patterns in `BulkUnitDetours`/
  `BulkTribeDetours`, each unique in the installed PE): `UnitMoveHere` is the
  entry of `0x196280`, `TribeIssueOrderMoveHere` the entry of `0x11B520`.
  Native internal calls of `0x196280` therefore raise `UnitMoveHere` without
  `TribeIssueOrderMoveHere`: the post-climb replan in `0x19AB10` (`0x19B156`),
  the gate branch of `0x1988F0` (`0x198AEE`), the portal retry in `0x1855A0`
  (`0x1856FA`) and the rejected-step replan to the sub-goal (`0x185F9B`). See
  [PORTAL_TABLE.md](PORTAL_TABLE.md#ladder-descent-post-portal-replan-and-the-portal-query-chain-2026-12-12).
  [confirmed]
- Pointer router `0x459D0`: `DLL_RunTick` loads RCX = `0x3A11DC0` at
  `0x867FB` and calls it at `0x86812`. It zeroes `+0x68..+0x77` (`0x459DC`,
  `0x459E0`) and `+0x24`. On a building tile (flag `0x400`) the type switch
  (`0x45B01`, bytes `0x45D04`, DWORDs `0x45CFC`, index type - `0x28`) keeps a
  routed tile only for Keeps `0x28..0x2C`, type `0x3D` and towers
  `0x4A..0x4E` (`0x45B17`). All other building types reach `0x45B2D`
  (routed tile 0). With tile 0, `0x45B54` skips the X/Y stores, so
  `0x3A11E28` (routed tile) and `0x3A11E2C/0x3A11E30` (X/Y) stay 0 over
  ordinary building footprints. [confirmed]

## 2026-12-12: kind of the climb movement cursor [Vanilla facts]

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, capstone
disassembly. The only edges into the climb block are `0x8F360` and `0x8F367`, both on the accepted
ground/structure movement branch. With wall hover `0x3A11E34 == 1`, `0x8F419` writes detail -1,
image `0xB5` (`0x8F432`, the only image-`0xB5` writer in the code range), file `0xAC`, command 1 and
`R13D = 4`; otherwise `R13D = 2`. The cursor kind table at `0x90088` (index `R13D + 1`) maps 4 to
`0x90054`, which stores kind 5 to `0x34A9E4C`, and 2 to `0x90028` (kind 3). The other `R13D = 4`
sites (`0x8CEBB`, `0x8DC7B`, `0x8E7FB`, `0x8F3E4`, `0x8D8AE`) write the reject image `0x41`. The
climb tuple therefore has kind 5 like the reject tuple and is told apart by image `0xB5`, command 1
and detail -1. Pathfinding's formation gesture accepts it as a Move (`FormationClimbMoveAllowed`,
[UpdateToNewDLL](../../../../../Pathfinding/UpdateToNewDLL.md)).

## 2026-12-12: wall-hover branch, representative priority and input arguments of `0x8C5F0` [Vanilla facts]

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(rechecked 2026-12-12). Static read-only audit from the `query.ps1 instructions` exports of
`0x8C5F0`, `0x86680`, `0x879A0`, `0x18D460`, `0x182750`, `0x181E00`, `0x196BC0`, `0x18DBB0`,
`0x1968B0`, jump tables and the DWORD table `0x32BDB0` read from the installed PE, and the managed
baseline `BC8B6A39`. Supersedes "priority order not audited" in the 2026-12-11 section.

- Arguments of `0x8C5F0` (frame: 8 pushes + `0x78`): ECX mouse state, DL right-down, R8B Shift
  (`[RSP+0xD0]`), R9B `SH1RtsControls` (`[RSP+0xD8]`, nonzero = classic left-command scheme, also in
  R14D at `0x8C614`), stack arg 5 right-up, arg 6 Ctrl (`[RSP+0xE8]`), arg 7 Alt (`[RSP+0xF0]`).
  Derived from `DLL_RunTick` `0x866AD`/`0x866B9`/`0x868A8` and the call at `0x86920` against the
  managed `DLL_RunTick` signature (args 6, 7, 8, 26). Byte `0x2D4D78` is `overTopHalf`
  (`DLL_TroopSelection` arg 12, stored at `0x879D8`; managed `GameMap.overTopHalf` = cursor over the
  upper half of the structure sprite). [confirmed]
- `0x18D460(manager, 1)` priority (first selected living own unit per type, then the first type
  present in this order): `0x16`, `0x26`, `0x17`, `0x46`, `0x4A`, `0x48`, `0x4C`, `0x52`, `0x51`,
  `0x53`, `0x4D`, `0x27` Catapult, `0x28` Trebuchet, `0x29` Mangonel, `0x3D`, `0x18`, `0x19`, `0x1A`
  Maceman, `0x1B`, `0x1C` Knight, `0x4E`, `0x4F`, `0x50`, `0x54`, `0x55`, `0x05`, `0x1D`, `0x1E`,
  `0x25`, `0x47`, `0x49` Assassin, `0x4B`, `0x37`, `0x3A`, `0x3B`, `0x3C`; else -1
  (`0x18D577..0x18D6C9`, stack slot = type * 4). Siege engines therefore outrank all melee types.
  [confirmed, disassembly]
- `0x182750(manager)` returns 1 only if every selected living own unit passes `0x181E00(manager,
  unit, 1)`, a DWORD lookup `0x32BDB0[type]`; nonzero only for `0x16`, `0x18`, `0x1A`, `0x52`
  (ladder-capable types). [confirmed, disassembly + PE read; meaning "ladder-capable" probable]
- Ordinary wall hover (hovered building 0, `0x8E1E6` -> `0x8E62F`, wall flags `0x10000300` on the
  raw mouse tile `0x3A11E38`): `0x1968B0` / tile flag 2 exits, then representative `0x18D460` at
  `0x8E702`; `0x18DBB0` (any Ladderman) -> ladder placement; representative type `0x3A` -> `0x181E30`.
  At `0x8E82E`: unless (not `overTopHalf` and Ctrl), `0x182750 != 0` runs `0xE2610` mode 1 at
  `0x8E86D` (success continues to the ground/structure movement decision at `0x8EF8F`). Otherwise `0x8E8A8` tests the representative type
  against mask `0x0C00018010000000` (`0x8E8B7`/`0x8E8C1`: `0x1C` Knight, `0x27`, `0x28`, `0x3A`,
  `0x3B`); only when the type is not in the mask, Ctrl is up and `overTopHalf` is set does `0xE2610`
  mode 0 run at `0x8E8EA` (success continues via `0x8EF78`). Then `0x196BC0` (selection only of counter class
  `0xF`) and an own/allied wall owner (`0x8E96F`) also continue to that decision. Finally the representative-type switch
  `0x8E99C` (bytes `0x9036C`, DWORDs `0x90350`, index type - `0x16`): `0x27` radius `0x15F9`, `0x28`
  `0x1C39`, `0x29` `0x1324` without `0xB72C0`; `0x16`, `0x17`, `0x46`, `0x47`, `0x48`, `0x4A`, `0x4C`,
  `0x51` give no wall attack in mode 1 (`EDI = -1`); `0x3D`, `0x4D`, `0x4F` refuse; other types reach
  `0xB72C0` at `0x8EA0A`. The success at `0x8EAC8..0x8EAF3` publishes `(0x6B, 0x20, 9, 6)`; a failed
  distance test goes to the ground decision via `0x8EF78`. [confirmed, disassembly + PE read]
- The ladderman branch of that hover (`0x8E72B` call `0x18DBB0`, `0x8E730` test, `JZ 0x8E77E`) starts at `0x8E734`
  (`MOVSXD RAX,[0x3A11E38]`; `LEA RDI,[0x405EDB0]`; 14 bytes, no incoming edge into the span) and compares the wall
  owner. It reads neither `overTopHalf` (`0x2D4D78`) nor Ctrl (`[RSP+0xE8]`): over a foreign wall any selected
  ladderman always gets the placing cursor. Pathfinding hooks this span so that laddermen with a ladder permission
  choose by the upper half. [confirmed, disassembly, 2026-12-25]
- Consequence: with a mixed selection that is not all ladder-capable, a Trebuchet, Catapult,
  Knight, siege tower or ram representative suppresses the only native move query, and a Trebuchet
  within `0x1C39` publishes the wall attack. A Mangonel representative is not in the mask and keeps
  the mode-0 query. Group-edges run 025 (`g9-trebuchet-excluded` cursor `(107, 32, 9, 6)` and a wall
  attack; `g9-mangonel-excluded` climb cursor `(172, 181, 1, -1)`) matches this; in both cases the
  siege engine is the `0x18D460` representative, not the tribe leader. [static confirmed; runtime
  consistent]
- Control-scheme dependence on the hover path from these branches to the ground decision: only
  `0x8EFB6` (state `R13D == -1` requires mouse state 1 and the non-classic scheme). `0x8EFCD` skips
  the ground decision while the selection-box flag `0x34A9D00` (set from `selection_on` at
  `0x87AA6`, cleared at `0x87A2A`) is nonzero; that exit writes no feedback, so the mode-1 default
  `(0x6B, 0, 1, 0)` from `0x8D377` remains. [confirmed, disassembly]

## Missing building radii and mode5 distance-failure tail closed, 2026-12-13 [Vanilla facts]

[BUILDING_CURSOR_RADII_FALLBACK.md](BUILDING_CURSOR_RADII_FALLBACK.md) closes the earlier unaudited radius branches and `8ED3C` label. The measurement point is type-dependent: fixed-radius branches retain offset0 at building Begin; footprint-dependent branches use Begin plus truncated half-grid size. A failed mode5 building-distance check can instead produce ground-attack feedback after a raw-mouse range test, with detail0 rather than building detail1. Accepted release then follows the separately staged Move plus payload command5 path. Out-of-range and the common selected-unit veto can still refuse. The unmarked ordinary object path and failed damageability tests do not automatically take that mode5 fallback. This corrects the former blanket centre/refusal wording without altering the historical evidence above.

## Shared target sites and forced suborders [Vanilla facts]

FBCB9319, confirmed static. 0x8F65C switches on current mode.
Mode 5 reaches 0x8F75E and requires R13D equal to 2. Target detail 6
sets suborder 0x23 at 0x8F773, detail 1 sets 0x24 at 0x8F780.
Normal mode can also reach the calls at 0x8FC03 and 0x8FA2C with
different suborders. The call site alone does not identify a forced order.
The mode-5 ground call 0x8F7E9 is followed by the four mode/cursor stores
0x8F7FB..0x8F80E. The real stop call 0x905BA is separate.
