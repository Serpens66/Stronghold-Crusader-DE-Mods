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

## 2026-12-13: ordinary probe reuse in manual move admission [mod integration]

A manual move probe sets the native Current coordinates and tile ID to the unit's `196280` start. The region proof uses that start, which can be Next2. The completed-moat bypass at that tile and the Assassin branch still require their own probe. The cursor helpers that prove ground reachability from Current are separate.

For an ordinary probe, Pathfinding can reuse an observed effective zero from the mandatory `E2610` call for the same player, component pair and signed movement mode. The full probe must first return failure and restore scratch. The proof is local to one hover or one simultaneous pre-dispatch member evaluation and is discarded when the placement, diplomacy or tick changes. Slotless ladder capacity and moat routes are still evaluated independently for each member.

In the 750-Maceman ladder case, the two full ladders left the cursor without a usable witness. Runs 045 and 046 used the same map and input. Native segment entry calls in the click window fell from 37,064 to 986. Total time in the cursor's `ProbeMoveMemberNative` calls fell from 4,278.6 ms to 131.0 ms. Both runs admitted 100 climbers with 50 observed peak participants per ladder. Run 046 exercised reuse in the cursor only. Run 047 also reused the proof in pre-dispatch admission. In the same ladder case, native segment entry calls fell to 238, time in `EvaluateMoveMembersByRule` fell from 113.4 ms to 13.1 ms, and click-to-Post fell from 130.3 ms to 31.5 ms. The two ladders still admitted 100 members. Evidence is under `.work/a/grp-accept-run/045`, `046` and `047`.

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

