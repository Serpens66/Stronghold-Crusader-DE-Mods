# SiegeShock observation and Raid compatibility

The explicit `ai-engage` request observes two prepared local saves using one isolated
game start. Use the automation runner's hidden desktop mode and a plugin layout with
only the Script Extender, APIShared with its matching bootstrap, and this testmod.
Use the established `SCDEModManagerLaunchId` process environment setting for
isolated layouts so that absent Workshop items do not trigger an install prompt.

Stage the following copies in the test package's `fixtures` subdirectory. Keep the
original saves outside the test package. The runner does not need `-SaveFixture`.

| Staged name | Local source save | SHA-256 | Required initial state |
| --- | --- | --- | --- |
| `wall.sav` | `Kratersee-1.sav` | `F1DB9A553788169EA9EA1173C5824CA608E008F1B66B5A4A0F9A2CAFAF52B18E` | AI 4 in phase 5 against player 3, with populated SiegeShock |
| `building.sav` | `test_stresstest5.sav` | `62D623AB104505F7B7B22A231FA5D1735EE6195D4EEBEB0D577B6ECF063D7053` | AI 4 in phase 6 against player 3, with populated SiegeShock |
| `raid.sav` | `test_Raid_Retarget_Delay.sav` | `A8FDD991CF50091883819EEDE1727E7E26B32EC837B30316841934994015E32E` | AI 2 with populated HarassmentCombat0; requires BugfixesAndQoL |

The scenario validates the live phase and group when the playable save has loaded.
It records the native strategic dispatch, generated wall and unit tasks, group
members' current orders, and actual returns from the native unit-move original.
For phase 6 it records the targeted-command wrapper and cached building identity,
fire state and health. Event data is scoped to the configured AI and current group.
No test commands or gameplay edits are issued from these observers.

A trace pass establishes observation coverage. A strategic dispatch's group-level
return is insufficient to infer an individual selector's output. The Extender's
building-command wrapper alone is insufficient to infer Chore provenance, actual
native attack-point search outcome, or the source of damage.

Build with `/p:EngageMeleeObservation=true` and `/p:ApiSharedDir=...` against the
matching APIShared package to enable this build's native melee observer. For
`ai-engage`, it requires at least one native building-order outcome with the same
sender, Chore ID, scheduled tick and target as the phase 6 producer at `0x30E90`.
`Unknown` is valid coverage, including for the original grenadier group. The
producer observer validates the emitted opcode and payload and leaves both intact.

The same build supplies additional scenarios using these fixtures.

- `ai-engage-melee` loads only `building.sav`. While paused it uses the existing
  tribe assignment API to replace the original members with three living AI
  swordsmen selected by distance, unit ID and the leader's prior path component.
  It requires a matched native `AttackPoint` from the original phase 6 order.
- `ai-engage-blocked` uses the same swordsmen. At native tick 121907 it builds
  a ring through empty terrain around the original farm and confirms the new
  path-component generation before the native producer's scheduled tick 121908.
  The only Keep range and enemy-unit radius overrides are active during this
  copied save's fixture wall placement. Wall ownership, original settings and
  the isolated attack area are verified. The scenario requires a matched natural
  `NoAttackPoint` for `1639/1394150`, followed by a different natural building
  order with `AttackPoint`. No AI order is issued by the fixture.
- `ai-engage-persistent` places a small owner-3 gate in the north wall. It
  verifies the live portal identity and that the owner has access to the farm,
  the attacker has no access and another candidate is reachable. The test
  observes a matched natural `NoAttackPoint`, then requires the native producer
  to return with the same live cached farm and without a new Chore on a later
  pass. The gate can keep the farm connected to its owner's paths across the
  original deletion boundary.
- `ai-engage-fixed` uses the same wall and gate with BugfixesAndQoL installed
  and the Engage Units fix enabled. It matches the same group's targeted-order
  wrapper and native Chore context to the shared melee outcome. The test's
  producer detour is disabled because BugfixesAndQoL owns that native entry.
  The test requires a failed attack on the original live farm, then a native
  `AttackPoint` on a different building while the farm remains alive and
  inaccessible to the original group.
- `ai-raid-migration` loads only `raid.sav` with BugfixesAndQoL in the isolated
  plugin layout and records both `NoAttackPoint` and `AttackPoint` for the same
  player 2 role. It checks the shared observer's runtime coverage alongside
  BugfixesAndQoL. Identifying the code that issued a particular retry requires
  separate issuer evidence.

The blocked-building scenario reproduces a failed approach while another candidate
has a reachable stand according to the path-component check.
Its pass condition covers the failed search and later successful native order.
It records the timing and state of any intervening cache or farm changes separately.
In run `395b845a7afa` the original farm stayed cached with 99 health and no fire.
It was marked for deletion 197 native ticks after the failure. Vanilla selected
another building three ticks later, with the deleted farm's identity still in
the cache on entry to the selector. In the owner-gate control `5cce4af1f9fc`, the
original farm was still live at the next pass 200 ticks later. Vanilla reused its
cached identity without scheduling another building attack.

