# Chore compressed wrapper and byte-run codec [Scope: Vanilla]

## Identity and evidence (2026-12-13)

**Confirmed-static on native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.** All addresses below are RVAs in the canonical installed `CrusaderDE.dll`; preferred image base is `0x180000000`. Compare the installed hash with `CURRENT.json` before reuse.

This bounded feature audit cross-checks existing Ghidra exports with independently decoded installed PE bytes and actual Binary Ninja Pseudo C/disassembly captured in [codec-evidence.json](../binja/codec-evidence.json) and [codec-supplement.json](../binja/codec-supplement.json). The selected published Ghidra analysis did not select the five leaf codec routines for flow analysis; their existing decompilation alone did not document this contract. The initial BN capture failed the `0x4D70` information lookup and `0x5040` decompilation; the supplement contains successful retries. BN did not recognize `0x9DD0` and `0x1EEB0` as functions: the supplement preserves their raw bytes, independently decoded as the tailcall thunks below. Full-image BN analysis was still in progress; these captures establish only the named targets, not a completed whole-DLL audit.

No game/native DLL code, ingame tests, or native fixture was executed for these conclusions. Static byte examples below are derived expectations, not runtime observations. Existing [CHORE_SYSTEM.md](CHORE_SYSTEM.md) remains the source for broader outer framing, scheduling and historical runtime evidence.

## Function and reference closure

| RVA | Byte span | Role and confirmed edges |
|---|---|---|
| `0x4D70` | 79 | Literal-span scanner; call at `0x50BB` |
| `0x4DC0` | 42 | Equal-byte run scanner; call at `0x5091` |
| `0x4F50` | 27 | First-three-equal predicate; call at `0x5077` |
| `0x4F90` | 169 | Decoder; tailcall at `0x9DF6` |
| `0x5040` | 226 | Encoder; tailcall at `0x9DDF` |
| `0x9DD0` | 20 | Encoder argument shuffle, fixed encoded-output capacity `180000`; tailcall from `0x1EEC6` |
| `0x9DF0` | 11 | Decoder argument shuffle; call at `0x1F6AE` |
| `0x1EEB0` | 27 | Encoder argument shuffle; upstream reachability unresolved |
| `0x1F690` | 65 | Decode into manager temporary, then copy returned byte count; call at `0x23704` |
| `0x23620` | 478 | Incoming loop, detects opcode `125` (`0x7D`) and reconstructs normal inner Chore |

No direct rel32 caller of `0x1EEB0`, absolute image pointer, or obvious RIP-relative LEA reference to that entry or `0x9DD0` was found in the bounded reference search. This does not prove dead code or identify an active outgoing compressor path. The five codec leaves are not PE exports. The incoming compressed path is statically reachable independently of that unanswered outbound question.

`0x9DD0` ignores incoming RCX, moves RDX source to RCX, R9D input length to EDX, preserves R8 destination and sets R9D to `0x2BF20`, then jumps to `0x5040`. `0x1EEB0` takes EDX length, R8 source, R9 destination, installs the otherwise unused global `0x34A9C50` argument and tailcalls `0x9DD0`.

`0x9DF0` moves incoming RDX block pointer to RCX and R8 destination to RDX, then jumps to `0x4F90`. Its EAX result propagates: `0x1F690` consumes it as the count passed to copy helper `0x7140`, which sign-extends the count and tailcalls `0x1A8EE0`. An existing Ghidra `void` rendering of the wrapper must not be used to discard that result. This is a register/dataflow fact, not a verified public C prototype or signedness declaration.

## Block and packet format

The block starts with a **little-endian signed 32-bit total encoded byte length, including its own four-byte header**. It is not the decoded length. Packet control byte `c` has count `n = c & 0x7F`:

| Control | Encoded packet | Decoded bytes |
|---|---|---|
| `0x00..0x7F` | control, then `n` literal bytes | Those exact `n` bytes |
| `0x80..0xFF` | control, then one value byte | Value repeated exactly `n` times |

Counts are exact, with maximum `127`; neither branch adds one or applies the standard PackBits signed-control rule. Calling this standard PackBits would produce incompatible bytes. Encoder packets are nonempty; decoder control `0x00` emits nothing and advances one byte, while `0x80` emits nothing and advances two bytes (without needing to read the unused value).

## Encoder and scanner boundaries

At `0x5040`, RCX is source, EDX signed 32-bit input length, R8 destination, R9D signed 32-bit encoded-output capacity. EAX returns total encoded bytes on success or error bit pattern `0xFFFFFFFF`. The written count starts at four (`0x5063`). Success writes this count to the destination header at `0x50FD`; the failure branch at `0x511B` leaves the header unwritten and does not roll back earlier packet bytes.

`0x4F50` reads no source bytes for lengths below three; otherwise it returns one exactly when the first three bytes match. Thus lengths one and two use literals, and three equal bytes use one repeat packet. `0x4DC0` returns the equal prefix length capped at 127. Its entry reads the first source byte even for a nonpositive direct-call length; the encoder calls it only after the three-equal predicate succeeds.

