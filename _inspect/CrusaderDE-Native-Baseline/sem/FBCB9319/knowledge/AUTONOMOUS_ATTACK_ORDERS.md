# Autonomous ranged group orders and bounded command producers [Scope: Vanilla]

Static audit, 13 December 2026. Canonical installed `CrusaderDE.dll` SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
was freshly checked against CURRENT.json and the selected semantic dataset.
All coordinates are RVAs unless stated as record offsets. Confidence: confirmed
static for the literal producers, predicates and parameter flow below. No game,
native function or runtime hook was executed.

## Evidence and bounded inventory

The CURRENT-selected database has 21 known direct callers of `0x11E960`,
including its self-call and the forwarding wrapper `0x199C70`. Their complete
pseudocode bodies were searched for dispatcher call parameters; the seven
command-33 branches below were then inspected with surrounding control flow and
canonical instruction bytes. Read-only PE/table/call evidence is retained in
[autonomous-attack-orders-crosscheck.json](../binja/autonomous-attack-orders-crosscheck.json),
reproducible with its adjacent Python script. Independent Binary Ninja full handler captures and all seven callsite windows
are retained in [autonomous-attack-evidence.json](../binja/autonomous-attack-evidence.json).

This continues [ATTACK_ORDER_CONTINUATIONS.md](ATTACK_ORDER_CONTINUATIONS.md).
The already closed `0x11A980` producers of commands 32/37/38 and changed-target
case-4 continuation are not reaudited here. This inventory does not exclude
indirect calls, external hooks or generic caller-supplied command values.

## Seven literal command-33 producers

The canonical pointer table at `0x321CB0 + unitType*8` confirms these unit update
handlers. Names are the installed Extender's enum vocabulary; the table bytes,
literal `R8D = 0x21` and call instructions independently establish dispatch.

| Type | Vocabulary | Handler | Call to `0x11E960` |
|---|---|---|---|
|22|Archer|`0x13F540`|`0x13FDC5`|
|23|Crossbowman|`0x141DA0`|`0x1421F0`|
|70|Arab Bow|`0x167D40`|`0x1682D1`|
|72|Slinger|`0x16B220`|`0x16B6C9`|
|76|Fire Thrower / Arab Grenadier|`0x170570`|`0x1709CC`|
|81|Bedouin Ambusher|`0x1768A0`|`0x176E1D`|
|83|Bedouin Heavy Camel|`0x17A590`|`0x17AA8D`|

Each sends the current unit's tribe ID, command 33, the positive target Unit ID
from raw unit `+0x99C`, that target's current GlobalId, and `a6 = 0`. Tribe and
target identities are read at the actual call, not replayed from an earlier
input payload. Raw unit fields below are relative to unit manager `0x67E8400`
plus `unitID * 0x490`; the public GameUnit view starts `+0x65C` later.

## Owner, patrol and leader predicates

The common command-33 branch requires all of:

1. Tribe `+0x582 != 0` **or** the owner's human-registration entry
   `0x8574BCC + owner*4 == -1`.
2. Tribe `+0x634 != 0`.
3. Current Unit ID equals raw unit `+0x92E`, the recorded tribe leader ID.
4. `((rawUnitDWORD[+0x9DC] XOR nativeDWORD[0x37ED4D0]) & 31) == 0`.
5. A positive ranged target ID at raw unit `+0x99C`, with the additional
   type-family conditions below.

Tribe offsets are relative to tribe manager `0x7CC6720 + tribeID*0x688`.
`+0x582` is the patrol state already consumed by `0x11A980`; nonzero includes
the native nonzero patrol variants, not only value 1. The registration array is
the separately audited [human registration](PLAYER_CONTROL_CONTEXT.md#human-registration-and-controlled-ai-players-2026-11-02-vanilla-facts),
not an interchangeable AIC/AI-Lord ID or the current view player.

Therefore this is an autonomous unit-update order, but **not an AI-only order**.
An owner with a human registration can pass the first predicate through the
nonzero patrol branch. Existing controlled-AI/editor registration distinctions
must be retained. No new mouse/keyboard order or Chore receipt is required at
these literal callsites. Other predicates and suitable unit state still apply;
this is not unconditional reordering of every human patrolling unit.

The low-five-bit comparison is a native scheduling predicate, not a proven
wall-clock interval. This audit does not claim that every qualifying update
must produce a new command.

## Type-family differences

For Archer, Arab Bow, Slinger, Fire Thrower and Bedouin Ambusher the branch is
in the shared AI-state 2/101/123 update family. Crossbowman's corresponding
family uses states 3/101/123. These six call `0x18E9A0(unitManager, currentID)`;
only a nonzero result and subsequent positive target ID produce command 33.
After the helper the handler reacquires the native current unit ID. The exact
target selection/range/visibility internals of that helper are not newly closed
here and must not be inferred just from the dispatcher call.

Heavy Camel's branch is in AI state 101; its separate state 4 branch ends
before reaching this emission. It first requires
`0x188340(unitManager, currentID) == 0`, then the common patrol/registration,
tribe, leader and scheduling predicates, and an already positive target ID.
It does not call `0x18E9A0` at this command-33 emission. The movement completion
predicate is not treated as an independent target-admission audit.

Command 33 is routed to the shared 32/33 family in `0x11E960`, not the original
case-4 path. That family performs fresh member/type admission and has its own
non-melee behavior. The caller does not assert that every member receives a new
order; group tracking and per-member writes remain distinct contracts.

## Other known direct and forwarding producers

Among the 21 direct dispatcher callers, the other literal callsites use commands
outside 32/33/37/38, except the already documented `0x11A980` emissions. The
parameterized direct caller `0x1134D0` forwards its fifth parameter as command;
its three known callers supply only 15 or 21 (`0x2B080`, `0x2B340`, `0x10CE90`).
That is a bounded known-caller domain, not a restriction enforced at its entry.

`0x199C70` replaces the manager argument and tail-forwards to `0x11E960`.
Its seven known callers were checked. AI/helper paths `0x29B40`, `0x30620`,
`0x3DD60`, `0x3E200`, `0xB47E0` and `0x14AED0` do not supply literal
32/33/37/38 in their inspected calls. The remaining `0x12BF0` deserializes a
generic command byte and target arguments from its Chore payload and forwards
them unchanged. The valid incoming producer domain of that payload is not
closed by this inventory; absence of a local literal does not prohibit a
forwarded 32/33/37/38 command.

No additional literal 32/37/38 source is established beyond `0x11A980` in this
known direct/forwarding caller set. No whole-program absence claim follows.
Remaining genuinely separate questions are the target selector `0x18E9A0`,
the generic Chore command producer domain, or a particular mod's response to
these autonomous orders. This audit changes none of those consumers and adds no
test result, native patch or recommendation to suppress these orders.

## Target preparation and known transport domains closed, 2026-12-13

[RANGED_TARGET_ACQUISITION.md](RANGED_TARGET_ACQUISITION.md) closes the formerly separate helper-result/publication question: status 1 is broader than a positive Unit target, and the producer's extra signed-target check remains essential. [PLAYER_ATTACK_COMMAND_TRANSPORT.md](PLAYER_ATTACK_COMMAND_TRANSPORT.md) closes the known native staging/serialization domain while keeping arbitrary/computed producers and complete payload authorization outside scope. Neither addition changes the autonomous caller or receiver behavior.
