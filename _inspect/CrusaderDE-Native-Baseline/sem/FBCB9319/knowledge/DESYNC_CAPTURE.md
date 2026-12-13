# Desync capture and native unit wire-record prefix [Scope: Vanilla + mod integration]

Observed 2026-10-30. Native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. These are static machine facts, not a real host/client acceptance result.

## Native records and checksum inputs

`0x15710` (Chore 56 handler) transfers `0x490` bytes from RVA `0x67E8A58 + unitId*0x490`, followed by 1000 path bytes from `0x7338278 + unitId*1000`. Its unpack path reads the unit ID before changing the local preserved word and before copying the record. The preserved word is at wire offset `0x34`; it is restored after copying the path.

The GameUnit view used by the Script Extender starts four bytes after that wire-record pointer. The manager has `EmptyUnitFillValue` at `+0x658`, and its typed `GameUnitArray` at `+0x65C`; the native transfer base is the former. Slot zero is a sentinel. This distinction matters when interpreting raw captures, even though the stride is the same `0x490`.

Independent instruction anchors establish the actual native inputs. `LEA` at `0x220C2` resolves the first hashed interval to `0x67E8F74`. `LEA` at `0x2209A` resolves the temporarily masked word pair to `0x67E9304`. The record transfer `LEA` at `0x157AE` resolves to `0x67E8A58`. Relative to wire record 1, these are respectively `0x8C` and `0x41C`; relative to the typed GameUnit they are `0x88` and `0x418`.

The unit checksum scans IDs 1..9999, hashes `0x404` bytes from wire `+0x8C` with eight bytes at wire `+0x41C` zeroed, hashes the independent 1000-byte path, and adds uint32 fields at wire `+0x3C`, `+0x40`, `+0x44`. The helper `0x78E0` sign-extends input bytes while assembling words, rotates the accumulated sum left by one between complete words, and uses uint32 wraparound. Native mask writes are restored before the builder returns.

Consequently GameUnit's `r_GlobalId` at typed `+0x94` is wire `+0x98`, and `r_UnitSelected` at typed `+0xAE` is wire `+0xB2`. The older Surrender audit describes typed offsets; those must not be applied directly to a Chore-56 wire record. Its historical traces are not rewritten.

## Logging and dispatch boundaries

The timeout branch in `0x1BCF0` calls `0x1A4A50` with the string `SyncEvent - Forced run`. In this native image, `0x1A4A50` contains `C2 00 00` (`RET 0`) and produces no output. Presence of the string/call does not establish a log file. The older Chore dossier's statement that this path logs must be qualified accordingly for this image.

The table dispatches in pending execution, local pack, local immediate execution, remote measure and remote immediate execution share the no-explicit-argument handler ABI. The local immediate dispatch has an incoming branch to `0x23B98`; a 14-byte patch starting at `0x23B94` would span that target. The predecessor block `0x23B85..0x23B98` ends exactly at that boundary.

Rechecked during the 2026-10-30 review: Chore 56 at `0x15710` changes the manager phase from 1 to 0 in its pack branch before calling the field helper `0x1F5F0`; its fifth helper argument remains 0 for packing and 1 for unpacking. The manager phase observed inside a helper call is therefore not sufficient to classify the originating dispatch. The regular scheduler `0xD1AD0` calls the checksum builder with argument 0, while Chore 54 at `0x15170` calls it with argument 1. Both calls can refer to the same simulation tick; their diagnostic checkpoints must retain their different execution contexts.

## DesyncTest evidence [mod integration]

`Testmods/DesyncTest/UpdateToNewDLL.md` records all ten observed spans, their ABI, the hash binding and the intentionally unavailable unknown-image data fallback. `tools/Audit-Native.py` reads the installed PE and the hash-selected raw xref export, validates instruction boundaries/incoming edges and independently decodes the three layout anchors above. The semantic query entry remains the source for function/control-flow inspection.