In the matched fixed run `d9bb977b7b3a`, the same first search failed. On the
next pass, BugfixesAndQoL allowed the native selector to pick another building.
The new order had an attack point and produced three successful native move
requests. The unreachable original farm retained its identity, 99 health and
zero fire, with the same owner and attacker access split.

The existing `ai-siege` scenario uses the same public spawn admission scope as
Spectator for a fresh siege. For the persistent gate comparison, the stress save
is already near the unit cap. Reusing existing swordsmen keeps the same original
SiegeShock group and stable order timing. The prepared Phase 5 save exercises
successful unit-task selection and does not furnish a negative wall-fallback
control.

For the pending-save regression, use `ai-engage-fixed-save` with the same
opt-in package and staged `building.sav` as `ai-engage-fixed`. It writes
only the runner-owned `SerpAcceptance-<run>.sav`. It pauses after the
confirmed failed search and before the next scheduled review. A fresh load
must retain the original group, siege attempt and live blocked building.
The first new native building order must select a reachable replacement
within 200 ticks of the reload checkpoint. The runner archives the scoped
save and restores the original saves directory.

## Fresh phase 4/5 wall controls

Build with `/p:EngageMeleeObservation=true` against the matching APIShared SDK.
Run `ai-engage-wall-control` with only the testmod, Script Extender and APIShared.
Run `ai-engage-wall-fixed` with the matching BugfixesAndQoL package added.
These are separate package layouts. In the fixed variant the test does not own
the production unit-selector span.

The launcher needs the local `4spielerkarte.map` with SHA-256
`17E118C1E809F599C824BAB2EEDDCCFE08F0574C13E5FD1731CA671809B3E9B3`.
It needs the original passive `DoNothing` and the separate test-only
`Testmods/CustomLords/DoNothingEngage` copy in the custom-lord picker.
Stage the test-only custom lord as a separate folder and remove the copy after
the runner restores its plugin layout. Preserve both source profiles.

The scenario starts two new games on the same fixed Spectator Skirmish map.
It uses the existing APIShared spawn admission consumed by Spectator to fill
one native SiegeShock group with six swordsmen. The copied AIC's natural
five-troop threshold starts the attack. It neither edits live AIC memory nor
forces the siege state. The observer requires all six admissions and rejects
unexpected recruits. The negative case requires all six to remain alive. The
positive control traces exact enemy selection for surviving members; Vanilla
staging can retire a member before the enemy is added. In both worlds the live defending Lord is inside
a closed ring of native defender walls. The attacking side has a connected
outside approach. The positive control introduces one pikeman shortly before
the first eligible phase-5 selection.

The Vanilla variant observes the exact call to native `0x111AF0` from
`[0x122DEA, 0x122DF8)` after the original returns, preserving its result and
volatile machine state. Wall tasks must belong to the current attacker/victim
pair, have free reservations and offer outside approaches. The negative case
requires selector misses with no native wall movement. The positive case
requires the original four approaches for the spawned enemy. The fixed scenario
requires a successful BugfixesAndQoL-origin movement to an eligible native wall
approach and actual defender wall damage. It also requires that the original
enemy-target selection still gives a successful move in the positive control.

The separate `ai-engage-wall-phase4` request uses the same fixed package and
AIC except for two fields in the staged copy of `DoNothingEngage`. Set
`siege_troops_on_site_percent` to `100` so the units reach their rally
position before the phase transition. Set `siege_soften_up_delay` to
`101` to retain this fixture's phase 4 during the wall attack. The scenario
requires the exact fixed movement origin in phase 4, committed native wall
objectives and native wall damage. In the final run all six orders committed
while the state remained 4.

## Multiplayer wall acceptance on 2026-12-10

The paired fixtures used natural recruits and native `SiegeShock` dispatch. Both peers observed the BugfixesAndQoL wall paths and damage on the same defender wall cell.

| Phase | Pair run | Dispatch tick | Wall evidence |
| --- | --- | ---: | --- |
| 4 | `paired-90337bfbb922` | 7404 | Both peers observed damage on cell 74523. |
| 5 | `paired-16c14a8e3b62` | 4404 | Both peers observed 25 damage on cell 73435 at tick 7861. |

For the paired run, wait for the real multiplayer readiness gates before starting the mission. Archive the host and client attack records before restoring the shared layout. [Phase 4](../../.work/a/engage-mp/001/.work/t/engage-save-safety/015/wall-phase4-evidence.json) · [Phase 5](../../.work/a/engage-mp/001/.work/t/engage-save-safety/015/wall-phase5-evidence.json) · [Restore proof](../../.work/a/engage-mp/001/.work/t/engage-save-safety/015/final-verification.json)

## Multiplayer repair qualification on 2026-12-10

Pair `paired-7736f3bc534a` created and loaded both copies of a new test save at tick 5448. Both peers observed the rejection of building 53/1065 by group 4489/1120 from tick 5408. The archive is stored outside the test checkout with both hashes and both load markers.

