# Group attack tracking and continuation member admission [Scope: Vanilla]

Static audit, 13 December 2026. Canonical installed `CrusaderDE.dll` SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
was freshly verified against CURRENT.json and the selected semantic dataset.
Coordinates are RVAs; record offsets below are relative to the tribe manager
plus `tribeID * 0x688`. Confidence: confirmed static for these accesses/branches.
No game, native function or runtime hook was executed.

## Evidence and closed question

Complete current-hash Ghidra bodies for `0x11A980` and `0x11E960` were read
directly from the CURRENT-selected database, including the latter's complete
1,692-line pseudocode. The ordinary function query's display truncation is not
the boundary of this audit. Independent Binary Ninja decompilation/disassembly
is retained in [approach-route-modes-evidence.json](../binja/approach-route-modes-evidence.json).
Canonical PE hashes and critical field/admission instructions are retained in
[attack-order-continuations-crosscheck.json](../binja/attack-order-continuations-crosscheck.json),
reproducible with its adjacent Python script.
The `0x11A980` contiguous body hash matches the selected Ghidra body hash.
For `0x11E960`, the selected-size contiguous span digest and exported raw-body
digest differ; both are retained separately, and no byte-identical full-body
match is claimed. Critical instruction spans are checked against the canonical PE.

The bounded question is whether a later `a6 == 1` continuation consumes group
tracking fields after earlier unit-order writes excluded particular members.
It does consume shared group tracking and can reissue a group command. It does
not retain a per-member list of the earlier excluded population. The reissued
command applies its native member predicates again. This is not a proof that
every previously excluded member remains excluded forever.

## Shared unit-target tracking

| Tribe offset | Access in the closed path |
|---|---|
| `+0x63C` | Stored target Unit ID; zero means no stored unit target for this branch. |
| `+0x640` | Stored target Unit GlobalId. |
| `+0x630` | Target's requested movement-target packed coordinate, reconstructed from raw unit fields `+0x744/+0x746`. |
| `+0x644` | Target's current packed tile. |
| `+0x63A` | Countdown that can defer the current-position comparison. |

`0x11A980` reads this one set of tribe fields, not one set per member. With
matching target identity, a different requested-target packed coordinate triggers
`0x11E960(manager, tribe, 4, targetID, targetGlobal, 1)`. When the requested-target coordinate is
unchanged, a nonzero countdown is decremented; otherwise a changed current tile
can trigger the same reissue. Invalid identity clears `+0x63C` instead.
Exact anchors include `0x11A9B8` (target ID), `0x11A9D3` (global), `0x11AA0C`
(requested-target coordinate), `0x11AA14` (countdown), `0x11AA2F` (current tile) and `0x11AA5B`
(reissue call). Existing target-validation knowledge is not replaced here. The `+0x630` source
addresses in both decompilers are unit manager `+0x744/+0x746`, not the
queued Next-position fields `+0x738/+0x73A`; the separate current packed tile
is raw `+0x72C`. Decompiler names alone must not conflate these positions.

This function does not read tribe `+0x64C/+0x650`. Those are the separate
building-target fields written by `0x11E960` cases 9, 36 and 38. Their existence
does not extend this unit-target continuation to every building command.

## Case 4 applies fresh, different preparation and distribution predicates

At entry, `0x11E960` clears tribe `+0x63C` and `+0x58E`. Case 4 first validates
the supplied target global against the current target record. Its preparation
loop checks member life 2, killed marker zero, byte `+0xA6B` zero and short
`+0x8F6 != 1` before the relevant type branches. Offsets in this paragraph are
unit-manager-relative plus `unitID * 0x490`, not public GameUnit offsets.

Two easily confused AI106 checks have different identities:

- In the melee-candidate preparation branch, the `a6 == 1` test at
  `0x11ED0C..0x11ED1F` reads AI state `+0x918` from the **target unit**, indexed
  by the supplied target ID. Target types 44 and 86 also reject this branch.
  It is not a per-member AI106 exclusion in that preparation loop.
- In the later melee distribution branch, `0x11EF6E..0x11EF81` reads AI state
  `+0x918` from the **current member**. With `a6 == 1`, a member currently in
  AI106 skips the distribution writes for that branch. With `a6 != 1`, that
  exclusion is absent.

If the preparation count is nonzero, native candidate generation runs through
`0x118310` and `0xDBC60`. The group then stores target ID/global/current/requested-target
coordinate at `+0x63C/+0x640/+0x644/+0x630`, even though the later member loop may
skip particular members. These are shared follow-target fields, not evidence
that each group member received an approach order.

For admitted melee members with a candidate, distribution can write the order
target/coordinates, AI101 and movement state and invoke `0x196280`; its no-order
candidate branch has its separate order clearing. Exact candidate ranking and
route publication remain the contracts of their separately audited functions.
Ranged and siege type branches can write their own orders in the first loop;
the melee distribution AI106 condition is not a universal exclusion covering
all types and all writes in this command.

Consequently, a member that is still AI106 when the continuation reaches the
melee distribution branch remains excluded there. A member whose state later
changes can be admitted on a subsequent command. Earlier exclusion alone does
not establish entitlement to ignore the shared target fields, nor an obligation
to erase them for the whole tribe.

## Bounded neighbouring commands and limits

`0x11A980` also contains these bounded command emissions:

- Its separate nearby-enemy path issues command 32 with target Unit ID/global
  and `a6 = 0` after its own scans and group/member conditions.
- Its periodic terrain-target path can issue command 37 for a packed tile,
  or command 38 for the building on that tile with its building global.

These are separate branches from the changed-unit-target reissue at `0x11AA5B`.
`0x11E960` commands 32/33 have their own member/type rules and can populate the
shared unit tracking after their own candidate preparation; command 33 is not
emitted by this `0x11A980` body. Command 37 follows its terrain approach family;
command 38 follows the building family and writes `+0x64C/+0x650`. All commands
still pass the common entry clearing of `+0x63C`; this is not a general promise
that a previous tracking identity survives unrelated commands.

This audit does not close every caller of commands 32/33/37/38, the scheduler
cadence, target selection, all later tribe updates, every ranged/siege state,
or the full candidate-generator/route-reconstruction contracts. It adds no
per-member exclusion persistence guarantee, cache-freshness guarantee, native
hook recommendation or gameplay test result. In particular it must not be used
to equate a group tracking write with a successful order on every member.
