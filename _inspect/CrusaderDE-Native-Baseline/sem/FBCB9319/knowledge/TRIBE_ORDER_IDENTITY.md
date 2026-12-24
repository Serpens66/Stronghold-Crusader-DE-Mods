# Queued tribe-order identity and slot reuse [Scope: Vanilla]

Static audit, 2026-12-13. Canonical installed `CrusaderDE.dll` SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
freshly matches CURRENT and the selected semantic dataset. Addresses are RVAs,
preferred image base `0x180000000`. Confidence: **confirmed static** for the
listed transport, allocation, membership and retirement contracts. No game,
native-function execution, runtime hook or payload injection was performed.

## Evidence and bounds

Primary Binary Ninja captures: [tribe-order-identity-evidence.json](../binja/tribe-order-identity-evidence.json),
covering `0x12BF0`, `0x199C70`, `0x119C00`, `0x118C70`, `0x1261F0`,
`0x119F90`, `0x11D370` and `0x123EA0`. All recognized-function decompilation
and disassembly pages finish without truncation. Binary Ninja did not recognize
`0x118C70` as a function in this view; its 128-byte raw read contains the
complete 37-byte helper, independently decoded from the canonical PE below.
The wrapper at `0x199C70` is recognized: its two instructions, rather than its
incomplete inferred parameter signature, establish argument forwarding.

[Canonical crosscheck](../binja/tribe-order-identity-crosscheck.json) and its
[reproduction script](../binja/tribe_order_identity_crosscheck.py) retain 12
selected contiguous body hashes, canonical instructions and the opcode-36 table
pointer. Eleven body hashes match the selected Ghidra export. For `0x11E960`,
the contiguous-span and exported body hashes differ and are retained separately;
this is not asserted to be a byte-identical exported body. Its entry instruction
window is independently decoded, and its complete previously captured body is in
[approach-route-modes-evidence.json](../binja/approach-route-modes-evidence.json).
Complete current-hash Ghidra bodies additionally establish `0x11A020`'s cursor
and `0x23990`/`0x1F7E0` queue context; the latter contract has independent
Binary Ninja coverage in [portal-lifetime-phase-evidence.json](../binja/portal-lifetime-phase-evidence.json).

This continues [PLAYER_ATTACK_COMMAND_TRANSPORT.md](PLAYER_ATTACK_COMMAND_TRANSPORT.md).
The question closed here is whether the queued tribe slot is accompanied by a
tribe generation and whether the receiver/member lookup validates that identity.
It is not a universal authorization audit, a demonstrated stale-order defect,
or proof that an ordinary pending order actually survives retirement and reuse.
Pinned historical [CHORE_SYSTEM.md](CHORE_SYSTEM.md) and
[MOVE_COMMAND_RELEASE.md](MOVE_COMMAND_RELEASE.md) are not rewritten.

## Payload and execute-time identity

Chore opcode `0x24` (decimal 36) has a 15-byte opcode-specific payload:

| Offset | Bytes | Value |
|---|---:|---|
| `0x00` | 2 | Tribe slot ID |
| `0x02` | 1 | Tribe command byte |
| `0x03` | 4 | First command-dependent target/argument |
| `0x07` | 4 | Second command-dependent target/argument |
| `0x0B` | 4 | Third command-dependent target/argument |

`0x12BF0` reads these fields through `0x1F5F0`. In execution phase zero it
clears the tribe and command DWORD staging globals before the narrow reads,
so those arguments become zero-extended UInt16 and UInt8. It then invokes
`0x199C70`; that wrapper loads tribe-manager image `0x7CC6720` into RCX and
tail-jumps to `0x11E960`, preserving the remaining register/stack arguments.
Neither body checks a tribe GlobalId, tribe life, tribe owner or tribe-slot
range before that forwarding. The command-dependent arguments can carry a
**target** identity; they do not supply a separate originating tribe generation.

At `0x11E960` entry, `EDX * 0x688` selects the tribe record. Before dispatching
on the command byte it reads the member count at raw tribe `+0x5C` and clears
raw `+0x63C` and `+0x58E`. There is no common preceding tribe life, owner,
range or generation predicate. This precisely describes the common entry;
it does not erase the command-specific predicates and owner-dependent behavior
later in that large function. In particular command 4 compares the supplied
**target unit** GlobalId to raw target-unit `+0x6F0`. That is not validation
of the tribe whose order is being applied.

## Queue context does not capture another tribe identity

The existing staging path ends in `0x23990(choreManager, 0x24)`. The generic
queue record stores source player, command ID, scheduled tick, opcode and state;
its opcode-specific data are produced by calling `0x12BF0` in serialization
mode. The queued payload is the field representation above. Neither this queue
constructor nor the subsequent generic pending executor captures a tribe
GlobalId alongside it.

The due-record path `0x1F7E0` sets execution mode zero, establishes the record's
source-player context, and calls the opcode table. The canonical pointer at
`0x2C7A30 + 36 * 8` is `0x12BF0`. Source-player context and queue command
identity therefore exist, but **neither is the tribe generation**. There is
no new source-player-to-tribe comparison inside `0x12BF0` or `0x199C70`.
The detailed queue admission, scheduling and alternative immediate incoming
path remain the separate [PORTAL_PHASE_ORDER.md](PORTAL_PHASE_ORDER.md)
contract. No claim here bypasses or replaces those gates.