Pair `paired-9a94de058612` loaded the exact host copy on both peers. At tick 5449 the client trigger resolved the expected player slot and Lord 7/1043 with full health and `AliveState=2`. The death marker was 0 in the verified archive and 1 at the live callback. The existing combat life predicate rejected the trigger before any write. Native repair and Engage record transfer remain unobserved. The archive contains no native moat or saved moat history for the existing alternate trigger.

A future transport witness needs an eligible independent trigger before the relevant checksum, the complete original record on the host, and verified absence on the client before SDK comparison. After repair, both peers must confirm the complete original record and a valid host cutoff. The checksum and load timing alone do not prove transfer. [Archive provenance](../../.work/a/engage-mp/001/.work/a/engage-fresh-archive/001/archive-provenance.json) · [Repair attempt](../../.work/a/engage-mp/001/.work/t/engage-save-safety/019/repair-peer-evidence.json)

## BugfixesAndQoL 1.0.259 release verification

A normal build from `develop` `8b25a622c` passed against the full APIShared
0.87.4 candidate `f22caeb`. BugfixesAndQoL sources and player documentation
match `80b8922d6` byte for byte. The package has 51 files and contains no
private test diagnostics. The DLL SHA-256 is
`139F63B6AFDDCBCEEA1371D614B981CE57CBA3727C34E38B9E637ABA2272B2C6`.
The offline checks covered 49 package resources, 11 receipt regressions, 3,420
settings checks, 78,487 load-protocol checks and 50 Raid regression checks.
[Package and exact test provenance](../../.work/a/engage-release-check/001/candidate.json)

| Multiplayer case | Observed result and runtime SDK |
| --- | --- |
| Phase 4 and 5 walls | `paired-90337bfbb922` and `paired-16c14a8e3b62` observed native attack orders and wall damage on both peers. BugfixesAndQoL 1.0.259 with `dbf66f15`. |
| Phase 6 building fallback | `paired-b25a24ceee1c` observed the synchronized rejection and the same naturally recruited group's replacement attack at tick 5608. BugfixesAndQoL candidate `479192dc5` with `00870398`. Its Engage sources match the 1.0.259 release candidate. |
| Save and load | `paired-16894aff3a1e` and `paired-7736f3bc534a` both recovered the same original full rejection after load. BugfixesAndQoL 1.0.259 with `dbf66f15` and `00870398`, respectively. |

The runtime pair tests used the SDK revisions listed above. The
`f22caeb` combination was verified offline. For native repair the
registered Engage record stores a four-byte host cutoff and 32 bytes per
rejection. Prepare validates the row against the repaired live group,
siege attempt and building, with a rejection lifetime of 600 ticks.
Repair completion publishes the prepared ledger and discards older reports
through the cutoff. The relevant SDK repair and authenticated channel
sources are unchanged from `dbf66f15` to `f22caeb`.

The test trigger stopped before a native repair in `paired-9a94de058612`.
The remaining acceptance case needs an independent native repair trigger
within the rejection's lifetime and evidence that the client received and
reapplied the exact row after the client test ledger entry was withdrawn.
The latest run established a test-fixture limitation. It exposed no defect
in the Engage record transport code.

## Managed record verification without the game

The checked-in [offline fixture](tests/EngageRecordOffline/Run.ps1) links the production persistence source and
compiles the exact managed repair and receive methods with local test doubles
for time and live identities. It reads the established `4489/1120` rejection
from the unchanged `paired-7736f3bc534a` host archive. A local copy of the
host bytes models delivery. The test verifies the 36-byte cutoff and row,
unchanged client state through prepare and commit, and exact replacement at
completion. It also checks changed identities, the 599/600 tick boundary,
invalid records, empty snapshots, repair gating and stale or foreign reports.
All 29 checks passed. Three deliberate errors in disposable source copies
were detected by the corresponding assertions. [Offline log](../../.work/a/engage-mp/001/.work/a/engage-managed-verify/003/offline-test.log) · [Negative controls](../../.work/a/engage-mp/001/.work/a/engage-managed-verify/003/negative-controls.log)

The full `f22caeb` SDK build already covers the real managed session with
simulated wire delivery, including digest reuse, requested payload transfer,
prepare and commit barriers, incomplete chunks, timeouts and stale identities.
The Engage fixture exercises its concrete record with supplied world and
sender values. It cannot establish native callback ordering, sender
binding or a real two-PC transfer. A passive live witness still requires
an independently occurring repair, the host's exact captured row and cutoff,
a differing client snapshot, transport evidence, and the same row applied on
both peers. [SDK build proof](../../.work/a/sdk-wait-locale/001/review-full-candidate-f22caeb.json)

## Retained test material

The working checkout has been retired. Historical test scenarios and native
diagnostics are archived at commit `88f03fd25` under the local Git tag
`archive/engage-mp-acceptance`. The maintained offline fixture takes `-Workspace`
and `-Archive`. Point `-Archive` to the verified host copy in the
[archive provenance](../../.work/a/engage-mp/001/.work/a/engage-fresh-archive/001/archive-provenance.json).
The current release package and the paired evidence linked above are
sufficient for the release record. Old test layouts are historical build
outputs and their manifests are retained for provenance.
