# Candidate-cache lifecycle and scan-seed transport domains [Scope: Vanilla]

Static audit, 13 December 2026. Canonical installed `CrusaderDE.dll` SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
was freshly checked against CURRENT.json and the selected semantic dataset.
Addresses are RVAs unless stated as raw record offsets. Confidence: confirmed
static for the listed eligibility, schedules, serialization spans and accesses.
No game, native function, runtime hook or ingame test was executed.

## Evidence and bounds

Complete Binary Ninja bodies, including pagination, are retained in
[target-cache-lifecycle-evidence.json](../binja/target-cache-lifecycle-evidence.json).
The capture used a temporary byte-identical DLL copy solely to give this agent
a distinct owned BinaryView while other chats used the canonical path. Both
copies were verified against the canonical hash. Only that owned view was closed;
the temporary DLL was removed. No original DLL or analysis database was saved.

Complete Ghidra bodies from the CURRENT-selected database supplied an independent
control-flow/reference view. The [canonical crosscheck](../binja/target-cache-lifecycle-crosscheck.json)
records 16 PE body spans, critical instructions, five save descriptor rows and
known direct references. Fifteen contiguous body hashes equal their exported
raw-body hashes; the remaining span's two identities are retained separately.
Its adjacent Python script reproduces the byte checks without native execution.

This closes the bounded candidate-list producer/refresh contract and the known
seed initialization versus opaque save/resync-copy distinction. It complements
[scan cadence](SIM_TICK_SPIKE_PATHING.md), [ranged acquisition](RANGED_TARGET_ACQUISITION.md)
and [autonomous orders](AUTONOMOUS_ATTACK_ORDERS.md); it does not claim exhaustive
indirect/external writer discovery or acceptance of arbitrary malformed input.

## Candidate storage is a counted, per-owner snapshot

| Storage | Layout |
|---|---|
| `0x38C19E8 + owner*20000` | Up to 10000 signed WORD unit-ID cells. |
| `0x38ED908 + owner*40000` | Corresponding DWORD Unit GlobalIds. |
| `0x379CE58 + owner*0x583C` | Signed DWORD active prefix count. |

`0x181340(unitManager, owner)` resets that count before its owner-admission gate.
The expensive rebuild occurs when native mode `0x8574B90 == 0`, or owner 0, or
the owner's human-registration entry `0x8574BCC[owner] != -1`, or lineup entry
`0x8574C44[owner] != 0`. If all fail, the active count remains 0: stale array
bytes are not retained membership. Registration and lineup are distinct from
an AIC/AI-Lord identity; no current-view-player equivalence is inferred.

On an admitted rebuild, the function clears the owner's 20000 ID bytes, scans
native Unit IDs in ascending order from 1 to the current manager bound minus1,
and appends matching IDs and their then-current globals. It increments the count
after each append and stops when the count exceeds 9998, yielding at most 9999
entries. It does not clear the unused global-ID tail. Count and matching ID/global
pairs, not the contents of an old tail, define the usable snapshot.

## Exact admission is broader than a local range query

For the enemy-candidate append branch, the candidate must have:

- Raw life `+0x6E4 == 2` and killed marker `+0x8F8 == 0`.
- A team mapping at `0x37EDF3C[candidateOwner]` different from the requested
  owner's team mapping.
- Type other than 42, 43, 47, 54, 63, 64. For neutral owner 0, types 44 and 86 are also
  excluded. These are native numeric exclusions, not a universal animal filter.
- Mount/hidden-attachment WORD raw `+0x9B0 == 0` at append time.

Unit offsets are relative to manager `0x67E8400 + unitID*0x490`, not the public
GameUnit start at `+0x65C`. The switch and append conditions were read separately
from the surrounding statistics branches. In particular selection eligibility
`+0x8FC`, distance <60 from the player's reference position, and several type/state
tests affect counters/strength statistics without universally excluding the ID
from the enemy append. This builder is not a radius-limited target query.

Same-team candidates take a different supporter/statistics path with its own
ID/global arrays at `0x3945748/0x3971668` and count `0x379F66C`; those are not
the hostile candidate list consumed by `0x18E9A0`. Strength helper `0x112540`
affects the accompanying statistics, not an additional hidden range predicate
on the enemy append.

## Normal refresh schedule and stale membership

The selected direct-call inventory has `0xD1AD0` as the sole native direct caller
of `0x181340`. Its phase DWORD is player-manager `+0x3A3818`, image `0x3A0FA28`.
It increments once per call and wraps to 0 after 199. The four producer windows are:

| Phase values | Owner supplied to `0x181340` |
|---|---|
|10..18|phase - 10, owners 0..8|
|60..68|phase - 60, owners 0..8|
|101..108|phase - 100, owners 1..8; phase 100 is excluded by an earlier branch|
|160..168|phase - 160, owners 0..8|

For ordinary owners 1..8 the cyclic phase gaps are 50, 40, 60, 50 calls. These are
phase increments, not seconds, rendered frames or unconditional game ticks.
`0xCDE60` invokes the scheduler under its existing simulation guards.