Production inline generators for the six dispatch/timeout blocks were executed in Windows x64 fixtures; external callees/data were isolated at their explicit boundaries. The native position-independent hash helper was also executed against random signed-byte inputs and compared with the production managed implementation. These checks do not prove Unity startup, live locking, co-installed hook behavior or multiplayer correctness; those remain runtime acceptance work. Initial evidence is retained under `.work/a/desync/001`, with further build-specific evidence locations in the package's build proof.

## Synchronous native Chore67 completion, 2026-12-03 [Vanilla facts]

Confidence: **confirmed-static**, from the complete relevant queue/handler control
flow on the freshly rehashed canonical DLL
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
This establishes call ordering, not a new two-PC runtime acceptance or a maximum
execution time.

The host acknowledgement scheduler `0x28160` reaches the local queue call for
opcode67 at `0x281B5`, both after normal acknowledgements and after its kicked-peer
acknowledgement synthesis. The queue entry `0x23990` calls `0x20950` to select one
of the500 pending slots and `0x7490` to initialize its payload. It sets transfer
phase1 and invokes the opcode handler through table `0x2C7A30`.

For opcode67 the handler is `0x16E40`. Its common prefix clears the current slot's
scheduled tick at `0x8624F18 + slot*0x500` and its payload length. The PACK branch
observes transfer phase1 at `0x85F8FEC`, changes it to0 and returns. Consequently
`0x23990` takes its immediate branch after PACK: it first copies the outgoing
record through `0x23800`, then executes the same handler locally in phase0, and
finally clears the slot through `0x1DDB0`. The outgoing-buffer chain
`0x23800 -> 0x19D3C0 -> 0x1A8EE0` copies data; it does not call the managed Steam
sender or enter another game update.

The phase0 body of `0x16E40` resets repair state `0x85750CC` and related repair
fields. Its remaining work drains and rebuilds queued message-list nodes via
`0x238C0` (with deque growth through `0x1C700`), updates those nodes' wall-clock
receipt timestamps using `timeGetTime`, and releases temporary storage. These
allocation/copy/list operations do not advance the native map tick. The full
successful call closure of `0x23990` for opcode67 and of `0x16E40` has no edge to
`DLL_RunTick` (`0x86680`) or the native game-time update loop. Therefore another
simulation tick cannot be interleaved by this native synchronous completion call.

Reproduce the evidence with `query.ps1 function` for the RVAs above using the
current manifest. Function raw hashes: `0x23990` (561bytes)
`A231FF2B25C2F58423BD3AEFDFD6707C29140E5068531F2FB78F9F835A729CEC`;
`0x16E40` (729bytes)
`85F2836699E44DD7DC4D7A43BACA85CAE2D4AAD54FAC58075F20048F6683AB9A`;
`0x28160` (419bytes)
`45403327639D92D81D9FC5739125F6D6E14F3E910A0782FBB3656225C4A42CC8`.
The conclusion applies to this audited normal native path; it does not describe
foreign hooks invoking nested engine runs, arbitrary manually fired callbacks,
allocation failure, or another game binary.

### APIShared publication and tick callbacks [mod integration]

APIShared's `MultiplayerResyncDataNativeRuntime.OnHostQueue` publishes prepared
records through `AllowHostCompletion` before calling this synchronous
`0x23990(manager,67)` under the same engine monitor and native caller thread.
`MultiplayerResyncNativeRuntime.OnComplete` wraps the phase0 handler and publishes
`MultiplayerResyncEvents.Registry.Complete` after the original returns, before the
queue call returns. It additionally verifies immediate return to repair state0.
Thus its successful host commit-to-completion window cannot contain an actual
native tick publication from this path.

