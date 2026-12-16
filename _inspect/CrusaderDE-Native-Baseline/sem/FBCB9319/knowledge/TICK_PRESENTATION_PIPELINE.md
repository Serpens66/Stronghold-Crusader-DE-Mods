# Tick scheduling and presentation export [Scope: Vanilla]

## 2026-12-13 static audit

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` matches CURRENT and the selected semantic data. Installed managed SHA-256 `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789` matches the managed export. Evidence consists of the installed PE call bytes and disassembly, the hash-bound [native decompilation](../exports/semantic-decompiled-functions.c), and the managed [Director](../managed/BC8B6A39/decompiled/Director.cs), [EngineInterface](../managed/BC8B6A39/decompiled/EngineInterface.cs), [MemoryBuffers](../managed/BC8B6A39/decompiled/MemoryBuffers.cs), and [GameMap](../managed/BC8B6A39/decompiled/GameMap.cs) exports. Addresses are RVAs, with preferred VA = RVA + 0x180000000.

### Tick admission and backpressure

- **Confirmed, static.** `Director.MyFixedUpdate` is a `System.Threading.Timer` callback. When running and unpaused it increments `FramesToProcess` by one, then handles pending timer changes and calls `UpdateMultiplayer(false)`. The simulation thread sets `InEngine`, decrements the queue and increments its local `simTickCount` before calling `EngineInterface.run(flag)`. The counter operations are plain increments/decrements. `EditorDirector.updateTick()` follows the run for an unskipped attempt.
- **Confirmed, static.** `run` first takes a free output buffer and returns zero before its monitor and `DLL_RunTick` if none exists. The consumed request has no retry in Vanilla. `simTickCount` therefore includes attempts that did no native work. In steady state, with this path and one buffer per run, the six-slot pool plus the three-buffer limit per `Director.Update` gives a producer ceiling of at most three buffers per Unity update, with temporary headroom from the pool. Actual simulation work can run below that ceiling.
- **Confirmed, static.** `SafeToSave` requires `FramesToProcess <= 0` and `!InEngine`; success sets local pause and preserves the previous pause for `FinishedSaving`. A waiting save can time out before opening its output. See [save writer routes](SAVE_WRITER_ROUTES.md#managed-save-gate-and-trail-setup-strings).
- The [engine presentation bridge audit](ENGINE_PRESENTATION_BRIDGE.md#2026-12-13-tick-scheduling-input-snapshot-and-render-buffer-ownership) covers additional Vanilla paths such as `forceEarlyEngine`, input handoff and a render exception stranding a buffer.

### Native display generation inside DLL_RunTick (0x86680)

| Call RVA | Installed bytes | Target / behavior |
|---|---|---|
| 0x8688A | `E8 51 D6 11 00` | 0x1A3EE0, opens the display generation after 0x1A45D0 binds the caller buffer. |
| 0x86A68 | `E8 F3 B2 FB FF` | 0x41D60, walks the visible map, emits display records and stamps visible items. Sole direct caller in this image. |
| 0x86AB2 | `E8 79 69 11 00` | 0x19D430, emits removal records and invalidates stored display hashes for previous-list entries without this generation's stamp. |
| 0x86B9B | `E8 A0 EE 06 00` | 0xF5A40, writes radar pixels and the minimap click table. See [radar pass](RADAR_PASS_F5A40.md). |

- **Confirmed, disassembly/static.** At 0x1A3EE0, writer `0xA98820` gets two qword resets at +0x102DA78 and +0x102DA80. For a positive count at +8, 0x1A8EE0 copies count × 42 bytes from writer +0x10C9E8C to the bound destination. The routine also increments generation +0x102DA6C, marks +0x102DA74 and flips/resets six lists for the new generation. The visible writer and previous-list removal use the same generation. Skipping the middle call alone leaves the removal pass able to delete previous visible entries that never received a stamp.
- **Confirmed, disassembly/static.** The renderer also consumes transient state. Its tail calls 0x41D10 at 0x4570C, clearing per-tile heads, list links and restoring the count at view +0x622248 to 1. The writer 0x417A0 appends only while that counter is below 250. Omitting the renderer also omits this cleanup, so draws can carry over across engine steps and later appends can hit the cap. The renderer tail also clears the cursor kind and visible tiles consume temporary overlay data. See [move release and visible renderer](MOVE_COMMAND_RELEASE.md).
- **Confirmed, static.** The unpaused world path 0xCDE60 runs earlier. Dialogue/audio paths run between view export and object removal. PlayState/selection export at 0x19D960 follows removal and precedes radar. The final display-record count and writer reset are separate from the generation opener; see [situational unit audio](SITUATIONAL_UNIT_AUDIO.md).

### Managed consumption

- **Confirmed, static.** `run` allocates the return byte array, calls `Deserialize<PlayStateReturnData>` (unmanaged temporary and marshal), then builds a `PlayState` with `CopyPlayStateStruct` and publishes it with the buffer. `processTestMap` performs a scenario reset per invocation, consumes the ordered 21-short records and passes the buffer state to `GameData.setGameState`. The radar upload uses the last delivered radar array per update. A coalescing design must consider both per-record actions and per-buffer state and callbacks.

## 2026-12-16 managed IL audit

The installed `BC8B6A39…` assembly has the plain queue increment in
`MyFixedUpdate` at IL 0019, before the timer period change and the call to
`UpdateMultiplayer(false)`. The conditional increment in `forceEarlyEngine`
also stores at 0019. The start and stop methods reset the same field.
`runSimTickTest` loads the queue at 0049, branches to its idle path at 004F,
then publishes `InEngine` at 0056 and decrements the queue at 0064. The
backedge at 0157 enters before that queue check. The normal worker finishes
the iteration by clearing `InEngine` at 0144.

`Director.Update` claims its reader at 0034, invokes `processTestMap` and
`SendChores` at 0062 and 0072, releases the slot at 007D and invokes the
per-buffer HUD checks at 0087. The actual three-buffer limit is the compare
at 009E–009F. The call to `processTestMap` can set `lastRadarMap` before
later command processing throws. The reader release precedes the final
`ApplyRadarMap`, so keeping a pooled array as an upload reference extends
its lifetime past the reader's ownership.
