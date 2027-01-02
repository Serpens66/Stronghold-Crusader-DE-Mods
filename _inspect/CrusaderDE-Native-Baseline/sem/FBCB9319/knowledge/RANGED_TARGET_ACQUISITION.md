# Ranged target acquisition, aim sentinels and command-33 admission [Scope: Vanilla]

Static audit, 13 December 2026. Canonical installed `CrusaderDE.dll` SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
was freshly verified against CURRENT.json and the selected semantic dataset.
Coordinates are RVAs; raw unit offsets are relative to unit manager `0x67E8400`
plus `unitID * 0x490`, not public GameUnit offsets (the latter start `+0x65C`
later). Confidence: confirmed static for these branches, fields and return paths.
No game, native function, runtime hook or ingame test was executed.

## Evidence and bounded gap

Complete current-hash Ghidra bodies were read for `0x18E9A0` (4,078 selected
bytes, 709 pseudocode lines), `0x199D50` (32 bytes), `0x1867A0` (533 bytes),
`0xA0310` (291 bytes) and `0xA06F0` (156 bytes). Independent complete paginated
Binary Ninja captures are retained in
[target-orders-evidence.json](../binja/target-orders-evidence.json).
Canonical PE body/table hashes and independently decoded field/call instructions
are retained in [ranged-target-acquisition-crosscheck.json](../binja/ranged-target-acquisition-crosscheck.json),
reproducible with its adjacent Python script. Contiguous spans containing switch
data and exported raw-body hashes are retained separately where they differ.