Consequently this transport identifies the tribe by **the received slot ID
as interpreted at execution**, rather than a serialized `(slot, tribe GlobalId)`
pair. If that slot has been repopulated before execution and a command's other
predicates admit it, this inspected chain has no originating-generation token
with which to distinguish the previous occupant. Whether ordinary producer,
delay and retirement timing actually permits such an event is not established.

## Native tribe records do have a generation field

All tribe offsets below use the raw manager-slot formula
`tribeManager + tribeId * 0x688`; do not add them to an Extender public pointer
without its header adjustment. The allocator's cleared record begins at raw
`+0x28`. Relevant fields are:

| Raw offset | Width | Established use |
|---|---:|---|
| `+0x2C` | 4 | Owner/player |
| `+0x34` | 4 | Tribe GlobalId |
| `+0x40` | 2 | Life/state; allocator writes 2, free-slot search requires 0 |
| `+0x5A` | 2 | Leader unit slot |
| `+0x5C` | 2 | Member count |
| `+0x60` | `625 * 2` | Unit-slot membership bitmap |

`0x119C00` scans tribe IDs `1..4499` for life zero. It clears `0x688` bytes
starting at raw `+0x28`, writes owner, sets life to 2, stores the current
32-bit counter at image `0x3665F84` into `+0x34`, increments that counter,
initializes the listed formation/count fields and returns the slot. Exhaustion
returns zero. The same numeric slot can therefore receive another counter
value after retirement; this does not assert an unlimited nonwrapping identity.

`0x11D370(manager, unitSlot, tribeSlot)` sets the membership bit, increments
count and establishes a leader if absent. In the raw unit-manager formula
`unitManager + unitSlot * 0x490`, it writes leader `+0x92E`, tribe slot
`+0x930`, count `+0x932`, and copies tribe GlobalId into unit `+0x93C`.
Thus the generation is stored in membership-related native state. Its existence
does not mean that each tribe-order receiver actually checks it.

## Membership admission and retirement are different checks

`0x119F90(manager, tribeSlot, ordinal)` first requires tribe life 2 and
`0 <= ordinal < memberCount`. It scans the 625-word bitmap and returns the
ordinal set bit's unit-slot number; failure returns zero. This function does
not compare unit `+0x93C` against tribe `+0x34`, nor does it test unit life or
owner. Command-specific unit checks happen after lookup. For example command 4
in `0x11E960` requires member life 2, killed field zero and its additional
command-admission predicates, as detailed in
[ATTACK_ORDER_CONTINUATIONS.md](ATTACK_ORDER_CONTINUATIONS.md).

`0x123EA0` removes a unit's bitmap bit and decrements the member count when
its removal branch is taken. Empty/nonpositive remaining count sets tribe life
to 3. If the unit's own tribe slot matches the argument, it clears the unit's
leader/tribe-slot/count fields. This is not a check of the stored tribe GlobalId.
Leader replacement and the `0x11E820` follow-up remain part of that routine.

The cleanup pass `0x1261F0` scans slots `1..4499`. Its relevant outcomes are:

- Life zero is skipped; life 3 is cleared through `0x118C70`.
- A nonzero, non-3 tribe with no members is cleared unless raw `+0x2A` is
  nonzero and is at least the current simulation tick. The exact native signed
  comparisons, including equality, are retained in the canonical instructions;
  the field is not given a broader timer contract here.
- For a positive saved member count it enumerates bitmap entries through
  `0x11A020`, accepting unit life 1/2/4, killed field zero and the unit's
  own tribe slot `+0x930` equal to this tribe. Failed entries go to `0x123EA0`.
  A tribe with no retained member is cleared; one with retained members updates
  manager count/highest-slot bookkeeping. Neither this validation nor the bitmap
  cursor compares the unit's tribe-global field `+0x93C` with tribe `+0x34`.

`0x118C70` clears the full `0x688`-byte record from raw `+0x28`, including
life and GlobalId. This makes the slot eligible for `0x119C00`'s free-slot
search. A known simulation call to cleanup is `0xCE26D` inside `0xCDE60`;
two additional indexed callers are `0x119050` and `0x11DA20`. This is a
retirement/reuse capability, not a promise that cleanup runs for every rendered
frame or before/after every possible command source.

## Closed boundary and remaining runtime question

The static result separates three identities: queue command/source identity,
tribe slot plus native generation, and attack-target identity. Opcode 36 carries
the first context and a tribe slot, while the inspected receiver chain does
not bind that slot to its original tribe generation. Native active-state,
member-bit, unit-life and target-GlobalId checks remain real, narrower checks.

No mod correction is prescribed. A concrete stale queued order, its normal
producer sequence, successful application to a replacement group, and player
visible consequences would require separate evidence. Arbitrary external/native
calls, all command-specific ownership rules, indirect payload producers and
whole-program authorization guarantees remain outside this bounded audit.
