# Read-only manual unit path probes [Scope: Vanilla + mod integration]

Verified native hash: FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
Review date: 2026-10-07.

18E1E0 hardcodes the global path manager at RVA 60AD660. Its calls to 196840, E7C40, E2610, DF720, E62D0 and F4930 are relevant to an exact movement witness. The selected GameUnit is addressed by its unchanged one-based game ID relative to the native manager/sentinel base.

The writable scratch closure includes:

- The entire selected 490-byte GameUnit, including portal/exit fields.
- The global path manager through offset 3C886C: queue at 32BE2C plus 320800 ushort entries. Modes at 80/84/88, counters/generations, portal outputs and the output pointer at 155F60 all belong to this snapshot.
- Distance grid at RVA 5225B10 and immediately adjacent stamp grid at 52C2550; each is 9CA40 bytes. Generation wrap invokes 7490 to clear stamps.
- Rectangle helper at RVA 34A9F50. 79C0 writes its first four int fields.
- Memory helper at RVA 60AD648, immediately before the path manager. 7490 writes the output pointer at helper+8, byte count at +10 and fill word at +14 before invoking the native memset implementation.

Preserving only the small manager header is insufficient. Restoring a generation without restoring its stamp grid is also insufficient. E62D0 installs a stack-backed output pointer for the probe, which must never remain published after it returns.

There is a second category of writes beyond scratch. When E1640 cannot reconstruct a path, it sets output length to zero and calls DAA50, E49D0, C3E50 and DE6A0. These calls rebuild masks/PCL/building connections and mutate global topology. A read-only probe can suppress these repair calls only in its isolated thread-local context; the result remains failure. Simulation must preserve the complete original sequence. E4E90 otherwise only reverses the probe's own packed output buffer. 181E00 and 107160 are read-only access/capability predicates.

Evidence: complete semantic function records and installed disassembly, additionally exported to `.inspect/UnitCommandSplit/scratch-native-audit.txt`. NativeX64 Indirect prefixes are checked against the installed image, with no baseline xrefs entering displaced interiors; see `.inspect/UnitCommandSplit/incoming-native-audit.txt`. Actual detour/backend and buffer/context regression fixtures are in `BugfixesAndQoL/tests/FriendlyMoatMovement.Tests`. These are static/native fixture proofs, not in-game acceptance.

## 2026-10-25: mandatory ordinary-region rejection

Rechecked against the installed DLL with the same full hash. The complete
18E1E0 instruction stream confirms the ordinary branch at 18E391..18E3C6.
For unequal PCLs with modes +84/+88 cleared, E2610 is mandatory; a zero return
branches directly to 18E468 (failure). Arguments are manager, signed player,
signed source/destination PCL and signed 16-bit connection mode. The mode load
is native unit record +9B8, corresponding to public GameUnit.r_PathConnectionMode
at +35C with the independently verified 65C structure bias. Current coordinates
are +71C/+71E (GameUnit +C0/+C2), not the movement executor's next-tile start.
196840 reads the completed-moat flag at the unit's current tile ID (+72C,
GameUnit +D0). The installed SHCDESE assembly's field types/offsets were checked.

Thus an effective E2610 zero observed during a fully restored failed ordinary
probe can rule out another mandatory query with identical player/PCLs/mode
inside the existing unchanged consecutive cursor batch. This is a negative
necessary-condition proof, not positive path permission. Same-region, arrived,
moat flood, surviving special scopes and ambiguous query sequences cannot use
that proof. E2610 itself writes scratch/counters and must not be called as an
unprotected read-only precheck. The optimization adds no call or hook, extends
no batch/cache lifetime and changes no executed probe's restoration closure.
Runtime performance/behavior acceptance of the optimization remains pending.

## 2026-10-25: same-PCL island and closed directed search sets

The Log_365 user reproduction surrounds dry ground with a completed moat. The log
shows 17505 actual probes in its peak five-second window, zero learned E2610
rejections, 1235.176 ms native work and 2309.566 ms restoration. Exact per-unit PCL
values were not in that recording; same PCL is a native-contract explanation, not
a directly observed value from this log. The previous region proof nevertheless
avoided 315472 probes across the full run. It remains useful and cause-independent.

Re-audit against the same installed hash includes all ordinary F4930 branches:
F3060 (nonzero profile direct line) and F32B0 (zero profile direct line) use outgoing
bits from 51890D0 and row*8 neighbor deltas at 405EDB0. DAAC0 adds occupancy checks;
failure falls back to DA590 at budget 400000. Mode +80 can select DA590 directly.
After a successful search, E1640 reconstructs. The profile-zero/+94 refinement
uses DB650 and then DA590 if needed. DB650 has extra terrain/structure exclusions.
All those ordinary paths use subsets of the directed connection grid; +84/+88
special traversal is a different graph and excluded. SE profile enums are Large=0,
Default=1; ordinary soldiers (including native type 26) normally use Default.