The canonical local Extender connects `GameTimeManagerAPI.OnTick` to
`StrongholdFrameProvider.OnGameTick`. `BulkTimeDetours` invokes the frame provider
from its `c_game_handle_time_stuff` context hook in the native game-update loop;
that loop is absent from the completion closure above. APIShared's
`SimulationTickRegistry` also suppresses duplicate or older native map ticks in
the same session. These consumer wiring facts are separate from the Vanilla
queue evidence and do not establish multiplayer acceptance of a particular mod.

## Candidate hold boundaries for mod-only repair, 2026-12-13 [Vanilla facts]

Static inspection on the same native SHA-256. In `DLL_RunTick` (`0x86680`),
the branch evaluates the network barrier `0x1BCF0` before using
`mpFrameSkip` to skip `0x24E80` and the due command list `0x1F7E0`.
The function still calls `0xCDE60` with that flag and pumps the incoming
queue through `0x23620`. Its `0x23F10` receive path can execute a command
with zero scheduled time immediately. The normal barrier has a forced-run
timeout. A flag that skips the due list alone therefore provides no
guarantee that all gameplay mutations and barrier state are frozen.

`DLL_RunTick` also calls the outgoing heartbeat producer `0x1CD20`. In the
managed export with hash prefix `BC8B6A39`, `Platform_Multiplayer` updates
`lastTimePacketRecieved` on native opcode 0 and checks it against its
connection timeout outside the native resync/save interval. Holding the
whole engine run prevents map-tick execution through that entry and also
prevents it from producing these native heartbeat records. A separate
managed message exchange does not satisfy that heartbeat condition.

The separate `paused` argument bypasses the `0x1BCF0`, `0x24E80`,
`0x1F7E0`, `0xCDE60` and `0x23620` calls in the guarded RunTick block,
while execution still reaches `0x1CD20`. `DLL_ReceiveChore` (`0x86480`)
normally appends the incoming record via `0x23E70` without executing it.
That FIFO has an overflow branch. The RunTick input and autosave checks
(`0x8C5F0` and `0x1F6E0`) precede the pause test. The autosave check can
queue Chore 39 from elapsed wall time. `Director.SetPausedState(true)`
also declines the ordinary multiplayer request in managed Vanilla.
These observations make `paused` different from `mpFrameSkip`; they do
not establish a safe autonomous common hold or a bound on delayed input.

## Native price and AutoTrade coverage, 2026-12-13 [Vanilla facts]

The checksum vector builder `0x22020` hashes 18 blocks of `0x73B7` bytes
starting at RVA `0x37ED314`. Selector 0 includes the full native market
table at RVA `0x37ED9C8`, offset `0x6B4`. Selector `0x14` hashes `0x465`
bytes at RVA `0x3899BC5`, covering the per-good AutoTrade arrays. The
comparator at `0x251F0` can queue Chore 61 for a mismatching selector and
the Chore handler at `0x15C60` transfers the corresponding range. The
adjacent per-player AutoTrade pause bytes are outside that range and are
zeroed by the native repair lifecycle. The global setup permission at
RVA `0x87ECAC0` is separate from those arrays and price cells.

## Native resync start and empty category set, 2026-12-13 [Vanilla facts]

Confidence **confirmed-static** for the rehashed native image named above.
Line anchors refer to `exports/semantic-decompiled-functions.c`. The branch
and dispatch-table addresses were also checked in the canonical PE.

### Regular reports and trigger

`0xD1AD0` calls `0x27C50` on advancing multiplayer ticks when native mode
`0x8574B90` is neither 0 nor 99. On exact multiples of 200 map ticks the
same caller invokes `0x22020(manager, 0)` **after** `0x27C50`
(lines 122480–122493). The builder replaces the local sender's 32-bit
aggregate and sampled map tick in `manager + 0x14D0C0 + slot*4` and
`manager + 0x14D0E4 + slot*4`. It can spend a probe decrementing the native
counter `+0x279FA4` instead (lines 20017–20027, 20556–20561). The ordinary
report is Chore 12, table `0x2C7A30` entry 12, handler `0x104C0`. Its PACK
uses the local native slot, and phase 0 overwrites the corresponding fields
for the executing native sender via `0x1F5F0` (lines 10796–10814). The
aggregate and tick are each full DWORDs. The additional two-byte report
field precedes them in the wire body. A slot keeps its latest report as
received, so peer rows can refer to different sample ticks.