Units can move, change life or identity while a counted list remains stored.
There is no new rebuild inside `0x18E9A0`: it reads cached membership, but live
coordinates and live fields for its own candidate checks. That consumer rechecks
killed/global and additional type/LOS/range conditions, not every producer
condition as an identical fresh admission test. Team/mount eligibility at a
previous build must not be silently promoted to a freshly evaluated predicate.
The separately audited `0x18C160` even computes its nearest-distance accumulation
before some global/range rejection, so removing stale entries at read time is
not automatically result-equivalent.

This describes the normal scheduled producer. Save loading and state-transfer
paths can replace stored data separately; no atomic multi-record network
snapshot or universal maximum reaction latency follows from the schedule.

## Initialization, version conversion, save and state transfer

`0xCF8D0` resets the scheduler phase to 0 and explicitly clears nine 40000-byte
candidate-global regions through `0x1A8D20`, together with other initialization
state. That global-array clearing alone is not a full candidate rebuild or a
proof that every ID/count field was rewritten by this one function.

`0xD3380` is version-gated conversion: equal input/current versions return
without executing its migrations. Its known paths include `0xD4820` when the
large-layout flag `0x3668E30` is set, `0xD4970` for versions <200, and
`0xD4A70` in the subsequent versions 200..219 branch. Their complete bodies
perform layout-prefix copies across nine owner blocks, not `0x181340` world
enumeration. The literal byte counts are important:

- `0xD4820`: 20000 bytes into each 40000-byte candidate-global block from its
  legacy source, followed by separate legacy-field copies.
- `0xD4970`: 5000 ID bytes per block; when the large-layout flag is0, an
  additional 5000-byte legacy global prefix is copied. These are byte counts,
  not assumed entry counts or a modern full-capacity rebuild.
- `0xD4A70`: 6000-byte prefixes for candidate and supporter ID/global destinations
  from their respective old layouts.

Canonical save descriptor table `0x336B20`, stride24, includes the current
shared cache span at row 135 / RVA `0x3377C8`: source `0x386F5F4`, length 1705012,
section tag 1096. Both candidate arrays lie inside that span. Row 63 / RVA `0x337108`
stores the nine resource records from `0x379ADD0`, length 203292, tag 2022;
their per-owner counts are therefore separate from the shared array span.
`0x52B0` writes descriptor-selected byte regions and `0x87D0` restores matching
tagged regions through copy/decompression and applicable version conversion.
These are serialized snapshots, not fresh eligibility enumeration.

The inspected `0x15C60` operation-mode1/0 transfer paths include explicit
blocks 21..29 for the nine 20000-byte candidate-ID arrays and 30..38 for the
nine 40000-byte candidate-global arrays. They serialize/restore the selected
array bytes through `0x1F5F0`; this does not establish that its separate messages
and count data are applied atomically or that arbitrary payloads are authorized.
Checksum `0x22020` reads candidate arrays as additional evidence that stored
cache state participates in synchronization; it is not an eligibility rebuild.

## Unit seed `+0x9DC`: initialized narrow, carried as raw record state

Normal spawn `0x17FEF0`, instructions `0x1800D2/0x1800D9`, sign-extends the WORD
at image `0x856A6D2` and stores a DWORD at raw unit `+0x9DC`, then advances the
pool through `0x7530`. Normal pool initialization `0x8600` fills 20000 WORDs
from `0x1DECF4`, whose LCG output `(state>>16)&0x7FFF` is 0..32767. That closes
the ordinary generated-seed domain despite the signed load.

It does not establish that every later live seed was newly generated that way:

- Current canonical descriptor row 54 / RVA `0x337030` points at unit raw-record
  base `0x67E8A58` (manager+`0x658`), length 11680000, section tag 3015. It spans
  10000 records of `0x490` bytes and includes the DWORD seed at record-relative
  `+0x384`. The save/restore path copies/decompresses this byte region; that
  is not a per-seed regeneration or a range-validation interface.
- Older descriptor rows 52/53 retain the same source with lengths 2920000 and
  3504000 and tags 1015/2015; their disk skip fields are 1, while row 54's is 0.
  These disk defaults and the version migrations must not be treated as proof
  that every historical layout has an identical current seed provenance.
- `0x15710` transfers/restores a whole `0x490`-byte unit record beginning at raw
  `+0x658`, plus its 1000-byte path, under its operation-mode and receive gates.
  Seed DWORD `+0x9DC` is inside that record. Its temporary preservation of a
  selection/mark WORD does not cover or normalize the seed. No seed clamp is
  performed by this whole-record serialization path.

Consequently, a universal live-seed range 0..32767 is not justified by the spawn
generator alone. The field is consumed as a DWORD in scan/order scheduling and
score arithmetic; stored state and branch-specific signed operations remain
part of the existing contract. This is a distinction between generation and
transport domains, not a claim that arbitrary malformed saves/network records
are accepted or that negative seeds occur during ordinary play.

## Explicit limits

Known direct references, scheduled rebuilds, legacy-copy branches and current
descriptor/transfer spans are closed here. Arbitrary computed writes, external
mods, all malformed-file validation, all message-authority checks, actual
cross-peer arrival/application timing, frame cadence and historical lag causes
remain outside scope. No cache invalidation patch, seed normalization, native
hook, mod change or gameplay acceptance is prescribed by this audit.
