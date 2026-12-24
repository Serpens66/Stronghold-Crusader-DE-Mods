# Player unit-command transport and bounded attack-command producers [Scope: Vanilla]

Static audit, 2026-12-13. Canonical installed CrusaderDE.dll SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` freshly matches CURRENT and the selected semantic dataset. Addresses are RVAs, preferred image base `0x180000000`. **Confirmed static** for the listed argument writers, serialization widths, forwarding instructions and bounded producer constants. No game/native function was executed.

## Evidence and bounds

Primary Binary Ninja full serializer/stager captures and small producer windows: [target-orders-evidence.json](../binja/target-orders-evidence.json). Independent canonical PE hashes, instruction windows and indexed call inventory: [player-attack-command-transport-crosscheck.json](../binja/player-attack-command-transport-crosscheck.json). Existing Ghidra `function`/`callers` and indexed xrefs supply the stager/receiver inventory.

This closes the previously open generic transport producer question in [AUTONOMOUS_ATTACK_ORDERS.md](AUTONOMOUS_ATTACK_ORDERS.md) **for known current-image native stager callsites**. It continues [UNIT_COMMAND_PROBE_SCRATCH.md](UNIT_COMMAND_PROBE_SCRATCH.md), [MOVE_COMMAND_RELEASE.md](MOVE_COMMAND_RELEASE.md) and [PLAYER_CONTROL_CONTEXT.md](PLAYER_CONTROL_CONTEXT.md). Their target-admission, control provenance, command execution and autonomous-order facts remain separate contracts.

The large release function `0x8C5F0` has incomplete reconstructed pseudocode: its known direct call xrefs include calls absent from that pseudocode. The present conclusions use those specific canonical instruction windows and their argument-producing branches, not a claim that the entire release CFG or every UI admission predicate was reconstructed. Nor does this audit exclude indirect/computed producers, external hooks, mods or payloads supplied by another implementation. **The bounded producer set is not a receiver whitelist or universal network validation/security guarantee.**

## Opcode and command are separate namespaces

The queued **Chore opcode is `0x24` (decimal36)**. Its payload contains a separate **unit/tribe command byte** for `0x11E960`. Those numbers must not be conflated: payload command17 is not Chore opcode17 (the ordinary Move Chore), and payload command36 happens to have the same numeric value as this transport's opcode.

## Shared staging fields and serialization

Staging globals are tribe DWORD image `0x86C132C`, command DWORD `0x86C1330`, target/argument DWORDs `0x86C1334`, `0x86C1338` and `0x86C133C`.

`0x199C30` takes an ignored incoming manager RCX, tribe EDX, command R8D, first target R9D, and two stack arguments. It writes all five globals, replaces RCX with canonical ChoreManager image `0x8574320`, sets DL to opcode `0x24`, and tail-jumps to `0x23990`. The incoming command itself is not clamped to an enum domain.

The other four known literal-opcode36 stagers use the same globals/queue path:

| Stager | Stored arguments beyond tribe/command |
|---|---|
| `0x199B50` | None |
| `0x199B70` | `0x86C1334` |
| `0x199C00` | `0x86C1334`, `0x86C1338` |
| `0x199C30` | All three |
| `0x199C80` | `0x86C1334`, `0x86C1338` |

Unwritten globals are not cleared by these smaller stagers. The serializer still transfers all fields; this table does not assert zero values in unused target slots or audit every command's interpretation of them. `0x199B70` also has a later selection/audio branch; that does not alter its already staged command.

`0x12BF0` sets payload length15 and transfers **2 + 1 + 4 + 4 + 4 bytes**, through `0x1F5F0`, in the above field order. With native phase `0x85F8FEC == 1` it serializes staging values and returns. With phase0 it clears the tribe and command DWORDs before reading their 2-byte/1-byte fields, then reads the three full DWORD arguments and calls `0x199C70`. Other phase values do not take this receive/dispatch branch.

Consequently received tribe and command are zero-extended UInt16/UInt8 values; the remaining arguments retain their four-byte payload representation. There is no 32/33/37/38 exclusion or other enum whitelist inside this receiver body. `0x199C70` is a 12-byte tail wrapper: it replaces RCX with tribe manager image `0x7CC6720` and jumps to `0x11E960`, preserving tribe, command, target and stack arguments. Downstream command predicates are not replaced by this transport audit.

## Seven generic-stager callsites

All seven known direct calls to `0x199C30` belong to `0x8C5F0`. Their command values, read at the actual calls, are:

| Call site | Command byte | Concrete producer evidence |
|---|---:|---|
| `0x8F6D0` | 22 | `CMP ECX,2` rejects other values at `0x8F686`; `LEA R8D,[RCX+0x14]` at `0x8F6A2`. |
| `0x8F7E9` | 5 | `MOV R8D,5` at `0x8F7C5`; previously documented accepted Attack Here ground branch. |
| `0x8F853` | 4 | `MOV R8D,4` at `0x8F83B`; target slot must be nonzero. |
| `0x8F974` | 4 | `MOV R8D,4` at `0x8F962`; preceding target slot/global-ID equality check. |
| `0x8FB78` | 17 | `MOV R8D,0x11` at `0x8FB51`. |
| `0x8FC63` | 7 | `MOV R8D,7` at `0x8FC41`; separate eligibility/selection predicates precede it. |
| `0x8FCC3` | 6 | `MOV R8D,6` at `0x8FCA1`; separate eligibility/selection predicates precede it. |

The known generic-stager producer domain is therefore **{4,5,6,7,17,22}**. The ground Attack Here case stages the separate Move Chore before the opcode36 command5, as already documented in MOVE_COMMAND_RELEASE. This audit does not reinterpret command17 as that preliminary Move.

The windows show tribe passed in EDX, target in R9D and the following target identity/coordinate/context arguments on the stack. Examples: command4 passes a target unit identity; ground command5 passes the native target coordinates; command6/7 pass native target coordinate values and literal1000 as the sixth argument. This is bounded argument flow, not a complete target validity audit.

## Other four stager domains

The known direct caller and literal-queue inventory identifies the following additional producers. Shared-tail branches are included rather than reading only the immediately adjacent instruction before CALL.

| Stager | Known callsites / commands |
|---|---|
| `0x199B50` | `0x905BA` command31: branch first constrains EBX==1, then R8D=EBX+30; `0x905F4` command30. |
| `0x199B70` | `0x8FBB3` command24 (EAX==5, R8D=EAX+19); `0x8FC03` command23 on ordinary path (EAX==6, EBX=EAX+17), **or35** via the earlier `0x8F773` branch (EAX==6, EBX=EAX+29, jump to shared argument tail `0x8FBDE`). |
| `0x199C00` | `0x30FB5` command9; `0x8F9D9` command34; `0x8FA2C` command9 or36 from stack-local `+0x60`; `0x8FA91` command15; `0x8FB23` command16. |
| `0x199C80` | `0x8F901` command20, including its shared predecessor at `0x8F759 -> 0x8F8E1`. |

For `0x8FA2C`, the known stack-local writes are initialization to9 at `0x8D233` and the forced building branch's replacement by36 at `0x8F780`, which jumps to shared argument setup `0x8FA01`. The latter distinction matters: an isolated adjacent CALL window would conceal the forced variant. The AI/helper caller `0x30E90 -> 0x30FB5` independently supplies9.

The indexed non-code xref to `0x199B70` at `0x88F8728` is a .pdata RUNTIME_FUNCTION entry, not evidence of another runtime producer. The literal `0x23990(...,0x24)` query identifies these five staging functions in the existing Ghidra caller inventory; computed opcode values and unmodelled call targets are outside that bounded enumeration.

## Consequence for commands32/33/37/38

The union of the inspected known native stager callsite domains is **{4,5,6,7,9,15,16,17,20,22,23,24,30,31,34,35,36}**. None supplies32,33,37 or38 in those branches. Thus no new ordinary UI/AI-to-opcode36 source for those four commands is established in this current-image inventory.

That does **not** make those bytes invalid at `0x12BF0`: the serializer can represent each, and the receiving body forwards its received byte without a new enum restriction. It also does not replace the independently established autonomous native sources: `0x11A980` emits32/37/38, and the seven ranged update handlers emit33 as documented in AUTONOMOUS_ATTACK_ORDERS. Their direct dispatcher paths do not require a new player input Chore.

The remaining boundary is explicit: arbitrary/computed command producers and full received-payload authorization are not closed by this work. Normal known producers, payload representation, source-control provenance and actual downstream semantics are distinct questions.

## Tribe identity and lifecycle clarified, 2026-12-13

[TRIBE_ORDER_IDENTITY.md](TRIBE_ORDER_IDENTITY.md) closes the bounded execute-time identity question. The payload has a tribe slot but no originating tribe GlobalId; source-player/queue identity is different. Allocation, member lookup, retirement and slot reuse are separately documented. This is not a demonstrated normal stale queued order or a whole-protocol authority audit.