`0x4D70` returns lengths below three directly without byte reads. Otherwise it scans from index two, stopping at input end, index 127, or the third equal byte of a triple. It returns that third-byte index, **not** the beginning of the run: the literal prefix can retain the first two bytes of a later run. For example, `ABBB` becomes literal `ABB` followed by literal `B`, rather than literal `A` plus repeat `BBB`.

The repeat branch adds two to the written count and rejects only `written > capacity` (`0x5083..0x5086`). The literal branch rejects `written + n >= capacity` before its control byte (`0x50C5..0x50C8`): success requires capacity at least `written + n + 1`. Both therefore allow an exact final fit. For nonpositive input length the loop is skipped and header/value four is written without a capacity check. A writable four-byte destination remains a caller precondition even on that path.

The encoder limits encoded output, not decoded input length. The fixed-capacity wrapper does not establish a 180000-byte uncompressed input limit; sufficiently compressible larger input could encode successfully yet exceed the decoder's output limit. A round-trip contract must constrain decoded length separately.

## Decoder limits and caller preconditions

`0x4F90` receives only source block and destination pointers. It reads/sign-extends the header at `0x4F9A`, uses source plus that length as the block end, and starts at source plus four. For ordinary valid nonwrapping addresses, a declared length at most four returns zero without packet processing. Negative lengths are not a supported framing convention.

At `0x4FC7..0x4FCD`, prospective decoded count is compared with `0x2BF20` (180000); exactly 180000 is accepted, a larger count returns EAX `0xFFFFFFFF` before the current packet copy. Any previously emitted prefix remains. There is no separate destination-capacity argument. Destination storage must accommodate the decoded result, up to 180000 bytes.

The packet loops do not check each literal/value extent against the declared block end: their next boundary check occurs after copying the packet. Correct source allocation, complete packet framing, valid pointer arithmetic and adequate destination storage are preconditions. `0x1F690` has no visible decoder-failure check before forwarding EAX to the copy helper. These are local instruction/dataflow observations; surrounding validation, malformed-network-input reachability and a security consequence have **not** been established.

## Incoming opcode 125 reconstruction

For network modes other than 0 and 99, `0x23620` obtains an incoming payload through `0x23C30` and copies it into manager `+0xEF4`, with receive maximum field `+0x84CC0` initialized/reset to 180000. If the first byte is `0x7D`, it moves the following four bytes left by one, then calls `0x1F690` at `0x23704` with compressed source manager `+0xEF9` and final decoded destination `+0xEF8`. The helper first decodes into manager `+0x2CE14` and copies the returned length to the final destination.

| Offset in compressed inner payload | Meaning |
|---|---|
| `0` | `0x7D` compressed-wrapper marker |
| `1` | Original normal opcode |
| `2..4` | Original normal 24-bit little-endian scheduled tick |
| `5..8` | RLE block's total encoded length, including these four bytes |
| `9..` | RLE packets, decoding to command ID and payload |

After reconstruction normal parsing reads opcode at manager `+0xEF4`, tick at `+0xEF5`, command ID at `+0xEF8`, payload at `+0xEFC`, and schedules through `0x23F10`. Compression therefore replaces the command-ID-and-payload body, while preserving the original opcode and tick outside the compressed block. This proves the receive-side meaning of opcode 125 on the current hash; production emission/selection of compression remains open. This audit makes no claim that save files use the same codec.

## Derived boundary examples (not executed)

Hex below includes the encoded four-byte header. `A` is byte `0x41`; `B` is `0x42`.

| Input | Expected encoded bytes |
|---|---|
| Empty | `04 00 00 00` |
| `A` | `06 00 00 00 01 41` |
| `AA` | `07 00 00 00 02 41 41` |
| `AAA` | `06 00 00 00 83 41` |
| `A` repeated 127 times | `06 00 00 00 FF 41` |
| `A` repeated 128 times | `08 00 00 00 FF 41 01 41` |
| `A` repeated 129 times | `09 00 00 00 FF 41 02 41 41` |
| `A` repeated 130 times | `08 00 00 00 FF 41 83 41` |
| `ABBB` | `0A 00 00 00 03 41 42 42 01 42` |

A literal span without a triple stops at 127; remaining bytes become a later packet. Decoder exact-cap acceptance and over-cap refusal follow from the prospective-count comparison, not from an executed 180000-byte fixture.

## Receive-length clarification (2026-12-13)

The later [transport-buffer audit](CHORE_TRANSPORT_BUFFERS.md#incoming-append-and-drain) closes the meaning of the parser's nominal 180000 value at manager `+0x84CC0`: `0x23C30` overwrites that output with the record's stored length and does not enforce its prior value as capacity. Therefore this seed does not independently bound the FIFO record or subsequent parser copy. It remains distinct from the decoder's actual 180000-byte decoded-output check. This clarification adds no malformed-input reachability or security conclusion.
