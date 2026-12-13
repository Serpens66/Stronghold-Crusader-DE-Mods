# Chore transport buffers and per-frame handoff [Scope: Vanilla]

## Identity and evidence (2026-12-13)

**Confirmed-static on native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.** Addresses are RVAs at preferred image base `0x180000000`. Managed facts refer to installed `Assembly-CSharp.dll` SHA-256 `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`. Both installed hashes were checked. No game, native DLL code or ingame test was executed.

Evidence: actual Binary Ninja Free 6.0.10905 Pseudo C/disassembly in [transport-evidence.json](../binja/transport-evidence.json) and [transport-supplement.json](../binja/transport-supplement.json), existing semantic Ghidra exports, and independent installed-byte disassembly/reference inventory in [transport-crosscheck.json](../binja/transport-crosscheck.json). The first BN lookup of `0x23C30` failed while analysis was pending; the supplement contains successful function text. The supplement's `0x19CE70` Pseudo C reports pending analysis: its reset edge is established by its complete machine instructions and the independent byte check, not by accepting that warning as completed analysis. This is a bounded transport audit, not a whole-image analysis or malformed-input security audit.

Managed source references below are the hash-bound baseline decompilation under `managed/BC8B6A39/decompiled/`. Existing [CHORE_SYSTEM.md](CHORE_SYSTEM.md) describes wider Chore framing/scheduling; [CHORE_RLE_CODEC.md](CHORE_RLE_CODEC.md) describes compressed inner payloads. Those inner formats are distinct from the outer transport records here.

## Native function closure

| RVA | Bytes | Role |
|---|---:|---|
| `0x86480` | 57 | `DLL_ReceiveChore`; ordinary append and special sentinel query |
| `0x23E70` | 146 | Append outer receive record |
| `0x23C30` | 88 | Borrow next receive record; advance read cursor |
| `0x23620` | 478 | Network receive drain and cursor reset |
| `0x211A0` | 2372 | Manager initializer; clears receive write count |
| `0x19D3C0` | 108 | Append outgoing record and replace trailing sentinel |
| `0x19D010` | 21 | Reset outgoing cursor and negative sentinel |
| `0x1A3DA0` | 22 | Copy outgoing snapshot to caller-provided storage |
| `0x19CE70` | 29 | Per-frame state reset; tailcalls `0x19D010` |
| `0x86680` | 2290 | `DLL_RunTick`; copies outgoing snapshot before reset |
| `0x1A4A30` | 3 | Overflow logger target, `RET 0` only |

The compact cross-check pins these spans by SHA-256. Exact memory-reference scanning found the receive write-count initializer at `0x21287`, drain reset at `0x237EF`, and append writes at `0x23EC7`, `0x23EDC`, `0x23EF1`; receive read-cursor reset is at `0x23631`, advancement at `0x23C73`. Outgoing cursor references are reset `0x19D010`, append read `0x19D3CF`/write `0x19D40E`, and snapshot read `0x1A3DA0`. This is a known exact-reference inventory; derived-pointer, bulk-memory and other alias writes are not universally excluded.

## Incoming append and drain

For ChoreManager base RVA `0x8574320`, receive storage starts at manager `+0x27B804`. Signed 32-bit write count is at `+0x36FA44`, read cursor at `+0x36FA48`. The storage-start-to-write-count distance is `0xF4240` (1,000,000 bytes); this is a layout observation, not an independently proven array-allocation or arbitrary-input safety contract.

`0x23E70` takes manager in RCX, signed payload length in EDX, source pointer in R8 and sender byte in R9B. With write count `w` and length `n`, its actual signed 32-bit `SUB`/`CMP`/`JLE` admits `w <= 999990 - n` (`0x23E7D..0x23E93`). The rejected path tailcalls `0x1A4A30` without changing the queue. That target is only `RET 0`; the nearby string **does not produce an overflow log** in this binary.

For ordinary nonnegative lengths and nonwrapping arithmetic, an accepted record writes:

| Relative to receive storage + old `w` | Meaning |
|---|---|
| `0..3` | signed little-endian payload length `n` |
| `4` | low byte of supplied sender ID |
| `5..5+n-1` | copied payload bytes |

It then leaves `w' = w + n + 5`. Equality in the admission comparison succeeds: for example `w=0,n=999990` yields `w'=999995`; one more payload byte is refused. These are arithmetic consequences of the instructions, not executed native boundary fixtures. The helper has no independent nonnegative-length, pointer, minimum-packet-size or source-allocation check. Such conditions remain caller preconditions; the signed comparison alone is not an untrusted-input validator.

`0x23C30(manager, senderOut, lengthOut)` returns null when signed read cursor `r >= w`. Otherwise it writes stored length to `lengthOut`, sign-extends the stored sender byte to `senderOut`, advances `r` by `n+5`, and returns a borrowed pointer to the payload at receive storage + old `r` + 5. It does not move bytes, compact the queue, subtract from `w` or validate record completeness. This is a linear batch, not a ring buffer.