This closes the `0x18E9A0` result/target-publication gap left by
[AUTONOMOUS_ATTACK_ORDERS.md](AUTONOMOUS_ATTACK_ORDERS.md). Existing
[LOS](LINE_OF_SIGHT.md), [animal predicates](HUNTER_PREY_RULES.md#animal-hostility-and-target-filters-scope-vanilla)
and [height correction](PITCH_STAIRS_HEIGHT.md) audits remain complementary.
It does not repeat the already established seven command-33 producer guards.

## Return value is not a Unit-ID result

`0x18E9A0(manager, currentUnitID)` returns a success/status value, not the chosen
Unit ID. The caller must inspect the signed target field `+0x99C` separately.

| Observed outcome | Return | `+0x99C` and side effects |
|---|---:|---|
| Positive unit target prepared |1|Positive target ID; relevant branch publishes its GlobalId at `+0x6F8` and LOS/correction metadata. |
| Coordinate aim at an explicit unit: non-Hunter with LOS <=0, or type41/61 even with positive LOS |1|`-2` (`0xFFFE`), plus aim X/Y/height. |
| Building, wall, ground or other explicit coordinate aim accepted |1|`-1` (`0xFFFF`), plus aim X/Y/height. |
| Lost explicit unit order resumes deferred movement |1|Target cleared to 0; order/movement fields change and `0x196280` is invoked. |
| Early rejection or no target outcome |0|Some early exits leave existing fields; other failure paths clear/reset order state. |

These are branch-specific writes, not a promise that every field is reset on
every return. In particular return 0 is not a pure no-op contract. The six
autonomous ranged producers already require both nonzero return **and** positive
signed `+0x99C` before emitting command 33. A coordinate sentinel or resumed move
does not pass that second test. Heavy Camel's distinct autonomous branch does
not invoke this helper there.

## Attacker setup, range and heights

The helper rejects a source with nonzero killed marker `+0x8F8` or source byte
`+0xA5A`. It reads current world X/Y `+0x70E/+0x710`, owner `+0x6EE`, type
`+0x6E6`, and source elevation `+0x712 + +0x714`.

Its type switch selects a range class; the signed Int32 table at
`0x2DA8F0 + class*4` is squared before use. Source and target world coordinates
are independently divided by8 with signed truncation, then squared Euclidean
distance is compared inclusively against that squared table value. This is the
native comparison domain, not a UI setting or an audited shot/damage range.

For the relevant autonomous helper callers:

| Type(s) | Class | Canonical table value |
|---|---:|---:|
|22 Archer,70 Arab Bow|1|54|
|23 Crossbowman|7|54|
|72 Slinger|33|22|
|76 Fire Thrower,81 Bedouin Ambusher|34|11|

Other explicit branches select classes2/3/4/20/37/38 with their own behavior;
this table is not a complete firing-type catalogue. Default source LOS height
adds 30; type 74 adds 45 and type 83 adds 60. Target LOS height adds 26 to the target's
base plus additional elevation. Type names are installed Extender vocabulary;
the native type comparisons and PE values establish the branch facts.

## Existing explicit Unit order: validation and retention

For raw order `+0x9F4 == 4`, the stored ordered target ID `+0x9F6` is checked
against stored GlobalId `+0x9F8`, target killed marker 0 and life 2. Helper
`0x199D50` excludes target AI 111..116; an additional comparison excludes AI 117.
Teams must differ. Hunter type 6 bypasses the extra `0x1867A0` predicate;
other types require its return 0 with low fourth argument 1.

`0x1867A0` is a type/animal/mode eligibility veto, not a LOS or distance test.
Its established animal behavior is documented in HUNTER_PREY_RULES. Reading its
complete body here confirms the return polarity and the relevant argument;
it is not treated as an interchangeable team or life validator.

If the valid explicit target is in range, `0xA06F0` evaluates LOS using the
heights above. Positive LOS normally publishes target ID at `+0x99C`, target
GlobalId at `+0x6F8`, LOS result at `+0x9B2`, aim tuple `+0x716/+0x718/+0x71A`
and height correction `+0x9E2`, then marks target `+0x9F2 = 1`.
For positive LOS below 101, source elevation more than 70 above/below target
gives correction +1/-1; inclusive boundaries remain neutral. LOS >=101 makes
correction 0. These thresholds agree with the separate height audit.

LOS <=0 produces return 1 with target sentinel -2 and the target's coordinates
for a non-Hunter; Hunter instead returns 0 in that branch. Types 41/61 also take
the coordinate-sentinel branch irrespective of a positive LOS result. Sentinel
publication does not refresh the positive-unit GlobalId/LOS metadata there.

If all explicit-target predicates pass but it is out of range, an owner whose
human-registration entry is not -1 returns 0 without executing the subsequent
lost-order clearing. The owner registration is `0x8574BCC`, not an AIC identity.
Other explicit-target failure/out-of-range paths can reset order to 3 and target
to 0. If deferred movement X at `+0x748` is nonzero, native `0x196280` resumes
that stored destination, clears deferred fields, publishes AI 101 and returns 1.
Its route success is not tested as a separate success condition here. Otherwise
the helper may continue into the candidate scan.

## Candidate scan: cached membership, weighted choice and publication

The scan consumes the owner's existing candidate IDs at
`0x38C19E8 + owner*20000`, corresponding globals at
`0x38ED908 + owner*40000`, and count at `0x379CE58 + owner*0x583C`.
It checks candidate killed marker and matching global before its type filters;
it is not the same inline life/team/predicate sequence as the explicit-order
branch. The candidate-cache producer's eligibility and timing remain their
separate contract; no fresh whole-world rescan occurs here.

The complete function has additional type filters, including the separately
audited animal/herd rules. Admitted candidates must satisfy the inclusive radial
range test and positive LOS. For the common ranged classes above, ranking starts
with `max(abs(worldDX), abs(worldDY)) + candidateShort[+0xA34]*50`, then applies
candidate-type weighting and a conditional registration/flag modifier. It is
not simply nearest Euclidean distance. The candidate list order and strict
improvement comparisons matter for ties.

For these classes, two running choices are retained: the best weighted candidate
and the best candidate whose raw `+0x9F2` is zero. When that unmarked candidate's
score is strictly below `(bestScore*3)/2`, it can be preferred. The integer
arithmetic and comparison order are native; this is not random target choice.
These fields are shared pass bookkeeping, not private helper-local state; the ordinary reset boundary is described below.

A positive selected unit for the ordinary classes increments the target's
`+0xA34`, stores its ID in source `+0x99C` and `+0xA36`, stores its global at
source `+0x6F8`, stores LOS at `+0x9B2`, applies the same height correction,
marks target `+0x9F2 = 1` and returns 1. The ordinary candidate-publication branch
does not refresh aim tuple `+0x716/+0x718/+0x71A`; distinct artillery/special
class branches do. Do not copy one branch's write set onto every target mode.
The helper therefore has native state effects even before a subsequent
command-33 group order is emitted.

## Ordinary unit-pass reset boundary

The complete existing [Binary Ninja unit-pass capture](../binja/path-owner-grid-evidence.json), independently pinned in the [owner-grid crosscheck](../binja/path-owner-grid-crosscheck.json), supplies the ordinary `0x182B00` context. Its first bookkeeping loop resets WORD `+0x9F2` and `+0xA34` on nonzero-life records, at canonical instructions `0x182CC0` and `0x182D02`, before the main type dispatch at `0x18410C`.

They need not remain zero until the first target-acquisition call. Later pass bookkeeping can increment a referenced target's `+0xA34` through the stored `+0xA36` link (`0x183249`). Before the main type dispatch, limited type/state branches can also set target `+0x9F2=1` from positive `+0x99C` with a matching target global (`0x183A48`). These are additional producers; no claim that every contributor has the same eligibility is made here.

`0x18E9A0` does not provide a fresh per-call reset. Its weighted candidate choice therefore depends on the state accumulated in the ordinary pass and earlier applicable operations. Direct calls outside that orchestration have no automatic reset guarantee. This establishes the normal reset boundary without claiming exhaustive writer discovery or a universally fresh snapshot for arbitrary callers.

## Other explicit modes and scope limits

The full body also handles order 34 through its separate indexed object identity
and `0xA0310` effect/building-context predicate, order 9 through building identity,
order 23 through map-valid wall coordinates, and orders 5/22 through map-valid
ground coordinates. Successful branches publish sentinel -1 and aim coordinates;
invalid branches can reset order to 3. These branches establish why generic
success is broader than unit acquisition; they do not establish a universal
placement, target-lifetime or damage contract for those objects.

`0xA0310` scans alive effect entries of type 14 and uses coordinate/height
proximity or the matching qualifying building context; it is not the unit LOS
wrapper. `0xA06F0` retains its existing forward-then-reverse LOS contract.
`0x196280` remains the separately audited native movement publisher.

This audit does not prove cache freshness, all-world target completeness,
all projectile trajectories, successful firing/damage, general building combat,
dynamic owner registration behavior, multiplayer acceptance, native scheduler
cadence or safety of skipping this helper. It introduces no hook, cache policy,
mod change or gameplay-test claim.

## Firing animation clock after acquisition (FBCB9319)

Static cross-check against the installed PE and semantic-decompiled-functions.c.
RVA 182B00 dispatches by carrier from +6E6 via 321CB0 at 18410C.
1840DA..1840E2 copies state +918 to +91C immediately before dispatch.
At 183CCF the raw +698 counter advances. At 183CE7 the slot remains in
RAX, R8 is manager + slot * 490h. The threshold is DWORD +69C plus
the last step at +694, followed by signed CMP/JLE at 183CF5..183CFC.
Equality holds the frame. Exceeding the threshold updates +694,
increments +908 and sets +6A8. A held step clears +6A8 at 183D5B.
Thus a stored delay of two spans three updates. The previous action
still supplies the delay on entry. 183E63..183EAC can replace the
state and reset the clock. Do not write a persistent delay there.

For these carriers case 6 writes delay two. Release depends on +6A8
and either the selected sprite at +6A0 or the timer index itself.
The handlers continue to own target checks, direction and termination.

| Handler | Carrier | Animation table | Release | Calls to 1883B0 |
|---|---|---|---|---|
| 13F540 | Archer | 32D860 | sprite 6 at index 15 | 140E9A, 14105D |
| 141DA0 | Crossbowman | 32E718, 32E748, 32E778 | index 2 | 142CCD |
| 167D40 | Arab bow | 32F9E0 | sprite 11 | 168E65, 168FEF |
| 170570 | Arab grenadier | 330820 | sprite 19 | 1714FE |
| 1768A0 | Bedouin ambusher | 320F50 | sprite 19 | 177A41, 177AF8 |

Archer and Arab bow can also release via +A66 independently of the
normal frame gate. Slingers at 16B220 have a different setup. Case 5
writes delay zero and case 6 uses delay one with table 32FFA8 containing
12,12,0 and release sprite 12. Do not infer the same wind-up.
Acquisition 18E9A0 and reach 19B630 are distinct from these transitions.
1883B0 forwards to 9B2B0. The projectile clock and trajectory are
separate. No inference here about melee, mounted salvos, siege, total
time between shots or the other animation states.

### Stationary ranged attack clocks (FBCB9319)

Follow dispatch 18410C through table 321CB0. In the six handlers below,
ordinary acquisition (18E9A0 / 182550) can enter 4 (preparation / reload),
then 5 (aim and facing), then 6 (release and recovery). Invalid targets,
turning and reacquisition can interrupt this sequence. The animation timer
is reset at phase boundaries. Counts below describe the animation tables,
not guaranteed simulation time or shot spacing.

| Handler | 4 RVA (steps) | 5 RVA (steps) | 6 RVA (steps) | ticks per step 4/5/6 |
| --- | --- | --- | --- | --- |
| 13F540 archer | 32D298 (19) | 32D478 (1), 32D748/32D840 (8) | 32D860 (23) | 3/3/3 |
| 141DA0 crossbow | 32E670 (46) | 32E6B8/32E6D8/32E6F8 (6) | 32E718 (24), 32E748/32E778 (20) | 3/3/3 |
| 167D40 Arabian bow | 32F9A8 (10) | 32F9C8 (2) | 32F9E0 (12) | 3/3/3 |
| 16B220 slinger | 32FF50 (7) | 32FF70 (32) | 32FFA8 (2) | 3/1/2 |
| 170570 grenadier | 3307E0 (2) | 3307F8 (15) | 330820 (43) | 7/2/3 |
| 1768A0 ambusher | 320F10 (2) | 320F28 (12) | 320F50 (21) | 7/2/3 |

At 183CE7 the signed strict comparison against last advance +694 plus
delay +69C gives delay + 1 ticks. Before using a phase interval check
+918 against the previous dispatch +91C (1840DA..1840E2) and the raw
delay. In particular ambusher +9D8 values 101 and 106 can use emergence
table 320FD8 with delay zero during 4. Crossbow reload sound at timer 6
and normal releases depend on +6A8. Retain the single-step gate and the
separate +A66 path. These observations exclude melee, mounted and siege AI.