`0x27C50` requires `+0x279FA4 == 0`, then clears `+0xDA8`. Native slots
1 through 8 are eligible when `manager + 0x8B0 + (slot-1)*4` contains a
nonnegative native roster entry in ordinary operation (the comparison is
specifically `!= -1`) and `manager + 0x2786A4 + (slot-1)*4` is zero.
`0x284E0` can set that exclusion word while scheduling remote removal,
before the roster cell disappears. The exclusion DWORD is separate from
the kick byte at `+0x919 + slot-1`. The first eligible row supplies the
reference. Only the native host (`0x8574CC0 != 0`) with `+0xE04 == 0` can
schedule repair. `DLL_RegisterMultiplayerUser` sets the local native host
flag from `playerID == 1` (lines 78250–78269). This role says nothing by
itself about the managed authenticated Steam roster.

The first pass checks every eligible row for a nonzero aggregate and a
sampled tick of at least 10. The second pass selects a differing aggregate
only on a row whose tick equals the reference tick (lines 23282–23342).
`0x27D47` branches to the success tail `0x27D5F` for such a mismatch.
The exhaustion epilogue at `0x27D54` can therefore mean all rows matched,
some were sampled at different ticks, or there were no eligible rows.
Early exits use the distinct epilogue at `0x27DC7`.

The success tail conditionally clears `+0x14D02C` and sets `+0x370BFC` to
30, calls `0x23990(manager,54)` at `0x27D80`, sets the pending-request
latch `+0xE04` at `0x27D85`, and clears both 8-DWORD ACK arrays (`+0x2759B8`
and `+0x2759DC`). The slot allocator `0x20950` visits at most 500 entries
looking for signed state zero or at least 10. On exhaustion it still
returns a slot, so `0x23990` can overwrite an active entry
(lines 19104–19116, 20689–20712). Chore 54 PACK adds 30 to the selected
slot's scheduled tick. Phase 0 of `0x15170` enters repair state 10 and
takes a fresh native repair census via `0x22020(manager,1)`
(lines 12723–12745). The due-list tail can still execute later commands
in that same selection pass. See [AI Market lifecycle](AI_MARKET_LIFECYCLE.md)
for a concrete case.

### Native continuation with zero flags

The host state-10 scheduler `0x27960` waits for Chore 100 from its roster
and computes all 14 category flags at `manager + 0x14D34C`. It resets each
flag before comparison and always sends Chore 101 after the comparisons
(lines 23137–23261). Equal category reports at this repair boundary leave
all flags zero. Regular report equality is weaker than that result because
the ordinary report collapses the categories into a single aggregate and
precedes the repair boundary. The state-10 roster checks occupied native
rows even when the earlier `0x27C50` exclusion word had skipped one.

`0x26D30` waits for the detail ACK, skips the category-gated detail work
when all flags are zero, initializes the subsequent cursors/ACKs, enters
state 2 and sends Chore 90 (lines 22585–22598, 22646–22653, 23116–23131).
State 2 in `0x251F0` gates the sector work on the reported flags and then
queues Chore 55 at `0x262CE` and sets state 3 even with no sector batches
(lines 21576–21613, 22262–22271). Chore 55 still transfers fixed globals
including the map tick and refreshes native map/pathing state
(lines 12757–12819). Native acknowledgements then reach `0x28160` and
Chore 67 as in an ordinary repair. Phase 0 of `0x16E40` clears both the
repair state and the request latch (`0x8575124` = manager `+0xE04`)
(lines 13701–13703). An empty sector set thus still follows the real
repair lifecycle and may have native side effects.

