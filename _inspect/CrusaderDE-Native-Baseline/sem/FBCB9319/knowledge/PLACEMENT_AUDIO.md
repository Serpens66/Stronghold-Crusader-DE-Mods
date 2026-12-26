# Building placement audio [Scope: Vanilla]

Confirmed by Capstone disassembly of the installed CrusaderDE.dll, SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`,
and by comparison with the semantic database xrefs. All addresses are RVAs.

In the building-input routine at `0x90CD0`, the call at `0x9215E` submits
Chore 28 via `0x23990`. The next instructions reload the mapper into EAX,
put the image base in RBX, subtract 81 and compare against 66. The unsigned
branch at `0x92176` selects the default sound outside this range.
For each of the 67 in-range values the byte at `0x92D54 + (mapper - 81)`
selects a DWORD RVA from `0x92D44 + 4 * index`. The jump at `0x9218C`
reaches `0x9218E` (5 cases), `0x92195` (11), `0x9219C` (50) or
`0x921AD` (one). Only mapper 99, MAPPER_PITCH_DITCH, selects index 1 at
`0x92D66` and the target at `0x92D48`. It skips the call to `0x2940`
at `0x921A8`. The following instruction at `0x921AD` is therefore both
a return address and an independent indirect branch target. It reloads
the mapper from memory. No other branch enters the interior of
`[0x92163, 0x92176)`.

The positional sound switch at `0x921D3` covers 135 values from 176
(byte table `0x92DB8`, DWORDs `0x92D98`). Its silent path targets
`0x92224`, after the call to `0x2960` at `0x9221F`. The switch at
`0x9225D` covers 129 values from 66 (tables `0x92E64` and `0x92E40`).
Four engineer acknowledgement paths reach calls to `0x3770` at
`0x9226B`, `0x922AA`, `0x922CC` and `0x922EE`. None of the three
tables or recorded incoming branches targets the interior of
`[0x9220B,0x92224)`, `[0x9226B,0x9227C)`, `[0x922AA,0x922BB)`,
`[0x922CC,0x922DD)` or `[0x922EE,0x922FF)`.