## 2026-12-11: Tribe attack dispatcher cases and approach candidate builders

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2` (rechecked 2026-12-11). Source: static
read-only audits of 2026-12-11 (decompile and `query.ps1 instructions`).
Statements marked "rechecked" were confirmed again on 2026-12-11 against the
instruction exports of `0x11E960`, `0xDBC60`, `0x123090`, `0x1232E0`,
`0xDA020`, `0xDC3C0`, `0x1855A0` and `0xDCE60` and a PE read of the switch
table. Statements marked "audit only" were not re-derived and stay `probable`.
Offsets below are native (unit manager row, `+0x65C` = typed GameUnit start).

### Command switch

- `0x11E960` switches on `command - 3` (0..0x23) through the DWORD RVA table
  at `0x121D4C`. Handlers: 4 AttackUnit `0x11EB5D`; 5 and 22 (`0x16`)
  share `0x11F81B` (ground attack / AttackTilePosition); 9, 36 and 38 share
  the building handler `0x11FC25`; 23, 35 and 37 share the wall handler
  `0x120370`; 32 and 33 share `0x11F156`. [confirmed, PE read, rechecked]
- Cases 32/33 call `0xDBC60` like case 4 (call at `0x11F46B`) and skip
  members in AI state `0x6A` (`0x11F54F`, `0x11F609`). Native callers of
  commands 32, 33, 37 and 38 are not identified. [confirmed, disassembly,
  rechecked; callers open]

### Member admission

- All member loops enumerate `0x119F90(tribeManager, tribe, i)` for
  `i < tribe+0x5C`; cases 4, 9 and 23 have a first loop (count/direct orders)
  and a second loop (slot assignment). [probable, audit only]
- Cases 4, 9/36/38 and 23/35/37 admit a member only when `+0x6E4 == 2`,
  `+0x8F8 == 0`, byte `+0xA6B == 0` and `+0x8F6 != 1` (typed `+0x88`,
  `+0x29C`, `+0x40F`, `+0x29A`), then switch on the unit type
  (`0x11EBBB..0x11EBEF`, `0x11FC8F..0x11FCC3`, `0x1203C5..0x1203F9`).
  [confirmed, disassembly, rechecked]
- `0x11E960` contains no read of the group-move exclusion mark `+0xA84`
  (typed `+0x428`), the group-command eligibility `+0xA9E` (typed `+0x442`)
  or the movement class `+0x6EC` (typed `+0x90`). Unlike `0x11B520`, the
  attack commands therefore do not apply the `+0xA84` mark, the nonzero
  `+0xA9E` rule or the siege deployment rules of the group move.
  [confirmed, disassembly, rechecked]
- The deferred-move DWORD `+0x748` (typed `+0xEC/+0xEE`) is cleared for every
  admitted member before the type dispatch: case 4 `0x11EC00`, building
  `0x11FCC9`, wall `0x1203FF`. A member rejected by the admission gates keeps
  it. [confirmed, disassembly, rechecked]
- Tribe-wide fields are written before or independently of member admission:
  wall `+0x582` at `0x12038A`; case 4 `+0x63C` (target slot) and `+0x640`
  at `0x11EE5A/0x11EE64`; the audit also lists `+0x630..+0x650`.
  [confirmed for the cited stores, rechecked; complete field list probable]
  Whether a continuation with `a6 == 1` (`0x11A980`) relies on them for
  excluded members is open. [candidate]

### Case 4 (AttackUnit)

- Ranged and siege recipients receive command 4 directly. For melee members
  the target position is predicted by `0x118310` from the leader
  (`0x11EDF0`), then `0xDBC60` is called at `0x11EE47` with the leader's
  PCL (`0x50EC690[leader+0x72C]`) and the leader's signed control word
  `+0x6EE` as the last argument. That argument is a player for
  `0xE2610`, not a movement class (the class would be `+0x6EC`).
  [confirmed, disassembly, rechecked]
- The second loop assigns candidate entries in list order. Before
  `0x196280` at `0x11F08A` the tribe predicate `0x117820` selects the mode:
  Assassin-only tribe sets manager `+0x88 = 1`; otherwise `+0x80 = 1`
  (direct `0xDA590` mode) and `+0x88 = 0` (`0x11F052..0x11F06E`). The
  return value of `0x196280` is not tested; `+0x80` is cleared again at
  `0x11F0F2`. [confirmed, disassembly, rechecked]
- Members beyond the emitted candidate list receive no new order (see
  the zero-entry stop at `0x11EF8D` above). [probable, audit only]

### Case 5/22 (ground attack)

- Admission checks only life `+0x6E4`, death marker `+0x8F8` and the type;
  Catapult and Trebuchet additionally need crew state (typed `+0x3B0`). No
  route search and no leader are involved. [probable, audit only;
  consistent with [MOVE_COMMAND_RELEASE.md](MOVE_COMMAND_RELEASE.md#2026-12-07-attack-here-and-fortification-movement-priority)]

### Building cases 9/36/38

- `0xDA020(manager, tribe, building, requested, srcPCL, queryPlayer)` builds
  ring pairs around the building from the leader's PCL; query player =
  leader `+0x6EE` for 9/38 and 0 for 36 (`0x11FF65..0x11FF89`). `0xC0270`
  writes the scratch pair `0x67E8380/0x67E8384` (building manager
  `+0x31B7D0/+0x31B7D4`); entries of the second pass carry companion 0.
  Then `0x123090` scores from the leader's tile (`0x11FFA7`); the empty
  gate `0x11FFAC` tests the first entry's companion field `M+0x1B348`.
  [confirmed, disassembly, rechecked]

### Wall cases 23/35/37

- Start tile: among the leader's neighbour candidates (table walked from
  `0x1205D0`, skipping tiles with `0x10000300`) the one with the smallest
  positive `0x18E1E0` result (`0x120608`) wins; fallback is the leader's
  current tile. [confirmed, disassembly, rechecked]
- Case 35 calls `0xDC3C0` with player 0 (`0x1206C3`) and then `0x123090`
  (`0x1206DF`, with Assassin branch and sorting); empty gate `0x1206EA` on
  `M+0x1B348`. Cases 23/37 branch to `0x1208AE`, pass the leader's signed
  control word `+0x6EE` to `0xDC3C0` (`0x1208D8`) and score with `0x1232E0`
  (`0x120912`, no Assassin branch, no sorting). [confirmed, disassembly,
  rechecked]
- The wall path writes manager `+0x80` (`0x60AD6E0`, direct `0xDA590`
  mode) = 1 at `0x120AD3` without consulting `0x117820`. It is not the
  Assassin mode `+0x88` (`0x60AD6E8`). Assassins (type `0x49`) are admitted
  only by case 35. [confirmed for the store, rechecked; Assassin admission
  audit only]

### Approach-flood builders

- Path manager `M = 0x60AD660`. `0xDBC60`, `0xDA020` and `0xDC3C0` emit
  12-byte entries at `M+0x1B344`: `+0` tile, `+4` companion (`0xDBC60`:
  action flag 1/0; `0xDA020`/`0xDC3C0`: paired building or structure tile,
  0 = movement only), `+8` score written later by `0x123090`/`0x1232E0`.
  `0xDBC60` never writes `+8`, so its scores are stale until a consumer
  runs. [confirmed, disassembly, rechecked]
- `0xDBC60(M, tribe, p3, x, y, requested, srcPCL, player)`: capacity
  `clamp(2*requested, 50, 500)`; when the list fills, no terminator is
  written, otherwise `(0, 0)` (`0xDC364` skips `0xDC383/0xDC38F`). Generation
  `M+0x04` is incremented; above 32000 it restarts at 1 and `0x7490` clears
  only the stamp grid `0x52C2550` (not the distances `0x5225B10`).
  Queue setup writes the QWORD at `M+0x155F38` = 1, tail `+0x155F44`, rings
  tile `+0x155F6C`, Y `+0x28F3EC`, X `+0x32BE2C`. [confirmed, disassembly,
  rechecked]
- Flood from the (predicted) target, depth <= 10. A tile is admitted when its
  PCL equals `srcPCL`, else when `0xE2610(M, player, srcPCL, pcl, 0)` is
  nonzero, else (Assassin-only tribe from `0x117820`) when `0xE2CA0` is
  nonzero. Keep rule: if the target tile belongs to a building of type
  `0x29..0x2C` (KEEP_TWO..KEEP_FIVE), the flood leaves that building only
  into tiles of a building of type `0x49` (KEEPDOOR); building-free
  neighbours are skipped. [confirmed, disassembly, rechecked]
- Passes: (1) distance exactly 2 with `|dh| < 0x20` (heights include the
  `0xC07C0` bonus on `0x10000000` tiles) -> flag 1; (2) only when pass 1
  emitted at most 4 entries: distance 1 with the same height rule -> flag 1;
  (3) distance > 2 -> flag 0. [confirmed, disassembly, rechecked]
- `0xE2CA0` keeps its pair cache at `M+0x416D8C..+0x416E2B` (10 positive and
  10 negative pairs, no eviction, init flag `M+0x90`). This lies outside the
  `0x18E1E0` probe closure (`M..+0x3C886C`). On a cache miss it runs
  `0xD9C40` with budget 400000 inside the `0xDBC60` flood. [confirmed,
  static; offsets match the existing baseline]
- `0xE2610` writes `M+0xC4` (+1), `M+0xC0` (0, then 1) and `M+0x98`
  (`0x60AD6F8`). [confirmed, see the existing baseline]
- `0xDC3C0(M, startTile, requested, srcPCL, player, mode, dir)`: mode 1 uses
  depth 3 and requires an empty occupancy head `0x4C559B0` (`0xDC7CE`),
  otherwise depth 10; `dir` comes from `0x34A9F60`; `+0` stand tile, `+4`
  wall/structure tile. [confirmed for depth/occupancy/E2610, rechecked;
  argument names audit only]
- `0x123090` reads the leader from tribe `+0x5A` and starts at its tile
  (`+0x71C/+0x71E`); search `0xDB650` (variant != 0), `0xD9C40`
  (Assassin-only tribe) or `0xDA590`; score = distance when the stamp is
  current, else 10,000,000; stable bubble sort over the prefix with nonzero
  companion; compaction removes 10,000,000 entries. `0x1232E0` is the same
  without the Assassin branch and without sorting. [confirmed, disassembly,
  rechecked] With exactly 500 entries and no terminator `0x123090` may
  continue until a zero tile in `M+0x1CAB4`. [candidate, not checked]
- No unit, tribe or building writes and no RNG in `0xDBC60`, `0xDA020`,
  `0xDC3C0`, `0x123090`, `0x1232E0`. [probable, audit only]
- Restoration set for an extra (speculative) builder call: `M..+0x3C886C`,
  both grids (0x139480 bytes from `0x5225B10`), helper `0x60AD648` (0x18
  bytes), `M+0x416D8C..+0x416E2B` (0xA0 bytes) and `0x67E8380/0x67E8384`.
  Open: proof for all 89 stamp readers, write-before-read of
  `0x67E8380/84`, reset site of `M+0x90`. [probable, derived from the
  writes above]

## 2026-12-12: building and wall attack loops and command 36

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
(rechecked 2026-12-12). Source: static read-only audits of 2026-12-12.
Items marked "rechecked" were re-derived on 2026-12-12 from the
`query.ps1 instructions` export of `0x11E960` and PE reads of its jump
tables. Type names follow the Script Extender enums `eChimps`/`eStructs`.

### Building cases 9/36/38: loop 1

- `0x11FC25` writes tribe `+0x64C` (building), `+0x650` and `+0x582 = 0`
  (`0x11FC47`) before the member loop. [confirmed, rechecked]
- Admission `0x11FC8F..0x11FCC3`, failure `0x11FEC1`. `0x11FCC9`
  `89B41F48070000` is `mov [rdi+rbx+0x748], esi` with ESI = 0, R8 = unit
  ID (`0x11FC7E`), RDI = ID * `0x490` (`0x11FC88`), RBX = unit manager
  `0x67E8400` (`0x11FC40`). [confirmed, rechecked]
- Type switch (bytes `0x121FD0`, DWORDs `0x121FB0`, index type - 5):
  Archer `0x16`, Crossbowman `0x17`, Arab Bow `0x46`, Slinger `0x48`,
  Grenadier `0x4C`, Ambusher `0x51` -> `0x11FD47`; Horse Archer `0x4A` ->
  `0x11FD44` (R15D + 1, then `0x11FD47`); Skirmisher `0x52` -> `0x11FD03`;
  siege `0x27`, `0x28`, `0x29`, `0x3D`, `0x4D` -> `0x11FE02` (direct order
  unless command `0x26` or building `0x44`); Battering Ram `0x3B` ->
  `0x11FE70` (needs `+0xA0C == 4`, R13D + 1, R15D + 1); Knight `0x1C` ->
  `0x11FE95` (R15D + 1, R13D + 1 unless building `0x44`); melee `0x5`,
  `0x18..0x1B`, `0x25`, `0x37`, `0x47`, `0x49`, `0x4B`, `0x4E`, `0x50`,
  `0x53..0x55` -> `0x11FEAC` (R13D + 1 unless building `0x44`, pitch
  ditch); other types -> `0x11FEC1`. [confirmed, PE read, rechecked]
- Ranged at `0x11FD47`: command `0x24` (36) switches on the building type
  (bytes `0x12202C`, DWORDs `0x122024`, index type - `0x2D`). Gates
  `0x2D..0x30` and towers `0x4A..0x4E` -> `0x11FD8A`, the direct fire order
  (AI `0x69` -> `0x65`, target `+0x716/+0x718/+0x71A` from the building,
  then `0x11FE22`: `+0x98E`, `+0xA1D`/`+0x9F4 = 9`, `0x197950`,
  `+0xA30 = 10`). All other building types -> `0x11FEAC`, counted like
  melee. Command `0x26` (38) skips ranged members; command 9 sends them to
  `0x11FD8A` for every building. [confirmed, rechecked]
- After loop 1, `0x11FEE3` skips the rest when `0x8574B90 != 0`,
  `0x37ED4C4 != 0` and the building is a tower `0x4A..0x4E`; `0x11FF2F`
  skips when R13D = 0. `0xDA020` gets R13D as requested count
  (`0x11FF8D`), `0x123090` gets R15D (`0x11FF9F`); empty-list gate
  `0x11FFAC`. [confirmed, rechecked]

### Building cases: loop 2

- Loop from `0x11FFE0`, R12 = unit ID (`0x11FFFF`); repeated admission
  `0x120009..0x12003D`, failure `0x120344`. Switch bytes `0x122060`,
  DWORDs `0x122050`: entry 0 -> `0x1200A8` for 17 types (the 15 melee
  types above, Knight `0x1C` and Ram `0x3B`). `0x1200A8` sends a Ram with
  `+0xA0C == 4` to the `0xDECE0` branch while flag `[RSP+0x68]` is clear
  (later Rams and a zero `0xDECE0` result fall through to `0x1201F4`);
  the other 16 types go to `0x1201F4`.
  Ranged types (`0x16`, `0x17`, `0x46`, `0x48`, `0x4A`, `0x4C`, `0x51`)
  -> `0x12009E`, which continues only when R13D, loaded from the command
  argument at `0x11FFCB`, is `0x24`, then `0x1201F4`. Skirmisher `0x52`
  -> `0x120076`. [confirmed, PE read, rechecked]
- `0x1201F4` takes the approach at `[R15-4]` (R15 walks `0x60C89A8` in
  12-byte steps) with R12 = unit ID. `0x120344` reloads RBP (tribe
  manager), RAX (tribe row offset), R12D (loop counter from `[RSP+0x48]`)
  and EDI (tribe) for the next member. [confirmed, rechecked]
- Open (candidate): `0x12009E` -> `0x1201F4` does not test the building
  type. With command 36 against a gate or tower, a ranged member that got
  the direct fire order in loop 1 can still take an approach entry in
  loop 2 if melee members made the list non-empty. Not runtime-checked.

### Wall cases 23/35/37

- `0x120370` writes `+0x582 = 0` (`0x12038A`). Admission
  `0x1203C5..0x1203F9`, failure `0x120510`. `0x1203FF` `89B41948070000`
  is `mov [rcx+rbx+0x748], esi`, with RBP = unit ID (`0x1203B4`), RCX =
  ID * `0x490`, RBX = `0x67E8400`. The next instruction `0x120406` is
  `lea r11, [imagebase]` (RIP-relative). [confirmed, rechecked]
- `0xDC3C0` gets R13D as requested count (`0x1206A6` case 35, `0x1208B6`
  cases 23/37); `0x123090` gets R15D (`0x1206D0`). Loop 2 admission
  `0x120735..0x120769`, failure `0x120BC6`; R13 = unit ID (`0x120732`);
  the candidate is read at `0x120AAE` (`[R15-4]`). `0x120BC6` reloads
  RBP, RAX, R13D (counter from `[RSP+0xE8]`) and EDI. [confirmed,
  rechecked]

### Deferred-move DWORD `+0x748`

- No instruction with displacement `+0x748`/`+0x74A` or folded
  `0x67E8B48` in `0x196280`, `0xDA020`, `0x123090`, `0xDC3C0`, `0x1232E0`,
  `0x119F90`, `0x197950`, `0x198780`, `0x181E30`, `0xDECE0`, `0xDF000` and
  `0x117820`. [confirmed by text search of the instruction exports,
  rechecked; computed or aliased bases not excluded] Writers outside this
  list include `0x118E00` (`0x118F77`), `0x11B520` (`0x11BFE7`) and further
  `0x11E960` cases.

### Exits without loop 2 and the deferred move (2026-12-12)

Installed native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
Source: `query.ps1 instructions 0x11E960` (paged export, 2443 instructions), static read-only.

- `0x121B20` is the shared epilogue of `0x11E960` (`MOV EAX,1`; stack release; `RET`) with about 50
  jump sources across all command cases. [confirmed]
- Building cases leave after loop 1 without loop 2 at `0x11FF05`, `0x11FF0E`, `0x11FF17`, `0x11FF20`,
  `0x11FF29` (tower types `0x4A..0x4E` while `0x8574B90` and `0x37ED4C4` are nonzero), `0x11FF32`
  (R13D = 0), `0x11FFB2` (`[0x60C89A8] == 0` after `0xDA020`/`0x123090`) and `0x11FFC5` (member
  count 0). Wall cases leave at `0x1206EA` (empty list after `0xDC3C0`/`0x123090`) and `0x1206FD`
  (member count 0); `0x12055F` is a further wall-branch exit, not fully traced. [confirmed for the listed
  jumps]
- Loop 1 clears `+0x748` (`0x11FCC9` / `0x1203FF`) for every admitted member before the type switch,
  also for members that get their order in loop 1 (ranged direct fire `0x11FD8A`, siege `0x11FE02`). On
  the exits above the cleared value stays cleared, for a single unit as well. [confirmed]

#### [mod integration] Pathfinding decision

The user decided on 12.12.2026 to keep this Vanilla behaviour (`Pathfinding\Anforderungen.md`, attack rule
paragraph): restoring would need adapters at every exit plus a per-member record of loop-1 orders.

## 2026-12-13: Keep targets of the unit attack member rule [mod integration]

Rechecked against `query.ps1 function 0xDBC60` on the installed hash. The flood visits all eight neighbours without
direction bits; the pass distances are the Chebyshev distances of the queued tile from the target coordinate, not
flood depths; heights add `0xC07C0` only on tiles with flag `0x10000000`. Pathfinding now gives a stationary unit on a
Keep roof the member rule (`ANG-02`/`GRP-01`): `CaptureKeepUnitAttackPositions` floods from the target over tiles of the
target's component, applies the Keep rule (types `0x29..0x2C` leave the Keep only into a Keepdoor `0x49`) and depth ten,
then takes contacts at distance two and one whose heights differ by less than 32. Before, a target on any building tile
kept the native leader flood, so a mixed group whose leader cannot reach the Keep sent nobody, also not its Assassins
(user report 13.12.2026). Tower and gatehouse tiles stay native (`G17` open point). Offline:
`Pathfinding/tests/AssassinPathfinding.Tests/KeepUnitAttackContactTests.cs`; game: `SP-pathfinding-manual-assassin` (open).

## Approach termination and group continuation clarified, 2026-12-13 [Vanilla facts]

The earlier open full-list question is refined by [APPROACH_LIST_BOUNDS.md](APPROACH_LIST_BOUNDS.md): producer capacity returns omit a fresh sentinel, whereas scorer/compactor walks use a zero tile with no capacity bound. Stale-tail consumption is conditional on retained nonzero data. Ordinary building rings and a unit-target flood whose queue/stamps remain its own do not fill all 500 records under the stated geometric assumptions; an Assassin cache-miss query can reuse shared search scratch, so that flood bound is not universal; ordinary wall full-500 reachability and a normal-game crash remain unproven.

The earlier `a6 == 1` shared-field question is closed in [ATTACK_ORDER_CONTINUATIONS.md](ATTACK_ORDER_CONTINUATIONS.md). `0x11A980` uses one tribe target identity plus current/requested-target tracking, then `0x11E960` reapplies member predicates. Tribe `+0x630` derives from target Unit `+0x744/+0x746`, not Next `+0x738/+0x73A`. The preparation AI106 check reads the target; the distribution check reads the member. Earlier exclusion alone is not a permanent per-member veto. These additions supersede the corresponding historical uncertainties without changing their evidence lines.

## Shared-state open notes reconciled, 2026-12-13 [Vanilla facts]

The earlier open `M+90` invalidator and `67E8380/84` write-before-read questions are resolved in [PATH_SEARCH_STATE_LIFETIME.md](PATH_SEARCH_STATE_LIFETIME.md). Eligible simulation clears the cache flag at `CE19E`; initialization is lazy in the next qualifying `E2CA0` query. Both building-ring loops obtain fresh coordinate outputs, independently of the search scratch that a nested Assassin query can replace. The 89-reader family inventory already exists in GROUND_ROUTE_BUILDERS; it does not promise that inner searches preserve an outer search. The bounded `M+BC` reader search establishes no behavioral consumer, while reset/increment sites are known.