`0x23620` clears `r` before its mode test. Modes 0 and 99 return without draining or clearing `w`. Other modes repeatedly pop and dispatch records, then clear `w` after the drain. `0x211A0` initializes `w` to zero; its exact-reference inventory does not include a separate read-cursor initialization, which occurs at drain entry. The managed `EngineInterface.ReceiveChore` and `EngineInterface.run` paths both take `threadLock`; this establishes their intended serialized native access, not thread safety for arbitrary direct native callers.

The parser seeds manager `+0x84CC0` with 180000 before/after each pop. **That value is not a capacity argument enforced by `0x23C30`: the helper overwrites it with the record's stored length.** The following parser copy uses the returned record length. Thus the RLE decoder's 180000-byte output ceiling, the nominal parser length seed, the receive batch admission bound and the managed output-array size are separate facts. Their presence does not establish a universal 180000-byte incoming-record validation rule.

## DLL receive sentinel and return value

The ordinary `DLL_ReceiveChore(playerID,data,length)` path rearranges arguments and tailcalls the append helper. Only the conjunction `playerID == -1 && length == -1` takes the special branch; its data pointer is unused. When manager `+0xDAC` is nonzero, this branch clears `+0xDAC` and `+0xE04` and returns zero; otherwise it returns -1. This is a special query/reset contract, not an end-of-FIFO record.

The ordinary append path does not define a boolean acceptance acknowledgement: successful execution propagates the copy helper's result, while refusal reaches a bare logger stub. The managed wrapper ignores the declared Int32 result. Do not interpret that ordinary return as a reliable accepted/dropped count.

## Outgoing framing and snapshot lifetime

Outgoing storage starts at RVA `0x9A4450` (`B`); signed 32-bit cursor is at `0xA98690` (`C`). Their distance is also 1,000,000 bytes. Reset `0x19D010` sets `C=4` and stores `0xFFFFFFFF` at `B`, representing an empty list with its four-byte terminator.

`0x19D3C0` takes signed length in EDX, payload pointer in R8 and destination byte in R9B; RCX is not consumed by its body. It writes length at `B+C-4`, destination at `B+C`, payload at `B+C+1`, sets `C'=C+n+5`, and writes the next `0xFFFFFFFF` terminator at `B+C'-4`. Consequently the first actual record starts at `B`, not `B-4`; `C` counts the complete current byte stream including its trailing four-byte sentinel. The inspected append body has no local capacity test. Adequate storage, record validity and caller-side bounds remain preconditions; a full producer-limit/security analysis was not performed.

`0x1A3DA0` copies exactly signed `C` bytes from `B` into its RDX destination. In `DLL_RunTick`, the outgoing snapshot call is at `0x86F0A`, followed by reset `0x19CE70` at `0x86F16`. That helper tailcalls `0x19D010`. The earlier PlayState serialization call `0x19D960` at `0x86ACE` is separate. Therefore the caller receives a byte copy before native storage is reset, not a borrowed pointer into the subsequently reset native stream. The initializer also calls `0x19D010`.

## Managed handoff and sending

- [MemoryBuffers.cs](../managed/BC8B6A39/decompiled/MemoryBuffers.cs): the constructor currently creates six pool entries, each with its own `MPChores = new byte[1000000]`.
- [EngineInterface.cs](../managed/BC8B6A39/decompiled/EngineInterface.cs): `run` locks `threadLock`, pins the chosen free buffer's `MPChores`, and passes it as the thirtieth `DLL_RunTick` parameter. `ReceiveChore` pins its incoming byte array under the same lock.
- [Director.cs](../managed/BC8B6A39/decompiled/Director.cs): when processing a completed frame while `SimRunning`, it calls `GameMap.processTestMap`, then `SendChores(nextBufferToRender.MPChores)`, then returns the buffer to the pool. Sending consumes that frame's copied snapshot.
- [Platform_Multiplayer.cs](../managed/BC8B6A39/decompiled/Platform_Multiplayer.cs): `SendChores` returns immediately when `MPGameActive` is false. Otherwise it walks signed Int32 lengths until a **negative** length; zero is not its terminator. Destination byte zero broadcasts, another ID targets one player. It sends `length` bytes starting at record offset +5 and advances by `length+5`. An increment-before-check guard permits at most 10000 loop iterations with record processing. This guard is distinct from byte capacity and packet validity. Its opcode-specific resync/UI state updates do not alter this outer layout.

No live send, queue overflow, malformed record, concurrency stress or multiplayer delivery was exercised. The six-buffer pool and 10000-iteration guard are verified implementation observations of the named managed hash, not promises for future versions.
