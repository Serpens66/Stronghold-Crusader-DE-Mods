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