DA590 and DAAC0 write generation at manager+4, stamps at 52C2550, distances at
5225B10 and the existing queues. An exhausted queue differs from success/budget
termination, but queue state alone is not needed as a certificate. A stronger,
independent check validates a proposed stamped set: actual start inside, target
outside, no outgoing allowed edge leaves it. Every subsequent ordinary source
inside such a set is unable to reach that target in the same graph, even if edges
are one-way. A failed/budgeted/stale search without this closure supplies no proof.

The ordinary graph can include an immutable gate mask only when the exact active
scope and snapshot match. A missing scope is not equivalent to an active mask;
unfiltered closure is the conservative alternative. Existing publication identity,
map/tick/placement/diplomacy boundaries remain required. The stamp set must be
materialized before restoring the probe but published only after restoration.
The complete original scratch closure above is still required for every executed
probe. No smaller buffer, expanded batch lifetime, or extra native search follows.

Dry mixed-group command recovery uses a separate macro-query write closure, not
a reduced 18E1E0 snapshot. See [MANUAL_GROUP_REGION_RECOVERY.md](MANUAL_GROUP_REGION_RECOVERY.md)
for the full E2610 machine audit, three-int restoration and command Post ordering.

## Manual movement through an installed ladder

Vanilla audit for installed hash `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, 2026-12-07.

- `D8510` creates a type-1 portal for a placed ladder. `F4540` refreshes the
  portal table and `D7D50` checks the live ladder slot, matching subject identity,
  active state and endpoints. The Script Extender connection record exposes both
  signed component IDs, owner, enabled state and actor registrations.
- `E2610` includes same-team active type-1 connections in modes 1 and 2. Mode 0
  excludes them. It returns the next component, and `manager+0xC0` is 1 after
  consuming the ladder-included branch. `DF720` checks unit access, ranks matching
  ladders from the live unit position by distance plus eight times registration
  count with ties by slot order, and writes the selected approach's X/Y into
  `manager+0x18/+0x1C`.
- Both `18E1E0` and `196280` call `E2610` and `DF720` for cross-component moves.
  `18E1E0` submits the original destination to `F4930`. `F4930`'s ordinary dry
  component check `E2F60` excludes type 1, so a ladder-only bridge can fail the
  probe even after a valid approach was found. `196280` hands the approach to
  `F4630` (50 actor slots per portal) and plans the first leg. `19AB10` handles
  traversal and calls `196280` again with the original destination after exit.
- `8F1BF` queries the same bidirectional portal graph from destination to
  representative start in native hover. `11B520` queries from source to
  destination before the mixed-group move dispatcher reaches `196280`. A
  successful hover or group region query only proves the macro connection.

Pathfinding performs exact dry legs to each verified selected ladder endpoint
and from the far endpoint toward the original destination inside the original
`18E1E0` scratch snapshot. It uses the live table and the passive query result,
checks that the destination component and approach agree, and invokes no
registration routine. A cursor leg uses `Current`, and a dispatch leg uses
the `196280` start (which can be `Next2`). See
[CRENELATED_WALLS.md](CRENELATED_WALLS.md) for the historical controlled
Vanilla movement comparison before and after the own ladder was installed.

## AttackUnit command and mixed-group climb mode

Vanilla audit for installed hash `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`, 2026-12-07.

- `11E960` case 4 verifies the target unit's global identity and iterates live
  group members. `11EC00` clears the two unit words at `+0xEC/+0xEE` before its
  unit-type dispatch. Native filters on the way to that store include the
  kill marker, unit byte `+0x40F` and `+0x29A`. Ranged and siege branches may
  publish a target even if no member needs a melee approach.
- `11EE47` calls `DBC60` with the leader's component and control player. The
  bounded reverse flood uses the same component, `E2610` mode 0, and, only for
  the group predicate `117820`, the `E2CA0` fallback. It emits compact
  12-byte candidates at manager `+0x1B344`. Under the normal height comparison,
  positions at distance two and then one have action score 1. More distant
  positions hold score 0 and are movement only.
- `11EF87` reads the candidate tile and `11EF8D` skips the member when that
  value is zero. It advances the pointer only after consuming an entry, so a
  zero entry stops consumption by all later units. For movement-only entries
  it clears the unit's AttackUnit command. For attack entries it writes the
  target unit and global ID.
- `11F052` computes group-wide `117820` again before setting `manager+0x88` at
  `11F060`/`11F06E` and calling `196280` at `11F08A`. A later movement-mode
  override alone cannot recover a missing attack candidate or prevent the
  prior word and command stores. Excluding a member without mutating its old
  command requires a decision before `11EC00` and before candidate assignment.

The installed BugfixesAndQoL healer type adapters occupy `11EBF5..11EC07`
and `11EF39..11EF49` when the feature has been installed. Pathfinding's
pre-mutation window is `11EBE6..11EBF5`. It replays the native `+0x29A`
eligibility test for other members and has the unchanged skip destination
`11ED82`. Disassembly of the full `.text` found no direct branch into the
interiors of this window or of `11EF87..11EFBB` and `11F052..11F060`.

### Moving target prediction and continuation

On the same installed image, the first case-4 pass validates the target
slot/global identity and writes recipient state. At `11EDA5..11EDF0`
native reads the current tribe leader and calls
`118310(tribeManager, leaderSlot, enemyTargetSlot, &x, &y)`. The prediction
leaf returns the current tile for path flags other than exactly 2. State 2
walks the live packed route beginning at the target's current path cursor.
It advances according to the max-axis distance and the leader/target
effective pace, including the live tribe pace and unit speed modifiers.
The interval `118310..11859C` writes only the two caller coordinates
(SHA-256 `A97B053750F6C0823C1AF591EC43690A513CA54489C92E5536A877C75C6EF2D6`).
Case 4's earlier recipient writes do not modify those predictor inputs
for the leader or the hostile unit outside this group. The predictor is
called from other native cases with a distinct downstream contract.

Native `11A980` validates the stored target slot/global identity before
continuing a tribe's AttackUnit. It compares current target position with
the tracked packed tile and observes the tribe's existing reissue timeout.
When due it calls `11E960` with the original target identity and `a6 == 1`.
Both the immediate command and this continuation pass the same case-4
recipient adapters. The separate ranged consumers use live target identity,
relationship, sight and actual range when evaluating their firing orders.

The reissue call at `11AA5B` runs the common target reset at `11E9BE`
before the first case-4 loop. That loop skips active climbers at `11EBE6`.
When no member is eligible, `11ED9D` detects the empty count and the
stored pursuit ID is not republished at `11EE64`. A single private climber
can therefore finish its stored movement to an earlier contact and lose the
tribe's tracking of a still-living enemy. The repeat caller compares the live
target again; it does not refresh the tracked target tile before invoking
the case-4 command. A deferred attempt can be retried after dismount.

The first pass enumerates the native tribe bitmap through `119F90` at
`11EBA9`, using the signed member count reread at `11ED8E`. Its eligibility
checks cover life, the projectile-death marker, the byte at `GameUnit+0x40F`
and the ladder-climb action. It can dispatch ranged and siege recipients
without incrementing the melee count. While a private climber is waiting,
a repeat therefore has to keep its normal dispatch whenever another member
can receive the command, even if there is no available melee attacker.

On 2026-12-09, `pf-ladder-vanilla-6` reproduced this continuation in a
Singleplayer skirmish with the Script Extender and APIShared test dependencies.
During the climb from component 2, the first AttackUnit stored the defender's
slot/global ID in the attacking tribe and returned 1. The Maceman already on
the wall received the exact unit attack after that defender landed alive in
component 4. The first automatic reissue returned 1 on the landing tick. Four
native reissues completed before the wall Maceman damaged the same defender
from 15,000 to 14,925 HP. The control without an attack also reached the crest
with its original identity and full health. The fixture suspended the opposing
player's strategic AIC dispatcher to prevent the AI from withdrawing the
ladderman or defender during the measurement. The matching
`pf-ladder-pathfinding-6` run with active Pathfinding recorded the same
landing tick, four accepted native reissues and the same 75 HP melee hit.
The `pf-full-ladder` run repeated the result with both of Pathfinding's
native search libraries loaded. In the two-peer run `paired-dd1a570397c9`,
both humans observed the control exit on tick 812, then the live exit and
first reissue against defender `52/1371705` on tick 1327. Both peers
reported the completed attack on tick 1334 with one accepted reissue.

The same native image was used for `pf-perf-2501-overlap-diagnostic`.
Each of 200 pure-Assassin Keep-hover decisions ran one manual route probe.
All 200 calls to the Assassin builder `D9C40` occurred inside those probes.
The subsequent `E2CA0` call received the same Keep tile as the completed
movement witness. Summing the probe entries and their nested builder
entries counted each search twice.

`11F0E5` increments the current candidate pointer by 12 in the stock
score-1 and movement-only continuation. The optional Fixes Zerg focus
hook at this instruction can omit that increment, including for a
configured human player slot. `11F11D..11F12B` is the case-4 join before
the original loop branch and has no site in the checked Extender, Fixes,
or APIShared sources. Its first instruction loads the saved nonnegative
tribe byte offset at `[rsp+0x40]`. The high dword is zero throughout
unmodified case 4. A scoped modification preserving a synthetic
candidate can restore the full saved iterator at this join, independently
of either increment behavior.

## 2026-12-07: Mounted recipients of an ordinary building attack

Static disassembly and PE table reads on the installed native image with SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The installed Extender enum identifies Knight as type `0x1C` and Arab Horseman
as `0x4A`. Addresses below are RVAs.

- In `11E960` command 9, the first member loop starts at `11FC65`. The
  gates at `11FC8F..11FCC3` check alive state, death marker and two unit
  flags before `11FCC9` writes zero to the DWORD at
  `unitManager + unitId * 0x490 + 0x748`. These are the two deferred-move
  words at typed `+0xEC/+0xEE`. This store precedes the type dispatch at
  `11FCED..11FD01` and the later melee approach search.
- The first dispatch reads byte `121FD0[type - 5]` and resolves its target
  through the DWORD RVA table at `121FB0`. Arab Horseman selects index 5
  and enters `11FD44`, which increments R15D, later passed to `123090`.
  For command 9, `11FD80..11FE00` sets the aim coordinates from the building position,
  footprint size and height. The common ranged publication writes the
  building ID at `11FE2C`, its global ID at `11FE38` and command 9 at
  `11FE44/11FE4C`. The call at `11FE5C` to `197950` clears the
  DWORD at `+0x752` (path cursor and length) and the words at
  `+0x92A/+0x8EC`, relative to the unit manager row. These writes occur
  before `DA020` or `123090` can test a melee approach.
- The melee pass requires a nonzero first footprint at `11FFAC`. Its
  dispatch reads `122060[type - 5]` and uses the DWORD RVA table at
  `122050`. Arab Horseman selects index 1 and reaches the forced-command
  check at `12009E`. For command 9, `1200A2` branches to the next member
  at `120344`. Knight instead selects index 2 in the first table
  (`11FE95`, contributes to the melee search count for an ordinary Hovel)
  and index 0 in the second table (`1200A8` to `1201F4`). Following the
  paired candidate gate, `120223` starts the command and movement target
  writes. The deferred-move clear at `11FCC9` precedes this gate.
- Native `181E00` loads a signed unit type and returns the DWORD at
  `0x32BC48 + 4*(90*class + type)`. For `LadderClimb` class 1, the
  installed image contains 0 for Knight at `32BE20` and 0 for Arab
  Horseman at `32BED8`. Maceman and Spearman have 1 at `32BE18` and
  `32BE10`. These results describe native class permission. Portal
  selection, the unit's live movement state and actual access still apply.

The static trace covers native recipient selection and field writes for
command 9. Ranged line of sight, firing, damage and physical movement require
separate observation in the specific map layout. Command 36 has its own cases.

### Melee building orders at a ladder foot

- Command 9 commits the effective building ID and global ID at `11FC2C`
  and `11FC38`. Its melee loop sets action 101 at `120276`, calls
  `196280` at `1202B9` and stores the paired footprint in unit state at
  `120311–120338`. This path stores 0 in LastIssuedTribeCommand at
  `120224` while keeping the footprint fields.
- The unit dispatcher calls the Maceman update at `18410C` before the
  common arrival call at `184284`. Action 101 calls the completion predicate
  `188340` at `147075`. Once the path flags are clear, `188355` accepts
  portal ID 0 as completed. A nonzero portal goes through the original XY
  comparisons at `188368` and `18837A`. When the predicate accepts before
  the target is adjacent, the Maceman can leave the building approach in
  `14709D`, before reaching the common ladder arrival.
- The ladder entry stores the current AI action at `198A9A`. Native exit
  restores it at `19B031–19B038`, then calls the movement continuation at
  `19B156` with the original XY. An experimental private first leg can
  therefore reach the correct final tile while the original building attack
  has already ended. A native Hovel control on the current DLL held action 101
  and dealt 35 damage using one native record. With portal ID 0 and the unadjusted
  completion predicate, the same test reached the same contact after restoring
  action 2, and the Hovel took no damage.