### APIShared trigger candidate and release checks [mod integration]

The two candidate approaches have different synchronization boundaries.
A separate mod-only hold would need to coordinate its own ingress, ticks,
heartbeat and queue limits. The [hold audit](#candidate-hold-boundaries-for-mod-only-repair-2026-12-13-vanilla-facts)
records the native pause, autosave and input limitations. Starting the real
native route instead reaches the existing Chore 54/67 gates and preserves
Vanilla's own category choice and side effects.

The `0x27D54` path and `0x27D5F` success tail identify where Vanilla's
natural decision can be distinguished from a managed request. The
epilogue covers only 11 bytes, through `0x27D5E`. The installed
RedBird `X64InlineHook` needs at least 14 bytes and displaces 17 here,
including the natural mismatch entry at `0x27D5F`. A true five-byte near
jump can preserve both continuations. The dormant branch replays
`mov rbx,[rsp+0x30]` and returns to `0x27D59`. The armed branch crosses
to `0x27D5F` while RBX still holds the manager, EDI is zero and the native
Win64 frame remains intact. A replacement at the caller's CALL cannot
enter `0x27D5F` directly because it lacks that frame. Native checksum rows
and category flags stay under Vanilla ownership.

A private executable copy of `0x27C50` from the canonical PE was exercised
with the five-byte branch, an isolated manager and a recording stand-in for
`0x23990`. Equal reports used the normal return when unarmed and ran the
native start tail once when armed, including the latch, both ACK arrays and
the catch-up adjustment. A real differing aggregate took the untouched
native branch ahead of the relay. Mixed report ticks with no request,
the native inhibit counter, an existing start latch and the non-host flag
each left the queue untouched. The test did not publish a live patch or
exercise the original queue, network, Steam roster or native apply phase.

A candidate admission must run on the native host under the same engine
monitor, retain Vanilla priority, and revalidate the current managed
attempt against the map/session, authenticated Steam-to-native slot
mapping, native occupied slots, exclusion words and outstanding kicks.
Every admitted peer must have a fresh nonzero native report for the same
explicit checkpoint tick. The vanilla epilogue alone cannot establish
this. The active repair state and native start latch must be clear, and
the audited free-slot check must precede the one enqueue under that
monitor. Keep elective attempts off the native 200-tick boundary unless
the follow-on Chore 12 also has capacity. Chore 54 re-evaluates native state at Apply, so emerging
native differences can still get their normal sector repair. Suppressing
a concurrent legitimate Vanilla request would lose that protection.

An alternative with no new patch site uses the existing engine-run owner
and the bound `0x23990` QueueCall. It must observe an actual advancing
native tick after the successful outermost run. The public End observer
also runs on exceptions, no advancement and nested calls, so it cannot
supply that witness alone. Defer while `+0xDA8` or `+0x14D02C` is active.
Validate the live native modes, physical issuer at `+0x36FA50`, positive
scheduled tick and outbound queue behavior. The native start tail's
pending latch and both ACK arrays must be set as part of the one enqueue.
This route runs after inbound drain, heartbeat and the current MPChores
buffer export at `0x1A3DA0` (`DLL_RunTick`, lines 78602–78605).
`0x23990` appends to the next output buffer through `0x23800` and
`0x19D3C0`. Live qualification must establish that this next buffer
reaches the client and both peers execute the same Chore 54, with the
same issuer, command ID and scheduled tick. A post-enqueue ambiguity
cannot be retried blindly because the native queue has already mutated.

Open runtime verification on real peers includes a managed-only mismatch
with zero sector flags traversing Chores 54/55/67 once, no trigger on a
mixed or stale sample, a natural native mismatch winning a simultaneous
request, and defer/retry behavior near queue saturation, disconnect and
session teardown. Measure input/heartbeat and repair-gate timing with
the actual Extender and co-installed hooks. Static evidence above does
not establish a live automatic trigger or its compatibility.
